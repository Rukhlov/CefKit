# Roadmap

State on 2026-12-12 and the work that is left, written so that it can go on from another machine. Decisions and
findings that the code does not show are recorded here as well.

## State

- Generated interop for CEF 156.0.15 (CEF API version 15600), the managed layer, the NativeAOT `cefkit-helper`,
  537 unit tests on Linux.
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
     - A frame can arrive before the GPU has drawn it (chromiumembedded/cef#4313, closed on 2026-11-12 with CEF commit
       57389f0 "osr: linux: Send native-handle frames after GPU work completes" on master, milestone M158; not in
       156.0.15). Mesa puts an implicit fence on the dma-buf: under a heavy WebGL page the write was still pending in
       497 of 498 frames (`DMA_BUF_IOCTL_EXPORT_SYNC_FILE`, 9 ms on average), and a reader on the same GPU is ordered
       after it. The NVIDIA driver puts none (never pending), and a frame copied too early is black: 0 of about 738
       copies for pages drawn faster than the frame period, 3–6% when the GPU is overloaded (27 ms per frame), 2 of
       624 during 30 quick resizes; on Intel 0. Check again with a runtime that has the fix (item 5).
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
5. **CEF updates.** Patch releases of 156 need no regeneration (156.0.30 with Chromium 156.0.8078.96 is already on
   the CDN). For long support the next branch is the LTS 160 when it is out (an LTS lives about nine months; 150 is
   supported until April 2027): new `apiVersion`, regeneration, `runtimeRevision` back to 1. The mouse functions of
   the host are deprecated in CEF master: "Use SendMouseEvent with CefMouseInputEvent instead", `SendWheelEvent`
   with `CefWheelInputEvent` for the wheel, both `CEF_API_ADDED(15800)` (`include/cef_browser.h` of master, read on
   2026-12-02): `CefBrowserHost` moves to them with the new API version.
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
8. **History of a browser**: `CefBrowser.GoBack`, `GoForward`, `CanGoBack`, `CanGoForward` over `go_back`,
   `go_forward`, `can_go_back`, `can_go_forward` of `cef_browser_t`. Asked for by an embedder on 2026-12-03 (its
   web pages: back and forward of an operator). Not a version of its own (0.3.0 is on nuget.org): the wrappers go with
   the next version that is needed for something else; the same embedder may ask next for `OnBeforePopup` with all of
   its arguments, `OnBeforePopupAborted` and `GetAuthCredentials`. Until then it steps through DevTools
   (`Page.getNavigationHistory`, then `Page.navigateToHistoryEntry` on the adjacent entry) and reads the history the
   same way after every address change.
   - What the native step changes, by the CEF master sources (`libcef/browser/browser_host_base.cc` and
     `browser_contents_delegate.cc`, read on 2026-12-03): `GoBack()` checks `IsNavigationLocked` and calls
     `GetController().CanGoBack()`, then `GetController().GoBack()` of Chromium, which skips the entries a page added
     without a user gesture (`should_skip_on_back_forward_ui`, the history manipulation intervention), as Chrome's
     back button does — known from a summary of `navigation_controller_impl.cc`, not read verbatim. `GoToIndex` (what
     `Page.navigateToHistoryEntry` does) and `history.back()` do not skip: on a page that leads on by itself (a script
     sends `/` to `/login` on load) a DevTools step back lands on it, and it leads on again; `GoBack` steps over it.
   - The flags gain nothing: `CanGoBack()` and `CanGoForward()` return `can_go_back_` and `can_go_forward_`, cached by
     `CefBrowserContentsDelegate::LoadingStateChanged` from raw indices (`GetLastCommittedEntryIndex() > 0`,
     `< GetEntryCount() - 1`), the values `OnLoadingStateChange` reports. So they can disagree with `GoBack` (true while
     every earlier entry is skippable and `GoBack` goes nowhere), and nothing in `browser_contents_delegate.cc` updates
     them after a same-document navigation (`history.pushState`); whether Chromium calls `LoadingStateChanged` for one
     is not checked. Say both in the XML docs of the wrappers.
   - Seen in the same sources: `OnAddressChange` comes after every main-frame navigation without a net error, the
     same-document ones included, and `OnLoadStart` right before it only for a new document — an embedder tells the
     two apart that way. Worth a sentence in the docs of `CefDisplayHandler.OnAddressChange`.
   - Checks: unit tests through fake CEF objects (each call goes to its struct member); the smoke check on pages of its
     own — two documents and a `pushState`: back and forward, the flags after each load and after `pushState`, and a
     page that adds an entry by a script on load: does `GoBack` step over it, what do the flags say. An embedder can
     try the wrappers before the release with `-p:CefKitSource=true` (the sources of the clone against the published
     runtime).
9. **A JavaScript channel without DevTools**, in `cefkit-helper`: a function for pages, process messages and script
   results, so that an embedder needs neither DevTools nor code of its own in the render process. Asked for by an
   embedder on 2026-12-12 (its web pages check for hangs, wait for a frame, evaluate scripts and run a script before
   the page's own, all through DevTools now). Not started; item 8 can go in the same version.
   - Why: DevTools is a debugger's protocol. With `Runtime.enable` a session keeps the arguments of every `console.*`
     call while the document lives (a page that logs for weeks grows without end), so a binding (`Runtime.addBinding`,
     which new documents get only while Runtime is enabled) can be on only for a while. DevTools messages wait until a
     navigation commits, so a hang check stays silent all through a slow navigation (the old renderer would answer a
     channel of its own, as CefSharp's did). Some of the methods are experimental.
   - Design, small on purpose (no binding of .NET objects into JavaScript, as CefSharp has):
     - The embedder passes the settings of the channel in `extra_info` of `CreateBrowser` (the C API has it, the
       wrapper does not yet); the helper gets them in `OnBrowserCreated`, before any document.
     - `OnContextCreated`, before the page's scripts: one native function, page to embedder, then a small JavaScript
       layer of CefKit, then the embedder's script, if any. The layer gives the page `query(string)` returning a
       promise, `post(string)` and `onmessage`; ids, promises and JSON live in JavaScript.
     - Embedder to page: a process message, and in the helper `Eval` in the context of the frame.
     - A script result: the layer runs the code as an async function, awaits it and sends the JSON back through the
       same function, so results and promises need neither DevTools nor JSON in native code.
     - `OnContextReleased` rejects the pending queries of that document; timeouts stay with the embedder.
     - V8 surface: `Eval`, creating a function and a string, reading a string, setting a value on the global object,
       the handler callback, the text of an exception. The generated interop has all of it
       (`cef_render_process_handler_t`, `get_v8_context`, `eval`, `cef_v8_value_create_function`,
       `send_process_message`): only the managed layer is left to write.
   - Work, by an estimate on 2026-12-12 (the managed layer is about 4,400 lines, the helper 25):
     - wrappers: a process message and a list value, a dictionary value for `extra_info` and `CreateBrowser` with it,
       `CefClient.OnProcessMessageReceived`, `CefFrame.SendProcessMessage`, a render process handler (browser created,
       context created and released, process message), the V8 surface — 600–900 lines with XML docs, 1–1.5 days;
     - the channel: its helper side and embedder side, the JavaScript layer, the message format — 400–600 lines, about
       a day;
     - checks: unit tests through fake CEF objects, the logic of the channel apart from CEF; the smoke check — a page
       calls the embedder and gets an answer, a script result with a promise, an exception as an error, a navigation
       and a crashed renderer reject what is pending — on Windows and Linux in CI; about a day;
     - the release: a CefKit version and a new runtime revision on both RIDs (the helper changes); a few hours, mostly
       waiting.

     About a week with the embedder's side (1–1.5 days).
   - Unknowns: V8 values and contexts are valid on the render thread only and until `OnContextReleased`, and a mistake
     there crashes the renderer; new callbacks out of V8 in the NativeAOT helper; whether `OnContextCreated` comes for
     the frame of the PDF viewer (an extension frame) — if it does, the channel can drive the viewer as well.
   - The README's "with no code in the render process" changes; the helper stays generic, with no code of an
     application.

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
