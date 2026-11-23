using System;
using System.IO;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas7
{
    private static readonly byte[] StockProfileIds = [0x04, 0x00, 0x02];
    private static (int Sustained, int Boost) DecodeStockProfile(byte[] profile, byte mode)
    {
        if (profile[5] != StockProfileIds[mode])
            throw new IOException("Atlas 7 stock power profile identifier mismatch.");
        int sustained = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(6, 2));
        int boost = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(10, 2));
        if (sustained <= 0 || boost < sustained || boost > 200)
            throw new IOException("Invalid Atlas 7 stock power limits.");
        return (sustained, boost);
    }

    private static byte[] RingTargetPacket()
    {
        byte[] packet = new byte[11];
        packet[0] = 0xA2;
        packet[1] = 0x45;
        return packet;
    }

    // Only the attended target 45 with one whole-ring LED is supported; never guess a missing LED count.
    internal static bool IsRingTargetList(ReadOnlySpan<byte> report)
    {
        if (report.Length != 11)
            return false;
        byte reportId = report[0];
        byte targetCount = report[1];
        byte targetId = report[2];
        return reportId == 0xA1 && targetCount == 1 && targetId == 0x45;
    }

    internal static int RingMaximumSpeed(ReadOnlySpan<byte> report)
    {
        if (report.Length != 11)
            throw new IOException("Unsupported Atlas 7 ring lighting capabilities.");
        byte reportId = report[0];
        byte targetId = report[1];
        byte maximumSpeed = report[3];
        byte ledCount = report[4];
        if (reportId != 0xA3 || targetId != 0x45 || maximumSpeed == 0 || ledCount != 1)
            throw new IOException("Unsupported Atlas 7 ring lighting capabilities.");
        return maximumSpeed;
    }

    internal static byte[] RingPacket(byte[] lighting, int maximumSpeed)
    {
        if (maximumSpeed is < 1 or > 255)
            throw new ArgumentOutOfRangeException(nameof(maximumSpeed));
        int offset = AnimationOffset(lighting);
        bool breathing = lighting[offset] == 2;
        byte mode = 2;
        byte colorMask = 1;
        int speed = 0;
        if (breathing)
        {
            mode = 4;
            colorMask = 0;
            int firmwareSpeed = lighting[offset + 2];
            int requestedSpeed = 20 - firmwareSpeed;
            int roundedSpeed = requestedSpeed * maximumSpeed + 10;
            speed = roundedSpeed / 20;
        }

        byte[] packet = new byte[11];
        packet[0] = 0xA4;
        packet[1] = 0x45;
        packet[2] = mode;
        packet[3] = lighting[offset + 3]; // Brightness
        packet[4] = (byte)speed;
        packet[6] = lighting[offset + 4]; // Red
        packet[7] = lighting[offset + 5]; // Green
        packet[8] = lighting[offset + 6]; // Blue
        packet[9] = colorMask;
        return packet;
    }
}
