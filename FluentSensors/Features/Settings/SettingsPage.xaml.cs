using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Specialized;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;

using FluentSensors.Common;
using FluentSensors.Persistence.Services;
using FluentSensors.Persistence.Models;
using FluentSensors.Core;
using FluentSensors.Core.Lhm;
using FluentSensors.Core.Startup;
using FluentTaskbarKit.Taskbar;
using FluentSensors.Common.Csv;
using FluentSensors.Common.Localization;
using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;
using FluentSensors.Features.TaskbarWidget;
using FluentSensors.Features.WidgetBoard;


namespace FluentSensors.Features.Settings
{
    public sealed partial class SettingsPage : Page
    {
        // true while the page restores its controls, so the handlers write nothing back
        private bool _isLoading = true;

        // true while this page writes a status readout setting itself, see OnStatusReadoutChanged
        private bool _isWritingStatusReadout;

        // the gear button of the taskbar flyout asked for the taskbar section before the page was loaded
        private bool _isTaskbarSectionScrollPending;

        // the widgets board section was asked for the same way, from the link on the board widget
        private bool _isWidgetBoardSectionScrollPending;

        // the hardware names the LHM expander lists right now, in order; see RebuildEngineHardwareCards
        private List<string> _engineHardwareNames = new();

        // the first card of the LHM expander, kept across the rebuilds of the hardware cards
        private CommunityToolkit.WinUI.Controls.SettingsCard _lhmSourceIconCard;
        private ToggleSwitch _lhmSourceIconToggle;


        // === constructor ===

        public SettingsPage()
        {
            this.InitializeComponent();

            // the saved selections
            RestoreThemeSelection();
            RestoreLanguageSelection();
            RestoreTechnicalTermsSelection();
            RestoreIntervalSelection();
            RestoreEngineWindowsSelection();
            ApplyEngineHeaderIcons();
            RestoreMinimizeToTraySelection();
            RestoreStartupSelection();
            RestoreStatusReadoutSelection();
            RestoreCsvFormatSelection();
            RestoreGraphLineStyleSelection();
            RestoreGraphFillFadeSelection();
            RestoreDataUnitSelection();
            RestoreUnitPrefixSelection();
            RestoreDecimalPlacesSelection();
            RestoreYMaxPositionSelection();
            RestoreTaskbarTextSelection();
            RestoreHardwareIconColorsSelection();

            // the time range lists the pickers share, set from code, since the restores below run before x:Bind would
            // set them
            TaskbarGraphTimeSpanComboBox.ItemsSource = GraphTimeRanges.Taskbar;
            TaskbarFlyoutGraphTimeSpanComboBox.ItemsSource = GraphTimeRanges.Taskbar;
            WidgetBoardGraphTimeSpanComboBox.ItemsSource = GraphTimeRanges.Widget;

            RestoreBackgroundMaterialSettings();
            RestoreCsvBackgroundMaterialSettings();
            RestoreGraphColorSettings();

            // the board needs the package identity of the store build
            WidgetBoardSection.Visibility = AppDistribution.IsPackaged ? Visibility.Visible : Visibility.Collapsed;
            WidgetBoardYAxisExpander.ItemsSource = WidgetBoardService.Instance.Graphs;
            SelectTimeSpanItem(WidgetBoardGraphTimeSpanComboBox, SettingsService.Instance.WidgetBoardGraphTimeSpanSeconds);
            SelectByTag(WidgetBoardGraphColorSourceComboBox, SettingsService.Instance.WidgetBoardGraphColorSource.ToString());
            WidgetBoardGraphColorPicker.SelectedColor = SettingsService.Instance.WidgetBoardGraphCustomColor;

            RestoreTaskbarBackgroundMaterialSettings();
            RestoreTaskbarGraphColorSettings();
            RestoreTaskbarGraphBackgroundSourceSelection();
            RestoreTaskbarGraphTimeSpanSelection();
            RestoreTaskbarGraphWidthSelection();
            RestoreTaskbarSideSlotSelection();
            RestoreTaskbarFlyoutAlignmentSelection();
            RestoreTaskbarFlyoutGraphSelection();
            ApplyFlyoutShortcutButton();
            RestoreLockWidgetPositionSelection();
            RestoreSensorOrderSelection();

            ShowAppDataFolderPath();


            // color picker callbacks
            WidgetBackgroundColorPicker.RegisterPropertyChangedCallback(
                CommunityToolkit.WinUI.Controls.ColorPickerButton.SelectedColorProperty,
                WidgetBackgroundColorPicker_SelectedColorChanged);

            CsvBackgroundColorPicker.RegisterPropertyChangedCallback(
                CommunityToolkit.WinUI.Controls.ColorPickerButton.SelectedColorProperty,
                CsvBackgroundColorPicker_SelectedColorChanged);

            GraphColorPicker.RegisterPropertyChangedCallback(
                CommunityToolkit.WinUI.Controls.ColorPickerButton.SelectedColorProperty,
                GraphColorPicker_SelectedColorChanged);

            WidgetBoardGraphColorPicker.RegisterPropertyChangedCallback(
                CommunityToolkit.WinUI.Controls.ColorPickerButton.SelectedColorProperty,
                WidgetBoardGraphColorPicker_SelectedColorChanged);

            TaskbarBackgroundColorPicker.RegisterPropertyChangedCallback(
                CommunityToolkit.WinUI.Controls.ColorPickerButton.SelectedColorProperty,
                TaskbarBackgroundColorPicker_SelectedColorChanged);

            TaskbarGraphColorPicker.RegisterPropertyChangedCallback(
                CommunityToolkit.WinUI.Controls.ColorPickerButton.SelectedColorProperty,
                TaskbarGraphColorPicker_SelectedColorChanged);

            _isLoading = false;
        }


        // === page lifecycle ===

        // subscribes to the writes from outside this page and re-reads what can change while the page sits in the
        // navigation cache; the title bar toggle, for one, writes the same master setting
        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            SettingsService.Instance.StatusReadoutChanged += OnStatusReadoutChanged;
            OnStatusReadoutChanged();

            // the per edge settings follow the taskbar even while the taskbar widget is closed
            SettingsService.Instance.ActiveTaskbarEdgeChanged += OnActiveTaskbarEdgeChanged;
            var primaryTaskbar = WinTaskbarService.Instance.DiscoverNow().FirstOrDefault();
            if (primaryTaskbar != null)
            {
                SettingsService.Instance.ActiveTaskbarEdge = primaryTaskbar.Edge.ToString();
            }
            OnActiveTaskbarEdgeChanged(SettingsService.Instance.ActiveTaskbarEdge);

            // monitors come and go while the page sits in the navigation cache
            RestoreTaskbarMonitorSelection();

            // the time range pickers in the flyout write the same settings; (the performance page and each widget
            // window keep theirs next to the graphs)
            SettingsService.Instance.TaskbarGraphTimeSpanChanged += OnTimeRangeChanged;
            SettingsService.Instance.TaskbarFlyoutGraphTimeSpanChanged += OnTimeRangeChanged;
            OnTimeRangesChanged();

            // hardware comes and goes while the page sits in the navigation cache
            LhmHardwareTreeService.Instance.HardwareGroups.CollectionChanged += OnHardwareGroupsChanged;
            RebuildEngineHardwareCards();

            if (_isTaskbarSectionScrollPending)
            {
                _isTaskbarSectionScrollPending = false;
                QueueScrollToTaskbarSection();
            }

            if (_isWidgetBoardSectionScrollPending)
            {
                _isWidgetBoardSectionScrollPending = false;
                QueueScrollToSection(WidgetBoardSectionHeader);
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            SettingsService.Instance.StatusReadoutChanged -= OnStatusReadoutChanged;
            SettingsService.Instance.ActiveTaskbarEdgeChanged -= OnActiveTaskbarEdgeChanged;
            SettingsService.Instance.TaskbarGraphTimeSpanChanged -= OnTimeRangeChanged;
            SettingsService.Instance.TaskbarFlyoutGraphTimeSpanChanged -= OnTimeRangeChanged;
            LhmHardwareTreeService.Instance.HardwareGroups.CollectionChanged -= OnHardwareGroupsChanged;
        }

        // the taskbar moved to another edge: the page shows the values of that edge; the side cards only on the left
        // and right edge
        private void OnActiveTaskbarEdgeChanged(string edge)
        {
            TaskbarPositionText.Text = AppStrings.Get($"Settings_TaskbarEdge{edge}");

            bool isVertical = edge is "Left" or "Right";
            var sideVisibility = isVertical ? Visibility.Visible : Visibility.Collapsed;
            TaskbarSideTitleLinesCard.Visibility = sideVisibility;

            // a top or bottom edge picks arrangement and position, a side edge its own position;
            // the alignment card is handled by UpdateTaskbarLabelAlignmentVisibility
            var horizontalVisibility = isVertical ? Visibility.Collapsed : Visibility.Visible;
            TaskbarLabelArrangementComboBox.Visibility = horizontalVisibility;
            TaskbarLabelPositionComboBox.Visibility = horizontalVisibility;
            TaskbarSideLabelPositionComboBox.Visibility = sideVisibility;

            // beside a vertical taskbar the flyout lines up with the top or bottom widget edge; the tags stay Left and
            // Right, the stored value is the same
            TaskbarFlyoutAlignmentLeftItem.Content = AppStrings.Get(
                isVertical ? "Settings_TaskbarFlyoutAlignmentTop" : "Settings_TaskbarFlyoutAlignmentComboBox_Left/Content");
            TaskbarFlyoutAlignmentRightItem.Content = AppStrings.Get(
                isVertical ? "Settings_TaskbarFlyoutAlignmentBottom" : "Settings_TaskbarFlyoutAlignmentComboBox_Right/Content");

            _isLoading = true;
            RestoreTaskbarCardSelection();
            TaskbarFlyoutAlignmentComboBox.SelectedItem = null; // a closed box keeps the old text of a renamed item
            RestoreTaskbarFlyoutAlignmentSelection();
            _isLoading = false;
        }

        // a time range changed, mostly from a picker in the flyout: the combo boxes follow; a write from this page
        // echoes back as a no-op
        private void OnTimeRangesChanged()
        {
            _isLoading = true;
            RestoreTaskbarGraphTimeSpanSelection();
            RestoreTaskbarFlyoutGraphSelection();
            _isLoading = false;
        }

        private void OnTimeRangeChanged(double newTimeSpanSeconds) => OnTimeRangesChanged();

        // the taskbar section at the top, for the gear button of the taskbar flyout; a page that is not loaded yet
        // (first visit, or back from the navigation cache) scrolls once it is
        public void ScrollToTaskbarSection()
        {
            if (IsLoaded) QueueScrollToTaskbarSection();
            else _isTaskbarSectionScrollPending = true;
        }

        public void ScrollToWidgetBoardSection()
        {
            if (IsLoaded) QueueScrollToSection(WidgetBoardSectionHeader);
            else _isWidgetBoardSectionScrollPending = true;
        }

        private void QueueScrollToTaskbarSection() => QueueScrollToSection(TaskbarSectionHeader);

        // at Low priority, after the layout pass; the target reaches up over the header margin, so the gap above the
        // heading stays in view
        private void QueueScrollToSection(FrameworkElement header)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                double gap = header.Margin.Top;
                header.StartBringIntoView(new BringIntoViewOptions
                {
                    TargetRect = new Rect(0, -gap, header.ActualWidth, header.ActualHeight + gap),
                    VerticalAlignmentRatio = 0,
                    AnimationDesired = true
                });
            });
        }

        // a status readout setting changed: the controls follow a write from outside this page;
        // a write from here is skipped (_isWritingStatusReadout), it would reset the control mid handler
        private void OnStatusReadoutChanged()
        {
            if (_isWritingStatusReadout) return;

            _isLoading = true;
            RestoreStatusReadoutSelection();
            _isLoading = false;
        }


        // === general settings ===

        // --- theme ---

        private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is ComboBox comboBox && comboBox.SelectedItem is ComboBoxItem selectedItem)
            {
                string themeTag = selectedItem.Tag?.ToString();

                SettingsService.Instance.AppTheme = themeTag;

                // the window root
                if (this.XamlRoot?.Content is FrameworkElement rootElement)
                {
                    // tag to ElementTheme
                    rootElement.RequestedTheme = themeTag switch
                    {
                        "Light" => ElementTheme.Light,
                        "Dark" => ElementTheme.Dark,
                        _ => ElementTheme.Default
                    };
                }
            }
        }

        private void RestoreThemeSelection()
        {
            string currentTheme = SettingsService.Instance.AppTheme;

            foreach (ComboBoxItem item in ThemeComboBox.Items)
            {
                if (item.Tag?.ToString() == currentTheme)
                {
                    ThemeComboBox.SelectedItem = item;
                    break;
                }
            }
        }

        // --- language ---
        // saved right away, it applies on the next start

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            if (LanguageComboBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;

            SettingsService.Instance.AppLanguage = tag;
            UpdateTechnicalTermsCard();
            UpdateLanguageRestartBar();
        }

        private void RestoreLanguageSelection()
        {
            if (LanguageComboBox.Items.Count == 1)
            {
                foreach (var (tag, name) in AppLanguage.Supported)
                {
                    LanguageComboBox.Items.Add(new ComboBoxItem { Content = name, Tag = tag });
                }
            }

            string current = SettingsService.Instance.AppLanguage;
            SelectByTag(LanguageComboBox, AppLanguage.IsSupported(current) ? current : AppLanguage.SystemDefault);
        }

        // --- technical terms in english ---
        // like the language, saved right away and applied on the next start

        private void TechnicalTermsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;

            SettingsService.Instance.TechnicalTermsInEnglish = TechnicalTermsToggle.IsOn;
            UpdateLanguageRestartBar();
        }

        private void RestoreTechnicalTermsSelection()
        {
            TechnicalTermsToggle.IsOn = SettingsService.Instance.TechnicalTermsInEnglish;
            UpdateTechnicalTermsCard();
            UpdateLanguageRestartBar();
        }

        // the technical terms card is off while the next start runs in english anyway, so both choices can change
        // before one restart;
        // the unchanged setting reads the language actually in use, since Default can resolve to english too
        private void UpdateTechnicalTermsCard()
        {
            string language = AppLanguage.Normalize(SettingsService.Instance.AppLanguage);
            TechnicalTermsCard.IsEnabled = language == AppLanguage.StartupSetting
                ? AppStrings.Get("App_LanguageTag") != "en-US"
                : !AppLanguage.ResolvesToEnglish(language);
        }

        // the restart bar is open while either choice differs from what this process started with; turning a choice
        // back closes it
        private void UpdateLanguageRestartBar()
        {
            var settings = SettingsService.Instance;
            bool languageChanged = AppLanguage.Normalize(settings.AppLanguage) != AppLanguage.StartupSetting;
            bool termsChanged = settings.TechnicalTermsInEnglish != AppTerms.StartedInEnglish;

            bool open = languageChanged || termsChanged;

            // announced like an InfoBar would, once when it opens
            if (open && LanguageRestartBar.Visibility != Visibility.Visible)
            {
                FrameworkElementAutomationPeer.FromElement(LanguageRestartText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
            LanguageRestartBar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        }

        // the settings are flushed before the restart, since the new process reads them before the old one exits
        private void LanguageRestartButton_Click(object sender, RoutedEventArgs e)
        {
            PersistenceService.Instance.FlushAll();
            RestartApp();
        }

        // --- update interval ---

        private void IntervalComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is ComboBox comboBox && comboBox.SelectedItem is ComboBoxItem selectedItem)
            {
                if (selectedItem.Tag != null && int.TryParse(selectedItem.Tag.ToString(), out int newIntervalMs))
                {
                    // applies at runtime
                    HardwareMonitorService.Instance.UpdateIntervalMs = newIntervalMs;
                    SettingsService.Instance.SaveDebounced();
                }
            }
        }

        private void RestoreIntervalSelection()
        {
            int currentInterval = HardwareMonitorService.Instance.UpdateIntervalMs;

            foreach (ComboBoxItem item in IntervalComboBox.Items)
            {
                if (item.Tag?.ToString() == currentInterval.ToString())
                {
                    IntervalComboBox.SelectedItem = item;
                    break;
                }
            }
        }

        // --- engine ---

        // one card per LHM hardware, the switched off ones included (the tree no longer has those)
        // only rebuilt when the list itself changed, so a switch that makes its hardware leave the tree keeps the focus
        private void RebuildEngineHardwareCards()
        {
            var settings = SettingsService.Instance;

            var entries = HardwareMonitorService.Instance.GetHardwareEntries()
                .Select(entry => (entry.Name, Kind: (HardwareGroupKind?)HardwareGroupInfo.GetKind(entry.HardwareType, entry.IsIntegratedGpu)))
                .OrderBy(entry => entry.Kind)
                .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            // switched off and not there right now (an unplugged drive); listed so it can be switched back on
            foreach (string name in settings.DisabledLhmHardware.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase))
            {
                if (!entries.Any(entry => entry.Name == name)) entries.Add((name, null));
            }

            var names = entries.Select(entry => entry.Name).ToList();
            if (names.SequenceEqual(_engineHardwareNames)) return;
            _engineHardwareNames = names;

            EngineLhmExpander.Items.Clear();
            EngineLhmExpander.Items.Add(GetLhmSourceIconCard());

            foreach (var (name, kind) in entries)
            {
                var toggle = new ToggleSwitch
                {
                    IsOn = settings.IsLhmHardwareEnabled(name),
                    OnContent = AppStrings.Get("Common_ToggleSwitch/OnContent"),
                    OffContent = AppStrings.Get("Common_ToggleSwitch/OffContent"),
                    Tag = name
                };
                toggle.Toggled += EngineHardwareToggle_Toggled;

                var card = new CommunityToolkit.WinUI.Controls.SettingsCard { Header = name, Content = toggle };
                if (kind is HardwareGroupKind knownKind)
                {
                    var profile = HardwareGroupInfo.GetProfile(knownKind);
                    card.Description = profile.Label;
                    card.HeaderIcon = new FontIcon { Glyph = profile.IconGlyph };
                }

                EngineLhmExpander.Items.Add(card);
            }
        }

        private void OnHardwareGroupsChanged(object sender, NotifyCollectionChangedEventArgs e) => RebuildEngineHardwareCards();

        private void EngineHardwareToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (sender is not ToggleSwitch { Tag: string hardwareName } toggle) return;

            SettingsService.Instance.SetLhmHardwareEnabled(hardwareName, toggle.IsOn);
        }

        // the two sources carry the icon that marks their sensors everywhere else
        private void ApplyEngineHeaderIcons()
        {
            EngineLhmExpander.HeaderIcon = SensorSourceIcon.CreateIcon(isWindows: false);
            EngineWindowsExpander.HeaderIcon = SensorSourceIcon.CreateIcon(isWindows: true);
        }

        // the source icon card, built once from code like every card of the LHM expander
        private CommunityToolkit.WinUI.Controls.SettingsCard GetLhmSourceIconCard()
        {
            if (_lhmSourceIconCard != null) return _lhmSourceIconCard;

            _lhmSourceIconToggle = new ToggleSwitch
            {
                IsOn = SettingsService.Instance.ShowLhmSourceIcon,
                OnContent = AppStrings.Get("Common_ToggleSwitch/OnContent"),
                OffContent = AppStrings.Get("Common_ToggleSwitch/OffContent")
            };
            _lhmSourceIconToggle.Toggled += (s, e) => SettingsService.Instance.ShowLhmSourceIcon = _lhmSourceIconToggle.IsOn;

            _lhmSourceIconCard = new CommunityToolkit.WinUI.Controls.SettingsCard
            {
                Header = AppStrings.Get("Settings_ShowSourceIconCard/Header"),
                Content = _lhmSourceIconToggle
            };
            return _lhmSourceIconCard;
        }

        private void WinSourceIconToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.ShowWindowsSourceIcon = WinSourceIconToggle.IsOn;
        }

        private void WinStorageSensorsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.WinStorageSensorsEnabled = WinStorageSensorsToggle.IsOn;
        }

        private void WinWlanSensorsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.WinWlanSensorsEnabled = WinWlanSensorsToggle.IsOn;
        }

        private void WinMemorySensorsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.WinMemorySensorsEnabled = WinMemorySensorsToggle.IsOn;
        }

        private void WinDisplayToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.WinDisplayEnabled = WinDisplayToggle.IsOn;
        }

        private void WinFpsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.WinFpsEnabled = WinFpsToggle.IsOn;
        }

        private void RestoreEngineWindowsSelection()
        {
            WinDisplayToggle.IsOn = SettingsService.Instance.WinDisplayEnabled;
            WinFpsToggle.IsOn = SettingsService.Instance.WinFpsEnabled;
            WinStorageSensorsToggle.IsOn = SettingsService.Instance.WinStorageSensorsEnabled;
            WinMemorySensorsToggle.IsOn = SettingsService.Instance.WinMemorySensorsEnabled;
            WinSourceIconToggle.IsOn = SettingsService.Instance.ShowWindowsSourceIcon;
            WinWlanSensorsToggle.IsOn = SettingsService.Instance.WinWlanSensorsEnabled;
        }

        // --- minimize to tray ---

        private void MinimizeToTrayToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.MinimizeToTray = MinimizeToTrayToggle.IsOn;
        }

        private void RestoreMinimizeToTraySelection()
        {
            MinimizeToTrayToggle.IsOn = SettingsService.Instance.MinimizeToTray;
        }


        // --- startup ---

        // the scheduled task decides, not the setting, so a task removed by hand shows as off; the portable build has
        // no autostart (the task would outlive its folder)
        private void RestoreStartupSelection()
        {
            var settings = SettingsService.Instance;

            StartMinimizedToggle.IsOn = settings.StartMinimizedToTray;
            CheckUpdatesToggle.IsOn = settings.CheckUpdatesOnStartup;

            // the landing page is restored above the early return below, since it has nothing to do with autostart
            string currentStartupPage = settings.StartupPage.ToString();
            foreach (ComboBoxItem item in StartupPageComboBox.Items)
            {
                if (item.Tag?.ToString() == currentStartupPage)
                {
                    StartupPageComboBox.SelectedItem = item;
                    break;
                }
            }

            if (!WinAutostartService.IsSupported)
            {
                RunOnStartupCard.Description = AppStrings.Get("Settings_RunOnStartupPortable");
                RunOnStartupToggle.Visibility = Visibility.Collapsed;
                DelayStartupCard.Visibility = Visibility.Collapsed;
                UpdateStartupCardStates();
                return;
            }

            // a task on a moved exe is repaired at app start, not here, so it is fixed without visiting this page
            bool taskExists = WinAutostartService.IsEnabled();
            if (settings.RunOnStartup != taskExists) settings.RunOnStartup = taskExists;

            RunOnStartupToggle.IsOn = taskExists;
            DelayStartupToggle.IsOn = settings.DelayStartup;
            UpdateStartupCardStates();
        }

        // both rows only matter while Windows launches the app: a delay needs the task, start minimized is about the
        // sign-in launch (see MainWindow.StartsHiddenInTray); the portable build has neither
        private void UpdateStartupCardStates()
        {
            bool autostartActive = WinAutostartService.IsSupported && RunOnStartupToggle.IsOn;

            DelayStartupCard.IsEnabled = autostartActive;
            StartMinimizedCard.IsEnabled = autostartActive;
        }

        private async void RunOnStartupToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;

            bool wanted = RunOnStartupToggle.IsOn;
            if (WinAutostartService.Apply(wanted, DelayStartupToggle.IsOn))
            {
                SettingsService.Instance.RunOnStartup = wanted;
                UpdateStartupCardStates();
                return;
            }

            // the task scheduler refused; the switch goes back
            _isLoading = true;
            RunOnStartupToggle.IsOn = !wanted;
            _isLoading = false;
            UpdateStartupCardStates();

            await ShowInfoDialog(AppStrings.Get("Settings_StartupFailedTitle"), AppStrings.Get("Settings_StartupFailedMessage"));
        }

        private async void DelayStartupToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;

            bool wanted = DelayStartupToggle.IsOn;

            // the delay lives in the task trigger, so the task is written again
            if (WinAutostartService.Apply(true, wanted))
            {
                SettingsService.Instance.DelayStartup = wanted;
                return;
            }

            _isLoading = true;
            DelayStartupToggle.IsOn = !wanted;
            _isLoading = false;

            await ShowInfoDialog(AppStrings.Get("Settings_StartupFailedTitle"), AppStrings.Get("Settings_StartupFailedMessage"));
        }

        private void StartMinimizedToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.StartMinimizedToTray = StartMinimizedToggle.IsOn;
        }

        private void CheckUpdatesToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.CheckUpdatesOnStartup = CheckUpdatesToggle.IsOn;
        }

        // --- title bar status readout ---

        private void StatusReadoutToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;

            // the toggle state is read once, since the handler writes two settings
            bool isOn = StatusReadoutToggle.IsOn;
            _isWritingStatusReadout = true;

            // switching on also undoes a collapse from the title bar button, or the readout would stay hidden
            if (isOn) SettingsService.Instance.StatusReadoutCollapsed = false;

            SettingsService.Instance.StatusReadoutEnabled = isOn;
            _isWritingStatusReadout = false;

            UpdateStatusReadoutCardStates();
        }

        private void StatusLhmGroupToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            _isWritingStatusReadout = true;
            SettingsService.Instance.StatusLhmGroupEnabled = StatusLhmGroupToggle.IsOn;
            _isWritingStatusReadout = false;

            UpdateStatusReadoutCardStates();
        }

        private void StatusWindowsGroupToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            _isWritingStatusReadout = true;
            SettingsService.Instance.StatusWindowsGroupEnabled = StatusWindowsGroupToggle.IsOn;
            _isWritingStatusReadout = false;

            UpdateStatusReadoutCardStates();
        }

        // takes effect on the next launch; MainWindow reads it once at the splash reveal
        private void StartupPageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (StartupPageComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out StartupPage page))
            {
                SettingsService.Instance.StartupPage = page;
            }
        }

        private void StatusGroupOrderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (StatusGroupOrderComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out StatusGroupOrder order))
            {
                _isWritingStatusReadout = true;
                SettingsService.Instance.StatusGroupOrder = order;
                _isWritingStatusReadout = false;
            }
        }

        private void RestoreStatusReadoutSelection()
        {
            StatusReadoutToggle.IsOn = SettingsService.Instance.StatusReadoutEnabled;
            StatusLhmGroupToggle.IsOn = SettingsService.Instance.StatusLhmGroupEnabled;
            StatusWindowsGroupToggle.IsOn = SettingsService.Instance.StatusWindowsGroupEnabled;

            string currentOrder = SettingsService.Instance.StatusGroupOrder.ToString();
            foreach (ComboBoxItem item in StatusGroupOrderComboBox.Items)
            {
                if (item.Tag?.ToString() == currentOrder)
                {
                    StatusGroupOrderComboBox.SelectedItem = item;
                    break;
                }
            }

            UpdateStatusReadoutCardStates();
        }

        // the rows below the master toggle need it on, and an order needs both readouts shown
        private void UpdateStatusReadoutCardStates()
        {
            bool readoutEnabled = StatusReadoutToggle.IsOn;

            StatusLhmGroupCard.IsEnabled = readoutEnabled;
            StatusWindowsGroupCard.IsEnabled = readoutEnabled;
            StatusGroupOrderCard.IsEnabled = readoutEnabled && StatusLhmGroupToggle.IsOn && StatusWindowsGroupToggle.IsOn;
        }

        // --- csv format ---
        // read only when a recording starts, so a switch never touches an open file

        private void CsvNumberFormatComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (CsvNumberFormatComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out CsvNumberFormat format))
            {
                SettingsService.Instance.CsvNumberFormat = format;
            }

            UpdateCsvFormatExample();
        }

        private void CsvDecimalPlacesComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (CsvDecimalPlacesComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && int.TryParse(tag, out int places))
            {
                SettingsService.Instance.CsvDecimalPlaces = places;
            }

            UpdateCsvFormatExample();
        }

        private void CsvIncludeUnitsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;

            SettingsService.Instance.CsvIncludeUnits = CsvIncludeUnitsToggle.IsOn;

            UpdateCsvFormatExample();
        }

        private void CsvPauseSeamComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (CsvPauseSeamComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out CsvPauseSeam seam))
            {
                SettingsService.Instance.CsvPauseSeam = seam;
            }
        }

        private void RestoreCsvFormatSelection()
        {
            var settings = SettingsService.Instance;

            SelectByTag(CsvNumberFormatComboBox, settings.CsvNumberFormat.ToString());
            SelectByTag(CsvDecimalPlacesComboBox, settings.CsvDecimalPlaces.ToString());
            SelectByTag(CsvPauseSeamComboBox, settings.CsvPauseSeam.ToString());

            CsvIncludeUnitsToggle.IsOn = settings.CsvIncludeUnits;

            UpdateCsvFormatExample();
        }

        // one sample row for all four options, built through the CsvRowFormat and SensorUnitFormatter a recording uses,
        // so it never drifts from the file
        private void UpdateCsvFormatExample()
        {
            var format = CsvRowFormat.Resolve();

            string clock = format.FormatValue(2515.862, SensorUnitFormatter.GetRawUnit("Clock"));
            string temperature = format.FormatValue(41.375, SensorUnitFormatter.GetRawUnit("Temperature"));

            CsvFormatExampleTextBlock.Text = clock + format.Separator + temperature;
        }

        // the entry whose Tag matches, for every combo box restored from a single value
        private static void SelectByTag(ComboBox comboBox, string tag)
        {
            foreach (ComboBoxItem item in comboBox.Items)
            {
                if (item.Tag?.ToString() == tag)
                {
                    comboBox.SelectedItem = item;
                    return;
                }
            }
        }

        // --- graph line style ---
        // stepline or smooth; one global switch for every graph

        private void GraphLineStyleComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (GraphLineStyleComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out GraphLineStyle style))
            {
                SettingsService.Instance.GraphLineStyle = style;
            }
        }

        private void RestoreGraphLineStyleSelection()
        {
            string current = SettingsService.Instance.GraphLineStyle.ToString();

            foreach (ComboBoxItem item in GraphLineStyleComboBox.Items)
            {
                if (item.Tag?.ToString() == current)
                {
                    GraphLineStyleComboBox.SelectedItem = item;
                    break;
                }
            }
        }

        // --- graph fill fade ---
        // the area under the line, the second global graph switch

        private void GraphFillComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (GraphFillComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.GraphFillFade = tag == "Fade";
            }
        }

        private void RestoreGraphFillFadeSelection()
        {
            SelectByTag(GraphFillComboBox, SettingsService.Instance.GraphFillFade ? "Fade" : "Solid");
        }

        // --- data units ---
        // bytes or bits, separately for sizes and speeds, so a network speed reads Mbit/s while memory stays in MB

        private void DataSizeUnitComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (DataSizeUnitComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out DataUnitBasis basis))
            {
                SettingsService.Instance.DataSizeUnitBasis = basis;
                FillPrefixComboBox(DataSizePrefixComboBox, "SmallData", SettingsService.Instance.DataSizeUnitPrefix);
            }
        }

        private void DataSpeedUnitComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (DataSpeedUnitComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out DataUnitBasis basis))
            {
                SettingsService.Instance.DataSpeedUnitBasis = basis;
                FillPrefixComboBox(DataSpeedPrefixComboBox, "Throughput", SettingsService.Instance.DataSpeedUnitPrefix);
            }
        }

        private void RestoreDataUnitSelection()
        {
            SelectByTag(DataSizeUnitComboBox, SettingsService.Instance.DataSizeUnitBasis.ToString());
            SelectByTag(DataSpeedUnitComboBox, SettingsService.Instance.DataSpeedUnitBasis.ToString());
        }

        // --- decimal places per surface ---
        // Auto (null) or a fixed count; the csv recording keeps its own card and handler, the sensors and graphs pages
        // set theirs in their view menu (ViewOptionsMenu)

        private void DecimalPlacesComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is not ComboBox comboBox || comboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;
            int? decimals = int.TryParse(tag, out int places) ? places : null;

            var settings = SettingsService.Instance;
            if (comboBox == TaskbarDecimalPlacesComboBox) settings.TaskbarDecimalPlaces = decimals;
            else if (comboBox == TaskbarFlyoutDecimalPlacesComboBox) settings.TaskbarFlyoutDecimalPlaces = decimals;
            else if (comboBox == WidgetDecimalPlacesComboBox) settings.WidgetDecimalPlaces = decimals;
        }

        private void RestoreDecimalPlacesSelection()
        {
            var settings = SettingsService.Instance;
            SelectByTag(TaskbarDecimalPlacesComboBox, settings.TaskbarDecimalPlaces?.ToString() ?? "Auto");
            SelectByTag(TaskbarFlyoutDecimalPlacesComboBox, settings.TaskbarFlyoutDecimalPlaces?.ToString() ?? "Auto");
            SelectByTag(WidgetDecimalPlacesComboBox, settings.WidgetDecimalPlaces?.ToString() ?? "Auto");
        }

        // --- unit per category ---
        // Automatic plus the units of the category in the active data unit (KB or kbit); one sensor type stands for
        // each category, the tag is the UnitPrefix

        private void UnitPrefixComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is not ComboBox comboBox || comboBox.SelectedItem is not ComboBoxItem item
                || item.Tag is not string tag || !Enum.TryParse(tag, out UnitPrefix prefix)) return;

            var settings = SettingsService.Instance;
            if (comboBox == DataSizePrefixComboBox) settings.DataSizeUnitPrefix = prefix;
            else if (comboBox == DataSpeedPrefixComboBox) settings.DataSpeedUnitPrefix = prefix;
            else if (comboBox == ClockPrefixComboBox) settings.ClockUnitPrefix = prefix;
            else if (comboBox == PowerPrefixComboBox) settings.PowerUnitPrefix = prefix;
            else if (comboBox == CurrentPrefixComboBox) settings.CurrentUnitPrefix = prefix;
        }

        private void RestoreUnitPrefixSelection()
        {
            var settings = SettingsService.Instance;
            FillPrefixComboBox(DataSizePrefixComboBox, "SmallData", settings.DataSizeUnitPrefix);
            FillPrefixComboBox(DataSpeedPrefixComboBox, "Throughput", settings.DataSpeedUnitPrefix);
            FillPrefixComboBox(ClockPrefixComboBox, "Clock", settings.ClockUnitPrefix);
            FillPrefixComboBox(PowerPrefixComboBox, "Power", settings.PowerUnitPrefix);
            FillPrefixComboBox(CurrentPrefixComboBox, "Current", settings.CurrentUnitPrefix);
        }

        // fills a unit combo box; also called on a byte / bit switch, which renames the units
        private void FillPrefixComboBox(ComboBox comboBox, string sensorType, UnitPrefix selected)
        {
            bool wasLoading = _isLoading;
            _isLoading = true; // clearing and selecting raise SelectionChanged

            comboBox.Items.Clear();
            comboBox.Items.Add(new ComboBoxItem { Content = AppStrings.Get("Settings_UnitPrefixAuto"), Tag = nameof(UnitPrefix.Auto) });
            foreach (var (prefix, unit) in SensorUnitFormatter.GetSelectableUnits(sensorType))
            {
                comboBox.Items.Add(new ComboBoxItem { Content = unit, Tag = prefix.ToString() });
            }
            SelectByTag(comboBox, selected.ToString());

            _isLoading = wasLoading;
        }

        // --- hardware icon colors ---

        // every hardware category glyph:
        // - start page tiles
        // - sensor list and hidden sensor group headers
        // - hardware view headers
        // (graph colors have their own source per surface)
        private void HardwareIconColorsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;

            SettingsService.Instance.UseHardwareIconColors = HardwareIconColorsToggle.IsOn;
        }

        private void RestoreHardwareIconColorsSelection()
        {
            HardwareIconColorsToggle.IsOn = SettingsService.Instance.UseHardwareIconColors;
        }


        // === widget appearance settings ===

        // --- background material ---

        private void BackdropComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (BackdropComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out BackdropMaterial material))
            {
                SettingsService.Instance.BackgroundMaterial = material;
            }

            UpdateBackgroundMaterialCardStates();
        }

        // the material decides which rows apply:
        // - the opacity sliders are custom acrylic only
        // - a color source only exists for custom acrylic and solid (mica and system acrylic bring their own)
        // - the picker follows its source
        private void UpdateBackgroundMaterialCardStates()
        {
            ApplyMaterialCardStates(SettingsService.Instance.BackgroundMaterial,
                TintOpacityCard, LuminosityOpacityCard, BackgroundColorSourceCard);
            WidgetBackgroundColorPicker.IsEnabled = !SettingsService.Instance.UseAccentColor;
        }

        private static void ApplyMaterialCardStates(
            BackdropMaterial material, Control tintOpacityCard, Control luminosityOpacityCard, Control colorSourceCard)
        {
            tintOpacityCard.IsEnabled = material == BackdropMaterial.CustomAcrylic;
            luminosityOpacityCard.IsEnabled = material == BackdropMaterial.CustomAcrylic;
            colorSourceCard.IsEnabled = material is BackdropMaterial.CustomAcrylic or BackdropMaterial.Solid;
        }

        private void BackgroundColorSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (BackgroundColorSourceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.UseAccentColor = (tag == "Accent");
            }

            UpdateBackgroundMaterialCardStates();
        }

        private void TintSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.TintOpacity = (float)e.NewValue;
        }

        private void LuminositySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.LuminosityOpacity = (float)e.NewValue;
        }

        private void WidgetBackgroundColorPicker_SelectedColorChanged(DependencyObject sender, DependencyProperty dp)
        {
            if (_isLoading) return;

            if (sender is CommunityToolkit.WinUI.Controls.ColorPickerButton colorPicker)
            {
                // a picked color switches the source to custom
                SettingsService.Instance.UseAccentColor = false;
                BackgroundColorSourceComboBox.SelectedIndex = 1;

                SettingsService.Instance.CustomTintColor = colorPicker.SelectedColor;
                UpdateBackgroundMaterialCardStates();
            }
        }

        private void RestoreBackgroundMaterialSettings()
        {
            BackgroundColorSourceComboBox.SelectedIndex = SettingsService.Instance.UseAccentColor ? 0 : 1;

            SelectByTag(BackdropComboBox, SettingsService.Instance.BackgroundMaterial.ToString());

            TintSlider.Value = SettingsService.Instance.TintOpacity;
            LuminositySlider.Value = SettingsService.Instance.LuminosityOpacity;
            WidgetBackgroundColorPicker.SelectedColor = SettingsService.Instance.CustomTintColor;

            UpdateBackgroundMaterialCardStates();
        }

        // --- graph ---

        private void GraphColorSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GraphColorSourceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out GraphColorSource source))
            {
                SettingsService.Instance.GraphColorSource = source;
            }

            UpdateGraphColorPickerStates();
        }

        // a picker only while its selector says custom
        private void UpdateGraphColorPickerStates()
        {
            GraphColorPicker.IsEnabled = SettingsService.Instance.GraphColorSource == GraphColorSource.Custom;
            WidgetBoardGraphColorPicker.IsEnabled = SettingsService.Instance.WidgetBoardGraphColorSource == GraphColorSource.Custom;
            TaskbarGraphColorPicker.IsEnabled = SettingsService.Instance.TaskbarGraphColorSource == GraphColorSource.Custom;
        }
        private void GraphColorPicker_SelectedColorChanged(DependencyObject sender, DependencyProperty dp)
        {
            if (_isLoading) return;

            if (sender is CommunityToolkit.WinUI.Controls.ColorPickerButton colorPicker)
            {
                // a picked color switches the source to custom
                SettingsService.Instance.GraphColorSource = GraphColorSource.Custom;
                SelectByTag(GraphColorSourceComboBox, nameof(GraphColorSource.Custom));

                SettingsService.Instance.GraphCustomColor = colorPicker.SelectedColor;
                UpdateGraphColorPickerStates();
            }
        }

        private void RestoreGraphColorSettings()
        {
            SelectByTag(GraphColorSourceComboBox, SettingsService.Instance.GraphColorSource.ToString());
            GraphColorPicker.SelectedColor = SettingsService.Instance.GraphCustomColor;

            UpdateGraphColorPickerStates();
        }


        // === csv logger appearance settings ===

        // --- background material ---
        // the same rules as the widget window, its own values

        private void CsvBackdropComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CsvBackdropComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out BackdropMaterial material))
            {
                SettingsService.Instance.CsvBackgroundMaterial = material;
            }

            UpdateCsvBackgroundMaterialCardStates();
        }

        private void UpdateCsvBackgroundMaterialCardStates()
        {
            ApplyMaterialCardStates(SettingsService.Instance.CsvBackgroundMaterial,
                CsvTintOpacityCard, CsvLuminosityOpacityCard, CsvBackgroundColorSourceCard);
            CsvBackgroundColorPicker.IsEnabled = !SettingsService.Instance.CsvUseAccentColor;
        }

        private void CsvBackgroundColorSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CsvBackgroundColorSourceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.CsvUseAccentColor = (tag == "Accent");
            }

            UpdateCsvBackgroundMaterialCardStates();
        }

        private void CsvTintSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.CsvTintOpacity = (float)e.NewValue;
        }

        private void CsvLuminositySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.CsvLuminosityOpacity = (float)e.NewValue;
        }

        private void CsvBackgroundColorPicker_SelectedColorChanged(DependencyObject sender, DependencyProperty dp)
        {
            if (_isLoading) return;

            if (sender is CommunityToolkit.WinUI.Controls.ColorPickerButton colorPicker)
            {
                // a picked color switches the source to custom
                SettingsService.Instance.CsvUseAccentColor = false;
                CsvBackgroundColorSourceComboBox.SelectedIndex = 1;

                SettingsService.Instance.CsvCustomTintColor = colorPicker.SelectedColor;
                UpdateCsvBackgroundMaterialCardStates();
            }
        }

        private void RestoreCsvBackgroundMaterialSettings()
        {
            CsvBackgroundColorSourceComboBox.SelectedIndex = SettingsService.Instance.CsvUseAccentColor ? 0 : 1;
            SelectByTag(CsvBackdropComboBox, SettingsService.Instance.CsvBackgroundMaterial.ToString());

            CsvTintSlider.Value = SettingsService.Instance.CsvTintOpacity;
            CsvLuminositySlider.Value = SettingsService.Instance.CsvLuminosityOpacity;
            CsvBackgroundColorPicker.SelectedColor = SettingsService.Instance.CsvCustomTintColor;

            UpdateCsvBackgroundMaterialCardStates();
        }


        // === taskbar & flyout appearance settings ===

        // nothing selected for a value the list does not have
        private static void SelectTimeSpanItem(ComboBox comboBox, double timeSpanSeconds)
        {
            comboBox.SelectedItem = GraphTimeRanges.Find(comboBox.ItemsSource as IReadOnlyList<GraphTimeRange>, timeSpanSeconds);
        }

        // --- background material ---

        private void TaskbarBackdropComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TaskbarBackdropComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out BackdropMaterial material))
            {
                SettingsService.Instance.TaskbarBackgroundMaterial = material;
            }

            UpdateTaskbarBackgroundMaterialCardStates();
        }

        // the material decides which rows apply, the same rules as the widget window, see
        // UpdateBackgroundMaterialCardStates
        private void UpdateTaskbarBackgroundMaterialCardStates()
        {
            ApplyMaterialCardStates(SettingsService.Instance.TaskbarBackgroundMaterial,
                TaskbarTintOpacityCard, TaskbarLuminosityOpacityCard, TaskbarBackgroundColorSourceCard);
            TaskbarBackgroundColorPicker.IsEnabled = !SettingsService.Instance.TaskbarUseAccentColor;
        }

        private void TaskbarBackgroundColorSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TaskbarBackgroundColorSourceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarUseAccentColor = (tag == "Accent");
            }

            UpdateTaskbarBackgroundMaterialCardStates();
        }

        private void TaskbarTintSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.TaskbarTintOpacity = (float)e.NewValue;
        }

        private void TaskbarLuminositySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            SettingsService.Instance.TaskbarLuminosityOpacity = (float)e.NewValue;
        }

        private void TaskbarBackgroundColorPicker_SelectedColorChanged(DependencyObject sender, DependencyProperty dp)
        {
            if (_isLoading) return;

            if (sender is CommunityToolkit.WinUI.Controls.ColorPickerButton colorPicker)
            {
                SettingsService.Instance.TaskbarUseAccentColor = false;
                TaskbarBackgroundColorSourceComboBox.SelectedIndex = 1;
                SettingsService.Instance.TaskbarCustomTintColor = colorPicker.SelectedColor;
                UpdateTaskbarBackgroundMaterialCardStates();
            }
        }

        private void RestoreTaskbarBackgroundMaterialSettings()
        {
            TaskbarBackgroundColorSourceComboBox.SelectedIndex = SettingsService.Instance.TaskbarUseAccentColor ? 0 : 1;

            SelectByTag(TaskbarBackdropComboBox, SettingsService.Instance.TaskbarBackgroundMaterial.ToString());

            TaskbarTintSlider.Value = SettingsService.Instance.TaskbarTintOpacity;
            TaskbarLuminositySlider.Value = SettingsService.Instance.TaskbarLuminosityOpacity;
            TaskbarBackgroundColorPicker.SelectedColor = SettingsService.Instance.TaskbarCustomTintColor;

            UpdateTaskbarBackgroundMaterialCardStates();
        }

        // --- card ---
        // graph or compact card per edge; every setting in the taskbar graph expander belongs to the picked card

        private void TaskbarCardKindComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarCardKindComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarCompactCards = tag == "Compact";

                _isLoading = true;
                RestoreTaskbarCardSelection();
                _isLoading = false;
            }
        }

        // the values of the active card on the active edge; blur, time range and graph direction only for the graph
        private void RestoreTaskbarCardSelection()
        {
            var settings = SettingsService.Instance;
            bool isCompact = settings.TaskbarCompactCards;
            bool isVertical = settings.ActiveTaskbarEdge is "Left" or "Right";

            SelectByTag(TaskbarCardKindComboBox, isCompact ? "Compact" : "Graph");
            TaskbarGraphBlurCard.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
            TaskbarGraphTimeRangeCard.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible; // a level bar shows the newest value only
            TaskbarSideGraphDirectionCard.Visibility = isVertical && !isCompact ? Visibility.Visible : Visibility.Collapsed;

            RestoreTaskbarGraphColorSettings();
            RestoreTaskbarGraphBackgroundSourceSelection();
            RestoreTaskbarGraphTimeSpanSelection();
            RestoreTaskbarGraphWidthSelection();
            RestoreTaskbarSideSlotSelection();
            RestoreTaskbarTextSelection();
            SelectByTag(TaskbarDecimalPlacesComboBox, settings.TaskbarDecimalPlaces?.ToString() ?? "Auto");
        }

        // --- graph ---

        private void TaskbarGraphColorSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TaskbarGraphColorSourceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out GraphColorSource source))
            {
                SettingsService.Instance.TaskbarGraphColorSource = source;
            }

            UpdateGraphColorPickerStates();
        }

        private void TaskbarGraphColorPicker_SelectedColorChanged(DependencyObject sender, DependencyProperty dp)
        {
            if (_isLoading) return;

            if (sender is CommunityToolkit.WinUI.Controls.ColorPickerButton colorPicker)
            {
                SettingsService.Instance.TaskbarGraphColorSource = GraphColorSource.Custom;
                SelectByTag(TaskbarGraphColorSourceComboBox, nameof(GraphColorSource.Custom));
                SettingsService.Instance.TaskbarGraphCustomColor = colorPicker.SelectedColor;
                UpdateGraphColorPickerStates();
            }
        }

        private void TaskbarGraphBackgroundSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TaskbarGraphBackgroundSourceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarUseTransparentGraphBackground = (tag == "Transparent");
            }
        }

        private void TaskbarGraphTimeSpanComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is ComboBox comboBox && comboBox.SelectedItem is GraphTimeRange option)
            {
                SettingsService.Instance.TaskbarGraphTimeSpanSeconds = option.Seconds;
            }
        }

        private void RestoreTaskbarGraphColorSettings()
        {
            SelectByTag(TaskbarGraphColorSourceComboBox, SettingsService.Instance.TaskbarGraphColorSource.ToString());
            TaskbarGraphColorPicker.SelectedColor = SettingsService.Instance.TaskbarGraphCustomColor;

            UpdateGraphColorPickerStates();
        }

        private void RestoreTaskbarGraphBackgroundSourceSelection()
        {
            TaskbarGraphBackgroundSourceComboBox.SelectedIndex =
                SettingsService.Instance.TaskbarUseTransparentGraphBackground ? 1 : 0;
        }

        private void RestoreTaskbarGraphTimeSpanSelection()
        {
            SelectTimeSpanItem(TaskbarGraphTimeSpanComboBox, SettingsService.Instance.TaskbarGraphTimeSpanSeconds);
        }

        private void TaskbarGraphWidthSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.TaskbarGraphWidthDip = (int)e.NewValue;
        }

        private void RestoreTaskbarGraphWidthSelection()
        {
            TaskbarGraphWidthSlider.Value = SettingsService.Instance.TaskbarGraphWidthDip;
        }

        // --- taskbar text ---
        // size, SemiBold value, arrangement, position and side of the active card

        private void TaskbarLabelFontSizeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarLabelFontSizeComboBox.SelectedItem is ComboBoxItem item && double.TryParse(item.Tag?.ToString(), out double size))
            {
                SettingsService.Instance.TaskbarLabelFontSize = size;
            }
        }

        private void TaskbarValueSemiBoldToggle_Click(object sender, RoutedEventArgs e)
        {
            SettingsService.Instance.TaskbarValueSemiBold = TaskbarValueSemiBoldToggle.IsChecked == true;
        }

        private void TaskbarLabelArrangementComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarLabelArrangementComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarLabelArrangement = tag;
                UpdateTaskbarLabelAlignmentVisibility();
            }
        }

        private void TaskbarLabelPositionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarLabelPositionComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarLabelPosition = tag;
            }
        }

        private void TaskbarSideLabelPositionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarSideLabelPositionComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarSideLabelPosition = tag;
            }
        }

        private void TaskbarLabelAlignmentComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarLabelAlignmentComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarLabelAlignment = tag;
            }
        }

        private void RestoreTaskbarTextSelection()
        {
            var settings = SettingsService.Instance;
            SelectByTag(TaskbarLabelFontSizeComboBox, settings.TaskbarLabelFontSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
            TaskbarValueSemiBoldToggle.IsChecked = settings.TaskbarValueSemiBold;
            SelectByTag(TaskbarLabelArrangementComboBox, settings.TaskbarLabelArrangement);
            SelectByTag(TaskbarLabelPositionComboBox, settings.TaskbarLabelPosition);
            SelectByTag(TaskbarSideLabelPositionComboBox, settings.TaskbarSideLabelPosition);
            SelectByTag(TaskbarLabelAlignmentComboBox, settings.TaskbarLabelAlignment);
            TaskbarGraphBlurToggle.IsOn = settings.TaskbarGraphBlur;
            UpdateTaskbarLabelAlignmentVisibility();
        }

        // the side only matters for stacked text, and always on a side edge
        private void UpdateTaskbarLabelAlignmentVisibility()
        {
            bool isVertical = SettingsService.Instance.ActiveTaskbarEdge is "Left" or "Right";
            bool isStacked = SettingsService.Instance.TaskbarLabelArrangement == "Stacked";
            TaskbarLabelAlignmentComboBox.Visibility = isVertical || isStacked ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TaskbarGraphBlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.TaskbarGraphBlur = TaskbarGraphBlurToggle.IsOn;
        }

        // --- y-axis maximum per surface ---
        // beside the title (Title) or beside the value (Value) in the status row of a graph; the graphs page sets its
        // own in its view menu

        private void YMaxPositionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is not ComboBox comboBox || comboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;
            bool besideValue = tag == "Value";

            var settings = SettingsService.Instance;
            if (comboBox == TaskbarFlyoutYMaxPositionComboBox) settings.TaskbarFlyoutYMaxBesideValue = besideValue;
            else if (comboBox == WidgetYMaxPositionComboBox) settings.WidgetYMaxBesideValue = besideValue;
        }

        private void RestoreYMaxPositionSelection()
        {
            var settings = SettingsService.Instance;
            SelectByTag(TaskbarFlyoutYMaxPositionComboBox, settings.TaskbarFlyoutYMaxBesideValue ? "Value" : "Title");
            SelectByTag(WidgetYMaxPositionComboBox, settings.WidgetYMaxBesideValue ? "Value" : "Title");
        }

        // --- sensor order per surface ---
        // the hardware order (Default) or the sorted order (Custom) of the desktop widgets and of the taskbar widget

        private void SensorOrderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is not ComboBox comboBox || comboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;
            bool isCustom = tag == "Custom";

            var settings = SettingsService.Instance;
            if (comboBox == WidgetSensorOrderComboBox) settings.WidgetCustomSensorOrder = isCustom;
            else if (comboBox == TaskbarSensorOrderComboBox) settings.TaskbarCustomSensorOrder = isCustom;
        }

        private void RestoreSensorOrderSelection()
        {
            var settings = SettingsService.Instance;
            SelectByTag(WidgetSensorOrderComboBox, settings.WidgetCustomSensorOrder ? "Custom" : "Default");
            SelectByTag(TaskbarSensorOrderComboBox, settings.TaskbarCustomSensorOrder ? "Custom" : "Default");
        }

        // --- slot layout on a side taskbar ---

        private void TaskbarSideGraphDirectionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarSideGraphDirectionComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarSideGraphDirection = tag;
            }
        }

        private void TaskbarSideTitleLinesComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarSideTitleLinesComboBox.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int lines))
            {
                SettingsService.Instance.TaskbarSideTitleLines = lines;
            }
        }

        private void RestoreTaskbarSideSlotSelection()
        {
            SelectByTag(TaskbarSideGraphDirectionComboBox, SettingsService.Instance.TaskbarSideGraphDirection);
            SelectByTag(TaskbarSideTitleLinesComboBox, SettingsService.Instance.TaskbarSideTitleLines.ToString());
        }

        // --- flyout alignment over the widget ---

        private void TaskbarFlyoutAlignmentComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (TaskbarFlyoutAlignmentComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                SettingsService.Instance.TaskbarFlyoutAlignment = tag;
            }
        }

        private void RestoreTaskbarFlyoutAlignmentSelection()
        {
            string currentAlignment = SettingsService.Instance.TaskbarFlyoutAlignment;

            foreach (ComboBoxItem item in TaskbarFlyoutAlignmentComboBox.Items)
            {
                if (item.Tag?.ToString() == currentAlignment)
                {
                    TaskbarFlyoutAlignmentComboBox.SelectedItem = item;
                    break;
                }
            }
        }

        // --- widgets board graphs ---

        private void WidgetBoardGraphColorSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (WidgetBoardGraphColorSourceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
                && Enum.TryParse(tag, out GraphColorSource source))
            {
                SettingsService.Instance.WidgetBoardGraphColorSource = source;
            }

            UpdateGraphColorPickerStates();
        }

        private void WidgetBoardGraphColorPicker_SelectedColorChanged(DependencyObject sender, DependencyProperty dp)
        {
            if (_isLoading) return;

            if (sender is CommunityToolkit.WinUI.Controls.ColorPickerButton colorPicker)
            {
                SettingsService.Instance.WidgetBoardGraphColorSource = GraphColorSource.Custom;
                SelectByTag(WidgetBoardGraphColorSourceComboBox, nameof(GraphColorSource.Custom));
                SettingsService.Instance.WidgetBoardGraphCustomColor = colorPicker.SelectedColor;
                UpdateGraphColorPickerStates();
            }
        }

        private void WidgetBoardGraphTimeSpanComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is ComboBox comboBox && comboBox.SelectedItem is GraphTimeRange option)
            {
                SettingsService.Instance.WidgetBoardGraphTimeSpanSeconds = option.Seconds;
            }
        }

        // --- flyout graphs ---
        // one time range and one slot height for every edge

        private void TaskbarFlyoutGraphTimeSpanComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            if (sender is ComboBox comboBox && comboBox.SelectedItem is GraphTimeRange option)
            {
                SettingsService.Instance.TaskbarFlyoutGraphTimeSpanSeconds = option.Seconds;
            }
        }

        private void TaskbarFlyoutGraphHeightSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.TaskbarFlyoutGraphHeightDip = e.NewValue;
        }

        private void RestoreTaskbarFlyoutGraphSelection()
        {
            SelectTimeSpanItem(TaskbarFlyoutGraphTimeSpanComboBox, SettingsService.Instance.TaskbarFlyoutGraphTimeSpanSeconds);
            TaskbarFlyoutGraphHeightSlider.Value = SettingsService.Instance.TaskbarFlyoutGraphHeightDip;
        }

        // --- flyout shortcut ---

        // opens the dialog that records a new shortcut; the registered one is suspended meanwhile, or it would swallow
        // the keys
        private async void FlyoutShortcutButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new FlyoutShortcutDialog(SettingsService.Instance.TaskbarFlyoutShortcut)
            {
                XamlRoot = this.XamlRoot,
                RequestedTheme = DialogTheme.For(this.XamlRoot)
            };

            FlyoutShortcutRegistration.SetSuspended(true);
            try
            {
                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    SettingsService.Instance.TaskbarFlyoutShortcut = dialog.Shortcut;
                    ApplyFlyoutShortcutButton();
                }
            }
            finally
            {
                FlyoutShortcutRegistration.SetSuspended(false);
            }
        }

        // the keys or "None"; the name says the same for a screen reader
        private void ApplyFlyoutShortcutButton()
        {
            var shortcut = SettingsService.Instance.TaskbarFlyoutShortcut;
            var keys = shortcut != null ? WinHotkeyService.FormatKeys(shortcut.Modifiers, shortcut.VirtualKey) : new List<string>();

            FlyoutShortcutDialog.FillKeys(FlyoutShortcutKeysPanel, keys, (Style)FlyoutShortcutKeysPanel.Resources["ShortcutKeyStyle"]);
            FlyoutShortcutNoneText.Visibility = shortcut == null ? Visibility.Visible : Visibility.Collapsed;

            string text = shortcut != null ? string.Join("+", keys) : AppStrings.Get("Settings_FlyoutShortcutNone");
            AutomationProperties.SetName(FlyoutShortcutButton, AppStrings.Format("Settings_FlyoutShortcutName", text));
        }

        // --- widget drag lock ---

        private void LockWidgetPositionToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            SettingsService.Instance.TaskbarWidgetPositionLocked = LockWidgetPositionToggle.IsOn;
        }

        private void RestoreLockWidgetPositionSelection()
        {
            LockWidgetPositionToggle.IsOn = SettingsService.Instance.TaskbarWidgetPositionLocked;
            TaskbarWidgetPositionComboBox.SelectedIndex = SettingsService.Instance.TaskbarWidgetBeforeTray ? 0 : 1;
            UpdateLockWidgetPositionAvailability();
        }

        // --- widget monitors ---
        // one switch per active monitor; one without a taskbar (taskbars on the main display only) cannot be switched
        // on, and the last monitor with a taskbar cannot be switched off; a choice for a monitor that is not connected
        // stays saved

        private bool _isRestoringMonitors;

        private void RestoreTaskbarMonitorSelection()
        {
            var monitors = WinDisplayMonitors.GetAll();
            var taskbarMonitors = WinTaskbarService.Instance.DiscoverNow().Select(t => t.Monitor).ToHashSet();
            var chosen = EffectiveTaskbarMonitors(monitors);

            _isRestoringMonitors = true;
            TaskbarWidgetMonitorsExpander.Items.Clear();
            for (int i = 0; i < monitors.Count; i++)
            {
                var monitor = monitors[i];
                bool hasTaskbar = taskbarMonitors.Contains(monitor.Handle);

                var toggle = new ToggleSwitch
                {
                    IsOn = hasTaskbar && chosen.Contains(monitor.Key),
                    IsEnabled = hasTaskbar,
                    OnContent = AppStrings.Get("Common_ToggleSwitch/OnContent"),
                    OffContent = AppStrings.Get("Common_ToggleSwitch/OffContent"),
                    Tag = monitor.Key
                };
                toggle.Toggled += TaskbarMonitorToggle_Toggled;

                var card = new CommunityToolkit.WinUI.Controls.SettingsCard
                {
                    Header = string.IsNullOrWhiteSpace(monitor.Name)
                        ? AppStrings.Format("Settings_TaskbarWidgetMonitorFallbackName", i + 1)
                        : monitor.Name,
                    Content = toggle,
                    IsEnabled = hasTaskbar
                };
                if (!hasTaskbar) card.Description = AppStrings.Get("Settings_TaskbarWidgetMonitorNoTaskbar");
                else if (monitor.IsPrimary) card.Description = AppStrings.Get("Settings_TaskbarWidgetMonitorMain");

                TaskbarWidgetMonitorsExpander.Items.Add(card);
            }
            _isRestoringMonitors = false;
        }

        // the saved choice, or the main display without one
        private static HashSet<string> EffectiveTaskbarMonitors(List<WinDisplayMonitor> monitors)
        {
            var saved = SettingsService.Instance.TaskbarWidgetMonitors;
            if (saved != null && saved.Count > 0) return new HashSet<string>(saved, StringComparer.OrdinalIgnoreCase);

            var main = monitors.FirstOrDefault(m => m.IsPrimary);
            return main != null
                ? new HashSet<string>(new[] { main.Key }, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private void TaskbarMonitorToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isRestoringMonitors || sender is not ToggleSwitch { Tag: string key } toggle) return;

            // at least one monitor with a taskbar stays on
            bool anyOn = TaskbarWidgetMonitorsExpander.Items
                .OfType<CommunityToolkit.WinUI.Controls.SettingsCard>()
                .Any(card => card.Content is ToggleSwitch { IsEnabled: true, IsOn: true });
            if (!anyOn)
            {
                _isRestoringMonitors = true;
                toggle.IsOn = true;
                _isRestoringMonitors = false;
                return;
            }

            var chosen = EffectiveTaskbarMonitors(WinDisplayMonitors.GetAll());
            if (toggle.IsOn) chosen.Add(key);
            else chosen.Remove(key);

            SettingsService.Instance.TaskbarWidgetMonitors = chosen.ToList();
        }

        // --- widget before the tray ---
        // the tray sets the position then, so the drag lock has nothing to lock

        private void TaskbarWidgetPositionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateLockWidgetPositionAvailability();
            if (_isLoading) return;
            SettingsService.Instance.TaskbarWidgetBeforeTray = IsBeforeTraySelected;
        }

        private bool IsBeforeTraySelected =>
            TaskbarWidgetPositionComboBox.SelectedItem is ComboBoxItem { Tag: "BeforeTray" };

        private void UpdateLockWidgetPositionAvailability()
        {
            LockTaskbarWidgetPositionCard.IsEnabled = !IsBeforeTraySelected;
        }


        // === backup and restore settings ===

        // --- app data folder ---

        // the real path, since the folder differs per channel and the store one is hard to guess; (the markup
        // description is design time only)
        private void ShowAppDataFolderPath()
        {
            string folder = PersistenceService.Instance.RootFolder;
            if (!string.IsNullOrEmpty(folder)) AppDataFolderCard.Description = folder;
        }

        private void OpenAppDataFolder_Click(object sender, RoutedEventArgs e)
        {
            OpenPath(PersistenceService.Instance.RootFolder);
        }

        private static void OpenPath(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) return;

            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch { /* no explorer reachable, and this page has nowhere to report that to */ }
        }


        // --- export and import ---

        private async void ExportSettings_Click(object sender, RoutedEventArgs e)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(FluentSensors.MainWindow.CurrentInstance);
            string suggestedName = $"FluentSensors-Backup-{DateTime.Now:yyyy-MM-dd}.zip";

            string path = Win32FileDialogHelper.PickSaveFile(hwnd, AppStrings.Get("Settings_ExportPickerTitle"), suggestedName, AppStrings.Get("Settings_BackupFileType"), "zip");
            if (path == null) return; // user cancelled

            try
            {
                // settings.json is written with the live state first, even if nothing was saved this session
                SettingsService.Instance.SaveImmediate();
                PersistenceService.Instance.ExportBackup(path);
                await ShowInfoDialog(AppStrings.Get("Settings_ExportSuccessTitle"), AppStrings.Get("Settings_ExportSuccessMessage"));
            }
            catch
            {
                await ShowInfoDialog(AppStrings.Get("Settings_ExportFailedTitle"), AppStrings.Get("Settings_ExportFailedMessage"));
            }
        }

        private async void ImportSettings_Click(object sender, RoutedEventArgs e)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(FluentSensors.MainWindow.CurrentInstance);

            string path = Win32FileDialogHelper.PickOpenFile(hwnd, AppStrings.Get("Settings_ImportPickerTitle"), AppStrings.Get("Settings_BackupFileType"), "zip");
            if (path == null) return; // user cancelled

            bool confirmed = await ConfirmAction(
                AppStrings.Get("Settings_ImportConfirmTitle"),
                AppStrings.Get("Settings_ImportConfirmMessage"),
                AppStrings.Get("Settings_ImportConfirm"));
            if (!confirmed) return;

            bool success = PersistenceService.Instance.ImportBackup(path);
            if (success)
            {
                // every singleton reloads from the imported files right away, so nothing saving on the way out writes
                // pre-import data (beyond the MainWindow.AppWindow_Changed guard)
                SettingsService.Instance.LoadFromData(PersistenceService.Instance.LoadSettings());
                WindowStateService.Instance.LoadFromDisk(PersistenceService.Instance.LoadWindowStates());
                SensorStateService.Instance.LoadFromDisk(PersistenceService.Instance.LoadSensorStates());
                SensorSwitchStateService.Instance.LoadFromDisk(PersistenceService.Instance.LoadSensorSwitchStates());

                RestartApp();
            }
            else
            {
                await ShowInfoDialog(AppStrings.Get("Settings_ImportFailedTitle"), AppStrings.Get("Settings_ImportFailedMessage"));
            }
        }

        private async Task ShowInfoDialog(string title, string message)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = message,
                CloseButtonText = AppStrings.Get("Common_OK"),
                XamlRoot = this.XamlRoot,
                RequestedTheme = DialogTheme.For(this.XamlRoot)
            };
            await dialog.ShowAsync();
        }

        // --- reset ---

        private async void ResetAllSettings_Click(object sender, RoutedEventArgs e)
        {
            if (await ConfirmReset(AppStrings.Get("Settings_ResetWhatAll")))
            {
                PersistenceService.Instance.ResetAll();
                RestartApp();
            }
        }

        private async void ResetGeneralSettings_Click(object sender, RoutedEventArgs e)
        {
            if (await ConfirmReset(AppStrings.Get("Settings_ResetWhatGeneral")))
            {
                PersistenceService.Instance.ResetSettings();
                RestartApp();
            }
        }

        // window and page states: window position and size, the title bar status readout, the sensor
        // picked per performance page slot
        private async void ResetWindowAndPageStates_Click(object sender, RoutedEventArgs e)
        {
            if (await ConfirmReset(AppStrings.Get("Settings_ResetWhatWindowStates")))
            {
                PersistenceService.Instance.ResetWindowStates();
                PersistenceService.Instance.ResetSensorSwitchStates();

                // these live in settings.json next to unrelated settings, so they reset through their setters;
                // ForceExit() flushes the queued save
                var defaultSettings = new AppSettingsData();
                SettingsService.Instance.StatusReadoutEnabled = defaultSettings.StatusReadoutEnabled;
                SettingsService.Instance.StatusReadoutCollapsed = defaultSettings.StatusReadoutCollapsed;
                SettingsService.Instance.StatusLhmGroupEnabled = defaultSettings.StatusLhmGroupEnabled;
                SettingsService.Instance.StatusWindowsGroupEnabled = defaultSettings.StatusWindowsGroupEnabled;
                SettingsService.Instance.StatusGroupOrder = defaultSettings.StatusGroupOrder;

                RestartApp();
            }
        }

        private async void ResetSensorStates_Click(object sender, RoutedEventArgs e)
        {
            if (await ConfirmReset(AppStrings.Get("Settings_ResetWhatSensorStates")))
            {
                PersistenceService.Instance.ResetSensorStates();
                PersistenceService.Instance.ResetSensorSelections();
                RestartApp();
            }
        }

        private Task<bool> ConfirmReset(string what)
        {
            return ConfirmAction(AppStrings.Format("Settings_ResetConfirmTitle", what), AppStrings.Get("Settings_ResetConfirmMessage"));
        }

        private async Task<bool> ConfirmAction(string title, string message, string? confirmText = null)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = message,
                PrimaryButtonText = confirmText ?? AppStrings.Get("Settings_ResetConfirm"),
                CloseButtonText = AppStrings.Get("Common_Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = this.XamlRoot,
                RequestedTheme = DialogTheme.For(this.XamlRoot)
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        private static void RestartApp() => FluentSensors.MainWindow.CurrentInstance?.RestartApp(saveWindowState: false);
    }
}
