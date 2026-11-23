using HandheldCompanion.Commands.Functions.HC;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using System;
using System.Linq;
using WindowsInput.Events;
using static HandheldCompanion.IGCL.IGCLBackend;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices;
public partial class ClawA1M : IDevice
{
    public ClawA1M()
    {
        // device specific settings
        ProductIllustration = "device_msi_claw";
        // used to monitor OEM specific inputs
        vendorId = 0x0DB0;
        productIds = [PID_XINPUT, PID_DINPUT, PID_TESTING];
        hidFilters = new()
        {
            {
                PID_XINPUT,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            },
            {
                PID_DINPUT,
                new HidFilter(unchecked((short)0xFFF0), unchecked(0x0040))
            },
        };
        // https://www.intel.com/content/www/us/en/products/sku/236847/intel-core-ultra-7-processor-155h-24m-cache-up-to-4-80-ghz/specifications.html
        nTDP = new double[]
        {
            30,
            30,
            35
        };
        cTDP = new double[]
        {
            20,
            45
        };
        GfxClock = new double[]
        {
            100,
            2250
        };
        CpuClock = 4800;
        // IMU matrices are now loaded from ClawA1M.json via IDevice.ApplyDeviceConfiguration()
        // device specific capacities
        Capabilities |= DeviceCapabilities.FanControl;
        Capabilities |= DeviceCapabilities.DynamicLighting;
        Capabilities |= DeviceCapabilities.FanOverride;
        Capabilities |= DeviceCapabilities.OEMCPU;
        Capabilities |= DeviceCapabilities.BatteryChargeLimit;
        Capabilities |= DeviceCapabilities.BatteryChargeLimitPercent;
        // dynamic lighting capacities
        DynamicLightingCapabilities |= LEDLevel.SolidColor;
        DynamicLightingCapabilities |= LEDLevel.Ambilight;
        // battery bypass settings
        BatteryBypassMin = 60;
        BatteryBypassMax = 100;
        BatteryBypassStep = 20;
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileMSIClawBetterBattery, Properties.Resources.PowerProfileMSIClawBetterBatteryDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterBattery, CPUBoostLevel = CPUBoostLevel.Disabled, Guid = BetterBatteryGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 20.0d, 20.0d, 20.0d }, IntelEnduranceGamingEnabled = true, IntelEnduranceGamingPreset = (int)ctl_3d_endurance_gaming_mode_t.MAX // 30fps
 });
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileMSIClawBetterPerformance, Properties.Resources.PowerProfileMSIClawBetterPerformanceDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterPerformance, Guid = BetterPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 30.0d, 30.0d, 30.0d }, IntelEnduranceGamingEnabled = true, IntelEnduranceGamingPreset = (int)ctl_3d_endurance_gaming_mode_t.PERFORMANCE // 60fps
 });
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileMSIClawBestPerformance, Properties.Resources.PowerProfileMSIClawBestPerformanceDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BestPerformance, Guid = BestPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 35.0d, 35.0d, 35.0d }, IntelEnduranceGamingEnabled = false, IntelEnduranceGamingPreset = (int)ctl_3d_endurance_gaming_mode_t.PERFORMANCE // GPU Auto TDP is Off, FPS depends on the game, and it can be up to 120
 });
        OEMChords.Add(new KeyboardChord(name: "CLAW", button: ButtonFlags.OEM1));
        OEMChords.Add(new KeyboardChord(name: "QS", button: ButtonFlags.OEM2));
        OEMChords.Add(new KeyboardChord(name: "M1", button: ButtonFlags.OEM3));
        OEMChords.Add(new KeyboardChord(name: "M2", button: ButtonFlags.OEM4));
        // Disabled this one as MSI also sends an Xbox guide input when Menu key is pressed.
        OEMChords.Add(new KeyboardChord("LButton", [KeyCode.LButton | KeyCode.OemClear], [KeyCode.LButton | KeyCode.OemClear], true, ButtonFlags.None));
        // Hacky, BIOS 10F
        OEMChords.Add(new KeyboardChord("QS", [KeyCode.LWin, KeyCode.G], [KeyCode.G, KeyCode.LWin], true, ButtonFlags.OEM2));
        OEMChords.Add(new KeyboardChord("QS, Long-press", [KeyCode.LWin, KeyCode.Tab], [KeyCode.Tab, KeyCode.LWin], true, ButtonFlags.OEM2));
        // prepare hotkeys
        DeviceHotkeys[typeof(MainWindowCommands)].inputsChord.ButtonState[ButtonFlags.OEM1] = true;
        DeviceHotkeys[typeof(QuickToolsCommands)].inputsChord.ButtonState[ButtonFlags.OEM2] = true;
    }

    public override void PowerProfileManager_Applied(PowerProfile profile, UpdateSource source)
    {
        ApplyFanProfile(profile.FanProfile);
        ApplyPowerProfile(profile);
    }

    protected override void QuerySettings()
    {
        // raise events
        SettingsManager_SettingValueChanged("MSIClawControllerIndex", ManagerFactory.settingsManager.GetInt("MSIClawControllerIndex"), false, true);
        SettingsManager_SettingValueChanged("BatteryChargeLimit", ManagerFactory.settingsManager.GetInt("BatteryChargeLimit"), false, true);
        SettingsManager_SettingValueChanged("BatteryChargeLimitPercent", ManagerFactory.settingsManager.GetInt("BatteryChargeLimitPercent"), false, true);
        base.QuerySettings();
    }

    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "BatteryChargeLimit":
            {
                bool enabled = Convert.ToBoolean(value);
                SetBatteryMaster(enabled);
            }

                break;
            case "BatteryChargeLimitPercent":
                int percent = Convert.ToInt32(value);
                SetBatteryChargeLimit(percent);
                break;
            case "MSIClawControllerIndex":
            {
                gamepadMode = (GamepadMode)Convert.ToInt32(value);
                ApplyM12Configuration();
                SwitchMode(gamepadMode);
            }

                break;
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }

    public DeviceVersion? FirmwareDevice => deviceVersions.MinBy(version => Math.Abs(version.Firmware - Firmware));
    public override bool IsSupported => FirmwareDevice?.Firmware == Firmware;
}
