using Xunit;

namespace CefKit.Tests;

/// <summary>
/// The file name of the helper: the default, or the one the runtime package passes on as a runtime configuration option
/// (CefKitHelperName).
/// </summary>
public class CefRuntimeHelperTests
{
    [Fact]
    public void TheNameOfTheRuntimeConfigurationComesFirst()
    {
        var standard = OperatingSystem.IsWindows() ? "cefkit-helper.exe" : "cefkit-helper";
        Assert.Equal(standard, CefRuntime.HelperFileName);

        AppContext.SetData("CefKit.HelperFileName", "myapp-cef.exe");
        try
        {
            Assert.Equal("myapp-cef.exe", CefRuntime.HelperFileName);
            AppContext.SetData("CefKit.HelperFileName", string.Empty);
            Assert.Equal(standard, CefRuntime.HelperFileName);
        }
        finally
        {
            AppContext.SetData("CefKit.HelperFileName", null);
        }
    }
}
