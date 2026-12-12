using System.Diagnostics;
using System.Text.Json;

namespace CefKit.Smoke;

/// <summary>
/// The JavaScript channel without DevTools (<see cref="CefScriptChannel"/>), run with --channel instead of the regular
/// checks, in five browsers. The first has a document script and a global name: post, query and onmessage of the
/// page, evaluations, a ping, a navigation and a crashed render process while a script still runs, documents without
/// scripts, with a Content Security Policy that forbids scripts, and with an iframe the channel does not cover. The
/// second allows only an origin that its data: pages do not have; the third covers subframes; the fourth opens two
/// off-screen popups with clients of their own and the same channel, the second without JavaScript access; the fifth
/// refuses popups and must let its client go after it closes.
/// </summary>
internal static class ChannelRun
{
    private const string DocumentScript =
        "channel.onmessage = value => channel.post({ echo: value });" +
        "channel.post({ from: 'document script', scripts: document.scripts.length });";

    private const string FromDocumentScript = "{\"from\":\"document script\",\"scripts\":0}";

    private const string ScriptPage =
        "<!doctype html><title>script</title><script>" +
        "smoke.post({ from: 'page' });" +
        "smoke.query('answer?').then(a => smoke.post({ answer: a }), e => smoke.post({ unexpected: String(e) }));" +
        "smoke.query('fail?').then(a => smoke.post({ unexpected: a }), e => smoke.post({ rejected: e.message }));" +
        "smoke.query('later').then(a => smoke.post({ later: a }));" +
        "</script>";

    private const string PlainPage = "<!doctype html><title>plain</title><p>No scripts on this page.</p>";

    private const string CspPage =
        "<!doctype html><meta http-equiv=\"Content-Security-Policy\" content=\"script-src 'none'\"><title>csp</title><p>No scripts allowed.</p>";

    private const string IframePage =
        "<!doctype html><title>frames</title><iframe srcdoc=\"<title>inner</title><script>smoke.post({ from: 'iframe' })</script>\"></iframe>";

    private const string PopupPage =
        "<!doctype html><title>popups</title><a href=\"about:blank\" target=\"_blank\" style=\"position:fixed;inset:0\">popup</a>";

    // window.open keeps the opener, unlike a link with target="_blank"
    private const string OpenerPage =
        "<!doctype html><title>opener</title><body style=\"margin:0\">" +
        "<div style=\"position:fixed;inset:0\" onclick=\"window.open('about:blank', '_blank', 'width=320,height=240')\"></div>";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static async Task RunAsync(Options options, Report report)
    {
        await CheckAsync(report, "channel with a document script and a global name", () => MainChannelAsync(options, report));
        await CheckAsync(report, "channel with allowed origins", () => AllowedOriginsAsync(options, report));
        await CheckAsync(report, "channel with subframes", () => SubframesAsync(options, report));
        await CheckAsync(report, "popups with the channel", () => PopupChannelAsync(options, report));
        await CheckAsync(report, "popups refused", () => PopupsAsync(options, report));
    }

    private static async Task CheckAsync(Report report, string name, Func<Task> run)
    {
        report.Info($"{name}:");
        try
        {
            await run();
        }
        catch (Exception ex)
        {
            report.Fail(ex.ToString());
        }
    }

    private static async Task MainChannelAsync(Options options, Report report)
    {
        var channel = new TestChannel { DocumentScript = DocumentScript, GlobalName = "smoke" };
        var log = channel.Log;
        await using var run = await BrowserRun.StartAsync(options, channel, ScriptPage);

        // The document script before the page's scripts, then post and query of the page
        var created = await log.WaitAsync(0, e => e.Kind == "created" && e.Text == "script");
        var fromScript = await log.WaitAsync(0, e => e.Text == FromDocumentScript);
        var fromPage = await log.WaitAsync(0, e => e.Text == "{\"from\":\"page\"}");
        var answer = await log.WaitAsync(0, e => e.Text == "{\"answer\":{\"value\":42}}");
        var rejected = await log.WaitAsync(0, e => e.Text == "{\"rejected\":\"no such thing\"}");
        var later = await log.WaitAsync(0, e => e.Text == "{\"later\":\"late\"}");
        var ordered = created is not null && fromScript is not null && fromPage is not null && created.Index < fromScript.Index && fromScript.Index < fromPage.Index;
        report.Check($"page: channel created {Seen(created)}, document script before the page's scripts {Seen(fromScript)} (in order: {ordered}), " +
            $"post {Seen(fromPage)}, query answered {Seen(answer)}, failed {Seen(rejected)}, answered later {Seen(later)}",
            ordered && answer is not null && rejected is not null && later is not null);

        string[] values =
        [
            await EvaluateAsync(channel, run, "1 + 2"),
            await EvaluateAsync(channel, run, "document.title"),
            await EvaluateAsync(channel, run, "new Promise(r => setTimeout(() => r({ ok: true }), 20))"),
            await EvaluateAsync(channel, run, "undefined"),
            await EvaluateAsync(channel, run, "typeof cefkit + ' ' + typeof smoke"),
        ];
        report.Check($"evaluate: {string.Join(", ", values)}",
            values is ["3", "\"script\"", "{\"ok\":true}", "undefined", "\"undefined object\""]);
        string[] errors =
        [
            await EvaluateAsync(channel, run, "throw new Error('boom')"),
            await EvaluateAsync(channel, run, "Promise.reject(new Error('later'))"),
            await EvaluateAsync(channel, run, "10n"),
        ];
        report.Check($"evaluate errors: {string.Join("; ", errors)}",
            errors[0].StartsWith("CefScriptException", StringComparison.Ordinal) && errors[0].Contains("boom", StringComparison.Ordinal) &&
            errors[1].StartsWith("CefScriptException", StringComparison.Ordinal) && errors[1].Contains("later", StringComparison.Ordinal) &&
            errors[2].StartsWith("CefScriptException", StringComparison.Ordinal) && errors[2].Contains("BigInt", StringComparison.Ordinal));

        var mark = log.Count;
        using (var frame = run.MainFrame)
        {
            channel.Post(frame, "{\"n\":1}");
        }

        var echo = await log.WaitAsync(mark, e => e.Text == "{\"echo\":{\"n\":1}}");
        var refused = false;
        try
        {
            using var frame = run.MainFrame;
            channel.Post(frame, "not json");
        }
        catch (ArgumentException)
        {
            refused = true;
        }

        var ping = await PingAsync(channel, run);
        report.Check($"post: echoed by onmessage {Seen(echo)}, text that is not JSON refused {refused}; ping: {ping}",
            echo is not null && refused && ping.StartsWith("pong", StringComparison.Ordinal));

        // A navigation ends what still runs in the old document
        var running = Evaluate(channel, run, "new Promise(() => {})");
        mark = log.Count;
        await run.NavigateAsync(PlainPage);
        var ended = await EvaluateAsync(running);
        var plain = await log.WaitAsync(mark, e => e.Kind == "created" && e.Text == "plain");
        var plainTitle = await EvaluateAsync(channel, run, "document.title");
        report.Check($"navigation: the running script ended with {ended}; document without scripts: channel created {Seen(plain)}, title {plainTitle}",
            ended.StartsWith("CefScriptChannelException", StringComparison.Ordinal) && plain is not null && plainTitle == "\"plain\"");

        // A Content Security Policy that forbids scripts: the page's own eval refused, evaluations of the channel not
        mark = log.Count;
        await run.NavigateAsync(CspPage);
        var cspScript = await log.WaitAsync(mark, e => e.Text == FromDocumentScript);
        var cspTitle = await EvaluateAsync(channel, run, "document.title");
        var pageEval = await EvaluateAsync(channel, run, "eval('6 * 7')");
        report.Check($"script-src 'none': document script {Seen(cspScript)}, title {cspTitle}, the page's eval() {pageEval}",
            cspScript is not null && cspTitle == "\"csp\"" && pageEval.Contains("EvalError", StringComparison.Ordinal));

        // An iframe without subframes: nothing from it
        mark = log.Count;
        await run.NavigateAsync(IframePage);
        await Task.Delay(TimeSpan.FromSeconds(1));
        var fromIframe = log.Since(mark).Count(e => !e.Main);
        report.Check($"iframe of a channel without subframes: {fromIframe} callbacks from it", fromIframe == 0);

        // A reload ends what still runs too, whether the frame object stays (OnContextReleased) or not (OnFrameDetached)
        running = Evaluate(channel, run, "new Promise(() => {})");
        mark = log.Count;
        run.Page.ResetLoad();
        run.Browser.Reload();
        await run.Page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
        ended = await EvaluateAsync(running);
        var reloaded = await log.WaitAsync(mark, e => e.Kind == "created" && e.Text == "frames");
        report.Check($"reload: the running script ended with {ended}; channel created again {Seen(reloaded)}",
            ended.StartsWith("CefScriptChannelException", StringComparison.Ordinal) && reloaded is not null);

        if (!options.NoCrash)
        {
            // A crash ends what still runs; the new render process gets the channel again
            running = Evaluate(channel, run, "new Promise(() => {})");
            run.Page.ResetTerminated();
            using (var frame = run.MainFrame)
            {
                frame.LoadUrl("chrome://crash");
            }

            var status = await run.Page.Terminated.WaitAsync(TimeSpan.FromSeconds(20));
            ended = await EvaluateAsync(running);
            mark = log.Count;
            await run.NavigateAsync(ScriptPage);
            var again = await log.WaitAsync(mark, e => e.Text == "{\"from\":\"page\"}");
            ping = await PingAsync(channel, run);
            report.Check($"crash ({status}): the running script ended with {ended}; after it: post {Seen(again)}, ping: {ping}",
                ended.StartsWith("CefScriptChannelException", StringComparison.Ordinal) && again is not null && ping.StartsWith("pong", StringComparison.Ordinal));
        }
    }

    private static async Task AllowedOriginsAsync(Options options, Report report)
    {
        // data: pages have an opaque origin: no list matches it
        var channel = new TestChannel { DocumentScript = DocumentScript, GlobalName = "smoke", AllowedOrigins = ["https://example.com"] };
        await using var run = await BrowserRun.StartAsync(options, channel, ScriptPage);
        var created = await channel.Log.WaitAsync(0, e => e.Kind == "created");
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        var fromPage = channel.Log.Since(0).Count(e => e.Kind is "message" or "query");
        var global = await EvaluateAsync(channel, run, "typeof smoke");
        var value = await EvaluateAsync(channel, run, "2 * 21");
        report.Check($"a data: page outside the allowed origins: channel created {Seen(created)}, {fromPage} calls from the page, " +
            $"typeof smoke = {global}, 2 * 21 = {value}", created is not null && fromPage == 0 && global == "\"undefined\"" && value == "42");
    }

    private static async Task SubframesAsync(Options options, Report report)
    {
        var channel = new TestChannel { GlobalName = "smoke", Subframes = true };
        try
        {
            await using var run = await BrowserRun.StartAsync(options, channel, IframePage);
            var main = await channel.Log.WaitAsync(0, e => e.Kind == "created" && e.Main);
            var sub = await channel.Log.WaitAsync(0, e => e.Kind == "created" && !e.Main);
            var message = await channel.Log.WaitAsync(0, e => !e.Main && e.Text == "{\"from\":\"iframe\"}");
            var title = sub?.Frame is { } frame ? await EvaluateAsync(channel.EvaluateAsync(frame, "document.title")) : "no frame";
            report.Check($"channel created in the main frame {Seen(main)} and in the iframe {Seen(sub)}, post from the iframe {Seen(message)}, its title {title}",
                main is not null && sub is not null && message is not null && title == "\"inner\"");
        }
        finally
        {
            channel.Log.DisposeFrames();
        }
    }

    /// <summary>
    /// Popups of window.open from clicks, which OnBeforePopup makes off-screen. The first keeps the opener's client, so
    /// that its handlers and its channel serve the popup too; the second gets a client of its own with the same channel.
    /// In each: the channel (created, the document script, an evaluation, a ping), no window, and closing; the client
    /// of the second is released after it closed, so the reference CefKit gave CEF with it is CEF's to release.
    /// </summary>
    private static async Task PopupChannelAsync(Options options, Report report)
    {
        var channel = new TestChannel { DocumentScript = DocumentScript, GlobalName = "smoke" };
        var requests = new List<CefPopupRequest>();
        SmokePage? ownPage = null;
        WeakReference? ownClient = null;
        await using var run = await BrowserRun.StartAsync(options, channel, OpenerPage);
        run.Page.AllowPopup = popup =>
        {
            popup.WindowInfo = CefWindowInfo.Offscreen();
            lock (requests)
            {
                requests.Add(popup);
                if (requests.Count == 2)
                {
                    var page = new SmokePage(options.Width, options.Height);
                    popup.Client = BrowserRun.CreateClient(page, channel);
                    ownClient = new WeakReference(popup.Client);
                    Volatile.Write(ref ownPage, page);
                }
            }

            return true;
        };

        // Input reaches a page once it has painted
        await WaitAsync(() => run.Page.Frames > 0);
        var mark = channel.Log.Count;
        Click(run.Browser, 100, 100);
        await WaitAsync(() => run.Page.OtherBrowsers.Count > 0);
        var kept = run.Page.OtherBrowsers.FirstOrDefault() ?? throw new TimeoutException("No popup with the opener's client in 5 s");
        var (state, ok) = await PopupStateAsync(channel, kept, mark);
        var closed = await CloseAsync(kept, () => run.Page.OtherBrowsersClosed > 0);
        var request = Request(requests, 0);
        report.Check($"popup {request?.PopupId} with the opener's client: {Describe(request)}; {state}; closed {closed}",
            IsWindowOpen(request) && ok && closed);

        mark = channel.Log.Count;
        Click(run.Browser, 100, 100);
        await WaitAsync(() => Volatile.Read(ref ownPage) is not null);
        var own = Volatile.Read(ref ownPage) ?? throw new TimeoutException("No second popup in 5 s");
        var browser = await own.Created.Task.WaitAsync(Timeout);
        (state, ok) = await PopupStateAsync(channel, browser, mark);
        await WaitAsync(() => own.Frames > 0);
        var frames = own.Frames;
        closed = await CloseAsync(browser, () => own.Closed.Task.IsCompleted);
        request = Request(requests, 1);

        // The request is a plain object that still holds the client
        request?.Client = null;
        var released = ownClient is not null && await ReleasedAsync(ownClient);
        report.Check($"popup {request?.PopupId} with a client of its own: {Describe(request)}; {state}, {frames} frames of its own page; closed {closed}, " +
            $"its client released: {released}", IsWindowOpen(request) && ok && frames > 0 && closed && released);
    }

    /// <summary>
    /// Whether the object goes away within 5 s of collections.
    /// </summary>
    private static async Task<bool> ReleasedAsync(WeakReference reference)
    {
        for (var i = 0; i < 50; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (!reference.IsAlive)
            {
                return true;
            }

            await Task.Delay(100);
        }

        return false;
    }

    /// <summary>
    /// The channel in a popup: created, the document script, an evaluation and a ping; its window handle, which is 0
    /// off-screen.
    /// </summary>
    private static async Task<(string State, bool Ok)> PopupStateAsync(TestChannel channel, CefBrowser popup, int mark)
    {
        var id = popup.Identifier;
        var created = await channel.Log.WaitAsync(mark, e => e.Kind == "created" && e.Browser == id);
        var fromScript = await channel.Log.WaitAsync(mark, e => e.Browser == id && e.Text == FromDocumentScript);
        string state, ping;
        using (var frame = popup.GetMainFrame() ?? throw new InvalidOperationException("The popup has no main frame"))
        {
            state = await EvaluateAsync(channel.EvaluateAsync(frame, "location.href + ' ' + (window.opener !== null) + ' ' + typeof smoke"));
            ping = await PingAsync(channel, frame);
        }

        nint window;
        using (var host = popup.GetHost())
        {
            window = host.WindowHandle;
        }

        return ($"window handle {window}, channel created {Seen(created)}, document script {Seen(fromScript)}, href, opener and typeof smoke: {state}, " +
            $"ping: {ping}", window == 0 && created is not null && fromScript is not null && state == "\"about:blank true object\"" &&
            ping.StartsWith("pong", StringComparison.Ordinal));
    }

    /// <summary>
    /// Closes a popup and disposes the reference; whether its OnBeforeClose came.
    /// </summary>
    private static async Task<bool> CloseAsync(CefBrowser popup, Func<bool> closed)
    {
        using (var host = popup.GetHost())
        {
            host.CloseBrowser(forceClose: true);
        }

        await WaitAsync(closed);
        popup.Dispose();
        return closed();
    }

    private static CefPopupRequest? Request(List<CefPopupRequest> requests, int index)
    {
        lock (requests)
        {
            return index < requests.Count ? requests[index] : null;
        }
    }

    /// <summary>
    /// The request of the opener page's window.open: about:blank in a 320 x 240 popup, from a click.
    /// </summary>
    private static bool IsWindowOpen(CefPopupRequest? request) =>
        request is { TargetUrl: "about:blank", Disposition: CefWindowOpenDisposition.NewPopup, UserGesture: true, Features: { Width: 320, Height: 240 } };

    private static string Describe(CefPopupRequest? request) => request is null ? "no request" :
        $"{request.TargetUrl}, {request.Disposition}, user gesture {request.UserGesture}, size {request.Features.Width}x{request.Features.Height}";

    private static async Task WaitAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < Timeout)
        {
            await Task.Delay(20);
        }
    }

    private static void Click(CefBrowser browser, int x, int y)
    {
        using var host = browser.GetHost();
        var at = new CefMouseEvent(x, y);
        host.SendMouseMoveEvent(at);
        host.SendMouseClickEvent(at, CefMouseButtonType.Left, mouseUp: false);
        host.SendMouseClickEvent(at, CefMouseButtonType.Left, mouseUp: true);
    }

    private static async Task PopupsAsync(Options options, Report report)
    {
        // Every OnBeforePopup used to keep a reference to the client: a closed browser never let its client go
        WeakReference client;
        int refused;
        await using (var run = await BrowserRun.StartAsync(options, new TestChannel(), PopupPage))
        {
            client = run.Client;

            // Input reaches a page once it has painted
            var painted = Stopwatch.StartNew();
            while (run.Page.Frames == 0 && painted.Elapsed < Timeout)
            {
                await Task.Delay(50);
            }

            using (var host = run.Browser.GetHost())
            {
                host.SetFocus(true);
                for (var i = 0; i < 2; i++)
                {
                    var at = new CefMouseEvent(100, 100);
                    host.SendMouseMoveEvent(at);
                    host.SendMouseClickEvent(at, CefMouseButtonType.Left, mouseUp: false);
                    host.SendMouseClickEvent(at, CefMouseButtonType.Left, mouseUp: true);
                }
            }

            var clock = Stopwatch.StartNew();
            while (run.Page.PopupsRefused < 2 && clock.Elapsed < Timeout)
            {
                await Task.Delay(50);
            }

            refused = run.Page.PopupsRefused;
        }

        var released = await ReleasedAsync(client);
        report.Check($"{refused} popups refused; after the browser closed its client was released: {released}", refused >= 2 && released);
    }

    private static Task<JsonElement> Evaluate(CefScriptChannel channel, BrowserRun run, string script)
    {
        using var frame = run.MainFrame;
        return channel.EvaluateAsync(frame, script);
    }

    private static Task<string> EvaluateAsync(CefScriptChannel channel, BrowserRun run, string script) => EvaluateAsync(Evaluate(channel, run, script));

    /// <summary>
    /// The JSON of a result, "undefined", or the type and message of its exception.
    /// </summary>
    private static async Task<string> EvaluateAsync(Task<JsonElement> evaluation)
    {
        try
        {
            var value = await evaluation.WaitAsync(Timeout);
            return value.ValueKind == JsonValueKind.Undefined ? "undefined" : value.GetRawText();
        }
        catch (Exception ex) when (ex is CefScriptException or CefScriptChannelException)
        {
            return $"{ex.GetType().Name}: {ex.Message}";
        }
        catch (TimeoutException)
        {
            return "no answer in 5 s";
        }
    }

    private static Task<string> PingAsync(CefScriptChannel channel, BrowserRun run)
    {
        using var frame = run.MainFrame;
        return PingAsync(channel, frame);
    }

    /// <summary>
    /// The frame is used before the first await only.
    /// </summary>
    private static async Task<string> PingAsync(CefScriptChannel channel, CefFrame frame)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            await channel.PingAsync(frame).WaitAsync(Timeout);
            return $"pong in {clock.ElapsedMilliseconds} ms";
        }
        catch (Exception ex) when (ex is CefScriptChannelException or TimeoutException)
        {
            return ex.GetType().Name;
        }
    }

    private static string Seen(Entry? entry) => entry is null ? "MISSING" : "seen";

    /// <summary>
    /// A callback of the channel: created (with the page's title; the frame of an iframe), message or query.
    /// </summary>
    private sealed record Entry(int Index, string Kind, string Text, bool Main, CefFrame? Frame, int Browser);

    /// <summary>
    /// The channel of a check: logs its callbacks and answers queries: "answer?" at once, "later" from another thread
    /// after 50 ms, anything else with a failure.
    /// </summary>
    private sealed class TestChannel : CefScriptChannel
    {
        public EventLog Log { get; } = new();

        protected override void OnChannelCreated(CefBrowser browser, CefFrame frame) =>
            Log.Add("created", BrowserRun.Describe(frame.Url), frame.IsMain, frame.IsMain ? null : frame.Clone(), browser.Identifier);

        protected override void OnMessage(CefBrowser browser, CefFrame frame, string json) => Log.Add("message", json, frame.IsMain, null, browser.Identifier);

        protected override void OnQuery(CefBrowser browser, CefFrame frame, string json, CefScriptQueryCallback callback)
        {
            Log.Add("query", json, frame.IsMain, null, browser.Identifier);
            switch (json)
            {
                case "\"answer?\"":
                    callback.Success("{\"value\":42}");
                    break;
                case "\"later\"":
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(50);
                        callback.Success("\"late\"");
                    });
                    break;
                default:
                    callback.Failure("no such thing");
                    break;
            }
        }
    }

    /// <summary>
    /// The callbacks of one channel, fed on the CEF UI thread.
    /// </summary>
    private sealed class EventLog
    {
        private readonly Lock _lock = new();
        private readonly List<Entry> _entries = [];
        private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _entries.Count;
                }
            }
        }

        public void Add(string kind, string text, bool main, CefFrame? frame, int browser)
        {
            Console.WriteLine($"    {kind} #{browser}{(main ? string.Empty : " (iframe)")}: {text}");
            TaskCompletionSource changed;
            lock (_lock)
            {
                _entries.Add(new Entry(_entries.Count, kind, text, main, frame, browser));
                changed = _changed;
                _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            changed.TrySetResult();
        }

        public List<Entry> Since(int index)
        {
            lock (_lock)
            {
                return _entries.Skip(index).ToList();
            }
        }

        /// <summary>
        /// The first entry from an index on that matches, or null after the timeout.
        /// </summary>
        public async Task<Entry?> WaitAsync(int from, Func<Entry, bool> match)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                Task changed;
                lock (_lock)
                {
                    var found = _entries.Skip(from).FirstOrDefault(match);
                    if (found is not null)
                    {
                        return found;
                    }

                    changed = _changed.Task;
                }

                var left = Timeout - clock.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    return null;
                }

                await Task.WhenAny(changed, Task.Delay(left));
            }
        }

        public void DisposeFrames()
        {
            lock (_lock)
            {
                foreach (var entry in _entries)
                {
                    entry.Frame?.Dispose();
                }
            }
        }
    }
}
