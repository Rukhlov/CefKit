using System.Runtime.InteropServices;
using CefKit.Interop;
using CefKit.Native;

namespace CefKit;

/// <summary>
/// Context menus (cef_context_menu_handler_t). Called on the UI thread.
/// </summary>
public class CefContextMenuHandler : CefHandler<cef_context_menu_handler_t>
{
    /// <summary>
    /// A context menu is about to be shown. The model holds CEF's default menu: clear it to show no menu, or change it.
    /// An off-screen browser without a parent window cannot show the default menu: CEF logs an error and cancels it.
    /// parameters and model are valid during the call only.
    /// </summary>
    protected virtual void OnBeforeContextMenu(CefBrowser browser, CefFrame frame, CefContextMenuParams parameters, CefMenuModel model)
    {
    }

    private protected override unsafe void Fill(cef_context_menu_handler_t* native) => native->on_before_context_menu = &BeforeContextMenu;

    [UnmanagedCallersOnly]
    private static unsafe void BeforeContextMenu(cef_context_menu_handler_t* self, cef_browser_t* browser, cef_frame_t* frame,
        cef_context_menu_params_t* parameters, cef_menu_model_t* model)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var f = CefFrame.From(frame);
            using var p = CefContextMenuParams.From(parameters);
            using var m = CefMenuModel.From(model);
            if (b is not null && f is not null && p is not null && m is not null)
            {
                FromNative<CefContextMenuHandler>(self).OnBeforeContextMenu(b, f, p, m);
            }
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
        }
    }
}

/// <summary>
/// What a context menu was invoked on (cef_context_menu_params_t). Valid during the handler call only.
/// </summary>
public sealed unsafe class CefContextMenuParams : CefObject
{
    internal CefContextMenuParams(cef_context_menu_params_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// X of the point where the menu was invoked, relative to the view.
    /// </summary>
    public int X
    {
        get
        {
            var self = Self;
            return self->get_xcoord(self);
        }
    }

    /// <summary>
    /// Y of the point where the menu was invoked, relative to the view.
    /// </summary>
    public int Y
    {
        get
        {
            var self = Self;
            return self->get_ycoord(self);
        }
    }

    /// <summary>
    /// The kind of node the menu was invoked on.
    /// </summary>
    public CefContextMenuTypeFlags TypeFlags
    {
        get
        {
            var self = Self;
            return (CefContextMenuTypeFlags)self->get_type_flags(self);
        }
    }

    /// <summary>
    /// URL of the link around the node, or empty.
    /// </summary>
    public string LinkUrl
    {
        get
        {
            var self = Self;
            return CefStrings.ReadUserFree(self->get_link_url(self)) ?? string.Empty;
        }
    }

    /// <summary>
    /// Source URL of the node (an image, audio or video), or empty.
    /// </summary>
    public string SourceUrl
    {
        get
        {
            var self = Self;
            return CefStrings.ReadUserFree(self->get_source_url(self)) ?? string.Empty;
        }
    }

    /// <summary>
    /// URL of the top-level page.
    /// </summary>
    public string PageUrl
    {
        get
        {
            var self = Self;
            return CefStrings.ReadUserFree(self->get_page_url(self)) ?? string.Empty;
        }
    }

    /// <summary>
    /// URL of the frame the menu was invoked in.
    /// </summary>
    public string FrameUrl
    {
        get
        {
            var self = Self;
            return CefStrings.ReadUserFree(self->get_frame_url(self)) ?? string.Empty;
        }
    }

    /// <summary>
    /// The selected text the menu was invoked on, or empty.
    /// </summary>
    public string SelectionText
    {
        get
        {
            var self = Self;
            return CefStrings.ReadUserFree(self->get_selection_text(self)) ?? string.Empty;
        }
    }

    /// <summary>
    /// The menu was invoked on an editable node.
    /// </summary>
    public bool IsEditable
    {
        get
        {
            var self = Self;
            return self->is_editable(self) != 0;
        }
    }

    private cef_context_menu_params_t* Self => (cef_context_menu_params_t*)NativePtr;

    internal static CefContextMenuParams? From(cef_context_menu_params_t* ptr) => ptr == null ? null : new CefContextMenuParams(ptr);
}

/// <summary>
/// A menu (cef_menu_model_t): items of a context menu, a separator counts as an item. Valid during the handler call only.
/// </summary>
public sealed unsafe class CefMenuModel : CefObject
{
    internal CefMenuModel(cef_menu_model_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// Number of items.
    /// </summary>
    public int Count
    {
        get
        {
            var self = Self;
            return (int)self->get_count(self);
        }
    }

    private cef_menu_model_t* Self => (cef_menu_model_t*)NativePtr;

    /// <summary>
    /// Removes all items. Returns false if CEF refused.
    /// </summary>
    public bool Clear()
    {
        var self = Self;
        return self->clear(self) != 0;
    }

    /// <summary>
    /// Command id of the item at the index; CEF's own commands are cef_menu_id_t values.
    /// </summary>
    public int GetCommandIdAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var self = Self;
        return self->get_command_id_at(self, (nuint)index);
    }

    /// <summary>
    /// Label of the item at the index; empty for a separator.
    /// </summary>
    public string GetLabelAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var self = Self;
        return CefStrings.ReadUserFree(self->get_label_at(self, (nuint)index)) ?? string.Empty;
    }

    internal static CefMenuModel? From(cef_menu_model_t* ptr) => ptr == null ? null : new CefMenuModel(ptr);
}

/// <summary>
/// The kind of node a context menu was invoked on (cef_context_menu_type_flags_t).
/// </summary>
[Flags]
public enum CefContextMenuTypeFlags
{
    /// <summary>
    /// No node.
    /// </summary>
    None = (int)cef_context_menu_type_flags_t.CM_TYPEFLAG_NONE,

    /// <summary>
    /// The top-level page.
    /// </summary>
    Page = (int)cef_context_menu_type_flags_t.CM_TYPEFLAG_PAGE,

    /// <summary>
    /// A subframe.
    /// </summary>
    Frame = (int)cef_context_menu_type_flags_t.CM_TYPEFLAG_FRAME,

    /// <summary>
    /// A link.
    /// </summary>
    Link = (int)cef_context_menu_type_flags_t.CM_TYPEFLAG_LINK,

    /// <summary>
    /// An image, audio or video.
    /// </summary>
    Media = (int)cef_context_menu_type_flags_t.CM_TYPEFLAG_MEDIA,

    /// <summary>
    /// Selected text.
    /// </summary>
    Selection = (int)cef_context_menu_type_flags_t.CM_TYPEFLAG_SELECTION,

    /// <summary>
    /// An editable node.
    /// </summary>
    Editable = (int)cef_context_menu_type_flags_t.CM_TYPEFLAG_EDITABLE,
}
