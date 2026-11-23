using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using System;
using System.Collections.Generic;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone
{
    public override void SetFanControl(bool enable, int mode)
    {
        if (!UseOpenLib || !IsOpen)
            return;
        byte data = Convert.ToByte(enable);
        if (ECRamDirectWriteByte(ECDetails.AddressFanControl, ECDetails, data))
            hasAppliedSoftwareFanProfile = enable;
    }

    public override void SetFanDuty(double percent)
    {
        if (!UseOpenLib || !IsOpen)
            return;
        byte fanValue = (byte)InputUtils.MapRange((float)percent, 0.0f, 100.0f, byte.MinValue, byte.MaxValue);
        ECRamDirectWriteByte(ECDetails.AddressFanDuty, ECDetails, fanValue);
    }

    public override float ReadFanDuty() => ECRamDirectReadByte(ECDetails.AddressFanDuty, ECDetails);
    private void SetFanControlWMI(bool enabled)
    {
        try
        {
            WMI.Call("root\\WMI", $"SELECT * FROM UMAInterface", "SetEcValue", new Dictionary<string, object> { { "Index", (ushort)74 }, { "Value", 1 } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetFanControlWMI: {0}, Enabled: {1}", ex.Message, enabled);
        }
    }

    private void SetFanDutyWMI(double fanSpeed)
    {
        try
        {
            byte fanValue = (byte)((fanSpeed / 100.0d) * 255.0d);
            WMI.Call("root\\WMI", $"SELECT * FROM UMAInterface", "SetEcValue", new Dictionary<string, object> { { "Index", (ushort)75 }, { "Value", fanValue } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetFanDutyWMI: {0}, FanSpeed: {1}", ex.Message, fanSpeed);
        }
    }

    private int ReadFanDutyWMI()
    {
        try
        {
            return WMI.Call<int>("root\\WMI", $"SELECT * FROM UMAInterface", "GetEcValue", new Dictionary<string, object> { { "Index", (ushort)75 } }, props => Convert.ToInt32(props["Data"]));
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in ReadFanDutyWMI: {0}", ex.Message);
            return -1;
        }
    }
}
