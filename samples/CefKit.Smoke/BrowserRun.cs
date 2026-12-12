namespace CefKit.Smoke;

/// <summary>
/// An off-screen browser of a check with its own client and request context, closed on dispose; its pages are data:
/// URLs.
/// </summary>
internal sealed class BrowserRun : IAsyncDisposable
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

    /// <summary>
    /// The browser on a page, loaded; with the channel when one is given.
    /// </summary>
    public static async Task<BrowserRun> StartAsync(Options options, CefScriptChannel? channel, string html)
    {
        var page = new SmokePage(options.Width, options.Height);
        var client = CreateBrowser(page, channel, html);
        var browser = await page.Created.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
        return new BrowserRun(page, browser, client);
    }

    public static string Url(string html) => "data:text/html;charset=utf-8," + Uri.EscapeDataString(html);

    /// <summary>
    /// A data: URL by the title of its page, with its fragment.
    /// </summary>
    public static string Describe(string url)
    {
        if (!url.StartsWith("data:", StringComparison.Ordinal))
        {
            return url;
        }

        // The page is escaped: the first # starts the fragment
        var hash = url.IndexOf('#', StringComparison.Ordinal);
        var html = Uri.UnescapeDataString(hash < 0 ? url : url[..hash]);
        var start = html.IndexOf("<title>", StringComparison.Ordinal);
        var end = html.IndexOf("</title>", StringComparison.Ordinal);
        return (start >= 0 && end > start ? html[(start + 7)..end] : "data:") + (hash < 0 ? string.Empty : url[hash..]);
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
    /// A client with the handlers of a page and, when given, a channel: of a browser of a check, or of a popup.
    /// </summary>
    public static CefClient CreateClient(SmokePage page, CefScriptChannel? channel) => new()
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

    /// <summary>
    /// Creates the browser with a client that only CEF keeps: the caller gets a weak reference to it.
    /// </summary>
    private static WeakReference CreateBrowser(SmokePage page, CefScriptChannel? channel, string html)
    {
        var client = CreateClient(page, channel);
        using var context = CefRequestContext.CreateContext(new CefRequestContextSettings());
        if (!CefBrowserHost.CreateBrowser(CefWindowInfo.Offscreen(), client, Url(html), new CefBrowserSettings { WindowlessFrameRate = 30 }, context))
        {
            throw new InvalidOperationException("CreateBrowser returned false");
        }

        return new WeakReference(client);
    }
}
