using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using Windows.Foundation;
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
        // === fields ===

        // --- the drag ---
        // our own on pointer events: the system drag and drop (CanReorderItems) does nothing in an elevated process
        // the rows move by their composition Translation only, so the layout stays as it is until the drop
        private const double DragThresholdDip = 4; // pointer travel before a press becomes a drag
        private const float LiftScale = 1.02f; // the dragged row while it is held
        private const int ShiftDurationMs = 150; // a row making room
        private const int DropDurationMs = 200; // the dragged row gliding into its slot, or all rows back on a cancel
        private const double AutoScrollBandDip = 24; // the edge of the list that scrolls it while dragging
        private const double AutoScrollStepDip = 8; // per pointer move inside that band

        private SensorOrderItem? _pressedItem; // pressed, not dragged yet
        private uint _pressedPointerId;
        private Point _pressPoint; // in the items panel, so a scroll does not move it
        private bool _isDragging;
        private bool _isDropping; // the glide into the slot runs; no new drag until it lands
        private int _dropId; // a reload makes the landing of an older glide a no-op
        private int _dragFrom;
        private int _dragTo;
        private readonly List<double> _slotTops = new(); // per index at the drag start, in the items panel
        private readonly List<double> _slotHeights = new();


        // === constructor ===

        public SensorOrderControl()
        {
            InitializeComponent();

            // handled ones too: the list item takes the press for its own pressed state
            OrderListView.AddHandler(PointerPressedEvent, new PointerEventHandler(OrderListView_PointerPressed), true);
            OrderListView.AddHandler(PointerMovedEvent, new PointerEventHandler(OrderListView_PointerMoved), true);
            OrderListView.AddHandler(PointerReleasedEvent, new PointerEventHandler(OrderListView_PointerReleased), true);
            OrderListView.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OrderListView_PointerCaptureLost), true);
        }


        // === public api ===

        public ObservableCollection<SensorOrderItem> Items { get; } = new();

        // the sensor ids in their new order, after every move
        public event Action<IReadOnlyList<string>>? OrderChanged;

        // the graphs of the host in the order it shows them
        public void Load(IEnumerable<SensorGraphViewModel> graphs)
        {
            CancelDrag();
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

        // Alt plus up or down moves the selected row, before the list takes the arrow keys for its selection; Escape
        // drops a running drag where it started
        private void OrderListView_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Escape && _isDragging)
            {
                EndDrag(commit: false);
                e.Handled = true;
                return;
            }

            if (e.Key != VirtualKey.Up && e.Key != VirtualKey.Down) return;
            if (_isDragging || _isDropping) return;
            if (!InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down)) return;
            if (OrderListView.SelectedItem is not SensorOrderItem item) return;

            Move(item, e.Key == VirtualKey.Up ? -1 : +1, focusMoved: true);
            e.Handled = true;
        }

        // a press on a row, not on its arrows; it becomes a drag once the pointer travels
        private void OrderListView_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (_isDragging || _isDropping || ItemsPanel == null) return;

            var point = e.GetCurrentPoint(ItemsPanel);
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;

            var container = FindRowContainer(e.OriginalSource as DependencyObject);
            if (container == null || OrderListView.ItemFromContainer(container) is not SensorOrderItem item) return;

            _pressedItem = item;
            _pressedPointerId = e.Pointer.PointerId;
            _pressPoint = point.Position;
        }

        private void OrderListView_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_pressedItem == null || e.Pointer.PointerId != _pressedPointerId || ItemsPanel == null) return;

            var point = e.GetCurrentPoint(ItemsPanel);
            if (!_isDragging)
            {
                if (!point.IsInContact)
                {
                    _pressedItem = null;
                    return;
                }
                if (Math.Abs(point.Position.Y - _pressPoint.Y) < DragThresholdDip) return;
                if (!BeginDrag(e.Pointer)) return;
            }

            UpdateDrag(point.Position.Y - _pressPoint.Y);
            AutoScroll(e);
            e.Handled = true;
        }

        private void OrderListView_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId != _pressedPointerId) return;

            if (_isDragging)
            {
                EndDrag(commit: true);
                e.Handled = true;
            }
            _pressedItem = null;
        }

        // the list lost its own capture (another window, a dismiss); the capture the row gives up when the list takes
        // it over also bubbles here and is left alone
        private void OrderListView_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (_isDragging && ReferenceEquals(e.OriginalSource, OrderListView)) EndDrag(commit: false);
        }


        // === drag ===

        private Panel? ItemsPanel => OrderListView.ItemsPanelRoot;

        // the slots as laid out now; a row the list did not realize counts as tall as the dragged one
        private bool BeginDrag(Pointer pointer)
        {
            _dragFrom = Items.IndexOf(_pressedItem!);
            if (_dragFrom < 0 || ContainerAt(_dragFrom) is not ListViewItem dragged) return false;

            _slotTops.Clear();
            _slotHeights.Clear();
            double top = 0;
            for (int i = 0; i < Items.Count; i++)
            {
                double height = ContainerAt(i)?.ActualHeight ?? dragged.ActualHeight;
                _slotTops.Add(top);
                _slotHeights.Add(height);
                top += height;
            }

            _dragTo = _dragFrom;
            _isDragging = true;
            OrderListView.CapturePointer(pointer);

            // lifted above the others
            Canvas.SetZIndex(dragged, 1);
            var visual = RowVisual(dragged);
            visual.CenterPoint = new Vector3((float)(dragged.ActualWidth / 2), (float)(dragged.ActualHeight / 2), 0);
            AnimateVector(visual, "Scale", new Vector3(LiftScale, LiftScale, 1), ShiftDurationMs);
            return true;
        }

        // the dragged row follows the pointer; the rows between its slot and the target slot make room
        private void UpdateDrag(double offset)
        {
            if (ContainerAt(_dragFrom) is not ListViewItem dragged) return;

            var visual = RowVisual(dragged);
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", new Vector3(0, (float)offset, 0));

            double center = _slotTops[_dragFrom] + (_slotHeights[_dragFrom] / 2) + offset;
            int to = _dragFrom;
            for (int i = _dragFrom + 1; i < Items.Count; i++)
            {
                if (center > _slotTops[i] + (_slotHeights[i] / 2)) to = i;
            }
            for (int i = _dragFrom - 1; i >= 0; i--)
            {
                if (center < _slotTops[i] + (_slotHeights[i] / 2)) to = i;
            }

            if (to == _dragTo) return;
            _dragTo = to;
            ShiftRows();
        }

        private void ShiftRows()
        {
            double room = _slotHeights[_dragFrom];
            for (int i = 0; i < Items.Count; i++)
            {
                if (i == _dragFrom || ContainerAt(i) is not ListViewItem container) continue;

                double shift = 0;
                if (_dragFrom < i && i <= _dragTo) shift = -room;
                else if (_dragTo <= i && i < _dragFrom) shift = room;

                AnimateVector(RowVisual(container), "Translation", new Vector3(0, (float)shift, 0), ShiftDurationMs);
            }
        }

        // glides into the target slot (or back on a cancel), then the list really moves and every row drops its offset
        private void EndDrag(bool commit)
        {
            _isDragging = false;
            _pressedItem = null;
            OrderListView.ReleasePointerCaptures();

            if (!commit)
            {
                _dragTo = _dragFrom;
                ShiftRows();
            }

            if (ContainerAt(_dragFrom) is not ListViewItem dragged)
            {
                FinishDrop();
                return;
            }

            double target = _dragTo > _dragFrom
                ? _slotTops[_dragTo] + _slotHeights[_dragTo] - (_slotTops[_dragFrom] + _slotHeights[_dragFrom])
                : _slotTops[_dragTo] - _slotTops[_dragFrom];

            _isDropping = true;
            var visual = RowVisual(dragged);
            var batch = visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            AnimateVector(visual, "Translation", new Vector3(0, (float)target, 0), DropDurationMs);
            AnimateVector(visual, "Scale", Vector3.One, DropDurationMs);
            batch.End();
            int dropId = ++_dropId;
            batch.Completed += (s, e) =>
            {
                if (dropId == _dropId && _isDropping) FinishDrop();
            };
        }

        // the drag stopped without a drop, for a reload
        private void CancelDrag()
        {
            _isDragging = false;
            _isDropping = false;
            _dropId++;
            _pressedItem = null;
            ResetRows();
        }

        private void FinishDrop()
        {
            _isDropping = false;

            int from = _dragFrom;
            int to = _dragTo;
            if (from != to && from < Items.Count && to < Items.Count)
            {
                Items.Move(from, to);
                OrderListView.SelectedIndex = to;
                OrderListView.UpdateLayout();
            }

            // in the same frame as the new layout, so no row jumps
            ResetRows();

            if (from != to)
            {
                RefreshMoveStates();
                RaiseOrderChanged();
            }
        }

        private void ResetRows()
        {
            foreach (var container in RealizedContainers())
            {
                var visual = RowVisual(container);
                visual.StopAnimation("Translation");
                visual.StopAnimation("Scale");
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                visual.Scale = Vector3.One;
                Canvas.SetZIndex(container, 0);
            }
        }

        // a few pixels per move while the pointer is in the top or bottom band of the list
        private void AutoScroll(PointerRoutedEventArgs e)
        {
            var scrollViewer = FindScrollViewer(OrderListView);
            if (scrollViewer == null || scrollViewer.ScrollableHeight <= 0) return;

            double y = e.GetCurrentPoint(OrderListView).Position.Y;
            double step = y < AutoScrollBandDip ? -AutoScrollStepDip
                : y > OrderListView.ActualHeight - AutoScrollBandDip ? AutoScrollStepDip
                : 0;
            if (step != 0) scrollViewer.ChangeView(null, scrollViewer.VerticalOffset + step, null, disableAnimation: true);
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

        private ListViewItem? ContainerAt(int index) => OrderListView.ContainerFromIndex(index) as ListViewItem;

        private IEnumerable<ListViewItem> RealizedContainers()
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (ContainerAt(i) is ListViewItem container) yield return container;
            }
        }

        // the row under a press; null on one of its buttons, which keep their click
        private ListViewItem? FindRowContainer(DependencyObject? element)
        {
            while (element != null && element != OrderListView)
            {
                if (element is ButtonBase) return null;
                if (element is ListViewItem container) return container;
                element = VisualTreeHelper.GetParent(element);
            }
            return null;
        }

        private static ScrollViewer? FindScrollViewer(DependencyObject element)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var child = VisualTreeHelper.GetChild(element, i);
                if (child is ScrollViewer scrollViewer) return scrollViewer;
                if (FindScrollViewer(child) is ScrollViewer found) return found;
            }
            return null;
        }

        // the row visual with Translation switched on; every time, since the list hands out new containers after a move
        // or while scrolling, and a visual without it has no Translation to set or stop
        private static Visual RowVisual(UIElement container)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(container, true);
            return ElementCompositionPreview.GetElementVisual(container);
        }

        // Fluent 2 decelerate, from wherever the property stands now
        private static void AnimateVector(Visual visual, string property, Vector3 target, int durationMs)
        {
            var compositor = visual.Compositor;
            var animation = compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(1.0f, target, compositor.CreateCubicBezierEasingFunction(new Vector2(0.0f, 0.0f), new Vector2(0.0f, 1.0f)));
            animation.Duration = TimeSpan.FromMilliseconds(durationMs);
            visual.StartAnimation(property, animation);
        }
    }
}
