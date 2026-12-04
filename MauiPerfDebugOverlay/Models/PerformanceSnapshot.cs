namespace MauiPerfDebugOverlay.Models
{
    /// <summary>
    /// One sample of every metric, taken once per second while an overlay is on screen.
    /// A value is null when its option is off or the platform does not provide it.
    /// Rates (per second) and the GC counts cover the interval since the previous sample.
    /// </summary>
    public sealed class PerformanceSnapshot
    {
        public DateTime Timestamp { get; internal set; }
        public string? PageName { get; internal set; }
        public double? OverallScore { get; internal set; }

        // Frame
        public double? Fps { get; internal set; }
        public double? FrameTimeMs { get; internal set; }
        public double? JankPercent { get; internal set; }
        public double? LowFps1Percent { get; internal set; }
        public double? LastHitchMs { get; internal set; }
        public double? LastHitchSecondsAgo { get; internal set; }
        public double? HighestHitchMs { get; internal set; }

        // CPU / threads
        public double? CpuPercent { get; internal set; }
        public int? Threads { get; internal set; }
        public int? ThreadPoolThreads { get; internal set; }
        public long? ThreadPoolQueue { get; internal set; }
        public double? ThreadPoolCompletedPerSec { get; internal set; }
        public double? LockContentionsPerSec { get; internal set; }

        // Memory / GC
        public double? MemoryMb { get; internal set; }
        public double? PeakMemoryMb { get; internal set; }
        public double? NativeHeapMb { get; internal set; }
        public int? Gen0Collections { get; internal set; }
        public int? Gen1Collections { get; internal set; }
        public int? Gen2Collections { get; internal set; }
        public double? GcPausePercent { get; internal set; }
        public double? ManagedHeapMb { get; internal set; }
        public double? FragmentationPercent { get; internal set; }
        public double? AllocMbPerSec { get; internal set; }

        // Exceptions / JIT
        public double? ExceptionsPerSec { get; internal set; }
        public long? ExceptionsTotal { get; internal set; }
        public string? LastExceptionType { get; internal set; }
        public long? JitMethods { get; internal set; }
        public double? JitMethodsPerSec { get; internal set; }
        public double? JitTimeMs { get; internal set; }

        // Battery (Android)
        public double? BatteryMilliW { get; internal set; }
        public int? BatteryLevelPercent { get; internal set; }
        public double? BatteryTemperatureC { get; internal set; }
        public bool? BatteryCharging { get; internal set; }

        // Network
        public long? NetworkRequests { get; internal set; }
        public long? NetworkErrors { get; internal set; }
        public double? NetworkAvgMs { get; internal set; }
        public long? NetworkActive { get; internal set; }

        // Page
        public TimeSpan? StartupTime { get; internal set; }
        public double? LastPageLoadMs { get; internal set; }
        public string? LastPageLoadName { get; internal set; }
        public int? ElementCount { get; internal set; }
        public int? TreeDepth { get; internal set; }
        public IReadOnlyList<string>? LeakedPages { get; internal set; }
    }

    /// <summary>
    /// One page appearance: a new page (with its load time) or a page shown again (e.g. after going back).
    /// </summary>
    public sealed class NavigationRecord
    {
        public DateTime Timestamp { get; init; }
        public string PageName { get; init; } = string.Empty;

        /// <summary>Load time of a new page; null when an existing page was shown again.</summary>
        public double? LoadMs { get; init; }

        public double MemoryBeforeMb { get; init; }
        public double MemoryAfterMb { get; init; }
        public int ElementCount { get; init; }
        public int TreeDepth { get; init; }
    }
}
