namespace MauiPerfDebugOverlay.Models
{
    /// <summary>
    /// Limits that color the overlay values: below Warning is green, between Warning and Danger is yellow,
    /// past Danger is red. For FPS values (where higher is better) the value turns yellow under Warning and red under Danger.
    /// The defaults suit phones; raise the memory and thread limits for tablets and desktop.
    /// They also drive the overall score.
    /// </summary>
    public class PerformanceThresholds
    {
        // Frame
        public double FpsWarning { get; set; } = 50;
        public double FpsDanger { get; set; } = 30;
        public double FrameTimeWarningMs { get; set; } = 17;
        public double FrameTimeDangerMs { get; set; } = 33;
        public double JankWarningPercent { get; set; } = 5;
        public double JankDangerPercent { get; set; } = 15;
        public double LowFpsWarning { get; set; } = 40;
        public double LowFpsDanger { get; set; } = 20;

        // CPU / threads
        public double CpuWarningPercent { get; set; } = 30;
        public double CpuDangerPercent { get; set; } = 60;
        public double ThreadsWarning { get; set; } = 50;
        public double ThreadsDanger { get; set; } = 100;
        public double ThreadPoolQueueWarning { get; set; } = 10;
        public double ThreadPoolQueueDanger { get; set; } = 100;
        public double LockContentionWarningPerSec { get; set; } = 5;
        public double LockContentionDangerPerSec { get; set; } = 50;

        // Memory / GC
        public double MemoryWarningMb { get; set; } = 260;
        public double MemoryDangerMb { get; set; } = 400;
        public double NativeHeapWarningMb { get; set; } = 100;
        public double NativeHeapDangerMb { get; set; } = 200;
        public double AllocWarningMbPerSec { get; set; } = 5;
        public double AllocDangerMbPerSec { get; set; } = 10;
        public double GcPauseWarningPercent { get; set; } = 1;
        public double GcPauseDangerPercent { get; set; } = 5;
        public double FragmentationWarningPercent { get; set; } = 20;
        public double FragmentationDangerPercent { get; set; } = 40;

        // Exceptions / JIT
        public double ExceptionsWarningPerSec { get; set; } = 1;
        public double ExceptionsDangerPerSec { get; set; } = 5;
        public double JitWarningPerSec { get; set; } = 50;
        public double JitDangerPerSec { get; set; } = 200;

        // Battery (Android)
        public double BatteryWarningMilliW { get; set; } = 100;
        public double BatteryDangerMilliW { get; set; } = 500;
        public double BatteryTemperatureWarningC { get; set; } = 40;
        public double BatteryTemperatureDangerC { get; set; } = 45;

        // Network
        public double NetworkWarningMs { get; set; } = 500;
        public double NetworkDangerMs { get; set; } = 1500;

        // Page
        public double StartupWarningSeconds { get; set; } = 2;
        public double StartupDangerSeconds { get; set; } = 4;
        public double PageLoadWarningMs { get; set; } = 400;
        public double PageLoadDangerMs { get; set; } = 1000;
        public double ElementsWarning { get; set; } = 500;
        public double ElementsDanger { get; set; } = 1000;
        public double TreeDepthWarning { get; set; } = 20;
        public double TreeDepthDanger { get; set; } = 30;
    }
}
