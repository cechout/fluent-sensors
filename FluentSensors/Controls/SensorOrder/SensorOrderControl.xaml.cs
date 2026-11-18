using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Windows.System;
using Windows.UI.Core;

using FluentSensors.Controls.SensorGraph;
using FluentSensors.Features.Sensors;


namespace FluentSensors.Controls.SensorOrder
{
    // the sensor order list:
    // the sensors of one widget or of the taskbar widget, sorted by dragging a row, by its arrows, or with Alt plus the
    // arrow keys; every move raises OrderChanged at once, the host saves it and shows it
    // shown in a Flyout by its host, filled with Load when that opens
    public sealed partial class SensorOrderControl : UserControl
    {
        // === constructor ===

        public SensorOrderControl()
        {
            InitializeComponent();
        }


        // === public api ===

        public ObservableCollection<SensorOrderItem> Items { get; } = new();

        // the sensor ids in their new order, after every move
        public event Action<IReadOnlyList<string>>? OrderChanged;

        // the graphs of the host in the order it shows them
        public void Load(IEnumerable<SensorGraphViewModel> graphs)
        {
            Items.Clear();
            foreach (var graph in graphs)
            {
                Items.Add(new SensorOrderItem(graph.SensorId, graph.SensorName, SensorsViewModel.Instance.HardwareNameOf(graph.SensorId)));
            }
            RefreshMoveStates();
        }


        // === user interaction ===

        private void MoveUpButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: SensorOrderItem item }) Move(item, -1, focusMoved: false);
        }

        private void MoveDownButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: SensorOrderItem item }) Move(item, +1, focusMoved: false);
        }

        // Alt plus up or down moves the selected row; before the list takes the arrow keys for its selection
        private void OrderListView_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Up && e.Key != VirtualKey.Down) return;
            if (!InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down)) return;
            if (OrderListView.SelectedItem is not SensorOrderItem item) return;

            Move(item, e.Key == VirtualKey.Up ? -1 : +1, focusMoved: true);
            e.Handled = true;
        }

        // the list already moved the item itself
        private void OrderListView_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
        {
            RefreshMoveStates();
            RaiseOrderChanged();
        }


        // === private helpers ===

        private void Move(SensorOrderItem item, int step, bool focusMoved)
        {
            int from = Items.IndexOf(item);
            int to = from + step;
            if (from < 0 || to < 0 || to >= Items.Count) return;

            Items.Move(from, to);
            OrderListView.SelectedIndex = to;
            RefreshMoveStates();
            RaiseOrderChanged();

            // the moved row gets a new container; the keyboard focus follows it once it is laid out
            if (focusMoved)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (OrderListView.ContainerFromIndex(to) is ListViewItem container) container.Focus(FocusState.Keyboard);
                });
            }
        }

        private void RefreshMoveStates()
        {
            for (int i = 0; i < Items.Count; i++)
            {
                Items[i].CanMoveUp = i > 0;
                Items[i].CanMoveDown = i < Items.Count - 1;
            }
        }

        private void RaiseOrderChanged() => OrderChanged?.Invoke(Items.Select(item => item.SensorId).ToList());
    }
}
