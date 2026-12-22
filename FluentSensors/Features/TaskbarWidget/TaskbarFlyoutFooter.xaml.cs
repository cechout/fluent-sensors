using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using FluentSensors.Common.Sensors;


namespace FluentSensors.Features.TaskbarWidget
{
    // the bottom bar of the taskbar flyout: the sensor list and the taskbar settings, each in the main window
    public sealed partial class TaskbarFlyoutFooter : UserControl
    {
        // the flyout hides before the main window takes over
        public event Action? HideRequested;

        public TaskbarFlyoutFooter()
        {
            this.InitializeComponent();

            // registered with handledEventsToo: the Button marks its own press and keys handled, so the gear would never
            // see them otherwise
            TaskbarSettingsButton.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(TaskbarSettingsButton_PointerPressed), true);
            TaskbarSettingsButton.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(TaskbarSettingsButton_KeyDown), true);
        }

        // opens the sensor list on the taskbar profile, the one thing the flyout cannot do itself
        private void BackToDashboard_Click(object sender, RoutedEventArgs e)
        {
            HideRequested?.Invoke();

            if (MainWindow.CurrentInstance != null)
            {
                MainWindow.CurrentInstance.OpenSensorsForProfile(SensorSelectionProfile.Taskbar);
            }
            else
            {
                var newMainWindow = new MainWindow();
                newMainWindow.Activate();
                newMainWindow.OpenSensorsForProfile(SensorSelectionProfile.Taskbar);
            }
        }

        // the gear turns right on every press, pointer or key
        private void TaskbarSettingsButton_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            SpinSettingsGear();
        }

        private void TaskbarSettingsButton_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if ((e.Key == Windows.System.VirtualKey.Enter || e.Key == Windows.System.VirtualKey.Space) && !e.KeyStatus.WasKeyDown)
            {
                SpinSettingsGear();
            }
        }

        // plays the release half of the native animation (Pressed to PointerOver, the turn) without the press half
        // (the tilt); AnimatedIcon applies a new State only on its next layout pass, so the second state waits for
        // that pass; set in one go, both collapse into Normal to PointerOver, which does not move
        private void SpinSettingsGear()
        {
            AnimatedIcon.SetState(TaskbarSettingsIcon, "Pressed");
            TaskbarSettingsIcon.LayoutUpdated -= OnSettingsGearPressedApplied;
            TaskbarSettingsIcon.LayoutUpdated += OnSettingsGearPressedApplied;
        }

        private void OnSettingsGearPressedApplied(object? sender, object e)
        {
            TaskbarSettingsIcon.LayoutUpdated -= OnSettingsGearPressedApplied;
            AnimatedIcon.SetState(TaskbarSettingsIcon, "PointerOver");
        }

        private void TaskbarSettings_Click(object sender, RoutedEventArgs e)
        {
            HideRequested?.Invoke();

            if (MainWindow.CurrentInstance != null)
            {
                MainWindow.CurrentInstance.OpenTaskbarSettings();
            }
            else
            {
                var newMainWindow = new MainWindow();
                newMainWindow.Activate();
                newMainWindow.OpenTaskbarSettings();
            }
        }
    }
}
