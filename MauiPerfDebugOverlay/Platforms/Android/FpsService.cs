using Android.Views;
using MauiPerfDebugOverlay.Interfaces;

namespace MauiPerfDebugOverlay.Platforms
{
    public class FpsService : Java.Lang.Object, IFpsService, Choreographer.IFrameCallback
    {
        private long _lastFrameTimeNanos;
        private bool _running;
        public event Action<double>? OnFrameTimeCalculated;

        public void Start()
        {
            // Posting twice would deliver two callbacks per frame (frame time ≈ 0, FPS → huge).
            if (_running)
                return;

            _running = true;
            _lastFrameTimeNanos = 0;
            Choreographer.Instance!.PostFrameCallback(this);
        }

        public void Stop()
        {
            _running = false;
            Choreographer.Instance!.RemoveFrameCallback(this);
        }

        public void DoFrame(long frameTimeNanos)
        {
            if (!_running)
                return;

            if (_lastFrameTimeNanos > 0)
            {
                double frameTimeMs = (frameTimeNanos - _lastFrameTimeNanos) / 1_000_000.0;
                OnFrameTimeCalculated?.Invoke(frameTimeMs);
            }
            _lastFrameTimeNanos = frameTimeNanos;
            Choreographer.Instance!.PostFrameCallback(this);
        }
    }
}
