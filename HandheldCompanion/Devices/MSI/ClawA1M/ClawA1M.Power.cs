using HandheldCompanion.Misc;
using System;
using System.Windows.Forms;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    private void ApplyPowerProfile(PowerProfile profile)
    {
        // MSI Center, API_UserScenario
        bool IsDcMode = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
        if (profile.Guid == BetterBatteryGuid)
        {
            SetShiftMode(ShiftModeCalcType.ChangeToCurrentShiftType, IsDcMode ? ShiftType.None : ShiftType.ECO);
        }
        else if (profile.Guid == BetterPerformanceGuid)
        {
            SetShiftMode(ShiftModeCalcType.ChangeToCurrentShiftType, IsDcMode ? ShiftType.None : ShiftType.GreenMode);
        }
        else if (profile.Guid == BestPerformanceGuid)
        {
            SetShiftMode(ShiftModeCalcType.ChangeToCurrentShiftType, IsDcMode ? ShiftType.None : ShiftType.SportMode);
        }
        else
        {
            SetShiftMode(ShiftModeCalcType.ChangeToCurrentShiftType, IsDcMode ? ShiftType.None : ShiftType.SportMode);
        }
    }

    public override void set_long_limit(int limit)
    {
        SetCPUPowerLimit(80, limit);
    }

    public override void set_short_limit(int limit)
    {
        SetCPUPowerLimit(81, limit);
    }

    protected void SetCPUPowerLimit(int iDataBlockIndex, int limit)
    {
        /*
         * iDataBlockIndex = 80; // Long (SPL | PL1)
         * iDataBlockIndex = 81; // Short (sPPT | PL2)
         * iDataBlockIndex = 82; // Very short (fPPT AMD only)
         */
        // Build the complete 32-byte package:
        byte[] fullPackage = DataPacket((byte)iDataBlockIndex, (byte)limit);
        WMI.Set(WmiScope, WmiPath, "Set_Data", fullPackage);
    }

    public int GetShiftValue()
    {
        byte iDataBlockIndex = 0;
        // Optional: decode the value if needed.
        // bool isSupported = (shiftValue & 128) != 0;
        // bool isActive = (shiftValue & 64) != 0;
        // int modeValue = shiftValue & 0x3F; // lower 6 bits
        byte[] data = WMI.Get(WmiScope, WmiPath, "Get_AP", iDataBlockIndex, WMI.GetAPLength(iDataBlockIndex), out bool readSuccess);
        if (readSuccess)
            return data[2];
        return -1;
    }

    public void SetShiftValue(int newShiftValue)
    {
        byte iDataBlockIndex = 210;
        byte[] fullPackage = DataPacket(iDataBlockIndex, (byte)newShiftValue);
        // Write the package back to the EC.
        WMI.Set(WmiScope, WmiPath, "Set_Data", fullPackage);
    }

    public bool IsShiftSupported()
    {
        int currentValue = GetShiftValue();
        return (currentValue & 128) != 0;
    }

    public void SetShiftMode(ShiftModeCalcType calcType, ShiftType shiftType = ShiftType.None)
    {
        if (!IsShiftSupported())
            return;
        int ShiftModeValueInEC = GetShiftValue();
        ShiftModeValueInEC &= 195;
        switch (calcType)
        {
            case ShiftModeCalcType.Active:
                ShiftModeValueInEC |= 128;
                ShiftModeValueInEC |= 64;
                break;
            case ShiftModeCalcType.Deactive:
                ShiftModeValueInEC |= 128;
                ShiftModeValueInEC &= 191;
                break;
            case ShiftModeCalcType.ChangeToCurrentShiftType:
                ShiftModeValueInEC |= 192;
                ShiftModeValueInEC &= 252;
                ShiftModeValueInEC += GetShiftModeValue(shiftType);
                break;
        }

        SetShiftValue(ShiftModeValueInEC);
    }
}
