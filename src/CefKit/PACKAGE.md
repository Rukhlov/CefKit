# CefKit

A .NET 10 binding to the [Chromium Embedded Framework](https://github.com/chromiumembedded/cef) (CEF) C API for
Windows and Linux x64.

- **Generated interop.** `CefKit.Interop` is generated with ClangSharp from the CEF C API headers: every struct,
  enum and function, with function pointers instead of delegates. The CEF API version is pinned.
- **Thin managed layer.** Browsers in child windows or off-screen (CPU frames, D3D11 shared textures on Windows,
  dma-buf planes on Linux), mouse, keyboard and text input, the common handlers (popup widgets, cursors, context
  menus and file dialogs among them), request contexts, CEF threads, a JavaScript channel to the pages
  (`CefScriptChannel`: evaluation, messages and queries both ways, a ping; without DevTools and without code of the
  application in the render process), and the DevTools protocol.
- **Native sub-process.** CEF sub-processes run `cefkit-helper`, a NativeAOT executable: no .NET runtime start-up in
  every renderer, GPU and utility process. In render processes it runs CefKit's side of the JavaScript channel, so
  the channel needs the runtime package of the same release.
- **No C++/CLI, no wrapper DLL.** Plain P/Invoke into libcef; the library is AOT-compatible.

CEF itself comes with a runtime package for the target: `CefKit.Runtime.win-x64` or `CefKit.Runtime.linux-x64`.
It puts libcef, its resources and `cefkit-helper` next to the application. On Windows the application declares
Windows 10 compatibility and per-monitor (v2) DPI awareness in its manifest, as `cefkit-helper` does.

```csharp
using CefKit;

CefRuntime.Load();                       // libcef next to the application; checks the CEF API version
var settings = new CefSettings
{
    BrowserSubprocessPath = CefRuntime.HelperPath,
    WindowlessRenderingEnabled = true,
    RootCachePath = Path.Combine(Path.GetTempPath(), "my-app-cef"),
};
CefRuntime.Initialize(settings);

var client = new CefClient { RenderHandler = new MyRenderHandler(), LifeSpanHandler = new MyLifeSpanHandler() };
CefBrowserHost.CreateBrowser(CefWindowInfo.Offscreen(sharedTexture: true), client, "https://duckduckgo.com");

// close the browsers, dispose CefKit objects, then from the thread that called Initialize:
CefRuntime.Shutdown();
```

Status: early; the API grows on demand. Documentation, rules of the road and sources:
[github.com/Rukhlov/CefKit](https://github.com/Rukhlov/CefKit).
