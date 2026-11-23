using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using System;
using System.Linq;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGo
{
    private FanTable defaultFanTable = new([44, 48, 55, 60, 71, 79, 87, 87, 100, 100]);
    private void ApplyLegionFanProfile(FanProfile profile)
    {
        uint[] currentFanSpeeds = GetFanTable();
        if (profile.fanMode != FanMode.Hardware)
        {
            // set flag
            hasAppliedSoftwareFanProfile = true;
            // prepare array of fan speeds
            ushort[] fanSpeeds = profile.fanSpeeds.Skip(1).Take(10).Select(speed => (ushort)speed).ToArray();
            // skip overwrite if the fan table is already set to the desired values
            if (currentFanSpeeds.Select(v => (ushort)v).SequenceEqual(fanSpeeds))
                return;
            // update fan table
            FanTable fanTable = new(fanSpeeds);
            SetFanTable(fanTable);
        }
        else if (hasAppliedSoftwareFanProfile)
        {
            // restore default FanTable if not already set
            if (!currentFanSpeeds.Select(v => (ushort)v).SequenceEqual(defaultFanTable.GetTable()))
                SetFanTable(defaultFanTable);
            // set flag
            hasAppliedSoftwareFanProfile = false;
        }
    }

    protected bool GetFanFullSpeed()
    {
        try
        {
            return WMI.Call<bool>("root\\WMI", "SELECT * FROM LENOVO_OTHER_METHOD", "GetFeatureValue", new() { { "IDs", (int)CapabilityID.FanFullSpeed } }, pdc => Convert.ToInt32(pdc["Value"].Value) == 1);
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in GetFanFullSpeed: {0}", ex.Message);
            return false;
        }
    }

    public void SetFanFullSpeed(bool enabled)
    {
        try
        {
            WMI.Call("root\\WMI", "SELECT * FROM LENOVO_OTHER_METHOD", "SetFeatureValue", new() { { "IDs", (int)CapabilityID.FanFullSpeed }, { "value", enabled ? 1 : 0 } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetFanFullSpeed: {0}, Enabled: {1}", ex.Message, enabled);
        }
    }

    protected uint[] GetFanTable()
    {
        try
        {
            return WMI.Call<uint[]>("root\\WMI", "SELECT * FROM LENOVO_FAN_METHOD", "Fan_Get_Table", new() { { "FanID", 1 }, { "SensorID", 0 } }, pdc => (uint[])pdc["FanTable"].Value);
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in GetFanTable: {0}", ex.Message);
            return new uint[10];
        }
    }

    protected void SetFanTable(FanTable fanTable)
    {
        try
        {
            WMI.Call("root\\WMI", "SELECT * FROM LENOVO_FAN_METHOD", "Fan_Set_Table", new() { { "FanTable", fanTable.GetBytes() } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetFanTable: {0}, FanTable: {1}", ex.Message, string.Join(',', fanTable.GetBytes()));
        }
    }
}
