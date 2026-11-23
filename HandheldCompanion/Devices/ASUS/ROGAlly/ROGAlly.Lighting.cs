using HidLibrary;
using System;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    public override bool SetLedBrightness(int brightness)
    {
        //ROG ALly brightness range is: 0 - 3 range, 0 is off, convert from 0 - 100 % range
        brightness = (int)Math.Round(brightness / 33.33);
        if (hidDevices.TryGetValue(AURA_HID_ID, out HidDevice? hidDevice))
        {
            if (!hidDevice.IsConnected)
                return false;
            byte[] msg = BrightnessPacket(brightness);
            return WriteFeatureReport(hidDevice, msg);
        }

        return false;
    }

    public override bool SetLedColor(Color MainColor, Color SecondaryColor, LEDLevel level, int speed)
    {
        if (!DynamicLightingCapabilities.HasFlag(level))
            return false;
        // Apply the color for the left and right LED
        AuraMode auraMode = AuraMode.SolidColor;
        switch (level)
        {
            case LEDLevel.SolidColor:
                auraMode = AuraMode.SolidColor;
                break;
            case LEDLevel.Breathing:
                auraMode = AuraMode.Breathing;
                break;
            case LEDLevel.Rainbow:
                auraMode = AuraMode.Rainbow;
                break;
            case LEDLevel.Wave:
                auraMode = AuraMode.Wave;
                break;
            case LEDLevel.Wheel:
                auraMode = AuraMode.Wheel;
                break;
            case LEDLevel.Ambilight:
                return ApplyColorFast(MainColor, SecondaryColor);
        }

        AuraSpeed auraSpeed = AuraSpeed.Fast;
        if (speed <= 33)
            auraSpeed = AuraSpeed.Slow;
        else if (speed > 33 && speed <= 66)
            auraSpeed = AuraSpeed.Medium;
        else
            auraSpeed = AuraSpeed.Fast;
        return ApplyColor(auraMode, MainColor, SecondaryColor, auraSpeed);
    }

    private bool ApplyColor(AuraMode mode, Color MainColor, Color SecondaryColor, AuraSpeed speed = AuraSpeed.Slow, AuraDirection direction = AuraDirection.Forward)
    {
        if (hidDevices.TryGetValue(AURA_HID_ID, out HidDevice? hidDevice))
        {
            if (!hidDevice.IsConnected)
                return false;
            lock (HidWriteLock)
            {
                WriteReport(hidDevice, AuraMessage(mode, MainColor, SecondaryColor, speed, LEDZone.All));
                WriteReport(hidDevice, MESSAGE_APPLY);
                WriteReport(hidDevice, MESSAGE_SET);
            }

            return true;
        }

        return false;
    }

    private bool ApplyColorFast(Color MainColor, Color SecondaryColor)
    {
        if (hidDevices.TryGetValue(AURA_HID_ID, out HidDevice? hidDevice))
        {
            if (!hidDevice.IsConnected)
                return false;
            // Left joystick
            lock (HidWriteLock)
            {
                WriteReport(hidDevice, AuraMessage(AuraMode.SolidColor, MainColor, MainColor, AuraSpeed.Slow, LEDZone.JoystickLeftSideLeft));
                WriteReport(hidDevice, AuraMessage(AuraMode.SolidColor, MainColor, MainColor, AuraSpeed.Slow, LEDZone.JoystickLeftSideRight));
                // Right joystick
                WriteReport(hidDevice, AuraMessage(AuraMode.SolidColor, SecondaryColor, SecondaryColor, AuraSpeed.Slow, LEDZone.JoystickRightSideLeft));
                WriteReport(hidDevice, AuraMessage(AuraMode.SolidColor, SecondaryColor, SecondaryColor, AuraSpeed.Slow, LEDZone.JoystickRightSideRight));
            }

            return true;
        }

        return false;
    }
}
