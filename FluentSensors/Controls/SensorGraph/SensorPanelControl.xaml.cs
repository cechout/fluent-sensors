using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

using FluentSensors.Common.Localization;
using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.SensorGraph
{
    // the sensor panel:
    // composable chrome around a SensorGraphControl; every optional piece (title row, status row, y-axis and threshold
    // controls, tap actions) is its own property, set in XAML in any combination
    // - GraphTapAction and ButtonTapAction pick what a tap on the graph or the status row button does
    // - once either is ShowFlyout, the threshold flyout badge replaces the button control panel
    public sealed partial class SensorPanelControl : UserControl
    {
        // === fields ===

        // true shows the switch UI for a slot with one candidate too, false shows plain text there
        private const bool ShowSwitchUiForSingleCandidate = true;

        // graph-color card background alpha (UseGraphColorCardBackground)
        private const byte GraphColorCardBackgroundAlphaDark = 44;
        private const byte GraphColorCardBackgroundAlphaLight = 44;

        // control panel slide; the hosts width animates, so the graph between them resizes along (same curve both ways)
        private const int ControlPanelSlideDurationMs = 160;
        private const EasingMode ControlPanelSlideEasing = EasingMode.EaseInOut;
        private Storyboard? _yAxisControlsStoryboard;
        private Storyboard? _thresholdControlsStoryboard;


        // === constructor ===

        public SensorPanelControl()
        {
            InitializeComponent();

            // the graph color and the card background alpha depend on the theme, and their
            // x:Bind does not re-run on its own
            ActualThemeChanged += (s, e) => Bindings.Update();

            // a graph with a hardware of its own reads the sensor type colors switch itself; (re-read on Loaded for a
            // change while off screen)
            Loaded += (s, e) =>
            {
                SettingsService.Instance.PerformanceSensorTypeColorsChanged -= OnSensorTypeColorsChanged;
                SettingsService.Instance.PerformanceSensorTypeColorsChanged += OnSensorTypeColorsChanged;
                SubscribeToViewModel(ViewModel);
                Bindings.Update();
            };
            Unloaded += (s, e) =>
            {
                SettingsService.Instance.PerformanceSensorTypeColorsChanged -= OnSensorTypeColorsChanged;
                UnsubscribeFromViewModel();
            };

            // a gated graph (a hidden view, a minimized window) takes the per-tick binding refresh with it; one refresh
            // catches up when it renders again
            GraphControl.RenderingActiveChanged += (s, e) =>
            {
                if (!GraphControl.IsRenderingActive || !_hasMissedBindingsUpdate) return;

                _hasMissedBindingsUpdate = false;
                Bindings.Update();
            };
        }

        // the ViewModel this panel listens to; only while loaded, or a long lived sensor would keep a panel that left
        // the tree alive and refreshing for good
        private SensorGraphViewModel _subscribedViewModel;

        // a refresh skipped while the graph was gated, see OnViewModelPropertyChanged
        private bool _hasMissedBindingsUpdate;

        private void SubscribeToViewModel(SensorGraphViewModel viewModel)
        {
            if (ReferenceEquals(_subscribedViewModel, viewModel)) return;

            UnsubscribeFromViewModel();
            if (viewModel == null) return;

            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _subscribedViewModel = viewModel;
        }

        private void UnsubscribeFromViewModel()
        {
            if (_subscribedViewModel == null) return;

            _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedViewModel = null;
        }


        // === dependency properties ===

        public SensorGraphViewModel ViewModel
        {
            get => (SensorGraphViewModel)GetValue(ViewModelProperty);
            set => SetValue(ViewModelProperty, value);
        }
        public static readonly DependencyProperty ViewModelProperty =
            DependencyProperty.Register(
                nameof(ViewModel),
                typeof(SensorGraphViewModel),
                typeof(SensorPanelControl),
                new PropertyMetadata(null, OnOverrideChanged));

        // known alternatives for this slot; null means this panel never switches at all
        public ObservableCollection<SensorSwitchCandidate> SwitchCandidates
        {
            get => (ObservableCollection<SensorSwitchCandidate>)GetValue(SwitchCandidatesProperty);
            set => SetValue(SwitchCandidatesProperty, value);
        }
        public static readonly DependencyProperty SwitchCandidatesProperty =
            DependencyProperty.Register(
                nameof(SwitchCandidates),
                typeof(ObservableCollection<SensorSwitchCandidate>),
                typeof(SensorPanelControl),
                new PropertyMetadata(null, OnSwitchCandidatesChanged));

        private static void OnSwitchCandidatesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorPanelControl panel) return;

            // candidates can bind after ViewModel (XAML attribute order), so the overrides are re-applied for
            // a candidates own Y-axis max
            panel.ApplyOverridesToViewModel();
            panel.SyncSwitchSelection();
        }

        // a title row above everything, the sensor name only
        public bool ShowTitleRow
        {
            get => (bool)GetValue(ShowTitleRowProperty);
            set => SetValue(ShowTitleRowProperty, value);
        }
        public static readonly DependencyProperty ShowTitleRowProperty =
            DependencyProperty.Register(
                nameof(ShowTitleRow),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // name and unit in the status row instead of the name only
        public bool ShowUnitInStatusRow
        {
            get => (bool)GetValue(ShowUnitInStatusRowProperty);
            set => SetValue(ShowUnitInStatusRowProperty, value);
        }
        public static readonly DependencyProperty ShowUnitInStatusRowProperty =
            DependencyProperty.Register(
                nameof(ShowUnitInStatusRow),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // inline status row; toggle button, Y-max, sensor name, current value
        public bool ShowStatusRow
        {
            get => (bool)GetValue(ShowStatusRowProperty);
            set => SetValue(ShowStatusRowProperty, value);
        }
        public static readonly DependencyProperty ShowStatusRowProperty =
            DependencyProperty.Register(
                nameof(ShowStatusRow),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // extra DIP the status row content moves in from both sides: the toggle button grows by it on each side, so
        // its box keeps its edge while its glyph moves in, and the value moves in by it (the flyout, on the 16 DIP
        // content line of the compact quick settings pages)
        public double StatusRowInset
        {
            get => (double)GetValue(StatusRowInsetProperty);
            set => SetValue(StatusRowInsetProperty, value);
        }
        public static readonly DependencyProperty StatusRowInsetProperty =
            DependencyProperty.Register(
                nameof(StatusRowInset),
                typeof(double),
                typeof(SensorPanelControl),
                new PropertyMetadata(0.0, (d, e) => ((SensorPanelControl)d).ApplyStatusRowInset()));

        private const double ToggleButtonWidth = 32;
        private const double ToggleColumnWidth = 36; // the button and a 4 DIP gap to the name
        private const double ValueTextRightPadding = 7.4;

        private void ApplyStatusRowInset()
        {
            double inset = StatusRowInset;
            PanelToggleButton.Width = ToggleButtonWidth + (2 * inset);
            ToggleColumn.Width = new GridLength(ToggleColumnWidth + (2 * inset));
            StatusValueText.Padding = new Thickness(0, 0, ValueTextRightPadding + inset, 0);
            CompactValueText.Padding = StatusValueText.Padding;
        }

        // the status row without toggle button and switch UI, for a read-only tile; needs ShowStatusRow too
        public bool ShowCompactStatusRow
        {
            get => (bool)GetValue(ShowCompactStatusRowProperty);
            set => SetValue(ShowCompactStatusRowProperty, value);
        }
        public static readonly DependencyProperty ShowCompactStatusRowProperty =
            DependencyProperty.Register(
                nameof(ShowCompactStatusRow),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // what a tap on the graph does; (None by default)
        public TapAction GraphTapAction
        {
            get => (TapAction)GetValue(GraphTapActionProperty);
            set => SetValue(GraphTapActionProperty, value);
        }
        public static readonly DependencyProperty GraphTapActionProperty =
            DependencyProperty.Register(
                nameof(GraphTapAction),
                typeof(TapAction),
                typeof(SensorPanelControl),
                new PropertyMetadata(TapAction.None));

        // what a tap on the status row button does; (TogglePanel by default)
        public TapAction ButtonTapAction
        {
            get => (TapAction)GetValue(ButtonTapActionProperty);
            set => SetValue(ButtonTapActionProperty, value);
        }
        public static readonly DependencyProperty ButtonTapActionProperty =
            DependencyProperty.Register(
                nameof(ButtonTapAction),
                typeof(TapAction),
                typeof(SensorPanelControl),
                new PropertyMetadata(TapAction.TogglePanel));

        // sensor name for the not-found placeholder while ViewModel is null
        public string PlaceholderSensorName
        {
            get => (string)GetValue(PlaceholderSensorNameProperty);
            set => SetValue(PlaceholderSensorNameProperty, value);
        }
        public static readonly DependencyProperty PlaceholderSensorNameProperty =
            DependencyProperty.Register(
                nameof(PlaceholderSensorName),
                typeof(string),
                typeof(SensorPanelControl),
                new PropertyMetadata(string.Empty));

        // unit next to PlaceholderSensorName
        public string PlaceholderUnit
        {
            get => (string)GetValue(PlaceholderUnitProperty);
            set => SetValue(PlaceholderUnitProperty, value);
        }
        public static readonly DependencyProperty PlaceholderUnitProperty =
            DependencyProperty.Register(
                nameof(PlaceholderUnit),
                typeof(string),
                typeof(SensorPanelControl),
                new PropertyMetadata(string.Empty));

        // whether the threshold badge shows in flyout mode; false keeps the tap-to-flyout without the badge
        public bool ShowThresholdFlyoutIndicator
        {
            get => (bool)GetValue(ShowThresholdFlyoutIndicatorProperty);
            set => SetValue(ShowThresholdFlyoutIndicatorProperty, value);
        }
        public static readonly DependencyProperty ShowThresholdFlyoutIndicatorProperty =
            DependencyProperty.Register(
                nameof(ShowThresholdFlyoutIndicator),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(true));

        // Y-axis buttons in the control panel; increase, decrease, auto
        public bool ShowYAxisControls
        {
            get => (bool)GetValue(ShowYAxisControlsProperty);
            set => SetValue(ShowYAxisControlsProperty, value);
        }
        public static readonly DependencyProperty ShowYAxisControlsProperty =
            DependencyProperty.Register(
                nameof(ShowYAxisControls),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // threshold buttons in the control panel; increase, decrease, enable, direction, color
        public bool ShowThresholdControls
        {
            get => (bool)GetValue(ShowThresholdControlsProperty);
            set => SetValue(ShowThresholdControlsProperty, value);
        }
        public static readonly DependencyProperty ShowThresholdControlsProperty =
            DependencyProperty.Register(
                nameof(ShowThresholdControls),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // a small gray "name (unit)" label inside the graph, top left; (independent of the title and status rows)
        public bool ShowGraphLabel
        {
            get => (bool)GetValue(ShowGraphLabelProperty);
            set => SetValue(ShowGraphLabelProperty, value);
        }
        public static readonly DependencyProperty ShowGraphLabelProperty =
            DependencyProperty.Register(
                nameof(ShowGraphLabel),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // the text height a host centers over a compact card, see SensorGraphControl.LevelBarTextHeight
        public double LevelBarTextHeight
        {
            get => (double)GetValue(LevelBarTextHeightProperty);
            set => SetValue(LevelBarTextHeightProperty, value);
        }
        public static readonly DependencyProperty LevelBarTextHeightProperty =
            DependencyProperty.Register(
                nameof(LevelBarTextHeight),
                typeof(double),
                typeof(SensorPanelControl),
                new PropertyMetadata(double.NaN));

        // the sensor name in the graph header overlay
        public bool ShowGraphName
        {
            get => (bool)GetValue(ShowGraphNameProperty);
            set => SetValue(ShowGraphNameProperty, value);
        }
        public static readonly DependencyProperty ShowGraphNameProperty =
            DependencyProperty.Register(
                nameof(ShowGraphName),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(true));

        // the current value in the graph header overlay
        public bool ShowGraphCurrentValue
        {
            get => (bool)GetValue(ShowGraphCurrentValueProperty);
            set => SetValue(ShowGraphCurrentValueProperty, value);
        }
        public static readonly DependencyProperty ShowGraphCurrentValueProperty =
            DependencyProperty.Register(
                nameof(ShowGraphCurrentValue),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(true));

        // the hardware whose color this instance carries, whatever the surface color setting; Other = none, the
        // setting decides
        public HardwareGroupKind GraphHardwareKind
        {
            get => (HardwareGroupKind)GetValue(GraphHardwareKindProperty);
            set => SetValue(GraphHardwareKindProperty, value);
        }
        public static readonly DependencyProperty GraphHardwareKindProperty =
            DependencyProperty.Register(
                nameof(GraphHardwareKind),
                typeof(HardwareGroupKind),
                typeof(SensorPanelControl),
                new PropertyMetadata(HardwareGroupKind.Other));

        // when the sensor type color replaces the one of GraphHardwareKind
        public SensorTypeColorRule SensorTypeColor
        {
            get => (SensorTypeColorRule)GetValue(SensorTypeColorProperty);
            set => SetValue(SensorTypeColorProperty, value);
        }
        public static readonly DependencyProperty SensorTypeColorProperty =
            DependencyProperty.Register(
                nameof(SensorTypeColor),
                typeof(SensorTypeColorRule),
                typeof(SensorPanelControl),
                new PropertyMetadata(SensorTypeColorRule.BySetting));

        // history shown by this graph, independent of the setting; NaN = no override
        public double GraphTimeSpanOverrideSeconds
        {
            get => (double)GetValue(GraphTimeSpanOverrideSecondsProperty);
            set => SetValue(GraphTimeSpanOverrideSecondsProperty, value);
        }
        public static readonly DependencyProperty GraphTimeSpanOverrideSecondsProperty =
            DependencyProperty.Register(
                nameof(GraphTimeSpanOverrideSeconds),
                typeof(double),
                typeof(SensorPanelControl),
                new PropertyMetadata(double.NaN, OnOverrideChanged));

        // Inherit = no override; (the persisted IsAutoScaled state applies)
        public BoolOverride IsAutoScaledOverride
        {
            get => (BoolOverride)GetValue(IsAutoScaledOverrideProperty);
            set => SetValue(IsAutoScaledOverrideProperty, value);
        }
        public static readonly DependencyProperty IsAutoScaledOverrideProperty =
            DependencyProperty.Register(
                nameof(IsAutoScaledOverride),
                typeof(BoolOverride),
                typeof(SensorPanelControl),
                new PropertyMetadata(BoolOverride.Inherit, OnOverrideChanged));

        // NaN = no override
        public double ManualYMaxOverride
        {
            get => (double)GetValue(ManualYMaxOverrideProperty);
            set => SetValue(ManualYMaxOverrideProperty, value);
        }
        public static readonly DependencyProperty ManualYMaxOverrideProperty =
            DependencyProperty.Register(
                nameof(ManualYMaxOverride),
                typeof(double),
                typeof(SensorPanelControl),
                new PropertyMetadata(double.NaN, OnOverrideChanged));

        // ManualYMaxOverride is computed (the total memory), not a default: forced, and the y-axis buttons greyed out
        public bool IsYMaxComputed
        {
            get => (bool)GetValue(IsYMaxComputedProperty);
            set => SetValue(IsYMaxComputedProperty, value);
        }
        public static readonly DependencyProperty IsYMaxComputedProperty =
            DependencyProperty.Register(
                nameof(IsYMaxComputed),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false, OnOverrideChanged));

        // pass-through to SensorGraphControl.ThresholdLabelAlwaysVisible; visual only, never persisted
        public bool ThresholdLabelAlwaysVisible
        {
            get => (bool)GetValue(ThresholdLabelAlwaysVisibleProperty);
            set => SetValue(ThresholdLabelAlwaysVisibleProperty, value);
        }
        public static readonly DependencyProperty ThresholdLabelAlwaysVisibleProperty =
            DependencyProperty.Register(
                nameof(ThresholdLabelAlwaysVisible),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(true));

        // pass-through to SensorGraphControl.ShowCardBackground; off for a consumer that draws its own card
        public bool ShowGraphCardBackground
        {
            get => (bool)GetValue(ShowGraphCardBackgroundProperty);
            set => SetValue(ShowGraphCardBackgroundProperty, value);
        }
        public static readonly DependencyProperty ShowGraphCardBackgroundProperty =
            DependencyProperty.Register(
                nameof(ShowGraphCardBackground),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(true, OnCardBackgroundVisibilityChanged));

        // re-runs the bindings: the CardBackgroundOverride x:Bind does not re-run on its own when this changes after
        // load (like the theme in the constructor)
        private static void OnCardBackgroundVisibilityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorPanelControl panel) panel.Bindings.Update();
        }

        // pass-through to SensorGraphControl.CardBorderOverride; false = transparent
        public bool ShowGraphCardBorder
        {
            get => (bool)GetValue(ShowGraphCardBorderProperty);
            set => SetValue(ShowGraphCardBorderProperty, value);
        }
        public static readonly DependencyProperty ShowGraphCardBorderProperty =
            DependencyProperty.Register(
                nameof(ShowGraphCardBorder),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(true));

        // the card background as an alpha tint of the graph color, see GraphColorCardBackgroundAlphaDark
        public bool UseGraphColorCardBackground
        {
            get => (bool)GetValue(UseGraphColorCardBackgroundProperty);
            set => SetValue(UseGraphColorCardBackgroundProperty, value);
        }
        public static readonly DependencyProperty UseGraphColorCardBackgroundProperty =
            DependencyProperty.Register(
                nameof(UseGraphColorCardBackground),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(false));

        // pass-through to SensorGraphControl.IsHoverEnabled; false for a decorative graph (no
        // hover circle, no value label)
        public bool IsGraphHoverEnabled
        {
            get => (bool)GetValue(IsGraphHoverEnabledProperty);
            set => SetValue(IsGraphHoverEnabledProperty, value);
        }
        public static readonly DependencyProperty IsGraphHoverEnabledProperty =
            DependencyProperty.Register(
                nameof(IsGraphHoverEnabled),
                typeof(bool),
                typeof(SensorPanelControl),
                new PropertyMetadata(true));

        // ViewModel or one of the three overrides changed; re-applies all of them, so XAML
        // attribute order does not matter
        private static void OnOverrideChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorPanelControl panel) return;

            panel.ApplyOverridesToViewModel();

            // the x:Bind path to SensorGraphControl.Values (ViewModel.SensorData) is not re-evaluated once ViewModel is
            // null and would keep showing the previous sensor, so the chart is cleared here
            if (e.Property == ViewModelProperty && e.NewValue == null)
            {
                panel.GraphControl.Values = new ObservableCollection<double?>();
            }

            if (e.Property == ViewModelProperty) panel.SyncSwitchSelection();

            // another sensor brings its own panel state, shown as is
            if (e.Property == ViewModelProperty) panel.ApplyControlPanelState(animate: false);

            // --- workaround: x:Bind function bindings track only their argument path ---
            // problem: a function binding never sees what the function body reads; the GetXOrPlaceholder functions take
            // ViewModel itself (to survive a null one), so x:Bind reruns them only when ViewModel is swapped, never when
            // its values change on every tick
            // fix: Bindings.Update() on the ViewModels PropertyChanged; the old one is unsubscribed, so a switched-away
            // sensor does not keep this control alive (and a panel off the tree listens to none, see SubscribeToViewModel)
            if (e.Property == ViewModelProperty)
            {
                if (panel.IsLoaded) panel.SubscribeToViewModel(e.NewValue as SensorGraphViewModel);
                else panel.UnsubscribeFromViewModel();
            }
        }

        // the overrides of this panel, handed to the ViewModel as view overrides:
        // - time range
        // - auto scale
        // - y-axis max
        private void ApplyOverridesToViewModel()
        {
            double? graphTimeSpanSeconds = double.IsNaN(GraphTimeSpanOverrideSeconds) ? (double?)null : GraphTimeSpanOverrideSeconds;

            bool? isAutoScaled = IsAutoScaledOverride switch
            {
                BoolOverride.True => true,
                BoolOverride.False => false,
                _ => null
            };

            double? panelYMax = double.IsNaN(ManualYMaxOverride) ? (double?)null : ManualYMaxOverride;

            // a switch candidate can carry its own Y-axis max (Free Space scaling to the drive Total Space); for the
            // active sensor that wins and turns manual scaling on
            var candidate = GetActiveCandidate();
            double? candidateYMax = candidate?.YMaxOverride;
            double? manualYMax = candidateYMax ?? panelYMax;
            bool isYMaxComputed = candidateYMax.HasValue ? candidate.IsYMaxComputed : IsYMaxComputed && panelYMax.HasValue;
            if (candidateYMax.HasValue) isAutoScaled = false;

            ViewModel?.ApplyViewOverrides(graphTimeSpanSeconds, isAutoScaled, manualYMax, isYMaxComputed);
        }

        // the candidate matching the active ViewModel, if there is one
        private SensorSwitchCandidate GetActiveCandidate()
        {
            if (ViewModel == null || SwitchCandidates == null) return null;
            return SwitchCandidates.FirstOrDefault(c => c.SensorId == ViewModel.SensorId);
        }


        // === bindable helper surfaces ===

        // the chart row and its buttons; collapsed while ViewModel is null (the hardware does not report the sensor),
        // the status row stays with placeholders
        private Visibility GetContentVisibility(SensorGraphViewModel viewModel) =>
            viewModel == null ? Visibility.Collapsed : Visibility.Visible;

        // only with a real sensor; (no placeholder variant, unlike the status row)
        private Visibility GetTitleRowVisibility(bool showTitleRow, SensorGraphViewModel viewModel) =>
            showTitleRow && viewModel != null ? Visibility.Visible : Visibility.Collapsed;

        private Visibility GetNotFoundVisibility(SensorGraphViewModel viewModel) =>
            viewModel == null ? Visibility.Visible : Visibility.Collapsed;

        // name and unit come from the consumer, a null ViewModel has none
        private string FormatNotFoundMessage(string sensorName, string unit)
        {
            return AppStrings.Format("SensorPanel_NotFound", string.IsNullOrEmpty(unit) ? sensorName : $"{sensorName} ({unit})");
        }

        private Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

        // status row placeholder while ViewModel is null; the row keeps its place (a start
        // page tile for a missing sensor)
        private string GetTextOrPlaceholder(string value) => string.IsNullOrEmpty(value) ? "--" : value;

        // --- workaround: x:Bind skips function calls whose argument path runs through null ---
        // problem: with a function argument path like ViewModel.ActualYMaxText and a null ViewModel, x:Bind never calls
        // the function and leaves the target at its default (confirmed platform bug):
        // https://github.com/microsoft/microsoft-ui-xaml/issues/2166
        // fix: pass ViewModel itself and navigate null-safe inside the method
        // (this one: the y-max with its unit, "1.5 GB/s", or the placeholder)
        private string GetYMaxOrPlaceholder(SensorGraphViewModel viewModel)
        {
            string text = viewModel?.ActualYMaxText;
            if (string.IsNullOrEmpty(text)) return GetTextOrPlaceholder(text);

            return string.IsNullOrEmpty(viewModel.ActualYMaxUnit) ? text : $"{text} {viewModel.ActualYMaxUnit}";
        }

        // one of the two y-max places, by the surface setting; beside the title without a view model
        private Visibility GetYMaxBesideTitleVisibility(SensorGraphViewModel viewModel) =>
            viewModel?.IsYMaxBesideValue == true ? Visibility.Collapsed : Visibility.Visible;

        private Visibility GetYMaxBesideValueVisibility(SensorGraphViewModel viewModel) =>
            viewModel?.IsYMaxBesideValue == true ? Visibility.Visible : Visibility.Collapsed;

        private string GetCurrentValueOrPlaceholder(SensorGraphViewModel viewModel) => GetTextOrPlaceholder(viewModel?.CurrentValueText);

        // the plain value color follows this controls ActualTheme, since the taskbar widget (Windows theme)
        // and the flyout (app theme) render the same view models; a threshold color is theme independent
        // and comes from the view model
        private Brush GetCurrentValueColorOrDefault(SensorGraphViewModel viewModel)
        {
            if (viewModel != null && viewModel.IsThresholdColorActive) return viewModel.CurrentValueColor;

            return DefaultTextColor.ForTheme(ActualTheme == ElementTheme.Dark);
        }

        // a missing sensor keeps its name from PlaceholderSensorName; only value and y-axis fall back to "--"
        private string GetStatusRowTitleOrPlaceholder(bool showUnit, SensorGraphViewModel viewModel, string placeholderName, string placeholderUnit)
        {
            if (viewModel != null) return GetTextOrPlaceholder(GetStatusRowTitle(showUnit, viewModel.SensorName, viewModel.DisplayNameWithUnit));

            if (string.IsNullOrEmpty(placeholderName)) return "--";

            string placeholderNameWithUnit = string.IsNullOrEmpty(placeholderUnit) ? placeholderName : $"{placeholderName} ({placeholderUnit})";
            return GetStatusRowTitle(showUnit, placeholderName, placeholderNameWithUnit);
        }

        // the source icon behind the title; nothing while the panel shows a placeholder
        private string GetSourceIconSensorId(SensorGraphViewModel viewModel) => viewModel?.SensorId ?? "";

        private string GetSourceIconName(SensorGraphViewModel viewModel) => SensorSourceIcon.GetName(viewModel?.SensorId);

        private Brush GetBrushOrDefault(Brush value) => value ?? DefaultTextColor.Resolve();

        // the two status row variants are exclusive; compact wins
        private Visibility GetStandardStatusRowVisibility(bool showStatusRow, bool showCompactStatusRow) =>
            showStatusRow && !showCompactStatusRow ? Visibility.Visible : Visibility.Collapsed;

        private Visibility GetCompactStatusRowVisibility(bool showStatusRow, bool showCompactStatusRow) =>
            showStatusRow && showCompactStatusRow ? Visibility.Visible : Visibility.Collapsed;

        private string GetStatusRowTitle(bool showUnit, string name, string nameWithUnit)
        {
            return showUnit ? nameWithUnit : name;
        }

        // switch button and its plain text fallback share one cell
        private Visibility GetSwitchButtonVisibility(ObservableCollection<SensorSwitchCandidate> candidates)
        {
            return IsSwitchUiActive(candidates) ? Visibility.Visible : Visibility.Collapsed;
        }

        private Visibility GetSwitchTextVisibility(ObservableCollection<SensorSwitchCandidate> candidates)
        {
            return IsSwitchUiActive(candidates) ? Visibility.Collapsed : Visibility.Visible;
        }

        // null never shows the switch UI; with one candidate ShowSwitchUiForSingleCandidate decides
        private bool IsSwitchUiActive(ObservableCollection<SensorSwitchCandidate> candidates)
        {
            if (candidates == null) return false;
            return candidates.Count > 1 || ShowSwitchUiForSingleCandidate;
        }

        // either tap opens the flyout badge; (badge and button control panel are exclusive, this governs both)
        private bool IsFlyoutModeActive(TapAction graphTapAction, TapAction buttonTapAction)
        {
            return graphTapAction == TapAction.ShowFlyout || buttonTapAction == TapAction.ShowFlyout;
        }

        // Y-axis and threshold controls share the control panel; flyout mode collapses both,
        // whatever Show*Controls says
        // (the open state itself sits on the hosts around them, see ApplyControlPanelState)
        private Visibility GetYAxisControlsVisibility(bool showYAxisControls, TapAction graphTapAction, TapAction buttonTapAction)
        {
            return showYAxisControls && !IsFlyoutModeActive(graphTapAction, buttonTapAction) ? Visibility.Visible : Visibility.Collapsed;
        }

        private Visibility GetThresholdControlsVisibility(bool showThresholdControls, TapAction graphTapAction, TapAction buttonTapAction)
        {
            return showThresholdControls && !IsFlyoutModeActive(graphTapAction, buttonTapAction) ? Visibility.Visible : Visibility.Collapsed;
        }

        // the badge only when a tap opens it
        private Visibility GetThresholdFlyoutVisibility(TapAction graphTapAction, TapAction buttonTapAction)
        {
            return IsFlyoutModeActive(graphTapAction, buttonTapAction) ? Visibility.Visible : Visibility.Collapsed;
        }

        // the automatic color, or for an instance with a hardware of its own that hardware color or the sensor type
        // color; in the value of the applied theme
        private Windows.UI.Color GetEffectiveGraphColor(HardwareGroupKind hardwareKind, SensorTypeColorRule sensorTypeColor, ThemeColorPair autoColor)
        {
            if (hardwareKind == HardwareGroupKind.Other) return autoColor.ForTheme(IsDarkTheme());

            bool useSensorTypeColor = sensorTypeColor switch
            {
                SensorTypeColorRule.Always => true,
                SensorTypeColorRule.Never => false,
                _ => SettingsService.Instance.PerformanceUseSensorTypeColors
            };

            // a type without a group color keeps the hardware one
            ThemeColorPair colors = useSensorTypeColor && SensorTypeGroupInfo.TryGetColors(ViewModel?.SensorType ?? "", ViewModel?.SensorName, out var typeColors)
                ? typeColors
                : HardwareGroupInfo.GetProfile(hardwareKind).Colors;

            return colors.ForTheme(IsDarkTheme());
        }

        // badge opacity; visibility stays with flyout mode, so the badge keeps its place and ShowFlyout() keeps working
        private double BoolToOpacity(bool value) => value ? 1.0 : 0.0;

        // ShowGraphCardBackground and UseGraphColorCardBackground into SensorGraphControl.CardBackgroundOverride:
        // showBackground = false -> transparent
        // useGraphColor = true   -> theme-dependent alpha tint of the graph color
        // default                -> null (the themed card background)
        private Windows.UI.Color? GetEffectiveCardBackground(bool showBackground, bool useGraphColor, HardwareGroupKind hardwareKind, SensorTypeColorRule sensorTypeColor, ThemeColorPair autoColor)
        {
            if (!showBackground)
            {
                return Windows.UI.Color.FromArgb(0, 0, 0, 0);
            }

            if (useGraphColor)
            {
                Windows.UI.Color effectiveGraphColor = GetEffectiveGraphColor(hardwareKind, sensorTypeColor, autoColor);
                byte alpha = IsDarkTheme() ? GraphColorCardBackgroundAlphaDark : GraphColorCardBackgroundAlphaLight;
                return Windows.UI.Color.FromArgb(alpha, effectiveGraphColor.R, effectiveGraphColor.G, effectiveGraphColor.B);
            }

            return null;
        }

        // ActualTheme, not the app setting, so a window with its own theme (the taskbar widget follows Windows) is
        // right; the constructor re-runs the bindings on a change
        private bool IsDarkTheme()
        {
            return ActualTheme == ElementTheme.Dark;
        }

        private Windows.UI.Color? BoolToCardBorderOverride(bool showBorder) =>
            showBorder ? null : Windows.UI.Color.FromArgb(0, 0, 0, 0);


        // === event handlers ===

        private void OnSensorTypeColorsChanged() => Bindings.Update();

        // refreshes the bindings of the panel when the ViewModel changes, see the workaround in OnOverrideChanged;
        // runs every tick, several times, and is skipped while the graph is gated off, since nobody sees the panel then
        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SensorGraphViewModel.ControlPanelVisibility))
            {
                ApplyControlPanelState(animate: IsLoaded);
            }

            if (!GraphControl.IsRenderingActive)
            {
                _hasMissedBindingsUpdate = true;
                return;
            }

            Bindings.Update();
        }

        // the part of the panel outside the host is cut off; the left panel keeps its right edge on the graph, so
        // it slides in from the left; the right one sits on the graphs edge anyway and slides in from the right
        private void ControlPanelHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var host = (FrameworkElement)sender;
            host.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

            if (host == YAxisControlsHost)
            {
                YAxisControlsTransform.X = e.NewSize.Width - GetPanelWidth(YAxisControls);
            }
        }

        private void GraphControl_Tapped(object sender, TappedRoutedEventArgs e)
        {
            ExecuteTapAction(GraphTapAction);
        }

        private void ToggleButton_Click(object sender, RoutedEventArgs e)
        {
            ExecuteTapAction(ButtonTapAction);
        }

        // keeps the closed combobox text on the active sensor
        private void SwitchCandidateComboBox_DropDownOpened(object sender, object e)
        {
            SyncSwitchSelection();
        }

        private void SwitchButton_Click(object sender, RoutedEventArgs e)
        {
            SwitchCandidateComboBox.IsDropDownOpen = true;
        }

        // the closing combobox takes the focus, invisible but still under the arrow keys;
        // queued after that, the focus goes back to the switch button
        private void SwitchCandidateComboBox_DropDownClosed(object sender, object e)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (SwitchCandidateComboBox.FocusState != FocusState.Unfocused) SwitchButton.Focus(FocusState.Programmatic);
            });
        }

        // resolves the pick (its graph is built once, then cached) into ViewModel
        private void SwitchCandidateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SwitchCandidateComboBox.SelectedItem is not SensorSwitchCandidate candidate) return;
            if (ViewModel != null && candidate.SensorId == ViewModel.SensorId) return;

            ViewModel = candidate.Resolve();
        }


        // === private helpers ===

        private void ExecuteTapAction(TapAction action)
        {
            switch (action)
            {
                case TapAction.TogglePanel:
                    ViewModel?.ToggleControlPanel();
                    break;
                case TapAction.ShowFlyout:
                    ThresholdFlyoutBadge.ShowFlyout();
                    break;
            }
        }

        // opens or closes both panel hosts; a closed host is collapsed, so its buttons leave the tab order
        private void ApplyControlPanelState(bool animate)
        {
            bool isOpen = ViewModel?.ControlPanelVisibility == Visibility.Visible;

            _yAxisControlsStoryboard = SetControlPanelOpen(YAxisControlsHost, GetPanelWidth(YAxisControls), isOpen, animate, _yAxisControlsStoryboard);
            _thresholdControlsStoryboard = SetControlPanelOpen(ThresholdControlsHost, GetPanelWidth(ThresholdControls), isOpen, animate, _thresholdControlsStoryboard);
        }

        // slides the host width from where it is now, so a toggle during a running slide turns around smoothly; once
        // open the width goes back to auto and follows the content
        private static Storyboard? SetControlPanelOpen(FrameworkElement host, double panelWidth, bool isOpen, bool animate, Storyboard? running)
        {
            double from = host.Visibility == Visibility.Visible ? host.ActualWidth : 0;
            running?.Stop();

            if (!animate || panelWidth <= 0)
            {
                host.Width = double.NaN;
                host.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;
                return null;
            }

            host.Width = from;
            host.Visibility = Visibility.Visible;

            var animation = new DoubleAnimation
            {
                From = from,
                To = isOpen ? panelWidth : 0,
                Duration = TimeSpan.FromMilliseconds(ControlPanelSlideDurationMs),
                EasingFunction = new CubicEase { EasingMode = ControlPanelSlideEasing },
                EnableDependentAnimation = true
            };
            Storyboard.SetTarget(animation, host);
            Storyboard.SetTargetProperty(animation, "Width");

            var storyboard = new Storyboard();
            storyboard.Children.Add(animation);
            storyboard.Completed += (_, _) =>
            {
                host.Width = double.NaN;
                if (!isOpen) host.Visibility = Visibility.Collapsed;
                storyboard.Stop();
            };
            storyboard.Begin();

            return storyboard;
        }

        // the width a panel takes when open; 0 while its Show*Controls or the flyout mode hides it
        private static double GetPanelWidth(FrameworkElement panel)
        {
            if (panel.Visibility != Visibility.Visible) return 0;
            if (!double.IsNaN(panel.Width)) return panel.Width;

            // the threshold block, two fixed width columns side by side
            return panel is Panel container
                ? container.Children.OfType<FrameworkElement>().Where(child => child.Visibility == Visibility.Visible).Sum(child => child.Width)
                : 0;
        }

        private void SyncSwitchSelection()
        {
            if (ViewModel == null || SwitchCandidates == null) return;
            SwitchCandidateComboBox.SelectedItem = SwitchCandidates.FirstOrDefault(c => c.SensorId == ViewModel.SensorId);
        }
    }
}
