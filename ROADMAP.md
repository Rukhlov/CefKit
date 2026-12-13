# Roadmap

State on 2026-12-13 and the work that is left, written so that it can go on from another machine. Decisions and
findings that the code does not show are recorded here as well.

## State

- Generated interop for CEF API version 15600 (from the CEF 158.0.7 headers; those of 156.0.15 gave the same), the
  managed layer, the NativeAOT `cefkit-helper`, 576 unit tests on Linux. The runtime is CEF 158.0.7 (item 5): the
  runtime packages 158.0.7.1 with `CefKit` 0.4.0 on nuget.org. The observations below were made with CEF 156.0.15,
  those of item 5 with 158.0.7.
- The smoke check (`samples/CefKit.Smoke`), off-screen:
  - Windows (development machine and CI): 60 fps with CPU frames and with D3D11 shared textures, JavaScript through
    DevTools, a crashed renderer reported in 5–36 ms, reload in about 20 ms. With the .NET executable as the
    sub-process (`--self-subprocess`) the same crash was reported after 13.9 s, and five sub-processes took 193 MB
    of private memory against 175 MB with the helper. On 2026-11-21: 6–7 ms with the helper; 10.5–10.7 s with the
    .NET executable in two runs of three and 77 ms in the third (Windows Error Reporting holds the crashed process,
    not always).
  - Linux (CI: Ubuntu 24.04, Xvfb, `--disable-gpu`): passes when CEF starts sub-processes without the zygote
    (`--no-zygote`, the default of `CefSettings.LinuxZygote`); a crashed renderer is reported in 350–375 ms. With a
    GPU on a native machine: item 3 of Next.
- Windowed browsers (`--windowed`, Windows; development machine 2026-11-21, monitor scale 1.5): a child window of a
  test window, Alloy style, `WS_DISABLED` and `WS_EX_NOACTIVATE` as given, bounds in physical pixels; the page at
  the monitor's 160 fps, its pixels on the screen; a new size of the parent reaches the page in 5 ms; a crash and a
  kill of the renderer reported in 8–14 ms, reload in 35–65 ms; closing through `DoClose` (the browser window is
  destroyed, the parent kept, no `WM_CLOSE` to it); the parent is never activated. The same with `--disable-gpu`
  and `--self-subprocess`. Found:
  - **The helper had no Windows manifest**, only the default one of .NET: no Windows 10 compatibility, no DPI
    awareness. The GPU process of a windowed browser then failed a check at start (exit code 0x80000003) three
    times, and CEF went on without GPU; off-screen browsers were not affected. `src/CefKit.Helper/app.manifest`
    declares both, as CEF's own samples do, and NativeAOT copies it into the executable: no failures since, also
    with the smoke check's own executable as the sub-process once it got the same manifest. The runtime packages
    changed, hence `runtimeRevision` 2.
  - **Chromium takes the foreground after a render process is replaced**: with the navigation after the crash it
    makes its widget window (`Chrome_WidgetWin_1`, a child of the browser window) the foreground window, 1 ms after
    `OnSetFocus` (navigation), which the focus handler refuses; `WS_EX_NOACTIVATE` added to that window changes
    nothing. Not seen after the kill in the same run: Chromium seems to treat its widget as still active. It is
    Chromium's, not the binding's: an embedder saw the same with CefSharp. The smoke check's test window hands the
    foreground back (a foreground event hook; this process may do it while it holds the foreground) and fails only
    if a window of another process keeps it lost.
- Packages (`eng/pack.ps1`): `CefKit` 0.1.0 and `CefKit.Runtime.<rid>` 156.0.15.2 (with the helper's manifest),
  on nuget.org since 2026-11-22 (uploaded by hand), built from commit 9dd91ce (the Linux runtime with the package path
  fix below) and checked before the upload by an application consuming them from a local folder: 183 MB
  for win-x64 and 154 MB for linux-x64 (`libcef.so` stripped from 1.4 GB); nuget.org accepts up to 250 MB. The
  smoke check built from them passes on Windows and in WSL (Ubuntu 24.04), and in CI on both systems since commit
  356d545. Checked on Windows besides: a RID-specific publish, a reference through a library project and
  `CefKitCopyRuntime=false`. Packed on Linux, the runtime files were under `runtime//` (a double slash, also in
  156.0.15.1): the package path is `runtime/` instead of `runtime\` now.
- `CefKit` 0.2.0 (item 7: the signal handlers of .NET put back on Linux; the runtime packages stay 156.0.15.2) packed
  on Windows from commit 2ed5118 (`pwsh eng/pack.ps1 -Package CefKit`), on nuget.org since 2026-11-29 (uploaded by
  hand): the unit tests pass on Windows (the two signal tests are Linux only), the smoke check built from the 0.2.0
  packages passes on Windows and in WSL (Ubuntu 26.04), there with `SignalCheck`; the `CefKit.dll` nuget.org serves is
  the packed one byte for byte.
- `CefKit` 0.3.0: input of off-screen browsers (the runtime packages stay 156.0.15.2), packed on Windows from commit
  3301b02 (`pwsh eng/pack.ps1 -Package CefKit`), on nuget.org since 2026-12-02 (uploaded by hand): the unit tests pass
  on Windows (the two signal tests are Linux only), the smoke check built from the 0.3.0 packages passes on Windows
  (off-screen with every input check, `--shared-texture`, `--windowed`) and in WSL (Ubuntu 26.04), there with
  `SignalCheck`; the `CefKit.dll` nuget.org serves is the packed one byte for byte. Asked for by an embedder (its
  pages on Linux and Windows: an operator's mouse and keys in them):
  - `CefBrowserHost`: `SendMouseMoveEvent`, `SendMouseClickEvent`, `SendMouseWheelEvent`, `SendCaptureLostEvent`,
    `SendKeyEvent`, `ImeCommitText` (the replacement range and cursor position of the C API are for macOS only:
    `CefRange::InvalidRange()` and 0 go to CEF); `CefMouseEvent`, `CefKeyEvent`, `CefEventFlags`,
    `CefMouseButtonType`, `CefKeyEventType`.
  - Handlers: `CefRenderHandler.GetScreenPoint`, `OnPopupShow`, `OnPopupSize`; `CefDisplayHandler.OnCursorChange`
    (`CefCursorType`, `CefCursorInfo`); `CefContextMenuHandler` (`OnBeforeContextMenu` with `CefContextMenuParams`
    and `CefMenuModel`) and `CefDialogHandler` (`OnFileDialog` with `CefFileDialogCallback`) on `CefClient`.
  - Facts from the CEF 156 sources (branch 8078): the host posts input to the UI thread when called elsewhere
    (`browser_host_base.cc`, `alloy_browser_host_impl.cc`); `KeyboardEvent.code` comes from the native key code, the
    XKB key code on Linux and the scan code on Windows (`browser_platform_delegate_native_linux.cc`, `_win.cc`;
    `ui/events/keycodes/dom/keycode_converter.cc` of Chromium 156.0.8078.80); a `Char` event takes its character from
    `character` on Linux and from `windows_key_code` on Windows; CEF asks `GetScreenPoint` for every mouse event
    (`browser_platform_delegate_native_aura.cc`); `SendCaptureLostEvent` does nothing, no platform delegate
    implements it (`CefBrowserPlatformDelegate::SendCaptureLostEvent` is `NOTIMPLEMENTED()` in
    `browser_platform_delegate.cc`); an empty context menu model shows no menu, without a handler an
    off-screen browser without a parent window logs "Window handle is required for default OSR context menu" and
    cancels it (`menu_manager.cc`, `menu_runner_views_aura.cc`).
  - Unit tests (537 on Linux): the arguments as CEF gets them, through fake CEF objects (`FakeCefObject`), and the
    handlers called through their structs. The smoke check sends input to a page of its own (`InputRun`); on the
    native Ubuntu 26.04 machine, built with `-p:CefKitSource=true` against the 156.0.15.2 runtime, Ozone headless,
    with the GPU (`--use-angle=gl-egl`) and with `--disable-gpu`, every check passed: focus, cursors (Hand over a
    link, IBeam over a text field), click, text, a key with `KeyboardEvent.code`, double click, drag, context menu
    (7 default items for a text field, cleared), the list of a select element (its frames, a choice by a click in it),
    a file dialog canceled (the page gets `cancel`), the wheel. Found by it (README, "Input of off-screen browsers"):
    without the focus of the browser a click reaches the page and text does not; a move with a button held is a drag
    only with the button's flag; a wheel delta of 120 scrolls 120 pixels on Linux. On Windows (the 0.3.0 packages,
    2026-12-02) every check passes too, and the same delta scrolls 100 pixels there. CI: not checked.
- `CefKit` 0.4.0 and the runtime packages 158.0.7.1, packed on 2026-12-13 from commit d4c021f, on nuget.org since
  2026-12-13 (uploaded by hand; the runtimes took a while longer to appear than `CefKit`): `CefKit` and
  `CefKit.Runtime.win-x64` (190 MB) on Windows (`pwsh eng/pack.ps1`), `CefKit.Runtime.linux-x64` (160 MB) in WSL
  (Ubuntu 24.04, `pwsh eng/pack.ps1 -Package Runtime`), both from the clean tree of that commit. What nuget.org
  serves is what was packed: every entry the same in size and CRC-32 (nuget.org adds its signature), `CefKit.dll`
  and both helpers byte for byte. In
  it: the JavaScript channel (item 9, commit d985de3), the fix of `OnBeforePopup`, which kept a reference to the
  client for every popup (a browser that refused popups never let its client go), the history of a browser (item 8,
  commit ee12990), the CEF log for exceptions of callbacks without subscribers (item 9, "The CEF log", commit
  df8515a), popups with all of the arguments of `OnBeforePopup` (item 9, "Popups", commit e5de51a), the helper in
  process lists (item 10, commit 165ab7a) and the runtime on CEF 158.0.7 (item 5, commit cd51d53; decided instead of
  156.0.30). Checked from the packages: on Windows the unit tests, the smoke check off-screen with every input check,
  `--shared-texture`, `--windowed` and `--channel`, a `win-x64` publish, `CefKitHelperName` and
  `CefKitCopyRuntime=false` (no CEF file in the output); in WSL, with the `CefKit` package packed on Windows (the same
  SHA-256), the smoke check with `SignalCheck` and `--channel`. CI runs on pushes to every branch since commit ecc6fff
  and checks the channel (`--channel`) on both systems; it passed for ee12990, e5de51a, 165ab7a, cd51d53 and d4c021f.

## Next

1. **CI actions on Node.js 24.** GitHub runs the v4 actions (checkout, setup-dotnet, cache, upload-artifact) on
   Node.js 24 instead of 20 with a deprecation warning: move them to their current major versions.
2. **Zygote and sandbox on Linux**, on a Linux machine or in WSL rather than through CI runs. Known: with the zygote
   every child launch fails with `GPU process launch failed: error_code=1002`, then Chromium aborts with
   `GPU process isn't usable`; the helper alone starts and loads libcef
   (`cefkit-helper --type=gpu-process --no-sandbox`). Chromium's Linux sandbox needs the zygote, so until this works
   `NoSandbox` stays true. Steps:
   - the smoke check has no switch for the zygote yet: add `--zygote` (`CefSettings.LinuxZygote = true`);
   - run `cefsimple` of the same CEF distribution in the same environment: does its zygote launch children;
   - verbose logs of the zygote and the launcher: `--switch enable-logging=stderr --switch v=1`;
   - check what the zygote gives the helper (`--type=zygote` and its file descriptors) and whether
     `CefRuntime.ExecuteProcess` in the NativeAOT helper handles it like a C++ sub-process executable.
3. **GPU frames on Linux.** Checked on 2026-11-22 on a native Ubuntu 26.04 machine (Intel UHD 750 with Mesa 26.0.8,
   GeForce RTX 5070 Ti with the 595 driver) with the smoke check built from the 156.0.15.2 packages:
   - Off-screen with `--ozone-platform=headless` and neither X nor Wayland, the GPU process starts with an explicit
     ANGLE backend, on both GPUs: `--use-angle=vulkan` (`--enable-features=Vulkan` puts Skia on Vulkan as well) or
     `--use-angle=gl-egl` (`EGL_PLATFORM=surfaceless` is not needed). GPU compositing, GPU rasterization and WebGL
     are on, frames come to `OnPaint`. Without `--use-angle`, ANGLE takes OpenGL over X11 and the first GPU process
     exits for want of a display. ANGLE is linked into `libcef.so`.
   - WebGL without a GPU (SwiftShader) needs `--enable-unsafe-swiftshader`: with `--disable-gpu` alone a page gets no
     WebGL context; `--use-angle=swiftshader` alone works, with a deprecation warning in the page console.
   - `--shared-texture` under Ozone headless gives no frames at all, neither `OnAcceleratedPaint` nor `OnPaint`: the
     headless platform has no GBM device, so the video capturer of viz cannot allocate a frame ("Unable to allocate
     frame for first frame capture: OOM?"); `--enable-native-gpu-memory-buffers` and `--render-node-override` change
     nothing. The smoke check's message for this case is right.
   - Real dma-bufs come where Ozone has a GBM device on the GPU ANGLE renders with: Ozone X11 takes the X server's
     DRI3 device (`--render-node-override` is ignored), Ozone Wayland the device of the compositor (Vulkan is not
     supported with Ozone Wayland). A GBM device on another GPU fails the import, and ANGLE on GLX (the X11 default)
     imports no dma-buf. Corrected on 2026-11-29: the legacy `wl_drm` is not needed. Chromium 156 binds
     `zwp_linux_dmabuf_v1` 4 and opens the GBM device of its `main_device` (the GPU process gets it as
     `--render-node-override`), so a headless cage or sway is enough: on NVIDIA frames come as is, on Intel only when
     the compositor announces no modifiers (cage: `WLR_EGL_NO_MODIFIERS=1`; with its modifier list Chromium fails to
     allocate the capture buffer, which modifier breaks it is not examined), and on NVIDIA that setting hangs the
     initialization. The earlier "no frames under cage and sway" was seen on Intel only. A frame is one plane,
     `CEF_COLOR_TYPE_BGRA_8888`, with the driver's modifier: Intel X-tiled (`0x0100000000000001`, stride 3584 for
     800 pixels; Ozone X11 on the Xwayland of a headless cage on the Intel GPU, `--use-angle=gl-egl`), NVIDIA
     block-linear (`0x0300000000606014`; Ozone Wayland under GNOME). The descriptors are dma-bufs (`fstatfs` gives
     `DMA_BUF_MAGIC`); the capturer cycles two buffers and every call gets a new descriptor, valid during the call.
   - Found on 2026-11-29 by an embedder (its pages on Linux: CEF on Ozone Wayland against its own
     headless cage on the GPU of the consumer, frames copied on the GPU in the callback), runtime 156.0.15.2:
     - With `--ozone-platform=wayland` frames without shared textures come to `OnPaint` as well, and
       `--use-angle=gl-egl` works. The compositor is needed at start only: after it is killed pages still open and a
       crashed GPU process comes back on the same render node.
     - A frame is top-down (row 0 is the top row). Imported as an EGL image and a 2D texture in a context of the same
       GPU: NVIDIA block-linear `0x0300000000606014`, Intel as the driver laid it out.
     - A frame can arrive before the GPU has drawn it (chromiumembedded/cef#4313, closed on 2026-11-12). Mesa puts an
       implicit fence on the dma-buf: under a heavy WebGL page the write was still pending in 497 of 498 frames
       (`DMA_BUF_IOCTL_EXPORT_SYNC_FILE`, 9 ms on average), and a reader on the same GPU is ordered after it. The NVIDIA
       driver puts none (never pending), and a frame copied too early is black: 0 of about 738 copies for pages drawn
       faster than the frame period, 3–6% when the GPU is overloaded (27 ms per frame), 2 of 624 during 30 quick
       resizes; on Intel 0. The fix (the capturer waits for the GPU work for native-handle shared images too) is
       Chromium's crrev.com/c/8589742, in Chromium from 158.0.8127.0, so in the 158.0.7 runtime of 0.4.0; CEF 156
       carries it as a patch (commit 57389f0 on branch 8078, "This carries crrev.com/c/8589742": in 156.0.34, not in
       156.0.15). Not checked yet with a runtime that has it: a native Linux machine with an NVIDIA GPU.
   - Left: the smoke check prints the plane count and format only: print the modifier and plane layout and check the
     descriptor; the pixels of a GPU frame are not checked yet. A GBM device for the headless platform needs no
     patched CEF any more: Chromium commit 0e79b9ec4c16 "ozone/headless: Support GBM native pixmaps on Linux"
     (2026-11-26, M160; chromiumembedded/cef#4356) allocates GBM pixmaps under Ozone headless when a render node is
     there, so with CEF on Chromium 160 `OnAcceleratedPaint` should work headless as is (not checked).
4. **Publishing to nuget.org.** The first versions went up by hand (see State). A published version is final: any
   change is a new version (`runtimeRevision` for the runtime). Left, if wanted: an API key as a repository secret and
   a workflow job on a version tag that takes the `packages-Windows` and `packages-Linux` artifacts and pushes them
   with `--skip-duplicate`; reserve the `CefKit` ID prefix. Public packages go to nuget.org: GitHub Packages needs a
   token even to read public NuGet packages.
5. **CEF updates.** On 2026-12-13 the runtime moved to CEF 158.0.7 (Chromium 158.0.8127.108, stable since
   2026-12-03; runtime 158.0.7.1, in 0.4.0), decided instead of 156.0.30: the newest stable branch, for the same work.
   The CDN had then 158.0.7, 156.0.34 (2026-12-05), the LTS 150.0.25, and nothing of 160 yet (branch 8195 exists).
   - The interop stays at API version 15600: CEF 158 supports 13300 to 15800 (`cef_api_versions.json` of branch
     8127), and its hashes of 15600 are those of branch 8078, the ones `CefApiVersion` checks. Regenerated from the
     158.0.7 headers at 15600, every generated file is the same but the CEF version in `CefApiVersion.cs`.
   - Checked with 158.0.7 on Windows: the unit tests; the smoke check off-screen (also `--shared-texture`,
     `--disable-gpu`, `--self-subprocess`), `--windowed` and `--channel` (also with `--self-subprocess`); the
     packages (the Windows runtime 190 MB, under the 250 MB of nuget.org) and the smoke check from them (also
     `--shared-texture` and `--channel`). Of four runs with `--self-subprocess` the first ended in a timeout, its step
     not seen; the other three passed, the crash reported in 73–80 ms (Windows Error Reporting holding the crashed
     .NET process, as in State, is the likely cause). Sub-processes took 202 MB of private memory in five processes,
     against 169 MB in four with 156.0.15 (the counts of the smoke check, at its end). Sampled at the same moments of
     the same run (Windows, the animated page): the same kinds of processes with the same memory each (GPU 93–96 MB,
     network service about 14, storage service about 9, renderers 16–23), and with 158 one renderer more, started
     0.3 s after the initialization with `--extension-process`: the service worker of Chrome's component extension
     "Gemini in Chrome" (`admccjkmockfdflocgggjfgdacdodkdf`, `glic_extension`: "Enables seamless transitions to
     gemini.google.com", permission `glicPrivate`, `externally_connectable` to gemini.google.com and
     search.google.com), about 20 MB; one per application, not per request context. Chromium adds the extension
     when the feature `ApiGlicPrivate` is on (`ComponentLoader::AddGlicExtension`), enabled by default in 156 and 158
     alike, but with 156 its worker did not run (no such DevTools target). `--disable-features=ApiGlicPrivate`
     removes it: five sub-processes, 154–157 MB, as with 156 (150–155 MB); `--disable-features=Glic` does not. CEF
     turns off `GlicActorUi` (in the `--disable-features` of its sub-processes), not this. In WSL (Ubuntu 24.04,
     Xvfb, `--disable-gpu`): the unit tests, the smoke check (the crash reported in 256 ms; the signal handlers put
     back as before: SIGHUP, SIGINT, SIGPIPE, SIGTERM, SIGCHLD), `--channel` and `--self-subprocess` (the crash in
     349 ms); the Linux runtime (160 MB, `libcef.so` stripped from 1,424 to 272 MB) and the smoke check from the
     packages.
   - Next: patch releases of 158 need no regeneration; for long support the LTS 160 when it is out (an LTS lives about
     nine months; 150 is supported until April 2027). API version 15800 brings the unified input API of
     chromiumembedded/cef#4306: `SendMouseEvent` with `CefMouseInputEvent` (the old mouse functions are deprecated),
     `SendWheelEvent` with `CefWheelInputEvent`, `CefKeyboardInputEvent`, touch events for windowed browsers.
     `CefBrowserHost` moves to them with the API version, regenerated.
6. **Windowed browsers on Linux** (an X11 parent), if an embedder needs them: the windowed smoke check is Windows
   only. Windows: the windowed step of CI is new with the change that added it; see that its run passes (an
   interactive desktop is assumed; the pixel check reports itself skipped where the screen cannot be read).

7. **Signal handlers of .NET on Linux**: done on 2026-11-29, in the `CefKit` package from 0.2.0 (on nuget.org, see
   State; the runtime packages do not change). 0.1.0 on nuget.org does not have it: an embedder on 0.1.0 watches its
   children through `/proc/<pid>/stat`.
   - Found by an embedder: after `cef_initialize` the .NET runtime no longer learns that a child process of the
     application has exited: `Process.WaitForExit` never returns, `HasExited` stays false and the exited child stays a
     zombie. Chromium's browser process installs its own empty SIGCHLD handler, without any condition
     (`ChromeBrowserMainPartsPosix::PreEarlyInitialization` in `chrome/browser/chrome_browser_main_posix.cc`), over
     the one of .NET; `CefSettings.DisableSignalHandlers` (true on Linux) does not prevent it.
   - Measured (CEF 156.0.15, native Ubuntu 26.04, `sigaction` of signals 1–64 before `cef_initialize` and after it,
     multi-threaded message loop, `DisableSignalHandlers` on): the dispositions of SIGHUP, SIGINT, SIGTERM and SIGCHLD
     change, nothing else. SIGSEGV and the other fault signals stay with .NET: a managed null dereference throws
     `NullReferenceException` with and without the fix.
   - The fix: `CefRuntime.Initialize` saves the dispositions of all signals before `cef_initialize` and puts back the
     ones that changed (`CefSettings.RestoreSignalHandlers`, true by default; `CefRuntime.RestoredSignals` names
     them; `Native/SignalDispositions.cs`), then raises SIGCHLD once, for a child that exited in between. So SIGHUP,
     SIGINT and SIGTERM are the application's again as well, not Chromium's shutdown signals.
   - The smoke check on Linux (`SignalCheck`): a child process started before the initialization and one started at
     the end of the run both exit and `Process` sees it; no child of the process is left a zombie, the crashed render
     process included (Chromium waits for its sub-processes itself: the crash is reported as before, 1.08 s on that
     machine, where apport holds a crashed process); the set of caught signals at the end is the one right after the
     initialization (Chromium takes no signal later in the run); a null dereference throws. With `--keep-cef-signals`
     (`RestoreSignalHandlers` off) the first three fail: neither exit is seen in 5 s, `sleep` and `true` stay zombies.
   - Checked without the NativeAOT tools, with the published runtime: `dotnet build samples/CefKit.Smoke.Packages
     -c Release -p:CefKitSource=true -p:RestoreSources=https://api.nuget.org/v3/index.json` (CefKit from the sources,
     the runtime from its package). Not run then: CI and Windows (the change is inside `OperatingSystem.IsLinux()`).
   - The 0.2.0 packages (2026-11-29): the unit tests and the smoke check from the packages pass on Windows; in WSL
     (Ubuntu 26.04, kernel 6.18) the smoke check passes, and there CEF also replaced SIGPIPE, which is put back with
     the four above. CI of the change: not checked.
8. **History of a browser**: done on 2026-12-13, in `CefKit` 0.4.0. `CefBrowser.GoBack`, `GoForward`, `CanGoBack`
   and `CanGoForward` over `go_back`, `go_forward`, `can_go_back` and `can_go_forward` of `cef_browser_t`. Asked for
   by an embedder on 2026-12-03 (its web pages: back and forward of an operator). Until 0.4.0 it steps through
   DevTools (`Page.getNavigationHistory`, then `Page.navigateToHistoryEntry` on the adjacent entry) and reads the
   history the same way after every address change; it can try the wrappers before the release with
   `-p:CefKitSource=true` (the sources of the clone against the published runtime). The same embedder may ask next
   for `OnBeforePopup` with all of its arguments and `OnBeforePopupAborted` (both in 0.4.0, item 9, "Popups"), and
   `GetAuthCredentials`.
   - Read verbatim on 2026-12-13 (CEF branch 8078: `libcef/browser/browser_host_base.cc` and
     `browser_contents_delegate.cc`; Chromium 156.0.8078.80:
     `content/browser/renderer_host/navigation_controller_impl.cc`):
     CEF's `GoBack()` posts itself to the UI thread, waits out a navigation lock, then calls `CanGoBack()` and
     `GoBack()` of Chromium's controller. Both take `GetIndexForGoBack`, which steps over entries marked
     `should_skip_on_back_forward_ui` (the history manipulation intervention); `GoForward` likewise. An entry is marked
     when a renderer-initiated navigation that does not replace it leaves its document without a user activation
     (`SetShouldSkipOnBackForwardUIIfNeeded`), together with the other entries of the same document. `history.back()`
     (`GoToOffsetFromRenderer`) and `GoToIndex` (what `Page.navigateToHistoryEntry` does) skip nothing: on a page that
     leads on by itself (a script sends `/` to `/login` on load) a DevTools step back lands on it, and it leads on
     again. CEF's `CanGoBack()` and `CanGoForward()` return the flags `LoadingStateChanged` caches from raw indices
     (`GetLastCommittedEntryIndex() > 0`, `< GetEntryCount() - 1`), the values `OnLoadingStateChange` reports.
     `OnAddressChange` comes after every navigation of the main frame committed without an error, same-document ones
     included, and `OnLoadStart` right before it only for a new document (`DidFinishNavigation`).
   - The smoke check (`HistoryRun`: two browsers of its own on data: pages, run after the input checks) passes on
     Windows and in WSL (Ubuntu 24.04), with the same results on both:
     - two documents back and forth: a load start, the address and the flags of each load as expected;
     - a `pushState` from a click in the page brings the address without a load start, and `OnLoadingStateChange`
       twice (loading, then stopped with the new flags: back true and forward false, where the last load left back
       false and forward true); a `GoBack` to the same document does the same. So the flags follow same-document
       navigations (the question left open on 2026-12-03);
     - a page that adds an entry by `pushState` during its load: `GoBack` lands on the entry before it, `GoForward`
       from there goes straight to the added entry (a new document, its load start already with the fragment);
     - a browser whose first page does that: `CanGoBack` is true and `GoBack` does nothing (nothing comes in 1 s).
   - The XML docs of the wrappers, of `OnLoadingStateChange` and of `OnAddressChange`, and the README ("History"), say
     this. Unit tests (`CefBrowserHistoryTests`): each call reaches its function of the struct, with the object.
9. **A JavaScript channel without DevTools**: a function for pages, process messages and script results, so that an
   embedder needs neither DevTools nor code of its own in the render process. Asked for by an embedder on 2026-12-12
   (its web pages check for hangs, wait for a paint, evaluate scripts and run a script before the page's own, all
   through DevTools now). Implemented on 2026-12-13 with the decided API, in `main` since commit d985de3 (see
   Implementation below), with the CEF log and popups since 2026-12-13 as well; released with items 8 and 10 in
   `CefKit` 0.4.0. The design below was checked on 2026-12-12 against the sources of CEF branch 8078, of CefSharp's
   master and of CEF's `CefMessageRouter`.
   - Why: DevTools is a debugger's protocol. With `Runtime.enable` a session keeps the arguments of every `console.*`
     call while the document lives (a page that logs for weeks grows without end; whether releasing the `console`
     object group bounds it is not checked), so a binding (`Runtime.addBinding`, which new documents get only while
     Runtime is enabled) can be on only for a while. DevTools messages wait until a navigation commits, so a hang
     check stays silent all through a slow navigation, while the old render process would answer a channel of its
     own. Cross-site iframes are DevTools targets of their own (`Target.setAutoAttach` and sessions, which
     `CefDevToolsClient` does not have); process messages reach any frame. Some of the methods are experimental.
   - Decided on 2026-12-12:
     - Frames: frame identifiers in the protocol and a frame in every call of the API from the start; the channel is
       in the main frame only, unless the embedder turns subframes on, with allowed origins (iframes often hold
       third-party content).
     - Documents without scripts: Chromium creates a V8 context lazily ("a script context may never be created for a
       frame that doesn't contain JS code", `CefFrameImpl::MaybeInitializeScriptContext`), so `OnContextCreated` may
       not come; the render process side forces the context after the commit (`GetV8Context()` in its
       `OnLoadStart`), so the embedder's document script runs in every document. In the prototype Chromium created
       the context of a `data:` page without scripts on its own as well: the forcing stays as the guarantee.
     - Logging: the render process side writes to the CEF log through `cef_log`. The helper is a windowed executable
       on Windows, and `Console.Error`, where `CefRuntime.ReportCallbackException` writes, reaches no one. libcef
       exports `cef_log`, but the interop does not have it: nothing the umbrella header of `eng/generate.ps1`
       includes reaches `include/internal/cef_logging_internal.h`. Add it there and regenerate: done, see "The CEF
       log" under Implementation.
     - The release: one version with items 8 and 10, with the runtime moved to CEF 156.0.30 at the same time
       (runtime 156.0.30.1, see item 5) and the interop regenerated from its headers: one upload of the runtime
       packages instead of two. Changed on 2026-12-13: CEF 158.0.7 instead (runtime 158.0.7.1, item 5).
   - Design, small on purpose (no binding of .NET objects into JavaScript and no JavaScript functions handed to .NET,
     as CefSharp has):
     - The render process side is in CefKit: `CefRuntime.ExecuteProcess` installs it in render processes, so
       `cefkit-helper`, `--self-subprocess` and an embedder's own sub-process executable all have it, and the helper
       stays generic. Its wrappers (V8, process messages, list and dictionary values) are internal; only the channel
       is public.
     - Settings in `extra_info` of `CreateBrowser`, which CefKit fills from `CefClient.ScriptChannel` (the wrapper
       passes no `extra_info` yet): the protocol version, the JavaScript layer of CefKit (sent from the browser side,
       so a fix of the layer is a CefKit version, not a runtime revision), the embedder's document script, a global
       name (none by default), allowed origins, subframes. No settings, no channel. CEF gives a popup an empty
       `extra_info`: `OnBeforePopup` copies the opener's (CefSharp's popups get its defaults instead, on for any
       origin). The render process side reads them in `OnBrowserCreated`, before any document; a browser with the
       same identifier can be created again before the old one is destroyed (a cross-origin navigation), so they are
       kept with a count per identifier.
     - `OnContextCreated` comes for every world: the layer goes into the main world only
       (`context.IsSame(frame.GetV8Context())`, as in CefSharp), with state per context, not per frame. It is in
       every document of the covered frames and serves the embedder's calls there; the page gets the channel only
       where its origin is allowed. One native function goes to the layer as an argument, not onto `window`; then
       the document script runs with the channel as its argument, before the page's scripts; `window[name]` only
       with a global name. The layer gives `post(value)`, `query(value)` returning a promise and `onmessage`. Values
       cross as JSON, from a `JSON.stringify` taken when the layer is installed: a cycle or a BigInt throws in the
       page (CefSharp posts a silent null for a cycle).
     - A script result: native `Eval` in the main world of the frame. CEF compiles it as an internal script, so the
       page's CSP does not apply, as it would to code compiled by the layer (`new Function`). The semantics of
       `Runtime.evaluate`: the completion value, no `return` needed (unlike an async function); a thenable result is
       awaited by the layer; `undefined` is an empty result; an exception comes back as its text.
     - A ping is answered natively, without V8: no answer means the render thread is busy.
     - The render process side reports every context it sets up, with the protocol version: the browser side knows
       which frames have the channel and fails fast with a runtime that has none.
     - Pending calls are kept per frame and failed by the browser side (`CefScriptChannelException`): on
       `OnFrameDetached` of their frame (a `cef_frame_handler_t` wrapper), `OnRenderProcessTerminated` and
       `OnBeforeClose` (`CefMessageRouter`, `include/wrapper/cef_message_router.h`, does it from `OnBeforeClose`,
       `OnRenderProcessTerminated` and `OnBeforeBrowse`). Not from `OnContextReleased`: script is forbidden there
       (`CefScriptForbiddenScope`), and a message from a frame host already detached is dropped. Timeouts stay with
       the embedder.
     - The main frame object changes with a cross-origin navigation and after a crash (`OnMainFrameChanged`), and the
       old and the new one live side by side for a while; answers carry the context, so the answer of an old document
       is not taken for one of a new document. In CefSharp the context notices of a new render process came before
       those of the old one (its issue 3021).
     - Before the first commit of a browser, and after a crash until the next commit, CEF queues the messages (a
       render frame connects to its host at the commit): a ping gets no answer while the first document loads. Say
       it in the XML docs.
     - Events on the CEF UI thread in the order of arrival (CefSharp raises them through `Task.Run`, which loses the
       order); calls from any thread.
     - Finalizers release nothing in sub-processes (`CefRuntime.IsInitialized` is false there): the render process
       side disposes every wrapper itself.
   - Prototype, done on 2026-12-13 (commit dfcd3bf): internal wrappers in `src/CefKit/Channel/` (V8
     context, value and handler, process message, list and dictionary values); `CefApp` gives CEF the render process
     side (`RenderProcessSide`), also from `ExecuteProcess` without an application object; `extra_info` through an
     internal `CreateBrowser`; the browser side as an internal `CefClient.ChannelMessage`. A browser whose
     `extra_info` asks for it gets `cefkitPost(text)` on `window` of its main frame before the page's scripts, and a
     ping answered without V8. The smoke check `--channel` (`ChannelRun`, through `InternalsVisibleTo`) passed on
     Windows and in WSL (Ubuntu 24.04), with the NativeAOT helper and with `--self-subprocess`: three calls while the
     page parses, one with `GC.Collect()` and `WaitForPendingFinalizers()` inside the V8 callback, and the value the
     first one returned; a ping in 0–24 ms; a document without scripts; a crashed render process, whose successor
     gets the `extra_info` again. The regular smoke check passes with the render process side installed, and the CEF
     log has nothing from it. The helper grew by 81 KB on Windows (1,010,176 bytes).
     - Every navigation between the `data:` pages gave a new main frame object in a new render process: a frame
       identifier of CEF is the id of the render process host and the frame token (`%X-%s`,
       `libcef/common/frame_util.cc`), and it went 5-…, 6-…, 7-…. Pending calls kept per frame identifier separated
       those documents by themselves.
   - Public API, decided on 2026-12-13 (a published version is final):
     - `CefClient.ScriptChannel`: a `CefScriptChannel`, subclassed by the embedder. Its settings are init-only
       properties, read when a browser is created with the client (so `CreateBrowser` keeps its signature) and
       copied into its popups: `DocumentScript` (the body of `function (channel) { ... }`), `GlobalName` (null: page
       scripts do not see the channel), `AllowedOrigins` (empty: any origin; an opaque origin matches no list) and
       `Subframes` (false: the main frame only). Settings and callbacks in one object: no browser with settings but
       without a handler, or the other way round.
     - Page to embedder, on the CEF UI thread in the order of arrival, browser and frame valid during the call:
       `OnChannelCreated(browser, frame)` (a new document has the channel, after the commit and before the page's
       scripts; also the sign that the runtime has the channel), `OnMessage(browser, frame, json)` and
       `OnQuery(browser, frame, json, callback)`, `callback.Failure("not handled")` by default. A
       `CefScriptQueryCallback` is answered with `Success(json = null)` or `Failure(message)` from any thread, later
       if need be; the first answer counts.
     - Embedder to page, from any thread: `EvaluateAsync(frame, script, cancellationToken)` returning a
       `JsonElement` (the completion value, a promise awaited, `undefined` as `default(JsonElement)`, as in
       `CefDevToolsClient`), `Post(frame, json)` (to `channel.onmessage`, dropped without one) and
       `PingAsync(frame, cancellationToken)`. `Post` and `Success` check the JSON (`ArgumentException`); a
       cancellation ends the wait, not the script.
     - Exceptions: `CefScriptException` (the script threw, or its promise was rejected) and
       `CefScriptChannelException` (no answer can come: the document or the frame went, the render process ended,
       the browser closed, the frame is not covered, or the runtime has no channel).
     - In the page: `channel.post(value)`, `channel.query(value)` returning a promise (rejected with
       `Error(message)` after `Failure`) and `channel.onmessage = value => ...`.
     - `AllowedOrigins` gates only what the page gets (the document script, `post`, `query`, `onmessage`, the global
       name): `EvaluateAsync` and `PingAsync` work in every document of the covered frames, as the embedder's calls
       through DevTools do now.
     - `CefFrame.Identifier` becomes public, to key state per document. Internal: the wrappers, the protocol and the
       layer; the prototype's `CefClient.ChannelMessage` and `InternalsVisibleTo` for the smoke check go. Frame
       lookup (`get_frame_by_identifier`, `get_frame_by_name`, `get_frame_names` of `cef_browser_t`) when an embedder
       needs it: the callbacks bring their frames.
   - Implementation, 2026-12-13: `CefScriptChannel` and `CefScriptQueryCallback` (`src/CefKit/CefScriptChannel.cs`),
     in `src/CefKit/Channel/` the render process side (`RenderProcessSide`), the protocol with the layer
     (`ChannelProtocol`), the calls that wait (`ChannelCalls`) and the wrappers; 26 unit tests
     (`CefScriptChannelTests`). The smoke check `--channel` (`ChannelRun`, four off-screen browsers: the document
     script, post, query and onmessage, evaluations and their errors, a ping, a navigation, a reload and a crash
     while a script runs, documents without scripts and under `script-src 'none'`, allowed origins, subframes,
     refused popups) passes on Windows and in WSL (Ubuntu 24.04), with the NativeAOT helper and with
     `--self-subprocess`; the regular smoke check passes too, and CI runs `--channel` on both systems.
     - Found: `OnBeforePopup` kept the reference to the client that CEF passes with it, in every CefKit version so
       far: a browser that refused popups never let its client go (five refused popups, six references). It releases
       those of the client and of `extra_info` now, as `libcef_dll/cpptoc/life_span_handler_cpptoc.cc` does; a unit
       test and the smoke check (the client of a closed browser is collected; without the fix it is not) cover it.
     - Found: CEF's V8 wrapper has no type for a BigInt or a Symbol (`CefV8ValueImpl::InitFromV8Value`), so such a
       completion value cannot reach the layer: `EvaluateAsync` throws `CefScriptException` for it, a Symbol
       included (undefined would be its JSON).
     - Seen: a crash and a navigation between `data:` pages detach the frame (`OnFrameDetached` fails its calls); a
       reload keeps the frame object and releases the context (the render process side answers what was pending).
       Under `script-src 'none'` the page's own `eval()` throws EvalError while the document script and the
       evaluations of the channel run. Exceptions of evaluated scripts do not show in the page's console.
     - Not as decided: a runtime without the channel (an older CefKit.Runtime) answers nothing, so its calls end only
       with their cancellation, and `OnChannelCreated` never comes; a render process of another protocol version
       is reported through `CefRuntime.CallbackException`, and its calls fail at once.
     - Popups, 2026-12-13: `OnBeforePopup` gave an allowed popup the opener's channel, but it could not be checked
       off-screen: CEF makes the popup of an off-screen browser a window, and CefKit's `OnBeforePopup` did not give
       the window info to the embedder. Decided on 2026-12-13: `OnBeforePopup` with all of its arguments now, in
       0.4.0, rather than a check in a window. A new overload `OnBeforePopup(browser, frame, CefPopupRequest)`, whose
       default calls the old one (an embedder that overrides only that one keeps working): the popup id, target URL
       and frame name, `CefWindowOpenDisposition`, the user gesture and `CefPopupFeatures` to read; `WindowInfo` (null
       keeps CEF's window), `Client` (null keeps the opener's; the popup gets its channel) and `Settings` (the values
       set replace the opener's) to set. `OnBeforePopupAborted(browser, popupId)` as well.
       - From the sources (CEF branch 8078, `libcef/browser/browser_info_manager.cc` and `browser_host_create.cc`):
         `CanCreateWindow` starts with `InitWindowInfo`, a top-level window (`SetAsPopup` on Windows, a plain window
         on Linux) with the opener's Alloy style and the bounds of the features; the popup is windowless only if
         `OnBeforePopup` sets `windowless_rendering_enabled` and its client has a render handler (`IsWindowless`).
         CEF's C++ wrapper (`life_span_handler_ctocpp`) takes the client and `extra_info` put in place of the given
         ones with their reference, and only when the pointer changed: CefKit writes back a client only when it is
         not the opener's, and builds `extra_info` before it changes any of CEF's values, so nothing throws after.
       - Not offered: `no_javascript_access`. Seen with an off-screen popup of `window.open`: with it set the popup is
         created (`OnAfterCreated`) but never navigates, no channel, no frames, and closing it does not finish while
         its opener lives. Chromium 156 (`RenderFrameHostImpl::CreateNewWindow`, `WebContentsImpl::CreateNewWindow`)
         puts such a window in a new browsing instance and tells the opener's renderer to ignore it, but shows and
         navigates it itself only when the opener is suppressed (noopener), when the flag changes nothing; Chromium
         158.0.8127.108 has the same code (read, not run). CefKit leaves CEF's value; a property can come later without
         breaking anyone. CEF's header says "set to false"
         where it means true.
       - Checks: unit tests (`CefPopupTests`, through the struct): what the request carries, an embedder of the old
         overload, what the handler sets reaching CEF's window info and settings (the size and the rest kept), the
         references of a new client and of the opener's, the opener's client given back changing nothing, a canceled
         popup changing nothing, the aborted popup. The smoke check `--channel` opens two popups of `window.open` from
         clicks and makes them off-screen: one keeps the opener's client (its handlers, its channel), one gets a
         client of its own with the same channel; in each the channel is created, the document script runs, an
         evaluation sees `about:blank` and the opener, a ping is answered, the window handle is 0; the second paints
         frames of its own page and its client is released after it closed. It passes on Windows (with the helper and
         with `--self-subprocess`) and in WSL (Ubuntu 24.04).
     - The CEF log, 2026-12-13: the umbrella header of `eng/generate.ps1` includes `cef_logging_internal.h`, and
       `Methods` got `cef_log`, `cef_get_min_log_level` and `cef_get_vlog_level`, nothing else changed (the common
       part needs the Windows headers only: `-Part common`). Internal `Native/CefLog.cs`; without subscribers
       `CefRuntime.ReportCallbackException` writes there as an error, and to standard error only where CEF does not
       take the message. `RenderProcessSide` logs a warning when the layer's dispatcher throws (the layer catches what
       the page's handlers throw, so it should not).
       - From the sources (CEF branch 8078, Chromium 156.0.8078.80): `cef_log` (`libcef/common/base_impl.cc`) builds a
         `logging::LogMessage` at once, so the minimum level is the caller's check (`LOG_IS_ON` of CEF's macros), and
         `LogSeverity` Disable is a minimum level of FATAL (`InitLogging` in `chrome_main_delegate_cef.cc`). The
         severity is Chromium's, -1 (verbose) to 2 (error); 3 (`LOG_FATAL`) would end the process, and `CefLog`
         refuses it. Before Chromium sets up its logging a message goes to its defaults, on Windows a debug.log next
         to the executable (`LOG_DEFAULT` in `base/logging.cc`). So `CefLog` writes only in the browser process
         between `Initialize` and `Shutdown`, and in a render process once CEF has asked for the render process
         handler, first at `OnWebKitInitialized` after the start-up (`libcef/renderer/render_manager.cc`). When Chromium
         logs to a file only, it copies errors to standard error itself (`ShouldLogToStderr`), so a report does not
         appear twice.
       - Seen: Chromium 156 writes `[process:thread:time:ERROR:CefKit:0]` before the message, and its own sources with
         their whole relative path (`third_party\blink\common\chrome_debug_urls.cc:167`), so the file is "CefKit" and
         the line 0: `[CallerFilePath]` would put the path of the build machine into the log and the assembly. The
         smoke check's console shows the copy on standard error.
       - Checks: the smoke check (`SmokeRun.CheckCallbackLogAsync`: without subscribers a task on the UI thread throws,
         and its line with the UTF-8 text is in the CEF log) passes on Windows and in WSL (Ubuntu 24.04). The render
         process side checked once on Windows with a temporary exception in `OnBrowserCreated`: with the NativeAOT
         helper and with `--self-subprocess`, each of the 10 render processes of a run wrote its line to the log file of
         the browser process, UTF-8 intact. Unit tests (`CefLogTests`): the severities refused, standard error without
         CEF.
   - Work, by an estimate on 2026-12-12 (the managed layer is about 4,400 lines, the helper 25):
     - a prototype first, half a day — done (above);
     - wrappers (the prototype has the process message, list and dictionary values, `extra_info` in `CreateBrowser`,
       the render process handler and part of the V8 surface, without XML docs and tests): a process message, list
       and dictionary values, `extra_info` in `CreateBrowser` and `OnBeforePopup`,
       `CefClient.OnProcessMessageReceived`, `CefFrame.SendProcessMessage` and `Identifier`, a frame handler, a render
       process handler (browser created, context created and released, process message, load start), the V8 surface
       (`Eval`, entering and leaving a context, `is_same`, `is_valid`, creating a function and a string, reading a
       string, calling a function, setting a value on the global object, the handler callback, the text of an
       exception), all in the generated interop but `cef_log` — 700–1,000 lines with XML docs, 1–1.5 days;
     - the channel: state per context on the render process side and per frame on the browser side, the JavaScript
       layer, the message format with its version, popups, logging — 500–800 lines, 1.5–2 days;
     - `cef_log` in the generator and the regeneration from the 156.0.30 headers — an hour or two; `cef_log` done
       (above), the regeneration goes with the move to 156.0.30;
     - checks: unit tests through fake CEF objects, the logic of the channel apart from CEF; the smoke check — a page
       calls the embedder and gets an answer, a script result with a promise, an exception as an error, a document
       without scripts, a cross-origin navigation and a crashed render process fail what is pending, a popup — on
       Windows and Linux in CI; 1–1.5 days;
     - the release: a CefKit version and the 158.0.7.1 runtime on both RIDs (156.0.30.1 in the estimate); a few hours,
       mostly waiting.

     About 4–5 days left after the prototype, then the embedder's side (1–1.5 days). Done on 2026-12-13: the
     wrappers, the channel, the checks, the CEF log and popups; released in `CefKit` 0.4.0.
   - Unknowns:
     - Answered by the prototype: callbacks out of V8 into managed code work in the NativeAOT helper and in a .NET
       executable, on Windows and Linux, as they do in CefSharp (Windows) and OutSystems CefGlue
       (`CefGlue.BrowserProcess`, also on Linux).
     - V8 values and contexts are valid on the render thread only and until `OnContextReleased`; a mistake there
       crashes the render process. Re-entrance: leaving a context runs microtasks, and `GetV8Context()` can create a
       context and call `OnContextCreated` from inside a handler.
     - Answered by the checks: `Eval` runs with a verbose `TryCatch`, yet the exceptions of evaluated scripts do not
       show in the page's console (`OnConsoleMessage` sees none).
     - The zygote (item 2): the render process side assumes sub-processes started without it, the default (CefGlue
       adds `--no-zygote` on Linux as well). A zygote forks render processes from a process where the .NET runtime
       already runs, and .NET does not support a fork without exec.
     - Answered: the PDF viewer gets no channel. CEF creates no browser in the render process for excluded content
       (Chrome UI, the PDF renderer and extension, print preview), so `OnContextCreated` does not come there.
   - The README, `src/CefKit/PACKAGE.md` and the comment in `src/CefKit.Helper/CefKit.Helper.csproj` describe the
     channel now (no longer "with no code in the render process").
10. **The helper in process lists**, in the release of item 9 (decided on 2026-12-12); the file keeps its name. Done
    on 2026-12-13, in `CefKit` 0.4.0 and the 158.0.7.1 runtime packages (see Implementation below). In the
    156.0.15.2 runtime the version resource of `cefkit-helper.exe` has `FileDescription` "cefkit-helper", by default
    from the assembly name, and that is what the Processes tab of the Windows Task Manager shows for every
    sub-process.
    - A description: `AssemblyTitle` "CefKit browser sub-process" in `src/CefKit.Helper/CefKit.Helper.csproj`.
      NativeAOT takes the version resource from the managed assembly (hence `OriginalFilename` and `InternalName`
      `cefkit-helper.dll`, which can stay).
    - A name of the embedder's own: `<CefKitHelperName>name</CefKitHelperName>` in its project. The runtime targets
      then copy the helper as `name` (`name.exe` on Windows) instead of `cefkit-helper`, make it executable on Linux
      and pass the file name on as a `RuntimeHostConfigurationOption` (`CefKit.HelperFileName`: in
      `runtimeconfig.json`, or built in by NativeAOT), which `CefRuntime.HelperFileName` and `HelperPath` read. The
      Details tab of the Task Manager and `ps` show that name; the Processes tab still shows the description, which
      the copy keeps. At most 15 characters, or Linux cuts the name of the process (`comm`). It needs the CefKit of
      the same release: an older one looks for `cefkit-helper`, finds nothing, and with an empty
      `BrowserSubprocessPath` CEF starts the application itself for every sub-process.
    - Not a new default name: "helper" is what CEF and Chromium call this file (`cefclient Helper` and Electron's
      Helper on macOS, JCEF's `jcef_helper`); an operator knows the application, not CefKit; the kind of a process is
      in its command line (`--type=renderer`, `--type=gpu-process`) whatever the file is called; and the name is a
      contract between the two packages, and with deployed firewall and antivirus rules: a CefKit and a runtime that
      disagree on it start the application itself for every sub-process.
    - Checks: the smoke check from the packages with `-p:CefKitHelperName=...` on Windows and Linux (the helper there
      under that name only, `CefRuntime.HelperPath` pointing to it, sub-processes of that name during the run) and
      the version resource of the published helper. Docs: the property next to `CefKitCopyRuntime` in the README,
      `src/CefKit.Runtime/PACKAGE.md` and CLAUDE.md. About half a day with the checks.
    - Implementation, 2026-12-13, as decided. The runtime targets leave the helper out of the wildcard of `runtime/`
      and copy it with a link of its own name (the default without the property), add the option only with the
      property, and refuse a name with a directory, and on Windows one ending in `.exe`, before `BeforeBuild`: hooked
      before `Build`, the check came after the copy, and a refused `dir/foo` had already copied `dir/foo.exe`. Linux
      warns above 15 characters. `CefRuntime.HelperFileName` takes the option when it is a non-empty string.
    - Checked: the published helper has `FileDescription` "CefKit browser sub-process" (`ProductName` CefKit,
      `FileVersion` 0.3.0.0, `OriginalFilename` `cefkit-helper.dll`). Packed locally (CefKit 0.3.0 and the 156.0.15.2
      runtimes, not for upload), the smoke check from the packages with `-p:CefKitHelperName=smoke-helper` on Windows
      and in WSL (Ubuntu 24.04): only `smoke-helper(.exe)` in the output (executable on Linux), `CefKit.HelperFileName`
      in `runtimeconfig.json`, the copy keeps the description, the check passes with that sub-process and 4 processes
      of that name; on Windows a RID-specific publish as well. Without the property nothing changed; `foo.exe`,
      `dir/foo` and `dir\foo` fail the build with nothing copied; a name of 23 characters warns on Linux. With
      NativeAOT only the mechanism was checked, in an application of its own: a `RuntimeHostConfigurationOption` item
      reaches `AppContext.GetData` compiled into the executable. The smoke check from the packages was not published
      with NativeAOT: it restores from `nupkgs/` only, and the ILCompiler packages come from nuget.org, where CefKit
      0.3.0 and the 156.0.15.2 runtime exist as well. Unit test: `CefRuntimeHelperTests`.

Out of scope: builds with proprietary codecs (H.264, AAC, HEVC). CefKit ships standard CEF builds only; a build with
codecs is a separate runtime package with the same layout, built and distributed by whoever licenses the codecs.

## Working on another machine

- Requirements: .NET 10 SDK or newer (`global.json` rolls forward to a newer major version), PowerShell 7, the
  NativeAOT tools (Visual Studio C++ tools on Windows; `clang` and `zlib1g-dev` on Linux). Linux run-time
  libraries and Xvfb: the `apt-get` line of `.github/workflows/ci.yml`.
- Without PowerShell and the NativeAOT tools: the smoke check from the published packages,
  `dotnet build samples/CefKit.Smoke.Packages -c Release -p:RestoreSources=https://api.nuget.org/v3/index.json`
  (the versions of `VersionPrefix` and `cef-version.json` must be on nuget.org), then
  `artifacts/bin/CefKit.Smoke.Packages/release/CefKit.Smoke`. With `-p:CefKitSource=true` CefKit itself is built
  from the sources and only the runtime comes from its package: a change in `src/CefKit` checked against a
  published runtime.
- First run: `pwsh eng/fetch-cef.ps1`, `pwsh eng/publish-helper.ps1`, `dotnet build CefKit.slnx`,
  `dotnet test tests/CefKit.Tests`, then the smoke check (`xvfb-run -a` without a display; `--keep-log` keeps the CEF
  log, whose path the check prints).
- Regenerating the interop needs both distributions: `fetch-cef.ps1 -Platform windows64` and `-Platform linux64`.
- CI job logs need a signed-in GitHub user. `eng/ci-smoke.sh` turns the smoke output, the helper output and, on
  failure, the CEF log into annotations, which the public API returns without signing in:
  `GET https://api.github.com/repos/Rukhlov/CefKit/check-runs/{job id}/annotations`.
- Linux problems are debugged on Linux: when a fix does not work after a couple of CI runs, reproduce it locally
  instead of iterating in CI.
