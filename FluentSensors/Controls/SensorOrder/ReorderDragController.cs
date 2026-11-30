using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Numerics;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;


namespace FluentSensors.Controls.SensorOrder
{
    // the drag sort of an ItemsControl:
    // while IsEnabled, the ReorderHandle in each item template shows, and an item is sorted by
    // - dragging it
    // - or with Alt plus up or down on its handle
    // Reordered tells the host to move its source, which it does at once
    //
    // an index is a place as shown:
    // the items of an IDisplayOrdered source keep their order in the list and are shown by their DisplayIndex, so the host
    // only changes the places and no item is rebuilt
    //
    // the drag, our own on pointer events (the system drag and drop does nothing in an elevated process):
    // - the items move by their composition Translation only, so the layout stays as it is until the drop
    // - press: the item lifts
    // - drag: the others make room
    // - drop: the held item glides into its slot, then the source moves and every item drops its offset in the same frame
    // - Escape or a lost capture: everything glides back
    public sealed class ReorderDragController
    {
        // === fields ===

        private const double DragThresholdDip = 4; // pointer travel before a press becomes a drag
        private const float LiftScale = 1.02f; // scale of the held item
        private const int ShiftDurationMs = 150; // an item making room
        private const int DropDurationMs = 200; // the held item gliding into its slot, or all back on a cancel
        private const double AutoScrollBandDip = 24; // the edge of the scroll viewer that scrolls it while dragging
        private const double AutoScrollStepDip = 8;

        private readonly ItemsControl _items;
        private bool _isEnabled;

        // --- the press and the drag ---
        private int _pressedIndex = -1; // pressed, not dragged yet
        private uint _pressedPointerId;
        private Point _pressPoint; // in the items panel, so a scroll does not move it
        private bool _isDragging;
        private bool _isDropping; // the glide into the slot runs; no new drag until it lands
        private int _dropId; // a newer drop or a reset makes the landing of an older glide a no-op
        private int _dragFrom;
        private int _dragTo;
        private readonly List<double> _slotTops = new(); // per index at the drag start, in the items panel
        private readonly List<double> _slotHeights = new();
        private double _gap; // between two items, as laid out


        // === constructor ===

        public ReorderDragController(ItemsControl items)
        {
            _items = items;

            // registered with handledEventsToo: the handle is a Button, which marks the press handled for its pressed
            // state, so the list would never see it otherwise
            _items.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Items_PointerPressed), true);
            _items.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Items_PointerMoved), true);
            _items.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Items_PointerReleased), true);
            _items.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(Items_PointerCaptureLost), true);
            _items.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(Items_KeyDown), true);
            // an item that joins while the sort mode is on shows its handle too
            _items.Items.VectorChanged += (s, e) =>
            {
                if (_isEnabled) _items.DispatcherQueue.TryEnqueue(ApplyHandles);
            };
        }


        // === public api ===

        // the item at from goes to to; the host moves its source right away
        public event Action<int, int>? Reordered;

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled == value) return;
                _isEnabled = value;
                Reset();
                ApplyHandles();
            }
        }


        // === user interaction ===

        // a press on a handle lifts its item; it becomes a drag once the pointer travels
        private void Items_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (!_isEnabled || _isDragging || _isDropping || Panel == null) return;

            var point = e.GetCurrentPoint(Panel);
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;

            int index = IndexOfHandleItem(e.OriginalSource as DependencyObject);
            if (index < 0) return;

            _pressedIndex = index;
            _pressedPointerId = e.Pointer.PointerId;
            _pressPoint = point.Position;
            Lift(ContainerAt(index));
        }

        private void Items_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_pressedIndex < 0 || e.Pointer.PointerId != _pressedPointerId || Panel == null) return;

            var point = e.GetCurrentPoint(Panel);
            if (!_isDragging)
            {
                if (!point.IsInContact)
                {
                    CancelPress();
                    return;
                }
                if (Math.Abs(point.Position.Y - _pressPoint.Y) < DragThresholdDip) return;
                if (!BeginDrag(e.Pointer)) return;
            }

            UpdateDrag(point.Position.Y - _pressPoint.Y);
            AutoScroll(e);
            e.Handled = true;
        }

        private void Items_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId != _pressedPointerId) return;

            if (_isDragging)
            {
                EndDrag(commit: true);
                e.Handled = true;
            }
            CancelPress();
        }

        // a lost pointer capture:
        // - the list lost its own (another window, a dismiss): the drag glides back
        // - the handle gave its up to the list at the drag start: bubbles here too and is left alone
        // - a press that never became a drag: the item settles
        private void Items_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (_isDragging)
            {
                if (ReferenceEquals(e.OriginalSource, _items)) EndDrag(commit: false);
            }
            else
            {
                CancelPress();
            }
        }

        // Alt+up or Alt+down on a focused handle moves its item a step;
        // Escape drops a running drag where it started
        private void Items_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!_isEnabled) return;

            if (e.Key == VirtualKey.Escape && _isDragging)
            {
                EndDrag(commit: false);
                e.Handled = true;
                return;
            }

            if (e.Key != VirtualKey.Up && e.Key != VirtualKey.Down) return;
            if (_isDragging || _isDropping) return;
            if (!InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down)) return;

            int from = IndexOfHandleItem(e.OriginalSource as DependencyObject);
            int to = from + (e.Key == VirtualKey.Up ? -1 : +1);
            if (from < 0 || to < 0 || to >= _items.Items.Count) return;

            Reordered?.Invoke(from, to);
            Panel?.InvalidateArrange();
            _items.UpdateLayout();
            ApplyHandles();
            e.Handled = true;

            // the keyboard focus goes to the handle of the moved item once it is laid out; a list that rebuilt the item
            // gave it a new handle
            _items.DispatcherQueue.TryEnqueue(() => FindHandle(ContainerAt(to))?.Focus(FocusState.Keyboard));
        }


        // === drag ===

        private Panel? Panel => _items.ItemsPanelRoot;

        // starts the drag: records every slot as laid out now and captures the pointer; an item that is not realized
        // counts as tall as the held one; false without a container to hold
        private bool BeginDrag(Pointer pointer)
        {
            _dragFrom = _pressedIndex;
            if (ContainerAt(_dragFrom) is not FrameworkElement held || Panel == null) return false;

            _slotTops.Clear();
            _slotHeights.Clear();
            double next = 0;
            for (int i = 0; i < _items.Items.Count; i++)
            {
                var container = ContainerAt(i);
                double top = container != null ? container.TransformToVisual(Panel).TransformPoint(new Point(0, 0)).Y : next;
                double height = container?.ActualHeight ?? held.ActualHeight;
                _slotTops.Add(top);
                _slotHeights.Add(height);
                next = top + height;
            }
            _gap = _slotTops.Count > 1 ? Math.Max(0, _slotTops[1] - (_slotTops[0] + _slotHeights[0])) : 0;

            _dragTo = _dragFrom;
            _isDragging = true;
            _items.CapturePointer(pointer);
            return true;
        }

        // the pressed item grows above the others
        private void Lift(FrameworkElement? container)
        {
            if (container == null) return;

            Canvas.SetZIndex(container, 1);
            var visual = ItemVisual(container);
            visual.CenterPoint = new Vector3((float)(container.ActualWidth / 2), (float)(container.ActualHeight / 2), 0);
            AnimateVector(visual, "Scale", new Vector3(LiftScale, LiftScale, 1), ShiftDurationMs);
        }

        // a press released without a drag; the item shrinks back into its slot
        private void CancelPress()
        {
            if (_pressedIndex < 0) return;

            if (!_isDragging && !_isDropping && ContainerAt(_pressedIndex) is FrameworkElement container)
            {
                AnimateVector(ItemVisual(container), "Scale", Vector3.One, ShiftDurationMs);
                Canvas.SetZIndex(container, 0);
            }
            _pressedIndex = -1;
        }

        // the held item follows the pointer; the items between its slot and the target slot make room
        private void UpdateDrag(double offset)
        {
            if (ContainerAt(_dragFrom) is not FrameworkElement held) return;

            var visual = ItemVisual(held);
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", new Vector3(0, (float)offset, 0));

            double center = _slotTops[_dragFrom] + (_slotHeights[_dragFrom] / 2) + offset;
            int to = _dragFrom;
            for (int i = _dragFrom + 1; i < _slotTops.Count; i++)
            {
                if (center > _slotTops[i] + (_slotHeights[i] / 2)) to = i;
            }
            for (int i = _dragFrom - 1; i >= 0; i--)
            {
                if (center < _slotTops[i] + (_slotHeights[i] / 2)) to = i;
            }

            if (to == _dragTo) return;
            _dragTo = to;
            ShiftItems();
        }

        // moves every item but the held one to its place in the order with the held one at _dragTo
        private void ShiftItems()
        {
            for (int i = 0; i < _slotTops.Count; i++)
            {
                if (i == _dragFrom || ContainerAt(i) is not FrameworkElement container) continue;
                AnimateVector(ItemVisual(container), "Translation", new Vector3(0, (float)ShiftOf(i), 0), ShiftDurationMs);
            }
        }

        // the distance from the slot of index to its place in the new order
        private double ShiftOf(int index)
        {
            var order = new List<int>();
            for (int i = 0; i < _slotTops.Count; i++)
            {
                if (i != _dragFrom) order.Add(i);
            }
            order.Insert(_dragTo, _dragFrom);

            double top = _slotTops[0];
            foreach (int i in order)
            {
                if (i == index) return top - _slotTops[index];
                top += _slotHeights[i] + _gap;
            }
            return 0;
        }

        // the held item glides into the target slot (or back to its own on a cancel);
        // FinishDrop runs once it lands
        private void EndDrag(bool commit)
        {
            _isDragging = false;
            _pressedIndex = -1;
            _items.ReleasePointerCaptures();

            if (!commit)
            {
                _dragTo = _dragFrom;
                ShiftItems();
            }

            if (ContainerAt(_dragFrom) is not FrameworkElement held)
            {
                FinishDrop();
                return;
            }

            _isDropping = true;
            var visual = ItemVisual(held);
            var batch = visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            AnimateVector(visual, "Translation", new Vector3(0, (float)ShiftOf(_dragFrom), 0), DropDurationMs);
            AnimateVector(visual, "Scale", Vector3.One, DropDurationMs);
            batch.End();
            int dropId = ++_dropId;
            batch.Completed += (s, e) =>
            {
                if (dropId == _dropId && _isDropping) FinishDrop();
            };
        }

        // the glide landed: the host moves its source, then every offset drops
        private void FinishDrop()
        {
            _isDropping = false;

            if (_dragFrom != _dragTo)
            {
                Reordered?.Invoke(_dragFrom, _dragTo);
                Panel?.InvalidateArrange();
                _items.UpdateLayout();
            }

            // every offset drops right after the new layout, in the same frame; earlier the items would snap back to
            // their old slots, later they would stand shifted twice
            ResetItems();
            ApplyHandles();
        }

        // no drag, no press, every item in its slot; on a switch of the sort mode
        private void Reset()
        {
            if (_isDragging) _items.ReleasePointerCaptures();
            _isDragging = false;
            _isDropping = false;
            _dropId++;
            _pressedIndex = -1;
            ResetItems();
        }

        private void ResetItems()
        {
            for (int i = 0; i < _items.Items.Count; i++)
            {
                if (ContainerAt(i) is not FrameworkElement container) continue;

                var visual = ItemVisual(container);
                visual.StopAnimation("Translation");
                visual.StopAnimation("Scale");
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                visual.Scale = Vector3.One;
                Canvas.SetZIndex(container, 0);
            }
        }

        // a few pixels per move while the pointer is in the top or bottom band of the scroll viewer around the list
        private void AutoScroll(PointerRoutedEventArgs e)
        {
            var scrollViewer = FindAncestor<ScrollViewer>(_items);
            if (scrollViewer == null || scrollViewer.ScrollableHeight <= 0) return;

            double y = e.GetCurrentPoint(scrollViewer).Position.Y;
            double step = y < AutoScrollBandDip ? -AutoScrollStepDip
                : y > scrollViewer.ActualHeight - AutoScrollBandDip ? AutoScrollStepDip
                : 0;
            if (step != 0) scrollViewer.ChangeView(null, scrollViewer.VerticalOffset + step, null, disableAnimation: true);
        }


        // === private helpers ===

        // the handles show while the sort mode is on; a new container gets its state here too
        private void ApplyHandles()
        {
            for (int i = 0; i < _items.Items.Count; i++)
            {
                var handle = FindHandle(ContainerAt(i));
                if (handle != null) handle.Visibility = _isEnabled ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // the container shown at index
        private FrameworkElement? ContainerAt(int index)
        {
            var items = DisplayOrder.OfItems(_items.Items);
            return index >= 0 && index < items.Count ? _items.ContainerFromItem(items[index]) as FrameworkElement : null;
        }

        // the place of the item whose handle holds element; -1 off a handle
        private int IndexOfHandleItem(DependencyObject? element)
        {
            bool isOnHandle = false;
            while (element != null && !ReferenceEquals(element, _items))
            {
                if (element is ReorderHandle) isOnHandle = true;
                if (isOnHandle && element is FrameworkElement candidate && _items.ItemFromContainer(candidate) is object item
                    && _items.IndexFromContainer(candidate) >= 0)
                {
                    return DisplayOrder.OfItems(_items.Items).IndexOf(item);
                }
                element = VisualTreeHelper.GetParent(element);
            }
            return -1;
        }

        private static ReorderHandle? FindHandle(DependencyObject? element)
        {
            if (element == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var child = VisualTreeHelper.GetChild(element, i);
                if (child is ReorderHandle handle) return handle;
                if (FindHandle(child) is ReorderHandle found) return found;
            }
            return null;
        }

        private static T? FindAncestor<T>(DependencyObject element) where T : DependencyObject
        {
            var parent = VisualTreeHelper.GetParent(element);
            while (parent != null && parent is not T)
            {
                parent = VisualTreeHelper.GetParent(parent);
            }
            return parent as T;
        }

        // the visual of a container, with Translation switched on at every call: a list that reorders its source hands
        // out new containers, and a visual without it has no Translation to set or stop
        private static Visual ItemVisual(UIElement container)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(container, true);
            return ElementCompositionPreview.GetElementVisual(container);
        }

        // animates property to target on the Fluent 2 decelerate curve, from wherever it stands now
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
