using System.Runtime.InteropServices;
using CefKit.Interop;
using Xunit;

namespace CefKit.Tests;

/// <summary>
/// The history of <see cref="CefBrowser"/> as CEF receives it: a fake cef_browser_t records which of its functions
/// were called, and with which object.
/// </summary>
public unsafe class CefBrowserHistoryTests : IDisposable
{
    private static readonly List<string> s_calls = [];
    private static int s_canGoBack;
    private static int s_canGoForward;

    private readonly FakeCefObject<cef_browser_t> _native = new();

    public CefBrowserHistoryTests()
    {
        var browser = _native.Ptr;
        browser->can_go_back = &CanGoBack;
        browser->can_go_forward = &CanGoForward;
        browser->go_back = &GoBack;
        browser->go_forward = &GoForward;
        s_calls.Clear();
    }

    public void Dispose() => _native.Dispose();

    [Fact]
    public void FlagsComeFromTheirFunctions()
    {
        using (var browser = new CefBrowser(_native.Ptr))
        {
            (s_canGoBack, s_canGoForward) = (1, 0);
            Assert.Equal((true, false), (browser.CanGoBack, browser.CanGoForward));
            (s_canGoBack, s_canGoForward) = (0, 1);
            Assert.Equal((false, true), (browser.CanGoBack, browser.CanGoForward));
        }

        Assert.Equal([Call("can_go_back"), Call("can_go_forward"), Call("can_go_back"), Call("can_go_forward")], s_calls);
        Assert.Equal(1, _native.Releases);
    }

    [Fact]
    public void StepsGoToTheirFunctions()
    {
        using (var browser = new CefBrowser(_native.Ptr))
        {
            browser.GoBack();
            browser.GoForward();
            browser.GoBack();
        }

        Assert.Equal([Call("go_back"), Call("go_forward"), Call("go_back")], s_calls);
        Assert.Equal(0, _native.AddRefs);
        Assert.Equal(1, _native.Releases);
    }

    private string Call(string name) => $"{name} {(nint)_native.Ptr:X}";

    private static void Record(string name, cef_browser_t* self) => s_calls.Add($"{name} {(nint)self:X}");

    [UnmanagedCallersOnly]
    private static int CanGoBack(cef_browser_t* self)
    {
        Record("can_go_back", self);
        return s_canGoBack;
    }

    [UnmanagedCallersOnly]
    private static int CanGoForward(cef_browser_t* self)
    {
        Record("can_go_forward", self);
        return s_canGoForward;
    }

    [UnmanagedCallersOnly]
    private static void GoBack(cef_browser_t* self) => Record("go_back", self);

    [UnmanagedCallersOnly]
    private static void GoForward(cef_browser_t* self) => Record("go_forward", self);
}
