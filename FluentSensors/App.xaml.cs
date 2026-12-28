using Microsoft.UI.Xaml;
using System;
using System.Diagnostics;

using FluentSensors.Common.Localization;
using FluentSensors.Diagnostics;
using FluentSensors.Persistence.Services;


namespace FluentSensors
{
    public partial class App : Application
    {
        private Window? _window;

        public App()
        {
            // the language, before InitializeComponent, since the first resource lookup fixes it for the process:
            // - read straight from the file, SettingsService loads in OnLaunched
            // - the english terms are read before the override, which would win over their english lookup
            // - the reset first clears an override a packaged install persisted from the last run
            var settings = PersistenceService.Instance.LoadSettings();
            AppLanguage.Apply(AppLanguage.SystemDefault);
            AppTerms.Configure(settings.TechnicalTermsInEnglish);
            AppLanguage.Apply(settings.AppLanguage);

            InitializeComponent();

            // a crash flushes the settings here: they write through a 1 s debounce, and MainWindow flushes on its two
            // exit routes only (a debugger stop or an external kill runs nothing managed)
            this.UnhandledException += (s, e) => PersistenceService.Instance.FlushAll();

            // a file per crash for bug reports, see CrashLog
            CrashLog.Attach(this);
        }

        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            // safety net: kills any lingering instance (one stuck mid-shutdown); waiting on its PID proved unreliable
            KillOtherInstances();

            // the settings load before any window or service falls back to defaults
            SettingsService.Instance.LoadFromData(PersistenceService.Instance.LoadSettings());
            SensorStateService.Instance.LoadFromDisk(PersistenceService.Instance.LoadSensorStates());
            WindowStateService.Instance.LoadFromDisk(PersistenceService.Instance.LoadWindowStates());
            SensorSwitchStateService.Instance.LoadFromDisk(PersistenceService.Instance.LoadSensorSwitchStates());
            SensorSelectionService.Instance.LoadFromDisk(PersistenceService.Instance.LoadSensorSelections());

            // one-time migration of the widget pin list from before the selection profiles; WindowStateService loaded
            // above
            SensorSelectionService.Instance.MigrateFromLegacyWidgetPins(WindowStateService.Instance.GetState("Widget")?.PinnedSensorIds);

            _window = new MainWindow();
            _window.Activate();
        }

        // kills every other process of this name, so no stuck instance runs beside a new one
        private void KillOtherInstances()
        {
            int currentPid = Environment.ProcessId;
            string currentName = Process.GetCurrentProcess().ProcessName;

            foreach (var process in Process.GetProcessesByName(currentName))
            {
                if (process.Id == currentPid) continue;

                try
                {
                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch
                {
                    // gone, denied or not done in time; anything more would block this startup
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
    }
}
