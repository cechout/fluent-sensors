using System.ComponentModel;
using System.Runtime.CompilerServices;

using FluentSensors.Controls.SensorGraph;


namespace FluentSensors.Features.Performance.Win
{
    // the frame rate:
    // a data holder, WinFrameRatePerformanceViewModel parses its sensors; the measured process and its facts come from
    // FpsTargetViewModel, one for the whole app
    public class WinFrameRateInstanceViewModel : INotifyPropertyChanged
    {
        // === constructor ===

        public WinFrameRateInstanceViewModel(string hardwareName)
        {
            HardwareName = hardwareName;
        }


        // === bindable properties ===

        public string HardwareName { get; }

        private SensorGraphViewModel _framerate;
        public SensorGraphViewModel Framerate
        {
            get => _framerate;
            set { _framerate = value; OnPropertyChanged(); }
        }

        private SensorGraphViewModel _onePercentLow;
        public SensorGraphViewModel OnePercentLow
        {
            get => _onePercentLow;
            set { _onePercentLow = value; OnPropertyChanged(); }
        }

        private SensorGraphViewModel _frametimeMax;
        public SensorGraphViewModel FrametimeMax
        {
            get => _frametimeMax;
            set { _frametimeMax = value; OnPropertyChanged(); }
        }


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
