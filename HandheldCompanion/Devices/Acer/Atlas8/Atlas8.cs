using HandheldCompanion.Commands.Functions.HC;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Processors.Intel;
using System;
using System.Threading;
using WindowsInput.Events;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas8 : IDevice
{
    private bool closing;
    public Atlas8()
    {
        ProductModel = "Acer Predator Atlas 8";
        ProductIllustration = "device_acer_atlas8";
        vendorId = ControllerVendorId;
        productIds = [XInputProductId, DInputProductId];
        // Several collections share a PID, so this device keys filters by collection ID.
        // Both controller modes bind their command collection to CommandHidId.
        hidFilters = new()
        {
            {
                CommandHidId,
                new HidFilter(unchecked((short)0xFFA0), 1)
            },
            {
                DInputCommandHidId,
                new HidFilter(unchecked((short)0xFFF0), 0x40)
            },
            {
                VendorHidId,
                new HidFilter(unchecked((short)0xFFF1), 0xF5)
            },
            {
                QamHidId,
                new HidFilter(0x88, 1)
            },
            {
                EcHidId,
                new HidFilter(unchecked((short)0xFF05), 1)
            }
        };
        // nominal limits; the EC supplies the supported range when the device opens
        nTDP = new double[]
        {
            25,
            25,
            37
        };
        cTDP = new double[]
        {
            MinimumPowerWatts,
            40
        };
        cTDPBoost = 65;
        DevicePowerProfiles[0].TDPOverrideValues = (double[])nTDP.Clone();
        // device specific capacities
        // the hardware probes in Open() withdraw any control the firmware does not confirm
        Capabilities |= DeviceCapabilities.OEMCPU;
        Capabilities |= DeviceCapabilities.InternalSensor;
        Capabilities |= DeviceCapabilities.FanControl;
        Capabilities |= DeviceCapabilities.BatteryChargeLimit;
        Capabilities |= DeviceCapabilities.DynamicLighting;
        Capabilities |= DeviceCapabilities.DynamicLightingBrightness;
        Capabilities |= DeviceCapabilities.DynamicLightingSecondLEDColor;
        // dynamic lighting capacities
        DynamicLightingCapabilities |= LEDLevel.SolidColor;
        DynamicLightingCapabilities |= LEDLevel.Breathing;
        DynamicLightingCapabilities |= LEDLevel.Ambilight;
        // Atlas manual profiles; added tiers use fixed GUIDs so each start finds the same profile
        DevicePowerProfiles.Add(new("Battery Saver", $"Atlas manual profile: {MinimumPowerWatts} W sustained, {MinimumPowerWatts} W boost.") { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterBattery, Guid = new Guid("eeb5b374-637b-449c-81e2-bfcfebf96209"), TDPOverrideEnabled = true, TDPOverrideValues = new[] { (double)MinimumPowerWatts, (double)MinimumPowerWatts, (double)MinimumPowerWatts } });
        DevicePowerProfiles.Add(new("Efficiency", "Atlas manual profile: 12 W sustained, 15 W boost.") { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterBattery, Guid = new Guid("606ed085-d7d5-49c4-8a3b-484aaf8f67d2"), TDPOverrideEnabled = true, TDPOverrideValues = new[] { 12.0d, 12.0d, 15.0d } });
        DevicePowerProfiles.Add(new("Light", "Atlas manual profile: 15 W sustained, 20 W boost.") { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterBattery, Guid = new Guid("14d0c1c5-c066-4bb2-93b4-5f627727de63"), TDPOverrideEnabled = true, TDPOverrideValues = new[] { 15.0d, 15.0d, 20.0d } });
        DevicePowerProfiles.Add(new("Quiet", "Atlas manual profile: 20 W sustained, 20 W boost.") { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterBattery, Guid = BetterBatteryGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 20.0d, 20.0d, 20.0d } });
        DevicePowerProfiles.Add(new("Balanced", "Atlas manual profile: 25 W sustained, 37 W boost.") { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BetterPerformance, Guid = BetterPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 25.0d, 25.0d, 37.0d } });
        DevicePowerProfiles.Add(new("Turbo", "Atlas manual profile: 30 W sustained, 37 W boost.") { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BestPerformance, Guid = BestPerformanceGuid, TDPOverrideEnabled = true, TDPOverrideValues = new[] { 30.0d, 30.0d, 37.0d } });
        DevicePowerProfiles.Add(new("Full Power", "Atlas manual profile: 40 W sustained, 65 W boost.") { Default = true, DeviceDefault = true, OSPowerMode = OSPowerMode.BestPerformance, Guid = new Guid("fd7195b9-f4c4-49b4-9e31-1848f65ecf2f"), TDPOverrideEnabled = true, TDPOverrideValues = new[] { 40.0d, 40.0d, 65.0d } });
        // Front-left is the Task key (Guide notification), front-right the Predator key (Quick Access lane).
        OEMChords.Add(new KeyboardChord(name: "Guide / Task", button: ButtonFlags.OEM1));
        OEMChords.Add(new KeyboardChord(name: "Predator / Quick Access", button: ButtonFlags.OEM2));
        OEMChords.Add(new KeyboardChord(name: "M1 (right)", button: ButtonFlags.OEM3));
        OEMChords.Add(new KeyboardChord(name: "M2 (left)", button: ButtonFlags.OEM4));
        // Front-button holds use the keyboard lane; short taps still arrive on the independent HID lanes.
        OEMChords.Add(new KeyboardChord("Guide / Task hold", [KeyCode.LWin, KeyCode.Tab], [KeyCode.LWin, KeyCode.Tab], button: ButtonFlags.OEM1));
        OEMChords.Add(new KeyboardChord("Predator / Quick Access hold", [KeyCode.F22], [KeyCode.F22], button: ButtonFlags.OEM2));
        // Acer's stack injects LeftWin+G about 200 ms after the Guide notification, which opens Game Bar over
        // HC. Guide already arrives as OEM1 from the vendor lane, so the injected chord is only swallowed.
        OEMChords.Add(new KeyboardChord("Win+G", [KeyCode.LWin, KeyCode.G], [KeyCode.G, KeyCode.LWin], true, ButtonFlags.None));
        DeviceHotkeys[typeof(MainWindowCommands)].inputsChord.ButtonState[ButtonFlags.OEM1] = true;
        DeviceHotkeys[typeof(QuickToolsCommands)].inputsChord.ButtonState[ButtonFlags.OEM2] = true;
        // Guide sends a press notification without a corresponding release report.
        guideRelease = new(_ => ReleaseGuide());
        fanRearm = new(_ => RearmFans());
    }

    protected override void QuerySettings()
    {
        SetBatteryChargeLimit(ManagerFactory.settingsManager.GetBoolean("BatteryChargeLimit"));
        base.QuerySettings();
    }

    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "BatteryChargeLimit":
                SetBatteryChargeLimit(Convert.ToBoolean(value));
                break;
            case "ConfigurableTDPMethod":
                // Leaving IPF must withdraw its request, or the lowest request would keep capping the EC path.
                // HC's TDP watchdog re-applies the current limits through the new path.
                lock (HidWriteLock)
                {
                    CloseIPF();
                    ipfRetryAfter = 0;
                    // Only the EC path holds Intel's policy services off; IPF needs them, KX does not own them.
                    if ((TDPMethod)Convert.ToInt32(value) != TDPMethod.OEM)
                        IPF.RestorePolicy();
                }

                break;
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }

    public override void Close()
    {
        closing = true;
        ManagerFactory.deviceManager.HidDeviceArrived -= EcDeviceUpdated;
        ManagerFactory.deviceManager.HidDeviceRemoved -= EcDeviceUpdated;
        // Stop publishing input before restoring hardware or closing HC-owned handles.
        ReleaseButtons();
        lock (HidWriteLock)
        {
            fanRearm.Change(Timeout.Infinite, Timeout.Infinite);
            if (fansChanged)
                RestoreFans();
            // Withdraw the IPF request and give back Intel's policy services before the EC profile and
            // mode return to their originals.
            CloseIPF();
            IPF.RestorePolicy();
            RestorePower();
            RestoreBattery();
            RestoreController();
            configuredController = configuredEc = null;
            commandStream?.Dispose();
            commandStream = null;
            lighting = null;
            readers.Clear();
            // Keep failed restorations available for a later close/reopen cycle.
            if (!powerChanged)
            {
                originalPowerProfile = null;
                originalPowerMode = null;
            }

            if (!controllerChanged)
                originalControllerMode = null;
            if (!batteryChanged)
                originalBatteryProtection = null;
        }

        DisposeHidDevices();
        base.Close();
    }
}
