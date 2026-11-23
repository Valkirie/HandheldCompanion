using HandheldCompanion.Misc;
using System;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet2 : LegionGoTablet
{
    public LegionGoTablet2()
    {
        // device specific settings
        ProductIllustration = "device_legion_go2";
        // https://www.amd.com/en/products/processors/handhelds/ryzen-z-series/z2-series/z2-extreme.html
        nTDP = new double[]
        {
            15,
            15,
            20
        };
        cTDP = new double[]
        {
            15,
            35
        };
        GfxClock = new double[]
        {
            100,
            2900
        };
        CpuClock = 5000;
        // IMU matrices loaded from LegionGoTablet2.json
        // Enable direct EC I/O for fan control
        UseOpenLib = true;
        ECDetails = LGo2ECDetails;
    }

    public override void PowerProfileManager_Applied(PowerProfile profile, UpdateSource source)
    {
        // Apply OEM power mode via WMI (inherited from LegionGo)
        int currentFanMode = GetSmartFanMode();
        if (Enum.IsDefined(typeof(LegionMode), profile.OEMPowerMode) && currentFanMode != profile.OEMPowerMode)
            SetSmartFanMode(profile.OEMPowerMode);
        ApplyTabletFanProfile(profile.FanProfile);
    }
}
