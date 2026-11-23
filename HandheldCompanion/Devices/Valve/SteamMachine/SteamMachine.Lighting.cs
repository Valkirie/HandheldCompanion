using HandheldCompanion.Processors.Valve;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices;
public partial class SteamMachine
{
    private readonly ValveLedService valveLedService = new();
    public override bool SetLedStatus(bool status) => valveLedService.SetEnabled(status);
    public override bool SetLedBrightness(int brightness) => valveLedService.SetBrightness(brightness);
    public override bool SetLedColor(Color mainColor, Color secondaryColor, LEDLevel level, int speed = 100)
    {
        return level switch
        {
            LEDLevel.SolidColor => valveLedService.SetSolidColor(mainColor),
            LEDLevel.Ambilight => valveLedService.SetAmbilightColor(mainColor, secondaryColor),
            _ => false
        };
    }

    public override void Close()
    {
        valveLedService.Dispose();
        base.Close();
    }
}
