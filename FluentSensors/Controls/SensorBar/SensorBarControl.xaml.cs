using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.ComponentModel;

using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.SensorBar
{
    // the sensor bar:
    // a fill level against a known maximum (used space of a drive, charge level, brightness), for values whose history
    // tells little; the barred counterpart of SensorPanelControl and SensorTileControl, drawn like the storage bars of
    // the Windows settings instead of a ProgressBar
    // - live: ViewModel gives the value, Maximum the end of the bar in the same raw unit
    // - fixed: Value, Maximum and ValueText from the consumer (the info panel facts)
    // the bar takes the graph color of the hardware, the threshold color while one is breached
    public sealed partial class SensorBarControl : UserControl
    {
        // first cut
        private const double BarHeightPx = 8;
        private const double TrackSideInset = 1;
        private const double ReferenceTopGap = 8;
        private const double TrackBottomWithoutReference = 4;

        private SensorGraphViewModel _subscribedViewModel;

        public SensorBarControl()
        {
            InitializeComponent();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            ActualThemeChanged += (_, _) => Recalculate();
        }


        // === constants for the XAML ===

        public double BarHeight => BarHeightPx;
        public CornerRadius BarCornerRadius => new(BarHeightPx / 2);


        // === dependency properties ===

        public SensorGraphViewModel ViewModel
        {
            get => (SensorGraphViewModel)GetValue(ViewModelProperty);
            set => SetValue(ViewModelProperty, value);
        }
        public static readonly DependencyProperty ViewModelProperty =
            DependencyProperty.Register(nameof(ViewModel), typeof(SensorGraphViewModel), typeof(SensorBarControl),
                new PropertyMetadata(null, (d, _) => ((SensorBarControl)d).OnViewModelChanged()));

        public string Title
        {
            get => (string)GetValue(TitleProperty);
            set => SetValue(TitleProperty, value);
        }
        public static readonly DependencyProperty TitleProperty =
            DependencyProperty.Register(nameof(Title), typeof(string), typeof(SensorBarControl), new PropertyMetadata(string.Empty));

        // the end of the bar, in the raw unit of the value; 0 or less draws an empty bar
        public double Maximum
        {
            get => (double)GetValue(MaximumProperty);
            set => SetValue(MaximumProperty, value);
        }
        public static readonly DependencyProperty MaximumProperty =
            DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(SensorBarControl),
                new PropertyMetadata(0.0, (d, _) => ((SensorBarControl)d).Recalculate()));

        // without a ViewModel
        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.Register(nameof(Value), typeof(double), typeof(SensorBarControl),
                new PropertyMetadata(0.0, (d, _) => ((SensorBarControl)d).Recalculate()));

        // without a ViewModel
        public string ValueText
        {
            get => (string)GetValue(ValueTextProperty);
            set => SetValue(ValueTextProperty, value);
        }
        public static readonly DependencyProperty ValueTextProperty =
            DependencyProperty.Register(nameof(ValueText), typeof(string), typeof(SensorBarControl),
                new PropertyMetadata(string.Empty, (d, _) => ((SensorBarControl)d).Recalculate()));

        // what the bar is measured against ("412 GB free of 1.86 TB"), secondary under the bar; empty hides it
        public string ReferenceText
        {
            get => (string)GetValue(ReferenceTextProperty);
            set => SetValue(ReferenceTextProperty, value);
        }
        public static readonly DependencyProperty ReferenceTextProperty =
            DependencyProperty.Register(nameof(ReferenceText), typeof(string), typeof(SensorBarControl), new PropertyMetadata(string.Empty));

        public HardwareGroupKind HardwareKind
        {
            get => (HardwareGroupKind)GetValue(HardwareKindProperty);
            set => SetValue(HardwareKindProperty, value);
        }
        public static readonly DependencyProperty HardwareKindProperty =
            DependencyProperty.Register(nameof(HardwareKind), typeof(HardwareGroupKind), typeof(SensorBarControl),
                new PropertyMetadata(HardwareGroupKind.Other, (d, _) => ((SensorBarControl)d).Recalculate()));

        // a card like a graph card (content area), or a fact with a bar (info panel)
        public bool IsCard
        {
            get => (bool)GetValue(IsCardProperty);
            set => SetValue(IsCardProperty, value);
        }
        public static readonly DependencyProperty IsCardProperty =
            DependencyProperty.Register(nameof(IsCard), typeof(bool), typeof(SensorBarControl), new PropertyMetadata(true));


        // --- computed, read by the XAML ---

        public double Fraction
        {
            get => (double)GetValue(FractionProperty);
            private set => SetValue(FractionProperty, value);
        }
        public static readonly DependencyProperty FractionProperty =
            DependencyProperty.Register(nameof(Fraction), typeof(double), typeof(SensorBarControl),
                new PropertyMetadata(0.0, (d, _) => ((SensorBarControl)d).UpdateFill()));

        public string DisplayedValueText
        {
            get => (string)GetValue(DisplayedValueTextProperty);
            private set => SetValue(DisplayedValueTextProperty, value);
        }
        public static readonly DependencyProperty DisplayedValueTextProperty =
            DependencyProperty.Register(nameof(DisplayedValueText), typeof(string), typeof(SensorBarControl), new PropertyMetadata("-"));

        public Brush BarBrush
        {
            get => (Brush)GetValue(BarBrushProperty);
            private set => SetValue(BarBrushProperty, value);
        }
        public static readonly DependencyProperty BarBrushProperty =
            DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(SensorBarControl), new PropertyMetadata(null));

        public Brush ValueBrush
        {
            get => (Brush)GetValue(ValueBrushProperty);
            private set => SetValue(ValueBrushProperty, value);
        }
        public static readonly DependencyProperty ValueBrushProperty =
            DependencyProperty.Register(nameof(ValueBrush), typeof(Brush), typeof(SensorBarControl), new PropertyMetadata(null));


        // === bindable helper surfaces ===

        private Visibility GetCardVisibility(bool isCard) => isCard ? Visibility.Visible : Visibility.Collapsed;
        private Visibility GetInfoVisibility(bool isCard) => isCard ? Visibility.Collapsed : Visibility.Visible;
        private Visibility GetTextVisibility(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

        // 1 in from the sides; without a reference under it a little room below (first cut)
        private Thickness GetTrackMargin(string referenceText) =>
            new(TrackSideInset, 0, TrackSideInset, string.IsNullOrEmpty(referenceText) ? TrackBottomWithoutReference : 0);

        // under the bar: in from the edge like the name above it in the content area, flush in the info panel
        private Thickness GetReferenceMargin(bool isCard) => new(isCard ? 4 : 0, ReferenceTopGap, 0, 0);


        // === lifetime ===

        // subscribed only while loaded, so a cached view drops its handlers on the singletons
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SettingsService.Instance.PerformanceSensorTypeColorsChanged -= Recalculate;
            SettingsService.Instance.PerformanceSensorTypeColorsChanged += Recalculate;
            Subscribe(ViewModel);
            Recalculate();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            SettingsService.Instance.PerformanceSensorTypeColorsChanged -= Recalculate;
            Subscribe(null);
        }

        private void OnViewModelChanged()
        {
            if (IsLoaded) Subscribe(ViewModel);
            Recalculate();
        }

        private void Subscribe(SensorGraphViewModel viewModel)
        {
            if (_subscribedViewModel != null) _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedViewModel = viewModel;
            if (_subscribedViewModel != null) _subscribedViewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(SensorGraphViewModel.CurrentValueText)
                or nameof(SensorGraphViewModel.CurrentValueColor)
                or nameof(SensorGraphViewModel.CurrentRaw))
            {
                Recalculate();
            }
        }


        // === fill ===

        private void Track_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateFill();

        // the fill keeps a straight end inside the rounded track; only on its last pixels does the end round off with
        // the track, so it never stands over the track corners
        private void UpdateFill()
        {
            if (Track == null) return; // before InitializeComponent

            double trackWidth = Track.ActualWidth;
            double width = Math.Round(trackWidth * Fraction);
            double radius = BarHeightPx / 2;
            double endRadius = Math.Clamp(radius - (trackWidth - width), 0, radius);

            Fill.Width = width;
            Fill.CornerRadius = new CornerRadius(radius, endRadius, endRadius, radius);
        }


        // === recalculation ===

        private void Recalculate()
        {
            bool isDark = ActualTheme == ElementTheme.Dark;
            var viewModel = ViewModel;

            double value = viewModel?.CurrentRaw ?? Value;
            string text = viewModel != null ? viewModel.CurrentValueText : ValueText;
            bool hasValue = viewModel != null ? text != "-" : !string.IsNullOrEmpty(text);

            Fraction = hasValue && Maximum > 0 ? Math.Clamp(value / Maximum, 0, 1) : 0;
            DisplayedValueText = hasValue ? text : "-";

            ValueBrush = viewModel?.CurrentValueColor ?? DefaultTextColor.ForTheme(isDark);

            if (viewModel != null && viewModel.IsThresholdColorActive)
            {
                BarBrush = viewModel.CurrentValueColor;
                return;
            }

            // a new brush only when the color changes, not with every tick
            Windows.UI.Color color = ResolveGraphColor(viewModel, isDark);
            if (BarBrush is not SolidColorBrush current || current.Color != color || current == viewModel?.CurrentValueColor)
            {
                BarBrush = new SolidColorBrush(color);
            }
        }

        // the rule of the graph cards on the graphs page: the sensor type color when that setting is on and the type
        // has one, the hardware color otherwise
        private Windows.UI.Color ResolveGraphColor(SensorGraphViewModel viewModel, bool isDark)
        {
            if (SettingsService.Instance.PerformanceUseSensorTypeColors
                && viewModel != null
                && SensorTypeGroupInfo.TryGetColors(viewModel.SensorType, viewModel.SensorName, out var typeColors))
            {
                return typeColors.ForTheme(isDark);
            }

            return HardwareGroupInfo.GetProfile(HardwareKind).Colors.ForTheme(isDark);
        }
    }
}
