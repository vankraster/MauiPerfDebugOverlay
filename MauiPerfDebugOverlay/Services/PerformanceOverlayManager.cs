using MauiPerfDebugOverlay.Controls;
using Microsoft.Maui.Layouts;
using MauiPerfDebugOverlay.Extensions;

namespace MauiPerfDebugOverlay.Services
{
    public class PerformanceOverlayManager
    {
        private static PerformanceOverlayManager? _instance;
        private PerformanceOverlayView? _overlay;

        public static PerformanceOverlayManager Instance =>
            _instance ??= new PerformanceOverlayManager();

        private PerformanceOverlayManager() { }

        /// <summary>
        /// Activează overlay-ul global.
        /// Trebuie apelat o singură dată în MauiProgram.cs
        /// </summary>
        public void Enable()
        {
            if (_enabled)
                return;

            var app = Application.Current
                ?? throw new InvalidOperationException("PerformanceOverlayManager.Enable() must be called after the MAUI Application is created (e.g. in the App constructor).");

            app.PageAppearing += OnPageAppearing;
            _enabled = true;

            if (PerformanceDebugOverlayExtensions.PerformanceOverlayOptions?.CheckForUpdates ?? true)
                _ = VersionChecker.CheckForUpdatesAsync();
        }

        private bool _enabled;

        private void OnPageAppearing(object? sender, Page page)
        {
            if (page is not ContentPage contentPage || contentPage.Content == null)
                return;

            // Dacă contentul nu e AbsoluteLayout, împachetează-l
            AbsoluteLayout abs;
            if (contentPage.Content is AbsoluteLayout existingLayout)
            {
                abs = existingLayout;
            }
            else
            {
                abs = new AbsoluteLayout();

                var originalContent = contentPage.Content;
                contentPage.Content = null; // eliminăm temporar
                AbsoluteLayout.SetLayoutFlags(originalContent, AbsoluteLayoutFlags.All);
                AbsoluteLayout.SetLayoutBounds(originalContent, new Rect(0, 0, 1, 1));
                abs.Children.Add(originalContent);

                contentPage.Content = abs;
            }

            // Verifică dacă overlay-ul există deja pe pagină
            if (!abs.Children.OfType<PerformanceOverlayView>().Any())
            {
                var overlay = new PerformanceOverlayView();
                AbsoluteLayout.SetLayoutFlags(overlay, AbsoluteLayoutFlags.None);
                AbsoluteLayout.SetLayoutBounds(overlay, new Rect(0, 0, AbsoluteLayout.AutoSize, AbsoluteLayout.AutoSize));
                abs.Children.Add(overlay);
                overlay.Start();
            }
        }






        public event Action<bool>? VisibilityChanged;
        public static bool LastVisibilityState = true;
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
