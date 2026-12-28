using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.ComponentModel;
using Windows.Foundation;

using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.SensorBar
{
    // the sensor bar:
    // a fill level against a known maximum (used space of a drive, charge level, brightness), for values whose history
    // tells little; the barred counterpart of SensorPanelControl and SensorTileControl
    // - content area: drawn like a graph card, its background and frame for the track, the area fill of a graph for the
    //   level and the line of a graph closing it off at the right
    // - info panel: a plain ProgressBar
    // - live: ViewModel gives the value, Maximum the end of the bar in the same raw unit
    // - fixed: Value, Maximum and ValueText from the consumer (the info panel facts)
    // the bar takes the color of the graphs page: the sensor type color while that setting is on, else the hardware
    // color; the threshold color while one is breached
    // like a graph card, the control ends at its content (the bar, or the text under it): the gaps around it belong to
    // the page, the same as between its graphs
    public sealed partial class SensorBarControl : UserControl
    {
        // first cut; internal, CompositionBarControl draws with the same measures
        internal const double CardBarHeight = 40;
        internal const double TitleInset = 7.4; // exactly like in the sensor graph control
        internal const double ValueInset = 7.4;
        internal const double TrackCornerRadius = 4;
        internal const byte AreaAlpha = 35;
        internal const byte EdgeAlpha = 204;
        internal const double TextGap = 4; // the text box above and below the bar, as from a graph card title to its graph

        // the end of a bar as a graph card writes its y-max beside the value: scaled to its unit, whole when it is, in
        // the decimals of the graphs page otherwise; empty for a percentage, whose 100 % says nothing
        internal static string FormatMaximum(double maximum, string sensorType)
        {
            if (maximum <= 0 || double.IsNaN(maximum) || sensorType == null) return "";
            if (SensorUnitFormatter.GetUnit(sensorType) == "%") return "";

            var (scaled, unit) = SensorUnitFormatter.Scale(maximum, sensorType);
            int? decimals = SettingsService.Instance.GetDecimalPlaces(SensorGraphScope.Performance);
            string number = decimals.HasValue ? SensorUnitFormatter.FormatNumber(scaled, decimals)
                : Math.Abs(scaled - Math.Round(scaled)) < 0.05 ? scaled.ToString("0")
                : scaled.ToString("0.0");
            return $"{number} {unit}";
        }

        private SensorGraphViewModel _subscribedViewModel;

        private readonly BarHoverLabel _hoverLabel;
        private Point? _hoverPosition; // the pointer over the track, null while it is elsewhere

        public SensorBarControl()
        {
            InitializeComponent();
            _hoverLabel = new BarHoverLabel(HoverCanvas);

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            ActualThemeChanged += (_, _) => Recalculate();
        }


        // === dependency properties ===

        // the sensor type of a fixed bar ("Data", "Level"), for its type color; a live bar takes it from its ViewModel
        public string SensorType
        {
            get => (string)GetValue(SensorTypeProperty);
            set => SetValue(SensorTypeProperty, value);
        }
        public static readonly DependencyProperty SensorTypeProperty =
            DependencyProperty.Register(nameof(SensorType), typeof(string), typeof(SensorBarControl),
                new PropertyMetadata(null, (d, _) => ((SensorBarControl)d).Recalculate()));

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

        // the end of the bar, gray left of the value in the content area, like the y-max of a graph card
        public string MaximumText
        {
            get => (string)GetValue(MaximumTextProperty);
            private set => SetValue(MaximumTextProperty, value);
        }
        public static readonly DependencyProperty MaximumTextProperty =
            DependencyProperty.Register(nameof(MaximumText), typeof(string), typeof(SensorBarControl), new PropertyMetadata(""));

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

        // the content area bar: the area under a graph line and the line itself, both in the bar color
        public Brush AreaBrush
        {
            get => (Brush)GetValue(AreaBrushProperty);
            private set => SetValue(AreaBrushProperty, value);
        }
        public static readonly DependencyProperty AreaBrushProperty =
            DependencyProperty.Register(nameof(AreaBrush), typeof(Brush), typeof(SensorBarControl), new PropertyMetadata(null));

        public Brush EdgeBrush
        {
            get => (Brush)GetValue(EdgeBrushProperty);
            private set => SetValue(EdgeBrushProperty, value);
        }
        public static readonly DependencyProperty EdgeBrushProperty =
            DependencyProperty.Register(nameof(EdgeBrush), typeof(Brush), typeof(SensorBarControl), new PropertyMetadata(null));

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

        private double GetCardBarHeight() => CardBarHeight;
        private CornerRadius GetTrackCornerRadius() => new(TrackCornerRadius);

        // the status row of the content area is 18 high with the caption centered, 3 above the bar: 4 from its text box
        private Thickness GetStatusRowMargin() => new(0, 0, 0, TextGap - 1);
        private Thickness GetInfoHeaderMargin() => new(0, 0, 0, TextGap);

        private Thickness GetTitleInset() => new(TitleInset, 0, 0, 0);
        private Thickness GetValueInset() => new(0, 0, ValueInset, 0);

        // under the bar: in from the edge like the name above it in the content area, flush in the info panel
        private Thickness GetReferenceMargin(bool isCard) => new(isCard ? TitleInset : 0, TextGap, isCard ? ValueInset : 0, 0);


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

        private void Track_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            _hoverPosition = e.GetCurrentPoint(HoverCanvas).Position;
            UpdateHover();
        }

        private void Track_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            _hoverPosition = null;
            UpdateHover();
        }

        // the value beside the pointer, only while it is inside the level (the 1 px frame before it)
        private void UpdateHover()
        {
            if (_hoverPosition is not { } position || Fill.Width <= 0 || position.X < 1 || position.X > 1 + Fill.Width
                || BarBrush is not SolidColorBrush brush)
            {
                _hoverLabel.Hide();
                return;
            }

            _hoverLabel.Show(position, DisplayedValueText, brush.Color);
        }

        // the level keeps a straight end, closed off by its line, inside the frame of the track; only on its last pixels
        // does the end round off with the inner corner, so it never stands over it
        private void UpdateFill()
        {
            if (Track == null) return; // before InitializeComponent

            double innerWidth = Math.Max(0, Track.ActualWidth - 2); // inside the 1 px frame
            double width = Math.Round(innerWidth * Fraction);
            double radius = TrackCornerRadius - 1;
            double endRadius = Math.Clamp(radius - (innerWidth - width), 0, radius);

            Fill.Width = width;
            Fill.CornerRadius = new CornerRadius(radius, endRadius, endRadius, radius);
            Fill.Visibility = width >= 1 ? Visibility.Visible : Visibility.Collapsed;
            UpdateHover();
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
            MaximumText = FormatMaximum(Maximum, viewModel?.SensorType ?? SensorType);
            UpdateHover();

            ValueBrush = viewModel?.CurrentValueColor ?? DefaultTextColor.ForTheme(isDark);

            Windows.UI.Color color = viewModel != null && viewModel.IsThresholdColorActive
                && viewModel.CurrentValueColor is SolidColorBrush threshold
                    ? threshold.Color
                    : ResolveGraphColor(viewModel, isDark);

            // new brushes only when the color changes, not with every tick
            if (BarBrush is SolidColorBrush current && current.Color == color) return;
            BarBrush = new SolidColorBrush(color);
            AreaBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(AreaAlpha, color.R, color.G, color.B));
            EdgeBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(EdgeAlpha, color.R, color.G, color.B));
        }

        // the rule of the graph cards on the graphs page: the sensor type color when that setting is on and the type
        // has one, the hardware color otherwise
        private Windows.UI.Color ResolveGraphColor(SensorGraphViewModel viewModel, bool isDark)
        {
            string sensorType = viewModel?.SensorType ?? SensorType;
            if (SettingsService.Instance.PerformanceUseSensorTypeColors
                && sensorType != null
                && SensorTypeGroupInfo.TryGetColors(sensorType, viewModel?.SensorName, out var typeColors))
            {
                return typeColors.ForTheme(isDark);
            }

            return HardwareGroupInfo.GetProfile(HardwareKind).Colors.ForTheme(isDark);
        }
    }
}
