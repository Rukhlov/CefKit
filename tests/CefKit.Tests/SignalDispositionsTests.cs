using System.Runtime.InteropServices;
using CefKit.Native;
using Xunit;

namespace CefKit.Tests;

/// <summary>
/// Saving the signal dispositions of the process and putting them back (<see cref="SignalDispositions"/>), which
/// <see cref="CefRuntime.Initialize"/> does around cef_initialize on Linux. Here another disposition of SIGUSR2
/// stands in for what Chromium does.
/// </summary>
public unsafe partial class SignalDispositionsTests
{
    private const int SigUsr2 = 12;
    private const nint Ignore = 1;

    [LinuxFact]
    public void AChangedDispositionIsFoundAndPutBack()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var saved = SignalDispositions.Capture();
        Assert.Empty(saved.Changed());

        var before = signal(SigUsr2, Ignore);
        Assert.NotEqual(Ignore, before);
        Assert.Equal(["SIGUSR2"], saved.Changed());

        Assert.Equal(["SIGUSR2"], saved.Restore());
        Assert.Empty(saved.Changed());

        // The disposition is the one from before: setting it again returns it as the previous one
        Assert.Equal(before, signal(SigUsr2, before));
    }

    [LinuxFact]
    public void NothingChangedMeansNothingIsPutBack()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var saved = SignalDispositions.Capture();
        Assert.Empty(saved.Restore());
    }

    [Fact]
    public void SignalsHaveTheirStandardNames()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Assert.Equal("SIGHUP", SignalDispositions.Name(1));
        Assert.Equal("SIGCHLD", SignalDispositions.Name(17));
        Assert.Equal("SIGSYS", SignalDispositions.Name(31));
        Assert.Equal("signal 40", SignalDispositions.Name(40));
    }

    [LibraryImport("libc", EntryPoint = "signal")]
    private static partial nint signal(int signal, nint handler);
}

/// <summary>
/// A test of Linux behavior: skipped on other systems.
/// </summary>
internal sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip = "Linux only";
        }
    }
}
