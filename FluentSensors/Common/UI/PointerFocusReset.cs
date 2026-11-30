using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;


namespace FluentSensors.Common.UI
{
    // the pointer focus reset:
    // hides the focus rectangle on mouse use, like Windows:
    // a click on empty space leaves the keyboard focus and its rectangle where they are; this turns it into pointer
    // focus, and the next key carries on from there
    public static class PointerFocusReset
    {
        // once per window or dialog, on its content root
        public static void Attach(UIElement root)
        {
            // registered with handledEventsToo, so a press that a control already handled still resets the focus
            root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Root_PointerPressed), true);
        }

        // runs last on the way up (on the content root), after a control took the focus on its press
        private static void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not UIElement root || root.XamlRoot == null) return;

            if (FocusManager.GetFocusedElement(root.XamlRoot) is Control focused
                && focused.FocusState != FocusState.Pointer
                && focused.FocusState != FocusState.Unfocused)
            {
                focused.Focus(FocusState.Pointer);
            }
        }
    }
}
