using Microsoft.UI.Dispatching;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using FluentSensors.Common.Sensors;

namespace FluentSensors.Core.Lhm
{
    // the hardware tree:
    // the one HardwareDataUpdated subscriber, a live tree (hardware instance, its sensors) that every page
    // reads instead of the payload
    // discovery, grouping and live values only; thresholds, statistics, sorting, graphs and hiding belong to the pages
    // an instance leaves again when its hardware does (unplugged, a network adapter down) and is built new when it
    // comes back; a single sensor LHM deactivates stays and only turns inactive
    public class LhmHardwareTreeService
    {
        // === fields ===

        private readonly DispatcherQueue _dispatcherQueue;


        // === singleton instance ===

        // lazy like PerformanceViewModel; the eager SensorsViewModel creates it at the splash anyway
        private static LhmHardwareTreeService _instance;
        public static LhmHardwareTreeService Instance => _instance ??= new LhmHardwareTreeService();


        // === constructor ===

        private LhmHardwareTreeService()
        {
            HardwareGroups = new ObservableCollection<LhmHardwareInstance>();

            // the creating thread; HardwareDataUpdated fires on the polling thread, so every mutation comes back here
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            HardwareMonitorService.Instance.HardwareDataUpdated += OnHardwareDataUpdated;
            HardwareMonitorService.Instance.HardwareRemoved += OnHardwareRemoved;
            HardwareMonitorService.Instance.SensorsRemoved += OnSensorsRemoved;
        }


        // === bindable properties ===

        public ObservableCollection<LhmHardwareInstance> HardwareGroups { get; }


        // === event handlers ===

        // mirrors one payload into the tree on the UI thread: new hardware and sensors are added, known sensors take
        // name, value and active state
        private void OnHardwareDataUpdated(List<SensorData> payload)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                foreach (var data in payload)
                {
                    var instance = HardwareGroups.FirstOrDefault(g => g.HardwareName == data.HardwareName);
                    if (instance == null)
                    {
                        instance = new LhmHardwareInstance(data.HardwareName, HardwareGroupInfo.GetKind(data.HardwareType, data.IsIntegratedGpu));
                        HardwareGroups.Add(instance);
                    }

                    var entry = instance.Sensors.FirstOrDefault(s => s.Id == data.Id);
                    if (entry == null)
                    {
                        // the value before the add, so a CollectionChanged consumer never sees the default 0
                        entry = new LhmSensorEntry(data.Id, data.Name, data.SensorType);
                        entry.Value = data.Value;
                        instance.Sensors.Add(entry);
                    }
                    else
                    {
                        entry.Name = data.Name;
                        entry.IsActive = true;
                        entry.Value = data.Value;
                    }
                }
            });
        }

        // sensors LHM deactivated: queued behind the payload they came with, like OnHardwareRemoved;
        // the entry stays, see LhmSensorEntry.IsActive
        private void OnSensorsRemoved(List<string> sensorIds)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                foreach (string sensorId in sensorIds)
                {
                    foreach (var instance in HardwareGroups)
                    {
                        var entry = instance.Sensors.FirstOrDefault(s => s.Id == sensorId);
                        if (entry == null) continue;

                        entry.IsActive = false;
                        break;
                    }
                }
            });
        }

        // hardware that left: its instance is removed, queued behind the payload it came with, so the order of the
        // polling thread holds on the UI thread
        private void OnHardwareRemoved(List<string> hardwareNames)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                foreach (string hardwareName in hardwareNames)
                {
                    var instance = HardwareGroups.FirstOrDefault(g => g.HardwareName == hardwareName);
                    if (instance != null) HardwareGroups.Remove(instance);
                }
            });
        }
    }
}
