using Microsoft.UI.Dispatching;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;

using FluentSensors.Core.Fps;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.CsvLogging
{
    // the list of FpsProcessesWindow:
    // the processes that present frames right now and the picked ones, split into the Windows game list or tearing, and the rest; the picks live in
    // the settings, so they outlast the window and the session
    //
    // one instance for the app, on the UI thread, since the logger window that opens it can be rebuilt
    public sealed class FpsPickerViewModel
    {
        // === fields ===

        // how often the rates refresh; PresentMon delivers its frames about once a second anyway
        private const int RefreshIntervalMs = 1000;

        // an unpicked process that stopped presenting stays listed this long, so a short pause does not make it jump
        private const double RemoveAfterMs = 5000;

        private readonly DispatcherQueue _dispatcherQueue;
        private DispatcherQueueTimer _timer;

        // when each listed process last presented
        private readonly Dictionary<string, long> _lastSeen = new(StringComparer.OrdinalIgnoreCase);


        // === singleton instance ===

        private static FpsPickerViewModel _instance;
        public static FpsPickerViewModel Instance => _instance ??= new FpsPickerViewModel();


        // === constructor ===

        private FpsPickerViewModel()
        {
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        }


        // === bindable state ===

        // presenting ones by rate when the window opens, new ones below them, picked ones that are not running last
        public ObservableCollection<FpsProcessItem> ListedOrTearingProcesses { get; } = new();
        public ObservableCollection<FpsProcessItem> OtherProcesses { get; } = new();

        // a pick changed; the logger updates its bar
        public event Action SelectionChanged;


        // === public api ===

        public static int PickedCount => SettingsService.Instance.CsvFpsListedOrTearing.Count + SettingsService.Instance.CsvFpsOther.Count;

        // the window shows; the capture starts, the list fills as frames arrive
        public void Open()
        {
            Rebuild();
            FpsCaptureService.Instance.SetWindowOpen(true);

            if (_timer != null) return;
            _timer = _dispatcherQueue.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(RefreshIntervalMs);
            _timer.IsRepeating = true;
            _timer.Tick += (s, e) => Refresh();
            _timer.Start();
        }

        public void Close()
        {
            _timer?.Stop();
            _timer = null;

            FpsCaptureService.Instance.SetWindowOpen(false);
        }


        // === private helpers ===

        private void Rebuild()
        {
            foreach (var item in ListedOrTearingProcesses.Concat(OtherProcesses)) Detach(item);
            ListedOrTearingProcesses.Clear();
            OtherProcesses.Clear();
            _lastSeen.Clear();

            long now = Stopwatch.GetTimestamp();
            foreach (var process in FpsCaptureService.Instance.GetLiveProcesses().OrderByDescending(p => p.Fps))
            {
                Add(process.ExeName, process.IsListedOrTearing, process.Fps, IsPicked(process.ExeName));
                _lastSeen[process.ExeName] = now;
            }

            foreach (string exeName in SettingsService.Instance.CsvFpsListedOrTearing) AddIfMissing(exeName, isListedOrTearing: true);
            foreach (string exeName in SettingsService.Instance.CsvFpsOther) AddIfMissing(exeName, isListedOrTearing: false);
        }

        // new rates; new processes join their group at the end, so the rows under the pointer never move
        private void Refresh()
        {
            long now = Stopwatch.GetTimestamp();
            var live = FpsCaptureService.Instance.GetLiveProcesses().ToDictionary(p => p.ExeName, StringComparer.OrdinalIgnoreCase);

            foreach (var process in live.Values)
            {
                _lastSeen[process.ExeName] = now;

                var item = Find(process.ExeName);
                if (item != null) item.SetRate(process.Fps);
                else Add(process.ExeName, process.IsListedOrTearing, process.Fps, IsPicked(process.ExeName));
            }

            foreach (var item in ListedOrTearingProcesses.Concat(OtherProcesses).ToList())
            {
                if (live.ContainsKey(item.ExeName)) continue;

                item.SetRate(null);

                bool isGone = !_lastSeen.TryGetValue(item.ExeName, out long seen)
                    || Stopwatch.GetElapsedTime(seen, now).TotalMilliseconds > RemoveAfterMs;
                if (isGone && !item.IsSelected)
                {
                    Detach(item);
                    (item.IsListedOrTearing ? ListedOrTearingProcesses : OtherProcesses).Remove(item);
                    _lastSeen.Remove(item.ExeName);
                }
            }
        }

        private void AddIfMissing(string exeName, bool isListedOrTearing)
        {
            if (Find(exeName) == null) Add(exeName, isListedOrTearing, null, isSelected: true);
        }

        private void Add(string exeName, bool isListedOrTearing, double? rate, bool isSelected)
        {
            var item = new FpsProcessItem(exeName, isListedOrTearing, rate, isSelected);
            item.SelectionChanged += Item_SelectionChanged;
            (isListedOrTearing ? ListedOrTearingProcesses : OtherProcesses).Add(item);
        }

        private static void Detach(FpsProcessItem item)
        {
            item.SelectionChanged -= Item_SelectionChanged;
            item.Row.Cleanup();
        }

        private FpsProcessItem Find(string exeName) =>
            ListedOrTearingProcesses.Concat(OtherProcesses).FirstOrDefault(i => string.Equals(i.ExeName, exeName, StringComparison.OrdinalIgnoreCase));

        private static bool IsPicked(string exeName) =>
            SettingsService.Instance.CsvFpsListedOrTearing.Concat(SettingsService.Instance.CsvFpsOther)
                .Contains(exeName, StringComparer.OrdinalIgnoreCase);

        // the picks as listed, each in the group it is shown in
        private static void Item_SelectionChanged(object sender, EventArgs e)
        {
            var picker = Instance;
            SettingsService.Instance.CsvFpsListedOrTearing = picker.ListedOrTearingProcesses.Where(i => i.IsSelected).Select(i => i.ExeName).ToList();
            SettingsService.Instance.CsvFpsOther = picker.OtherProcesses.Where(i => i.IsSelected).Select(i => i.ExeName).ToList();

            picker.SelectionChanged?.Invoke();
        }
    }
}
