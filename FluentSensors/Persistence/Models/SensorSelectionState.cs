using System.Collections.Generic;


namespace FluentSensors.Persistence.Models
{
    // the sensor ids of the selection profiles:
    // - widget windows
    // - csv
    // - taskbar
    // - widgets board
    // the widget windows and the taskbar keep their display order (sorted by the user, a new one at the end); csv and the
    // widgets board are membership only, their consumers order them by discovery
    public class SensorSelectionState
    {
        public List<string> WidgetWindow { get; set; } = new();
        // widget windows 2 and up, in order; window 1 stays in WidgetWindow, where an older version finds it
        public List<List<string>> ExtraWidgetWindows { get; set; } = new();
        public List<string> Csv { get; set; } = new();
        public List<string> Taskbar { get; set; } = new();
        public List<string> WidgetBoard { get; set; } = new();

        // guards the one-time migration from WindowState "Widget" PinnedSensorIds; stays true, even
        // for an emptied WidgetWindow
        public bool HasMigratedLegacyWidgetSelection { get; set; }

        // guards the one-time sort of the widget and taskbar lists into discovery order; before it they were in toggle
        // order, which nothing showed
        public bool HasOrderedSelections { get; set; }
    }
}
