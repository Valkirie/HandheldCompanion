using HandheldCompanion.Shared;
using System;
using System.Buffers.Binary;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas8
{
    // Retain lighting RAM so an update never replaces unrelated profile bytes.
    private byte[]? lighting;
    private int ledBrightness = 100;
    private bool ledEnabled = true;
    private Color leftColor = Colors.White;
    private Color rightColor = Colors.White;
    private byte ledEffect = 1;
    private int ledSpeed = 100;
    protected virtual bool SupportsSecondLedColor => true;

    protected virtual void WriteLightingOutput(byte[] value)
    {
    }

    private byte[] ReadLighting()
    {
        // Snapshot all animations before editing any bytes in the selected animation.
        byte[] retained = new byte[LightingLength];
        const int maximumChunkLength = 55;
        for (int offset = 0; offset < retained.Length; offset += maximumChunkLength)
        {
            int address = LightingOffset + offset;
            int count = Math.Min(maximumChunkLength, retained.Length - offset);
            byte[] request = LightingPacket(ControllerCommand.ReadProfile, address, count);
            byte[] reply = ExchangeController(request, response =>
            {
                ControllerCommand command = (ControllerCommand)response[4];
                byte status = response[5];
                byte returnedCount = response[8];
                ushort returnedAddress = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(6, 2));
                return command == ControllerCommand.ReadProfileAck && status == 1 && returnedCount == count && returnedAddress == address;
            });
            reply.AsSpan(9, count).CopyTo(retained.AsSpan(offset));
        }

        AnimationOffset(retained);
        return retained;
    }

    private bool ApplyLighting(bool updateColor = false)
    {
        if (closing || !DeviceOpen || configuredController is null || !configuredController.IsConnected)
            return false;
        try
        {
            lighting ??= ReadLighting();
            int brightness = 0;
            if (ledEnabled)
                brightness = ledBrightness;
            byte[] changed;
            if (updateColor)
            {
                changed = EditLighting(lighting, brightness, ledEffect, ledSpeed, leftColor.R, leftColor.G, leftColor.B, rightColor.R, rightColor.G, rightColor.B);
            }
            else
            {
                // Off/brightness must not replace the current colors or effect.
                changed = EditLightingBrightness(lighting, brightness);
            }

            // Write only the changed RAM range; never issue the ROM-save command.
            int first = 0;
            int end = changed.Length;
            while (first < end && changed[first] == lighting[first])
            {
                first++;
            }

            while (end > first && changed[end - 1] == lighting[end - 1])
            {
                end--;
            }

            for (int offset = first; offset < end; offset += 55)
            {
                int count = Math.Min(55, end - offset);
                byte[] request = LightingWritePacket(changed, offset, count);
                RequireWrite(request);
            }

            WriteLightingOutput(changed);
            lighting = changed;
            return true;
        }
        catch (Exception ex)
        {
            lighting = null;
            LogManager.LogWarning("Atlas lighting write failed; retained bytes invalidated: {0}", ex.Message);
            return false;
        }
    }

    public override bool SetLedStatus(bool status)
    {
        lock (HidWriteLock)
        {
            ledEnabled = status;
            return ApplyLighting();
        }
    }

    public override bool SetLedBrightness(int brightness)
    {
        if (brightness is < 0 or > 100)
            return false;
        lock (HidWriteLock)
        {
            ledBrightness = brightness;
            return ApplyLighting();
        }
    }

    public override bool SetLedColor(Color mainColor, Color secondaryColor, LEDLevel level, int speed = 100)
    {
        if (level is not (LEDLevel.SolidColor or LEDLevel.Breathing or LEDLevel.Ambilight) || speed is < 0 or > 100)
            return false;
        lock (HidWriteLock)
        {
            leftColor = mainColor;
            rightColor = secondaryColor;
            if (level == LEDLevel.Breathing)
                ledEffect = 2;
            else
                ledEffect = 1;
            ledSpeed = speed;
            return ApplyLighting(true);
        }
    }
}
