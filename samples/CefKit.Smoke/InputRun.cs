using System.Diagnostics;
using System.Text.Json;

namespace CefKit.Smoke;

/// <summary>
/// Input to the off-screen browser of the check through the host (mouse, keys, text) on a page of its own that shows
/// what it got in its title, and the handlers input brings into play: cursors, the popup widget of a select element,
/// the context menu, the file dialog.
/// </summary>
internal static class InputRun
{
    // Elements at fixed CSS pixels: the view is at scale 1, so view and page coordinates are the same
    private const string InputPage =
        "<!doctype html><html><head><meta charset=utf-8><title>input</title><style>" +
        "body{margin:0;height:4000px;font:16px sans-serif}" +
        "#t{position:absolute;left:20px;top:20px;width:300px;height:30px;font:16px sans-serif}" +
        "#a{position:absolute;left:20px;top:80px;font:20px sans-serif}" +
        "#s{position:absolute;left:20px;top:130px;width:200px;height:30px;font:16px sans-serif}" +
        "#f{position:absolute;left:20px;top:190px}" +
        "</style></head><body><input id=t><a id=a href=#x>link</a>" +
        "<select id=s><option>one</option><option>two</option><option>three</option></select>" +
        "<input id=f type=file accept=\".txt,image/*\"><script>" +
        "let keys=0;const t=document.getElementById('t'),s=document.getElementById('s'),f=document.getElementById('f');" +
        "const set=v=>document.title=v;" +
        "addEventListener('click',e=>set('click '+e.button+' '+e.clientX+','+e.clientY+' '+e.detail));" +
        "addEventListener('dblclick',e=>set('dblclick '+e.detail));" +
        "addEventListener('contextmenu',e=>set('contextmenu '+e.clientX+','+e.clientY));" +
        "addEventListener('mousemove',e=>set((e.buttons?'drag ':'hover ')+e.clientX+','+e.clientY+' '+e.buttons));" +
        "addEventListener('keydown',e=>{keys++;set('keydown '+e.code+' '+e.keyCode+' '+e.key)});" +
        "t.addEventListener('input',()=>set('input '+t.value+' '+keys));" +
        "s.addEventListener('change',()=>set('select '+s.value));" +
        "f.addEventListener('cancel',()=>set('file cancel'));" +
        "addEventListener('scroll',()=>set('scroll '+Math.round(scrollY)));" +
        "set('ready');</script></body></html>";

    private static readonly string InputPageUrl = "data:text/html;charset=utf-8," + Uri.EscapeDataString(InputPage);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // Points of the page: the text field, the link, the select element, the file input, an empty place
    private static readonly (int X, int Y) Field = (50, 35);
    private static readonly (int X, int Y) Link = (30, 90);
    private static readonly (int X, int Y) Select = (60, 145);
    private static readonly (int X, int Y) FileButton = (45, 200);
    private static readonly (int X, int Y) Empty = (400, 300);

    public static async Task RunAsync(CefBrowser browser, CefClient client, SmokePage page, CefDevToolsClient devTools, Report report)
    {
        var input = page.Input;
        using var host = browser.GetHost();
        page.ResetLoad();
        using (var frame = browser.GetMainFrame())
        {
            frame?.LoadUrl(InputPageUrl);
        }

        await page.WaitLoadedAsync(Timeout);
        if (await input.WaitTitleAsync(0, t => t == "ready", Timeout) is null)
        {
            report.Fail($"input page: not ready, title \"{input.Title}\"");
            return;
        }

        // Without the focus of the browser (the focus handler of the check refuses it): a click and a text
        var mark = input.Mark();
        Click(host, Field, CefMouseButtonType.Left);
        var click = await input.WaitTitleAsync(mark, t => t.StartsWith("click ", StringComparison.Ordinal), Timeout);
        mark = input.Mark();
        host.ImeCommitText("a");
        var text = await input.WaitTitleAsync(mark, t => t.StartsWith("input ", StringComparison.Ordinal), TimeSpan.FromSeconds(1));
        report.Info($"without browser focus: click {Seen(click)}, text {Seen(text)}");
        await devTools.EvaluateAsync("{const t=document.getElementById('t');t.value='';t.blur();}");

        // The embedder takes focus requests and gives the browser the focus
        var focusHandler = client.FocusHandler;
        client.FocusHandler = null;
        try
        {
            host.SetFocus(true);
            var focused = await WaitAsync(async () => (await devTools.EvaluateAsync("document.hasFocus()")).ValueKind == JsonValueKind.True, Timeout);
            report.Check("focus: the page has it after SetFocus(true)", focused);

            await CheckCursorsAsync(host, input, report);
            await CheckClickAndTextAsync(host, input, devTools, report);
            await CheckDoubleClickAndDragAsync(host, input, report);
            await CheckContextMenuAsync(host, input, report);
            await CheckSelectPopupAsync(host, input, report);
            await CheckFileDialogAsync(host, input, report);
            await CheckWheelAsync(host, input, devTools, report);
        }
        finally
        {
            host.SetFocus(false);
            client.FocusHandler = focusHandler;
        }
    }

    private static async Task CheckCursorsAsync(CefBrowserHost host, InputEvents input, Report report)
    {
        var mark = input.MarkCursors();
        host.SendMouseMoveEvent(new CefMouseEvent(Link.X, Link.Y));
        var hand = await WaitAsync(() => Task.FromResult(input.CursorsSince(mark).Contains(CefCursorType.Hand)), Timeout);
        mark = input.MarkCursors();
        host.SendMouseMoveEvent(new CefMouseEvent(Field.X, Field.Y));
        var beam = await WaitAsync(() => Task.FromResult(input.CursorsSince(mark).Contains(CefCursorType.IBeam)), Timeout);
        report.Check($"cursor: {(hand ? "Hand" : "no Hand")} over the link, {(beam ? "IBeam" : "no IBeam")} over the text field", hand && beam);
    }

    private static async Task CheckClickAndTextAsync(CefBrowserHost host, InputEvents input, CefDevToolsClient devTools, Report report)
    {
        var mark = input.Mark();
        Click(host, Field, CefMouseButtonType.Left);
        var expected = $"click 0 {Field.X},{Field.Y} 1";
        var click = await input.WaitTitleAsync(mark, t => t == expected, Timeout);
        var active = (await devTools.EvaluateAsync("document.activeElement.id")).ToString();
        report.Check($"click: \"{click ?? input.Title}\", focused element '{active}'", click is not null && active == "t");

        // Text as an input method commits it: no key events in the page
        const string Text = "Grüße, мир ✓";
        mark = input.Mark();
        host.ImeCommitText(Text);
        var typed = await input.WaitTitleAsync(mark, t => t == $"input {Text} 0", Timeout);
        report.Check($"text: \"{typed ?? input.Title}\"", typed is not null);

        // A key that types a character: RawKeyDown, Char, KeyUp; KeyboardEvent.code from the native key code of the platform
        var keyX = new CefKeyEvent
        {
            Type = CefKeyEventType.RawKeyDown,
            WindowsKeyCode = 0x58,
            NativeKeyCode = OperatingSystem.IsWindows() ? 0x2D : 53,
            Character = 'x',
            UnmodifiedCharacter = 'x',
        };
        mark = input.Mark();
        host.SendKeyEvent(keyX);
        host.SendKeyEvent(keyX with { Type = CefKeyEventType.Char, WindowsKeyCode = 'x' });
        host.SendKeyEvent(keyX with { Type = CefKeyEventType.KeyUp });
        var keydown = await input.WaitTitleAsync(mark, t => t.StartsWith("keydown ", StringComparison.Ordinal), Timeout);
        var keyed = await input.WaitTitleAsync(mark, t => t == $"input {Text}x 1", Timeout);
        report.Check($"key: \"{keydown ?? "no keydown"}\", then \"{keyed ?? input.Title}\"",
            keydown is not null && keydown.StartsWith("keydown KeyX 88 ", StringComparison.Ordinal) && keyed is not null);
    }

    private static async Task CheckDoubleClickAndDragAsync(CefBrowserHost host, InputEvents input, Report report)
    {
        var mark = input.Mark();
        Click(host, Empty, CefMouseButtonType.Left);
        Click(host, Empty, CefMouseButtonType.Left, clickCount: 2);
        var twice = await input.WaitTitleAsync(mark, t => t == "dblclick 2", Timeout);
        report.Check($"double click: \"{twice ?? input.Title}\"", twice is not null);

        // A move with the button pressed: with its flag the page sees the button held, without it a plain move
        var at = new CefMouseEvent(Empty.X, Empty.Y);
        host.SendMouseClickEvent(at, CefMouseButtonType.Left, mouseUp: false);
        mark = input.Mark();
        host.SendMouseMoveEvent(new CefMouseEvent(Empty.X + 10, Empty.Y + 5));
        var plain = await input.WaitTitleAsync(mark, t => t.StartsWith("hover ", StringComparison.Ordinal) || t.StartsWith("drag ", StringComparison.Ordinal),
            Timeout);
        mark = input.Mark();
        host.SendMouseMoveEvent(new CefMouseEvent(Empty.X + 20, Empty.Y + 10, CefEventFlags.LeftMouseButton));
        var expected = $"drag {Empty.X + 20},{Empty.Y + 10} 1";
        var drag = await input.WaitTitleAsync(mark, t => t == expected, Timeout);
        host.SendMouseClickEvent(new CefMouseEvent(Empty.X + 20, Empty.Y + 10, CefEventFlags.LeftMouseButton), CefMouseButtonType.Left, mouseUp: true);
        report.Info($"move with the left button pressed and no flag: \"{plain ?? "no mousemove"}\"");
        report.Check($"move with LeftMouseButton: \"{drag ?? input.Title}\"", drag is not null);
    }

    private static async Task CheckContextMenuAsync(CefBrowserHost host, InputEvents input, Report report)
    {
        var mark = input.Mark();
        var menus = input.MarkMenus();
        Click(host, Field, CefMouseButtonType.Right);
        var expected = $"contextmenu {Field.X},{Field.Y}";
        var shown = await input.WaitTitleAsync(mark, t => t == expected, Timeout);
        var called = await WaitAsync(() => Task.FromResult(input.MenusSince(menus).Count > 0), Timeout);
        var menu = called ? input.MenusSince(menus)[0] : null;
        report.Check($"context menu: \"{shown ?? input.Title}\", handler at {menu?.X},{menu?.Y} on {menu?.Flags} with {menu?.Items.Count} items " +
            $"({string.Join(", ", menu?.Items ?? [])}), cleared",
            shown is not null && menu is { X: var x, Y: var y, Items.Count: > 0 } && (x, y) == Field &&
            menu.Flags.HasFlag(CefContextMenuTypeFlags.Editable));
    }

    private static async Task CheckSelectPopupAsync(CefBrowserHost host, InputEvents input, Report report)
    {
        var shows = input.MarkPopups();
        var frames = input.PopupFrames;
        var gpuFrames = input.PopupGpuFrames;
        Click(host, Select, CefMouseButtonType.Left);
        var opened = await WaitAsync(() => Task.FromResult(input.PopupShowsSince(shows).Contains(true) && input.PopupFrames > frames), Timeout);
        var rect = input.PopupRect;
        if (!opened || rect.Width <= 0 || rect.Height <= 0)
        {
            report.Check($"select popup: shown {input.PopupShowsSince(shows).Contains(true)}, rect {rect}, frames {input.PopupFrames - frames}", false);
            return;
        }

        // The middle one of the three options
        var mark = input.Mark();
        Click(host, (rect.X + rect.Width / 2, rect.Y + rect.Height / 2), CefMouseButtonType.Left);
        var chosen = await input.WaitTitleAsync(mark, t => t == "select two", Timeout);
        var closed = await WaitAsync(() => Task.FromResult(input.PopupShowsSince(shows).Contains(false)), Timeout);
        report.Check($"select popup: at {rect}, {input.PopupFrames - frames} frames ({input.PopupGpuFrames - gpuFrames} as GPU textures), " +
            $"screen points asked {input.ScreenPoints} times; \"{chosen ?? input.Title}\", {(closed ? "hidden" : "still shown")}",
            chosen is not null && closed);
    }

    private static async Task CheckFileDialogAsync(CefBrowserHost host, InputEvents input, Report report)
    {
        var mark = input.Mark();
        var dialogs = input.MarkDialogs();
        Click(host, FileButton, CefMouseButtonType.Left);
        var canceled = await input.WaitTitleAsync(mark, t => t == "file cancel", Timeout);
        var asked = input.DialogsSince(dialogs);
        var dialog = asked.Count > 0 ? asked[0] : null;
        report.Check($"file dialog: {dialog?.Mode} with filters [{string.Join(", ", dialog?.Filters ?? [])}], canceled: \"{canceled ?? input.Title}\"",
            dialog is { Mode: CefFileDialogMode.Open } && dialog.Filters.Contains(".txt") && dialog.Filters.Contains("image/*") && canceled is not null);
    }

    private static async Task CheckWheelAsync(CefBrowserHost host, InputEvents input, CefDevToolsClient devTools, Report report)
    {
        var mark = input.Mark();
        host.SendMouseWheelEvent(new CefMouseEvent(Empty.X, Empty.Y), deltaX: 0, deltaY: -120);
        var scrolled = await input.WaitTitleAsync(mark, t => t.StartsWith("scroll ", StringComparison.Ordinal), Timeout);

        // Scrolling may be animated: the position once it stops
        var position = -1.0;
        await WaitAsync(async () =>
        {
            var now = (await devTools.EvaluateAsync("scrollY")).GetDouble();
            var settled = now == position;
            position = now;
            await Task.Delay(100);
            return settled;
        }, Timeout);
        report.Check($"wheel: deltaY -120 scrolled the page down by {position} px", scrolled is not null && position > 0);
    }

    /// <summary>
    /// A press and a release of the button at the point, after a move there.
    /// </summary>
    private static void Click(CefBrowserHost host, (int X, int Y) at, CefMouseButtonType button, int clickCount = 1)
    {
        var e = new CefMouseEvent(at.X, at.Y);
        host.SendMouseMoveEvent(e);
        host.SendMouseClickEvent(e, button, mouseUp: false, clickCount);
        host.SendMouseClickEvent(e, button, mouseUp: true, clickCount);
    }

    private static string Seen(string? title) => title is null ? "did not reach the page" : $"reached the page (\"{title}\")";

    private static async Task<bool> WaitAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!await condition())
        {
            if (clock.Elapsed > timeout)
            {
                return false;
            }

            await Task.Delay(20);
        }

        return true;
    }
}

/// <summary>
/// What the handlers of the browser saw of input, fed on the CEF UI thread: the titles of the input page, cursors, the
/// popup widget, context menus and file dialogs. Marks are positions in these lists: the checks look at what came after.
/// </summary>
internal sealed class InputEvents
{
    private readonly Lock _lock = new();
    private readonly List<string> _titles = [];
    private readonly List<CefCursorType> _cursors = [];
    private readonly List<bool> _popupShows = [];
    private readonly List<MenuSeen> _menus = [];
    private readonly List<DialogSeen> _dialogs = [];
    private CefRect _popupRect;
    private int _popupFrames;
    private int _popupGpuFrames;
    private int _screenPoints;

    public InputEvents()
    {
        Menus = new MenuHandler(this);
        Dialogs = new DialogHandler(this);
    }

    /// <summary>
    /// Shows no context menu: an off-screen browser has no window for CEF's own.
    /// </summary>
    public CefContextMenuHandler Menus { get; }

    /// <summary>
    /// Cancels every file dialog.
    /// </summary>
    public CefDialogHandler Dialogs { get; }

    public string Title
    {
        get
        {
            lock (_lock)
            {
                return _titles.Count == 0 ? string.Empty : _titles[^1];
            }
        }
    }

    public CefRect PopupRect
    {
        get
        {
            lock (_lock)
            {
                return _popupRect;
            }
        }
    }

    public int PopupFrames => Volatile.Read(ref _popupFrames);

    /// <summary>
    /// Frames of the popup widget as GPU textures (OnAcceleratedPaint), the rest are CPU buffers.
    /// </summary>
    public int PopupGpuFrames => Volatile.Read(ref _popupGpuFrames);

    public int ScreenPoints => Volatile.Read(ref _screenPoints);

    public int Mark() => Count(_titles);

    public int MarkCursors() => Count(_cursors);

    public int MarkPopups() => Count(_popupShows);

    public int MarkMenus() => Count(_menus);

    public int MarkDialogs() => Count(_dialogs);

    public List<CefCursorType> CursorsSince(int mark) => Since(_cursors, mark);

    public List<bool> PopupShowsSince(int mark) => Since(_popupShows, mark);

    public List<MenuSeen> MenusSince(int mark) => Since(_menus, mark);

    public List<DialogSeen> DialogsSince(int mark) => Since(_dialogs, mark);

    /// <summary>
    /// The first title since the mark that matches, or null when none came in time.
    /// </summary>
    public async Task<string?> WaitTitleAsync(int mark, Func<string, bool> match, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            if (Since(_titles, mark).FirstOrDefault(match) is { } title)
            {
                return title;
            }

            await Task.Delay(20);
        }

        return null;
    }

    public void OnTitle(string title) => Add(_titles, title);

    public void OnCursor(CefCursorType type) => Add(_cursors, type);

    public void OnPopupShow(bool show) => Add(_popupShows, show);

    public void OnPopupSize(CefRect rect)
    {
        lock (_lock)
        {
            _popupRect = rect;
        }
    }

    public void OnPopupFrame(bool gpu)
    {
        Interlocked.Increment(ref _popupFrames);
        if (gpu)
        {
            Interlocked.Increment(ref _popupGpuFrames);
        }
    }

    public void OnScreenPoint() => Interlocked.Increment(ref _screenPoints);

    private int Count<T>(List<T> list)
    {
        lock (_lock)
        {
            return list.Count;
        }
    }

    private List<T> Since<T>(List<T> list, int mark)
    {
        lock (_lock)
        {
            return list.Skip(mark).ToList();
        }
    }

    private void Add<T>(List<T> list, T item)
    {
        lock (_lock)
        {
            list.Add(item);
        }
    }

    /// <summary>
    /// A context menu: where, on what, and the items of CEF's default menu.
    /// </summary>
    internal sealed record MenuSeen(int X, int Y, CefContextMenuTypeFlags Flags, IReadOnlyList<string> Items);

    /// <summary>
    /// A file dialog: its mode and filters.
    /// </summary>
    internal sealed record DialogSeen(CefFileDialogMode Mode, IReadOnlyList<string> Filters);

    private sealed class MenuHandler(InputEvents events) : CefContextMenuHandler
    {
        protected override void OnBeforeContextMenu(CefBrowser browser, CefFrame frame, CefContextMenuParams parameters, CefMenuModel model)
        {
            var items = Enumerable.Range(0, model.Count).Select(model.GetLabelAt).Where(l => l.Length > 0).ToList();
            events.Add(events._menus, new MenuSeen(parameters.X, parameters.Y, parameters.TypeFlags, items));
            model.Clear();
        }
    }

    private sealed class DialogHandler(InputEvents events) : CefDialogHandler
    {
        protected override bool OnFileDialog(CefBrowser browser, CefFileDialogMode mode, string title, string defaultFilePath,
            IReadOnlyList<string> acceptFilters, IReadOnlyList<string> acceptExtensions, IReadOnlyList<string> acceptDescriptions,
            CefFileDialogCallback callback)
        {
            events.Add(events._dialogs, new DialogSeen(mode, acceptFilters));
            callback.Cancel();
            return true;
        }
    }
}
