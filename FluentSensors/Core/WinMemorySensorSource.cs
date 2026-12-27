using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using FluentSensors.Common.Sensors;


namespace FluentSensors.Core
{
    // the memory composition of Windows, as the Task Manager splits it:
    // four readings on the LHM "Total Memory" hardware, merged into the payload of every tick beside the Windows
    // sensors; one NtQuerySystemInformation call of well under a millisecond, so it is read inline, not on the
    // thread of WinSensorSource
    // - Standby + Free is what Windows calls available ("Memory Available (Physical)")
    // - In Use + Modified is what is not available ("Memory Used (Physical)")
    // - the four add up to the memory Windows can use, the installed memory minus the hardware reserved part
    public sealed partial class WinMemorySensorSource
    {
        // === fields ===

        // the LHM hardware they join, by its payload name
        private const string HardwareName = MemorySensorNames.PhysicalHardware;
        private const string HardwareType = "Memory";

        private const string IdRoot = SensorSourceMarker.WindowsIdRoot + "memory";

        private const int SystemMemoryListInformation = 80;
        private const int PriorityCount = 8;
        private const double PageBytes = 4096;
        private const double BytesPerGibibyte = 1_073_741_824.0; // GB as LHM counts its memory sensors


        // === singleton instance ===

        public static WinMemorySensorSource Instance { get; } = new WinMemorySensorSource();


        // === constructor ===

        private WinMemorySensorSource() { }


        // === public api ===

        // the engine settings switch
        public volatile bool IsEnabled;

        public IReadOnlyList<WinSensorReading> GetReadings()
        {
            if (!IsEnabled || !TryRead(out double inUse, out double modified, out double standby, out double free))
            {
                return Array.Empty<WinSensorReading>();
            }

            return new[]
            {
                new WinSensorReading($"{IdRoot}/data/0", "In Use", HardwareName, HardwareType, "Data", inUse),
                new WinSensorReading($"{IdRoot}/data/1", "Modified", HardwareName, HardwareType, "Data", modified),
                new WinSensorReading($"{IdRoot}/data/2", "Standby", HardwareName, HardwareType, "Data", standby),
                new WinSensorReading($"{IdRoot}/data/3", "Free", HardwareName, HardwareType, "Data", free),
            };
        }


        // === private helpers ===

        // in GB; the page lists of the memory manager, in use is what is left of the usable memory
        private static unsafe bool TryRead(out double inUse, out double modified, out double standby, out double free)
        {
            inUse = modified = standby = free = 0;

            var lists = new SystemMemoryListInfo();
            if (NtQuerySystemInformation(SystemMemoryListInformation, ref lists, Marshal.SizeOf<SystemMemoryListInfo>(), out _) != 0)
            {
                return false;
            }

            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status)) return false;

            double standbyPages = 0;
            for (int i = 0; i < PriorityCount; i++) standbyPages += lists.PageCountByPriority[i];

            free = (double)(lists.ZeroPageCount + lists.FreePageCount) * PageBytes / BytesPerGibibyte;
            modified = (double)lists.ModifiedPageCount * PageBytes / BytesPerGibibyte;
            standby = standbyPages * PageBytes / BytesPerGibibyte;
            inUse = Math.Max(0, status.TotalPhys / BytesPerGibibyte - free - modified - standby);
            return true;
        }


        // === interop ===

        // SYSTEM_MEMORY_LIST_INFORMATION, undocumented but stable since Vista; the counts are pages, ULONG_PTR wide,
        // which the fixed buffers take as 64 bit (the app ships for x64 and ARM64 only)
        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct SystemMemoryListInfo
        {
            public nuint ZeroPageCount;
            public nuint FreePageCount;
            public nuint ModifiedPageCount;
            public nuint ModifiedNoWritePageCount;
            public nuint BadPageCount;
            public fixed ulong PageCountByPriority[PriorityCount]; // the standby list per priority
            public fixed ulong RepurposedPagesByPriority[PriorityCount];
            public nuint ModifiedPageCountPageFile;
        }

        // https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/ns-sysinfoapi-memorystatusex
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhys;
            public ulong AvailPhys;
            public ulong TotalPageFile;
            public ulong AvailPageFile;
            public ulong TotalVirtual;
            public ulong AvailVirtual;
            public ulong AvailExtendedVirtual;
        }

        [LibraryImport("ntdll.dll")]
        private static partial int NtQuerySystemInformation(int systemInformationClass, ref SystemMemoryListInfo information,
            int informationLength, out int returnLength);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
    }
}
