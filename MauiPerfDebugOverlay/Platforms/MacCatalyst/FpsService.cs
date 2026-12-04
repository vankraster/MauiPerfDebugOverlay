using CoreAnimation;
using Foundation;
using MauiPerfDebugOverlay.Interfaces;

namespace MauiPerfDebugOverlay.Platforms
{
    public class FpsService : IFpsService
    {
        private CADisplayLink? _displayLink;
        private double _lastTimestamp;
        public event Action<double>? OnFrameTimeCalculated;

        public void Start()
        {
            // A second display link would leak the first one, which keeps firing forever.
            if (_displayLink != null)
                return;

            _lastTimestamp = 0;
            _displayLink = CADisplayLink.Create(OnFrame);
            _displayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
        }

        public void Stop()
        {
            _displayLink?.Invalidate();
            _displayLink = null;
        }

        private void OnFrame()
        {
            var link = _displayLink;
            if (link == null)
                return;

            if (_lastTimestamp > 0)
            {
                double frameTimeMs = (link.Timestamp - _lastTimestamp) * 1000.0;
                OnFrameTimeCalculated?.Invoke(frameTimeMs);
            }
            _lastTimestamp = link.Timestamp;
        }
    }
}
