using HandheldCompanion.Inputs;
using System;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone
{
    public override string GetGlyph(ButtonFlags button)
    {
        switch (button)
        {
            case ButtonFlags.OEM1: // ZONE
                return "\u221D";
            case ButtonFlags.OEM2: // MORE
                return "\u221E";
            case ButtonFlags.OEM3: // HOME
                return "\u21F9";
            case ButtonFlags.OEM4: // M1
                return "\u2212";
            case ButtonFlags.OEM5: // M2
                return "\u2213";
        }

        return base.GetGlyph(button);
    }
}
