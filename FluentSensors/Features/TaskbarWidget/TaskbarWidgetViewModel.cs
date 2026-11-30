using Microsoft.UI.Dispatching;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Controls.SensorRow;
using FluentSensors.Core;


namespace FluentSensors.Features.TaskbarWidget
{
    // the taskbar widget view model:
    // the pinned graphs of the widget and, as a second set, of its flyout, with the live subscription, pause and
    // in-place reconciliation
    // two sets, since a graph view model owns its time span; one view model for both, so a window rebuild hands the
    // flyout history and its snapshot over with the rest
    public class TaskbarWidgetViewModel
    {
        // === fields ===

        private readonly DispatcherQueue _dispatcherQueue;
        private bool _isLiveDataActive = true;


        // === constructor ===

        public TaskbarWidgetViewModel(List<SensorRowViewModel> selectedSensors)
        {
            PinnedSensors = new ObservableCollection<SensorGraphViewModel>();
            FlyoutSensors = new ObservableCollection<SensorGraphViewModel>();
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            HardwareMonitorService.Instance.HardwareDataUpdated += OnHardwareDataUpdated;

            for (int i = 0; i < selectedSensors.Count; i++)
            {
                var pinned = CreateGraph(selectedSensors[i], SensorGraphScope.Taskbar);
                var flyout = CreateGraph(selectedSensors[i], SensorGraphScope.TaskbarFlyout);
                pinned.DisplayIndex = i;
                flyout.DisplayIndex = i;
                PinnedSensors.Add(pinned);
                FlyoutSensors.Add(flyout);
            }
        }


        // === bindable properties ===

        // in the order the graphs joined; the shown order is their DisplayIndex (see InDisplayOrder)
        public ObservableCollection<SensorGraphViewModel> PinnedSensors { get; set; }

        // the same sensors at the same places, on the flyout time range
        public ObservableCollection<SensorGraphViewModel> FlyoutSensors { get; }

        // the snapshot of the flyout button, holding the flyout and the taskbar graphs; not persisted, a closed widget
        // ends it
        public bool IsFlyoutPaused { get; private set; }


        // === public methods ===

        // removes and adds graphs in both sets to match selectedSensors and gives every graph its place in it; a kept
        // sensor keeps its history (the panels show new places only after an arrange pass; the windows ask for one)
        public void Reconfigure(List<SensorRowViewModel> selectedSensors)
        {
            Reconcile(PinnedSensors, selectedSensors, SensorGraphScope.Taskbar);
            Reconcile(FlyoutSensors, selectedSensors, SensorGraphScope.TaskbarFlyout);
        }

        // re-resolves every graph color against the settings and the live SystemAccentColor; one call serves the
        // widget and the flyout
        public void RefreshGraphColors()
        {
            foreach (var sensor in AllGraphs())
            {
                sensor.RefreshGraphColor();
            }
        }

        // switches the live data: on resumes from a reset baseline, off pauses with a cleared history and without a
        // flyout snapshot
        public void SetLiveDataActive(bool active)
        {
            if (_isLiveDataActive == active) return;
            _isLiveDataActive = active;

            if (active)
            {
                foreach (var sensor in AllGraphs())
                {
                    sensor.ResetToBaseline();
                }
                HardwareMonitorService.Instance.HardwareDataUpdated += OnHardwareDataUpdated;
            }
            else
            {
                HardwareMonitorService.Instance.HardwareDataUpdated -= OnHardwareDataUpdated;
                SetFlyoutPaused(false);
                foreach (var sensor in AllGraphs())
                {
                    sensor.ClearHistory();
                }
            }
        }

        // freezes or thaws both sets together, the taskbar graphs stand still with the flyout
        public void SetFlyoutPaused(bool paused)
        {
            IsFlyoutPaused = paused;

            foreach (var sensor in AllGraphs())
            {
                sensor.SetFrozen(paused);
            }
        }


        // === event handlers ===

        private void OnHardwareDataUpdated(List<SensorData> payload)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                foreach (var pinnedSensor in AllGraphs())
                {
                    var realSensor = payload.FirstOrDefault(s => s.Id == pinnedSensor.SensorId);

                    if (realSensor != null)
                    {
                        pinnedSensor.AddDataPoint(realSensor.Value);
                    }
                }
            });
        }


        // === cleanup ===

        public void Cleanup()
        {
            HardwareMonitorService.Instance.HardwareDataUpdated -= OnHardwareDataUpdated;

            foreach (var sensor in AllGraphs())
            {
                sensor.Cleanup();
            }
        }


        // === private helpers ===

        private static SensorGraphViewModel CreateGraph(SensorRowViewModel sensor, SensorGraphScope scope)
        {
            return new SensorGraphViewModel(sensor.Id, sensor.Name, sensor.SensorType, scope: scope, hardwareKind: sensor.HardwareKind);
        }

        private IEnumerable<SensorGraphViewModel> AllGraphs() => PinnedSensors.Concat(FlyoutSensors);

        // the graphs of a set in their shown order
        public static List<SensorGraphViewModel> InDisplayOrder(IEnumerable<SensorGraphViewModel> graphs) =>
            graphs.OrderBy(graph => graph.DisplayIndex).ToList();

        // matches graphs to the selection:
        // - unselected ones go
        // - new ones join
        // - the places follow selectedSensors; the list itself is never reordered, see IDisplayOrdered
        // a new graph joins a running snapshot frozen
        private void Reconcile(ObservableCollection<SensorGraphViewModel> graphs, List<SensorRowViewModel> selectedSensors, SensorGraphScope scope)
        {
            var newIds = new HashSet<string>(selectedSensors.Select(s => s.Id));

            for (int i = graphs.Count - 1; i >= 0; i--)
            {
                if (!newIds.Contains(graphs[i].SensorId))
                {
                    graphs[i].Cleanup();
                    graphs.RemoveAt(i);
                }
            }

            var existing = graphs.ToDictionary(graph => graph.SensorId);
            for (int i = 0; i < selectedSensors.Count; i++)
            {
                if (!existing.TryGetValue(selectedSensors[i].Id, out var graph))
                {
                    graph = CreateGraph(selectedSensors[i], scope);
                    graph.SetFrozen(IsFlyoutPaused);
                    graphs.Add(graph);
                }
                graph.DisplayIndex = i;
            }
        }
    }
}

