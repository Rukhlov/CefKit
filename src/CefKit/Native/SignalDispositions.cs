using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CefKit.Native;

/// <summary>
/// The signal dispositions of the process (sigaction of every signal) at one moment, to put them back later.
/// Chromium's browser process replaces some of them during cef_initialize: an empty SIGCHLD handler goes over the
/// one of the .NET runtime, which then no longer learns that a child process of the application has exited
/// (System.Diagnostics.Process never sees the exit), and its shutdown handlers go on SIGHUP, SIGINT and SIGTERM.
/// A struct sigaction is kept as the bytes the C library gave and goes back as they are; two of them are compared by
/// the fields the kernel keeps (layout of glibc and musl on x64): the handler, the 64 signals of the mask and the
/// flags. The other bytes are not compared: with glibc they differ between two reads of a disposition nobody changed.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class SignalDispositions
{
    // Signals 1..64 on Linux: the standard ones and the real-time range. SIGKILL and SIGSTOP cannot be changed, the
    // first real-time signals belong to the C library (sigaction fails for them)
    private const int Count = 64;
    private const int SigKill = 9;
    private const int SigChld = 17;
    private const int SigStop = 19;

    // Larger than struct sigaction of glibc and musl on x64 (152 bytes): handler, mask of 1024 bits, flags, restorer
    private const int ActionSize = 256;
    private const int HandlerOffset = 0;
    private const int MaskOffset = 8;
    private const int FlagsOffset = 136;

    // The C library adds its own restorer to every action it sets: an action that went through it differs in this flag
    // from one nobody has set
    private const int SaRestorer = 0x04000000;

    private static readonly string?[] s_names =
    [
        null, "SIGHUP", "SIGINT", "SIGQUIT", "SIGILL", "SIGTRAP", "SIGABRT", "SIGBUS", "SIGFPE", "SIGKILL", "SIGUSR1", "SIGSEGV",
        "SIGUSR2", "SIGPIPE", "SIGALRM", "SIGTERM", "SIGSTKFLT", "SIGCHLD", "SIGCONT", "SIGSTOP", "SIGTSTP", "SIGTTIN", "SIGTTOU",
        "SIGURG", "SIGXCPU", "SIGXFSZ", "SIGVTALRM", "SIGPROF", "SIGWINCH", "SIGIO", "SIGPWR", "SIGSYS",
    ];

    private readonly byte[] _actions;
    private readonly bool[] _known;

    private SignalDispositions(byte[] actions, bool[] known)
    {
        _actions = actions;
        _known = known;
    }

    /// <summary>
    /// The dispositions of the process now.
    /// </summary>
    public static SignalDispositions Capture()
    {
        var actions = new byte[(Count + 1) * ActionSize];
        var known = new bool[Count + 1];
        fixed (byte* buffer = actions)
        {
            for (var signal = 1; signal <= Count; signal++)
            {
                known[signal] = signal is not (SigKill or SigStop) && sigaction(signal, null, buffer + (signal * ActionSize)) == 0;
            }
        }

        return new SignalDispositions(actions, known);
    }

    /// <summary>
    /// Signals whose disposition differs from the captured one now, as "SIGCHLD" or "signal 40".
    /// </summary>
    public IReadOnlyList<string> Changed()
    {
        var changed = new List<string>();
        Visit(restore: false, changed);
        return changed;
    }

    /// <summary>
    /// Puts back every disposition that differs from the captured one and returns the names of those signals.
    /// After SIGCHLD is back with a handler, the signal is raised once: a child that exited while the other handler
    /// was in place is noticed by the restored one.
    /// </summary>
    public IReadOnlyList<string> Restore()
    {
        var restored = new List<string>();
        Visit(restore: true, restored);
        return restored;
    }

    /// <summary>
    /// Name of a signal: SIGCHLD, or "signal 40" for the ones without a standard name.
    /// </summary>
    public static string Name(int signal) =>
        signal > 0 && signal < s_names.Length && s_names[signal] is { } name ? name : $"signal {signal}";

    private void Visit(bool restore, List<string> names)
    {
        var current = stackalloc byte[ActionSize];
        fixed (byte* buffer = _actions)
        {
            for (var signal = 1; signal <= Count; signal++)
            {
                if (!_known[signal])
                {
                    continue;
                }

                var saved = buffer + (signal * ActionSize);
                if (sigaction(signal, null, current) != 0 || Same(saved, current))
                {
                    continue;
                }

                if (restore)
                {
                    if (sigaction(signal, saved, null) != 0)
                    {
                        continue;
                    }

                    // SIG_DFL is 0 and SIG_IGN is 1: anything else is a handler, which may have missed a child
                    if (signal == SigChld && *(nuint*)(saved + HandlerOffset) > 1)
                    {
                        _ = kill(Environment.ProcessId, SigChld);
                    }
                }

                names.Add(Name(signal));
            }
        }
    }

    private static bool Same(byte* a, byte* b) =>
        *(nuint*)(a + HandlerOffset) == *(nuint*)(b + HandlerOffset) &&
        *(ulong*)(a + MaskOffset) == *(ulong*)(b + MaskOffset) &&
        ((*(int*)(a + FlagsOffset) ^ *(int*)(b + FlagsOffset)) & ~SaRestorer) == 0;

    [LibraryImport("libc", EntryPoint = "sigaction")]
    private static partial int sigaction(int signal, byte* action, byte* oldAction);

    [LibraryImport("libc", EntryPoint = "kill")]
    private static partial int kill(int pid, int signal);
}
