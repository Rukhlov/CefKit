using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace CefKit.Smoke;

/// <summary>
/// The windowed check (Windows): a browser in a child window of a test window, as an embedder that shows pages in
/// windows of its own has it: Alloy style, the browser window disabled (WS_DISABLED: the mouse goes to the parent)
/// and never activated (WS_EX_NOACTIVATE). Frames of the page (requestAnimationFrame) and, where the screen can be
/// read, its pixels; a new size of the parent; a render process crash and a kill from outside, each with a reload;
/// closing through DoClose with the parent kept. All along CEF must not activate the parent or close it, and no window
/// of another process may lose the foreground to us for good (<see cref="TestWindow"/> hands it back). The GPU process
/// must not fail either: CEF would go on without GPU after three tries, so only its log tells. Window coordinates are
/// physical pixels: the application manifest declares per-monitor (v2) DPI awareness.
/// </summary>
internal static class WindowedRun
{
    // Frames of any page: one more on every requestAnimationFrame
    private const string FrameCounter =
        "(() => { if (!window.__cefkitFrames) { window.__cefkitFrames = 1; (function t() { window.__cefkitFrames++; requestAnimationFrame(t); })(); } " +
        "return window.__cefkitFrames; })()";

    private const string PhysicalSize = "Math.round(innerWidth * devicePixelRatio) + 'x' + Math.round(innerHeight * devicePixelRatio)";

    private static readonly TimeSpan EvaluateTimeout = TimeSpan.FromSeconds(10);

    public static async Task RunAsync(Options options, Report report, string? logFile)
    {
        var subprocess = options.SelfSubprocess ? Environment.ProcessPath! : "cefkit-helper";
        var foregroundAtStart = TestWindow.DescribeForeground();
        using var window = TestWindow.Create(40, 40, options.Width, options.Height, subprocess);
        report.Info($"test window {window.Handle:X} at 40,40, {options.Width}x{options.Height}; foreground at start: {foregroundAtStart}");

        var page = new SmokePage(options.Width, options.Height, windowed: true);
        var client = new CefClient
        {
            LifeSpanHandler = page.LifeSpan,
            LoadHandler = page.Load,
            DisplayHandler = page.Display,
            RequestHandler = page.Requests,
            JsDialogHandler = new SilentDialogs(),
            FocusHandler = new NoFocus(),
        };

        CefBrowser? browser = null;
        CefDevToolsClient? devTools = null;
        try
        {
            using var context = CefRequestContext.CreateContext(new CefRequestContextSettings());
            var clock = Stopwatch.StartNew();
            window.Phase = "create";
            var info = CefWindowInfo.Child(window.Handle, new CefRect(0, 0, options.Width, options.Height));
            info.WindowsStyle |= Win32.WsDisabled;
            info.WindowsExStyle |= Win32.WsExNoActivate;
            info.RuntimeStyle = CefRuntimeStyle.Alloy;
            if (!CefBrowserHost.CreateBrowser(info, client, options.Url, new CefBrowserSettings(), context))
            {
                throw new InvalidOperationException("CreateBrowser returned false");
            }

            browser = await page.Created.Task.WaitAsync(TimeSpan.FromSeconds(15));
            report.Step("browser created", clock);
            CheckBrowserWindow(report, window, page.BrowserWindow, options.Width, options.Height);
            await page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
            report.Step("page loaded", clock);

            // Frames and size as the page sees them: JavaScript through DevTools
            window.Phase = "frames";
            devTools = await CefDevToolsClient.CreateAsync(browser);
            var size = await EvaluateStringAsync(devTools, PhysicalSize);
            var fps = await MeasureFramesAsync(devTools, options.Seconds);
            report.Check($"page {size} physical pixels, {fps:F1} fps (requestAnimationFrame)", Matches(size, options.Width, options.Height) && fps >= 10);
            if (options.AnimatedPageShown)
            {
                await CheckPixelsAsync(report, devTools, page.BrowserWindow);
            }

            // A new size of the parent: its WM_SIZE resizes the browser window, the page follows
            window.Phase = "resize";
            var (width, height) = (options.Width * 3 / 4, options.Height * 3 / 4);
            clock.Restart();
            await window.ResizeAsync(width, height);
            size = await WaitForSizeAsync(devTools, width, height, TimeSpan.FromSeconds(5));
            var resizeMs = clock.ElapsedMilliseconds;
            Win32.GetClientRect(page.BrowserWindow, out var bounds);
            report.Check($"resized to {width}x{height} in {resizeMs} ms: page {size}, browser window {bounds.Width}x{bounds.Height}",
                Matches(size, width, height) && bounds.Width == width && bounds.Height == height);

            if (!options.NoCrash)
            {
                // The two ways a render process dies: it crashes, or something kills it
                window.Phase = "crash";
                await RenderProcessDeathAsync(report, page, browser, devTools, options.Url, "crash", b =>
                {
                    using var frame = b.GetMainFrame();
                    frame?.LoadUrl("chrome://crash");
                    return "chrome://crash";
                });

                window.Phase = "kill";
                await RenderProcessDeathAsync(report, page, browser, devTools, options.Url, "kill", _ =>
                    $"{RenderProcesses.Kill(subprocess)} render process(es) killed");
            }

            report.Info(Processes.Describe(subprocess));

            // Closing: DoClose destroys the browser window, the parent stays
            window.Phase = "close";
            devTools.Dispose();
            devTools = null;
            clock.Restart();
            using (var host = browser.GetHost())
            {
                host.CloseBrowser(forceClose: true);
            }

            await page.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            report.Step("browser closed", clock);

            // OnBeforeClose comes while the browser window is being destroyed: look once the UI thread is done with it
            var destroyed = await CefRuntime.InvokeAsync(CefThreadId.UI, () => !Win32.IsWindow(page.BrowserWindow));
            report.Check($"closed through DoClose: browser window destroyed {destroyed}, test window kept {Win32.IsWindow(window.Handle)}",
                page.DestroyedWindow == page.BrowserWindow && destroyed && Win32.IsWindow(window.Handle));
        }
        catch (Exception ex)
        {
            report.Fail(ex.ToString());
        }
        finally
        {
            devTools?.Dispose();
            browser?.Dispose();
        }

        var activations = window.Activations;
        report.Check($"test window activations: {(activations.Count == 0 ? "none" : string.Join(", ", activations))}", activations.Count == 0);
        report.Check($"test window closed by CEF (WM_CLOSE): {(window.CloseReceived ? "yes" : "no")}", !window.CloseReceived);

        // Taking the foreground is Chromium's (see TestWindow); the check is that the guard gives it back
        var takes = window.ForegroundTakes;
        foreach (var take in takes)
        {
            report.Info($"foreground taken in phase '{take.Phase}' by window {take.Window}: " +
                (take.HandedBack ? "handed back" : take.FromOther ? "NOT handed back" : "no other window had it"));
        }

        var kept = takes.Where(t => t.FromOther && !t.HandedBack).Select(t => t.Phase).ToList();
        report.Check($"foreground kept from another process: {(kept.Count == 0 ? "never" : string.Join(", ", kept))}", kept.Count == 0);

        var gpuCrashes = CountLogLines(logFile, "GPU process exited unexpectedly");
        report.Check($"GPU process crashes in the CEF log: {gpuCrashes}", gpuCrashes == 0);
    }

    /// <summary>
    /// Lines of the CEF log (still being written) with the given text.
    /// </summary>
    private static int CountLogLines(string? logFile, string text)
    {
        if (logFile is null || !File.Exists(logFile))
        {
            return 0;
        }

        using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var count = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.Contains(text, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// The browser window: a child of the test window with the requested styles and bounds.
    /// </summary>
    private static void CheckBrowserWindow(Report report, TestWindow window, nint hwnd, int width, int height)
    {
        var style = (uint)Win32.GetWindowLongPtrW(hwnd, Win32.GwlStyle);
        var exStyle = (uint)Win32.GetWindowLongPtrW(hwnd, Win32.GwlExStyle);
        var child = hwnd != 0 && Win32.GetParent(hwnd) == window.Handle;
        var disabled = (style & Win32.WsDisabled) != 0;
        var noActivate = (exStyle & Win32.WsExNoActivate) != 0;
        Win32.GetClientRect(hwnd, out var client);
        report.Check($"browser window {hwnd:X}: child of the test window {child}, WS_DISABLED {disabled}, WS_EX_NOACTIVATE {noActivate}, " +
            $"{client.Width}x{client.Height}", child && disabled && noActivate && client.Width == width && client.Height == height);
    }

    /// <summary>
    /// A render process dies: CEF reports it, a new navigation starts a new one and the page paints again.
    /// </summary>
    private static async Task RenderProcessDeathAsync(Report report, SmokePage page, CefBrowser browser, CefDevToolsClient devTools, string url, string name,
        Func<CefBrowser, string> kill)
    {
        var clock = Stopwatch.StartNew();
        page.ResetTerminated();
        page.ResetLoad();
        var what = kill(browser);
        var status = await page.Terminated.WaitAsync(TimeSpan.FromSeconds(20));
        report.Step($"{name}: {what}, render process terminated ({status})", clock);

        clock.Restart();
        page.ResetLoad();
        using (var frame = browser.GetMainFrame())
        {
            frame?.LoadUrl(url);
        }

        await page.WaitLoadedAsync(TimeSpan.FromSeconds(15));
        var reloadMs = clock.ElapsedMilliseconds;
        var fps = await MeasureFramesAsync(devTools, 1);
        report.Check($"{name}: reloaded in {reloadMs} ms, {fps:F1} fps after reload", fps >= 10);
    }

    /// <summary>
    /// Frames per second of the page over the given time.
    /// </summary>
    private static async Task<double> MeasureFramesAsync(CefDevToolsClient devTools, double seconds)
    {
        var first = (await devTools.EvaluateAsync(FrameCounter).WaitAsync(EvaluateTimeout)).GetDouble();
        var clock = Stopwatch.StartNew();
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var second = (await devTools.EvaluateAsync(FrameCounter).WaitAsync(EvaluateTimeout)).GetDouble();
        return (second - first) / clock.Elapsed.TotalSeconds;
    }

    private static async Task<string> EvaluateStringAsync(CefDevToolsClient devTools, string expression) =>
        (await devTools.EvaluateAsync(expression).WaitAsync(EvaluateTimeout)).GetString() ?? string.Empty;

    private static async Task<string> WaitForSizeAsync(CefDevToolsClient devTools, int width, int height, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        var size = string.Empty;
        while (clock.Elapsed < timeout)
        {
            size = await EvaluateStringAsync(devTools, PhysicalSize);
            if (Matches(size, width, height))
            {
                break;
            }

            await Task.Delay(50);
        }

        return size;
    }

    /// <summary>
    /// "WxH" of the page in physical pixels is the expected size; CSS pixels times a fractional scale may be one off.
    /// </summary>
    private static bool Matches(string size, int width, int height)
    {
        var parts = size.Split('x');
        return parts.Length == 2
            && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var w) && Math.Abs(w - width) <= 2
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var h) && Math.Abs(h - height) <= 2;
    }

    /// <summary>
    /// The page reaches the screen: a point of the animated canvas changes color. Not checked where the screen cannot
    /// be read (a locked session, no interactive desktop).
    /// </summary>
    private static async Task CheckPixelsAsync(Report report, CefDevToolsClient devTools, nint browserWindow)
    {
        var ratio = (await devTools.EvaluateAsync("devicePixelRatio").WaitAsync(EvaluateTimeout)).GetDouble();

        // Inside the canvas (320 x 180 CSS pixels), away from the frame number at its top left
        var point = new Win32.Point { X = (int)(160 * ratio), Y = (int)(100 * ratio) };
        Win32.ClientToScreen(browserWindow, ref point);
        var first = ReadPixel(point);
        await Task.Delay(150);
        var second = ReadPixel(point);
        if (first == Win32.ClrInvalid || second == Win32.ClrInvalid)
        {
            report.Info("pixels: the screen cannot be read here (locked session or no interactive desktop), not checked");
            return;
        }

        // Black is the test window: the browser did not paint
        report.Check($"pixels at {point.X},{point.Y}: #{Rgb(first)} then #{Rgb(second)} (scale {ratio:0.##})", first != second && first != 0 && second != 0);

        static uint ReadPixel(Win32.Point point)
        {
            var dc = Win32.GetDC(0);
            try
            {
                return Win32.GetPixel(dc, point.X, point.Y);
            }
            finally
            {
                Win32.ReleaseDC(0, dc);
            }
        }

        static string Rgb(uint color) => $"{color & 0xFF:X2}{(color >> 8) & 0xFF:X2}{(color >> 16) & 0xFF:X2}";
    }
}

/// <summary>
/// Render processes of this process, found by their command line: a kill from outside, as a user or a watchdog does it.
/// Windows only.
/// </summary>
internal static unsafe class RenderProcesses
{
    private const int ProcessBasicInformationClass = 0;
    private const int ProcessCommandLineInformationClass = 60;

    /// <summary>
    /// Kills the sub-processes of this process that run as renderers; returns how many.
    /// </summary>
    public static int Kill(string subprocess)
    {
        var name = Path.GetFileNameWithoutExtension(subprocess);
        var killed = 0;
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                if (process.Id != Environment.ProcessId && IsOwnRenderer(process.Id))
                {
                    process.Kill();
                    killed++;
                }
            }
        }

        return killed;
    }

    private static bool IsOwnRenderer(int pid)
    {
        var handle = Win32.OpenProcess(Win32.ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == 0)
        {
            return false;
        }

        try
        {
            Win32.ProcessBasicInformation basic;
            if (Win32.NtQueryInformationProcess(handle, ProcessBasicInformationClass, &basic, sizeof(Win32.ProcessBasicInformation), out _) != 0
                || basic.InheritedFromUniqueProcessId != Environment.ProcessId)
            {
                return false;
            }

            return CommandLine(handle)?.Contains("--type=renderer", StringComparison.Ordinal) == true;
        }
        finally
        {
            Win32.CloseHandle(handle);
        }
    }

    private static string? CommandLine(nint handle)
    {
        // The first call tells the size: the string follows its UNICODE_STRING header in the same buffer
        Win32.NtQueryInformationProcess(handle, ProcessCommandLineInformationClass, null, 0, out var length);
        if (length <= 0)
        {
            return null;
        }

        var buffer = NativeMemory.Alloc((nuint)length);
        try
        {
            if (Win32.NtQueryInformationProcess(handle, ProcessCommandLineInformationClass, buffer, length, out _) != 0)
            {
                return null;
            }

            var text = (Win32.UnicodeString*)buffer;
            return new string(text->Buffer, 0, text->Length / sizeof(char));
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }
}
