using System.Runtime.InteropServices;
using CefKit.Interop;

namespace CefKit.Channel;

/// <summary>
/// Prototype of the JavaScript channel without DevTools (ROADMAP item 9): names shared by both sides and the
/// browser side's helpers. A browser has the channel when its extra_info says so; its main frame then gets a native
/// function, cefkitPost(text), whose calls come to <see cref="CefClient"/> as process messages.
/// </summary>
internal static class ChannelPrototype
{
    /// <summary>
    /// extra_info key with the protocol version; a browser without it has no channel.
    /// </summary>
    public const string VersionKey = "cefkit.channel";

    /// <summary>
    /// extra_info key: create the V8 context of every main frame document after its commit, scripts or not.
    /// </summary>
    public const string ForceContextKey = "cefkit.channel.force-context";

    public const int ProtocolVersion = 1;

    /// <summary>
    /// The function for pages, on window in this prototype.
    /// </summary>
    public const string FunctionName = "cefkitPost";

    /// <summary>
    /// Render to browser: the function is installed in a document. Arguments: URL, 1 when the context was
    /// created by the forcing in OnLoadStart.
    /// </summary>
    public const string ContextMessage = "cefkit.context";

    /// <summary>
    /// Render to browser: a call of the function. Argument: its text.
    /// </summary>
    public const string PostMessage = "cefkit.post";

    /// <summary>
    /// Browser to render: answered natively with <see cref="PongMessage"/>. Argument: an id.
    /// </summary>
    public const string PingMessage = "cefkit.ping";

    /// <summary>
    /// Render to browser: the answer to a ping. Argument: its id.
    /// </summary>
    public const string PongMessage = "cefkit.pong";

    /// <summary>
    /// The extra_info of a browser with the channel.
    /// </summary>
    public static CefDictionaryValue ExtraInfo(bool forceContext)
    {
        var info = CefDictionaryValue.Create();
        info.SetInt(VersionKey, ProtocolVersion);
        info.SetBool(ForceContextKey, forceContext);
        return info;
    }

    /// <summary>
    /// Asks the render process of a frame for a pong.
    /// </summary>
    public static void Ping(CefFrame frame, int id)
    {
        using var message = CefProcessMessage.Create(PingMessage);
        using (var arguments = message.GetArgumentList())
        {
            arguments.SetInt(0, id);
        }

        frame.SendProcessMessage(cef_process_id_t.PID_RENDERER, message);
    }

    /// <summary>
    /// Sends a message with string arguments to the process at the other end of a frame.
    /// </summary>
    internal static void Send(CefFrame frame, cef_process_id_t target, string name, params ReadOnlySpan<string> texts)
    {
        using var message = CefProcessMessage.Create(name);
        using (var arguments = message.GetArgumentList())
        {
            for (var i = 0; i < texts.Length; i++)
            {
                arguments.SetString(i, texts[i]);
            }
        }

        frame.SendProcessMessage(target, message);
    }
}

/// <summary>
/// The render process side of the channel (cef_render_process_handler_t), given to CEF by every
/// <see cref="CefApp"/>. Called on the render thread.
/// </summary>
internal sealed unsafe class RenderProcessSide : CefHandler<cef_render_process_handler_t>
{
    private readonly Dictionary<int, BrowserState> _browsers = [];
    private readonly RenderLoadHandler _load;
    private bool _forcing;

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
        native->on_process_message_received = &ProcessMessageReceived;
    }

    /// <summary>
    /// The settings of the browser come before any of its documents. A browser with the same identifier can be
    /// created again before the old one is destroyed (a cross-origin navigation), hence the count.
    /// </summary>
    private void OnBrowserCreated(CefBrowser browser, CefDictionaryValue? extraInfo)
    {
        if (extraInfo is null || extraInfo.GetInt(ChannelPrototype.VersionKey) != ChannelPrototype.ProtocolVersion)
        {
            return;
        }

        var id = browser.Identifier;
        if (!_browsers.TryGetValue(id, out var state))
        {
            state = new BrowserState();
            _browsers[id] = state;
        }

        state.Count++;
        state.ForceContext = extraInfo.GetBool(ChannelPrototype.ForceContextKey);
    }

    private void OnBrowserDestroyed(CefBrowser browser)
    {
        var id = browser.Identifier;
        if (_browsers.TryGetValue(id, out var state) && --state.Count <= 0)
        {
            _browsers.Remove(id);
        }
    }

    /// <summary>
    /// A document committed: create its main world context now, so that a document without scripts gets the
    /// function as well (Chromium creates a context only when something needs it).
    /// </summary>
    private void OnLoadStart(CefBrowser browser, CefFrame frame)
    {
        if (!frame.IsMain || !_browsers.TryGetValue(browser.Identifier, out var state) || !state.ForceContext)
        {
            return;
        }

        _forcing = true;
        try
        {
            using var context = frame.GetV8Context();
        }
        finally
        {
            _forcing = false;
        }
    }

    private void OnContextCreated(CefBrowser browser, CefFrame frame, CefV8Context context)
    {
        if (!frame.IsMain || !_browsers.ContainsKey(browser.Identifier))
        {
            return;
        }

        // The callback comes for every world: the function goes into the main world only
        using (var main = frame.GetV8Context())
        {
            if (main is null || !main.IsSame(context))
            {
                return;
            }
        }

        var forced = _forcing;
        using (var global = context.GetGlobal())
        using (var function = CefV8Value.CreateFunction(ChannelPrototype.FunctionName, PostFunction.Instance))
        {
            global?.SetValue(ChannelPrototype.FunctionName, function, readOnly: false);
        }

        ChannelPrototype.Send(frame, cef_process_id_t.PID_BROWSER, ChannelPrototype.ContextMessage, frame.Url, forced ? "1" : "0");
    }

    private static bool OnProcessMessage(CefFrame frame, CefProcessMessage message)
    {
        if (message.Name != ChannelPrototype.PingMessage)
        {
            return false;
        }

        // Answered without V8: only a busy render thread delays it
        int id;
        using (var arguments = message.GetArgumentList())
        {
            id = arguments.GetInt(0);
        }

        using var pong = CefProcessMessage.Create(ChannelPrototype.PongMessage);
        using (var arguments = pong.GetArgumentList())
        {
            arguments.SetInt(0, id);
        }

        frame.SendProcessMessage(cef_process_id_t.PID_BROWSER, pong);
        return true;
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
    private static int ProcessMessageReceived(cef_render_process_handler_t* self, cef_browser_t* browser, cef_frame_t* frame,
        cef_process_id_t sourceProcess, cef_process_message_t* message)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var f = CefFrame.From(frame);
            using var m = CefProcessMessage.From(message);
            return f is not null && m is not null && OnProcessMessage(f, m) ? 1 : 0;
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
            return 0;
        }
    }

    private sealed class BrowserState
    {
        public int Count { get; set; }

        public bool ForceContext { get; set; }
    }

    /// <summary>
    /// Load events in the render process: OnLoadStart comes with the commit of every document.
    /// </summary>
    private sealed class RenderLoadHandler(RenderProcessSide side) : CefHandler<cef_load_handler_t>
    {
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

        private RenderProcessSide Side => side;
    }
}

/// <summary>
/// cefkitPost(text): sends the text to the browser process and returns "ok". "gc" runs a full garbage collection
/// first, inside the V8 callback.
/// </summary>
internal sealed class PostFunction : CefV8Handler
{
    private PostFunction()
    {
    }

    public static PostFunction Instance { get; } = new();

    protected override bool Execute(string name, CefV8Value? receiver, ReadOnlySpan<CefV8Value?> arguments, out CefV8Value? result,
        out string? exception)
    {
        result = null;
        exception = null;
        var text = arguments.Length > 0 && arguments[0] is { IsString: true } value ? value.GetStringValue() : string.Empty;
        if (text == "gc")
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        using var context = CefV8Context.GetCurrent();
        using var frame = context?.GetFrame();
        if (frame is null)
        {
            exception = $"{ChannelPrototype.FunctionName}: no frame";
            return true;
        }

        ChannelPrototype.Send(frame, cef_process_id_t.PID_BROWSER, ChannelPrototype.PostMessage, text);
        result = CefV8Value.CreateString("ok");
        return true;
    }
}
