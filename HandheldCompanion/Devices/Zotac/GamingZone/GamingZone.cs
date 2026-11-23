using HandheldCompanion.Commands.Functions.HC;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using System;
using System.Linq;
using WindowsInput.Events;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone : IDevice
{
    public GamingZone()
    {
        // device specific settings
        this.ProductIllustration = "device_zotac_zone";
        this.UseOpenLib = true;
        // used to monitor OEM specific inputs
        vendorId = 0x1EE9;
        productIds = [0x1590];
        ECDetails = new ECDetails
        {
            AddressFanControl = 0x44A, // EC RAM: mode (manual/auto)
            AddressFanDuty = 0x44B, // EC RAM: fan speed (PWM 0-255)
            AddressStatusCommandPort = 0x4E, // I/O port: status/command (decimal ECDetails.AddressStatusCommandPort)
            AddressDataPort = 0x4F, // I/O port: data (decimal ECDetails.AddressDataPort)
            FanValueMin = 0,
            FanValueMax = 255
        };
        // https://www.amd.com/fr/products/processors/laptop/ryzen/7000-series/amd-ryzen-7-7840u.html
        // https://www.amd.com/fr/products/processors/laptop/ryzen/8000-series/amd-ryzen-7-8840u.html
        this.nTDP = new double[]
        {
            15,
            15,
            30
        };
        this.cTDP = new double[]
        {
            8,
            30
        };
        this.GfxClock = new double[]
        {
            100,
            2700
        };
        this.CpuClock = 5100;
        // IMU matrices loaded from GamingZone.json
        this.OEMChords.Add(new KeyboardChord("ZOTAC key", [KeyCode.LControl, KeyCode.LWin, KeyCode.F17], [KeyCode.LControl, KeyCode.LWin, KeyCode.F17], false, ButtonFlags.OEM1));
        this.OEMChords.Add(new KeyboardChord("Dots key", [KeyCode.LControl, KeyCode.LWin, KeyCode.F18], [KeyCode.LControl, KeyCode.LWin, KeyCode.F18], false, ButtonFlags.OEM2));
        this.OEMChords.Add(new KeyboardChord("Home key", [KeyCode.LWin, KeyCode.D], [KeyCode.LWin, KeyCode.D], false, ButtonFlags.OEM3));
        this.OEMChords.Add(new KeyboardChord("M1", [KeyCode.LControl, KeyCode.LWin, KeyCode.F11], [KeyCode.LControl, KeyCode.LWin, KeyCode.F11], false, ButtonFlags.OEM4));
        this.OEMChords.Add(new KeyboardChord("M2", [KeyCode.LControl, KeyCode.LWin, KeyCode.F12], [KeyCode.LControl, KeyCode.LWin, KeyCode.F12], false, ButtonFlags.OEM5));
        // prepare hotkeys
        DeviceHotkeys[typeof(MainWindowCommands)].inputsChord.ButtonState[ButtonFlags.OEM1] = true;
        DeviceHotkeys[typeof(QuickToolsCommands)].inputsChord.ButtonState[ButtonFlags.OEM2] = true;
        // Quiet
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileGamingZoneBetterBattery, Properties.Resources.PowerProfileGamingZoneBetterBatteryDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterBattery, CPUBoostLevel = CPUBoostLevel.Disabled, Guid = BetterBatteryGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 8.0d, 8.0d, 8.0d } });
        // Balance
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileGamingZoneBetterPerformance, Properties.Resources.PowerProfileGamingZoneBetterPerformanceDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterPerformance, Guid = BetterPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 15.0d, 15.0d, 15.0d } });
        // High
        DevicePowerProfiles.Add(new(Properties.Resources.PowerProfileGamingZoneBestPerformance, Properties.Resources.PowerProfileGamingZoneBestPerformanceDesc) { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BestPerformance, Guid = BestPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 28.0d, 28.0d, 28.0d } });
        // device specific capacities
        Capabilities |= DeviceCapabilities.FanControl;
        Capabilities |= DeviceCapabilities.DynamicLighting;
        Capabilities |= DeviceCapabilities.DynamicLightingBrightness;
        Capabilities |= DeviceCapabilities.DynamicLightingSecondLEDColor;
        // dynamic lighting capacities
        DynamicLightingCapabilities |= LEDLevel.SolidColor;
        DynamicLightingCapabilities |= LEDLevel.Breathing;
        DynamicLightingCapabilities |= LEDLevel.Rainbow;
        DynamicLightingCapabilities |= LEDLevel.Gradient;
        // get physical installed RAM
        ulong TotalMemoryInKilobytes = 0;
        if (GetPhysicallyInstalledSystemMemory(out TotalMemoryInKilobytes))
        {
            physicalInstalledRamGB = (uint)(TotalMemoryInKilobytes / 1048576UL);
            if (!defaultVRamSize.ContainsKey(physicalInstalledRamGB))
                physicalInstalledRamGB = defaultVRamSize.FirstOrDefault().Key;
        }
    }

    public override void Close()
    {
        // close devices
        try
        {
            DisposeHidDevices();
        }
        catch
        {
        }

        base.Close();
    }

    protected override void QuerySettings()
    {
        // raise events
        SettingsManager_SettingValueChanged("ZotacGamingZoneVRAM", ManagerFactory.settingsManager.GetInt("ZotacGamingZoneVRAM"), false, true);
        base.QuerySettings();
    }
}
