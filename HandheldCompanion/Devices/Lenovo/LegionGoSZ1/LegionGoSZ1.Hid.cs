using HidLibrary;
using System.Collections.Generic;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoSZ1
{
    public override bool IsReady()
    {
        // Early return if device is already bound and connected
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? boundDevice))
        {
            if (boundDevice.IsConnected /* && boundDevice.IsOpen*/)
                return true;
        }

        IEnumerable<HidDevice> devices = GetHidDevices(vendorId, productIds, 0);
        foreach (HidDevice device in devices)
        {
            if (!device.IsConnected)
                continue;
            if (!hidFilters.TryGetValue(device.Attributes.ProductId, out HidFilter hidFilter))
                continue;
            if (device.Capabilities.InputReportByteLength != 65 || device.Capabilities.OutputReportByteLength != 65)
                continue;
            hidDevices[INPUT_HID_ID] = device;
            return true;
        }

        return false;
    }

    protected override async void Device_Inserted(bool reScan = false)
    {
        if (reScan)
            await WaitUntilReady();
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            device.OpenDevice();
            // Send controller init packet sequence
            lock (HidWriteLock)
            {
                InitializeController(device);
                InitializeLighting(device);
            }
        }

        base.Device_Inserted(reScan);
        InitializeNativeLighting();
    }
}
