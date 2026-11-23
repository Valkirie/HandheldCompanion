using System;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas7
{
    // The PA07-I51 behavior setter stalls all cores for ~101 ms. Firmware fans avoid periodic SMI re-arms.
    protected override bool SupportsSoftwareFans => false;
}
