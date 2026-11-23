using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    private static byte[] SoftwareFanTablePacket(double[] fanSpeeds)
    {
        byte[] fanTable = new byte[8];
        // MSI Claw goes from 0% to 150%
        fanTable[0] = (byte)(fanSpeeds[4] / 100.0d * 150.0d); // 20% (backup ?)
        fanTable[1] = (byte)(fanSpeeds[0] / 100.0d * 150.0d); // 0%
        fanTable[2] = (byte)(fanSpeeds[2] / 100.0d * 150.0d); // 20%
        fanTable[3] = (byte)(fanSpeeds[5] / 100.0d * 150.0d); // 50%
        fanTable[4] = (byte)(fanSpeeds[6] / 100.0d * 150.0d); // 60%
        fanTable[5] = (byte)(fanSpeeds[8] / 100.0d * 150.0d); // 80%
        fanTable[6] = (byte)(fanSpeeds[9] / 100.0d * 150.0d); // 90%
        fanTable[7] = (byte)(fanSpeeds[10] / 100.0d * 150.0d); // 100%
        return fanTable;
    }

    protected enum GamepadMode
    {
        Offline,
        XInput,
        DirectInput,
        MSI,
        Desktop,
        BIOS,
        TESTING,
    }

    protected enum MKeysFunction
    {
        Macro,
        Combination,
    }

    public enum CommandType
    {
        EnterProfileConfig = 1,
        ExitProfileConfig = 2,
        WriteProfile = 3,
        ReadProfile = 4,
        ReadProfileAck = 5,
        Ack = 6,
        SwitchProfile = 7,
        WriteProfileToEEPRom = 8,
        SyncRGB = 9,
        ReadRGBStatusAck = 10, // 0x0000000A
        ReadCurrentProfile = 11, // 0x0000000B
        ReadCurrentProfileAck = 12, // 0x0000000C
        ReadRGBStatus = 13, // 0x0000000D
        SyncToROM = 34, // 0x00000022
        RestoreFromROM = 35, // 0x00000023
        SwitchMode = 36, // 0x00000024
        ReadGamepadMode = 38, // 0x00000026
        GamepadModeAck = 39, // 0x00000027
        ResetDevice = 40, // 0x00000028
        SetFeatureState = 44, // 0x0000002C
        DisableDevice = 45, // 0x0000002D
        SetMotionStatus = 47, // 0x0000002F
        MotionDataAck = 48, // 0x00000030
        RGBControl = 224, // 0x000000E0
        CalibrationControl = 253, // 0x000000FD
        CalibrationAck = 254, // 0x000000FE
    }

    public enum BatteryMode
    {
        BestForMobility,
        Balanced,
        BestForBattery,
        Custom,
    }

    public enum ShiftType
    {
        None = -1,
        SportMode = 0,
        ComfortMode = 1,
        GreenMode = 2,
        ECO = 3,
        User = 4,
    }

    public enum ShiftModeCalcType
    {
        Active,
        Deactive,
        ChangeToCurrentShiftType,
    }

    public struct DeviceVersion
    {
        public int Firmware { get; set; }
        public byte[] RGB { get; set; }
        public byte[] M1DInput { get; set; }
        public byte[] M2DInput { get; set; }
        public byte[]? M1XInput { get; set; }
        public byte[]? M2XInput { get; set; }

        public bool IsSupported(int firmware)
        {
            return firmware == Firmware;
        }
    };
    // todo: find the right value, this is placeholder
    private const byte INPUT_HID_ID = 0x01;
    protected const int PID_XINPUT = 0x1901;
    protected const int PID_DINPUT = 0x1902;
    protected const int PID_TESTING = 0x1903;
    private static readonly DeviceVersion[] deviceVersions =
    {
        // MS-1T41
        new DeviceVersion()
        {
            Firmware = 0x163,
            RGB = [0x01, 0xFA],
            M1DInput = [0x00, 0x7A],
            M2DInput = [0x01, 0x1F],
            M1XInput = [0x00, 0x7B],
            M2XInput = [0x01, 0x20]
        },
        new DeviceVersion()
        {
            Firmware = 0x166,
            RGB = [0x02, 0x4A],
            M1DInput = [0x00, 0xBA],
            M2DInput = [0x01, 0x63],
            M1XInput = [0x00, 0xBB],
            M2XInput = [0x01, 0x64]
        },
        new DeviceVersion()
        {
            Firmware = 0x167,
            RGB = [0x02, 0x4A],
            M1DInput = [0x00, 0xBA],
            M2DInput = [0x01, 0x63],
            M1XInput = [0x00, 0xBB],
            M2XInput = [0x01, 0x64]
        },
        // MS-1T42, MS-1T52
        new DeviceVersion()
        {
            Firmware = 0x211,
            RGB = [0x01, 0xFA],
            M1DInput = [0x00, 0x7A],
            M2DInput = [0x01, 0x1F],
            M1XInput = [0x00, 0x7B],
            M2XInput = [0x01, 0x20]
        },
        new DeviceVersion()
        {
            Firmware = 0x217,
            RGB = [0x02, 0x4A],
            M1DInput = [0x00, 0xBA],
            M2DInput = [0x01, 0x63],
            M1XInput = [0x00, 0xBB],
            M2XInput = [0x01, 0x64]
        },
        new DeviceVersion()
        {
            Firmware = 0x219,
            RGB = [0x02, 0x4A],
            M1DInput = [0x00, 0xBA],
            M2DInput = [0x01, 0x63],
            M1XInput = [0x00, 0xBB],
            M2XInput = [0x01, 0x64]
        },
        // MS-1T8K
        new DeviceVersion()
        {
            Firmware = 0x308,
            RGB = [0x02, 0x4A],
            M1DInput = [0x00, 0xBA],
            M2DInput = [0x01, 0x63],
            M1XInput = [0x00, 0xBB],
            M2XInput = [0x01, 0x64]
        },
        // MS-1T91
        new DeviceVersion()
        {
            Firmware = 0x411,
            RGB = [0x02, 0x4A],
            M1DInput = [0x00, 0xBA],
            M2DInput = [0x01, 0x63],
            M1XInput = [0x00, 0xBB],
            M2XInput = [0x01, 0x64]
        },
        new DeviceVersion()
        {
            Firmware = 0x414,
            RGB = [0x02, 0x4A],
            M1DInput = [0x00, 0xBA],
            M2DInput = [0x01, 0x63],
            M1XInput = [0x00, 0xBB],
            M2XInput = [0x01, 0x64]
        },
    };
    private static byte[] GetRGB(double brightness, Color MainColor, Color SecondaryColor, byte[]? RGBdata)
    {
        // pick actual values
        byte add1 = RGBdata != null ? RGBdata[0] : (byte)0x01;
        byte add2 = RGBdata != null ? RGBdata[1] : (byte)0xFA;
        List<byte> data = new List<byte>
        {
            // Preamble
            0x0F,
            0x00,
            0x00,
            0x3C,
            // Write first profile
            0x21,
            0x01,
            // Start at
            add1,
            add2,
            // Write 31 bytes
            0x20,
            // Index, Frame num, Effect, Speed, Brightness
            0x00,
            0x01,
            0x09,
            0x03,
            (byte)Math.Max(0, Math.Min(100, (int)brightness))
        };
        // Append [red, green, blue] * 9
        // right is 0, 1, 2, 3
        // left is 4, 5, 6, 7
        // buttons is 8
        for (int i = 0; i < 9; i++)
        {
            data.Add(i < 4 ? SecondaryColor.R : MainColor.R);
            data.Add(i < 4 ? SecondaryColor.G : MainColor.G);
            data.Add(i < 4 ? SecondaryColor.B : MainColor.B);
        }

        return data.ToArray();
    }

    private static byte[] GetM12(bool useM1, DeviceVersion? version)
    {
        return GetM12(useM1, false, version);
    }

    private static byte[] GetM12(bool useM1, bool xinput, DeviceVersion? version)
    {
        // use the supplied firmware offsets, or fall back to the original defaults
        byte[]? data = xinput ? (useM1 ? version?.M1XInput : version?.M2XInput) : (useM1 ? version?.M1DInput : version?.M2DInput);
        // choose your two fallback bytes
        byte defaultAdd1 = useM1 ? (byte)0x00 : (byte)0x01;
        byte defaultAdd2 = useM1 ? (byte)0x7A : (byte)0x1F;
        if (xinput)
            defaultAdd2++;
        // pick actual values
        byte add1 = data != null ? data[0] : defaultAdd1;
        byte add2 = data != null ? data[1] : defaultAdd2;
        return xinput ? [0x0F, 0x00, 0x00, 0x3C, 0x21, 0x01, add1, add2, 0x07, 0x04, 0x00, useM1 ? (byte)0x7A : (byte)0x7D, 0xFF, 0xFF, 0xFF, 0xFF] : [0x0F, 0x00, 0x00, 0x3C, 0x21, 0x01, add1, add2, 0x02, 0x01, 0x00];
    }

    protected virtual int GetShiftModeValue(ShiftType shiftType)
    {
        return shiftType switch
        {
            ShiftType.SportMode => 4,
            ShiftType.ComfortMode => 0,
            ShiftType.GreenMode => 1,
            ShiftType.ECO => 2,
            ShiftType.User => 3,
            _ => 0,
        };
    }

    private static byte[] MotionPacket(bool enabled)
    {
        return[15, 0, 0, 60, (byte)CommandType.SetMotionStatus, enabled ? (byte)1 : (byte)0];
    }

    private static byte[] ModePacket(GamepadMode mode)
    {
        return[15, 0, 0, 60, (byte)CommandType.SwitchMode, (byte)mode, (byte)MKeysFunction.Macro];
    }

    private static byte[] SyncToRomPacket()
    {
        return[15, 0, 0, 60, (byte)CommandType.SyncToROM];
    }

    private static byte[] DataPacket(byte index, byte value)
    {
        byte[] packet = new byte[32];
        packet[0] = index;
        packet[1] = value;
        return packet;
    }

    private static byte[] FanTablePacket(byte index, byte[] fanTable)
    {
        byte[] packet = new byte[32];
        packet[0] = index;
        Array.Copy(fanTable, 0, packet, 1, fanTable.Length);
        return packet;
    }

    private static byte[] DefaultFanTablePacket()
    {
        return[40, 0, 40, 49, 58, 67, 75, 75];
    }
}
