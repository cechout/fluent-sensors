using System;
using System.Collections.Generic;
using System.Linq;

using FluentSensors.Core.Lhm;

namespace FluentSensors.Common.Sensors
{
    // the logical end of the range of a sensor, where its data gives one: 100 for a percentage, the whole of a used
    // amount from the sensors beside it; the level bars of the sensors page end there, before any y-axis
    public static class SensorLogicalMax
    {
        // a percentage ends at 100 whatever it reads
        public static bool IsPercentage(string sensorType) => SensorUnitFormatter.GetRawUnit(sensorType) == "%";

        // the whole of "<x> Used", read live: "<x> Total" of the same hardware, else "<x> Used" plus "<x> Free" or
        // "<x> Available" (Memory Used and Memory Available); null when there is none (NVIDIA reports no D3D shared
        // total), or not yet, LHM can add a sensor later
        public static Func<double?> FindWhole(LhmSensorEntry used, IEnumerable<LhmSensorEntry> siblings)
        {
            const string usedSuffix = " Used";
            if (used == null || siblings == null || !used.Name.EndsWith(usedSuffix, StringComparison.Ordinal)) return null;

            string stem = used.Name[..^usedSuffix.Length];
            var sameUnit = siblings.Where(s => s != used && s.SensorType == used.SensorType).ToList();

            var total = sameUnit.FirstOrDefault(s => s.Name == stem + " Total");
            if (total != null) return () => total.Value > 0 ? total.Value : null;

            var rest = sameUnit.FirstOrDefault(s => s.Name == stem + " Free" || s.Name == stem + " Available");
            if (rest != null) return () => used.Value + rest.Value is double whole && whole > 0 ? whole : null;

            return null;
        }
    }
}
