using MauiPerfDebugOverlay.Controls;
using MauiPerfDebugOverlay.Extensions;
using MauiPerfDebugOverlay.Interfaces;
using MauiPerfDebugOverlay.Models;
using MauiPerfDebugOverlay.Platforms;
using System.Diagnostics;

namespace MauiPerfDebugOverlay.Services
{
    internal enum MetricLevel
    {
        Neutral,
        Good,
        Warning,
        Danger
    }

    /// <summary>
    /// Measures every metric once per second and publishes a <see cref="PerformanceSnapshot"/>.
    /// One instance serves all overlays: it runs while at least one overlay is loaded, so pages kept in
    /// the navigation stack do not each run their own timer and frame callback.
    /// Everything here runs on the UI thread, except the reads of the history (locked).
    /// </summary>
    internal sealed class MetricsSampler
    {
        public static MetricsSampler Instance { get; } = new();

        /// <summary>Samples kept for the charts, the report and the AI analysis (2 minutes).</summary>
        public const int HistorySize = 120;

        private MetricsSampler() { }

        private readonly HashSet<PerformanceOverlayView> _overlays = new();
        private Page? _currentPage;
        private IDispatcherTimer? _timer;
        private IFpsService? _fpsService;
        private readonly Stopwatch _stopwatch = new();
        private readonly Process _process = Process.GetCurrentProcess();
        private readonly int _processorCount = Environment.ProcessorCount;

        private readonly Queue<PerformanceSnapshot> _history = new();
        private readonly Lock _historyLock = new();

        public PerformanceSnapshot? Last { get; private set; }

        /// <summary>Raised on the UI thread after each sample.</summary>
        public event Action<PerformanceSnapshot>? SnapshotUpdated;

        public IReadOnlyList<PerformanceSnapshot> GetHistory()
        {
            using (_historyLock.EnterScope())
                return _history.ToArray();
        }

        #region Overlays

        /// <summary>Called by an overlay on Loaded.</summary>
        public void Attach(PerformanceOverlayView overlay)
        {
            _overlays.Add(overlay);
            SetCurrentPage(FindPage(overlay));
            Start(overlay.Dispatcher);
        }

        /// <summary>Called by an overlay on Unloaded.</summary>
        public void Detach(PerformanceOverlayView overlay)
        {
            _overlays.Remove(overlay);

            if (_overlays.Count == 0)
            {
                Stop();
                _currentPage = null; // don't keep the last page alive
            }
            else if (FindPage(overlay) == _currentPage)
            {
                SetCurrentPage(FindPage(_overlays.Last()));
            }
        }

        private void SetCurrentPage(Page? page)
        {
            if (page == _currentPage)
                return;

            _currentPage = page;

            // Hitches and frame statistics describe the page on screen.
            _lastHitchMs = _highestHitchMs = 0;
            _frameWindow.Clear();
            _framesThisSecond = _droppedThisSecond = 0;
            _elementCount = _treeDepth = 0;
            _tickCount = 0;
        }

        private static Page? FindPage(Element? element)
        {
            for (var e = element; e != null; e = e.Parent)
                if (e is Page page)
                    return page;
            return null;
        }

        #endregion

        #region Start / Stop

        private void Start(IDispatcher dispatcher)
        {
            if (_timer != null)
                return;

            var options = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;

            if (options.ShowFrame)
            {
                if (_fpsService == null)
                {
                    _fpsService = new FpsService();
                    _fpsService.OnFrameTimeCalculated += OnFrame;
                }
                _fpsService.Start();
            }

            // The first sample shows only what happened after starting.
            _stopwatch.Restart();
            _prevCpuTime = SafeCpuTime();
            _lastAllocatedBytes = GC.GetTotalAllocatedBytes(false);
            _gc0Prev = GC.CollectionCount(0);
            _gc1Prev = GC.CollectionCount(1);
            _gc2Prev = GC.CollectionCount(2);
            _gcPausePrev = GC.GetTotalPauseDuration();
            _threadPoolCompletedPrev = ThreadPool.CompletedWorkItemCount;
            _lockContentionsPrev = Monitor.LockContentionCount;
            _exceptionsPrev = RuntimeCounters.ExceptionCount;
            _jitMethodsPrev = System.Runtime.JitInfo.GetCompiledMethodCount(false);
            _tickCount = 0;

            // IDispatcherTimer ticks on the UI thread and can be stopped immediately.
            _timer = dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += (_, _) => Sample();
            _timer.Start();
        }

        private void Stop()
        {
            _fpsService?.Stop();
            _timer?.Stop();
            _timer = null;
        }

        private TimeSpan SafeCpuTime()
        {
            try { return _process.TotalProcessorTime; }
            catch { return TimeSpan.Zero; } // not available on iOS
        }

        #endregion

        #region Frame

        // Frame callbacks arrive on the UI thread, like the timer.
        private const double HitchThresholdMs = 200;
        private const double EmaAlpha = 0.9;
        private const int FrameWindowSize = 600; // ~10 s at 60 Hz

        private double _emaFrameTime;
        private double _emaFps;
        private double _lastHitchMs;
        private long _lastHitchTimestamp;
        private double _highestHitchMs;
        private readonly Queue<double> _frameWindow = new();
        private double _vsyncMs = 1000.0 / 60; // estimated from the shortest frames
        private int _framesThisSecond;
        private int _droppedThisSecond;
        private double _jankPercent;
        private double _lowFps1Percent;

        private void OnFrame(double frameTimeMs)
        {
            frameTimeMs = Math.Max(frameTimeMs, 0.1); // avoid division by zero

            _emaFrameTime = _emaFrameTime == 0 ? frameTimeMs : EmaAlpha * _emaFrameTime + (1 - EmaAlpha) * frameTimeMs;

            double fps = 1000.0 / frameTimeMs;
            _emaFps = _emaFps == 0 ? fps : EmaAlpha * _emaFps + (1 - EmaAlpha) * fps;

            if (frameTimeMs >= HitchThresholdMs)
            {
                _lastHitchMs = frameTimeMs;
                _lastHitchTimestamp = Stopwatch.GetTimestamp();
                _highestHitchMs = Math.Max(_highestHitchMs, frameTimeMs);
            }

            // Jank: how many vsyncs this frame missed.
            _framesThisSecond++;
            _droppedThisSecond += Math.Max(0, (int)Math.Round(frameTimeMs / _vsyncMs) - 1);

            _frameWindow.Enqueue(frameTimeMs);
            if (_frameWindow.Count > FrameWindowSize)
                _frameWindow.Dequeue();
        }

        private void UpdateFrameStats()
        {
            int total = _framesThisSecond + _droppedThisSecond;
            _jankPercent = total > 0 ? _droppedThisSecond * 100.0 / total : 0;
            _framesThisSecond = _droppedThisSecond = 0;

            if (_frameWindow.Count < 10)
                return;

            var sorted = _frameWindow.ToArray();
            Array.Sort(sorted);

            // The shortest 10% of frames approximate the vsync interval (60 / 90 / 120 Hz).
            _vsyncMs = Math.Max(1, sorted[sorted.Length / 10]);

            // 1% low: the FPS of the slowest 1% of frames.
            double p99 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.99))];
            _lowFps1Percent = 1000.0 / Math.Max(p99, 0.1);
        }

        #endregion

        #region Sampling

        private TimeSpan _prevCpuTime;
        private long _lastAllocatedBytes;
        private int _gc0Prev, _gc1Prev, _gc2Prev;
        private TimeSpan _gcPausePrev;
        private long _threadPoolCompletedPrev;
        private long _lockContentionsPrev;
        private long _exceptionsPrev;
        private long _jitMethodsPrev;
        private double _peakMemoryMb;
        private double _emaScore;

        private const int VisualTreeSampleEveryTicks = 5;
        private int _tickCount;
        private int _elementCount;
        private int _treeDepth;

        private void Sample()
        {
            var options = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;

            double elapsedSec = _stopwatch.Elapsed.TotalSeconds;
            if (elapsedSec <= 0) elapsedSec = 1;
            _stopwatch.Restart();

            if (options.ShowCPU_Usage || options.ShowMemory)
                _process.Refresh(); // Process caches its values until refreshed.

            var s = new PerformanceSnapshot
            {
                Timestamp = DateTime.Now,
                PageName = _currentPage?.GetType().Name
            };

            if (options.ShowFrame)
            {
                UpdateFrameStats();
                s.Fps = _emaFps;
                s.FrameTimeMs = _emaFrameTime;
                s.JankPercent = _jankPercent;
                s.LowFps1Percent = _lowFps1Percent > 0 ? _lowFps1Percent : null;
                if (_lastHitchMs > 0)
                {
                    s.LastHitchMs = _lastHitchMs;
                    s.LastHitchSecondsAgo = Stopwatch.GetElapsedTime(_lastHitchTimestamp).TotalSeconds;
                    s.HighestHitchMs = _highestHitchMs;
                }
            }

            if (options.ShowCPU_Usage)
            {
                var cpuTime = SafeCpuTime();
                s.CpuPercent = (cpuTime - _prevCpuTime).TotalSeconds / elapsedSec * 100 / _processorCount;
                _prevCpuTime = cpuTime;
                s.Threads = _process.Threads.Count;
            }

            if (options.ShowThreading)
            {
                s.ThreadPoolThreads = ThreadPool.ThreadCount;
                s.ThreadPoolQueue = ThreadPool.PendingWorkItemCount;

                long completed = ThreadPool.CompletedWorkItemCount;
                s.ThreadPoolCompletedPerSec = (completed - _threadPoolCompletedPrev) / elapsedSec;
                _threadPoolCompletedPrev = completed;

                long contentions = Monitor.LockContentionCount;
                s.LockContentionsPerSec = (contentions - _lockContentionsPrev) / elapsedSec;
                _lockContentionsPrev = contentions;
            }

            if (options.ShowMemory)
            {
                double memory = _process.WorkingSet64 / (1024.0 * 1024.0);
                long peak = 0;
                try { peak = _process.PeakWorkingSet64; } catch { /* not supported everywhere */ }
                _peakMemoryMb = Math.Max(_peakMemoryMb, Math.Max(memory, peak / (1024.0 * 1024.0)));

                s.MemoryMb = memory;
                s.PeakMemoryMb = _peakMemoryMb;
#if ANDROID
                s.NativeHeapMb = Android.OS.Debug.NativeHeapAllocatedSize / (1024.0 * 1024.0);
#endif
            }

            if (options.ShowAlloc_GC)
                SampleGc(s, elapsedSec);

            if (options.ShowExceptions)
            {
                long count = RuntimeCounters.ExceptionCount;
                s.ExceptionsPerSec = (count - _exceptionsPrev) / elapsedSec;
                s.ExceptionsTotal = count;
                s.LastExceptionType = RuntimeCounters.LastExceptionType;
                _exceptionsPrev = count;
            }

            if (options.ShowJit)
            {
                long methods = System.Runtime.JitInfo.GetCompiledMethodCount(false);
                s.JitMethods = methods;
                s.JitMethodsPerSec = (methods - _jitMethodsPrev) / elapsedSec;
                s.JitTimeMs = System.Runtime.JitInfo.GetCompilationTime(false).TotalMilliseconds;
                _jitMethodsPrev = methods;
            }

            if (options.ShowBatteryUsage)
                SampleBattery(s);

            if (options.ShowNetworkStats)
            {
                var (requests, errors, avgMs, active) = DiagnosticsListener.Instance.GetNetworkSummary();
                s.NetworkRequests = requests;
                s.NetworkErrors = errors;
                s.NetworkAvgMs = avgMs;
                s.NetworkActive = active;
            }

            if (options.ShowPageInfo)
                SamplePage(s);

            if (options.ShowOverallScore)
            {
                double score = CalculateScore(s, options.Thresholds);
                _emaScore = _emaScore == 0 ? score : 0.6 * _emaScore + 0.4 * score;
                s.OverallScore = _emaScore;
            }

            Last = s;

            using (_historyLock.EnterScope())
            {
                _history.Enqueue(s);
                if (_history.Count > HistorySize)
                    _history.Dequeue();
            }

            SnapshotUpdated?.Invoke(s);
        }

        private void SampleGc(PerformanceSnapshot s, double elapsedSec)
        {
            long allocated = GC.GetTotalAllocatedBytes(false);
            s.AllocMbPerSec = (allocated - _lastAllocatedBytes) / (1024.0 * 1024.0) / elapsedSec;
            _lastAllocatedBytes = allocated;

            int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
            s.Gen0Collections = gen0 - _gc0Prev;
            s.Gen1Collections = gen1 - _gc1Prev;
            s.Gen2Collections = gen2 - _gc2Prev;
            _gc0Prev = gen0; _gc1Prev = gen1; _gc2Prev = gen2;

            // Share of the interval the app was paused by the GC.
            var pause = GC.GetTotalPauseDuration();
            s.GcPausePercent = (pause - _gcPausePrev).TotalSeconds / elapsedSec * 100;
            _gcPausePrev = pause;

            // Managed heap now, fragmentation as of the last GC.
            s.ManagedHeapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            var info = GC.GetGCMemoryInfo();
            s.FragmentationPercent = info.HeapSizeBytes > 0 ? info.FragmentedBytes * 100.0 / info.HeapSizeBytes : 0;
        }

        private static void SampleBattery(PerformanceSnapshot s)
        {
#if ANDROID
            try
            {
                var (milliW, level, temperature, charging) = BatteryService.GetBatteryInfo();
                s.BatteryMilliW = milliW;
                s.BatteryLevelPercent = level >= 0 ? level : null;
                s.BatteryTemperatureC = double.IsNaN(temperature) ? null : temperature;
                s.BatteryCharging = charging;
            }
            catch
            {
                // Leave the values null: shown as N/A.
            }
#endif
        }

        private void SamplePage(PerformanceSnapshot s)
        {
            // Walking the tree costs: do it every few seconds.
            if (_currentPage != null && _tickCount++ % VisualTreeSampleEveryTicks == 0)
                (_elementCount, _treeDepth) = PageTracker.MeasureVisualTree(_currentPage);

            s.StartupTime = PageTracker.StartupTime;
            s.LastPageLoadMs = PageTracker.LastPageLoadMs;
            s.LastPageLoadName = PageTracker.LastPageLoadName;
            s.ElementCount = _elementCount > 0 ? _elementCount : null;
            s.TreeDepth = _treeDepth > 0 ? _treeDepth : null;
            s.LeakedPages = PageTracker.GetLeakedPages();
        }

        #endregion

        #region Levels and score

        /// <summary>
        /// Rates a value against its limits. With <paramref name="higherIsBetter"/> (FPS), the value is bad when it drops.
        /// </summary>
        public static MetricLevel Rate(double value, double warning, double danger, bool higherIsBetter = false)
        {
            if (higherIsBetter)
                return value >= warning ? MetricLevel.Good : value >= danger ? MetricLevel.Warning : MetricLevel.Danger;

            return value < warning ? MetricLevel.Good : value < danger ? MetricLevel.Warning : MetricLevel.Danger;
        }

        /// <summary>
        /// Score 0–10 from the measured metrics only, so a disabled metric neither helps nor hurts.
        /// </summary>
        private static double CalculateScore(PerformanceSnapshot s, PerformanceThresholds t)
        {
            double score = 0, max = 0;

            void Add(double? value, double warning, double danger, double weight, bool higherIsBetter = false)
            {
                if (value is not double v)
                    return;

                max += weight;
                score += Rate(v, warning, danger, higherIsBetter) switch
                {
                    MetricLevel.Good => weight,
                    MetricLevel.Warning => weight / 2,
                    _ => 0
                };
            }

            Add(s.Fps, t.FpsWarning, t.FpsDanger, 3, higherIsBetter: true);
            Add(s.JankPercent, t.JankWarningPercent, t.JankDangerPercent, 2);
            Add(s.CpuPercent, t.CpuWarningPercent, t.CpuDangerPercent, 3);
            Add(s.Threads, t.ThreadsWarning, t.ThreadsDanger, 1);
            Add(s.ThreadPoolQueue, t.ThreadPoolQueueWarning, t.ThreadPoolQueueDanger, 1);
            Add(s.MemoryMb, t.MemoryWarningMb, t.MemoryDangerMb, 2);
            Add(s.GcPausePercent, t.GcPauseWarningPercent, t.GcPauseDangerPercent, 2);
            Add(s.ExceptionsPerSec, t.ExceptionsWarningPerSec, t.ExceptionsDangerPerSec, 1);

            return max > 0 ? score * 10 / max : 10;
        }

        #endregion
    }
}
