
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


        //hitch
        private const double HitchThresholdMs = 200;
        private double _emaHitch = 0;
        private double _emaHighestHitch = 0;
        private const double _emaHitchAlpha = 0.7; // mai reactiv decât FPS/FrameTime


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

                    // Hitch EMA
                    double hitchValue = frameTimeMs >= HitchThresholdMs ? frameTimeMs : 0;
                    if (_emaHitch == 0)
                        _emaHitch = hitchValue;
                    else
                        _emaHitch = (_emaHitchAlpha * _emaHitch) + ((1 - _emaHitchAlpha) * hitchValue);

                    if (_emaHitch > _emaHighestHitch)
                        _emaHighestHitch = _emaHitch;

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
            //BoxViewNetwork.IsVisible = NetworkLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowNetworkStats;
            BoxViewNetwork.IsVisible = NetworkLabel.IsVisible = false;
            BoxViewBattery.IsVisible = BatteryLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowBatteryUsage;
            FpsLabel.IsVisible = FrameTimeLabel.IsVisible = HitchLabel.IsVisible = HighestHitchLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowFrame;
            BoxViewCpu.IsVisible = CpuLabel.IsVisible = ThreadsLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowCPU_Usage;

            BoxViewMemory_GC.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowAlloc_GC || PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowMemory;
            GcLabel.IsVisible = AllocLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowAlloc_GC;
            MemoryLabel.IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowMemory;
        }





        /// <summary>
        /// Starts sampling. Called automatically when the overlay is loaded; repeated calls are ignored.
        /// </summary>
        public void Start()
        {
            if (_metricsTimer != null)
                return;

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

            //if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowNetworkStats)
            //    UpdateNetworkStats();

        }



        private void UpdateBatteryUsage()
        {
#if ANDROID
            try
            {
                _batteryMilliW = BatteryService.GetBatteryMilliW();
                _batteryMilliWAvailable = true;
            }
            catch
            {
                _batteryMilliW = 0;
                _batteryMilliWAvailable = false;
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

        }
        private void UpdateUi()
        {
            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowFrame)
            {
                FrameTimeLabel.Text = $"FrameTime: {_emaFrameTime:F1} ms";
                FrameTimeLabel.TextColor = _emaFrameTime <= 16 ? GoodColor :
                                           _emaFrameTime <= 33 ? WarnColor : BadColor;

                FpsLabel.Text = $"FPS: {_emaFps:F1}";
                FpsLabel.TextColor = _emaFps >= 50 ? GoodColor :
                                     _emaFps >= 30 ? WarnColor : BadColor;

                if (_emaHitch >= HitchThresholdMs)
                {
                    HitchLabel.Text = $"Last Hitch: {_emaHitch:F0} ms";
                    HitchLabel.TextColor = BadColor;

                    HighestHitchLabel.Text = $"Highest Hitch: {_emaHighestHitch:F0} ms";
                    HighestHitchLabel.TextColor = BadColor;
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
            }

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowMemory)
            {
                MemoryLabel.Text = $"Memory: {_memoryUsage} MB";
                MemoryLabel.TextColor = _memoryUsage < 260 ? GoodColor :
                                        _memoryUsage < 400 ? WarnColor : BadColor;
            }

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
            }

            //if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowNetworkStats)
            //{
            //    NetworkLabel.Text =
            //    $"Requests: {totalRequests}\n" +
            //    $"Sent: {totalSent / 1024.0:F1} KB\n" +
            //    $"Received: {totalReceived / 1024.0:F1} KB\n" +
            //    $"Avg Req. Time: {avgRequestTime:F1} ms\n";
            //    //$"Requests per sec.: {totalRequestsPerSecond}\n" +
            //    //$"Sent per sec.: {totalSentPerSecond / 1024.0:F1} KB\n" +
            //    //$"Received per sec.: {totalReceivedPerSecond / 1024.0:F1} KB";
            //}

            //ScoreLabel.Text = $"Overall: {_emaOverallScore:F1}/10";
            //ScoreLabel.TextColor = _emaOverallScore >= 8 ? GoodColor :
            //                       _emaOverallScore >= 5 ? WarnColor : BadColor;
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

            if (options.ShowAlloc_GC)
                UpdateGcAndAllocMetrics();

            UpdateExtraMetrics();

            if (options.ShowCPU_Usage || options.ShowMemory)
                _currentProcess.Refresh(); // Process caches its values until refreshed.

            if (options.ShowMemory)
                _memoryUsage = _currentProcess.WorkingSet64 / (1024 * 1024);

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

            UpdateUi();
        }

        private double CalculateOverallScore()
        {
            double score = 0;

            // FPS (max 3 puncte)
            if (_emaFps >= 50) score += 3;
            else if (_emaFps >= 30) score += 2;
            else score += 1;

            // CPU (max 3 puncte)
            if (_cpuUsage < 30) score += 3;
            else if (_cpuUsage < 60) score += 2;
            else score += 1;

            // Memory (max 2 puncte)
            if (_memoryUsage < 260) score += 2;
            else if (_memoryUsage < 400) score += 1;
            // >400 → 0

            // Threads (max 2 puncte)
            if (_threadCount < 50) score += 2;
            else if (_threadCount < 100) score += 1;
            // >100 → 0

            return score; // max 10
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
                            //lbl != ScoreLabel &&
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

