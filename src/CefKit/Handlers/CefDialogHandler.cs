using System.Runtime.InteropServices;
using CefKit.Interop;
using CefKit.Native;

namespace CefKit;

/// <summary>
/// File dialogs (cef_dialog_handler_t). Called on the UI thread.
/// </summary>
public class CefDialogHandler : CefHandler<cef_dialog_handler_t>
{
    /// <summary>
    /// A page wants a file chooser (input type=file and the other file dialogs of Chromium). Return true when the callback
    /// is (or will be) answered with Continue or Cancel; false shows CEF's default dialog, and CEF may then ask again for
    /// the same dialog. title is empty for the default one; acceptFilters holds MIME types (image/*) and extensions
    /// (.txt), acceptExtensions and acceptDescriptions their expansions (".png;.jpg", "Image Files"; empty if unknown):
    /// the three lists have the same length.
    /// </summary>
    protected virtual bool OnFileDialog(CefBrowser browser, CefFileDialogMode mode, string title, string defaultFilePath,
        IReadOnlyList<string> acceptFilters, IReadOnlyList<string> acceptExtensions, IReadOnlyList<string> acceptDescriptions,
        CefFileDialogCallback callback) => false;

    private protected override unsafe void Fill(cef_dialog_handler_t* native) => native->on_file_dialog = &FileDialog;

    [UnmanagedCallersOnly]
    private static unsafe int FileDialog(cef_dialog_handler_t* self, cef_browser_t* browser, cef_file_dialog_mode_t mode, cef_string_utf16_t* title,
        cef_string_utf16_t* defaultFilePath, cef_string_list_t* acceptFilters, cef_string_list_t* acceptExtensions,
        cef_string_list_t* acceptDescriptions, cef_file_dialog_callback_t* callback)
    {
        try
        {
            using var b = CefBrowser.From(browser);
            using var c = CefFileDialogCallback.From(callback);
            return b is not null && c is not null && FromNative<CefDialogHandler>(self).OnFileDialog(b, (CefFileDialogMode)mode,
                CefStrings.Read(title) ?? string.Empty, CefStrings.Read(defaultFilePath) ?? string.Empty, CefStrings.ReadList(acceptFilters),
                CefStrings.ReadList(acceptExtensions), CefStrings.ReadList(acceptDescriptions), c) ? 1 : 0;
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
            return 0;
        }
    }
}

/// <summary>
/// The answer to a file dialog (cef_file_dialog_callback_t).
/// </summary>
public sealed unsafe class CefFileDialogCallback : CefObject
{
    internal CefFileDialogCallback(cef_file_dialog_callback_t* ptr)
        : base(ptr)
    {
    }

    private cef_file_dialog_callback_t* Self => (cef_file_dialog_callback_t*)NativePtr;

    /// <summary>
    /// Chooses the files: one path or several, as the mode allows; no paths cancels.
    /// </summary>
    public void Continue(IReadOnlyList<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        var self = Self;
        var list = CefStrings.AllocList(filePaths);
        try
        {
            self->cont(self, list);
        }
        finally
        {
            Methods.cef_string_list_free(list);
        }
    }

    /// <summary>
    /// Cancels the file selection.
    /// </summary>
    public void Cancel()
    {
        var self = Self;
        self->cancel(self);
    }

    /// <summary>
    /// Another reference that stays valid after the handler call, to answer later.
    /// </summary>
    public CefFileDialogCallback Clone() => new((cef_file_dialog_callback_t*)AddRefNative());

    internal static CefFileDialogCallback? From(cef_file_dialog_callback_t* ptr) => ptr == null ? null : new CefFileDialogCallback(ptr);
}

/// <summary>
/// What a file dialog chooses (cef_file_dialog_mode_t).
/// </summary>
public enum CefFileDialogMode
{
    /// <summary>
    /// One existing file.
    /// </summary>
    Open = (int)cef_file_dialog_mode_t.FILE_DIALOG_OPEN,

    /// <summary>
    /// One or more existing files.
    /// </summary>
    OpenMultiple = (int)cef_file_dialog_mode_t.FILE_DIALOG_OPEN_MULTIPLE,

    /// <summary>
    /// A folder.
    /// </summary>
    OpenFolder = (int)cef_file_dialog_mode_t.FILE_DIALOG_OPEN_FOLDER,

    /// <summary>
    /// A file to save to, which may not exist yet.
    /// </summary>
    Save = (int)cef_file_dialog_mode_t.FILE_DIALOG_SAVE,
}
