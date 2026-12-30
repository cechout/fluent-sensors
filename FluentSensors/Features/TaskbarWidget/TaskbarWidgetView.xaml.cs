using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using FluentTaskbarKit;
using FluentTaskbarKit.Taskbar;
using FluentSensors.Controls;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.TaskbarWidget
{
    // the taskbar widget content:
    // the graphs of the pinned sensors in one widget window; every window (the lead and each follower) has its own view
    // over the one shared TaskbarWidgetViewModel (TaskbarWidgetContent)
    public sealed partial class TaskbarWidgetView : UserControl
    {
        // === fields ===

        private readonly TaskbarWidgetWindow _window;

        public TaskbarWidgetViewModel ViewModel { get; }

        public DisplayOrderedItemsControl Slots => SlotsItemsControl;


        // === constructor ===

        public TaskbarWidgetView(TaskbarWidgetWindow window, TaskbarWidgetViewModel viewModel)
        {
            _window = window;
            ViewModel = viewModel;
            this.InitializeComponent();
        }


        // === public methods ===

        // turns the slot row to the taskbar edge; panel and template only swap on an orientation change (a swap rebuilds
        // every graph), existing side slots just get the new edge
        public void ApplyEdgeLayout(WinTaskbarInfo taskbar)
        {
            var slotsPanel = (ItemsPanelTemplate)Resources[taskbar.IsVertical ? "VerticalSlotsPanel" : "HorizontalSlotsPanel"];
            if (SlotsItemsControl.ItemsPanel != slotsPanel)
            {
                SlotsItemsControl.ItemsPanel = slotsPanel;
            }

            var slotTemplate = (DataTemplate)Resources[taskbar.IsVertical ? "SideSlotTemplate" : "HorizontalSlotTemplate"];
            if (SlotsItemsControl.ItemTemplate != slotTemplate)
            {
                SlotsItemsControl.ItemTemplate = slotTemplate;
            }

            RefreshSideSlots();
        }

        public void SetGraphsRenderingActive(bool active)
        {
            SensorGraphRenderingGate.SetActive(this, active);
        }


        // === side taskbar slots ===

        // a side slot gets its layout as soon as it exists; later changes reach it through RefreshSideSlots
        private void SideSlot_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is TaskbarSideSlot slot)
            {
                ApplySideSlotLayout(slot);
            }
        }

        private void ApplySideSlotLayout(TaskbarSideSlot slot)
        {
            slot.ApplyLayout(
                _window.PlacedTaskbar?.Edge ?? ScreenEdge.Left,
                SettingsService.Instance.TaskbarSideGraphDirection,
                SettingsService.Instance.TaskbarSideTitleLines);
        }

        // walks the slot row like SensorGraphRenderingGate does; (finds nothing on a horizontal taskbar)
        public void RefreshSideSlots()
        {
            VisitSideSlots(SlotsItemsControl);
        }

        private void VisitSideSlots(DependencyObject parent)
        {
            int childCount = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childCount; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);

                if (child is TaskbarSideSlot slot)
                {
                    ApplySideSlotLayout(slot);
                    continue;
                }

                VisitSideSlots(child);
            }
        }
    }
}
