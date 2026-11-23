using HandheldCompanion.Extensions;
using HandheldCompanion.Misc;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    private void ApplyFanProfile(FanProfile profile)
    {
        byte[] fanTable;
        if (profile.fanMode == FanMode.Software)
        {
            fanTable = SoftwareFanTablePacket(profile.fanSpeeds);
            // update fan table
            SetFanTable(fanTable);
            // update fan mode
            SetFanControl(true);
        }
        else if (hasAppliedSoftwareFanProfile)
        {
            // restore default fan table
            fanTable = DefaultFanTablePacket();
            // update fan table
            SetFanTable(fanTable);
            // update fan mode
            SetFanControl(false);
        }
    }

    private void SetFanTable(byte[] fanTable)
    {
        /*
         * iDataBlockIndex = 1; // CPU
         * iDataBlockIndex = 2; // GPU
         */
        for (byte iDataBlockIndex = 1; iDataBlockIndex <= 2; iDataBlockIndex++)
        {
            // default: 49, 0, 40, 49, 58, 67, 75, 75
            byte[] data = WMI.Get(WmiScope, WmiPath, "Get_Fan", iDataBlockIndex, 32, out bool readFan);
            // Build the complete 32-byte package:
            byte[] fullPackage = FanTablePacket(iDataBlockIndex, fanTable);
            WMI.Set(WmiScope, WmiPath, "Set_Fan", fullPackage);
        }
    }

    public override void SetFanControl(bool enable, int mode = 0)
    {
        byte iDataBlockIndex = 1;
        byte[] data = WMI.Get(WmiScope, WmiPath, "Get_AP", iDataBlockIndex, WMI.GetAPLength(iDataBlockIndex), out bool readSuccess);
        if (readSuccess)
            data[0] = data[0].SetBit(7, enable);
        // update data block index
        iDataBlockIndex = 212;
        // Build the complete 32-byte package:
        byte[] fullPackage = DataPacket(iDataBlockIndex, data[0]);
        WMI.Set(WmiScope, WmiPath, "Set_Data", fullPackage);
        // set flag
        hasAppliedSoftwareFanProfile = enable;
    }

    public void SetFanFullSpeed(bool enable)
    {
        byte iDataBlockIndex = 152;
        byte[] data = WMI.Get(WmiScope, WmiPath, "Get_Data", iDataBlockIndex, 1, out bool readSuccess);
        if (readSuccess)
            data[0] = data[0].SetBit(7, enable);
        // Build the complete 32-byte package:
        byte[] fullPackage = DataPacket(iDataBlockIndex, data[0]);
        WMI.Set(WmiScope, WmiPath, "Set_Data", fullPackage);
    }
}
