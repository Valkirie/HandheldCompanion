using HidLibrary;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet
{
    protected override async void Device_Inserted(bool reScan = false)
    {
        // if you still want to automatically re-attach:
        if (reScan)
            await WaitUntilReady();
        // listen for events
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            device.OpenDevice();
            // reset controller to factory default
            lock (HidWriteLock)
            {
                InitializeController(device);
                InitializeLighting(device);
                ApplySteamOSMode(device);
            }
        }

        base.Device_Inserted(reScan);
        InitializeNativeLighting();
    }
}
