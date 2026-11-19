using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;


namespace FluentSensors.Controls.SensorOrder
{
    // the sort surface over one item of a list sorted by ReorderDragController:
    // a button over the whole item while the sort mode is on, so the item reads as one unit with hover and press only;
    // the up and down cursor tells it can be dragged
    // collapsed until the controller shows it; the look comes from the style the host gives it
    public sealed partial class ReorderHandle : Button
    {
        public ReorderHandle()
        {
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
        }
    }
}
