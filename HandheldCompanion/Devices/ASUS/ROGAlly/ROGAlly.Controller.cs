using HidLibrary;

namespace HandheldCompanion.Devices;
public partial class ROGAlly
{
    public bool XBoxController(bool disabled)
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            if (!device.IsConnected)
                return false;
            return WriteFeatureReport(device, XBoxControllerPacket(disabled), 64);
        }

        return false;
    }

    private void ConfigureController(bool Remap)
    {
        if (hidDevices.TryGetValue(INPUT_HID_ID, out HidDevice? device))
        {
            if (!device.IsConnected)
                return;
            lock (HidWriteLock)
            {
                WriteFeatureReport(device, modeGame, 64);
                WriteFeatureReport(device, dPadUpDownDefault, 64);
                WriteFeatureReport(device, dPadLeftRightDefault, 64);
                WriteFeatureReport(device, joySticksDefault, 64);
                WriteFeatureReport(device, shoulderButtonsDefault, 64);
                WriteFeatureReport(device, faceButtonsABDefault, 64);
                WriteFeatureReport(device, faceButtonsXYDefault, 64);
                WriteFeatureReport(device, viewAndMenuDefault, 64);
                WriteFeatureReport(device, (Remap ? M1F18M2F17 : M1M2Default), 64);
                WriteFeatureReport(device, triggersDefault, 64);
                WriteFeatureReport(device, commitReset1of4, 64);
                WriteFeatureReport(device, commitReset2of4, 64);
                WriteFeatureReport(device, commitReset3of4, 64);
                WriteFeatureReport(device, commitReset4of4, 64);
            }
        }
    }
}
