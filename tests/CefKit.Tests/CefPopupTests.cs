using System.Runtime.InteropServices;
using CefKit.Interop;
using CefKit.Native;
using Xunit;

namespace CefKit.Tests;

/// <summary>
/// Popups through cef_life_span_handler_t as CEF calls it: what the request carries, what the handler sets reaching
/// CEF's structs (no_javascript_access stays as CEF gave it), the references of the clients, and the aborted popup.
/// The clients have no JavaScript channel: its extra_info needs libcef.
/// </summary>
public unsafe class CefPopupTests : IDisposable
{
    private readonly FakeCefObject<cef_browser_t> _browser = new();
    private readonly FakeCefObject<cef_frame_t> _frame = new();
    private readonly NativeWindowInfo _windowInfo = new();
    private readonly CefClient _opener = new();
    private readonly cef_client_t* _openerStruct;
    private cef_browser_settings_t _settings;

    public CefPopupTests()
    {
        // CEF holds the opener's client, and passes it with a reference of its own
        _openerStruct = (cef_client_t*)_opener.AddRefNative();
        _settings = new cef_browser_settings_t { size = (nuint)sizeof(cef_browser_settings_t), windowless_frame_rate = 30, background_color = 0xFF102030 };
    }

    public void Dispose()
    {
        _openerStruct->@base.release(&_openerStruct->@base);
        _windowInfo.Dispose();
        _frame.Dispose();
        _browser.Dispose();
    }

    [Fact]
    public void TheRequestCarriesWhatCefTells()
    {
        var handler = new PopupHandler();
        var features = new cef_popup_features_t
        {
            size = (nuint)sizeof(cef_popup_features_t),
            x = 10,
            xSet = 1,
            y = 99,
            width = 320,
            widthSet = 1,
            height = 240,
            heightSet = 1,
            isPopup = 1,
        };

        var result = Call(handler, 7, "https://example.com/popup", "named", cef_window_open_disposition_t.CEF_WOD_NEW_POPUP, &features, noJavaScriptAccess: 1,
            out _, out var noJavaScriptAccess);

        Assert.Equal(1, result);
        var popup = handler.Request!;
        Assert.Equal((7, "https://example.com/popup", "named", CefWindowOpenDisposition.NewPopup, true),
            (popup.PopupId, popup.TargetUrl, popup.TargetFrameName, popup.Disposition, popup.UserGesture));
        Assert.Equal(new CefPopupFeatures(10, null, 320, 240, true), popup.Features);
        Assert.Null(popup.WindowInfo);
        Assert.Null(popup.Client);
        Assert.Null(popup.Settings);
        Assert.Equal(1, noJavaScriptAccess);
        Assert.Equal((1, 1), (_browser.Releases, _frame.Releases));
        Assert.Equal(1, _opener.NativeRefCount);
    }

    [Fact]
    public void AHandlerOfTheShortOverloadGetsItsArguments()
    {
        var handler = new ShortOverloadHandler();

        var result = Call(handler, 1, "https://example.com/", "target", cef_window_open_disposition_t.CEF_WOD_NEW_FOREGROUND_TAB, null, noJavaScriptAccess: 0,
            out var client, out _);

        Assert.Equal(0, result);
        Assert.Equal(("https://example.com/", "target", true), handler.Seen);
        Assert.True(client == _openerStruct);
        Assert.Equal(1, _opener.NativeRefCount);
    }

    [Fact]
    public void WhatTheHandlerSetsReachesCef()
    {
        var own = new CefClient();
        var ownStruct = (cef_client_t*)own.AddRefNative();
        var handler = new PopupHandler
        {
            Decide = popup =>
            {
                popup.WindowInfo = CefWindowInfo.Offscreen(parent: 0x1234, sharedTexture: true);
                popup.Client = own;
                popup.Settings = new CefBrowserSettings { WindowlessFrameRate = 15 };
                return false;
            },
        };

        var result = Call(handler, 2, "about:blank", string.Empty, cef_window_open_disposition_t.CEF_WOD_NEW_POPUP, null, noJavaScriptAccess: 0,
            out var client, out var noJavaScriptAccess);

        Assert.Equal(0, result);
        Assert.Equal((true, true, (nint)0x1234, default(CefRect), CefRuntimeStyle.Alloy), _windowInfo.Read());
        Assert.Equal(_windowInfo.Size, _windowInfo.NativeSize);
        Assert.Equal((15, 0xFF102030u), (_settings.windowless_frame_rate, _settings.background_color));
        Assert.Equal(0, noJavaScriptAccess);

        // CEF takes the new client with a reference of its own, and the opener's reference is released
        Assert.True(client == ownStruct);
        Assert.Equal(2, own.NativeRefCount);
        Assert.Equal(1, _opener.NativeRefCount);
        ownStruct->@base.release(&ownStruct->@base);
        ownStruct->@base.release(&ownStruct->@base);
    }

    [Fact]
    public void TheOpenersOwnClientIsNotPutBack()
    {
        // CEF takes a reference only for a pointer that changed: the same client given again would leak one
        var handler = new PopupHandler
        {
            Decide = popup =>
            {
                popup.Client = _opener;
                return false;
            },
        };

        var result = Call(handler, 3, "about:blank", string.Empty, cef_window_open_disposition_t.CEF_WOD_NEW_FOREGROUND_TAB, null, noJavaScriptAccess: 0,
            out var client, out _);

        Assert.Equal(0, result);
        Assert.True(client == _openerStruct);
        Assert.Equal(1, _opener.NativeRefCount);
    }

    [Fact]
    public void ACanceledPopupChangesNothing()
    {
        var own = new CefClient();
        var handler = new PopupHandler
        {
            Decide = popup =>
            {
                popup.WindowInfo = CefWindowInfo.Offscreen();
                popup.Client = own;
                popup.Settings = new CefBrowserSettings { WindowlessFrameRate = 15 };
                return true;
            },
        };
        var before = _windowInfo.Read();

        var result = Call(handler, 4, "about:blank", string.Empty, cef_window_open_disposition_t.CEF_WOD_NEW_POPUP, null, noJavaScriptAccess: 0,
            out var client, out var noJavaScriptAccess);

        Assert.Equal(1, result);
        Assert.Equal(before, _windowInfo.Read());
        Assert.Equal(30, _settings.windowless_frame_rate);
        Assert.Equal(0, noJavaScriptAccess);
        Assert.True(client == _openerStruct);
        Assert.Equal(0, own.NativeRefCount);
        Assert.Equal(1, _opener.NativeRefCount);
    }

    [Fact]
    public void AnAbortedPopupReachesTheHandler()
    {
        var handler = new PopupHandler();
        var native = (cef_life_span_handler_t*)handler.AddRefNative();

        native->on_before_popup_aborted(native, _browser.Ptr, 11);

        Assert.Equal(11, handler.Aborted);
        Assert.Equal(1, _browser.Releases);
        native->@base.release(&native->@base);
    }

    /// <summary>
    /// Calls on_before_popup as CEF does: the opener's client with a reference for the receiver, no extra_info, the
    /// window info and settings of CEF to change.
    /// </summary>
    private int Call(CefLifeSpanHandler handler, int popupId, string url, string frameName, cef_window_open_disposition_t disposition,
        cef_popup_features_t* features, int noJavaScriptAccess, out cef_client_t* client, out int noJavaScriptAccessAfter)
    {
        var native = (cef_life_span_handler_t*)handler.AddRefNative();
        _openerStruct->@base.add_ref(&_openerStruct->@base);
        var clientArgument = _openerStruct;
        cef_dictionary_value_t* extraInfo = null;
        var access = noJavaScriptAccess;
        int result;
        fixed (char* urlChars = url)
        fixed (char* nameChars = frameName)
        fixed (cef_browser_settings_t* settings = &_settings)
        {
            var urlValue = CefStrings.View(urlChars, url);
            var nameValue = CefStrings.View(nameChars, frameName);
            result = native->on_before_popup(native, _browser.Ptr, _frame.Ptr, popupId, &urlValue, &nameValue, disposition, 1, features, _windowInfo.Ptr,
                &clientArgument, settings, &extraInfo, &access);
        }

        native->@base.release(&native->@base);
        Assert.True(extraInfo == null);
        client = clientArgument;
        noJavaScriptAccessAfter = access;
        return result;
    }

    private sealed class PopupHandler : CefLifeSpanHandler
    {
        public Func<CefPopupRequest, bool>? Decide { get; init; }

        public CefPopupRequest? Request { get; private set; }

        public int Aborted { get; private set; } = -1;

        protected override bool OnBeforePopup(CefBrowser browser, CefFrame frame, CefPopupRequest popup)
        {
            Request = popup;
            return Decide?.Invoke(popup) ?? true;
        }

        protected override void OnBeforePopupAborted(CefBrowser browser, int popupId) => Aborted = popupId;
    }

    private sealed class ShortOverloadHandler : CefLifeSpanHandler
    {
        public (string Url, string FrameName, bool UserGesture)? Seen { get; private set; }

        protected override bool OnBeforePopup(CefBrowser browser, CefFrame frame, string targetUrl, string targetFrameName, bool userGesture)
        {
            Seen = (targetUrl, targetFrameName, userGesture);
            return false;
        }
    }

    /// <summary>
    /// The platform cef_window_info_t of a popup as CEF fills it: a top-level window at the size of the features, Alloy
    /// style; no window name, so that nothing calls into libcef.
    /// </summary>
    private sealed class NativeWindowInfo : IDisposable
    {
        public NativeWindowInfo()
        {
            if (OperatingSystem.IsWindows())
            {
                var info = (Interop.Windows.cef_window_info_t*)NativeMemory.AllocZeroed((nuint)sizeof(Interop.Windows.cef_window_info_t));
                info->size = (nuint)sizeof(Interop.Windows.cef_window_info_t);
                info->style = 0x16CF0000;
                info->bounds = new cef_rect_t { x = 10, y = 20, width = 320, height = 240 };
                info->runtime_style = cef_runtime_style_t.CEF_RUNTIME_STYLE_ALLOY;
                Ptr = info;
                Size = info->size;
            }
            else
            {
                var info = (Interop.Linux.cef_window_info_t*)NativeMemory.AllocZeroed((nuint)sizeof(Interop.Linux.cef_window_info_t));
                info->size = (nuint)sizeof(Interop.Linux.cef_window_info_t);
                info->bounds = new cef_rect_t { x = 10, y = 20, width = 320, height = 240 };
                info->runtime_style = cef_runtime_style_t.CEF_RUNTIME_STYLE_ALLOY;
                Ptr = info;
                Size = info->size;
            }
        }

        public void* Ptr { get; }

        public nuint Size { get; }

        public nuint NativeSize => OperatingSystem.IsWindows() ? ((Interop.Windows.cef_window_info_t*)Ptr)->size : ((Interop.Linux.cef_window_info_t*)Ptr)->size;

        public (bool Windowless, bool SharedTexture, nint Parent, CefRect Bounds, CefRuntimeStyle Style) Read()
        {
            if (OperatingSystem.IsWindows())
            {
                var info = (Interop.Windows.cef_window_info_t*)Ptr;
                return (info->windowless_rendering_enabled != 0, info->shared_texture_enabled != 0, info->parent_window, CefRect.FromNative(info->bounds),
                    (CefRuntimeStyle)info->runtime_style);
            }

            var linux = (Interop.Linux.cef_window_info_t*)Ptr;
            return (linux->windowless_rendering_enabled != 0, linux->shared_texture_enabled != 0, linux->parent_window, CefRect.FromNative(linux->bounds),
                (CefRuntimeStyle)linux->runtime_style);
        }

        public void Dispose() => NativeMemory.Free(Ptr);
    }
}
