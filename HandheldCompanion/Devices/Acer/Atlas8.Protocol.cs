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
    internal const int RingHidId = 6;

    internal const int ControllerVendorId = 0x0502;
    internal const int XInputProductId = 0xF901;
    internal const int DInputProductId = 0xF90A;
    internal const int Atlas7ProductId = 0xF310;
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
    internal static bool IsSupportedControllerReport(int id, int product, int release, int inputLength, int outputLength,
        int featureLength = 0)
    {
        if (id == RingHidId)
            return product == Atlas7ProductId && release == 0x0100 && featureLength == 11;

        if (id == DInputCommandHidId)
        {
            if (product != DInputProductId)
                return false;
        }
        else if (product != XInputProductId && product != Atlas7ProductId)
        {
            return false;
        }

        if (product == Atlas7ProductId && release != 0x0100)
            return false;

        switch (id)
        {
            case CommandHidId:
            case DInputCommandHidId:
                return release is 0x0100 or 0x0105 && inputLength == 64 && outputLength == 64;

            case VendorHidId:
                if (release == 4)
                    return inputLength == 16;

                return release is 0x0100 or 0x0105 && inputLength == 15;

            case QamHidId:
                return release is 4 or 0x0100 or 0x0105 && inputLength == 3;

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
        if (gamepad.HasValue)
        {
            packet[4] = (byte)ControllerCommand.SwitchMode;
            packet[5] = gamepad.Value;
            packet[6] = rearKeys;
        }
        else
        {
            packet[4] = (byte)ControllerCommand.ReadMode;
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
        if (command == ControllerCommand.ReadProfile)
            packet[5] = 0;
        else
            packet[5] = 1;

        // Controller profile offsets are big endian, unlike the EC power protocol.
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), (ushort)offset);
        packet[8] = (byte)count;

        return packet;
    }

    internal static int AnimationOffset(byte[] lighting)
    {
        if (lighting.Length != LightingLength || lighting[0] > 3)
            throw new IOException("Unsupported Atlas lighting section.");

        byte animationIndex = lighting[0];
        const int animationLength = 220;
        int offset = 1 + animationIndex * animationLength;
        byte effect = lighting[offset];
        byte ledCount = lighting[offset + 1];
        byte speed = lighting[offset + 2];
        byte brightness = lighting[offset + 3];
        if (effect is < 1 or > 8 || ledCount != 9 || speed > 20 || brightness > 100)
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

        int firmwareSpeed = 20 - speed / 5;
        lighting[offset] = effect;
        lighting[offset + 2] = (byte)firmwareSpeed;
        lighting[offset + 3] = (byte)brightness;

        // Visible slots 0..3 are right, 4..7 are left. Preserve the unassigned ninth slot.
        for (int slot = 0; slot < 8; slot++)
        {
            int colorOffset = offset + 4 + slot * 3;
            bool left = slot >= 4;
            if (left)
            {
                lighting[colorOffset] = leftR;
                lighting[colorOffset + 1] = leftG;
                lighting[colorOffset + 2] = leftB;
            }
            else
            {
                lighting[colorOffset] = rightR;
                lighting[colorOffset + 1] = rightG;
                lighting[colorOffset + 2] = rightB;
            }
        }

        // Breathing alternates the selected color with a black second keyframe.
        if (effect == 2)
        {
            int secondKeyframeOffset = offset + 4 + 9 * 3;
            int visibleColorLength = 8 * 3;
            lighting.AsSpan(secondKeyframeOffset, visibleColorLength).Clear();
        }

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

    internal static ushort DecodeCombinationButtons(ReadOnlySpan<byte> report)
    {
        if (report.Length is not (15 or 16) || report[0] != 0x9A || (report[1] & 6) == 0)
            return 0;

        // While a rear key is held, bytes 3-4 and 5-6 contain individual firmware button codes.
        ushort firstButtonCode = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(3, 2));
        ushort secondButtonCode = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(5, 2));

        ushort firstButtonFlag = MapCombinationButtonToXInput(firstButtonCode);
        ushort secondButtonFlag = MapCombinationButtonToXInput(secondButtonCode);
        ushort buttons = (ushort)(firstButtonFlag | secondButtonFlag);

        return buttons;
    }

    internal static void DecodeCombinationFront(ReadOnlySpan<byte> report, out bool guide, out bool qam)
    {
        guide = qam = false;
        if (report.Length is not (15 or 16) || report[0] != 0x9A || (report[1] & 6) == 0)
            return;

        // Guide and QAM occupy the same two slots, but are handled separately from ordinary gamepad buttons.
        ushort firstButtonCode = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(3, 2));
        ushort secondButtonCode = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(5, 2));
        guide = firstButtonCode == 0xA1 || secondButtonCode == 0xA1;
        qam = firstButtonCode == 0xA0 || secondButtonCode == 0xA0;
    }

    private static ushort MapCombinationButtonToXInput(ushort buttonCode)
    {
        // Firmware codes on the left; XInput button flags on the right.
        switch (buttonCode)
        {
            case 0x01: return 0x1000; // A
            case 0x02: return 0x2000; // B
            case 0x03: return 0x4000; // X
            case 0x04: return 0x8000; // Y
            case 0x05: return 0x0100; // Left shoulder
            case 0x06: return 0x0200; // Right shoulder
            case 0x07: return 0x0020; // Back
            case 0x08: return 0x0010; // Start
            case 0x09: return 0x0040; // Left stick click
            case 0x0A: return 0x0080; // Right stick click
            case 0x90: return 0x0001; // D-pad up
            case 0x91: return 0x0002; // D-pad down
            case 0x92: return 0x0004; // D-pad left
            case 0x93: return 0x0008; // D-pad right
            default: return 0;
        }
    }

    internal readonly record struct CombinationAnalog(short LeftX, short LeftY, short RightX, short RightY,
        byte LeftTrigger, byte RightTrigger);

    internal readonly record struct CombinationInput(int Generation, bool Held, ushort Buttons,
        CombinationAnalog? Analog, long ReleasedAt);

    internal static bool TryDecodeCombinationAnalog(ReadOnlySpan<byte> report, out CombinationAnalog analog)
    {
        analog = default;
        if (report.Length is not (15 or 16) || report[0] != 0x9B || (report[1] & 6) == 0)
            return false;

        ushort rawLeftX = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(3, 2));
        ushort rawLeftY = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(5, 2));
        ushort rawRightX = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(7, 2));
        ushort rawRightY = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(9, 2));
        ushort rawLeftTrigger = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(11, 2));
        ushort rawRightTrigger = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(13, 2));

        // Firmware Y increases downward; XInput Y increases upward. Release-time neutral reports are ignored.
        short leftX = (short)(rawLeftX - 32768);
        short leftY = (short)(32767 - rawLeftY);
        short rightX = (short)(rawRightX - 32768);
        short rightY = (short)(32767 - rawRightY);
        byte leftTrigger = ScaleCombinationTrigger(rawLeftTrigger);
        byte rightTrigger = ScaleCombinationTrigger(rawRightTrigger);

        analog = new CombinationAnalog(leftX, leftY, rightX, rightY, leftTrigger, rightTrigger);
        return true;
    }

    private static byte ScaleCombinationTrigger(ushort rawValue)
    {
        // Clamp the firmware's 10-bit value, then round to XInput's 8-bit range.
        int clampedValue = Math.Min(rawValue, (ushort)1023);
        int scaledValue = (clampedValue * 255 + 511) / 1023;
        return (byte)scaledValue;
    }

    // Only the 0000/0005 notification is Guide; unrelated 9E events are not button releases.
    internal static bool IsGuidePress(ReadOnlySpan<byte> report)
    {
        if (report.Length is not (15 or 16) || report[0] != 0x9E)
            return false;

        ushort notificationType = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(1, 2));
        ushort notificationCode = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(3, 2));
        return notificationType == 0 && notificationCode == 5;
    }

    internal static bool TryDecodeQam(ReadOnlySpan<byte> report, out bool pressed)
    {
        pressed = false;
        if (report.Length != 3 || report[0] != 0x37)
            return false;

        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(1, 2));
        if (value is not (0 or 0xFF81))
            return false;

        pressed = value == 0xFF81;

        return true;
    }

    internal static byte[] PowerProfilePacket(byte[] original, int sustained, int boost, byte profileId = ManualMode)
    {
        if (original.Length != 25 || original[5] != profileId || sustained <= 0 || boost < sustained || boost > 200)
            throw new ArgumentException("Invalid Atlas manual power profile.");

        byte[] request = PowerProfileWritePacket(original, profileId);

        // PL1/PL2 are whole watts. Leave every other retained profile field untouched.
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(6), (ushort)sustained);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(10), (ushort)boost);

        return request;
    }

    /// <summary>Replaces one side of the PL1/PL2 pair, keeping PL2 at least PL1.</summary>
    /// <remarks>HC applies PL1 and PL2 as separate requests, so the pair must stay valid between them.</remarks>
    internal static (int Sustained, int Boost) PairLimits(int sustained, int boost, int limit, bool isBoost)
    {
        if (isBoost)
        {
            int adjustedSustained = Math.Min(sustained, limit);
            return (adjustedSustained, limit);
        }

        int adjustedBoost = Math.Max(boost, limit);
        return (limit, adjustedBoost);
    }

    internal static byte[] PowerProfileWritePacket(byte[] original, byte profileId = ManualMode)
    {
        if (profileId is not (3 or 5) || original.Length != 25 || original[5] != profileId)
            throw new ArgumentException("A complete Atlas manual power profile is required.");

        byte[] request = (byte[])original.Clone();
        request[0] = 0;
        request[1] = 0xA0;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(2), (ushort)EcCommand.PowerProfile);
        request[4] = 1;
        // Readback IDs differ by model; writes always address Manual selector 3.
        request[5] = ManualMode;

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

    internal static bool IsEcReply(ReadOnlySpan<byte> report, EcCommand command)
    {
        if (report.Length < 29 || report[0] != 0xA0)
            return false;

        ushort replyStatus = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(1, 2));
        ushort replyCommand = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(3, 2));
        return replyStatus == 0xE000 && replyCommand == (ushort)command;
    }

    internal static ulong FanBehaviorPacket(int behavior)
    {
        if (behavior is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(behavior));

        // SYS/SYS2 use behavior shifts 2/4 and selection mask 6; setters start at bit 16.
        // One combined write behaves like two single writes (2026-10-29 calibration).
        int firstFanBehavior = behavior << 2;
        int secondFanBehavior = behavior << 4;
        int combinedBehavior = firstFanBehavior | secondFanBehavior;
        ulong behaviorFields = (ulong)combinedBehavior << 16;
        ulong packet = behaviorFields | 6UL;

        return packet;
    }
}
