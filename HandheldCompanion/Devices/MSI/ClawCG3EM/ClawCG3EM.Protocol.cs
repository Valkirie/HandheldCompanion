namespace HandheldCompanion.Devices.MSI;
public partial class ClawCG3EM
{
    protected override int GetShiftModeValue(ShiftType shiftType)
    {
        return shiftType == ShiftType.User ? 6 : base.GetShiftModeValue(shiftType);
    }
}
