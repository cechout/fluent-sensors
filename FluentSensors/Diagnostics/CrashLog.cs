using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

using FluentSensors.Common;
using FluentSensors.Core.Update;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Diagnostics
{
    // the crash log:
    // one text file per unhandled .NET exception in the app data folder, so a user can attach it to a bug report;
    // a native crash inside WinUI never reaches managed code and leaves nothing here
    public static class CrashLog
    {
        // === fields ===

        private const string FolderName = "CrashLogs";
        private const int KeptFiles = 10; // the newest ones, older files are deleted on every write

        private static readonly object WriteLock = new();


        // === public api ===

        // hooks the two routes an unhandled exception takes: the XAML one (the UI thread) and the AppDomain one
        // (every other thread)
        public static void Attach(Microsoft.UI.Xaml.Application app)
        {
            app.UnhandledException += (_, e) => Write(e.Exception, "UI thread");
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject as Exception, "background thread");
        }

        // the folder the files go to; the settings data folder holds it
        public static string Folder => Path.Combine(PersistenceService.Instance.RootFolder, FolderName);


        // === private helpers ===

        // never throws: the process is going down already, and a second exception would hide the first
        private static void Write(Exception? exception, string source)
        {
            try
            {
                lock (WriteLock)
                {
                    Directory.CreateDirectory(Folder);

                    var now = DateTime.Now;
                    string path = Path.Combine(Folder, $"crash-{now:yyyy-MM-dd_HH-mm-ss}.txt");
                    File.WriteAllText(path, Compose(exception, source, now), Encoding.UTF8);

                    DeleteOldFiles();
                }
            }
            catch
            {
                // nothing left to do; the crash goes on without a log
            }
        }

        private static string Compose(Exception? exception, string source, DateTime now)
        {
            var text = new StringBuilder();
            text.AppendLine($"Fluent Sensors {UpdateService.CurrentVersion} ({Channel}, {RuntimeInformation.ProcessArchitecture})");
            text.AppendLine($"Windows {WindowsBuild} ({RuntimeInformation.OSArchitecture})");
            text.AppendLine($"Time: {now:yyyy-MM-dd HH:mm:ss zzz}");
            text.AppendLine($"Thread: {source}");
            text.AppendLine();
            text.AppendLine(exception?.ToString() ?? "(no exception object)");
            return text.ToString();
        }

        private static string Channel =>
            AppDistribution.IsPackaged ? "Microsoft Store" : AppDistribution.IsPortableBuild ? "portable" : "installer";

        // the full build with its update revision (26100.4061), as winver shows it
        private static string WindowsBuild
        {
            get
            {
                var version = Environment.OSVersion.Version;
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                    if (key?.GetValue("UBR") is int revision) return $"{version.Major}.{version.Minor}.{version.Build}.{revision}";
                }
                catch
                {
                    // the version without its revision then
                }
                return version.ToString();
            }
        }

        private static void DeleteOldFiles()
        {
            var old = new DirectoryInfo(Folder).GetFiles("crash-*.txt")
                .OrderByDescending(f => f.Name) // the name sorts by time
                .Skip(KeptFiles);

            foreach (var file in old)
            {
                file.Delete();
            }
        }
    }
}
