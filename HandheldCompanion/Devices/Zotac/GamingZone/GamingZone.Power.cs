using HandheldCompanion.Shared;
using System;
using System.Collections.Generic;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone
{
    private static Dictionary<uint, uint> defaultVRamSize = new Dictionary<uint, uint>
    {
        {
            16U,
            4U
        }, // 16GB RAM => 4GB base VRAM
        {
            32U,
            6U
        },
        {
            64U,
            12U
        }
    };
    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "ZotacGamingZoneVRAM":
                uint size = Convert.ToUInt32(value);
                SetVRamSize(size);
                break;
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }

    // additionSize in GB
    public void SetVRamSize(uint additionSize)
    {
        if (!UseOpenLib || !IsOpen)
            return;
        uint vRAM = (physicalInstalledRamGB + additionSize) * 4U;
        openLibSys?.WriteIoPortByte(112, 122);
        openLibSys?.WriteIoPortByte(113, (byte)vRAM);
    }

    private void SetVRamSizeWMI(uint additionSize)
    {
        try
        {
            uint vRAM = (physicalInstalledRamGB + additionSize) * 4U;
            WMI.Call("root\\WMI", $"SELECT * FROM UMAInterface", "SetEcValue", new Dictionary<string, object> { { "Index", (ushort)122 }, // VRAM EC register
 { "Value", (byte)vRAM } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetVRamSizeWMI: {0}, additionSize: {1}", ex.Message, additionSize);
        }
    }
}
