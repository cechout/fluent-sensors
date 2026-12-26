using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using System.Runtime.InteropServices;
using WinRT;

using FluentSensors.Common.UI;
using FluentSensors.Persistence.Models;
using FluentSensors.Persistence.Services;


namespace FluentSensors.Features.CsvLogging
{
    // the processes whose frame rate a recording measures, picked in the look of HiddenSensorsWindow
    public sealed partial class FpsProcessesWindow : Window
    {
        // === fields ===

        // screen scaling
        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(nint hwnd);

        // the owner of a top-level window
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
        private const int GWLP_HWNDPARENT = -8;

        private AppWindow _appWindow;
        private const string WindowKey = "FpsProcesses";

        // sizes, first cut; the width of HiddenSensorsWindow, the height fixed, only the width can be dragged
        private const double DefaultWidthDip = 340;
        private const double MinWidthDip = 280;
        private const double HeightDip = 510;

        // system backdrop, Mica only
        private MicaController _micaController;
        private SystemBackdropConfiguration _configurationSource;

        // public binding surface
        public static FpsProcessesWindow CurrentInstance { get; private set; }
        public CsvLoggerViewModel ViewModel { get; }


        // === constructor ===

        public FpsProcessesWindow(CsvLoggerViewModel viewModel, nint ownerHwnd)
        {
            ViewModel = viewModel;

            this.InitializeComponent();
            this.AppWindow.SetIcon("Assets\\Icon\\Icon.ico");
            CurrentInstance = this;

            // owned by the csv logger, so it stays above that always-on-top window
            SetWindowLongPtr(WinRT.Interop.WindowNative.GetWindowHandle(this), GWLP_HWNDPARENT, ownerHwnd);

            // a click on empty space hides the keyboard focus rectangle again
            PointerFocusReset.Attach(Content);

            // window configuration
            _appWindow = this.AppWindow;
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(CustomTitleBar);
            var presenter = OverlappedPresenter.Create();
            presenter.IsAlwaysOnTop = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = true;

            double scaleFactor = GetScaleFactor();
            int height = (int)(HeightDip * scaleFactor);
            presenter.PreferredMinimumWidth = (int)(MinWidthDip * scaleFactor);
            presenter.PreferredMinimumHeight = height;
            presenter.PreferredMaximumHeight = height;

            _appWindow.SetPresenter(presenter);

            // the saved position and width when on a connected monitor, otherwise the default size and Windows placement
            var savedState = WindowStateService.Instance.GetState(WindowKey);
            if (savedState != null && IsPositionOnScreen(savedState.X, savedState.Y, savedState.Width, height))
            {
                _appWindow.MoveAndResize(new Windows.Graphics.RectInt32(savedState.X, savedState.Y, savedState.Width, height));
            }
            else
            {
                _appWindow.Resize(new Windows.Graphics.SizeInt32((int)(DefaultWidthDip * scaleFactor), height));
            }

            // theming
            SetBackdrop();
            ApplyTheme(SettingsService.Instance.AppTheme);

            SettingsService.Instance.ThemeChanged += OnThemeChanged;
            this.Closed += FpsProcessesWindow_Closed;
            _appWindow.Closing += AppWindow_Closing;
            _appWindow.Changed += AppWindow_Changed;
        }


        // shows the hidden instance again
        public void ShowAndActivate()
        {
            _appWindow.Show();
            this.Activate();
        }


        // === lifecycle event handlers ===

        // --- memory leak: FpsProcessesWindow never released after close ---
        // problem: WinUI 3 never releases a closed secondary Window (confirmed, still open, even with empty content):
        // https://github.com/microsoft/microsoft-ui-xaml/issues/9063
        // fix: hide instead of closing and reuse the one instance for the session, so the leak stays at one
        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            args.Cancel = true;
            SaveWindowState();
            _appWindow.Hide();
        }

        private void FpsProcessesWindow_Closed(object sender, WindowEventArgs args)
        {
            SaveWindowState();

            SettingsService.Instance.ThemeChanged -= OnThemeChanged;
            _appWindow.Changed -= AppWindow_Changed;
            ((FrameworkElement)this.Content).ActualThemeChanged -= Window_ThemeChanged;

            _micaController?.Dispose();
            _micaController = null;

            this.Activated -= Window_Activated;
            _configurationSource = null;
            CurrentInstance = null;
        }

        private void Window_Activated(object sender, WindowActivatedEventArgs args)
        {
            if (_configurationSource != null)
            {
                // the backdrop stays active while the window is unfocused, like WidgetWindow
                _configurationSource.IsInputActive = true;
            }
        }

        private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if ((args.DidPositionChange || args.DidSizeChange) && this.AppWindow.IsVisible)
            {
                SaveWindowState();
            }
        }


        // === user interaction ===

        private void Done_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }


        // === settings event listeners and handlers ===

        private void OnThemeChanged(string newTheme)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                ApplyTheme(newTheme);
            });
        }


        // === theme and material ===

        private void ApplyTheme(string themeTag)
        {
            if (this.Content is FrameworkElement rootElement)
            {
                rootElement.RequestedTheme = themeTag switch
                {
                    "Light" => ElementTheme.Light,
                    "Dark" => ElementTheme.Dark,
                    _ => ElementTheme.Default
                };
            }

            if (_appWindow != null && _appWindow.TitleBar != null)
            {
                _appWindow.TitleBar.PreferredTheme = themeTag switch
                {
                    "Light" => TitleBarTheme.Light,
                    "Dark" => TitleBarTheme.Dark,
                    _ => TitleBarTheme.UseDefaultAppMode
                };
            }
        }

        // Mica where supported; (Windows turns it off with transparency effects itself)
        private void SetBackdrop()
        {
            DispatcherQueue.EnsureSystemDispatcherQueue();

            _configurationSource = new SystemBackdropConfiguration();
            this.Activated += Window_Activated;
            ((FrameworkElement)this.Content).ActualThemeChanged += Window_ThemeChanged;
            _configurationSource.IsInputActive = true;
            SetConfigurationSourceTheme();

            if (MicaController.IsSupported())
            {
                _micaController = new MicaController();
                _micaController.AddSystemBackdropTarget(this.As<ICompositionSupportsSystemBackdrop>());
                _micaController.SetSystemBackdropConfiguration(_configurationSource);

                // transparent, so the material shows
                RootGrid.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }
            // without Mica the XAML fallback background stays
        }

        private void Window_ThemeChanged(FrameworkElement sender, object args)
        {
            SetConfigurationSourceTheme();
        }

        private void SetConfigurationSourceTheme()
        {
            if (_configurationSource != null && this.Content is FrameworkElement frameworkElement)
            {
                _configurationSource.Theme = frameworkElement.ActualTheme switch
                {
                    ElementTheme.Dark => SystemBackdropTheme.Dark,
                    ElementTheme.Light => SystemBackdropTheme.Light,
                    _ => SystemBackdropTheme.Default
                };
            }
        }


        // === private helpers ===

        private double GetScaleFactor()
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            uint dpi = GetDpiForWindow(hwnd);
            return dpi / 96.0;
        }

        // whether the rect is on a connected monitor; (a saved position goes stale when its monitor is gone)
        private static bool IsPositionOnScreen(int x, int y, int width, int height)
        {
            var rect = new Windows.Graphics.RectInt32(x, y, width, height);

            // indexed loop; foreach over DisplayArea.FindAll() throws an InvalidCastException (WinRT enumerator bug)
            var displayAreas = DisplayArea.FindAll();
            for (int i = 0; i < displayAreas.Count; i++)
            {
                var area = displayAreas[i].WorkArea;
                if (rect.X < area.X + area.Width && rect.X + rect.Width > area.X &&
                    rect.Y < area.Y + area.Height && rect.Y + rect.Height > area.Y)
                {
                    return true;
                }
            }
            return false;
        }

        private void SaveWindowState()
        {
            var state = WindowStateService.Instance.GetState(WindowKey) ?? new WindowState();

            state.X = _appWindow.Position.X;
            state.Y = _appWindow.Position.Y;
            state.Width = _appWindow.Size.Width;
            state.Height = _appWindow.Size.Height;

            WindowStateService.Instance.SetState(WindowKey, state);
        }
    }
}
