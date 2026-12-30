using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

using FluentSensors.Core;
using FluentSensors.Persistence.Models;
using FluentSensors.Persistence.Services;
using FluentSensors.Common.UI;
using FluentSensors.Common.Sensors;
using FluentSensors.Controls.Threshold;


namespace FluentSensors.Controls.SensorGraph
{
    public class SensorGraphViewModel : INotifyPropertyChanged, IDisplayOrdered
    {
        // === fields ===

        private double _currentRaw;
        private double? _timeSpanOverrideSeconds;

        // both in the displayed base unit, see SensorTypeProfile
        private readonly double _yMaxStep;
        private readonly double _yMaxDefault;
        private readonly bool _canYMaxBeNegative; // see SensorTypeProfile.CanBeNegative
        private readonly bool _isFixedByDefault; // see SensorTypeProfile.IsFixedByDefault

        // a view override owns ManualYMax (see ApplyViewOverrides); a data unit switch leaves it alone
        private bool _hasManualYMaxOverride;

        // the UI thread of this graph, for a y-axis change from another window (see OnSensorStateChanged)
        private readonly DispatcherQueue _dispatcherQueue;

        // the snapshot (see SetFrozen): whether it holds, and the values that arrive meanwhile, at most one graph full
        private bool _isFrozen;
        private readonly Queue<double> _pendingValues = new();

        // the end of the range from SensorScales, on the graphs page only (see ApplyScale)
        private SensorScale _scale;
        private bool _isScaleResolved;
        private SharedScaleEnd _sharedEnd;
        private double _appliedScaleEnd = double.NaN;


        // === constructor ===

        public SensorGraphViewModel(
            string sensorId,
            string sensorName,
            string sensorType,
            double? graphTimeSpanSecondsOverride = null,
            SensorGraphScope scope = SensorGraphScope.Widget,
            HardwareGroupKind hardwareKind = HardwareGroupKind.Other)
        {
            SensorId = sensorId;
            SensorType = sensorType;
            SensorName = sensorName;
            Scope = scope;
            HardwareKind = hardwareKind;
            Unit = SensorUnitFormatter.GetUnit(sensorType);
            CurrentValueText = "-"; // until the first value
            CurrentValueColor = DefaultTextColor.Resolve();

            // a fixed time span, independent of the scope setting
            _timeSpanOverrideSeconds = graphTimeSpanSecondsOverride;
            int initialPointCount = CalculatePointCount(ResolveTimeSpanSeconds(), HardwareMonitorService.Instance.UpdateIntervalMs);

            // the plotted points, a flat zero baseline at start
            SensorData = new ObservableCollection<double?>(Enumerable.Repeat<double?>(0.0, initialPointCount));

            if (IsTaskbarScope)
            {
                GraphColor = ResolveGraphColor(SettingsService.Instance.TaskbarGraphColorSource, SettingsService.Instance.TaskbarGraphCustomColor);
                _isCardBackgroundVisible = !SettingsService.Instance.TaskbarUseTransparentGraphBackground;
                SettingsService.Instance.TaskbarGraphColorChanged += OnGraphColorChanged;
                SettingsService.Instance.TaskbarGraphBackgroundChanged += OnGraphBackgroundChanged;

                // the taskbar and its flyout are two graphs on one y-axis state
                SensorStateService.Instance.StateChanged += OnSensorStateChanged;

                // text, blur and card look of the graph in the taskbar itself, not of the flyout
                if (Scope == SensorGraphScope.Taskbar)
                {
                    _labelLayout = ReadTaskbarLabelLayout();
                    _isGraphBlurred = SettingsService.Instance.TaskbarGraphBlur;
                    _isCompactCard = SettingsService.Instance.TaskbarCompactCards;
                    SettingsService.Instance.TaskbarLabelLayoutChanged += OnTaskbarLabelLayoutChanged;
                    SettingsService.Instance.TaskbarGraphBlurChanged += OnTaskbarGraphBlurChanged;
                    SettingsService.Instance.TaskbarCompactCardsChanged += OnTaskbarCompactCardsChanged;
                }
            }
            else if (Scope == SensorGraphScope.WidgetBoard)
            {
                GraphColor = ResolveGraphColor(SettingsService.Instance.WidgetBoardGraphColorSource, SettingsService.Instance.WidgetBoardGraphCustomColor);
                SettingsService.Instance.WidgetBoardGraphColorChanged += OnGraphColorChanged;
            }
            else
            {
                GraphColor = ResolveGraphColor(SettingsService.Instance.GraphColorSource, SettingsService.Instance.GraphCustomColor);
                SettingsService.Instance.GraphColorChanged += OnGraphColorChanged;
            }

            switch (Scope)
            {
                case SensorGraphScope.Taskbar: SettingsService.Instance.TaskbarGraphTimeSpanChanged += OnGraphTimeSpanChanged; break;
                case SensorGraphScope.TaskbarFlyout: SettingsService.Instance.TaskbarFlyoutGraphTimeSpanChanged += OnGraphTimeSpanChanged; break;
                case SensorGraphScope.WidgetBoard: SettingsService.Instance.WidgetBoardGraphTimeSpanChanged += OnGraphTimeSpanChanged; break;
                default: SettingsService.Instance.GraphTimeSpanChanged += OnGraphTimeSpanChanged; break;
            }

            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            // line style and fill fade are global, the same for every scope
            GraphLineStyle = SettingsService.Instance.GraphLineStyle;
            GraphFillFade = SettingsService.Instance.GraphFillFade;

            HardwareMonitorService.Instance.UpdateIntervalChanged += OnUpdateIntervalChanged;
            SettingsService.Instance.ThemeChanged += OnThemeChanged;
            SettingsService.Instance.GraphLineStyleChanged += OnGraphLineStyleChanged;
            SettingsService.Instance.GraphFillFadeChanged += OnGraphFillFadeChanged;
            SettingsService.Instance.DataUnitBasisChanged += OnDataUnitBasisChanged;
            SettingsService.Instance.UnitPrefixChanged += UpdateYMaxDisplay;
            SettingsService.Instance.DecimalPlacesChanged += OnDecimalPlacesChanged;
            SettingsService.Instance.YMaxPositionChanged += OnYMaxPositionChanged;

            // the threshold config of this sensor; this view model only colors by it
            Threshold = new ThresholdEditorViewModel(sensorId, sensorType);
            Threshold.PropertyChanged += OnThresholdPropertyChanged;

            // y-axis start values per sensor type; (a clock needs a far higher scale than a load)
            var profile = SensorTypeProfiles.GetProfile(sensorType);
            _yMaxStep = profile.YMaxStep;
            _yMaxDefault = profile.YMaxDefault;
            _canYMaxBeNegative = profile.CanBeNegative;
            _isFixedByDefault = profile.IsFixedByDefault;

            // the saved Y-axis state of this scope
            var yAxisState = SensorStateService.Instance.GetState(SensorId).GetYAxis(Scope);
            (_isAutoScaled, _manualYMax) = ResolveYAxis(yAxisState);

            ApplyScale();
            UpdateYMaxDisplay();
        }


        // === bindable properties ===

        public SensorGraphScope Scope { get; }

        // the auto-scaled top shared with the other graphs of its group (the two link rates), NaN for none; the graph
        // reaches at least this high while auto-scaled
        private double _sharedAutoMax = double.NaN;
        public double SharedAutoMax
        {
            get => _sharedAutoMax;
            private set
            {
                if (_sharedAutoMax.Equals(value)) return;
                _sharedAutoMax = value;
                OnPropertyChanged();
                UpdateYMaxDisplay();
            }
        }

        // the taskbar widget or its flyout; both follow the taskbar graph settings
        private bool IsTaskbarScope => Scope is SensorGraphScope.Taskbar or SensorGraphScope.TaskbarFlyout;

        // only for the graph colour (see ResolveGraphColor); Other resolves like hardware colours off
        public HardwareGroupKind HardwareKind { get; }

        // true while CurrentValueColor carries a threshold color, not the default; for consumers resolving the default
        // against their own theme (see SensorPanelControl.GetCurrentValueColorOrDefault);
        // it raises no notification of its own, the one of CurrentValueColor carries it
        public bool IsThresholdColorActive { get; private set; }

        // --- general ---

        public ObservableCollection<double?> SensorData { get; private set; }
        public string SensorId { get; }

        // the place in a list that never reorders its graphs (the taskbar widget, its flyout, the desktop widget);
        // 0 everywhere else, where the list order is the shown order
        public int DisplayIndex { get; set; }
        public string SensorType { get; }
        private string _sensorName = "not provided";
        public string SensorName
        {
            get => _sensorName;
            set
            {
                _sensorName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayNameWithUnit));
            }
        }

        private string _unit = "";
        public string Unit
        {
            get => _unit;
            private set
            {
                if (_unit == value) return;
                _unit = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayNameWithUnit));
            }
        }

        // in the unit of the y-axis once it has one, so the title matches the y-max number beside it
        public string DisplayNameWithUnit
        {
            get
            {
                string unit = string.IsNullOrEmpty(ActualYMaxUnit) ? Unit : ActualYMaxUnit;
                return string.IsNullOrEmpty(unit) ? SensorName : $"{SensorName} ({unit})";
            }
        }

        // the decimal setting of the surface this scope belongs to, null for automatic
        private int? Decimals => SettingsService.Instance.GetDecimalPlaces(Scope);

        // the number format of the hover and threshold labels in the graph
        public string LabelNumberFormat => "F" + (Decimals ?? SensorUnitFormatter.DefaultDecimals);

        private string FormatValue(double value) => SensorUnitFormatter.Format(value, SensorType, Decimals);

        private string _currentValueText = "-";
        public string CurrentValueText
        {
            get => _currentValueText;
            set { _currentValueText = value; OnPropertyChanged(); }
        }

        // the last value in the raw unit, for a bar against a maximum (see SensorBarControl)
        public double CurrentRaw => _currentRaw;
        // both theme values; the view picks by its own theme (see SensorPanelControl.GetEffectiveGraphColor)
        private ThemeColorPair _graphColor;
        public ThemeColorPair GraphColor
        {
            get => _graphColor;
            private set { _graphColor = value; OnPropertyChanged(); }
        }

        // stepline or smooth; mirrors the global switch like GraphColor
        private GraphLineStyle _graphLineStyle;
        public GraphLineStyle GraphLineStyle
        {
            get => _graphLineStyle;
            private set { _graphLineStyle = value; OnPropertyChanged(); }
        }

        // flat fill or a fade towards the bottom; global, like GraphLineStyle
        private bool _graphFillFade;
        public bool GraphFillFade
        {
            get => _graphFillFade;
            private set { _graphFillFade = value; OnPropertyChanged(); }
        }

        // taskbar widget graphs can go fully transparent; only the widget template binds
        // this, the flyout keeps its card
        private bool _isCardBackgroundVisible = true;
        public bool IsCardBackgroundVisible
        {
            get => _isCardBackgroundVisible;
            private set
            {
                if (_isCardBackgroundVisible == value) return;
                _isCardBackgroundVisible = value;
                OnPropertyChanged();
            }
        }

        // name and value over the graph in the taskbar; the default everywhere else, where no overlay or another one shows
        private GraphLabelLayout _labelLayout = GraphLabelLayout.Default;
        public GraphLabelLayout LabelLayout
        {
            get => _labelLayout;
            private set
            {
                if (_labelLayout == value) return;
                _labelLayout = value;
                OnPropertyChanged();
            }
        }

        // the taskbar graph only
        private bool _isGraphBlurred;
        public bool IsGraphBlurred
        {
            get => _isGraphBlurred;
            private set
            {
                if (_isGraphBlurred == value) return;
                _isGraphBlurred = value;
                OnPropertyChanged();
            }
        }

        // a level bar of the current value in place of the graph; the taskbar graph only
        private bool _isCompactCard;
        public bool IsCompactCard
        {
            get => _isCompactCard;
            private set
            {
                if (_isCompactCard == value) return;
                _isCompactCard = value;
                OnPropertyChanged();
            }
        }

        // the y-max in the status row beside the value instead of the title, per surface
        public bool IsYMaxBesideValue => SettingsService.Instance.IsYMaxBesideValue(Scope);

        // threshold; the shared editor, for bindings like Threshold.Value
        public ThresholdEditorViewModel Threshold { get; }

        // false while a computed y-max (see ApplyViewOverrides) holds the y-axis; greys out its buttons
        private bool _isYMaxAdjustable = true;
        public bool IsYMaxAdjustable
        {
            get => _isYMaxAdjustable;
            private set
            {
                if (_isYMaxAdjustable == value) return;
                _isYMaxAdjustable = value;
                OnPropertyChanged();
            }
        }

        // y-axis
        private bool _isAutoScaled = true;
        public bool IsAutoScaled
        {
            get => _isAutoScaled;
            set
            {
                if (_isAutoScaled != value)
                {
                    _isAutoScaled = value;
                    OnPropertyChanged();
                    UpdateYMaxDisplay();
                    PushYAxisStateToService();
                }
            }
        }
        private double _manualYMax = 100;
        public double ManualYMax
        {
            get => _manualYMax;
            set
            {
                if (_manualYMax != value)
                {
                    _manualYMax = value;
                    OnPropertyChanged();
                    UpdateYMaxDisplay();
                    PushYAxisStateToService();
                }
            }
        }
        private string _actualYMaxText = "100";
        public string ActualYMaxText
        {
            get => _actualYMaxText;
            set
            {
                if (_actualYMaxText != value)
                {
                    _actualYMaxText = value;
                    OnPropertyChanged();
                }
            }
        }

        // the unit of ActualYMaxText, scaled with it (GHz, GB); the widgets board shows both
        private string _actualYMaxUnit = "";
        public string ActualYMaxUnit
        {
            get => _actualYMaxUnit;
            private set
            {
                if (_actualYMaxUnit != value)
                {
                    _actualYMaxUnit = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplayNameWithUnit));
                }
            }
        }

        private Brush _currentValueColor;
        private Windows.UI.Color _currentValueThresholdColor; // the threshold color behind CurrentValueColor, see RecalculateColor
        public Brush CurrentValueColor
        {
            get => _currentValueColor;
            set { _currentValueColor = value; OnPropertyChanged(); }
        }

        // the saved y-axis of a scope, or the type default while the user never scaled it; ManualYMax is
        // written with every click, so null means never scaled
        private (bool IsAutoScaled, double ManualYMax) ResolveYAxis(SensorYAxisState state)
        {
            double defaultYMax = SensorUnitFormatter.ToRawValue(_yMaxDefault, SensorType);
            if (state.ManualYMax.HasValue) return (state.IsAutoScaled, state.ManualYMax.Value);
            return (state.IsAutoScaled && !_isFixedByDefault, defaultYMax);
        }

        // the Y-axis part of the state only; Threshold persists its own
        private void PushYAxisStateToService()
        {
            var state = SensorStateService.Instance.GetState(SensorId);
            var yAxisState = state.GetYAxis(Scope);
            yAxisState.IsAutoScaled = _isAutoScaled;
            yAxisState.ManualYMax = _manualYMax;
            SensorStateService.Instance.SetState(SensorId, state);
        }

        // one state for all control panels
        private Visibility _controlPanelVisibility = Visibility.Collapsed;
        public Visibility ControlPanelVisibility
        {
            get => _controlPanelVisibility;
            set
            {
                if (_controlPanelVisibility != value)
                {
                    _controlPanelVisibility = value;
                    OnPropertyChanged();
                }
            }
        }


        // === event handlers ===

        private void OnThemeChanged(string newTheme)
        {
            RecalculateColor(force: true); // the default brush depends on the theme
        }

        // the value color follows the threshold
        private void OnThresholdPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ThresholdEditorViewModel.IsEnabled) ||
                e.PropertyName == nameof(ThresholdEditorViewModel.Value) ||
                e.PropertyName == nameof(ThresholdEditorViewModel.Direction) ||
                e.PropertyName == nameof(ThresholdEditorViewModel.Color))
            {
                RecalculateColor();
            }
        }

        private void OnGraphColorChanged(GraphColorSource source, Windows.UI.Color customColor)
        {
            GraphColor = ResolveGraphColor(source, customColor);
        }

        private void OnGraphLineStyleChanged(GraphLineStyle style)
        {
            GraphLineStyle = style;
        }

        private void OnGraphFillFadeChanged(bool fillFade)
        {
            GraphFillFade = fillFade;
        }

        // a data unit switch:
        // - only the title unit follows at once, the next data point rebuilds the rest
        // - ManualYMax goes back to its round default in the new unit (the sensors row resets the persisted copy for
        //   every scope); a view override is a real value like the total memory and stays
        private void OnDataUnitBasisChanged()
        {
            string unit = SensorUnitFormatter.GetUnit(SensorType);
            if (unit == Unit) return; // a switch of the other data unit setting

            Unit = unit;

            if (!_hasManualYMaxOverride)
            {
                _manualYMax = SensorUnitFormatter.ToRawValue(_yMaxDefault, SensorType);
                OnPropertyChanged(nameof(ManualYMax));
                UpdateYMaxDisplay();
            }
        }

        // the value and y-max text right away, a paused graph included
        private void OnDecimalPlacesChanged()
        {
            if (CurrentValueText != "-") CurrentValueText = FormatValue(_currentRaw); // "-" until the first value
            UpdateYMaxDisplay();
            OnPropertyChanged(nameof(LabelNumberFormat));
        }

        private void OnGraphBackgroundChanged(bool useTransparentBackground)
        {
            IsCardBackgroundVisible = !useTransparentBackground;
        }

        private void OnTaskbarLabelLayoutChanged() => LabelLayout = ReadTaskbarLabelLayout();

        private void OnTaskbarGraphBlurChanged(bool isBlurred) => IsGraphBlurred = isBlurred;

        private void OnTaskbarCompactCardsChanged(bool isCompact) => IsCompactCard = isCompact;

        private void OnYMaxPositionChanged() => OnPropertyChanged(nameof(IsYMaxBesideValue));

        // the arrangement of the active taskbar edge
        private static GraphLabelLayout ReadTaskbarLabelLayout()
        {
            var settings = SettingsService.Instance;
            return new GraphLabelLayout(
                settings.TaskbarLabelFontSize,
                settings.TaskbarValueSemiBold,
                IsStacked: settings.TaskbarLabelArrangement == "Stacked",
                Enum.TryParse(settings.TaskbarLabelPosition, out GraphLabelPosition position) ? position : GraphLabelPosition.Top,
                IsRightAligned: settings.TaskbarLabelAlignment == "Right",
                Enum.TryParse(settings.TaskbarSideLabelPosition, out SideLabelPosition sidePosition) ? sidePosition : SideLabelPosition.Spread);
        }

        private void OnGraphTimeSpanChanged(double newTimeSpanSeconds)
        {
            // a fixed override never follows the setting
            if (_timeSpanOverrideSeconds.HasValue) return;
            RecalculatePointCount();
        }

        // the interval changes the point count, override or not
        private void OnUpdateIntervalChanged(int newIntervalMs)
        {
            RecalculatePointCount();
        }

        // the other graph of the taskbar pair moved the shared y-axis; taken over without pushing it back
        private void OnSensorStateChanged(string sensorId, SensorState state)
        {
            if (sensorId != SensorId) return;

            void Apply()
            {
                var (isAutoScaled, manualYMax) = ResolveYAxis(state.GetYAxis(Scope));
                if (_isAutoScaled == isAutoScaled && _manualYMax == manualYMax) return;

                _isAutoScaled = isAutoScaled;
                _manualYMax = manualYMax;
                OnPropertyChanged(nameof(IsAutoScaled));
                OnPropertyChanged(nameof(ManualYMax));
                UpdateYMaxDisplay();
            }

            if (_dispatcherQueue != null) _dispatcherQueue.TryEnqueue(Apply);
            else Apply();
        }


        // === public methods ===

        // re-resolves the graph color against the settings and the live SystemAccentColor; the only way a Windows
        // accent change reaches this instance
        public void RefreshGraphColor()
        {
            GraphColor = IsTaskbarScope
                ? ResolveGraphColor(SettingsService.Instance.TaskbarGraphColorSource, SettingsService.Instance.TaskbarGraphCustomColor)
                : Scope == SensorGraphScope.WidgetBoard
                    ? ResolveGraphColor(SettingsService.Instance.WidgetBoardGraphColorSource, SettingsService.Instance.WidgetBoardGraphCustomColor)
                    : ResolveGraphColor(SettingsService.Instance.GraphColorSource, SettingsService.Instance.GraphCustomColor);
        }

        // unsubscribes everything, or a removed row keeps reacting
        public void Cleanup()
        {
            if (IsTaskbarScope)
            {
                SettingsService.Instance.TaskbarGraphColorChanged -= OnGraphColorChanged;
                SettingsService.Instance.TaskbarGraphBackgroundChanged -= OnGraphBackgroundChanged;
                SensorStateService.Instance.StateChanged -= OnSensorStateChanged;
                SettingsService.Instance.TaskbarLabelLayoutChanged -= OnTaskbarLabelLayoutChanged;
                SettingsService.Instance.TaskbarGraphBlurChanged -= OnTaskbarGraphBlurChanged;
                SettingsService.Instance.TaskbarCompactCardsChanged -= OnTaskbarCompactCardsChanged;
            }
            else if (Scope == SensorGraphScope.WidgetBoard)
            {
                SettingsService.Instance.WidgetBoardGraphColorChanged -= OnGraphColorChanged;
            }
            else
            {
                SettingsService.Instance.GraphColorChanged -= OnGraphColorChanged;
            }

            SettingsService.Instance.TaskbarGraphTimeSpanChanged -= OnGraphTimeSpanChanged;
            SettingsService.Instance.TaskbarFlyoutGraphTimeSpanChanged -= OnGraphTimeSpanChanged;
            SettingsService.Instance.WidgetBoardGraphTimeSpanChanged -= OnGraphTimeSpanChanged;
            SettingsService.Instance.GraphTimeSpanChanged -= OnGraphTimeSpanChanged;

            HardwareMonitorService.Instance.UpdateIntervalChanged -= OnUpdateIntervalChanged;
            SettingsService.Instance.ThemeChanged -= OnThemeChanged;
            SettingsService.Instance.GraphLineStyleChanged -= OnGraphLineStyleChanged;
            SettingsService.Instance.GraphFillFadeChanged -= OnGraphFillFadeChanged;
            SettingsService.Instance.DataUnitBasisChanged -= OnDataUnitBasisChanged;
            SettingsService.Instance.UnitPrefixChanged -= UpdateYMaxDisplay;
            SettingsService.Instance.DecimalPlacesChanged -= OnDecimalPlacesChanged;
            SettingsService.Instance.YMaxPositionChanged -= OnYMaxPositionChanged;
            Threshold.PropertyChanged -= OnThresholdPropertyChanged;
            Threshold.Cleanup();

            if (_sharedEnd != null)
            {
                _sharedEnd.EndChanged -= OnSharedEndChanged;
                _sharedEnd.Leave(this);
            }
        }

        // one tick; the value text in the decimals of this scope
        public void AddDataPoint(double newValue)
        {
            if (_isFrozen)
            {
                _pendingValues.Enqueue(newValue);
                if (_pendingValues.Count > SensorData.Count) _pendingValues.Dequeue();
                return;
            }

            _currentRaw = newValue;
            OnPropertyChanged(nameof(CurrentRaw));

            CurrentValueText = FormatValue(newValue);

            // shifts the graph one tick
            SensorData.RemoveAt(0);
            SensorData.Add(newValue);

            ApplyScale();
            UpdateYMaxDisplay();
            RecalculateColor();
        }

        // empties the history when the widget closes, a hidden widget holds no data (see
        // WidgetViewModel.SetLiveDataActive)
        public void ClearHistory()
        {
            SensorData.Clear();
            CurrentValueText = "-";
        }

        // a flat zero baseline when a closed widget reopens; (not on minimize, a minimized widget keeps its history)
        public void ResetToBaseline()
        {
            int pointCount = CalculatePointCount(ResolveTimeSpanSeconds(), HardwareMonitorService.Instance.UpdateIntervalMs);

            SensorData.Clear();
            for (int i = 0; i < pointCount; i++)
            {
                SensorData.Add(0.0);
            }

            CurrentValueText = "-";
        }

        // the snapshot:
        // - frozen: line, value and y-axis stay where they are while the values that arrive are collected
        // - thawed: the graph takes them over and jumps to now with the history of the pause
        public void SetFrozen(bool frozen)
        {
            if (_isFrozen == frozen) return;
            _isFrozen = frozen;

            if (frozen || _pendingValues.Count == 0) return;

            // one new collection, so one repaint instead of one per value
            var values = SensorData.Concat(_pendingValues.Select(v => (double?)v)).ToList();
            SensorData = new ObservableCollection<double?>(values.Skip(values.Count - SensorData.Count));
            OnPropertyChanged(nameof(SensorData));

            _currentRaw = _pendingValues.Last();
            OnPropertyChanged(nameof(CurrentRaw));
            CurrentValueText = FormatValue(_currentRaw);
            _pendingValues.Clear();

            ApplyScale();
            UpdateYMaxDisplay();
            RecalculateColor();
        }

        // view-specific time span and Y-axis, never persisted (the performance page sets them per view):
        // - a computed y-max (the total memory) is forced and locks the y-axis buttons
        // - any other y-axis override is only the default; once the user scaled this graph, the saved state wins
        // - the end SensorScales gives the sensor takes the place of the y-axis override, a whole as a computed one
        public void ApplyViewOverrides(double? graphTimeSpanSecondsOverride, bool? isAutoScaled, double? manualYMax, bool isYMaxComputed = false)
        {
            if (ResolveScale() is { Kind: SensorScaleKind.Fixed or SensorScaleKind.Whole } scale && scale.End() is double end)
            {
                isAutoScaled = false;
                manualYMax = end;
                isYMaxComputed = scale.Kind == SensorScaleKind.Whole;
            }

            if (graphTimeSpanSecondsOverride.HasValue && graphTimeSpanSecondsOverride.Value != _timeSpanOverrideSeconds)
            {
                _timeSpanOverrideSeconds = graphTimeSpanSecondsOverride; // the setting no longer resizes it
                RecalculatePointCount();
            }

            IsYMaxAdjustable = !isYMaxComputed;

            bool isCustomized = SensorStateService.Instance.GetState(SensorId).GetYAxis(Scope).ManualYMax.HasValue;
            if (isCustomized && !isYMaxComputed)
            {
                UpdateYMaxDisplay();
                return;
            }

            if (isAutoScaled.HasValue && _isAutoScaled != isAutoScaled.Value)
            {
                _isAutoScaled = isAutoScaled.Value;
                OnPropertyChanged(nameof(IsAutoScaled));
            }

            if (manualYMax.HasValue) _hasManualYMaxOverride = true;

            if (manualYMax.HasValue && _manualYMax != manualYMax.Value)
            {
                _manualYMax = manualYMax.Value;
                OnPropertyChanged(nameof(ManualYMax));
            }

            UpdateYMaxDisplay();
        }

        // --- user interaction ---

        public void ToggleControlPanel()
        {
            ControlPanelVisibility = ControlPanelVisibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        public void IncreaseYMax()
        {
            IsAutoScaled = false; // turns the auto button off

            double step = SensorUnitFormatter.ToRawValue(_yMaxStep, SensorType);
            double next = StepOnGrid(ManualYMax, step, up: true);

            // a negative limit on its way back up skips 0, the range would be empty
            if (Math.Abs(next) < step / 2) next = step;
            ManualYMax = next;
        }

        public void DecreaseYMax()
        {
            IsAutoScaled = false; // turns the auto button off

            double step = SensorUnitFormatter.ToRawValue(_yMaxStep, SensorType);
            double next = StepOnGrid(ManualYMax, step, up: false);

            // never 0, and below it only for a type whose values lie there
            if (Math.Abs(next) < step / 2) next = -step;
            if (next < 0 && !_canYMaxBeNegative) return;
            ManualYMax = next;
        }


        // === private helpers ===

        // the next multiple of the step, so a y-max off the grid (a saved 144 with a step of 10) lands on 150 or 140
        private static double StepOnGrid(double value, double step, bool up)
        {
            double units = value / step;
            double nearest = Math.Round(units);
            if (Math.Abs(units - nearest) < 1e-6) units = nearest + (up ? 1 : -1); // on the grid, 0.1 steps included
            else units = up ? Math.Ceiling(units) : Math.Floor(units);
            return Math.Round(units) * step;
        }

        // resizes to the point count of the current time span and interval
        private void RecalculatePointCount()
        {
            int newCount = CalculatePointCount(ResolveTimeSpanSeconds(), HardwareMonitorService.Instance.UpdateIntervalMs);
            ResizeSensorData(newCount);
        }

        // the override, otherwise the setting of this scope; (one resolver for the constructor and every resize, so a
        // taskbar graph never takes the widget range)
        private double ResolveTimeSpanSeconds()
        {
            if (_timeSpanOverrideSeconds.HasValue) return _timeSpanOverrideSeconds.Value;

            return Scope switch
            {
                SensorGraphScope.Taskbar => SettingsService.Instance.TaskbarGraphTimeSpanSeconds,
                SensorGraphScope.TaskbarFlyout => SettingsService.Instance.TaskbarFlyoutGraphTimeSpanSeconds,
                SensorGraphScope.WidgetBoard => SettingsService.Instance.WidgetBoardGraphTimeSpanSeconds,
                _ => SettingsService.Instance.GraphTimeSpanSeconds
            };
        }

        // points to cover timeSpanSeconds at the interval; 30s at 500ms = 60
        private static int CalculatePointCount(double timeSpanSeconds, int intervalMs)
        {
            return Math.Max(1, (int)Math.Round(timeSpanSeconds * 1000.0 / intervalMs));
        }

        private void ResizeSensorData(int newCount)
        {
            int currentCount = SensorData.Count;

            if (newCount > currentCount)
            {
                // growing: zero points come in on the left
                int pointsToAdd = newCount - currentCount;
                for (int i = 0; i < pointsToAdd; i++)
                {
                    SensorData.Insert(0, 0.0);
                }
            }
            else if (newCount < currentCount)
            {
                // shrinking: the oldest points go
                int pointsToRemove = currentCount - newCount;
                for (int i = 0; i < pointsToRemove; i++)
                {
                    SensorData.RemoveAt(0);
                }
            }
        }

        // the value color against the threshold; a new brush only when the color changes
        // (a brush per tick for every graph of the app piles up native brushes the GC collects late, and every new one
        // makes each panel showing the graph re-run all its bindings)
        private void RecalculateColor(bool force = false)
        {
            bool isActive = Threshold.IsBreached(_currentRaw);
            Windows.UI.Color thresholdColor = isActive ? Threshold.Color : default;

            if (!force && _currentValueColor != null && isActive == IsThresholdColorActive && thresholdColor == _currentValueThresholdColor) return;

            IsThresholdColorActive = isActive;
            _currentValueThresholdColor = thresholdColor;
            CurrentValueColor = isActive
                ? new SolidColorBrush(Threshold.Color)
                : DefaultTextColor.Resolve();
        }

        // the end SensorScales gives a graph of the graphs page, looked up once
        private SensorScale ResolveScale()
        {
            if (_isScaleResolved || Scope != SensorGraphScope.Performance) return _scale;
            _isScaleResolved = true;

            _scale = SensorScales.Find(SensorId);
            if (_scale is { Kind: SensorScaleKind.Shared, IsRoundedUp: false })
            {
                _sharedEnd = SharedScaleEnd.For("graphs", _scale);
                _sharedEnd.EndChanged += OnSharedEndChanged;
            }
            return _scale;
        }

        // on every value:
        // - a fixed end or a whole goes in as the y-axis override once it is known, again when the whole moves (the
        //   memory total)
        // - a shared one takes the highest point of this graph into its group
        // (the data counters are bars on one SharedBarMaximum, not graphs)
        private void ApplyScale()
        {
            var scale = ResolveScale();
            if (scale == null) return;

            if (_sharedEnd != null)
            {
                _sharedEnd.Report(this, SensorData.Max() ?? 0);
                SharedAutoMax = _sharedEnd.End; // also when joining a group whose end stays where it is
                return;
            }

            if (scale.End?.Invoke() is double end && !end.Equals(_appliedScaleEnd))
            {
                _appliedScaleEnd = end;
                ApplyViewOverrides(null, null, null);
            }
        }

        private void OnSharedEndChanged(object sender, EventArgs e) => SharedAutoMax = _sharedEnd.End;

        // the y-axis maximum as the text of the max label: the highest point while auto scaled, the manual limit
        // otherwise, in the scaled unit
        private void UpdateYMaxDisplay()
        {
            if (IsAutoScaled)
            {
                // the highest point, 0 while empty; the lowest for a series below zero, the end of its range
                double currentHighestPoint = SensorData.Max() ?? 0;
                if (_sharedAutoMax > currentHighestPoint) currentHighestPoint = _sharedAutoMax;
                if (currentHighestPoint <= 0) currentHighestPoint = Math.Min(SensorData.Min() ?? 0, 0);
                var (scaledValue, unit) = SensorUnitFormatter.Scale(currentHighestPoint, SensorType);
                ActualYMaxText = Decimals.HasValue ? SensorUnitFormatter.FormatNumber(scaledValue, Decimals) : $"{scaledValue:0.0}";
                ActualYMaxUnit = unit;
            }
            else
            {
                // a manual limit, in the decimals of the scope; on automatic decimals with one decimal once scaled to
                // a larger unit (GHz, GB), and whole in the base unit or a smaller one
                var (scaledValue, unit) = SensorUnitFormatter.Scale(ManualYMax, SensorType);
                double baseValue = SensorUnitFormatter.ScaleToUnit(ManualYMax, SensorType, SensorUnitFormatter.GetUnit(SensorType));
                ActualYMaxText = Decimals.HasValue ? SensorUnitFormatter.FormatNumber(scaledValue, Decimals)
                    : Math.Abs(scaledValue) >= Math.Abs(baseValue) ? scaledValue.ToString("0")
                    : $"{scaledValue:0.0}";
                ActualYMaxUnit = unit;
            }
        }

        // the color source of this surface (widget and taskbar can differ) to a color; Hardware falls back to the
        // accent without a category (the performance page passes a GraphHardwareKind instead)
        private ThemeColorPair ResolveGraphColor(GraphColorSource source, Windows.UI.Color customColor)
        {
            if (source == GraphColorSource.SensorType && SensorTypeGroupInfo.TryGetColors(SensorType, SensorName, out var typeColors))
            {
                return typeColors;
            }

            if (source == GraphColorSource.Hardware && HardwareKind != HardwareGroupKind.Other)
            {
                return HardwareGroupInfo.GetProfile(HardwareKind).Colors;
            }

            if (source == GraphColorSource.Custom)
            {
                return new ThemeColorPair(customColor);
            }

            return new ThemeColorPair((Windows.UI.Color)Application.Current.Resources["SystemAccentColor"]);
        }


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
