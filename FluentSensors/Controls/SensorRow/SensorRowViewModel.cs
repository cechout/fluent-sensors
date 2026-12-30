using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

using FluentSensors.Persistence.Models;
using FluentSensors.Persistence.Services;
using FluentSensors.Common.UI;
using FluentSensors.Common.Sensors;
using FluentSensors.Core.Lhm;
using FluentSensors.Controls.Threshold;


namespace FluentSensors.Controls.SensorRow
{
    // the level bar of a row: whether there is a value, the fill and the threshold as shares of the bar (NaN for no
    // threshold) and whether the value breaches
    public readonly record struct SensorLevel(bool HasValue, double Share, double ThresholdShare, bool IsAlarm);

    public class SensorRowViewModel : INotifyPropertyChanged
    {
        // === fields ===

        // the statistics
        private double _min = double.MaxValue;
        private double _max = double.MinValue;
        private double _sum = 0;
        private int _count = 0;
        private double _currentRaw;
        private double _avg;
        private DispatcherQueue _dispatcherQueue;


        // === constructor ===

        public SensorRowViewModel()
        {
            SettingsService.Instance.ThemeChanged += OnThemeChanged;
            SettingsService.Instance.DataUnitBasisChanged += OnDataUnitBasisChanged;
            SettingsService.Instance.UnitPrefixChanged += OnFormatChanged;
            SettingsService.Instance.DecimalPlacesChanged += OnFormatChanged;
        }

        // a row without a sensor, in the same look (the fps processes window): a fixed name, its own text in the
        // unit column (SetUnitText), no values and no threshold
        public SensorRowViewModel(string name) : this()
        {
            _name = name;
        }

        private void OnThemeChanged(string newTheme)
        {
            if (_dispatcherQueue != null)
                _dispatcherQueue.TryEnqueue(RecalculateColors);
            else
                RecalculateColors();
        }

        // a data unit switch:
        // - the unit column moves at once, the four values follow on the next tick
        // - the one place that resets the threshold and y-axis values: every live sensor has exactly one row, hidden or
        //   not, so this reaches closed windows too
        private void OnDataUnitBasisChanged()
        {
            if (_entry == null) return;

            string unit = SensorUnitFormatter.GetUnit(_entry.SensorType);
            if (unit == Unit) return; // a switch of the other data unit setting

            Unit = unit;
            SensorStateService.Instance.ResetUnitDependentValues(_entry.Id);
        }


        // === bindable properties ===

        // the hardware kind of the group (HardwareGroupViewModel.Kind); LhmSensorEntry has none, and a
        // pinned sensor needs its category
        public HardwareGroupKind HardwareKind { get; set; } = HardwareGroupKind.Other;

        // the backing sensor; Id, Name, SensorType and the live Value; set once in the initializer, after IsHidden, so
        // the first sync skips hidden rows
        private LhmSensorEntry _entry;
        public LhmSensorEntry Entry
        {
            get => _entry;
            set
            {
                if (_entry == value) return; // no double subscription
                _entry = value;

                Unit = SensorUnitFormatter.GetUnit(value.SensorType);
                OnPropertyChanged(nameof(Id));

                // the UI thread of this row, for the theme recolor
                _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

                InitializeThreshold();
                _entry.PropertyChanged += OnEntryPropertyChanged;
                SensorStateService.Instance.StateChanged += OnSensorStateChanged;

                // hidden and disabled sensors show no live values
                if (!IsHidden)
                {
                    UpdateValue(_entry.Value);
                }
            }
        }

        public string Id => _entry?.Id;
        private readonly string _name;
        public string Name => _entry?.Name ?? _name ?? "Unknown Sensor";
        public string SensorType => _entry?.SensorType ?? "";
        public int SortOrder { get; set; } // creation order
        private string _unit = "";
        public string Unit
        {
            get => _unit;
            private set
            {
                if (_unit != value)
                {
                    _unit = value;
                    OnPropertyChanged();
                }
            }
        }

        // threshold, the shared editor; null until Entry is set (see InitializeThreshold)
        public ThresholdEditorViewModel Threshold { get; private set; }

        // --- item state ---
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }
        private bool _isHidden;
        public bool IsHidden
        {
            get => _isHidden;
            set
            {
                if (_isHidden != value)
                {
                    _isHidden = value;
                    OnPropertyChanged();
                }
            }
        }
        private bool _isDisabled;
        public bool IsDisabled
        {
            get => _isDisabled;
            set
            {
                if (_isDisabled != value)
                {
                    _isDisabled = value;
                    OnPropertyChanged();
                }
            }
        }

        // --- formatted values ---
        private string _currentValue = "-";
        public string CurrentValue
        {
            get => _currentValue;
            set
            {
                _currentValue = value;
                OnPropertyChanged();
            }
        }
        private string _minimumValue = "-";
        public string MinimumValue
        {
            get => _minimumValue;
            set
            {
                _minimumValue = value;
                OnPropertyChanged();
            }
        }
        private string _maximumValue = "-";
        public string MaximumValue
        {
            get => _maximumValue;
            set
            {
                _maximumValue = value;
                OnPropertyChanged();
            }
        }
        private string _averageValue = "-";
        public string AverageValue
        {
            get => _averageValue;
            set
            {
                _averageValue = value;
                OnPropertyChanged();
            }
        }

        // --- level bar ---

        // the end of the bar from SensorScales, looked up once; the end shared with the rows of its group
        private SensorScale _scale;
        private bool _isScaleResolved;
        private SharedScaleEnd _sharedEnd;

        // the current value as a share of that y-axis, for the level bar of the current column
        private SensorLevel _level;
        public SensorLevel Level
        {
            get => _level;
            private set
            {
                if (_level == value) return;
                _level = value;
                OnPropertyChanged();
            }
        }

        // --- text colors ---
        private Brush _currentValueColor = DefaultTextColor.Resolve();
        public Brush CurrentValueColor
        {
            get => _currentValueColor;
            set { _currentValueColor = value; OnPropertyChanged(); }
        }
        private Brush _minimumValueColor = DefaultTextColor.Resolve();
        public Brush MinimumValueColor
        {
            get => _minimumValueColor;
            set { _minimumValueColor = value; OnPropertyChanged(); }
        }
        private Brush _maximumValueColor = DefaultTextColor.Resolve();
        public Brush MaximumValueColor
        {
            get => _maximumValueColor;
            set { _maximumValueColor = value; OnPropertyChanged(); }
        }
        private Brush _averageValueColor = DefaultTextColor.Resolve();
        public Brush AverageValueColor
        {
            get => _averageValueColor;
            set { _averageValueColor = value; OnPropertyChanged(); }
        }


        // === public methods ===

        public void ResetMinMax()
        {
            _min = double.MaxValue;
            _max = double.MinValue;
            _sum = 0;
            _count = 0;

            MinimumValue = "-";
            MaximumValue = "-";
            AverageValue = "-";

            MinimumValueColor = DefaultTextColor.Resolve();
            MaximumValueColor = DefaultTextColor.Resolve();
            AverageValueColor = DefaultTextColor.Resolve();

            _sharedEnd?.Leave(this); // back with the next value
            RecalculateLevel();
        }

        // the unit column of a row without a sensor
        public void SetUnitText(string text) => Unit = text;

        // unsubscribes everything once the row is removed for good (not moved to the hidden list), or it keeps reacting
        public void Cleanup()
        {
            SettingsService.Instance.ThemeChanged -= OnThemeChanged;
            SettingsService.Instance.DataUnitBasisChanged -= OnDataUnitBasisChanged;
            SettingsService.Instance.UnitPrefixChanged -= OnFormatChanged;
            SettingsService.Instance.DecimalPlacesChanged -= OnFormatChanged;
            if (_entry != null) _entry.PropertyChanged -= OnEntryPropertyChanged;
            SensorStateService.Instance.StateChanged -= OnSensorStateChanged;
            if (_sharedEnd != null)
            {
                _sharedEnd.EndChanged -= OnSharedEndChanged;
                _sharedEnd.Leave(this);
            }
            Threshold?.Cleanup();
            if (Threshold != null) Threshold.PropertyChanged -= OnThresholdPropertyChanged;
        }


        // === private helpers ===

        private void InitializeThreshold()
        {
            if (_entry == null || Threshold != null) return;

            Threshold = new ThresholdEditorViewModel(_entry.Id, _entry.SensorType);
            Threshold.PropertyChanged += OnThresholdPropertyChanged;
            RecalculateColors();
        }

        // live value ticks from LhmHardwareTreeService
        private void OnEntryPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LhmSensorEntry.Name))
            {
                OnPropertyChanged(nameof(Name));
                return;
            }

            if (e.PropertyName != nameof(LhmSensorEntry.Value)) return;

            // hidden and disabled sensors show no live values
            if (IsHidden) return;

            // already on the UI thread
            UpdateValue(_entry.Value);
        }

        private void OnThresholdPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ThresholdEditorViewModel.IsEnabled) ||
                e.PropertyName == nameof(ThresholdEditorViewModel.Value) ||
                e.PropertyName == nameof(ThresholdEditorViewModel.Direction) ||
                e.PropertyName == nameof(ThresholdEditorViewModel.Color))
            {
                RecalculateColors();
                RecalculateLevel();
            }
        }

        // a y-axis changed in a graph of this sensor; from any thread
        private void OnSensorStateChanged(string sensorId, SensorState state)
        {
            if (sensorId != Id) return;

            if (_dispatcherQueue != null) _dispatcherQueue.TryEnqueue(RecalculateLevel);
            else RecalculateLevel();
        }

        // one tick:
        // - min, max and avg
        // - the formatted strings
        private void UpdateValue(double newValue)
        {
            if (newValue < _min) _min = newValue;
            if (newValue > _max) _max = newValue;

            _sum += newValue;
            _count++;
            _currentRaw = newValue;
            _avg = _sum / _count;

            FormatValues();
            RecalculateColors();

            // the data counters share a round end above their current values, the link rates their peaks
            if (ResolveScale() is { Kind: SensorScaleKind.Shared } scale) _sharedEnd.Report(this, scale.IsRoundedUp ? _currentRaw : _max);
            RecalculateLevel();
        }

        private void FormatValues()
        {
            // each value scales on its own, Min can read MHz while Max reads GHz
            int? decimals = SettingsService.Instance.SensorListDecimalPlaces;
            CurrentValue = SensorUnitFormatter.Format(_currentRaw, SensorType, decimals);
            MinimumValue = SensorUnitFormatter.Format(_min, SensorType, decimals);
            MaximumValue = SensorUnitFormatter.Format(_max, SensorType, decimals);
            AverageValue = SensorUnitFormatter.Format(_avg, SensorType, decimals);
        }

        // the four values in the new unit or decimals right away, a paused list included
        private void OnFormatChanged()
        {
            if (_count > 0) FormatValues();
        }

        private void RecalculateColors()
        {
            if (_count == 0) return; // no values yet

            CurrentValueColor = EvaluateColor(_currentRaw);
            MinimumValueColor = EvaluateColor(_min);
            MaximumValueColor = EvaluateColor(_max);
            AverageValueColor = EvaluateColor(_avg);
        }

        // the end of the level bar, as the graphs page ends its graphs:
        // the end of the bar:
        // - where SensorScales gives one: 100 for a percentage, the whole of a part, the end shared with the rows of its
        //   group; the graphs page can scale a percentage by hand, this bar stays on its end
        // - else the y-axis of the graphs page: the manual limit (or the type default while never scaled, 100 degrees),
        //   or when auto-scaled the session extent of the Max column (a hanging range by the Min column)
        private void RecalculateLevel()
        {
            if (_entry == null || _count == 0)
            {
                Level = default;
                return;
            }

            var scale = ResolveScale();
            double extent;
            if (scale?.End?.Invoke() is double end) extent = end;
            else if (_sharedEnd != null && !double.IsNaN(_sharedEnd.End)) extent = _sharedEnd.End;
            else
            {
                var axis = SensorStateService.Instance.GetState(_entry.Id).PerformanceYAxis;
                var profile = SensorTypeProfiles.GetProfile(SensorType);
                bool isAutoScaled = axis.ManualYMax.HasValue ? axis.IsAutoScaled : axis.IsAutoScaled && !profile.IsFixedByDefault;

                if (!isAutoScaled) extent = axis.ManualYMax ?? SensorUnitFormatter.ToRawValue(profile.YMaxDefault, SensorType);
                else if (_max > 0) extent = _max;
                else if (_min < 0) extent = _min;
                else extent = 0; // all zero
            }

            double share = extent != 0 ? _currentRaw / extent : 0;
            double thresholdShare = Threshold?.EffectiveValue is double limit && extent != 0 ? limit / extent : double.NaN;
            Level = new SensorLevel(true, share, thresholdShare, Threshold?.IsBreached(_currentRaw) == true);
        }

        private SensorScale ResolveScale()
        {
            if (_isScaleResolved || _entry == null) return _scale;
            _isScaleResolved = true;

            _scale = SensorScales.Find(_entry.Id);
            if (_scale?.Kind == SensorScaleKind.Shared)
            {
                _sharedEnd = SharedScaleEnd.For("rows", _scale);
                _sharedEnd.EndChanged += OnSharedEndChanged;
            }
            return _scale;
        }

        // another row of the group moved the end
        private void OnSharedEndChanged(object sender, EventArgs e) => RecalculateLevel();

        private Brush EvaluateColor(double value)
        {
            if (Threshold == null || !Threshold.IsBreached(value))
                return DefaultTextColor.Resolve();

            return new SolidColorBrush(Threshold.Color);
        }


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
