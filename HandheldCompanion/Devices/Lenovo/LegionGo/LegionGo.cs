using HandheldCompanion.Commands.Functions.HC;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using System;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGo : IDevice
{
    public LegionGo()
    {
        // battery bypass settings
        BatteryBypassMin = 80;
        BatteryBypassMax = 80;
        // Quiet
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileLegionGoBetterBattery, Properties.Resources.PowerProfileLegionGoBetterBatteryDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterBattery, CPUBoostLevel = CPUBoostLevel.Disabled, OEMPowerMode = (int)LegionMode.Quiet, Guid = BetterBatteryGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 8.0d, 8.0d, 8.0d } });
        // Balanced
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileLegionGoBetterPerformance, Properties.Resources.PowerProfileLegionGoBetterPerformanceDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterPerformance, OEMPowerMode = (int)LegionMode.Balanced, Guid = BetterPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 15.0d, 15.0d, 15.0d } });
        // Performance
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileLegionGoBestPerformance, Properties.Resources.PowerProfileLegionGoBestPerformanceDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BestPerformance, OEMPowerMode = (int)LegionMode.Performance, Guid = BestPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 25.0d, 25.0d, 25.0d } });
        // device specific capacities
        Capabilities |= DeviceCapabilities.FanControl;
        Capabilities |= DeviceCapabilities.FanOverride;
        Capabilities |= DeviceCapabilities.DynamicLighting;
        Capabilities |= DeviceCapabilities.DynamicLightingBrightness;
        Capabilities |= DeviceCapabilities.BatteryChargeLimit;
        Capabilities |= DeviceCapabilities.OEMCPU;
        // dynamic lighting capacities
        DynamicLightingCapabilities |= LEDLevel.SolidColor;
        DynamicLightingCapabilities |= LEDLevel.Breathing;
        DynamicLightingCapabilities |= LEDLevel.Rainbow;
        DynamicLightingCapabilities |= LEDLevel.Wheel;
        OEMChords.Add(new KeyboardChord("LegionR", [], [], false, ButtonFlags.OEM1));
        OEMChords.Add(new KeyboardChord("LegionL", [], [], false, ButtonFlags.OEM2));
        // prepare hotkeys
        DeviceHotkeys[typeof(MainWindowCommands)].inputsChord.ButtonState[ButtonFlags.OEM2] = true;
        DeviceHotkeys[typeof(QuickToolsCommands)].inputsChord.ButtonState[ButtonFlags.OEM1] = true;
    }

    protected override void QuerySettings()
    {
        // raise events
        SettingsManager_SettingValueChanged("BatteryChargeLimit", ManagerFactory.settingsManager.GetBoolean("BatteryChargeLimit"), false, true);
        SettingsManager_SettingValueChanged("LegionControllerPassthrough", ManagerFactory.settingsManager.GetBoolean("LegionControllerPassthrough"), false, true);
        base.QuerySettings();
    }

    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "BatteryChargeLimit":
                SetBatteryChargeLimit(Convert.ToBoolean(value));
                break;
            case "LegionControllerPassthrough":
                SetPassthrough(Convert.ToBoolean(value));
                break;
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }

    public override void PowerProfileManager_Applied(PowerProfile profile, UpdateSource source)
    {
        // get current fan mode and set it to the desired one if different
        // this has to happen before we try setting custom fan/TDP ?
        int currentFanMode = GetSmartFanMode();
        if (Enum.IsDefined(typeof(LegionMode), profile.OEMPowerMode) && currentFanMode != profile.OEMPowerMode)
            SetSmartFanMode(profile.OEMPowerMode);
        ApplyLegionFanProfile(profile.FanProfile);
    }
}
