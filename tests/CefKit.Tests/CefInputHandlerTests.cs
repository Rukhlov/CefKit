using System.Runtime.InteropServices;
using CefKit.Interop;
using CefKit.Native;
using Xunit;

namespace CefKit.Tests;

/// <summary>
/// The handlers of popups, cursors, context menus and file dialogs, driven through their structs as CEF calls them,
/// with fake CEF objects as arguments: the calls reach the .NET methods, the answers reach CEF, and every object
/// argument is released after the call.
/// </summary>
public unsafe class CefInputHandlerTests
{
    private static int s_menuItems;
    private static int s_dialogCancels;
    private static int s_dialogContinues;

    [Fact]
    public void ScreenPointAndPopupReachTheRenderHandler()
    {
        var handler = new PopupRenderHandler();
        var native = (cef_render_handler_t*)handler.AddRefNative();
        using var browser = new FakeCefObject<cef_browser_t>();

        int x = -1, y = -1;
        Assert.Equal(1, native->get_screen_point(native, browser.Ptr, 10, 20, &x, &y));
        Assert.Equal((110, 220), (x, y));

        native->on_popup_show(native, browser.Ptr, 1);
        var rect = new cef_rect_t { x = 5, y = 6, width = 70, height = 80 };
        native->on_popup_size(native, browser.Ptr, &rect);
        native->on_popup_show(native, browser.Ptr, 0);

        Assert.Equal([true, false], handler.Shown);
        Assert.Equal(new CefRect(5, 6, 70, 80), handler.PopupRect);
        Assert.Equal(4, browser.Releases);
        Assert.Equal(1, native->@base.release(&native->@base));
    }

    [Fact]
    public void ScreenPointIsLeftToCefByDefault()
    {
        var handler = new PlainRenderHandler();
        var native = (cef_render_handler_t*)handler.AddRefNative();
        using var browser = new FakeCefObject<cef_browser_t>();

        int x = -1, y = -1;
        Assert.Equal(0, native->get_screen_point(native, browser.Ptr, 10, 20, &x, &y));
        Assert.Equal((-1, -1), (x, y));
        Assert.Equal(1, browser.Releases);
        Assert.Equal(1, native->@base.release(&native->@base));
    }

    [Fact]
    public void CursorChangeReachesTheDisplayHandler()
    {
        var handler = new CursorDisplayHandler();
        var native = (cef_display_handler_t*)handler.AddRefNative();
        using var browser = new FakeCefObject<cef_browser_t>();

        var pixels = stackalloc uint[4];
        var custom = new cef_cursor_info_t
        {
            hotspot = new cef_point_t { x = 1, y = 0 },
            image_scale_factor = 2,
            buffer = pixels,
            size = new cef_size_t { width = 2, height = 2 },
        };
        Assert.Equal(1, native->on_cursor_change(native, browser.Ptr, 42, cef_cursor_type_t.CT_CUSTOM, &custom));
        Assert.Equal((CefCursorType.Custom, (nint)42, (1, 0), 2f, (nint)pixels, (2, 2)),
            (handler.Type, handler.Handle, handler.Hotspot, handler.Scale, handler.Buffer, handler.Size));

        var none = default(cef_cursor_info_t);
        Assert.Equal(0, native->on_cursor_change(native, browser.Ptr, 0, cef_cursor_type_t.CT_IBEAM, &none));
        Assert.Equal(CefCursorType.IBeam, handler.Type);
        Assert.Equal(2, browser.Releases);
        Assert.Equal(1, native->@base.release(&native->@base));
    }

    [Fact]
    public void ContextMenuCanBeCleared()
    {
        var handler = new ClearingMenuHandler();
        var native = (cef_context_menu_handler_t*)handler.AddRefNative();
        using var browser = new FakeCefObject<cef_browser_t>();
        using var frame = new FakeCefObject<cef_frame_t>();
        using var parameters = new FakeCefObject<cef_context_menu_params_t>();
        using var model = new FakeCefObject<cef_menu_model_t>();
        parameters.Ptr->get_xcoord = &XCoord;
        parameters.Ptr->get_ycoord = &YCoord;
        parameters.Ptr->get_type_flags = &TypeFlags;
        parameters.Ptr->is_editable = &IsEditable;
        model.Ptr->get_count = &MenuCount;
        model.Ptr->clear = &MenuClear;
        s_menuItems = 5;

        native->on_before_context_menu(native, browser.Ptr, frame.Ptr, parameters.Ptr, model.Ptr);

        Assert.Equal((31, 47, CefContextMenuTypeFlags.Page | CefContextMenuTypeFlags.Editable, true, 5),
            (handler.X, handler.Y, handler.Flags, handler.Editable, handler.ItemsBefore));
        Assert.Equal(0, s_menuItems);
        Assert.Equal((1, 1, 1, 1), (browser.Releases, frame.Releases, parameters.Releases, model.Releases));
        Assert.Equal(1, native->@base.release(&native->@base));
    }

    [Fact]
    public void FileDialogIsAnswered()
    {
        var handler = new RefusingDialogHandler();
        var native = (cef_dialog_handler_t*)handler.AddRefNative();
        using var browser = new FakeCefObject<cef_browser_t>();
        using var callback = new FakeCefObject<cef_file_dialog_callback_t>();
        callback.Ptr->cancel = &DialogCancel;
        callback.Ptr->cont = &DialogContinue;
        s_dialogCancels = 0;
        s_dialogContinues = 0;

        const string title = "Upload";
        int handled;
        fixed (char* chars = title)
        {
            var value = CefStrings.View(chars, title);

            // CEF always passes the lists; null ones read as empty, which needs no libcef here
            handled = native->on_file_dialog(native, browser.Ptr, cef_file_dialog_mode_t.FILE_DIALOG_OPEN_MULTIPLE, &value, null, null, null, null,
                callback.Ptr);
        }

        Assert.Equal(1, handled);
        Assert.Equal((CefFileDialogMode.OpenMultiple, "Upload", string.Empty, 0), (handler.Mode, handler.Title, handler.DefaultPath, handler.Filters));
        Assert.Equal((1, 0), (s_dialogCancels, s_dialogContinues));
        Assert.Equal((1, 1), (browser.Releases, callback.Releases));
        Assert.Equal(1, native->@base.release(&native->@base));
    }

    [Fact]
    public void ClientGivesContextMenuAndDialogHandlers()
    {
        var menus = new ClearingMenuHandler();
        var client = new CefClient { ContextMenuHandler = menus };
        var native = (cef_client_t*)client.AddRefNative();

        // The handler with a reference for CEF; none for a handler that is not set
        var menuHandler = native->get_context_menu_handler(native);
        Assert.True(menuHandler != null);
        Assert.Same(menus, CefHandler.FromNative<CefContextMenuHandler>(menuHandler));
        Assert.Equal(1, menus.NativeRefCount);
        Assert.True(native->get_dialog_handler(native) == null);

        Assert.Equal(1, menuHandler->@base.release(&menuHandler->@base));
        Assert.Equal(1, native->@base.release(&native->@base));
    }

    [Fact]
    public void EnumsCoverTheValuesOfCef()
    {
        Assert.All(Enum.GetValues<cef_cursor_type_t>().Where(v => v != cef_cursor_type_t.CT_NUM_VALUES),
            v => Assert.True(Enum.IsDefined((CefCursorType)(int)v), v.ToString()));
        Assert.All(Enum.GetValues<cef_event_flags_t>(), v => Assert.True(Enum.IsDefined((CefEventFlags)(uint)v), v.ToString()));
        Assert.All(Enum.GetValues<cef_mouse_button_type_t>(), v => Assert.True(Enum.IsDefined((CefMouseButtonType)(int)v), v.ToString()));
        Assert.All(Enum.GetValues<cef_key_event_type_t>(), v => Assert.True(Enum.IsDefined((CefKeyEventType)(int)v), v.ToString()));
        Assert.All(Enum.GetValues<cef_file_dialog_mode_t>().Where(v => v != cef_file_dialog_mode_t.FILE_DIALOG_NUM_VALUES),
            v => Assert.True(Enum.IsDefined((CefFileDialogMode)(int)v), v.ToString()));
        Assert.All(Enum.GetValues<cef_context_menu_type_flags_t>(),
            v => Assert.True(Enum.IsDefined((CefContextMenuTypeFlags)(int)v), v.ToString()));
    }

    [UnmanagedCallersOnly]
    private static int XCoord(cef_context_menu_params_t* self) => 31;

    [UnmanagedCallersOnly]
    private static int YCoord(cef_context_menu_params_t* self) => 47;

    [UnmanagedCallersOnly]
    private static cef_context_menu_type_flags_t TypeFlags(cef_context_menu_params_t* self) =>
        cef_context_menu_type_flags_t.CM_TYPEFLAG_PAGE | cef_context_menu_type_flags_t.CM_TYPEFLAG_EDITABLE;

    [UnmanagedCallersOnly]
    private static int IsEditable(cef_context_menu_params_t* self) => 1;

    [UnmanagedCallersOnly]
    private static nuint MenuCount(cef_menu_model_t* self) => (nuint)s_menuItems;

    [UnmanagedCallersOnly]
    private static int MenuClear(cef_menu_model_t* self)
    {
        s_menuItems = 0;
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void DialogCancel(cef_file_dialog_callback_t* self) => s_dialogCancels++;

    [UnmanagedCallersOnly]
    private static void DialogContinue(cef_file_dialog_callback_t* self, cef_string_list_t* paths) => s_dialogContinues++;

    /// <summary>
    /// Screen points are view points shifted by (100, 200); popups are recorded.
    /// </summary>
    private sealed class PopupRenderHandler : CefRenderHandler
    {
        public List<bool> Shown { get; } = [];

        public CefRect PopupRect { get; private set; }

        protected override CefRect GetViewRect(CefBrowser browser) => new(0, 0, 800, 600);

        protected override bool GetScreenPoint(CefBrowser browser, int viewX, int viewY, out int screenX, out int screenY)
        {
            screenX = viewX + 100;
            screenY = viewY + 200;
            return true;
        }

        protected override void OnPopupShow(CefBrowser browser, bool show) => Shown.Add(show);

        protected override void OnPopupSize(CefBrowser browser, CefRect rect) => PopupRect = rect;
    }

    private sealed class PlainRenderHandler : CefRenderHandler
    {
        protected override CefRect GetViewRect(CefBrowser browser) => new(0, 0, 800, 600);
    }

    /// <summary>
    /// Records the cursor; handles custom cursors only.
    /// </summary>
    private sealed class CursorDisplayHandler : CefDisplayHandler
    {
        public CefCursorType Type { get; private set; }

        public nint Handle { get; private set; }

        public (int X, int Y) Hotspot { get; private set; }

        public float Scale { get; private set; }

        public nint Buffer { get; private set; }

        public (int Width, int Height) Size { get; private set; }

        protected override bool OnCursorChange(CefBrowser browser, nint cursorHandle, CefCursorType type, in CefCursorInfo customCursorInfo)
        {
            Type = type;
            Handle = cursorHandle;
            Hotspot = customCursorInfo.Hotspot;
            Scale = customCursorInfo.ImageScaleFactor;
            Buffer = customCursorInfo.Buffer;
            Size = customCursorInfo.Size;
            return type == CefCursorType.Custom;
        }
    }

    /// <summary>
    /// Records where the menu was invoked and shows none.
    /// </summary>
    private sealed class ClearingMenuHandler : CefContextMenuHandler
    {
        public int X { get; private set; }

        public int Y { get; private set; }

        public CefContextMenuTypeFlags Flags { get; private set; }

        public bool Editable { get; private set; }

        public int ItemsBefore { get; private set; }

        protected override void OnBeforeContextMenu(CefBrowser browser, CefFrame frame, CefContextMenuParams parameters, CefMenuModel model)
        {
            X = parameters.X;
            Y = parameters.Y;
            Flags = parameters.TypeFlags;
            Editable = parameters.IsEditable;
            ItemsBefore = model.Count;
            model.Clear();
        }
    }

    /// <summary>
    /// Records the dialog and cancels it.
    /// </summary>
    private sealed class RefusingDialogHandler : CefDialogHandler
    {
        public CefFileDialogMode Mode { get; private set; }

        public string? Title { get; private set; }

        public string? DefaultPath { get; private set; }

        public int Filters { get; private set; } = -1;

        protected override bool OnFileDialog(CefBrowser browser, CefFileDialogMode mode, string title, string defaultFilePath,
            IReadOnlyList<string> acceptFilters, IReadOnlyList<string> acceptExtensions, IReadOnlyList<string> acceptDescriptions,
            CefFileDialogCallback callback)
        {
            Mode = mode;
            Title = title;
            DefaultPath = defaultFilePath;
            Filters = acceptFilters.Count;
            callback.Cancel();
            return true;
        }
    }
}
