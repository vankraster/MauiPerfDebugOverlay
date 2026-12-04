using MauiPerfDebugOverlay.Models;
using MauiPerfDebugOverlay.Services;
using System.Text;

namespace MauiPerfDebugOverlay.InternalControls
{
    /// <summary>
    /// History tab: leaked pages, a summary per page and every page appearance, newest first.
    /// </summary>
    public class HistoryView : ContentView
    {
        private readonly Label _label;

        public HistoryView()
        {
            _label = new Label
            {
                TextColor = Colors.White,
                FontSize = 12,
                Text = "No navigation recorded yet."
            };

            Content = new ScrollView
            {
                Orientation = ScrollOrientation.Both,
                Content = _label
            };

            // The sampler is app-lifetime: subscribe only while loaded.
            Loaded += (_, _) =>
            {
                MetricsSampler.Instance.SnapshotUpdated -= OnSnapshotUpdated;
                MetricsSampler.Instance.SnapshotUpdated += OnSnapshotUpdated;
                Refresh();
            };
            Unloaded += (_, _) => MetricsSampler.Instance.SnapshotUpdated -= OnSnapshotUpdated;
        }

        // Raised on the UI thread.
        private void OnSnapshotUpdated(PerformanceSnapshot snapshot)
        {
            if (IsVisible)
                Refresh();
        }

        public void Refresh()
        {
            var navigations = PageTracker.GetNavigations();
            var leaked = MetricsSampler.Instance.Last?.LeakedPages ?? [];
            var sb = new StringBuilder();

            sb.AppendLine(leaked.Count == 0
                ? "Leaked pages: none"
                : $"⚠ Leaked pages ({leaked.Count}): {string.Join(", ", leaked)}");
            sb.AppendLine();

            if (navigations.Count == 0)
            {
                sb.AppendLine("No navigation recorded yet (needs ShowPageInfo).");
                _label.Text = sb.ToString();
                return;
            }

            sb.AppendLine("Per page (visits, avg load, avg memory change, elements):");
            foreach (var page in navigations.GroupBy(n => n.PageName).OrderByDescending(g => g.Max(n => n.LoadMs ?? 0)))
            {
                var loads = page.Where(n => n.LoadMs.HasValue).Select(n => n.LoadMs!.Value).ToList();
                string load = loads.Count > 0 ? $"{loads.Average():F0} ms" : "-";
                double memory = page.Average(n => n.MemoryAfterMb - n.MemoryBeforeMb);
                sb.AppendLine($"  {page.Key}: {page.Count()}x, load {load}, memory {memory:+0;-0;0} MB, {page.Last().ElementCount} elements");
            }
            sb.AppendLine();

            sb.AppendLine("Navigations (newest first):");
            foreach (var n in navigations.Reverse())
                sb.AppendLine("  " + PerformanceReport.FormatNavigation(n));

            _label.Text = sb.ToString();
        }
    }
}
