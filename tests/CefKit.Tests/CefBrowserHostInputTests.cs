using System.Runtime.InteropServices;
using CefKit.Interop;
using Xunit;

namespace CefKit.Tests;

/// <summary>
/// Input events of <see cref="CefBrowserHost"/> as CEF receives them: a fake cef_browser_host_t records the arguments
/// of its input functions.
/// </summary>
public unsafe class CefBrowserHostInputTests : IDisposable
{
    private static cef_key_event_t s_key;
    private static cef_mouse_event_t s_mouse;
    private static cef_mouse_button_type_t s_button;
    private static int s_mouseUp;
    private static int s_clickCount;
    private static int s_mouseLeave;
    private static int s_deltaX;
    private static int s_deltaY;
    private static int s_captureLost;
    private static string? s_text;
    private static cef_range_t? s_range;
    private static int s_cursorPosition;

    private readonly FakeCefObject<cef_browser_host_t> _native = new();

    public CefBrowserHostInputTests()
    {
        var host = _native.Ptr;
        host->send_key_event = &SendKeyEvent;
        host->send_mouse_click_event = &SendMouseClickEvent;
        host->send_mouse_move_event = &SendMouseMoveEvent;
        host->send_mouse_wheel_event = &SendMouseWheelEvent;
        host->send_capture_lost_event = &SendCaptureLostEvent;
        host->ime_commit_text = &ImeCommitText;
    }

    public void Dispose() => _native.Dispose();

    [Fact]
    public void KeyEventGoesWithItsSizeAndFields()
    {
        using (var host = new CefBrowserHost(_native.Ptr))
        {
            host.SendKeyEvent(new CefKeyEvent
            {
                Type = CefKeyEventType.Char,
                Modifiers = CefEventFlags.ShiftDown | CefEventFlags.IsLeft,
                WindowsKeyCode = 'Ж',
                NativeKeyCode = 47,
                IsSystemKey = true,
                Character = 'Ж',
                UnmodifiedCharacter = 'ж',
                FocusOnEditableField = true,
            });
        }

        Assert.Equal((nuint)sizeof(cef_key_event_t), s_key.size);
        Assert.Equal(cef_key_event_type_t.KEYEVENT_CHAR, s_key.type);
        Assert.Equal((uint)(cef_event_flags_t.EVENTFLAG_SHIFT_DOWN | cef_event_flags_t.EVENTFLAG_IS_LEFT), s_key.modifiers);
        Assert.Equal('Ж', s_key.windows_key_code);
        Assert.Equal(47, s_key.native_key_code);
        Assert.Equal(1, s_key.is_system_key);
        Assert.Equal('Ж', s_key.character);
        Assert.Equal('ж', s_key.unmodified_character);
        Assert.Equal(1, s_key.focus_on_editable_field);
        Assert.Equal(1, _native.Releases);
    }

    [Fact]
    public void MouseClickGoesWithButtonAndCount()
    {
        using var host = new CefBrowserHost(_native.Ptr);
        host.SendMouseClickEvent(new CefMouseEvent(12, 34, CefEventFlags.ControlDown), CefMouseButtonType.Right, mouseUp: true, clickCount: 2);

        Assert.Equal((12, 34, (uint)cef_event_flags_t.EVENTFLAG_CONTROL_DOWN), (s_mouse.x, s_mouse.y, s_mouse.modifiers));
        Assert.Equal(cef_mouse_button_type_t.MBT_RIGHT, s_button);
        Assert.Equal(1, s_mouseUp);
        Assert.Equal(2, s_clickCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => host.SendMouseClickEvent(new CefMouseEvent(0, 0), CefMouseButtonType.Left, false, 0));
    }

    [Fact]
    public void MouseMoveGoesWithButtonsHeld()
    {
        using var host = new CefBrowserHost(_native.Ptr);
        host.SendMouseMoveEvent(new CefMouseEvent(5, 6, CefEventFlags.LeftMouseButton));
        Assert.Equal((5, 6, (uint)cef_event_flags_t.EVENTFLAG_LEFT_MOUSE_BUTTON), (s_mouse.x, s_mouse.y, s_mouse.modifiers));
        Assert.Equal(0, s_mouseLeave);

        host.SendMouseMoveEvent(new CefMouseEvent(-1, -1), mouseLeave: true);
        Assert.Equal((-1, -1, 0u), (s_mouse.x, s_mouse.y, s_mouse.modifiers));
        Assert.Equal(1, s_mouseLeave);
    }

    [Fact]
    public void WheelAndCaptureLostGoAsGiven()
    {
        using var host = new CefBrowserHost(_native.Ptr);
        host.SendMouseWheelEvent(new CefMouseEvent(7, 8), deltaX: 0, deltaY: -120);
        Assert.Equal((7, 8), (s_mouse.x, s_mouse.y));
        Assert.Equal((0, -120), (s_deltaX, s_deltaY));

        var before = s_captureLost;
        host.SendCaptureLostEvent();
        Assert.Equal(before + 1, s_captureLost);
    }

    [Fact]
    public void CommittedTextGoesWithAnInvalidRange()
    {
        using var host = new CefBrowserHost(_native.Ptr);
        host.ImeCommitText("Привет, Grüße");

        Assert.Equal("Привет, Grüße", s_text);

        // CEF dereferences the range: CefRange::InvalidRange(), never a null pointer
        Assert.NotNull(s_range);
        Assert.Equal((uint.MaxValue, uint.MaxValue), (s_range.Value.from, s_range.Value.to));
        Assert.Equal(0, s_cursorPosition);
        Assert.Throws<ArgumentNullException>(() => host.ImeCommitText(null!));
    }

    [Fact]
    public void MouseEventHasTheSizeOfCefs() => Assert.Equal(sizeof(cef_mouse_event_t), sizeof(CefMouseEvent));

    [UnmanagedCallersOnly]
    private static void SendKeyEvent(cef_browser_host_t* self, cef_key_event_t* e) => s_key = *e;

    [UnmanagedCallersOnly]
    private static void SendMouseClickEvent(cef_browser_host_t* self, cef_mouse_event_t* e, cef_mouse_button_type_t button, int mouseUp, int clickCount)
    {
        s_mouse = *e;
        s_button = button;
        s_mouseUp = mouseUp;
        s_clickCount = clickCount;
    }

    [UnmanagedCallersOnly]
    private static void SendMouseMoveEvent(cef_browser_host_t* self, cef_mouse_event_t* e, int mouseLeave)
    {
        s_mouse = *e;
        s_mouseLeave = mouseLeave;
    }

    [UnmanagedCallersOnly]
    private static void SendMouseWheelEvent(cef_browser_host_t* self, cef_mouse_event_t* e, int deltaX, int deltaY)
    {
        s_mouse = *e;
        s_deltaX = deltaX;
        s_deltaY = deltaY;
    }

    [UnmanagedCallersOnly]
    private static void SendCaptureLostEvent(cef_browser_host_t* self) => s_captureLost++;

    [UnmanagedCallersOnly]
    private static void ImeCommitText(cef_browser_host_t* self, cef_string_utf16_t* text, cef_range_t* range, int cursorPosition)
    {
        s_text = text == null ? null : new string(text->str, 0, (int)text->length);
        s_range = range == null ? null : *range;
        s_cursorPosition = cursorPosition;
    }
}
