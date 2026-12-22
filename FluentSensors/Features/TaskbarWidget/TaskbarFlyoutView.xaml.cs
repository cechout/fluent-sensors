using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

using FluentSensors.Common.Localization;
using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Controls.SensorOrder;
using FluentSensors.Controls.TimeRange;
using FluentSensors.Persistence.Models;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.TaskbarWidget
{
    // the body of the taskbar flyout: title row, the live graphs of the taskbar profile, the time range row and the
    // shelf drawer; TaskbarFlyout puts it into the shared flyout window and sizes the card for it
    public sealed partial class TaskbarFlyoutView : UserControl
    {
        // keeps the graphs rendering while hidden, so they are current the moment the flyout opens
        public const bool KeepFlyoutGraphsActiveInBackground = true;

        // height of one graph slot; (the setting)
        public static double FlyoutGraphHeightDip => SettingsService.Instance.TaskbarFlyoutGraphHeightDip;

        // --- flyout layout ---
        // insets and control heights of the rows, from TaskbarFlyoutLayout.xaml; the height math reads them, since it
        // runs before the rows are ever measured
        private Thickness FlyoutGraphsMargin => LayoutResource<Thickness>("FlyoutGraphsMargin");
        private double FlyoutGraphSpacingDip => LayoutResource<double>("FlyoutGraphSpacing");
        private double FlyoutBarButtonHeightDip => LayoutResource<double>("FlyoutBarButtonHeight");
        private Thickness FlyoutTitleRowPadding => LayoutResource<Thickness>("FlyoutTitleRowPadding");
        private Thickness FlyoutBottomBarPadding => LayoutResource<Thickness>("FlyoutBottomBarPadding");
        private double FlyoutBottomBarSeparatorDip => LayoutResource<Thickness>("FlyoutBottomBarSeparatorThickness").Top;
        private Thickness FlyoutTimeRangeRowPadding => LayoutResource<Thickness>("FlyoutTimeRangeRowPadding");
        private double FlyoutTimeRangePickerHeightDip => LayoutResource<double>("FlyoutTimeRangePickerHeight");

        // the rows in the height math; (the time range row with the 1 px separator above it)
        private double FlyoutTitleRowHeightDip =>
            FlyoutTitleRowPadding.Top + FlyoutBarButtonHeightDip + FlyoutTitleRowPadding.Bottom;
        private double FlyoutTimeRangeRowHeightDip =>
            1 + FlyoutTimeRangeRowPadding.Top + FlyoutTimeRangePickerHeightDip + FlyoutTimeRangeRowPadding.Bottom;
        private double FlyoutBottomBarHeightDip =>
            FlyoutBottomBarSeparatorDip + FlyoutBottomBarPadding.Top + FlyoutBarButtonHeightDip + FlyoutBottomBarPadding.Bottom;

        // the items panel, cached on the first layout pass (an ItemsPanelTemplate cannot be named);
        // _isGraphsScrolling holds the mode until then
        private FluentSensors.Controls.VerticalStretchPanel? _graphsPanel;
        private bool _isGraphsScrolling;

        // the sort mode of the graphs, switched by SortToggleButton
        private readonly ReorderDragController _graphReorder;

        private bool _isGraphHeightUpdatePending; // one slider sync queued for the graph height setting

        public TaskbarWidgetViewModel ViewModel { get; private set; } // the one of the widget it opens from, see BindViewModel
        public FlyoutAppResourcesViewModel ResourcesViewModel { get; } = new();

        // the drawer arrow was clicked
        public event Action? DrawerToggleRequested;

        public TaskbarFlyoutView(TaskbarWidgetViewModel viewModel)
        {
            ViewModel = viewModel;
            this.InitializeComponent();

            _graphReorder = new ReorderDragController(GraphsItemsControl);
            _graphReorder.Reordered += GraphReorder_Reordered;

            // the shelf sliders get the saved values before their handlers are attached; the slider clamps its default 0
            // to Minimum on load, which would otherwise overwrite the saved value
            ShelfGraphHeightSlider.Value = SettingsService.Instance.TaskbarFlyoutGraphHeightDip;
            ShelfGraphWidthSlider.Value = SettingsService.Instance.TaskbarGraphWidthDip;
            ShelfGraphHeightSlider.ValueChanged += ShelfGraphHeightSlider_ValueChanged;
            ShelfGraphWidthSlider.ValueChanged += ShelfGraphWidthSlider_ValueChanged;
            SettingsService.Instance.TaskbarGraphWidthChanged += OnTaskbarGraphWidthChanged;
            SettingsService.Instance.TaskbarFlyoutGraphHeightChanged += OnFlyoutGraphHeightChanged;

            // the two time ranges; the pickers and the settings page write the same settings
            TaskbarTimeRangePicker.SelectedSeconds = SettingsService.Instance.TaskbarGraphTimeSpanSeconds;
            FlyoutTimeRangePicker.SelectedSeconds = SettingsService.Instance.TaskbarFlyoutGraphTimeSpanSeconds;
            TaskbarTimeRangePicker.RegisterPropertyChangedCallback(TimeRangePickerControl.SelectedSecondsProperty, OnTaskbarTimeRangePicked);
            FlyoutTimeRangePicker.RegisterPropertyChangedCallback(TimeRangePickerControl.SelectedSecondsProperty, OnFlyoutTimeRangePicked);
            SettingsService.Instance.TaskbarGraphTimeSpanChanged += OnTaskbarGraphTimeSpanChanged;
            SettingsService.Instance.TaskbarFlyoutGraphTimeSpanChanged += OnFlyoutGraphTimeSpanChanged;

            // the taskbar range only for graph cards; a level bar shows the newest value only
            ApplyTaskbarTimeRangeVisibility(SettingsService.Instance.TaskbarCompactCards);
            SettingsService.Instance.TaskbarCompactCardsChanged += OnTaskbarCompactCardsChanged;

            // a rebuilt window takes over a running snapshot with the view model
            ApplyPauseState();
            ApplyDrawerButton(isExpanded: false, progress: 0);

            FlyoutShortcutRegistration.RegistrationChanged += OnShortcutRegistrationChanged;
            ApplyShortcutHint();

            GraphsItemsControl.LayoutUpdated += OnGraphsItemsControlLayoutUpdated;
        }


        // === height math ===

        // card height for n graph slots, the sum of:
        // - the rows around them, the bottom bar included
        // - the graphs margin
        // - n slots
        // - the n-1 gaps
        public double CalculateCardHeightDip(int sensorCount, double graphHeightDip)
        {
            if (sensorCount <= 0) return FlyoutRowsHeightDip;

            return FlyoutRowsHeightDip
                + FlyoutGraphsMargin.Top + FlyoutGraphsMargin.Bottom
                + (sensorCount * graphHeightDip)
                + ((sensorCount - 1) * FlyoutGraphSpacingDip);
        }

        // graph slots that fit under a capped card height
        public int CountFittingGraphSlots(int maxHeightPx, double scaleFactor)
        {
            double interiorDip = (maxHeightPx / scaleFactor) - FlyoutRowsHeightDip
                - FlyoutGraphsMargin.Top - FlyoutGraphsMargin.Bottom;

            int slots = (int)Math.Floor(
                (interiorDip + FlyoutGraphSpacingDip) / (FlyoutGraphHeightDip + FlyoutGraphSpacingDip));

            return Math.Max(1, slots);
        }

        // the title row, the time range row and the bar strip, everything but the graphs and the drawer
        private double FlyoutRowsHeightDip =>
            FlyoutTitleRowHeightDip + FlyoutTimeRangeRowHeightDip + FlyoutBottomBarHeightDip;

        // a layout value from TaskbarFlyoutLayout.xaml
        private T LayoutResource<T>(string key) => (T)Resources[key];

        // the drawer content at the card width, before the drawer has any height to lay it out in
        public double MeasureResourcesPanelHeight(double cardWidthDip, double cardBorderDip)
        {
            ResourcesPanel.Measure(new Windows.Foundation.Size(cardWidthDip - (2 * cardBorderDip), double.PositiveInfinity));
            return ResourcesPanel.DesiredSize.Height;
        }


        // === graphs ===

        // pushes the scroll mode onto the unnamed items panel, once the first layout pass has created it
        private void OnGraphsItemsControlLayoutUpdated(object? sender, object e)
        {
            if (GraphsItemsControl.ItemsPanelRoot is FluentSensors.Controls.VerticalStretchPanel panel)
            {
                _graphsPanel = panel;
                ApplyGraphsScrollMode(_isGraphsScrolling);
                GraphsItemsControl.LayoutUpdated -= OnGraphsItemsControlLayoutUpdated;
            }
        }

        // the graphs either fill the card or stack fixed-height slots in a scroll region (a ScrollViewer measures
        // with infinite height, an equal split has nothing to divide);
        // two explicit modes, so a one pixel rounding difference cannot put a scrollbar on a card that fits
        public void ApplyGraphsScrollMode(bool isScrolling)
        {
            _isGraphsScrolling = isScrolling;

            GraphsScrollViewer.VerticalScrollMode = isScrolling ? ScrollMode.Enabled : ScrollMode.Disabled;
            GraphsScrollViewer.VerticalScrollBarVisibility = isScrolling
                ? ScrollBarVisibility.Auto
                : ScrollBarVisibility.Disabled;
            GraphsTopSeparator.Visibility = isScrolling ? Visibility.Visible : Visibility.Collapsed;
            TitleRowGrid.Padding = LayoutResource<Thickness>(isScrolling ? "FlyoutTitleRowScrollingPadding" : "FlyoutTitleRowPadding");
            GraphsItemsControl.Margin = LayoutResource<Thickness>(isScrolling ? "FlyoutGraphsScrollingMargin" : "FlyoutGraphsMargin");

            if (_graphsPanel != null)
            {
                _graphsPanel.FixedItemHeight = isScrolling ? FlyoutGraphHeightDip : 0;
            }
        }

        public void SetGraphsRenderingActive(bool active)
        {
            if (KeepFlyoutGraphsActiveInBackground && !active) return;

            SensorGraphRenderingGate.SetActive(this, active);
        }

        // call after the view model gave the graphs new places: they are arranged anew and screen readers hear it
        public void InvalidateGraphOrder() => GraphsItemsControl.RefreshDisplayOrder();

        // the flyout outlives the widget: a widget rebuilt while hidden (theme, transparency, explorer restart) comes
        // back with a new view model and the old one is cleaned up, so the flyout follows it or shows dead graphs
        public void BindViewModel(TaskbarWidgetViewModel viewModel)
        {
            if (viewModel == null || ReferenceEquals(viewModel, ViewModel)) return;

            ViewModel = viewModel;
            Bindings.Update();
            ApplyPauseState();
        }

        // the sort toggle only with the custom sensor order; the setting changes while the flyout is hidden
        public void ApplySortToggleVisibility()
        {
            SortToggleButton.Visibility = SettingsService.Instance.TaskbarCustomSensorOrder ? Visibility.Visible : Visibility.Collapsed;
        }

        // the sort mode ends with the flyout
        public void EndSortMode() => SortToggleButton.IsChecked = false;

        // the style follows the toggle state:
        // - off: SubtleBarToggleButtonStyle, like the snapshot button
        // - on: DefaultToggleButtonStyle, the native accent toggle; named explicitly, since a null style does not bring
        //   back the default corner radius
        private void SortToggleButton_Toggled(object sender, RoutedEventArgs e)
        {
            bool isOn = SortToggleButton.IsChecked == true;
            SortToggleButton.Style = isOn
                ? (Style)Application.Current.Resources["DefaultToggleButtonStyle"]
                : (Style)Application.Current.Resources["SubtleBarToggleButtonStyle"];
            _graphReorder.IsEnabled = isOn;
        }

        // a graph was sorted: the new order is saved first, since the taskbar widget and this flyout show the saved list;
        // RefreshAvailability then gives the graphs their new places at once, which the drag needs before it drops its
        // offsets
        private void GraphReorder_Reordered(int from, int to)
        {
            var order = TaskbarWidgetViewModel.InDisplayOrder(ViewModel.FlyoutSensors).Select(graph => graph.SensorId).ToList();
            string moved = order[from];
            order.RemoveAt(from);
            order.Insert(to, moved);

            SensorSelectionService.Instance.SetOrder(SensorSelectionProfile.Taskbar, order);
            TaskbarWidgetContent.RefreshAvailability();
        }

        // starts or ends the snapshot; the flyout and the taskbar graphs stand still together
        private void PauseButton_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.SetFlyoutPaused(!ViewModel.IsFlyoutPaused);
            ApplyPauseState();
        }

        // glyph, tooltip and name follow the state, like the csv logger pause button
        private void ApplyPauseState()
        {
            string label = AppStrings.Get(ViewModel.IsFlyoutPaused ? "Common_Resume" : "Common_Pause");
            PauseButtonIcon.Glyph = ViewModel.IsFlyoutPaused ? "\uE768" : "\uE769";
            ToolTipService.SetToolTip(PauseButton, label);
            AutomationProperties.SetName(PauseButton, label);
        }


        // === shelf drawer ===

        private void ResourcesButton_Click(object sender, RoutedEventArgs e)
        {
            DrawerToggleRequested?.Invoke();
        }

        // the drawer row at its height in dip
        public void SetDrawerHeight(double heightDip) => ResourcesDrawerHost.Height = heightDip;

        // the arrow turns over with the drawer; name and tooltip follow the state, like the pause button
        public void ApplyDrawerButton(bool isExpanded, double progress)
        {
            ResourcesButtonIconRotation.Angle = 180 * progress;

            // (TaskbarFlyout_HideAppResources and TaskbarFlyout_ShowAppResources go with the parked app resources)
            // (TaskbarFlyout_HideLhmStatus and TaskbarFlyout_ShowLhmStatus go with the parked lhm status)
            string label = AppStrings.Get(isExpanded ? "TaskbarFlyout_HideShelf" : "TaskbarFlyout_ShowShelf");
            ToolTipService.SetToolTip(ResourcesButton, label);
            AutomationProperties.SetName(ResourcesButton, label);
        }


        // === title row ===

        // [Ctrl]+[Alt]+[S]: a bordered key per part, a plain plus between them
        private void ApplyShortcutHint()
        {
            var keys = FlyoutShortcutRegistration.RegisteredKeys;
            ShortcutHintPanel.Children.Clear();
            ShortcutHintPanel.Visibility = keys != null ? Visibility.Visible : Visibility.Collapsed;
            if (keys == null) return;

            var borderStyle = (Style)ShortcutHintPanel.Resources["ShortcutKeyBorderStyle"];
            var textStyle = (Style)ShortcutHintPanel.Resources["ShortcutKeyTextStyle"];
            var plusStyle = (Style)ShortcutHintPanel.Resources["ShortcutKeyPlusTextStyle"];

            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) ShortcutHintPanel.Children.Add(new TextBlock { Style = plusStyle, Text = "+" });

                ShortcutHintPanel.Children.Add(new Border
                {
                    Style = borderStyle,
                    Child = new TextBlock { Style = textStyle, Text = keys[i] }
                });
            }
        }

        private void OnShortcutRegistrationChanged()
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                ApplyShortcutHint();
            });
        }


        // === time ranges and shelf settings ===

        private void OnTaskbarTimeRangePicked(DependencyObject sender, DependencyProperty dp)
        {
            SettingsService.Instance.TaskbarGraphTimeSpanSeconds = TaskbarTimeRangePicker.SelectedSeconds;
        }

        private void OnFlyoutTimeRangePicked(DependencyObject sender, DependencyProperty dp)
        {
            SettingsService.Instance.TaskbarFlyoutGraphTimeSpanSeconds = FlyoutTimeRangePicker.SelectedSeconds;
        }

        // a drag on the shelf slider raises this on every step: the slider takes the value the setting holds when the
        // queued turn runs, once per turn; the value of the event is older by then and would pull the dragged thumb back
        // (TaskbarFlyout resizes the card for it)
        private void OnFlyoutGraphHeightChanged(double newHeightDip)
        {
            if (_isGraphHeightUpdatePending) return;
            _isGraphHeightUpdatePending = true;

            this.DispatcherQueue.TryEnqueue(() =>
            {
                _isGraphHeightUpdatePending = false;
                double current = SettingsService.Instance.TaskbarFlyoutGraphHeightDip;
                if (ShelfGraphHeightSlider.Value != current) ShelfGraphHeightSlider.Value = current;
            });
        }

        // the taskbar graph width changed, from the shelf, the settings page or a taskbar move to an edge with its own
        // width: the shelf slider follows with the value the setting holds by then, like the graph height above; the
        // flyout stays where it is, see ShelfGraphWidthSlider_ValueChanged
        private void OnTaskbarGraphWidthChanged(int newWidthDip)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                int current = SettingsService.Instance.TaskbarGraphWidthDip;
                if ((int)ShelfGraphWidthSlider.Value != current) ShelfGraphWidthSlider.Value = current;
            });
        }

        // --- shelf layout settings ---

        // a drag on the flyout graph height slider: the setting is written on every step, so the open flyout resizes
        // with it; the card only grows up or down, which never changes the value under the pointer
        private void ShelfGraphHeightSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.TaskbarFlyoutGraphHeightDip = e.NewValue;
        }

        // a drag on the taskbar graph width slider: the widget resizes on every step, the flyout is not moved after it;
        // re-centered on a growing widget it would slide the thumb sideways under the pointer and feed the drag
        private void ShelfGraphWidthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.TaskbarGraphWidthDip = (int)e.NewValue;
        }

        // the taskbar time range changed; also raised on a taskbar move, since the active edge has its own range
        private void OnTaskbarGraphTimeSpanChanged(double newTimeSpanSeconds)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                TaskbarTimeRangePicker.SelectedSeconds = newTimeSpanSeconds;
            });
        }

        // the card of the taskbar switched; also raised on a taskbar move, since the active edge has its own card
        private void OnTaskbarCompactCardsChanged(bool isCompact)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                ApplyTaskbarTimeRangeVisibility(isCompact);
            });
        }

        private void ApplyTaskbarTimeRangeVisibility(bool isCompact)
        {
            TaskbarTimeRangePicker.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnFlyoutGraphTimeSpanChanged(double newTimeSpanSeconds)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                FlyoutTimeRangePicker.SelectedSeconds = newTimeSpanSeconds;
            });
        }
    }
}
