using System;
using System.Collections.Generic;
using System.Linq;

using FluentSensors.Common.Sensors;
using FluentSensors.Persistence.Models;


namespace FluentSensors.Persistence.Services
{
    // the sensor selections:
    // the ordered selection profiles in memory:
    // - widget windows
    // - csv
    // - taskbar
    // - widgets board
    // knows nothing of checkboxes, view models or windows
    // widgetIndex picks the widget window (0 based) and is ignored by the other profiles
    public class SensorSelectionService
    {
        // === fields ===

        private SensorSelectionState _state = new();


        // === singleton instance ===

        public static SensorSelectionService Instance { get; } = new SensorSelectionService();


        // === constructor ===

        private SensorSelectionService() { }


        // === public api ===

        // the live list; read only, changes go through SetMembership so they persist
        public IReadOnlyList<string> GetSelection(SensorSelectionProfile profile, int widgetIndex = 0) =>
            GetList(profile, widgetIndex);

        public bool IsSelected(SensorSelectionProfile profile, string sensorId, int widgetIndex = 0) =>
            GetList(profile, widgetIndex).Contains(sensorId);

        // one sensor in or out, live on every checkbox toggle, so nothing waits on a commit
        // step; a new one goes to the end
        public void SetMembership(SensorSelectionProfile profile, string sensorId, bool isMember, int widgetIndex = 0)
        {
            var list = GetList(profile, widgetIndex);

            if (isMember)
            {
                if (list.Contains(sensorId)) return;
                list.Add(sensorId);
            }
            else
            {
                if (!list.Remove(sensorId)) return;
            }

            Persist();
        }

        // the shown sensors in a new order; the slots of saved sensors that are not shown right now (hardware gone) stay
        // where they are, so a sensor that comes back returns to its place
        public void SetOrder(SensorSelectionProfile profile, IReadOnlyList<string> shownOrder, int widgetIndex = 0)
        {
            if (FillSlots(GetList(profile, widgetIndex), shownOrder)) Persist();
        }

        // one-time sort of the widget and taskbar lists into discovery order, once the hardware tree is built; this is
        // the order every widget showed before it could be sorted, so nothing moves
        public void OrderByDiscoveryOnce(IReadOnlyList<string> discoveryOrder)
        {
            if (_state.HasOrderedSelections) return;

            var rank = new Dictionary<string, int>();
            for (int i = 0; i < discoveryOrder.Count; i++)
            {
                rank.TryAdd(discoveryOrder[i], i);
            }

            var lists = new List<List<string>> { _state.WidgetWindow, _state.Taskbar };
            if (_state.ExtraWidgetWindows != null) lists.AddRange(_state.ExtraWidgetWindows);

            foreach (var list in lists)
            {
                if (list == null) continue;
                var known = list.Where(rank.ContainsKey).OrderBy(id => rank[id]).ToList();
                FillSlots(list, known);
            }

            _state.HasOrderedSelections = true;
            Persist();
        }

        // one-time migration from the widget pin list (WindowState "Widget" PinnedSensorIds); after
        // HasMigratedLegacyWidgetSelection a deliberately emptied selection stays empty
        public void MigrateFromLegacyWidgetPins(List<string> legacyPinnedSensorIds)
        {
            if (_state.HasMigratedLegacyWidgetSelection) return;

            _state.WidgetWindow = legacyPinnedSensorIds != null ? new List<string>(legacyPinnedSensorIds) : new List<string>();
            _state.HasMigratedLegacyWidgetSelection = true;
            Persist();
        }

        // replaces the selections with what PersistenceService read from disk, once at startup
        public void LoadFromDisk(SensorSelectionState loaded)
        {
            _state = loaded ?? new SensorSelectionState();
        }


        // === private helpers ===

        private List<string> GetList(SensorSelectionProfile profile, int widgetIndex) => profile switch
        {
            SensorSelectionProfile.WidgetWindow => GetWidgetList(widgetIndex),
            SensorSelectionProfile.Csv => _state.Csv,
            SensorSelectionProfile.Taskbar => _state.Taskbar,
            SensorSelectionProfile.WidgetBoard => _state.WidgetBoard ??= new List<string>(),
            _ => throw new ArgumentOutOfRangeException(nameof(profile))
        };

        // a window without a list yet gets an empty one
        private List<string> GetWidgetList(int widgetIndex)
        {
            if (widgetIndex <= 0) return _state.WidgetWindow;

            _state.ExtraWidgetWindows ??= new List<List<string>>();
            while (_state.ExtraWidgetWindows.Count < widgetIndex)
            {
                _state.ExtraWidgetWindows.Add(new List<string>());
            }

            return _state.ExtraWidgetWindows[widgetIndex - 1] ??= new List<string>();
        }

        // writes order into the slots of list that hold one of its ids, the others stay; true when anything moved
        private static bool FillSlots(List<string> list, IReadOnlyList<string> order)
        {
            var members = new HashSet<string>(order);
            bool hasMoved = false;
            int next = 0;

            for (int i = 0; i < list.Count && next < order.Count; i++)
            {
                if (!members.Contains(list[i])) continue;
                if (list[i] != order[next])
                {
                    list[i] = order[next];
                    hasMoved = true;
                }
                next++;
            }

            return hasMoved;
        }

        private void Persist()
        {
            PersistenceService.Instance.SaveSensorSelectionsDebounced(_state);
        }
    }
}
