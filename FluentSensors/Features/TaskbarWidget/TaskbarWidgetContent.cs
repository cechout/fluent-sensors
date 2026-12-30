using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using FluentTaskbarKit;
using FluentTaskbarKit.Taskbar;
using FluentSensors.Common.Localization;
using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Controls.SensorRow;
using FluentSensors.Features.Sensors;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.TaskbarWidget
{
    // the taskbar widget of Fluent Sensors:
    // the graphs of the taskbar profile in the shared taskbar widget (FluentTaskbarKit.Taskbar.TaskbarWidgetHost),
    // which embeds, places and animates the windows; this class gives it the content, the settings and the flyout, and
    // keeps the static entry points the app calls
    // one TaskbarWidgetViewModel for every window, so data, pause and sensors stay in step; a rebuild keeps it, so the
    // graphs keep their history and no second HardwareDataUpdated subscription is left
    public sealed class TaskbarWidgetContent : ITaskbarWidgetContent
    {
        // === fields ===

        private const string WindowKey = "TaskbarWidget";
        private const int SensorSlotSpacingDip = 8;
        private const int ButtonPaddingDip = 0; // along the taskbar, in the length math
        private const int MinimumWidgetLengthDip = 60; // with no sensors pinned
        public const int MinimumSlotLengthDip = 45; // a card at its shortest; the graph width setting starts here too, and a side taskbar shrinks its cards down to it (Daniel, 2026-12-28)
        private const int ReorderSlideDurationMs = 260; // the slots into their new places after a sort

        // button padding in the frame of the graph, not of the taskbar edge; (the graph is asymmetric by itself,
        // a 3 DIP label gap above it and the chart 2 DIP below its card); calibrated on the bottom
        // taskbar, see GetButtonPadding
        private const double ButtonPaddingEndsDip = 4; // both ends of the slot row
        private const double ButtonPaddingGraphTopDip = 0.5;
        private const double ButtonPaddingGraphBottomDip = 2.5; // the graph baseline side
        private const double CompactButtonPaddingGraphTopDip = -0.3;
        private const double CompactButtonPaddingGraphBottomDip = 1.7;

        private static readonly TaskbarWidgetContent _instance = new();
        private static TaskbarWidgetHost? _host;
        private static DispatcherQueue? _dispatcher;

        private TaskbarWidgetViewModel? _viewModel;
        private List<SensorRowViewModel>? _nextSensors; // for the view model of the next new window


        // === public api ===

        // the widget on the first chosen taskbar while it is open
        public static TaskbarWidgetWindow? CurrentInstance => _host?.Lead;

        // the view model of the open widget
        public static TaskbarWidgetViewModel? CurrentViewModel => CurrentInstance is { } window ? ViewModelOf(window) : null;

        // opened, closed or gave up embedding
        public static event Action? WidgetStateChanged;

        // the view model a widget window shows
        public static TaskbarWidgetViewModel ViewModelOf(TaskbarWidgetWindow window) => ((TaskbarWidgetView)window.ContentElement!).ViewModel;

        // shows the widget, reusing the hidden one if there is one
        public static void ShowWithSensors(List<SensorRowViewModel> selectedSensors)
        {
            // before the open state goes out, so the flyout shortcut registers with the first widget
            FlyoutShortcutRegistration.EnsureInitialized();

            _instance._nextSensors = selectedSensors;
            Host.Show(window =>
            {
                _instance.ReconfigureFor(selectedSensors);
                ViewModelOf(window).SetLiveDataActive(true);
            });
        }

        // shows the widget with the sensors saved under the taskbar profile
        public static void ShowWidget()
        {
            var ids = SensorSelectionService.Instance.GetSelection(SensorSelectionProfile.Taskbar);
            var sensors = ResolveSensors(ids);
            ShowWithSensors(sensors);
        }

        // hardware left or came back: the widget shows the sensors of its saved selection that exist right now; one
        // whose sensors are all gone keeps what it has
        public static void RefreshAvailability()
        {
            var window = CurrentInstance;
            if (window == null) return;

            var sensors = ResolveSensors(SensorSelectionService.Instance.GetSelection(SensorSelectionProfile.Taskbar));
            if (sensors.Count == 0) return;
            var shownIds = TaskbarWidgetViewModel.InDisplayOrder(ViewModelOf(window).PinnedSensors).Select(p => p.SensorId);
            if (sensors.Select(s => s.Id).SequenceEqual(shownIds)) return;

            _instance.ReconfigureFor(sensors);
        }

        // destroys and rebuilds the widget, on an OS theme or transparency change (TaskbarFlyout.ScheduleRecreation);
        // tells the new window whether to bring an open flyout back
        public static void RecreateWindow(bool restoreFlyout) => _host?.Recreate(restoreFlyout);

        // the flyout leaves a click on a widget window to the widget toggle
        public static bool IsCursorOnWidget() => _host?.IsCursorOnWidget() ?? false;

        // the taskbars of the chosen monitors, the main one first
        public static List<WinTaskbarInfo> ResolveTargetTaskbars(IReadOnlyList<WinTaskbarInfo> taskbars) =>
            TaskbarWidgetHost.ResolveTargetTaskbars(taskbars, SettingsService.Instance.TaskbarWidgetMonitors);


        // === host ===

        // built with the first widget, on the ui thread; the settings it follows are hooked once
        private static TaskbarWidgetHost Host
        {
            get
            {
                if (_host != null) return _host;

                _dispatcher = DispatcherQueue.GetForCurrentThread();
                _host = new TaskbarWidgetHost(_instance);
                _host.StateChanged += () => WidgetStateChanged?.Invoke();

                var settings = SettingsService.Instance;
                settings.TaskbarGraphWidthChanged += _ => Enqueue(() => _host.Relayout());
                settings.TaskbarSideGraphDirectionChanged += _ => Enqueue(RefreshSideSlots);
                settings.TaskbarSideTitleLinesChanged += _ => Enqueue(RefreshSideSlots);
                settings.TaskbarWidgetBeforeTrayChanged += _ => _host.ApplyBeforeTray();
                settings.TaskbarWidgetMonitorsChanged += () => _host.ApplyMonitors();

                // a switch of the sensor order setting: the taskbar graphs slide into the saved or the hardware order
                // like after a sort; the flyout picks up its sort toggle when it opens next
                settings.TaskbarCustomSensorOrderChanged += _ => Enqueue(RefreshAvailability);

                return _host;
            }
        }

        private static void Enqueue(DispatcherQueueHandler action) => _dispatcher?.TryEnqueue(action);

        private static void RefreshSideSlots()
        {
            foreach (var window in _host!.Windows)
            {
                (window.ContentElement as TaskbarWidgetView)?.RefreshSideSlots();
            }
        }

        // a new sensor set for the taskbar widget:
        // - sensors added or removed: the content is rebuilt and the widget resized on the taskbar
        // - a pure reorder (the same sensors): the slots only slide into their new places, here and on every follower;
        //   length and flyout height stay, since placing the flyout again would redraw every graph in it
        // no graph is rebuilt for a reorder, see IDisplayOrdered
        private void ReconfigureFor(List<SensorRowViewModel> selectedSensors)
        {
            var viewModel = _viewModel;
            if (viewModel == null) return;

            var views = Host.ShownWindows.Select(w => (Window: w, View: (TaskbarWidgetView)w.ContentElement!)).ToList();

            var newIds = selectedSensors.Select(s => s.Id).ToList();
            var oldIds = TaskbarWidgetViewModel.InDisplayOrder(viewModel.PinnedSensors).Select(p => p.SensorId).ToList();
            bool isReorder = newIds.Count == oldIds.Count && !newIds.SequenceEqual(oldIds) && newIds.ToHashSet().SetEquals(oldIds);

            var slidePlaces = new List<(ItemsControl Slots, Dictionary<object, Windows.Foundation.Point> Places)>();
            if (isReorder)
            {
                foreach (var (window, view) in views)
                {
                    if (window.IsEmbedded) slidePlaces.Add((view.Slots, ItemsMoveAnimation.Capture(view.Slots)));
                }
            }

            viewModel.Reconfigure(selectedSensors);

            // every slots panel and the flyout arrange their graphs at the new places; the graphs keep their containers
            foreach (var (_, view) in views)
            {
                view.Slots.RefreshDisplayOrder();
            }
            TaskbarFlyout.CurrentInstance?.InvalidateGraphOrder();

            if (isReorder)
            {
                foreach (var (slots, places) in slidePlaces)
                {
                    ItemsMoveAnimation.Play(slots, places, ReorderSlideDurationMs);
                }
                return;
            }

            // the followers show the same view model, only their length follows
            Host.Relayout();

            // the flyout follows the new sensor count
            TaskbarFlyout.ResetGeometry();
        }

        // length along the taskbar for n sensors; (on a vertical taskbar the graph width setting is the slot height)
        private static int CalculateWidgetLengthDip(int sensorCount)
        {
            if (sensorCount <= 0)
            {
                return MinimumWidgetLengthDip;
            }

            int slotWidth = SettingsService.Instance.TaskbarGraphWidthDip;
            int contentWidth = (sensorCount * slotWidth) + ((sensorCount - 1) * SensorSlotSpacingDip);
            return contentWidth + (ButtonPaddingDip * 2);
        }

        private static List<SensorRowViewModel> ResolveSensors(IReadOnlyList<string> sensorIds)
        {
            return SensorsViewModel.Instance.ResolveForDisplay(SensorSelectionProfile.Taskbar, sensorIds);
        }


        // === ITaskbarWidgetContent ===

        public string Name => "Fluent Sensors";

        public UIElement CreateContent(TaskbarWidgetWindow window)
        {
            _viewModel ??= new TaskbarWidgetViewModel(_nextSensors ?? ResolveSensors(SensorSelectionService.Instance.GetSelection(SensorSelectionProfile.Taskbar)));
            _nextSensors = null;
            return new TaskbarWidgetView(window, _viewModel);
        }

        public double GetLengthDip() => CalculateWidgetLengthDip(_viewModel?.PinnedSensors.Count ?? 0);

        // every card at MinimumSlotLengthDip, for a side taskbar without room for the full length
        public double GetMinLengthDip()
        {
            int sensorCount = _viewModel?.PinnedSensors.Count ?? 0;
            if (sensorCount <= 0) return MinimumWidgetLengthDip;

            int contentLength = (sensorCount * Math.Min(MinimumSlotLengthDip, SettingsService.Instance.TaskbarGraphWidthDip)) + ((sensorCount - 1) * SensorSlotSpacingDip);
            return contentLength + (ButtonPaddingDip * 2);
        }

        // the button padding follows the graph, not the edge:
        // - bottom and top: the graph stands upright, the bottom calibration unmirrored
        // - left and right: centered across the taskbar, the larger padding on both sides
        public Thickness GetButtonPadding(WinTaskbarInfo taskbar)
        {
            double graphTop = taskbar.IsCompact ? CompactButtonPaddingGraphTopDip : ButtonPaddingGraphTopDip;
            double graphBottom = taskbar.IsCompact ? CompactButtonPaddingGraphBottomDip : ButtonPaddingGraphBottomDip;

            double across = Math.Max(graphTop, graphBottom);
            return taskbar.IsVertical
                ? new Thickness(across, ButtonPaddingEndsDip, across, ButtonPaddingEndsDip)
                : new Thickness(ButtonPaddingEndsDip, graphTop, ButtonPaddingEndsDip, graphBottom);
        }

        public void ApplyEdgeLayout(TaskbarWidgetWindow window, WinTaskbarInfo taskbar)
        {
            // graph width, time range, flyout alignment and the side slot layout are kept per edge and follow it here
            SettingsService.Instance.ActiveTaskbarEdge = taskbar.Edge.ToString();

            (window.ContentElement as TaskbarWidgetView)?.ApplyEdgeLayout(taskbar);
        }

        public bool IsBeforeTray => SettingsService.Instance.TaskbarWidgetBeforeTray;

        public bool IsPositionLocked => SettingsService.Instance.TaskbarWidgetPositionLocked;

        public IReadOnlyList<string>? MonitorKeys => SettingsService.Instance.TaskbarWidgetMonitors;

        // every drag offset from the state of its edge (WindowKey + edge), where X carries the offset; an edge without
        // its own state takes the legacy shared offset, a horizontal one, so only bottom and top inherit it
        public IReadOnlyDictionary<ScreenEdge, int> LoadOffsets()
        {
            var offsets = new Dictionary<ScreenEdge, int>();
            var shared = WindowStateService.Instance.GetState(WindowKey);

            foreach (var edge in Enum.GetValues<ScreenEdge>())
            {
                var edgeState = WindowStateService.Instance.GetState(WindowKey + edge);
                if (edgeState != null && edgeState.X >= 0)
                {
                    offsets[edge] = edgeState.X;
                }
                else if (shared != null && shared.X >= 0 && edge is ScreenEdge.Bottom or ScreenEdge.Top)
                {
                    offsets[edge] = shared.X;
                }
            }

            return offsets;
        }

        // the open state goes to the shared window state, every drag offset to the state of its edge
        public void SaveState(bool? wasOpen, IReadOnlyDictionary<ScreenEdge, int> offsetsDip)
        {
            if (wasOpen is bool isOpen)
            {
                var state = WindowStateService.Instance.GetState(WindowKey) ?? new Persistence.Models.WindowState();
                state.WasOpen = isOpen;
                WindowStateService.Instance.SetState(WindowKey, state);
            }

            foreach (var pair in offsetsDip)
            {
                var edgeState = WindowStateService.Instance.GetState(WindowKey + pair.Key) ?? new Persistence.Models.WindowState();
                edgeState.X = pair.Value;
                WindowStateService.Instance.SetState(WindowKey + pair.Key, edgeState);
            }
        }

        public void OnClick(TaskbarWidgetWindow window) => TaskbarFlyout.Toggle(window);

        // preloads the flyout; a rebuild that interrupted an open flyout reopens it instead
        public void OnLeadEmbedded(TaskbarWidgetWindow lead, bool restoreFlyout)
        {
            if (restoreFlyout)
            {
                TaskbarFlyout.ShowFlyout(lead);
            }
            else
            {
                TaskbarFlyout.Preload(lead);
            }
        }

        public void OnRenderingActiveChanged(TaskbarWidgetWindow window, bool active)
        {
            (window.ContentElement as TaskbarWidgetView)?.SetGraphsRenderingActive(active);
        }

        public void OnHidden() => _viewModel?.SetLiveDataActive(false);

        // the carried view model is not rebuilt, so its graph colors are refreshed for an accent change mid-rebuild
        public void OnRebuilding() => _viewModel?.RefreshGraphColors();

        public void OnReleased()
        {
            _viewModel?.Cleanup();
            _viewModel = null;
        }

        public void HideAttached() => TaskbarFlyout.CurrentInstance?.HideFlyout();

        public string GetInitFailedMessage(Exception ex) => AppStrings.Format("TaskbarWidget_InitFailed", ex.Message);

        public string GetEmbedFailedMessage(int attempts, string reason) => AppStrings.Format("TaskbarWidget_EmbedFailed", attempts, reason);
    }
}
