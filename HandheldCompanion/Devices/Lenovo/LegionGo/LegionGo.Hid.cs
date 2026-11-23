using HandheldCompanion.Inputs;
using HidLibrary;
using System.Collections.Generic;
using static HandheldCompanion.Devices.Lenovo.SapientiaUsb;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGo
{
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
            if (!hidFilters.TryGetValue(device.Attributes.ProductId, out HidFilter hidFilter))
                continue;
            if (device.Capabilities.UsagePage != hidFilter.UsagePage || device.Capabilities.Usage != hidFilter.Usage)
                continue;
            hidDevices[INPUT_HID_ID] = device;
            return true;
        }

        return false;
    }

    public override bool Open()
    {
        // initialize SapientiaUsb
        Init();
        return base.Open();
    }

    public override void Close()
    {
        // close devices
        try
        {
            DisposeHidDevices();
        }
        catch
        {
        }

        // Reset the fan speed to default before device shutdown/restart
        SetFanFullSpeed(false);
        // restore default touchpad behavior
        SetPassthrough(false);
        // unload SapientiaUsb
        FreeSapientiaUsb();
        base.Close();
    }

    protected override async void Device_Inserted(bool reScan = false)
    {
        // initialize SapientiaUsb
        Init();
    }

    protected override void Device_Removed()
    {
        // Release custom buttons so none remain logically pressed after disconnect.
        KeyRelease(ButtonFlags.OEM1); // LegionR
        KeyRelease(ButtonFlags.OEM2); // LegionL
        try
        {
            DisposeHidDevices();
        }
        catch
        {
        }

        // unload SapientiaUsb
        FreeSapientiaUsb();
    }
}
