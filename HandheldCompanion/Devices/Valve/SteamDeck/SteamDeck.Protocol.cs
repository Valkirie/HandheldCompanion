using HandheldCompanion.Devices.Valve;
using System;

namespace HandheldCompanion.Devices;
public partial class SteamDeck
{
    private static byte[] FanGainPacket(ushort gain) => BitConverter.GetBytes(gain);
    private static byte[] FanRampPacket(byte rampRate) => BitConverter.GetBytes((short)rampRate);
    private static byte[] FanRpmPacket(ushort rpm) => BitConverter.GetBytes(rpm);
    private static byte[] BatteryChargePacket(int chargeLimit) => BitConverter.GetBytes(chargeLimit);
    private static float DecodeBatteryTemperature(byte[] data, bool littleEndian)
    {
        int value;
        if (littleEndian)
            value = (data[1] << 8) + data[0];
        else
            value = (data[0] << 8) + data[1];
        return (value - 0x0AAC) / 10.0f;
    }

    private const ushort IO6C = 0x6C;
    // Those addresses are taken from DSDT for VLV0100
    // and might change at any time with a BIOS update
    // Purpose: https://lore.kernel.org/lkml/20220206022023.376142-1-andrew.smirnov@gmail.com/
    // Addresses: DSDT.txt
    // Author: Kamil Trzciński, 2022 (https://github.com/ayufan/steam-deck-tools/)
    private static readonly IntPtr FSLO_FSHI = new(0xFE700B00 + 0x92);
    private static readonly IntPtr GNLO_GNHI = new(0xFE700B00 + 0x95);
    private static readonly IntPtr FRPR = new(0xFE700B00 + 0x97);
    private static IntPtr FNRL_FNRH = new(0xFE700300 + 0xB0);
    private static IntPtr FNCK = new(0xFE700300 + 0x9F);
    private static IntPtr BATH_BATL = new(0xFE700400 + 0x6E);
    private static readonly IntPtr PDFV = new(0xFE700C00 + 0x4C);
    private static readonly IntPtr XBID = new(0xFE700300 + 0xBD);
    private static readonly IntPtr PDCT = new(0xFE700C00 + 0x01);
    private static readonly IntPtr MCBL = new(0xFE700B00 + 0x9F);
    private static readonly DeviceVersion[] deviceVersions =
    {
        // Steam Deck - LCD version
        new DeviceVersion()
        {
            Firmware = 0xB030,
            BoardID = 0x6,
            PDCS = 0 /* 0x2B */,
            BatteryTempLE = false
        },
        new DeviceVersion()
        {
            Firmware = 0xB030,
            BoardID = 0xA,
            PDCS = 0 /* 0x2B */,
            BatteryTempLE = false,
            MaxBatteryCharge = true
        },
        // Steam Deck - OLED version
        new DeviceVersion()
        {
            Firmware = 0x1010,
            BoardID = 0x5,
            PDCS = 0 /* 0x2F */,
            BatteryTempLE = true,
            MaxBatteryCharge = true
        },
        new DeviceVersion()
        {
            Firmware = 0x1030,
            BoardID = 0x5,
            PDCS = 0 /* 0x2F */,
            BatteryTempLE = true
        },
        new DeviceVersion()
        {
            Firmware = 0x1050,
            BoardID = 0x5,
            PDCS = 0 /* 0x2F */,
            BatteryTempLE = true,
            MaxBatteryCharge = true
        },
        new DeviceVersion()
        {
            Firmware = 0x1090,
            BoardID = 0x5,
            PDCS = 0 /* 0x2F */,
            BatteryTempLE = true,
            MaxBatteryCharge = true
        },
        new DeviceVersion()
        {
            Firmware = 0x1100,
            BoardID = 0x5,
            PDCS = 0 /* 0x2F */,
            BatteryTempLE = true,
            MaxBatteryCharge = true
        },
    };
}
