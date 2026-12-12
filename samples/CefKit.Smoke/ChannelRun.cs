using System.Diagnostics;
using System.Text.Json;

namespace CefKit.Smoke;

/// <summary>
/// The JavaScript channel without DevTools (<see cref="CefScriptChannel"/>), run with --channel instead of the regular
/// checks, in four browsers. The first has a document script and a global name: post, query and onmessage of the
/// page, evaluations, a ping, a navigation and a crashed render process while a script still runs, documents without
/// scripts, with a Content Security Policy that forbids scripts, and with an iframe the channel does not cover. The
/// second allows only an origin that its data: pages do not have; the third covers subframes; the fourth refuses
/// popups and must let its client go after it closes.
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

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static async Task RunAsync(Options options, Report report)
    {
        await CheckAsync(report, "channel with a document script and a global name", () => MainChannelAsync(options, report));
        await CheckAsync(report, "channel with allowed origins", () => AllowedOriginsAsync(options, report));
        await CheckAsync(report, "channel with subframes", () => SubframesAsync(options, report));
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

        var released = false;
        for (var i = 0; i < 50 && !released; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            released = !client.IsAlive;
            if (!released)
            {
                await Task.Delay(100);
            }
        }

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

    private static async Task<string> PingAsync(CefScriptChannel channel, BrowserRun run)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            Task ping;
            using (var frame = run.MainFrame)
            {
                ping = channel.PingAsync(frame);
            }

            await ping.WaitAsync(Timeout);
            return $"pong in {clock.ElapsedMilliseconds} ms";
        }
        catch (Exception ex) when (ex is CefScriptChannelException or TimeoutException)
        {
            return ex.GetType().Name;
        }
    }

    private static string Url(string html) => "data:text/html;charset=utf-8," + Uri.EscapeDataString(html);

    private static string Seen(Entry? entry) => entry is null ? "MISSING" : "seen";

    /// <summary>
    /// A data: URL by the title of its page.
    /// </summary>
    private static string Describe(string url)
    {
        if (!url.StartsWith("data:", StringComparison.Ordinal))
        {
            return url;
        }

        var html = Uri.UnescapeDataString(url);
        var start = html.IndexOf("<title>", StringComparison.Ordinal);
        var end = html.IndexOf("</title>", StringComparison.Ordinal);
        return start >= 0 && end > start ? html[(start + 7)..end] : "data:";
    }

    /// <summary>
    /// A callback of the channel: created (with the page's title; the frame of an iframe), message or query.
    /// </summary>
    private sealed record Entry(int Index, string Kind, string Text, bool Main, CefFrame? Frame);

    /// <summary>
    /// The channel of a check: logs its callbacks and answers queries: "answer?" at once, "later" from another thread
    /// after 50 ms, anything else with a failure.
    /// </summary>
    private sealed class TestChannel : CefScriptChannel
    {
        public EventLog Log { get; } = new();

        protected override void OnChannelCreated(CefBrowser browser, CefFrame frame) =>
            Log.Add("created", Describe(frame.Url), frame.IsMain, frame.IsMain ? null : frame.Clone());

        protected override void OnMessage(CefBrowser browser, CefFrame frame, string json) => Log.Add("message", json, frame.IsMain, null);

        protected override void OnQuery(CefBrowser browser, CefFrame frame, string json, CefScriptQueryCallback callback)
        {
            Log.Add("query", json, frame.IsMain, null);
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

        public void Add(string kind, string text, bool main, CefFrame? frame)
        {
            Console.WriteLine($"    {kind}{(main ? string.Empty : " (iframe)")}: {text}");
            TaskCompletionSource changed;
            lock (_lock)
            {
                _entries.Add(new Entry(_entries.Count, kind, text, main, frame));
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

    /// <summary>
    /// An off-screen browser of a check with its own client and request context, closed on dispose.
    /// </summary>
    private sealed class BrowserRun : IAsyncDisposable
    {
        private BrowserRun(SmokePage page, CefBrowser browser, WeakReference client)
        {
            Page = page;
            Browser = browser;
            Client = client;
        }

        public SmokePage Page { get; }

        public CefBrowser Browser { get; }

        /// <summary>
        /// The client, without keeping it alive.
        /// </summary>
        public WeakReference Client { get; }

        public CefFrame MainFrame => Browser.GetMainFrame() ?? throw new InvalidOperationException("The browser has no main frame");

        public static async Task<BrowserRun> StartAsync(Options options, CefScriptChannel channel, string html)
        {
            var page = new SmokePage(options.Width, options.Height);
            var client = CreateBrowser(page, channel, html);
            var browser = await page.Created.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
            return new BrowserRun(page, browser, client);
        }

        public async Task NavigateAsync(string html)
        {
            Page.ResetLoad();
            using (var frame = MainFrame)
            {
                frame.LoadUrl(Url(html));
            }

            await Page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
        }

        public async ValueTask DisposeAsync()
        {
            using (var host = Browser.GetHost())
            {
                host.CloseBrowser(forceClose: true);
            }

            await Page.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Browser.Dispose();
        }

        /// <summary>
        /// Creates the browser with a client that only CEF keeps: the caller gets a weak reference to it.
        /// </summary>
        private static WeakReference CreateBrowser(SmokePage page, CefScriptChannel channel, string html)
        {
            var client = new CefClient
            {
                LifeSpanHandler = page.LifeSpan,
                LoadHandler = page.Load,
                DisplayHandler = page.Display,
                RenderHandler = page.Render,
                RequestHandler = page.Requests,
                JsDialogHandler = new SilentDialogs(),
                FocusHandler = new NoFocus(),
                ScriptChannel = channel,
            };
            using var context = CefRequestContext.CreateContext(new CefRequestContextSettings());
            if (!CefBrowserHost.CreateBrowser(CefWindowInfo.Offscreen(), client, Url(html), new CefBrowserSettings { WindowlessFrameRate = 30 }, context))
            {
                throw new InvalidOperationException("CreateBrowser returned false");
            }

            return new WeakReference(client);
        }
    }
}
