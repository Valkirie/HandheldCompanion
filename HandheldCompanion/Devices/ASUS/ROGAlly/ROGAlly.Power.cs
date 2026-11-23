using HandheldCompanion.Devices.ASUS;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    public override void set_long_limit(int limit)
    {
        AsusACPI.SetLongPowerLimit(limit);
    }

    public override void set_short_limit(int limit)
    {
        AsusACPI.SetShortPowerLimit(limit);
    }
}
