using HidLibrary;
using System;
using System.Collections.Generic;

namespace HandheldCompanion.Devices.Zotac;
public partial class GamingZone
{
    protected override void Device_Removed()
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            try
            {
                device.Dispose();
            }
            catch
            {
            }
        }
    }

    protected override async void Device_Inserted(bool reScan = false)
    {
        // if you still want to automatically re-attach:
        if (reScan)
            await WaitUntilReady();
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            device.OpenDevice();
            ConfigureController(device);
        }
    }

    public override bool IsReady()
    {
        // Early return if device is already bound and connected
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? boundDevice))
        {
            if (boundDevice.IsConnected /* && boundDevice.IsOpen */)
                return true;
        }

        IEnumerable<HidDevice> devices = GetHidDevices(vendorId, productIds, 0);
        foreach (HidDevice device in devices)
        {
            if (!device.IsConnected)
                continue;
            // mi_03
            if (device.Capabilities.InputReportByteLength != 65 || device.Capabilities.OutputReportByteLength != 65)
                continue;
            hidDevices[INPUT_HID_ID] = device;
            return true;
        }

        return false;
    }
}
