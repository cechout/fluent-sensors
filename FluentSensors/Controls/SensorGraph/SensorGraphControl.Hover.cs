using LiveChartsCore.Drawing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using FluentSensors.Common.Sensors;


namespace FluentSensors.Controls.SensorGraph
{
    // === pointer hover interaction ===
    // a circle and value label at the pointer position
    public sealed partial class SensorGraphControl
    {
        private bool IsChartScaled() =>
            Chart.CoreChart is LiveChartsCore.CartesianChartEngine { XAxes.Length: > 0, YAxes.Length: > 0 };

        private void OnChartPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            _lastPointerPosition = e.GetCurrentPoint(Chart).Position;
            UpdateHoverAtPointer();
        }

        // the hover readout at the pointer: the marked point and its value label, hidden outside the data;
        // runs on pointer move and on every new point under a resting pointer, so the value keeps tracking
        private void UpdateHoverAtPointer()
        {
            // before its first measure the chart has no axes to scale with and throws; a flyout can open under the pointer
            if (Values is null || Values.Count == 0 || !IsChartScaled())
            {
                HideHoverElements();
                return;
            }

            var position = _lastPointerPosition;
            var dataPoint = Chart.ScalePixelsToData(new LvcPointD(position.X, position.Y));

            int index = (int)System.Math.Floor(dataPoint.X);
            if (index < 0 || index >= Values.Count)
            {
                HideHoverElements();
                return;
            }

            var value = Values[index];
            if (value is null)
            {
                HideHoverElements();
                return;
            }

            if (!_isPointerOverChart)
            {
                _isPointerOverChart = true;
                ShowHoverElements();
            }

            bool isAlarm = ThresholdValue is not null && (ThresholdDirection == ThresholdDirection.Above
                ? value.Value > ThresholdValue.Value
                : value.Value < ThresholdValue.Value);
            ApplyHoverColor(isAlarm);

            var valuePixels = Chart.ScaleDataToPixels(new LvcPointD(dataPoint.X, value.Value));

            // on the step at the cursor x
            Canvas.SetLeft(HoverCircle, position.X - HoverCircle.Width / 2);
            Canvas.SetTop(HoverCircle, valuePixels.Y - HoverCircle.Height / 2);

            double labelY = LabelFollowsPointer ? position.Y : valuePixels.Y;
            CurrentValueLabelText.Text = SensorUnitFormatter.ScaleToUnit(value.Value, SensorType, ValueUnit).ToString(LabelNumberFormat);

            // a synchronous measure, so the flip below sees the new text width and not the last frame
            CurrentValueLabelBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double labelWidth = CurrentValueLabelBorder.DesiredSize.Width;

            const double hoverLabelGap = 6; // pointer to label

            bool flipLeft = position.X + hoverLabelGap + labelWidth > Chart.ActualWidth;
            double labelX = flipLeft
                ? position.X - hoverLabelGap - labelWidth
                : position.X + hoverLabelGap;

            // the label lies on a canvas outside the card, so it may stand above the top edge; chart pixels map onto it
            // through the offset of the hover canvas
            var offset = HoverCanvas.TransformToVisual(HoverLabelCanvas).TransformPoint(new Point(0, 0));
            Canvas.SetLeft(CurrentValueLabelBorder, offset.X + labelX);
            Canvas.SetTop(CurrentValueLabelBorder, offset.Y + labelY - 14);
        }

        private void OnChartPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            HideHoverElements();
        }

        // on pointer exit, and wherever there is no valid point under the pointer
        private void HideHoverElements()
        {
            _isPointerOverChart = false;
            HoverCircle.Visibility = Visibility.Collapsed;
            CurrentValueLabelBorder.Visibility = Visibility.Collapsed;
        }

        private void ShowHoverElements()
        {
            HoverCircle.Visibility = Visibility.Visible;
            CurrentValueLabelBorder.Visibility = Visibility.Visible;
        }

        // the threshold color inside an alarm zone, the accent otherwise
        private void ApplyHoverColor(bool isAlarm)
        {
            var color = isAlarm ? ThresholdColor : AccentColor;

            HoverCircle.Fill = new SolidColorBrush(color);
            HoverCircle.Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(220, 255, 255, 255));

            CurrentValueLabelBorder.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(220, color.R, color.G, color.B));
            CurrentValueLabelText.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255));
        }
    }
}
