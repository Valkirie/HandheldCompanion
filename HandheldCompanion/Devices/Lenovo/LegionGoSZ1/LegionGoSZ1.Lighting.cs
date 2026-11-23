using HidLibrary;
using System.Windows.Media;
using static HandheldCompanion.Devices.Lenovo.SapientiaUsb;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoSZ1
{
    private LightionProfile lightProfile = new();
    public override bool SetLedBrightness(int brightness)
    {
        lightProfile.brightness = brightness;
#if USE_SAPIENTIAUSB
        return SetLightingEffectProfileID(3, lightProfile);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            byte[] cmd = RgbSetProfile((byte)lightProfile.profile, (byte)lightProfile.effect, (byte)lightProfile.r, (byte)lightProfile.g, (byte)lightProfile.b, lightProfile.brightness, lightProfile.speed);
            return WriteReport(device, cmd);
        }

#endif
        return false;
    }

    public override bool SetLedStatus(bool status)
    {
#if USE_SAPIENTIAUSB
        return SetLightingEnable(3, status);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
            return WriteReport(device, RgbEnable(status));
#endif
        return false;
    }

    public override bool SetLedColor(Color MainColor, Color SecondaryColor, LEDLevel level, int speed = 100)
    {
        // Speed is inverted for Legion Go
        lightProfile.speed = 100 - speed;
        /*
        Solid Color     0x00
        Breathe         0x01
        Chromatographic 0x02
        Rainbow Spiral  0x03
        */
        switch (level)
        {
            case LEDLevel.Breathing:
                lightProfile.effect = 0x01;
                break;
            case LEDLevel.Rainbow:
                lightProfile.effect = 0x03;
                break;
            case LEDLevel.Wheel:
                lightProfile.effect = 0x02;
                break;
            default:
                lightProfile.effect = 0x00;
                break;
        }

        SetLightProfileColors(MainColor, SecondaryColor);
#if USE_SAPIENTIAUSB
        return SetLightingEffectProfileID(3, lightProfile);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            byte[] cmd = RgbSetProfile((byte)lightProfile.profile, (byte)lightProfile.effect, (byte)lightProfile.r, (byte)lightProfile.g, (byte)lightProfile.b, lightProfile.brightness, lightProfile.speed);
            return WriteReport(device, cmd);
        }

#endif
        return false;
    }

    private void SetLightProfileColors(Color MainColor, Color SecondaryColor)
    {
        lightProfile.r = MainColor.R;
        lightProfile.g = MainColor.G;
        lightProfile.b = MainColor.B;
    }

    private void InitializeLighting(HidDevice device)
    {
        // load RGB profile
        lightProfile.profile = 0x03;
        WriteReport(device, RgbLoadProfile((byte)lightProfile.profile));
    }

    private void InitializeNativeLighting()
    {
#if USE_SAPIENTIAUSB
        // disable QuickLightingEffect(s)
        SetQuickLightingEffect(3, 1);
        SetQuickLightingEffectEnable(3, false);

        // get current light profile(s)
        lightProfile = GetCurrentLightProfile(3);
#endif
    }
}
