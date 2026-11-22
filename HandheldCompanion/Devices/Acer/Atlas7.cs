using HandheldCompanion.Shared;
using HidLibrary;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Acer;

/// <summary>HC device support for the Acer Predator Atlas 7 (PA07-I51).</summary>
/// <remarks>
/// Model differences from LibHandheld bf88601bfefac11a4ac0a524aec7f8fb9244cffb,
/// MIT notice retained in Devices/Acer/LICENSE. See docs/acer-atlas8.md for evidence limits.
/// </remarks>
public partial class Atlas7 : Atlas8
{
    private HidDevice? configuredRings;
    private int ringMaxSpeed;

    protected override int MinimumPowerWatts => 10;
    protected override byte ManualProfileId => 5;
    protected override bool SupportsSecondLedColor => false;
    protected override bool IsControllerModeSupported(byte mode) => mode == 1;

    // The PA07-I51 behavior setter stalls all cores for ~101 ms. Firmware fans avoid periodic SMI re-arms.
    protected override bool SupportsSoftwareFans => false;

    public Atlas7()
    {
        ProductModel = "Acer Predator Atlas 7";
        ProductIllustration = "device_acer_atlas7";

        productIds = [Atlas7ProductId];

        hidFilters.Remove(DInputCommandHidId);
        hidFilters[RingHidId] = new HidFilter(unchecked((short)0xFF5A), 1);

        cTDP = new double[] { MinimumPowerWatts, 40 };

        Capabilities &= ~DeviceCapabilities.FanControl;
        Capabilities &= ~DeviceCapabilities.DynamicLightingSecondLEDColor;
        // Upstream copied the Atlas 8 matrices; PA07-I51 axes have not been individually confirmed.
        Capabilities &= ~DeviceCapabilities.InternalSensor;
    }

    protected override byte? StockModeForLimits(int sustained, int boost)
    {
        // Read stock ceilings from this firmware, not from the other model or nominal CPU limits.
        (byte Mode, int Sustained, int Boost)[] profiles = new (byte, int, int)[3];
        byte[] expectedProfileIds = [4, 0, 2];
        for (byte mode = 0; mode < profiles.Length; mode++)
        {
            byte[] request = EcPacket(EcCommand.PowerProfile, 2, mode);
            byte[] profile = ExchangeEc(request);
            byte profileId = profile[5];
            if (profileId != expectedProfileIds[mode])
                throw new IOException("Atlas 7 stock power profile identifier mismatch.");

            int sustainedLimit = BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(6, 2));
            int boostLimit = BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(10, 2));
            if (sustainedLimit <= 0 || boostLimit < sustainedLimit || boostLimit > 200)
                throw new IOException("Invalid Atlas 7 stock power limits.");
            profiles[mode] = (mode, sustainedLimit, boostLimit);
        }

        return SelectStockMode(sustained, boost, profiles);
    }

    protected override void WriteLightingOutput(byte[] value)
    {
        if (!hidDevices.TryGetValue(RingHidId, out HidDevice? ring) || !ring.IsConnected)
            throw new IOException("Atlas 7 ring lighting HID is unavailable.");

        if (!ReferenceEquals(ring, configuredRings))
        {
            configuredRings = null;
            ring.OpenDevice();
            if (!ring.ReadFeatureData(out byte[] targets, 0xA1) || !IsRingTargetList(targets))
                throw new IOException("Unsupported Atlas 7 ring lighting targets.");

            byte[] select = new byte[11];
            select[0] = 0xA2;
            select[1] = 0x45;
            if (!WriteFeatureReport(ring, select))
                throw new IOException("Atlas 7 ring target selection failed; not retried.");
            Thread.Sleep(20);

            if (!ring.ReadFeatureData(out byte[] capability, 0xA3))
                throw new IOException("Atlas 7 ring lighting capabilities are unavailable.");
            ringMaxSpeed = RingMaximumSpeed(capability);
            configuredRings = ring;
        }

        byte[] outputPacket = RingPacket(value, ringMaxSpeed);
        if (!WriteFeatureReport(ring, outputPacket))
            throw new IOException("Atlas 7 ring lighting write failed; effect unknown, not retried.");
        Thread.Sleep(20);
    }

    public override bool SetLedColor(Color mainColor, Color secondaryColor, LEDLevel level, int speed = 100)
    {
        // Atlas 7 exposes one whole-ring color, not two independent zones.
        return base.SetLedColor(mainColor, mainColor, level, speed);
    }

    public override void Close()
    {
        base.Close();
        configuredRings = null;
    }
}
