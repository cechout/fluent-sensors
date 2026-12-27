namespace FluentSensors.Common.Sensors
{
    // the names of the two LHM memory groups and the suffix their sensors get in the payload: both report "Memory Used",
    // "Memory Available" and "Memory", once for the physical and once for the virtual memory (the commit charge)
    public static class MemorySensorNames
    {
        public const string PhysicalHardware = "Total Memory";
        public const string VirtualHardware = "Virtual Memory";

        public const string PhysicalSuffix = " (Physical)";
        public const string VirtualSuffix = " (Virtual)";

        public const string UsedPhysical = "Memory Used" + PhysicalSuffix;
        public const string AvailablePhysical = "Memory Available" + PhysicalSuffix;
        public const string UsedVirtual = "Memory Used" + VirtualSuffix;
        public const string AvailableVirtual = "Memory Available" + VirtualSuffix;
    }
}
