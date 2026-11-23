using HandheldCompanion.Managers;
using HidLibrary;
using System;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone
{
    public override bool SetLedBrightness(int brightness)
    {
        // Map to closest valid value
        byte value = (byte)ConvertToBrightnessID(brightness);
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? hidDevice))
        {
            if (!hidDevice.IsConnected)
                return false;
            lock (HidWriteLock)
                return WriteReport(hidDevice, SendLedCmd(LEDSettings.Brightness, value));
        }

        return false;
    }

    public override bool SetLedColor(Color MainColor, Color SecondaryColor, LEDLevel level, int speed)
    {
        LightEffect lightEffect = LightEffect.Off;
        switch (level)
        {
            default:
            case LEDLevel.SolidColor:
            case LEDLevel.Ambilight:
                lightEffect = LightEffect.Dance; // confirmed by Vei
                break;
            case LEDLevel.Breathing:
                lightEffect = LightEffect.Breathe;
                break;
            case LEDLevel.Rainbow:
                lightEffect = LightEffect.Rainbow;
                break;
            case LEDLevel.Gradient:
                lightEffect = LightEffect.Stars;
                break;
        }

        byte speedValue = (byte)ConvertToLightSpeed(speed);
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? hidDevice))
        {
            if (!hidDevice.IsConnected)
                return false;
            lock (HidWriteLock)
            {
                WriteReport(hidDevice, SendLedCmd(LEDSettings.Effect, (byte)lightEffect));
                WriteReport(hidDevice, SendLedCmd(LEDSettings.Speed, speedValue));
                // Use official Spectra color packing
                uint mainRGB = ToSpectraRGB(MainColor);
                uint secondaryRGB = ToSpectraRGB(SecondaryColor);
                WriteReport(hidDevice, SendLedRGB(0, mainRGB));
                WriteReport(hidDevice, SendLedRGB(1, secondaryRGB));
            }

            int LEDBrightness = ManagerFactory.settingsManager.GetInt("LEDBrightness");
            SetLedBrightness(LEDBrightness);
            SaveConfigData();
            return true;
        }

        return false;
    }

    private bool SaveConfigData()
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? hidDevice))
        {
            if (!hidDevice.IsConnected)
                return false;
            byte[] data = SaveConfigPacket();
            lock (HidWriteLock)
                return WriteReport(hidDevice, data);
        }

        return false;
    }
}
