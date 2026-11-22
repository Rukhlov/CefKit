# Roadmap

State on 2026-11-21 and the work that is left, written so that it can go on from another machine. Decisions and
findings that the code does not show are recorded here as well.

## State

- Generated interop for CEF 156.0.15 (CEF API version 15600), the managed layer, the NativeAOT `cefkit-helper`,
  514 unit tests.
- The smoke check (`samples/CefKit.Smoke`), off-screen:
  - Windows (development machine and CI): 60 fps with CPU frames and with D3D11 shared textures, JavaScript through
    DevTools, a crashed renderer reported in 5–36 ms, reload in about 20 ms. With the .NET executable as the
    sub-process (`--self-subprocess`) the same crash was reported after 13.9 s, and five sub-processes took 193 MB
    of private memory against 175 MB with the helper. On 2026-11-21: 6–7 ms with the helper; 10.5–10.7 s with the
    .NET executable in two runs of three and 77 ms in the third (Windows Error Reporting holds the crashed process,
    not always).
  - Linux (CI only: Ubuntu 24.04, Xvfb, `--disable-gpu`): passes when CEF starts sub-processes without the zygote
    (`--no-zygote`, the default of `CefSettings.LinuxZygote`); a crashed renderer is reported in 350–375 ms.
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
    Chromium's, not the binding's: Polywall saw the same with CefSharp. The smoke check's test window hands the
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
3. **GPU frames on Linux.** `CefAcceleratedPaintInfo.Planes` and `Modifier` (dma-buf) exist, but no run had a GPU.
   Run the smoke check with `--shared-texture` and without `--disable-gpu` on a Linux machine with an Intel or AMD
   GPU; the GPU of WSL may not export dma-buf. CEF windows on Linux are X11 (XWayland under Wayland).
4. **Publishing to nuget.org.** The first versions went up by hand (see State). A published version is final: any
   change is a new version (`runtimeRevision` for the runtime). Left, if wanted: an API key as a repository secret and
   a workflow job on a version tag that takes the `packages-Windows` and `packages-Linux` artifacts and pushes them
   with `--skip-duplicate`; reserve the `CefKit` ID prefix. Public packages go to nuget.org: GitHub Packages needs a
   token even to read public NuGet packages.
5. **CEF updates.** Patch releases of 156 need no regeneration (156.0.30 with Chromium 156.0.8078.96 is already on
   the CDN). For long support the next branch is the LTS 160 when it is out (an LTS lives about nine months; 150 is
   supported until April 2027): new `apiVersion`, regeneration, `runtimeRevision` back to 1.
6. **Windowed browsers on Linux** (an X11 parent), if an embedder needs them: the windowed smoke check is Windows
   only. Windows: the windowed step of CI is new with the change that added it; see that its run passes (an
   interactive desktop is assumed; the pixel check reports itself skipped where the screen cannot be read).

Out of scope: builds with proprietary codecs (H.264, AAC, HEVC). CefKit ships standard CEF builds only; a build with
codecs is a separate runtime package with the same layout, built and distributed by whoever licenses the codecs.

## Working on another machine

- Requirements: .NET 10 SDK or newer (`global.json` rolls forward to a newer major version), PowerShell 7, the
  NativeAOT tools (Visual Studio C++ tools on Windows; `clang` and `zlib1g-dev` on Linux). Linux run-time
  libraries and Xvfb: the `apt-get` line of `.github/workflows/ci.yml`.
- First run: `pwsh eng/fetch-cef.ps1`, `pwsh eng/publish-helper.ps1`, `dotnet build CefKit.slnx`,
  `dotnet test tests/CefKit.Tests`, then the smoke check (`xvfb-run -a` without a display; `--keep-log` keeps the CEF
  log, whose path the check prints).
- Regenerating the interop needs both distributions: `fetch-cef.ps1 -Platform windows64` and `-Platform linux64`.
- CI job logs need a signed-in GitHub user. `eng/ci-smoke.sh` turns the smoke output, the helper output and, on
  failure, the CEF log into annotations, which the public API returns without signing in:
  `GET https://api.github.com/repos/Rukhlov/CefKit/check-runs/{job id}/annotations`.
- Linux problems are debugged on Linux: when a fix does not work after a couple of CI runs, reproduce it locally
  instead of iterating in CI.
