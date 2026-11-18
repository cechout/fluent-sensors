using System.ComponentModel;
using System.Runtime.CompilerServices;


namespace FluentSensors.Controls.SensorOrder
{
    // one row of SensorOrderControl: the sensor, its hardware and whether it can move a step
    public sealed class SensorOrderItem : INotifyPropertyChanged
    {
        // === constructor ===

        public SensorOrderItem(string sensorId, string name, string hardwareName)
        {
            SensorId = sensorId;
            Name = name;
            HardwareName = hardwareName;
        }


        // === properties ===

        public string SensorId { get; }
        public string Name { get; }
        public string HardwareName { get; }

        private bool _canMoveUp;
        public bool CanMoveUp
        {
            get => _canMoveUp;
            set
            {
                if (_canMoveUp == value) return;
                _canMoveUp = value;
                OnPropertyChanged();
            }
        }

        private bool _canMoveDown;
        public bool CanMoveDown
        {
            get => _canMoveDown;
            set
            {
                if (_canMoveDown == value) return;
                _canMoveDown = value;
                OnPropertyChanged();
            }
        }

        // the name a screen reader reads for the list item
        public override string ToString() => string.IsNullOrEmpty(HardwareName) ? Name : $"{Name}, {HardwareName}";


        // === property changed ===

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
