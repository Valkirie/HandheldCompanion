using HandheldCompanion.Devices.Acer;
using SharpDX.XInput;
using System;

namespace HandheldCompanion.Controllers.Acer;

public sealed class AtlasController(PnPDetails details, Atlas8 device) : XInputController(details)
{
    private int generation = -1;
    private int heldPacket;
    private bool substituting;
    private Gamepad retained;

    protected override Gamepad TransformGamepad(int packetNumber, Gamepad gamepad)
    {
        Atlas8.CombinationInput input = device.GetCombinationInput();
        if (generation != input.Generation)
        {
            generation = input.Generation;
            substituting = false;
        }

        if (input.Held)
        {
            heldPacket = packetNumber;
            retained = gamepad;
            // 9A slots are current held keys, not bits to latch onto the frozen XInput buttons.
            retained.Buttons = (GamepadButtonFlags)input.Buttons;
            if (input.Analog is Atlas8.CombinationAnalog analog)
            {
                retained.LeftThumbX = analog.LeftX;
                retained.LeftThumbY = analog.LeftY;
                retained.RightThumbX = analog.RightX;
                retained.RightThumbY = analog.RightY;
                retained.LeftTrigger = analog.LeftTrigger;
                retained.RightTrigger = analog.RightTrigger;
            }

            substituting = true;
            return retained;
        }

        if (substituting)
        {
            // ponytail: Retain axes for at most 100 ms after release; a new XInput packet ends the handover sooner.
            // A firmware-specific acknowledgement would replace this bounded handover if one becomes available.
            const int handoverTimeoutMilliseconds = 100;
            bool nativePacketUnchanged = packetNumber == heldPacket;
            bool hasReleaseTimestamp = input.ReleasedAt != 0;
            if (nativePacketUnchanged && hasReleaseTimestamp)
            {
                long elapsedSinceRelease = Environment.TickCount64 - input.ReleasedAt;
                if (elapsedSinceRelease < handoverTimeoutMilliseconds)
                {
                    retained.Buttons = 0;
                    return retained;
                }
            }

            substituting = false;
        }

        return gamepad;
    }
}
