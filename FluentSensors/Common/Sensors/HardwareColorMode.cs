using Microsoft.UI.Xaml;


namespace FluentSensors.Common.Sensors
{
    // the hardware icon colour switch:
    // category colour or plain foreground for the category icons; the live switch, which
    // SettingsService.UseHardwareIconColors persists and mirrors in here
    //
    // consumers refresh on SettingsService.HardwareIconColorsChanged without a page rebuild:
    // - the snapshot tiles of the start page
    // - the group headers of the sensors page and the hidden sensors window
    // - the performance start tiles and the five detail view headers
    // (graph colours come from SensorGraphViewModel)
    public static class HardwareColorMode
    {
        public static bool UseIconColors { get; set; } = false;

        // the applied theme of the untinted icons, mirrored in by the page whose ActualTheme moved;
        // not the setting: on Default, Windows switches without SettingsService.ThemeChanged, and that event fires
        // before the new theme applies;
        // the fallback covers the first resolution before any page loaded
        private static bool? _isDarkTheme;
        public static bool IsDarkTheme
        {
            get => _isDarkTheme ?? Application.Current.RequestedTheme == ApplicationTheme.Dark;
            set => _isDarkTheme = value;
        }
    }
}
