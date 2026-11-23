using HandheldCompanion.Actions;
using HandheldCompanion.Commands.Functions.HC;
using HandheldCompanion.Devices.Valve;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using System;
using System.Linq;

namespace HandheldCompanion.Devices;
public partial class SteamDeck : IDevice
{
    public static ushort FirmwareVersion { get; private set; }
    public static byte BoardID { get; private set; }
    public static byte PDCS { get; private set; }
    public override bool IsOpen => inpOut is not null;
    public DeviceVersion? SupportedDevice => deviceVersions.FirstOrDefault(version => version.IsSupported(FirmwareVersion, BoardID, PDCS));
    public override bool IsSupported => SupportedDevice is not null && SupportedDevice?.Firmware != 0;

    public SteamDeck()
    {
        // device specific settings
        ProductIllustration = "device_valve_jupiter";
        ProductModel = "SteamDeck";
        // Steam Controller Neptune
        // We need to check if firmware is supported
        Open();
        if (IsSupported)
        {
            Capabilities |= DeviceCapabilities.FanControl;
            Capabilities |= DeviceCapabilities.OEMCPU;
            Capabilities |= VangoghGPU.Detect() == VangoghGPU.DetectionStatus.Detected ? DeviceCapabilities.OEMGPU : DeviceCapabilities.None;
            bool HasBatteryChargeLimitSupport = SupportedDevice?.MaxBatteryCharge ?? false;
            if (HasBatteryChargeLimitSupport)
            {
                Capabilities |= DeviceCapabilities.BatteryChargeLimit;
                Capabilities |= DeviceCapabilities.BatteryChargeLimitPercent;
            }
        }

        // device specific layout
        DefaultLayout.ButtonLayout[ButtonFlags.LeftPadClickUp] = [new ButtonActions
        {
            Button = ButtonFlags.DPadUp,
            HapticMode = HapticMode.Both,
            HapticStrength = HapticStrength.High
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.LeftPadClickDown] = [new ButtonActions
        {
            Button = ButtonFlags.DPadDown,
            HapticMode = HapticMode.Both,
            HapticStrength = HapticStrength.High
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.LeftPadClickLeft] = [new ButtonActions
        {
            Button = ButtonFlags.DPadLeft,
            HapticMode = HapticMode.Both,
            HapticStrength = HapticStrength.High
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.LeftPadClickRight] = [new ButtonActions
        {
            Button = ButtonFlags.DPadRight,
            HapticMode = HapticMode.Both,
            HapticStrength = HapticStrength.High
        }

        ];
        // https://www.steamdeck.com/en/tech
        nTDP = new double[]
        {
            10,
            10,
            15
        };
        cTDP = new double[]
        {
            4,
            15
        };
        // https://www.techpowerup.com/gpu-specs/steam-deck-gpu.c3897
        GfxClock = new double[]
        {
            200,
            2500
        };
        CpuClock = 3500;
        // prepare hotkeys
        DeviceHotkeys[typeof(MainWindowCommands)].inputsChord.ButtonState[ButtonFlags.Special] = true;
        DeviceHotkeys[typeof(QuickToolsCommands)].inputsChord.ButtonState[ButtonFlags.Special2] = true;
    }

    protected override void QuerySettings()
    {
        // raise events
        SettingsManager_SettingValueChanged("BatteryChargeLimit", ManagerFactory.settingsManager.GetBoolean("BatteryChargeLimit"), false, true);
        SettingsManager_SettingValueChanged("BatteryChargeLimitPercent", ManagerFactory.settingsManager.GetBoolean("BatteryChargeLimitPercent"), false, true);
        base.QuerySettings();
    }
}
