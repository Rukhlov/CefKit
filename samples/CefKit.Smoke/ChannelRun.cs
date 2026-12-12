using System.Diagnostics;
using System.Globalization;
using CefKit.Channel;

namespace CefKit.Smoke;

/// <summary>
/// Prototype of the JavaScript channel without DevTools (ROADMAP item 9), run with --channel instead of the regular
/// checks. CefKit's code in the render process gives the main frame of a browser that asks for it (extra_info) a
/// native function, cefkitPost(text), whose calls come back as process messages; a ping is answered without V8.
/// Two browsers: one forces a V8 context for every document, the other leaves that to Chromium.
/// </summary>
internal static class ChannelRun
{
    /// <summary>
    /// Calls the function while the page parses: a text, a garbage collection inside the V8 callback, and the
    /// value the first call returned.
    /// </summary>
    private const string ScriptPage =
        "<!doctype html><title>script</title><script>const r=cefkitPost('hello');cefkitPost('gc');cefkitPost('returned:'+r);</script>";

    private const string PlainPage = "<!doctype html><title>plain</title><p>No scripts on this page.</p>";

    private static readonly TimeSpan MessageTimeout = TimeSpan.FromSeconds(5);

    public static async Task RunAsync(Options options, Report report)
    {
        report.Info("channel, a V8 context forced for every document:");
        await RunBrowserAsync(options, report, forceContext: true);
        report.Info("channel, V8 contexts as Chromium creates them:");
        await RunBrowserAsync(options, report, forceContext: false);
    }

    private static async Task RunBrowserAsync(Options options, Report report, bool forceContext)
    {
        var page = new SmokePage(options.Width, options.Height);
        var log = new ChannelLog();
        var client = new CefClient
        {
            LifeSpanHandler = page.LifeSpan,
            LoadHandler = page.Load,
            DisplayHandler = page.Display,
            RenderHandler = page.Render,
            RequestHandler = page.Requests,
            JsDialogHandler = new SilentDialogs(),
            FocusHandler = new NoFocus(),
            ChannelMessage = log.Add,
        };

        CefBrowser? browser = null;
        try
        {
            using var context = CefRequestContext.CreateContext(new CefRequestContextSettings());
            using var extraInfo = ChannelPrototype.ExtraInfo(forceContext);
            var clock = Stopwatch.StartNew();
            if (!CefBrowserHost.CreateBrowser(CefWindowInfo.Offscreen(), client, Url(ScriptPage), new CefBrowserSettings { WindowlessFrameRate = 30 },
                context, extraInfo))
            {
                throw new InvalidOperationException("CreateBrowser returned false");
            }

            browser = await page.Created.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
            report.Step("page with a script loaded", clock);
            await CheckScriptPageAsync(report, log, 0, "first document");
            await CheckPingAsync(report, browser, log, 1);

            // A document without scripts: CEF's comment says a V8 context may never be created for it
            var mark = log.Count;
            await NavigateAsync(page, browser, Url(PlainPage));
            var plain = await log.WaitAsync(mark, e => e.Name == ChannelPrototype.ContextMessage && IsPage(e.Args[0], PlainPage), TimeSpan.FromSeconds(3));
            if (forceContext)
            {
                report.Check($"document without scripts: function installed ({Describe(plain)})", plain is not null && plain.Args[1] == "1");
            }
            else
            {
                // CEF's comment says a context may never be created for a frame without JavaScript; whether Chromium
                // creates one anyway is what this reports
                report.Info($"document without scripts: {(plain is null ? "no V8 context within 3 s" : $"Chromium created a V8 context anyway ({Describe(plain)})")}");
            }

            mark = log.Count;
            if (forceContext && !options.NoCrash)
            {
                // A new render process after a crash gets the extra_info again
                clock.Restart();
                page.ResetTerminated();
                using (var frame = browser.GetMainFrame())
                {
                    frame?.LoadUrl("chrome://crash");
                }

                var status = await page.Terminated.WaitAsync(TimeSpan.FromSeconds(20));
                report.Step($"render process terminated ({status})", clock);
                mark = log.Count;
                await NavigateAsync(page, browser, Url(ScriptPage));
                await CheckScriptPageAsync(report, log, mark, "after the crash");
                await CheckPingAsync(report, browser, log, 2);
            }
            else
            {
                await NavigateAsync(page, browser, Url(ScriptPage));
                await CheckScriptPageAsync(report, log, mark, "back to the page with a script");
            }

            clock.Restart();
            using (var host = browser.GetHost())
            {
                host.CloseBrowser(forceClose: true);
            }

            await page.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            report.Step("browser closed", clock);
        }
        catch (Exception ex)
        {
            report.Fail(ex.ToString());
        }
        finally
        {
            browser?.Dispose();
        }
    }

    private static async Task NavigateAsync(SmokePage page, CefBrowser browser, string url)
    {
        page.ResetLoad();
        using (var frame = browser.GetMainFrame())
        {
            frame?.LoadUrl(url);
        }

        await page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
    }

    private static async Task CheckScriptPageAsync(Report report, ChannelLog log, int mark, string what)
    {
        var context = await log.WaitAsync(mark, e => e.Name == ChannelPrototype.ContextMessage && IsPage(e.Args[0], ScriptPage), MessageTimeout);
        var hello = await log.WaitAsync(mark, e => e.Name == ChannelPrototype.PostMessage && e.Args[0] == "hello", MessageTimeout);
        var gc = await log.WaitAsync(mark, e => e.Name == ChannelPrototype.PostMessage && e.Args[0] == "gc", MessageTimeout);
        var returned = await log.WaitAsync(mark, e => e.Name == ChannelPrototype.PostMessage && e.Args[0] == "returned:ok", MessageTimeout);
        report.Check($"{what}: context ({Describe(context)}), calls: hello {Seen(hello)}, gc {Seen(gc)}, return value {Seen(returned)}",
            context is not null && hello is not null && gc is not null && returned is not null);
    }

    private static async Task CheckPingAsync(Report report, CefBrowser browser, ChannelLog log, int id)
    {
        var mark = log.Count;
        var clock = Stopwatch.StartNew();
        var sent = await CefRuntime.InvokeAsync(CefThreadId.UI, () =>
        {
            using var frame = browser.GetMainFrame();
            if (frame is not null)
            {
                ChannelPrototype.Ping(frame, id);
            }

            return frame is not null;
        });
        var text = id.ToString(CultureInfo.InvariantCulture);
        var pong = sent ? await log.WaitAsync(mark, e => e.Name == ChannelPrototype.PongMessage && e.Args[0] == text, MessageTimeout) : null;
        report.Check($"ping {id}: {(pong is null ? "no pong" : $"pong in {clock.ElapsedMilliseconds} ms")}", pong is not null);
    }

    private static string Url(string html) => "data:text/html;charset=utf-8," + Uri.EscapeDataString(html);

    private static bool IsPage(string url, string html) => Uri.UnescapeDataString(url).Contains(html, StringComparison.Ordinal);

    private static string Seen(ChannelEntry? entry) => entry is null ? "missing" : "seen";

    private static string Describe(ChannelEntry? entry) =>
        entry is null ? "none" : $"{(entry.Args.Length > 1 && entry.Args[1] == "1" ? "forced" : "by Chromium")}, frame {entry.FrameId}";

    /// <summary>
    /// A message of the render process side, as the browser side received it.
    /// </summary>
    private sealed record ChannelEntry(string Name, string[] Args, string FrameId);

    /// <summary>
    /// The messages of one browser, fed on the CEF UI thread.
    /// </summary>
    private sealed class ChannelLog
    {
        private readonly Lock _lock = new();
        private readonly List<ChannelEntry> _entries = [];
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

        public void Add(CefBrowser browser, CefFrame frame, string name, string[] args)
        {
            var entry = new ChannelEntry(name, args, frame.Identifier);
            Console.WriteLine($"    {name} [{string.Join(", ", args.Select(Short))}] frame {entry.FrameId}");
            TaskCompletionSource changed;
            lock (_lock)
            {
                _entries.Add(entry);
                changed = _changed;
                _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            changed.TrySetResult();
        }

        /// <summary>
        /// The first message from an index on that matches, or null after the timeout.
        /// </summary>
        public async Task<ChannelEntry?> WaitAsync(int from, Func<ChannelEntry, bool> match, TimeSpan timeout)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                Task changed;
                lock (_lock)
                {
                    for (var i = from; i < _entries.Count; i++)
                    {
                        if (match(_entries[i]))
                        {
                            return _entries[i];
                        }
                    }

                    changed = _changed.Task;
                }

                var left = timeout - clock.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    return null;
                }

                await Task.WhenAny(changed, Task.Delay(left));
            }
        }

        /// <summary>
        /// A data: URL by the title of its page.
        /// </summary>
        private static string Short(string text)
        {
            if (!text.StartsWith("data:", StringComparison.Ordinal))
            {
                return text;
            }

            var html = Uri.UnescapeDataString(text);
            var start = html.IndexOf("<title>", StringComparison.Ordinal);
            var end = html.IndexOf("</title>", StringComparison.Ordinal);
            return start >= 0 && end > start ? $"data: {html[(start + 7)..end]}" : "data:";
        }
    }
}
