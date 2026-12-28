using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Windows.Foundation;

using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.SensorBar
{
    // the composition bar:
    // one bar split into the parts of a whole (the memory as the Task Manager splits it), drawn like SensorBarControl
    // in the content area: the track a graph card, a filled part the area fill of a graph, every part closed off by the
    // line of a graph; the parts read against their sum
    // the status row names the whole and carries its sum gray at the right, where a graph card has its y-max; every
    // part with its value stands under the bar, wrapping in a narrow view
    // the color follows the rule of the graphs page: the sensor type color while that setting is on, else the hardware
    // color
    public sealed partial class CompositionBarControl : UserControl
    {
        private readonly List<TextBlock> _legendValues = new();
        private readonly List<CompositionSegment> _legendSegments = new();
        private IReadOnlyList<CompositionSegment> _subscribedSegments = Array.Empty<CompositionSegment>();
        private bool _isLoaded;

        // the drawn parts with a line, inner x from and to, for the hover label
        private readonly List<(double Start, double End, CompositionSegment Segment, Windows.UI.Color Color)> _hoverParts = new();
        private readonly BarHoverLabel _hoverLabel;
        private Point? _hoverPosition; // the pointer over the track, null while it is elsewhere

        public CompositionBarControl()
        {
            InitializeComponent();
            _hoverLabel = new BarHoverLabel(HoverCanvas);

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

        // the name of the whole the parts make up
        public string Title
        {
            get => (string)GetValue(TitleProperty);
            set => SetValue(TitleProperty, value);
        }
        public static readonly DependencyProperty TitleProperty =
            DependencyProperty.Register(nameof(Title), typeof(string), typeof(CompositionBarControl), new PropertyMetadata(string.Empty));

        // the sum of the parts, gray at the right of the status row
        public string MaximumText
        {
            get => (string)GetValue(MaximumTextProperty);
            private set => SetValue(MaximumTextProperty, value);
        }
        public static readonly DependencyProperty MaximumTextProperty =
            DependencyProperty.Register(nameof(MaximumText), typeof(string), typeof(CompositionBarControl), new PropertyMetadata(""));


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

        // the name and value of the part under the pointer ("In Use: 20.9 GB"); none over the empty rest
        private void UpdateHover()
        {
            if (_hoverPosition is { } position)
            {
                double x = position.X - 1; // inside the 1 px frame
                foreach (var part in _hoverParts)
                {
                    if (x < part.Start || x > part.End) continue;

                    string value = part.Segment.ViewModel?.CurrentValueText ?? "-";
                    _hoverLabel.Show(position, $"{part.Segment.Label}: {value}", part.Color);
                    return;
                }
            }

            _hoverLabel.Hide();
        }


        // === drawing ===

        // one entry per part: its name secondary, its value primary
        private void RebuildLegend()
        {
            LegendPanel.Children.Clear();
            _legendValues.Clear();
            _legendSegments.Clear();

            var caption = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
            var secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

            foreach (var segment in Segments ?? Array.Empty<CompositionSegment>())
            {
                var value = new TextBlock { Style = caption };
                var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                entry.Children.Add(new TextBlock { Style = caption, Foreground = secondary, Text = segment.Label });
                entry.Children.Add(value);
                LegendPanel.Children.Add(entry);
                _legendValues.Add(value);
                _legendSegments.Add(segment);
            }
        }

        // the parts side by side, each as wide as its share of the sum; the edges are rounded cumulatively so the
        // widths never drift from the sum; only a part that reaches the end of the track rounds off with its corner
        private void Rebuild()
        {
            var segments = Segments ?? Array.Empty<CompositionSegment>();
            PartsPanel.Children.Clear();
            _hoverParts.Clear();

            double[] values = segments.Select(s => s.ViewModel is { } vm && !double.IsNaN(vm.CurrentRaw) ? Math.Max(0, vm.CurrentRaw) : 0).ToArray();
            double total = values.Sum();

            for (int i = 0; i < _legendValues.Count; i++)
            {
                _legendValues[i].Text = _legendSegments[i].ViewModel?.CurrentValueText ?? "-";
            }
            MaximumText = SensorBarControl.FormatMaximum(total, segments.FirstOrDefault(s => s.ViewModel != null)?.ViewModel.SensorType);

            double innerWidth = Math.Max(0, Track.ActualWidth - 2); // inside the 1 px frame
            if (total <= 0 || innerWidth <= 0)
            {
                UpdateHover();
                return;
            }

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
                    _hoverParts.Add((start, end, segment, color));
                }
                else if (width > 0)
                {
                    PartsPanel.Children.Add(new Border { Width = width });
                }

                start = end;
            }

            UpdateHover();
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
