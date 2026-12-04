using MauiPerfDebugOverlay.Enums;
using MauiPerfDebugOverlay.Extensions;
using MauiPerfDebugOverlay.InternalControls;
using MauiPerfDebugOverlay.Models;
using MauiPerfDebugOverlay.Models.Internal;
using MauiPerfDebugOverlay.Services;

namespace MauiPerfDebugOverlay.Controls
{
    /// <summary>
    /// The HUD injected into each page. It only displays: the values come from <see cref="MetricsSampler"/>,
    /// which samples once per second for all overlays.
    /// </summary>
    public partial class PerformanceOverlayView : ContentView
    {
        private static readonly Color GoodColor = Color.FromArgb("#7CBF8E");
        private static readonly Color WarnColor = Color.FromArgb("#FFECB3");
        private static readonly Color BadColor = Color.FromArgb("#D98880");
        private static readonly Color NeutralColor = Colors.Gray;

        // Shared by all overlays, so the choice survives navigation.
        private static readonly HashSet<string> _collapsedSections = new();
        private static bool _isCompact;

        private TState CurrentState = TState.TabGeneral;
        private readonly DumpCurrentPageService _dumpService = new();
        private readonly List<Section> _sections = new();

        public PerformanceOverlayView()
        {
            InitializeComponent();
            BuildSections();
            ApplyCompactMode();

            this.IsVisible = PerformanceOverlayManager.LastVisibilityState;

            Loaded += OnOverlayLoaded;
            Unloaded += OnOverlayUnloaded;
        }

        #region Lifecycle

        // The overlay listens to the app-lifetime singletons only while loaded, so pages left in the
        // navigation stack or popped are not kept alive.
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
            MetricsSampler.Instance.SnapshotUpdated -= OnSnapshotUpdated;
            MetricsSampler.Instance.SnapshotUpdated += OnSnapshotUpdated;

            IsVisible = PerformanceOverlayManager.LastVisibilityState;
            ShowNewVersionNotice(VersionChecker.NewVersionLabelText);
            ApplyCompactMode(); // may have changed on another page

            if (Parent is VisualElement parent)
            {
                parent.SizeChanged -= OnParentSizeChanged;
                parent.SizeChanged += OnParentSizeChanged;
                _sizedParent = parent;
            }
            UpdateGeneralMaxHeight();

            MetricsSampler.Instance.Attach(this);
            if (MetricsSampler.Instance.Last is { } last)
                OnSnapshotUpdated(last);
        }

        private VisualElement? _sizedParent;

        private void OnParentSizeChanged(object? sender, EventArgs e) => UpdateGeneralMaxHeight();

        // With every option on, the General tab is taller than a phone screen: scroll inside the page height.
        private void UpdateGeneralMaxHeight()
        {
            if (_sizedParent is { Height: > 0 } parent)
                GeneralScroll.MaximumHeightRequest = Math.Max(150, parent.Height - 140);
        }

        private void OnOverlayUnloaded(object? sender, EventArgs e) => Detach();

        private void Detach()
        {
            var manager = PerformanceOverlayManager.Instance;
            manager.VisibilityChanged -= Instance_VisibilityChanged;
            manager.Disabled -= Instance_Disabled;
            VersionChecker.NewVersionAvailable -= OnNewVersionAvailable;
            MetricsSampler.Instance.SnapshotUpdated -= OnSnapshotUpdated;
            MetricsSampler.Instance.Detach(this);

            if (_sizedParent != null)
            {
                _sizedParent.SizeChanged -= OnParentSizeChanged;
                _sizedParent = null;
            }
        }

        private void Instance_VisibilityChanged(bool visible) =>
            Dispatcher.Dispatch(() => IsVisible = visible);

        private void Instance_Disabled() =>
            Dispatcher.Dispatch(RemoveFromParent);

        private void RemoveFromParent()
        {
            Detach();
            if (Parent is Layout layout)
                layout.Children.Remove(this);
        }

        #endregion

        #region General tab

        private sealed record Row(Label Label, Func<PerformanceSnapshot, (string Text, MetricLevel Level)?> Format);

        private sealed class Section
        {
            public required string Title { get; init; }
            public required Label Header { get; init; }
            public required VerticalStackLayout Body { get; init; }
            public List<Row> Rows { get; } = new();
            public List<SparklineView> Charts { get; } = new();
        }

        private static Color ColorOf(MetricLevel level) => level switch
        {
            MetricLevel.Good => GoodColor,
            MetricLevel.Warning => WarnColor,
            MetricLevel.Danger => BadColor,
            _ => NeutralColor
        };

        private static MetricLevel Rate(double value, double warning, double danger, bool higherIsBetter = false) =>
            MetricsSampler.Rate(value, warning, danger, higherIsBetter);

        private static MetricLevel Worst(MetricLevel a, MetricLevel b) => (MetricLevel)Math.Max((int)a, (int)b);

        /// <summary>
        /// Builds the sections of the enabled metrics. Each row turns a snapshot into a text and a level;
        /// a row that returns null (value not available) is hidden.
        /// </summary>
        private void BuildSections()
        {
            var o = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;
            var t = o.Thresholds;

            ScoreLabel.IsVisible = o.ShowOverallScore;

            if (o.ShowFrame)
            {
                var s = AddSection("Frame");
                AddRow(s, x => x.Fps is double v ? ($"FPS: {v:F1}", Rate(v, t.FpsWarning, t.FpsDanger, true)) : null);
                AddRow(s, x => x.FrameTimeMs is double v ? ($"FrameTime: {v:F1} ms", Rate(v, t.FrameTimeWarningMs, t.FrameTimeDangerMs)) : null);
                AddRow(s, x => x.LastHitchMs is double v
                    ? ($"Last Hitch: {v:F0} ms ({x.LastHitchSecondsAgo:F0}s ago)", x.LastHitchSecondsAgo < 5 ? MetricLevel.Danger : MetricLevel.Warning)
                    : ("Last Hitch: none", MetricLevel.Good));
                AddRow(s, x => x.HighestHitchMs is double v ? ($"Highest Hitch: {v:F0} ms", MetricLevel.Danger) : ("Highest Hitch: none", MetricLevel.Good));
                AddRow(s, x => x.JankPercent is double v ? ($"Jank: {v:F1}% frames dropped", Rate(v, t.JankWarningPercent, t.JankDangerPercent)) : null);
                AddRow(s, x => x.LowFps1Percent is double v ? ($"1% Low FPS: {v:F1}", Rate(v, t.LowFpsWarning, t.LowFpsDanger, true)) : null);
                AddChart(s, "FPS", "F0", x => x.Fps);
            }

            if (o.ShowCPU_Usage)
            {
                var s = AddSection("CPU");
                AddRow(s, x => x.CpuPercent is double v ? ($"CPU: {v:F1}%", Rate(v, t.CpuWarningPercent, t.CpuDangerPercent)) : null);
                AddRow(s, x => x.Threads is int v ? ($"Threads: {v}", Rate(v, t.ThreadsWarning, t.ThreadsDanger)) : null);
                AddChart(s, "CPU %", "F0", x => x.CpuPercent);
            }

            if (o.ShowThreading)
            {
                var s = AddSection("Threading");
                AddRow(s, x => x.ThreadPoolQueue is long q
                    ? ($"ThreadPool: {x.ThreadPoolThreads} thr, queue {q}, {x.ThreadPoolCompletedPerSec:F0}/s", Rate(q, t.ThreadPoolQueueWarning, t.ThreadPoolQueueDanger))
                    : null);
                AddRow(s, x => x.LockContentionsPerSec is double v ? ($"Lock contention: {v:F0}/s", Rate(v, t.LockContentionWarningPerSec, t.LockContentionDangerPerSec)) : null);
            }

            if (o.ShowMemory)
            {
                var s = AddSection("Memory");
                AddRow(s, x => x.MemoryMb is double v ? ($"Memory: {v:F0} MB (peak {x.PeakMemoryMb:F0})", Rate(v, t.MemoryWarningMb, t.MemoryDangerMb)) : null);
                AddRow(s, x => x.NativeHeapMb is double v ? ($"Native heap: {v:F1} MB", Rate(v, t.NativeHeapWarningMb, t.NativeHeapDangerMb)) : null);
                AddChart(s, "MB", "F0", x => x.MemoryMb);
            }

            if (o.ShowAlloc_GC)
            {
                var s = AddSection("GC");
                AddRow(s, x => x.Gen0Collections is int g0
                    ? ($"GC: Gen0 {g0}, Gen1 {x.Gen1Collections}, Gen2 {x.Gen2Collections}", g0 + x.Gen1Collections + x.Gen2Collections == 0 ? MetricLevel.Good : MetricLevel.Warning)
                    : null);
                AddRow(s, x => x.GcPausePercent is double v ? ($"GC pause: {v:F1}% of time", Rate(v, t.GcPauseWarningPercent, t.GcPauseDangerPercent)) : null);
                AddRow(s, x => x.ManagedHeapMb is double v
                    ? ($"Managed heap: {v:F1} MB, frag {x.FragmentationPercent:F0}%", Rate(x.FragmentationPercent ?? 0, t.FragmentationWarningPercent, t.FragmentationDangerPercent))
                    : null);
                AddRow(s, x => x.AllocMbPerSec is double v ? ($"Alloc/sec: {v:F2} MB", Rate(v, t.AllocWarningMbPerSec, t.AllocDangerMbPerSec)) : null);
                AddChart(s, "MB/s", "F1", x => x.AllocMbPerSec);
            }

            if (o.ShowExceptions)
            {
                var s = AddSection("Exceptions");
                AddRow(s, x => x.ExceptionsPerSec is double v
                    ? ($"Exceptions: {v:F0}/s, total {x.ExceptionsTotal}" + (x.LastExceptionType != null ? $"\nLast: {x.LastExceptionType}" : ""),
                       Rate(v, t.ExceptionsWarningPerSec, t.ExceptionsDangerPerSec))
                    : null);
            }

            if (o.ShowJit)
            {
                var s = AddSection("JIT");
                AddRow(s, x => x.JitMethods is long m
                    ? ($"JIT: {m} methods (+{x.JitMethodsPerSec:F0}/s), {x.JitTimeMs:F0} ms", Rate(x.JitMethodsPerSec ?? 0, t.JitWarningPerSec, t.JitDangerPerSec))
                    : null);
            }

            if (o.ShowBatteryUsage)
            {
                var s = AddSection("Battery");
                AddRow(s, x => x.BatteryMilliW is double v && v > 0
                    ? ($"Battery consumption: {v:F1} mW", Rate(v, t.BatteryWarningMilliW, t.BatteryDangerMilliW))
                    : ("Battery consumption: N/A", MetricLevel.Neutral));
                AddRow(s, x =>
                {
                    if (x.BatteryLevelPercent is not int level)
                        return ("Battery: N/A", MetricLevel.Neutral);

                    string charging = x.BatteryCharging == true ? " (charging)" : "";
                    string temperature = x.BatteryTemperatureC is double c ? $", {c:F1} °C" : "";
                    var rating = x.BatteryTemperatureC is double tc ? Rate(tc, t.BatteryTemperatureWarningC, t.BatteryTemperatureDangerC) : MetricLevel.Good;
                    return ($"Battery: {level}%{charging}{temperature}", rating);
                });
            }

            if (o.ShowNetworkStats)
            {
                var s = AddSection("Network");
                AddRow(s, x => x.NetworkRequests is long r
                    ? ($"Network: {r} req, {x.NetworkErrors} err, avg {x.NetworkAvgMs:F0} ms, active {x.NetworkActive}",
                       x.NetworkErrors > 0 ? MetricLevel.Danger : Rate(x.NetworkAvgMs ?? 0, t.NetworkWarningMs, t.NetworkDangerMs))
                    : null);
            }

            if (o.ShowPageInfo)
            {
                var s = AddSection("Page");
                AddRow(s, x => x.StartupTime is TimeSpan v ? ($"Startup: {v.TotalSeconds:F2} s", Rate(v.TotalSeconds, t.StartupWarningSeconds, t.StartupDangerSeconds)) : null);
                AddRow(s, x => x.LastPageLoadMs is double v ? ($"Page load: {v:F0} ms ({x.LastPageLoadName})", Rate(v, t.PageLoadWarningMs, t.PageLoadDangerMs)) : null);
                AddRow(s, x => x.ElementCount is int n
                    ? ($"Elements: {n}, depth {x.TreeDepth}", Worst(Rate(n, t.ElementsWarning, t.ElementsDanger), Rate(x.TreeDepth ?? 0, t.TreeDepthWarning, t.TreeDepthDanger)))
                    : null);
                AddRow(s, x =>
                {
                    var leaked = x.LeakedPages ?? [];
                    if (leaked.Count == 0)
                        return ("Leaked pages: 0", MetricLevel.Good);

                    var names = leaked.GroupBy(n => n)
                                      .OrderByDescending(g => g.Count())
                                      .Take(3)
                                      .Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key);
                    return ($"Leaked pages: {leaked.Count}\n{string.Join(", ", names)}", MetricLevel.Danger);
                });
            }
        }

        private Section AddSection(string title)
        {
            var header = new Label
            {
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = Colors.LightGray,
                Margin = new Thickness(0, 4, 0, 0)
            };
            var body = new VerticalStackLayout { Spacing = 2 };
            var section = new Section { Title = title, Header = header, Body = body };

            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => ToggleSection(section);
            header.GestureRecognizers.Add(tap);

            MetricsStack.Children.Add(new BoxView { HeightRequest = 1, Color = Colors.Gray, Margin = new Thickness(0, 2) });
            MetricsStack.Children.Add(header);
            MetricsStack.Children.Add(body);
            _sections.Add(section);

            UpdateSectionHeader(section);
            return section;
        }

        private static void AddRow(Section section, Func<PerformanceSnapshot, (string Text, MetricLevel Level)?> format)
        {
            var label = new Label
            {
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                TextColor = NeutralColor,
                IsVisible = false // shown once it has a value
            };
            section.Body.Children.Add(label);
            section.Rows.Add(new Row(label, format));
        }

        private static void AddChart(Section section, string title, string format, Func<PerformanceSnapshot, double?> selector)
        {
            if (!PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowCharts)
                return;

            var chart = new SparklineView(title, format, selector);
            section.Body.Children.Add(chart);
            section.Charts.Add(chart);
        }

        private void ToggleSection(Section section)
        {
            if (!_collapsedSections.Remove(section.Title))
                _collapsedSections.Add(section.Title);

            UpdateSectionHeader(section);
            if (MetricsSampler.Instance.Last is { } last)
                OnSnapshotUpdated(last);
        }

        private static void UpdateSectionHeader(Section section)
        {
            bool collapsed = _collapsedSections.Contains(section.Title);
            section.Header.Text = $"{(collapsed ? "▸" : "▾")} {section.Title}";
            section.Body.IsVisible = !collapsed;
        }

        // Raised on the UI thread.
        private void OnSnapshotUpdated(PerformanceSnapshot snapshot)
        {
            if (CurrentState != TState.TabGeneral || !IsVisible)
                return;

            if (snapshot.OverallScore is double score)
            {
                var level = Rate(score, 8, 5, higherIsBetter: true);
                ScoreLabel.Text = $"Overall: {score:F1}/10";
                ScoreLabel.TextColor = ColorOf(level);
                CompactLabel.Text = $"FPS: {snapshot.Fps:F0}  CPU: {snapshot.CpuPercent:F0}%  Mem: {snapshot.MemoryMb:F0} MB";
                CompactLabel.TextColor = ScoreLabel.TextColor;
            }

            if (_isCompact)
                return;

            IReadOnlyList<PerformanceSnapshot>? history = null;

            foreach (var section in _sections)
            {
                if (_collapsedSections.Contains(section.Title))
                    continue;

                foreach (var row in section.Rows)
                {
                    var value = row.Format(snapshot);
                    row.Label.IsVisible = value != null;
                    if (value is { } v)
                    {
                        row.Label.Text = v.Text;
                        row.Label.TextColor = ColorOf(v.Level);
                    }
                }

                if (section.Charts.Count > 0)
                {
                    history ??= MetricsSampler.Instance.GetHistory();
                    foreach (var chart in section.Charts)
                        chart.Update(history);
                }
            }
        }

        #endregion

        #region Compact mode / copy report

        private void OnToggleCompactClicked(object? sender, EventArgs e)
        {
            _isCompact = !_isCompact;
            ApplyCompactMode();
            if (MetricsSampler.Instance.Last is { } last)
                OnSnapshotUpdated(last);
        }

        private void ApplyCompactMode()
        {
            GeneralScroll.IsVisible = !_isCompact;
            CompactLabel.IsVisible = _isCompact;
            BtnCompact.Text = _isCompact ? "➕" : "➖";
        }

        private async void OnCopyReportClicked(object? sender, EventArgs e)
        {
            try
            {
                await Clipboard.Default.SetTextAsync(PerformanceReport.Build());
                ShowStatus("Report copied to the clipboard");
            }
            catch (Exception ex)
            {
                ShowStatus($"Could not copy the report: {ex.Message}");
            }
        }

        private void ShowStatus(string text)
        {
            StatusLabel.Text = text;
            StatusLabel.IsVisible = true;
            Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => StatusLabel.IsVisible = false);
        }

        #endregion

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

        #region Tabs

        private void OnTabClicked(object? sender, EventArgs e)
        {
            if (sender is not Button { CommandParameter: { } parameter } || Parent is not AbsoluteLayout parentLayout)
                return;

            if (!Enum.TryParse<TState>(parameter.ToString(), out var tab))
                return;

            // Diagnostics refreshes on every tap; the other tabs only when they change.
            if (CurrentState == tab && tab != TState.TabDiagnostics)
                return;

            CurrentState = tab;

            GeneralTab.IsVisible = tab == TState.TabGeneral;
            DiagnosticsMetrics.IsVisible = tab == TState.TabDiagnostics;
            DiagnosticsNetwork.IsVisible = tab == TState.TabNetwork;
            TheTreeView.IsVisible = tab == TState.TabTree;
            TheHistoryView.IsVisible = tab == TState.TabHistory;
            AiView.IsVisible = tab == TState.TabAI;

            var bounds = AbsoluteLayout.GetLayoutBounds(this);
            bounds.X = 0;
            bounds.Y = 0;

            if (tab == TState.TabGeneral)
            {
                // Back to the floating HUD, sized by its content.
                bounds.Width = -1;
                bounds.Height = -1;
                AbsoluteLayout.SetLayoutBounds(this, bounds);
                if (MetricsSampler.Instance.Last is { } last)
                    OnSnapshotUpdated(last);
                return;
            }

            // The other tabs fill the page.
            bounds.Width = parentLayout.Width;
            bounds.Height = parentLayout.Height;
            double contentWidth = parentLayout.Width - 10;
            double contentHeight = parentLayout.Height - 10 - HeaderStack.Height;

            switch (tab)
            {
                case TState.TabDiagnostics:
                    DiagnosticsMetrics.Refresh();
                    DiagnosticsMetrics.WidthRequest = contentWidth;
                    DiagnosticsMetrics.HeightRequest = contentHeight;
                    break;

                case TState.TabNetwork:
                    DiagnosticsNetwork.WidthRequest = contentWidth;
                    DiagnosticsNetwork.HeightRequest = contentHeight;
                    DiagnosticsNetwork.Refresh();
                    break;

                case TState.TabTree:
                    TreeNode node = _dumpService.DumpCurrentPage(this);
                    TheTreeView.RootNode = node;
                    TheTreeView.WidthRequest = contentWidth;
                    TheTreeView.HeightRequest = contentHeight;
                    break;

                case TState.TabHistory:
                    TheHistoryView.WidthRequest = contentWidth;
                    TheHistoryView.HeightRequest = contentHeight;
                    TheHistoryView.Refresh();
                    break;

                case TState.TabAI:
                    AiView.WidthRequest = contentWidth - 10;
                    AiView.HeightRequest = contentHeight;
                    break;
            }

            AbsoluteLayout.SetLayoutBounds(this, bounds);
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
