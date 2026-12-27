using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using FluentSensors.Common.Sensors;
using FluentSensors.Controls.SensorBar;
using FluentSensors.Controls.SensorGraph;
using FluentSensors.Core.StaticInfo;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.Performance.Lhm
{
    // one network adapter:
    // an active one (HardwareMonitorService drops inactive ones); a data holder, LhmNetworkPerformanceViewModel parses
    // its sensors
    public class LhmNetworkInstanceViewModel : INotifyPropertyChanged
    {
        // === fields ===

        // best-effort match against the WMI adapters (see HardwareNameMatcher); null without a match
        private WinNetworkAdapterInfo _staticInfo;


        // === constructor ===

        public LhmNetworkInstanceViewModel(string hardwareName)
        {
            HardwareName = hardwareName;

            _staticInfo = MatchStaticInfo();

            // subscribed until Detach
            WinStaticInfoService.Instance.NetworkAdaptersChanged += OnStaticInfoChanged;

            NetworkUtilizationOptions = new ObservableCollection<SensorSwitchCandidate>();
        }


        // === bindable properties ===

        public string HardwareName { get; }

        // --- overview categories ---
        // the graphs of the overview; NetworkUtilization switches, its public setter persists the choice,
        // SetNetworkUtilizationWithoutPersisting is for the default or restored graph

        private SensorGraphViewModel _uploadSpeed;
        public SensorGraphViewModel UploadSpeed
        {
            get => _uploadSpeed;
            set { _uploadSpeed = value; OnPropertyChanged(); }
        }

        private SensorGraphViewModel _downloadSpeed;
        public SensorGraphViewModel DownloadSpeed
        {
            get => _downloadSpeed;
            set { _downloadSpeed = value; OnPropertyChanged(); }
        }

        // utilization in percent or the cumulative Data Uploaded and Downloaded in GB
        private SensorGraphViewModel _networkUtilization;
        public SensorGraphViewModel NetworkUtilization
        {
            get => _networkUtilization;
            set
            {
                if (_networkUtilization == value) return;
                _networkUtilization = value;
                OnPropertyChanged();
                if (value != null) SensorSwitchStateService.Instance.SetSelectedSensorId(HardwareName, "Utilization", value.SensorId);
            }
        }
        public ObservableCollection<SensorSwitchCandidate> NetworkUtilizationOptions { get; }

        internal void SetNetworkUtilizationWithoutPersisting(SensorGraphViewModel value)
        {
            _networkUtilization = value;
            OnPropertyChanged(nameof(NetworkUtilization));
        }

        // --- extended view ---
        // the second view of the tab, see NetworkDetailView

        // the plain utilization, the overview slot without its switch
        private SensorGraphViewModel _extendedNetworkUtilization;
        public SensorGraphViewModel ExtendedNetworkUtilization
        {
            get => _extendedNetworkUtilization;
            set { _extendedNetworkUtilization = value; OnPropertyChanged(); }
        }

        // the cumulative totals as graphs of their own (both are candidates of the utilization slot too)
        private SensorGraphViewModel _dataUploaded;
        public SensorGraphViewModel DataUploaded
        {
            get => _dataUploaded;
            set { _dataUploaded = value; OnPropertyChanged(); DataBarsMaximum.Track(0, value); }
        }

        private SensorGraphViewModel _dataDownloaded;
        public SensorGraphViewModel DataDownloaded
        {
            get => _dataDownloaded;
            set { _dataDownloaded = value; OnPropertyChanged(); DataBarsMaximum.Track(1, value); }
        }

        // the one end of the uploaded and downloaded bars of the extended view
        public SharedBarMaximum DataBarsMaximum { get; } = new(2);

        // the Wi-Fi sensors of the Windows source, null while its switch is off or the adapter is wired
        private SensorGraphViewModel _receiveLinkRate;
        public SensorGraphViewModel ReceiveLinkRate
        {
            get => _receiveLinkRate;
            set { _receiveLinkRate = value; OnPropertyChanged(); OnPropertyChanged(nameof(WifiSectionVisibility)); }
        }

        private SensorGraphViewModel _transmitLinkRate;
        public SensorGraphViewModel TransmitLinkRate
        {
            get => _transmitLinkRate;
            set { _transmitLinkRate = value; OnPropertyChanged(); OnPropertyChanged(nameof(WifiSectionVisibility)); }
        }

        private SensorGraphViewModel _signalStrength;
        public SensorGraphViewModel SignalStrength
        {
            get => _signalStrength;
            set { _signalStrength = value; OnPropertyChanged(); OnPropertyChanged(nameof(WifiSectionVisibility)); }
        }

        private SensorGraphViewModel _rssi;
        public SensorGraphViewModel Rssi
        {
            get => _rssi;
            set { _rssi = value; OnPropertyChanged(); OnPropertyChanged(nameof(WifiSectionVisibility)); }
        }

        // the Wi-Fi group only shows while one of its sensors is there
        public Microsoft.UI.Xaml.Visibility WifiSectionVisibility =>
            ReceiveLinkRate != null || TransmitLinkRate != null || SignalStrength != null || Rssi != null
                ? Microsoft.UI.Xaml.Visibility.Visible
                : Microsoft.UI.Xaml.Visibility.Collapsed;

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

        // static info from the matched WinNetworkAdapterInfo; the hardware description ("Intel(R) Wi-Fi 6E AX211
        // 160MHz"), the connection name ("WLAN") only serves the matching
        public string NetworkNameText => _staticInfo?.Description ?? "-";
        public string NetworkMacAddressText => _staticInfo != null ? HardwareInfoFormatter.FormatMacAddress(_staticInfo.MacAddress) : "-";
        public string NetworkInterfaceTypeText => _staticInfo != null ? HardwareInfoFormatter.FormatInterfaceType(_staticInfo.InterfaceType) : "-";
        public string NetworkIPv4AddressesText => _staticInfo != null ? HardwareInfoFormatter.FormatIpAddresses(_staticInfo.IPv4Addresses) : "-";
        public string NetworkIPv6AddressesText => _staticInfo != null ? HardwareInfoFormatter.FormatIpAddresses(_staticInfo.IPv6Addresses) : "-";
        public string NetworkDhcpEnabledText => _staticInfo != null ? HardwareInfoFormatter.FormatYesNo(_staticInfo.DhcpEnabled) : "-";
        public string NetworkGatewaysText => HardwareInfoFormatter.FormatIpAddresses(_staticInfo?.Gateways);
        public string NetworkDnsServersText => HardwareInfoFormatter.FormatIpAddresses(_staticInfo?.DnsServers);
        public string NetworkDhcpServersText => HardwareInfoFormatter.FormatIpAddresses(_staticInfo?.DhcpServers);
        public string NetworkDriverVersionText => HardwareInfoFormatter.FormatTextOrDash(_staticInfo?.Driver?.Version);
        public string NetworkDriverDateText => HardwareInfoFormatter.FormatTextOrDash(_staticInfo?.Driver?.Date);
        public string NetworkDriverProviderText => HardwareInfoFormatter.FormatTextOrDash(_staticInfo?.Driver?.Provider);

        // the Wi-Fi section only shows for a wireless adapter that is connected
        public bool IsWlan => _staticInfo?.Wlan != null;
        public string NetworkWlanStandardText => _staticInfo?.Wlan is { } wlan ? HardwareInfoFormatter.FormatWlanStandard(wlan.PhyType, wlan.FrequencyMhz) : "-";
        public string NetworkWlanBandText => _staticInfo?.Wlan is { } wlan ? HardwareInfoFormatter.FormatWlanBand(wlan.FrequencyMhz, wlan.Channel) : "-";
        public string NetworkWlanChannelText => _staticInfo?.Wlan is { } wlan ? HardwareInfoFormatter.FormatWlanChannel(wlan.Channel) : "-";
        public string NetworkWlanSecurityText => _staticInfo?.Wlan is { } wlan ? HardwareInfoFormatter.FormatWlanSecurity(wlan.AuthAlgorithm) : "-";

        // the performance page name, the description over the raw connection name ("WLAN", "Ethernet");
        // HardwareName stays raw everywhere else
        public string PerformanceDisplayName => _staticInfo?.Description ?? HardwareName;

        // the header and tile glyph; Wi-Fi for a wireless adapter, see HardwareGroupInfo.GetNetworkIconGlyph
        public string IconGlyph => HardwareGroupInfo.GetNetworkIconGlyph(_staticInfo?.InterfaceType);


        // === public methods ===

        // the hardware left and this instance with it
        public void Detach()
        {
            WinStaticInfoService.Instance.NetworkAdaptersChanged -= OnStaticInfoChanged;
        }


        // === event handlers ===

        // Windows was asked again (an adapter came up, the link speed or an address moved); every static text re-reads
        private void OnStaticInfoChanged()
        {
            _staticInfo = MatchStaticInfo();

            foreach (string propertyName in StaticInfoPropertyNames) OnPropertyChanged(propertyName);
        }

        private static readonly string[] StaticInfoPropertyNames =
        {
            nameof(NetworkNameText), nameof(NetworkMacAddressText),
            nameof(NetworkInterfaceTypeText), nameof(NetworkIPv4AddressesText), nameof(NetworkIPv6AddressesText),
            nameof(NetworkDhcpEnabledText), nameof(PerformanceDisplayName), nameof(IconGlyph),
            nameof(NetworkGatewaysText), nameof(NetworkDnsServersText),
            nameof(NetworkDhcpServersText), nameof(NetworkDriverVersionText), nameof(NetworkDriverDateText),
            nameof(NetworkDriverProviderText), nameof(IsWlan), nameof(NetworkWlanStandardText),
            nameof(NetworkWlanBandText), nameof(NetworkWlanChannelText), nameof(NetworkWlanSecurityText)
        };


        // === private helpers ===

        private WinNetworkAdapterInfo MatchStaticInfo() => HardwareNameMatcher.FindBestMatch(
            HardwareName,
            WinStaticInfoService.Instance.NetworkAdapters,
            adapter => adapter.Name);


        // === INotifyPropertyChanged implementation ===

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
