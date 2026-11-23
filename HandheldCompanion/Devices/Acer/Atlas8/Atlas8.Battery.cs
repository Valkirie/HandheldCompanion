using HandheldCompanion.Shared;
using System;
using System.IO;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas8
{
    private bool? originalBatteryProtection;
    private bool batteryChanged;
    private void ConfigureBattery()
    {
        try
        {
            if (ReadBatteryProtection()is bool protection)
            {
                originalBatteryProtection ??= protection;
                Capabilities |= DeviceCapabilities.BatteryChargeLimit;
            }
            else
            {
                Capabilities &= ~DeviceCapabilities.BatteryChargeLimit;
                LogManager.LogWarning("Atlas battery protection unavailable: firmware does not declare it");
            }
        }
        catch (Exception ex)
        {
            Capabilities &= ~DeviceCapabilities.BatteryChargeLimit;
            LogManager.LogWarning("Atlas battery initialization: {0}", ex.Message);
        }
    }

    private static bool? ReadBatteryProtection()
    {
        // Function bit 0 is optimized charging. It is not a percentage limit or battery bypass.
        return WMI.Call<bool?>("root\\WMI", "SELECT * FROM BatteryControl", "GetBatteryHealthControlStatus", new() { { "uBatteryNo", (byte)1 }, { "uFunctionQuery", (byte)1 }, { "uReserved", new byte[2] } }, output =>
        {
            if (output["uReturn"].Value is not byte[] status || status.Length != 2)
                return null;
            if (status[0] != 0 || status[1] != 0)
                return null;
            if (output["uFunctionList"].Value is not byte functions || (functions & 1) == 0)
                return null;
            if (output["uFunctionStatus"].Value is not byte[] values || values.Length != 5 || values[0] > 1)
                return null;
            return values[0] == 1;
        });
    }

    public bool SetBatteryChargeLimit(bool enabled)
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || originalBatteryProtection is null)
                return false;
            try
            {
                batteryChanged = true;
                WriteBatteryProtection(enabled);
                return true;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas battery protection: {0}", ex.Message);
                return false;
            }
        }
    }

    private static void WriteBatteryProtection(bool enabled)
    {
        byte protectionStatus = 0;
        if (enabled)
            protectionStatus = 1;
        bool acknowledged = WMI.Call<bool>("root\\WMI", "SELECT * FROM BatteryControl", "SetBatteryHealthControl", new() { { "uBatteryNo", (byte)1 }, { "uFunctionMask", (byte)1 }, { "uFunctionStatus", protectionStatus }, { "uReservedIn", new byte[5] } }, output =>
        {
            if (output["uReturn"].Value is not object status)
                return false;
            ushort returnCode = Convert.ToUInt16(status);
            return returnCode == 0;
        });
        if (!acknowledged)
            throw new IOException("Atlas battery write was not acknowledged; effect unknown.");
    }

    private void RestoreBattery()
    {
        if (!batteryChanged || originalBatteryProtection is null)
            return;
        try
        {
            WriteBatteryProtection(originalBatteryProtection.Value);
            batteryChanged = false;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas battery restoration failed: {0}", ex.Message);
        }
    }
}
