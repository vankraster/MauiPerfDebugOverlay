using MauiPerfDebugOverlay.Interfaces;
using Microsoft.UI.Xaml.Media;

namespace MauiPerfDebugOverlay.Platforms
{
    public class FpsService : IFpsService
    {
        private TimeSpan _last;
        private bool _running;
        public event Action<double>? OnFrameTimeCalculated;

        public void Start()
        {
            if (_running)
                return;

            _running = true;
            _last = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }

        public void Stop()
        {
            if (!_running)
                return;

            _running = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object? sender, object e)
        {
            if (e is not RenderingEventArgs args)
                return;

            // Rendering can fire more than once for the same frame; ignore duplicates.
            if (args.RenderingTime == _last)
                return;

            if (_last != TimeSpan.Zero)
            {
                double frameTimeMs = (args.RenderingTime - _last).TotalMilliseconds;
                OnFrameTimeCalculated?.Invoke(frameTimeMs);
            }
            _last = args.RenderingTime;
        }
    }
}
