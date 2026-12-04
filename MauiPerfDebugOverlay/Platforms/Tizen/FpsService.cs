using MauiPerfDebugOverlay.Interfaces;
using Tizen.NUI;

namespace MauiPerfDebugOverlay.Platforms
{
    public class FpsService : IFpsService
    {
        private Animation? _anim;
        private long _lastTicks;
        public event Action<double>? OnFrameTimeCalculated;

        public void Start()
        {
            if (_anim != null)
                return;

            _lastTicks = 0;
            _anim = new Animation(1) { EndAction = Animation.EndActions.StopFinal };
            _anim.Finished += OnFinished;
            _anim.Play();
        }

        public void Stop()
        {
            if (_anim == null)
                return;

            _anim.Finished -= OnFinished;
            _anim.Stop();
            _anim.Dispose();
            _anim = null;
        }

        private void OnFinished(object? sender, EventArgs e)
        {
            long now = DateTime.UtcNow.Ticks;
            if (_lastTicks > 0)
            {
                double frameTimeMs = (now - _lastTicks) / (double)TimeSpan.TicksPerMillisecond;
                OnFrameTimeCalculated?.Invoke(frameTimeMs);
            }
            _lastTicks = now;
            _anim?.Play(); // loop
        }
    }
}
