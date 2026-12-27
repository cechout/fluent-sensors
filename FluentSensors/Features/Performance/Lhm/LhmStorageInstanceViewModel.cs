using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

using FluentSensors.Common.Localization;
using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorBar;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Core.StaticInfo;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.Performance.Lhm
{
    // one drive:
    // a data holder, LhmStoragePerformanceViewModel parses its sensors
    public class LhmStorageInstanceViewModel : INotifyPropertyChanged
    {
        // === fields ===

        // best-effort match against the WMI drives (see HardwareNameMatcher); null without a match
        private WinStorageDriveInfo _staticInfo;


        // === constructor ===

        public LhmStorageInstanceViewModel(string hardwareName)
        {
            HardwareName = hardwareName;

            _staticInfo = MatchStaticInfo();

            // subscribed until Detach
            WinStaticInfoService.Instance.DrivesChanged += OnStaticInfoChanged;

            TotalActivityOptions = new ObservableCollection<SensorSwitchCandidate>();
            ReadRateOptions = new ObservableCollection<SensorSwitchCandidate>();
            WriteRateOptions = new ObservableCollection<SensorSwitchCandidate>();
            UsedSpaceOptions = new ObservableCollection<SensorSwitchCandidate>();
            TemperatureLimitFacts = new ObservableCollection<HardwareFact>();
        }


        // === bindable properties ===

        public string HardwareName { get; }

        // --- overview categories ---
        // the switchable graphs of the overview; the public setter persists the choice, SetXWithoutPersisting is for
        // the default or restored graph (UsedSpace of the extended view alike)

        private SensorGraphViewModel _totalActivity;
        public SensorGraphViewModel TotalActivity
        {
            get => _totalActivity;
            set
            {
                if (_totalActivity == value) return;
                _totalActivity = value;
                OnPropertyChanged();
                if (value != null) SensorSwitchStateService.Instance.SetSelectedSensorId(HardwareName, "TotalActivity", value.SensorId);
            }
        }
        public ObservableCollection<SensorSwitchCandidate> TotalActivityOptions { get; }

        internal void SetTotalActivityWithoutPersisting(SensorGraphViewModel value)
        {
            _totalActivity = value;
            OnPropertyChanged(nameof(TotalActivity));
        }

        // not charted; the y-max of the used space in bytes and the end of its bar, the reported total
        private double _totalSpace;
        public double TotalSpace
        {
            get => _totalSpace;
            set
            {
                _totalSpace = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(UsedSpaceMaximum));
                OnPropertyChanged(nameof(UsedSpaceReferenceText));
            }
        }

        // not charted; the reference under the used space bar
        private double? _freeSpace;
        public double? FreeSpace
        {
            get => _freeSpace;
            set
            {
                _freeSpace = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(UsedSpaceReferenceText));
            }
        }

        // --- used space bar ---

        // the end of the bar in the unit of the shown sensor: 100 for the percentage, the total for the bytes
        public double UsedSpaceMaximum => UsedSpace?.SensorType == "Load" ? 100 : TotalSpace;

        // "412 GB free of 1.86 TB"; the total alone while the free space is missing, empty without either
        public string UsedSpaceReferenceText
        {
            get
            {
                if (TotalSpace <= 0) return "";
                string total = SensorUnitFormatter.Format(TotalSpace, "Data");
                return FreeSpace.HasValue
                    ? AppStrings.Format("SensorBar_FreeOfTotal", SensorUnitFormatter.Format(FreeSpace.Value, "Data"), total)
                    : AppStrings.Format("SensorBar_OfTotal", total);
            }
        }

        private SensorGraphViewModel _writeRate;
        public SensorGraphViewModel WriteRate
        {
            get => _writeRate;
            set
            {
                if (_writeRate == value) return;
                _writeRate = value;
                OnPropertyChanged();
                if (value != null) SensorSwitchStateService.Instance.SetSelectedSensorId(HardwareName, "Write", value.SensorId);
            }
        }
        public ObservableCollection<SensorSwitchCandidate> WriteRateOptions { get; }

        internal void SetWriteRateWithoutPersisting(SensorGraphViewModel value)
        {
            _writeRate = value;
            OnPropertyChanged(nameof(WriteRate));
        }

        private SensorGraphViewModel _readRate;
        public SensorGraphViewModel ReadRate
        {
            get => _readRate;
            set
            {
                if (_readRate == value) return;
                _readRate = value;
                OnPropertyChanged();
                if (value != null) SensorSwitchStateService.Instance.SetSelectedSensorId(HardwareName, "Read", value.SensorId);
            }
        }
        public ObservableCollection<SensorSwitchCandidate> ReadRateOptions { get; }

        internal void SetReadRateWithoutPersisting(SensorGraphViewModel value)
        {
            _readRate = value;
            OnPropertyChanged(nameof(ReadRate));
        }

        // --- extended view ---
        // the second view of the tab, see StorageDetailView

        // the plain Total Activity, the overview slot without its switch
        private SensorGraphViewModel _extendedTotalActivity;
        public SensorGraphViewModel ExtendedTotalActivity
        {
            get => _extendedTotalActivity;
            set { _extendedTotalActivity = value; OnPropertyChanged(); }
        }

        // the used space in percent (LHM) or in bytes (the Windows source, while its switch is on)
        private SensorGraphViewModel _usedSpace;
        public SensorGraphViewModel UsedSpace
        {
            get => _usedSpace;
            set
            {
                if (_usedSpace == value) return;
                _usedSpace = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(UsedSpaceMaximum));
                if (value != null) SensorSwitchStateService.Instance.SetSelectedSensorId(HardwareName, "UsedSpace", value.SensorId);
            }
        }
        public ObservableCollection<SensorSwitchCandidate> UsedSpaceOptions { get; }

        internal void SetUsedSpaceWithoutPersisting(SensorGraphViewModel value)
        {
            _usedSpace = value;
            OnPropertyChanged(nameof(UsedSpace));
            OnPropertyChanged(nameof(UsedSpaceMaximum));
        }

        // the cumulative totals, where the drive reports them
        private SensorGraphViewModel _dataRead;
        public SensorGraphViewModel DataRead
        {
            get => _dataRead;
            set { _dataRead = value; OnPropertyChanged(); DataBarsMaximum.Track(0, value); }
        }

        private SensorGraphViewModel _dataWritten;
        public SensorGraphViewModel DataWritten
        {
            get => _dataWritten;
            set { _dataWritten = value; OnPropertyChanged(); DataBarsMaximum.Track(1, value); }
        }

        // the one end of the read and written bars of the extended view
        public SharedBarMaximum DataBarsMaximum { get; } = new(2);

        private bool _isShowingExtended;
        public bool IsShowingExtended
        {
            get => _isShowingExtended;
            set
            {
                if (_isShowingExtended != value)
                {
                    _isShowingExtended = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ExtendedOpacity));
                    OnPropertyChanged(nameof(ExtendedIsHitTestVisible));
                }
            }
        }

        // --- workaround: SensorGraphControl permanently blank after Collapsed + Unload/Reload ---
        // problem and fix: see GpuDetailView.SetLayoutActive; the Overall/Extended switch hides by Opacity and
        // IsHitTestVisible too
        public double ExtendedOpacity => IsShowingExtended ? 1 : 0;
        public bool ExtendedIsHitTestVisible => IsShowingExtended;


        // === static info text properties ===

        // static info from the matched WinStorageDriveInfo
        public string StorageFriendlyNameText => _staticInfo?.FriendlyName ?? "-";
        public string StorageSerialNumberText => _staticInfo?.SerialNumber ?? "-";
        public string StorageFirmwareRevisionText => _staticInfo?.FirmwareRevision ?? "-";
        public string StorageBusTypeText => _staticInfo?.BusType ?? "-";
        public string StorageSizeText => _staticInfo != null ? HardwareInfoFormatter.FormatBytesAsGb(_staticInfo.SizeBytes) : "-";
        public string StoragePnpDeviceIdText => _staticInfo?.PnpDeviceId ?? "-";
        public string StorageManufactureDateText => !string.IsNullOrEmpty(_staticInfo?.ManufactureDate) ? _staticInfo.ManufactureDate : "-";
        public string StorageMediaTypeText => HardwareInfoFormatter.FormatMediaType(_staticInfo?.MediaType, _staticInfo?.SpindleSpeedRpm);
        public string StorageHealthText => HardwareInfoFormatter.FormatHealthStatus(_staticInfo?.HealthStatus);
        public string StoragePartitionStyleText => HardwareInfoFormatter.FormatPartitionStyle(_staticInfo?.PartitionStyle);
        public string StoragePartitionCountText => HardwareInfoFormatter.FormatCount(_staticInfo?.PartitionCount);
        public string StorageDiskRoleText => _staticInfo != null ? HardwareInfoFormatter.FormatDiskRole(_staticInfo.IsBootDisk, _staticInfo.IsSystemDisk) : "-";
        // one bar per volume with a drive letter, how full it is
        public IReadOnlyList<FactBar> VolumeBars => (_staticInfo?.Volumes ?? new List<WinVolumeInfo>())
            .Select(v => new FactBar(
                Title: v.FileSystem.Length > 0 ? $"{v.Letter} ({v.FileSystem})" : v.Letter,
                ValueText: AppStrings.Format("SensorBar_FreeOfTotal",
                    HardwareInfoFormatter.FormatBytesAsGb(v.FreeBytes), HardwareInfoFormatter.FormatBytesAsGb(v.SizeBytes)),
                Value: v.SizeBytes - v.FreeBytes,
                Maximum: v.SizeBytes,
                SensorType: "Level"))
            .ToList();
        public bool HasVolumes => _staticInfo?.Volumes?.Count > 0;

        // the PCI Express link of the controller; the section only shows for a drive that has one to read
        public bool HasPciLink => _staticInfo?.PciLink != null;
        public string StoragePciLinkText => HardwareInfoFormatter.FormatPciLinkPair(_staticInfo?.PciLink);
        public FactBar? StoragePciLinkBar => HardwareInfoFormatter.PciLinkBar(_staticInfo?.PciLink, AppTerms.Get("Info_PciLinkCurrentMax"));

        // the limits the drive stores for itself (warning and critical temperature), LHM sensors read as facts; their
        // section only shows once one arrived
        public ObservableCollection<HardwareFact> TemperatureLimitFacts { get; }
        public bool HasTemperatureLimitFacts => TemperatureLimitFacts.Count > 0;

        internal void AddTemperatureLimitFact(HardwareFact fact)
        {
            TemperatureLimitFacts.Add(fact);
            OnPropertyChanged(nameof(HasTemperatureLimitFacts));
        }

        // the performance page name, the model over the raw LHM name; HardwareName stays raw everywhere else
        public string PerformanceDisplayName => _staticInfo?.FriendlyName ?? HardwareName;

        // through HardwareInfoFormatter, "-" per field Windows did not report
        public string StorageTemperatureText => HardwareInfoFormatter.FormatCelsius(_staticInfo?.TemperatureCelsius);
        public string StorageTemperatureMaxText => HardwareInfoFormatter.FormatCelsius(_staticInfo?.TemperatureMaxCelsius);
        public string StorageWearText => HardwareInfoFormatter.FormatPercent(_staticInfo?.WearPercent);
        public string StoragePowerOnHoursText => HardwareInfoFormatter.FormatHours(_staticInfo?.PowerOnHours);
        public string StorageReadErrorsText => HardwareInfoFormatter.FormatErrorCounts(_staticInfo?.ReadErrorsTotal, _staticInfo?.ReadErrorsCorrected, _staticInfo?.ReadErrorsUncorrected);
        public string StorageWriteErrorsText => HardwareInfoFormatter.FormatErrorCounts(_staticInfo?.WriteErrorsTotal, _staticInfo?.WriteErrorsCorrected, _staticInfo?.WriteErrorsUncorrected);
        public string StorageStartStopCyclesText => HardwareInfoFormatter.FormatCycleCount(_staticInfo?.StartStopCycleCount, _staticInfo?.StartStopCycleCountMax);
        public string StorageLoadUnloadCyclesText => HardwareInfoFormatter.FormatCycleCount(_staticInfo?.LoadUnloadCycleCount, _staticInfo?.LoadUnloadCycleCountMax);
        public string StorageLatencyMaxText => HardwareInfoFormatter.FormatLatencyTriple(_staticInfo?.ReadLatencyMaxMs, _staticInfo?.WriteLatencyMaxMs, _staticInfo?.FlushLatencyMaxMs);


        // === public methods ===

        // the hardware left and this instance with it
        public void Detach()
        {
            WinStaticInfoService.Instance.DrivesChanged -= OnStaticInfoChanged;
        }


        // === event handlers ===

        // Windows was asked again (a drive was plugged in, the reliability counters moved); every static text re-reads
        private void OnStaticInfoChanged()
        {
            _staticInfo = MatchStaticInfo();

            foreach (string propertyName in StaticInfoPropertyNames) OnPropertyChanged(propertyName);
        }

        private static readonly string[] StaticInfoPropertyNames =
        {
            nameof(StorageFriendlyNameText), nameof(StorageSerialNumberText), nameof(StorageFirmwareRevisionText),
            nameof(StorageBusTypeText), nameof(StorageSizeText), nameof(StoragePnpDeviceIdText),
            nameof(StorageManufactureDateText), nameof(PerformanceDisplayName), nameof(StorageTemperatureText),
            nameof(StorageTemperatureMaxText), nameof(StorageWearText), nameof(StoragePowerOnHoursText),
            nameof(StorageReadErrorsText), nameof(StorageWriteErrorsText), nameof(StorageStartStopCyclesText),
            nameof(StorageLoadUnloadCyclesText), nameof(StorageLatencyMaxText), nameof(StorageMediaTypeText),
            nameof(StorageHealthText), nameof(StoragePartitionStyleText), nameof(StoragePartitionCountText),
            nameof(StorageDiskRoleText), nameof(VolumeBars), nameof(HasVolumes), nameof(HasPciLink),
            nameof(StoragePciLinkText), nameof(StoragePciLinkBar)
        };


        // === private helpers ===

        private WinStorageDriveInfo MatchStaticInfo() => HardwareNameMatcher.FindBestMatch(
            HardwareName,
            WinStaticInfoService.Instance.Drives,
            drive => drive.FriendlyName);


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
