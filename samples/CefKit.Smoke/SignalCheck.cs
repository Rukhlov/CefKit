using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using CefKit;

namespace CefKit.Smoke;

/// <summary>
/// Linux: the signal handlers of the .NET runtime still work after CEF was initialized. Chromium's browser process
/// replaces the SIGCHLD handler with an empty one, and .NET then never learns that a child process of the application
/// has exited; CefKit puts the handlers back (<see cref="CefSettings.RestoreSignalHandlers"/>). Checked by behavior:
/// a child started before the initialization and one started at the end of the run both exit and
/// <see cref="Process"/> sees it, no child of this process is left a zombie (Chromium still waits for its own
/// sub-processes, the crashed render process among them), and a managed null dereference, which arrives as SIGSEGV,
/// still throws <see cref="NullReferenceException"/>. Chromium takes no further signal later in the run: the set of
/// caught signals at the end is the one right after the initialization.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class SignalCheck : IDisposable
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(5);

    private readonly Process _early;
    private string _caught = string.Empty;

    private SignalCheck(Process early)
    {
        _early = early;
    }

    /// <summary>
    /// Call before <see cref="CefRuntime.Initialize"/>: starts a child process that outlives the initialization.
    /// </summary>
    public static SignalCheck Start() => new(Process.Start("sleep", "1"));

    /// <summary>
    /// Call right after <see cref="CefRuntime.Initialize"/>.
    /// </summary>
    public void Initialized() => _caught = CaughtSignals();

    /// <summary>
    /// Call at the end of the run, before <see cref="CefRuntime.Shutdown"/>.
    /// </summary>
    public void Finish(Report report)
    {
        var restored = CefRuntime.RestoredSignals;
        report.Info($"signal handlers put back after initialization: {(restored.Count > 0 ? string.Join(", ", restored) : "none")}");
        var caught = CaughtSignals();
        report.Check($"caught signals since the initialization: {(caught == _caught ? $"the same ({caught})" : $"{_caught} became {caught}")}", caught == _caught);

        var clock = Stopwatch.StartNew();
        var seen = _early.WaitForExit(ExitTimeout);
        report.Check($"child process started before the initialization: exit {(seen ? $"seen, code {_early.ExitCode}" : $"not seen in {clock.ElapsedMilliseconds} ms")}", seen);

        clock.Restart();
        using var late = Process.Start("true");
        seen = late.WaitForExit(ExitTimeout);
        report.Check($"child process started after it: exit {(seen ? $"seen in {clock.ElapsedMilliseconds} ms" : $"not seen in {clock.ElapsedMilliseconds} ms")}", seen);

        // Chromium waits for an exited sub-process a moment after its exit: a zombie that stays is one nobody waits for
        var zombies = Zombies();
        for (clock.Restart(); zombies.Count > 0 && clock.Elapsed < ExitTimeout; zombies = Zombies())
        {
            Thread.Sleep(50);
        }

        report.Check($"zombie children: {(zombies.Count > 0 ? string.Join(", ", zombies) : "none")}", zombies.Count == 0);

        var thrown = false;
        try
        {
            _ = Length(null);
        }
        catch (NullReferenceException)
        {
            thrown = true;
        }

        report.Check("null dereference throws NullReferenceException", thrown);
    }

    public void Dispose() => _early.Dispose();

    // Mask of the signals the process has handlers for: SigCgt of /proc/self/status
    private static string CaughtSignals() =>
        File.ReadLines("/proc/self/status").FirstOrDefault(l => l.StartsWith("SigCgt:", StringComparison.Ordinal))?["SigCgt:".Length..].Trim() ?? "?";

    // No null check in the compiled code: the read of the array length faults and the runtime gets SIGSEGV
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Length(int[]? array) => array!.Length;

    /// <summary>
    /// Children of this process that exited and were not waited for, as "name (pid)".
    /// </summary>
    private static List<string> Zombies()
    {
        var self = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var zombies = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories("/proc"))
        {
            var pid = Path.GetFileName(directory);
            if (!int.TryParse(pid, out _))
            {
                continue;
            }

            try
            {
                // "pid (comm) state parent ...": the name may hold spaces and brackets, the fields follow the last one
                var stat = File.ReadAllText(Path.Combine(directory, "stat"));
                var (open, close) = (stat.IndexOf('('), stat.LastIndexOf(')'));
                var fields = stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (open >= 0 && close > open && fields.Length > 1 && fields[0] == "Z" && fields[1] == self)
                {
                    zombies.Add($"{stat[(open + 1)..close]} ({pid})");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The process is gone
            }
        }

        return zombies;
    }
}
