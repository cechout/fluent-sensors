using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;

using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Core.Lhm;


namespace FluentSensors.Features.Performance.Win
{
    // frame rate discovery:
    // one WinFrameRateInstanceViewModel while the frame rate sensors are on, every sensor of FpsSensorSource parsed into
    // its property; the instance stays a data holder
    // the tree is the LHM one: the source feeds the same payload, so the frame rate is an instance like any other
    public class WinFrameRatePerformanceViewModel
    {
        // === constructor ===

        public WinFrameRatePerformanceViewModel()
        {
            FrameRates = new ObservableCollection<WinFrameRateInstanceViewModel>();

            var tree = LhmHardwareTreeService.Instance;

            foreach (var instance in tree.HardwareGroups)
            {
                if (instance.Kind == HardwareGroupKind.FrameRate) AttachToInstance(instance);
            }
            tree.HardwareGroups.CollectionChanged += OnTreeHardwareGroupsChanged;
        }


        // === bindable properties ===

        public ObservableCollection<WinFrameRateInstanceViewModel> FrameRates { get; }


        // === event handlers ===

        private void OnTreeHardwareGroupsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Remove)
            {
                foreach (LhmHardwareInstance instance in e.OldItems)
                {
                    if (instance.Kind == HardwareGroupKind.FrameRate) DetachFromInstance(instance);
                }
                return;
            }

            if (e.Action != NotifyCollectionChangedAction.Add) return;

            foreach (LhmHardwareInstance instance in e.NewItems)
            {
                if (instance.Kind == HardwareGroupKind.FrameRate) AttachToInstance(instance);
            }
        }


        // === private helpers ===

        // the view model of new hardware: its sensors placed now, the later ones as they arrive
        private void AttachToInstance(LhmHardwareInstance instance)
        {
            var frameRate = new WinFrameRateInstanceViewModel(instance.HardwareName);
            FrameRates.Add(frameRate);

            foreach (var entry in instance.Sensors)
            {
                OnSensorDiscovered(frameRate, entry);
            }
            instance.Sensors.CollectionChanged += (s, e) => OnInstanceSensorsChanged(frameRate, e);
        }

        // the switch turned off; a new one is built when it is back
        private void DetachFromInstance(LhmHardwareInstance instance)
        {
            var frameRate = FrameRates.FirstOrDefault(item => item.HardwareName == instance.HardwareName);
            if (frameRate == null) return;

            FrameRates.Remove(frameRate);
        }

        private void OnInstanceSensorsChanged(WinFrameRateInstanceViewModel frameRate, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add) return;

            foreach (LhmSensorEntry entry in e.NewItems)
            {
                OnSensorDiscovered(frameRate, entry);
            }
        }

        // places the three sensors on the tab, by the names FpsSensorSource gives them
        private static void OnSensorDiscovered(WinFrameRateInstanceViewModel frameRate, LhmSensorEntry entry)
        {
            switch (entry.Name)
            {
                case "Framerate":
                    AttachGraph(entry, graph => frameRate.Framerate = graph);
                    break;

                case "Framerate 1% Low":
                    AttachGraph(entry, graph => frameRate.OnePercentLow = graph);
                    break;

                case "Frametime Max":
                    AttachGraph(entry, graph => frameRate.FrametimeMax = graph);
                    break;
            }
        }

        // a graph in a fixed place; it leaves its place while the source has no value for the sensor
        private static void AttachGraph(LhmSensorEntry entry, Action<SensorGraphViewModel> setGraph)
        {
            var graph = new SensorGraphViewModel(entry.Id, entry.Name, entry.SensorType, scope: SensorGraphScope.Performance);
            PushDataPoint(graph, entry);

            entry.PropertyChanged += (s, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(LhmSensorEntry.Value): PushDataPoint(graph, entry); break;
                    case nameof(LhmSensorEntry.IsActive): setGraph(entry.IsActive ? graph : null); break;
                }
            };

            setGraph(entry.IsActive ? graph : null);
        }

        private static void PushDataPoint(SensorGraphViewModel graph, LhmSensorEntry entry)
        {
            graph.AddDataPoint(entry.Value);
        }
    }
}
