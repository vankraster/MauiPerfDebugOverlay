using MauiPerfDebugOverlay.Extensions;
using MauiPerfDebugOverlay.Services;

namespace MauiPerfDebugOverlay.InternalControls
{
    public class AIViewControl : ContentView
    {
        internal readonly GraphicsView _graphicsView;
        internal readonly Label _label;
        //internal readonly AIDrawable _aiDrawable;
        public AIViewControl()
        {
            _graphicsView = new GraphicsView
            {
                HeightRequest = 180,
                WidthRequest = 800,
                VerticalOptions = LayoutOptions.Start,
            };

            _graphicsView.StartInteraction += (s, e) =>
            {
                Tapped(e.Touches[0].X, e.Touches[0].Y);
            };
            //_aiDrawable = new AIDrawable();
            //_graphicsView.Drawable = _aiDrawable;

            _label = new Label
            {
                TextColor = Colors.White,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                Text = "⚡ To enable AI Analyzer, please add your Gemini API Key.\n" +
                        "\n" +
                        "1. Open MauiProgram.cs and set it in:\n" +
                        "   .UsePerformanceDebugOverlay(new Models.PerformanceOverlayOptions { GeminiAPIKey: \"your_key_here\" .....)\n" +
                        "\n" +
                        "2. You can generate a free API key here:\n" +
                        "   https://aistudio.google.com/apikey\n" +
                        "\n" +
                        "💡 Once set, this tab gets an \"Analyze current performance\" button,\n" +
                        "   and [Ask AI] buttons appear in the Diagnostics, Network and Tree tabs."
            };

            Loaded += (_, _) =>
            {
                GeminiService.Instance.ResponseChanged -= Instance_ResponseChanged;
                GeminiService.Instance.ResponseChanged += Instance_ResponseChanged;

                // Show an answer that arrived while this view was not on screen.
                if (!string.IsNullOrEmpty(GeminiService.Instance.LastAnalyzerResponse))
                    _label.Text = GeminiService.Instance.LastAnalyzerResponse;
            };
            Unloaded += (_, _) => GeminiService.Instance.ResponseChanged -= Instance_ResponseChanged;
            var analyzeButton = new Button
            {
                Text = "Analyze current performance",
                FontSize = 12,
                Padding = new Thickness(8, 4),
                HorizontalOptions = LayoutOptions.Start,
                // Without a key the label explains how to add one.
                IsVisible = PerformanceDebugOverlayExtensions.PerformanceOverlayOptions.ViewTabAI
            };
            analyzeButton.Clicked += (_, _) => _ = GeminiService.Instance.AskForPerformanceReport(PerformanceReport.Build());

            var scroll = new ScrollView
            {
                Orientation = ScrollOrientation.Both,
                Content = _label // _graphicsView
            };

            var grid = new Grid
            {
                RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
                RowSpacing = 6
            };
            grid.Add(analyzeButton, 0, 0);
            grid.Add(scroll, 0, 1);
            Content = grid;
        }

        // Raised from a background thread once the HTTP call completes.
        private void Instance_ResponseChanged(string obj) =>
            Dispatcher.Dispatch(() => _label.Text = obj);

        public void Tapped(float x, float y)
        {
            if (_graphicsView.Drawable is TreeDrawable drawable)
            {
                var clickedNode = drawable.HitTest(x, y);
                if (clickedNode != null)
                {

                    _graphicsView.Invalidate();
                }
            }
        }
    }
}
