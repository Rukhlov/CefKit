# CefKit

A .NET 10 binding to the [Chromium Embedded Framework](https://github.com/chromiumembedded/cef) (CEF) C API for
Windows and Linux x64.

- **Generated interop.** `CefKit.Interop` is generated with [ClangSharp](https://github.com/dotnet/ClangSharp)
  from the CEF C API headers: every struct, enum and function, with function pointers instead of delegates.
  The CEF API version is pinned, so libcef patch updates need no regeneration.
- **Thin managed layer.** Browsers in child windows or off-screen (CPU frames, D3D11 shared textures on Windows,
  dma-buf planes on Linux), mouse, keyboard and text input, the common handlers (popup widgets, cursors, context
  menus and file dialogs among them), request contexts, CEF threads, a JavaScript channel to the pages
  (evaluation, messages and queries both ways, a ping; without DevTools and without code of the application in the
  render process), and the DevTools protocol.
- **Native sub-process.** CEF sub-processes run `cefkit-helper`, a NativeAOT executable: no .NET runtime start-up in
  every renderer, GPU and utility process, and a crashed renderer is reported in milliseconds. In render processes
  it runs CefKit's side of the JavaScript channel.
- **No C++/CLI, no wrapper DLL.** Plain P/Invoke into libcef; the library is AOT-compatible.

Status: early. The API covers what an embedder of off-screen and windowed pages needs and grows on demand; the
raw interop covers the whole C API. The smoke check passes on Windows and on Linux (Ubuntu 24.04 with Xvfb,
software rendering) in CI. What is left: [ROADMAP.md](ROADMAP.md).

CEF binaries are the standard builds from the [Spotify CDN](https://cef-builds.spotifycdn.com/index.html). They
have no proprietary codecs (H.264, AAC, HEVC): a build with them is a separate runtime, and its patent licensing
is the distributor's responsibility.

## Packages

| Package | Contents |
| --- | --- |
| `CefKit` | the managed library (`lib/net10.0`), any OS |
| `CefKit.Runtime.win-x64`, `CefKit.Runtime.linux-x64` | libcef, its resources and locales, `cefkit-helper` |

A runtime package copies its files next to the application output and to the publish directory: for its runtime
identifier, or for a build without one on the matching OS (`<CefKitCopyRuntime>false</CefKitCopyRuntime>` turns
this off). Its version is the CEF version and a package revision (`158.0.7.1`: CEF 158.0.7, revision 1, which is
`runtimeRevision` in `cef-version.json`); `CefKit` loads any libcef that supports its pinned CEF API version.
On Linux `libcef.so` is stripped of debug symbols: 1.4 GB with them.

`<CefKitHelperName>name</CefKitHelperName>` in the application's project gives the helper a name of its own,
`name.exe` on Windows (the Details tab of the Task Manager) or `name` on Linux (`ps`; at most 15 characters): the
runtime package copies it under that name and passes the name on to `CefRuntime.HelperFileName` and `HelperPath`
through `runtimeconfig.json` (built in with NativeAOT), so it needs the CefKit of the same release. The Processes
tab of the Task Manager shows the description of the helper, "CefKit browser sub-process", whatever its name.

The packages are on [nuget.org](https://www.nuget.org/packages/CefKit). `pwsh eng/pack.ps1` puts them in `nupkgs/`,
and CI uploads them as the `packages-Windows` and `packages-Linux` artifacts of every run.

## Using it

```csharp
using CefKit;

CefRuntime.Load();                       // libcef next to the application; checks the CEF API version
if (args.Any(a => a.StartsWith("--type="))) return CefRuntime.ExecuteProcess();   // only without the helper

var settings = new CefSettings
{
    BrowserSubprocessPath = CefRuntime.HelperPath,     // cefkit-helper next to libcef
    WindowlessRenderingEnabled = true,
    RootCachePath = Path.Combine(Path.GetTempPath(), "my-app-cef"),
};
CefRuntime.Initialize(settings);

// MyChannel : CefScriptChannel gets channel.post of the pages in OnMessage
var channel = new MyChannel { DocumentScript = "window.close = () => channel.post({ close: true });" };
var client = new CefClient
{
    RenderHandler = new MyRenderHandler(),
    LifeSpanHandler = new MyLifeSpanHandler(),
    ScriptChannel = channel,
};
CefBrowserHost.CreateBrowser(CefWindowInfo.Offscreen(sharedTexture: true), client, "https://duckduckgo.com");

// ... once MyLifeSpanHandler.OnAfterCreated gave you a browser (keep browser.Clone()):
using (var frame = browser.GetMainFrame()!)
{
    var title = await channel.EvaluateAsync(frame, "document.title");   // a JsonElement; promises are awaited
}

// close the browsers, dispose CefKit objects, then from the thread that called Initialize:
CefRuntime.Shutdown();
```

Rules of the road:

- **Ownership.** A `CefObject` (browser, frame, host...) owns one CEF reference: dispose it. Objects passed to
  handler methods are released when the method returns; keep a `Clone()` to use one later.
- **Threads.** Handlers run on CEF threads, mostly the UI thread (`CefThreadId.UI`). `CefRuntime.PostTask` and
  `CefRuntime.InvokeAsync` run code there. Exceptions in handlers never reach CEF: they go to
  `CefRuntime.CallbackException`, and without subscribers (as in sub-processes, where CefKit's side of the
  JavaScript channel runs) to the CEF log as errors: the file of `CefSettings.LogFile`, which every process writes to.
- **JavaScript.** `CefClient.ScriptChannel`, a subclass of `CefScriptChannel`, needs the `CefKit.Runtime` of the
  same release: its helper has CefKit's side of the channel in the render process (with an older one nothing answers).
  - Its settings are read when a browser is created and copied into its popups (a popup that `OnBeforePopup` gives
    a client of its own gets the channel of that client). Every document of a covered frame (the main frame; every
    frame with `Subframes`) gets CefKit's layer right after its commit, scripts or not.
  - `EvaluateAsync` returns the completion value of a script as JSON (no `return` needed, a promise is awaited; the
    page's Content Security Policy does not apply), `PingAsync` is answered without JavaScript, `Post` goes to
    `channel.onmessage` of the page. Calls of a document whose frame goes away, or whose render process ends, end
    with `CefScriptChannelException`. Before the first commit of a browser, and after a crash until the next one,
    CEF holds requests back.
  - The page gets the channel only where its origin is in `AllowedOrigins` (empty: any): `DocumentScript` runs
    before the page's scripts with `channel` as its argument; `channel.post(value)` comes to `OnMessage`,
    `channel.query(value)` to `OnQuery`; `GlobalName` shows the channel to page scripts too.
- **Command line.** Chromium switches go in `CefApp.OnBeforeCommandLineProcessing`. The browser process command
  line has CEF's switches there already, among them `--disable-features` with the features CEF turns off:
  `AppendSwitch` replaces a value (the last one counts), `AppendToListSwitch` adds to such a list.
  - With CEF 158 Chrome's component extension "Gemini in Chrome" runs a service worker from the start, in an
    extension process of its own (about 20 MB of private memory, one per application). CEF leaves it on; for the
    browser process (empty process type) `commandLine.AppendToListSwitch("disable-features", "ApiGlicPrivate")`
    turns it off.
- **Input of off-screen browsers.** The host takes it from any thread (`SendMouseMoveEvent`, `SendMouseClickEvent`,
  `SendMouseWheelEvent`, `SendKeyEvent`, `ImeCommitText`); points are relative to the view, in DIP. Seen with
  CEF 156 on Linux (the smoke check):
  - A click reaches the page without the browser having the focus, text does not: keys and text need
    `SetFocus(true)`, which `CefFocusHandler.OnSetFocus` must not refuse.
  - A move with a button held is a drag only with the button's flag in `Modifiers`
    (`CefEventFlags.LeftMouseButton`...): without it the page sees a plain move (`MouseEvent.buttons` 0).
  - A key that types: `RawKeyDown`, `Char` and `KeyUp`; `ImeCommitText` inserts text without key events.
  - A wheel delta of 120 scrolls 120 pixels on Linux; on Windows it is one notch, scaled by the system settings.
  - Popup widgets (the list of a select element): their frames come as `CefPaintElementType.Popup`, their place to
    `CefRenderHandler.OnPopupSize`; the embedder draws them over the view. Input inside their rectangle goes to them.
  - Without a parent window CEF cannot show its context menu (it logs an error and cancels the menu): a
    `CefContextMenuHandler` clears the model. File dialogs: a `CefDialogHandler` answers them.
- **Popups.** CEF makes a popup a top-level window, also for an off-screen opener. `CefLifeSpanHandler.OnBeforePopup`
  with a `CefPopupRequest` keeps it off-screen (`WindowInfo = CefWindowInfo.Offscreen()`; its client, the opener's
  unless `Client` gives another, needs a render handler), gives it settings of its own, or cancels it.
  `no_javascript_access` is not offered: with CEF 156 a window of `window.open` with it set never loads, and
  Chromium 158 has the same code.
- **History.** `CefBrowser.GoBack` and `GoForward` step as the buttons of Chrome do: over the entries that a page
  left by itself, without a user gesture (a page that leads on during its load); `history.back()` of the page does
  not skip them. `CanGoBack` and `CanGoForward` are the flags of the last `CefLoadHandler.OnLoadingStateChange`, which
  same-document navigations (`history.pushState`) bring too; they count every entry, so `CanGoBack` is true where
  `GoBack` goes nowhere, such as in a browser whose first page added an entry during its load.
  `CefDisplayHandler.OnAddressChange` comes after every navigation of the main frame, same-document ones included;
  `CefLoadHandler.OnLoadStart` comes right before it only for a new document.
- **Windows.**
  - An executable that runs CEF declares Windows 10 compatibility and per-monitor (v2) DPI awareness in its
    manifest, as `cefkit-helper` does (`src/CefKit.Helper/app.manifest`). A sub-process executable without them
    (e.g. the application's own, the default .NET manifest has neither) makes the GPU process of a windowed browser
    fail at start: three times, then CEF renders without GPU.
  - Windowed browsers: `CefWindowInfo.Child`; the embedder sizes the browser window (`SetWindowPos`, asynchronously:
    the window belongs to the CEF UI thread). `WS_EX_NOACTIVATE` in `WindowsExStyle` keeps creation from activating
    the parent. To close a browser and keep its parent, `DoClose` destroys the browser window (posted to the UI
    thread) and returns true; otherwise CEF sends `WM_CLOSE` to the top-level window.
  - After a render process is replaced (a crash or a kill, then the next navigation), Chromium makes its widget
    window, a child of the browser window, the foreground window, whatever `CefFocusHandler` answers. An embedder
    whose windows must not take the foreground gives it back, as the smoke check's `TestWindow` does.
- **Linux.**
  - `CefSettings.DisableSignalHandlers` is true by default: the .NET runtime has its own signal handlers. Chromium's
    browser process still replaces four of them during the initialization: SIGCHLD with an empty handler, after which
    .NET would never learn that a child process of the application has exited (`Process.WaitForExit` would not
    return), and SIGHUP, SIGINT and SIGTERM. `CefRuntime.Initialize` puts back the dispositions the process had
    before (`CefSettings.RestoreSignalHandlers`, true by default; `CefRuntime.RestoredSignals` names them).
  - CEF starts sub-processes directly: CefKit adds `--no-zygote` to the browser process (also with
    `CommandLineArgsDisabled`), which needs `NoSandbox`. Chromium's zygote launches no children from
    `cefkit-helper` or a .NET executable yet and then aborts the process (`GPU process launch failed:
    error_code=1002`, `GPU process isn't usable`): `CefSettings.LinuxZygote` is for debugging only.
  - CEF needs an X server or a Wayland compositor (`DISPLAY`, `WAYLAND_DISPLAY`), otherwise `Initialize` returns
    false; off-screen browsers run without one with `--ozone-platform=headless`.
  - Shared textures are dma-buf planes: they need GPU compositing and a GBM device. Without GPU compositing the
    frames come to `OnPaint`, without a GBM device (e.g. WSL) none come at all.
  - WSL: OpenGL is llvmpipe by default, which Chromium blocklists (software compositing, no WebGL);
    `GALLIUM_DRIVER=d3d12` gives it the GPU of the host.

## Building

Requirements: .NET 10 SDK or newer with its current patch (NativeAOT compiles the SDK's runtime into the helper,
and NuGet audit fails a vulnerable one with NU1903), PowerShell 7; for the NativeAOT helper the Visual Studio C++
tools on Windows, `clang` and `zlib1g-dev` on Linux. On Linux `fetch-cef.ps1` unpacks with `lbzip2` or `bzip2`,
CEF needs the libraries that `.github/workflows/ci.yml` installs (`libnss3`, `libasound2t64`...), and the smoke
check a display: `xvfb-run -a` or `--switch ozone-platform=headless`.

```
pwsh eng/fetch-cef.ps1                 # CEF of cef-version.json for this OS -> artifacts/cef (SHA1-checked)
pwsh eng/publish-helper.ps1            # cefkit-helper for this OS -> artifacts/helper/<rid>
dotnet build CefKit.slnx
dotnet test tests/CefKit.Tests         # interop layout, reference counting, list switches, input and handler calls
artifacts/bin/CefKit.Smoke/debug/CefKit.Smoke     # end-to-end check with a real CEF
```

The smoke check opens an animated page off-screen, counts frames, evaluates JavaScript through DevTools, crashes
the render process and reloads, sends input to a page of its own (focus, cursors, a click, text, a key, a double
click, a drag, the context menu, the list of a select element, a file dialog, the wheel), steps through the history
of browsers of its own (back and forward, `pushState`, an entry a page adds by itself), finds an exception of a
callback in the CEF log, then closes and shuts down; `--shared-texture` (frames must be GPU textures),
`--disable-gpu`, `--self-subprocess`, `--no-crash`, `--no-input`, `--seconds N` and `--switch name[=value]` vary it.
`--windowed` (Windows) shows the page in a child window of a test window on the screen instead: window styles and
bounds, frames and pixels, a new size, a crash and a kill of the render process, closing through `DoClose`, and
that CEF neither activates the parent nor keeps the foreground, nor loses its GPU process. `--channel` checks the
JavaScript channel instead, in five off-screen browsers: the document script, post, query and onmessage,
evaluations and their errors, a ping, a navigation, a reload and a crash while a script runs, documents without
scripts and under `script-src 'none'`, allowed origins, subframes, off-screen popups with the opener's client and
with one of their own, and refused popups that let their client go.

Packages, and the same smoke check built from them as an application gets them:

```
pwsh eng/pack.ps1 [-Package CefKit,Runtime] [-VersionSuffix dev.1]   # -> nupkgs/
dotnet build samples/CefKit.Smoke.Packages -c Release
artifacts/bin/CefKit.Smoke.Packages/release/CefKit.Smoke
```

The runtime package is packed for the current OS only (NativeAOT does not cross-compile); on Linux the script
needs `strip` (binutils). Bump `runtimeRevision` in `cef-version.json` when a runtime package changes without a CEF
update, e.g. a new helper.

## Updating CEF

1. Set `cefVersion` (and `apiVersion` for a new branch) in `cef-version.json`, and `runtimeRevision` back to 1.
2. `pwsh eng/fetch-cef.ps1 -Platform windows64` and `-Platform linux64`: generation needs the headers of both.
3. `pwsh eng/generate.ps1` and review the diff of `src/CefKit/Interop` and `tests/CefKit.Tests/Interop`.
4. Build, test, run the smoke check on both platforms.

## Layout

```
cef-version.json                CEF version, pinned CEF API version, runtime package revision
eng/                            fetch-cef, generate (ClangSharp), publish-helper, pack, CefRuntime.targets
src/CefKit/                     Interop/Generated* (generated), the managed layer
src/CefKit.Helper/              cefkit-helper, the NativeAOT sub-process
src/CefKit.Runtime/             CefKit.Runtime.<rid> packages: project and build targets
samples/CefKit.Smoke/           end-to-end check
samples/CefKit.Smoke.Packages/  the end-to-end check built from the packages
tests/CefKit.Tests/             generated layout tests and unit tests
```

## License

MIT, see [LICENSE](LICENSE). CEF and Chromium licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
