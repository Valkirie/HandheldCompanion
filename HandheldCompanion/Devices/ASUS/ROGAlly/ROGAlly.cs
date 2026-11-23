using HandheldCompanion.Commands.Functions.HC;
using HandheldCompanion.Devices.ASUS;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using System;
using WindowsInput.Events;
using static HandheldCompanion.Utils.DeviceUtils;
using AsusDevice = HandheldCompanion.Devices.ASUS.ASUS;

namespace HandheldCompanion.Devices;
public partial class ROGAlly : AsusDevice
{
    public ROGAlly()
    {
        // device specific settings
        ProductIllustration = "device_rog_ally";
        // used to monitor OEM specific inputs
        vendorId = 0x0B05;
        productIds = [0x1ABE, 0x1B4C];
        // https://www.amd.com/en/products/processors/handhelds/ryzen-z-series/z1-series/z1-extreme.html
        // https://www.amd.com/fr/products/processors/laptop/ryzen/7000-series/amd-ryzen-7-7840u.html
        nTDP = new double[]
        {
            15,
            15,
            20
        };
        cTDP = new double[]
        {
            5,
            30
        };
        GfxClock = new double[]
        {
            100,
            2700
        };
        CpuClock = 5100;
        // IMU matrices loaded from ROGAlly.json
        // device specific capacities
        Capabilities |= DeviceCapabilities.FanControl;
        Capabilities |= DeviceCapabilities.DynamicLighting;
        Capabilities |= DeviceCapabilities.DynamicLightingBrightness;
        Capabilities |= DeviceCapabilities.BatteryChargeLimit;
        Capabilities |= DeviceCapabilities.BatteryChargeLimitPercent;
        Capabilities |= DeviceCapabilities.OEMCPU;
        // dynamic lighting capacities
        DynamicLightingCapabilities |= LEDLevel.SolidColor;
        DynamicLightingCapabilities |= LEDLevel.Breathing;
        DynamicLightingCapabilities |= LEDLevel.Rainbow;
        DynamicLightingCapabilities |= LEDLevel.Wheel;
        DynamicLightingCapabilities |= LEDLevel.Ambilight;
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileROGAllyBetterBattery, Properties.Resources.PowerProfileROGAllyBetterBatteryDesc) { Default = true, DeviceDefault = true, OEMPowerMode = (int)AsusMode.Silent, OSPowerMode = OSPowerMode.BetterBattery, CPUBoostLevel = CPUBoostLevel.Disabled, Guid = BetterBatteryGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 10.0d, 10.0d, 10.0d } });
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileROGAllyBetterPerformance, Properties.Resources.PowerProfileROGAllyBetterPerformanceDesc) { Default = true, DeviceDefault = true, OEMPowerMode = (int)AsusMode.Performance, OSPowerMode = OSPowerMode.BetterPerformance, Guid = BetterPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 15.0d, 15.0d, 15.0d } });
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileROGAllyBestPerformance, Properties.Resources.PowerProfileROGAllyBestPerformanceDesc) { Default = true, DeviceDefault = true, OEMPowerMode = (int)AsusMode.Turbo, OSPowerMode = OSPowerMode.BestPerformance, Guid = BestPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 25.0d, 25.0d, 25.0d } });
        OEMChords.Add(new KeyboardChord("CC", [], [], false, ButtonFlags.OEM1));
        OEMChords.Add(new KeyboardChord("AC", [], [], false, ButtonFlags.OEM2));
        OEMChords.Add(new KeyboardChord("LIB", [], [], false, ButtonFlags.OEM5));
        // M1 and M2 do a repeating input when holding the button
        OEMChords.Add(new KeyboardChord("M1", [KeyCode.F18], [KeyCode.F18], false, ButtonFlags.OEM3));
        OEMChords.Add(new KeyboardChord("M2", [KeyCode.F17], [KeyCode.F17], false, ButtonFlags.OEM4));
        // prepare hotkeys
        DeviceHotkeys[typeof(MainWindowCommands)].inputsChord.ButtonState[ButtonFlags.OEM2] = true;
        DeviceHotkeys[typeof(QuickToolsCommands)].inputsChord.ButtonState[ButtonFlags.OEM1] = true;
    }

    protected override void QuerySettings()
    {
        // raise events
        SettingsManager_SettingValueChanged("BatteryChargeLimit", ManagerFactory.settingsManager.GetString("BatteryChargeLimit"), false, true);
        SettingsManager_SettingValueChanged("BatteryChargeLimitPercent", ManagerFactory.settingsManager.GetString("BatteryChargeLimitPercent"), false, true);
        base.QuerySettings();
    }

    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "BatteryChargeLimit":
                bool enabled = Convert.ToBoolean(value);
                switch (enabled)
                {
                    case false:
                        SetBatteryChargeLimit(100);
                        break;
                    case true:
                        int percent = Convert.ToInt32(ManagerFactory.settingsManager.GetInt("BatteryChargeLimitPercent"));
                        SetBatteryChargeLimit(percent);
                        break;
                }

                break;
            case "BatteryChargeLimitPercent":
            {
                int percent = Convert.ToInt32(value);
                SetBatteryChargeLimit(percent);
            }

                break;
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }
}
