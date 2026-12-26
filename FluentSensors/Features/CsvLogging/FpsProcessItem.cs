using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;


namespace FluentSensors.Features.CsvLogging
{
    // one process in the fps picker of the csv logger: a process that presents frames, or one picked earlier that
    // is not running; picked by exe name, so a restarted game stays picked
    public class FpsProcessItem : INotifyPropertyChanged
    {
        public string ExeName { get; }

        // drawn straight to the screen (full screen, independent flip), not composed by the desktop window manager;
        // what makes a game in the picker
        public bool IsGame { get; }

        public FpsProcessItem(string exeName, bool isGame, string rateText, bool isSelected)
        {
            ExeName = exeName;
            IsGame = isGame;
            _rateText = rateText;
            _isSelected = isSelected;
        }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        // the present rate right now, or the not running text
        private string _rateText;
        public string RateText
        {
            get => _rateText;
            set
            {
                if (_rateText == value) return;
                _rateText = value;
                OnPropertyChanged();
            }
        }

        public event EventHandler SelectionChanged;
        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
