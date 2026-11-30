using FluentSensors.Common.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Collections.Generic;
using System.Linq;


namespace FluentSensors.Controls
{
    // an ItemsControl over IDisplayOrdered items, shown by a stretch panel:
    // the list keeps the order the items joined in and the panel shows them by their place; without this control, tab
    // and screen readers would still follow the list order
    // - tab: LosingFocus and GettingFocus redirect a tab out of or into the list to the item shown next
    // - screen readers: the automation peer hands out the item peers by place
    public partial class DisplayOrderedItemsControl : ItemsControl
    {
        // === constructor ===

        public DisplayOrderedItemsControl()
        {
            IsTabStop = false; // the implicit ItemsControl style of the app does not reach a subclass
            LosingFocus += OnLosingFocus;
            GettingFocus += OnGettingFocus;
        }


        // === public api ===

        // call after the places changed: the panel arranges the items anew, and UI Automation hears that the children
        // were reordered
        public void RefreshDisplayOrder()
        {
            ItemsPanelRoot?.InvalidateArrange();
            FrameworkElementAutomationPeer.FromElement(this)?
                .RaiseStructureChangedEvent(AutomationStructureChangeType.ChildrenReordered, null);
        }


        // === tab order ===

        // a tab out of an item goes on to the item shown next, or beyond the list after the last one
        private void OnLosingFocus(UIElement sender, LosingFocusEventArgs args)
        {
            if (!IsTab(args.Direction, out bool forward)) return;

            var from = ContainerHolding(args.OldFocusedElement);
            if (from == null || ReferenceEquals(from, ContainerHolding(args.NewFocusedElement))) return;

            var target = FocusGroup.FindStopBeyond(from, forward);
            if (target != null && !ReferenceEquals(target, args.NewFocusedElement)) args.TrySetNewFocusedElement(target);
        }

        // a tab into the list enters at the item shown first, a shift+tab at the one shown last
        private void OnGettingFocus(UIElement sender, GettingFocusEventArgs args)
        {
            if (!IsTab(args.Direction, out bool forward)) return;
            if (ItemsPanelRoot is not Panel panel || ContainerHolding(args.OldFocusedElement) != null) return;

            var target = FocusGroup.FindEntryStop(DisplayOrder.OfChildren(panel.Children), forward);
            if (target != null && !ReferenceEquals(target, args.NewFocusedElement)) args.TrySetNewFocusedElement(target);
        }

        private static bool IsTab(FocusNavigationDirection direction, out bool forward)
        {
            forward = direction == FocusNavigationDirection.Next;
            return forward || direction == FocusNavigationDirection.Previous;
        }

        // the item container element sits in; null outside the list
        private UIElement? ContainerHolding(DependencyObject? element)
        {
            var panel = ItemsPanelRoot;
            if (panel == null) return null;

            for (var current = element; current != null; current = VisualTreeHelper.GetParent(current))
            {
                var parent = VisualTreeHelper.GetParent(current);
                if (ReferenceEquals(parent, panel)) return current as UIElement;
            }
            return null;
        }


        // === automation ===

        protected override AutomationPeer OnCreateAutomationPeer() => new DisplayOrderedItemsControlAutomationPeer(this);

        // the item peers by their place, so a screen reader walks the list as shown
        private sealed partial class DisplayOrderedItemsControlAutomationPeer : ItemsControlAutomationPeer
        {
            private readonly DisplayOrderedItemsControl _owner;

            public DisplayOrderedItemsControlAutomationPeer(DisplayOrderedItemsControl owner) : base(owner)
            {
                _owner = owner;
            }

            protected override IList<AutomationPeer> GetChildrenCore()
            {
                var children = base.GetChildrenCore();
                if (children == null) return children!;

                return children.Select((peer, index) => (peer, index))
                    .OrderBy(entry => PlaceOf(entry.peer))
                    .ThenBy(entry => entry.index)
                    .Select(entry => entry.peer)
                    .ToList();
            }

            private int PlaceOf(AutomationPeer peer)
            {
                object? item = peer switch
                {
                    ItemAutomationPeer itemPeer => itemPeer.Item,
                    FrameworkElementAutomationPeer elementPeer when _owner.ContainerHolding(elementPeer.Owner) is DependencyObject container
                        => _owner.ItemFromContainer(container),
                    _ => null
                };
                return item is IDisplayOrdered ordered ? ordered.DisplayIndex : 0;
            }
        }
    }
}
