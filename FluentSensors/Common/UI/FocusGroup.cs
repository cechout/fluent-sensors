using FluentSensors.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;


namespace FluentSensors.Common.UI
{
    // the focus group:
    // a container as one tab stop with the arrow keys inside, like File Explorer and Task Manager

    // core idea:
    // - tab jumps between regions
    // - arrow keys move inside a region
    // and also:
    // - tab and shift+tab enter at the first element
    // - a tab inside always leaves the group

    // enforced here, since TabFocusNavigation=Once still walked SettingsExpander rows
    // for regions whose controls leave the arrows alone (a slider or combo box swallows them, see ArrowNavigation)
    public static class FocusGroup
    {
        // === attached properties ===

        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached(
                "IsEnabled",
                typeof(bool),
                typeof(FocusGroup),
                new PropertyMetadata(false, OnIsEnabledChanged));

        public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

        public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement group) return;

            group.GettingFocus -= Group_GettingFocus;

            if ((bool)e.NewValue)
            {
                group.TabFocusNavigation = KeyboardNavigationMode.Once;
                group.XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled;
                group.GettingFocus += Group_GettingFocus;

                // the group is never a stop itself; an ItemsControl group would take the tab entry and show no focus
                // rectangle
                if (group is Control control) control.IsTabStop = false;
            }
            else
            {
                group.ClearValue(UIElement.TabFocusNavigationProperty);
                group.ClearValue(UIElement.XYFocusKeyboardNavigationProperty);
            }
        }


        // === tab handling ===

        // the two tab rules, on every focus move into the group (GettingFocus bubbles up from the new element):
        // - a tab from inside goes beyond the group
        // - a tab from outside goes to its first element
        // arrow keys and clicks are left alone
        private static void Group_GettingFocus(UIElement sender, GettingFocusEventArgs args)
        {
            bool forward = args.Direction == FocusNavigationDirection.Next;
            if (!forward && args.Direction != FocusNavigationDirection.Previous) return;

            // with one group inside another, the inner one owns the move
            if (HasGroupBetween(args.NewFocusedElement, sender)) return;

            DependencyObject? target = IsInside(args.OldFocusedElement, sender)
                ? FindStopBeyond(sender, forward)
                : FocusManager.FindFirstFocusableElement(sender);

            if (target != null && !ReferenceEquals(target, args.NewFocusedElement))
            {
                args.TrySetNewFocusedElement(target);
            }
        }


        // === tab order ===

        // where a tab out of region goes:
        // the next stop after it (shift+tab: before it) in visual tree order, wrapping at the window end like tab; the
        // visual tree order is the tab order, since no TabIndex is set anywhere
        // - a stop inside a FocusSkip region is passed over
        // - a stop inside another group becomes the first element of that group
        // - the items of a DisplayOrderedItemsControl count in their shown order, not their list order
        internal static DependencyObject? FindStopBeyond(DependencyObject region, bool forward)
        {
            DependencyObject from = region;

            // at most 32 hops: a window of nothing but skipped regions must not loop forever
            for (int hop = 0; hop < 32; hop++)
            {
                var stop = FindNextInTree(from, forward);
                if (stop == null) return null;

                var skipped = FindAncestor(stop, FocusSkip.GetIsEnabled);
                if (skipped != null)
                {
                    from = skipped;
                    continue;
                }

                var group = FindAncestor(stop, GetIsEnabled);
                return group != null && !ReferenceEquals(group, region)
                    ? FocusManager.FindFirstFocusableElement(group) ?? stop
                    : stop;
            }
            return null;
        }

        // where a tab into a list goes: the first stop in scopes (shift+tab: the last), with scopes in the given order;
        // a stop inside a group becomes the first element of that group, one inside a FocusSkip region is passed over
        internal static DependencyObject? FindEntryStop(IReadOnlyList<UIElement> scopes, bool forward)
        {
            for (int i = forward ? 0 : scopes.Count - 1; i >= 0 && i < scopes.Count; i += forward ? 1 : -1)
            {
                var stop = FindStopWithin(scopes[i], forward);
                if (stop == null || FindAncestor(stop, FocusSkip.GetIsEnabled) != null) continue;

                var group = FindAncestor(stop, GetIsEnabled);
                return group != null ? FocusManager.FindFirstFocusableElement(group) ?? stop : stop;
            }
            return null;
        }

        private static DependencyObject? FindNextInTree(DependencyObject from, bool forward)
        {
            var root = (from as UIElement)?.XamlRoot?.Content;
            int step = forward ? 1 : -1;

            for (var current = from; !ReferenceEquals(current, root);)
            {
                var parent = VisualTreeHelper.GetParent(current);
                if (parent == null) break;

                var siblings = ChildrenInOrder(parent);
                int index = siblings.IndexOf(current);
                for (int i = (index < 0 ? siblings.Count : index) + step; i >= 0 && i < siblings.Count; i += step)
                {
                    var stop = FindStopWithin(siblings[i], forward);
                    if (stop != null) return stop;
                }
                current = parent;
            }

            return root != null ? FindStopWithin(root, forward) : null;
        }

        // the first stop in scope going forward, the last going back; a control comes before its children in tab
        // order, so it is checked first going forward and last going back
        private static DependencyObject? FindStopWithin(DependencyObject scope, bool forward)
        {
            if (scope is UIElement { Visibility: Visibility.Collapsed }) return null;
            if (forward && IsStop(scope)) return scope;

            var inner = forward
                ? FocusManager.FindFirstFocusableElement(scope)
                : FocusManager.FindLastFocusableElement(scope);
            if (inner != null) return inner;

            return !forward && IsStop(scope) ? scope : null;
        }

        private static bool IsStop(DependencyObject element) =>
            element is Control { IsTabStop: true, IsEnabled: true, Visibility: Visibility.Visible };

        // the visual children, the item containers of a DisplayOrderedItemsControl by their place
        private static List<DependencyObject> ChildrenInOrder(DependencyObject parent)
        {
            if (parent is Panel panel && ItemsControl.GetItemsOwner(panel) is DisplayOrderedItemsControl)
            {
                return DisplayOrder.OfChildren(panel.Children).Cast<DependencyObject>().ToList();
            }

            int count = VisualTreeHelper.GetChildrenCount(parent);
            var children = new List<DependencyObject>(count);
            for (int i = 0; i < count; i++) children.Add(VisualTreeHelper.GetChild(parent, i));
            return children;
        }

        internal static bool IsInside(DependencyObject? element, DependencyObject region) =>
            FindAncestor(element, d => ReferenceEquals(d, region)) != null;

        private static DependencyObject? FindAncestor(DependencyObject? element, Func<DependencyObject, bool> match)
        {
            for (var current = element; current != null; current = VisualTreeHelper.GetParent(current))
            {
                if (match(current)) return current;
            }
            return null;
        }

        private static bool HasGroupBetween(DependencyObject? element, DependencyObject group)
        {
            for (var current = element; current != null && !ReferenceEquals(current, group); current = VisualTreeHelper.GetParent(current))
            {
                if (GetIsEnabled(current)) return true;
            }
            return false;
        }
    }
}
