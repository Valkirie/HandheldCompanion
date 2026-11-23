using System;
using System.Collections.Generic;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet
{
    public enum GamepadMode : byte
    {
        XInput = 1,
        DInput = 2,
    }

    public const int LeftJoyconIndex = 3;
    public const int RightJoyconIndex = 4;
    private IEnumerable<byte[]> EnableControllerGyro(int idx)
    {
        yield return new byte[]
        {
            0x05,
            0x06,
            0x6A,
            0x02,
            (byte)idx,
            0x01,
            0x01
        }; // enable
        yield return new byte[]
        {
            0x05,
            0x06,
            0x6A,
            0x07,
            (byte)idx,
            0x02,
            0x01
        }; // high-quality
    }

    private IEnumerable<byte[]> DisableControllerGyro(int idx)
    {
        yield return new byte[]
        {
            0x05,
            0x06,
            0x6A,
            0x07,
            (byte)idx,
            0x01,
            0x01
        }; // disable high-quality
    }

    private byte[] SetSteamOSMode(bool enabled)
    {
        return new byte[]
        {
            0x05,
            0x06,
            0x69,
            0x09,
            0x01,
            (byte)(enabled ? 0x02 : 0x01),
            0x01
        };
    }

    private IEnumerable<byte[]> ControllerFactoryReset()
    {
        // hex strings from Python, parsed into byte[]
        yield return new byte[]
        {
            0x04,
            0x05,
            0x05,
            0x01,
            0x01,
            0x01,
            0x01
        };
        yield return new byte[]
        {
            0x04,
            0x05,
            0x05,
            0x01,
            0x01,
            0x02,
            0x01
        };
        yield return new byte[]
        {
            0x04,
            0x05,
            0x05,
            0x01,
            0x01,
            0x03,
            0x01
        };
        yield return new byte[]
        {
            0x04,
            0x05,
            0x05,
            0x01,
            0x01,
            0x04,
            0x01
        };
    }

    private byte[] RgbSetProfile(int idx, byte profile, RgbMode mode, byte red, byte green, byte blue, double brightness = 1, double speed = 1)
    {
        byte r_brightness = Math.Clamp(ClampByte((int)(64 * brightness / 100)), (byte)0, (byte)63);
        byte r_period = Math.Clamp(ClampByte((int)(64 * speed / 100)), (byte)0, (byte)63);
        return[0x05, 0x0C, 0x72, 0x01, (byte)idx, (byte)mode, red, green, blue, r_brightness, r_period, profile, 0x01];
    }

    private byte[] RgbLoadProfile(int idx, int profile)
    {
        return[0x05, 0x06, 0x73, 0x02, (byte)idx, (byte)profile, 0x01];
    }

    private byte[] RgbEnable(int idx, bool enable)
    {
        return[0x05, 0x06, 0x70, 0x02, (byte)idx, (byte)(enable ? 1 : 0), 0x01];
    }

    private IEnumerable<byte[]> RgbMultiLoadSettings(RgbMode mode, byte profile, byte red, byte green, byte blue, double brightness = 1, double speed = 1, bool init = true)
    {
        List<byte[]> cmds = new List<byte[]>
        {
            // left + right
            RgbSetProfile(LeftJoyconIndex, profile, mode, red, green, blue, brightness, speed),
            RgbSetProfile(RightJoyconIndex, profile, mode, red, green, blue, brightness, speed)
        };
        if (init)
        {
            cmds.Add(RgbLoadProfile(LeftJoyconIndex, profile));
            cmds.Add(RgbLoadProfile(RightJoyconIndex, profile));
            cmds.Add(RgbEnable(LeftJoyconIndex, true));
            cmds.Add(RgbEnable(RightJoyconIndex, true));
        }

        return cmds;
    }

    private IEnumerable<byte[]> RgbMultiEnable(bool enable)
    {
        yield return RgbEnable(LeftJoyconIndex, enable);
        yield return RgbEnable(RightJoyconIndex, enable);
    }

    private static byte[] GamepadModePacket(GamepadMode mode)
    {
        return[0x05, 0x00, 0x04, 0x0E, 0x03, (byte)mode];
    }

    private static byte[] PhysicalXInputPacket(int index, byte value)
    {
        return[0x05, 0x00, 0x04, 0x0F, (byte)index, value];
    }

    private static byte[] TouchpadPacket(bool enabled)
    {
        return[0x05, 0x06, 0x6B, 0x02, 0x04, enabled ? (byte)0x01 : (byte)0x00, 0x01];
    }
}
