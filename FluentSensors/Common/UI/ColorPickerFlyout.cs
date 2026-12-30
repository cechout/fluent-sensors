using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;


namespace FluentSensors.Common.UI
{
    // the color picker flyout:
    // set on a button whose Flyout holds a community toolkit ColorPicker (the threshold colors)
    // - the picker shows the panels its properties ask for (see ReapplyPanels)
    // - the button gets a fresh Flyout after every closing, so it keeps taking clicks (see Flyout_Closed)
    public static class ColorPickerFlyout
    {
        // === attached properties ===

        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached(
                "IsEnabled",
                typeof(bool),
                typeof(ColorPickerFlyout),
                new PropertyMetadata(false, OnIsEnabledChanged));

        public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

        public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        // the button a flyout belongs to, so its Closed handler can hand the button a new one
        private static readonly DependencyProperty OwnerProperty =
            DependencyProperty.RegisterAttached(
                "Owner",
                typeof(Button),
                typeof(ColorPickerFlyout),
                new PropertyMetadata(null));

        // XAML sets the attached property before the Flyout element under the button, so the flyout is taken up once
        // the button is loaded (and again after a recycle, which keeps what it has)
        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Button button) return;

            button.Loaded -= Button_Loaded;
            if (!(bool)e.NewValue) return;

            button.Loaded += Button_Loaded;
            if (button.IsLoaded) TakeUp(button);
        }

        private static void Button_Loaded(object sender, RoutedEventArgs e) => TakeUp((Button)sender);

        private static void TakeUp(Button button)
        {
            if (button.Flyout is not Flyout flyout || flyout.GetValue(OwnerProperty) == button) return;

            Hook(flyout, button);
            if (flyout.Content is ColorPicker picker)
            {
                picker.Loaded -= Picker_Loaded;
                picker.Loaded += Picker_Loaded;
            }
        }

        private static void Hook(Flyout flyout, Button button)
        {
            flyout.SetValue(OwnerProperty, button);
            flyout.Closed += Flyout_Closed;
        }


        // === fresh flyout ===

        // --- workaround: windowed flyout deaf on its second opening ---
        // a Flyout with ShouldConstrainToRootBounds false takes no pointer input from its second opening on: no hover,
        // no click on the panel tabs or the palette (repro 2026-12-30: the threshold color flyout of a graph panel, in
        // the taskbar flyout and in the main window; a new ColorPicker in the same Flyout stays deaf, a new Flyout
        // works); every closing moves the content into a new Flyout with the same settings
        private static void Flyout_Closed(object? sender, object e)
        {
            if (sender is not Flyout old || old.GetValue(OwnerProperty) is not Button button) return;

            old.Closed -= Flyout_Closed;
            old.ClearValue(OwnerProperty);

            // after the closing has run through
            button.DispatcherQueue.TryEnqueue(() =>
            {
                var content = old.Content;
                old.Content = null;

                var fresh = new Flyout
                {
                    Placement = old.Placement,
                    ShouldConstrainToRootBounds = old.ShouldConstrainToRootBounds,
                    FlyoutPresenterStyle = old.FlyoutPresenterStyle,
                    Content = content
                };
                Hook(fresh, button);
                button.Flyout = fresh;
            });
        }


        // === panels ===

        // --- workaround: toolkit color picker panels set before its template ---
        // the ColorPicker of the community toolkit (8.3) shows or hides its spectrum and channels panels only on a
        // change of IsColorSpectrumVisible and IsColorChannelTextInputVisible after its template is applied, so values
        // set in XAML are not shown (all three panels stay); each loading sets them over again
        private static void Picker_Loaded(object sender, RoutedEventArgs e)
        {
            var picker = (ColorPicker)sender;

            bool spectrum = picker.IsColorSpectrumVisible;
            picker.IsColorSpectrumVisible = !spectrum;
            picker.IsColorSpectrumVisible = spectrum;

            bool channels = picker.IsColorChannelTextInputVisible;
            picker.IsColorChannelTextInputVisible = !channels;
            picker.IsColorChannelTextInputVisible = channels;
        }
    }
}
