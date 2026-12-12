using System.Diagnostics;
using System.Globalization;
using CefKit;

namespace CefKit.Smoke;

/// <summary>
/// Command line of the smoke check.
/// </summary>
internal sealed record Options(int Seconds, int Width, int Height, bool SharedTexture, bool DisableGpu, bool NoCrash, bool NoInput, bool SelfSubprocess,
    bool KeepLog, bool Windowed, bool KeepCefSignals, bool Channel, string Url, IReadOnlyList<string> Switches)
{
    /// <summary>
    /// An animated page: every frame changes the canvas, so an off-screen browser paints continuously.
    /// </summary>
    private const string AnimatedPage =
        "<!doctype html><title>CefKit smoke</title><body style=\"margin:0\"><canvas id=c width=320 height=180></canvas><script>" +
        "let n=0;const g=document.getElementById('c').getContext('2d');" +
        "(function f(){n++;g.fillStyle='hsl('+(n%360)+',80%,50%)';g.fillRect(0,0,320,180);g.fillStyle='#000';" +
        "g.fillText(String(n),10,20);requestAnimationFrame(f);})();</script>";

    private static readonly string AnimatedPageUrl = "data:text/html;charset=utf-8," + Uri.EscapeDataString(AnimatedPage);

    /// <summary>
    /// The page is the built-in animated one: its canvas (320 x 180 CSS pixels at the top left) changes color every frame.
    /// </summary>
    public bool AnimatedPageShown => Url == AnimatedPageUrl;

    public static Options Parse(string[] args)
    {
        string? Value(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        return new Options(
            int.Parse(Value("--seconds") ?? "3", CultureInfo.InvariantCulture),
            int.Parse(Value("--width") ?? "800", CultureInfo.InvariantCulture),
            int.Parse(Value("--height") ?? "600", CultureInfo.InvariantCulture),
            args.Contains("--shared-texture"),
            args.Contains("--disable-gpu"),
            args.Contains("--no-crash"),
            args.Contains("--no-input"),
            args.Contains("--self-subprocess"),
            args.Contains("--keep-log"),
            args.Contains("--windowed"),
            args.Contains("--keep-cef-signals"),
            args.Contains("--channel"),
            Value("--url") ?? AnimatedPageUrl,
            args.Select((arg, i) => (arg, i)).Where(a => a.arg == "--switch" && a.i + 1 < args.Length).Select(a => args[a.i + 1]).ToList());
    }
}

/// <summary>
/// Chromium switches of the browser process: --disable-gpu and the --switch name[=value] options.
/// </summary>
internal sealed class SmokeApp(Options options) : CefApp
{
    /// <summary>
    /// Comma-separated list switches: a value is added to the list instead of replacing it.
    /// </summary>
    private static readonly HashSet<string> ListSwitches =
        ["enable-features", "disable-features", "enable-blink-features", "disable-blink-features"];

    protected override void OnBeforeCommandLineProcessing(string processType, CefCommandLine commandLine)
    {
        if (processType.Length != 0)
        {
            return;
        }

        if (options.DisableGpu)
        {
            commandLine.AppendSwitch("disable-gpu");
            commandLine.AppendSwitch("disable-gpu-compositing");
        }

        foreach (var item in options.Switches)
        {
            var separator = item.IndexOf('=');
            if (separator < 0)
            {
                commandLine.AppendSwitch(item);
            }
            else if (ListSwitches.Contains(item[..separator]))
            {
                // CEF has its own entries there, e.g. the features it turns off
                commandLine.AppendToListSwitch(item[..separator], item[(separator + 1)..]);
            }
            else
            {
                commandLine.AppendSwitch(item[..separator], item[(separator + 1)..]);
            }
        }
    }
}

/// <summary>
/// State of the one browser of the check, fed by its handlers on the CEF UI thread. A windowed browser is closed the
/// way an embedder that keeps its parent window does it: DoClose destroys the browser window, so CEF never sends
/// WM_CLOSE to the top-level window.
/// </summary>
internal sealed class SmokePage
{
    private readonly int _width;
    private readonly int _height;
    private readonly bool _windowed;
    private int _cpuFrames;
    private int _gpuFrames;
    private int _popupsRefused;
    private int _browser;
    private int _othersClosed;
    private readonly List<CefBrowser> _others = [];
    private TaskCompletionSource _loaded = NewSignal();
    private TaskCompletionSource<CefTerminationStatus> _terminated = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SmokePage(int width, int height, bool windowed = false)
    {
        _width = width;
        _height = height;
        _windowed = windowed;
        LifeSpan = new LifeSpanHandler(this);
        Load = new LoadHandler(this);
        Display = new DisplayHandler(this);
        Render = new RenderHandler(this);
        Requests = new RequestHandler(this);
    }

    /// <summary>
    /// What the handlers saw of input (titles, cursors, the popup widget, menus, file dialogs).
    /// </summary>
    public InputEvents Input { get; } = new();

    /// <summary>
    /// What the handlers saw of navigation (loading states with their history flags, load starts, addresses).
    /// </summary>
    public HistoryEvents History { get; } = new();

    public TaskCompletionSource<CefBrowser> Created { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Closed { get; } = NewSignal();

    /// <summary>
    /// The render process of the browser terminated; <see cref="ResetTerminated"/> waits for the next time.
    /// </summary>
    public Task<CefTerminationStatus> Terminated => _terminated.Task;

    /// <summary>
    /// Windowed browser: its window, as the host reported it when the browser was created.
    /// </summary>
    public nint BrowserWindow { get; private set; }

    /// <summary>
    /// Windowed browser: the window DoClose destroyed.
    /// </summary>
    public nint DestroyedWindow { get; private set; }

    public CefLifeSpanHandler LifeSpan { get; }

    public CefLoadHandler Load { get; }

    public CefDisplayHandler Display { get; }

    public CefRenderHandler Render { get; }

    public CefRequestHandler Requests { get; }

    public int Frames => CpuFrames + GpuFrames;

    /// <summary>
    /// Frames as CPU buffers (OnPaint).
    /// </summary>
    public int CpuFrames => Volatile.Read(ref _cpuFrames);

    /// <summary>
    /// Frames as GPU textures (OnAcceleratedPaint).
    /// </summary>
    public int GpuFrames => Volatile.Read(ref _gpuFrames);

    /// <summary>
    /// Popups the page asked for and <see cref="AllowPopup"/> did not decide: all refused.
    /// </summary>
    public int PopupsRefused => Volatile.Read(ref _popupsRefused);

    /// <summary>
    /// Decides the popups of the page instead, on the CEF UI thread: true allows one, with what it set in the request.
    /// </summary>
    public Func<CefPopupRequest, bool>? AllowPopup { get; set; }

    /// <summary>
    /// Browsers created with these handlers after the page's own: popups that kept the client of their opener. The
    /// caller disposes them.
    /// </summary>
    public IReadOnlyList<CefBrowser> OtherBrowsers
    {
        get
        {
            lock (_others)
            {
                return [.. _others];
            }
        }
    }

    /// <summary>
    /// Other browsers closed so far.
    /// </summary>
    public int OtherBrowsersClosed => Volatile.Read(ref _othersClosed);

    public string PaintKind { get; private set; } = "no paints";

    public string PaintSize { get; private set; } = string.Empty;

    public void ResetFrames()
    {
        Interlocked.Exchange(ref _cpuFrames, 0);
        Interlocked.Exchange(ref _gpuFrames, 0);
    }

    public void ResetLoad() => _loaded = NewSignal();

    public void ResetTerminated() => _terminated = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitLoadedAsync(TimeSpan timeout) => _loaded.Task.WaitAsync(timeout);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class LifeSpanHandler(SmokePage page) : CefLifeSpanHandler
    {
        // Without AllowPopup the short overload decides, as for an embedder that overrides only that one
        protected override bool OnBeforePopup(CefBrowser browser, CefFrame frame, CefPopupRequest popup) =>
            page.AllowPopup is { } allow ? !allow(popup) : base.OnBeforePopup(browser, frame, popup);

        protected override bool OnBeforePopup(CefBrowser browser, CefFrame frame, string targetUrl, string targetFrameName, bool userGesture)
        {
            Interlocked.Increment(ref page._popupsRefused);
            return true;
        }

        protected override void OnAfterCreated(CefBrowser browser)
        {
            // A popup that kept the client of its opener comes here as well: the page's browser is the first
            if (page.Created.Task.IsCompleted)
            {
                lock (page._others)
                {
                    page._others.Add(browser.Clone());
                }

                return;
            }

            if (page._windowed)
            {
                using var host = browser.GetHost();
                page.BrowserWindow = host.WindowHandle;
            }

            page._browser = browser.Identifier;
            page.Created.TrySetResult(browser.Clone());
        }

        protected override bool DoClose(CefBrowser browser)
        {
            if (!page._windowed)
            {
                return false;
            }

            // The browser window belongs to this thread (CEF UI); destroy it after CEF returns from closing
            using var host = browser.GetHost();
            var window = host.WindowHandle;
            page.DestroyedWindow = window;
            CefRuntime.PostTask(CefThreadId.UI, () => Win32.DestroyWindow(window));
            return true;
        }

        protected override void OnBeforeClose(CefBrowser browser)
        {
            if (browser.Identifier == page._browser)
            {
                page.Closed.TrySetResult();
            }
            else
            {
                Interlocked.Increment(ref page._othersClosed);
            }
        }
    }

    private sealed class LoadHandler(SmokePage page) : CefLoadHandler
    {
        protected override void OnLoadingStateChange(CefBrowser browser, bool isLoading, bool canGoBack, bool canGoForward) =>
            page.History.OnLoadingState(isLoading, canGoBack, canGoForward);

        protected override void OnLoadStart(CefBrowser browser, CefFrame frame, int transitionType)
        {
            if (frame.IsMain)
            {
                page.History.OnLoadStart(frame.Url);
            }
        }

        protected override void OnLoadEnd(CefBrowser browser, CefFrame frame, int httpStatusCode)
        {
            if (frame.IsMain && !frame.Url.StartsWith("chrome://", StringComparison.Ordinal))
            {
                page._loaded.TrySetResult();
            }
        }

        protected override void OnLoadError(CefBrowser browser, CefFrame frame, int errorCode, string errorText, string failedUrl)
        {
            if (frame.IsMain && !failedUrl.StartsWith("chrome://", StringComparison.Ordinal))
            {
                page._loaded.TrySetException(new InvalidOperationException($"Load error {errorCode} {errorText}: {failedUrl}"));
            }
        }
    }

    private sealed class DisplayHandler(SmokePage page) : CefDisplayHandler
    {
        protected override void OnAddressChange(CefBrowser browser, CefFrame frame, string url) => page.History.OnAddress(url);

        protected override void OnTitleChange(CefBrowser browser, string title) => page.Input.OnTitle(title);

        protected override bool OnConsoleMessage(CefBrowser browser, CefLogSeverity level, string message, string source, int line)
        {
            Console.WriteLine($"  console {level}: {message}");
            return true;
        }

        protected override bool OnCursorChange(CefBrowser browser, nint cursorHandle, CefCursorType type, in CefCursorInfo customCursorInfo)
        {
            page.Input.OnCursor(type);
            return false;
        }
    }

    /// <summary>
    /// The view is the screen: a point of the view is the same point of the screen.
    /// </summary>
    private sealed class RenderHandler(SmokePage page) : CefRenderHandler
    {
        protected override CefRect GetViewRect(CefBrowser browser) => new(0, 0, page._width, page._height);

        protected override bool GetScreenInfo(CefBrowser browser, ref CefScreenInfo screenInfo)
        {
            screenInfo.DeviceScaleFactor = 1;
            return true;
        }

        protected override bool GetScreenPoint(CefBrowser browser, int viewX, int viewY, out int screenX, out int screenY)
        {
            page.Input.OnScreenPoint();
            screenX = viewX;
            screenY = viewY;
            return true;
        }

        protected override void OnPopupShow(CefBrowser browser, bool show) => page.Input.OnPopupShow(show);

        protected override void OnPopupSize(CefBrowser browser, CefRect rect) => page.Input.OnPopupSize(rect);

        protected override void OnPaint(CefBrowser browser, CefPaintElementType type, ReadOnlySpan<CefRect> dirtyRects, nint buffer, int width, int height)
        {
            if (type == CefPaintElementType.Popup)
            {
                page.Input.OnPopupFrame(gpu: false);
            }
            else if (type == CefPaintElementType.View)
            {
                Interlocked.Increment(ref page._cpuFrames);
                page.PaintKind = "CPU buffer";
                page.PaintSize = $"{width}x{height}";
            }
        }

        protected override void OnAcceleratedPaint(CefBrowser browser, CefPaintElementType type, ReadOnlySpan<CefRect> dirtyRects, in CefAcceleratedPaintInfo info)
        {
            if (type == CefPaintElementType.Popup)
            {
                page.Input.OnPopupFrame(gpu: true);
            }
            else if (type == CefPaintElementType.View)
            {
                Interlocked.Increment(ref page._gpuFrames);
                var (width, height) = info.CodedSize;
                page.PaintKind = OperatingSystem.IsWindows()
                    ? $"shared texture {(info.SharedTextureHandle != 0 ? "with handle" : "WITHOUT handle")}"
                    : $"dma-buf with {info.Planes.Length} planes";
                page.PaintSize = $"{width}x{height} {info.Format}";
            }
        }
    }

    private sealed class RequestHandler(SmokePage page) : CefRequestHandler
    {
        protected override void OnRenderProcessTerminated(CefBrowser browser, CefTerminationStatus status, int errorCode, string errorString) =>
            page._terminated.TrySetResult(status);
    }
}

/// <summary>
/// JavaScript dialogs are answered silently.
/// </summary>
internal sealed class SilentDialogs : CefJsDialogHandler
{
    protected override bool OnJsDialog(CefBrowser browser, string originUrl, CefJsDialogType type, string messageText, string defaultPromptText,
        CefJsDialogCallback callback, ref bool suppressMessage)
    {
        suppressMessage = true;
        return false;
    }

    protected override bool OnBeforeUnloadDialog(CefBrowser browser, string messageText, bool isReload, CefJsDialogCallback callback)
    {
        callback.Continue(true);
        return true;
    }
}

/// <summary>
/// Browsers never take focus.
/// </summary>
internal sealed class NoFocus : CefFocusHandler
{
    protected override bool OnSetFocus(CefBrowser browser, CefFocusSource source) => true;
}

/// <summary>
/// Steps and checks of the run, printed as they happen.
/// </summary>
internal sealed class Report
{
    public bool Passed { get; private set; } = true;

    public void Step(string name, Stopwatch clock) => Console.WriteLine($"  {name}: {clock.ElapsedMilliseconds} ms");

    public void Info(string text) => Console.WriteLine($"  {text}");

    public void Check(string text, bool ok)
    {
        Console.WriteLine($"  {(ok ? "ok" : "FAILED")}: {text}");
        Passed &= ok;
    }

    public void Fail(string text)
    {
        Console.WriteLine($"  FAILED: {text}");
        Passed = false;
    }

    /// <summary>
    /// Subscribed to <see cref="CefRuntime.CallbackException"/> for the run: an exception in a callback fails it.
    /// </summary>
    public void OnCallbackException(Exception exception) => Fail($"callback exception: {exception}");
}

/// <summary>
/// The CEF log of the run, which CEF is still writing.
/// </summary>
internal static class CefLogFile
{
    /// <summary>
    /// The lines with the given text; none without a log.
    /// </summary>
    public static List<string> Lines(string? logFile, string text)
    {
        var lines = new List<string>();
        if (logFile is null || !File.Exists(logFile))
        {
            return lines;
        }

        using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Contains(text, StringComparison.Ordinal))
            {
                lines.Add(line);
            }
        }

        return lines;
    }
}

/// <summary>
/// CEF sub-processes of this run: count and private memory (private bytes on Windows, private pages of
/// /proc/pid/smaps_rollup on Linux).
/// </summary>
internal static class Processes
{
    public static string Describe(string subprocess)
    {
        // Process names have no .exe on Windows; on Linux the name is the file name, and "CefKit.Smoke" has no extension
        var name = OperatingSystem.IsWindows() ? Path.GetFileNameWithoutExtension(subprocess) : Path.GetFileName(subprocess);
        var self = Environment.ProcessId;
        var children = Process.GetProcessesByName(name).Where(p => p.Id != self).ToList();
        var childMemory = children.Sum(PrivateBytes) / (1024.0 * 1024);
        using var current = Process.GetCurrentProcess();
        var ownMemory = PrivateBytes(current) / (1024.0 * 1024);
        foreach (var child in children)
        {
            child.Dispose();
        }

        return $"processes: {children.Count} {name}, private memory {childMemory:F0} MB in sub-processes, {ownMemory:F0} MB in this process";
    }

    private static long PrivateBytes(Process process)
    {
        if (!OperatingSystem.IsLinux())
        {
            return process.PrivateMemorySize64;
        }

        // PrivateMemorySize64 on Linux counts mapped address space; private pages are what the process owns
        try
        {
            var kilobytes = File.ReadLines($"/proc/{process.Id}/smaps_rollup")
                .Where(l => l.StartsWith("Private_Clean:", StringComparison.Ordinal) || l.StartsWith("Private_Dirty:", StringComparison.Ordinal))
                .Sum(l => long.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture));
            return kilobytes * 1024;
        }
        catch (IOException)
        {
            return 0;
        }
    }
}
