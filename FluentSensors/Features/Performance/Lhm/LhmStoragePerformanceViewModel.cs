using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Core.Lhm;
using FluentSensors.Core.StaticInfo;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.Performance.Lhm
{
    // storage discovery:
    // one LhmStorageInstanceViewModel per drive in LhmHardwareTreeService, every raw LHM sensor parsed into its
    // property; the instance stays a data holder
    public class LhmStoragePerformanceViewModel
    {
        // the sensors that got a fixed graph through AttachGraph
        private readonly HashSet<string> _attachedSensorIds = new();


        // === constructor ===

        public LhmStoragePerformanceViewModel()
        {
            Drives = new ObservableCollection<LhmStorageInstanceViewModel>();

            var tree = LhmHardwareTreeService.Instance;

            foreach (var instance in tree.HardwareGroups)
            {
                if (instance.Kind == HardwareGroupKind.Storage) AttachToInstance(instance);
            }
            tree.HardwareGroups.CollectionChanged += OnTreeHardwareGroupsChanged;
        }


        // === bindable properties ===

        public ObservableCollection<LhmStorageInstanceViewModel> Drives { get; }


        // === event handlers ===

        private void OnTreeHardwareGroupsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Remove)
            {
                foreach (LhmHardwareInstance instance in e.OldItems)
                {
                    if (instance.Kind == HardwareGroupKind.Storage) DetachFromInstance(instance);
                }
                return;
            }

            if (e.Action != NotifyCollectionChangedAction.Add) return;

            foreach (LhmHardwareInstance instance in e.NewItems)
            {
                if (instance.Kind == HardwareGroupKind.Storage) AttachToInstance(instance);
            }
        }


        // === private helpers ===

        // the view model of new hardware: its sensors placed now, the later ones as they arrive
        private void AttachToInstance(LhmHardwareInstance instance)
        {
            var drive = new LhmStorageInstanceViewModel(instance.HardwareName);
            Drives.Add(drive);

            foreach (var entry in instance.Sensors)
            {
                OnSensorDiscovered(drive, entry);
            }
            ApplyCategoryFallbacks(drive);
            instance.Sensors.CollectionChanged += (s, e) => OnInstanceSensorsChanged(drive, e);
        }

        // the hardware left; the drive leaves the page, a replug builds a new one
        private void DetachFromInstance(LhmHardwareInstance instance)
        {
            var drive = Drives.FirstOrDefault(item => item.HardwareName == instance.HardwareName);
            if (drive == null) return;

            Drives.Remove(drive);
            drive.Detach();
        }

        // once after the first sensor batch, per category:
        // - without a saved choice the IsDefault candidate beats discovery order
        // - with nothing active, the first candidate is taken
        private static void ApplyCategoryFallbacks(LhmStorageInstanceViewModel drive)
        {
            ActivateDefault(drive.HardwareName, "TotalActivity", drive.TotalActivityOptions, () => drive.TotalActivity, drive.SetTotalActivityWithoutPersisting);
            ActivateDefault(drive.HardwareName, "Read", drive.ReadRateOptions, () => drive.ReadRate, drive.SetReadRateWithoutPersisting);
            ActivateDefault(drive.HardwareName, "Write", drive.WriteRateOptions, () => drive.WriteRate, drive.SetWriteRateWithoutPersisting);
            ActivateDefault(drive.HardwareName, "UsedSpace", drive.UsedSpaceOptions, () => drive.UsedSpace, drive.SetUsedSpaceWithoutPersisting);
        }

        // the start graph of one category, see ApplyCategoryFallbacks
        private static void ActivateDefault(
            string hardwareName, string category, ObservableCollection<SensorSwitchCandidate> options,
            Func<SensorGraphViewModel> getActive, Action<SensorGraphViewModel> setActiveWithoutPersisting)
        {
            if (options.Count == 0) return;

            if (SensorSwitchStateService.Instance.GetSelectedSensorId(hardwareName, category) == null)
            {
                var flaggedDefault = options.FirstOrDefault(c => c.IsDefault);
                if (flaggedDefault != null)
                {
                    var active = getActive();
                    bool activeIsAlreadyDefault = active != null && options.Any(c => c.SensorId == active.SensorId && c.IsDefault);
                    if (!activeIsAlreadyDefault)
                    {
                        setActiveWithoutPersisting(flaggedDefault.Resolve());
                        return;
                    }
                }
            }

            if (getActive() == null) setActiveWithoutPersisting(options[0].Resolve());
        }

        private void OnInstanceSensorsChanged(LhmStorageInstanceViewModel drive, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add) return;

            foreach (LhmSensorEntry entry in e.NewItems)
            {
                OnSensorDiscovered(drive, entry);
            }
        }

        // places one sensor of the drive on its tab by its name, as one of:
        // - a candidate of a switchable slot
        // - a graph of the extended view
        // - the total that scales the space candidates
        // - a fact of the info panel
        private void OnSensorDiscovered(LhmStorageInstanceViewModel drive, LhmSensorEntry entry)
        {
            switch (entry.Name)
            {
                case "Total Activity":
                    RegisterCategoryCandidate(drive, "TotalActivity", entry,
                        d => d.TotalActivity, (d, v) => d.SetTotalActivityWithoutPersisting(v), drive.TotalActivityOptions, isDefault: true);
                    AttachGraph(entry, graph => drive.ExtendedTotalActivity = graph);
                    break;

                // not charted; the free space fact of the info panel
                case "Free Space":
                    drive.FreeSpace = entry.Value;
                    entry.PropertyChanged += (s, e) =>
                    {
                        if (e.PropertyName == nameof(LhmSensorEntry.Value)) drive.FreeSpace = entry.Value;
                    };
                    break;

                case "Total Space":
                    drive.TotalSpace = entry.Value;
                    entry.PropertyChanged += (s, e) => OnTotalSpaceChanged(drive, entry, e);
                    break;

                case "Write Rate":
                    RegisterCategoryCandidate(drive, "Write", entry,
                        d => d.WriteRate, (d, v) => d.SetWriteRateWithoutPersisting(v), drive.WriteRateOptions, isDefault: true);
                    break;

                case "Write Activity":
                    RegisterCategoryCandidate(drive, "Write", entry,
                        d => d.WriteRate, (d, v) => d.SetWriteRateWithoutPersisting(v), drive.WriteRateOptions, yMaxOverride: () => 100);
                    break;

                case "Read Rate":
                    RegisterCategoryCandidate(drive, "Read", entry,
                        d => d.ReadRate, (d, v) => d.SetReadRateWithoutPersisting(v), drive.ReadRateOptions, isDefault: true);
                    break;

                case "Read Activity":
                    RegisterCategoryCandidate(drive, "Read", entry,
                        d => d.ReadRate, (d, v) => d.SetReadRateWithoutPersisting(v), drive.ReadRateOptions, yMaxOverride: () => 100);
                    break;

                // the LHM percentage (Load) and the bytes of the Windows source (Data), one switch; the percentage is
                // named by its unit there, the bytes carry it in their name already; the bytes are the default, so the
                // bar reads "412 GB" against its total, and the percentage stands in while their engine switch is off
                // a bar on top of the overview and of the space group of the extended view, see SensorBarControl
                case "Used Space":
                case "Used Space (Bytes)":
                    bool isPercent = entry.SensorType == "Load";
                    Func<double?> usedSpaceYMax = isPercent ? () => 100 : () => drive.TotalSpace > 0 ? drive.TotalSpace : (double?)null;
                    string usedSpaceName = isPercent ? $"{entry.Name} ({SensorUnitFormatter.GetUnit(entry.SensorType)})" : entry.Name;

                    RegisterCategoryCandidate(drive, "UsedSpace", entry,
                        d => d.UsedSpace, (d, v) => d.SetUsedSpaceWithoutPersisting(v), drive.UsedSpaceOptions,
                        isDefault: !isPercent,
                        yMaxOverride: usedSpaceYMax,
                        isYMaxComputed: !isPercent,
                        displayName: usedSpaceName,
                        followsActiveState: true);
                    break;

                case "Data Read":
                    AttachGraph(entry, graph => drive.DataRead = graph);
                    break;

                case "Data Written":
                    AttachGraph(entry, graph => drive.DataWritten = graph);
                    break;

                // fixed for the life of the drive, so facts of the info panel and never a graph
                case "Warning Temperature":
                case "Critical Temperature":
                    AttachFact(drive, entry);
                    break;
            }
        }

        // a fixed reading as a fact of the info panel, guarded against a rerun like RegisterCategoryCandidate; the
        // label is the LHM sensor name
        private static void AttachFact(LhmStorageInstanceViewModel drive, LhmSensorEntry entry)
        {
            if (drive.TemperatureLimitFacts.Any(f => f.Name == entry.Name)) return;

            var fact = new HardwareFact(entry.Name, SensorUnitFormatter.Format(entry.Value, entry.SensorType));
            drive.AddTemperatureLimitFact(fact);

            entry.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName != nameof(LhmSensorEntry.Value)) return;
                fact.ValueText = SensorUnitFormatter.Format(entry.Value, entry.SensorType);
            };
        }

        // adds a candidate, active when nothing is yet and it is the saved choice (or none was saved, first found;
        // ApplyCategoryFallbacks corrects to the flagged default)
        // guarded, since OnSensorDiscovered can rerun for a registered sensor (instance.Sensors.CollectionChanged),
        // which must not add a second candidate
        private void RegisterCategoryCandidate(
            LhmStorageInstanceViewModel drive,
            string category,
            LhmSensorEntry entry,
            Func<LhmStorageInstanceViewModel, SensorGraphViewModel> getActive,
            Action<LhmStorageInstanceViewModel, SensorGraphViewModel> setActiveWithoutPersisting,
            ObservableCollection<SensorSwitchCandidate> options,
            bool isDefault = false,
            Func<double?> yMaxOverride = null,
            bool isYMaxComputed = false,
            string displayName = null,
            bool followsActiveState = false)
        {
            if (options.Any(c => c.SensorId == entry.Id)) return;

            SensorGraphViewModel cached = null;
            SensorGraphViewModel Resolve()
            {
                if (cached != null) return cached;
                cached = new SensorGraphViewModel(entry.Id, entry.Name, entry.SensorType, scope: SensorGraphScope.Performance);
                PushDataPoint(cached, entry);
                entry.PropertyChanged += (s, e) => OnEntryValueChanged(cached, entry, e);
                return cached;
            }

            var candidate = new SensorSwitchCandidate(entry.Id, displayName ?? entry.Name, Resolve, isDefault, yMaxOverride, isYMaxComputed);
            if (entry.IsActive || !followsActiveState) options.Add(candidate);

            // a Windows sensor leaves the switch while its engine switch is off, and the slot falls back to what is left
            if (followsActiveState)
            {
                entry.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != nameof(LhmSensorEntry.IsActive)) return;

                    if (entry.IsActive)
                    {
                        if (!options.Contains(candidate)) options.Add(candidate);
                        if (getActive(drive) == null || IsPreferred()) setActiveWithoutPersisting(drive, Resolve());
                        return;
                    }

                    options.Remove(candidate);
                    if (getActive(drive)?.SensorId == entry.Id)
                    {
                        setActiveWithoutPersisting(drive, options.FirstOrDefault()?.Resolve());
                    }
                };

                if (!entry.IsActive) return;
            }

            // resolved, one more alternative; unless it is the one picked, or the default found after a stand in
            if (getActive(drive) != null && !IsPreferred()) return;

            string persistedId = SensorSwitchStateService.Instance.GetSelectedSensorId(drive.HardwareName, category);
            if (persistedId == entry.Id || persistedId == null)
            {
                setActiveWithoutPersisting(drive, Resolve());
            }

            // the user picked this one, or picked nothing and it is the default
            bool IsPreferred()
            {
                if (getActive(drive)?.SensorId == entry.Id) return false;
                string picked = SensorSwitchStateService.Instance.GetSelectedSensorId(drive.HardwareName, category);
                return picked == entry.Id || (picked == null && isDefault);
            }
        }

        // a graph in a fixed place; it leaves its place while the sensor is inactive (a Windows sensor whose switch
        // is off) and takes it again when the sensor is back
        // guarded by the sensor id; OnSensorDiscovered can rerun for a known sensor
        private void AttachGraph(LhmSensorEntry entry, Action<SensorGraphViewModel> setGraph)
        {
            if (!_attachedSensorIds.Add(entry.Id)) return;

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

        private static void OnEntryValueChanged(SensorGraphViewModel graph, LhmSensorEntry entry, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(LhmSensorEntry.Value)) return;
            PushDataPoint(graph, entry);
        }

        private static void OnTotalSpaceChanged(LhmStorageInstanceViewModel drive, LhmSensorEntry entry, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(LhmSensorEntry.Value)) return;
            drive.TotalSpace = entry.Value;
        }

        private static void PushDataPoint(SensorGraphViewModel graph, LhmSensorEntry entry)
        {
            graph.AddDataPoint(entry.Value);
        }
    }
}
