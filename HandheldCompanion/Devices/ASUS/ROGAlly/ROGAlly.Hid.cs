using HandheldCompanion.Devices.ASUS;
using HandheldCompanion.Inputs;
using HandheldCompanion.Misc;
using HidLibrary;
using Nefarius.Utilities.DeviceManagement.PnP;
using System;
using System.Collections.Generic;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    public override bool IsOpen => hidDevices.ContainsKey(INPUT_HID_ID) && hidDevices[INPUT_HID_ID].IsOpen && base.IsOpen;

    protected override void Device_Removed()
    {
        // stop further reads
        IsReading = false;
        // Release custom buttons so none remain logically pressed after disconnect.
        KeyRelease(ButtonFlags.OEM1); // Command center
        KeyRelease(ButtonFlags.OEM2); // Armory Crate
        KeyRelease(ButtonFlags.OEM3); // M1
        KeyRelease(ButtonFlags.OEM4); // M2
        KeyRelease(ButtonFlags.OEM5); // Library
        try
        {
            DisposeHidDevices();
        }
        catch
        {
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
            if (!device.IsOpen)
                return;
            // fire‐and‐forget the read loop
            IsReading = true;
            _ = ReadLoopAsync(device);
            // force M1/M2 to send F17 and F18
            ConfigureController(true);
        }
    }

    public override void Close()
    {
        // close Asus ACPI
        AsusACPI.Close();
        // restore default M1/M2 behavior
        ConfigureController(false);
        // stop further reads
        IsReading = false;
        // Release custom buttons so none remain logically pressed after disconnect.
        KeyRelease(ButtonFlags.OEM1); // Command center
        KeyRelease(ButtonFlags.OEM2); // Armory Crate
        KeyRelease(ButtonFlags.OEM3); // M1
        KeyRelease(ButtonFlags.OEM4); // M2
        KeyRelease(ButtonFlags.OEM5); // Library
        // close devices
        try
        {
            DisposeHidDevices();
        }
        catch
        {
        }

        base.Close();
    }

    public override bool IsReady()
    {
        // Early return if device is already bound and connected
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? boundDevice))
        {
            if (boundDevice.IsConnected /* && boundDevice.IsOpen */)
                return true;
        }

        IEnumerable<HidDevice> devices = GetHidDevices(vendorId, productIds, 64);
        foreach (HidDevice device in devices)
        {
            if (!device.IsConnected)
                continue;
            if (device.ReadFeatureData(out byte[] data, INPUT_HID_ID))
                hidDevices[INPUT_HID_ID] = device;
            else if (device.ReadFeatureData(out data, AURA_HID_ID))
                hidDevices[AURA_HID_ID] = device;
        }

        try
        {
            if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? hidDevice))
            {
                try
                {
                    PnPDevice? pnpDevice = PnPDevice.GetDeviceByInterfaceId(hidDevice.DevicePath);
                    string? device_parent = pnpDevice?.GetProperty<string>(DevicePropertyKey.Device_Parent);
                    if (!string.IsNullOrEmpty(device_parent))
                    {
                        PnPDevice? pnpParent = PnPDevice.GetDeviceByInstanceId(device_parent);
                        Guid? parent_guid = pnpParent?.GetProperty<Guid>(DevicePropertyKey.Device_ClassGuid);
                        string? parent_instanceId = pnpParent?.GetProperty<string>(DevicePropertyKey.Device_InstanceId);
                        if (parent_guid is not null && !string.IsNullOrEmpty(parent_instanceId))
                            return DeviceHelper.IsDeviceAvailable((Guid)parent_guid, parent_instanceId);
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return false;
    }
}
