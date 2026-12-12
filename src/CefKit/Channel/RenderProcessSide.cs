using System.Runtime.InteropServices;
using CefKit.Interop;
using CefKit.Native;

namespace CefKit.Channel;

/// <summary>
/// The render process side of the JavaScript channel (cef_render_process_handler_t), given to CEF by every
/// <see cref="CefApp"/>. A browser has the channel when its extra_info has the settings of a
/// <see cref="CefScriptChannel"/>; then every document of its covered frames gets CefKit's layer in its main world.
/// Everything here runs on the render thread. V8 objects are disposed here: finalizers release nothing in a
/// sub-process.
/// </summary>
internal sealed unsafe class RenderProcessSide : CefHandler<cef_render_process_handler_t>
{
    private readonly Dictionary<int, BrowserSettings> _browsers = [];
    private readonly Dictionary<string, DocumentChannel> _documents = [];
    private readonly RenderLoadHandler _load;
    private int _lastContext;

    private RenderProcessSide() => _load = new RenderLoadHandler(this);

    /// <summary>
    /// The one instance of the process.
    /// </summary>
    public static RenderProcessSide Instance { get; } = new();

    private protected override void Fill(cef_render_process_handler_t* native)
    {
        native->on_browser_created = &BrowserCreated;
        native->on_browser_destroyed = &BrowserDestroyed;
        native->get_load_handler = &GetLoadHandler;
        native->on_context_created = &ContextCreated;
        native->on_context_released = &ContextReleased;
        native->on_process_message_received = &ProcessMessageReceived;
    }

    /// <summary>
    /// The settings come before any document of the browser. A browser with the same identifier can be created
    /// again before the old one is destroyed (a cross-origin navigation), hence the count.
    /// </summary>
    private void OnBrowserCreated(CefBrowser browser, CefDictionaryValue? extraInfo)
    {
        if (extraInfo is null || !extraInfo.HasKey(ChannelProtocol.VersionKey))
        {
            return;
        }

        var id = browser.Identifier;
        if (_browsers.TryGetValue(id, out var known))
        {
            known.Count++;
            return;
        }

        var script = extraInfo.GetString(ChannelProtocol.DocumentScriptKey);
        var name = extraInfo.GetString(ChannelProtocol.GlobalNameKey);
        _browsers[id] = new BrowserSettings(
            extraInfo.GetInt(ChannelProtocol.VersionKey),
            extraInfo.GetString(ChannelProtocol.LayerKey),
            script.Length == 0 ? null : script,
            name.Length == 0 ? null : name,
            extraInfo.GetString(ChannelProtocol.AllowedOriginsKey),
            extraInfo.GetBool(ChannelProtocol.SubframesKey));
    }

    private void OnBrowserDestroyed(CefBrowser browser)
    {
        var id = browser.Identifier;
        if (_browsers.TryGetValue(id, out var settings) && --settings.Count <= 0)
        {
            _browsers.Remove(id);
        }
    }

    /// <summary>
    /// The settings of the browser when the channel covers the frame: the main frame, or any frame with subframes.
    /// </summary>
    private BrowserSettings? Covering(CefBrowser browser, CefFrame frame) =>
        _browsers.TryGetValue(browser.Identifier, out var settings) && (settings.Subframes || frame.IsMain) ? settings : null;

    /// <summary>
    /// A document committed: its main world context is created now, so that a document without scripts gets the
    /// channel as well (Chromium may create a context only when something needs one).
    /// </summary>
    private void OnLoadStart(CefBrowser browser, CefFrame frame)
    {
        if (Covering(browser, frame) is not null)
        {
            using var context = frame.GetV8Context();
        }
    }

    private void OnContextCreated(CefBrowser browser, CefFrame frame, CefV8Context context)
    {
        var settings = Covering(browser, frame);
        if (settings is null)
        {
            return;
        }

        // The callback comes for every world: the channel lives in the main world only
        using (var main = frame.GetV8Context())
        {
            if (main is null || !main.IsSame(context))
            {
                return;
            }
        }

        var frameId = frame.Identifier;
        Forget(frameId);
        if (settings.Version != ChannelProtocol.Version)
        {
            // A browser side of another CefKit release: it learns this release's version and reports the mismatch
            ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Ready, ChannelProtocol.Version, 0, 0);
            return;
        }

        var document = new DocumentChannel(++_lastContext, context.Clone());
        _documents[frameId] = document;
        if (!context.Eval(settings.Layer, ChannelProtocol.LayerUrl, out var install, out var layerError))
        {
            Fail(frame, frameId, document, $"CefKit's channel layer did not compile: {layerError}");
            return;
        }

        using (install)
        {
            CefV8Value? script = null;
            if (settings.DocumentScript is { } source &&
                !context.Eval($"(function (channel) {{\n{source}\n}})", ChannelProtocol.DocumentScriptUrl, out script, out var scriptError))
            {
                ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Error, document.Id, scriptError ?? "the document script did not compile");
            }

            using var function = CefV8Value.CreateFunction("cefkit", new NativeFunction(document));
            using var origins = CefV8Value.CreateString(settings.AllowedOrigins);
            using var name = settings.GlobalName is null ? CefV8Value.CreateNull() : CefV8Value.CreateString(settings.GlobalName);
            using var documentScript = script ?? CefV8Value.CreateNull();
            document.Dispatch = install!.Call(context, [function, origins, name, documentScript], out var installError);
            if (document.Dispatch is null)
            {
                Fail(frame, frameId, document, $"CefKit's channel layer failed: {installError}");
            }
        }
    }

    /// <summary>
    /// Script cannot run here: the browser side learns that the calls of the document will not be answered, as long
    /// as the frame stays (otherwise its detachment says it).
    /// </summary>
    private void OnContextReleased(CefFrame frame, CefV8Context context)
    {
        var frameId = frame.Identifier;
        if (!_documents.TryGetValue(frameId, out var document) || !document.Context.IsSame(context))
        {
            return;
        }

        _documents.Remove(frameId);
        foreach (var id in document.Pending)
        {
            ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Result, id, ChannelProtocol.ResultNoChannel,
                "The document went away before the script finished");
        }

        document.Dispose();
    }

    private bool OnProcessMessage(CefBrowser browser, CefFrame frame, CefProcessMessage message)
    {
        var name = message.Name;
        if (!name.StartsWith("cefkit.", StringComparison.Ordinal))
        {
            return false;
        }

        using var arguments = message.GetArgumentList();
        switch (name)
        {
            case ChannelProtocol.Ping:
                // Answered without V8: only a busy render thread delays it
                ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Pong, arguments.GetInt(0));
                break;
            case ChannelProtocol.Evaluate:
                Evaluate(browser, frame, arguments.GetInt(0), arguments.GetText(1));
                break;
            case ChannelProtocol.Post:
                Dispatch(frame, null, CefV8Value.CreateString("message"), CefV8Value.CreateString(arguments.GetText(0)));
                break;
            case ChannelProtocol.Answer:
                Dispatch(frame, arguments.GetInt(0), CefV8Value.CreateString("answer"), CefV8Value.CreateInt(arguments.GetInt(1)),
                    CefV8Value.CreateBool(arguments.GetInt(2) != 0), CefV8Value.CreateString(arguments.GetText(3)));
                break;
            default:
                return false;
        }

        return true;
    }

    private void Evaluate(CefBrowser browser, CefFrame frame, int id, string script)
    {
        var document = Covering(browser, frame) is { Version: ChannelProtocol.Version } ? Find(frame) : null;
        if (document?.Dispatch is null)
        {
            ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Result, id, ChannelProtocol.ResultNoChannel,
                "The channel does not cover this frame");
            return;
        }

        if (!document.Context.Eval(script, ChannelProtocol.EvaluateUrl, out var value, out var error))
        {
            ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Result, id, ChannelProtocol.ResultScriptError,
                error ?? "Script cannot run in the document now");
            return;
        }

        using (value)
        {
            if (!value!.IsRepresentable)
            {
                ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Result, id, ChannelProtocol.ResultScriptError,
                    "The value of the script is a BigInt or a Symbol, which JSON has no form for");
                return;
            }

            // The layer answers through native('result'), at once or when a promise settles
            document.Pending.Add(id);
            using var kind = CefV8Value.CreateString("result");
            using var request = CefV8Value.CreateInt(id);
            using var result = document.Dispatch.Call(document.Context, [kind, request, value], out var dispatchError);
            if (result is null && document.Pending.Remove(id))
            {
                ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Result, id, ChannelProtocol.ResultScriptError,
                    dispatchError ?? "CefKit's channel layer could not take the value of the script");
            }
        }
    }

    /// <summary>
    /// Calls the dispatcher of the frame's document (of a given context id, if any) and disposes the arguments.
    /// </summary>
    private void Dispatch(CefFrame frame, int? contextId, params CefV8Value[] arguments)
    {
        try
        {
            if (_documents.TryGetValue(frame.Identifier, out var document) && document.Dispatch is not null &&
                (contextId is null || contextId == document.Id))
            {
                // The layer catches what the page's handlers throw: an exception here is its own. Without one the
                // document is going away
                using var result = document.Dispatch.Call(document.Context, arguments, out var error);
                if (result is null && error is not null)
                {
                    CefLog.Write(CefLogSeverity.Warning, $"CefKit's channel layer failed on a message from the browser process: {error}");
                }
            }
        }
        finally
        {
            foreach (var argument in arguments)
            {
                argument.Dispose();
            }
        }
    }

    /// <summary>
    /// The channel of the frame's document, set up now when its context does not exist yet.
    /// </summary>
    private DocumentChannel? Find(CefFrame frame)
    {
        var frameId = frame.Identifier;
        if (_documents.TryGetValue(frameId, out var document))
        {
            return document;
        }

        using (frame.GetV8Context())
        {
        }

        return _documents.GetValueOrDefault(frameId);
    }

    private void Fail(CefFrame frame, string frameId, DocumentChannel document, string error)
    {
        ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Error, document.Id, error);
        _documents.Remove(frameId);
        document.Dispose();
    }

    /// <summary>
    /// Drops the channel of a document of the frame that was not released (none is expected).
    /// </summary>
    private void Forget(string frameId)
    {
        if (_documents.Remove(frameId, out var stale))
        {
            stale.Dispose();
        }
    }

    [UnmanagedCallersOnly]
    private static void BrowserCreated(cef_render_process_handler_t* self, cef_browser_t* browser, cef_dictionary_value_t* extraInfo)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var info = CefDictionaryValue.From(extraInfo);
            if (b is not null)
            {
                FromNative<RenderProcessSide>(self).OnBrowserCreated(b, info);
            }
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void BrowserDestroyed(cef_render_process_handler_t* self, cef_browser_t* browser)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            if (b is not null)
            {
                FromNative<RenderProcessSide>(self).OnBrowserDestroyed(b);
            }
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static cef_load_handler_t* GetLoadHandler(cef_render_process_handler_t* self)
    {
        try
        {
            return (cef_load_handler_t*)FromNative<RenderProcessSide>(self)._load.AddRefNative();
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
            return null;
        }
    }

    [UnmanagedCallersOnly]
    private static void ContextCreated(cef_render_process_handler_t* self, cef_browser_t* browser, cef_frame_t* frame, cef_v8_context_t* context)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var f = CefFrame.From(frame);
            using var c = CefV8Context.From(context);
            if (b is not null && f is not null && c is not null)
            {
                FromNative<RenderProcessSide>(self).OnContextCreated(b, f, c);
            }
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void ContextReleased(cef_render_process_handler_t* self, cef_browser_t* browser, cef_frame_t* frame, cef_v8_context_t* context)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var f = CefFrame.From(frame);
            using var c = CefV8Context.From(context);
            if (f is not null && c is not null)
            {
                FromNative<RenderProcessSide>(self).OnContextReleased(f, c);
            }
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
        }
    }

    [UnmanagedCallersOnly]
    private static int ProcessMessageReceived(cef_render_process_handler_t* self, cef_browser_t* browser, cef_frame_t* frame,
        cef_process_id_t sourceProcess, cef_process_message_t* message)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var f = CefFrame.From(frame);
            using var m = CefProcessMessage.From(message);
            return b is not null && f is not null && m is not null && FromNative<RenderProcessSide>(self).OnProcessMessage(b, f, m) ? 1 : 0;
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
            return 0;
        }
    }

    /// <summary>
    /// The channel settings of a browser, from its extra_info.
    /// </summary>
    private sealed record BrowserSettings(int Version, string Layer, string? DocumentScript, string? GlobalName, string AllowedOrigins, bool Subframes)
    {
        public int Count { get; set; } = 1;
    }

    /// <summary>
    /// The channel in one document: its context, the dispatcher of the layer, and the evaluations whose result the
    /// layer has not sent yet.
    /// </summary>
    private sealed class DocumentChannel(int id, CefV8Context context) : IDisposable
    {
        public int Id { get; } = id;

        public CefV8Context Context { get; } = context;

        public CefV8Value? Dispatch { get; set; }

        /// <summary>
        /// The layer gave the page its channel: the document's origin is allowed.
        /// </summary>
        public bool Page { get; set; }

        public HashSet<int> Pending { get; } = [];

        public void Dispose()
        {
            Dispatch?.Dispose();
            Context.Dispose();
        }
    }

    /// <summary>
    /// The native function of one document, which the layer calls: native('ready', page), native('post', json),
    /// native('query', id, json), native('result', id, status, text), native('error', text).
    /// </summary>
    private sealed class NativeFunction(DocumentChannel document) : CefV8Handler
    {
        protected override bool Execute(string name, CefV8Value? receiver, ReadOnlySpan<CefV8Value?> arguments, out CefV8Value? result,
            out string? exception)
        {
            result = null;
            exception = null;
            if (arguments.Length == 0 || arguments[0] is not { IsString: true } kind)
            {
                return true;
            }

            using var frame = document.Context.GetFrame();
            if (frame is null)
            {
                return true;
            }

            switch (kind.GetStringValue())
            {
                case "ready":
                    document.Page = Bool(arguments, 1);
                    ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Ready, ChannelProtocol.Version, document.Id, document.Page ? 1 : 0);
                    break;
                case "post" when document.Page:
                    ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Post, document.Id, Text(arguments, 1));
                    break;
                case "query" when document.Page:
                    ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Query, document.Id, Int(arguments, 1), Text(arguments, 2));
                    break;
                case "result":
                    var id = Int(arguments, 1);
                    if (document.Pending.Remove(id))
                    {
                        ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Result, id, Int(arguments, 2), Text(arguments, 3));
                    }

                    break;
                case "error":
                    ChannelProtocol.Send(frame, cef_process_id_t.PID_BROWSER, ChannelProtocol.Error, document.Id, Text(arguments, 1));
                    break;
            }

            return true;
        }

        private static string Text(ReadOnlySpan<CefV8Value?> arguments, int index) =>
            index < arguments.Length && arguments[index] is { IsString: true } value ? value.GetStringValue() : string.Empty;

        private static int Int(ReadOnlySpan<CefV8Value?> arguments, int index) =>
            index < arguments.Length && arguments[index] is { IsNumber: true } value ? value.GetInt() : 0;

        private static bool Bool(ReadOnlySpan<CefV8Value?> arguments, int index) =>
            index < arguments.Length && arguments[index] is { IsBool: true } value && value.GetBool();
    }

    /// <summary>
    /// Load events in the render process: OnLoadStart comes with the commit of every document.
    /// </summary>
    private sealed class RenderLoadHandler(RenderProcessSide side) : CefHandler<cef_load_handler_t>
    {
        private RenderProcessSide Side => side;

        private protected override void Fill(cef_load_handler_t* native) => native->on_load_start = &LoadStart;

        [UnmanagedCallersOnly]
        private static void LoadStart(cef_load_handler_t* self, cef_browser_t* browser, cef_frame_t* frame, cef_transition_type_t transitionType)
        {
            try
            {
                using var b = CefBrowser.From(browser);
                using var f = CefFrame.From(frame);
                if (b is not null && f is not null)
                {
                    FromNative<RenderLoadHandler>(self).Side.OnLoadStart(b, f);
                }
            }
            catch (Exception ex)
            {
                CefRuntime.ReportCallbackException(ex);
            }
        }
    }
}
