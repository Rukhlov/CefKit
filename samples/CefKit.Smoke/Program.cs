// End-to-end check of CefKit with a real CEF: an off-screen page with animation, frames, DevTools evaluation,
// a render process crash and recovery, input on a page of its own (see InputRun), closing and shutdown; the history
// of a browser in browsers of its own (see HistoryRun). Exit code 0 when every check passed.
// --windowed (Windows): the page in a child window of a test window instead, shown on the screen for the run
// (see WindowedRun); --shared-texture does not apply to it, nor the input checks.
// On Linux also the signal handlers of the .NET runtime after the initialization (see SignalCheck);
// --keep-cef-signals leaves the handlers Chromium installed, to see what breaks without CefKit putting them back.
// --channel: the prototype of the JavaScript channel without DevTools instead (see ChannelRun).
//
//   CefKit.Smoke [--seconds 3] [--width 800 --height 600] [--shared-texture] [--disable-gpu] [--no-crash] [--no-input]
//                [--self-subprocess] [--keep-log] [--windowed] [--keep-cef-signals] [--channel] [--url <url>]
//                [--switch name[=value]]...
using System.Diagnostics;
using CefKit;
using CefKit.Smoke;

// Without the helper, CEF starts this executable again for its sub-processes
CefRuntime.Load(AppContext.BaseDirectory);
if (args.Any(a => a.StartsWith("--type=", StringComparison.Ordinal)))
{
    return CefRuntime.ExecuteProcess();
}

var options = Options.Parse(args);
if (options.Windowed && !OperatingSystem.IsWindows())
{
    Console.WriteLine("RESULT: FAILED (--windowed is Windows only for now: on Linux the parent is an X11 window)");
    return 1;
}

var subprocess = options.SelfSubprocess ? Environment.ProcessPath! : CefRuntime.HelperPath;
if (subprocess is null)
{
    Console.WriteLine($"RESULT: FAILED ({CefRuntime.HelperFileName} is not next to libcef: pwsh eng/publish-helper.ps1, or --self-subprocess)");
    return 1;
}

var root = Path.Combine(Path.GetTempPath(), "cefkit-smoke", $"p{Environment.ProcessId}");
Directory.CreateDirectory(root);

var report = new Report();
CefRuntime.CallbackException += ex => report.Fail($"callback exception: {ex}");
Console.WriteLine($"CefKit smoke: CEF {CefRuntime.Version} (Chromium {CefRuntime.ChromiumVersion}), {Environment.OSVersion.Platform}, sub-process {Path.GetFileName(subprocess)}");
Console.WriteLine($"  CEF log: {Path.Combine(root, "cef.log")}");

var settings = new CefSettings
{
    BrowserSubprocessPath = subprocess,
    WindowlessRenderingEnabled = true,
    RootCachePath = root,
    CachePath = string.Empty,
    LogFile = Path.Combine(root, "cef.log"),
    LogSeverity = CefLogSeverity.Warning,
    RestoreSignalHandlers = !options.KeepCefSignals,
};

// A child process of the application that is running while CEF is initialized
using var signals = OperatingSystem.IsLinux() ? SignalCheck.Start() : null;

var clock = Stopwatch.StartNew();
if (!CefRuntime.Initialize(settings, new SmokeApp(options)))
{
    Console.WriteLine("RESULT: FAILED (CefRuntime.Initialize returned false)");
    return 1;
}

report.Step("initialize", clock);
if (OperatingSystem.IsLinux())
{
    signals?.Initialized();
}

// CEF must be shut down from the thread that initialized it: the checks run asynchronously, this thread waits
(options.Windowed ? WindowedRun.RunAsync(options, report, settings.LogFile)
    : options.Channel ? ChannelRun.RunAsync(options, report)
    : SmokeRun.RunAsync(options, report)).GetAwaiter().GetResult();
if (OperatingSystem.IsLinux())
{
    signals?.Finish(report);
}

clock.Restart();
CefRuntime.Shutdown();
report.Step("shutdown", clock);
if (!options.KeepLog)
{
    try
    {
        Directory.Delete(root, recursive: true);
    }
    catch (IOException)
    {
        // Sub-processes may still hold files for a moment
    }
}

Console.WriteLine(report.Passed ? "RESULT: OK" : "RESULT: FAILED");
return report.Passed ? 0 : 1;
