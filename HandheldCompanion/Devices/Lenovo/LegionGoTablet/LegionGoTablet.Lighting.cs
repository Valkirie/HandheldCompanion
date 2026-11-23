using HidLibrary;
using System.Windows.Media;
using static HandheldCompanion.Devices.Lenovo.SapientiaUsb;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet
{
    private LightionProfile lightProfileL = new();
    private LightionProfile lightProfileR = new();
    public override bool SetLedBrightness(int brightness)
    {
        lightProfileL.brightness = brightness;
        lightProfileR.brightness = brightness;
#if USE_SAPIENTIAUSB
        SetLightingEffectProfileID(LeftJoyconIndex, lightProfileL);
        SetLightingEffectProfileID(RightJoyconIndex, lightProfileR);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            // write RGB
            lock (HidWriteLock)
                foreach (byte[] cmd in RgbMultiLoadSettings((RgbMode)lightProfileL.effect, 0x03, (byte)lightProfileL.r, (byte)lightProfileL.g, (byte)lightProfileL.b, lightProfileL.brightness, lightProfileL.speed, false))
                    WriteReport(device, cmd);
        }

#endif
        return true;
    }

    public override bool SetLedStatus(bool status)
    {
#if USE_SAPIENTIAUSB
        SetLightingEnable(0, status);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            // write RGB
            lock (HidWriteLock)
                foreach (byte[] cmd in RgbMultiEnable(status))
                    WriteReport(device, cmd);
        }

#endif
        return true;
    }

    public override bool SetLedColor(Color MainColor, Color SecondaryColor, LEDLevel level, int speed = 100)
    {
        // Speed is inverted for Legion Go
        lightProfileL.speed = 100 - speed;
        lightProfileR.speed = 100 - speed;
        // 1 - solid color
        // 2 - breathing
        // 3 - rainbow
        // 4 - spiral rainbow
        switch (level)
        {
            case LEDLevel.Breathing:
            {
                lightProfileL.effect = 2;
                lightProfileR.effect = 2;
            }

                break;
            case LEDLevel.Rainbow:
            {
                lightProfileL.effect = 3;
                lightProfileR.effect = 3;
            }

                break;
            case LEDLevel.Wheel:
            {
                lightProfileL.effect = 4;
                lightProfileR.effect = 4;
            }

                break;
            default:
            {
                lightProfileL.effect = 1;
                lightProfileR.effect = 1;
            }

                break;
        }

        SetLightProfileColors(MainColor, SecondaryColor);
#if USE_SAPIENTIAUSB
        SetLightingEffectProfileID(LeftJoyconIndex, lightProfileL);
        SetLightingEffectProfileID(RightJoyconIndex, lightProfileR);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            // write RGB
            lock (HidWriteLock)
                foreach (byte[] cmd in RgbMultiLoadSettings((RgbMode)lightProfileL.effect, 0x03, (byte)lightProfileL.r, (byte)lightProfileL.g, (byte)lightProfileL.b, lightProfileL.brightness, lightProfileL.speed, false))
                    WriteReport(device, cmd);
        }

#endif
        return true;
    }

    private void SetLightProfileColors(Color MainColor, Color SecondaryColor)
    {
        lightProfileL.r = MainColor.R;
        lightProfileL.g = MainColor.G;
        lightProfileL.b = MainColor.B;
        lightProfileR.r = SecondaryColor.R;
        lightProfileR.g = SecondaryColor.G;
        lightProfileR.b = SecondaryColor.B;
    }

    private void InitializeLighting(HidDevice device)
    {
        // load RGB profiles
        WriteReport(device, RgbLoadProfile(LeftJoyconIndex, 0x03));
        WriteReport(device, RgbLoadProfile(RightJoyconIndex, 0x03));
    }

    private void InitializeNativeLighting()
    {
#if USE_SAPIENTIAUSB
        // disable QuickLightingEffect(s)
        SetQuickLightingEffect(0, 1);
        SetQuickLightingEffect(3, 1);
        SetQuickLightingEffect(4, 1);
        SetQuickLightingEffectEnable(0, false);
        SetQuickLightingEffectEnable(3, false);
        SetQuickLightingEffectEnable(4, false);

        // get current light profile(s)
        lightProfileL = GetCurrentLightProfile(3);
        lightProfileR = GetCurrentLightProfile(4);
#endif
    }
}
