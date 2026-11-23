using HandheldCompanion.Shared;
using HidLibrary;
using System.Threading;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    private void InitializeController(HidDevice device)
    {
        Thread.Sleep(300);
        WriteReport(device, GetM12(true, gamepadMode == GamepadMode.XInput, FirmwareDevice), 64);
        Thread.Sleep(500);
        WriteReport(device, GetM12(false, gamepadMode == GamepadMode.XInput, FirmwareDevice), 64);
        Thread.Sleep(500);
        SyncToROM();
        Thread.Sleep(500);
        SwitchMode(gamepadMode);
        Thread.Sleep(2000);
    }

    protected GamepadMode gamepadMode = GamepadMode.MSI;
    private void ApplyM12Configuration()
    {
        if (!hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
            return;
        Thread.Sleep(300);
        WriteReport(device, GetM12(true, gamepadMode == GamepadMode.XInput, FirmwareDevice), 64);
        Thread.Sleep(500);
        WriteReport(device, GetM12(false, gamepadMode == GamepadMode.XInput, FirmwareDevice), 64);
        Thread.Sleep(500);
        SyncToROM();
        Thread.Sleep(500);
    }

    protected bool SetMotionStatus(bool enabled)
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            byte[] msg = MotionPacket(enabled);
            bool written;
            written = WriteReport(device, msg, 64);
            if (written)
            {
                LogManager.LogInformation("Successfully SetMotionStatus to {0}", enabled);
                return true;
            }
            else
            {
                LogManager.LogWarning("Failed to SetMotionStatus to {0}", enabled);
                return false;
            }
        }

        return false;
    }

    protected bool SwitchMode(GamepadMode gamepadMode)
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            byte[] msg = ModePacket(gamepadMode);
            bool written;
            written = WriteReport(device, msg, 64);
            if (written)
            {
                LogManager.LogInformation("Successfully switched controller mode to {0}", gamepadMode);
                return true;
            }
            else
            {
                LogManager.LogWarning("Failed to switch controller mode to {0}", gamepadMode);
                return false;
            }
        }

        return false;
    }

    public bool SwitchToXInput()
    {
        return SwitchMode(GamepadMode.XInput);
    }

    public bool SwitchToDirectInput()
    {
        return SwitchMode(GamepadMode.DirectInput);
    }

    public bool SwitchToDesktop()
    {
        return SwitchMode(GamepadMode.Desktop);
    }

    protected bool SyncToROM()
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            byte[] msg = SyncToRomPacket();
            bool written;
            written = WriteReport(device, msg, 64);
            if (written)
            {
                LogManager.LogInformation("Successfully synced to ROM");
                return true;
            }
            else
            {
                LogManager.LogWarning("Failed to sync to ROM");
                return false;
            }
        }

        return false;
    }
}
