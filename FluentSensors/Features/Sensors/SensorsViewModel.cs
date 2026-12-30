using Microsoft.UI.Dispatching;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

using FluentSensors.Common.Localization;
using FluentSensors.Controls.SensorRow;
using FluentSensors.Core;
using FluentSensors.Core.StaticInfo;
using FluentSensors.Features.Widget;
using FluentSensors.Persistence.Services;
using FluentSensors.Common.Sensors;
using FluentSensors.Core.Lhm;
using FluentSensors.Features.CsvLogging;
using FluentSensors.Features.TaskbarWidget;
using FluentSensors.Features.WidgetBoard;


namespace FluentSensors.Features.Sensors
{
    public class SensorsViewModel : INotifyPropertyChanged
    {
        // === fields ===

        private TaskCompletionSource<bool> _initialLoadTcs = new TaskCompletionSource<bool>();
        public Task WaitForInitialLoadAsync() => _initialLoadTcs.Task; // MainWindow waits on this

        private readonly DispatcherQueue _dispatcherQueue;
        private bool _isAvailabilityChangeQueued; // see QueueSensorAvailabilityChanged

        // keeps OnSensorRowSelectionChanged quiet while ResyncCheckboxesForActiveProfile mirrors a saved selection
        private bool _isResyncingCheckboxes = false;

        // when the min, max and avg columns started; app start, then the last Reset Stats
        private DateTime _statsStartedUtc = DateTime.UtcNow;


        // === singleton instance ===

        private static SensorsViewModel _instance;
        public static SensorsViewModel Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = new SensorsViewModel();
                }
                return _instance;
            }
        }


        // === constructor ===

        private SensorsViewModel()
        {
            HardwareGroups = new ObservableCollection<HardwareGroupViewModel>();
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            // the first access creates the lazy LhmHardwareTreeService; since this view model is built at the splash,
            // the tree runs from app start
            var tree = LhmHardwareTreeService.Instance;

            // what the tree already found, then every later discovery
            foreach (var instance in tree.HardwareGroups)
            {
                OnHardwareInstanceDiscovered(instance);
            }
            tree.HardwareGroups.CollectionChanged += OnTreeHardwareGroupsChanged;

            // a widget may have reopened from its saved state before this view model existed
            IsWidgetOpen = WidgetWindow.GetOpenInstance(ActiveWidgetIndex) != null;
            IsTaskbarWidgetOpen = TaskbarWidgetContent.CurrentInstance != null;
            IsCsvLoggerOpen = CsvLoggerWindow.CurrentInstance != null;
            WidgetWindow.WidgetStateChanged += OnWidgetStateChanged;
            TaskbarWidgetContent.WidgetStateChanged += OnWidgetStateChanged;
            CsvLoggerWindow.LoggerStateChanged += OnWidgetStateChanged;

            // never detached; this view model lives for the whole session
            SettingsService.Instance.HardwareIconColorsChanged += RefreshGroupIconBrushes;
            WinStaticInfoService.Instance.DrivesChanged += RefreshGroupDisplayNames;
            WinStaticInfoService.Instance.NetworkAdaptersChanged += RefreshGroupDisplayNames;
        }


        // === bindable properties ===

        public ObservableCollection<HardwareGroupViewModel> HardwareGroups { get; set; }
        public bool HasHiddenSensors => HardwareGroups.Any(g => g.HasHiddenSensors);

        // the check boxes by what a sensor measures instead of by hardware; the graphs page has its own switch
        public bool UseSensorTypeColors
        {
            get => SettingsService.Instance.SensorsUseSensorTypeColors;
            set => SettingsService.Instance.SensorsUseSensorTypeColors = value;
        }

        // the profile the checkboxes reflect and persist to
        private SensorSelectionProfile _activeProfile = SensorSelectionProfile.WidgetWindow;
        public SensorSelectionProfile ActiveProfile
        {
            get => _activeProfile;
            set
            {
                if (_activeProfile == value) return;
                _activeProfile = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsWidgetProfileActive));
                OnPropertyChanged(nameof(IsCsvProfileActive));
                OnPropertyChanged(nameof(IsTaskbarProfileActive));
                OnPropertyChanged(nameof(IsPinnedAvailable));
                ResyncCheckboxesForActiveProfile();

                foreach (var row in AllRows()) row.LevelScope = LevelScope;
            }
        }

        // the y-axis the level bars of the current column follow: the one of the surface the page selects for; the
        // csv log has no graph and takes the graphs page
        public SensorGraphScope LevelScope => ActiveProfile switch
        {
            SensorSelectionProfile.Taskbar => SensorGraphScope.Taskbar,
            SensorSelectionProfile.WidgetBoard => SensorGraphScope.WidgetBoard,
            SensorSelectionProfile.Csv => SensorGraphScope.Performance,
            _ => SensorGraphScope.Widget
        };

        public bool IsWidgetProfileActive => ActiveProfile == SensorSelectionProfile.WidgetWindow;

        // the widget window (0 based) the widget profile reflects; the other profiles ignore it
        private int _activeWidgetIndex;
        public int ActiveWidgetIndex
        {
            get => _activeWidgetIndex;
            set
            {
                value = Math.Clamp(value, 0, WidgetWindow.MaxWidgetWindows - 1);
                if (_activeWidgetIndex == value) return;
                _activeWidgetIndex = value;
                OnPropertyChanged();
                OnWidgetStateChanged();
                if (IsWidgetProfileActive)
                {
                    ResyncCheckboxesForActiveProfile();
                }
            }
        }
        public bool IsCsvProfileActive => ActiveProfile == SensorSelectionProfile.Csv;
        public bool IsTaskbarProfileActive => ActiveProfile == SensorSelectionProfile.Taskbar;

        public bool IsPinnedAvailable => ActiveProfile switch
        {
            SensorSelectionProfile.WidgetWindow => WidgetWindow.GetOpenInstance(ActiveWidgetIndex) != null,
            SensorSelectionProfile.Taskbar => TaskbarWidgetContent.CurrentInstance != null && TaskbarWidgetContent.CurrentInstance.IsEmbedded,
            SensorSelectionProfile.WidgetBoard => WidgetBoardService.Instance.PinnedSensorIds.Count > 0,
            _ => false
        };

        private bool _isWidgetOpen;
        public bool IsWidgetOpen
        {
            get => _isWidgetOpen;
            private set
            {
                if (_isWidgetOpen != value)
                {
                    _isWidgetOpen = value;
                    OnPropertyChanged();
                }
            }
        }

        // the taskbar profile shows the update and close pair instead of the pin button while it is open
        private bool _isTaskbarWidgetOpen;
        public bool IsTaskbarWidgetOpen
        {
            get => _isTaskbarWidgetOpen;
            private set
            {
                if (_isTaskbarWidgetOpen != value)
                {
                    _isTaskbarWidgetOpen = value;
                    OnPropertyChanged();
                }
            }
        }

        // the logging commit button reads "Update CSV Logging" while the logger window is open
        private bool _isCsvLoggerOpen;
        public bool IsCsvLoggerOpen
        {
            get => _isCsvLoggerOpen;
            private set
            {
                if (_isCsvLoggerOpen != value)
                {
                    _isCsvLoggerOpen = value;
                    OnPropertyChanged();
                }
            }
        }

        // how long the stats have been collecting; the bottom bar
        private string _statsElapsedText = "0:00:00";
        public string StatsElapsedText
        {
            get => _statsElapsedText;
            private set
            {
                if (_statsElapsedText != value)
                {
                    _statsElapsedText = value;
                    OnPropertyChanged();
                }
            }
        }


        // === event handlers ===

        // newly discovered hardware instances, and the ones whose hardware left
        private void OnTreeHardwareGroupsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Remove)
            {
                foreach (LhmHardwareInstance instance in e.OldItems)
                {
                    OnHardwareInstanceRemoved(instance);
                }
                return;
            }

            if (e.Action != NotifyCollectionChangedAction.Add) return;

            foreach (LhmHardwareInstance instance in e.NewItems)
            {
                OnHardwareInstanceDiscovered(instance);
            }
        }

        // newly discovered sensors on a known instance
        private void OnInstanceSensorsChanged(HardwareGroupViewModel group, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add) return;

            foreach (LhmSensorEntry entry in e.NewItems)
            {
                WatchSensor(group, entry);
            }
        }

        // the row leaves while LHM has its sensor deactivated and is built new when it is back, like the group of
        // unplugged hardware
        private void WatchSensor(HardwareGroupViewModel group, LhmSensorEntry entry)
        {
            int sortOrder = group.TakeSortOrder();

            if (entry.IsActive) OnSensorDiscovered(group, entry, sortOrder);

            entry.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName != nameof(LhmSensorEntry.IsActive)) return;

                if (entry.IsActive) OnSensorDiscovered(group, entry, sortOrder);
                else OnSensorRemoved(group, entry);
            };
        }

        // a sensor LHM deactivated: its row leaves; the saved selection, hidden state and threshold stay in their
        // services
        private void OnSensorRemoved(HardwareGroupViewModel group, LhmSensorEntry entry)
        {
            // a group whose hardware left in the meantime
            if (!HardwareGroups.Contains(group)) return;

            var row = group.RemoveSensor(entry.Id);
            if (row == null) return;

            row.PropertyChanged -= OnSensorRowSelectionChanged;
            row.Cleanup();

            OnPropertyChanged(nameof(HasHiddenSensors));
            QueueSensorAvailabilityChanged();
        }

        // a change of HasHiddenSensors in one group is raised again for the aggregate of the page
        private void Group_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(HardwareGroupViewModel.HasHiddenSensors))
            {
                OnPropertyChanged(nameof(HasHiddenSensors));
            }
        }

        // the open states and IsPinnedAvailable follow the active widget, the taskbar widget and the csv logger
        private void OnWidgetStateChanged()
        {
            IsWidgetOpen = WidgetWindow.GetOpenInstance(ActiveWidgetIndex) != null;
            IsTaskbarWidgetOpen = TaskbarWidgetContent.CurrentInstance != null;
            IsCsvLoggerOpen = CsvLoggerWindow.CurrentInstance != null;
            OnPropertyChanged(nameof(IsPinnedAvailable));
        }

        // persists every real toggle on the active profile, a data write only (the action buttons open things); hidden
        // sensors are left out, their checkbox is the restore selection of the hidden sensors window
        private void OnSensorRowSelectionChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SensorRowViewModel.IsSelected)) return;
            if (_isResyncingCheckboxes) return;
            if (sender is not SensorRowViewModel row || row.IsHidden) return;

            SensorSelectionService.Instance.SetMembership(ActiveProfile, row.Id, row.IsSelected, ActiveWidgetIndex);
        }


        // === private helpers ===

        // re-resolves the group header icons after the icon colour setting or the theme moved; public, the sensors page
        // and the hidden sensors window (same groups) drive the theme side
        public void RefreshGroupIconBrushes()
        {
            foreach (var group in HardwareGroups)
            {
                group.RefreshIconBrush();
            }
        }

        // a drive or adapter that LHM reported before Windows listed it got its raw name; the lists were asked again
        private void RefreshGroupDisplayNames()
        {
            foreach (var group in HardwareGroups)
            {
                if (group.Kind != HardwareGroupKind.Storage && group.Kind != HardwareGroupKind.Network) continue;

                group.HardwareName = GetDisplayName(group.Kind, group.LhmHardwareName);
                group.IconGlyph = GetIconGlyph(group.Kind, group.LhmHardwareName);
            }
        }

        // the group goes with its hardware; the saved selection, hidden state and thresholds of its sensors stay in
        // their services, so the rows a replug builds come back as they were
        private void OnHardwareInstanceRemoved(LhmHardwareInstance instance)
        {
            var group = HardwareGroups.FirstOrDefault(g => g.Kind == instance.Kind && g.LhmHardwareName == instance.HardwareName);
            if (group == null) return;

            foreach (var row in group.Sensors.Concat(group.HiddenSensors))
            {
                row.PropertyChanged -= OnSensorRowSelectionChanged;
                row.Cleanup();
            }

            group.PropertyChanged -= Group_PropertyChanged;
            HardwareGroups.Remove(group);

            OnPropertyChanged(nameof(HasHiddenSensors));
            QueueSensorAvailabilityChanged();
        }

        // raises SensorAvailabilityChanged once per burst; a device brings its sensors together, and a window
        // re-resolves all of them at once
        private void QueueSensorAvailabilityChanged()
        {
            if (_isAvailabilityChangeQueued) return;
            _isAvailabilityChangeQueued = true;

            _dispatcherQueue.TryEnqueue(() =>
            {
                _isAvailabilityChangeQueued = false;
                SensorAvailabilityChanged?.Invoke();
            });
        }

        // the expander group of a new instance, with its sensors now and later
        private void OnHardwareInstanceDiscovered(LhmHardwareInstance instance)
        {
            var profile = HardwareGroupInfo.GetProfile(instance.Kind);

            var group = new HardwareGroupViewModel
            {
                HardwareName = GetDisplayName(instance.Kind, instance.HardwareName),
                LhmHardwareName = instance.HardwareName,
                GroupLabel = profile.Label,
                IconGlyph = GetIconGlyph(instance.Kind, instance.HardwareName),
                Kind = instance.Kind
            };
            group.PropertyChanged += Group_PropertyChanged;
            HardwareGroups.Add(group);

            foreach (var entry in instance.Sensors)
            {
                WatchSensor(group, entry);
            }
            instance.Sensors.CollectionChanged += (s, e) => OnInstanceSensorsChanged(group, e);
        }

        // display only: storage and network show the matched model or adapter description (like PerformanceViewModel),
        // which reads better than the LHM name
        private static string GetDisplayName(HardwareGroupKind kind, string lhmHardwareName)
        {
            switch (kind)
            {
                case HardwareGroupKind.Storage:
                    var drive = HardwareNameMatcher.FindBestMatch(
                        lhmHardwareName,
                        WinStaticInfoService.Instance.Drives,
                        d => d.FriendlyName);
                    return drive?.FriendlyName ?? lhmHardwareName;

                case HardwareGroupKind.Network:
                    var adapter = HardwareNameMatcher.FindBestMatch(
                        lhmHardwareName,
                        WinStaticInfoService.Instance.NetworkAdapters,
                        a => a.Name);
                    return adapter?.Description ?? lhmHardwareName;

                default:
                    return lhmHardwareName;
            }
        }

        // the category glyph; a wireless adapter gets its own, matched like GetDisplayName
        private static string GetIconGlyph(HardwareGroupKind kind, string lhmHardwareName)
        {
            if (kind != HardwareGroupKind.Network) return HardwareGroupInfo.GetProfile(kind).IconGlyph;

            var adapter = HardwareNameMatcher.FindBestMatch(
                lhmHardwareName,
                WinStaticInfoService.Instance.NetworkAdapters,
                a => a.Name);
            return HardwareGroupInfo.GetNetworkIconGlyph(adapter?.InterfaceType);
        }

        // mirrors the saved selection of the active profile onto every visible checkbox
        // hidden sensors stay off; (HideSensorsCompletely=false leaves a soft-hidden sensor in group.Sensors)
        private void ResyncCheckboxesForActiveProfile()
        {
            _isResyncingCheckboxes = true;

            foreach (var group in HardwareGroups)
            {
                foreach (var sensor in group.Sensors)
                {
                    sensor.IsSelected = !sensor.IsHidden && SensorSelectionService.Instance.IsSelected(ActiveProfile, sensor.Id, ActiveWidgetIndex);
                }
            }

            _isResyncingCheckboxes = false;
        }

        // the row of a newly discovered sensor; (it may carry state from an earlier run, hidden or selected)
        private void OnSensorDiscovered(HardwareGroupViewModel group, LhmSensorEntry entry, int sortOrder)
        {
            var persistedState = SensorStateService.Instance.GetState(entry.Id);
            bool isHidden = persistedState.IsHidden;

            // a group whose hardware left in the meantime
            if (!HardwareGroups.Contains(group)) return;

            // IsHidden, then Entry, then IsSelected: the Entry setter syncs the value unless hidden, the IsSelected
            // setter persists and needs Entry.Id
            // the checkbox seeds from the active profile selection, not from persistedState.IsSelected
            var newRow = new SensorRowViewModel
            {
                SortOrder = sortOrder,
                HardwareKind = group.Kind,
                LevelScope = LevelScope,
                IsHidden = isHidden,
                Entry = entry,
                IsSelected = !isHidden && SensorSelectionService.Instance.IsSelected(ActiveProfile, entry.Id, ActiveWidgetIndex),
            };
            newRow.PropertyChanged += OnSensorRowSelectionChanged;

            if (isHidden)
            {
                // hidden in an earlier run; registered as excluded (the skip itself is off, see
                // HardwareMonitorService.LoopAsync)
                HardwareMonitorService.Instance.AddExcludedSensor(entry.Id);
            }

            group.AddDiscoveredSensor(newRow, isHidden);
            QueueSensorAvailabilityChanged();

            // the first sensor is in; MainWindow may go on
            if (!_initialLoadTcs.Task.IsCompleted && HardwareGroups.Count > 0)
            {
                HardwareGroups[0].IsExpanded = true;
                _initialLoadTcs.SetResult(true);
            }
        }


        // === public methods ===

        // hardware left, or sensors arrived; the widget windows and the taskbar widget show the part of their saved
        // selection that exists right now
        public event Action? SensorAvailabilityChanged;

        // the live rows (visible or hidden) for saved ids, in the order of the ids; one that does not exist right now
        // is left out
        public List<SensorRowViewModel> ResolveInOrder(IReadOnlyList<string> sensorIds)
        {
            if (sensorIds == null || sensorIds.Count == 0) return new List<SensorRowViewModel>();

            var rows = new Dictionary<string, SensorRowViewModel>();
            foreach (var row in AllRows())
            {
                if (row.Id != null) rows.TryAdd(row.Id, row);
            }

            var resolved = new List<SensorRowViewModel>();
            foreach (var id in sensorIds)
            {
                if (rows.TryGetValue(id, out var row)) resolved.Add(row);
            }
            return resolved;
        }

        // the live rows for the saved selection of a surface, as that surface shows them: in the saved order, or in
        // hardware order while the widgets or the taskbar widget keep the default sensor order
        public List<SensorRowViewModel> ResolveForDisplay(SensorSelectionProfile profile, IReadOnlyList<string> sensorIds)
        {
            if (ShowsSavedOrder(profile)) return ResolveInOrder(sensorIds);

            var wanted = new HashSet<string>(sensorIds);
            return AllRows().Where(row => row.Id != null && wanted.Contains(row.Id)).ToList();
        }

        // false for the widgets and the taskbar widget on the default sensor order setting; the others keep the
        // saved order
        public static bool ShowsSavedOrder(SensorSelectionProfile profile) => profile switch
        {
            SensorSelectionProfile.WidgetWindow => SettingsService.Instance.WidgetCustomSensorOrder,
            SensorSelectionProfile.Taskbar => SettingsService.Instance.TaskbarCustomSensorOrder,
            _ => true
        };

        // every sensor id in discovery order, visible or hidden; the order a widget showed before it could be sorted
        public List<string> DiscoveryOrder() => AllRows().Select(row => row.Id).Where(id => id != null).ToList();

        private IEnumerable<SensorRowViewModel> AllRows() => HardwareGroups.SelectMany(g => g.Sensors.Concat(g.HiddenSensors));

        // the checked visible sensors in the saved order of the active profile, for a widget or the taskbar widget; in
        // hardware order where that surface keeps the default sensor order
        public List<SensorRowViewModel> CheckedSensorsInSavedOrder()
        {
            if (!ShowsSavedOrder(ActiveProfile))
            {
                return HardwareGroups.SelectMany(group => group.Sensors).Where(sensor => sensor.IsSelected).ToList();
            }

            var saved = SensorSelectionService.Instance.GetSelection(ActiveProfile, ActiveWidgetIndex);
            var rank = new Dictionary<string, int>();
            for (int i = 0; i < saved.Count; i++)
            {
                rank.TryAdd(saved[i], i);
            }

            return HardwareGroups
                .SelectMany(group => group.Sensors)
                .Where(sensor => sensor.IsSelected)
                .OrderBy(sensor => rank.TryGetValue(sensor.Id, out int index) ? index : int.MaxValue)
                .ToList();
        }

        // the name of the hardware a sensor belongs to, empty when it is not found
        public string HardwareNameOf(string sensorId)
        {
            var group = HardwareGroups.FirstOrDefault(g => g.Sensors.Concat(g.HiddenSensors).Any(row => row.Id == sensorId));
            return group?.HardwareName ?? string.Empty;
        }

        // every selected sensor, across all groups
        public void HideSelectedSensors()
        {
            foreach (var group in HardwareGroups)
            {
                group.HideSelectedSensors();
            }
        }
        // every selected hidden sensor, across all groups
        public void RestoreSelectedHiddenSensors()
        {
            foreach (var group in HardwareGroups)
            {
                group.RestoreSelectedHiddenSensors();
            }
        }

        // checks exactly the sensors pinned to the active widget, taskbar widget or widgets board, every other visible
        // one goes off
        public void SelectPinnedSensors()
        {
            HashSet<string> pinnedIds = null;

            if (ActiveProfile == SensorSelectionProfile.Taskbar)
            {
                var taskbarViewModel = TaskbarWidgetContent.CurrentViewModel;
                if (taskbarViewModel == null) return;
                pinnedIds = new HashSet<string>(taskbarViewModel.PinnedSensors.Select(s => s.SensorId));
            }
            else if (ActiveProfile == SensorSelectionProfile.WidgetWindow)
            {
                var widgetViewModel = WidgetWindow.GetOpenInstance(ActiveWidgetIndex)?.ViewModel;
                if (widgetViewModel == null) return;
                pinnedIds = new HashSet<string>(widgetViewModel.PinnedSensors.Select(s => s.SensorId));
            }
            else if (ActiveProfile == SensorSelectionProfile.WidgetBoard)
            {
                pinnedIds = new HashSet<string>(WidgetBoardService.Instance.PinnedSensorIds);
            }
            else
            {
                return;
            }

            foreach (var group in HardwareGroups)
            {
                foreach (var sensor in group.Sensors)
                {
                    // a sensor hidden after pinning lingers in PinnedSensors; never selected back
                    sensor.IsSelected = !sensor.IsHidden && pinnedIds.Contains(sensor.Id);
                }
            }
        }

        // clears the main list; hidden sensors keep the selection of their own window
        public void DeselectAllSensors()
        {
            foreach (var group in HardwareGroups)
            {
                foreach (var sensor in group.Sensors)
                {
                    sensor.IsSelected = false;
                }
            }
        }

        // the elapsed readout from zero, with Reset Stats
        public void RestartStatsElapsed()
        {
            _statsStartedUtc = DateTime.UtcNow;
            RefreshStatsElapsed();
        }

        // formatted like the start page uptime, 2:14:37 or 1d 2:14:37; called more often than once a second (see
        // SensorsPage.StatsElapsedTimerInterval), the property only moves with the shown second
        public void RefreshStatsElapsed()
        {
            TimeSpan elapsed = DateTime.UtcNow - _statsStartedUtc;

            string clock = $"{elapsed.Hours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
            StatsElapsedText = elapsed.Days > 0 ? AppStrings.Format("Start_UptimeDays", elapsed.Days, clock) : clock;
        }


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
