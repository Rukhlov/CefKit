using System.Runtime.InteropServices;
using CefKit.Interop;

namespace CefKit;

/// <summary>
/// Modifier keys and mouse buttons held during an input event, and properties of the event (cef_event_flags_t). On a
/// mouse event the button flags say which buttons are held: the page sees them in MouseEvent.buttons.
/// </summary>
[Flags]
public enum CefEventFlags : uint
{
    /// <summary>
    /// Nothing held.
    /// </summary>
    None = (uint)cef_event_flags_t.EVENTFLAG_NONE,

    /// <summary>
    /// Caps Lock is on.
    /// </summary>
    CapsLockOn = (uint)cef_event_flags_t.EVENTFLAG_CAPS_LOCK_ON,

    /// <summary>
    /// Shift is held.
    /// </summary>
    ShiftDown = (uint)cef_event_flags_t.EVENTFLAG_SHIFT_DOWN,

    /// <summary>
    /// Ctrl is held.
    /// </summary>
    ControlDown = (uint)cef_event_flags_t.EVENTFLAG_CONTROL_DOWN,

    /// <summary>
    /// Alt is held.
    /// </summary>
    AltDown = (uint)cef_event_flags_t.EVENTFLAG_ALT_DOWN,

    /// <summary>
    /// The left mouse button is held.
    /// </summary>
    LeftMouseButton = (uint)cef_event_flags_t.EVENTFLAG_LEFT_MOUSE_BUTTON,

    /// <summary>
    /// The middle mouse button is held.
    /// </summary>
    MiddleMouseButton = (uint)cef_event_flags_t.EVENTFLAG_MIDDLE_MOUSE_BUTTON,

    /// <summary>
    /// The right mouse button is held.
    /// </summary>
    RightMouseButton = (uint)cef_event_flags_t.EVENTFLAG_RIGHT_MOUSE_BUTTON,

    /// <summary>
    /// The command key of macOS is held.
    /// </summary>
    CommandDown = (uint)cef_event_flags_t.EVENTFLAG_COMMAND_DOWN,

    /// <summary>
    /// Num Lock is on.
    /// </summary>
    NumLockOn = (uint)cef_event_flags_t.EVENTFLAG_NUM_LOCK_ON,

    /// <summary>
    /// The key is on the numeric keypad.
    /// </summary>
    IsKeyPad = (uint)cef_event_flags_t.EVENTFLAG_IS_KEY_PAD,

    /// <summary>
    /// The left one of a pair of keys (Shift, Ctrl, Alt).
    /// </summary>
    IsLeft = (uint)cef_event_flags_t.EVENTFLAG_IS_LEFT,

    /// <summary>
    /// The right one of a pair of keys (Shift, Ctrl, Alt).
    /// </summary>
    IsRight = (uint)cef_event_flags_t.EVENTFLAG_IS_RIGHT,

    /// <summary>
    /// AltGr is held.
    /// </summary>
    AltGrDown = (uint)cef_event_flags_t.EVENTFLAG_ALTGR_DOWN,

    /// <summary>
    /// The key event repeats a held key.
    /// </summary>
    IsRepeat = (uint)cef_event_flags_t.EVENTFLAG_IS_REPEAT,

    /// <summary>
    /// Wheel deltas are precise pixels, as of a touchpad.
    /// </summary>
    PrecisionScrollingDelta = (uint)cef_event_flags_t.EVENTFLAG_PRECISION_SCROLLING_DELTA,

    /// <summary>
    /// The wheel scrolls by pages.
    /// </summary>
    ScrollByPage = (uint)cef_event_flags_t.EVENTFLAG_SCROLL_BY_PAGE,
}

/// <summary>
/// A mouse button (cef_mouse_button_type_t).
/// </summary>
public enum CefMouseButtonType
{
    /// <summary>
    /// The left button.
    /// </summary>
    Left = (int)cef_mouse_button_type_t.MBT_LEFT,

    /// <summary>
    /// The middle button (the wheel).
    /// </summary>
    Middle = (int)cef_mouse_button_type_t.MBT_MIDDLE,

    /// <summary>
    /// The right button.
    /// </summary>
    Right = (int)cef_mouse_button_type_t.MBT_RIGHT,
}

/// <summary>
/// A mouse event (cef_mouse_event_t): a point relative to the upper-left corner of the view, in the coordinates of the
/// view (DIP for an off-screen browser, like <see cref="CefRenderHandler"/> GetViewRect), and the modifier keys and mouse
/// buttons held.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CefMouseEvent(int X, int Y, CefEventFlags Modifiers = CefEventFlags.None)
{
    internal cef_mouse_event_t ToNative() => new() { x = X, y = Y, modifiers = (uint)Modifiers };
}

/// <summary>
/// What a key event reports (cef_key_event_type_t). A key that types a character is RawKeyDown, Char and KeyUp; a key
/// without text and a shortcut are RawKeyDown and KeyUp.
/// </summary>
public enum CefKeyEventType
{
    /// <summary>
    /// The key went down: keydown in the page.
    /// </summary>
    RawKeyDown = (int)cef_key_event_type_t.KEYEVENT_RAWKEYDOWN,

    /// <summary>
    /// The key was pressed; CEF on Windows and Linux makes it the same key press as RawKeyDown.
    /// </summary>
    KeyDown = (int)cef_key_event_type_t.KEYEVENT_KEYDOWN,

    /// <summary>
    /// The key went up: keyup in the page.
    /// </summary>
    KeyUp = (int)cef_key_event_type_t.KEYEVENT_KEYUP,

    /// <summary>
    /// A character was typed: keypress and text input in the page. A key press may type no character or several.
    /// </summary>
    Char = (int)cef_key_event_type_t.KEYEVENT_CHAR,
}

/// <summary>
/// A key event (cef_key_event_t). Chromium takes KeyboardEvent.keyCode and KeyboardEvent.key from
/// <see cref="WindowsKeyCode"/> with the modifiers, KeyboardEvent.code from <see cref="NativeKeyCode"/>.
/// </summary>
public readonly record struct CefKeyEvent
{
    /// <summary>
    /// What the event reports.
    /// </summary>
    public CefKeyEventType Type { get; init; }

    /// <summary>
    /// Modifier keys held and properties of the key.
    /// </summary>
    public CefEventFlags Modifiers { get; init; }

    /// <summary>
    /// The Windows virtual-key code of the key (0x0D Enter, 0x41 for A). In a Char event on Windows: the character typed,
    /// as WM_CHAR gives it.
    /// </summary>
    public int WindowsKeyCode { get; init; }

    /// <summary>
    /// The platform code of the physical key: on Linux the XKB key code (the evdev code + 8: 38 for KeyA), on Windows the
    /// scan code (0x1E for KeyA; 0xE0 in the high byte for extended keys, 0xE04D for ArrowRight). 0 leaves
    /// KeyboardEvent.code empty.
    /// </summary>
    public int NativeKeyCode { get; init; }

    /// <summary>
    /// Windows: a system key (Alt combinations, WM_SYSKEYDOWN and WM_SYSCHAR). Always false on other platforms.
    /// </summary>
    public bool IsSystemKey { get; init; }

    /// <summary>
    /// The character typed. In a Char event CEF takes it from here on Linux and from <see cref="WindowsKeyCode"/> on
    /// Windows: set both.
    /// </summary>
    public char Character { get; init; }

    /// <summary>
    /// The character without the modifiers held, except Shift.
    /// </summary>
    public char UnmodifiedCharacter { get; init; }

    /// <summary>
    /// In events CEF reports: the focus is on an editable field of the page. Not used when sending.
    /// </summary>
    public bool FocusOnEditableField { get; init; }

    internal unsafe cef_key_event_t ToNative() => new()
    {
        size = (nuint)sizeof(cef_key_event_t),
        type = (cef_key_event_type_t)Type,
        modifiers = (uint)Modifiers,
        windows_key_code = WindowsKeyCode,
        native_key_code = NativeKeyCode,
        is_system_key = IsSystemKey ? 1 : 0,
        character = Character,
        unmodified_character = UnmodifiedCharacter,
        focus_on_editable_field = FocusOnEditableField ? 1 : 0,
    };
}
