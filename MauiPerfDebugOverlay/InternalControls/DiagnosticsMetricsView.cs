using MauiPerfDebugOverlay.Services;

namespace MauiPerfDebugOverlay.InternalControls
{
    public class DiagnosticsMetricsView : ContentView
    {
        internal readonly GraphicsView _graphicsView;

        public DiagnosticsMetricsView()
        {
            _graphicsView = new GraphicsView
            {
                HeightRequest = 200,
                WidthRequest = 800,
                VerticalOptions = LayoutOptions.Start
            };

            var metricsDrawable = new DiagnosticsMetricsDrawable();
            _graphicsView.Drawable = metricsDrawable;

            _graphicsView.StartInteraction += (s, e) =>
            {
                Tapped(e.Touches[0].X, e.Touches[0].Y);
            };

            Loaded += OnLoadedSubscribe;
            Unloaded += OnUnloadedUnsubscribe;

            Content = new ScrollView
            {
                Orientation = ScrollOrientation.Both,
                Content = _graphicsView
            };
        }

        // Metrics arrive from background threads, often many per second. Subscribe only while on
        // screen (the services are app-lifetime singletons, so a permanent subscription would keep
        // every page alive) and coalesce bursts into a single redraw on the UI thread.
        private int _refreshPending;

        private void OnLoadedSubscribe(object? sender, EventArgs e)
        {
            DiagnosticsListener.Instance.CollectionChanged -= Instance_CollectionChanged;
            DiagnosticsListener.Instance.CollectionChanged += Instance_CollectionChanged;
            Refresh();
        }

        private void OnUnloadedUnsubscribe(object? sender, EventArgs e)
        {
            DiagnosticsListener.Instance.CollectionChanged -= Instance_CollectionChanged;
        }

        private void Instance_CollectionChanged(string arg1, string? arg2, object? arg3)
        {
            if (Interlocked.Exchange(ref _refreshPending, 1) == 1)
                return;

            Dispatcher.Dispatch(() =>
            {
                Interlocked.Exchange(ref _refreshPending, 0);
                if (IsVisible)
                    Refresh();
            });
        }

        private void Tapped(float x, float y)
        {
            if (_graphicsView.Drawable is not DiagnosticsMetricsDrawable drawable)
                return;

            // Hit-test pe header
            var header = drawable.HitTestHeaderAI(x, y);
            if (header != null)
            {
                var metricsForHeader =
                    header == "Exception metrics"
                        ? DiagnosticsListener.Instance.GetAllExceptions()
                        : DiagnosticsListener.Instance.GetAll();

                _ = GeminiService.Instance.AskForMetrics(metricsForHeader);

                drawable.MarkHeaderLineAIClicked(header, _graphicsView); // feedback vizual

                return;
            }

            // Hit-test pe linie
            var lineKey = drawable.HitTestLineAI(x, y);
            if (lineKey != null)
            {
                var items = DiagnosticsListener.Instance.GetAll();
                var exceptions = DiagnosticsListener.Instance.GetAllExceptions();

                if (items.ContainsKey(lineKey))
                    _ = GeminiService.Instance.AskForSingleMetric(lineKey, items[lineKey]);
                else if (exceptions.ContainsKey(lineKey))
                    _ = GeminiService.Instance.AskForSingleMetric(lineKey, exceptions[lineKey]);

                drawable.MarkLineAIClicked(lineKey, _graphicsView); // feedback vizual
                return;
            }
        }

        /// <summary>
        /// Reîmprospătează datele și redesenează controlul
        /// </summary>
        public void Refresh()
        {
            if (_graphicsView.Drawable is DiagnosticsMetricsDrawable metricsDrawable)
            {
                var newHeight = ((metricsDrawable?.CountMetrics() ?? 0) + 3) * DiagnosticsMetricsDrawable.LineHeight;
                if (newHeight != _graphicsView.HeightRequest)
                    _graphicsView.HeightRequest = newHeight;

                _graphicsView.Invalidate();
            }
        }
    }
}
