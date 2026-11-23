using HidLibrary;
using System;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone
{
    private void ConfigureController(HidDevice device)
    {
        // device.Write(RestoreProfileSet());
        lock (HidWriteLock)
        {
            WriteReport(device, RemapM1_CtrlWinF11());
            WriteReport(device, RemapM2_CtrlWinF12());
        }
    }

    public bool CycleController()
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
            lock (HidWriteLock)
                return WriteReport(device, RestoreProfileSet());
        return false;
    }
}
