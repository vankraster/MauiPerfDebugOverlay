using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace MauiPerfDebugOverlay.Services
{
    /// <summary>
    /// App-lifetime counters that must be collected from startup, before any overlay exists.
    /// </summary>
    internal static class RuntimeCounters
    {
        private static long _exceptionCount;
        private static string? _lastExceptionType;
        private static bool _initialized;

        /// <summary>
        /// Time <see cref="Extensions.PerformanceDebugOverlayExtensions.UsePerformanceDebugOverlay"/> ran,
        /// used as the startup reference when the process start time is not available.
        /// </summary>
        public static long InitTimestamp { get; private set; } = Stopwatch.GetTimestamp();

        public static long ExceptionCount => Interlocked.Read(ref _exceptionCount);

        public static string? LastExceptionType => Volatile.Read(ref _lastExceptionType);

        /// <summary>
        /// Called from UsePerformanceDebugOverlay, as early as possible in the app's life.
        /// </summary>
        public static void Initialize(bool countExceptions)
        {
            if (_initialized)
                return;

            _initialized = true;
            InitTimestamp = Stopwatch.GetTimestamp();

            if (countExceptions)
                AppDomain.CurrentDomain.FirstChanceException += OnFirstChanceException;
        }

        // Runs for every thrown exception on any thread: it must stay cheap and must never throw.
        private static void OnFirstChanceException(object? sender, FirstChanceExceptionEventArgs e)
        {
            Interlocked.Increment(ref _exceptionCount);
            Volatile.Write(ref _lastExceptionType, e.Exception.GetType().Name);
        }

        /// <summary>
        /// Elapsed time since the process started, or since the library was initialized if the
        /// platform does not expose the process start time.
        /// </summary>
        public static TimeSpan ElapsedSinceStart()
        {
            try
            {
                var start = Process.GetCurrentProcess().StartTime;
                var elapsed = DateTime.Now - start;
                if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(1))
                    return elapsed;
            }
            catch
            {
                // Not supported on every platform.
            }

            return Stopwatch.GetElapsedTime(InitTimestamp);
        }
    }
}
