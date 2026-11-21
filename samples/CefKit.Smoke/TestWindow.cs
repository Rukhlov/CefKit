using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CefKit.Smoke;

/// <summary>
/// The parent of the windowed browser, on a thread and message loop of its own, as an embedder has it: a top-level
/// popup that is never activated (WS_EX_NOACTIVATE, shown without activation, no activation by mouse), topmost so
/// that nothing covers the page. It records what CEF must not do to it: activate it (WM_ACTIVATE) or close it
/// (WM_CLOSE, ignored). A new client size goes to its child windows at once, asynchronously: the browser window
/// belongs to the CEF UI thread.
/// It also guards the foreground, as an embedder whose windows must never take it does: when a window of this process
/// or of its CEF sub-processes becomes the foreground window, the window that had it gets it back (this process may do
/// that: it holds the foreground then). Chromium does take it: after a render process is replaced, it makes its widget
/// window, a child of the browser window, the foreground window, whatever the focus handler answers. Windows only.
/// </summary>
internal sealed unsafe class TestWindow : IDisposable
{
    private static readonly ConcurrentDictionary<nint, TestWindow> s_windows = new();
    private static readonly Lock s_lock = new();
    private static ushort s_class;
    private static TestWindow? s_guarding;

    private readonly ConcurrentQueue<Action> _actions = new();
    private readonly Thread _thread;
    private readonly string _subprocessName;
    private readonly Lock _lock = new();
    private readonly List<string> _activations = [];
    private readonly List<ForegroundTake> _takes = [];
    private nint _lastForeign;
    private volatile bool _closeReceived;

    private TestWindow(int x, int y, int width, int height, string subprocess)
    {
        _subprocessName = Path.GetFileNameWithoutExtension(subprocess);
        var foreground = Win32.GetForegroundWindow();
        _lastForeign = IsOurs(foreground) ? 0 : foreground;
        var created = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        _thread = new Thread(() => Run(x, y, width, height, created))
        {
            IsBackground = true,
            Name = "test window",
        };
        _thread.Start();
        Handle = created.Task.GetAwaiter().GetResult();
    }

    public nint Handle { get; }

    /// <summary>
    /// What the check is doing now: activations and foreground takes are reported with it.
    /// </summary>
    public string Phase { get; set; } = "start";

    /// <summary>
    /// The window received WM_CLOSE: CEF tried to close the top-level window.
    /// </summary>
    public bool CloseReceived => _closeReceived;

    /// <summary>
    /// Phases in which the window was activated.
    /// </summary>
    public IReadOnlyList<string> Activations
    {
        get
        {
            lock (_lock)
            {
                return [.. _activations];
            }
        }
    }

    /// <summary>
    /// Every time a window of this process or of its sub-processes became the foreground window.
    /// </summary>
    public IReadOnlyList<ForegroundTake> ForegroundTakes
    {
        get
        {
            lock (_lock)
            {
                return [.. _takes];
            }
        }
    }

    /// <summary>
    /// Creates the window at the given place of the screen, in physical pixels, and shows it without activation.
    /// The sub-process executable tells which processes are CEF's.
    /// </summary>
    public static TestWindow Create(int x, int y, int width, int height, string subprocess) => new(x, y, width, height, subprocess);

    /// <summary>
    /// The foreground window, for a report.
    /// </summary>
    public static string DescribeForeground()
    {
        var hwnd = Win32.GetForegroundWindow();
        if (hwnd == 0)
        {
            return "none";
        }

        Win32.GetWindowThreadProcessId(hwnd, out var processId);
        return $"{ProcessName(processId)} ({processId})";
    }

    /// <summary>
    /// Runs a function on the window thread.
    /// </summary>
    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _actions.Enqueue(() =>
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
        if (!Win32.PostMessageW(Handle, Win32.WmApp, 0, 0))
        {
            completion.TrySetException(new InvalidOperationException("The test window is gone"));
        }

        return completion.Task;
    }

    /// <summary>
    /// New client size of the window, in physical pixels; its child windows follow (WM_SIZE).
    /// </summary>
    public Task ResizeAsync(int width, int height) => InvokeAsync(() =>
        Win32.SetWindowPos(Handle, 0, 0, 0, width, height, Win32.SwpNoMove | Win32.SwpNoZOrder | Win32.SwpNoActivate));

    public void Dispose()
    {
        if (_thread.IsAlive)
        {
            _ = InvokeAsync(() => Win32.DestroyWindow(Handle));
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }

    private static string ProcessName(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "exited";
        }
    }

    private static ushort EnsureClass()
    {
        lock (s_lock)
        {
            if (s_class == 0)
            {
                var windowClass = new Win32.WndClassEx
                {
                    Size = (uint)sizeof(Win32.WndClassEx),
                    WndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WindowProc,
                    Instance = Win32.GetModuleHandleW(null),

                    // The class name lives as long as the process
                    ClassName = Marshal.StringToHGlobalUni("CefKitSmokeParent"),
                };
                s_class = Win32.RegisterClassExW(windowClass);
                if (s_class == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "RegisterClassEx failed");
                }
            }

            return s_class;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        try
        {
            return s_windows.TryGetValue(hwnd, out var window)
                ? window.OnMessage(hwnd, message, wParam, lParam)
                : Win32.DefWindowProcW(hwnd, message, wParam, lParam);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  test window: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static void OnForegroundChanged(nint hook, uint @event, nint hwnd, int objectId, int childId, uint threadId, uint time)
    {
        try
        {
            s_guarding?.Guard(hwnd);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  test window: {ex}");
        }
    }

    [UnmanagedCallersOnly]
    private static int ResizeChild(nint child, nint parent)
    {
        // Only direct children: the browser window has windows of its own
        if (Win32.GetParent(child) == parent && Win32.GetClientRect(parent, out var client))
        {
            Win32.SetWindowPos(child, 0, 0, 0, client.Width, client.Height, Win32.SwpNoZOrder | Win32.SwpNoActivate | Win32.SwpAsyncWindowPos);
        }

        return 1;
    }

    private bool IsOurs(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        Win32.GetWindowThreadProcessId(hwnd, out var processId);
        return processId == Environment.ProcessId || ProcessName(processId) == _subprocessName;
    }

    /// <summary>
    /// A new foreground window: if it is ours, the window of another process that had the foreground gets it back.
    /// </summary>
    private void Guard(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        if (!IsOurs(hwnd))
        {
            _lastForeign = hwnd;
            return;
        }

        var from = _lastForeign;
        var description = Win32.Describe(hwnd);
        var handedBack = from != 0 && Win32.IsWindow(from) && Win32.SetForegroundWindow(from);
        lock (_lock)
        {
            _takes.Add(new ForegroundTake(Phase, description, from != 0, handedBack));
        }
    }

    private void Run(int x, int y, int width, int height, TaskCompletionSource<nint> created)
    {
        nint hwnd;
        try
        {
            hwnd = Win32.CreateWindowExW(Win32.WsExToolWindow | Win32.WsExNoActivate | Win32.WsExTopmost, EnsureClass(), "CefKit smoke",
                Win32.WsPopup | Win32.WsClipChildren, x, y, width, height, 0, 0, Win32.GetModuleHandleW(null), 0);
            if (hwnd == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateWindowEx failed");
            }

            s_windows[hwnd] = this;
            Win32.ShowWindow(hwnd, Win32.SwShowNoActivate);
        }
        catch (Exception ex)
        {
            created.TrySetException(ex);
            return;
        }

        // Out of context: the hook calls back through this thread's message loop
        s_guarding = this;
        var hook = Win32.SetWinEventHook(Win32.EventSystemForeground, Win32.EventSystemForeground, 0, &OnForegroundChanged, 0, 0, 0);
        created.SetResult(hwnd);
        while (Win32.GetMessageW(out var message, 0, 0, 0) > 0)
        {
            Win32.TranslateMessage(message);
            Win32.DispatchMessageW(message);
        }

        Win32.UnhookWinEvent(hook);
        s_guarding = null;
        s_windows.TryRemove(hwnd, out _);
    }

    private nint OnMessage(nint hwnd, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case Win32.WmApp:
                while (_actions.TryDequeue(out var action))
                {
                    action();
                }

                return 0;
            case Win32.WmActivate:
                if ((wParam & 0xFFFF) != 0)
                {
                    lock (_lock)
                    {
                        _activations.Add(Phase);
                    }
                }

                break;
            case Win32.WmMouseActivate:
                return Win32.MaNoActivate;
            case Win32.WmClose:
                // Only the embedder destroys its window
                _closeReceived = true;
                return 0;
            case Win32.WmSize:
                Win32.EnumChildWindows(hwnd, &ResizeChild, hwnd);
                return 0;
            case Win32.WmEraseBkgnd:
                return 1;
            case Win32.WmPaint:
                // Black where the browser does not paint
                var hdc = Win32.BeginPaint(hwnd, out var paint);
                Win32.GetClientRect(hwnd, out var client);
                Win32.FillRect(hdc, client, Win32.GetStockObject(Win32.BlackBrush));
                Win32.EndPaint(hwnd, paint);
                return 0;
            case Win32.WmDestroy:
                Win32.PostQuitMessage(0);
                return 0;
        }

        return Win32.DefWindowProcW(hwnd, message, wParam, lParam);
    }
}

/// <summary>
/// A window of ours became the foreground window: in which phase, which window, whether a window of another process
/// had the foreground before and got it back.
/// </summary>
internal sealed record ForegroundTake(string Phase, string Window, bool FromOther, bool HandedBack);
