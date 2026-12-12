using System.Runtime.InteropServices;
using System.Text.Json;
using CefKit.Channel;
using CefKit.Interop;

namespace CefKit;

/// <summary>
/// A JavaScript channel between the embedder and the pages of its browsers, without DevTools and without code of the
/// embedder in the render process (CefKit's code there comes with the sub-process: the CefKit.Runtime package of the
/// same release; with an older one nothing answers, so calls end only with their cancellation, and
/// <see cref="OnChannelCreated"/> never comes). Set it as <see cref="CefClient.ScriptChannel"/> before creating
/// browsers with the client: its settings are read when a browser is created and copied into the popups that keep
/// the client (a popup given another client in CefLifeSpanHandler.OnBeforePopup gets the channel of that one). Every
/// document of a covered frame (the main frame; every frame with <see cref="Subframes"/>) gets CefKit's layer in its
/// main world right after its commit, so the embedder can evaluate scripts there and ping its render process; the
/// page itself gets the channel only where its origin is allowed: the document script, channel.post, channel.query
/// and channel.onmessage, and window[<see cref="GlobalName"/>] if set. In the page, channel.post(value) comes to
/// <see cref="OnMessage"/>, channel.query(value) returns a promise that <see cref="OnQuery"/> settles, and
/// channel.onmessage = value => ... gets what <see cref="Post"/> sends. Values cross as JSON: undefined goes as null,
/// a cycle or a BigInt throws in the page.
/// </summary>
public class CefScriptChannel
{
    /// <summary>
    /// The body of a function (channel) { ... } that runs in every document whose page gets the channel, before the
    /// page's scripts, with the channel as its argument. An exception of it is reported through
    /// <see cref="CefRuntime.CallbackException"/> as a <see cref="CefScriptException"/>.
    /// </summary>
    public string? DocumentScript { get; init; }

    /// <summary>
    /// A name under which page scripts see the channel too (window[name], read-only); null by default: only the
    /// document script gets it.
    /// </summary>
    public string? GlobalName { get; init; }

    /// <summary>
    /// The origins whose documents get the channel for the page, as in location.origin (https://example.com,
    /// http://localhost:8080). Empty by default: any origin. An opaque origin (data:, sandboxed documents) matches
    /// no list.
    /// </summary>
    public IReadOnlyList<string> AllowedOrigins { get; init; } = [];

    /// <summary>
    /// The channel covers every frame of a browser, not only its main frame; false by default.
    /// </summary>
    public bool Subframes { get; init; }

    /// <summary>
    /// A new document of the frame has the channel: after its commit, before the page's scripts. Called on the CEF UI
    /// thread; browser and frame are valid during the call.
    /// </summary>
    protected virtual void OnChannelCreated(CefBrowser browser, CefFrame frame)
    {
    }

    /// <summary>
    /// The page called channel.post with a value: its JSON. Called on the CEF UI thread in the order of the calls of
    /// a frame; browser and frame are valid during the call.
    /// </summary>
    protected virtual void OnMessage(CefBrowser browser, CefFrame frame, string json)
    {
    }

    /// <summary>
    /// The page called channel.query with a value: its JSON. Answer through the callback now or later, from any
    /// thread; the promise of the page waits until then. Called on the CEF UI thread; browser and frame are valid
    /// during the call. By default every query fails.
    /// </summary>
    protected virtual void OnQuery(CefBrowser browser, CefFrame frame, string json, CefScriptQueryCallback callback) =>
        callback.Failure("not handled");

    /// <summary>
    /// Runs a script in the main world of the frame's document and returns its completion value as JSON, as
    /// Runtime.evaluate of DevTools does: no return statement needed; a promise is awaited; undefined, a function or
    /// a symbol give default(JsonElement). The page's Content Security Policy does not apply. Throws
    /// <see cref="CefScriptException"/> when the script throws or its promise is rejected, and
    /// <see cref="CefScriptChannelException"/> when no answer can come. A cancellation ends the wait, not the
    /// script. Callable from any thread; the frame is used during the call only. Before the first commit of a
    /// browser, and after a crash of its render process until the next commit, CEF holds the request back.
    /// </summary>
    public Task<JsonElement> EvaluateAsync(CefFrame frame, string script, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(script);
        var (id, task) = ChannelCalls.StartEvaluation(frame.Identifier, cancellationToken);
        Send(frame, id, ChannelProtocol.Evaluate, id, script);
        return task;
    }

    /// <summary>
    /// Sends JSON to channel.onmessage of the frame's document: dropped when the page has no handler or no channel,
    /// and when the document goes away first. Throws <see cref="ArgumentException"/> for text that is not JSON.
    /// Callable from any thread; the frame is used during the call only.
    /// </summary>
    public void Post(CefFrame frame, string json)
    {
        ArgumentNullException.ThrowIfNull(frame);
        CheckJson(json, nameof(json));
        if (frame.IsValid)
        {
            ChannelProtocol.Send(frame, cef_process_id_t.PID_RENDERER, ChannelProtocol.Post, json);
        }
    }

    /// <summary>
    /// Completes when the render process of the frame answers, without JavaScript: a render thread that runs a
    /// script forever never answers. Throws <see cref="CefScriptChannelException"/> when no answer can come. A
    /// cancellation ends the wait. Before the first commit of a browser, and after a crash of its render process until
    /// the next commit, CEF holds the ping back. Callable from any thread; the frame is used during the call only.
    /// </summary>
    public Task PingAsync(CefFrame frame, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var (id, task) = ChannelCalls.StartPing(frame.Identifier, cancellationToken);
        Send(frame, id, ChannelProtocol.Ping, id);
        return task;
    }

    /// <summary>
    /// The settings for extra_info of a new browser.
    /// </summary>
    internal CefDictionaryValue CreateExtraInfo()
    {
        if (GlobalName is { } name && (name.Length == 0 || name.Contains('\n')))
        {
            throw new ArgumentException("CefScriptChannel.GlobalName must be a non-empty name", nameof(GlobalName));
        }

        var info = CefDictionaryValue.Create();
        info.SetInt(ChannelProtocol.VersionKey, ChannelProtocol.Version);
        info.SetString(ChannelProtocol.LayerKey, ChannelProtocol.Layer);
        info.SetString(ChannelProtocol.DocumentScriptKey, DocumentScript ?? string.Empty);
        info.SetString(ChannelProtocol.GlobalNameKey, GlobalName ?? string.Empty);
        info.SetString(ChannelProtocol.AllowedOriginsKey, string.Join('\n', AllowedOrigins.Select(NormalizeOrigin)));
        info.SetBool(ChannelProtocol.SubframesKey, Subframes);
        return info;
    }

    /// <summary>
    /// A message of the render process side; false when it is not one of the channel's.
    /// </summary>
    internal bool OnProcessMessage(CefBrowser browser, CefFrame frame, CefProcessMessage message)
    {
        var name = message.Name;
        if (!name.StartsWith("cefkit.", StringComparison.Ordinal))
        {
            return false;
        }

        using var arguments = message.GetArgumentList();
        switch (name)
        {
            case ChannelProtocol.Ready:
                var version = arguments.GetInt(0);
                if (version != ChannelProtocol.Version)
                {
                    CefRuntime.ReportCallbackException(new CefScriptChannelException(
                        $"The render process speaks version {version} of the channel, this CefKit version {ChannelProtocol.Version}: " +
                        "CefKit.Runtime must come from the release of CefKit"));
                    break;
                }

                OnChannelCreated(browser, frame);
                break;
            case ChannelProtocol.Result:
                ChannelCalls.Complete(arguments.GetInt(0), arguments.GetInt(1), arguments.GetText(2));
                break;
            case ChannelProtocol.Pong:
                ChannelCalls.Complete(arguments.GetInt(0), ChannelProtocol.ResultUndefined, string.Empty);
                break;
            case ChannelProtocol.Post:
                OnMessage(browser, frame, arguments.GetText(1));
                break;
            case ChannelProtocol.Query:
                var callback = new CefScriptQueryCallback(frame.Clone(), arguments.GetInt(0), arguments.GetInt(1));
                try
                {
                    OnQuery(browser, frame, arguments.GetText(2), callback);
                }
                catch (Exception ex)
                {
                    callback.Failure(ex.Message);
                    throw;
                }

                break;
            case ChannelProtocol.Error:
                CefRuntime.ReportCallbackException(new CefScriptException($"The channel in {frame.Url}: {arguments.GetText(1)}"));
                break;
            default:
                return false;
        }

        return true;
    }

    /// <summary>
    /// Throws <see cref="ArgumentException"/> for text that is not JSON.
    /// </summary>
    internal static void CheckJson(string json, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(json, parameterName);
        try
        {
            using var document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Not JSON: {ex.Message}", parameterName, ex);
        }
    }

    /// <summary>
    /// An origin as location.origin serializes it: lower-case scheme and host (punycode), a port only when it is not
    /// the default one.
    /// </summary>
    internal static string NormalizeOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.IdnHost))
        {
            throw new ArgumentException($"Not an origin: {origin}", nameof(AllowedOrigins));
        }

        var host = uri.HostNameType == UriHostNameType.IPv6 ? $"[{uri.IdnHost.Trim('[', ']')}]" : uri.IdnHost;
        return uri.IsDefaultPort ? $"{uri.Scheme}://{host}" : $"{uri.Scheme}://{host}:{uri.Port}";
    }

    /// <summary>
    /// Sends the request of a started call. A frame that is detached already would drop it, so the call fails at once;
    /// one that detaches later fails its calls itself.
    /// </summary>
    private static void Send(CefFrame frame, int id, string name, params ReadOnlySpan<object> arguments)
    {
        if (!frame.IsValid)
        {
            ChannelCalls.Fail(id, new CefScriptChannelException("The frame does not exist anymore"));
            return;
        }

        try
        {
            ChannelProtocol.Send(frame, cef_process_id_t.PID_RENDERER, name, arguments);
        }
        catch (Exception ex)
        {
            ChannelCalls.Fail(id, ex);
            throw;
        }
    }
}

/// <summary>
/// The answer to a channel.query of a page: call <see cref="Success"/> or <see cref="Failure"/> once, now or later,
/// from any thread. The first answer counts; an answer after the document went away is dropped.
/// </summary>
public sealed class CefScriptQueryCallback
{
    private readonly int _contextId;
    private readonly int _queryId;
    private CefFrame? _frame;

    internal CefScriptQueryCallback(CefFrame frame, int contextId, int queryId)
    {
        _frame = frame;
        _contextId = contextId;
        _queryId = queryId;
    }

    /// <summary>
    /// Resolves the promise of the page with the value of the JSON (undefined for null). Throws
    /// <see cref="ArgumentException"/> for text that is not JSON.
    /// </summary>
    public void Success(string? json = null)
    {
        if (json is not null)
        {
            CefScriptChannel.CheckJson(json, nameof(json));
        }

        Answer(true, json ?? string.Empty);
    }

    /// <summary>
    /// Rejects the promise of the page with an Error with the message.
    /// </summary>
    public void Failure(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Answer(false, message);
    }

    private void Answer(bool success, string text)
    {
        var frame = Interlocked.Exchange(ref _frame, null);
        if (frame is null)
        {
            return;
        }

        using (frame)
        {
            if (frame.IsValid)
            {
                ChannelProtocol.Send(frame, cef_process_id_t.PID_RENDERER, ChannelProtocol.Answer, _contextId, _queryId, success ? 1 : 0, text);
            }
        }
    }
}

/// <summary>
/// A script of <see cref="CefScriptChannel.EvaluateAsync"/> threw or its promise was rejected; also an exception of
/// the document script, reported through <see cref="CefRuntime.CallbackException"/>.
/// </summary>
public sealed class CefScriptException(string message) : Exception(message);

/// <summary>
/// A call of <see cref="CefScriptChannel"/> cannot get an answer: the document or the frame went away, its render
/// process ended, the browser closed, the channel does not cover the frame, or the render process speaks another
/// version of the channel (also reported through <see cref="CefRuntime.CallbackException"/>).
/// </summary>
public sealed class CefScriptChannelException(string message) : Exception(message);

/// <summary>
/// Frame events for the channel (cef_frame_handler_t): a detached frame fails its calls.
/// </summary>
internal sealed unsafe class ChannelFrameHandler : CefHandler<cef_frame_handler_t>
{
    private ChannelFrameHandler()
    {
    }

    public static ChannelFrameHandler Instance { get; } = new();

    private protected override void Fill(cef_frame_handler_t* native) => native->on_frame_detached = &FrameDetached;

    [UnmanagedCallersOnly]
    private static void FrameDetached(cef_frame_handler_t* self, cef_browser_t* browser, cef_frame_t* frame)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var f = CefFrame.From(frame);
            if (f is not null)
            {
                ChannelCalls.FailFrame(f.Identifier);
            }
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
        }
    }
}
