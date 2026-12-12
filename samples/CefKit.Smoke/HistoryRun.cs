using System.Diagnostics;

namespace CefKit.Smoke;

/// <summary>
/// The history of a browser (<see cref="CefBrowser.GoBack"/>, <see cref="CefBrowser.GoForward"/> and their flags) in two
/// off-screen browsers of its own, on data: pages. The first: two documents back and forth, a history.pushState from a
/// click in the page and a step back to the same document, then a page that adds an entry by a script on load, without
/// a user gesture, which GoBack and GoForward step over. The second starts on that page: CanGoBack is true there and
/// GoBack goes nowhere. Every step reports what came after it: changes of the loading state with their flags, load
/// starts and addresses of the main frame, and the flags of the browser at the end.
/// </summary>
internal static class HistoryRun
{
    private const string OnePage =
        "<!doctype html><title>one</title><body style=\"margin:0\">" +
        "<div style=\"position:fixed;inset:0\" onclick=\"if(!location.hash)history.pushState(null,'','#pushed')\"></div>";

    private const string TwoPage = "<!doctype html><title>two</title><p>two</p>";

    // Leads on by itself, as a page that sends / to /login on load does
    private const string TrapPage = "<!doctype html><title>trap</title><script>if(!location.hash)history.pushState(null,'','#trap')</script>";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // A step is over once its address came, the loading stopped and nothing else came for this long
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    public static async Task RunAsync(Options options, Report report)
    {
        report.Info("history:");
        await CheckAsync(report, () => StepsAsync(options, report));
        await CheckAsync(report, () => FirstEntryAddedAsync(options, report));
    }

    private static async Task CheckAsync(Report report, Func<Task> run)
    {
        try
        {
            await run();
        }
        catch (Exception ex)
        {
            report.Fail(ex.ToString());
        }
    }

    private static async Task StepsAsync(Options options, Report report)
    {
        string one = BrowserRun.Url(OnePage), two = BrowserRun.Url(TwoPage), trap = BrowserRun.Url(TrapPage);
        await using var run = await BrowserRun.StartAsync(options, null, OnePage);
        var browser = run.Browser;
        void Load(string url)
        {
            using var frame = run.MainFrame;
            frame.LoadUrl(url);
        }

        Expect(report, "created on one", await SettleAsync(run, 0, one), one, back: false, forward: false);
        Expect(report, "LoadUrl(two)", await StepAsync(run, () => Load(two), two), two, back: true, forward: false);
        Expect(report, "GoBack()", await StepAsync(run, browser.GoBack, one), one, back: false, forward: true);
        Expect(report, "GoForward()", await StepAsync(run, browser.GoForward, two), two, back: true, forward: false);
        run.Page.ResetFrames();
        Expect(report, "GoBack()", await StepAsync(run, browser.GoBack, one), one, back: false, forward: true);

        // A same-document entry with a user gesture: a click in the page calls history.pushState, so one stays an entry
        // to go back to
        await WaitPaintedAsync(run.Page);
        var seen = await StepAsync(run, () => Click(browser), one + "#pushed");
        report.Check($"pushState from a click: {seen}", seen.Address == one + "#pushed" && !seen.NewDocument);
        seen = await StepAsync(run, browser.GoBack, one);
        report.Check($"GoBack() to the same document: {seen}", seen.Address == one && !seen.NewDocument);

        // An entry the page adds without a user gesture: the entry it leaves is skipped by GoBack and GoForward
        Expect(report, "LoadUrl(trap), which adds #trap on load", await StepAsync(run, () => Load(trap), trap + "#trap"), trap + "#trap",
            back: true, forward: false);
        Expect(report, "GoBack() over trap", await StepAsync(run, browser.GoBack, one), one, back: false, forward: true);
        seen = await StepAsync(run, browser.GoForward, trap + "#trap");
        report.Check($"GoForward() over trap: {seen}",
            seen.Address == trap + "#trap" && seen.NewDocument && !seen.Events.Any(e => e.Kind == "address" && e.Url == trap));
    }

    /// <summary>
    /// A first entry that the page left without a user gesture: nothing to go back to, whatever CanGoBack says.
    /// </summary>
    private static async Task FirstEntryAddedAsync(Options options, Report report)
    {
        var trap = BrowserRun.Url(TrapPage) + "#trap";
        await using var run = await BrowserRun.StartAsync(options, null, TrapPage);
        var seen = await SettleAsync(run, 0, trap);
        var mark = run.Page.History.Mark();
        run.Browser.GoBack();
        await Task.Delay(TimeSpan.FromSeconds(1));
        var after = run.Page.History.Since(mark);
        report.Check($"created on trap: {seen}; then GoBack(): {(after.Count == 0 ? "nothing in 1 s" : string.Join(", ", after))}",
            seen.Address == trap && seen.CanGoBack && !after.Any(e => e.Kind is "start" or "address"));
    }

    /// <summary>
    /// A step to another document: a load start, the address, the loading stopped, and the flags of the last state
    /// change and of the browser as expected.
    /// </summary>
    private static void Expect(Report report, string name, StepSeen seen, string address, bool back, bool forward)
    {
        var state = seen.LastState;
        report.Check($"{name}: {seen}",
            seen.Address == address && seen.NewDocument && state is { IsLoading: false } && (state.CanGoBack, state.CanGoForward) == (back, forward) &&
            (seen.CanGoBack, seen.CanGoForward) == (back, forward));
    }

    private static async Task<StepSeen> StepAsync(BrowserRun run, Action step, string address)
    {
        var mark = run.Page.History.Mark();
        step();
        return await SettleAsync(run, mark, address);
    }

    /// <summary>
    /// What came since the mark once the address came, the loading stopped and nothing else came for a while (or the
    /// timeout passed), with the flags of the browser then.
    /// </summary>
    private static async Task<StepSeen> SettleAsync(BrowserRun run, int mark, string address)
    {
        var clock = Stopwatch.StartNew();
        var count = -1;
        var changed = TimeSpan.Zero;
        while (clock.Elapsed < Timeout)
        {
            var events = run.Page.History.Since(mark);
            if (events.Count != count)
            {
                (count, changed) = (events.Count, clock.Elapsed);
            }

            var arrived = events.Any(e => e.Kind == "address" && e.Url == address);
            var stopped = events.LastOrDefault(e => e.Kind == "state") is not { IsLoading: true };
            if (arrived && stopped && clock.Elapsed - changed >= Quiet)
            {
                break;
            }

            await Task.Delay(20);
        }

        return new StepSeen(run.Page.History.Since(mark), run.Browser.CanGoBack, run.Browser.CanGoForward);
    }

    /// <summary>
    /// Input reaches a page once it has painted.
    /// </summary>
    private static async Task WaitPaintedAsync(SmokePage page)
    {
        var clock = Stopwatch.StartNew();
        while (page.Frames == 0 && clock.Elapsed < Timeout)
        {
            await Task.Delay(20);
        }
    }

    private static void Click(CefBrowser browser)
    {
        using var host = browser.GetHost();
        var at = new CefMouseEvent(100, 100);
        host.SendMouseMoveEvent(at);
        host.SendMouseClickEvent(at, CefMouseButtonType.Left, mouseUp: false);
        host.SendMouseClickEvent(at, CefMouseButtonType.Left, mouseUp: true);
    }

    /// <summary>
    /// What came after a step, and CanGoBack and CanGoForward of the browser at its end.
    /// </summary>
    private sealed record StepSeen(List<NavigationSeen> Events, bool CanGoBack, bool CanGoForward)
    {
        public bool NewDocument => Events.Any(e => e.Kind == "start");

        public string? Address => Events.LastOrDefault(e => e.Kind == "address")?.Url;

        public NavigationSeen? LastState => Events.LastOrDefault(e => e.Kind == "state");

        public override string ToString() =>
            $"{(Events.Count == 0 ? "nothing" : string.Join(", ", Events))}; " +
            $"CanGoBack {NavigationSeen.Flag(CanGoBack)}, CanGoForward {NavigationSeen.Flag(CanGoForward)}";
    }
}

/// <summary>
/// A navigation event: a change of the loading state ("state", with its flags), a load start of the main frame
/// ("start") or an address change ("address").
/// </summary>
internal sealed record NavigationSeen(string Kind, string Url, bool IsLoading = false, bool CanGoBack = false, bool CanGoForward = false)
{
    public override string ToString() => Kind switch
    {
        "state" => $"{(IsLoading ? "loading" : "stopped")} (back {Flag(CanGoBack)}, forward {Flag(CanGoForward)})",
        "start" => $"load start {BrowserRun.Describe(Url)}",
        _ => $"address {BrowserRun.Describe(Url)}",
    };

    public static string Flag(bool value) => value ? "true" : "false";
}

/// <summary>
/// The navigation of a browser as its handlers saw it, in the order of arrival.
/// </summary>
internal sealed class HistoryEvents
{
    private readonly Lock _lock = new();
    private readonly List<NavigationSeen> _events = [];

    public int Mark()
    {
        lock (_lock)
        {
            return _events.Count;
        }
    }

    public List<NavigationSeen> Since(int mark)
    {
        lock (_lock)
        {
            return _events.Skip(mark).ToList();
        }
    }

    public void OnLoadingState(bool isLoading, bool canGoBack, bool canGoForward) => Add(new("state", string.Empty, isLoading, canGoBack, canGoForward));

    public void OnLoadStart(string url) => Add(new("start", url));

    public void OnAddress(string url) => Add(new("address", url));

    private void Add(NavigationSeen item)
    {
        lock (_lock)
        {
            _events.Add(item);
        }
    }
}
