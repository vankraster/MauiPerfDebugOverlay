using MauiPerfDebugOverlay.Models.Internal;
using System.Runtime.CompilerServices;

namespace MauiPerfDebugOverlay.Services
{
    /// <summary>
    /// Load time per element, in ms. The table holds the elements weakly: an entry disappears with its
    /// element, so long sessions (lists, navigation) do not grow it without bound.
    /// </summary>
    internal class LoadTimeMetricsStore
    {
        private static readonly Lazy<LoadTimeMetricsStore> _instance = new(() => new LoadTimeMetricsStore());
        public static LoadTimeMetricsStore Instance => _instance.Value;

        private readonly ConditionalWeakTable<Element, StrongBox<double>> _metrics = new();

        public void Add(Element element, double ms) =>
            _metrics.AddOrUpdate(element, new StrongBox<double>(ms));

        public double? GetValue(Element element) =>
            _metrics.TryGetValue(element, out var box) ? box.Value : null;

        /// <summary>
        /// Time spent in the node itself: its own load time minus its children's, when that is consistent.
        /// </summary>
        internal static double GetSelfMsByNode(TreeNode treeNode)
        {
            double totalMs = treeNode.LoadTimeMs ?? 0;
            double childrenMs = treeNode.Children.Sum(c => c.LoadTimeMs ?? 0);

            return childrenMs > 0 && totalMs >= childrenMs
                ? totalMs - childrenMs
                : totalMs;
        }
    }
}
