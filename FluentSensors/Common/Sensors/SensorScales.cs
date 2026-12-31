using System;
using System.Linq;

using FluentSensors.Core.Lhm;
using FluentSensors.Core.StaticInfo;

namespace FluentSensors.Common.Sensors
{
    public enum SensorScaleKind
    {
        Fixed, // a set end (100 for a percentage); a graph starts there and can be scaled by hand
        Whole, // the whole the value is a part of, read from other sensors; a graph is held there
        Shared // one end for sensors that belong together, set by the larger of them
    }

    // where the range of a sensor ends:
    // - Fixed and Whole: End, null while the sensors it is read from are not there (yet)
    // - Shared: the sensors of one GroupKey; IsRoundedUp ends at the next power of two above the larger current value
    //   (the data counters, as their bars), else at the larger peak
    public sealed class SensorScale
    {
        public SensorScaleKind Kind { get; init; }
        public Func<double?> End { get; init; }
        public string GroupKey { get; init; }
        public bool IsRoundedUp { get; init; }
    }

    // the one place that says where the range of a sensor ends, for the graphs page and the level bars of the sensors
    // page alike; null leaves the sensor its own y-axis
    public static class SensorScales
    {
        private const double MemoryRoundingStep = 4; // the physical memory total, up to the next 4 GB (32 instead of 31.7)

        public static SensorScale Find(string sensorId)
        {
            foreach (var hardware in LhmHardwareTreeService.Instance.HardwareGroups)
            {
                var entry = hardware.Sensors.FirstOrDefault(s => s.Id == sensorId);
                if (entry != null) return Find(entry, hardware);
            }
            return null;
        }

        // decided by the sensor itself; the sensors a whole is read from are looked up on every read, LHM can add
        // them later
        public static SensorScale Find(LhmSensorEntry entry, LhmHardwareInstance hardware)
        {
            if (entry == null || hardware == null) return null;

            // a percentage ends at 100 whatever it reads, the RSSI hangs down to -100 dBm
            if (SensorUnitFormatter.GetRawUnit(entry.SensorType) == "%") return Fixed(100);
            if (entry.SensorType == "Signal") return Fixed(-100);

            switch (entry.Name)
            {
                // the memory of a gpu, used and free alike: the driver total, else the D3D one (AMD through D3D only)
                case "GPU Memory Used":
                case "GPU Memory Free":
                case "D3D Dedicated Memory Used":
                case "D3D Dedicated Memory Free":
                    return Whole(() => Read(hardware, "GPU Memory Total") ?? Read(hardware, "D3D Dedicated Memory Total"));

                // system memory lent to the gpu; NVIDIA reports no D3D total, the DXGI size stands in
                case "D3D Shared Memory Used":
                case "D3D Shared Memory Free":
                    return Whole(() => Read(hardware, "D3D Shared Memory Total") ?? ReadDxgiSharedMemory(hardware, entry.SensorType));

                // the whole physical drive, not the volumes it was summed over (Daniel)
                case "Used Space (Bytes)":
                case "Free Space":
                    return Whole(() => Read(hardware, "Total Space"));

                // the remaining charge against the full charge, and that against what the battery was built for
                case "Remaining Capacity":
                    return Whole(() => Read(hardware, "Fully-Charged Capacity"));
                case "Fully-Charged Capacity":
                    return Whole(() => Read(hardware, "Designed Capacity"));

                case MemorySensorNames.UsedVirtual:
                case MemorySensorNames.AvailableVirtual:
                    return Whole(() => ReadSum(hardware, MemorySensorNames.UsedVirtual, MemorySensorNames.AvailableVirtual));

                // what the link can carry, both ways on one end
                case "Receive Link Rate":
                case "Transmit Link Rate":
                    return Shared(hardware.HardwareName + "/link rate", isRoundedUp: false);

                // what goes through it, both ways on one end too
                case "Upload Speed":
                case "Download Speed":
                    return Shared(hardware.HardwareName + "/speed", isRoundedUp: false);

                case "Data Uploaded":
                case "Data Downloaded":
                case "Data Read":
                case "Data Written":
                    return Shared(hardware.HardwareName + "/data", isRoundedUp: true);
            }

            // the physical memory and its composition from the Windows source (In Use, Modified, Standby, Free)
            if (hardware.Sensors.Any(s => s.Name == MemorySensorNames.UsedPhysical) && entry.SensorType == "Data")
            {
                return Whole(() => ReadSum(hardware, MemorySensorNames.UsedPhysical, MemorySensorNames.AvailablePhysical) is double total
                    ? Math.Ceiling(total / MemoryRoundingStep) * MemoryRoundingStep
                    : null);
            }

            // whatever else reports "<x> Used" beside "<x> Total"
            const string usedSuffix = " Used";
            if (entry.Name.EndsWith(usedSuffix, StringComparison.Ordinal))
            {
                string totalName = entry.Name[..^usedSuffix.Length] + " Total";
                if (hardware.Sensors.Any(s => s.Name == totalName)) return Whole(() => Read(hardware, totalName));
            }

            return null;
        }

        // the end of bars without a ceiling of their own: the next power of two above the larger value, at least 1
        // (1, 2, 4, 8 GB), so they read against one round number
        public static double RoundUpToPowerOfTwo(double largest) =>
            largest <= 1 ? 1 : Math.Pow(2, Math.Ceiling(Math.Log2(largest)));


        // === private helpers ===

        private static SensorScale Fixed(double end) => new() { Kind = SensorScaleKind.Fixed, End = () => end };
        private static SensorScale Whole(Func<double?> end) => new() { Kind = SensorScaleKind.Whole, End = end };
        private static SensorScale Shared(string groupKey, bool isRoundedUp) =>
            new() { Kind = SensorScaleKind.Shared, GroupKey = groupKey, IsRoundedUp = isRoundedUp };

        // a positive reading of the hardware, null without one
        private static double? Read(LhmHardwareInstance hardware, string name) =>
            hardware.Sensors.FirstOrDefault(s => s.Name == name)?.Value is double value && value > 0 ? value : null;

        private static double? ReadSum(LhmHardwareInstance hardware, string first, string second)
        {
            var a = hardware.Sensors.FirstOrDefault(s => s.Name == first);
            var b = hardware.Sensors.FirstOrDefault(s => s.Name == second);
            return a != null && b != null && a.Value + b.Value > 0 ? a.Value + b.Value : null;
        }

        // the shared system memory DXGI gives the gpu, in the unit of the sensor (MB up to LHM 0.9.6, GB after it)
        private static double? ReadDxgiSharedMemory(LhmHardwareInstance hardware, string sensorType)
        {
            var gpu = HardwareNameMatcher.FindBestMatch(hardware.HardwareName, WinStaticInfoService.Instance.Gpus, g => g.Name);
            if (gpu == null || gpu.SharedSystemMemoryBytes == 0) return null;

            double megabytes = gpu.SharedSystemMemoryBytes / 1_048_576.0;
            return sensorType == "Data" ? megabytes / 1024.0 : megabytes;
        }
    }
}
