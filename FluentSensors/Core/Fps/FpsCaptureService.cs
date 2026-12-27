using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;


namespace FluentSensors.Core.Fps
{
    // the frame rate of one process over a stretch of time; FrametimeMaxMs is its slowest frame
    public readonly record struct FpsStats(double Fps, double OnePercentLowFps, double FrametimeMaxMs);

    // a process that presented frames in the last second, for the fps processes window and the measured process
    // picker; IsListedOrTearing: its exe is in the Windows game list (WinGameList), or its swap chain allows tearing;
    // ExePath empty when the process is protected
    public readonly record struct FpsLiveProcess(string ExeName, bool IsListedOrTearing, double Fps, string ExePath);


    // the fps capture:
    // runs the bundled PresentMon (Intel, MIT) as a child process and reads its csv stream, one line per present of
    // every process; ETW underneath, so nothing is injected into a game and anti-cheat has nothing to see
    //
    // runs only while someone needs it: the fps processes window is open, a recording has fps columns, or the frame rate
    // sensors are switched on
    public sealed class FpsCaptureService
    {
        // === fields ===

        // the ETW session; a fixed name, so a session left over by a killed run is stopped at the next start
        private const string SessionName = "FluentSensorsFps";

        // how much frame history is kept per swap chain, in PresentMon time
        private const double HistoryMs = 5000;

        // a process whose last frame arrived longer ago than this has stopped presenting (minimized, closed); in
        // wall time, since PresentMon time stands still while nothing presents anywhere
        private const double StaleAfterMs = 2500;

        // swap chains silent this long are dropped (closed windows, ended processes), so a long session does not
        // collect every browser tab that ever drew
        private const double ForgetAfterMs = 10000;
        private const int ForgetCheckEveryLines = 2000;

        // the stretch the live rate of the window is measured over
        private const double LiveWindowMs = 1000;

        // restarts after an unexpected exit, then it gives up until the next start
        private const int MaxRestarts = 3;
        private const int RestartDelayMs = 3000;

        // the longest wait for the session stop, also on the way out of the app
        private const int TerminateTimeoutMs = 2000;

        private static readonly string PresentMonPath =
            Path.Combine(AppContext.BaseDirectory, "ThirdParty", "PresentMon", "PresentMon.exe");

        private readonly object _lock = new();

        // frames by exe name, then by process and swap chain
        private readonly Dictionary<string, Dictionary<string, SwapChainFrames>> _processes =
            new(StringComparer.OrdinalIgnoreCase);

        // the newest present time seen, PresentMon time (ms since the session started)
        private double _newestTimeMs;

        // the Windows game list, read at each start, and the exe path per process id, looked up once
        private HashSet<string> _gameList = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, string> _exePaths = new();

        private Process _process;
        private nint _job;
        private int _restartCount;

        // who needs the capture
        private bool _isWindowOpen;
        private bool _isRecording;
        private bool _isSensorEnabled;


        // === singleton instance ===

        public static FpsCaptureService Instance { get; } = new FpsCaptureService();


        // === constructor ===

        private FpsCaptureService() { }


        // === public api ===

        public bool IsAvailable => File.Exists(PresentMonPath);

        // the fps processes window is open
        public void SetWindowOpen(bool isOpen)
        {
            _isWindowOpen = isOpen;
            UpdateRunning();
        }

        // a recording with fps columns is running
        public void SetRecording(bool isRecording)
        {
            _isRecording = isRecording;
            UpdateRunning();
        }

        // the frame rate sensors are switched on
        public void SetSensorEnabled(bool isEnabled)
        {
            _isSensorEnabled = isEnabled;
            UpdateRunning();
        }

        // the app is about to end in Process.Kill (tray exit, restart), which would leave the ETW session running;
        // stops it on the way out, bounded, and costs nothing while the capture is off
        public void Shutdown()
        {
            lock (_lock)
            {
                _isWindowOpen = false;
                _isRecording = false;
                _isSensorEnabled = false;
                if (_process == null) return;

                var process = _process;
                _process = null;
                try { process.Kill(); } catch { /* already gone */ }
                process.Dispose();
            }

            TerminateSession();
        }

        // every process with a frame in the last second, its busiest swap chain counted
        public List<FpsLiveProcess> GetLiveProcesses()
        {
            var result = new List<FpsLiveProcess>();

            lock (_lock)
            {
                long now = Stopwatch.GetTimestamp();

                foreach (var (exeName, swapChains) in _processes)
                {
                    var busiest = FindBusiest(swapChains.Values, now, _newestTimeMs - LiveWindowMs, out int count);
                    if (busiest == null || count < 2) continue;

                    var stats = busiest.Compute(_newestTimeMs - LiveWindowMs);
                    if (stats == null) continue;

                    string exePath = GetExePath(busiest.ProcessId);
                    bool isListed = _gameList.Contains(exePath);
                    result.Add(new FpsLiveProcess(exeName, isListed || busiest.AllowsTearing, stats.Value.Fps, exePath));
                }
            }

            return result;
        }

        // the frame rate of a process over the last windowMs, for one csv row; null when it presented nothing in that
        // time (not running, minimized, or nothing captured yet), which leaves the fields empty
        public FpsStats? GetStats(string exeName, double windowMs)
        {
            lock (_lock)
            {
                if (!_processes.TryGetValue(exeName, out var swapChains)) return null;

                var busiest = FindBusiest(swapChains.Values, Stopwatch.GetTimestamp(), _newestTimeMs - windowMs, out _);
                return busiest?.Compute(_newestTimeMs - windowMs);
            }
        }


        // the process the frame rate sensors measure, and its rate over the last windowMs:
        // - a picked exe is measured whether it presents or not; null stats while it does not
        // - automatic (pickedExeName empty): the foreground process while it presents, else the fastest process in the
        //   Windows game list or presenting with tearing; a null exe while there is none
        // - this app never counts as the foreground one, it presents too and is in front whenever someone looks at it
        public FpsStats? GetMeasured(string pickedExeName, double windowMs, out string exeName)
        {
            lock (_lock)
            {
                long now = Stopwatch.GetTimestamp();
                double sinceMs = _newestTimeMs - windowMs;

                if (!string.IsNullOrEmpty(pickedExeName))
                {
                    exeName = pickedExeName;
                    if (!_processes.TryGetValue(pickedExeName, out var picked)) return null;
                    return FindBusiest(picked.Values, now, sinceMs, out _)?.Compute(sinceMs);
                }

                int foregroundProcessId = GetForegroundProcessId();
                if (foregroundProcessId == Environment.ProcessId) foregroundProcessId = 0;

                exeName = null;
                FpsStats? fastest = null;

                foreach (var (name, swapChains) in _processes)
                {
                    var busiest = FindBusiest(swapChains.Values, now, sinceMs, out int count);
                    if (busiest == null || count < 2) continue;

                    var stats = busiest.Compute(sinceMs);
                    if (stats == null) continue;

                    if (busiest.ProcessId == foregroundProcessId)
                    {
                        exeName = name;
                        return stats;
                    }

                    bool isListedOrTearing = busiest.AllowsTearing || _gameList.Contains(GetExePath(busiest.ProcessId));
                    if (isListedOrTearing && (fastest == null || stats.Value.Fps > fastest.Value.Fps))
                    {
                        exeName = name;
                        fastest = stats;
                    }
                }

                return fastest;
            }
        }


        // === process lifetime ===

        private bool IsWanted => _isWindowOpen || _isRecording || _isSensorEnabled;

        private void UpdateRunning()
        {
            bool isWanted = IsWanted;

            lock (_lock)
            {
                if (isWanted && _process == null)
                {
                    _restartCount = 0;
                    StartProcess();
                }
                else if (!isWanted && _process != null)
                {
                    StopProcess();
                }
            }
        }

        // under _lock
        private void StartProcess()
        {
            if (!IsAvailable) return;

            _processes.Clear();
            _exePaths.Clear();
            _newestTimeMs = 0;
            _gameList = WinGameList.Read();

            // dwm presents the whole desktop and would top every list; input and gpu tracking are not needed for a rate
            var startInfo = new ProcessStartInfo(PresentMonPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in new[]
            {
                "--output_stdout", "--no_console_stats", "--session_name", SessionName, "--stop_existing_session",
                "--exclude", "dwm.exe", "--no_track_input", "--no_track_gpu",
            })
            {
                startInfo.ArgumentList.Add(argument);
            }

            Process process;
            try
            {
                process = Process.Start(startInfo);
                if (process == null) return;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return;
            }

            // tied to this process, so a crash or the Process.Kill of tray exit takes PresentMon along
            AssignToKillOnCloseJob(process);

            _process = process;
            process.EnableRaisingEvents = true;
            process.Exited += (s, e) => OnProcessExited(process);
            process.ErrorDataReceived += (s, e) => { }; // drained, so a full stderr pipe never blocks it
            process.BeginErrorReadLine();

            var reader = process.StandardOutput;
            new Thread(() => ReadOutput(process, reader)) { IsBackground = true, Name = "PresentMon reader" }.Start();
        }

        // under _lock
        private void StopProcess()
        {
            var process = _process;
            _process = null;
            _processes.Clear();

            try { process.Kill(); } catch { /* already gone */ }
            process.Dispose();

            // a killed PresentMon leaves its ETW session running; stopped here, off the calling thread
            Task.Run(TerminateSession);
        }

        private void OnProcessExited(Process process)
        {
            lock (_lock)
            {
                if (_process != process) return; // stopped on purpose

                _process = null;
                process.Dispose();
                if (_restartCount >= MaxRestarts) return;
                _restartCount++;
            }

            // an exit nobody asked for (PresentMon failed or was killed from outside); tried again a few times
            Task.Delay(RestartDelayMs).ContinueWith(_ =>
            {
                lock (_lock)
                {
                    if (_process == null && IsWanted) StartProcess();
                }
            });
        }

        private static void TerminateSession()
        {
            try
            {
                var startInfo = new ProcessStartInfo(PresentMonPath) { UseShellExecute = false, CreateNoWindow = true };
                startInfo.ArgumentList.Add("--terminate_existing_session");
                startInfo.ArgumentList.Add("--session_name");
                startInfo.ArgumentList.Add(SessionName);

                using var process = Process.Start(startInfo);
                process?.WaitForExit(TerminateTimeoutMs);
            }
            catch
            {
                // the next start stops the session anyway (--stop_existing_session)
            }
        }


        // === output parsing ===

        // one csv line per present; the columns are found by name in the header, since they change between versions
        private void ReadOutput(Process process, StreamReader reader)
        {
            int application = -1, processId = -1, swapChain = -1, tearing = -1, time = -1, between = -1;
            int linesSinceForget = 0;

            try
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] fields = line.Split(',');

                    if (application < 0)
                    {
                        var header = fields.Select(f => f.Trim().TrimStart('\uFEFF')).ToList();
                        application = header.IndexOf("Application");
                        processId = header.IndexOf("ProcessID");
                        swapChain = header.IndexOf("SwapChainAddress");
                        tearing = header.IndexOf("AllowsTearing");
                        time = header.IndexOf("TimeInMs");
                        between = header.IndexOf("MsBetweenPresents");

                        if (new[] { application, processId, swapChain, tearing, time, between }.Contains(-1))
                        {
                            application = -1; // not the header yet
                        }
                        continue;
                    }

                    if (fields.Length <= Math.Max(Math.Max(application, processId), Math.Max(time, between))) continue;
                    if (!double.TryParse(fields[time], NumberStyles.Float, CultureInfo.InvariantCulture, out double timeMs)) continue;
                    if (!double.TryParse(fields[between], NumberStyles.Float, CultureInfo.InvariantCulture, out double msBetween)) continue;
                    if (msBetween <= 0) continue; // the first present of a swap chain has no predecessor

                    if (!int.TryParse(fields[processId], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)) continue;

                    // the swap chain lets frames tear (presents without waiting for the refresh, for an uncapped rate or
                    // variable refresh)
                    bool allowsTearing = fields[tearing] == "1";

                    lock (_lock)
                    {
                        if (_process != process) return; // stopped meanwhile

                        string exeName = fields[application];
                        if (!_processes.TryGetValue(exeName, out var swapChains))
                        {
                            swapChains = new Dictionary<string, SwapChainFrames>();
                            _processes[exeName] = swapChains;
                        }

                        string key = fields[processId] + "/" + fields[swapChain];
                        if (!swapChains.TryGetValue(key, out var frames))
                        {
                            frames = new SwapChainFrames(pid);
                            swapChains[key] = frames;
                        }

                        frames.Add(timeMs, msBetween, allowsTearing);
                        if (timeMs > _newestTimeMs) _newestTimeMs = timeMs;

                        frames.Trim(_newestTimeMs - HistoryMs);

                        if (++linesSinceForget >= ForgetCheckEveryLines)
                        {
                            linesSinceForget = 0;
                            ForgetSilentSwapChains();
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // the pipe closed under the reader; the exit handler decides what happens next
            }
        }


        // === private helpers ===

        // under _lock; the full path the game list is keyed by, empty when the process is gone or protected
        private string GetExePath(int processId)
        {
            if (_exePaths.TryGetValue(processId, out string path)) return path;

            try
            {
                using var process = Process.GetProcessById(processId);
                path = process.MainModule?.FileName ?? "";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                path = "";
            }

            _exePaths[processId] = path;
            return path;
        }

        // under _lock
        private void ForgetSilentSwapChains()
        {
            long now = Stopwatch.GetTimestamp();

            foreach (var exeName in _processes.Keys.ToList())
            {
                var swapChains = _processes[exeName];
                foreach (var key in swapChains.Keys.ToList())
                {
                    if (Stopwatch.GetElapsedTime(swapChains[key].LastReceived, now).TotalMilliseconds > ForgetAfterMs)
                    {
                        swapChains.Remove(key);
                    }
                }

                if (swapChains.Count == 0) _processes.Remove(exeName);
            }

            var livePids = _processes.Values.SelectMany(c => c.Values).Select(f => f.ProcessId).ToHashSet();
            foreach (int pid in _exePaths.Keys.Where(pid => !livePids.Contains(pid)).ToList()) _exePaths.Remove(pid);
        }

        // the swap chain with the most frames in the window, among those still presenting; a game can own a second,
        // idle one (a launcher, an overlay)
        private static SwapChainFrames FindBusiest(IEnumerable<SwapChainFrames> swapChains, long now, double sinceMs, out int count)
        {
            SwapChainFrames busiest = null;
            count = 0;

            foreach (var frames in swapChains)
            {
                if (Stopwatch.GetElapsedTime(frames.LastReceived, now).TotalMilliseconds > StaleAfterMs) continue;

                int framesInWindow = frames.CountSince(sinceMs);
                if (framesInWindow > count)
                {
                    busiest = frames;
                    count = framesInWindow;
                }
            }

            return busiest;
        }

        // the process of the window in front, 0 when there is none
        private static int GetForegroundProcessId()
        {
            nint window = GetForegroundWindow();
            if (window == 0) return 0;

            GetWindowThreadProcessId(window, out uint processId);
            return (int)processId;
        }

        // ties PresentMon to the lifetime of this process: the job closes with the last handle, at any exit
        private void AssignToKillOnCloseJob(Process process)
        {
            if (_job == 0)
            {
                nint job = CreateJobObject(0, null);
                if (job == 0) return;

                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;

                int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                nint buffer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, buffer, false);
                    if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, buffer, (uint)size))
                    {
                        CloseHandle(job);
                        return;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }

                _job = job; // held for the life of the app
            }

            try { AssignProcessToJobObject(_job, process.Handle); } catch { /* exited already */ }
        }


        // === frames of one swap chain ===

        private sealed class SwapChainFrames
        {
            private readonly Queue<(double TimeMs, double MsBetween)> _frames = new();

            public SwapChainFrames(int processId) => ProcessId = processId;

            public int ProcessId { get; }

            // sticky: a swap chain that tore once keeps the flag, so a capped scene does not move the row
            public bool AllowsTearing { get; private set; }
            public long LastReceived { get; private set; }

            public void Add(double timeMs, double msBetween, bool allowsTearing)
            {
                _frames.Enqueue((timeMs, msBetween));
                AllowsTearing |= allowsTearing;
                LastReceived = Stopwatch.GetTimestamp();
            }

            public void Trim(double oldestTimeMs)
            {
                while (_frames.Count > 0 && _frames.Peek().TimeMs < oldestTimeMs) _frames.Dequeue();
            }

            public int CountSince(double sinceMs) => _frames.Count(f => f.TimeMs > sinceMs);

            // the rate from the mean frame time, the 1% low from the 99th percentile frame time
            public FpsStats? Compute(double sinceMs)
            {
                var frameTimes = _frames.Where(f => f.TimeMs > sinceMs).Select(f => f.MsBetween).ToArray();
                if (frameTimes.Length == 0) return null;

                Array.Sort(frameTimes);
                double mean = frameTimes.Average();
                double p99 = frameTimes[Math.Min(frameTimes.Length - 1, (int)Math.Ceiling(frameTimes.Length * 0.99) - 1)];
                double max = frameTimes[^1];

                return new FpsStats(1000.0 / mean, 1000.0 / p99, max);
            }
        }


        // === native ===

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public nuint MinimumWorkingSetSize;
            public nuint MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public nuint Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public nuint ProcessMemoryLimit;
            public nuint JobMemoryLimit;
            public nuint PeakProcessMemoryUsed;
            public nuint PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint CreateJobObject(nint attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(nint job, int infoClass, nint info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(nint job, nint process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(nint handle);

        [DllImport("user32.dll")]
        private static extern nint GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    }
}
