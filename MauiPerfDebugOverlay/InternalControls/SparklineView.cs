using MauiPerfDebugOverlay.Models;

namespace MauiPerfDebugOverlay.InternalControls
{
    /// <summary>
    /// A small line chart of one metric over the sampler history, with its min and max.
    /// </summary>
    internal sealed class SparklineView : GraphicsView
    {
        private readonly SparklineDrawable _drawable;
        private readonly Func<PerformanceSnapshot, double?> _selector;

        public SparklineView(string title, string format, Func<PerformanceSnapshot, double?> selector)
        {
            _selector = selector;
            _drawable = new SparklineDrawable(title, format);
            Drawable = _drawable;
            HeightRequest = 30;
            WidthRequest = 220;
            HorizontalOptions = LayoutOptions.Start;
            BackgroundColor = Colors.Transparent;
            Margin = new Thickness(0, 2);
        }

        public void Update(IReadOnlyList<PerformanceSnapshot> history)
        {
            _drawable.Values = history.Select(_selector).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            Invalidate();
        }

        private sealed class SparklineDrawable(string title, string format) : IDrawable
        {
            public double[] Values { get; set; } = [];

            public void Draw(ICanvas canvas, RectF rect)
            {
                const float textWidth = 70;
                var chart = new RectF(rect.X, rect.Y + 1, rect.Width - textWidth - 4, rect.Height - 2);

                canvas.FillColor = Color.FromArgb("#22FFFFFF");
                canvas.FillRectangle(chart);

                canvas.FontSize = 9;
                canvas.FontColor = Colors.Gray;

                if (Values.Length < 2)
                {
                    canvas.DrawString($"{title}: collecting…", rect.Right - textWidth, rect.Y, textWidth, rect.Height,
                                      HorizontalAlignment.Left, VerticalAlignment.Center);
                    return;
                }

                double min = Values.Min(), max = Values.Max();
                double range = max - min;
                if (range < 1e-9) range = 1; // flat line in the middle

                // The newest value sits at the right edge; the x step assumes a full history.
                float step = chart.Width / (Services.MetricsSampler.HistorySize - 1);
                float x = chart.Right - (Values.Length - 1) * step;

                var path = new PathF();
                for (int i = 0; i < Values.Length; i++, x += step)
                {
                    float y = chart.Bottom - (float)((Values[i] - min) / range) * chart.Height;
                    if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
                }

                canvas.StrokeColor = Color.FromArgb("#7CBF8E");
                canvas.StrokeSize = 1.5f;
                canvas.DrawPath(path);

                canvas.DrawString($"{title} {Values[^1].ToString(format)}\nmin {min.ToString(format)} max {max.ToString(format)}",
                                  rect.Right - textWidth, rect.Y, textWidth, rect.Height,
                                  HorizontalAlignment.Left, VerticalAlignment.Center);
            }
        }
    }
}
