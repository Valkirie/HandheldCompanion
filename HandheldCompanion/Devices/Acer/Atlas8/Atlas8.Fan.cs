using HandheldCompanion.Shared;
using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas8
{
    private readonly int? [] originalFanBehaviors = new int? [2];
    private readonly int? [] originalFanSpeeds = new int? [2];
    private bool fansChanged;
    private int fanDuty = -1;
    private readonly Timer fanRearm;
    protected virtual bool SupportsSoftwareFans => true;

    private static ulong GamingCall(string method, ulong value, bool write)
    {
        // Acer getters take uint32; setters take a WMI uint64 encoded as a decimal string.
        object input;
        if (write)
            input = value.ToString(CultureInfo.InvariantCulture);
        else
            input = checked((uint)value);
        ulong? result = WMI.Call<ulong?>("root\\WMI", "SELECT * FROM AcerGamingFunction", method, new() { { "gmInput", input } }, output =>
        {
            if (output["gmOutput"].Value is not object status)
                throw new IOException($"Acer {method} returned no status.");
            return Convert.ToUInt64(status);
        });
        if (result is not ulong reply)
            throw new IOException($"Acer {method} returned no status.");
        // The low byte is status, not part of the fan behavior or duty value.
        if ((reply & 0xFF) != 0)
            throw new IOException($"Acer {method} failed: 0x{reply:X}.");
        if (write)
            Thread.Sleep(30);
        return reply;
    }

    public override void SetFanControl(bool enable, int mode = 0)
    {
        lock (HidWriteLock)
        {
            if (!Capabilities.HasFlag(DeviceCapabilities.FanControl) || closing || !DeviceOpen)
                return;
            try
            {
                if (enable && !fansChanged)
                    CaptureFanSettings();
                if (enable)
                {
                    // Behavior 3 enables manual duty for both SYS fans; the re-arm keeps that duty absolute.
                    fansChanged = true;
                    fanDuty = -1;
                    ulong behaviorRequest = FanBehaviorPacket(3);
                    GamingCall("SetGamingFanBehavior", behaviorRequest, true);
                    hasAppliedSoftwareFanProfile = true;
                    fanRearm.Change(FanRearmInterval, Timeout.Infinite);
                }
                else if (fansChanged)
                {
                    fanRearm.Change(Timeout.Infinite, Timeout.Infinite);
                    RestoreFans();
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas fan control: {0}", ex.Message);
            }
        }
    }

    private void CaptureFanSettings()
    {
        for (int fan = 0; fan < 2; fan++)
        {
            try
            {
                // SYS/SYS2 use selection bits 1/2 and getter behavior fields at bits 10/12.
                ulong behaviorSelector = (ulong)(1 << (fan + 1));
                ulong behavior = GamingCall("GetGamingFanBehavior", behaviorSelector, false);
                int behaviorShift = 10 + fan * 2;
                ulong behaviorField = behavior >> behaviorShift;
                int value = (int)(behaviorField & 3);
                if (value is >= 1 and <= 3)
                    originalFanBehaviors[fan] = value;
                // Only manual behavior has a duty value worth restoring.
                ulong speedSelector = (ulong)(fan + 2);
                ulong speedReply = GamingCall("GetGamingFanSpeed", speedSelector, false);
                ulong speedField = speedReply >> 8;
                int speed = (int)(speedField & 0xFF);
                if (value == 3 && speed <= 100)
                    originalFanSpeeds[fan] = speed;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas fan original unavailable: {0}", ex.Message);
            }
        }
    }

    public override void SetFanDuty(double percent)
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || !hasAppliedSoftwareFanProfile || !double.IsFinite(percent))
                return;
            try
            {
                // Duty occupies bits 8..15; selectors 2 and 3 address the left/right SYS fans.
                // Duty is an absolute share of full speed, about 70 RPM per percent, never below the stall floor.
                double roundedPercent = Math.Round(percent);
                ulong duty = (ulong)Math.Clamp(roundedPercent, MinimumFanDuty, 100);
                // HC calls this on every temperature change; the re-arm already holds an unchanged duty.
                if ((int)duty == fanDuty)
                    return;
                fanDuty = -1;
                ulong dutyField = duty << 8;
                ulong leftFanRequest = dutyField | 2;
                ulong rightFanRequest = dutyField | 3;
                GamingCall("SetGamingFanSpeed", leftFanRequest, true);
                GamingCall("SetGamingFanSpeed", rightFanRequest, true);
                fanDuty = (int)duty;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas fan duty: {0}", ex.Message);
            }
        }
    }

    /// <summary>Re-arms behavior 3 each interval so the firmware keeps the absolute software duty.</summary>
    /// <remarks>
    /// Without it, the firmware adds the duty to its automatic level about five seconds after the behavior
    /// write, and rewriting only the speed does not hold. A failed re-arm is resolved by readback rather than
    /// repeated blindly: fans the firmware still reports manual stay held, anything else ends the hold.
    /// </remarks>
    private void RearmFans()
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || !fansChanged || !hasAppliedSoftwareFanProfile)
                return;
            try
            {
                ulong behaviorRequest = FanBehaviorPacket(3);
                GamingCall("SetGamingFanBehavior", behaviorRequest, true);
            }
            catch (Exception ex)
            {
                if (!FansManual())
                {
                    hasAppliedSoftwareFanProfile = false;
                    LogManager.LogWarning("Atlas fan manual hold lost: {0}", ex.Message);
                    return;
                }
            }

            fanRearm.Change(FanRearmInterval, Timeout.Infinite);
        }
    }

    private static bool FansManual()
    {
        try
        {
            for (int fan = 0; fan < 2; fan++)
            {
                ulong selector = (ulong)(1 << (fan + 1));
                ulong behaviorReply = GamingCall("GetGamingFanBehavior", selector, false);
                int behaviorShift = 10 + fan * 2;
                ulong behaviorField = behaviorReply >> behaviorShift;
                ulong behavior = behaviorField & 3;
                if (behavior != 3)
                    return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void RestoreFans()
    {
        bool restored = true;
        for (int fan = 0; fan < 2; fan++)
        {
            try
            {
                int behavior = originalFanBehaviors[fan] ?? 1;
                if (originalFanBehaviors[fan] is null || (behavior == 3 && originalFanSpeeds[fan] is null))
                {
                    behavior = 1;
                    LogManager.LogWarning("Atlas fan original unknown; restoring firmware Auto (unverified).");
                }

                // Setter behavior starts at bit 16, unlike the getter's bit 8 layout.
                int behaviorShift = 18 + fan * 2;
                uint selectionMask = 1U << (fan + 1);
                ulong packedBehavior = ((ulong)(uint)behavior << behaviorShift) | selectionMask;
                GamingCall("SetGamingFanBehavior", packedBehavior, true);
                if (behavior == 3 && originalFanSpeeds[fan] is int speed)
                {
                    ulong speedField = (ulong)(uint)speed << 8;
                    uint speedSelector = (uint)(fan + 2);
                    ulong speedRequest = speedField | speedSelector;
                    GamingCall("SetGamingFanSpeed", speedRequest, true);
                }
            }
            catch (Exception ex)
            {
                restored = false;
                LogManager.LogWarning("Atlas fan {0} restoration failed: {1}", fan + 1, ex.Message);
            }
        }

        if (!restored)
            return;
        fansChanged = false;
        hasAppliedSoftwareFanProfile = false;
        Array.Clear(originalFanBehaviors);
        Array.Clear(originalFanSpeeds);
    }

    // Commands 0 and 5 stall and restart the fans; 10 (about 700 RPM) is the lowest duty that holds.
    internal const int MinimumFanDuty = 10;
    // The firmware treats speed as absolute only for a few seconds after a behavior write, then adds it to its
    // own automatic level. Re-arming behavior 3 every second holds the commanded speed; 3 s oscillated.
    internal const int FanRearmInterval = 1000;
}
