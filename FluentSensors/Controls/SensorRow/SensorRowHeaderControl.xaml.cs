using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using FluentSensors.Common.Sensors;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Controls.SensorRow
{
    // the sensor row header:
    // the column labels above SensorRowControls, with their columns and compact switch, so the sensors page and the
    // hidden sensors window share one layout
    public sealed partial class SensorRowHeaderControl : UserControl
    {
        // === constructor ===

        public SensorRowHeaderControl()
        {
            this.InitializeComponent();

            // after the x:Bind labels are set, which would overwrite an earlier override
            this.Loaded += (s, e) => ApplyHeaderTexts();

            this.Loaded += (s, e) =>
            {
                SettingsService.Instance.SensorListCurrentDisplayChanged -= UpdateCurrentDisplay;
                SettingsService.Instance.SensorListCurrentDisplayChanged += UpdateCurrentDisplay;
                UpdateCurrentDisplay();
            };
            this.Unloaded += (s, e) => SettingsService.Instance.SensorListCurrentDisplayChanged -= UpdateCurrentDisplay;
        }


        // === dependency properties ===

        // in the hidden sensors window, like SensorRowControl.IsCompact
        public static readonly DependencyProperty IsCompactProperty =
            DependencyProperty.Register(
                nameof(IsCompact),
                typeof(bool),
                typeof(SensorRowHeaderControl),
                new PropertyMetadata(false, OnIsCompactChanged));

        public bool IsCompact
        {
            get => (bool)GetValue(IsCompactProperty);
            set => SetValue(IsCompactProperty, value);
        }

        private static void OnIsCompactChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorRowHeaderControl header) header.UpdateColumns();
        }


        // the name and unit labels of a list that holds no sensors (the fps processes window); the sensor terms
        // when not set
        public static readonly DependencyProperty NameHeaderTextProperty =
            DependencyProperty.Register(
                nameof(NameHeaderText),
                typeof(string),
                typeof(SensorRowHeaderControl),
                new PropertyMetadata(null, OnHeaderTextChanged));

        public string NameHeaderText
        {
            get => (string)GetValue(NameHeaderTextProperty);
            set => SetValue(NameHeaderTextProperty, value);
        }

        public static readonly DependencyProperty UnitHeaderTextProperty =
            DependencyProperty.Register(
                nameof(UnitHeaderText),
                typeof(string),
                typeof(SensorRowHeaderControl),
                new PropertyMetadata(null, OnHeaderTextChanged));

        public string UnitHeaderText
        {
            get => (string)GetValue(UnitHeaderTextProperty);
            set => SetValue(UnitHeaderTextProperty, value);
        }

        private static void OnHeaderTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SensorRowHeaderControl header) header.ApplyHeaderTexts();
        }


        // === private helpers ===

        private void ApplyHeaderTexts()
        {
            if (NameHeaderText != null) NameLabel.Text = NameHeaderText;
            if (UnitHeaderText != null) UnitLabel.Text = UnitHeaderText;
        }

        // the columns of SensorRowControl.UpdateCurrentDisplay; the current label stays over the bar
        private void UpdateCurrentDisplay()
        {
            if (IsCompact) return;

            var display = SettingsService.Instance.SensorListCurrentDisplay;
            LevelColumn.Width = new GridLength(display == SensorListCurrentDisplay.ValueAndBar
                ? SensorRowControl.LevelBarSpan : 0);
            CurrentColumn.MinWidth = display == SensorListCurrentDisplay.Bar
                ? Math.Max(SensorRowControl.CurrentColumnMinWidth, SensorRowControl.LevelBarSpan)
                : SensorRowControl.CurrentColumnMinWidth;

            // bar only: the label ends over the end of the bar
            CurrentLabel.Margin = new Thickness(0, 0, display == SensorListCurrentDisplay.Bar ? SensorRowControl.LevelBarEndGap : 0, 0);
        }

        // the name-only collapse of SensorRowControl.UpdateDisplayState, label for column
        private void UpdateColumns()
        {
            if (!IsCompact) return;

            ThresholdLabel.Visibility = Visibility.Collapsed;
            CurrentLabel.Visibility = Visibility.Collapsed;
            MinimumLabel.Visibility = Visibility.Collapsed;
            MaximumLabel.Visibility = Visibility.Collapsed;
            AverageLabel.Visibility = Visibility.Collapsed;

            CurrentColumn.MinWidth = 0;
            ThresholdColumn.MinWidth = 0;
            MinimumColumn.MinWidth = 0;
            MaximumColumn.MinWidth = 0;
            AverageColumn.MinWidth = 0;

            CurrentColumn.Width = new GridLength(0);
            ThresholdColumn.Width = new GridLength(0);
            MinimumColumn.Width = new GridLength(0);
            MaximumColumn.Width = new GridLength(0);
            AverageColumn.Width = new GridLength(0);

            NameColumn.Width = new GridLength(3, GridUnitType.Star);
            UnitColumn.Width = new GridLength(40);
            UnitLabel.Visibility = Visibility.Visible;
        }
    }
}
