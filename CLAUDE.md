# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

`PerformanceDebugOverlay` (NuGet package) is a .NET MAUI class library that injects a draggable performance HUD into every page of a host app. It shows FPS, frame time and hitches, CPU and threads, memory, GC and allocation rate, battery (Android only), `System.Diagnostics.Metrics` instruments, HTTP traffic, a load-time tree of the current page's components, and optional Gemini AI analysis.

## Branches and versions

Each .NET version has its own long-lived branch. Each branch has its own package major version:

| Branch   | TFM    | Package version |
|----------|--------|-----------------|
| `master` | net8.0  | 1.x |
| `Net9`   | net9.0  | 2.x |
| `Net10`  | net10.0 | 3.x |

A fix usually has to be ported to the other branches. The version, release notes and description are in `MauiPerfDebugOverlay/MauiPerfDebugOverlay.csproj`. `PerformanceOverlayManager.Enable()` checks NuGet for a newer release with the same major version as the library's assembly version, so `<Version>` in the csproj must keep the branch's major.

## Build

There are no tests and no lint setup. `GeneratePackageOnBuild` is on, so building the library also produces the `.nupkg`.

```bash
# Library (+ nupkg)
dotnet build MauiPerfDebugOverlay/MauiPerfDebugOverlay.csproj -c Release

# Single target framework (faster)
dotnet build MauiPerfDebugOverlay/MauiPerfDebugOverlay.csproj -f net10.0-android
dotnet build MauiPerfDebugOverlay/MauiPerfDebugOverlay.csproj -f net10.0-windows10.0.19041.0

# Sample app (references the library by ProjectReference); solution lives inside the sample folder
dotnet build MauiPerfDebugOverlay.SampleApp/MauiPerfDebugOverlay.SampleApp.sln
dotnet build MauiPerfDebugOverlay.SampleApp/MauiPerfDebugOverlay.SampleApp.csproj -t:Run -f net10.0-android
```

The Windows target is only added when building on Windows. Tizen is commented out.

## Architecture

**Wiring (two steps in the host app):**
1. `builder.UsePerformanceDebugOverlay(options)` in `Extensions/PerformanceDebugOverlayExtensions.cs`:
   - Stores the options in the `internal static PerformanceDebugOverlayExtensions.PerformanceOverlayOptions`. Every other component reads that global.
   - Turns on the `System.Diagnostics.Metrics.Meter.IsSupported` switch.
   - Starts the `DiagnosticsListener` singleton.
   - If `ShowLoadTime` is set, appends a `ViewHandler.ViewMapper` mapping. The mapping times each `VisualElement` from mapping to `HandlerChanged` and stores the result in `LoadTimeMetricsStore`, a `ConditionalWeakTable` keyed by the element (entries go away with their elements).
   - On iOS, forces `ShowCPU_Usage = false`.
2. `PerformanceOverlayManager.Instance.Enable()` (usually in `App` constructor):
   - Subscribes to `Application.Current.PageAppearing`.
   - On each `ContentPage`, if `Content` is not already an `AbsoluteLayout`, wraps it in one. Then adds one `PerformanceOverlayView`. Pages whose type name contains "Popup", and pages rejected by `options.AttachToPage`, are skipped.
   - `Show()` and `Hide()` toggle the overlay through the static `VisibilityChanged` / `LastVisibilityState` pair. `Disable()` stops injection and raises the internal `Disabled` event, and each overlay removes itself from its page.

**Lifecycle rule:** the services are app-lifetime singletons, so overlays and tab views subscribe to their events only in `Loaded` and unsubscribe in `Unloaded`. Subscribing in a constructor keeps every page alive. Each overlay calls `MetricsSampler.Attach` on `Loaded` and `Detach` on `Unloaded`; the sampler runs its timer and `FpsService` only while at least one overlay is attached. Most singleton events fire on background threads, so handlers must `Dispatcher.Dispatch` before touching UI (`MetricsSampler.SnapshotUpdated` is the exception: it fires on the UI thread).

**Overlay UI (`Controls/PerformanceOverlayView.xaml[.cs]`):**
- Only displays: it renders each `PerformanceSnapshot` from `MetricsSampler`. The General tab's sections are built in code (`BuildSections`): each row is a function from snapshot to (text, `MetricLevel`), colored by `options.Thresholds`; a row returning null is hidden. Sections fold on a header tap (state shared by all overlays); `ShowCharts` adds `SparklineView`s fed by the sampler history.
- Header buttons: the tabs, 📋 (copy `PerformanceReport` to the clipboard) and ➖ (compact mode: score + one line). Dragging is a pan on the border.
- Tabs are switched by `Enums/TState`: General, Diagnostics, Network, Tree, History, AI. Without `GeminiAPIKey` (`ViewTabAI`) the AI tab only explains how to set the key.
- `HistoryView` (navigations, per-page summary, leaked pages) and `AIViewControl` (answer text + "Analyze current performance") are plain MAUI controls.
- The Diagnostics, Network and Tree tabs are `GraphicsView`s built from a View/Drawable pair in `InternalControls/` (`AIDrawable` is unused):
  - `TreeViewControl` + `TreeDrawable`
  - `DiagnosticsMetricsView` + `DiagnosticsMetricsDrawable`
  - `DiagnosticsNetworkView` + `DiagnosticsNetworkDrawable`

  These pairs draw custom canvas content and handle their own hit-testing for expand/collapse and "ask AI" taps. They are not built from MAUI controls.

**Services (mostly singletons via `Instance`):**
- `DiagnosticsListener`: a `MeterListener` that subscribes to every published instrument. It splits measurements into general metrics, exceptions and HTTP network metrics (`NetworkMetric`). Its own traffic is filtered out by `_ignoredHosts` (nuget.org, Gemini API).
- `MetricsSampler`: measures everything once per second on the UI thread (FPS/jank from `FpsService`, CPU, threads and thread pool, memory and GC, exceptions, JIT, battery, network summary, page info, overall score) into a `PerformanceSnapshot` (public model, `Models/`), keeps 2 minutes of history and raises `SnapshotUpdated`. Exposed publicly through `PerformanceOverlayManager` (`CurrentSnapshot`, `GetHistory()`, `GetNavigationHistory()`, `GetReport()`, `SnapshotUpdated`).
- `PerformanceReport` (static): the text report (device, current values, 2-minute min/avg/max, navigations) used by 📋, the AI analysis and `GetReport()`.
- `DumpCurrentPageService`: walks the current page's visual tree into `TreeNode`s and stores each element's load time (from `LoadTimeMetricsStore`) in `TreeNode.LoadTimeMs`.
- `GeminiService`: sends metrics, tree nodes, network data or the whole `PerformanceReport` as prompts to the Gemini REST API. It raises `ResponseChanged`, which the AI tab consumes.
- `VersionChecker`: the NuGet version check.
- `RuntimeCounters` (static): exception counter (`FirstChanceException`) and the startup reference time. Initialized from `UsePerformanceDebugOverlay`.
- `PageTracker` (static, UI thread only): startup time, page load time (from a `ViewMapper` entry that stamps each `ContentPage` when it gets its handler, to its first layout after `Loaded`), visual tree size, the navigation history (`NavigationRecord`, last 50), and leaked pages (still alive after a gen2 GC that ran after they left the window). Fed from `PerformanceOverlayManager.OnPageAppearing`.
- Excluded or unused:
  - `NetworkProfiler.cs` is removed from compilation in the csproj. Network stats now come from `DiagnosticsListener`.
  - `ScrollMetricsBuffer` is unused (its scroll-tracking code was removed from the extensions file).

**Platform code (`Platforms/<OS>/`):**
- Each platform implements `IFpsService` as `FpsService` in the shared `MauiPerfDebugOverlay.Platforms` namespace. The overlay does `new FpsService()` and multi-targeting picks the right one. Android uses `Choreographer`.
- A new platform-specific service follows the same pattern: same class name and namespace in each platform folder, or `#if ANDROID` guards as used for `BatteryService`.

## Conventions

- Many code comments are in Romanian.
- `MauiPerfDebugOverlay/readme.md` is the README packed into the NuGet package. The root `README.md` is the GitHub one: the same text plus NuGet badges and a .NET-to-package-version table. Update both when public options or features change.
