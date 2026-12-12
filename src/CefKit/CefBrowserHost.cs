using CefKit.Interop;
using CefKit.Native;

namespace CefKit;

/// <summary>
/// The browser-process side of a browser (cef_browser_host_t).
/// </summary>
public sealed unsafe class CefBrowserHost : CefObject
{
    internal CefBrowserHost(cef_browser_host_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// The browser window: the child window of a windowed browser (HWND on Windows, X11 window on Linux), the
    /// parent given at creation for a windowless one.
    /// </summary>
    public nint WindowHandle
    {
        get
        {
            var self = Self;
            return self->get_window_handle(self);
        }
    }

    /// <summary>
    /// Zoom level: 0 is 100 %, each step is a factor of 1.2. Call on the UI thread.
    /// </summary>
    public double ZoomLevel
    {
        get
        {
            var self = Self;
            return self->get_zoom_level(self);
        }

        set
        {
            var self = Self;
            self->set_zoom_level(self, value);
        }
    }

    /// <summary>
    /// Audio of the browser is muted.
    /// </summary>
    public bool IsAudioMuted
    {
        get
        {
            var self = Self;
            return self->is_audio_muted(self) != 0;
        }
    }

    private cef_browser_host_t* Self => (cef_browser_host_t*)NativePtr;

    /// <summary>
    /// Creates a browser asynchronously: <see cref="CefLifeSpanHandler"/> reports it when it exists.
    /// Returns false if the request failed.
    /// </summary>
    public static bool CreateBrowser(CefWindowInfo windowInfo, CefClient client, string url,
        CefBrowserSettings? settings = null, CefRequestContext? requestContext = null) =>
        CreateBrowser(windowInfo, client, url, settings, requestContext, extraInfo: null);

    /// <summary>
    /// <see cref="CreateBrowser(CefWindowInfo, CefClient, string, CefBrowserSettings?, CefRequestContext?)"/> with
    /// extra_info for the render process side (OnBrowserCreated): the prototype of the JavaScript channel.
    /// </summary>
    internal static bool CreateBrowser(CefWindowInfo windowInfo, CefClient client, string url,
        CefBrowserSettings? settings, CefRequestContext? requestContext, Channel.CefDictionaryValue? extraInfo)
    {
        ArgumentNullException.ThrowIfNull(windowInfo);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(url);
        var info = windowInfo.ToNative();
        var nativeSettings = default(cef_browser_settings_t);
        try
        {
            (settings ?? new CefBrowserSettings()).CopyTo(&nativeSettings);
            fixed (char* chars = url)
            {
                var urlValue = CefStrings.View(chars, url);

                // CEF takes ownership of the references to the client, extra_info and the request context
                var context = requestContext is null ? null : (cef_request_context_t*)requestContext.AddRefNative();
                var extra = extraInfo is null ? null : (cef_dictionary_value_t*)extraInfo.AddRefNative();
                return Methods.cef_browser_host_create_browser(info, (cef_client_t*)client.AddRefNative(), &urlValue,
                    &nativeSettings, extra, context) != 0;
            }
        }
        finally
        {
            CefWindowInfo.FreeNative(info);
        }
    }

    /// <summary>
    /// The browser of this host.
    /// </summary>
    public CefBrowser GetBrowser()
    {
        var self = Self;
        return new CefBrowser(self->get_browser(self));
    }

    /// <summary>
    /// Requests closing; with forceClose the page cannot cancel it. <see cref="CefLifeSpanHandler"/> reports the end.
    /// </summary>
    public void CloseBrowser(bool forceClose)
    {
        var self = Self;
        self->close_browser(self, forceClose ? 1 : 0);
    }

    /// <summary>
    /// The request context of the browser.
    /// </summary>
    public CefRequestContext? GetRequestContext()
    {
        var self = Self;
        var context = self->get_request_context(self);
        return context == null ? null : new CefRequestContext(context);
    }

    /// <summary>
    /// Gives or takes keyboard focus.
    /// </summary>
    public void SetFocus(bool focus)
    {
        var self = Self;
        self->set_focus(self, focus ? 1 : 0);
    }

    /// <summary>
    /// Off-screen: the view size changed, CEF asks <see cref="CefRenderHandler"/> for it again.
    /// </summary>
    public void WasResized()
    {
        var self = Self;
        self->was_resized(self);
    }

    /// <summary>
    /// Off-screen: the view was hidden or shown.
    /// </summary>
    public void WasHidden(bool hidden)
    {
        var self = Self;
        self->was_hidden(self, hidden ? 1 : 0);
    }

    /// <summary>
    /// Off-screen: the screen information (scale) changed.
    /// </summary>
    public void NotifyScreenInfoChanged()
    {
        var self = Self;
        self->notify_screen_info_changed(self);
    }

    /// <summary>
    /// Off-screen: requests a repaint.
    /// </summary>
    public void Invalidate(CefPaintElementType type = CefPaintElementType.View)
    {
        var self = Self;
        self->invalidate(self, (cef_paint_element_type_t)type);
    }

    /// <summary>
    /// Off-screen: frame rate limit, 1-60 (higher with external begin frames).
    /// </summary>
    public void SetWindowlessFrameRate(int frameRate)
    {
        var self = Self;
        self->set_windowless_frame_rate(self, frameRate);
    }

    /// <summary>
    /// Sends a key event to the page. Any thread: CEF posts input events to the UI thread.
    /// </summary>
    public void SendKeyEvent(in CefKeyEvent keyEvent)
    {
        var self = Self;
        var native = keyEvent.ToNative();
        self->send_key_event(self, &native);
    }

    /// <summary>
    /// Sends a press (mouseUp false) or a release of a mouse button at the point of the event. clickCount is 1; a double
    /// click is a second press and release with 2.
    /// </summary>
    public void SendMouseClickEvent(in CefMouseEvent mouseEvent, CefMouseButtonType button, bool mouseUp, int clickCount = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(clickCount, 1);
        var self = Self;
        var native = mouseEvent.ToNative();
        self->send_mouse_click_event(self, &native, (cef_mouse_button_type_t)button, mouseUp ? 1 : 0, clickCount);
    }

    /// <summary>
    /// Sends a move of the mouse to the point of the event; mouseLeave: the mouse left the view. The flags of the buttons
    /// held say which buttons are down during the move (MouseEvent.buttons in the page).
    /// </summary>
    public void SendMouseMoveEvent(in CefMouseEvent mouseEvent, bool mouseLeave = false)
    {
        var self = Self;
        var native = mouseEvent.ToNative();
        self->send_mouse_move_event(self, &native, mouseLeave ? 1 : 0);
    }

    /// <summary>
    /// Sends a turn of the mouse wheel at the point of the event: deltaY greater than 0 scrolls up, deltaX greater than 0
    /// left; zeros do nothing. Units: on Windows WHEEL_DELTA (120) per notch, which CEF scales by the system's lines and
    /// characters per notch; on Linux pixels as given, Chromium counts 120 as a notch. Off-screen browsers scroll inside
    /// popup widgets with <see cref="CefRenderHandler"/> GetScreenPoint implemented.
    /// </summary>
    public void SendMouseWheelEvent(in CefMouseEvent mouseEvent, int deltaX, int deltaY)
    {
        var self = Self;
        var native = mouseEvent.ToNative();
        self->send_mouse_wheel_event(self, &native, deltaX, deltaY);
    }

    /// <summary>
    /// Tells the browser that the mouse capture was lost. CEF 156 does nothing with it: no platform implements it
    /// (CefBrowserPlatformDelegate::SendCaptureLostEvent is NOTIMPLEMENTED); a drag ends with a button release.
    /// </summary>
    public void SendCaptureLostEvent()
    {
        var self = Self;
        self->send_capture_lost_event(self);
    }

    /// <summary>
    /// Off-screen: inserts the text into the focused element of the page as an input method commits it, whatever the
    /// keyboard layout. Ignored by windowed browsers.
    /// </summary>
    public void ImeCommitText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var self = Self;

        // The replacement range and the cursor position are for macOS only (cef_browser.h): CefRange::InvalidRange() and 0
        var range = new cef_range_t { from = uint.MaxValue, to = uint.MaxValue };
        fixed (char* chars = text)
        {
            var value = CefStrings.View(chars, text);
            self->ime_commit_text(self, &value, &range, 0);
        }
    }

    /// <summary>
    /// Mutes or unmutes the audio of the browser.
    /// </summary>
    public void SetAudioMuted(bool muted)
    {
        var self = Self;
        self->set_audio_muted(self, muted ? 1 : 0);
    }

    /// <summary>
    /// Sends a DevTools protocol message (UTF-8 JSON with id, method and params). Call on the UI thread.
    /// Results arrive at the observers added with <see cref="AddDevToolsMessageObserver"/>.
    /// </summary>
    public bool SendDevToolsMessage(ReadOnlySpan<byte> utf8Json)
    {
        var self = Self;
        fixed (byte* message = utf8Json)
        {
            return self->send_dev_tools_message(self, message, (nuint)utf8Json.Length) != 0;
        }
    }

    /// <summary>
    /// Adds a DevTools message observer; it stays registered until the registration is disposed. Call on the UI thread.
    /// </summary>
    public CefRegistration? AddDevToolsMessageObserver(CefDevToolsMessageObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var self = Self;
        var registration = self->add_dev_tools_message_observer(self, (cef_dev_tools_message_observer_t*)observer.AddRefNative());
        return registration == null ? null : new CefRegistration(registration);
    }
}

/// <summary>
/// A registration (cef_registration_t): disposing it unregisters.
/// </summary>
public sealed unsafe class CefRegistration : CefObject
{
    internal CefRegistration(cef_registration_t* ptr)
        : base(ptr)
    {
    }
}
