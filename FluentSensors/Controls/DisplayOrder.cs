using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Collections.Generic;
using System.Linq;


namespace FluentSensors.Controls
{
    // an item that names its own place in a list:
    // - the list keeps the order the items joined in
    // - a sort only changes the places, and the stretch panels arrange the items by them
    // so no item is rebuilt; an ItemsControl rebuilds every item that moves in its source, and a rebuilt graph is
    // blank until it draws again
    public interface IDisplayOrdered
    {
        int DisplayIndex { get; }
    }

    // the shown order of a list of IDisplayOrdered items
    public static class DisplayOrder
    {
        // the items by their place; the source order among items without one, or with the same one
        public static List<object> OfItems(IEnumerable<object> items) =>
            items.Select((item, index) => (item, index))
                .OrderBy(entry => PlaceOf(entry.item))
                .ThenBy(entry => entry.index)
                .Select(entry => entry.item)
                .ToList();

        // the children of an items panel by the place of the item each one shows
        public static List<UIElement> OfChildren(UIElementCollection children) =>
            children.Select((child, index) => (child, index))
                .OrderBy(entry => PlaceOf(ItemOf(entry.child)))
                .ThenBy(entry => entry.index)
                .Select(entry => entry.child)
                .ToList();

        private static object? ItemOf(UIElement child) => child switch
        {
            ContentPresenter presenter => presenter.Content,
            FrameworkElement element => element.DataContext,
            _ => null
        };

        private static int PlaceOf(object? item) => item is IDisplayOrdered ordered ? ordered.DisplayIndex : 0;
    }
}
