using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;


namespace FluentSensors.Controls.LevelBar
{
    // the level bar:
    // a value as a share of its range, a thin bar of a track and a fill in one color, with the threshold cut into it as
    // a square in the threshold color; the compact taskbar cards and the sensors page show the same bar
    // (the owner sizes and places it; across fills from the left, upright from the bottom)
    public sealed partial class LevelBarControl : UserControl
    {
        // === constants ===

        internal const double BarThickness = 3;
        private const byte TrackAlpha = 70;
        private const double ThresholdMarkLength = BarThickness; // along the bar, a square of the bar
        private const double ThresholdGap = 1; // cut out of the bar on each side of the mark, a native divider


        // === fields ===

        private readonly SolidColorBrush _fillBrush = new();
        private readonly SolidColorBrush _trackBrush = new();
        private readonly SolidColorBrush _thresholdMarkBrush = new();

        private bool _isVertical;
        private double _share;
        private double _thresholdShare = double.NaN;


        // === constructor ===

        public LevelBarControl()
        {
            this.InitializeComponent();

            NearFill.Background = _fillBrush;
            NearTrack.Background = _trackBrush;
            FarFill.Background = _fillBrush;
            FarTrack.Background = _trackBrush;
            ThresholdMark.Background = _thresholdMarkBrush;
        }


        // === public api ===

        // upright, filling from the bottom; across otherwise
        public bool IsVertical
        {
            get => _isVertical;
            set
            {
                if (_isVertical == value) return;
                _isVertical = value;
                Apply();
            }
        }

        // the fill as a share of the bar (clamped to 0 to 1), the threshold as one (NaN for none, hidden outside 0 to
        // 1), the color of track and fill (the alarm color while it breaches) and the color of the mark
        public void SetLevel(double share, double thresholdShare, Color color, Color thresholdColor)
        {
            _share = double.IsFinite(share) ? Math.Clamp(share, 0, 1) : 0;
            _thresholdShare = thresholdShare;
            _fillBrush.Color = color;
            _trackBrush.Color = Color.FromArgb(TrackAlpha, color.R, color.G, color.B);
            _thresholdMarkBrush.Color = thresholdColor;
            Apply();
        }


        // === private helpers ===

        private void Apply()
        {
            // the fill in whole device pixels, none below one: a scale of a few thousandths inside the rounded clip of
            // the bar is drawn as a hairline across the whole row (seen with a utilization of 0.003 %)
            double length = _isVertical ? Bar.ActualHeight : Bar.ActualWidth;
            double scale = XamlRoot?.RasterizationScale ?? 1;
            double pixels = Math.Round(_share * length * scale);
            double share = pixels > 0 ? pixels / (length * scale) : 0;
            var fillVisibility = share > 0 ? Visibility.Visible : Visibility.Collapsed;
            NearFill.Visibility = fillVisibility;
            FarFill.Visibility = fillVisibility;

            foreach (var transform in new[] { NearScale, FarScale })
            {
                transform.ScaleX = _isVertical || share == 0 ? 1 : share;
                transform.ScaleY = !_isVertical || share == 0 ? 1 : share;
            }

            ApplyThresholdMark();
        }

        // the threshold as a square of the bar at its share, like the fill, with a gap cut out of the bar on each side;
        // hidden while the threshold lies outside the range, as the threshold line of a chart is then outside the chart
        private void ApplyThresholdMark()
        {
            double length = _isVertical ? Bar.ActualHeight : Bar.ActualWidth;
            double across = _isVertical ? Bar.ActualWidth : Bar.ActualHeight;
            double share = _thresholdShare;
            // too short for the mark and its gaps: also for one pass after a switch between across and upright, while
            // the bar still has the size of the other orientation
            bool fits = length >= ThresholdMarkLength + (2 * ThresholdGap) && across > 0;
            if (!fits || !(share >= 0 && share <= 1))
            {
                ThresholdMark.Visibility = Visibility.Collapsed;
                FarPart.Visibility = Visibility.Collapsed;
                NearPart.Clip = null;
                return;
            }

            // along the bar from its near end (the left, or the top of a vertical bar, where the fill ends), snapped
            // to device pixels so the gaps stay sharp
            double scale = XamlRoot?.RasterizationScale ?? 1;
            double Snap(double v) => Math.Round(v * scale) / scale;
            double position = _isVertical ? (1 - share) * length : share * length;
            double markStart = Snap(Math.Clamp(position - (ThresholdMarkLength / 2), 0, length - ThresholdMarkLength));
            double markEnd = markStart + Snap(ThresholdMarkLength);
            double nearEnd = Math.Max(0, markStart - Snap(ThresholdGap));
            double farStart = Math.Min(length, markEnd + Snap(ThresholdGap));

            NearPart.Clip = new RectangleGeometry { Rect = BarRect(0, nearEnd) };
            FarPart.Clip = new RectangleGeometry { Rect = BarRect(farStart, length) };
            FarPart.Visibility = Visibility.Visible;

            ThresholdMark.HorizontalAlignment = _isVertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            ThresholdMark.VerticalAlignment = _isVertical ? VerticalAlignment.Top : VerticalAlignment.Stretch;
            ThresholdMark.Width = _isVertical ? double.NaN : markEnd - markStart;
            ThresholdMark.Height = _isVertical ? markEnd - markStart : double.NaN;
            ThresholdMark.Margin = _isVertical ? new Thickness(0, markStart, 0, 0) : new Thickness(markStart, 0, 0, 0);
            ThresholdMark.Visibility = Visibility.Visible;

            // a stretch along the bar, in the coordinates of the bar
            Windows.Foundation.Rect BarRect(double from, double to) => _isVertical
                ? new Windows.Foundation.Rect(0, from, across, Math.Max(0, to - from))
                : new Windows.Foundation.Rect(from, 0, Math.Max(0, to - from), across);
        }

        // the fill and the mark are placed by the length of the bar, known after layout
        private void Bar_SizeChanged(object sender, SizeChangedEventArgs e) => Apply();
    }
}
