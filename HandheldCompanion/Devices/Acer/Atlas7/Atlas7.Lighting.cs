using HidLibrary;
using System;
using System.IO;
using System.Threading;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas7
{
    private HidDevice? configuredRings;
    private int ringMaxSpeed;
    protected override bool SupportsSecondLedColor => false;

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
            byte[] select = RingTargetPacket();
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
}
