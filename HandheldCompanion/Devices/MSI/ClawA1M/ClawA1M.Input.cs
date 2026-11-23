using HandheldCompanion.Inputs;
using HandheldCompanion.Shared;
using System;
using System.Collections.Generic;
using System.Management;
using System.Threading.Tasks;

namespace HandheldCompanion.Devices;
public partial class ClawA1M
{
    protected enum WMIEventCode
    {
        LaunchMcxMainUI = 41, // 0x00000029
        LaunchMcxOSD = 88, // 0x00000058
    }

    protected readonly Dictionary<WMIEventCode, ButtonFlags> keyMapping = new()
    {
        {
            0,
            ButtonFlags.None
        },
        {
            WMIEventCode.LaunchMcxMainUI,
            ButtonFlags.OEM1
        },
        {
            WMIEventCode.LaunchMcxOSD,
            ButtonFlags.OEM2
        },
    };
    private ManagementEventWatcher? specialKeyWatcher;
    protected async void StartWatching()
    {
        try
        {
            // Ensure DLL is present
            CheckAndDeployWmiAcpi();
            // Ensure registry points WmiAcpi to the DLL
            CheckAndFixRegistry();
            // Ensure MSI_Event exists; if not, restart ACPI\PNP0C14 and wait a bit
            if (!MsiEventClassExists())
            {
                RestartAcpiPnpDevice();
                // small wait-loop
                Task timeout = Task.Delay(TimeSpan.FromSeconds(5));
                while (!timeout.IsCompleted && !MsiEventClassExists())
                    await Task.Delay(250).ConfigureAwait(false);
            }

            // Start watcher if available
            if (!MsiEventClassExists())
            {
                LogManager.LogWarning("Failed to hook into MSI_Event");
                return;
            }

            ManagementScope scope = new ManagementScope("\\\\.\\root\\WMI");
            specialKeyWatcher = new ManagementEventWatcher(scope, new WqlEventQuery("SELECT * FROM MSI_Event"));
            specialKeyWatcher.EventArrived += onWMIEvent;
            specialKeyWatcher.Start();
        }
        catch (Exception ex)
        {
            LogManager.LogError("Exception configuring MSI_Event monitor: {0}", ex.Message);
        }
    }

    protected void StopWatching()
    {
        try
        {
            if (specialKeyWatcher is not null)
            {
                specialKeyWatcher.EventArrived -= onWMIEvent;
                specialKeyWatcher.Stop();
                specialKeyWatcher.Dispose();
                specialKeyWatcher = null;
            }
        }
        catch (Exception ex)
        {
            LogManager.LogError("Exception unconfiguring MSI_Event monitor: {0}", ex.Message);
        }
    }

    private void onWMIEvent(object sender, EventArrivedEventArgs e)
    {
        int WMIEvent = Convert.ToInt32(e.NewEvent.Properties["MSIEvt"].Value);
        WMIEventCode key = (WMIEventCode)(WMIEvent & byte.MaxValue);
        // LogManager.LogDebug("Received MSI WMI Event Code {0}", (int)key);
        if (!keyMapping.ContainsKey(key))
            return;
        // get button
        ButtonFlags button = keyMapping[key];
        switch (key)
        {
            default:
            case WMIEventCode.LaunchMcxMainUI: // MSI Claw: Click
            case WMIEventCode.LaunchMcxOSD: // Quick Settings: Click
                KeyPressAndRelease(button, KeyPressDelay);
                break;
        }
    }

    public override string GetGlyph(ButtonFlags button)
    {
        switch (button)
        {
            case ButtonFlags.OEM1:
                return "\uE010";
            case ButtonFlags.OEM2:
                return "\uE011";
            case ButtonFlags.OEM3:
                return "\u2212";
            case ButtonFlags.OEM4:
                return "\u2213";
        }

        return defaultGlyph;
    }
}
