using HandheldCompanion.Devices.ASUS;
using HandheldCompanion.Misc;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    public override void PowerProfileManager_Applied(PowerProfile profile, UpdateSource source)
    {
        if (profile.FanProfile.fanMode == FanMode.Software)
        {
            byte[] asus = ToAsusCurve(profile.FanProfile.fanSpeeds);
            AsusACPI.SetFanCurve(AsusFan.CPU, asus);
            AsusACPI.SetFanCurve(AsusFan.GPU, asus);
            AsusACPI.SetFanCurve(AsusFan.Mid, asus);
            SetFanControl(true);
        }
        else if (hasAppliedSoftwareFanProfile)
        {
            // restore default fan table
            SetFanControl(false);
        }
    }

    public override void SetFanControl(bool enable, int mode = 0)
    {
        if (!IsOpen)
            return;
        switch (enable)
        {
            case false:
                // restore default
                AsusACPI.SetFanCurve(AsusFan.CPU, defaultCPUFan);
                AsusACPI.SetFanCurve(AsusFan.GPU, defaultGPUFan);
                AsusACPI.SetFanCurve(AsusFan.Mid, defaultCPUFan);
                break;
        }

        // set flag
        hasAppliedSoftwareFanProfile = enable;
    }

    /*
    public override void SetFanDuty(double percent)
    {
        if (!IsOpen)
            return;

        AsusACPI.SetFanSpeed(AsusFan.CPU, Convert.ToByte(percent));
        AsusACPI.SetFanSpeed(AsusFan.GPU, Convert.ToByte(percent));
        AsusACPI.SetFanSpeed(AsusFan.Mid, Convert.ToByte(percent));
    }
    */
    public override float ReadFanDuty()
    {
        return AsusACPI.GetFanDuty(AsusFan.CPU);
    }
}
