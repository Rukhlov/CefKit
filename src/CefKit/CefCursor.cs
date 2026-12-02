using CefKit.Interop;

namespace CefKit;

/// <summary>
/// The cursor a page asks for (cef_cursor_type_t), reported by <see cref="CefDisplayHandler"/>.
/// </summary>
public enum CefCursorType
{
    /// <summary>
    /// The arrow.
    /// </summary>
    Pointer = (int)cef_cursor_type_t.CT_POINTER,

    /// <summary>
    /// A crosshair.
    /// </summary>
    Cross = (int)cef_cursor_type_t.CT_CROSS,

    /// <summary>
    /// A pointing hand.
    /// </summary>
    Hand = (int)cef_cursor_type_t.CT_HAND,

    /// <summary>
    /// The text cursor.
    /// </summary>
    IBeam = (int)cef_cursor_type_t.CT_IBEAM,

    /// <summary>
    /// Busy: wait.
    /// </summary>
    Wait = (int)cef_cursor_type_t.CT_WAIT,

    /// <summary>
    /// Help.
    /// </summary>
    Help = (int)cef_cursor_type_t.CT_HELP,

    /// <summary>
    /// Resize to the east.
    /// </summary>
    EastResize = (int)cef_cursor_type_t.CT_EASTRESIZE,

    /// <summary>
    /// Resize to the north.
    /// </summary>
    NorthResize = (int)cef_cursor_type_t.CT_NORTHRESIZE,

    /// <summary>
    /// Resize to the north-east.
    /// </summary>
    NorthEastResize = (int)cef_cursor_type_t.CT_NORTHEASTRESIZE,

    /// <summary>
    /// Resize to the north-west.
    /// </summary>
    NorthWestResize = (int)cef_cursor_type_t.CT_NORTHWESTRESIZE,

    /// <summary>
    /// Resize to the south.
    /// </summary>
    SouthResize = (int)cef_cursor_type_t.CT_SOUTHRESIZE,

    /// <summary>
    /// Resize to the south-east.
    /// </summary>
    SouthEastResize = (int)cef_cursor_type_t.CT_SOUTHEASTRESIZE,

    /// <summary>
    /// Resize to the south-west.
    /// </summary>
    SouthWestResize = (int)cef_cursor_type_t.CT_SOUTHWESTRESIZE,

    /// <summary>
    /// Resize to the west.
    /// </summary>
    WestResize = (int)cef_cursor_type_t.CT_WESTRESIZE,

    /// <summary>
    /// Resize north and south.
    /// </summary>
    NorthSouthResize = (int)cef_cursor_type_t.CT_NORTHSOUTHRESIZE,

    /// <summary>
    /// Resize east and west.
    /// </summary>
    EastWestResize = (int)cef_cursor_type_t.CT_EASTWESTRESIZE,

    /// <summary>
    /// Resize north-east and south-west.
    /// </summary>
    NorthEastSouthWestResize = (int)cef_cursor_type_t.CT_NORTHEASTSOUTHWESTRESIZE,

    /// <summary>
    /// Resize north-west and south-east.
    /// </summary>
    NorthWestSouthEastResize = (int)cef_cursor_type_t.CT_NORTHWESTSOUTHEASTRESIZE,

    /// <summary>
    /// Resize a column.
    /// </summary>
    ColumnResize = (int)cef_cursor_type_t.CT_COLUMNRESIZE,

    /// <summary>
    /// Resize a row.
    /// </summary>
    RowResize = (int)cef_cursor_type_t.CT_ROWRESIZE,

    /// <summary>
    /// Panning with the middle button, at its start point.
    /// </summary>
    MiddlePanning = (int)cef_cursor_type_t.CT_MIDDLEPANNING,

    /// <summary>
    /// Panning to the east.
    /// </summary>
    EastPanning = (int)cef_cursor_type_t.CT_EASTPANNING,

    /// <summary>
    /// Panning to the north.
    /// </summary>
    NorthPanning = (int)cef_cursor_type_t.CT_NORTHPANNING,

    /// <summary>
    /// Panning to the north-east.
    /// </summary>
    NorthEastPanning = (int)cef_cursor_type_t.CT_NORTHEASTPANNING,

    /// <summary>
    /// Panning to the north-west.
    /// </summary>
    NorthWestPanning = (int)cef_cursor_type_t.CT_NORTHWESTPANNING,

    /// <summary>
    /// Panning to the south.
    /// </summary>
    SouthPanning = (int)cef_cursor_type_t.CT_SOUTHPANNING,

    /// <summary>
    /// Panning to the south-east.
    /// </summary>
    SouthEastPanning = (int)cef_cursor_type_t.CT_SOUTHEASTPANNING,

    /// <summary>
    /// Panning to the south-west.
    /// </summary>
    SouthWestPanning = (int)cef_cursor_type_t.CT_SOUTHWESTPANNING,

    /// <summary>
    /// Panning to the west.
    /// </summary>
    WestPanning = (int)cef_cursor_type_t.CT_WESTPANNING,

    /// <summary>
    /// Move.
    /// </summary>
    Move = (int)cef_cursor_type_t.CT_MOVE,

    /// <summary>
    /// The text cursor for vertical text.
    /// </summary>
    VerticalText = (int)cef_cursor_type_t.CT_VERTICALTEXT,

    /// <summary>
    /// A cell or a group of cells.
    /// </summary>
    Cell = (int)cef_cursor_type_t.CT_CELL,

    /// <summary>
    /// A context menu is available.
    /// </summary>
    ContextMenu = (int)cef_cursor_type_t.CT_CONTEXTMENU,

    /// <summary>
    /// An alias or a shortcut will be created.
    /// </summary>
    Alias = (int)cef_cursor_type_t.CT_ALIAS,

    /// <summary>
    /// Busy in the background: the page can still be used.
    /// </summary>
    Progress = (int)cef_cursor_type_t.CT_PROGRESS,

    /// <summary>
    /// Nothing can be dropped here.
    /// </summary>
    NoDrop = (int)cef_cursor_type_t.CT_NODROP,

    /// <summary>
    /// Copy.
    /// </summary>
    Copy = (int)cef_cursor_type_t.CT_COPY,

    /// <summary>
    /// No cursor.
    /// </summary>
    None = (int)cef_cursor_type_t.CT_NONE,

    /// <summary>
    /// The action is not allowed.
    /// </summary>
    NotAllowed = (int)cef_cursor_type_t.CT_NOTALLOWED,

    /// <summary>
    /// Zoom in.
    /// </summary>
    ZoomIn = (int)cef_cursor_type_t.CT_ZOOMIN,

    /// <summary>
    /// Zoom out.
    /// </summary>
    ZoomOut = (int)cef_cursor_type_t.CT_ZOOMOUT,

    /// <summary>
    /// An open hand: something can be grabbed.
    /// </summary>
    Grab = (int)cef_cursor_type_t.CT_GRAB,

    /// <summary>
    /// A closed hand: something is grabbed.
    /// </summary>
    Grabbing = (int)cef_cursor_type_t.CT_GRABBING,

    /// <summary>
    /// Vertical panning with the middle button.
    /// </summary>
    MiddlePanningVertical = (int)cef_cursor_type_t.CT_MIDDLE_PANNING_VERTICAL,

    /// <summary>
    /// Horizontal panning with the middle button.
    /// </summary>
    MiddlePanningHorizontal = (int)cef_cursor_type_t.CT_MIDDLE_PANNING_HORIZONTAL,

    /// <summary>
    /// An image of the page: see <see cref="CefCursorInfo"/>.
    /// </summary>
    Custom = (int)cef_cursor_type_t.CT_CUSTOM,

    /// <summary>
    /// Drag and drop: nothing to do here.
    /// </summary>
    DndNone = (int)cef_cursor_type_t.CT_DND_NONE,

    /// <summary>
    /// Drag and drop: move.
    /// </summary>
    DndMove = (int)cef_cursor_type_t.CT_DND_MOVE,

    /// <summary>
    /// Drag and drop: copy.
    /// </summary>
    DndCopy = (int)cef_cursor_type_t.CT_DND_COPY,

    /// <summary>
    /// Drag and drop: link.
    /// </summary>
    DndLink = (int)cef_cursor_type_t.CT_DND_LINK,
}

/// <summary>
/// The image of a custom cursor (cef_cursor_info_t), set for <see cref="CefCursorType.Custom"/> only: BGRA pixels with an
/// upper-left origin, Size.Width × Size.Height × 4 bytes. Valid during the handler call only.
/// </summary>
public readonly unsafe ref struct CefCursorInfo
{
    private readonly cef_cursor_info_t* _native;

    internal CefCursorInfo(cef_cursor_info_t* native) => _native = native;

    /// <summary>
    /// The point of the image that the cursor points with.
    /// </summary>
    public (int X, int Y) Hotspot => _native == null ? default : (_native->hotspot.x, _native->hotspot.y);

    /// <summary>
    /// Image pixels per DIP.
    /// </summary>
    public float ImageScaleFactor => _native == null ? 0 : _native->image_scale_factor;

    /// <summary>
    /// The pixels; 0 when there is no image.
    /// </summary>
    public nint Buffer => _native == null ? 0 : (nint)_native->buffer;

    /// <summary>
    /// Size of the image in pixels.
    /// </summary>
    public (int Width, int Height) Size => _native == null ? default : (_native->size.width, _native->size.height);
}
