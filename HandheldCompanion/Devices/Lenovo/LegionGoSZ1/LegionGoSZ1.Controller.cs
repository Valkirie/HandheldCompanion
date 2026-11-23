using HidLibrary;
using static HandheldCompanion.Devices.Lenovo.SapientiaUsb;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoSZ1
{
    private void InitializeController(HidDevice device)
    {
        foreach (byte[] cmd in ControllerFactoryReset())
            WriteReport(device, cmd);
    }

    public override void SetPassthrough(bool enabled)
    {
#if USE_SAPIENTIAUSB
        SetTouchPadStatus(enabled ? 0 : 1);
#else
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            lock (HidWriteLock)
            {
                WriteReport(device, TouchpadPacket(enabled)); // touchpad
                WriteReport(device, TouchpadVibrationPacket(enabled)); // touchpad vibration
            }
        }

#endif
        base.SetPassthrough(enabled);
    }
}
