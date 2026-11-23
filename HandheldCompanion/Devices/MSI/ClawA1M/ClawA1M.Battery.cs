using HandheldCompanion.Extensions;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    private void SetBatteryMaster(bool enable)
    {
        // Data block index specific to battery mode settings
        byte dataBlockIndex = 215;
        // Get the current battery data (1 byte) from the device
        byte[] data = WMI.Get(WmiScope, WmiPath, "Get_Data", dataBlockIndex, 1, out bool readSuccess);
        if (readSuccess)
            data[0] = data[0].SetBit(7, enable);
        // Build the complete 32-byte package
        byte[] fullPackage = DataPacket(dataBlockIndex, data[0]);
        // Set the battery mode using the package.
        WMI.Set(WmiScope, WmiPath, "Set_Data", fullPackage);
    }

    private bool GetBatteryChargeLimit(ref byte currentValue)
    {
        // Data block index specific to battery mode settings
        byte dataBlockIndex = 215;
        // Get the current battery data (1 byte) from the device
        byte[] data = WMI.Get(WmiScope, WmiPath, "Get_Data", dataBlockIndex, 1, out bool readSuccess);
        if (readSuccess)
            currentValue = data[0];
        return readSuccess;
    }

    private void SetBatteryChargeLimit(int chargeLimit)
    {
        // Data block index specific to battery mode settings
        byte dataBlockIndex = 215;
        // Get the current battery data (1 byte) from the device
        byte currentValue = 0;
        GetBatteryChargeLimit(ref currentValue);
        // Update mask
        byte mask = (byte)(currentValue & (uint)sbyte.MaxValue);
        // Build the complete 32-byte package
        byte[] fullPackage = DataPacket(dataBlockIndex, (byte)(currentValue - mask + chargeLimit));
        // Set the battery mode using the package.
        WMI.Set(WmiScope, WmiPath, "Set_Data", fullPackage);
    }
}
