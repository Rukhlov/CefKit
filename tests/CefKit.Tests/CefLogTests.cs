using CefKit.Native;
using Xunit;

namespace CefKit.Tests;

/// <summary>
/// The CEF log without libcef: the severities a message may have, and where exceptions in callbacks go while CEF does
/// not run in the process.
/// </summary>
public class CefLogTests
{
    [Theory]
    [InlineData(CefLogSeverity.Default)]
    [InlineData(CefLogSeverity.Fatal)]
    [InlineData(CefLogSeverity.Disable)]
    public void OtherSeveritiesThanThoseOfAMessageAreRefused(CefLogSeverity severity)
    {
        // A fatal message would end the process
        Assert.Throws<ArgumentOutOfRangeException>(() => CefLog.Write(severity, "message"));
    }

    [Fact]
    public void WithoutCefAnExceptionInACallbackGoesToStandardError()
    {
        var error = Console.Error;
        using var captured = new StringWriter();
        Console.SetError(captured);
        try
        {
            CefRuntime.ReportCallbackException(new InvalidOperationException("Grüße ✓"));
        }
        finally
        {
            Console.SetError(error);
        }

        Assert.Contains("CefKit: exception in a CEF callback: System.InvalidOperationException: Grüße ✓", captured.ToString());
    }
}
