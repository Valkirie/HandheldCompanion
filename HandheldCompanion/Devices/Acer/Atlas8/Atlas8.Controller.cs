using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using HidLibrary;
using System;
using System.IO;
using System.Threading;
using HandheldCompanion.Controllers;
using HandheldCompanion.Controllers.Acer;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas8
{
    // ponytail: Recovery is in memory; crash recovery needs a persistent firmware-bound journal.
    private byte[]? originalControllerMode;
    private bool controllerChanged;
    protected virtual bool IsControllerModeSupported(byte mode) => mode <= 6;
    private bool ConfigureController()
    {
        if (!hidDevices.TryGetValue(CommandHidId, out HidDevice? command) || !command.IsConnected)
            return true;
        if (ReferenceEquals(command, configuredController))
            return true;
        try
        {
            // The command lane needs reads that time out; see HidStream.
            commandStream?.Dispose();
            commandStream = HidStream.Open(command);
            byte[] modeQuery = ModePacket();
            byte[] mode = ExchangeController(modeQuery, reply => (ControllerCommand)reply[4] == ControllerCommand.ReadModeAck);
            byte gamepadMode = mode[5];
            byte rearKeyMode = mode[6];
            if (!IsControllerModeSupported(gamepadMode) || rearKeyMode > 2)
                throw new IOException("Unsupported Atlas controller mode.");
            // Retain the original modes before enabling native rear-button reports.
            originalControllerMode ??= [gamepadMode, rearKeyMode];
            configuredController = command;
            if (gamepadMode != 1 || rearKeyMode != 1)
            {
                controllerChanged = true;
                byte[] enableRearKeys = ModePacket(1);
                RequireWrite(enableRearKeys);
                Thread.Sleep(20);
                // DInput and XInput use different PIDs; this handle cannot survive the switch.
                if (command.Attributes.ProductId == DInputProductId)
                    return false;
                byte[] confirmationQuery = ModePacket();
                byte[] applied = ExchangeController(confirmationQuery, reply => (ControllerCommand)reply[4] == ControllerCommand.ReadModeAck);
                if (applied[5] != 1 || applied[6] != 1)
                    throw new IOException("Atlas rear-key mode was not confirmed.");
            }

            lighting = ReadLighting();
            WriteLightingOutput(lighting);
            Capabilities |= DeviceCapabilities.DynamicLighting;
            Capabilities |= DeviceCapabilities.DynamicLightingBrightness;
            if (SupportsSecondLedColor)
                Capabilities |= DeviceCapabilities.DynamicLightingSecondLEDColor;
        }
        catch (Exception ex)
        {
            // Without a retained lighting section no edit can preserve the other profile bytes.
            Capabilities &= ~DeviceCapabilities.DynamicLighting;
            Capabilities &= ~DeviceCapabilities.DynamicLightingBrightness;
            Capabilities &= ~DeviceCapabilities.DynamicLightingSecondLEDColor;
            LogManager.LogWarning("Atlas controller initialization: {0}", ex.Message);
        }

        return true;
    }

    private void RestoreController()
    {
        if (!controllerChanged || originalControllerMode is null)
            return;
        if (!hidDevices.TryGetValue(CommandHidId, out HidDevice? command) || !command.IsConnected)
            return;
        try
        {
            RequireWrite(ModePacket(originalControllerMode[0], originalControllerMode[1]));
            controllerChanged = false;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas controller restoration failed: {0}", ex.Message);
        }
    }

    public override XInputController? CreateController(PnPDetails details)
    {
        if (details.isVirtual || details.isExternal || details.VendorID != ControllerVendorId || details.ProductID != productIds[0])
            return null;
        return new AtlasController(details, this);
    }
}
