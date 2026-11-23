using HandheldCompanion.Shared;
using System;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGo
{
    public override void set_long_limit(int limit)
    {
        SetCPUPowerLimit(CapabilityID.CPULongTermPowerLimit, limit);
        SetCPUPowerLimit(CapabilityID.CPUCrossLoadingPowerLimit, limit);
    }

    public override void set_short_limit(int limit)
    {
        SetCPUPowerLimit(CapabilityID.CPUShortTermPowerLimit, limit);
        SetCPUPowerLimit(CapabilityID.CPUPeakPowerLimit, limit);
    }

    protected int GetSmartFanMode()
    {
        try
        {
            return WMI.Call<int>("root\\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA", "GetSmartFanMode", [], pdc => Convert.ToInt32(pdc["Data"].Value));
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in GetSmartFanMode: {0}", ex.Message);
            return -1;
        }
    }

    protected void SetSmartFanMode(int fanMode)
    {
        try
        {
            WMI.Call("root\\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA", "SetSmartFanMode", new() { { "Data", fanMode } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetSmartFanMode: {0}, FanMode: {1}", ex.Message, fanMode);
        }
    }

    public void SetCPUPowerLimit(CapabilityID capabilityID, int limit)
    {
        try
        {
            WMI.Call("root\\WMI", "SELECT * FROM LENOVO_OTHER_METHOD", "SetFeatureValue", new() { { "IDs", (int)capabilityID }, { "value", limit } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetCPUPowerLimit: {0}, Capability: {1}, Limit: {2}", ex.Message, capabilityID, limit);
        }
    }
}
