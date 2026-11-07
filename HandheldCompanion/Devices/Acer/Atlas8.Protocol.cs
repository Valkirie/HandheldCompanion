using System;
using System.Buffers.Binary;
using System.IO;

namespace HandheldCompanion.Devices.Acer;

public partial class Atlas8
{
    internal enum ControllerCommand : byte
    {
        ReadProfile = 0x04,
        ReadProfileAck = 0x05,
        WriteProfileToRam = 0x21,
        SaveProfileToRom = 0x22,
        SwitchMode = 0x24,
        ReadMode = 0x26,
        ReadModeAck = 0x27
    }

    internal enum EcCommand : ushort
    {
        OperatingMode = 0x0001,
        PowerProfile = 0x0002,
        Health = 0x0008
    }

    internal const int CommandHidId = 1;
    internal const int VendorHidId = 2;
    internal const int QamHidId = 3;
    internal const int EcHidId = 4;
    internal const int DInputCommandHidId = 5;

    internal const int ControllerVendorId = 0x0502;
    internal const int XInputProductId = 0xF901;
    internal const int DInputProductId = 0xF90A;
    internal const int EcVendorId = 0x1025;
    internal const int EcProductId = 0x174B;

    internal const int LightingOffset = 586;
    internal const int LightingLength = 883;

    // EC operating modes: 0 Balanced, 1 Turbo, 2 Quiet, 3 Manual (the desktop app's enum labels differ).
    internal const byte ManualMode = 3;

    // Selector 1 advertises 10 W, but Manual stores 8 W and it runs on the PA08-I51; Arc G3 cTDP also starts at 8 W.
    internal const int AttendedMinimumWatts = 8;

    // Commands 0 and 5 stall and restart the fans; 10 (about 700 RPM) is the lowest duty that holds.
    internal const int MinimumFanDuty = 10;

    // The firmware treats speed as absolute only for a few seconds after a behavior write, then adds it to its
    // own automatic level. Re-arming behavior 3 every second holds the commanded speed; 3 s oscillated.
    internal const int FanRearmInterval = 1000;

    // Usage matching belongs to hidFilters. These are the additional firmware/report guards.
    internal static bool IsSupportedControllerReport(int id, int product, int release, int inputLength, int outputLength)
    {
        if (id == DInputCommandHidId)
        {
            if (product != DInputProductId)
                return false;
        }
        else if (product != XInputProductId)
        {
            return false;
        }

        switch (id)
        {
            case CommandHidId:
            case DInputCommandHidId:
                return release == 0x0100 && inputLength == 64 && outputLength == 64;

            case VendorHidId:
                if (release == 4)
                    return inputLength == 16;

                return release == 0x0100 && inputLength == 15;

            case QamHidId:
                return release is 4 or 0x0100 && inputLength == 3;

            default:
                return false;
        }
    }

    internal static byte[] ModePacket(byte? gamepad = null, byte rearKeys = 1)
    {
        if (gamepad > 6 || rearKeys > 2)
            throw new ArgumentOutOfRangeException(nameof(gamepad));

        byte[] packet = new byte[64];
        packet[0] = 0x0F;
        packet[3] = 0x3C;

        // Mode changes are immediate and do not save to ROM.
        packet[4] = (byte)(gamepad.HasValue ? ControllerCommand.SwitchMode : ControllerCommand.ReadMode);

        if (gamepad.HasValue)
        {
            packet[5] = gamepad.Value;
            packet[6] = rearKeys;
        }

        return packet;
    }

    internal static byte[] LightingPacket(ControllerCommand command, int offset, int count)
    {
        if (command is not (ControllerCommand.ReadProfile or ControllerCommand.WriteProfileToRam) ||
            count is < 1 or > 55 || offset < LightingOffset ||
            offset > LightingOffset + LightingLength - count)
            throw new ArgumentOutOfRangeException(nameof(offset));

        byte[] packet = new byte[64];
        packet[0] = 0x0F;
        packet[3] = 0x3C;
        packet[4] = (byte)command;
        packet[5] = command == ControllerCommand.ReadProfile ? (byte)0 : (byte)1;

        // Controller profile offsets are big endian, unlike the EC power protocol.
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), (ushort)offset);
        packet[8] = (byte)count;

        return packet;
    }

    internal static int AnimationOffset(byte[] lighting)
    {
        if (lighting.Length != LightingLength || lighting[0] > 3)
            throw new IOException("Unsupported Atlas lighting section.");

        int offset = 1 + lighting[0] * 220;
        if (lighting[offset] is < 1 or > 8 || lighting[offset + 1] != 9 ||
            lighting[offset + 2] > 20 || lighting[offset + 3] > 100)
            throw new IOException("Unsupported Atlas animation fields.");

        return offset;
    }

    internal static byte[] EditLighting(byte[] original, int brightness, byte effect, int speed,
        byte leftR, byte leftG, byte leftB, byte rightR, byte rightG, byte rightB)
    {
        if (brightness is < 0 or > 100 || speed is < 0 or > 100 || effect is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(brightness));

        byte[] lighting = (byte[])original.Clone();
        int offset = AnimationOffset(lighting);

        lighting[offset] = effect;
        lighting[offset + 2] = (byte)(20 - speed / 5);
        lighting[offset + 3] = (byte)brightness;

        // Visible slots 0..3 are right, 4..7 are left. Preserve the unassigned ninth slot.
        for (int slot = 0; slot < 8; slot++)
        {
            int color = offset + 4 + slot * 3;
            bool left = slot >= 4;
            lighting[color] = left ? leftR : rightR;
            lighting[color + 1] = left ? leftG : rightG;
            lighting[color + 2] = left ? leftB : rightB;
        }

        // Breathing alternates the selected color with a black second keyframe.
        if (effect == 2)
            lighting.AsSpan(offset + 4 + 27, 24).Clear();

        return lighting;
    }

    internal static bool TryDecodeRear(ReadOnlySpan<byte> report, out bool left, out bool right)
    {
        left = right = false;
        if (report.Length is not (15 or 16) || report[0] != 0x9A)
            return false;

        // Report 9A contains both rear keys, including zero as an explicit release.
        left = (report[1] & 4) != 0;
        right = (report[1] & 2) != 0;

        return true;
    }

    // Only the 0000/0005 notification is Guide; unrelated 9E events are not button releases.
    internal static bool IsGuidePress(ReadOnlySpan<byte> report) =>
        report.Length is 15 or 16 && report[0] == 0x9E &&
        BinaryPrimitives.ReadUInt16LittleEndian(report[1..]) == 0 &&
        BinaryPrimitives.ReadUInt16LittleEndian(report[3..]) == 5;

    internal static bool TryDecodeQam(ReadOnlySpan<byte> report, out bool pressed)
    {
        pressed = false;
        if (report.Length != 3 || report[0] != 0x37)
            return false;

        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(report[1..]);
        if (value is not (0 or 0xFF81))
            return false;

        pressed = value == 0xFF81;

        return true;
    }

    internal static byte[] PowerProfilePacket(byte[] original, int sustained, int boost)
    {
        if (original.Length != 25 || original[5] != ManualMode || sustained <= 0 || boost < sustained || boost > 200)
            throw new ArgumentException("Invalid Atlas manual power profile.");

        byte[] request = PowerProfileWritePacket(original);

        // PL1/PL2 are whole watts. Leave every other retained profile field untouched.
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(6), (ushort)sustained);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(10), (ushort)boost);

        return request;
    }

    /// <summary>Replaces one side of the PL1/PL2 pair, keeping PL2 at least PL1.</summary>
    /// <remarks>HC applies PL1 and PL2 as separate requests, so the pair must stay valid between them.</remarks>
    internal static (int Sustained, int Boost) PairLimits(int sustained, int boost, int limit, bool isBoost) =>
        isBoost ? (Math.Min(sustained, limit), limit) : (limit, Math.Max(boost, limit));

    internal static byte[] PowerProfileWritePacket(byte[] original)
    {
        if (original.Length != 25 || original[5] != 3)
            throw new ArgumentException("A complete Atlas manual power profile is required.");

        byte[] request = (byte[])original.Clone();
        request[0] = 0;
        request[1] = 0xA0;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(2), (ushort)EcCommand.PowerProfile);
        request[4] = 1;

        return request;
    }

    internal static byte[] PowerBoundPacket(byte selector)
    {
        if (selector is not (1 or 2 or 4))
            throw new ArgumentOutOfRangeException(nameof(selector));

        byte[] request = new byte[26];
        request[1] = 0xA0;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(2), (ushort)EcCommand.PowerProfile);
        request[4] = 3;
        request[5] = 3;

        // Firmware-bound queries put the selector at 25, not alongside the profile header.
        request[25] = selector;

        return request;
    }

    internal static byte[] EcPacket(EcCommand command, params byte[] parameters)
    {
        byte[] request = new byte[4 + parameters.Length];
        request[1] = 0xA0;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(2), (ushort)command);
        parameters.CopyTo(request, 4);

        return request;
    }

    internal static bool IsEcReply(ReadOnlySpan<byte> report, EcCommand command) =>
        report.Length >= 29 && report[0] == 0xA0 &&
        BinaryPrimitives.ReadUInt16LittleEndian(report[1..]) == 0xE000 &&
        BinaryPrimitives.ReadUInt16LittleEndian(report[3..]) == (ushort)command;

    internal static ulong FanBehaviorPacket(int behavior)
    {
        if (behavior is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(behavior));

        // SYS/SYS2 use behavior shifts 2/4 and selection mask 6; setters start at bit 16.
        // One combined write behaves like two single writes (2026-10-29 calibration).
        return ((ulong)((behavior << 2) | (behavior << 4)) << 16) | 6UL;
    }
}
