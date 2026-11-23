using System;
using System.Collections.Generic;
using System.Windows.Media;
using WindowsInput.Events;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone
{
    private static byte[] SaveConfigPacket()
    {
        byte[] data = new byte[65];
        data[0] = 0x00;
        data[1] = 0xE1;
        data[2] = 0x00;
        data[3] = 0x00;
        data[4] = 0x3C;
        data[5] = (byte)HIDCommand.SaveConfigData;
        return data;
    }

    private const byte INPUT_HID_ID = 0x00;
    private static Dictionary<KeyCode, byte> BtnKeyboardMapPos = new()
    {
        {
            KeyCode.A,
            4
        },
        {
            KeyCode.B,
            5
        },
        {
            KeyCode.C,
            6
        },
        {
            KeyCode.D,
            7
        },
        {
            KeyCode.E,
            8
        },
        {
            KeyCode.F,
            9
        },
        {
            KeyCode.G,
            10
        },
        {
            KeyCode.H,
            11
        },
        {
            KeyCode.I,
            12
        },
        {
            KeyCode.J,
            13
        },
        {
            KeyCode.K,
            14
        },
        {
            KeyCode.L,
            15
        },
        {
            KeyCode.M,
            16
        },
        {
            KeyCode.N,
            17
        },
        {
            KeyCode.O,
            18
        },
        {
            KeyCode.P,
            19
        },
        {
            KeyCode.Q,
            20
        },
        {
            KeyCode.R,
            21
        },
        {
            KeyCode.S,
            22
        },
        {
            KeyCode.T,
            23
        },
        {
            KeyCode.U,
            24
        },
        {
            KeyCode.V,
            25
        },
        {
            KeyCode.W,
            26
        },
        {
            KeyCode.X,
            27
        },
        {
            KeyCode.Y,
            28
        },
        {
            KeyCode.Z,
            29
        },
        {
            KeyCode.D1,
            30
        },
        {
            KeyCode.D2,
            31
        },
        {
            KeyCode.D3,
            32
        },
        {
            KeyCode.D4,
            33
        },
        {
            KeyCode.D5,
            34
        },
        {
            KeyCode.D6,
            35
        },
        {
            KeyCode.D7,
            36
        },
        {
            KeyCode.D8,
            37
        },
        {
            KeyCode.D9,
            38
        },
        {
            KeyCode.D0,
            39
        },
        {
            KeyCode.Return,
            40
        },
        {
            KeyCode.Escape,
            41
        },
        {
            KeyCode.Backspace,
            42
        },
        {
            KeyCode.Tab,
            43
        },
        {
            KeyCode.Space,
            44
        },
        {
            KeyCode.OemMinus,
            45
        },
        {
            KeyCode.Oemplus,
            46
        },
        {
            KeyCode.OemOpenBrackets,
            47
        },
        {
            KeyCode.OemCloseBrackets,
            48
        },
        {
            KeyCode.OemPipe,
            49
        },
        {
            KeyCode.OemSemicolon,
            51
        },
        {
            KeyCode.OemQuotes,
            52
        },
        {
            KeyCode.Oemtilde,
            53
        },
        {
            KeyCode.Oemcomma,
            54
        },
        {
            KeyCode.OemPeriod,
            55
        },
        {
            KeyCode.OemQuestion,
            56
        },
        {
            KeyCode.CapsLock,
            57
        },
        {
            KeyCode.F1,
            58
        },
        {
            KeyCode.F2,
            59
        },
        {
            KeyCode.F3,
            60
        },
        {
            KeyCode.F4,
            61
        },
        {
            KeyCode.F5,
            62
        },
        {
            KeyCode.F6,
            63
        },
        {
            KeyCode.F7,
            64
        },
        {
            KeyCode.F8,
            65
        },
        {
            KeyCode.F9,
            66
        },
        {
            KeyCode.F10,
            67
        },
        {
            KeyCode.F11,
            68
        },
        {
            KeyCode.F12,
            69
        },
        {
            KeyCode.PrintScreen,
            70
        },
        {
            KeyCode.Scroll,
            71
        },
        {
            KeyCode.Pause,
            72
        },
        {
            KeyCode.Insert,
            73
        },
        {
            KeyCode.Home,
            74
        },
        {
            KeyCode.PageUp,
            75
        },
        {
            KeyCode.Delete,
            76
        },
        {
            KeyCode.End,
            77
        },
        {
            KeyCode.PageDown,
            78
        },
        {
            KeyCode.Right,
            79
        },
        {
            KeyCode.Left,
            80
        },
        {
            KeyCode.Down,
            81
        },
        {
            KeyCode.Up,
            82
        },
        {
            KeyCode.NumLock,
            83
        },
        {
            KeyCode.Divide,
            84
        },
        {
            KeyCode.Multiply,
            85
        },
        {
            KeyCode.Subtract,
            86
        },
        {
            KeyCode.Add,
            87
        },
        {
            KeyCode.NumPad1,
            89
        },
        {
            KeyCode.NumPad2,
            90
        },
        {
            KeyCode.NumPad3,
            91
        },
        {
            KeyCode.NumPad4,
            92
        },
        {
            KeyCode.NumPad5,
            93
        },
        {
            KeyCode.NumPad6,
            94
        },
        {
            KeyCode.NumPad7,
            95
        },
        {
            KeyCode.NumPad8,
            96
        },
        {
            KeyCode.NumPad9,
            97
        },
        {
            KeyCode.NumPad0,
            98
        },
        {
            KeyCode.Decimal,
            99
        },
        {
            KeyCode.Apps,
            101
        }
    };
    private byte[] RestoreProfileSet()
    {
        byte[] data = new byte[65]; // 65 = Report ID + 64 bytes payload
        data[0] = 0x00; // Report ID
        data[1] = 225; // HEADER_TAG
        data[2] = 0; // reserved
        data[3] = 0; // sequence
        data[4] = 60; // PAYLOAD_SIZE
        data[5] = (byte)HIDCommand.RestoreProfileSet;
        ushort crc = CalcZotacCRC(data, 5, 62);
        data[63] = (byte)(crc >> 8);
        data[64] = (byte)(crc & 0xFF);
        return data;
    }

    private byte[] RemapM1()
    {
        // Allocate 65 bytes: 1 for Report ID, 64 for payload
        byte[] data = new byte[65];
        data[0] = 0x00; // Report ID (assumed 0, common for vendor devices)
        data[1] = 225; // HEADER_TAG
        data[2] = 0; // unused/reserved
        data[3] = 0; // sequence
        data[4] = 60; // PAYLOAD_SIZE
        data[5] = 161; // COMMAND (SetBtnMap)
        data[6] = 1; // SourceKey: M1
        // Target: BtnA (from your mapping: byteIndex=1, byteShift=4) = set bit 4 in byte 8
        // Remember: our 64-byte logic moves up by 1 in 65-byte (due to ReportID)
        data[8] = 0b00010000;
        // CRC: compute over data[5]..data[62] (corresponding to logical [4]..[61])
        ushort CRC = CalcZotacCRC(data, 5, 62);
        data[63] = (byte)(CRC >> 8); // CRC High byte ([62]+1)
        data[64] = (byte)(CRC & 0xFF); // CRC Low byte ([63]+1)
        return data;
    }

    private byte[] RemapM1_CtrlWinF11()
    {
        byte[] data = new byte[65];
        data[0] = 0x00; // Report ID
        data[1] = 225; // HEADER_TAG
        data[2] = 0; // reserved
        data[3] = 0; // sequence
        data[4] = 60; // PAYLOAD_SIZE
        data[5] = (byte)HIDCommand.SetBtnMap;
        data[6] = (byte)ButtonID.M1;
        // Modifier
        data[11] = (byte)ModifierKeyID.LeftCtrl | (byte)ModifierKeyID.LeftWinCMD;
        // Keyboard: F11
        data[13] = BtnKeyboardMapPos[KeyCode.F11];
        ushort CRC = CalcZotacCRC(data, 5, 62);
        data[63] = (byte)(CRC >> 8);
        data[64] = (byte)(CRC & 0xFF);
        return data;
    }

    private byte[] RemapM2_CtrlWinF12()
    {
        byte[] data = new byte[65];
        data[0] = 0x00; // Report ID
        data[1] = 225;
        data[2] = 0;
        data[3] = 0;
        data[4] = 60;
        data[5] = (byte)HIDCommand.SetBtnMap;
        data[6] = (byte)ButtonID.M2;
        // Modifier
        data[11] = (byte)ModifierKeyID.LeftCtrl | (byte)ModifierKeyID.LeftWinCMD;
        // Keyboard: F12
        data[13] = BtnKeyboardMapPos[KeyCode.F12];
        ushort CRC = CalcZotacCRC(data, 5, 62);
        data[63] = (byte)(CRC >> 8);
        data[64] = (byte)(CRC & 0xFF);
        return data;
    }

    private enum ButtonID
    {
        None = 0,
        M1 = 1,
        M2 = 2,
        LTouchUp = 3,
        LTouchDown = 4,
        LTouchLeft = 5,
        LTouchRight = 6,
        RTouchUp = 7,
        RTouchDown = 8,
        RTouchLeft = 9,
        RTouchRight = 10,
        LB = 11,
        RB = 12,
        LTrigger = 13,
        RTrigger = 14,
        BtnA = 15,
        BtnB = 16,
        BtnX = 17,
        BtnY = 18,
        DpadUp = 19,
        DpadDown = 20,
        DpadLeft = 21,
        DpadRight = 22,
        LStickBtn = 23,
        RStickBtn = 24,
        MaxSourceBtn = 24
    }

    private enum ModifierKeyID
    {
        None = 0,
        LeftCtrl = 1,
        LeftShift = 2,
        LeftAlt = 4,
        LeftWinCMD = 8,
        RightCtrl = 16,
        RightShift = 32,
        RightAlt = 64,
        RightWinCMD = 128,
    }

    private enum BrightnessID
    {
        Brightness_0 = 0,
        Brightness_25 = 25, // 0x00000019
        Brightness_50 = 50, // 0x00000032
        Brightness_75 = 75, // 0x0000004B
        Brightness_100 = 100, // 0x00000064
    }

    private enum LightEffect
    {
        Rainbow = 0, // HasSpeed
        Breathe = 1, // HasSpeed & HasColor
        Stars = 2, // HasSpeed & HasColor
        Fade = 3, // HasSpeed
        Dance = 4, // HasColor
        Flash = 5, // HasSpeed
        Wink = 6, // HasSpeed & HasColor
        Random = 7, // HasSpeed & HasColor
        Off = 240,
    }

    private enum LightSpeed
    {
        Slow,
        Normal,
        Fast,
    }

    private enum LEDSettings
    {
        Spectra = 0,
        Speed = 1,
        Effect = 2,
        Brightness = 3,
        Color = 4,
    }

    private enum HIDCommand : byte
    {
        EnterISBMode = 188,
        MotorTest = 189,
        RestoreProfileSet = 241,
        SaveConfigData = 251,
        SetBtnMap = 161,
        SetCursorSpeed = 163,
        SetInvertStick = 167,
        SetLed = 173, // includes SetLedBrightnessCMD, SetLightEffect, SetLightSpeed, SetSpectraColor, etc.
        SetMFInfo = 182,
        SetPresentProfile = 177,
        SetProfileNum = 179,
        SetStickDZ = 165,
        SetStickSensitivity = 186,
        SetTriggerDZ = 180,
        SetVBStrength = 169,
        SetButtonTurbo = 184,
        SetTriggerLockInfo = 183 // for SetTriggerLockNumAndPresentLoc
    }

    private byte[] SendLedCmd(LEDSettings setting, byte value)
    {
        byte[] data = new byte[65];
        data[0] = 0x00; // Report ID
        data[1] = 225;
        data[2] = 0;
        data[3] = 0;
        data[4] = 60;
        data[5] = (byte)HIDCommand.SetLed;
        data[6] = (byte)setting;
        data[7] = value;
        ushort CRC = CalcZotacCRC(data, 5, 62);
        data[63] = (byte)(CRC >> 8);
        data[64] = (byte)(CRC & 0xFF);
        return data;
    }

    private byte[] SendLedRGB(byte LedNumSet, uint color)
    {
        byte[] data = new byte[65];
        data[0] = 0x00; // Report ID
        data[1] = 225;
        data[2] = 0;
        data[3] = 0;
        data[4] = 60;
        data[5] = (byte)HIDCommand.SetLed;
        data[6] = (byte)LEDSettings.Spectra;
        data[7] = LedNumSet;
        // Set all 10 LEDs to red
        for (int i = 0; i < 10; i++)
        {
            int pos = 10 + (i * 3);
            data[pos] = (byte)((color & 0xFF0000) >> 16); // R
            data[pos + 1] = (byte)((color & 0x00FF00) >> 8); // G
            data[pos + 2] = (byte)(color & 0x0000FF); // B
        }

        ushort crc = CalcZotacCRC(data, 5, 62);
        data[63] = (byte)(crc >> 8);
        data[64] = (byte)(crc & 0xFF);
        return data;
    }

    private static uint ToSpectraRGB(Color color)
    {
        return (uint)((color.R << 16) | (color.G << 8) | (color.B));
    }

    public static ushort CalcZotacCRC(byte[] data, int start, int end)
    {
        ushort seed = CalcFast(0, data[start]);
        for (ushort i = (ushort)(start + 1); i <= end; ++i)
            seed = CalcFast(seed, data[i]);
        return seed;
    }

    private static ushort CalcFast(ushort seed, byte c)
    {
        uint num1 = (uint)((seed ^ c) & 0xFF);
        uint num2 = num1 & 0x0F;
        int num3 = ((int)num2 << 4) ^ (int)num1;
        uint num4 = (uint)num3 >> 4;
        uint intermediate = (uint)(((num3 << 1) ^ (int)num4) << 4 ^ (int)num2);
        return (ushort)((((intermediate << 3) ^ num4) ^ ((uint)seed >> 8)) & 0xFFFF);
    }

    private static LightSpeed ConvertToLightSpeed(double speed)
    {
        if (speed <= 33)
            return LightSpeed.Slow;
        else if (speed > 33 && speed <= 66)
            return LightSpeed.Normal;
        else
            return LightSpeed.Fast;
    }

    private static BrightnessID ConvertToBrightnessID(double brightness)
    {
        if (brightness == 0)
            return BrightnessID.Brightness_0;
        else if (brightness >= 25 && brightness < 50)
            return BrightnessID.Brightness_25;
        else if (brightness >= 50 && brightness < 75)
            return BrightnessID.Brightness_50;
        else if (brightness >= 75 && brightness < 100)
            return BrightnessID.Brightness_75;
        else if (brightness == 100)
            return BrightnessID.Brightness_100;
        return BrightnessID.Brightness_0;
    }
}
