using HandheldCompanion.Controllers;
using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HandheldCompanion.Helpers;

public sealed class ControllerSlotHelper
{
    private const int MaxAttempts = 4;
    private const int MaxConsecutiveFailures = 3;
    private static readonly TimeSpan CrossWaitTimeout = TimeSpan.FromSeconds(5);

    private readonly Action<ControllerManager.ControllerManagerStatus, int> updateStatus;
    private readonly Action<bool, string> updateIssue;
    private readonly object watchdogLock = new();
    private readonly object monitorLock = new();
    private readonly SemaphoreSlim stateSemaphore = new(1, 1);
    private Task? watchdogTask;
    private Thread? monitorThread;
    private volatile bool watchdogRunning;
    private volatile bool monitorRunning;
    private volatile bool settling;
    private int watchdogStarted;
    private int monitorStarted;
    private int attempts;
    private int consecutiveFailures;
    private DateTime ignoreUntilUtc = DateTime.MinValue;
    private DateTime lastPromptUtc = DateTime.MinValue;
    private ControllerManager.ControllerSlotManagementMode mode = ControllerManager.ControllerSlotManagementMode.Manual;
    private readonly List<IController> invalidAssignments = new();

    public bool HasSlotIssue { get; private set; }
    public bool HasVirtualSlot1Issue { get; private set; }
    public string SlotIssueReason { get; private set; } = string.Empty;
    public event Action<bool, string>? SlotIssueChanged;

    public ControllerSlotHelper(Action<ControllerManager.ControllerManagerStatus, int> updateStatus, Action<bool, string> updateIssue)
    {
        this.updateStatus = updateStatus;
        this.updateIssue = updateIssue;
    }

    public void SetMode(ControllerManager.ControllerSlotManagementMode value)
    {
        mode = value;
        if (mode == ControllerManager.ControllerSlotManagementMode.Automatic)
            consecutiveFailures = 0;
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref monitorStarted, 1) == 1)
            return;
        lock (monitorLock)
        {
            monitorRunning = true;
            monitorThread = new Thread(MonitorLoop) { IsBackground = true, Name = "ControllerSlotMonitor" };
            monitorThread.Start();
        }
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref monitorStarted, 0) == 0)
            return;
        monitorRunning = false;
        if (monitorThread?.IsAlive == true)
            monitorThread.Join(2000);
        monitorThread = null;
        StopWatchdog();
    }

    public void HandleTopologyChanged()
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(500).ConfigureAwait(false);
            if (watchdogRunning || settling)
                return;
            SlotProbeResult probe = await ProbeAsync().ConfigureAwait(false);
            if (!probe.IsAvailable)
                return;
            SetIssue(probe.NeedsFix, probe.Reason);
            if (!probe.NeedsFix)
                return;
            if (mode == ControllerManager.ControllerSlotManagementMode.Automatic)
                StartWatchdog(false, ControllerManager.SlotFixTrigger.Automatic);
            else
                SendPrompt(probe.Reason);
        });
    }

    public void TriggerFix(bool resetAttempts) => StartWatchdog(resetAttempts, ControllerManager.SlotFixTrigger.Manual);

    public void SetIgnoreWindow() => ignoreUntilUtc = DateTime.UtcNow.AddMinutes(5);

    private void StartWatchdog(bool reset, ControllerManager.SlotFixTrigger trigger)
    {
        if (reset)
        {
            Interlocked.Exchange(ref attempts, 0);
            consecutiveFailures = 0;
            settling = false;
        }
        if (Interlocked.Exchange(ref watchdogStarted, 1) == 1)
            return;
        lock (watchdogLock)
        {
            watchdogRunning = true;
            watchdogTask = Task.Run(() => WatchdogLoop(trigger));
        }
    }

    public void StopWatchdog()
    {
        if (Interlocked.Exchange(ref watchdogStarted, 0) == 0)
            return;
        watchdogRunning = false;
        watchdogTask?.Wait(3000);
        watchdogTask = null;
    }

    private void MonitorLoop()
    {
        while (monitorRunning)
        {
            Thread.Sleep(1000);
            if (watchdogRunning)
                continue;
            if (settling)
            {
                if (ControllerManager.PowerCyclers.IsEmpty)
                    settling = false;
                continue;
            }
            SlotProbeResult probe = ProbeAsync().GetAwaiter().GetResult();
            if (!probe.IsAvailable)
                continue;
            SetIssue(probe.NeedsFix, probe.Reason);
            if (!probe.NeedsFix)
                continue;
            if (mode == ControllerManager.ControllerSlotManagementMode.Automatic)
                StartWatchdog(false, ControllerManager.SlotFixTrigger.Automatic);
        }
    }

    private async Task<SlotProbeResult> ProbeAsync()
    {
        if (!await stateSemaphore.WaitAsync(CrossWaitTimeout).ConfigureAwait(false))
            return SlotProbeResult.Unavailable;
        try
        {
            if (!VirtualManager.IsInitialized || VirtualManager.IsBusy)
                return SlotProbeResult.Unavailable;

            Dictionary<byte, IController> owners = new();
            List<IController> invalid = new();
            Task[] tasks = GetSlotControllers().Where(c => !c.IsBusy).Select(controller => Task.Run(() =>
            {
                byte index = DeviceManager.GetXInputIndex(controller.GetContainerPath());
                if (index == byte.MaxValue)
                    return;

                ((IXInputController)controller).AttachController(index);
                lock (owners)
                {
                    if (owners.TryGetValue(index, out IController? first))
                    {
                        lock (invalid)
                        {
                            if (!invalid.Contains(first)) invalid.Add(first);
                            invalid.Add(controller);
                        }
                    }
                    else owners[index] = controller;
                }
            })).ToArray();
            await Task.WhenAll(tasks).ConfigureAwait(false);
            if (VirtualManager.IsBusy)
                return SlotProbeResult.Unavailable;

            invalidAssignments.Clear();
            invalidAssignments.AddRange(invalid);
            bool ensureVirtual = VirtualManager.HIDmode == HIDmode.Xbox360Controller && VirtualManager.HIDstatus == HIDstatus.Connected && (HasSlotController(true) || HasSlotController(false));
            bool virtualInOne = !ensureVirtual || GetSlotController(UserIndex.One, false) is not null;
            bool needsFix = invalid.Count > 0 || !virtualInOne;
            string reason = invalid.Count > 0 ? "Duplicate controller slot assignment detected." : !virtualInOne ? "Virtual controller is not occupying slot 1." : string.Empty;
            return new SlotProbeResult(needsFix, ensureVirtual, virtualInOne, invalid.Count > 0, invalid.Any(c => c.IsVirtual()), reason, true);
        }
        finally { stateSemaphore.Release(); }
    }

    private async Task WatchdogLoop(ControllerManager.SlotFixTrigger trigger)
    {
        try
        {
            LogManager.LogInformation("Controller slot repair started: trigger={0}, mode={1}", trigger, VirtualManager.HIDmode);
            Interlocked.Exchange(ref attempts, 0);
            updateStatus(ControllerManager.ControllerManagerStatus.Busy, 0);

            for (int attempt = 1; attempt <= MaxAttempts && watchdogRunning; attempt++)
            {
                Interlocked.Exchange(ref attempts, attempt);
                updateStatus(ControllerManager.ControllerManagerStatus.Busy, attempt);

                SlotProbeResult probe = await ProbeAsync().ConfigureAwait(false);
                if (!probe.IsAvailable) { attempt--; await Task.Delay(100).ConfigureAwait(false); continue; }
                if (!probe.NeedsFix) { await MarkSuccess().ConfigureAwait(false); return; }
                LogManager.LogInformation("Controller slot repair attempt {0}: {1}", attempt, probe.Reason);
                if (probe.HasInvalidControllers) await FixDuplicates(probe).ConfigureAwait(false);
                if (probe.EnsureVirtualSlot1 && !probe.VirtualInSlot1 && !await FixVirtualSlot(attempt).ConfigureAwait(false)) break;

                await Task.Delay(1000).ConfigureAwait(false);

                probe = await ProbeAsync().ConfigureAwait(false);
                if (probe.IsAvailable && !probe.NeedsFix) { await MarkSuccess().ConfigureAwait(false); return; }
            }

            await FinalizeFailure().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogManager.LogError("Controller slot repair failed: {0}", ex);
            await FinalizeFailure().ConfigureAwait(false);
        }
        finally
        {
            settling = true;
            watchdogRunning = false;
            Interlocked.Exchange(ref watchdogStarted, 0);
            watchdogTask = null;
        }
    }

    private async Task FixDuplicates(SlotProbeResult probe)
    {
        if (probe.HasInvalidVirtual)
        {
            await VirtualManager.Suspend(false).ConfigureAwait(false);
            await Task.Delay(1000).ConfigureAwait(false);
            await VirtualManager.Resume(false).ConfigureAwait(false);
            await WaitUntilAsync(() => HasSlotController(false), TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        }

        foreach (IController controller in invalidAssignments)
        {
            if (controller.IsVirtual())
                continue;

            if (controller.IsBusy)
                continue;

            // cycle the physical controller to free up the slot and wait a bit
            controller.CyclePort();
            await Task.Delay(500).ConfigureAwait(false);
        }
    }

    private async Task<bool> FixVirtualSlot(int attempt)
    {
        if (!HasSlotController(true))
        {
            if (HasSlotController(false) && GetSlotController(UserIndex.One, false) is null)
            {
                await VirtualManager.Suspend(false).ConfigureAwait(false);
                await Task.Delay(1000).ConfigureAwait(false);
                await VirtualManager.Resume(false).ConfigureAwait(false);
                await WaitUntilAsync(() => GetSlotControllers(false).Any(c => c.GetVendorID() == VirtualManager.VendorId && c.GetProductID() == VirtualManager.ProductId), TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            }
            return true;
        }

        // Select the first available physical XInput controller, preferring assigned slots before the unassigned fallback.
        IController? physical = new[] { UserIndex.One, UserIndex.Two, UserIndex.Three, UserIndex.Four, UserIndex.Any }.Select(slot => GetSlotController(slot, true)).FirstOrDefault(c => c is not null);
        if (physical is null)
            return false;

        // Do not change slots while the controller being suspended or any virtual controller is handling another operation.
        if (physical.IsBusy || GetSlotControllers(false).Any(c => c.IsBusy))
            return false;

        // A busy Bluetooth controller may block removal from the slot. Ignore only controllers already being power-cycled by us.
        if (GetSlotControllers(true).FirstOrDefault(c => c.IsBluetooth() && c.IsBusy) is IController busy && !ControllerManager.PowerCyclers.ContainsKey(busy.GetContainerInstanceId()))
            return false;

        // Suspend the physical controller to free up the slot and wait for it to be released before attempting to fix the virtual controller slot.
        LogManager.LogInformation("Controller slot repair suspending physical controller: container={0}, slot={1}", physical.GetContainerInstanceId(), physical.UserIndex);
        if (!ControllerManager.SuspendController(physical.GetContainerInstanceId()) ||
            !await WaitUntilAsync(() => DeviceManager.GetXInputIndex(physical.GetContainerPath()) == byte.MaxValue, TimeSpan.FromSeconds(4)).ConfigureAwait(false))
        {
            LogManager.LogWarning("Controller slot repair timed out waiting for physical XInput slot release: container={0}", physical.GetContainerInstanceId());
            return false;
        }

        HIDmode previousMode = VirtualManager.HIDmode;
        try
        {
            // Suspend the virtual controller before reserving slots with temporary controllers.
            await VirtualManager.SetControllerMode(HIDmode.NoController).ConfigureAwait(false);
            if (!await WaitUntilAsync(() => !HasSlotController(false), TimeSpan.FromSeconds(4)).ConfigureAwait(false))
            {
                LogManager.LogWarning("Controller slot repair timed out waiting for virtual controller removal");
                return false;
            }

            if (attempt > 1)
            {
                // Reserve and release the available slots before restoring the virtual controller.
                try
                {
                    int used = VirtualManager.CreateTemporaryControllers(XInputController.MaxControllers);
                    if (!await WaitUntilAsync(() => ControllerManager.GetVirtualControllers<XInputController>().Count() >= used, TimeSpan.FromSeconds(4)).ConfigureAwait(false))
                    {
                        LogManager.LogWarning("Controller slot repair timed out waiting for {0} temporary controllers", used);
                        return false;
                    }
                }
                finally
                {
                    VirtualManager.DisposeTemporaryControllers();
                }

                if (!await WaitUntilAsync(() => !HasSlotController(false), TimeSpan.FromSeconds(4)).ConfigureAwait(false))
                {
                    LogManager.LogWarning("Controller slot repair timed out waiting for temporary controller removal");
                    return false;
                }
            }
        }
        finally
        {
            // Restore on timeout or exception too, but do not replace a newer mode selection.
            if (VirtualManager.HIDmode == HIDmode.NoController)
            {
                LogManager.LogInformation("Controller slot repair restoring virtual mode: {0}", previousMode);
                await VirtualManager.SetControllerMode(previousMode).ConfigureAwait(false);
            }
        }

        if (!await WaitUntilAsync(() => HasSlotController(false), TimeSpan.FromSeconds(4)).ConfigureAwait(false))
        {
            LogManager.LogWarning("Controller slot repair timed out waiting for the restored virtual controller");
            return false;
        }

        return true;
    }

    private async Task MarkSuccess()
    {
        if (!await ControllerManager.ResumeControllersAsync().ConfigureAwait(false))
        {
            await FinalizeFailure(false).ConfigureAwait(false);
            return;
        }

        if (watchdogRunning)
            LogManager.LogInformation("Controller slot repair succeeded: mode={0}", VirtualManager.HIDmode);
        SetIssue(false, string.Empty);
        consecutiveFailures = 0;
        updateStatus(ControllerManager.ControllerManagerStatus.Succeeded, 0);
        Interlocked.Exchange(ref attempts, 0);
    }

    private async Task FinalizeFailure(bool restoreControllers = true)
    {
        LogManager.LogWarning("Controller slot repair unsuccessful: attempt={0}, mode={1}, status={2}", attempts, VirtualManager.HIDmode, VirtualManager.HIDstatus);
        if (restoreControllers)
            await ControllerManager.ResumeControllersAsync().ConfigureAwait(false);
        if (++consecutiveFailures >= MaxConsecutiveFailures && mode == ControllerManager.ControllerSlotManagementMode.Automatic)
        {
            mode = ControllerManager.ControllerSlotManagementMode.Manual;
            ManagerFactory.settingsManager.SetProperty("ControllerSlotManagementMode", (int)mode);
        }
        try
        {
            SlotProbeResult probe = await ProbeAsync().ConfigureAwait(false);
            if (probe.IsAvailable) SetIssue(probe.NeedsFix, probe.Reason);
        }
        catch { }
        updateStatus(ControllerManager.ControllerManagerStatus.Failed, 0);
        Interlocked.Exchange(ref attempts, 0);
    }

    private void SetIssue(bool hasIssue, string reason)
    {
        reason ??= string.Empty;
        if (HasSlotIssue == hasIssue && SlotIssueReason == reason) return;
        HasSlotIssue = hasIssue;
        HasVirtualSlot1Issue = hasIssue && reason == "Virtual controller is not occupying slot 1.";
        SlotIssueReason = reason;
        updateIssue(hasIssue, reason);
        SlotIssueChanged?.Invoke(hasIssue, reason);
    }

    private void SendPrompt(string reason)
    {
        if (DateTime.UtcNow < ignoreUntilUtc || DateTime.UtcNow - lastPromptUtc < TimeSpan.FromSeconds(30)) return;
        lastPromptUtc = DateTime.UtcNow;
        ToastManager.SendToast(new ToastRequest { Title = "Controller slot management", Content = string.IsNullOrWhiteSpace(reason) ? "A controller slot issue was detected. Click Fix to attempt a reset." : $"A controller slot issue was detected: {reason} Click Fix to attempt a reset.", ActivationCommand = "OpenControllerPage", Actions = { new ToastAction { Label = "Adjust order", Command = "SlotFixReset", Callback = _ => TriggerFix(true) }, new ToastAction { Label = "Ignore", Command = "SlotFixIgnore", Callback = _ => SetIgnoreWindow() } } });
    }

    private static IEnumerable<IController> GetSlotControllers(bool? physical = null) => physical switch
    {
        true => ControllerManager.GetPhysicalControllers<IController>().Where(c => c is IXInputController),
        false => ControllerManager.GetVirtualControllers<IController>().Where(c => c is IXInputController),
        null => ControllerManager.GetPhysicalControllers<IController>().Where(c => c is IXInputController)
            .Concat(ControllerManager.GetVirtualControllers<IController>().Where(c => c is IXInputController))
    };
    private static bool HasSlotController(bool physical) => GetSlotControllers(physical).Any();
    private static IController? GetSlotController(UserIndex slot, bool physical) => GetSlotControllers(physical).FirstOrDefault(c => c.GetUserIndex() == (int)slot);
    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && !condition())
            await Task.Delay(100).ConfigureAwait(false);
        return condition();
    }

    private sealed record SlotProbeResult(bool NeedsFix, bool EnsureVirtualSlot1, bool VirtualInSlot1, bool HasInvalidControllers, bool HasInvalidVirtual, string Reason, bool IsAvailable)
    {
        public static readonly SlotProbeResult Unavailable = new(false, false, true, false, false, string.Empty, false);
    }
}
