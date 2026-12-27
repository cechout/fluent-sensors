using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;


namespace FluentSensors.Controls.SensorBar
{
    // the label that follows the pointer over a bar, drawn like the hover label of a graph (the line color, white text)
    // but without a circle or a line; the bars place it on a canvas over their track
    internal sealed class BarHoverLabel
    {
        private const double PointerGap = 6; // pointer to label, as on a graph
        private const double AbovePointer = 14; // label top above the pointer, as on a graph

        private readonly Canvas _canvas;
        private readonly Border _border;
        private readonly TextBlock _text;

        public BarHoverLabel(Canvas canvas)
        {
            _canvas = canvas;
            _text = new TextBlock { FontSize = 10, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
            _border = new Border { Padding = new Thickness(4, 2, 4, 2), CornerRadius = new CornerRadius(3), Child = _text, Visibility = Visibility.Collapsed };
            canvas.Children.Add(_border);
        }

        public void Show(Point position, string text, Windows.UI.Color color)
        {
            _text.Text = text;
            _border.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(220, color.R, color.G, color.B));
            _border.Visibility = Visibility.Visible;

            // a synchronous measure, so the flip sees the new text width
            _border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = _border.DesiredSize.Width;

            bool flipLeft = position.X + PointerGap + width > _canvas.ActualWidth;
            Canvas.SetLeft(_border, flipLeft ? position.X - PointerGap - width : position.X + PointerGap);
            Canvas.SetTop(_border, position.Y - AbovePointer);
        }

        public void Hide() => _border.Visibility = Visibility.Collapsed;
    }
}
