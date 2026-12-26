using System;
using System.ComponentModel;

using FluentSensors.Controls.SensorRow;


namespace FluentSensors.Features.CsvLogging
{
    // one process in the fps processes window: a process that presents frames, or one picked earlier that is not
    // running; picked by exe name, so a restarted game stays picked
    public class FpsProcessItem
    {
        public string ExeName { get; }

        // drawn straight to the screen (full screen, independent flip), not composed by the desktop window manager;
        // what makes a game in the window
        public bool IsGame { get; }

        // the row in the look of the sensors list: the exe name, the rate in the unit column
        public SensorRowViewModel Row { get; }

        public FpsProcessItem(string exeName, bool isGame, double? rate, bool isSelected)
        {
            ExeName = exeName;
            IsGame = isGame;

            Row = new SensorRowViewModel(exeName) { IsSelected = isSelected };
            Row.PropertyChanged += Row_PropertyChanged;
            SetRate(rate);
        }

        public bool IsSelected => Row.IsSelected;

        // the present rate right now, whole frames per second; a dash while the process is not running
        public void SetRate(double? rate)
        {
            Row.SetUnitText(rate.HasValue ? Math.Round(rate.Value).ToString("0") : "-");
        }

        public event EventHandler SelectionChanged;

        private void Row_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SensorRowViewModel.IsSelected))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
