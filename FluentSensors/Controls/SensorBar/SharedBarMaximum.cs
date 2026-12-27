using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using FluentSensors.Controls.SensorGraph;


namespace FluentSensors.Controls.SensorBar
{
    // one end for bars that belong together and have no ceiling of their own (data read and written): the next power
    // of two above the larger value, in the raw unit of the sensors (1, 2, 4, 8 GB), so both bars read against the same
    // round number
    public sealed class SharedBarMaximum : INotifyPropertyChanged
    {
        private const double Floor = 1;

        private readonly SensorGraphViewModel[] _sources;

        public SharedBarMaximum(int count)
        {
            _sources = new SensorGraphViewModel[count];
        }

        private double _maximum = Floor;
        public double Maximum
        {
            get => _maximum;
            private set
            {
                if (_maximum == value) return;
                _maximum = value;
                OnPropertyChanged();
            }
        }

        public void Track(int index, SensorGraphViewModel source)
        {
            if (_sources[index] != null) _sources[index].PropertyChanged -= OnSourcePropertyChanged;
            _sources[index] = source;
            if (source != null) source.PropertyChanged += OnSourcePropertyChanged;
            Recalculate();
        }

        private void OnSourcePropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SensorGraphViewModel.CurrentRaw)) Recalculate();
        }

        private void Recalculate()
        {
            double largest = 0;
            foreach (var source in _sources)
            {
                if (source != null && !double.IsNaN(source.CurrentRaw)) largest = Math.Max(largest, source.CurrentRaw);
            }

            Maximum = largest <= Floor ? Floor : Math.Pow(2, Math.Ceiling(Math.Log2(largest)));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
