using HandheldCompanion.Managers;
using HidLibrary;
using static HandheldCompanion.Devices.Lenovo.SapientiaUsb;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet
{
    private void InitializeController(HidDevice device)
    {
        foreach (byte[] cmd in ControllerFactoryReset())
            WriteReport(device, cmd);
        // enable left gyro
        foreach (byte[] cmd in EnableControllerGyro(LeftJoyconIndex))
            WriteReport(device, cmd);
        // enable right gyro
        foreach (byte[] cmd in EnableControllerGyro(RightJoyconIndex))
            WriteReport(device, cmd);
    }

    private void ApplySteamOSMode(HidDevice device)
    {
        // disable windows-specific keyboard commands
        WriteReport(device, SetSteamOSMode(true));
    }

    public GamepadMode ControllerMode => (GamepadMode)(ManagerFactory.settingsManager.GetInt("LegionControllerMode") + 1);

    public bool ApplyGamepadMode(GamepadMode mode)
    {
        if (mode != GamepadMode.XInput && mode != GamepadMode.DInput)
            return false;
        if (!hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
            return false;
        return WriteReport(device, GamepadModePacket(mode));
    }

    public bool SetPhysicalXInputEnabled(bool enabled)
    {
        if (!hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
            return false;
        byte value = enabled ? (byte)0x01 : (byte)0x02;
        bool result = true;
        lock (HidWriteLock)
        {
            result &= WriteReport(device, PhysicalXInputPacket(0x00, value));
            result &= WriteReport(device, PhysicalXInputPacket(LeftJoyconIndex, value));
            result &= WriteReport(device, PhysicalXInputPacket(RightJoyconIndex, value));
        }

        return result;
    }

    public override void SetPassthrough(bool enabled)
    {
#if USE_SAPIENTIAUSB
        SetTouchPadStatus(enabled ? 0 : 1);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            lock (HidWriteLock)
                WriteReport(device, TouchpadPacket(enabled));
        }

#endif
        base.SetPassthrough(enabled);
    }
}
