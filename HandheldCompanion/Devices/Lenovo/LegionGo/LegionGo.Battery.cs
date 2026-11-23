using HandheldCompanion.Shared;
using System;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGo
{
    public void SetBatteryChargeLimit(bool enabled)
    {
        try
        {
            WMI.Call("root\\WMI", "SELECT * FROM LENOVO_OTHER_METHOD", "SetFeatureValue", new() { { "IDs", (int)CapabilityID.InstantBootAc }, { "value", enabled ? 1 : 0 } });
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error in SetBatteryChargeLimit: {0}, Enabled: {1}", ex.Message, enabled);
        }
    }
}
