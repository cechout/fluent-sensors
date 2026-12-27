using Microsoft.UI.Dispatching;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

using FluentSensors.Common.Localization;
using FluentSensors.Core.Fps;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.FpsTarget
{
    // one entry of the measured process picker; ExeName empty for automatic
    public sealed class FpsTargetOption : INotifyPropertyChanged
    {
        public FpsTargetOption(string exeName, string label)
        {
            ExeName = exeName;
            _label = label;
        }

        public string ExeName { get; }

        // the label of a picked exe changes when it stops presenting
        private string _label;
        public string Label
        {
            get => _label;
            set
            {
                if (_label == value) return;
                _label = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }


    // the measured process:
    // what the frame rate sensors measure right now, for the sensors page and the graphs page, and the entries of every
    // picker; app singleton on the UI thread
    public sealed class FpsTargetViewModel : INotifyPropertyChanged
    {
        // === fields ===

        private readonly DispatcherQueue _dispatcherQueue;


        // === singleton instance ===

        // created on first use, which is always on the UI thread
        private static FpsTargetViewModel _instance;
        public static FpsTargetViewModel Instance => _instance ??= new FpsTargetViewModel();


        // === constructor ===

        private FpsTargetViewModel()
        {
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            // lives for the session, like the source
            FpsSensorSource.Instance.MeasuredChanged += () => _dispatcherQueue.TryEnqueue(Refresh);
            Refresh();
        }


        // === bindable properties ===

        // the exe, or that none presents
        private string _measuredText;
        public string MeasuredText
        {
            get => _measuredText;
            private set { _measuredText = value; OnPropertyChanged(); }
        }

        // the group of the fps processes window, a dash while nothing is measured
        private string _groupText;
        public string GroupText
        {
            get => _groupText;
            private set { _groupText = value; OnPropertyChanged(); }
        }

        private string _pathText;
        public string PathText
        {
            get => _pathText;
            private set { _pathText = value; OnPropertyChanged(); }
        }


        // === public methods ===

        // the picker entries: automatic, the processes presenting now by rate, and a picked exe that stopped
        public static List<(string ExeName, string Label)> BuildOptions()
        {
            var options = new List<(string ExeName, string Label)> { ("", AppStrings.Get("FpsTarget_Automatic")) };

            foreach (var process in FpsCaptureService.Instance.GetLiveProcesses().OrderByDescending(p => p.Fps))
            {
                options.Add((process.ExeName, process.ExeName));
            }

            string picked = SettingsService.Instance.FpsMeasuredProcess;
            if (picked.Length > 0 && !options.Any(o => string.Equals(o.ExeName, picked, StringComparison.OrdinalIgnoreCase)))
            {
                options.Add((picked, AppStrings.Format("FpsTarget_NotPresenting", picked)));
            }

            return options;
        }


        // === private helpers ===

        private void Refresh()
        {
            string exeName = FpsSensorSource.Instance.MeasuredExeName;
            var live = exeName == null
                ? (FpsLiveProcess?)null
                : FpsCaptureService.Instance.GetLiveProcesses()
                    .Where(p => string.Equals(p.ExeName, exeName, StringComparison.OrdinalIgnoreCase))
                    .Select(p => (FpsLiveProcess?)p)
                    .FirstOrDefault();

            MeasuredText = exeName ?? AppStrings.Get("FpsTarget_NoneText");
            GroupText = live == null
                ? "-"
                : AppStrings.Get(live.Value.IsListedOrTearing ? "FpsTarget_ListedOrTearing" : "FpsTarget_Other");
            PathText = string.IsNullOrEmpty(live?.ExePath) ? "-" : live.Value.ExePath;
        }


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
