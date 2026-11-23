using HandheldCompanion.Inputs;

namespace HandheldCompanion.Devices;
public partial class XboxROGAllyX
{
    public override string GetGlyph(ButtonFlags button)
    {
        switch (button)
        {
            case ButtonFlags.OEM1:
                return "\uE005";
            case ButtonFlags.OEM2:
                return "\uE738";
        }

        return base.GetGlyph(button);
    }

    public override string GetFontFamily(ButtonFlags button)
    {
        if (button == ButtonFlags.OEM2)
            return "Segoe Fluent Icons";
        return base.GetFontFamily(button);
    }
}
