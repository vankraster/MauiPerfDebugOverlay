using MauiPerfDebugOverlay.Models;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace MauiPerfDebugOverlay.Services
{
    /// <summary>
    /// Plain-text report of the current values, the trend over the last 2 minutes, the navigation
    /// history and the device. Used by the copy button, the AI analysis and the public API.
    /// </summary>
    internal static class PerformanceReport
    {
        private static readonly PropertyInfo[] SnapshotProperties = typeof(PerformanceSnapshot).GetProperties();

        public static string Build()
        {
            var current = MetricsSampler.Instance.Last;
            var history = MetricsSampler.Instance.GetHistory();
            var navigations = PageTracker.GetNavigations();
            var sb = new StringBuilder();

            sb.AppendLine($"PerformanceDebugOverlay report, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine(DeviceLine());
            sb.AppendLine();

            sb.AppendLine("== Current values ==");
            if (current == null)
            {
                sb.AppendLine("No sample yet (the overlay samples only while it is on screen).");
            }
            else
            {
                foreach (var property in SnapshotProperties)
                {
                    var value = property.GetValue(current);
                    if (value != null)
                        sb.AppendLine($"{property.Name}: {Format(value)}");
                }
            }
            sb.AppendLine();

            if (history.Count > 1)
            {
                sb.AppendLine($"== Last {history.Count} seconds (min / avg / max) ==");
                AppendTrend(sb, history, "FPS", h => h.Fps);
                AppendTrend(sb, history, "Jank %", h => h.JankPercent);
                AppendTrend(sb, history, "CPU %", h => h.CpuPercent);
                AppendTrend(sb, history, "Memory MB", h => h.MemoryMb);
                AppendTrend(sb, history, "Managed heap MB", h => h.ManagedHeapMb);
                AppendTrend(sb, history, "Alloc MB/s", h => h.AllocMbPerSec);
                AppendTrend(sb, history, "GC pause %", h => h.GcPausePercent);
                AppendTrend(sb, history, "ThreadPool queue", h => h.ThreadPoolQueue);
                AppendTrend(sb, history, "Exceptions/s", h => h.ExceptionsPerSec);
                sb.AppendLine();
            }

            sb.AppendLine("== Navigation history (oldest first) ==");
            if (navigations.Count == 0)
                sb.AppendLine("No navigation recorded (ShowPageInfo is off or no page appeared yet).");
            foreach (var n in navigations)
                sb.AppendLine(FormatNavigation(n));

            return sb.ToString();
        }

        public static string FormatNavigation(NavigationRecord n)
        {
            string load = n.LoadMs is double ms ? $"load {ms:F0} ms" : "shown again";
            double delta = n.MemoryAfterMb - n.MemoryBeforeMb;
            return $"{n.Timestamp:HH:mm:ss} {n.PageName}: {load}, memory {n.MemoryBeforeMb:F0} -> {n.MemoryAfterMb:F0} MB ({delta:+0;-0;0}), {n.ElementCount} elements, depth {n.TreeDepth}";
        }

        private static void AppendTrend(StringBuilder sb, IReadOnlyList<PerformanceSnapshot> history, string name, Func<PerformanceSnapshot, double?> selector)
        {
            var values = history.Select(selector).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            if (values.Count > 0)
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{name}: {values.Min():F1} / {values.Average():F1} / {values.Max():F1}"));
        }

        private static string Format(object value) => value switch
        {
            double d => d.ToString("F2", CultureInfo.InvariantCulture),
            TimeSpan t => $"{t.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture)} s",
            DateTime dt => dt.ToString("HH:mm:ss"),
            IReadOnlyList<string> list => list.Count == 0 ? "none" : string.Join(", ", list),
            _ => value.ToString() ?? ""
        };

        private static string DeviceLine()
        {
            try
            {
                var device = DeviceInfo.Current;
                var display = DeviceDisplay.Current.MainDisplayInfo;
                return $"App: {AppInfo.Current.Name} {AppInfo.Current.VersionString}; " +
                       $"Device: {device.Manufacturer} {device.Model}, {device.Platform} {device.VersionString}, {device.Idiom}; " +
                       $"Display: {display.Width}x{display.Height} @{display.Density}x, {display.RefreshRate} Hz; " +
                       $"Processors: {Environment.ProcessorCount}";
            }
            catch
            {
                return $"Device: {DeviceInfo.Current.Platform}; Processors: {Environment.ProcessorCount}";
            }
        }
    }
}
