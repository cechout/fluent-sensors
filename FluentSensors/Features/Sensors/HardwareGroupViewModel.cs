using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

using FluentSensors.Common.Localization;
using FluentSensors.Persistence.Services;
using FluentSensors.Common.Sensors;
using FluentSensors.Core;
using FluentSensors.Controls.SensorRow;


namespace FluentSensors.Features.Sensors
{
    public class HardwareGroupViewModel : INotifyPropertyChanged
    {
        // === fields ===

        // expander description; a display name that can arrive late, see SensorsViewModel.RefreshGroupDisplayNames
        private string _hardwareName = "Hardware Name not provided";
        public string HardwareName
        {
            get => _hardwareName;
            set { if (_hardwareName == value) return; _hardwareName = value; OnPropertyChanged(); }
        }

        // the raw LHM name; HardwareName is a display name (it differs for storage and network), so
        // outside callers match on this
        public string LhmHardwareName { get; set; } = "";
        public string GroupLabel { get; set; } = "Hardware"; // expander header
        // from HardwareGroupInfo
        private string _iconGlyph = "";
        public string IconGlyph
        {
            get => _iconGlyph;
            set { if (_iconGlyph == value) return; _iconGlyph = value; OnPropertyChanged(); }
        }

        // kept for the rows, which colour their widget and taskbar graphs by it
        public HardwareGroupKind Kind { get; set; } = HardwareGroupKind.Other;

        // follows the icon colour setting, see RefreshIconBrush
        private SolidColorBrush _iconBrush;
        public SolidColorBrush IconBrush
        {
            get => _iconBrush ??= HardwareGroupInfo.GetIconBrush(Kind);
            private set { _iconBrush = value; OnPropertyChanged(); }
        }

        public void RefreshIconBrush() => IconBrush = HardwareGroupInfo.GetIconBrush(Kind);

        // the frame rate group carries the measured process picker in its header and names the process instead of a
        // device
        public Visibility FrameRateVisibility => Kind == HardwareGroupKind.FrameRate ? Visibility.Visible : Visibility.Collapsed;
        public Visibility HardwareNameVisibility => Kind == HardwareGroupKind.FrameRate ? Visibility.Collapsed : Visibility.Visible;
        public ObservableCollection<SensorRowViewModel> Sensors { get; set; } // expander content
        public ObservableCollection<SensorRowViewModel> HiddenSensors { get; set; }

        // for the "Show Hidden Sensors" button
        public bool HasHiddenSensors => HiddenSensors.Count > 0;
        public Visibility HiddenPanelVisibility => HasHiddenSensors ? Visibility.Visible : Visibility.Collapsed;

        // shown/total on the expander header; (by IsHidden, HideSensorsCompletely=false leaves
        // a hidden sensor in Sensors)
        public string SensorCountText => AppStrings.Format("Sensors_GroupCount", ShownSensorCount, TotalSensorCount);
        public string SensorCountName => AppStrings.Format("Sensors_GroupCountName", ShownSensorCount, TotalSensorCount);
        private int ShownSensorCount => Sensors.Count(s => !s.IsHidden);
        private int TotalSensorCount => Sensors.Count + HiddenSensors.Count;

        // the sensors page expander
        private bool _isExpanded;
        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded != value)
                {
                    _isExpanded = value;
                    OnPropertyChanged();
                }
            }
        }

        // the hidden sensors window expander, apart so neither side moves the other
        private bool _isExpandedInHiddenWindow;
        public bool IsExpandedInHiddenWindow
        {
            get => _isExpandedInHiddenWindow;
            set
            {
                if (_isExpandedInHiddenWindow != value)
                {
                    _isExpandedInHiddenWindow = value;
                    OnPropertyChanged();
                }
            }
        }


        // === constructor ===

        public HardwareGroupViewModel()
        {
            Sensors = new ObservableCollection<SensorRowViewModel>();
            HiddenSensors = new ObservableCollection<SensorRowViewModel>();
        }


        // the place of a sensor in its group, taken once per sensor; a row that left and is built new keeps it
        private int _nextSortOrder;
        public int TakeSortOrder() => _nextSortOrder++;

        // a new sensor into its list by its saved hidden state, notified right away for the
        // "Show Hidden Sensors" button; by SortOrder, a sensor that is back goes where it was
        public void AddDiscoveredSensor(SensorRowViewModel sensor, bool isHidden)
        {
            var list = isHidden ? HiddenSensors : Sensors;

            var insertBeforeSensor = list.FirstOrDefault(s => s.SortOrder > sensor.SortOrder);
            if (insertBeforeSensor != null) list.Insert(list.IndexOf(insertBeforeSensor), sensor);
            else list.Add(sensor);

            if (isHidden)
            {
                OnPropertyChanged(nameof(HasHiddenSensors));
                OnPropertyChanged(nameof(HiddenPanelVisibility));
            }

            NotifySensorCountChanged();
        }


        // takes the row of a sensor that is gone out of whichever list holds it; null when there is none
        public SensorRowViewModel RemoveSensor(string sensorId)
        {
            var row = Sensors.FirstOrDefault(s => s.Id == sensorId) ?? HiddenSensors.FirstOrDefault(s => s.Id == sensorId);
            if (row == null) return null;

            if (!Sensors.Remove(row)) HiddenSensors.Remove(row);

            OnPropertyChanged(nameof(HasHiddenSensors));
            OnPropertyChanged(nameof(HiddenPanelVisibility));
            NotifySensorCountChanged();
            return row;
        }


        // every checked sensor into the hidden list
        public void HideSelectedSensors()
        {
            var selectedSensors = Sensors.Where(s => s.IsSelected).ToList();

            foreach (var sensor in selectedSensors)
            {
                sensor.IsSelected = false;
                sensor.IsHidden = true;
                SensorStateService.Instance.SetHidden(sensor.Id, true);
                HardwareMonitorService.Instance.AddExcludedSensor(sensor.Id); // recorded only, the skip is disabled

                if (SettingsService.Instance.HideSensorsCompletely)
                {
                    Sensors.Remove(sensor);

                    // the sensor goes before the first hidden sensor that came after it
                    var insertBeforeSensor = HiddenSensors.FirstOrDefault(s => s.SortOrder > sensor.SortOrder);

                    if (insertBeforeSensor != null)
                    {
                        HiddenSensors.Insert(HiddenSensors.IndexOf(insertBeforeSensor), sensor);
                    }
                    else
                    {
                        // no sensor came later: at the end
                        HiddenSensors.Add(sensor);
                    }
                }
                else
                {
                    sensor.IsDisabled = true;
                }
            }

            OnPropertyChanged(nameof(HasHiddenSensors));
            OnPropertyChanged(nameof(HiddenPanelVisibility));
            NotifySensorCountChanged();
        }


        // every checked hidden sensor back into the main list
        public void RestoreSelectedHiddenSensors()
        {
            var selectedSensors = HiddenSensors.Where(s => s.IsSelected).ToList();

            foreach (var sensor in selectedSensors)
            {
                sensor.IsSelected = false;
                sensor.IsHidden = false;
                sensor.IsDisabled = false;
                sensor.ResetMinMax();
                SensorStateService.Instance.SetHidden(sensor.Id, false);
                HardwareMonitorService.Instance.RemoveExcludedSensor(sensor.Id);

                HiddenSensors.Remove(sensor);

                // the sensor goes before the first visible sensor that came after it
                var insertBeforeSensor = Sensors.FirstOrDefault(s => s.SortOrder > sensor.SortOrder);

                if (insertBeforeSensor != null)
                {
                    Sensors.Insert(Sensors.IndexOf(insertBeforeSensor), sensor);
                }
                else
                {
                    // no sensor came later: at the end
                    Sensors.Add(sensor);
                }
            }

            OnPropertyChanged(nameof(HasHiddenSensors));
            OnPropertyChanged(nameof(HiddenPanelVisibility));
            NotifySensorCountChanged();
        }

        private void NotifySensorCountChanged()
        {
            OnPropertyChanged(nameof(SensorCountText));
            OnPropertyChanged(nameof(SensorCountName));
        }


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
