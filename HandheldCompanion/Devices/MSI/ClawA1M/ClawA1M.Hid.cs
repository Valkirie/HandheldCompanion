using HandheldCompanion.Inputs;
using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using HidLibrary;
using System;
using System.Collections.Generic;
using System.IO;
using System.Management;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    protected string WmiScope { get; set; } = "root\\WMI";
    protected string WmiPath { get; set; } = "MSI_ACPI.InstanceName='ACPI\\PNP0C14\\0_0'";

    private const string WmiAcpiRegKey = @"SYSTEM\CurrentControlSet\Services\WmiAcpi";
    private const string WmiAcpiRegValue = "MofImagePath";
    protected int WmiMajorVersion;
    protected int WmiMinorVersion;
    protected bool isNew_EC => WmiMajorVersion > 1;

    private bool ClawOpen = false;
    public override bool IsOpen => DeviceOpen && ClawOpen;

    public override bool Open()
    {
        bool success = base.Open();
        if (!success)
            return false;
        if (hidDevices.TryGetValue(INPUT_HID_ID, out var xinputDevice))
        {
            // update firmware
            Firmware = xinputDevice.Attributes.Version;
            LogManager.LogInformation("Device Firmware: {0:X4}, {1}", Firmware, IsSupported ? "Supported" : "Unsupported");
        }

        SetShiftMode(ShiftModeCalcType.Deactive);
        // make sure M1/M2 are recognized as buttons
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            InitializeController(device);
        }

        // set flag
        ClawOpen = true;
        // prepare WMI
        GetWMI();
        // unlock TDP
        set_long_limit(35);
        set_short_limit(35);
        // start WMI event monitor
        StartWatching();
        return true;
    }

    public override void Close()
    {
        SetFanFullSpeed(false);
        // stop WMI event monitor
        StopWatching();
        // configure controller to XInput
        SwitchMode(GamepadMode.XInput);
        // Release custom buttons so none remain logically pressed after disconnect.
        KeyRelease(ButtonFlags.OEM1); // M1
        KeyRelease(ButtonFlags.OEM2); // M2
        // close devices
        try
        {
            DisposeHidDevices();
        }
        catch
        {
        }

        // set flag
        ClawOpen = false;
        base.Close();
    }

    protected void GetWMI()
    {
        byte iDataBlockIndex = 1;
        byte[] dataWMI = WMI.Get(WmiScope, WmiPath, "Get_WMI", iDataBlockIndex, 32, out bool readWMI);
        if (dataWMI.Length > 2 && dataWMI[1] >= 2)
        {
            this.WmiMajorVersion = dataWMI[1];
            this.WmiMinorVersion = dataWMI[2];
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

        // Search for supported HidDevice
        IEnumerable<HidDevice> devices = GetHidDevices(vendorId, productIds, 0);
        foreach (HidDevice device in devices)
        {
            if (!device.IsConnected)
                continue;
            if (!hidFilters.TryGetValue(device.Attributes.ProductId, out HidFilter hidFilter))
                continue;
            if (device.Capabilities.UsagePage != hidFilter.UsagePage || device.Capabilities.Usage != hidFilter.Usage)
                continue;
            // update device
            hidDevices[INPUT_HID_ID] = device;
            return true;
        }

        return false;
    }

    private static string GetMsiApCfgTargetPath()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return Path.Combine(win, "SysWOW64", "msiapcfg.dll");
    }

    private static bool CheckAndDeployWmiAcpi()
    {
        try
        {
            string target = GetMsiApCfgTargetPath();
            if (File.Exists(target))
                return true;
            var uri = new Uri("pack://application:,,,/Resources/msiapcfg.dll", UriKind.Absolute);
            using var s = System.Windows.Application.GetResourceStream(uri).Stream;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            byte[] payload = ms.ToArray();
            if (payload is null || payload.Length == 0)
            {
                LogManager.LogWarning("msiapcfg.dll resource not found.");
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, payload);
            LogManager.LogInformation("Deployed {0}", target);
            return true;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Failed to deploy msiapcfg.dll: {0}", ex.Message);
            return false;
        }
    }

    private static bool CheckAndFixRegistry()
    {
        try
        {
            // Ensure the key exists
            RegistryUtils.CreateKey(WmiAcpiRegKey); // returns true/false, safe to ignore
            string want = GetMsiApCfgTargetPath();
            // Check current value
            var current = RegistryUtils.GetString(WmiAcpiRegKey, WmiAcpiRegValue);
            if (!string.Equals(current, want, StringComparison.OrdinalIgnoreCase))
            {
                RegistryUtils.SetValue(WmiAcpiRegKey, WmiAcpiRegValue, want);
                LogManager.LogInformation(@"Set {0}\{1} = {2}", WmiAcpiRegKey, WmiAcpiRegValue, want);
            }

            return true;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Failed to ensure WmiAcpi registry: {0}", ex.Message);
            return false;
        }
    }

    private static bool MsiEventClassExists()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new WqlObjectQuery("SELECT * FROM meta_class WHERE __class = 'MSI_Event'"));
            using var results = searcher.Get();
            return results != null && results.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool RestartAcpiPnpDevice()
    {
        try
        {
            // Find ACPI\PNP0C14* instances
            var scope = new ManagementScope(@"\\.\root\CIMV2");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'ACPI\\\\PNP0C14%'"));
            foreach (ManagementObject mo in searcher.Get())
            {
                string? id = mo["PNPDeviceID"] as string;
                if (string.IsNullOrWhiteSpace(id))
                    continue;
                // Prefer a dedicated Restart if you add it; otherwise Disable->Enable
                if (PnPUtil.RestartDevice(id))
                {
                    LogManager.LogInformation("Restarted device: {0}", id);
                    return true;
                }
            }

            LogManager.LogWarning("No ACPI\\PNP0C14 instance found.");
            return false;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Failed to restart ACPI\\PNP0C14: {0}", ex.Message);
            return false;
        }
    }

    protected override void Device_Removed()
    {
        // Release custom buttons so none remain logically pressed after disconnect.
        KeyRelease(ButtonFlags.OEM1); // M1
        KeyRelease(ButtonFlags.OEM2); // M2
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
        // listen for events
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            device.OpenDevice();
            ApplyM12Configuration();
            SwitchMode(gamepadMode);
        }
    }

    protected int Firmware;
}
