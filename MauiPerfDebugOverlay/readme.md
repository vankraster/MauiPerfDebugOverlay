\## PerformanceDebugOverlay (v3.0.0)
---
  
A real-time performance overlay for .NET MAUI that tracks FPS, CPU, memory, GC, battery, and network usage, while providing a load-time component tree—all without major changes to your app code.



![Overlay Screenshot](https://raw.githubusercontent.com/vankraster/MauiPerfDebugOverlay/refs/heads/master/MauiPerfDebugOverlay.SampleApp/overlay/overlay-screenshot-203.png)


\## Features
---


FPS \& FrameTime – calculated using EMA (Exponential Moving Average)

CPU usage – per-process CPU utilization ( not available on iOS )

Memory usage – current memory and allocations/sec

GC activity – collections per generation

Battery consumption – approximate consumption in mW (Android only)

Network stats – total requests, bytes sent/received, average request time  + AI

Compact / Expanded view – show/hide individual metrics

Live drag \& reposition – move the overlay freely at runtime

Plug-and-play integration – works globally without modifying existing HTTP code

Tree View of Load-Time Components with Metrics + AI

Collapse/Expand tree view items  

Scrollable TreeView

AI assistance for performance improvement suggestions ( use your own Gemini API key )

\## Installation
---

Add the NuGet package to your project:



dotnet add package PerformanceDebugOverlay --version 3.0.0



---



\## Configuration 



in MauiProgram.cs



```bash



using MauiPerfDebugOverlay.Extensions;
using MauiPerfDebugOverlay.Models;

public static class MauiProgram
{

  public static MauiApp CreateMauiApp()
  {
     var builder = MauiApp.CreateBuilder();

     builder
         .UseMauiApp<App>()
         .UsePerformanceDebugOverlay(new PerformanceOverlayOptions

         {
             ShowBatteryUsage = true,
             ShowNetworkStats = true,
             ShowAlloc_GC = true,
             ShowCPU_Usage = true,  //NOT AVAILABLE ON iOS
             ShowFrame = true,
             ShowMemory = true,
             ShowLoadTime = true,
             LoadTimeWarning = 200,
             LoadTimeDanger = 450,
             GeminiAPIKey = "YOUR_API_KEY", // optional
             GeminiModel = "gemini-3.8-flash", // optional, default
             CheckForUpdates = true, // default; set false to skip the NuGet update check
             AttachToPage = page => page is not LoginPage // optional: choose which pages get the overlay
         });
     return builder.Build();
  }
}

```



Options are optional and can be enabled or disabled individually.

Activation in Your App

In App.xaml.cs:

```bash

public App()
{
 InitializeComponent();

 // Enable the PerformanceOverlay globally

 PerformanceOverlayManager.Instance.Enable();
 MainPage = new AppShell();
}

```

The overlay will appear automatically and is interactive.


\## Notes
---

Battery consumption metrics are only available on Android. Other platforms will display N/A.



Networking metrics automatically monitor all HttpClient and HttpWebRequest requests without modifying existing code.


Popup pages (e.g. CommunityToolkit.Maui popups) never get the overlay.


On startup the overlay checks NuGet once for a newer stable release on the same major line (3.x for .NET 10) and shows a notice at the top of the overlay if one exists. The check is skipped silently when offline; disable it with CheckForUpdates = false.


Overlay is fully configurable and extensible.


\## Simple API
---

```bash

PerformanceOverlayManager.Instance.Show() – show the overlay



PerformanceOverlayManager.Instance.Hide() – hide the overlay



PerformanceOverlayManager.Instance.Disable() – remove the overlay from all pages (Enable() turns it back on)

```


Configuration is done via PerformanceOverlayOptions to customize which metrics are displayed
