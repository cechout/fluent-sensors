using System;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;

using FluentTaskbarKit;
using FluentSensors.Common.UI;
using FluentTaskbarKit.Taskbar;
using FluentSensors.Features.CsvLogging;
using FluentSensors.Features.Widget;
using FluentSensors.Features.WidgetBoard;
using FluentSensors.Persistence.Models;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.TaskbarWidget
{
    // the taskbar flyout:
    // the live graphs of the taskbar profile in the shared flyout window of FluentTaskbarKit
    // (cechout/fluent-taskbar-kit), anchored next to the taskbar widget; the window brings the card, its slide,
    // material, shadow and the card height change inside the still window, this brings:
    // - the anchor (the widget and its taskbar) and the settings: alignment, theme, material, tint
    // - the card height of the graphs and the shelf drawer, capped by the window, with the scroll mode past the cap
    // - the slide distance scaled by the pinned sensors
    // - the routing of a Windows visual change to the accent refresh or the rebuild of every window
    public sealed class TaskbarFlyout
    {
        // --- animation ---
        // the open distance grows with the pinned sensors; tuned for AnimationReferenceSensorCount, each sensor above
        // or below scales it by the factor (the native Start menu, 726 dip tall, settles in 160 ms, so a taller card
        // must not take longer: the duration stays)
        public const int AnimationReferenceSensorCount = 2;
        public const double SlideDistancePerSensorFactor = 0.10;

        // clamps the scaling
        public const double MinAnimationScaleFactor = 0.75;
        public const double MaxAnimationScaleFactor = 3.0;

        // fixed width
        public const double FlyoutDefaultWidthDip = AppSettingsData.TaskbarFlyoutWidthDip;

        // the window title, which the measuring tools look for
        private const string WindowTitle = "Fluent Sensors Flyout";

        // card stroke in dip; (the FlyoutRootBorder of the flyout window)
        private const double CardBorderDip = 1;

        private readonly FlyoutWindow _window;
        private readonly TaskbarFlyoutView _view;
        private UISettings? _uiSettings;

        private bool _isGraphHeightUpdatePending; // one re-placement queued for the graph height setting

        // --- shelf drawer ---
        // progress runs from 0, closed, to 1, open; the px values are set per placement in OnPlacementChanged
        private bool _isDrawerExpanded;
        private double _drawerProgress;
        private double _drawerFromProgress;
        private int _drawerPx; // the drawer row when open
        private int _drawerReservePx; // how far the card grows; less than the drawer under the height cap
        private int _closedCardHeightPx;
        private bool _isScrollingClosed; // the closed card hits the height cap
        private bool _isScrollingOpen; // the open card hits the height cap

        public static TaskbarFlyout? CurrentInstance { get; private set; }

        public TaskbarWidgetViewModel ViewModel => _view.ViewModel;


        // === constructor ===

        private TaskbarFlyout(TaskbarWidgetViewModel viewModel)
        {
            _view = new TaskbarFlyoutView(viewModel);
            var footer = new TaskbarFlyoutFooter();

            _window = new FlyoutWindow(WindowTitle, FlyoutDefaultWidthDip, _view, footer)
            {
                AnchorProvider = AnchorAtWidget,
                CardHeightRequest = CardHeightPx,
                CardHeightRange = CardHeightRangePx,
                KeepOpenOnDeactivation = IsPointerOnTaskbarWidget,

                // the rebuild of every window applies a Windows transparency change, see ScheduleRecreation
                FollowsTransparency = false,
            };

            // a click on empty space hides the keyboard focus rectangle again
            PointerFocusReset.Attach(_window.Content);

            _window.PlacementChanged += OnPlacementChanged;
            _window.Opening += OnOpening;
            _window.Closing += OnClosing;
            _window.OpenChanged += OnOpenChanged;
            _view.DrawerToggleRequested += ToggleDrawer;
            footer.HideRequested += HideFlyout;

            // theming, material and alignment, from the taskbar settings
            ApplyMaterial();
            ApplyTheme(SettingsService.Instance.AppTheme);
            ApplyAlignment(SettingsService.Instance.TaskbarFlyoutAlignment);
            ApplyMinCardHeight();

            SettingsService.Instance.ThemeChanged += OnThemeChanged;
            SettingsService.Instance.TaskbarBackgroundMaterialChanged += OnBackgroundMaterialChanged;
            SettingsService.Instance.TaskbarOpacityChanged += OnOpacityChanged;
            SettingsService.Instance.TaskbarTintColorChanged += OnTintColorChanged;
            SettingsService.Instance.TaskbarFlyoutAlignmentChanged += OnFlyoutAlignmentChanged;
            SettingsService.Instance.TaskbarFlyoutGraphHeightChanged += OnFlyoutGraphHeightChanged;

            InitializeSystemVisuals();

            CurrentInstance = this;
        }


        // === public methods ===

        // the widget the flyout last opened at; with a widget on several taskbars any of them can open it, the lead
        // stands in while that one is not embedded
        private static TaskbarWidgetWindow? _anchorWidget;
        private static TaskbarWidgetWindow? AnchorWidget =>
            _anchorWidget is { IsEmbedded: true } widget ? widget : TaskbarWidgetContent.CurrentInstance;

        private static void SetAnchorWidget(TaskbarWidgetWindow widgetWindow)
        {
            if (_anchorWidget == widgetWindow) return;

            _anchorWidget?.SetFlyoutActive(false);
            _anchorWidget = widgetWindow;
        }

        // re-places the flyout for the current pinned sensor count
        public static void ResetGeometry()
        {
            if (CurrentInstance != null && AnchorWidget != null)
            {
                CurrentInstance._window.UpdatePlacement();
            }
        }

        // builds the flyout at taskbar startup, so the first open has no latency
        public static void Preload(TaskbarWidgetWindow widgetWindow)
        {
            if (widgetWindow == null) return;
            SetAnchorWidget(widgetWindow);

            // a flyout that outlived its widget takes the graphs of the new one
            if (CurrentInstance != null)
            {
                CurrentInstance._view.BindViewModel(TaskbarWidgetContent.ViewModelOf(widgetWindow));
                return;
            }

            var flyout = new TaskbarFlyout(TaskbarWidgetContent.ViewModelOf(widgetWindow));
            flyout._window.UpdatePlacement();

            if (TaskbarFlyoutView.KeepFlyoutGraphsActiveInBackground)
            {
                flyout._view.SetGraphsRenderingActive(true);
            }
        }

        // opens or closes the flyout from a widget: the widget it is open at closes it, another one moves it over
        public static void Toggle(TaskbarWidgetWindow widgetWindow)
        {
            if (widgetWindow == null) return;

            if (CurrentInstance != null && CurrentInstance._window.IsOpen && widgetWindow == AnchorWidget)
            {
                CurrentInstance.HideFlyout();
                return;
            }

            ShowFlyout(widgetWindow);
        }

        // opens the flyout next to the taskbar widget and slides it in; the one window is reused, built only when
        // there is none
        public static void ShowFlyout(TaskbarWidgetWindow widgetWindow)
        {
            if (widgetWindow == null) return;
            SetAnchorWidget(widgetWindow);

            var flyout = CurrentInstance ?? new TaskbarFlyout(TaskbarWidgetContent.ViewModelOf(widgetWindow));
            flyout._view.BindViewModel(TaskbarWidgetContent.ViewModelOf(widgetWindow));
            flyout.ApplyTheme(SettingsService.Instance.AppTheme);
            flyout._view.SetGraphsRenderingActive(true);

            // open at another widget: it moves over
            if (flyout._window.IsOpen)
            {
                flyout._window.UpdatePlacement();
                AnchorWidget?.SetFlyoutActive(true);
                return;
            }

            flyout._window.ShowFlyout();
        }

        public void HideFlyout() => _window.HideFlyout();

        // call after the view model gave the graphs new places: they are arranged anew and screen readers hear it
        public void InvalidateGraphOrder() => _view.InvalidateGraphOrder();


        // === window events ===

        // the card at its start: the sort toggle for the setting, the drawer values while it is open
        private void OnOpening()
        {
            _view.ApplySortToggleVisibility();
            AnchorWidget?.SetFlyoutActive(true);
            if (_isDrawerExpanded) _view.ResourcesViewModel.Start();
        }

        private void OnClosing()
        {
            _view.EndSortMode();
            AnchorWidget?.SetFlyoutActive(false);
        }

        private void OnOpenChanged(bool isOpen)
        {
            if (isOpen) return;

            _view.SetGraphsRenderingActive(false);
            _view.ResourcesViewModel.Stop();
            AnchorWidget?.SetFlyoutActive(false);
        }

        // light dismiss: a click on a taskbar widget is left to its own toggle
        private static bool IsPointerOnTaskbarWidget() => TaskbarWidgetContent.IsCursorOnWidget();


        // === anchor and card height ===

        // the widget the flyout opened at, its taskbar on whichever monitor, and the scale of that monitor; without a
        // taskbar the widget rect stands in for it, on the default bottom edge
        // a widget that is not on its taskbar (no room left by the task buttons, or no taskbar it could sit on) gives
        // no anchor, and the flyout opens at the notification area of the primary taskbar instead, so the shortcut
        // still shows the graphs
        private FlyoutAnchor? AnchorAtWidget()
        {
            var widgetWindow = AnchorWidget;
            if (widgetWindow == null) return null;

            _view.BindViewModel(TaskbarWidgetContent.ViewModelOf(widgetWindow));
            if (!widgetWindow.IsShownOnTaskbar) return null;

            var widget = widgetWindow.GetScreenRect();

            var taskbars = WinTaskbarService.Instance.DiscoverNow();
            var taskbar = taskbars.FirstOrDefault(t => t.Hwnd == widgetWindow.TaskbarHwnd) ?? taskbars.FirstOrDefault();
            double scale = taskbar != null ? taskbar.Dpi / 96.0 : _window.Content.XamlRoot?.RasterizationScale ?? 1.0;

            var edge = (taskbar?.Edge ?? ScreenEdge.Bottom) switch
            {
                ScreenEdge.Top => FlyoutEdge.Top,
                ScreenEdge.Left => FlyoutEdge.Left,
                ScreenEdge.Right => FlyoutEdge.Right,
                _ => FlyoutEdge.Bottom
            };

            return new FlyoutAnchor(widgetWindow.TaskbarHwnd, taskbar?.Rect ?? widget, edge, widget, scale);
        }

        // the card for the pinned sensors with the drawer closed and open, in whole pixels
        private int ClosedCardHeightPx(double scale) =>
            (int)(_view.CalculateCardHeightDip(ViewModel.FlyoutSensors.Count, TaskbarFlyoutView.FlyoutGraphHeightDip) * scale);

        private int DrawerHeightPx(double scale) =>
            (int)Math.Round(_view.MeasureResourcesPanelHeight(FlyoutDefaultWidthDip, CardBorderDip) * scale);

        private (int Shortest, int Tallest) CardHeightRangePx(double scale)
        {
            int closed = ClosedCardHeightPx(scale);
            return (closed, closed + DrawerHeightPx(scale));
        }

        // the closed card grown by the drawer at its progress
        private int CardHeightPx(double scale) =>
            _closedCardHeightPx + (int)Math.Round(_drawerReservePx * _drawerProgress);

        // the heights under the cap of the new placement: the drawer adds its measured height to the card, past the cap
        // the graphs scroll, and a capped card stops growing, so the slide scaling stops too
        private void OnPlacementChanged()
        {
            double scale = _window.Scale;
            int maxHeightPx = _window.MaxCardHeightPx;
            int sensorCount = ViewModel.FlyoutSensors.Count;

            _drawerPx = DrawerHeightPx(scale);
            int closedHeightPx = ClosedCardHeightPx(scale);
            int openHeightPx = closedHeightPx + _drawerPx;
            _isScrollingClosed = closedHeightPx > maxHeightPx;
            _isScrollingOpen = openHeightPx > maxHeightPx;
            bool isScrolling = _isDrawerExpanded ? _isScrollingOpen : _isScrollingClosed;

            _closedCardHeightPx = Math.Min(closedHeightPx, maxHeightPx);
            _drawerReservePx = Math.Min(openHeightPx, maxHeightPx) - _closedCardHeightPx;

            int animationSensorCount = isScrolling ? _view.CountFittingGraphSlots(maxHeightPx, scale) : sensorCount;
            _window.SlideDistanceScale = AnimationScaleFactor(animationSensorCount);
            _view.ApplyGraphsScrollMode(isScrolling);
            ApplyDrawerProgress();
        }

        // shared scaling law: how far a value moves from its base with the number of graph rows shown
        private static double AnimationScaleFactor(int sensorCount)
        {
            double factor = 1.0 + ((sensorCount - AnimationReferenceSensorCount) * SlideDistancePerSensorFactor);

            return Math.Clamp(factor, MinAnimationScaleFactor, MaxAnimationScaleFactor);
        }

        // the floor of the height cap: one graph slot
        private void ApplyMinCardHeight()
        {
            _window.MinCardHeightDip = _view.CalculateCardHeightDip(1, TaskbarFlyoutView.FlyoutGraphHeightDip);
        }


        // === shelf drawer ===

        // the drawer arrow opens or closes the shelf drawer; the card grows with it inside the still window, and a
        // second click while it runs turns it around from where it is
        private void ToggleDrawer()
        {
            _isDrawerExpanded = !_isDrawerExpanded;
            if (_isDrawerExpanded) _view.ResourcesViewModel.Start();

            // the scroll mode follows the drawer: switched on before an opening drawer squeezes the graphs, switched
            // off once a closing one has given their room back
            if (_isDrawerExpanded ? _isScrollingOpen : _isScrollingClosed) _view.ApplyGraphsScrollMode(true);

            _drawerFromProgress = _drawerProgress;
            _window.AnimateHeight(OnDrawerStep);
        }

        // one step per rendered frame, eased by the window; the last one also ends the live values of a closed drawer
        private void OnDrawerStep(double eased)
        {
            double target = _isDrawerExpanded ? 1.0 : 0.0;
            _drawerProgress = _drawerFromProgress + ((target - _drawerFromProgress) * eased);

            if (eased >= 1.0)
            {
                _drawerProgress = target;
                if (!_isDrawerExpanded) _view.ResourcesViewModel.Stop();
                _view.ApplyGraphsScrollMode(_isDrawerExpanded ? _isScrollingOpen : _isScrollingClosed);
            }

            ApplyDrawerProgress();
        }

        // the drawer takes the growth of the card, so the graphs keep their height; under the cap it takes more and
        // they shrink; whole pixels, so the rows move without resampling
        private void ApplyDrawerProgress()
        {
            double scale = _window.Scale;
            if (scale <= 0) return;

            int growthPx = (int)Math.Round(_drawerReservePx * _drawerProgress);
            int squeezePx = (int)Math.Round((_drawerPx - _drawerReservePx) * _drawerProgress);
            _view.SetDrawerHeight((growthPx + squeezePx) / scale);
            _view.ApplyDrawerButton(_isDrawerExpanded, _drawerProgress);
        }


        // === settings ===

        // an in-app theme switch is a plain repaint, never a rebuild (that would tear down the live instance
        // mid-switch)
        private void OnThemeChanged(string newTheme)
        {
            _window.DispatcherQueue.TryEnqueue(() => ApplyTheme(newTheme));
        }

        private void ApplyTheme(string themeTag)
        {
            _window.Theme = themeTag switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }

        private void OnBackgroundMaterialChanged(BackdropMaterial material)
        {
            _window.DispatcherQueue.TryEnqueue(ApplyMaterial);
        }

        private void OnOpacityChanged(float tintOpacity, float luminosityOpacity)
        {
            _window.DispatcherQueue.TryEnqueue(ApplyMaterial);
        }

        private void OnTintColorChanged(bool useAccentColor, Windows.UI.Color customColor)
        {
            _window.DispatcherQueue.TryEnqueue(ApplyMaterial);
        }

        // the material of the taskbar settings, with the live accent or the custom color as the tint
        private void ApplyMaterial()
        {
            var settings = SettingsService.Instance;
            _window.TintOpacity = settings.TaskbarTintOpacity;
            _window.LuminosityOpacity = settings.TaskbarLuminosityOpacity;
            _window.TintColor = BackdropMaterials.ResolveTintColor(settings.TaskbarUseAccentColor, settings.TaskbarCustomTintColor);
            _window.Material = settings.TaskbarBackgroundMaterial switch
            {
                BackdropMaterial.CustomAcrylic => FlyoutMaterial.CustomAcrylic,
                BackdropMaterial.Mica => FlyoutMaterial.Mica,
                BackdropMaterial.Solid => FlyoutMaterial.Solid,
                _ => FlyoutMaterial.SystemAcrylic
            };
        }

        // re-anchors for the next open (the flyout is usually hidden when the setting changes)
        private void OnFlyoutAlignmentChanged(string newAlignment)
        {
            _window.DispatcherQueue.TryEnqueue(() =>
            {
                ApplyAlignment(newAlignment);
                if (AnchorWidget != null) _window.UpdatePlacement();
            });
        }

        private void ApplyAlignment(string alignment)
        {
            _window.Alignment = alignment switch
            {
                "Left" => FlyoutAlignment.Left,
                "Right" => FlyoutAlignment.Right,
                _ => FlyoutAlignment.Center
            };
        }

        // a new slot height resizes an open flyout in place; a drag on the shelf slider raises this on every step, the
        // resizes are coalesced into one per dispatcher turn
        private void OnFlyoutGraphHeightChanged(double newHeightDip)
        {
            if (_isGraphHeightUpdatePending) return;
            _isGraphHeightUpdatePending = true;

            _window.DispatcherQueue.TryEnqueue(() =>
            {
                _isGraphHeightUpdatePending = false;
                ApplyMinCardHeight();
                if (AnchorWidget != null) _window.UpdatePlacement();
            });
        }


        // === windows visual settings ===

        private static DispatcherQueueTimer? _recreateDebounceTimer;
        private static DispatcherQueueTimer? _accentRefreshDebounceTimer;

        // last seen OS visual state; (ColorValuesChanged does not say whether accent or theme
        // changed, so snapshots are compared)
        private static Windows.UI.Color _lastAccentColor;
        private static Windows.UI.Color _lastBackgroundColor;
        private static bool _lastAdvancedEffectsEnabled;
        private static bool _hasVisualSnapshot;

        private void InitializeSystemVisuals()
        {
            try
            {
                _uiSettings = new UISettings();
                SeedSystemVisualsSnapshot(_uiSettings);
                _uiSettings.AdvancedEffectsEnabledChanged += OnSystemVisualSettingsChanged;
                _uiSettings.ColorValuesChanged += OnSystemVisualSettingsChanged;
            }
            catch
            {
                // UISettings unavailable; the other windows still route their events
            }
        }

        // goes through the router, since ColorValuesChanged also fires for a pure accent change that needs no rebuild
        private void OnSystemVisualSettingsChanged(UISettings sender, object args)
        {
            RouteSystemVisualsChange(sender);
        }

        // baseline before the first UISettings event, so that event diffs against real state instead of forcing a
        // rebuild (called from both WidgetWindow and this constructor, calling twice is harmless)
        public static void SeedSystemVisualsSnapshot(UISettings settings)
        {
            _lastAccentColor = settings.GetColorValue(UIColorType.Accent);
            _lastBackgroundColor = settings.GetColorValue(UIColorType.Background);
            _lastAdvancedEffectsEnabled = settings.AdvancedEffectsEnabled;
            _hasVisualSnapshot = true;
        }

        // routes a Windows visual settings change to the in-place accent refresh or the full rebuild
        // (both windows land here for the same OS event; the second call sees no difference and does nothing)
        public static void RouteSystemVisualsChange(UISettings sender)
        {
            var accent = sender.GetColorValue(UIColorType.Accent);
            var background = sender.GetColorValue(UIColorType.Background);
            bool advancedEffects = sender.AdvancedEffectsEnabled;

            if (!_hasVisualSnapshot)
            {
                SeedSystemVisualsSnapshot(sender);
                ScheduleRecreation();
                return;
            }

            bool accentChanged = !accent.Equals(_lastAccentColor);
            bool structuralChanged = !background.Equals(_lastBackgroundColor) || advancedEffects != _lastAdvancedEffectsEnabled;

            _lastAccentColor = accent;
            _lastBackgroundColor = background;
            _lastAdvancedEffectsEnabled = advancedEffects;

            if (structuralChanged)
            {
                ScheduleRecreation();
            }
            else if (accentChanged)
            {
                ScheduleAccentRefresh();
            }
        }

        // debounced pure accent change, refreshed in place; (150ms like ScheduleRecreation, a picker drag raises
        // ColorValuesChanged repeatedly)
        private static void ScheduleAccentRefresh()
        {
            var queue = TaskbarWidgetContent.CurrentInstance?.DispatcherQueue
                ?? MainWindow.CurrentInstance?.DispatcherQueue
                ?? DispatcherQueue.GetForCurrentThread();

            if (queue == null) return;

            queue.TryEnqueue(() =>
            {
                if (_accentRefreshDebounceTimer != null)
                {
                    _accentRefreshDebounceTimer.Stop();
                    _accentRefreshDebounceTimer = null;
                }

                _accentRefreshDebounceTimer = queue.CreateTimer();
                _accentRefreshDebounceTimer.Interval = TimeSpan.FromMilliseconds(150);
                _accentRefreshDebounceTimer.IsRepeating = false;
                _accentRefreshDebounceTimer.Tick += (s, e) =>
                {
                    _accentRefreshDebounceTimer?.Stop();
                    _accentRefreshDebounceTimer = null;
                    ExecuteAccentRefresh();
                };
                _accentRefreshDebounceTimer.Start();
            });
        }

        // refreshes the accent surfaces of every open window:
        // - graph colors (and the taskbar card tint riding on them)
        // - acrylic tint
        // - solid background
        // the flyout shares the taskbar widget ViewModel, so its graphs come along
        private static void ExecuteAccentRefresh()
        {
            TaskbarWidgetContent.CurrentViewModel?.RefreshGraphColors();
            WidgetBoardService.Instance.RefreshGraphColors();

            foreach (var widget in WidgetWindow.OpenInstances)
            {
                widget.ViewModel.RefreshGraphColors();
                widget.RefreshAccentSurfaces();
            }

            CsvLoggerWindow.CurrentInstance?.RefreshAccentSurfaces();

            CurrentInstance?.ApplyMaterial();
        }

        // --- workaround: window recreation on global OS theme/transparency change ---
        // problem: after a Windows theme or transparency change, DWM does not bind the DesktopAcrylicController blur
        // without a full window recreation (empirical, cause unknown)
        // fix: destroy and rebuild every open window:
        // - WidgetWindow
        // - TaskbarWidgetWindow
        // - CsvLoggerWindow
        // the acrylic ones kick their backdrop from the constructor via KickBackdropRefresh
        // the flyout is left out: its material binds without either, on the link and on the window, so it only applies
        // the new state (measured on build 26300, Intel and NVIDIA rendering)
        // only the Windows-level UISettings events land here; never toggle a persisted setting to force a repaint
        // instead (an interrupted toggle persists its intermediate value)
        public static void ScheduleRecreation()
        {
            var queue = TaskbarWidgetContent.CurrentInstance?.DispatcherQueue
                ?? MainWindow.CurrentInstance?.DispatcherQueue
                ?? DispatcherQueue.GetForCurrentThread();

            if (queue == null) return;

            queue.TryEnqueue(() =>
            {
                if (_recreateDebounceTimer != null)
                {
                    _recreateDebounceTimer.Stop();
                    _recreateDebounceTimer = null;
                }

                _recreateDebounceTimer = queue.CreateTimer();
                _recreateDebounceTimer.Interval = TimeSpan.FromMilliseconds(150);
                _recreateDebounceTimer.IsRepeating = false;
                _recreateDebounceTimer.Tick += (s, e) =>
                {
                    _recreateDebounceTimer?.Stop();
                    _recreateDebounceTimer = null;
                    ExecuteFullRebuild();
                };
                _recreateDebounceTimer.Start();
            });
        }

        // the destructive half of the ScheduleRecreation workaround; the flyout stays and only applies the new state,
        // an open one hides and comes back last, since it anchors to the new taskbar widget
        private static void ExecuteFullRebuild()
        {
            var flyout = CurrentInstance;
            bool flyoutWasVisible = flyout != null && flyout._window.Visible;

            // 1. the flyout
            flyout?.ApplySystemVisuals(flyoutWasVisible);

            // 2. every WidgetWindow, if open
            WidgetWindow.RecreateWindows();

            // 3. TaskbarWidgetWindow; (the rebuilt widget reopens the flyout itself once embedded)
            TaskbarWidgetContent.RecreateWindow(restoreFlyout: flyoutWasVisible);

            // 4. CsvLoggerWindow; (a running recording lives in CsvLoggingService and is unaffected)
            CsvLoggerWindow.RecreateWindow();
        }

        // a Windows theme or transparency change; an open flyout hides at once, without the slide, so the rebuilt
        // widget can reopen it at its new place
        private void ApplySystemVisuals(bool hide)
        {
            if (hide) _window.HideImmediately();

            _window.RefreshBackdrop();
            ApplyTheme(SettingsService.Instance.AppTheme);
        }
    }
}
