using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.ObjectModel;
using System.Linq;

using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.FpsTarget
{
    // the measured process picker of the frame rate hardware, on the sensors page and the graphs page; every picker
    // writes and follows the one setting, so both show the same
    public sealed partial class FpsTargetPickerControl : UserControl
    {
        // === fields ===

        // first cut, wide enough for a long exe name
        private const double PickerWidth = 220;

        // the bulk of a narrow row goes to the picker, the empty column only takes what is left over
        private const double ShrinkingColumnWeight = 1000;

        private readonly ObservableCollection<FpsTargetOption> _options = new();

        // set while the entries are rebuilt, so the selection that follows is not taken for a pick
        private bool _isSyncing;


        // === constructor ===

        public FpsTargetPickerControl()
        {
            InitializeComponent();

            Picker.Width = PickerWidth;
            Picker.ItemsSource = _options;
        }


        // === properties ===

        // in a row that can get narrower than the picker (the graphs page header): it shrinks instead of being cut off,
        // right aligned; off, it keeps its width (the sensors page header, which grows with it)
        public bool ShrinksToFit
        {
            set
            {
                Picker.Width = value ? double.NaN : PickerWidth;
                Picker.HorizontalAlignment = value ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
                PickerColumn.Width = value ? new GridLength(ShrinkingColumnWeight, GridUnitType.Star) : GridLength.Auto;
                PickerColumn.MaxWidth = value ? PickerWidth : double.PositiveInfinity;
            }
        }


        // === event handlers ===

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            SettingsService.Instance.FpsMeasuredProcessChanged += Sync;
            Sync();
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            SettingsService.Instance.FpsMeasuredProcessChanged -= Sync;
        }

        // the processes presenting right now, read when the list opens
        private void Picker_DropDownOpened(object sender, object e) => Sync();

        private void Picker_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncing || Picker.SelectedItem is not FpsTargetOption option) return;
            SettingsService.Instance.FpsMeasuredProcess = option.ExeName;
        }


        // === private helpers ===

        // rebuilds the entries around the selected one, which is never removed, so the selection never changes on the way
        private void Sync()
        {
            _isSyncing = true;
            try
            {
                var options = FpsTargetViewModel.BuildOptions();
                string picked = SettingsService.Instance.FpsMeasuredProcess;

                var selected = _options.FirstOrDefault(o => IsSame(o.ExeName, picked));
                for (int i = _options.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(_options[i], selected)) _options.RemoveAt(i);
                }

                int index = 0;
                foreach (var (exeName, label) in options)
                {
                    if (selected != null && IsSame(exeName, selected.ExeName))
                    {
                        selected.Label = label;
                        int current = _options.IndexOf(selected);
                        if (current != index) _options.Move(current, index);
                    }
                    else
                    {
                        _options.Insert(index, new FpsTargetOption(exeName, label));
                    }
                    index++;
                }

                selected ??= _options.FirstOrDefault(o => IsSame(o.ExeName, picked));
                if (!ReferenceEquals(Picker.SelectedItem, selected)) Picker.SelectedItem = selected;
            }
            finally
            {
                _isSyncing = false;
            }
        }

        private static bool IsSame(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
