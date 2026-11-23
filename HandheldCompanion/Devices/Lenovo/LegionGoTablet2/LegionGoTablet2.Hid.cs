namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet2
{
    public override void Close()
    {
        // Release fan override before closing
        if (UseOpenLib && IsOpen)
            ECWriteUInt16(REG_OVERRIDE_WRITE, 0);
        base.Close();
    }
}
