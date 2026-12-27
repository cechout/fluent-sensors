using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using FluentSensors.Common.Sensors;
using FluentSensors.Features.Performance;
using FluentSensors.Features.Performance.Win;


namespace FluentSensors.Features.Performance.HardwareViews
{
    public sealed partial class DisplayDetailView : UserControl
    {
        // === fields ===

        // below it the two bars stack
        private const double NarrowBarsLayoutThreshold = 560;


        // === constructor ===

        public DisplayDetailView()
        {
            InitializeComponent();

            HardwareIconColorBinding.Bind(this, () => Bindings.Update());
        }


        // === bindable properties ===

        // header
        public string GroupLabel => HardwareGroupInfo.GetProfile(HardwareGroupKind.Display).Label;
        public string GroupIconGlyph => HardwareGroupInfo.GetProfile(HardwareGroupKind.Display).IconGlyph;

        // header icon colour, re-read by HardwareIconColorBinding (the graph colour stays)
        public SolidColorBrush GroupIconBrush => HardwareGroupInfo.GetIconBrush(HardwareGroupKind.Display);


        // === dependency properties ===

        public WinDisplayInstanceViewModel Display
        {
            get => (WinDisplayInstanceViewModel)GetValue(DisplayProperty);
            set => SetValue(DisplayProperty, value);
        }

        public static readonly DependencyProperty DisplayProperty =
            DependencyProperty.Register(
                nameof(Display),
                typeof(WinDisplayInstanceViewModel),
                typeof(DisplayDetailView),
                new PropertyMetadata(null, OnDisplayChanged));

        private static void OnDisplayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is DisplayDetailView view) view.Bindings.Update();
        }


        // === event handlers ===

        // after a drag the content column fills the rest again, and the width goes to the view model, which every
        // hardware view sizes its info panel from
        private void InfoPanelSplitter_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            double width = InfoPanelColumn.ActualWidth;
            InfoPanelColumn.Width = new GridLength(width);
            ContentColumn.Width = new GridLength(1, GridUnitType.Star);
            PerformanceViewModel.Instance.InfoPanelWidth = width;
        }

        // the refresh rate bar moves under the brightness bar when both no longer fit beside each other
        private void BarsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool isNarrow = e.NewSize.Width < NarrowBarsLayoutThreshold;
            SecondBarColumn.Width = isNarrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetRow(RefreshRateBar, isNarrow ? 1 : 0);
            Grid.SetColumn(RefreshRateBar, isNarrow ? 0 : 1);
        }
    }
}
