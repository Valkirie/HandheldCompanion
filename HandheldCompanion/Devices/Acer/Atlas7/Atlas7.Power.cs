using System;
using System.IO;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas7
{
    protected override int MinimumPowerWatts => 10;
    protected override byte ManualProfileId => 5;

    protected override byte? StockModeForLimits(int sustained, int boost)
    {
        // Read stock ceilings from this firmware, not from the other model or nominal CPU limits.
        (byte Mode, int Sustained, int Boost)[] profiles = new (byte, int, int)[3];
        for (byte mode = 0; mode < profiles.Length; mode++)
        {
            byte[] request = EcPacket(EcCommand.PowerProfile, 2, mode);
            byte[] profile = ExchangeEc(request);
            (int sustainedLimit, int boostLimit) = DecodeStockProfile(profile, mode);
            profiles[mode] = (mode, sustainedLimit, boostLimit);
        }

        return SelectStockMode(sustained, boost, profiles);
    }

    internal static byte? SelectStockMode(int sustained, int boost, (byte Mode, int Sustained, int Boost)[] profiles)
    {
        if (sustained <= 0 || boost < sustained || boost > 200)
            throw new ArgumentOutOfRangeException(nameof(sustained));
        byte? selected = null;
        int ceiling = int.MaxValue;
        foreach (var profile in profiles)
        {
            if (profile.Mode > 2 || profile.Sustained <= 0 || profile.Boost < profile.Sustained || profile.Boost > 200)
                throw new IOException("Invalid Atlas 7 stock power profile.");
            bool supportsRequestedLimits = profile.Sustained >= sustained && profile.Boost >= boost;
            bool hasLowerSustainedCeiling = profile.Sustained < ceiling;
            if (supportsRequestedLimits && hasLowerSustainedCeiling)
            {
                selected = profile.Mode;
                ceiling = profile.Sustained;
            }
        }

        return selected;
    }
}
