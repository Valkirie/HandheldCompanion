namespace HandheldCompanion.Devices.MSI;
public partial class ClawCG3EM
{
    public override bool Open()
    {
        bool success = base.Open();
        if (!success)
            return false;
        // unlock TDP
        set_long_limit(30);
        set_short_limit(37);
        return true;
    }
}
