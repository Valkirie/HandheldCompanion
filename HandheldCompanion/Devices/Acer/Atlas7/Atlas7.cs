using System;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas7 : Atlas8
{
    public Atlas7()
    {
        ProductModel = "Acer Predator Atlas 7";
        ProductIllustration = "device_acer_atlas7";
        productIds = [Atlas7ProductId];
        hidFilters.Remove(DInputCommandHidId);
        hidFilters[RingHidId] = new HidFilter(unchecked((short)0xFF5A), 1);
        cTDP = new double[]
        {
            MinimumPowerWatts,
            40
        };
        Capabilities &= ~DeviceCapabilities.FanControl;
        Capabilities &= ~DeviceCapabilities.DynamicLightingSecondLEDColor;
        // Upstream copied the Atlas 8 matrices; PA07-I51 axes have not been individually confirmed.
        Capabilities &= ~DeviceCapabilities.InternalSensor;
    }

    public override void Close()
    {
        base.Close();
        configuredRings = null;
    }
}
