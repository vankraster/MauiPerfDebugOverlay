using MauiPerfDebugOverlay.Controls;
using MauiPerfDebugOverlay.Extensions;
using Microsoft.Maui.Layouts;

namespace MauiPerfDebugOverlay.Services
{
    public class PerformanceOverlayManager
    {
        private static PerformanceOverlayManager? _instance;

        public static PerformanceOverlayManager Instance =>
            _instance ??= new PerformanceOverlayManager();

        private PerformanceOverlayManager() { }

        private Application? _app;

        /// <summary>
        /// True between <see cref="Enable"/> and <see cref="Disable"/>.
        /// </summary>
        public bool IsEnabled => _app != null;

        /// <summary>
        /// Raised when the overlay is disabled; live overlays remove themselves from their page.
        /// </summary>
        internal event Action? Disabled;

        /// <summary>
        /// Enables the overlay globally: it is injected into every ContentPage as it appears.
        /// Call it once, after the Application exists (e.g. in the App constructor). Repeated calls are ignored.
        /// </summary>
        public void Enable()
        {
            if (_app != null)
                return;

            _app = Application.Current
                ?? throw new InvalidOperationException("PerformanceOverlayManager.Enable() must be called after the MAUI Application is created (e.g. in the App constructor).");

            _app.PageAppearing += OnPageAppearing;

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.CheckForUpdates)
                _ = VersionChecker.CheckForUpdatesAsync();
        }

        /// <summary>
        /// Stops injecting the overlay and removes it from the pages that have it.
        /// <see cref="Enable"/> can be called again later.
        /// </summary>
        public void Disable()
        {
            if (_app == null)
                return;

            _app.PageAppearing -= OnPageAppearing;
            _app = null;
            Disabled?.Invoke();
        }

        private void OnPageAppearing(object? sender, Page page)
        {
            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ShowPageInfo)
                PageTracker.OnPageAppearing(page);

            if (page is not ContentPage contentPage || contentPage.Content == null || !ShouldAttach(page))
                return;

            // The overlay floats over the page content, so the content must sit in an AbsoluteLayout.
            AbsoluteLayout abs;
            if (contentPage.Content is AbsoluteLayout existingLayout)
            {
                abs = existingLayout;
            }
            else
            {
                abs = new AbsoluteLayout();

                var originalContent = contentPage.Content;
                contentPage.Content = null; // detach before re-parenting
                AbsoluteLayout.SetLayoutFlags(originalContent, AbsoluteLayoutFlags.All);
                AbsoluteLayout.SetLayoutBounds(originalContent, new Rect(0, 0, 1, 1));
                abs.Children.Add(originalContent);

                contentPage.Content = abs;
            }

            if (!abs.Children.OfType<PerformanceOverlayView>().Any())
            {
                // The overlay starts and stops its own sampling on Loaded/Unloaded.
                var overlay = new PerformanceOverlayView();
                AbsoluteLayout.SetLayoutFlags(overlay, AbsoluteLayoutFlags.None);
                AbsoluteLayout.SetLayoutBounds(overlay, new Rect(0, 0, AbsoluteLayout.AutoSize, AbsoluteLayout.AutoSize));
                abs.Children.Add(overlay);
            }
        }

        private static bool ShouldAttach(Page page)
        {
            // Popups (e.g. CommunityToolkit.Maui's PopupPage) size themselves around their content;
            // wrapping that content in a full-screen AbsoluteLayout breaks them.
            if (page.GetType().Name.Contains("Popup", StringComparison.OrdinalIgnoreCase))
                return false;

            return PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.AttachToPage?.Invoke(page) ?? true;
        }


        #region Data API

        /// <summary>
        /// The latest sample, or null before the first one. Samples are taken once per second while an overlay
        /// is on screen (also while hidden with <see cref="Hide"/>), not after <see cref="Disable"/>.
        /// </summary>
        public Models.PerformanceSnapshot? CurrentSnapshot => MetricsSampler.Instance.Last;

        /// <summary>
        /// The samples of the last 2 minutes, oldest first.
        /// </summary>
        public IReadOnlyList<Models.PerformanceSnapshot> GetHistory() => MetricsSampler.Instance.GetHistory();

        /// <summary>
        /// The last page appearances (requires ShowPageInfo), oldest first.
        /// </summary>
        public IReadOnlyList<Models.NavigationRecord> GetNavigationHistory() => PageTracker.GetNavigations();

        /// <summary>
        /// A plain-text report (device, current values, 2-minute trend, navigation history), e.g. to attach to a bug report.
        /// The overlay's 📋 button copies the same report to the clipboard.
        /// </summary>
        public string GetReport() => PerformanceReport.Build();

        /// <summary>
        /// Raised on the UI thread after each sample. Unsubscribe when done: the manager lives as long as the app.
        /// </summary>
        public event Action<Models.PerformanceSnapshot>? SnapshotUpdated
        {
            add => MetricsSampler.Instance.SnapshotUpdated += value;
            remove => MetricsSampler.Instance.SnapshotUpdated -= value;
        }

        #endregion

        public event Action<bool>? VisibilityChanged;
        public static bool LastVisibilityState = true;

        /// <summary>
        /// Hides every overlay without stopping injection (see <see cref="Disable"/> to remove it).
        /// </summary>
        public void Hide()
        {
            LastVisibilityState = false;
            VisibilityChanged?.Invoke(false);
        }

        public void Show()
        {
            LastVisibilityState = true;
            VisibilityChanged?.Invoke(true);
        }
    }
}
