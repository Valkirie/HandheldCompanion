using ColorPicker;
using ColorPicker.Models;
using HandheldCompanion.Controllers;
using HandheldCompanion.Devices;
using HandheldCompanion.Helpers;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.ViewModels;
using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Windows.UI.ViewManagement;
using static HandheldCompanion.Utils.DeviceUtils;
using Page = System.Windows.Controls.Page;

namespace HandheldCompanion.Views.Pages
{
    /// <summary>
    /// Interaction logic for DevicePage.xaml
    /// </summary>
    public partial class DevicePage : Page
    {
        private Color prevMainColor = new();
        private Color prevSecondColor = new();

        public DevicePage()
        {
            DataContext = new DevicePageViewModel();
            InitializeComponent();
        }

        public DevicePage(string? Tag) : this()
        {
            this.Tag = Tag;

            App.uiSettings.ColorValuesChanged += OnColorValuesChanged;

            // raise events
            switch (ManagerFactory.settingsManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.settingsManager.Initialized += SettingsManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QuerySettings();
                    break;
            }
        }

        private void SettingsManager_Initialized()
        {
            QuerySettings();
        }

        private void QuerySettings()
        {
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

            // raise events
            SettingsManager_SettingValueChanged("ConfigurableTDPOverride", ManagerFactory.settingsManager.GetString("ConfigurableTDPOverride"), false, true);
            SettingsManager_SettingValueChanged("ConfigurableTDPOverrideDown", ManagerFactory.settingsManager.GetString("ConfigurableTDPOverrideDown"), false, true);
            SettingsManager_SettingValueChanged("ConfigurableTDPOverrideUp", ManagerFactory.settingsManager.GetString("ConfigurableTDPOverrideUp"), false, true);
            SettingsManager_SettingValueChanged("LEDSettingsEnabled", ManagerFactory.settingsManager.GetString("LEDSettingsEnabled"), false, true);
            SettingsManager_SettingValueChanged("LEDSettingsUseAccentColor", ManagerFactory.settingsManager.GetString("LEDSettingsUseAccentColor"), false, true);
            SettingsManager_SettingValueChanged("LEDBrightness", ManagerFactory.settingsManager.GetString("LEDBrightness"), false, true);
            SettingsManager_SettingValueChanged("LEDSpeed", ManagerFactory.settingsManager.GetString("LEDSpeed"), false, true);
            SettingsManager_SettingValueChanged("LEDMainColor", ManagerFactory.settingsManager.GetString("LEDMainColor"), false, true);
            SettingsManager_SettingValueChanged("LEDSecondColor", ManagerFactory.settingsManager.GetString("LEDSecondColor"), false, true);
            SettingsManager_SettingValueChanged("LEDAmbilightVerticalBlackBarDetection", ManagerFactory.settingsManager.GetString("LEDAmbilightVerticalBlackBarDetection"), false, true);
            SettingsManager_SettingValueChanged("LEDUseSecondColor", ManagerFactory.settingsManager.GetString("LEDUseSecondColor"), false, true);
            SettingsManager_SettingValueChanged("LEDSecondUseAccentColor", ManagerFactory.settingsManager.GetString("LEDSecondUseAccentColor"), false, true);
            SettingsManager_SettingValueChanged("LEDSecondSetBreathing", ManagerFactory.settingsManager.GetString("LEDSecondSetBreathing"), false, true);
            SettingsManager_SettingValueChanged("LegionControllerPassthrough", ManagerFactory.settingsManager.GetString("LegionControllerPassthrough"), false, true);
            SettingsManager_SettingValueChanged("LegionControllerSwap", ManagerFactory.settingsManager.GetString("LegionControllerSwap"), false, true);
            SettingsManager_SettingValueChanged("LegionControllerGyroIndex", ManagerFactory.settingsManager.GetString("LegionControllerGyroIndex"), false, true);
            SettingsManager_SettingValueChanged("ZotacGamingZoneVRAM", ManagerFactory.settingsManager.GetString("ZotacGamingZoneVRAM"), false, true);
            SettingsManager_SettingValueChanged("BatteryChargeLimit", ManagerFactory.settingsManager.GetString("BatteryChargeLimit"), false, true);
            SettingsManager_SettingValueChanged("BatteryChargeLimitPercent", ManagerFactory.settingsManager.GetString("BatteryChargeLimitPercent"), false, true);
            SettingsManager_SettingValueChanged("SensorPlacement", ManagerFactory.settingsManager.GetString("SensorPlacement"), false, true);
            SettingsManager_SettingValueChanged("SensorPlacementUpsideDown", ManagerFactory.settingsManager.GetString("SensorPlacementUpsideDown"), false, true);
            SettingsManager_SettingValueChanged("RyzenAdjCoAll", ManagerFactory.settingsManager.GetString("RyzenAdjCoAll"), false, true);
            SettingsManager_SettingValueChanged("RyzenAdjCoGfx", ManagerFactory.settingsManager.GetString("RyzenAdjCoGfx"), false, true);
            SettingsManager_SettingValueChanged("MsrUndervoltCore", ManagerFactory.settingsManager.GetString("MsrUndervoltCore"), false, true);
            SettingsManager_SettingValueChanged("MsrUndervoltGpu", ManagerFactory.settingsManager.GetString("MsrUndervoltGpu"), false, true);
            SettingsManager_SettingValueChanged("MsrUndervoltSoc", ManagerFactory.settingsManager.GetString("MsrUndervoltSoc"), false, true);
        }

        public void Dispose()
        {
            App.uiSettings.ColorValuesChanged -= OnColorValuesChanged;
            ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
            ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
        }

        private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            // UI thread
            UIHelper.TryBeginInvoke(() =>
            {
                switch (name)
                {
                    case "ConfigurableTDPOverride":
                        Toggle_cTDP.IsOn = Convert.ToBoolean(value);
                        break;
                    case "ConfigurableTDPOverrideDown":
                        NumberBox_TDPMin.Value = Convert.ToDouble(value);
                        break;
                    case "ConfigurableTDPOverrideUp":
                        NumberBox_TDPMax.Value = Convert.ToDouble(value);
                        break;
                    case "LEDSettingsEnabled":
                        UseDynamicLightingToggle.IsOn = Convert.ToBoolean(value);
                        break;
                    case "LEDSettingsUseAccentColor":
                        MatchAccentColor.IsOn = Convert.ToBoolean(value);

                        if (MatchAccentColor.IsOn)
                            SetAccentColor();
                        break;
                    case "LEDBrightness":
                        SliderLEDBrightness.Value = Convert.ToDouble(value);
                        break;
                    case "LEDSpeed":
                        SliderLEDSpeed.Value = Convert.ToDouble(value);
                        break;
                    case "LEDMainColor":
                        MainColorPicker.SelectedColor = (Color)ColorConverter.ConvertFromString(Convert.ToString(value));
                        break;
                    case "LEDSecondColor":
                        SecondColorPicker.SelectedColor = (Color)ColorConverter.ConvertFromString(Convert.ToString(value));
                        break;
                    case "LEDAmbilightVerticalBlackBarDetection":
                        Toggle_AmbilightVerticalBlackBarDetection.IsOn = Convert.ToBoolean(value);
                        break;
                    case "LEDUseSecondColor":
                        Toggle_UseSecondColor.IsOn = Convert.ToBoolean(value);
                        break;
                    case "LEDSecondUseAccentColor":
                        if (initializing && HasSecondLEDSet && Convert.ToBoolean(value))
                            ApplyAccentColor(false);
                        break;
                    case "LEDSecondSetBreathing":
                        Toggle_SecondSetBreathing.IsOn = Convert.ToBoolean(value);
                        break;
                    case "BatteryChargeLimit":
                        Toggle_BatteryChargeLimit.IsOn = Convert.ToBoolean(value);
                        break;
                    case "BatteryChargeLimitPercent":
                        Slider_BatteryChargeLimitPercent.Value = Convert.ToInt32(value);
                        break;
                    case "SensorPlacement":
                        UpdateUI_SensorPlacement(Convert.ToInt32(value));
                        break;
                    case "SensorPlacementUpsideDown":
                        Toggle_SensorPlacementUpsideDown.IsOn = Convert.ToBoolean(value);
                        break;
                    case "RyzenAdjCoAll":
                        NumberBox_SetCoAll.Value = Convert.ToInt32(value);
                        break;
                    case "RyzenAdjCoGfx":
                        NumberBox_SetCoGfx.Value = Convert.ToInt32(value);
                        break;
                    case "MsrUndervoltCore":
                        NumberBox_SetMsrCore.Value = Convert.ToInt32(value);
                        break;
                    case "MsrUndervoltGpu":
                        NumberBox_SetMsrGpu.Value = Convert.ToInt32(value);
                        break;
                    case "MsrUndervoltSoc":
                        NumberBox_SetMsrSoc.Value = Convert.ToInt32(value);
                        break;
                }
            });
        }

        private void OnColorValuesChanged(UISettings sender, object args)
        {
            // UI thread
            UIHelper.TryBeginInvoke(() =>
            {
                if (MatchAccentColor.IsOn)
                    SetAccentColor();
                if (HasSecondLEDSet && ManagerFactory.settingsManager.GetBoolean("LEDSecondUseAccentColor"))
                    ApplyAccentColor(false);
            });
        }

        private async void Toggle_cTDP_Toggled(object? sender, RoutedEventArgs? e)
        {
            if (!IsLoaded)
                return;

            bool enabled = Toggle_cTDP.IsOn;
            if (enabled)
            {
                // todo: translate me
                Task<ContentDialogResult> dialogTask = new Dialog(MainWindow.GetCurrent())
                {
                    Title = "Warning",
                    Content = "Altering minimum and maximum CPU power values might cause instabilities. Product warranties may not apply if the processor is operated beyond its specifications. Use at your own risk.",
                    CloseButtonText = Properties.Resources.ProfilesPage_Cancel,
                    PrimaryButtonText = Properties.Resources.ProfilesPage_OK,
                    DefaultButton = ContentDialogButton.Primary
                }.ShowAsync();

                await dialogTask; // sync call

                switch (dialogTask.Result)
                {
                    case ContentDialogResult.Primary:
                        break;
                    default:
                    case ContentDialogResult.None:
                        // restore previous state
                        Toggle_cTDP.IsOn = false;
                        return;
                }
            }

            ManagerFactory.settingsManager.SetProperty("ConfigurableTDPOverride", enabled);
            ManagerFactory.settingsManager.SetProperty("ConfigurableTDPOverrideUp", NumberBox_TDPMax.Value);
            ManagerFactory.settingsManager.SetProperty("ConfigurableTDPOverrideDown", NumberBox_TDPMin.Value);
        }

        private void NumberBox_TDPMax_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_TDPMax.Value;
            if (double.IsNaN(value))
                return;

            NumberBox_TDPMin.Maximum = value;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("ConfigurableTDPOverrideUp", value);
        }

        private void NumberBox_TDPMin_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_TDPMin.Value;
            if (double.IsNaN(value))
                return;

            NumberBox_TDPMax.Minimum = value;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("ConfigurableTDPOverrideDown", value);
        }

        private void UseDynamicLightingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDSettingsEnabled", UseDynamicLightingToggle.IsOn);
        }

        private void MatchAccentColor_Toggled(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded)
                return;

            // Settings synchronization must not replace saved custom colors with the accent.
            if (MatchAccentColor.IsOn == ManagerFactory.settingsManager.GetBoolean("LEDSettingsUseAccentColor"))
                return;

            if (MatchAccentColor.IsOn)
            {
                SaveColor(true);
                if (!HasSecondLEDSet)
                    SaveColor(false);
                SetAccentColor();
            }
            else
            {
                RestoreColor(true);
                if (!HasSecondLEDSet)
                    RestoreColor(false);
            }

            ManagerFactory.settingsManager.SetProperty("LEDSettingsUseAccentColor", MatchAccentColor.IsOn);
        }

        private static bool HasSecondLEDSet => IDevice.GetCurrent().Capabilities.HasFlag(DeviceCapabilities.DynamicLightingSecondLEDSet);

        private void SaveColor(bool main)
        {
            string name = main ? "LEDMainColor" : "LEDSecondColor";
            ManagerFactory.settingsManager.SetProperty(name + "Saved", ManagerFactory.settingsManager.GetString(name));
        }

        private void RestoreColor(bool main)
        {
            string name = main ? "LEDMainColor" : "LEDSecondColor";
            string saved = ManagerFactory.settingsManager.GetString(name + "Saved");
            if (string.IsNullOrEmpty(saved))
                return;

            ManagerFactory.settingsManager.SetProperty(name, saved);
            (main ? MainColorPicker : SecondColorPicker).SelectedColor = ManagerFactory.settingsManager.GetColor(name);
        }

        private void ApplyAccentColor(bool main)
        {
            Color accent = (Color)ColorConverter.ConvertFromString(Convert.ToString(App.uiSettings.GetColorValue(UIColorType.Accent).ToString()));
            (main ? MainColorPicker : SecondColorPicker).SelectedColor = accent;
            ManagerFactory.settingsManager.SetProperty(main ? "LEDMainColor" : "LEDSecondColor", accent);
        }

        private void SetAccentColor()
        {
            ApplyAccentColor(true);
            if (!HasSecondLEDSet)
                ApplyAccentColor(false);
        }

        private void MainColorPicker_ColorChanged(object sender, RoutedEventArgs e)
        {
            // workaround: NotifyableColor is raising ColorChanged event infinitely
            ColorRoutedEventArgs colorArgs = (ColorRoutedEventArgs)e;
            if (prevMainColor == colorArgs.Color)
                return;
            prevMainColor = colorArgs.Color;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDMainColor", prevMainColor.ToString());
        }

        private void SecondColorPicker_ColorChanged(object sender, RoutedEventArgs e)
        {
            // workaround: NotifyableColor is raising ColorChanged event infinitely
            ColorRoutedEventArgs colorArgs = (ColorRoutedEventArgs)e;
            if (prevSecondColor == colorArgs.Color)
                return;
            prevSecondColor = colorArgs.Color;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDSecondColor", prevSecondColor.ToString());
        }

        private void SliderLEDBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            var value = SliderLEDBrightness.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDBrightness", value);
        }

        private async void Toggle_AmbilightVerticalBlackBarDetection_Toggled(object? sender, RoutedEventArgs? e)
        {
            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDAmbilightVerticalBlackBarDetection", Toggle_AmbilightVerticalBlackBarDetection.IsOn);
        }

        private void Toggle_SecondSetBreathing_Toggled(object? sender, RoutedEventArgs? e)
        {
            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDSecondSetBreathing", Toggle_SecondSetBreathing.IsOn);
        }

        private async void Toggle_UseSecondColor_Toggled(object? sender, RoutedEventArgs? e)
        {
            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDUseSecondColor", Toggle_UseSecondColor.IsOn);
        }

        private void SliderLEDSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            var value = SliderLEDSpeed.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("LEDSpeed", value);
        }

        private void Toggle_BatteryChargeLimit_Toggled(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("BatteryChargeLimit", Toggle_BatteryChargeLimit.IsOn);
        }

        private void Slider_BatteryChargeLimitPercent_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            var value = Slider_BatteryChargeLimitPercent.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("BatteryChargeLimitPercent", (int)value);
        }

        private void NumberBox_SetCoAll_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_SetCoAll.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("RyzenAdjCoAll", value);
        }

        private void NumberBox_SetCoGfx_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_SetCoGfx.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("RyzenAdjCoGfx", value);
        }

        private void NumberBox_TctlLimit_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_TctlLimit.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("TctlLimit", (uint)value);
        }

        private void NumberBox_SkinTemperatureLimit_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_SkinTemperatureLimit.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("SkinTemperatureLimit", (uint)value);
        }

        private void NumberBox_SetMsrCore_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_SetMsrCore.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("MsrUndervoltCore", value);
        }

        private void NumberBox_SetMsrGpu_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_SetMsrGpu.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("MsrUndervoltGpu", value);
        }

        private void NumberBox_SetMsrSoc_ValueChanged(NumberBox? sender, NumberBoxValueChangedEventArgs? args)
        {
            var value = NumberBox_SetMsrSoc.Value;
            if (double.IsNaN(value))
                return;

            if (!IsLoaded)
                return;

            ManagerFactory.settingsManager.SetProperty("MsrUndervoltSoc", value);
        }

        #region Sensor
        private void ui_button_calibrate_Click(object sender, RoutedEventArgs e)
        {
            // update dependencies
            SensorFamily sensorFamily = SensorsManager.ActiveSensorFamily;

            switch (sensorFamily)
            {
                case SensorFamily.Windows:
                case SensorFamily.SerialUSBIMU:
                    SensorsManager.Calibrate(IDevice.GetCurrent().GamepadMotion);
                    break;

                case SensorFamily.Controller:
                    IController? controller = ControllerManager.GetTarget();
                    controller?.Calibrate();
                    break;
            }
        }

        private void SensorPlacement_Click(object sender, RoutedEventArgs? e)
        {
            var Tag = int.Parse((string)((Button)sender).Tag);

            UpdateUI_SensorPlacement(Tag);

            if (IsLoaded)
                ManagerFactory.settingsManager.SetProperty("SensorPlacement", Tag);
        }

        private void UpdateUI_SensorPlacement(int? SensorPlacement)
        {
            foreach (Button button in Grid_SensorPlacementVisualisation.Children.OfType<Button>())
                if (int.Parse((string)button.Tag) == SensorPlacement)
                    button.SetResourceReference(BackgroundProperty, "SystemControlForegroundAccentBrush");
                else
                    button.SetResourceReference(BackgroundProperty, "SystemControlHighlightAltBaseLowBrush");
        }

        private void Toggle_SensorPlacementUpsideDown_Toggled(object? sender, RoutedEventArgs? e)
        {
            if (!IsLoaded)
                return;

            if (sender is ToggleSwitch toggleSwitch)
            {
                bool isUpsideDown = toggleSwitch.IsOn;
                ManagerFactory.settingsManager.SetProperty("SensorPlacementUpsideDown", isUpsideDown);
            }
        }
        #endregion
    }
}