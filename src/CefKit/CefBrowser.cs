using CefKit.Interop;

namespace CefKit;

/// <summary>
/// A browser (cef_browser_t). In the browser process its methods may be called on any thread unless noted.
/// </summary>
public sealed unsafe class CefBrowser : CefObject
{
    internal CefBrowser(cef_browser_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// Unique id of the browser in the process; wrappers of the same browser share it.
    /// </summary>
    public int Identifier
    {
        get
        {
            var self = Self;
            return self->get_identifier(self);
        }
    }

    /// <summary>
    /// The browser is not closed yet.
    /// </summary>
    public bool IsValid
    {
        get
        {
            var self = Self;
            return self->is_valid(self) != 0;
        }
    }

    /// <summary>
    /// The browser is loading.
    /// </summary>
    public bool IsLoading
    {
        get
        {
            var self = Self;
            return self->is_loading(self) != 0;
        }
    }

    /// <summary>
    /// A document has been loaded.
    /// </summary>
    public bool HasDocument
    {
        get
        {
            var self = Self;
            return self->has_document(self) != 0;
        }
    }

    /// <summary>
    /// The history has an entry before the current one. CEF keeps the value from the last change of the loading state
    /// (canGoBack of CefLoadHandler.OnLoadingStateChange) and counts every entry: it is also true when
    /// <see cref="GoBack"/> steps over all of them and goes nowhere.
    /// </summary>
    public bool CanGoBack
    {
        get
        {
            var self = Self;
            return self->can_go_back(self) != 0;
        }
    }

    /// <summary>
    /// The history has an entry after the current one. CEF keeps the value from the last change of the loading state
    /// (canGoForward of CefLoadHandler.OnLoadingStateChange).
    /// </summary>
    public bool CanGoForward
    {
        get
        {
            var self = Self;
            return self->can_go_forward(self) != 0;
        }
    }

    private cef_browser_t* Self => (cef_browser_t*)NativePtr;

    /// <summary>
    /// Navigates back in the history as the back button of Chrome does: over the entries that a page left without a
    /// user gesture, by a navigation or history.pushState of its own (a page that leads on by itself, such as / to
    /// /login on load); history.back() of the page does not skip them. Does nothing when no entry is left to go to,
    /// whatever <see cref="CanGoBack"/> says. The navigation is asynchronous: CefDisplayHandler.OnAddressChange and the
    /// load handler report it.
    /// </summary>
    public void GoBack()
    {
        var self = Self;
        self->go_back(self);
    }

    /// <summary>
    /// Navigates forward in the history, over the same entries as <see cref="GoBack"/>. Does nothing when there is no
    /// entry after the current one. The navigation is asynchronous, as with <see cref="GoBack"/>.
    /// </summary>
    public void GoForward()
    {
        var self = Self;
        self->go_forward(self);
    }

    /// <summary>
    /// The browser host, used in the browser process.
    /// </summary>
    public CefBrowserHost GetHost()
    {
        var self = Self;
        return new CefBrowserHost(self->get_host(self));
    }

    /// <summary>
    /// The main frame, or null while the browser is closing.
    /// </summary>
    public CefFrame? GetMainFrame()
    {
        var self = Self;
        return CefFrame.From(self->get_main_frame(self));
    }

    /// <summary>
    /// Reloads the page.
    /// </summary>
    public void Reload()
    {
        var self = Self;
        self->reload(self);
    }

    /// <summary>
    /// Reloads the page bypassing the cache.
    /// </summary>
    public void ReloadIgnoreCache()
    {
        var self = Self;
        self->reload_ignore_cache(self);
    }

    /// <summary>
    /// Stops loading.
    /// </summary>
    public void StopLoad()
    {
        var self = Self;
        self->stop_load(self);
    }

    /// <summary>
    /// Another reference to the same browser that stays valid after this one is disposed.
    /// </summary>
    public CefBrowser Clone() => new((cef_browser_t*)AddRefNative());

    internal static CefBrowser? From(cef_browser_t* ptr) => ptr == null ? null : new CefBrowser(ptr);
}

/// <summary>
/// A frame of a page (cef_frame_t).
/// </summary>
public sealed unsafe class CefFrame : CefObject
{
    internal CefFrame(cef_frame_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// The frame still exists.
    /// </summary>
    public bool IsValid
    {
        get
        {
            var self = Self;
            return self->is_valid(self) != 0;
        }
    }

    /// <summary>
    /// The main frame of its browser.
    /// </summary>
    public bool IsMain
    {
        get
        {
            var self = Self;
            return self->is_main(self) != 0;
        }
    }

    /// <summary>
    /// URL of the current document.
    /// </summary>
    public string Url
    {
        get
        {
            var self = Self;
            return Native.CefStrings.ReadUserFree(self->get_url(self)) ?? string.Empty;
        }
    }

    private cef_frame_t* Self => (cef_frame_t*)NativePtr;

    /// <summary>
    /// Navigates the frame.
    /// </summary>
    public void LoadUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var self = Self;
        fixed (char* chars = url)
        {
            var value = Native.CefStrings.View(chars, url);
            self->load_url(self, &value);
        }
    }

    /// <summary>
    /// Runs JavaScript in the frame without waiting for a result.
    /// </summary>
    public void ExecuteJavaScript(string code, string? scriptUrl = null, int startLine = 1)
    {
        ArgumentNullException.ThrowIfNull(code);
        var self = Self;
        fixed (char* codeChars = code)
        fixed (char* urlChars = scriptUrl)
        {
            var codeValue = Native.CefStrings.View(codeChars, code);
            var urlValue = Native.CefStrings.View(urlChars, scriptUrl);
            self->execute_java_script(self, &codeValue, &urlValue, startLine);
        }
    }

    /// <summary>
    /// Another reference to the same frame that stays valid after this one is disposed.
    /// </summary>
    public CefFrame Clone() => new((cef_frame_t*)AddRefNative());

    /// <summary>
    /// Globally unique identifier of the frame object: the id of its render process host and the frame token. A new
    /// document can come with a new frame object, and so with a new identifier (always across origins and after a
    /// crash). Empty while the frame does not exist yet.
    /// </summary>
    public string Identifier
    {
        get
        {
            var self = Self;
            return Native.CefStrings.ReadUserFree(self->get_identifier(self)) ?? string.Empty;
        }
    }

    /// <summary>
    /// Render process: the main world context of the document, created now if it does not exist yet (which calls
    /// OnContextCreated before this returns).
    /// </summary>
    internal Channel.CefV8Context? GetV8Context()
    {
        var self = Self;
        return Channel.CefV8Context.From(self->get_v8_context(self));
    }

    /// <summary>
    /// Sends a message to the process at the other end of the frame; the message is invalid afterwards.
    /// </summary>
    internal void SendProcessMessage(cef_process_id_t target, Channel.CefProcessMessage message)
    {
        var self = Self;

        // CEF takes ownership of the reference to the message
        self->send_process_message(self, target, (cef_process_message_t*)message.AddRefNative());
    }

    internal static CefFrame? From(cef_frame_t* ptr) => ptr == null ? null : new CefFrame(ptr);
}
