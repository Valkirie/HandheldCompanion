using System;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas7
{
    protected override bool IsControllerModeSupported(byte mode) => mode == 1;
}
