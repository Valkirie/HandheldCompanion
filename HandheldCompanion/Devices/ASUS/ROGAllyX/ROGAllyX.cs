using HandheldCompanion.Misc;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HandheldCompanion.Devices;
public partial class ROGAllyX : ROGAlly
{
    public ROGAllyX()
    {
        // device specific settings
        ProductIllustration = "device_rog_ally_x";
        // IMU matrices loaded from ROGAllyX.json
        // overwrite ROGAlly default power profiles
        Dictionary<Guid, double[]> tdpOverrides = new Dictionary<Guid, double[]>
        {
            {
                BetterBatteryGuid,
                new double[]
                {
                    13.0d,
                    13.0d,
                    13.0d
                }
            },
            {
                BetterPerformanceGuid,
                new double[]
                {
                    17.0d,
                    17.0d,
                    17.0d
                }
            },
            {
                BestPerformanceGuid,
                new double[]
                {
                    25.0d,
                    25.0d,
                    25.0d
                }
            }
        };
        foreach (KeyValuePair<Guid, double[]> kvp in tdpOverrides)
        {
            PowerProfile? profile = DevicePowerProfiles.FirstOrDefault(p => p.Guid == kvp.Key);
            profile?.TDPOverrideValues = kvp.Value;
        }
    }
}
