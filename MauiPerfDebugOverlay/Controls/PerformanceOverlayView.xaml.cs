
using MauiPerfDebugOverlay.Enums;
using MauiPerfDebugOverlay.Extensions;
using MauiPerfDebugOverlay.Interfaces;
using MauiPerfDebugOverlay.Models.Internal;
using MauiPerfDebugOverlay.Platforms;
using MauiPerfDebugOverlay.Services;
using System.Diagnostics;
namespace MauiPerfDebugOverlay.Controls
{
    public partial class PerformanceOverlayView : ContentView
    {
        private readonly IFpsService? _fpsService;

        private static readonly Color GoodColor = Color.FromArgb("#7CBF8E");
        private static readonly Color WarnColor = Color.FromArgb("#FFECB3");
        private static readonly Color BadColor = Color.FromArgb("#D98880");
        private TState CurrentState = TState.TabGeneral;

        private double _cpuUsage;
        private TimeSpan _prevCpuTime;
        private double _memoryUsage;
        private int _threadCount;
        private int _processorCount = Environment.ProcessorCount;


        private IDispatcherTimer? _metricsTimer;
        private readonly Stopwatch _stopwatch = new();


        //variabile cara calculeaza fps cu EMA (Exponential Moving Average)
        private double _emaFrameTime = 0;
        private double _emaFps = 0;
        private const double _emaAlpha = 0.9;


        //hitch: valorile brute, nu EMA (un singur frame lung trebuie să fie vizibil)
        private const double HitchThresholdMs = 200;
        private double _lastHitchMs = 0;
        private long _lastHitchTimestamp = 0;
        private double _highestHitchMs = 0;

        //jank / 1% low. Frame callback-urile și timer-ul rulează amândouă pe UI thread.
        private const int FrameWindowSize = 600; // ~10 s la 60 Hz
        private readonly Queue<double> _frameWindow = new();
        private double _vsyncMs = 1000.0 / 60; // estimat din frame-urile cele mai scurte
        private int _framesThisSecond = 0;
        private int _droppedThisSecond = 0;
        private double _jankPercent = 0;
        private double _lowFps1Percent = 0;

        //GC pause / heap
        private TimeSpan _gcPausePrev;
        private double _gcPausePercent = 0;
        private double _managedHeapMb = 0;
        private double _fragmentationPercent = 0;

        //memory
        private double _peakMemory = 0;
        private double _nativeHeapMb = 0;

        //threading
        private int _threadPoolThreads = 0;
        private long _threadPoolPending = 0;
        private double _threadPoolCompletedPerSec = 0;
        private long _threadPoolCompletedPrev = 0;
        private double _lockContentionsPerSec = 0;
        private long _lockContentionsPrev = 0;

        //exceptions
        private long _exceptionsPrev = 0;
        private double _exceptionsPerSec = 0;

        //JIT
        private long _jitMethodsPrev = 0;
        private long _jitMethods = 0;
        private double _jitMethodsPerSec = 0;
        private double _jitTimeMs = 0;

        //battery (Android)
        private int _batteryLevel = -1;
        private double _batteryTemperature = double.NaN;
        private bool _batteryCharging = false;

        //page
        private const int VisualTreeSampleEveryTicks = 5;
        private int _tickCount = 0;
        private int _elementCount = 0;
        private int _treeDepth = 0;


        //GC
        private int _gc0Prev = 0;
        private int _gc1Prev = 0;
        private int _gc2Prev = 0;

        private int _gc0Delta = 0;
        private int _gc1Delta = 0;
        private int _gc2Delta = 0;


        //Alloc/sec
        private double _allocPerSec = 0;

        private readonly Process _currentProcess = Process.GetCurrentProcess();
        private long _lastAllocatedBytes = GC.GetTotalAllocatedBytes(false);

        //overall score
        private double _emaOverallScore = 0;
        private const double _emaOverallAlpha = 0.6; // 0–1, mai mare = mai reactiv

        private double _batteryMilliW = 0;
        private bool _batteryMilliWAvailable = true;


        private DumpCurrentPageService _dumpService = new DumpCurrentPageService();

        public PerformanceOverlayView()
        {
            InitializeComponent();

            showUiItems();

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowFrame)
            {
                _fpsService = new FpsService();
                _fpsService.OnFrameTimeCalculated += frameTimeMs =>
                {
                    const double MinFrameTime = 0.1; // ms, pentru a evita diviziunea la zero
                    frameTimeMs = Math.Max(frameTimeMs, MinFrameTime);

                    // EMA FrameTime
                    if (_emaFrameTime == 0)
                        _emaFrameTime = frameTimeMs;
                    else
                        _emaFrameTime = (_emaAlpha * _emaFrameTime) + ((1 - _emaAlpha) * frameTimeMs);

                    // EMA FPS
                    double fps = 1000.0 / frameTimeMs;
                    if (_emaFps == 0)
                        _emaFps = fps;
                    else
                        _emaFps = (_emaAlpha * _emaFps) + ((1 - _emaAlpha) * fps);

                    // Hitch
                    if (frameTimeMs >= HitchThresholdMs)
                    {
                        _lastHitchMs = frameTimeMs;
                        _lastHitchTimestamp = Stopwatch.GetTimestamp();
                        _highestHitchMs = Math.Max(_highestHitchMs, frameTimeMs);
                    }

                    // Jank: câte vsync-uri au fost ratate de acest frame
                    _framesThisSecond++;
                    _droppedThisSecond += Math.Max(0, (int)Math.Round(frameTimeMs / _vsyncMs) - 1);

                    _frameWindow.Enqueue(frameTimeMs);
                    if (_frameWindow.Count > FrameWindowSize)
                        _frameWindow.Dequeue();

                };
            }

            this.IsVisible = PerformanceOverlayManager.LastVisibilityState;

            Loaded += OnOverlayLoaded;
            Unloaded += OnOverlayUnloaded;
        }

        #region Lifecycle

        // The overlay samples only while its page is on screen, and subscribes to the app-lifetime
        // singletons only while loaded, so pages left in the navigation stack or popped are not
        // kept alive and do not keep timers / frame callbacks running.
        private void OnOverlayLoaded(object? sender, EventArgs e)
        {
            if (!PerformanceOverlayManager.Instance.IsEnabled)
            {
                // Disabled while this page was off screen; don't mutate the layout inside its own Loaded event.
                Dispatcher.Dispatch(RemoveFromParent);
                return;
            }

            var manager = PerformanceOverlayManager.Instance;
            manager.VisibilityChanged -= Instance_VisibilityChanged;
            manager.VisibilityChanged += Instance_VisibilityChanged;
            manager.Disabled -= Instance_Disabled;
            manager.Disabled += Instance_Disabled;
            VersionChecker.NewVersionAvailable -= OnNewVersionAvailable;
            VersionChecker.NewVersionAvailable += OnNewVersionAvailable;

            IsVisible = PerformanceOverlayManager.LastVisibilityState;
            ShowNewVersionNotice(VersionChecker.NewVersionLabelText);
            Start();
        }

        private void OnOverlayUnloaded(object? sender, EventArgs e)
        {
            PerformanceOverlayManager.Instance.VisibilityChanged -= Instance_VisibilityChanged;
            PerformanceOverlayManager.Instance.Disabled -= Instance_Disabled;
            VersionChecker.NewVersionAvailable -= OnNewVersionAvailable;
            Stop();
        }

        private void Instance_VisibilityChanged(bool visible) =>
            Dispatcher.Dispatch(() => IsVisible = visible);

        private void Instance_Disabled() =>
            Dispatcher.Dispatch(RemoveFromParent);

        private void RemoveFromParent()
        {
            Stop();
            if (Parent is Layout layout)
                layout.Children.Remove(this);
        }

        #endregion

        private void showUiItems()
        {
            BoxViewBattery.IsVisible = BatteryLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowBatteryUsage;
            FpsLabel.IsVisible = FrameTimeLabel.IsVisible = HitchLabel.IsVisible = HighestHitchLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowFrame;
            BoxViewCpu.IsVisible = CpuLabel.IsVisible = ThreadsLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowCPU_Usage;

            BoxViewMemory_GC.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowAlloc_GC || PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowMemory;
            GcLabel.IsVisible = AllocLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowAlloc_GC;
            MemoryLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowMemory;

            var options = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;

            ScoreLabel.IsVisible = options.ShowOverallScore;
            JankLabel.IsVisible = LowFpsLabel.IsVisible = options.ShowFrame;
            GcPauseLabel.IsVisible = HeapLabel.IsVisible = options.ShowAlloc_GC;
#if ANDROID
            NativeMemoryLabel.IsVisible = options.ShowMemory;
#else
            NativeMemoryLabel.IsVisible = false;
#endif
            BoxViewThreading.IsVisible = ThreadPoolLabel.IsVisible = LockLabel.IsVisible = options.ShowThreading;
            BoxViewExceptions.IsVisible = ExceptionsLabel.IsVisible = options.ShowExceptions;
            BoxViewJit.IsVisible = JitLabel.IsVisible = options.ShowJit;
            BatteryLevelLabel.IsVisible = options.ShowBatteryUsage;
            BoxViewNetwork.IsVisible = NetworkLabel.IsVisible = options.ShowNetworkStats;
            BoxViewPage.IsVisible = StartupLabel.IsVisible = PageLoadLabel.IsVisible =
                ElementsLabel.IsVisible = LeakLabel.IsVisible = options.ShowPageInfo;
        }





        /// <summary>
        /// Starts sampling. Called automatically when the overlay is loaded; repeated calls are ignored.
        /// </summary>
        public void Start()
        {
            if (_metricsTimer != null)
                return;

            // Hitch-urile și ferestrele de frame-uri se referă doar la perioada în care pagina e pe ecran.
            _lastHitchMs = _highestHitchMs = 0;
            _frameWindow.Clear();
            _framesThisSecond = _droppedThisSecond = 0;

            _fpsService?.Start();
            StartMetrics();
        }

        /// <summary>
        /// Stops sampling. Called automatically when the overlay is unloaded.
        /// </summary>
        public void Stop()
        {
            _fpsService?.Stop();
            _metricsTimer?.Stop();
            _metricsTimer = null;
        }

        private void UpdateExtraMetrics()
        {
            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowBatteryUsage)
                UpdateBatteryUsage();

        }



        private void UpdateBatteryUsage()
        {
#if ANDROID
            try
            {
                (_batteryMilliW, _batteryLevel, _batteryTemperature, _batteryCharging) = BatteryService.GetBatteryInfo();
                _batteryMilliWAvailable = true;
            }
            catch
            {
                _batteryMilliW = 0;
                _batteryMilliWAvailable = false;
                _batteryLevel = -1;
                _batteryTemperature = double.NaN;
            }
#else
            _batteryMilliW = 0;
            _batteryMilliWAvailable = false;
#endif
        }



        private void UpdateGcAndAllocMetrics()
        {
            double elapsedSec = _stopwatch.Elapsed.TotalSeconds;
            if (elapsedSec <= 0) elapsedSec = 1; // fallback

            // Alloc/sec
            long currentAllocated = GC.GetTotalAllocatedBytes(false);
            long deltaAllocated = currentAllocated - _lastAllocatedBytes;
            _allocPerSec = (deltaAllocated / (1024.0 * 1024.0)) / elapsedSec; // MB/sec
            _lastAllocatedBytes = currentAllocated;

            // GC counts
            int gen0 = GC.CollectionCount(0);
            int gen1 = GC.CollectionCount(1);
            int gen2 = GC.CollectionCount(2);

            _gc0Delta = gen0 - _gc0Prev;
            _gc1Delta = gen1 - _gc1Prev;
            _gc2Delta = gen2 - _gc2Prev;

            _gc0Prev = gen0;
            _gc1Prev = gen1;
            _gc2Prev = gen2;

            // GC pause: cât din ultimul interval a stat aplicația oprită de GC
            var pause = GC.GetTotalPauseDuration();
            _gcPausePercent = (pause - _gcPausePrev).TotalSeconds / elapsedSec * 100;
            _gcPausePrev = pause;

            // Managed heap (acum) și fragmentarea (la ultimul GC)
            _managedHeapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            var gcInfo = GC.GetGCMemoryInfo();
            _fragmentationPercent = gcInfo.HeapSizeBytes > 0
                ? gcInfo.FragmentedBytes * 100.0 / gcInfo.HeapSizeBytes
                : 0;
        }

        private void UpdateFrameStats(double elapsedSec)
        {
            int total = _framesThisSecond + _droppedThisSecond;
            _jankPercent = total > 0 ? _droppedThisSecond * 100.0 / total : 0;
            _framesThisSecond = _droppedThisSecond = 0;

            if (_frameWindow.Count < 10)
                return;

            var sorted = _frameWindow.ToArray();
            Array.Sort(sorted);

            // Cel mai scurt 10% din frame-uri aproximează intervalul de vsync (60 / 90 / 120 Hz).
            _vsyncMs = Math.Max(1, sorted[sorted.Length / 10]);

            // 1% low: FPS-ul celui mai lent 1% din frame-uri.
            double p99 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.99))];
            _lowFps1Percent = 1000.0 / Math.Max(p99, 0.1);
        }

        private void UpdateThreadingMetrics(double elapsedSec)
        {
            _threadPoolThreads = ThreadPool.ThreadCount;
            _threadPoolPending = ThreadPool.PendingWorkItemCount;

            long completed = ThreadPool.CompletedWorkItemCount;
            _threadPoolCompletedPerSec = (completed - _threadPoolCompletedPrev) / elapsedSec;
            _threadPoolCompletedPrev = completed;

            long contentions = Monitor.LockContentionCount;
            _lockContentionsPerSec = (contentions - _lockContentionsPrev) / elapsedSec;
            _lockContentionsPrev = contentions;
        }

        private void UpdateExceptionMetrics(double elapsedSec)
        {
            long count = RuntimeCounters.ExceptionCount;
            _exceptionsPerSec = (count - _exceptionsPrev) / elapsedSec;
            _exceptionsPrev = count;
        }

        private void UpdateJitMetrics(double elapsedSec)
        {
            _jitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(false);
            _jitMethodsPerSec = (_jitMethods - _jitMethodsPrev) / elapsedSec;
            _jitMethodsPrev = _jitMethods;
            _jitTimeMs = System.Runtime.JitInfo.GetCompilationTime(false).TotalMilliseconds;
        }

        private void UpdateVisualTreeMetrics()
        {
            // Parcurgerea arborelui costă: o facem doar la câteva secunde.
            if (_tickCount++ % VisualTreeSampleEveryTicks != 0)
                return;

            for (Element? e = this; e != null; e = e.Parent)
            {
                if (e is Page page)
                {
                    (_elementCount, _treeDepth) = PageTracker.MeasureVisualTree(page, this);
                    return;
                }
            }
        }
        private void UpdateUi()
        {
            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowFrame)
            {
                FrameTimeLabel.Text = $"FrameTime: {_emaFrameTime:F1} ms";
                FrameTimeLabel.TextColor = _emaFrameTime <= 17 ? GoodColor :
                                           _emaFrameTime <= 33 ? WarnColor : BadColor;

                FpsLabel.Text = $"FPS: {_emaFps:F1}";
                FpsLabel.TextColor = _emaFps >= 50 ? GoodColor :
                                     _emaFps >= 30 ? WarnColor : BadColor;

                if (_lastHitchMs > 0)
                {
                    double ago = Stopwatch.GetElapsedTime(_lastHitchTimestamp).TotalSeconds;
                    HitchLabel.Text = $"Last Hitch: {_lastHitchMs:F0} ms ({ago:F0}s ago)";
                    HitchLabel.TextColor = ago < 5 ? BadColor : WarnColor;

                    HighestHitchLabel.Text = $"Highest Hitch: {_highestHitchMs:F0} ms";
                    HighestHitchLabel.TextColor = BadColor;
                }
                else
                {
                    HitchLabel.Text = "Last Hitch: none";
                    HighestHitchLabel.Text = "Highest Hitch: none";
                    HitchLabel.TextColor = HighestHitchLabel.TextColor = GoodColor;
                }

                JankLabel.Text = $"Jank: {_jankPercent:F1}% frames dropped";
                JankLabel.TextColor = _jankPercent < 5 ? GoodColor :
                                      _jankPercent < 15 ? WarnColor : BadColor;

                if (_lowFps1Percent > 0)
                {
                    LowFpsLabel.Text = $"1% Low FPS: {_lowFps1Percent:F1}";
                    LowFpsLabel.TextColor = _lowFps1Percent >= 40 ? GoodColor :
                                            _lowFps1Percent >= 20 ? WarnColor : BadColor;
                }
            }

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowAlloc_GC)
            {
                AllocLabel.Text = $"Alloc/sec: {_allocPerSec:F2} MB";
                AllocLabel.TextColor = _allocPerSec < 5 ? GoodColor :
                                       _allocPerSec < 10 ? WarnColor : BadColor;

                GcLabel.Text = $"GC: Gen0 {_gc0Delta}, Gen1 {_gc1Delta}, Gen2 {_gc2Delta}";
                GcLabel.TextColor = (_gc0Delta + _gc1Delta + _gc2Delta) == 0
                    ? GoodColor : WarnColor;

                GcPauseLabel.Text = $"GC pause: {_gcPausePercent:F1}% of time";
                GcPauseLabel.TextColor = _gcPausePercent < 1 ? GoodColor :
                                         _gcPausePercent < 5 ? WarnColor : BadColor;

                HeapLabel.Text = $"Managed heap: {_managedHeapMb:F1} MB, frag {_fragmentationPercent:F0}%";
                HeapLabel.TextColor = _fragmentationPercent < 20 ? GoodColor :
                                      _fragmentationPercent < 40 ? WarnColor : BadColor;
            }

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowMemory)
            {
                MemoryLabel.Text = $"Memory: {_memoryUsage:F0} MB (peak {_peakMemory:F0})";
                MemoryLabel.TextColor = _memoryUsage < 260 ? GoodColor :
                                        _memoryUsage < 400 ? WarnColor : BadColor;
#if ANDROID
                NativeMemoryLabel.Text = $"Native heap: {_nativeHeapMb:F1} MB";
                NativeMemoryLabel.TextColor = _nativeHeapMb < 100 ? GoodColor :
                                              _nativeHeapMb < 200 ? WarnColor : BadColor;
#endif
            }

            var options = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;

            if (options.ShowThreading)
            {
                ThreadPoolLabel.Text = $"ThreadPool: {_threadPoolThreads} thr, queue {_threadPoolPending}, {_threadPoolCompletedPerSec:F0}/s";
                ThreadPoolLabel.TextColor = _threadPoolPending < 10 ? GoodColor :
                                            _threadPoolPending < 100 ? WarnColor : BadColor;

                LockLabel.Text = $"Lock contention: {_lockContentionsPerSec:F0}/s";
                LockLabel.TextColor = _lockContentionsPerSec < 5 ? GoodColor :
                                      _lockContentionsPerSec < 50 ? WarnColor : BadColor;
            }

            if (options.ShowExceptions)
            {
                var last = RuntimeCounters.LastExceptionType;
                ExceptionsLabel.Text = $"Exceptions: {_exceptionsPerSec:F0}/s, total {RuntimeCounters.ExceptionCount}" +
                                       (last != null ? $"\nLast: {last}" : "");
                ExceptionsLabel.TextColor = _exceptionsPerSec < 1 ? GoodColor :
                                            _exceptionsPerSec < 5 ? WarnColor : BadColor;
            }

            if (options.ShowJit)
            {
                JitLabel.Text = $"JIT: {_jitMethods} methods (+{_jitMethodsPerSec:F0}/s), {_jitTimeMs:F0} ms";
                JitLabel.TextColor = _jitMethodsPerSec < 50 ? GoodColor :
                                     _jitMethodsPerSec < 200 ? WarnColor : BadColor;
            }

            if (options.ShowNetworkStats)
            {
                var (requests, errors, avgMs, active) = DiagnosticsListener.Instance.GetNetworkSummary();
                NetworkLabel.Text = $"Network: {requests} req, {errors} err, avg {avgMs:F0} ms, active {active}";
                NetworkLabel.TextColor = errors > 0 ? BadColor :
                                         avgMs < 500 ? GoodColor :
                                         avgMs < 1500 ? WarnColor : BadColor;
            }

            if (options.ShowPageInfo)
                UpdatePageInfoUi();

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowCPU_Usage)
            {
                ThreadsLabel.Text = $"Threads: {_threadCount}";
                ThreadsLabel.TextColor = _threadCount < 50 ? GoodColor :
                                         _threadCount < 100 ? WarnColor : BadColor;

                CpuLabel.Text = $"CPU: {_cpuUsage:F1}%";
                CpuLabel.TextColor = _cpuUsage < 30 ? GoodColor :
                                     _cpuUsage < 60 ? WarnColor : BadColor;
            }

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowBatteryUsage)
            {
                if (_batteryMilliWAvailable)
                {
                    BatteryLabel.Text = $"Battery consumption: {_batteryMilliW:F1} mW";
                    BatteryLabel.TextColor = _batteryMilliW < 100 ? GoodColor :
                                             _batteryMilliW < 500 ? WarnColor : BadColor;
                }
                else
                {
                    BatteryLabel.Text = "Battery consumption: N/A";
                    BatteryLabel.TextColor = Colors.Gray;
                }

                if (_batteryLevel >= 0)
                {
                    string temperature = double.IsNaN(_batteryTemperature) ? "" : $", {_batteryTemperature:F1} °C";
                    BatteryLevelLabel.Text = $"Battery: {_batteryLevel}%{(_batteryCharging ? " (charging)" : "")}{temperature}";
                    BatteryLevelLabel.TextColor = double.IsNaN(_batteryTemperature) || _batteryTemperature < 40 ? GoodColor :
                                                  _batteryTemperature < 45 ? WarnColor : BadColor;
                }
                else
                {
                    BatteryLevelLabel.Text = "Battery: N/A";
                    BatteryLevelLabel.TextColor = Colors.Gray;
                }
            }

            if (options.ShowOverallScore)
            {
                ScoreLabel.Text = $"Overall: {_emaOverallScore:F1}/10";
                ScoreLabel.TextColor = _emaOverallScore >= 8 ? GoodColor :
                                       _emaOverallScore >= 5 ? WarnColor : BadColor;
            }
        }

        private void UpdatePageInfoUi()
        {
            if (PageTracker.StartupTime is { } startup)
            {
                StartupLabel.Text = $"Startup: {startup.TotalSeconds:F2} s";
                StartupLabel.TextColor = startup.TotalSeconds < 2 ? GoodColor :
                                         startup.TotalSeconds < 4 ? WarnColor : BadColor;
            }

            if (PageTracker.LastPageLoadMs is { } loadMs)
            {
                PageLoadLabel.Text = $"Page load: {loadMs:F0} ms ({PageTracker.LastPageLoadName})";
                PageLoadLabel.TextColor = loadMs < 400 ? GoodColor :
                                          loadMs < 1000 ? WarnColor : BadColor;
            }

            if (_elementCount > 0)
            {
                ElementsLabel.Text = $"Elements: {_elementCount}, depth {_treeDepth}";
                ElementsLabel.TextColor = _elementCount >= 1000 || _treeDepth >= 30 ? BadColor :
                                          _elementCount >= 500 || _treeDepth >= 20 ? WarnColor : GoodColor;
            }

            var leaked = PageTracker.GetLeakedPages();
            if (leaked.Count == 0)
            {
                LeakLabel.Text = "Leaked pages: 0";
                LeakLabel.TextColor = GoodColor;
            }
            else
            {
                var names = leaked.GroupBy(n => n)
                                  .OrderByDescending(g => g.Count())
                                  .Take(3)
                                  .Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key);
                LeakLabel.Text = $"Leaked pages: {leaked.Count}\n{string.Join(", ", names)}";
                LeakLabel.TextColor = BadColor;
            }
        }


        private void StartMetrics()
        {
            var options = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;

            _stopwatch.Restart();
            _lastAllocatedBytes = GC.GetTotalAllocatedBytes(false);
            _gc0Prev = GC.CollectionCount(0); // first sample shows only new collections
            _gc1Prev = GC.CollectionCount(1);
            _gc2Prev = GC.CollectionCount(2);

            if (options.ShowCPU_Usage)
                _prevCpuTime = _currentProcess.TotalProcessorTime;

            // Primul eșantion arată doar ce s-a întâmplat după pornire.
            _gcPausePrev = GC.GetTotalPauseDuration();
            _threadPoolCompletedPrev = ThreadPool.CompletedWorkItemCount;
            _lockContentionsPrev = Monitor.LockContentionCount;
            _exceptionsPrev = RuntimeCounters.ExceptionCount;
            _jitMethodsPrev = System.Runtime.JitInfo.GetCompiledMethodCount(false);
            _tickCount = 0;

            // IDispatcherTimer ticks on the UI thread and, unlike Dispatcher.StartTimer, can be stopped
            // immediately, so a quick Stop()/Start() never leaves two timers running.
            _metricsTimer = Dispatcher.CreateTimer();
            _metricsTimer.Interval = TimeSpan.FromSeconds(1);
            _metricsTimer.Tick += (_, _) => SampleMetrics();
            _metricsTimer.Start();
        }

        private void SampleMetrics()
        {
            var options = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;

            double elapsedSec = _stopwatch.Elapsed.TotalSeconds;
            if (elapsedSec <= 0) elapsedSec = 1;

            if (options.ShowAlloc_GC)
                UpdateGcAndAllocMetrics();

            if (options.ShowFrame)
                UpdateFrameStats(elapsedSec);

            if (options.ShowThreading)
                UpdateThreadingMetrics(elapsedSec);

            if (options.ShowExceptions)
                UpdateExceptionMetrics(elapsedSec);

            if (options.ShowJit)
                UpdateJitMetrics(elapsedSec);

            if (options.ShowPageInfo)
                UpdateVisualTreeMetrics();

            UpdateExtraMetrics();

            if (options.ShowCPU_Usage || options.ShowMemory)
                _currentProcess.Refresh(); // Process caches its values until refreshed.

            if (options.ShowMemory)
            {
                _memoryUsage = _currentProcess.WorkingSet64 / (1024.0 * 1024.0);

                long peak = 0;
                try { peak = _currentProcess.PeakWorkingSet64; } catch { /* not supported everywhere */ }
                _peakMemory = Math.Max(_peakMemory, Math.Max(_memoryUsage, peak / (1024.0 * 1024.0)));
#if ANDROID
                _nativeHeapMb = Android.OS.Debug.NativeHeapAllocatedSize / (1024.0 * 1024.0);
#endif
            }

            if (options.ShowCPU_Usage)
            {
                _threadCount = _currentProcess.Threads.Count;

                var currentCpuTime = _currentProcess.TotalProcessorTime;
                double cpuDelta = (currentCpuTime - _prevCpuTime).TotalMilliseconds;

                double interval = _stopwatch.Elapsed.TotalMilliseconds; // real interval
                _cpuUsage = interval > 0 ? (cpuDelta / interval) * 100 / _processorCount : 0;

                _prevCpuTime = currentCpuTime;
            }
            _stopwatch.Restart();

            if (options.ShowOverallScore)
                UpdateOverallScore(CalculateOverallScore());

            UpdateUi();
        }

        /// <summary>
        /// Score 0–10 from the enabled metrics only, so a disabled metric neither helps nor hurts.
        /// </summary>
        private double CalculateOverallScore()
        {
            var options = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;
            double score = 0, max = 0;

            if (options.ShowFrame)
            {
                // FPS (max 3 puncte)
                max += 3;
                score += _emaFps >= 50 ? 3 : _emaFps >= 30 ? 2 : 1;

                // Jank (max 2 puncte)
                max += 2;
                score += _jankPercent < 5 ? 2 : _jankPercent < 15 ? 1 : 0;
            }

            if (options.ShowCPU_Usage)
            {
                // CPU (max 3 puncte)
                max += 3;
                score += _cpuUsage < 30 ? 3 : _cpuUsage < 60 ? 2 : 1;

                // Threads (max 2 puncte)
                max += 2;
                score += _threadCount < 50 ? 2 : _threadCount < 100 ? 1 : 0;
            }

            if (options.ShowMemory)
            {
                // Memory (max 2 puncte)
                max += 2;
                score += _memoryUsage < 260 ? 2 : _memoryUsage < 400 ? 1 : 0;
            }

            if (options.ShowAlloc_GC)
            {
                // GC pause (max 2 puncte)
                max += 2;
                score += _gcPausePercent < 1 ? 2 : _gcPausePercent < 5 ? 1 : 0;
            }

            return max > 0 ? score * 10 / max : 10;
        }

        private void UpdateOverallScore(double rawScore)
        {

            if (_emaOverallScore == 0)
                _emaOverallScore = rawScore;
            else
                _emaOverallScore = (_emaOverallAlpha * _emaOverallScore) + ((1 - _emaOverallAlpha) * rawScore);
        }


        #region Drag && Move

        private const int HistorySize = 5;
        private const double MovementThreshold = 1.0;

        private readonly Queue<double> _totalXHistory = new();
        private readonly Queue<double> _totalYHistory = new();
        private double _lastAverageX;
        private double _lastAverageY;
        private double _currentXPosition;
        private double _currentYPosition;

        private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
        {
            if (CurrentState == TState.TabTree)
                return;
            if (sender is not Border border) return;
            if (border.Parent is not PerformanceOverlayView overlay) return;
            if (overlay.Parent is not AbsoluteLayout parent) return;

            switch (e.StatusType)
            {
                case GestureStatus.Started:
                    var bounds = AbsoluteLayout.GetLayoutBounds(overlay);
                    _currentXPosition = bounds.X;
                    _currentYPosition = bounds.Y;

                    _totalXHistory.Clear();
                    _totalXHistory.Enqueue(e.TotalX);
                    _lastAverageX = e.TotalX;

                    _totalYHistory.Clear();
                    _totalYHistory.Enqueue(e.TotalY);
                    _lastAverageY = e.TotalY;
                    break;

                case GestureStatus.Running:
                    #region X Axis
                    _totalXHistory.Enqueue(e.TotalX);
                    if (_totalXHistory.Count > HistorySize) _totalXHistory.Dequeue();

                    double currentAverageX = _totalXHistory.Average();
                    double deltaX = currentAverageX - _lastAverageX;

                    if (Math.Abs(deltaX) >= MovementThreshold)
                    {
                        double newX = _currentXPosition + deltaX;
                        newX = Math.Max(0, newX);
                        newX = Math.Min(parent.Width - overlay.Width, newX);
                        _currentXPosition = newX;

                        var boundsX = AbsoluteLayout.GetLayoutBounds(overlay);
                        boundsX.X = newX;
                        AbsoluteLayout.SetLayoutBounds(overlay, boundsX);

                        _lastAverageX = currentAverageX;
                    }
                    #endregion

                    #region Y Axis
                    _totalYHistory.Enqueue(e.TotalY);
                    if (_totalYHistory.Count > HistorySize) _totalYHistory.Dequeue();

                    double currentAverageY = _totalYHistory.Average();
                    double deltaY = currentAverageY - _lastAverageY;

                    if (Math.Abs(deltaY) >= MovementThreshold)
                    {
                        double newY = _currentYPosition + deltaY;
                        newY = Math.Max(0, newY);
                        newY = Math.Min(parent.Height - overlay.Height, newY);
                        _currentYPosition = newY;

                        var boundsY = AbsoluteLayout.GetLayoutBounds(overlay);
                        boundsY.Y = newY;
                        AbsoluteLayout.SetLayoutBounds(overlay, boundsY);

                        _lastAverageY = currentAverageY;
                    }
                    #endregion
                    break;

                case GestureStatus.Completed:
                case GestureStatus.Canceled:
                    break;
            }
        }
        #endregion

        #region Toggle Min/Max
        private bool _isCompact = false;
        private void OnToggleCompactTapped(object sender, EventArgs e)
        {
            if (CurrentState == TState.TabGeneral)
            {
                _isCompact = !_isCompact;

                if (_isCompact)
                {
                    // ascundem totul în afară de scor + FPS
                    foreach (var child in MetricsStack.Children)
                    {
                        if (child is Label lbl &&
                            lbl != ScoreLabel &&
                            lbl != FpsLabel)
                        {
                            lbl.IsVisible = false;
                        }
                        else if (child is BoxView box)
                            box.IsVisible = false;
                    }

                    //ToggleButton.Text = "▲"; // simbol expand
                }
                else
                {
                    // afișăm tot
                    showUiItems();

                    //ToggleButton.Text = "▼"; // simbol compact
                }
            }
        }


        #endregion


        #region Component Loading

        private void OnTabClicked(object? sender, EventArgs e)
        {
            if (sender is not Button { CommandParameter: { } parameter } || Parent is not AbsoluteLayout parentLayout)
                return;

            var clickedTab = parameter.ToString();

            if (Enum.TryParse<TState>(clickedTab, out var tab))
            {
                if (CurrentState == tab && tab != TState.TabDiagnostics)
                    return;
                else
                {
                    CurrentState = tab;
                    var boundsY = AbsoluteLayout.GetLayoutBounds(this);
                    boundsY.Y = 0;
                    boundsY.X = 0;

                    switch (tab)
                    {
                        case TState.TabGeneral:
                            MetricsStack.IsVisible = true;
                            DiagnosticsMetrics.IsVisible = false;
                            TheTreeView.IsVisible = false;
                            DiagnosticsNetwork.IsVisible = false;
                            AiView.IsVisible = false;

                            boundsY.Width = -1;
                            boundsY.Height = -1;
                            break;
                        case TState.TabDiagnostics:
                            MetricsStack.IsVisible = false;
                            DiagnosticsMetrics.IsVisible = true;
                            TheTreeView.IsVisible = false;
                            DiagnosticsNetwork.IsVisible = false;
                            AiView.IsVisible = false;

                            DiagnosticsMetrics.Refresh();

                            boundsY.Width = parentLayout.Width;
                            boundsY.Height = parentLayout.Height;

                            DiagnosticsMetrics.WidthRequest = (parentLayout.Width - 10);
                            DiagnosticsMetrics.HeightRequest = (parentLayout.Height - 10 - HeaderStack.Height);

                            break;
                        case TState.TabNetwork:
                            MetricsStack.IsVisible = false;
                            DiagnosticsMetrics.IsVisible = false;
                            TheTreeView.IsVisible = false;
                            DiagnosticsNetwork.IsVisible = true;
                            AiView.IsVisible = false;

                            boundsY.Width = parentLayout.Width;
                            boundsY.Height = parentLayout.Height;

                            DiagnosticsNetwork.WidthRequest = boundsY.Width - 10;
                            DiagnosticsNetwork.HeightRequest = boundsY.Height - 10 - HeaderStack.Height;
                            DiagnosticsNetwork.Refresh();
                            break;
                        case TState.TabTree:
                            MetricsStack.IsVisible = false;
                            DiagnosticsMetrics.IsVisible = false;
                            TheTreeView.IsVisible = true;
                            DiagnosticsNetwork.IsVisible = false;
                            AiView.IsVisible = false;

                            TreeNode node = _dumpService.DumpCurrentPage(this);
                            TheTreeView.RootNode = node;

                            boundsY.Width = parentLayout.Width;
                            boundsY.Height = parentLayout.Height;

                            TheTreeView.WidthRequest = boundsY.Width - 10;
                            TheTreeView.HeightRequest = boundsY.Height - 10 - HeaderStack.Height;
                            break;
                        case TState.TabAI:
                            MetricsStack.IsVisible = false;
                            DiagnosticsMetrics.IsVisible = false;
                            TheTreeView.IsVisible = false;
                            DiagnosticsNetwork.IsVisible = false;
                            AiView.IsVisible = true;


                            boundsY.Width = parentLayout.Width;
                            boundsY.Height = parentLayout.Height;

                            AiView.WidthRequest = boundsY.Width - 20;
                            AiView.HeightRequest = boundsY.Height - 10 - HeaderStack.Height;
                            break;
                    }


                    AbsoluteLayout.SetLayoutBounds(this, boundsY);
                }
            }
        }

        #endregion


        #region New version notice

        // The check may finish before or after this overlay is created: the stored result is shown
        // on load (see OnOverlayLoaded) and a late result arrives through this handler.
        private void OnNewVersionAvailable(string text) =>
            Dispatcher.Dispatch(() => ShowNewVersionNotice(text));

        private void ShowNewVersionNotice(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            NewVersionLabel.Text = text;
            NewVersionLabel.IsVisible = true;
        }

        #endregion





    }
}

