using MauiPerfDebugOverlay.Controls;
using MauiPerfDebugOverlay.Models;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace MauiPerfDebugOverlay.Services
{
    /// <summary>
    /// Page-level information: startup time, page load time, visual tree size and pages that stay
    /// in memory after they left the navigation stack. All members run on the UI thread.
    /// </summary>
    internal static class PageTracker
    {
        private sealed class TrackedPage
        {
            public required WeakReference<Page> Page { get; init; }
            public required string Name { get; init; }

            /// <summary>Gen2 collection count when the page was first seen detached; -1 while attached.</summary>
            public int DetachedAtGen2 { get; set; } = -1;
        }

        private static readonly List<TrackedPage> _pages = new();
        private static readonly ConditionalWeakTable<Page, object> _knownPages = new();

        // Time each page's handler was created: the start of its load.
        private static readonly ConditionalWeakTable<Page, StrongBox<long>> _handlerCreated = new();
        private static readonly ConditionalWeakTable<Page, object> _measuredPages = new();

        private const int MaxNavigations = 50;
        private static readonly List<NavigationRecord> _navigations = new();
        private static readonly Lock _navigationsLock = new(); // also read from the public API, on any thread
        private static readonly Process _process = Process.GetCurrentProcess();

        public static TimeSpan? StartupTime { get; private set; }
        public static double? LastPageLoadMs { get; private set; }
        public static string? LastPageLoadName { get; private set; }

        /// <summary>
        /// Called from the handler mapping when a page gets its handler (see UsePerformanceDebugOverlay).
        /// </summary>
        public static void OnPageHandlerCreated(Page page) =>
            _handlerCreated.TryAdd(page, new StrongBox<long>(Stopwatch.GetTimestamp()));

        /// <summary>
        /// Called for every page that appears (see PerformanceOverlayManager).
        /// </summary>
        public static void OnPageAppearing(Page page)
        {
            if (page is not ContentPage)
                return;

            if (_knownPages.TryAdd(page, new object()))
                _pages.Add(new TrackedPage { Page = new WeakReference<Page>(page), Name = page.GetType().Name });

            bool isFirstPage = StartupTime == null;
            double memoryBefore = CurrentMemoryMb();

            void OnLoaded(object? sender, EventArgs e)
            {
                page.Loaded -= OnLoaded;
                // Dispatch once more so the first layout pass is included.
                page.Dispatcher.Dispatch(() => Measure(page, isFirstPage, memoryBefore));
            }

            if (page.IsLoaded)
                page.Dispatcher.Dispatch(() => Measure(page, isFirstPage, memoryBefore));
            else
                page.Loaded += OnLoaded;
        }

        private static void Measure(Page page, bool isFirstPage, double memoryBefore)
        {
            if (isFirstPage && StartupTime == null)
                StartupTime = RuntimeCounters.ElapsedSinceStart();

            // Read the start here, not on appearing: in Shell a page can appear before it gets its handler.
            // A page shown again (e.g. on back navigation) keeps no load time.
            double? loadMs = null;
            if (_measuredPages.TryAdd(page, new object()) && _handlerCreated.TryGetValue(page, out var created))
            {
                loadMs = Stopwatch.GetElapsedTime(created.Value).TotalMilliseconds;
                LastPageLoadMs = loadMs;
                LastPageLoadName = page.GetType().Name;
            }

            var (count, depth) = MeasureVisualTree(page);

            var record = new NavigationRecord
            {
                Timestamp = DateTime.Now,
                PageName = page.GetType().Name,
                LoadMs = loadMs,
                MemoryBeforeMb = memoryBefore,
                MemoryAfterMb = CurrentMemoryMb(),
                ElementCount = count,
                TreeDepth = depth
            };

            using (_navigationsLock.EnterScope())
            {
                _navigations.Add(record);
                if (_navigations.Count > MaxNavigations)
                    _navigations.RemoveAt(0);
            }
        }

        /// <summary>
        /// The last page appearances, oldest first.
        /// </summary>
        public static IReadOnlyList<NavigationRecord> GetNavigations()
        {
            using (_navigationsLock.EnterScope())
                return _navigations.ToArray();
        }

        private static double CurrentMemoryMb()
        {
            try
            {
                _process.Refresh();
                return _process.WorkingSet64 / (1024.0 * 1024.0);
            }
            catch
            {
                return GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            }
        }

        /// <summary>
        /// Pages still in memory that left the visual tree before the last full (gen2) GC.
        /// Pages that are kept on purpose (e.g. registered as singletons) also show up here.
        /// </summary>
        public static IReadOnlyList<string> GetLeakedPages()
        {
            int gen2 = GC.CollectionCount(2);
            var leaked = new List<string>();

            for (int i = _pages.Count - 1; i >= 0; i--)
            {
                var tracked = _pages[i];
                if (!tracked.Page.TryGetTarget(out var page))
                {
                    _pages.RemoveAt(i);
                    continue;
                }

                bool detached = page.Window == null && !page.IsLoaded;
                if (!detached)
                {
                    tracked.DetachedAtGen2 = -1;
                    continue;
                }

                if (tracked.DetachedAtGen2 < 0)
                    tracked.DetachedAtGen2 = gen2;
                else if (gen2 > tracked.DetachedAtGen2)
                    leaked.Add(tracked.Name);
            }

            return leaked;
        }

        /// <summary>
        /// Counts the visual elements under <paramref name="root"/> and the depth of its visual tree,
        /// skipping the overlay.
        /// </summary>
        public static (int Count, int Depth) MeasureVisualTree(IVisualTreeElement root)
        {
            int count = 0, maxDepth = 0;
            var stack = new Stack<(IVisualTreeElement Element, int Depth)>();
            stack.Push((root, 1));

            while (stack.Count > 0)
            {
                var (element, depth) = stack.Pop();
                count++;
                if (depth > maxDepth)
                    maxDepth = depth;

                foreach (var child in element.GetVisualChildren())
                    if (child is not PerformanceOverlayView)
                        stack.Push((child, depth + 1));
            }

            return (count, maxDepth);
        }
    }
}
