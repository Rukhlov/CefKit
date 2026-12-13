namespace CefKit;

/// <summary>
/// A popup that a page asks for (<see cref="CefLifeSpanHandler"/>.OnBeforePopup): what CEF tells about it, and what
/// the popup gets, as the handler sets it during the call.
/// </summary>
public sealed class CefPopupRequest
{
    internal CefPopupRequest(int popupId, string targetUrl, string targetFrameName, CefWindowOpenDisposition disposition, bool userGesture,
        CefPopupFeatures features)
    {
        PopupId = popupId;
        TargetUrl = targetUrl;
        TargetFrameName = targetFrameName;
        Disposition = disposition;
        UserGesture = userGesture;
        Features = features;
    }

    /// <summary>
    /// Identifies the popup among those of its opener; CefLifeSpanHandler.OnBeforePopupAborted reports it.
    /// </summary>
    public int PopupId { get; }

    /// <summary>
    /// The URL the popup is to load; may be empty.
    /// </summary>
    public string TargetUrl { get; }

    /// <summary>
    /// The window name that window.open or the target of a link gave; may be empty.
    /// </summary>
    public string TargetFrameName { get; }

    /// <summary>
    /// Where the page wants the popup: <see cref="CefWindowOpenDisposition.NewForegroundTab"/> for a link with
    /// target="_blank", <see cref="CefWindowOpenDisposition.NewPopup"/> for window.open with a size.
    /// </summary>
    public CefWindowOpenDisposition Disposition { get; }

    /// <summary>
    /// The popup comes from a user gesture (a click), not from a script on its own.
    /// </summary>
    public bool UserGesture { get; }

    /// <summary>
    /// The window features the page asked for.
    /// </summary>
    public CefPopupFeatures Features { get; }

    /// <summary>
    /// The window of the popup; null keeps CEF's, a top-level window at the position and size of
    /// <see cref="Features"/>, which an off-screen opener gets as well. <see cref="CefWindowInfo.Offscreen"/> keeps the
    /// popup off-screen; then its client needs a render handler.
    /// </summary>
    public CefWindowInfo? WindowInfo { get; set; }

    /// <summary>
    /// The client of the popup; null keeps the opener's. The popup gets the JavaScript channel of this client
    /// (<see cref="CefClient.ScriptChannel"/>).
    /// </summary>
    public CefClient? Client { get; set; }

    /// <summary>
    /// Settings of the popup over those of the opener: the values set here replace the opener's, the rest stay.
    /// </summary>
    public CefBrowserSettings? Settings { get; set; }

    // no_javascript_access is left as CEF gives it: with CEF 156 (and by its code Chromium 158) a window of
    // window.open whose opener is not suppressed never loads when it is set (Chromium leaves showing it to the
    // opener's renderer, which it told to ignore the window), and with a suppressed opener it changes nothing
}
