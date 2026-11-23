using HandheldCompanion.Devices.Valve;
using System;

namespace HandheldCompanion.Devices;
public partial class SteamDeck
{
    public override void set_long_limit(int limit)
    {
        using (VangoghGPU? GPU = VangoghGPU.Open())
        {
            if (GPU is null)
                return;
            GPU.SlowTDP = (uint)limit;
        }
    }

    public override void set_short_limit(int limit)
    {
        using (VangoghGPU? GPU = VangoghGPU.Open())
        {
            if (GPU is null)
                return;
            GPU.FastTDP = (uint)limit;
        }
    }

    public override void set_min_gfxclk_freq(uint clock)
    {
        using (VangoghGPU? GPU = VangoghGPU.Open())
        {
            if (GPU is null)
                return;
            GPU.HardMinGfxClock = clock;
        }
    }

    public override void set_max_gfxclk_freq(uint clock)
    {
        using (VangoghGPU? GPU = VangoghGPU.Open())
        {
            if (GPU is null)
                return;
            GPU.SoftMaxGfxClock = clock;
        }
    }
}
