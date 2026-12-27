using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

using FluentSensors.Common.Localization;
using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.SensorBar
{
    // the composition bar:
    // one bar split into the parts of a whole (the memory as the Task Manager splits it), drawn like SensorBarControl
    // in the content area: the track a graph card, a filled part the area fill of a graph, every part closed off by the
    // line of a graph; the parts read against their sum
    // read like SensorBarControl: the filled part with its value in the status row, the other parts and the sum under
    // the bar, wrapping in a narrow view
    // the color follows the rule of the graphs page: the sensor type color while that setting is on, else the hardware
    // color
    public sealed partial class CompositionBarControl : UserControl
    {
        private readonly List<TextBlock> _legendValues = new();
        private readonly List<CompositionSegment> _legendSegments = new();
        private TextBlock _totalText;
        private IReadOnlyList<CompositionSegment> _subscribedSegments = Array.Empty<CompositionSegment>();
        private bool _isLoaded;

        public CompositionBarControl()
        {
            InitializeComponent();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            ActualThemeChanged += (_, _) => Rebuild();
        }


        // === dependency properties ===

        public IReadOnlyList<CompositionSegment> Segments
        {
            get => (IReadOnlyList<CompositionSegment>)GetValue(SegmentsProperty);
            set => SetValue(SegmentsProperty, value);
        }
        public static readonly DependencyProperty SegmentsProperty =
            DependencyProperty.Register(nameof(Segments), typeof(IReadOnlyList<CompositionSegment>), typeof(CompositionBarControl),
                new PropertyMetadata(null, (d, _) => ((CompositionBarControl)d).OnSegmentsChanged()));

        public HardwareGroupKind HardwareKind
        {
            get => (HardwareGroupKind)GetValue(HardwareKindProperty);
            set => SetValue(HardwareKindProperty, value);
        }
        public static readonly DependencyProperty HardwareKindProperty =
            DependencyProperty.Register(nameof(HardwareKind), typeof(HardwareGroupKind), typeof(CompositionBarControl),
                new PropertyMetadata(HardwareGroupKind.Other, (d, _) => ((CompositionBarControl)d).Rebuild()));

        // the status row: the name and the value of the filled part
        public string Title
        {
            get => (string)GetValue(TitleProperty);
            private set => SetValue(TitleProperty, value);
        }
        public static readonly DependencyProperty TitleProperty =
            DependencyProperty.Register(nameof(Title), typeof(string), typeof(CompositionBarControl), new PropertyMetadata(string.Empty));

        public string ValueText
        {
            get => (string)GetValue(ValueTextProperty);
            private set => SetValue(ValueTextProperty, value);
        }
        public static readonly DependencyProperty ValueTextProperty =
            DependencyProperty.Register(nameof(ValueText), typeof(string), typeof(CompositionBarControl), new PropertyMetadata("-"));

        public Brush ValueBrush
        {
            get => (Brush)GetValue(ValueBrushProperty);
            private set => SetValue(ValueBrushProperty, value);
        }
        public static readonly DependencyProperty ValueBrushProperty =
            DependencyProperty.Register(nameof(ValueBrush), typeof(Brush), typeof(CompositionBarControl), new PropertyMetadata(null));


        // === bindable helper surfaces ===

        private double GetBarHeight() => SensorBarControl.CardBarHeight;
        private CornerRadius GetTrackCornerRadius() => new(SensorBarControl.TrackCornerRadius);
        private Thickness GetStatusRowMargin() => new(0, 0, 0, SensorBarControl.TextGap - 1);
        private Thickness GetTitleInset() => new(SensorBarControl.TitleInset, 0, 0, 0);
        private Thickness GetValueInset() => new(0, 0, SensorBarControl.ValueInset, 0);
        private Thickness GetLegendMargin() =>
            new(SensorBarControl.TitleInset, SensorBarControl.TextGap, SensorBarControl.ValueInset, 0);


        // === lifetime ===

        // subscribed only while loaded, so a cached view drops its handlers on the view models and the settings
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = true;
            SettingsService.Instance.PerformanceSensorTypeColorsChanged -= Rebuild;
            SettingsService.Instance.PerformanceSensorTypeColorsChanged += Rebuild;
            Subscribe(Segments);
            RebuildLegend();
            Rebuild();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = false;
            SettingsService.Instance.PerformanceSensorTypeColorsChanged -= Rebuild;
            Subscribe(null);
        }

        private void OnSegmentsChanged()
        {
            if (_isLoaded) Subscribe(Segments);
            RebuildLegend();
            Rebuild();
        }

        private void Subscribe(IReadOnlyList<CompositionSegment> segments)
        {
            foreach (var segment in _subscribedSegments)
            {
                if (segment.ViewModel != null) segment.ViewModel.PropertyChanged -= OnSegmentPropertyChanged;
            }
            _subscribedSegments = segments ?? Array.Empty<CompositionSegment>();
            foreach (var segment in _subscribedSegments)
            {
                if (segment.ViewModel != null) segment.ViewModel.PropertyChanged += OnSegmentPropertyChanged;
            }
        }

        private void OnSegmentPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SensorGraphViewModel.CurrentRaw)) Rebuild();
        }

        private void Track_SizeChanged(object sender, SizeChangedEventArgs e) => Rebuild();


        // === drawing ===

        // one entry per part that is not filled: its name secondary, its value primary; then the sum, secondary
        private void RebuildLegend()
        {
            LegendPanel.Children.Clear();
            _legendValues.Clear();
            _legendSegments.Clear();

            var caption = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
            var secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

            foreach (var segment in (Segments ?? Array.Empty<CompositionSegment>()).Where(s => !s.IsFilled))
            {
                var value = new TextBlock { Style = caption };
                var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                entry.Children.Add(new TextBlock { Style = caption, Foreground = secondary, Text = segment.Label });
                entry.Children.Add(value);
                LegendPanel.Children.Add(entry);
                _legendValues.Add(value);
                _legendSegments.Add(segment);
            }

            _totalText = new TextBlock { Style = caption, Foreground = secondary };
            LegendPanel.Children.Add(_totalText);
        }

        // the parts side by side, each as wide as its share of the sum; the edges are rounded cumulatively so the
        // widths never drift from the sum; only a part that reaches the end of the track rounds off with its corner
        private void Rebuild()
        {
            var segments = Segments ?? Array.Empty<CompositionSegment>();
            PartsPanel.Children.Clear();

            double[] values = segments.Select(s => s.ViewModel is { } vm && !double.IsNaN(vm.CurrentRaw) ? Math.Max(0, vm.CurrentRaw) : 0).ToArray();
            double total = values.Sum();

            var filled = segments.FirstOrDefault(s => s.IsFilled);
            Title = filled?.Label ?? string.Empty;
            ValueText = filled?.ViewModel?.CurrentValueText ?? "-";
            ValueBrush = filled?.ViewModel?.CurrentValueColor ?? DefaultTextColor.ForTheme(ActualTheme == ElementTheme.Dark);

            for (int i = 0; i < _legendValues.Count; i++)
            {
                _legendValues[i].Text = _legendSegments[i].ViewModel?.CurrentValueText ?? "-";
            }
            if (_totalText != null)
            {
                string sensorType = segments.FirstOrDefault(s => s.ViewModel != null)?.ViewModel.SensorType ?? "Data";
                _totalText.Text = total > 0 ? AppStrings.Format("SensorBar_OfTotal", SensorUnitFormatter.Format(total, sensorType)) : "";
            }

            double innerWidth = Math.Max(0, Track.ActualWidth - 2); // inside the 1 px frame
            if (total <= 0 || innerWidth <= 0) return;

            bool isDark = ActualTheme == ElementTheme.Dark;
            double radius = SensorBarControl.TrackCornerRadius - 1;
            double edge = 0;
            double start = 0;

            for (int i = 0; i < segments.Count; i++)
            {
                edge += values[i];
                double end = Math.Round(innerWidth * edge / total);
                double width = end - start;
                var segment = segments[i];

                if (segment.HasLine && width >= 1)
                {
                    Windows.UI.Color color = ResolveColor(segment.ViewModel, isDark);
                    double startRadius = start == 0 ? radius : 0;
                    double endRadius = Math.Clamp(radius - (innerWidth - end), 0, radius);

                    PartsPanel.Children.Add(new Border
                    {
                        Width = width,
                        Background = segment.IsFilled
                            ? new SolidColorBrush(Windows.UI.Color.FromArgb(SensorBarControl.AreaAlpha, color.R, color.G, color.B))
                            : null,
                        BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(SensorBarControl.EdgeAlpha, color.R, color.G, color.B)),
                        BorderThickness = new Thickness(0, 0, 1, 0),
                        CornerRadius = new CornerRadius(startRadius, endRadius, endRadius, startRadius)
                    });
                }
                else if (width > 0)
                {
                    PartsPanel.Children.Add(new Border { Width = width });
                }

                start = end;
            }
        }

        // the rule of the graph cards on the graphs page
        private Windows.UI.Color ResolveColor(SensorGraphViewModel viewModel, bool isDark)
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
