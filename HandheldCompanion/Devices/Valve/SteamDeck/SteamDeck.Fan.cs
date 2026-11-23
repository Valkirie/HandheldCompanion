using System;

namespace HandheldCompanion.Devices;
public partial class SteamDeck
{
    public const ushort MAX_FAN_RPM = 0x1C84;
    private void SetGain(ushort gain)
    {
        if (!IsOpen || !IsSupported)
            return;
        var data = FanGainPacket(gain);
        inpOut?.WriteMemory(GNLO_GNHI, data);
    }

    private void SetRampRate(byte rampRate)
    {
        if (!IsOpen || !IsSupported)
            return;
        var data = FanRampPacket(rampRate);
        inpOut?.WriteMemory(FRPR, data);
    }

    public override void SetFanControl(bool enable, int mode = 0)
    {
        if (!IsOpen || !IsSupported)
            return;
        SetGain(10);
        SetRampRate(enable ? (byte)10 : (byte)20);
        inpOut?.DlPortWritePortUchar(IO6C, enable ? (byte)0xCC : (byte)0xCD);
        // set flag
        hasAppliedSoftwareFanProfile = enable;
    }

    public override void SetFanDuty(double percent)
    {
        if (!IsOpen || !IsSupported)
            return;
        ushort rpm = (ushort)(MAX_FAN_RPM * percent / 100.0d);
        if (rpm > MAX_FAN_RPM)
            rpm = MAX_FAN_RPM;
        byte[] data = FanRpmPacket(rpm);
        inpOut?.WriteMemory(FSLO_FSHI, data);
    }

    public override float ReadFanDuty()
    {
        byte[]? data = inpOut?.ReadMemory(FNRL_FNRH, 2);
        if (data is null)
            return 0.0f;
        return BitConverter.ToUInt16(data);
    }
}
