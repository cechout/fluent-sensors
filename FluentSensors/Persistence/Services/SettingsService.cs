using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI;

using FluentSensors.Persistence.Models;
using FluentSensors.Core;
using FluentSensors.Core.Fps;
using FluentSensors.Core.StaticInfo;
using FluentSensors.Common.Csv;
using FluentSensors.Common.Sensors;
using FluentSensors.Common.UI;


namespace FluentSensors.Persistence.Services
{
    public class SettingsService
    {
        // === singleton instance ===

        // the defaults every field starts from, so a default is only written in AppSettingsData;
        // declared above _instance, since static fields initialize in order and the constructor needs them
        private static readonly AppSettingsData Defaults = new AppSettingsData();

        // the keys of the per edge settings, ScreenEdge names; declared above _instance too
        private static readonly string[] TaskbarEdgeNames = { "Bottom", "Top", "Left", "Right" };

        private static readonly SettingsService _instance = new SettingsService();
        public static SettingsService Instance => _instance;


        // === constructor ===

        private SettingsService() { }


        // === public api ===

        // --- properties ---

        private string _appTheme = Defaults.AppTheme;
        public string AppTheme
        {
            get => _appTheme;
            set
            {
                if (_appTheme != value)
                {
                    _appTheme = value;
                    ThemeChanged?.Invoke(_appTheme);
                    SaveDebounced();
                }
            }
        }

        // applies on the next start, see AppLanguage
        private string _appLanguage = Defaults.AppLanguage;
        public string AppLanguage
        {
            get => _appLanguage;
            set
            {
                if (_appLanguage != value)
                {
                    _appLanguage = value;
                    SaveDebounced();
                }
            }
        }

        // applies on the next start too, see AppTerms
        private bool _technicalTermsInEnglish = Defaults.TechnicalTermsInEnglish;
        public bool TechnicalTermsInEnglish
        {
            get => _technicalTermsInEnglish;
            set
            {
                if (_technicalTermsInEnglish != value)
                {
                    _technicalTermsInEnglish = value;
                    SaveDebounced();
                }
            }
        }

        // --- widget window appearance ---

        private BackdropMaterial _backgroundMaterial = AppSettingsData.DefaultBackgroundMaterial;
        public BackdropMaterial BackgroundMaterial
        {
            get => _backgroundMaterial;
            set
            {
                if (_backgroundMaterial != value)
                {
                    _backgroundMaterial = value;
                    BackgroundMaterialChanged?.Invoke(_backgroundMaterial);
                    SaveDebounced();
                }
            }
        }

        private float _tintOpacity = Defaults.TintOpacity;
        public float TintOpacity
        {
            get => _tintOpacity;
            set
            {
                if (_tintOpacity != value)
                {
                    _tintOpacity = value;
                    OpacityChanged?.Invoke(_tintOpacity, _luminosityOpacity);
                    SaveDebounced();
                }
            }
        }

        private float _luminosityOpacity = Defaults.LuminosityOpacity;
        public float LuminosityOpacity
        {
            get => _luminosityOpacity;
            set
            {
                if (_luminosityOpacity != value)
                {
                    _luminosityOpacity = value;
                    OpacityChanged?.Invoke(_tintOpacity, _luminosityOpacity);
                    SaveDebounced();
                }
            }
        }

        private bool _useAccentColor = Defaults.UseAccentColor;
        public bool UseAccentColor
        {
            get => _useAccentColor;
            set
            {
                if (_useAccentColor != value)
                {
                    _useAccentColor = value;
                    TintColorChanged?.Invoke(_useAccentColor, _customTintColor);
                    SaveDebounced();
                }
            }
        }

        private Color _customTintColor = Defaults.CustomTintColor;
        public Color CustomTintColor
        {
            get => _customTintColor;
            set
            {
                if (_customTintColor != value)
                {
                    _customTintColor = value;
                    TintColorChanged?.Invoke(_useAccentColor, _customTintColor);
                    SaveDebounced();
                }
            }
        }

        // the backdrop group of the widget window, as WindowBackdrop reads it
        public WindowBackdropSettings WidgetBackdrop =>
            new(_backgroundMaterial, _tintOpacity, _luminosityOpacity, _useAccentColor, _customTintColor);

        // the widget graph line colour
        private GraphColorSource _graphColorSource = AppSettingsData.DefaultGraphColorSource;
        public GraphColorSource GraphColorSource
        {
            get => _graphColorSource;
            set
            {
                if (_graphColorSource != value)
                {
                    _graphColorSource = value;
                    GraphColorChanged?.Invoke(_graphColorSource, _graphCustomColor);
                    SaveDebounced();
                }
            }
        }

        private Windows.UI.Color _graphCustomColor = Defaults.GraphCustomColor;
        public Windows.UI.Color GraphCustomColor
        {
            get => _graphCustomColor;
            set
            {
                if (_graphCustomColor != value)
                {
                    _graphCustomColor = value;
                    GraphColorChanged?.Invoke(_graphColorSource, _graphCustomColor);
                    SaveDebounced();
                }
            }
        }

        // seconds of history on a graph without its own override (the widget)
        private double _graphTimeSpanSeconds = Defaults.GraphTimeSpanSeconds;
        public double GraphTimeSpanSeconds
        {
            get => _graphTimeSpanSeconds;
            set
            {
                if (_graphTimeSpanSeconds != value)
                {
                    _graphTimeSpanSeconds = value;
                    GraphTimeSpanChanged?.Invoke(_graphTimeSpanSeconds);
                    SaveDebounced();
                }
            }
        }

        // seconds of history on the Widgets board graphs
        private double _widgetBoardGraphTimeSpanSeconds = Defaults.WidgetBoardGraphTimeSpanSeconds;
        public double WidgetBoardGraphTimeSpanSeconds
        {
            get => _widgetBoardGraphTimeSpanSeconds;
            set
            {
                if (_widgetBoardGraphTimeSpanSeconds != value)
                {
                    _widgetBoardGraphTimeSpanSeconds = value;
                    WidgetBoardGraphTimeSpanChanged?.Invoke(_widgetBoardGraphTimeSpanSeconds);
                    SaveDebounced();
                }
            }
        }

        // the graph line colour of the Widgets board
        private GraphColorSource _widgetBoardGraphColorSource = Defaults.WidgetBoardGraphColorSource;
        public GraphColorSource WidgetBoardGraphColorSource
        {
            get => _widgetBoardGraphColorSource;
            set
            {
                if (_widgetBoardGraphColorSource != value)
                {
                    _widgetBoardGraphColorSource = value;
                    WidgetBoardGraphColorChanged?.Invoke(_widgetBoardGraphColorSource, _widgetBoardGraphCustomColor);
                    SaveDebounced();
                }
            }
        }

        private Windows.UI.Color _widgetBoardGraphCustomColor = Defaults.WidgetBoardGraphCustomColor;
        public Windows.UI.Color WidgetBoardGraphCustomColor
        {
            get => _widgetBoardGraphCustomColor;
            set
            {
                if (_widgetBoardGraphCustomColor != value)
                {
                    _widgetBoardGraphCustomColor = value;
                    WidgetBoardGraphColorChanged?.Invoke(_widgetBoardGraphColorSource, _widgetBoardGraphCustomColor);
                    SaveDebounced();
                }
            }
        }

        // stepline or smooth; global, every scope
        private GraphLineStyle _graphLineStyle = Defaults.GraphLineStyle;
        public GraphLineStyle GraphLineStyle
        {
            get => _graphLineStyle;
            set
            {
                if (_graphLineStyle != value)
                {
                    _graphLineStyle = value;
                    GraphLineStyleChanged?.Invoke(_graphLineStyle);
                    SaveDebounced();
                }
            }
        }

        // the area under the line fades towards the bottom; global like GraphLineStyle
        private bool _graphFillFade = Defaults.GraphFillFade;
        public bool GraphFillFade
        {
            get => _graphFillFade;
            set
            {
                if (_graphFillFade != value)
                {
                    _graphFillFade = value;
                    GraphFillFadeChanged?.Invoke(_graphFillFade);
                    SaveDebounced();
                }
            }
        }

        // hardware category icon color; mirrored onto HardwareColorMode (HardwareGroupInfo sits in Common, which must
        // not reach into persistence)
        private bool _useHardwareIconColors = Defaults.UseHardwareIconColors;
        public bool UseHardwareIconColors
        {
            get => _useHardwareIconColors;
            set
            {
                if (_useHardwareIconColors != value)
                {
                    _useHardwareIconColors = value;
                    HardwareColorMode.UseIconColors = value;
                    HardwareIconColorsChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the source icon behind a sensor name, per source; mirrored onto SensorSourceIcon, which updates every icon
        private bool _showLhmSourceIcon = Defaults.ShowLhmSourceIcon;
        public bool ShowLhmSourceIcon
        {
            get => _showLhmSourceIcon;
            set
            {
                if (_showLhmSourceIcon != value)
                {
                    _showLhmSourceIcon = value;
                    SensorSourceIcon.SetVisibility(_showLhmSourceIcon, _showWindowsSourceIcon);
                    SaveDebounced();
                }
            }
        }

        private bool _showWindowsSourceIcon = Defaults.ShowWindowsSourceIcon;
        public bool ShowWindowsSourceIcon
        {
            get => _showWindowsSourceIcon;
            set
            {
                if (_showWindowsSourceIcon != value)
                {
                    _showWindowsSourceIcon = value;
                    SensorSourceIcon.SetVisibility(_showLhmSourceIcon, _showWindowsSourceIcon);
                    SaveDebounced();
                }
            }
        }

        // the sensors page check boxes by sensor type instead of by hardware
        private bool _sensorsUseSensorTypeColors = Defaults.SensorsUseSensorTypeColors;
        public bool SensorsUseSensorTypeColors
        {
            get => _sensorsUseSensorTypeColors;
            set
            {
                if (_sensorsUseSensorTypeColors != value)
                {
                    _sensorsUseSensorTypeColors = value;
                    SensorsSensorTypeColorsChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the performance page graphs by sensor type instead of by hardware
        private bool _performanceUseSensorTypeColors = Defaults.PerformanceUseSensorTypeColors;
        public bool PerformanceUseSensorTypeColors
        {
            get => _performanceUseSensorTypeColors;
            set
            {
                if (_performanceUseSensorTypeColors != value)
                {
                    _performanceUseSensorTypeColors = value;
                    PerformanceSensorTypeColorsChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // bytes or bits for sizes (SmallData, Data) and speeds (Throughput); mirrored onto
        // SensorUnitFormatter in Common, like above
        private DataUnitBasis _dataSizeUnitBasis = Defaults.DataSizeUnitBasis;
        public DataUnitBasis DataSizeUnitBasis
        {
            get => _dataSizeUnitBasis;
            set
            {
                if (_dataSizeUnitBasis != value)
                {
                    _dataSizeUnitBasis = value;
                    SensorUnitFormatter.DataSizeBasis = value;
                    DataUnitBasisChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private DataUnitBasis _dataSpeedUnitBasis = Defaults.DataSpeedUnitBasis;
        public DataUnitBasis DataSpeedUnitBasis
        {
            get => _dataSpeedUnitBasis;
            set
            {
                if (_dataSpeedUnitBasis != value)
                {
                    _dataSpeedUnitBasis = value;
                    SensorUnitFormatter.DataSpeedBasis = value;
                    DataUnitBasisChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the unit per category (sizes, speeds, Clock, Power, Current); mirrored onto SensorUnitFormatter as well
        private UnitPrefix _dataSizeUnitPrefix = Defaults.DataSizeUnitPrefix;
        public UnitPrefix DataSizeUnitPrefix
        {
            get => _dataSizeUnitPrefix;
            set
            {
                if (_dataSizeUnitPrefix != value)
                {
                    _dataSizeUnitPrefix = value;
                    SensorUnitFormatter.DataSizePrefix = value;
                    UnitPrefixChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private UnitPrefix _dataSpeedUnitPrefix = Defaults.DataSpeedUnitPrefix;
        public UnitPrefix DataSpeedUnitPrefix
        {
            get => _dataSpeedUnitPrefix;
            set
            {
                if (_dataSpeedUnitPrefix != value)
                {
                    _dataSpeedUnitPrefix = value;
                    SensorUnitFormatter.DataSpeedPrefix = value;
                    UnitPrefixChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private UnitPrefix _clockUnitPrefix = Defaults.ClockUnitPrefix;
        public UnitPrefix ClockUnitPrefix
        {
            get => _clockUnitPrefix;
            set
            {
                if (_clockUnitPrefix != value)
                {
                    _clockUnitPrefix = value;
                    SensorUnitFormatter.ClockPrefix = value;
                    UnitPrefixChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private UnitPrefix _powerUnitPrefix = Defaults.PowerUnitPrefix;
        public UnitPrefix PowerUnitPrefix
        {
            get => _powerUnitPrefix;
            set
            {
                if (_powerUnitPrefix != value)
                {
                    _powerUnitPrefix = value;
                    SensorUnitFormatter.PowerPrefix = value;
                    UnitPrefixChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private UnitPrefix _currentUnitPrefix = Defaults.CurrentUnitPrefix;
        public UnitPrefix CurrentUnitPrefix
        {
            get => _currentUnitPrefix;
            set
            {
                if (_currentUnitPrefix != value)
                {
                    _currentUnitPrefix = value;
                    SensorUnitFormatter.CurrentPrefix = value;
                    UnitPrefixChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the current column of the sensors page as a number, a level bar or both
        private SensorListCurrentDisplay _sensorListCurrentDisplay = Defaults.SensorListCurrentDisplay;
        public SensorListCurrentDisplay SensorListCurrentDisplay
        {
            get => _sensorListCurrentDisplay;
            set
            {
                if (_sensorListCurrentDisplay != value)
                {
                    _sensorListCurrentDisplay = value;
                    SensorListCurrentDisplayChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // decimals per surface, null for automatic (SensorUnitFormatter.DefaultDecimals)
        private int? _sensorListDecimalPlaces = Defaults.SensorListDecimalPlaces;
        public int? SensorListDecimalPlaces
        {
            get => _sensorListDecimalPlaces;
            set
            {
                if (_sensorListDecimalPlaces != value)
                {
                    _sensorListDecimalPlaces = value;
                    DecimalPlacesChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private int? _performanceDecimalPlaces = Defaults.PerformanceDecimalPlaces;
        public int? PerformanceDecimalPlaces
        {
            get => _performanceDecimalPlaces;
            set
            {
                if (_performanceDecimalPlaces != value)
                {
                    _performanceDecimalPlaces = value;
                    DecimalPlacesChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the decimals of the active taskbar card, see ActiveCard
        public int? TaskbarDecimalPlaces
        {
            get => ActiveCard.DecimalPlaces;
            set
            {
                if (ActiveCard.DecimalPlaces != value)
                {
                    ActiveCard.DecimalPlaces = value;
                    DecimalPlacesChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private int? _taskbarFlyoutDecimalPlaces = Defaults.TaskbarFlyoutDecimalPlaces;
        public int? TaskbarFlyoutDecimalPlaces
        {
            get => _taskbarFlyoutDecimalPlaces;
            set
            {
                if (_taskbarFlyoutDecimalPlaces != value)
                {
                    _taskbarFlyoutDecimalPlaces = value;
                    DecimalPlacesChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private int? _widgetDecimalPlaces = Defaults.WidgetDecimalPlaces;
        public int? WidgetDecimalPlaces
        {
            get => _widgetDecimalPlaces;
            set
            {
                if (_widgetDecimalPlaces != value)
                {
                    _widgetDecimalPlaces = value;
                    DecimalPlacesChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the y-axis maximum beside the title (false) or beside the value, per surface
        private bool _performanceYMaxBesideValue = Defaults.PerformanceYMaxBesideValue;
        public bool PerformanceYMaxBesideValue
        {
            get => _performanceYMaxBesideValue;
            set
            {
                if (_performanceYMaxBesideValue != value)
                {
                    _performanceYMaxBesideValue = value;
                    YMaxPositionChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private bool _taskbarFlyoutYMaxBesideValue = Defaults.TaskbarFlyoutYMaxBesideValue;
        public bool TaskbarFlyoutYMaxBesideValue
        {
            get => _taskbarFlyoutYMaxBesideValue;
            set
            {
                if (_taskbarFlyoutYMaxBesideValue != value)
                {
                    _taskbarFlyoutYMaxBesideValue = value;
                    YMaxPositionChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private bool _widgetYMaxBesideValue = Defaults.WidgetYMaxBesideValue;
        public bool WidgetYMaxBesideValue
        {
            get => _widgetYMaxBesideValue;
            set
            {
                if (_widgetYMaxBesideValue != value)
                {
                    _widgetYMaxBesideValue = value;
                    YMaxPositionChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the sensor order per surface:
        // - true: the saved sorted order
        // - false: the hardware order
        // the saved order stays either way
        private bool _widgetCustomSensorOrder = Defaults.WidgetCustomSensorOrder;
        public bool WidgetCustomSensorOrder
        {
            get => _widgetCustomSensorOrder;
            set
            {
                if (_widgetCustomSensorOrder != value)
                {
                    _widgetCustomSensorOrder = value;
                    WidgetCustomSensorOrderChanged?.Invoke(_widgetCustomSensorOrder);
                    SaveDebounced();
                }
            }
        }

        private bool _taskbarCustomSensorOrder = Defaults.TaskbarCustomSensorOrder;
        public bool TaskbarCustomSensorOrder
        {
            get => _taskbarCustomSensorOrder;
            set
            {
                if (_taskbarCustomSensorOrder != value)
                {
                    _taskbarCustomSensorOrder = value;
                    TaskbarCustomSensorOrderChanged?.Invoke(_taskbarCustomSensorOrder);
                    SaveDebounced();
                }
            }
        }

        public bool IsYMaxBesideValue(SensorGraphScope scope)
        {
            return scope switch
            {
                SensorGraphScope.Performance => _performanceYMaxBesideValue,
                SensorGraphScope.TaskbarFlyout => _taskbarFlyoutYMaxBesideValue,
                SensorGraphScope.Widget => _widgetYMaxBesideValue,
                _ => false
            };
        }

        // the decimals of the surface a graph sits on
        public int? GetDecimalPlaces(SensorGraphScope scope)
        {
            return scope switch
            {
                SensorGraphScope.Performance => _performanceDecimalPlaces,
                SensorGraphScope.Taskbar => ActiveCard.DecimalPlaces,
                SensorGraphScope.TaskbarFlyout => _taskbarFlyoutDecimalPlaces,
                _ => _widgetDecimalPlaces // Widget and WidgetBoard
            };
        }


        // --- performance page graphs ---

        // seconds of history on the overview graphs
        private double _performanceGraphTimeSpanSeconds = Defaults.PerformanceGraphTimeSpanSeconds;
        public double PerformanceGraphTimeSpanSeconds
        {
            get => _performanceGraphTimeSpanSeconds;
            set
            {
                if (_performanceGraphTimeSpanSeconds != value)
                {
                    _performanceGraphTimeSpanSeconds = value;
                    PerformanceGraphTimeSpanChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // seconds of history on the dense grids (cpu all-threads, gpu extended); (small and many,
        // they want a shorter window)
        private double _performanceCpuExtendedGraphTimeSpanSeconds = Defaults.PerformanceCpuExtendedGraphTimeSpanSeconds;
        public double PerformanceCpuExtendedGraphTimeSpanSeconds
        {
            get => _performanceCpuExtendedGraphTimeSpanSeconds;
            set
            {
                if (_performanceCpuExtendedGraphTimeSpanSeconds != value)
                {
                    _performanceCpuExtendedGraphTimeSpanSeconds = value;
                    PerformanceGraphTimeSpanChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private double _performanceGpuExtendedGraphTimeSpanSeconds = Defaults.PerformanceGpuExtendedGraphTimeSpanSeconds;
        public double PerformanceGpuExtendedGraphTimeSpanSeconds
        {
            get => _performanceGpuExtendedGraphTimeSpanSeconds;
            set
            {
                if (_performanceGpuExtendedGraphTimeSpanSeconds != value)
                {
                    _performanceGpuExtendedGraphTimeSpanSeconds = value;
                    PerformanceGraphTimeSpanChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }


        // --- taskbar widget and flyout appearance ---

        private BackdropMaterial _taskbarBackgroundMaterial = AppSettingsData.DefaultTaskbarBackgroundMaterial;
        public BackdropMaterial TaskbarBackgroundMaterial
        {
            get => _taskbarBackgroundMaterial;
            set
            {
                if (_taskbarBackgroundMaterial != value)
                {
                    _taskbarBackgroundMaterial = value;
                    TaskbarBackgroundMaterialChanged?.Invoke(_taskbarBackgroundMaterial);
                    SaveDebounced();
                }
            }
        }

        private float _taskbarTintOpacity = Defaults.TaskbarTintOpacity;
        public float TaskbarTintOpacity
        {
            get => _taskbarTintOpacity;
            set
            {
                if (_taskbarTintOpacity != value)
                {
                    _taskbarTintOpacity = value;
                    TaskbarOpacityChanged?.Invoke(_taskbarTintOpacity, _taskbarLuminosityOpacity);
                    SaveDebounced();
                }
            }
        }

        private float _taskbarLuminosityOpacity = Defaults.TaskbarLuminosityOpacity;
        public float TaskbarLuminosityOpacity
        {
            get => _taskbarLuminosityOpacity;
            set
            {
                if (_taskbarLuminosityOpacity != value)
                {
                    _taskbarLuminosityOpacity = value;
                    TaskbarOpacityChanged?.Invoke(_taskbarTintOpacity, _taskbarLuminosityOpacity);
                    SaveDebounced();
                }
            }
        }

        private bool _taskbarUseAccentColor = Defaults.TaskbarUseAccentColor;
        public bool TaskbarUseAccentColor
        {
            get => _taskbarUseAccentColor;
            set
            {
                if (_taskbarUseAccentColor != value)
                {
                    _taskbarUseAccentColor = value;
                    TaskbarTintColorChanged?.Invoke(_taskbarUseAccentColor, _taskbarCustomTintColor);
                    SaveDebounced();
                }
            }
        }

        private Color _taskbarCustomTintColor = Defaults.TaskbarCustomTintColor;
        public Color TaskbarCustomTintColor
        {
            get => _taskbarCustomTintColor;
            set
            {
                if (_taskbarCustomTintColor != value)
                {
                    _taskbarCustomTintColor = value;
                    TaskbarTintColorChanged?.Invoke(_taskbarUseAccentColor, _taskbarCustomTintColor);
                    SaveDebounced();
                }
            }
        }

        // the graph color of the active taskbar card, see ActiveCard; it also reaches the flyout graphs
        public GraphColorSource TaskbarGraphColorSource
        {
            get => ActiveCard.ColorSource;
            set
            {
                if (ActiveCard.ColorSource != value)
                {
                    ActiveCard.ColorSource = value;
                    TaskbarGraphColorChanged?.Invoke(value, ActiveCard.CustomColor);
                    SaveDebounced();
                }
            }
        }

        public Windows.UI.Color TaskbarGraphCustomColor
        {
            get => ActiveCard.CustomColor;
            set
            {
                if (ActiveCard.CustomColor != value)
                {
                    ActiveCard.CustomColor = value;
                    TaskbarGraphColorChanged?.Invoke(ActiveCard.ColorSource, value);
                    SaveDebounced();
                }
            }
        }

        // the taskbar widget graphs drop their card tint
        public bool TaskbarUseTransparentGraphBackground
        {
            get => ActiveCard.UseTransparentBackground;
            set
            {
                if (ActiveCard.UseTransparentBackground != value)
                {
                    ActiveCard.UseTransparentBackground = value;
                    TaskbarGraphBackgroundChanged?.Invoke(value);
                    SaveDebounced();
                }
            }
        }

        // a slight blur on the taskbar graph, line and fill
        public bool TaskbarGraphBlur
        {
            get => ActiveCard.GraphBlur;
            set
            {
                if (ActiveCard.GraphBlur != value)
                {
                    ActiveCard.GraphBlur = value;
                    TaskbarGraphBlurChanged?.Invoke(value);
                    SaveDebounced();
                }
            }
        }

        // 9 to 12 DIP, name and value alike
        public double TaskbarLabelFontSize
        {
            get => ActiveCard.LabelFontSize;
            set
            {
                if (ActiveCard.LabelFontSize != value)
                {
                    ActiveCard.LabelFontSize = value;
                    TaskbarLabelLayoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        public bool TaskbarValueSemiBold
        {
            get => ActiveCard.ValueSemiBold;
            set
            {
                if (ActiveCard.ValueSemiBold != value)
                {
                    ActiveCard.ValueSemiBold = value;
                    TaskbarLabelLayoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // no dragging the taskbar widget along the taskbar
        private bool _taskbarWidgetPositionLocked = Defaults.TaskbarWidgetPositionLocked;
        public bool TaskbarWidgetPositionLocked
        {
            get => _taskbarWidgetPositionLocked;
            set
            {
                if (_taskbarWidgetPositionLocked != value)
                {
                    _taskbarWidgetPositionLocked = value;
                    TaskbarWidgetPositionLockedChanged?.Invoke(_taskbarWidgetPositionLocked);
                    SaveDebounced();
                }
            }
        }

        // the taskbar widget right before the system tray, following it; the dragged offsets stay saved for when it is off
        private bool _taskbarWidgetBeforeTray = Defaults.TaskbarWidgetBeforeTray;
        public bool TaskbarWidgetBeforeTray
        {
            get => _taskbarWidgetBeforeTray;
            set
            {
                if (_taskbarWidgetBeforeTray != value)
                {
                    _taskbarWidgetBeforeTray = value;
                    TaskbarWidgetBeforeTrayChanged?.Invoke(_taskbarWidgetBeforeTray);
                    SaveDebounced();
                }
            }
        }

        // the monitors whose taskbar shows the widget, by WinDisplayMonitor.Key; null for the main display only, a
        // choice that matches no connected monitor falls back to it too (TaskbarWidgetContent.ResolveTargetTaskbars)
        private List<string>? _taskbarWidgetMonitors = null;
        public IReadOnlyList<string>? TaskbarWidgetMonitors
        {
            get => _taskbarWidgetMonitors;
            set
            {
                var next = value?.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (_taskbarWidgetMonitors == null ? next == null : next != null && _taskbarWidgetMonitors.SequenceEqual(next)) return;

                _taskbarWidgetMonitors = next;
                TaskbarWidgetMonitorsChanged?.Invoke();
                SaveDebounced();
            }
        }

        // seconds of history on the flyout graphs; shared by every edge
        private double _taskbarFlyoutGraphTimeSpanSeconds = Defaults.TaskbarFlyoutGraphTimeSpanSeconds;
        public double TaskbarFlyoutGraphTimeSpanSeconds
        {
            get => _taskbarFlyoutGraphTimeSpanSeconds;
            set
            {
                if (_taskbarFlyoutGraphTimeSpanSeconds != value)
                {
                    _taskbarFlyoutGraphTimeSpanSeconds = value;
                    TaskbarFlyoutGraphTimeSpanChanged?.Invoke(_taskbarFlyoutGraphTimeSpanSeconds);
                    SaveDebounced();
                }
            }
        }

        // one flyout graph slot in DIP; shared by every edge
        private double _taskbarFlyoutGraphHeightDip = Defaults.TaskbarFlyoutGraphHeightDip;
        public double TaskbarFlyoutGraphHeightDip
        {
            get => _taskbarFlyoutGraphHeightDip;
            set
            {
                if (_taskbarFlyoutGraphHeightDip != value)
                {
                    _taskbarFlyoutGraphHeightDip = value;
                    TaskbarFlyoutGraphHeightChanged?.Invoke(_taskbarFlyoutGraphHeightDip);
                    SaveDebounced();
                }
            }
        }

        // the global shortcut that opens the flyout, null = none; (registered only while the taskbar widget is open)
        private KeyboardShortcut? _taskbarFlyoutShortcut = Defaults.TaskbarFlyoutShortcut;
        public KeyboardShortcut? TaskbarFlyoutShortcut
        {
            get => _taskbarFlyoutShortcut;
            set
            {
                bool isSame = value == null ? _taskbarFlyoutShortcut == null : value.SameAs(_taskbarFlyoutShortcut);
                if (isSame) return;

                _taskbarFlyoutShortcut = value;
                TaskbarFlyoutShortcutChanged?.Invoke();
                SaveDebounced();
            }
        }


        // --- per taskbar position ---

        // the card, its settings and the flyout alignment per taskbar edge (TaskbarEdgeSettings); the properties go
        // through ActiveTaskbarEdge and TaskbarCompactCards, so consumers follow a taskbar move and a card switch
        private Dictionary<string, TaskbarEdgeSettings> _taskbarEdges = SeedTaskbarEdges(null, Defaults);
        private string _activeTaskbarEdge = "Bottom";

        private TaskbarEdgeSettings ActiveEdge => _taskbarEdges[_activeTaskbarEdge];

        // the settings of the card the active edge shows; SeedTaskbarEdges fills both
        private TaskbarCardSettings ActiveCard => (ActiveEdge.CompactCards ? ActiveEdge.Compact : ActiveEdge.Graph)!;

        // the current taskbar edge, a ScreenEdge name; set by the taskbar widget and the settings page, never persisted
        // a switch raises the change event of every value that differs between the two edges, like an edit would
        public string ActiveTaskbarEdge
        {
            get => _activeTaskbarEdge;
            set
            {
                if (_activeTaskbarEdge == value || !_taskbarEdges.ContainsKey(value)) return;

                var previousEdge = ActiveEdge;
                var previousCard = ActiveCard;
                _activeTaskbarEdge = value;

                ActiveTaskbarEdgeChanged?.Invoke(_activeTaskbarEdge);

                if (previousEdge.CompactCards != ActiveEdge.CompactCards)
                {
                    TaskbarCompactCardsChanged?.Invoke(ActiveEdge.CompactCards);
                }
                if (previousEdge.FlyoutAlignment != ActiveEdge.FlyoutAlignment)
                {
                    TaskbarFlyoutAlignmentChanged?.Invoke(ActiveEdge.FlyoutAlignment);
                }
                RaiseTaskbarCardChanges(previousCard, ActiveCard);
            }
        }

        // compact cards on the active edge: a level bar of the current value in place of the graph
        // a switch raises the change event of every card value that differs between the two cards, like an edit would
        public bool TaskbarCompactCards
        {
            get => ActiveEdge.CompactCards;
            set
            {
                if (ActiveEdge.CompactCards == value) return;

                var previousCard = ActiveCard;
                ActiveEdge.CompactCards = value;

                TaskbarCompactCardsChanged?.Invoke(value);
                RaiseTaskbarCardChanges(previousCard, ActiveCard);
                SaveDebounced();
            }
        }

        private void RaiseTaskbarCardChanges(TaskbarCardSettings previous, TaskbarCardSettings current)
        {
            if (previous.GraphTimeSpanSeconds != current.GraphTimeSpanSeconds)
            {
                TaskbarGraphTimeSpanChanged?.Invoke(current.GraphTimeSpanSeconds);
            }
            if (previous.GraphWidthDip != current.GraphWidthDip)
            {
                TaskbarGraphWidthChanged?.Invoke(current.GraphWidthDip);
            }
            if (previous.SideGraphDirection != current.SideGraphDirection)
            {
                TaskbarSideGraphDirectionChanged?.Invoke(current.SideGraphDirection);
            }
            if (previous.SideTitleLines != current.SideTitleLines)
            {
                TaskbarSideTitleLinesChanged?.Invoke(current.SideTitleLines);
            }
            if (previous.ColorSource != current.ColorSource || previous.CustomColor != current.CustomColor)
            {
                TaskbarGraphColorChanged?.Invoke(current.ColorSource, current.CustomColor);
            }
            if (previous.UseTransparentBackground != current.UseTransparentBackground)
            {
                TaskbarGraphBackgroundChanged?.Invoke(current.UseTransparentBackground);
            }
            if (previous.GraphBlur != current.GraphBlur)
            {
                TaskbarGraphBlurChanged?.Invoke(current.GraphBlur);
            }
            if (previous.LabelFontSize != current.LabelFontSize || previous.ValueSemiBold != current.ValueSemiBold
                || previous.LabelArrangement != current.LabelArrangement || previous.LabelPosition != current.LabelPosition
                || previous.LabelAlignment != current.LabelAlignment || previous.SideLabelPosition != current.SideLabelPosition)
            {
                TaskbarLabelLayoutChanged?.Invoke();
            }
            if (previous.DecimalPlaces != current.DecimalPlaces)
            {
                DecimalPlacesChanged?.Invoke();
            }
        }

        public double TaskbarGraphTimeSpanSeconds
        {
            get => ActiveCard.GraphTimeSpanSeconds;
            set
            {
                if (ActiveCard.GraphTimeSpanSeconds != value)
                {
                    ActiveCard.GraphTimeSpanSeconds = value;
                    TaskbarGraphTimeSpanChanged?.Invoke(value);
                    SaveDebounced();
                }
            }
        }

        public int TaskbarGraphWidthDip
        {
            get => ActiveCard.GraphWidthDip;
            set
            {
                if (ActiveCard.GraphWidthDip != value)
                {
                    ActiveCard.GraphWidthDip = value;
                    TaskbarGraphWidthChanged?.Invoke(value);
                    SaveDebounced();
                }
            }
        }

        // "Center", "Left" or "Right"
        public string TaskbarFlyoutAlignment
        {
            get => ActiveEdge.FlyoutAlignment;
            set
            {
                if (ActiveEdge.FlyoutAlignment != value)
                {
                    ActiveEdge.FlyoutAlignment = value;
                    TaskbarFlyoutAlignmentChanged?.Invoke(value);
                    SaveDebounced();
                }
            }
        }

        // "RightToLeft", "TopToBottom" or "BottomToTop"
        public string TaskbarSideGraphDirection
        {
            get => ActiveCard.SideGraphDirection;
            set
            {
                if (ActiveCard.SideGraphDirection != value)
                {
                    ActiveCard.SideGraphDirection = value;
                    TaskbarSideGraphDirectionChanged?.Invoke(value);
                    SaveDebounced();
                }
            }
        }

        // lines for the sensor name in a side slot, 1 or 2
        public int TaskbarSideTitleLines
        {
            get => ActiveCard.SideTitleLines;
            set
            {
                if (ActiveCard.SideTitleLines != value)
                {
                    ActiveCard.SideTitleLines = value;
                    TaskbarSideTitleLinesChanged?.Invoke(value);
                    SaveDebounced();
                }
            }
        }

        // "SideBySide" or "Stacked"
        public string TaskbarLabelArrangement
        {
            get => ActiveCard.LabelArrangement;
            set
            {
                if (ActiveCard.LabelArrangement != value)
                {
                    ActiveCard.LabelArrangement = value;
                    TaskbarLabelLayoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // "Top", "Center" or "Bottom"
        public string TaskbarLabelPosition
        {
            get => ActiveCard.LabelPosition;
            set
            {
                if (ActiveCard.LabelPosition != value)
                {
                    ActiveCard.LabelPosition = value;
                    TaskbarLabelLayoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // "Spread", "Top", "Center" or "Bottom"; a side edge only
        public string TaskbarSideLabelPosition
        {
            get => ActiveCard.SideLabelPosition;
            set
            {
                if (ActiveCard.SideLabelPosition != value)
                {
                    ActiveCard.SideLabelPosition = value;
                    TaskbarLabelLayoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // "Left" or "Right"
        public string TaskbarLabelAlignment
        {
            get => ActiveCard.LabelAlignment;
            set
            {
                if (ActiveCard.LabelAlignment != value)
                {
                    ActiveCard.LabelAlignment = value;
                    TaskbarLabelLayoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // every edge from the saved dictionary, or from the legacy values in an older file; both cards always set
        private static Dictionary<string, TaskbarEdgeSettings> SeedTaskbarEdges(
            Dictionary<string, TaskbarEdgeSettings>? saved, AppSettingsData data)
        {
            var edges = new Dictionary<string, TaskbarEdgeSettings>();

            foreach (var name in TaskbarEdgeNames)
            {
                TaskbarEdgeSettings? savedEdge = null;
                saved?.TryGetValue(name, out savedEdge);

                var edge = savedEdge?.Clone() ?? new TaskbarEdgeSettings();
                if (savedEdge == null)
                {
                    edge.FlyoutAlignment = data.TaskbarFlyoutAlignment ?? edge.FlyoutAlignment;
                }

                edge.Graph ??= SeedTaskbarCard(savedEdge, data);
                edge.Compact ??= edge.Graph.Clone(); // a new compact card starts as the graph is set up
                edges[name] = edge;
            }

            return edges;
        }

        // a card from the values before the cards: the flat values of a saved edge, else the single values from
        // before the edges, and the graph look that was the same on every edge
        private static TaskbarCardSettings SeedTaskbarCard(TaskbarEdgeSettings? savedEdge, AppSettingsData data)
        {
            var card = new TaskbarCardSettings();
            card.GraphTimeSpanSeconds = savedEdge?.GraphTimeSpanSeconds ?? data.TaskbarGraphTimeSpanSeconds ?? card.GraphTimeSpanSeconds;
            card.GraphWidthDip = savedEdge?.GraphWidthDip ?? data.TaskbarGraphWidthDip ?? card.GraphWidthDip;
            card.SideGraphDirection = savedEdge?.SideGraphDirection ?? card.SideGraphDirection;
            card.SideTitleLines = savedEdge?.SideTitleLines ?? card.SideTitleLines;
            card.ColorSource = ResolveGraphColorSource(
                data.TaskbarGraphColorSource, data.TaskbarUseGraphAccentColor, AppSettingsData.DefaultTaskbarGraphColorSource);
            card.CustomColor = data.TaskbarGraphCustomColor ?? card.CustomColor;
            card.UseTransparentBackground = data.TaskbarUseTransparentGraphBackground ?? card.UseTransparentBackground;
            return card;
        }

        // a copy for the debounced writer, which serializes on another thread
        private Dictionary<string, TaskbarEdgeSettings> CloneTaskbarEdges()
        {
            var copy = new Dictionary<string, TaskbarEdgeSettings>();
            foreach (var pair in _taskbarEdges)
            {
                copy[pair.Key] = pair.Value.Clone();
            }
            return copy;
        }


        // --- app behavior ---

        private bool _minimizeToTray = Defaults.MinimizeToTray;
        public bool MinimizeToTray
        {
            get => _minimizeToTray;
            set
            {
                if (_minimizeToTray != value)
                {
                    _minimizeToTray = value;
                    MinimizeToTrayChanged?.Invoke(_minimizeToTray);
                    SaveDebounced();
                }
            }
        }

        // --- engine ---

        // LHM hardware the engine does not read, by payload name; lives on HardwareMonitorService at runtime like the
        // update interval, this is the persisted copy
        private readonly HashSet<string> _disabledLhmHardware = new();

        public bool IsLhmHardwareEnabled(string hardwareName) => !_disabledLhmHardware.Contains(hardwareName);

        public IReadOnlyCollection<string> DisabledLhmHardware => _disabledLhmHardware;

        // applies at runtime; the hardware leaves or rejoins every page with the next tick
        public void SetLhmHardwareEnabled(string hardwareName, bool isEnabled)
        {
            bool changed = isEnabled ? _disabledLhmHardware.Remove(hardwareName) : _disabledLhmHardware.Add(hardwareName);
            if (!changed) return;

            HardwareMonitorService.Instance.SetHardwareEnabled(hardwareName, isEnabled);
            SaveDebounced();
        }

        // the drive temperature of Windows instead of the LHM one and the used space of every drive in bytes; mirrored
        // onto the Windows source
        private bool _winStorageSensorsEnabled = Defaults.WinStorageSensorsEnabled;
        public bool WinStorageSensorsEnabled
        {
            get => _winStorageSensorsEnabled;
            set
            {
                if (_winStorageSensorsEnabled != value)
                {
                    _winStorageSensorsEnabled = value;
                    HardwareMonitorService.Instance.WindowsSource.IsStorageEnabled = value;
                    SaveDebounced();
                }
            }
        }

        // Wi-Fi signal strength, RSSI and link rates as sensors of the adapter; mirrored like above
        private bool _winWlanSensorsEnabled = Defaults.WinWlanSensorsEnabled;
        public bool WinWlanSensorsEnabled
        {
            get => _winWlanSensorsEnabled;
            set
            {
                if (_winWlanSensorsEnabled != value)
                {
                    _winWlanSensorsEnabled = value;
                    HardwareMonitorService.Instance.WindowsSource.IsWlanEnabled = value;
                    _ = WinStaticInfoService.Instance.RefreshNetworkAdaptersAsync(); // the Wi-Fi facts of the info panels follow the switch
                    SaveDebounced();
                }
            }
        }

        // the displays as hardware, with brightness and refresh rate; mirrored like above
        private bool _winDisplayEnabled = Defaults.WinDisplayEnabled;
        public bool WinDisplayEnabled
        {
            get => _winDisplayEnabled;
            set
            {
                if (_winDisplayEnabled != value)
                {
                    _winDisplayEnabled = value;
                    HardwareMonitorService.Instance.WindowsSource.IsDisplayEnabled = value;
                    SaveDebounced();
                }
            }
        }

        // the memory composition sensors on the LHM memory hardware
        private bool _winMemorySensorsEnabled = Defaults.WinMemorySensorsEnabled;
        public bool WinMemorySensorsEnabled
        {
            get => _winMemorySensorsEnabled;
            set
            {
                if (_winMemorySensorsEnabled != value)
                {
                    _winMemorySensorsEnabled = value;
                    WinMemorySensorSource.Instance.IsEnabled = value;
                    SaveDebounced();
                }
            }
        }

        // the frame rate sensors; PresentMon runs while this is on
        private bool _winFpsEnabled = Defaults.WinFpsEnabled;
        public bool WinFpsEnabled
        {
            get => _winFpsEnabled;
            set
            {
                if (_winFpsEnabled != value)
                {
                    _winFpsEnabled = value;
                    FpsSensorSource.Instance.IsEnabled = value;
                    SaveDebounced();
                }
            }
        }

        // the exe the frame rate sensors measure, empty for automatic; one choice for the whole app, so every picker
        // follows FpsMeasuredProcessChanged
        private string _fpsMeasuredProcess = Defaults.FpsMeasuredProcess;
        public string FpsMeasuredProcess
        {
            get => _fpsMeasuredProcess;
            set
            {
                value ??= "";
                if (_fpsMeasuredProcess != value)
                {
                    _fpsMeasuredProcess = value;
                    FpsSensorSource.Instance.PickedExeName = value;
                    FpsMeasuredProcessChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // --- startup settings ---

        // none of the four raises a change event: they are read at startup, and the autostart pair goes
        // straight into the task scheduler

        // mirrors the scheduled task, which is the authority (see WinAutostartService)
        private bool _runOnStartup = Defaults.RunOnStartup;
        public bool RunOnStartup
        {
            get => _runOnStartup;
            set
            {
                if (_runOnStartup != value)
                {
                    _runOnStartup = value;
                    SaveDebounced();
                }
            }
        }

        private bool _delayStartup = Defaults.DelayStartup;
        public bool DelayStartup
        {
            get => _delayStartup;
            set
            {
                if (_delayStartup != value)
                {
                    _delayStartup = value;
                    SaveDebounced();
                }
            }
        }

        private bool _startMinimizedToTray = Defaults.StartMinimizedToTray;
        public bool StartMinimizedToTray
        {
            get => _startMinimizedToTray;
            set
            {
                if (_startMinimizedToTray != value)
                {
                    _startMinimizedToTray = value;
                    SaveDebounced();
                }
            }
        }

        private bool _checkUpdatesOnStartup = Defaults.CheckUpdatesOnStartup;
        public bool CheckUpdatesOnStartup
        {
            get => _checkUpdatesOnStartup;
            set
            {
                if (_checkUpdatesOnStartup != value)
                {
                    _checkUpdatesOnStartup = value;
                    SaveDebounced();
                }
            }
        }

        // no change event; UpdateService asks when it needs it
        private string _skippedUpdateVersion = Defaults.SkippedUpdateVersion;
        public string SkippedUpdateVersion
        {
            get => _skippedUpdateVersion;
            set
            {
                if (_skippedUpdateVersion != value)
                {
                    _skippedUpdateVersion = value;
                    SaveDebounced();
                }
            }
        }

        // no change event; MainWindow reads it once at the splash reveal
        private StartupPage _startupPage = Defaults.StartupPage;
        public StartupPage StartupPage
        {
            get => _startupPage;
            set
            {
                if (_startupPage != value)
                {
                    _startupPage = value;
                    SaveDebounced();
                }
            }
        }

        private bool _hideSensorsCompletely = Defaults.HideSensorsCompletely;
        public bool HideSensorsCompletely
        {
            get => _hideSensorsCompletely;
            set
            {
                if (_hideSensorsCompletely != value)
                {
                    _hideSensorsCompletely = value;
                    HideSensorsCompletelyChanged?.Invoke(_hideSensorsCompletely);
                    SaveDebounced();
                }
            }
        }

        // master switch of the title bar status readout
        private bool _statusReadoutEnabled = Defaults.StatusReadoutEnabled;
        public bool StatusReadoutEnabled
        {
            get => _statusReadoutEnabled;
            set
            {
                if (_statusReadoutEnabled != value)
                {
                    _statusReadoutEnabled = value;
                    StatusReadoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // collapsed by the title bar toggle, which only hides what the master switch allows
        private bool _statusReadoutCollapsed = Defaults.StatusReadoutCollapsed;
        public bool StatusReadoutCollapsed
        {
            get => _statusReadoutCollapsed;
            set
            {
                if (_statusReadoutCollapsed != value)
                {
                    _statusReadoutCollapsed = value;
                    StatusReadoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the two status groups and their order
        private bool _statusLhmGroupEnabled = Defaults.StatusLhmGroupEnabled;
        public bool StatusLhmGroupEnabled
        {
            get => _statusLhmGroupEnabled;
            set
            {
                if (_statusLhmGroupEnabled != value)
                {
                    _statusLhmGroupEnabled = value;
                    StatusReadoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private bool _statusWindowsGroupEnabled = Defaults.StatusWindowsGroupEnabled;
        public bool StatusWindowsGroupEnabled
        {
            get => _statusWindowsGroupEnabled;
            set
            {
                if (_statusWindowsGroupEnabled != value)
                {
                    _statusWindowsGroupEnabled = value;
                    StatusReadoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private StatusGroupOrder _statusGroupOrder = Defaults.StatusGroupOrder;
        public StatusGroupOrder StatusGroupOrder
        {
            get => _statusGroupOrder;
            set
            {
                if (_statusGroupOrder != value)
                {
                    _statusGroupOrder = value;
                    StatusReadoutChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the recording folder, picked in the logger window; no change event, that window is the only writer and reader
        private string _csvLogFolder = Defaults.CsvLogFolder;
        public string CsvLogFolder
        {
            get => _csvLogFolder;
            set
            {
                if (_csvLogFolder != value)
                {
                    _csvLogFolder = value;
                    SaveDebounced();
                }
            }
        }

        // --- csv logger window appearance ---

        private BackdropMaterial _csvBackgroundMaterial = AppSettingsData.DefaultBackgroundMaterial;
        public BackdropMaterial CsvBackgroundMaterial
        {
            get => _csvBackgroundMaterial;
            set
            {
                if (_csvBackgroundMaterial != value)
                {
                    _csvBackgroundMaterial = value;
                    CsvBackgroundMaterialChanged?.Invoke(_csvBackgroundMaterial);
                    SaveDebounced();
                }
            }
        }

        private float _csvTintOpacity = Defaults.TintOpacity;
        public float CsvTintOpacity
        {
            get => _csvTintOpacity;
            set
            {
                if (_csvTintOpacity != value)
                {
                    _csvTintOpacity = value;
                    CsvBackdropChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private float _csvLuminosityOpacity = Defaults.LuminosityOpacity;
        public float CsvLuminosityOpacity
        {
            get => _csvLuminosityOpacity;
            set
            {
                if (_csvLuminosityOpacity != value)
                {
                    _csvLuminosityOpacity = value;
                    CsvBackdropChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private bool _csvUseAccentColor = Defaults.UseAccentColor;
        public bool CsvUseAccentColor
        {
            get => _csvUseAccentColor;
            set
            {
                if (_csvUseAccentColor != value)
                {
                    _csvUseAccentColor = value;
                    CsvBackdropChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        private Color _csvCustomTintColor = Defaults.CustomTintColor;
        public Color CsvCustomTintColor
        {
            get => _csvCustomTintColor;
            set
            {
                if (_csvCustomTintColor != value)
                {
                    _csvCustomTintColor = value;
                    CsvBackdropChanged?.Invoke();
                    SaveDebounced();
                }
            }
        }

        // the backdrop group of the csv logger window, as WindowBackdrop reads it
        public WindowBackdropSettings CsvBackdrop =>
            new(_csvBackgroundMaterial, _csvTintOpacity, _csvLuminosityOpacity, _csvUseAccentColor, _csvCustomTintColor);

        // the separators; no change event, CsvLoggingService snapshots it at the start of a recording
        private CsvNumberFormat _csvNumberFormat = Defaults.CsvNumberFormat;
        public CsvNumberFormat CsvNumberFormat
        {
            get => _csvNumberFormat;
            set
            {
                if (_csvNumberFormat != value)
                {
                    _csvNumberFormat = value;
                    SaveDebounced();
                }
            }
        }

        // decimals per value, a fixed count; snapshotted like the separators
        private int _csvDecimalPlaces = Defaults.CsvDecimalPlaces;
        public int CsvDecimalPlaces
        {
            get => _csvDecimalPlaces;
            set
            {
                if (_csvDecimalPlaces != value)
                {
                    _csvDecimalPlaces = value;
                    SaveDebounced();
                }
            }
        }

        // the unit next to every value; (the header has it anyway)
        private bool _csvIncludeUnits = Defaults.CsvIncludeUnits;
        public bool CsvIncludeUnits
        {
            get => _csvIncludeUnits;
            set
            {
                if (_csvIncludeUnits != value)
                {
                    _csvIncludeUnits = value;
                    SaveDebounced();
                }
            }
        }

        // what a resume writes at the seam; read live, it cannot invalidate a written row
        private CsvPauseSeam _csvPauseSeam = Defaults.CsvPauseSeam;
        public CsvPauseSeam CsvPauseSeam
        {
            get => _csvPauseSeam;
            set
            {
                if (_csvPauseSeam != value)
                {
                    _csvPauseSeam = value;
                    SaveDebounced();
                }
            }
        }

        // the processes whose frame rate a recording measures, by exe name, split as the fps processes window lists
        // them; read at the start of a recording, no change event
        private List<string> _csvFpsListedOrTearing = new();
        public IReadOnlyList<string> CsvFpsListedOrTearing
        {
            get => _csvFpsListedOrTearing;
            set
            {
                var next = value.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (_csvFpsListedOrTearing.SequenceEqual(next)) return;

                _csvFpsListedOrTearing = next;
                SaveDebounced();
            }
        }

        private List<string> _csvFpsOther = new();
        public IReadOnlyList<string> CsvFpsOther
        {
            get => _csvFpsOther;
            set
            {
                var next = value.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (_csvFpsOther.SequenceEqual(next)) return;

                _csvFpsOther = next;
                SaveDebounced();
            }
        }

        // the last sensors page profile; read while the page builds, no change event
        private SensorSelectionProfile _lastSensorProfile = Defaults.LastSensorProfile;
        public SensorSelectionProfile LastSensorProfile
        {
            get => _lastSensorProfile;
            set
            {
                if (_lastSensorProfile != value)
                {
                    _lastSensorProfile = value;
                    SaveDebounced();
                }
            }
        }

        // the widget window the widget profile shows; read like LastSensorProfile
        private int _lastWidgetWindowIndex = Defaults.LastWidgetWindowIndex;
        public int LastWidgetWindowIndex
        {
            get => _lastWidgetWindowIndex;
            set
            {
                if (_lastWidgetWindowIndex != value)
                {
                    _lastWidgetWindowIndex = value;
                    SaveDebounced();
                }
            }
        }

        // the saved selector, else the legacy accent/custom bool, else (a fresh install) the default
        private static GraphColorSource ResolveGraphColorSource(
            GraphColorSource? saved, bool? legacyUseAccent, GraphColorSource fallback) =>
            saved ?? legacyUseAccent switch
            {
                true => GraphColorSource.Accent,
                false => GraphColorSource.Custom,
                null => fallback
            };

        // the saved material, else the legacy tag mapped so the look stays, else (a fresh install) the default; the
        // flyout ran its "Mica" through the system acrylic preset, the widget and csv windows through real mica
        private static BackdropMaterial ResolveBackgroundMaterial(
            BackdropMaterial? saved, string? legacyTag, BackdropMaterial legacyMica, BackdropMaterial fallback) =>
            saved ?? legacyTag switch
            {
                "Mica" => legacyMica,
                "Acrylic" => BackdropMaterial.CustomAcrylic,
                "None" => BackdropMaterial.Solid,
                _ => fallback
            };

        // --- persistence ---

        // takes over the saved settings straight into the backing fields, with no change events and no save;
        // called at startup before any listener exists, and after an import right before the restart
        public void LoadFromData(AppSettingsData data)
        {
            _appTheme = data.AppTheme;
            _appLanguage = data.AppLanguage;
            _technicalTermsInEnglish = data.TechnicalTermsInEnglish;
            _backgroundMaterial = ResolveBackgroundMaterial(
                data.BackgroundMaterial, data.BackdropType, BackdropMaterial.Mica, AppSettingsData.DefaultBackgroundMaterial);
            _tintOpacity = data.TintOpacity;
            _luminosityOpacity = data.LuminosityOpacity;
            _useAccentColor = data.UseAccentColor;
            _customTintColor = data.CustomTintColor;
            _graphColorSource = ResolveGraphColorSource(
                data.GraphColorSource, data.UseGraphAccentColor, AppSettingsData.DefaultGraphColorSource);
            _graphCustomColor = data.GraphCustomColor;
            _graphTimeSpanSeconds = data.GraphTimeSpanSeconds;
            _widgetBoardGraphTimeSpanSeconds = data.WidgetBoardGraphTimeSpanSeconds;
            _widgetBoardGraphColorSource = data.WidgetBoardGraphColorSource;
            _widgetBoardGraphCustomColor = data.WidgetBoardGraphCustomColor;
            _graphLineStyle = data.GraphLineStyle;
            _graphFillFade = data.GraphFillFade;
            _useHardwareIconColors = data.UseHardwareIconColors;
            HardwareColorMode.UseIconColors = _useHardwareIconColors;
            _sensorsUseSensorTypeColors = data.UseSensorTypeColors ?? data.SensorsUseSensorTypeColors;
            _performanceUseSensorTypeColors = data.UseSensorTypeColors ?? data.PerformanceUseSensorTypeColors;
            _showLhmSourceIcon = data.ShowLhmSourceIcon;
            _showWindowsSourceIcon = data.ShowWindowsSourceIcon;
            SensorSourceIcon.SetVisibility(_showLhmSourceIcon, _showWindowsSourceIcon);
            _dataSizeUnitBasis = data.DataSizeUnitBasis;
            _dataSpeedUnitBasis = data.DataSpeedUnitBasis;
            SensorUnitFormatter.DataSizeBasis = _dataSizeUnitBasis;
            SensorUnitFormatter.DataSpeedBasis = _dataSpeedUnitBasis;
            _dataSizeUnitPrefix = data.DataSizeUnitPrefix;
            SensorUnitFormatter.DataSizePrefix = _dataSizeUnitPrefix;
            _dataSpeedUnitPrefix = data.DataSpeedUnitPrefix;
            SensorUnitFormatter.DataSpeedPrefix = _dataSpeedUnitPrefix;
            _clockUnitPrefix = data.ClockUnitPrefix;
            SensorUnitFormatter.ClockPrefix = _clockUnitPrefix;
            _powerUnitPrefix = data.PowerUnitPrefix;
            SensorUnitFormatter.PowerPrefix = _powerUnitPrefix;
            _currentUnitPrefix = data.CurrentUnitPrefix;
            SensorUnitFormatter.CurrentPrefix = _currentUnitPrefix;
            _sensorListDecimalPlaces = data.SensorListDecimalPlaces;
            _sensorListCurrentDisplay = data.SensorListCurrentDisplay;
            _performanceDecimalPlaces = data.PerformanceDecimalPlaces;
            _taskbarFlyoutDecimalPlaces = data.TaskbarFlyoutDecimalPlaces;
            _widgetDecimalPlaces = data.WidgetDecimalPlaces;
            _performanceGraphTimeSpanSeconds = data.PerformanceGraphTimeSpanSeconds;
            _performanceCpuExtendedGraphTimeSpanSeconds =
                data.PerformanceExtendedGraphTimeSpanSeconds ?? data.PerformanceCpuExtendedGraphTimeSpanSeconds;
            _performanceGpuExtendedGraphTimeSpanSeconds =
                data.PerformanceExtendedGraphTimeSpanSeconds ?? data.PerformanceGpuExtendedGraphTimeSpanSeconds;

            _taskbarBackgroundMaterial = ResolveBackgroundMaterial(
                data.TaskbarBackgroundMaterial, data.TaskbarBackdropType, BackdropMaterial.SystemAcrylic,
                AppSettingsData.DefaultTaskbarBackgroundMaterial);
            _taskbarTintOpacity = data.TaskbarTintOpacity;
            _taskbarLuminosityOpacity = data.TaskbarLuminosityOpacity;
            _taskbarUseAccentColor = data.TaskbarUseAccentColor;
            _taskbarCustomTintColor = data.TaskbarCustomTintColor;
            _performanceYMaxBesideValue = data.PerformanceYMaxBesideValue;
            _taskbarFlyoutYMaxBesideValue = data.TaskbarFlyoutYMaxBesideValue;
            _widgetYMaxBesideValue = data.WidgetYMaxBesideValue;
            _widgetCustomSensorOrder = data.WidgetCustomSensorOrder;
            _taskbarCustomSensorOrder = data.TaskbarCustomSensorOrder;
            _taskbarEdges = SeedTaskbarEdges(data.TaskbarEdges, data);
            _taskbarWidgetPositionLocked = data.TaskbarWidgetPositionLocked;
            _taskbarWidgetBeforeTray = data.TaskbarWidgetBeforeTray;
            _taskbarWidgetMonitors = data.TaskbarWidgetMonitors?.ToList();
            _taskbarFlyoutGraphTimeSpanSeconds = data.TaskbarFlyoutGraphTimeSpanSeconds;
            _taskbarFlyoutGraphHeightDip = data.TaskbarFlyoutGraphHeightDip;
            _taskbarFlyoutShortcut = data.TaskbarFlyoutShortcut;

            _minimizeToTray = data.MinimizeToTray;
            _runOnStartup = data.RunOnStartup;
            _delayStartup = data.DelayStartup;
            _startMinimizedToTray = data.StartMinimizedToTray;
            _checkUpdatesOnStartup = data.CheckUpdatesOnStartup;
            _startupPage = data.StartupPage;
            _skippedUpdateVersion = data.SkippedUpdateVersion ?? "";
            _hideSensorsCompletely = data.HideSensorsCompletely;
            _statusReadoutEnabled = data.StatusReadoutEnabled;
            _statusReadoutCollapsed = data.StatusReadoutCollapsed;
            _statusLhmGroupEnabled = data.StatusLhmGroupEnabled;
            _statusWindowsGroupEnabled = data.StatusWindowsGroupEnabled;
            _statusGroupOrder = data.StatusGroupOrder;
            _csvLogFolder = data.CsvLogFolder ?? "";
            _csvNumberFormat = data.CsvNumberFormat;
            _csvDecimalPlaces = data.CsvDecimalPlaces;
            _csvIncludeUnits = data.CsvIncludeUnits;
            _csvPauseSeam = data.CsvPauseSeam;
            _csvFpsListedOrTearing = data.CsvFpsListedOrTearing?.ToList() ?? new();
            _csvFpsOther = data.CsvFpsOther?.ToList() ?? new();
            _csvBackgroundMaterial = data.CsvBackgroundMaterial ?? _backgroundMaterial;
            _csvTintOpacity = data.CsvTintOpacity ?? _tintOpacity;
            _csvLuminosityOpacity = data.CsvLuminosityOpacity ?? _luminosityOpacity;
            _csvUseAccentColor = data.CsvUseAccentColor ?? _useAccentColor;
            _csvCustomTintColor = data.CsvCustomTintColor ?? _customTintColor;
            _lastSensorProfile = data.LastSensorProfile;
            _lastWidgetWindowIndex = data.LastWidgetWindowIndex;

            // the update interval lives on HardwareMonitorService at runtime and only shares this file
            HardwareMonitorService.Instance.UpdateIntervalMs = data.UpdateIntervalMs;

            // the engine switches, handed to the monitor and its Windows source before the loop starts
            _disabledLhmHardware.Clear();
            foreach (string hardwareName in data.DisabledLhmHardware ?? new List<string>())
            {
                _disabledLhmHardware.Add(hardwareName);
            }
            HardwareMonitorService.Instance.SetDisabledHardware(_disabledLhmHardware);
            _winStorageSensorsEnabled = data.WinStorageSensorsEnabled;
            _winWlanSensorsEnabled = data.WinWlanSensorsEnabled;
            HardwareMonitorService.Instance.WindowsSource.IsStorageEnabled = _winStorageSensorsEnabled;
            HardwareMonitorService.Instance.WindowsSource.IsWlanEnabled = _winWlanSensorsEnabled;
            _winDisplayEnabled = data.WinDisplayEnabled;
            HardwareMonitorService.Instance.WindowsSource.IsDisplayEnabled = _winDisplayEnabled;
            _fpsMeasuredProcess = data.FpsMeasuredProcess ?? "";
            FpsSensorSource.Instance.PickedExeName = _fpsMeasuredProcess;
            _winFpsEnabled = data.WinFpsEnabled;
            FpsSensorSource.Instance.IsEnabled = _winFpsEnabled;
            _winMemorySensorsEnabled = data.WinMemorySensorsEnabled;
            WinMemorySensorSource.Instance.IsEnabled = _winMemorySensorsEnabled;
        }

        // the live values as a serializable snapshot
        private AppSettingsData ToData()
        {
            return new AppSettingsData
            {
                AppTheme = _appTheme,
                AppLanguage = _appLanguage,
                TechnicalTermsInEnglish = _technicalTermsInEnglish,
                BackgroundMaterial = _backgroundMaterial,
                TintOpacity = _tintOpacity,
                LuminosityOpacity = _luminosityOpacity,
                UseAccentColor = _useAccentColor,
                CustomTintColor = _customTintColor,
                GraphColorSource = _graphColorSource,
                GraphCustomColor = _graphCustomColor,
                GraphTimeSpanSeconds = _graphTimeSpanSeconds,
                WidgetBoardGraphTimeSpanSeconds = _widgetBoardGraphTimeSpanSeconds,
                WidgetBoardGraphColorSource = _widgetBoardGraphColorSource,
                WidgetBoardGraphCustomColor = _widgetBoardGraphCustomColor,
                GraphLineStyle = _graphLineStyle,
                GraphFillFade = _graphFillFade,
                UseHardwareIconColors = _useHardwareIconColors,
                SensorsUseSensorTypeColors = _sensorsUseSensorTypeColors,
                PerformanceUseSensorTypeColors = _performanceUseSensorTypeColors,
                ShowLhmSourceIcon = _showLhmSourceIcon,
                ShowWindowsSourceIcon = _showWindowsSourceIcon,
                DataSizeUnitBasis = _dataSizeUnitBasis,
                DataSpeedUnitBasis = _dataSpeedUnitBasis,
                DataSizeUnitPrefix = _dataSizeUnitPrefix,
                DataSpeedUnitPrefix = _dataSpeedUnitPrefix,
                ClockUnitPrefix = _clockUnitPrefix,
                PowerUnitPrefix = _powerUnitPrefix,
                CurrentUnitPrefix = _currentUnitPrefix,
                SensorListDecimalPlaces = _sensorListDecimalPlaces,
                SensorListCurrentDisplay = _sensorListCurrentDisplay,
                PerformanceDecimalPlaces = _performanceDecimalPlaces,
                TaskbarFlyoutDecimalPlaces = _taskbarFlyoutDecimalPlaces,
                WidgetDecimalPlaces = _widgetDecimalPlaces,
                PerformanceGraphTimeSpanSeconds = _performanceGraphTimeSpanSeconds,
                PerformanceCpuExtendedGraphTimeSpanSeconds = _performanceCpuExtendedGraphTimeSpanSeconds,
                PerformanceGpuExtendedGraphTimeSpanSeconds = _performanceGpuExtendedGraphTimeSpanSeconds,

                TaskbarBackgroundMaterial = _taskbarBackgroundMaterial,
                TaskbarTintOpacity = _taskbarTintOpacity,
                TaskbarLuminosityOpacity = _taskbarLuminosityOpacity,
                TaskbarUseAccentColor = _taskbarUseAccentColor,
                TaskbarCustomTintColor = _taskbarCustomTintColor,
                PerformanceYMaxBesideValue = _performanceYMaxBesideValue,
                TaskbarFlyoutYMaxBesideValue = _taskbarFlyoutYMaxBesideValue,
                WidgetYMaxBesideValue = _widgetYMaxBesideValue,
                WidgetCustomSensorOrder = _widgetCustomSensorOrder,
                TaskbarCustomSensorOrder = _taskbarCustomSensorOrder,
                TaskbarEdges = CloneTaskbarEdges(),
                TaskbarWidgetPositionLocked = _taskbarWidgetPositionLocked,
                TaskbarWidgetBeforeTray = _taskbarWidgetBeforeTray,
                TaskbarWidgetMonitors = _taskbarWidgetMonitors?.ToList(),
                TaskbarFlyoutGraphTimeSpanSeconds = _taskbarFlyoutGraphTimeSpanSeconds,
                TaskbarFlyoutGraphHeightDip = _taskbarFlyoutGraphHeightDip,
                TaskbarFlyoutShortcut = _taskbarFlyoutShortcut,

                MinimizeToTray = _minimizeToTray,
                RunOnStartup = _runOnStartup,
                DelayStartup = _delayStartup,
                StartMinimizedToTray = _startMinimizedToTray,
                CheckUpdatesOnStartup = _checkUpdatesOnStartup,
                StartupPage = _startupPage,
                SkippedUpdateVersion = _skippedUpdateVersion,
                HideSensorsCompletely = _hideSensorsCompletely,
                StatusReadoutEnabled = _statusReadoutEnabled,
                StatusReadoutCollapsed = _statusReadoutCollapsed,
                StatusLhmGroupEnabled = _statusLhmGroupEnabled,
                StatusWindowsGroupEnabled = _statusWindowsGroupEnabled,
                StatusGroupOrder = _statusGroupOrder,
                CsvLogFolder = _csvLogFolder,
                CsvNumberFormat = _csvNumberFormat,
                CsvDecimalPlaces = _csvDecimalPlaces,
                CsvIncludeUnits = _csvIncludeUnits,
                CsvPauseSeam = _csvPauseSeam,
                CsvFpsListedOrTearing = _csvFpsListedOrTearing.ToList(),
                CsvFpsOther = _csvFpsOther.ToList(),
                CsvBackgroundMaterial = _csvBackgroundMaterial,
                CsvTintOpacity = _csvTintOpacity,
                CsvLuminosityOpacity = _csvLuminosityOpacity,
                CsvUseAccentColor = _csvUseAccentColor,
                CsvCustomTintColor = _csvCustomTintColor,
                LastSensorProfile = _lastSensorProfile,
                LastWidgetWindowIndex = _lastWidgetWindowIndex,
                UpdateIntervalMs = HardwareMonitorService.Instance.UpdateIntervalMs,
                DisabledLhmHardware = new List<string>(_disabledLhmHardware),
                WinStorageSensorsEnabled = _winStorageSensorsEnabled,
                WinWlanSensorsEnabled = _winWlanSensorsEnabled,
                WinDisplayEnabled = _winDisplayEnabled,
                WinFpsEnabled = _winFpsEnabled,
                WinMemorySensorsEnabled = _winMemorySensorsEnabled,
                FpsMeasuredProcess = _fpsMeasuredProcess
            };
        }

        // every setter calls this; public for UpdateIntervalMs, which changes on HardwareMonitorService
        public void SaveDebounced()
        {
            PersistenceService.Instance.SaveSettingsDebounced(ToData());
        }

        // an immediate write past the save-on-change guard; Export uses it, so a backup is live even if
        // settings.json was deleted by a reset
        public void SaveImmediate()
        {
            PersistenceService.Instance.SaveSettingsDebounced(ToData());
        }


        // === events ===

        public event Action<string> ThemeChanged;
        public event Action<BackdropMaterial> BackgroundMaterialChanged;
        public event Action<BackdropMaterial> CsvBackgroundMaterialChanged;
        // no value; the four csv tint values raise it, WindowBackdrop re-reads the group
        public event Action CsvBackdropChanged;
        public event Action<float, float> OpacityChanged;
        public event Action<bool, Color> TintColorChanged;
        public event Action<GraphColorSource, Windows.UI.Color> GraphColorChanged;
        public event Action<double> GraphTimeSpanChanged;
        public event Action<double> WidgetBoardGraphTimeSpanChanged;
        public event Action<GraphColorSource, Windows.UI.Color> WidgetBoardGraphColorChanged;
        public event Action<GraphLineStyle> GraphLineStyleChanged;
        public event Action<bool> GraphFillFadeChanged;

        // no value; consumers re-read the switch
        public event Action HardwareIconColorsChanged;
        public event Action SensorsSensorTypeColorsChanged;
        public event Action PerformanceSensorTypeColorsChanged;

        // no value; both unit settings raise it, consumers re-read from SensorUnitFormatter
        public event Action DataUnitBasisChanged;

        // no value; every unit prefix setting raises it, consumers re-read from SensorUnitFormatter
        public event Action UnitPrefixChanged;

        // no value; every per surface decimal setting raises it, consumers re-read through GetDecimalPlaces
        public event Action DecimalPlacesChanged;

        // no value; consumers re-read SensorListCurrentDisplay
        public event Action SensorListCurrentDisplayChanged;

        // no value; both performance time spans raise it
        public event Action PerformanceGraphTimeSpanChanged;

        // no value; consumers re-read FpsMeasuredProcess
        public event Action FpsMeasuredProcessChanged;

        public event Action<BackdropMaterial> TaskbarBackgroundMaterialChanged;
        public event Action<float, float> TaskbarOpacityChanged;
        public event Action<bool, Color> TaskbarTintColorChanged;
        public event Action<GraphColorSource, Windows.UI.Color> TaskbarGraphColorChanged;
        public event Action<double> TaskbarGraphTimeSpanChanged;
        public event Action<int> TaskbarGraphWidthChanged;
        public event Action<bool> TaskbarGraphBackgroundChanged;
        public event Action<string> ActiveTaskbarEdgeChanged;
        public event Action<string> TaskbarSideGraphDirectionChanged;
        public event Action<int> TaskbarSideTitleLinesChanged;

        // no value; font size, SemiBold value and the arrangement of the active card, consumers re-read them
        public event Action TaskbarLabelLayoutChanged;
        public event Action<bool> TaskbarGraphBlurChanged;
        public event Action<bool> TaskbarCompactCardsChanged;

        // no value; any of the three y-max positions, consumers re-read through IsYMaxBesideValue
        public event Action YMaxPositionChanged;
        public event Action<bool> WidgetCustomSensorOrderChanged;
        public event Action<bool> TaskbarCustomSensorOrderChanged;
        public event Action<string> TaskbarFlyoutAlignmentChanged;
        public event Action<bool> TaskbarWidgetPositionLockedChanged;
        public event Action<bool> TaskbarWidgetBeforeTrayChanged;
        public event Action TaskbarWidgetMonitorsChanged;
        public event Action<double> TaskbarFlyoutGraphTimeSpanChanged;
        public event Action<double> TaskbarFlyoutGraphHeightChanged;

        // no value; consumers re-read the shortcut
        public event Action TaskbarFlyoutShortcutChanged;

        public event Action<bool> MinimizeToTrayChanged;
        public event Action<bool> HideSensorsCompletelyChanged;
        // one event for all five status readout settings, read back as a set
        public event Action StatusReadoutChanged;
    }
}
