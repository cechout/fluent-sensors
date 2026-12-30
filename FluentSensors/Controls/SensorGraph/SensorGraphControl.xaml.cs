using LiveChartsCore;
using LiveChartsCore.Drawing;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using System;
using System.Collections.ObjectModel;

using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Diagnostics;


namespace FluentSensors.Controls.SensorGraph
{
    // the sensor graph:
    // a self-contained graph that owns every LiveCharts internal; consumers bind values, colors, scaling,
    // threshold and label properties
    //
    // split across three files:
    // - SensorGraphControl.xaml.cs: fields, constructor, bindings, every DependencyProperty
    // - SensorGraphControl.Rendering.cs: colors and sections (ApplyStroke, RebuildSections)
    // - SensorGraphControl.Hover.cs: pointer hover
    public sealed partial class SensorGraphControl : UserControl
    {
        // === fields ===

        // --- layout constants ---

        // stacked text
        private const double StackedLineSpacing = 3;

        // centered text, and the bar below it on a compact card, moves up by this, in DIP;
        // the line box keeps room for descenders below, so digits and capitals sit low when the box is centered
        // (TaskbarSideSlot uses it too)
        internal const double CenteredTextLift = 1;

        // level bar of a compact card (IsCompact), in DIP
        internal const double LevelBarThickness = 3;
        private const double LevelBarInset = 3; // from the top or bottom card edge, and the ends of a bar beside stacked text
        private const double LevelBarSideInset = 3; // a bar across the card, from its sides
        private const double LevelBarStackedSideGap = 0; // a bar beside stacked text, further in from the side than LevelBarInset
        private const double LevelBarTextGap = 6; // between stacked text and the bar beside it
        internal const double LevelBarCenterGap = 6; // between centered text and the bar below it
        internal const double LevelBarFootInset = 3; // a bar alone at the foot (the side taskbar slot), from the foot
        private const byte LevelBarTrackAlpha = 70;
        private const double LevelBarThresholdMarkLength = LevelBarThickness; // along the bar, a square of the bar
        private const double LevelBarThresholdGap = 1; // cut out of the bar on each side of the mark, a native divider

        private readonly Axis _yAxis;
        private readonly Axis _xAxis;
        private readonly SolidColorPaint _crosshairPaint;

        // stepline and smooth are two series types (StepLineSeries, LineSeries), so a style switch swaps the series;
        // both built once, one bound at a time (see ApplyLineStyle)
        private readonly StepLineSeries<double?> _stepSeries;
        private readonly LineSeries<double?> _smoothSeries;
        private ISeries _lineSeries; // the active one
        private bool _isPointerOverChart = false;
        private Windows.Foundation.Point _lastPointerPosition;
        private readonly DispatcherTimer _thresholdLabelTimer;
        private bool _isLoaded;

        // live rendering gate:
        // an off-screen graph is detached from its data, so LiveCharts does no per-tick work; the values keep updating
        // and one repaint catches up when shown again (see SetRenderingActive);
        // active by default, so an ungated graph (the sidebar mini graphs) just renders
        private bool _isRenderingActive = true;
        private ObservableCollection<double?> _boundValues;
        private bool _isValuesSubscribed;

        // in a live visual tree; only tells a permanent removal from a transient Unloaded/Loaded
        // cycle, see OnControlUnloaded
        private bool _isInLiveTree;

        // what _lineSeries points at while detached; an inert empty list, so nothing redraws off-screen
        private readonly ObservableCollection<double?> _detachedValues = new();

        // the y range has 0 at the top and the series hangs from it, see ApplyYRange
        private bool _isHangingRange;

        // the root the chart bleed follows for its scale, see ApplyChartBleed
        private XamlRoot _bleedRoot;

        private readonly SolidColorBrush _levelBarFillBrush = new();
        private readonly SolidColorBrush _levelBarTrackBrush = new();
        private readonly SolidColorBrush _levelBarThresholdMarkBrush = new();
        private bool _isLevelBarVertical;

        // rendering graphs across every window, for the title bar status readout; (written on the UI thread, read from
        // a timer thread, a stale read for one tick is harmless)
        private static int _activeRenderingCount;
        public static int ActiveRenderingCount => _activeRenderingCount;


        // === constructor ===

        public SensorGraphControl()
        {
            InitializeComponent();

            // rendering by default, so counted right away
            _activeRenderingCount++;

            // the two series; stepline by default (see ApplyLineStyle)
            _stepSeries = new StepLineSeries<double?>
            {
                Values = new ObservableCollection<double?>(),
                GeometrySize = 0,
                DataPadding = new LvcPoint(0, 0)
            };
            _smoothSeries = new LineSeries<double?>
            {
                Values = new ObservableCollection<double?>(),
                GeometrySize = 0,
                DataPadding = new LvcPoint(0, 0),
                LineSmoothness = 1.00 // 0 = straight segments, 1 = most curved
            };
            _lineSeries = _stepSeries;
            Series = new ISeries[] { _lineSeries };

            // y-axis
            _yAxis = new Axis
            {
                IsVisible = false,
                MinLimit = 0,
                MaxLimit = null
            };
            YAxes = new ICartesianAxis[] { _yAxis };

            // x-axis, with the crosshair line following the pointer
            _crosshairPaint = new SolidColorPaint(SKColors.Gray.WithAlpha(180))
            {
                StrokeThickness = 1,
                PathEffect = new DashEffect(new float[] { 3, 3 })
            };
            _xAxis = new Axis
            {
                IsVisible = false,
                CrosshairPaint = _crosshairPaint,
                CrosshairLabelsPaint = null,
                CrosshairSnapEnabled = false
            };
            XAxes = new ICartesianAxis[] { _xAxis };

            _thresholdLabelTimer = new DispatcherTimer { Interval = System.TimeSpan.FromSeconds(2) };
            _thresholdLabelTimer.Tick += (s, e) =>
            {
                _thresholdLabelTimer.Stop();
                ThresholdValueLabelBorder.Visibility = Visibility.Collapsed;
            };

            Chart.PointerMoved += OnChartPointerMoved;
            Chart.PointerExited += OnChartPointerExited;
            Chart.UpdateStarted += Chart_UpdateStarted;
            Loaded += OnControlLoaded;
            Unloaded += OnControlUnloaded;

            LevelBarFill.Background = _levelBarFillBrush;
            LevelBarTrack.Background = _levelBarTrackBrush;
            LevelBarFarFill.Background = _levelBarFillBrush;
            LevelBarFarTrack.Background = _levelBarTrackBrush;
            LevelBarThresholdMark.Background = _levelBarThresholdMarkBrush;

            // initial visuals and threshold state
            ApplyStroke();
            RebuildSections();
            ApplyCardBackground();
            ApplyCardBorder();
        }


        // === livecharts binding surfaces ===

        // bound by the CartesianChart in SensorGraphControl.xaml
        public ISeries[] Series { get; }
        public ICartesianAxis[] XAxes { get; }
        public ICartesianAxis[] YAxes { get; }
        public RectangularSection[] Sections { get; private set; } = Array.Empty<RectangularSection>();
        public LiveChartsCore.Measure.Margin ChartMargin { get; } = new LiveChartsCore.Measure.Margin(0);


        // === dependency properties ===

        // DependencyProperty: Values
        public ObservableCollection<double?> Values
        {
            get => (ObservableCollection<double?>)GetValue(ValuesProperty);
            set => SetValue(ValuesProperty, value);
        }

        public static readonly DependencyProperty ValuesProperty =
            DependencyProperty.Register(
                nameof(Values),
                typeof(ObservableCollection<double?>),
                typeof(SensorGraphControl),
                new PropertyMetadata(null, OnValuesChanged));

        private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorGraphControl g) return;

            // detaches the previous collection and our CollectionChanged handler
            g.DetachFromBoundValues();

            // null (the sensor does not exist on this hardware) becomes an empty collection, or the chart would keep
            // showing the previous ViewModels data
            g._boundValues = e.NewValue as ObservableCollection<double?> ?? new ObservableCollection<double?>();

            // an off-screen graph only remembers the collection until it is shown (see SetRenderingActive)
            if (g._isRenderingActive)
            {
                g.AttachToBoundValues();
                g.ApplyYRange();
                g.ApplyStroke();
            }
        }

        // runs on every added or removed point (every AddDataPoint)
        private void OnValuesCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (IsAutoScaled) ApplyYRange(); // the range follows the data
            ApplyStroke();
            RebuildSections();

            if (_isPointerOverChart)
            {
                UpdateHoverAtPointer();
            }

            if (ThresholdValue is not null && ThresholdValueLabelBorder.Visibility == Visibility.Visible)
            {
                PositionThresholdLabel();
            }
        }


        // === live rendering gate ===

        public bool IsRenderingActive => _isRenderingActive;

        // for the panel around the graph, which pauses its own per-tick work with it
        public event EventHandler RenderingActiveChanged;

        // switches live rendering without destroying the graph:
        // off - detached from the live values, no LiveCharts work and no repaint per tick
        // on - rejoined, with one catch-up repaint
        public void SetRenderingActive(bool active)
        {
            if (_isRenderingActive == active) return;
            _isRenderingActive = active;
            _activeRenderingCount += active ? 1 : -1;
            RenderingActiveChanged?.Invoke(this, EventArgs.Empty);

            if (active)
            {
                AttachToBoundValues();
                ApplyYRange();
                ForceRepaint(); // catches up on every missed tick
            }
            else
            {
                DetachFromBoundValues();
            }
        }

        // the live values and our repaint handler back on _lineSeries; idempotent
        private void AttachToBoundValues()
        {
            _boundValues ??= new ObservableCollection<double?>();
            _lineSeries.Values = IsCompact ? _detachedValues : _boundValues; // a compact card only reads the newest value

            if (!_isValuesSubscribed)
            {
                _boundValues.CollectionChanged += OnValuesCollectionChanged;
                _isValuesSubscribed = true;
            }
        }

        // the inert list on _lineSeries and our handler off the live values; they keep updating, nobody listens
        private void DetachFromBoundValues()
        {
            if (_isValuesSubscribed && _boundValues != null)
            {
                _boundValues.CollectionChanged -= OnValuesCollectionChanged;
            }
            _isValuesSubscribed = false;
            _lineSeries.Values = _detachedValues;
        }

        // swaps stepline and smooth on the same data and forces a repaint (the ApplyStroke guard would see an unchanged
        // signature and leave the new series unpainted)
        private void ApplyLineStyle()
        {
            ISeries target = LineStyle == GraphLineStyle.Smooth ? _smoothSeries : _stepSeries;
            if (ReferenceEquals(target, _lineSeries)) return;

            _lineSeries = target;
            _lineSeries.Values = _isValuesSubscribed && _boundValues != null && !IsCompact ? _boundValues : _detachedValues;

            // set once by the xaml binding, driven from code after that (like Chart.Sections in RebuildSections)
            Chart.Series = new ISeries[] { _lineSeries };
            ForceRepaint();
        }


        // DependencyProperty: AccentColor
        public Windows.UI.Color AccentColor
        {
            get => (Windows.UI.Color)GetValue(AccentColorProperty);
            set => SetValue(AccentColorProperty, value);
        }
        public static readonly DependencyProperty AccentColorProperty =
            DependencyProperty.Register(
                nameof(AccentColor),
                typeof(Windows.UI.Color),
                typeof(SensorGraphControl),
                new PropertyMetadata(Windows.UI.Color.FromArgb(255, 0, 120, 212), OnAccentColorChanged));

        private static void OnAccentColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g && e.NewValue is Windows.UI.Color c)
            {
                g.ApplyStroke();
            }
        }


        // DependencyProperty: LineStyle
        // stepline or smooth; the global setting, via SensorGraphViewModel.GraphLineStyle
        public GraphLineStyle LineStyle
        {
            get => (GraphLineStyle)GetValue(LineStyleProperty);
            set => SetValue(LineStyleProperty, value);
        }

        public static readonly DependencyProperty LineStyleProperty =
            DependencyProperty.Register(
                nameof(LineStyle),
                typeof(GraphLineStyle),
                typeof(SensorGraphControl),
                new PropertyMetadata(GraphLineStyle.Stepline, OnLineStyleChanged));

        private static void OnLineStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g) g.ApplyLineStyle();
        }


        // DependencyProperty: FillFade
        // a flat fill or one that fades towards the bottom; the global setting, via SensorGraphViewModel.GraphFillFade
        public bool FillFade
        {
            get => (bool)GetValue(FillFadeProperty);
            set => SetValue(FillFadeProperty, value);
        }

        public static readonly DependencyProperty FillFadeProperty =
            DependencyProperty.Register(
                nameof(FillFade),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(false, OnFillFadeChanged));

        private static void OnFillFadeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            // a full repaint, since the area under the line and the alarm zones both follow it
            if (d is SensorGraphControl g) g.ForceRepaint();
        }


        // DependencyProperty: IsAutoScaled
        public bool IsAutoScaled
        {
            get => (bool)GetValue(IsAutoScaledProperty);
            set => SetValue(IsAutoScaledProperty, value);
        }

        public static readonly DependencyProperty IsAutoScaledProperty =
            DependencyProperty.Register(
                nameof(IsAutoScaled),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(true, OnScaleChanged));


        // DependencyProperty: ManualYMax
        public double ManualYMax
        {
            get => (double)GetValue(ManualYMaxProperty);
            set => SetValue(ManualYMaxProperty, value);
        }

        public static readonly DependencyProperty ManualYMaxProperty =
            DependencyProperty.Register(
                nameof(ManualYMax),
                typeof(double),
                typeof(SensorGraphControl),
                new PropertyMetadata(100.0, OnScaleChanged));

        // IsAutoScaled and ManualYMax both set the y range
        private static void OnScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g)
            {
                g.ApplyYRange();
                g.ApplyStroke(); // the threshold moves relative to the range
                g.RebuildSections();
                g.ShowThresholdLabelBriefly();
            }
        }


        // DependencyProperty: SensorType
        // the raw LHM SensorType ("Clock"); only scales the threshold and hover labels into ValueUnit
        public string SensorType
        {
            get => (string)GetValue(SensorTypeProperty);
            set => SetValue(SensorTypeProperty, value);
        }

        public static readonly DependencyProperty SensorTypeProperty =
            DependencyProperty.Register(
                nameof(SensorType),
                typeof(string),
                typeof(SensorGraphControl),
                new PropertyMetadata(string.Empty, OnSensorTypeChanged));

        // refreshes the threshold label when a visible control is rebound to another sensor (a sensor switch)
        private static void OnSensorTypeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g) g.ShowThresholdLabelBriefly();
        }


        // DependencyProperty: ValueUnit
        // the unit of the y-axis (SensorGraphViewModel.ActualYMaxUnit); the hover and threshold labels show their
        // numbers in it, empty lets each value scale on its own
        public string ValueUnit
        {
            get => (string)GetValue(ValueUnitProperty);
            set => SetValue(ValueUnitProperty, value);
        }

        public static readonly DependencyProperty ValueUnitProperty =
            DependencyProperty.Register(
                nameof(ValueUnit),
                typeof(string),
                typeof(SensorGraphControl),
                new PropertyMetadata(string.Empty));


        // DependencyProperty: LabelNumberFormat
        // the number format of the hover and threshold labels (SensorGraphViewModel.LabelNumberFormat)
        public string LabelNumberFormat
        {
            get => (string)GetValue(LabelNumberFormatProperty);
            set => SetValue(LabelNumberFormatProperty, value);
        }

        public static readonly DependencyProperty LabelNumberFormatProperty =
            DependencyProperty.Register(
                nameof(LabelNumberFormat),
                typeof(string),
                typeof(SensorGraphControl),
                new PropertyMetadata("F1"));


        // DependencyProperty: ThresholdValue
        public double? ThresholdValue
        {
            get => (double?)GetValue(ThresholdValueProperty);
            set => SetValue(ThresholdValueProperty, value);
        }

        public static readonly DependencyProperty ThresholdValueProperty =
            DependencyProperty.Register(
                nameof(ThresholdValue),
                typeof(double?),
                typeof(SensorGraphControl),
                new PropertyMetadata(null, OnThresholdChanged));

        private static void OnThresholdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g)
            {
                g.RebuildSections();
                g.ApplyStroke();
                g.ShowThresholdLabelBriefly();
            }
        }


        // DependencyProperty: ThresholdDirection
        public ThresholdDirection ThresholdDirection
        {
            get => (ThresholdDirection)GetValue(ThresholdDirectionProperty);
            set => SetValue(ThresholdDirectionProperty, value);
        }
        public static readonly DependencyProperty ThresholdDirectionProperty =
            DependencyProperty.Register(
                nameof(ThresholdDirection),
                typeof(ThresholdDirection),
                typeof(SensorGraphControl),
                new PropertyMetadata(ThresholdDirection.Above, OnThresholdVisualsChanged));


        // DependencyProperty: ThresholdColor
        public Windows.UI.Color ThresholdColor
        {
            get => (Windows.UI.Color)GetValue(ThresholdColorProperty);
            set
            {
                // duplicate sets are ignored; (the ColorPicker TwoWay binding can round-trip into a StackOverflow)
                var current = (Windows.UI.Color)GetValue(ThresholdColorProperty);
                if (current == value) return;
                SetValue(ThresholdColorProperty, value);
            }
        }

        public static readonly DependencyProperty ThresholdColorProperty =
            DependencyProperty.Register(
                nameof(ThresholdColor),
                typeof(Windows.UI.Color),
                typeof(SensorGraphControl),
                new PropertyMetadata(Windows.UI.Color.FromArgb(255, 220, 50, 50), OnThresholdVisualsChanged));

        // ThresholdDirection and ThresholdColor; both need a full repaint
        private static void OnThresholdVisualsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (Equals(e.OldValue, e.NewValue)) return;

            if (d is SensorGraphControl g)
            {
                g.RebuildSections();
                g.ApplyStroke();
                g.ShowThresholdLabelBriefly();
            }
        }


        // DependencyProperty: ThresholdLabelAlwaysVisible
        public bool ThresholdLabelAlwaysVisible
        {
            get => (bool)GetValue(ThresholdLabelAlwaysVisibleProperty);
            set => SetValue(ThresholdLabelAlwaysVisibleProperty, value);
        }

        public static readonly DependencyProperty ThresholdLabelAlwaysVisibleProperty =
            DependencyProperty.Register(
                nameof(ThresholdLabelAlwaysVisible),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(false, OnThresholdLabelAlwaysVisibleChanged));

        private static void OnThresholdLabelAlwaysVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g) g.ShowThresholdLabelBriefly();
        }


        // DependencyProperty: LabelFollowsPointer
        public bool LabelFollowsPointer
        {
            get => (bool)GetValue(LabelFollowsPointerProperty);
            set => SetValue(LabelFollowsPointerProperty, value);
        }

        public static readonly DependencyProperty LabelFollowsPointerProperty =
            DependencyProperty.Register(
                nameof(LabelFollowsPointer),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(false));


        // DependencyProperty: LabelText
        public string LabelText
        {
            get => (string)GetValue(LabelTextProperty);
            set => SetValue(LabelTextProperty, value);
        }

        public static readonly DependencyProperty LabelTextProperty =
            DependencyProperty.Register(
                nameof(LabelText),
                typeof(string),
                typeof(SensorGraphControl),
                new PropertyMetadata(string.Empty, OnLabelChanged));


        // DependencyProperty: CurrentValueText
        public string CurrentValueText
        {
            get => (string)GetValue(CurrentValueTextProperty);
            set => SetValue(CurrentValueTextProperty, value);
        }

        public static readonly DependencyProperty CurrentValueTextProperty =
            DependencyProperty.Register(
                nameof(CurrentValueText),
                typeof(string),
                typeof(SensorGraphControl),
                new PropertyMetadata(string.Empty, OnCurrentValueChanged));


        // DependencyProperty: CurrentValueColor
        public Microsoft.UI.Xaml.Media.Brush CurrentValueColor
        {
            get => (Microsoft.UI.Xaml.Media.Brush)GetValue(CurrentValueColorProperty);
            set => SetValue(CurrentValueColorProperty, value);
        }

        public static readonly DependencyProperty CurrentValueColorProperty =
            DependencyProperty.Register(
                nameof(CurrentValueColor),
                typeof(Microsoft.UI.Xaml.Media.Brush),
                typeof(SensorGraphControl),
                new PropertyMetadata(null, OnCurrentValueColorChanged));


        // DependencyProperty: LabelLayout
        // size, weight and arrangement of the name and value overlay (SensorGraphViewModel.LabelLayout)
        public GraphLabelLayout LabelLayout
        {
            get => (GraphLabelLayout)GetValue(LabelLayoutProperty);
            set => SetValue(LabelLayoutProperty, value);
        }

        public static readonly DependencyProperty LabelLayoutProperty =
            DependencyProperty.Register(
                nameof(LabelLayout),
                typeof(GraphLabelLayout),
                typeof(SensorGraphControl),
                new PropertyMetadata(GraphLabelLayout.Default, OnLabelLayoutChanged));

        private static void OnLabelLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g) g.ApplyLabelLayout();
        }

        // label layout
        // - side by side: name left and value right in one row
        // - stacked: the value under the name, both on one side
        // - at the top, in the middle or at the foot of the card
        // a compact card adds its level bar, see ApplyLevelBarLayout
        private void ApplyLabelLayout()
        {
            var layout = LabelLayout ?? GraphLabelLayout.Default;

            GraphLabelText.FontSize = layout.FontSize;
            GraphCurrentValueText.FontSize = layout.FontSize;
            GraphCurrentValueText.FontWeight = layout.IsValueSemiBold ? FontWeights.SemiBold : FontWeights.Normal;

            LabelOverlay.VerticalAlignment = layout.Position switch
            {
                GraphLabelPosition.Bottom => VerticalAlignment.Bottom,
                GraphLabelPosition.Center => VerticalAlignment.Center,
                _ => VerticalAlignment.Top
            };

            // stacked: two lines in tight line boxes flush with the card edge, so the block stays above the middle at
            // the top and off the very foot at the bottom; one row keeps the natural line box and its 1 DIP inset
            double stackedLineHeight = layout.IsStacked ? layout.FontSize + StackedLineSpacing : 0;
            foreach (var text in new[] { GraphLabelText, GraphCurrentValueText })
            {
                text.LineHeight = stackedLineHeight;
                text.LineStackingStrategy = layout.IsStacked ? LineStackingStrategy.BlockLineHeight : LineStackingStrategy.MaxHeight;
            }

            var margin = (layout.IsStacked, layout.Position) switch
            {
                (_, GraphLabelPosition.Center) => new Thickness(4, 0, 4, 0),
                (true, GraphLabelPosition.Bottom) => new Thickness(4, 0, 4, 2),
                (true, _) => new Thickness(4, 0, 4, 0),
                (false, GraphLabelPosition.Bottom) => new Thickness(4, 0, 4, 1),
                _ => new Thickness(4, 1, 4, 0)
            };

            // stacked text on a compact card moves in by the bar on its own side
            if (IsCompact && layout.IsStacked)
            {
                double barRoom = LevelBarInset + LevelBarStackedSideGap + LevelBarThickness + LevelBarTextGap;
                if (layout.IsRightAligned) margin.Right = barRoom;
                else margin.Left = barRoom;
            }

            // one centered row on a compact card moves up by the bar below it, so both center together
            if (IsCompact && !layout.IsStacked && layout.Position == GraphLabelPosition.Center)
            {
                margin.Bottom = LevelBarThickness + LevelBarCenterGap;
            }

            // a centered box moves up by half of what it loses at the bottom
            if (layout.Position == GraphLabelPosition.Center) margin.Bottom += 2 * CenteredTextLift;

            LabelOverlay.Margin = margin;

            if (layout.IsStacked)
            {
                var side = layout.IsRightAligned ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                PlaceLabelPart(GraphLabelText, row: 0, column: 0, columnSpan: 2, side, new Thickness(0));
                PlaceLabelPart(GraphCurrentValueText, row: 1, column: 0, columnSpan: 2, side, new Thickness(0));
            }
            else
            {
                PlaceLabelPart(GraphLabelText, row: 0, column: 0, columnSpan: 1, HorizontalAlignment.Left, new Thickness(0, 0, 4, 0));
                PlaceLabelPart(GraphCurrentValueText, row: 0, column: 1, columnSpan: 1, HorizontalAlignment.Right, new Thickness(0));
            }

            ApplyLevelBarLayout(layout);
            FitGraphLabel();
        }

        private static void PlaceLabelPart(TextBlock text, int row, int column, int columnSpan, HorizontalAlignment alignment, Thickness margin)
        {
            Grid.SetRow(text, row);
            Grid.SetColumn(text, column);
            Grid.SetColumnSpan(text, columnSpan);
            text.HorizontalAlignment = alignment;
            text.Margin = margin;
        }

        // the level bar of a compact card:
        // - stacked text: top to bottom on the side the text is aligned to, outside the text
        // - one row: across the card at the edge the text leaves free
        // - one centered row: below it, LevelBarCenterGap apart, both centered together
        // - no label (the side taskbar slot draws its own text): across the foot, or below the centered slot text
        //   (LevelBarTextHeight)
        private void ApplyLevelBarLayout(GraphLabelLayout layout)
        {
            LevelBar.Visibility = IsCompact ? Visibility.Visible : Visibility.Collapsed;
            if (!IsCompact) return;

            _isLevelBarVertical = IsLabelVisible && layout.IsStacked;
            if (_isLevelBarVertical)
            {
                double side = LevelBarInset + LevelBarStackedSideGap;
                LevelBar.Width = LevelBarThickness;
                LevelBar.Height = double.NaN;
                LevelBar.HorizontalAlignment = layout.IsRightAligned ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                LevelBar.VerticalAlignment = VerticalAlignment.Stretch;
                LevelBar.Margin = new Thickness(side, LevelBarInset, side, LevelBarInset);
            }
            else
            {
                // the height of the centered text above the bar, NaN when the text is not centered
                double centeredTextHeight = !IsLabelVisible ? LevelBarTextHeight
                    : layout.Position == GraphLabelPosition.Center ? LabelOverlay.ActualHeight
                    : double.NaN;
                bool isAtTop = IsLabelVisible && layout.Position == GraphLabelPosition.Bottom;

                LevelBar.Width = double.NaN;
                LevelBar.Height = LevelBarThickness;
                LevelBar.HorizontalAlignment = HorizontalAlignment.Stretch;

                if (!double.IsNaN(centeredTextHeight))
                {
                    // centered in the card and moved down by the text and the gap; the text moves up by the bar and
                    // the gap, so the pair is centered
                    LevelBar.VerticalAlignment = VerticalAlignment.Center;
                    LevelBar.Margin = new Thickness(LevelBarSideInset, centeredTextHeight + LevelBarCenterGap, LevelBarSideInset, 2 * CenteredTextLift);
                }
                else if (isAtTop)
                {
                    LevelBar.VerticalAlignment = VerticalAlignment.Top;
                    LevelBar.Margin = new Thickness(LevelBarSideInset, LevelBarInset, LevelBarSideInset, 0);
                }
                else
                {
                    LevelBar.VerticalAlignment = VerticalAlignment.Bottom;
                    LevelBar.Margin = new Thickness(LevelBarSideInset, 0, LevelBarSideInset, IsLabelVisible ? LevelBarInset : LevelBarFootInset);
                }
            }

            ApplyLevelBar();
        }

        // a centered row places the bar by its height, known after layout
        private void LabelOverlay_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (IsCompact && IsLabelVisible) ApplyLevelBarLayout(LabelLayout ?? GraphLabelLayout.Default);
            FitGraphLabel();
        }

        // the fill of the level bar: the newest value as a share of the y range the graph would show, in the threshold
        // color while it breaches; from ApplyStroke, so on every value, color, threshold and scale change
        private void ApplyLevelBar()
        {
            if (!IsCompact) return;

            double? newest = Values is { Count: > 0 } values ? values[^1] : null;
            var (bottom, top) = ComputeCurrentYRange();
            double extent = top != 0 ? top : bottom; // a hanging range fills towards its negative end
            double share = newest is double value && extent != 0 ? Math.Clamp(value / extent, 0, 1) : 0;

            bool isAlarm = newest is double current && ThresholdValue is double threshold
                && (ThresholdDirection == ThresholdDirection.Above ? current > threshold : current < threshold);
            var color = isAlarm ? ThresholdColor : AccentColor;

            _levelBarFillBrush.Color = color;
            _levelBarTrackBrush.Color = Windows.UI.Color.FromArgb(LevelBarTrackAlpha, color.R, color.G, color.B);
            foreach (var scale in new[] { LevelBarScale, LevelBarFarScale })
            {
                scale.ScaleX = _isLevelBarVertical ? 1 : share;
                scale.ScaleY = _isLevelBarVertical ? share : 1;
            }

            ApplyLevelBarThresholdMark(extent);
        }

        // the threshold as a square of the level bar at its share of the y range, like the fill, with a gap cut out
        // of the bar on each side; hidden while the threshold lies outside the range, as the threshold line of the
        // chart is then outside the chart
        private void ApplyLevelBarThresholdMark(double extent)
        {
            double length = _isLevelBarVertical ? LevelBar.ActualHeight : LevelBar.ActualWidth;
            double across = _isLevelBarVertical ? LevelBar.ActualWidth : LevelBar.ActualHeight;
            double share = ThresholdValue is double threshold && extent != 0 ? threshold / extent : double.NaN;
            // too short for the mark and its gaps: also for one pass after a switch between across and upright, while
            // the bar still has the size of the other orientation
            bool fits = length >= LevelBarThresholdMarkLength + (2 * LevelBarThresholdGap) && across > 0;
            if (!fits || !(share >= 0 && share <= 1))
            {
                LevelBarThresholdMark.Visibility = Visibility.Collapsed;
                LevelBarFarPart.Visibility = Visibility.Collapsed;
                LevelBarNearPart.Clip = null;
                return;
            }

            _levelBarThresholdMarkBrush.Color = ThresholdColor;

            // along the bar from its near end (the left, or the top of a vertical bar, where the fill ends), snapped
            // to device pixels so the gaps stay sharp
            double scale = XamlRoot?.RasterizationScale ?? 1;
            double Snap(double v) => Math.Round(v * scale) / scale;
            double position = _isLevelBarVertical ? (1 - share) * length : share * length;
            double markStart = Snap(Math.Clamp(position - (LevelBarThresholdMarkLength / 2), 0, length - LevelBarThresholdMarkLength));
            double markEnd = markStart + Snap(LevelBarThresholdMarkLength);
            double nearEnd = Math.Max(0, markStart - Snap(LevelBarThresholdGap));
            double farStart = Math.Min(length, markEnd + Snap(LevelBarThresholdGap));

            LevelBarNearPart.Clip = new RectangleGeometry { Rect = BarRect(0, nearEnd) };
            LevelBarFarPart.Clip = new RectangleGeometry { Rect = BarRect(farStart, length) };
            LevelBarFarPart.Visibility = Visibility.Visible;

            LevelBarThresholdMark.HorizontalAlignment = _isLevelBarVertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            LevelBarThresholdMark.VerticalAlignment = _isLevelBarVertical ? VerticalAlignment.Top : VerticalAlignment.Stretch;
            LevelBarThresholdMark.Width = _isLevelBarVertical ? double.NaN : markEnd - markStart;
            LevelBarThresholdMark.Height = _isLevelBarVertical ? markEnd - markStart : double.NaN;
            LevelBarThresholdMark.Margin = _isLevelBarVertical ? new Thickness(0, markStart, 0, 0) : new Thickness(markStart, 0, 0, 0);
            LevelBarThresholdMark.Visibility = Visibility.Visible;

            // a stretch along the bar, in the coordinates of the bar
            Windows.Foundation.Rect BarRect(double from, double to) => _isLevelBarVertical
                ? new Windows.Foundation.Rect(0, from, across, Math.Max(0, to - from))
                : new Windows.Foundation.Rect(from, 0, Math.Max(0, to - from), across);
        }

        // the mark is placed by the length of the bar, known after layout
        private void LevelBar_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (IsCompact) ApplyLevelBar();
        }


        // DependencyProperty: IsCompact
        // a compact card: the level bar of ApplyLevelBar in place of the chart, which then gets no live values
        public bool IsCompact
        {
            get => (bool)GetValue(IsCompactProperty);
            set => SetValue(IsCompactProperty, value);
        }

        public static readonly DependencyProperty IsCompactProperty =
            DependencyProperty.Register(
                nameof(IsCompact),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(false, (d, e) => ((SensorGraphControl)d).ApplyCompact()));

        // DependencyProperty: LevelBarTextHeight
        // the height of the text the side taskbar slot centers over a compact card without a label, which puts its
        // bar below that text; NaN keeps the bar at the foot
        public double LevelBarTextHeight
        {
            get => (double)GetValue(LevelBarTextHeightProperty);
            set => SetValue(LevelBarTextHeightProperty, value);
        }

        public static readonly DependencyProperty LevelBarTextHeightProperty =
            DependencyProperty.Register(
                nameof(LevelBarTextHeight),
                typeof(double),
                typeof(SensorGraphControl),
                new PropertyMetadata(double.NaN, (d, e) =>
                {
                    var graph = (SensorGraphControl)d;
                    if (graph.IsCompact) graph.ApplyLevelBarLayout(graph.LabelLayout ?? GraphLabelLayout.Default);
                }));

        private void ApplyCompact()
        {
            var chartVisibility = IsCompact ? Visibility.Collapsed : Visibility.Visible;
            Chart.Visibility = chartVisibility;
            HoverCanvas.Visibility = chartVisibility;
            HoverLabelCanvas.Visibility = chartVisibility;

            if (_isRenderingActive) AttachToBoundValues(); // hands the live values to the chart or takes them back
            ApplyLabelLayout();
            if (!IsCompact) ForceRepaint(); // the chart missed every value while compact
        }


        // DependencyProperty: IsGraphBlurred
        // a slight blur on line and fill (the taskbar graph)
        public bool IsGraphBlurred
        {
            get => (bool)GetValue(IsGraphBlurredProperty);
            set => SetValue(IsGraphBlurredProperty, value);
        }

        public static readonly DependencyProperty IsGraphBlurredProperty =
            DependencyProperty.Register(
                nameof(IsGraphBlurred),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(false, (d, e) => ((SensorGraphControl)d).ApplyStroke()));


        // DependencyProperty: IsLabelVisible
        public bool IsLabelVisible
        {
            get => (bool)GetValue(IsLabelVisibleProperty);
            set => SetValue(IsLabelVisibleProperty, value);
        }

        public static readonly DependencyProperty IsLabelVisibleProperty =
            DependencyProperty.Register(
                nameof(IsLabelVisible),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(false, OnIsLabelVisibleChanged));

        // a compact card without a label puts its bar along the foot
        private static void OnIsLabelVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            OnLabelChanged(d, e);
            if (d is SensorGraphControl g && g.IsCompact) g.ApplyLabelLayout();
        }


        // DependencyProperty: IsNameVisible
        public bool IsNameVisible
        {
            get => (bool)GetValue(IsNameVisibleProperty);
            set => SetValue(IsNameVisibleProperty, value);
        }

        public static readonly DependencyProperty IsNameVisibleProperty =
            DependencyProperty.Register(
                nameof(IsNameVisible),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(true, OnLabelChanged));


        // DependencyProperty: IsCurrentValueVisible
        public bool IsCurrentValueVisible
        {
            get => (bool)GetValue(IsCurrentValueVisibleProperty);
            set => SetValue(IsCurrentValueVisibleProperty, value);
        }

        public static readonly DependencyProperty IsCurrentValueVisibleProperty =
            DependencyProperty.Register(
                nameof(IsCurrentValueVisible),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(true, OnLabelChanged));

        // LabelText, CurrentValueText, IsLabelVisible, IsNameVisible, IsCurrentValueVisible
        private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorGraphControl g) return;

            g.GraphLabelText.Text = g.LabelText ?? string.Empty;
            g.GraphLabelText.Visibility = g.IsLabelVisible && g.IsNameVisible && !string.IsNullOrEmpty(g.LabelText)
                ? Visibility.Visible
                : Visibility.Collapsed;

            g.GraphCurrentValueText.Text = g.CurrentValueText ?? string.Empty;
            g.GraphCurrentValueText.Visibility = g.IsLabelVisible && g.IsCurrentValueVisible && !string.IsNullOrEmpty(g.CurrentValueText)
                ? Visibility.Visible
                : Visibility.Collapsed;

            g.FitGraphLabel();
        }

        // the name in the room the overlay leaves it: the whole width when stacked, beside the value otherwise; see
        // TitleFit for the steps below one letter and the ellipsis
        private void FitGraphLabel()
        {
            string fullText = LabelText ?? string.Empty;
            double room = LabelOverlay.ActualWidth;
            if (room <= 0 || GraphLabelText.Visibility != Visibility.Visible)
            {
                GraphLabelText.Text = fullText;
                return;
            }

            if (LabelLayout?.IsStacked != true)
            {
                double value = GraphCurrentValueText.Visibility == Visibility.Visible
                    ? TitleFit.Measure(GraphCurrentValueText, GraphCurrentValueText.Text)
                    : 0;
                room -= value + GraphLabelText.Margin.Right;
            }

            GraphLabelText.Text = TitleFit.Fit(GraphLabelText, fullText, room);
        }

        private static void OnCurrentValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorGraphControl g) return;

            g.GraphCurrentValueText.Text = g.CurrentValueText ?? string.Empty;
            g.GraphCurrentValueText.Visibility = g.IsLabelVisible && g.IsCurrentValueVisible && !string.IsNullOrEmpty(g.CurrentValueText)
                ? Visibility.Visible
                : Visibility.Collapsed;

            g.FitGraphLabel();
        }

        private static void OnCurrentValueColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorGraphControl g) return;

            if (g.CurrentValueColor != null)
            {
                g.GraphCurrentValueText.Foreground = g.CurrentValueColor;
            }
        }


        // DependencyProperty: CardBackgroundOverride
        // null = the themed VisualState (CardBackgroundVisible, theme-reactive through ThemeResource brushes)
        // any color, transparent included, goes on as a plain brush past the VisualState; (the selected sidebar item,
        // or no card at all, see SensorPanelControl.ShowGraphCardBackground)
        public Windows.UI.Color? CardBackgroundOverride
        {
            get => (Windows.UI.Color?)GetValue(CardBackgroundOverrideProperty);
            set => SetValue(CardBackgroundOverrideProperty, value);
        }

        public static readonly DependencyProperty CardBackgroundOverrideProperty =
            DependencyProperty.Register(
                nameof(CardBackgroundOverride),
                typeof(Windows.UI.Color?),
                typeof(SensorGraphControl),
                new PropertyMetadata(null, OnCardBackgroundOverrideChanged));

        private static void OnCardBackgroundOverrideChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g) g.ApplyCardBackground();
        }

        // for the constructor and the property callback
        private void ApplyCardBackground()
        {
            if (CardBackgroundOverride is Windows.UI.Color color)
            {
                CardBorder.Background = new SolidColorBrush(color);
            }
            else
            {
                VisualStateManager.GoToState(this, "CardBackgroundVisible", false);
            }
        }


        // DependencyProperty: CardBorderOverride
        // null = the themed VisualState (ControlStrokeColorSecondaryBrush), a color goes on as a plain brush
        public Windows.UI.Color? CardBorderOverride
        {
            get => (Windows.UI.Color?)GetValue(CardBorderOverrideProperty);
            set => SetValue(CardBorderOverrideProperty, value);
        }

        public static readonly DependencyProperty CardBorderOverrideProperty =
            DependencyProperty.Register(
                nameof(CardBorderOverride),
                typeof(Windows.UI.Color?),
                typeof(SensorGraphControl),
                new PropertyMetadata(null, OnCardBorderOverrideChanged));

        private static void OnCardBorderOverrideChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorGraphControl g) g.ApplyCardBorder();
        }

        private void ApplyCardBorder()
        {
            if (CardBorderOverride is Windows.UI.Color color)
            {
                CardBorder.BorderBrush = new SolidColorBrush(color);
            }
            else
            {
                VisualStateManager.GoToState(this, "CardBackgroundVisible", false);
            }
        }


        // DependencyProperty: IsHoverEnabled
        // false unsubscribes the hover handlers (circle and value label) entirely
        public bool IsHoverEnabled
        {
            get => (bool)GetValue(IsHoverEnabledProperty);
            set => SetValue(IsHoverEnabledProperty, value);
        }

        public static readonly DependencyProperty IsHoverEnabledProperty =
            DependencyProperty.Register(
                nameof(IsHoverEnabled),
                typeof(bool),
                typeof(SensorGraphControl),
                new PropertyMetadata(true, OnIsHoverEnabledChanged));

        private static void OnIsHoverEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not SensorGraphControl g) return;

            bool enabled = (bool)e.NewValue;

            if (enabled)
            {
                g.Chart.PointerMoved += g.OnChartPointerMoved;
                g.Chart.PointerExited += g.OnChartPointerExited;
            }
            else
            {
                g.Chart.PointerMoved -= g.OnChartPointerMoved;
                g.Chart.PointerExited -= g.OnChartPointerExited;
                g.HideHoverElements(); // leftover hover state
            }

            // the LiveCharts crosshair stops tracking too
            g._xAxis.CrosshairPaint = enabled ? g._crosshairPaint : null;

            // without hover the chart takes no pointer input, clicks pass through
            g.Chart.IsHitTestVisible = enabled;
        }


        // === event handlers ===

        // idea: fired once LiveCharts has drawn its first real frame, so MainWindow could prewarm
        // SkiaSharp during the splash
        //public event EventHandler ChartReady;

        // a full repaint on every entry into the live tree, so the native surface stays in
        // sync with the ApplyStroke guard
        private void OnControlLoaded(object sender, RoutedEventArgs e)
        {
            _isInLiveTree = true;
            AttachBleedRoot(XamlRoot);
            ForceRepaint();
        }

        // a permanent removal (unpinning a widget sensor destroys its container) or a transient cycle (a
        // NavigationCacheMode page leaving and coming back);
        // deferred one tick, since a transient cycle has re-fired Loaded by then;
        // a removal has to leave the gate, or ActiveRenderingCount overcounts for good
        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            _isInLiveTree = false;
            AttachBleedRoot(null);

            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (_isInLiveTree) return; // transient
                SetRenderingActive(false);
            });
        }

        private void AttachBleedRoot(XamlRoot root)
        {
            if (_bleedRoot != null) _bleedRoot.Changed -= OnBleedRootChanged;
            _bleedRoot = root;
            if (_bleedRoot == null) return;
            _bleedRoot.Changed += OnBleedRootChanged;
            ApplyChartBleed();
        }

        private void OnBleedRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ApplyChartBleed();

        // --- workaround: skxamlcanvas pixel truncation ---
        // problem: SKXamlCanvas sizes its bitmap as (int)(ActualWidth * scale) and draws it unstretched from the top
        // left; at 175 percent the product of a pixel snapped width lands a hair under the whole number, so the last
        // pixel column of the graph stays empty:
        // https://github.com/mono/SkiaSharp/blob/v3.119.0/source/SkiaSharp.Views/SkiaSharp.Views.WinUI/SKXamlCanvas.cs
        // fix: the chart reaches one physical pixel past the card on both sides and the rounded card clips it, so the
        // lost column lies outside; the bottom bleed of 2 DIP covers the same row and hides the zero line
        private void ApplyChartBleed()
        {
            double pixelDip = 1.0 / (_bleedRoot?.RasterizationScale ?? 1.0);
            var bleed = new Thickness(-pixelDip, 0, -pixelDip, -2);
            Chart.Margin = bleed;
            HoverCanvas.Margin = bleed; // the hover maps chart pixels onto it, so both share one frame
        }

        // LiveCharts builds its draw context on the first real measure pass; UpdateStarted
        // marks that (Loaded is too early)
        private void Chart_UpdateStarted(LiveChartsCore.Kernel.Sketches.IChartView chart)
        {
            Chart.UpdateStarted -= Chart_UpdateStarted;
            _isLoaded = true;
            ShowThresholdLabelBriefly();
        }
    }
}

