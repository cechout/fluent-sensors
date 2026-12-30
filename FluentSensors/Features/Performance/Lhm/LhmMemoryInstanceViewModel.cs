using System.Collections.Generic;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

using FluentSensors.Common.Localization;
using FluentSensors.Controls.SensorBar;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Core.StaticInfo;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.Performance.Lhm
{
    // one memory group:
    // in practice the single "Total Memory" of LHM (more would be NUMA), with the separate "Virtual Memory" group
    // and the module groups (one per DIMM that answers on the bus) folded in, one RAM view; a data holder,
    // LhmMemoryPerformanceViewModel parses its sensors
    public class LhmMemoryInstanceViewModel : INotifyPropertyChanged
    {
        // === constructor ===

        public LhmMemoryInstanceViewModel(string hardwareName)
        {
            HardwareName = hardwareName;

            ModuleTemperatureOptions = new ObservableCollection<SensorSwitchCandidate>();
            ModuleTemperatures = new ObservableCollection<SensorGraphViewModel>();
            MemoryModules = WinStaticInfoService.Instance.Memory.Modules
                .Select(module => new LhmMemoryModuleViewModel(module))
                .ToList();
        }


        // === bindable properties ===

        public string HardwareName { get; }

        private SensorGraphViewModel _used;
        public SensorGraphViewModel Used
        {
            get => _used;
            set { _used = value; OnPropertyChanged(); }
        }

        private SensorGraphViewModel _available;
        public SensorGraphViewModel Available
        {
            get => _available;
            set { _available = value; OnPropertyChanged(); }
        }

        // --- composition ---
        // the memory as the Task Manager splits it (WinMemorySensorSource); one bar, in use filled, modified and standby
        // marked by their lines, free the empty rest

        private SensorGraphViewModel _inUse, _modified, _standby, _free;
        public SensorGraphViewModel InUse { get => _inUse; set { _inUse = value; OnCompositionChanged(); } }
        public SensorGraphViewModel Modified { get => _modified; set { _modified = value; OnCompositionChanged(); } }
        public SensorGraphViewModel Standby { get => _standby; set { _standby = value; OnCompositionChanged(); } }
        public SensorGraphViewModel Free { get => _free; set { _free = value; OnCompositionChanged(); } }

        public IReadOnlyList<CompositionSegment> CompositionSegments => _inUse == null
            ? Array.Empty<CompositionSegment>()
            : new[]
            {
                new CompositionSegment(_inUse.SensorName, _inUse, IsFilled: true),
                new CompositionSegment(_modified?.SensorName ?? "Modified", _modified, IsFilled: false),
                new CompositionSegment(_standby?.SensorName ?? "Standby", _standby, IsFilled: false),
                new CompositionSegment(_free?.SensorName ?? "Free", _free, IsFilled: false, HasLine: false)
            };
        public bool HasComposition => _inUse != null;

        private void OnCompositionChanged()
        {
            OnPropertyChanged(nameof(CompositionSegments));
            OnPropertyChanged(nameof(HasComposition));
        }

        // Used + Available rounded up to 4 GB, a readable total instead of "31.7"; the graphs end there too (SensorScales)
        private double _roundedTotalMemory;
        public double RoundedTotalMemory
        {
            get => _roundedTotalMemory;
            set { _roundedTotalMemory = value; OnPropertyChanged(); }
        }

        private SensorGraphViewModel _virtualMemoryUsed;
        public SensorGraphViewModel VirtualMemoryUsed
        {
            get => _virtualMemoryUsed;
            set { _virtualMemoryUsed = value; OnPropertyChanged(); }
        }

        // Used + Available of virtual memory, unrounded; the graph y-max
        private double _virtualMemoryTotal;
        public double VirtualMemoryTotal
        {
            get => _virtualMemoryTotal;
            set { _virtualMemoryTotal = value; OnPropertyChanged(); }
        }


        // the temperature of one module; a switch once several report one
        // persisted under a fixed name, since HardwareName depends on which LHM group came first
        private SensorGraphViewModel _moduleTemperature;
        public SensorGraphViewModel ModuleTemperature
        {
            get => _moduleTemperature;
            set
            {
                if (_moduleTemperature == value) return;
                _moduleTemperature = value;
                OnPropertyChanged();
                if (value != null) SensorSwitchStateService.Instance.SetSelectedSensorId(SwitchStateName, "ModuleTemperature", value.SensorId);
            }
        }
        public ObservableCollection<SensorSwitchCandidate> ModuleTemperatureOptions { get; }

        internal const string SwitchStateName = "Total Memory";

        internal void SetModuleTemperatureWithoutPersisting(SensorGraphViewModel value)
        {
            _moduleTemperature = value;
            OnPropertyChanged(nameof(ModuleTemperature));
            OnPropertyChanged(nameof(HasModuleTemperature));
        }

        // the third graph and its tile only take room once a module reports a temperature; many do not (DDR4 without a
        // sensor, soldered memory, no PawnIO)
        public bool HasModuleTemperature => _moduleTemperature != null;

        // every module temperature, one graph each in the extended view
        public ObservableCollection<SensorGraphViewModel> ModuleTemperatures { get; }

        // --- overall and extended ---

        private bool _isShowingExtended;
        public bool IsShowingExtended
        {
            get => _isShowingExtended;
            set
            {
                if (_isShowingExtended == value) return;
                _isShowingExtended = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ExtendedOpacity));
                OnPropertyChanged(nameof(ExtendedIsHitTestVisible));
            }
        }

        // --- workaround: SensorGraphControl permanently blank after Collapsed + Unload/Reload ---
        // problem and fix: see GpuDetailView.SetLayoutActive; the Overall/Extended switch hides by Opacity and
        // IsHitTestVisible too
        public double ExtendedOpacity => IsShowingExtended ? 1 : 0;
        public bool ExtendedIsHitTestVisible => IsShowingExtended;


        // === static info properties ===

        // static info; one RAM instance, so WinStaticInfoService.Instance.Memory directly without
        // HardwareNameMatcher, and it never changes
        public string MemoryTotalSlotsText => WinStaticInfoService.Instance.Memory.TotalSlots.ToString();
        public string MemoryMaxCapacityText => WinStaticInfoService.Instance.Memory.MaxCapacityBytes > 0
            ? HardwareInfoFormatter.FormatBytesAsGb(WinStaticInfoService.Instance.Memory.MaxCapacityBytes)
            : "-";
        // the installed memory against what the board takes at most, a bar of the info panel
        public FactBar MemoryCapacityBar
        {
            get
            {
                var memory = WinStaticInfoService.Instance.Memory;
                ulong installed = (ulong)memory.Modules.Sum(m => (double)m.CapacityBytes);
                return new FactBar(
                    Title: AppTerms.Get("Memory_MaxCapacity"),
                    ValueText: MemoryMaxCapacityText,
                    Value: installed,
                    Maximum: memory.MaxCapacityBytes,
                    ReferenceText: installed > 0 ? AppStrings.Format("SensorBar_Installed", HardwareInfoFormatter.FormatBytesAsGb(installed)) : "",
                    SensorType: "Data");
            }
        }
        public string MemoryErrorCorrectionText => HardwareInfoFormatter.FormatErrorCorrection(WinStaticInfoService.Instance.Memory.ErrorCorrection);

        // one card per module Windows lists; the SPD facts of each are filled by LhmMemoryPerformanceViewModel
        public IReadOnlyList<LhmMemoryModuleViewModel> MemoryModules { get; }

        // the performance page name, RoundedTotalMemory and the SmbiosMemoryType of the first module; HardwareName
        // until both exist (and the raw LHM name everywhere else)
        public string PerformanceDisplayName
        {
            get
            {
                if (RoundedTotalMemory <= 0) return HardwareName;

                string sizeText = $"{RoundedTotalMemory:0} GB";
                var modules = MemoryModules;
                if (modules == null || modules.Count == 0) return sizeText;

                string typeText = HardwareInfoFormatter.FormatMemoryType(modules[0].Info.SmbiosMemoryType);
                return $"{sizeText} {typeText}";
            }
        }


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
