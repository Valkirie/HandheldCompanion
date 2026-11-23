using HandheldCompanion.Inputs;
using HandheldCompanion.Shared;
using HidLibrary;
using System;
using System.Collections.Generic;
using Task = System.Threading.Tasks.Task;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    private async Task ReadLoopAsync(HidDevice device)
    {
        try
        {
            while (IsReading)
            {
                HidReport report = await device.ReadReportAsync().ConfigureAwait(false);
                HandleReport(report, device);
            }
        }
        catch (Exception ex)
        {
            LogManager.LogError("ROGAlly HID read loop stopped: {0}", ex.Message);
            Device_Removed();
        }
    }

    private readonly Dictionary<byte, ButtonFlags> keyMapping = new()
    {
        {
            0,
            ButtonFlags.None
        },
        {
            166,
            ButtonFlags.OEM1
        },
        {
            147,
            ButtonFlags.OEM5
        }, // XBOX Rog Ally
        {
            56,
            ButtonFlags.OEM2
        },
        {
            0xA0,
            ButtonFlags.OEM2
        }, // X20 screenshot: Click
        {
            0xA4,
            ButtonFlags.OEM2
        }, // X20 screenshot: Hold
        {
            165,
            ButtonFlags.OEM3
        },
        {
            167,
            ButtonFlags.OEM4
        },
        {
            168,
            ButtonFlags.OEM4
        },
    };
    private void HandleReport(HidReport report, HidDevice device)
    {
        lock (this.updateLock)
        {
            byte key = report.Data[0];
            HandleEvent(key);
        }
    }

    private void HandleEvent(byte key)
    {
        if (!keyMapping.ContainsKey(key))
            return;
        // get button
        ButtonFlags button = keyMapping[key];
        switch (key)
        {
            case 167: // Armory crate: Hold
                KeyPress(button);
                break;
            case 168: // Armory crate: Hold, released
                KeyRelease(button);
                break;
            case 56: // Armory crate: Click
            case 166: // Command center: Click
            case 147: // Library: Click
            case 0xA0: // X20 screenshot: Click
            case 0xA4: // X20 screenshot: Hold notification, not a key-down/up pair
                KeyPressAndRelease(button, KeyPressDelay);
                break;
        }
    }

    public override string GetGlyph(ButtonFlags button)
    {
        switch (button)
        {
            case ButtonFlags.OEM1:
                return "\uE006";
            case ButtonFlags.OEM2:
                return "\uE005";
            case ButtonFlags.OEM5:
                return "\uE8F1";
            case ButtonFlags.OEM3:
                return "\u2212";
            case ButtonFlags.OEM4:
                return "\u2213";
        }

        return base.GetGlyph(button);
    }

    public override string GetFontFamily(ButtonFlags button)
    {
        switch (button)
        {
            case ButtonFlags.OEM5: // Library
                return "Segoe Fluent Icons";
        }

        return base.GetFontFamily(button);
    }
}
