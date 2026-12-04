using MauiPerfDebugOverlay.Models;
using MauiPerfDebugOverlay.Services;
using Microsoft.Maui.Handlers;
using System.Diagnostics;

namespace MauiPerfDebugOverlay.Extensions
{
    public static class PerformanceDebugOverlayExtensions
    {
        /// <summary>
        /// Options in effect. Defaults are used if <see cref="UsePerformanceDebugOverlay"/> was never called,
        /// so the overlay never fails with a NullReferenceException.
        /// </summary>
        internal static PerformanceOverlayOptions PerformanceOverlayOptions { get; private set; } = new();

        private static bool _loadTimeMappingAdded;
        private static bool _pageMappingAdded;

        public static MauiAppBuilder UsePerformanceDebugOverlay(this MauiAppBuilder builder, PerformanceOverlayOptions? options = null)
        {
            options ??= new PerformanceOverlayOptions();

#if IOS
            // Process CPU time is not available on iOS.
            options.ShowCPU_Usage = false;
#endif

            AppContext.SetSwitch("System.Diagnostics.Metrics.Meter.IsSupported", true);

            PerformanceOverlayOptions = options;

            // Start listening to System.Diagnostics.Metrics as early as possible.
            _ = DiagnosticsListener.Instance;

            RuntimeCounters.Initialize(countExceptions: options.ShowExceptions);

            if (options.ShowPageInfo && !_pageMappingAdded)
            {
                _pageMappingAdded = true;

                // Page load time is measured from the moment the page gets its handler.
                ViewHandler.ViewMapper.AppendToMapping("MeasurePageLoad", (handler, view) =>
                {
                    if (view is ContentPage page)
                        PageTracker.OnPageHandlerCreated(page);
                });
            }

            if (options.ShowLoadTime && !_loadTimeMappingAdded)
            {
                _loadTimeMappingAdded = true;
                var loadTimeMetricsStore = LoadTimeMetricsStore.Instance;

                // Time each VisualElement from handler mapping until HandlerChanged.
                ViewHandler.ViewMapper.AppendToMapping("MeasureComponentLoad", (handler, view) =>
                {
                    if (view is not VisualElement ve)
                        return;

                    var stopwatch = Stopwatch.StartNew();

                    void OnHandlerChanged(object? sender, EventArgs e)
                    {
                        // One-shot: unsubscribe so re-mapping never stacks handlers or keeps the element alive.
                        ve.HandlerChanged -= OnHandlerChanged;
                        stopwatch.Stop();
                        loadTimeMetricsStore.Add(ve.Id, stopwatch.Elapsed.TotalMilliseconds);
                    }

                    ve.HandlerChanged += OnHandlerChanged;
                });
            }

            return builder;
        }
    }
}
