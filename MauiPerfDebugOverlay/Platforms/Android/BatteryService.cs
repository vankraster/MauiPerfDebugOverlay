using Android.App;
using Android.Content;
using Android.OS;
using Application = Android.App.Application;




namespace MauiPerfDebugOverlay.Platforms
{
    public static class BatteryService
    {
        private static readonly BatteryManager _batteryManager;
        private static readonly IntentFilter _batteryFilter; 

        static BatteryService()
        { 
            _batteryManager = Application.Context.GetSystemService(Context.BatteryService) as BatteryManager;
            _batteryFilter = new IntentFilter(Intent.ActionBatteryChanged);
        }

        public static double GetBatteryMilliW() => GetBatteryInfo().MilliW;

        /// <summary>
        /// Power draw in mW (0 if the device does not report it), charge level in % (-1 if unknown),
        /// temperature in °C (NaN if unknown) and whether the device is charging.
        /// </summary>
        public static (double MilliW, int LevelPercent, double TemperatureC, bool IsCharging) GetBatteryInfo()
        {
            // Sticky broadcast: RegisterReceiver(null, ...) returns the last battery status without registering anything.
            var batteryStatus = Application.Context.RegisterReceiver(null, _batteryFilter);

            int voltage = batteryStatus?.GetIntExtra(BatteryManager.ExtraVoltage, -1) ?? -1; // mV
            int currentMicroA = _batteryManager?.GetIntProperty((int)BatteryProperty.CurrentNow) ?? int.MinValue; // µA

            // CURRENT_NOW is negative while discharging on many devices (positive on others),
            // and int.MinValue / 0 when unsupported. Report the magnitude of the power draw.
            double milliW = 0;
            if (voltage > 0 && currentMicroA != int.MinValue && currentMicroA != 0)
                milliW = (Math.Abs((double)currentMicroA) / 1000.0) * (voltage / 1000.0);

            int level = batteryStatus?.GetIntExtra(BatteryManager.ExtraLevel, -1) ?? -1;
            int scale = batteryStatus?.GetIntExtra(BatteryManager.ExtraScale, -1) ?? -1;
            int levelPercent = level >= 0 && scale > 0 ? (int)Math.Round(level * 100.0 / scale) : -1;

            int tenthsC = batteryStatus?.GetIntExtra(BatteryManager.ExtraTemperature, int.MinValue) ?? int.MinValue;
            double temperatureC = tenthsC != int.MinValue ? tenthsC / 10.0 : double.NaN;

            int status = batteryStatus?.GetIntExtra(BatteryManager.ExtraStatus, -1) ?? -1;
            bool charging = status == (int)BatteryStatus.Charging || status == (int)BatteryStatus.Full;

            return (milliW, levelPercent, temperatureC, charging);
        }
    }
}