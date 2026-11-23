using System;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    private static readonly byte[] defaultCPUFan = new byte[]
    {
        0x3A,
        0x3D,
        0x40,
        0x44,
        0x48,
        0x4D,
        0x51,
        0x62,
        0x08,
        0x11,
        0x16,
        0x1A,
        0x22,
        0x29,
        0x30,
        0x45
    };
    private static readonly byte[] defaultGPUFan = new byte[]
    {
        0x3A,
        0x3D,
        0x40,
        0x44,
        0x48,
        0x4D,
        0x51,
        0x62,
        0x0C,
        0x16,
        0x1D,
        0x1F,
        0x26,
        0x2D,
        0x34,
        0x4A
    };
    private static byte[] ToAsusCurve(double[] fanSpeeds)
    {
        if (fanSpeeds is null || fanSpeeds.Length != 11)
            return defaultCPUFan;
        int[] anchorTemps =
        {
            20,
            30,
            40,
            50,
            60,
            70,
            80,
            90
        }; // °C
        int[] sourceIdx =
        {
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9
        }; // map to 0..100 steps
        byte[] curve = new byte[16];
        // first 8: temps
        for (int i = 0; i < 8; i++)
            curve[i] = (byte)anchorTemps[i];
        // last 8: duties (clamped 0..100, monotonic non-decreasing)
        byte last = 0;
        for (int i = 0; i < 8; i++)
        {
            byte duty = (byte)Math.Max(0, Math.Min(100, Math.Round(fanSpeeds[sourceIdx[i]])));
            if (duty < last)
                duty = last; // ensure monotonic
            curve[8 + i] = last = duty;
        }

        return curve;
    }

    private static byte[] XBoxControllerPacket(bool disabled)
    {
        return[0x5A, 0xD1, 0x0B, 0x01, disabled ? (byte)0x02 : (byte)0x01];
    }

    private const byte INPUT_HID_ID = 0x5a;
    private const byte AURA_HID_ID = 0x5d;
    static readonly byte[] MESSAGE_APPLY =
    {
        AURA_HID_ID,
        0xb4
    };
    static readonly byte[] MESSAGE_SET =
    {
        AURA_HID_ID,
        0xb5,
        0,
        0,
        0
    };
    private enum AuraMode
    {
        SolidColor = 0,
        Breathing = 1,
        Wheel = 2,
        Rainbow = 3,
        Wave = 4,
    }

    private enum AuraSpeed
    {
        Slow = 0xeb,
        Medium = 0xf5,
        Fast = 0xe1,
    }

    private enum AuraDirection
    {
        Forward = 0,
        Reverse = 1,
    }

    private enum LEDZone
    {
        All = 0,
        JoystickLeftSideLeft = 1,
        JoystickLeftSideRight = 2,
        JoystickRightSideLeft = 3,
        JoystickRightSideRight = 4,
    }

    private readonly byte[] flushBufferWriteChanges = new byte[]
    {
        0x5A,
        0xD1,
        0x0A,
        0x01
    };
    private readonly byte[] modeGame = new byte[]
    {
        0x5A,
        0xD1,
        0x01,
        0x01,
        0x01
    };
    private readonly byte[] modeMouse = new byte[]
    {
        0x5A,
        0xD1,
        0x01,
        0x01,
        0x03
    };
    private readonly byte[] dPadUpDownDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x01,
        0x2C,
        0x01,
        0x09,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x05,
        0x00,
        0x00,
        0x19,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x01,
        0x0A,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x04,
        0x00,
        0x00,
        0x00,
        0x00,
        0x03,
        0x8C,
        0x88,
        0x76
    };
    private readonly byte[] dPadLeftRightDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x02,
        0x2C,
        0x01,
        0x0B,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x04,
        0x00,
        0x00,
        0x00,
        0x00,
        0x02,
        0x82,
        0x23,
        0x00,
        0x00,
        0x00,
        0x01,
        0x0C,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x04,
        0x00,
        0x00,
        0x00,
        0x00,
        0x02,
        0x82,
        0x0D
    };
    private readonly byte[] joySticksDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x03,
        0x2C,
        0x01,
        0x07,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x01,
        0x08
    };
    private readonly byte[] shoulderButtonsDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x04,
        0x2C,
        0x01,
        0x05,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x01,
        0x06
    };
    private readonly byte[] faceButtonsABDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x05,
        0x2C,
        0x01,
        0x01,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x05,
        0x00,
        0x00,
        0x16,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x01,
        0x02,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x04,
        0x00,
        0x00,
        0x00,
        0x02,
        0x82,
        0x31
    };
    private readonly byte[] faceButtonsXYDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x06,
        0x2C,
        0x01,
        0x03,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x04,
        0x00,
        0x00,
        0x00,
        0x00,
        0x02,
        0x82,
        0x4D,
        0x00,
        0x00,
        0x00,
        0x01,
        0x04,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x05,
        0x00,
        0x00,
        0x1E
    };
    private readonly byte[] viewAndMenuDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x07,
        0x2C,
        0x01,
        0x11,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x01,
        0x12
    };
    private readonly byte[] M1M2Default = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x08,
        0x2C,
        0x02,
        0x00,
        0x8E,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x02,
        0x00,
        0x8E,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x02,
        0x00,
        0x8F
    };
    private readonly byte[] M1F18M2F17 = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x08,
        0x2C,
        0x02,
        0x00,
        0x28,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x02,
        0x00,
        0x30
    };
    private readonly byte[] triggersDefault = new byte[]
    {
        0x5A,
        0xD1,
        0x02,
        0x09,
        0x2C,
        0x01,
        0x0D,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x01,
        0x0E
    };
    private readonly byte[] commitReset1of4 = new byte[]
    {
        0x5A,
        0xD1,
        0x0F,
        0x20
    };
    private readonly byte[] commitReset2of4 = new byte[]
    {
        0x5A,
        0xD1,
        0x06,
        0x02,
        0x64,
        0x64
    };
    private readonly byte[] commitReset3of4 = new byte[]
    {
        0x5A,
        0xD1,
        0x04,
        0x04,
        0x00,
        0x64,
        0x00,
        0x64
    };
    private readonly byte[] commitReset4of4 = new byte[]
    {
        0x5A,
        0xD1,
        0x05,
        0x04,
        0x00,
        0x64,
        0x00,
        0x64
    };
    private static byte[] AuraMessage(AuraMode mode, Color LEDColor1, Color LEDColor2, AuraSpeed speed, LEDZone zone, LEDDirection direction = LEDDirection.Up)
    {
        byte[] msg = new byte[17];
        msg[0] = AURA_HID_ID;
        msg[1] = 0xb3;
        msg[2] = (byte)zone; // Zone 
        msg[3] = (byte)mode; // Aura Mode
        msg[4] = LEDColor1.R; // R
        msg[5] = LEDColor1.G; // G
        msg[6] = LEDColor1.B; // B
        msg[7] = (byte)speed; // aura.speed as u8;
        msg[8] = (byte)direction; // aura.direction as u8;
        msg[9] = (mode == AuraMode.Breathing) ? (byte)1 : (byte)0;
        msg[10] = LEDColor2.R; // R
        msg[11] = LEDColor2.G; // G
        msg[12] = LEDColor2.B; // B
        return msg;
    }

    private static byte[] BrightnessPacket(int brightness)
    {
        return[AURA_HID_ID, 0xba, 0xc5, 0xc4, (byte)brightness];
    }
}
