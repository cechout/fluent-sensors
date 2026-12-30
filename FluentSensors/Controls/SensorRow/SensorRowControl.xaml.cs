using System;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Controls.LevelBar;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.SensorRow
{
    public sealed partial class SensorRowControl : UserControl
    {
        // === constants ===

        // the level bar of the current column; first cut
        internal const double LevelBarWidth = 80;
        internal const double LevelBarGap = 12; // before the bar: to the current value, or to the threshold badge when alone
        internal const double LevelBarEndGap = 6; // after the bar, to the next column; numbers keep their own room
        internal const double LevelBarSpan = LevelBarGap + LevelBarWidth + LevelBarEndGap; // the bar with its gaps
        internal const double CurrentColumnMinWidth = 60; // the MinWidth of CurrentColumn in the XAML


        // === fields ===

        private bool _isHovered = false;
        private bool _isPressed = false;
        private bool _isSubscribed = false;

        // the box colors of TypeColorCheckBox, one per theme; recolored in place (see UpdateCheckBoxColor)
        private readonly SolidColorBrush _typeColorDarkBrush = new();
        private readonly SolidColorBrush _typeColorLightBrush = new();

        // the sensor type colour of the checkbox while it shows one, for the level bar
        private ThemeColorPair? _typeColors;


        // === constructor ===

        public SensorRowControl()
        {
            this.InitializeComponent();

            TypeColorCheckBox.Resources = BuildTypeColorResources();

            CurrentLevelBar.Height = LevelBarControl.BarThickness;

            this.Loaded += OnLoaded;
            this.Unloaded += OnUnloaded;
            this.ActualThemeChanged += (s, e) => ApplyLevel();
        }


        // === dependency properties ===

        public static readonly DependencyProperty ViewModelProperty =
            DependencyProperty.Register(
                nameof(ViewModel),
                typeof(SensorRowViewModel),
                typeof(SensorRowControl),
                new PropertyMetadata(null, OnViewModelChanged));

        public SensorRowViewModel ViewModel
        {
            get => (SensorRowViewModel)GetValue(ViewModelProperty);
            set => SetValue(ViewModelProperty, value);
        }

        // follows the new ViewModel, so the card reacts when IsDisabled flips on screen
        private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorRowControl card) return;

            if (e.OldValue is SensorRowViewModel oldVm)
            {
                oldVm.PropertyChanged -= card.ViewModel_PropertyChanged;
                card._isSubscribed = false;
            }
            if (e.NewValue is SensorRowViewModel newVm)
            {
                newVm.PropertyChanged += card.ViewModel_PropertyChanged;
                card._isSubscribed = true;
            }

            card._isHovered = false;
            card._isPressed = false;

            // --- workaround: GoToState crash during ItemsRepeater materialization ---
            // problem: this can fire while ItemsRepeater materializes the control, before it has a live XamlRoot;
            // GoToState then fails to resolve the ThemeDictionaries and throws unhandled, taking the process down
            // (found by debugging, no public report)
            // fix: skipped until loaded, OnLoaded applies the same state
            if (card.IsLoaded)
            {
                card.UpdateVisualState(useTransitions: false);
                card.UpdateDisplayState();
                card.UpdateCheckBoxColor();
                card.ApplyLevel();
            }
        }

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SensorRowViewModel.IsDisabled))
            {
                UpdateDisplayState();
            }
            else if (e.PropertyName == nameof(SensorRowViewModel.Level))
            {
                ApplyLevel();
            }
            // selection changes from outside (SelectPinnedSensors, DeselectAllSensors) bypass RootGrid_Tapped, so the
            // visual state and the screen reader follow here
            else if (e.PropertyName == nameof(SensorRowViewModel.IsSelected))
            {
                UpdateVisualState();

                // the peer is null unless an automation client asked for this row
                if (FrameworkElementAutomationPeer.FromElement(this) is SensorRowAutomationPeer peer)
                {
                    peer.RaiseToggleStateChanged(ViewModel?.IsSelected == true);
                }
            }
        }

        // the hidden sensors window; (the name only, hidden sensors never update)
        public static readonly DependencyProperty IsCompactProperty =
            DependencyProperty.Register(
                nameof(IsCompact),
                typeof(bool),
                typeof(SensorRowControl),
                new PropertyMetadata(false, OnIsCompactChanged));

        public bool IsCompact
        {
            get => (bool)GetValue(IsCompactProperty);
            set => SetValue(IsCompactProperty, value);
        }

        private static void OnIsCompactChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorRowControl card) card.UpdateDisplayState();
        }


        // === lifecycle events ===

        // resets the pointer state and re-attaches the ViewModel, whenever the row is added to the tree, fresh or
        // recycled
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isHovered = false;
            _isPressed = false;

            // re-attaches what Unloaded detached; a recycle with the same ViewModel never fires OnViewModelChanged
            if (ViewModel != null && !_isSubscribed)
            {
                ViewModel.PropertyChanged += ViewModel_PropertyChanged;
                _isSubscribed = true;
            }
            this.Bindings.Update();

            // no transitions on the initial state; (fast collapse and expand cycles can leave
            // the card blank mid animation)
            UpdateVisualState(useTransitions: false);
            UpdateDisplayState();

            SettingsService.Instance.SensorsSensorTypeColorsChanged -= UpdateCheckBoxColor;
            SettingsService.Instance.SensorsSensorTypeColorsChanged += UpdateCheckBoxColor;
            UpdateCheckBoxColor();

            SettingsService.Instance.SensorListCurrentDisplayChanged -= UpdateCurrentDisplay;
            SettingsService.Instance.SensorListCurrentDisplayChanged += UpdateCurrentDisplay;
            UpdateCurrentDisplay();
        }

        // pulled out by the ItemsRepeater; a pointer still over it never fires PointerExited, so the flags are
        // dropped here before a recycle
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isHovered = false;
            _isPressed = false;

            // detached here: the ViewModel belongs to the SensorsViewModel singleton, and our handler and the x:Bind
            // bindings on its PropertyChanged would keep every control ever created alive, native tree included
            if (ViewModel != null && _isSubscribed)
            {
                ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
                _isSubscribed = false;
            }
            this.Bindings.StopTracking();

            SettingsService.Instance.SensorsSensorTypeColorsChanged -= UpdateCheckBoxColor;
            SettingsService.Instance.SensorListCurrentDisplayChanged -= UpdateCurrentDisplay;
        }


        // === event handlers ===

        private void RootGrid_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            if (ViewModel?.IsDisabled == true) return;
            _isHovered = true;
            UpdateVisualState();
        }

        private void RootGrid_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            _isHovered = false;
            _isPressed = false;
            UpdateVisualState();
        }

        private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (ViewModel?.IsDisabled == true) return;
            _isPressed = true;
            UpdateVisualState();

            // the clicked row takes the focus (no rectangle), so the arrow keys carry on from here
            Focus(FocusState.Pointer);
        }

        private void RootGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            _isPressed = false;
            UpdateVisualState();
        }

        // toggles the sensor; (a disabled card cannot be selected)
        private void RootGrid_Tapped(object sender, TappedRoutedEventArgs e)
        {
            ToggleSelection();
        }


        // === keyboard and screen reader ===

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new SensorRowAutomationPeer(this);
        }

        // space and enter toggle like a click, while the row itself has focus (on the badge they are the badge keys)
        // up and down belong to the list; right steps into the badge, left back out
        protected override void OnKeyDown(KeyRoutedEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, this))
            {
                if (e.Key == VirtualKey.Space || e.Key == VirtualKey.Enter)
                {
                    // toggles once per press; a held key repeats KeyDown
                    if (!e.KeyStatus.WasKeyDown) ToggleSelection();
                    e.Handled = true;
                    return;
                }

                if (e.Key == VirtualKey.Right && IsBadgeReachable && ThresholdIndicator.Focus(FocusState.Keyboard))
                {
                    e.Handled = true;
                    return;
                }
            }
            else if (ReferenceEquals(e.OriginalSource, ThresholdIndicator))
            {
                if (e.Key == VirtualKey.Left && Focus(FocusState.Keyboard))
                {
                    e.Handled = true;
                    return;
                }

                if ((e.Key == VirtualKey.Up || e.Key == VirtualKey.Down) && TryFocusNeighbourBadge(e.Key))
                {
                    e.Handled = true;
                    return;
                }
            }

            base.OnKeyDown(e);
        }

        // up and down on a badge go to the neighbouring badge, so the threshold column walks like a table column (plain
        // navigation would land on the row)
        private bool TryFocusNeighbourBadge(VirtualKey key)
        {
            if (XamlRoot == null) return false;

            var direction = key == VirtualKey.Up ? FocusNavigationDirection.Up : FocusNavigationDirection.Down;
            var options = new FindNextElementOptions { SearchRoot = XamlRoot.Content };

            return FocusManager.FindNextElement(direction, options) is SensorRowControl neighbour
                && neighbour.IsBadgeReachable
                && neighbour.ThresholdIndicator.Focus(FocusState.Keyboard);
        }

        // no badge in compact mode
        private bool IsBadgeReachable => ThresholdIndicator.Visibility == Visibility.Visible && ThresholdIndicator.IsTabStop;

        // the one toggle for click, keyboard and screen reader
        internal void ToggleSelection()
        {
            if (ViewModel == null || ViewModel.IsDisabled) return;

            ViewModel.IsSelected = !ViewModel.IsSelected;
            UpdateVisualState();
        }


        // === private helpers ===

        // normal, hover, pressed and their checked variants
        private void UpdateVisualState(bool useTransitions = true)
        {
            if (ViewModel == null) return;

            bool isChecked = ViewModel.IsSelected;

            if (isChecked)
            {
                if (_isPressed) VisualStateManager.GoToState(this, "CheckedPressed", useTransitions);
                else if (_isHovered) VisualStateManager.GoToState(this, "CheckedHover", useTransitions);
                else VisualStateManager.GoToState(this, "Checked", useTransitions);
            }
            else
            {
                if (_isPressed) VisualStateManager.GoToState(this, "Pressed", useTransitions);
                else if (_isHovered) VisualStateManager.GoToState(this, "Hover", useTransitions);
                else VisualStateManager.GoToState(this, "Normal", useTransitions);
            }
        }

        // the checkbox carries the sensor type colour while the sensor type colours switch is on: the fill when
        // checked, the border when unchecked; the standard checkbox otherwise, and for a type without a group colour
        private void UpdateCheckBoxColor()
        {
            ThemeColorPair colors = default;
            bool hasTypeColor = ViewModel != null
                && SettingsService.Instance.SensorsUseSensorTypeColors
                && SensorTypeGroupInfo.TryGetColors(ViewModel.SensorType, ViewModel.Name, out colors);

            if (hasTypeColor)
            {
                _typeColorDarkBrush.Color = colors.Dark;
                _typeColorLightBrush.Color = colors.Light;
            }

            TypeColorCheckBox.Visibility = hasTypeColor ? Visibility.Visible : Visibility.Collapsed;
            SelectionCheckBox.Visibility = hasTypeColor ? Visibility.Collapsed : Visibility.Visible;

            _typeColors = hasTypeColor ? colors : null;
            ApplyLevel();
        }

        // the current column as the number, the level bar or both (SensorListCurrentDisplay); always the number in
        // compact mode; (SensorRowHeaderControl.UpdateCurrentDisplay sizes the columns above the rows the same way)
        private void UpdateCurrentDisplay()
        {
            var display = IsCompact ? SensorListCurrentDisplay.Value : SettingsService.Instance.SensorListCurrentDisplay;
            bool showsBar = display != SensorListCurrentDisplay.Value;
            bool isBarOnly = display == SensorListCurrentDisplay.Bar;

            CurrentValueText.Visibility = isBarOnly ? Visibility.Collapsed : Visibility.Visible;
            CurrentLevelBar.Visibility = showsBar ? Visibility.Visible : Visibility.Collapsed;

            // bar only: the bar in the current column, on the right like the number; both: the bar in a column of its own;
            // either way with its gaps on both sides, so it never touches a neighbour at the narrowest width
            Grid.SetColumn(CurrentLevelBar, isBarOnly ? 2 : 3);
            CurrentLevelBar.Width = LevelBarWidth;
            CurrentLevelBar.HorizontalAlignment = HorizontalAlignment.Right;
            CurrentLevelBar.Margin = new Thickness(0, 0, LevelBarEndGap, 0);
            LevelColumn.Width = new GridLength(display == SensorListCurrentDisplay.ValueAndBar ? LevelBarSpan : 0);
            if (!IsCompact) CurrentColumn.MinWidth = isBarOnly ? Math.Max(CurrentColumnMinWidth, LevelBarSpan) : CurrentColumnMinWidth;

            ApplyLevel();
        }

        // the level of the view model in the colour of the checkbox, the threshold colour while it breaches; no bar
        // while there is no value (the number then reads "-")
        private void ApplyLevel()
        {
            if (ViewModel == null || CurrentLevelBar.Visibility != Visibility.Visible) return;

            var level = ViewModel.Level;
            CurrentLevelBar.Opacity = level.HasValue ? 1 : 0;
            if (!level.HasValue) return;

            bool isDark = ActualTheme == ElementTheme.Dark;
            var thresholdColor = ViewModel.Threshold?.Color ?? default;
            var color = level.IsAlarm ? thresholdColor
                : _typeColors is ThemeColorPair colors ? colors.ForTheme(isDark)
                : ResolveAccentFill(isDark);

            CurrentLevelBar.SetLevel(level.Share, level.ThresholdShare, color, thresholdColor);
        }

        // the checked fill of the standard checkbox (AccentFillColorDefaultBrush)
        private static Windows.UI.Color ResolveAccentFill(bool isDark) =>
            (Windows.UI.Color)Application.Current.Resources[isDark ? "SystemAccentColorLight2" : "SystemAccentColorDark1"];

        // the three box brushes of the CheckBox template, replaced per theme; (no Default dictionary, so high
        // contrast keeps the system colours)
        private ResourceDictionary BuildTypeColorResources()
        {
            var resources = new ResourceDictionary();
            resources.ThemeDictionaries["Dark"] = BuildBoxBrushes(_typeColorDarkBrush);
            resources.ThemeDictionaries["Light"] = BuildBoxBrushes(_typeColorLightBrush);
            return resources;

            static ResourceDictionary BuildBoxBrushes(SolidColorBrush brush) => new()
            {
                ["CheckBoxCheckBackgroundFillChecked"] = brush,
                ["CheckBoxCheckBackgroundStrokeChecked"] = brush,
                ["CheckBoxCheckBackgroundStrokeUnchecked"] = brush
            };
        }

        // full details, disabled (dimmed) or name only (HiddenSensorsWindow); (the name-only columns collapse in code,
        // widths are more than setters)
        private void UpdateDisplayState()
        {
            // a disabled row ignores clicks and leaves the tab order
            IsTabStop = ViewModel?.IsDisabled != true;

            UpdateCurrentDisplay();

            if (IsCompact)
            {
                // (SensorRowHeaderControl.UpdateColumns collapses the labels above the rows the same way)
                CurrentValueText.Visibility = Visibility.Collapsed;
                ThresholdIndicator.Visibility = Visibility.Collapsed;
                MinimumValueText.Visibility = Visibility.Collapsed;
                MaximumValueText.Visibility = Visibility.Collapsed;
                AverageValueText.Visibility = Visibility.Collapsed;

                CurrentColumn.MinWidth = 0;
                ThresholdColumn.MinWidth = 0;
                MinimumColumn.MinWidth = 0;
                MaximumColumn.MinWidth = 0;
                AverageColumn.MinWidth = 0;

                CurrentColumn.Width = new GridLength(0);
                ThresholdColumn.Width = new GridLength(0);
                MinimumColumn.Width = new GridLength(0);
                MaximumColumn.Width = new GridLength(0);
                AverageColumn.Width = new GridLength(0);

                // the name column makes room for the unit column
                NameColumn.Width = new GridLength(3, GridUnitType.Star);
                UnitColumn.Width = new GridLength(40);
                UnitText.Visibility = Visibility.Visible;

                VisualStateManager.GoToState(this, "FullDetails", true);
                return;
            }

            VisualStateManager.GoToState(this, ViewModel?.IsDisabled == true ? "Disabled" : "FullDetails", true);
        }
    }
}
