using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.ComponentModel;
using Windows.Foundation;

using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Features.Performance;
using FluentSensors.Features.Performance.Lhm;


namespace FluentSensors.Features.Performance.HardwareViews
{
    // the RAM detail view:
    // - overview: the composition of the physical memory and the virtual memory as bars, the physical memory in use as
    //   a graph against the rounded memory total (SensorScales)
    // - extended: the four parts of the composition as graphs, then one temperature graph per module
    public sealed partial class MemoryDetailView : UserControl
    {
        // === fields ===

        private bool _extendedTimeSpanHookAttached;


        // === constructor ===

        public MemoryDetailView()
        {
            InitializeComponent();

            PerformanceGraphDefaults.BindTimeSpan(OverviewBlockGrid, PerformanceGraphKind.Standard);
            HardwareIconColorBinding.Bind(this, () => Bindings.Update());
        }


        // === bindable properties ===

        // header
        public string GroupLabel => HardwareGroupInfo.GetProfile(HardwareGroupKind.Ram).Label;
        public string GroupIconGlyph => HardwareGroupInfo.GetProfile(HardwareGroupKind.Ram).IconGlyph;

        // header icon colour, re-read by HardwareIconColorBinding (the graph colour stays)
        public SolidColorBrush GroupIconBrush => HardwareGroupInfo.GetIconBrush(HardwareGroupKind.Ram);


        // === dependency properties ===

        public LhmMemoryInstanceViewModel Memory
        {
            get => (LhmMemoryInstanceViewModel)GetValue(MemoryProperty);
            set => SetValue(MemoryProperty, value);
        }

        public static readonly DependencyProperty MemoryProperty =
            DependencyProperty.Register(
                nameof(Memory),
                typeof(LhmMemoryInstanceViewModel),
                typeof(MemoryDetailView),
                new PropertyMetadata(null, OnMemoryChanged));

        private static void OnMemoryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not MemoryDetailView view) return;

            if (e.OldValue is LhmMemoryInstanceViewModel oldMemory) oldMemory.PropertyChanged -= view.OnMemoryPropertyChanged;
            if (e.NewValue is LhmMemoryInstanceViewModel newMemory) newMemory.PropertyChanged += view.OnMemoryPropertyChanged;

            view.Bindings.Update();
            view.RecalculateOverviewHeight();
        }


        // === binding helpers ===

        private Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;


        // === event handlers ===

        private void ShowOverall_Click(object sender, RoutedEventArgs e)
        {
            if (Memory != null) Memory.IsShowingExtended = false;
            RecalculateOverviewHeight();
            SyncLayoutRenderingGate();
        }

        private void ShowExtended_Click(object sender, RoutedEventArgs e)
        {
            if (Memory != null) Memory.IsShowingExtended = true;
            RecalculateOverviewHeight();
            SyncLayoutRenderingGate();
        }

        // after a drag the content column fills the rest again, and the width goes to the view model, which every
        // hardware view sizes its info panel from
        private void InfoPanelSplitter_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            double width = InfoPanelColumn.ActualWidth;
            InfoPanelColumn.Width = new GridLength(width);
            ContentColumn.Width = new GridLength(1, GridUnitType.Star);
            PerformanceViewModel.Instance.InfoPanelWidth = width;
        }

        private void ContentScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RecalculateOverviewHeight();
        }

        private void OnMemoryPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LhmMemoryInstanceViewModel.HasComposition)) RecalculateOverviewHeight();
        }


        // === public methods ===

        // sizes the shown section, Overview or Extended (like NetworkDetailView); also from PerformancePage after a
        // panel toggle, whose size change can reach this control late
        public void RecalculateOverviewHeight()
        {
            if (Memory != null && Memory.IsShowingExtended)
            {
                OverviewBlockGrid.Height = 0;

                // x:Load="False", FindName builds it on the first visit
                FindName(nameof(ExtendedGrid));
                ExtendedGrid.Height = double.NaN;

                if (!_extendedTimeSpanHookAttached)
                {
                    _extendedTimeSpanHookAttached = true;
                    PerformanceGraphDefaults.BindTimeSpan(ExtendedGrid, PerformanceGraphKind.Standard);
                }
                return;
            }

            // null until Extended was shown once
            if (ExtendedGrid != null) ExtendedGrid.Height = 0;

            // read off the live tree, see OverviewBlockSizing
            double contentWidth = OverviewBlockSizing.ContentWidth(ContentScrollViewer, ContentStackPanel, OverviewBlockGrid);
            TilesGrid.Measure(new Size(contentWidth, double.PositiveInfinity));
            double tilesHeight = TilesGrid.DesiredSize.Height;
            BarsPanel.Measure(new Size(contentWidth, double.PositiveInfinity));
            double barsHeight = BarsPanel.DesiredSize.Height;

            double naturalMinHeight = barsHeight + UsedGraph.MinHeight + 2 * OverviewBlockGrid.RowSpacing + tilesHeight;
            OverviewBlockGrid.Height = OverviewBlockSizing.Height(
                ContentScrollViewer, ContentStackPanel, OverviewBlockGrid, naturalMinHeight);
        }

        // back down to the shown section after PerformancePage.ActivateCurrentDetailViewRendering woke the whole view,
        // like NetworkDetailView.SyncLayoutRenderingGate
        public void SyncLayoutRenderingGate()
        {
            bool isShowingExtended = Memory != null && Memory.IsShowingExtended;

            SensorGraphRenderingGate.SetActive(OverviewBlockGrid, !isShowingExtended);

            // null until Extended was shown once
            if (ExtendedGrid != null) SensorGraphRenderingGate.SetActive(ExtendedGrid, isShowingExtended);
        }
    }
}
