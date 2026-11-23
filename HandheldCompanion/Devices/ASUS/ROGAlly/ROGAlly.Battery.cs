using HandheldCompanion.Devices.ASUS;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    public void SetBatteryChargeLimit(int chargeLimit)
    {
        if (!IsOpen)
            return;
        if (chargeLimit < 0 || chargeLimit > 100)
            return;
        AsusACPI.SetBatteryChargeLimit(chargeLimit);
    }
}
