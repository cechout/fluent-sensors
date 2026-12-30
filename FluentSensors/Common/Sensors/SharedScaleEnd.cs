using System;
using System.Collections.Generic;
using System.Linq;

namespace FluentSensors.Common.Sensors
{
    // the one end of a Shared scale (see SensorScales): each member reports its value, the end is the largest of them,
    // rounded up for IsRoundedUp; one per group and surface, since a graph reports its window and a row its session
    public sealed class SharedScaleEnd
    {
        private static readonly Dictionary<string, SharedScaleEnd> Groups = new();

        private readonly string _key;
        private readonly bool _isRoundedUp;
        private readonly Dictionary<object, double> _values = new();

        private SharedScaleEnd(string key, bool isRoundedUp)
        {
            _key = key;
            _isRoundedUp = isRoundedUp;
        }

        // the group of a scale on one surface ("graphs", "rows"); on the ui thread only
        public static SharedScaleEnd For(string surface, SensorScale scale)
        {
            string key = surface + "|" + scale.GroupKey;
            if (!Groups.TryGetValue(key, out var group)) Groups[key] = group = new SharedScaleEnd(key, scale.IsRoundedUp);
            return group;
        }

        // NaN until a member reported
        public double End { get; private set; } = double.NaN;

        // another member moved the end
        public event EventHandler EndChanged;

        public void Report(object member, double value)
        {
            if (double.IsNaN(value)) return;
            Groups.TryAdd(_key, this); // back after every member had left
            _values[member] = value;
            Recalculate();
        }

        public void Leave(object member)
        {
            if (!_values.Remove(member)) return;
            if (_values.Count == 0) Groups.Remove(_key);
            Recalculate();
        }

        private void Recalculate()
        {
            double end = double.NaN;
            if (_values.Count > 0)
            {
                double largest = _values.Values.Max();
                end = _isRoundedUp ? SensorScales.RoundUpToPowerOfTwo(largest) : largest;
            }

            if (end.Equals(End)) return;
            End = end;
            EndChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
