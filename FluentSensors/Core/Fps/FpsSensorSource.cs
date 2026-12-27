using System;
using System.Collections.Generic;

using FluentSensors.Common.Sensors;


namespace FluentSensors.Core.Fps
{
    // the frame rate sensors:
    // three readings of the one process the app measures, merged into the payload of every tick beside the Windows
    // sensors, so every surface shows them like any other sensor; their own hardware, there while the switch is on
    //
    // which process is one choice for the whole app (PickedExeName), so a widget keeps showing the frame rate of
    // whatever game runs
    public sealed class FpsSensorSource
    {
        // === fields ===

        // the hardware and sensor names, english and never translated, like an LHM name
        public const string HardwareName = "Frame Rate";
        public const string HardwareType = "FrameRate";

        private const string IdRoot = SensorSourceMarker.WindowsIdRoot + "fps";

        // frames arrive in batches about once a second, so a shorter stretch is empty between two of them
        private const double MinWindowMs = 1000;

        private readonly object _measuredLock = new();


        // === singleton instance ===

        public static FpsSensorSource Instance { get; } = new FpsSensorSource();


        // === constructor ===

        private FpsSensorSource() { }


        // === public api ===

        // raised on the polling thread when the measured process changes
        public event Action MeasuredChanged;

        // the engine settings switch; PresentMon runs while it is on
        private volatile bool _isEnabled;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled == value) return;
                _isEnabled = value;
                FpsCaptureService.Instance.SetSensorEnabled(value);
                if (!value) SetMeasured(null);
            }
        }

        // the exe the user picked, empty for automatic
        private volatile string _pickedExeName = "";
        public string PickedExeName
        {
            get => _pickedExeName;
            set => _pickedExeName = value ?? "";
        }

        // the exe the readings belong to, null while nothing is measured
        private string _measuredExeName;
        public string MeasuredExeName
        {
            get { lock (_measuredLock) return _measuredExeName; }
        }

        // the readings of one tick over the poll interval, empty while switched off; while the process presents
        // nothing the values are 0, so the rows, picks and graphs of the sensors keep their place
        public IReadOnlyList<WinSensorReading> GetReadings(double intervalMs)
        {
            if (!_isEnabled) return Array.Empty<WinSensorReading>();

            var stats = FpsCaptureService.Instance.GetMeasured(_pickedExeName, Math.Max(intervalMs, MinWindowMs), out string exeName);
            SetMeasured(stats != null ? exeName : null);

            var values = stats ?? default;
            return new[]
            {
                new WinSensorReading($"{IdRoot}/framerate/0", "Framerate", HardwareName, HardwareType, "FrameRate",
                    values.Fps, IsOwnHardware: true),
                new WinSensorReading($"{IdRoot}/framerate/1", "Framerate 1% Low", HardwareName, HardwareType, "FrameRate",
                    values.OnePercentLowFps, IsOwnHardware: true),
                new WinSensorReading($"{IdRoot}/frametime/0", "Frametime Max", HardwareName, HardwareType, "FrameTime",
                    values.FrametimeMaxMs, IsOwnHardware: true),
            };
        }


        // === private helpers ===

        private void SetMeasured(string exeName)
        {
            lock (_measuredLock)
            {
                if (string.Equals(_measuredExeName, exeName, StringComparison.OrdinalIgnoreCase)) return;
                _measuredExeName = exeName;
            }

            MeasuredChanged?.Invoke();
        }
    }
}
