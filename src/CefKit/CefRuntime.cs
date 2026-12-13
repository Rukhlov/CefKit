using System.Runtime.InteropServices;
using CefKit.Interop;
using CefKit.Native;

namespace CefKit;

/// <summary>
/// CEF in this process: loading libcef, sub-processes, initialization and shutdown, CEF threads.
/// </summary>
public static unsafe partial class CefRuntime
{
    /// <summary>
    /// The runtime configuration option with the file name of the helper (build/CefKit.Runtime.&lt;rid&gt;.targets).
    /// </summary>
    private const string HelperFileNameOption = "CefKit.HelperFileName";

    private static readonly Lock s_lock = new();
    private static nint s_library;
    private static string? s_directory;
    private static nint s_mainArgs;
    private static volatile bool s_initialized;
    private static volatile bool s_noZygote;
    private static volatile IReadOnlyList<string> s_restoredSignals = [];

    /// <summary>
    /// A .NET method called by CEF threw. Exceptions must not cross into CEF, so CefKit catches them and reports
    /// them here. Without subscribers, as in sub-processes, an exception goes to the CEF log as an error: the file of
    /// <see cref="CefSettings.LogFile"/>, which every process of the application writes to (Chromium copies errors to
    /// standard error when it logs to a file only). Where CEF does not take it (in the browser process before
    /// <see cref="Initialize"/> and after <see cref="Shutdown"/>, in a sub-process other than a started render
    /// process, with <see cref="CefLogSeverity.Disable"/>), it goes to standard error.
    /// </summary>
    public static event Action<Exception>? CallbackException;

    /// <summary>
    /// libcef is loaded and its API matches the interop.
    /// </summary>
    public static bool IsLoaded => s_library != 0;

    /// <summary>
    /// CEF is initialized in this process and not shut down.
    /// </summary>
    public static bool IsInitialized => s_initialized;

    /// <summary>
    /// Linux: the signals whose dispositions the last <see cref="Initialize"/> put back after Chromium had replaced
    /// them (<see cref="CefSettings.RestoreSignalHandlers"/>), e.g. SIGCHLD. Empty on Windows, before the initialization
    /// and when nothing was replaced.
    /// </summary>
    public static IReadOnlyList<string> RestoredSignals => s_restoredSignals;

    /// <summary>
    /// Full version of the loaded libcef, e.g. 158.0.7+g8900448+chromium-158.0.8127.108.
    /// </summary>
    public static string Version
    {
        get
        {
            EnsureLoaded();
            return Marshal.PtrToStringUTF8((nint)Methods.cef_version_full()) ?? string.Empty;
        }
    }

    /// <summary>
    /// Chromium version of the loaded libcef, e.g. 158.0.8127.108.
    /// </summary>
    public static Version ChromiumVersion
    {
        get
        {
            EnsureLoaded();
            return new Version(Methods.cef_version_info(4), Methods.cef_version_info(5), Methods.cef_version_info(6), Methods.cef_version_info(7));
        }
    }

    /// <summary>
    /// File name of the helper, the NativeAOT sub-process executable of CefKit, on this OS: cefkit-helper(.exe), or the
    /// name the application gave it with the CefKitHelperName property of the CefKit.Runtime package, which passes it
    /// on as CefKit.HelperFileName (runtimeconfig.json, or built in by NativeAOT).
    /// </summary>
    public static string HelperFileName => AppContext.GetData(HelperFileNameOption) is string { Length: > 0 } name
        ? name
        : OperatingSystem.IsWindows() ? "cefkit-helper.exe" : "cefkit-helper";

    /// <summary>
    /// The helper (<see cref="HelperFileName"/>) next to the loaded libcef, where the CefKit.Runtime packages put it,
    /// or null when it is not there. Meant for <see cref="CefSettings.BrowserSubprocessPath"/>.
    /// </summary>
    public static string? HelperPath
    {
        get
        {
            EnsureLoaded();
            var path = Path.Combine(s_directory!, HelperFileName);
            return File.Exists(path) ? path : null;
        }
    }

    /// <summary>
    /// Loads libcef from a directory (default: the application directory) and selects the CEF API version of the
    /// interop. libcef must support that version, otherwise loading fails. Call before anything else in CefKit.
    /// </summary>
    public static void Load(string? directory = null)
    {
        lock (s_lock)
        {
            if (s_library != 0)
            {
                return;
            }

            var name = OperatingSystem.IsWindows() ? "libcef.dll"
                : OperatingSystem.IsLinux() ? "libcef.so"
                : throw new PlatformNotSupportedException("CefKit supports Windows and Linux");
            directory = Path.GetFullPath(directory ?? AppContext.BaseDirectory);
            var path = Path.Combine(directory, name);
            var library = NativeLibrary.Load(path);
            NativeLibrary.SetDllImportResolver(typeof(CefRuntime).Assembly,
                (libraryName, _, _) => libraryName == "libcef" ? library : 0);

            // The first call into libcef selects the API version: calling anything else before it is undefined behavior
            var hash = Marshal.PtrToStringUTF8((nint)Methods.cef_api_hash(CefApiVersion.Value, 0));
            var expected = OperatingSystem.IsWindows() ? CefApiVersion.WindowsHash : CefApiVersion.LinuxHash;
            if (hash != expected)
            {
                throw new InvalidOperationException(
                    $"{path} does not support CEF API version {CefApiVersion.Value} of CefKit (generated from CEF {CefApiVersion.CefVersion}): API hash {hash ?? "null"}, expected {expected}");
            }

            s_directory = directory;
            s_library = library;
        }
    }

    /// <summary>
    /// Runs a CEF sub-process (renderer, GPU, utility...) when the command line says so. Returns its exit code,
    /// or -1 in the browser process. Sub-process executables call it first thing in Main.
    /// </summary>
    public static int ExecuteProcess(CefApp? app = null)
    {
        EnsureLoaded();

        // Every application object gives CEF the render process side of the JavaScript channel. CEF takes ownership
        // of one reference to the application
        app ??= new CefApp();
        return Methods.cef_execute_process(GetMainArgs(), (cef_app_t*)app.AddRefNative(), null);
    }

    /// <summary>
    /// Initializes CEF in the browser process. Call <see cref="Shutdown"/> from the same thread before exit.
    /// Returns false if CEF failed, e.g. its root cache directory is in use by another process; throws
    /// <see cref="ArgumentException"/> for settings Chromium would end the process for (Linux without NoSandbox).
    /// </summary>
    public static bool Initialize(CefSettings settings, CefApp? app = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureLoaded();

        // Without the zygote Chromium requires --no-sandbox and ends the process otherwise
        var noZygote = OperatingSystem.IsLinux() && !settings.LinuxZygote;
        if (noZygote && !settings.NoSandbox)
        {
            throw new ArgumentException(
                "On Linux CefKit starts CEF sub-processes without Chromium's zygote, which needs CefSettings.NoSandbox: Chromium ends the process otherwise",
                nameof(settings));
        }

        // --no-zygote goes to the browser process command line in OnBeforeCommandLineProcessing, where it also counts
        // with CommandLineArgsDisabled; that takes an application object
        s_noZygote = noZygote;
        if (noZygote)
        {
            app ??= new CefApp();
        }

        // Chromium's browser process replaces signal handlers of the .NET runtime (SIGCHLD and the shutdown signals):
        // they are put back whether CEF started or not
        var signals = OperatingSystem.IsLinux() && settings.RestoreSignalHandlers ? SignalDispositions.Capture() : null;
        var native = default(cef_settings_t);
        try
        {
            settings.CopyTo(&native);
            var application = app is null ? null : (cef_app_t*)app.AddRefNative();
            var initialized = Methods.cef_initialize(GetMainArgs(), &native, application, null) != 0;
            s_initialized = initialized;
            return initialized;
        }
        finally
        {
            CefSettings.Clear(&native);
            if (OperatingSystem.IsLinux())
            {
                s_restoredSignals = signals?.Restore() ?? [];
            }
        }
    }

    /// <summary>
    /// Shuts CEF down. All browsers must be closed and all CefKit objects disposed before.
    /// </summary>
    public static void Shutdown()
    {
        if (!s_initialized)
        {
            return;
        }

        s_initialized = false;
        Methods.cef_shutdown();
    }

    /// <summary>
    /// The calling thread is the given CEF thread.
    /// </summary>
    public static bool CurrentlyOn(CefThreadId thread)
    {
        EnsureLoaded();
        return Methods.cef_currently_on((cef_thread_id_t)thread) != 0;
    }

    /// <summary>
    /// Runs an action on a CEF thread. Returns false if the thread is not running.
    /// </summary>
    public static bool PostTask(CefThreadId thread, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        EnsureLoaded();

        // CEF takes ownership of the task reference and releases it after running or dropping the task
        var task = new CefActionTask(action);
        return Methods.cef_post_task((cef_thread_id_t)thread, (cef_task_t*)task.AddRefNative()) != 0;
    }

    /// <summary>
    /// Runs a function on a CEF thread and returns its result; runs it inline when already on that thread.
    /// </summary>
    public static Task<T> InvokeAsync<T>(CefThreadId thread, Func<T> function)
    {
        ArgumentNullException.ThrowIfNull(function);
        if (CurrentlyOn(thread))
        {
            try
            {
                return Task.FromResult(function());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = PostTask(thread, () =>
        {
            try
            {
                completion.TrySetResult(function());
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });
        if (!posted)
        {
            completion.TrySetException(new InvalidOperationException($"CEF thread {thread} is not running"));
        }

        return completion.Task;
    }

    /// <summary>
    /// Switches that CefKit adds to the browser process command line before the application sees it in
    /// <see cref="CefApp"/>.OnBeforeCommandLineProcessing: --no-zygote on Linux.
    /// </summary>
    internal static void AddBrowserSwitches(CefCommandLine commandLine)
    {
        if (s_noZygote)
        {
            commandLine.AppendSwitch("no-zygote");
        }
    }

    /// <summary>
    /// Reports an exception thrown by a .NET method called by CEF.
    /// </summary>
    internal static void ReportCallbackException(Exception exception)
    {
        var handler = CallbackException;
        if (handler is null)
        {
            // In sub-processes nobody subscribes, and the helper is a windowed executable on Windows: its standard
            // error reaches no one
            if (!CefLog.Write(CefLogSeverity.Error, $"Exception in a CEF callback: {exception}"))
            {
                Console.Error.WriteLine($"CefKit: exception in a CEF callback: {exception}");
            }

            return;
        }

        try
        {
            handler(exception);
        }
        catch (Exception)
        {
            // Reporting must not throw into CEF either
        }
    }

    private static void EnsureLoaded()
    {
        if (s_library == 0)
        {
            throw new InvalidOperationException("libcef is not loaded: call CefRuntime.Load first");
        }
    }

    /// <summary>
    /// cef_main_args_t of the process, allocated once and kept for its lifetime.
    /// </summary>
    private static void* GetMainArgs()
    {
        lock (s_lock)
        {
            if (s_mainArgs != 0)
            {
                return (void*)s_mainArgs;
            }

            if (OperatingSystem.IsWindows())
            {
                var args = (Interop.Windows.cef_main_args_t*)NativeMemory.AllocZeroed((nuint)sizeof(Interop.Windows.cef_main_args_t));
                args->instance = GetModuleHandleW(null);
                s_mainArgs = (nint)args;
            }
            else
            {
                s_mainArgs = (nint)CreateLinuxMainArgs();
            }

            return (void*)s_mainArgs;
        }
    }

    /// <summary>
    /// Linux cef_main_args_t: argv as CEF parses it, the executable and the arguments (--type=... in sub-processes).
    /// Kept for the process lifetime: Chromium may keep pointers into argv.
    /// </summary>
    private static Interop.Linux.cef_main_args_t* CreateLinuxMainArgs()
    {
        var arguments = Environment.GetCommandLineArgs();
        var argv = (sbyte**)NativeMemory.AllocZeroed((nuint)((arguments.Length + 1) * sizeof(nint)));
        for (var i = 0; i < arguments.Length; i++)
        {
            var value = i == 0 ? Environment.ProcessPath ?? arguments[0] : arguments[i];
            argv[i] = (sbyte*)Marshal.StringToCoTaskMemUTF8(value);
        }

        var args = (Interop.Linux.cef_main_args_t*)NativeMemory.AllocZeroed((nuint)sizeof(Interop.Linux.cef_main_args_t));
        args->argc = arguments.Length;
        args->argv = argv;
        return args;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? moduleName);
}
