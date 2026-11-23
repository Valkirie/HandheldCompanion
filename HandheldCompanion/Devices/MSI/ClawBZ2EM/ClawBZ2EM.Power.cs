namespace HandheldCompanion.Devices;
public partial class ClawBZ2EM
{
    public override void set_short_limit(int limit)
    {
        base.set_short_limit(limit); // sPPT
        SetCPUPowerLimit(82, limit); // fPPT
    }
}
