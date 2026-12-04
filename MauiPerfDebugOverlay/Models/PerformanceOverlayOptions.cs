namespace MauiPerfDebugOverlay.Models
{
    public class PerformanceOverlayOptions
    {
        /// <summary>
        /// Only in Android! show battery usage in mW, plus charge level and temperature.
        /// </summary>
        public bool ShowBatteryUsage { get; set; } = false;

        /// <summary>
        /// Monitoring Network stats (requests count, average duration, errors, active requests). only if httpclient not webrequest !
        /// </summary>
        public bool ShowNetworkStats { get; set; } = false;

        /// <summary>
        /// Show GC allocations (collections count, total memory)   And Allocation
        /// </summary>
        public bool ShowAlloc_GC { get; set; } = true;

        /// <summary>
        /// Show CPU Usage (total, app) && threads
        /// </summary>
        public bool ShowCPU_Usage { get; set; } = true;

        /// <summary>
        /// Show memory usage (total, app)
        /// </summary>
        public bool ShowMemory { get; set; } = false;

        /// <summary>
        /// Show Frames per second (FPS) and Frame time (ms)    
        /// </summary>
        public bool ShowFrame { get; set; } = true;

        /// <summary>
        /// Show an overall score (0–10) built from the enabled frame, CPU, memory and thread metrics.
        /// In compact mode only the score and FPS stay visible.
        /// </summary>
        public bool ShowOverallScore { get; set; } = true;

        /// <summary>
        /// Show thread pool usage (threads, queued work items, completed items/sec) and lock contentions/sec.
        /// Queued work items that keep growing usually mean thread pool starvation (e.g. .Result / .Wait() on async code).
        /// </summary>
        public bool ShowThreading { get; set; } = true;

        /// <summary>
        /// Show thrown exceptions per second and the type of the last one, including exceptions caught by try/catch.
        /// </summary>
        public bool ShowExceptions { get; set; } = true;

        /// <summary>
        /// Show JIT activity: compiled methods (total and per second) and total compilation time.
        /// </summary>
        public bool ShowJit { get; set; } = false;

        /// <summary>
        /// Show information about the current page: startup time, navigation time, visual element count and tree depth,
        /// and pages that stay in memory after they left the navigation stack (possible leaks).
        /// </summary>
        public bool ShowPageInfo { get; set; } = true;

        /// <summary>
        /// Show small charts of the last 2 minutes (FPS, memory, allocations) in the General tab.
        /// </summary>
        public bool ShowCharts { get; set; } = true;

        /// <summary>
        /// Limits for the green / yellow / red colors and the overall score. The defaults suit phones.
        /// </summary>
        public PerformanceThresholds Thresholds { get; set; } = new();

        /// <summary>
        /// Show init time per ms per component (VisualElement).
        /// Event that occurs from creation till HandlerChanged
        /// </summary>
        public bool ShowLoadTime { get; set; } = true;

        /// <summary>
        /// Threshold for warning load time in ms (default 200ms).
        /// </summary>
        public int LoadTimeWarning { get; set; } = 200;

        /// <summary>
        /// Threshold for danger load time in ms (default 450ms).
        /// </summary>
        public int LoadTimeDanger { get; set; } = 450;


        /// <summary>
        /// Needed if you want to integrate Gemini AI model for analyzing the performance data.
        /// </summary>
        public string GeminiAPIKey { get; set; } = "";

        /// <summary>
        /// Gemini model used for AI analysis (default "gemini-3.8-flash").
        /// </summary>
        public string GeminiModel { get; set; } = "gemini-3.8-flash";

        /// <summary>
        /// Optional filter deciding whether the overlay is injected into a page. Return false to skip it.
        /// Pages whose type name contains "Popup" (e.g. CommunityToolkit popups) are always skipped,
        /// because wrapping their content breaks their layout.
        /// </summary>
        public Func<Page, bool>? AttachToPage { get; set; }


        /// <summary>
        /// Check NuGet once at startup for a newer release on the same major line and show a notice in the overlay.
        /// Set to false to avoid the network call (e.g. offline or restricted environments).
        /// </summary>
        public bool CheckForUpdates { get; set; } = true;


        internal bool ViewTabAI => !string.IsNullOrWhiteSpace(GeminiAPIKey);
    }
}
