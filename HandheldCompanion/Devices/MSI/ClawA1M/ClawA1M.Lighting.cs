using HidLibrary;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    private int LEDBrightness = 100;
    private Color LEDMainColor = Colors.Black;
    private Color LEDSecondColor = Colors.Black;
    public override bool SetLedBrightness(int brightness)
    {
        // store value
        LEDBrightness = brightness;
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
            return WriteReport(device, GetRGB(brightness, LEDMainColor, LEDSecondColor, FirmwareDevice?.RGB), 64);
        return false;
    }

    public override bool SetLedColor(Color MainColor, Color SecondaryColor, LEDLevel level, int speed = 100)
    {
        // store values
        LEDMainColor = MainColor;
        LEDSecondColor = SecondaryColor;
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            switch (level)
            {
                case LEDLevel.SolidColor:
                    return WriteReport(device, GetRGB(LEDBrightness, MainColor, MainColor, FirmwareDevice?.RGB), 64);
                case LEDLevel.Ambilight:
                    return WriteReport(device, GetRGB(LEDBrightness, MainColor, SecondaryColor, FirmwareDevice?.RGB), 64);
            }
        }

        return false;
    }
}
