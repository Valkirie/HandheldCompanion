using HandheldCompanion.Controllers;
using HandheldCompanion.Inputs;
using HandheldCompanion.Notifications;
using HandheldCompanion.Shared;
using HandheldCompanion.Targets;
using HandheldCompanion.Utils;
using iNKORE.UI.WPF.Modern.Controls;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using static HandheldCompanion.Managers.ControllerManager;

namespace HandheldCompanion.Managers
{
    public static class VirtualManager
    {
        // controllers vars
        public static VTarget? vTarget;

        // settings vars
        public static HIDmode HIDmode = HIDmode.NoController;
        private static HIDmode defaultHIDmode = HIDmode.NoController;
        private static HIDmode prevHIDmode = HIDmode.NoController;

        public static HIDstatus HIDstatus = HIDstatus.Disconnected;

        private static readonly SemaphoreSlim controllerLock = new SemaphoreSlim(1, 1);
        private static int controllerOperationCount;
        private static long profileRequestVersion;
        public static bool IsBusy => Volatile.Read(ref controllerOperationCount) != 0;

        private static readonly Notification controllerStatusNotification = new(
            "Virtual controller warning",
            "Failed to change the virtual controller status.",
            severity: InfoBarSeverity.Warning)
        {
            IsInternal = true,
            IsIndeterminate = true
        };

        public static ushort VendorId = 0x45E;
        public static ushort ProductId = 0x28E;

        private static readonly object temporaryControllerLock = new object();
        private static readonly List<VTarget> temporaryControllers = new List<VTarget>();
        private static ushort temporaryProductIdSeed = ProductId;

        // Suppress virtual controller reports while sleeping to avoid waking the device.
        private static bool isSystemSleeping = false;

        public static bool IsInitialized;

        public static event ControllerSelectedEventHandler? ControllerSelected;
        public delegate void ControllerSelectedEventHandler(HIDmode mode);

        public static event InitializedEventHandler? Initialized;
        public delegate void InitializedEventHandler();

        public static event VibrateEventHandler? Vibrated;
        public delegate void VibrateEventHandler(byte LargeMotor, byte SmallMotor);

        public static event ConnectStatusChangedEventHandler? StatusChanged;
        public delegate void ConnectStatusChangedEventHandler(VirtualManagerStatus status, int attempt, int maxAttempts);

        public static event MasterIntervalOverrideChangedEventHandler? MasterIntervalOverrideChanged;
        public delegate void MasterIntervalOverrideChangedEventHandler(int? overrideHz);

        static VirtualManager()
        { }

        public static int? GetMasterIntervalOverrideHz()
        {
            return vTarget?.MasterIntervalOverrideHz;
        }

        private static void NotifyMasterIntervalOverrideChanged()
        {
            MasterIntervalOverrideChanged?.Invoke(GetMasterIntervalOverrideHz());
        }

        public static async void Start()
        {
            if (IsInitialized)
                return;

            // manage events
            ManagerFactory.profileManager.Applied += ProfileManager_Applied;
            ManagerFactory.profileManager.Discarded += ProfileManager_Discarded;

            // raise events
            switch (ManagerFactory.settingsManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.settingsManager.Initialized += SettingsManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    await QuerySettings().ConfigureAwait(false);
                    break;
            }

            IsInitialized = true;
            Initialized?.Invoke();

            LogManager.LogInformation("{0} has started", "VirtualManager");
        }

        private static async void SettingsManager_Initialized()
        {
            await QuerySettings().ConfigureAwait(false);
        }

        private static async Task QuerySettings()
        {
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

            // raise events
            // Retrieve the default HID mode from settings
            HIDmode selectedHIDMode = (HIDmode)ManagerFactory.settingsManager.GetInt("HIDmode");

            // Check if ProfileManager is initialized and a valid profile is available
            if (ManagerFactory.profileManager.IsReady)
            {
                Profile currentProfile = ManagerFactory.profileManager.GetCurrent();
                if (currentProfile != null && currentProfile.HID != HIDmode.NotSelected)
                    selectedHIDMode = currentProfile.HID;
            }

            // load a few variables
            int port = ManagerFactory.settingsManager.GetInt("VIIPERPort");
            await SetVIIPERStatus(ManagerFactory.settingsManager.GetBoolean("VIIPEREnabled"), false, port).ConfigureAwait(false);
            SettingsManager_SettingValueChanged("DSUport", ManagerFactory.settingsManager.GetInt("DSUport"), false, true);
            SettingsManager_SettingValueChanged("DSUEnabled", ManagerFactory.settingsManager.GetString("DSUEnabled"), false, true);
            SettingsManager_SettingValueChanged("HIDmode", selectedHIDMode, false, true);
            SettingsManager_SettingValueChanged("HIDstatus", ManagerFactory.settingsManager.GetString("HIDstatus"), false, true);

            LogManager.LogInformation("Virtual controller startup: mode={0}, status={1}, serverRunning={2}, port={3}", defaultHIDmode, HIDstatus, ViiperServerManager.IsRunning, port);
            await SetControllerMode(defaultHIDmode).ConfigureAwait(false);
        }

        public static async Task Stop()
        {
            if (!IsInitialized)
                return;

            await Suspend(true).ConfigureAwait(false);

            // manage events
            ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
            ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
            ManagerFactory.profileManager.Applied -= ProfileManager_Applied;
            ManagerFactory.profileManager.Discarded -= ProfileManager_Discarded;

            IsInitialized = false;

            await Task.Run(ManagerFactory.deviceManager.RemoveStaleDevices).ConfigureAwait(false);

            LogManager.LogInformation("{0} has stopped", "VirtualManager");
        }

        public static async Task Resume(bool OS)
        {
            LogManager.LogInformation("Virtual controller resume: OS={0}, currentMode={1}, savedMode={2}, status={3}", OS, HIDmode, prevHIDmode, HIDstatus);
            if (OS)
            {
                // Update DSU status
                SetDSUStatus(ManagerFactory.settingsManager.GetBoolean("DSUEnabled"));
                await SetVIIPERStatus(ManagerFactory.settingsManager.GetBoolean("VIIPEREnabled"), false).ConfigureAwait(false);
            }

            // Restore the previous HID mode after resuming
            await SetControllerMode(prevHIDmode).ConfigureAwait(false);
        }

        public static async Task Suspend(bool OS)
        {
            LogManager.LogInformation("Virtual controller suspend: OS={0}, currentMode={1}, savedMode={2}, status={3}", OS, HIDmode, prevHIDmode, HIDstatus);
            // Store current HIDmode
            prevHIDmode = HIDmode;

            // Disconnect the controller first
            await SetControllerMode(HIDmode.NoController).ConfigureAwait(false);

            if (OS)
            {
                // Halt DSU
                SetDSUStatus(false);
                await SetVIIPERStatus(false).ConfigureAwait(false);
            }
        }

        private static void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            switch (name)
            {
                case "HIDmode":
                    {
                        // update variable
                        defaultHIDmode = (HIDmode)Convert.ToInt32(value);

                        // skip if initializing
                        if (initializing)
                            return;

                        _ = SetControllerMode(defaultHIDmode, runInBackground: true);
                    }
                    break;
                case "HIDstatus":
                    {
                        HIDstatus selectedHIDstatus = (HIDstatus)Convert.ToInt32(value);

                        if (initializing)
                        {
                            HIDstatus = selectedHIDstatus;
                            return;
                        }

                        _ = SetControllerStatus(selectedHIDstatus, runInBackground: true);
                    }
                    break;
                case "DSUEnabled":
                    SetDSUStatus(Convert.ToBoolean(value));
                    break;
                case "DSUport":
                    if (DSUServer.IsInitialized)
                        DSUServer.Restart(Convert.ToInt32(value));
                    else
                        DSUServer.serverPort = Convert.ToInt32(value);
                    break;
                case "VIIPEREnabled":
                    // don't restore controller if initializing
                    _ = SetVIIPERStatus(Convert.ToBoolean(value), restoreController: !initializing);
                    break;
                case "VIIPERPort":
                    _ = SetVIIPERStatus(ManagerFactory.settingsManager.GetBoolean("VIIPEREnabled"), port: Convert.ToInt32(value));
                    break;
            }
        }

        private static async void ProfileManager_Applied(Profile profile, UpdateSource source)
        {
            long version = Interlocked.Increment(ref profileRequestVersion);
            HIDmode mode = profile.HID;

            while (ControllerManager.managerStatus == ControllerManagerStatus.Busy)
            {
                if (version != Volatile.Read(ref profileRequestVersion))
                    return;
                await Task.Delay(1000);
            }

            switch (mode)
            {
                case HIDmode.NoController:
                case HIDmode.Xbox360Controller:
                case HIDmode.DualShock4Controller:
                case HIDmode.DualSenseController:
                case HIDmode.SteamDeckController:
                case HIDmode.SwitchProController:
                    await SetControllerMode(mode, false, version);
                    break;

                case HIDmode.NotSelected:
                    await SetControllerMode(defaultHIDmode, false, version);
                    break;
            }
        }

        private static async void ProfileManager_Discarded(Profile profile, bool swapped, Profile nextProfile)
        {
            // don't bother discarding settings, new one will be enforce shortly
            if (swapped)
                return;

            long version = Interlocked.Increment(ref profileRequestVersion);
            while (ControllerManager.managerStatus == ControllerManagerStatus.Busy)
            {
                if (version != Volatile.Read(ref profileRequestVersion))
                    return;
                await Task.Delay(1000);
            }

            // restore default HID mode
            if (profile.HID != HIDmode.NotSelected)
                await SetControllerMode(defaultHIDmode, false, version);
        }

        public static int CreateTemporaryControllers(int maxCount = 4)
        {
            if (!ViiperServerManager.IsRunning)
                return 0;

            DisposeTemporaryControllers();

            int created = 0;
            for (int i = 0; i < XInputController.MaxControllers && created < maxCount; i++)
            {
                Controller controller = new Controller((UserIndex)i);
                if (controller.IsConnected)
                    continue;

                VTarget target = CreateTemporaryControllerTarget();
                if (!target.Connect())
                {
                    target.Dispose();
                    continue;
                }

                lock (temporaryControllerLock)
                    temporaryControllers.Add(target);

                created++;
            }

            LogManager.LogInformation("Temporary virtual controllers created: count={0}, activeDevices={1}", created, ViiperServerManager.ActiveDeviceCount);
            return created;
        }

        public static void DisposeTemporaryControllers()
        {
            lock (temporaryControllerLock)
            {
                int count = temporaryControllers.Count;
                foreach (VIIPERTarget target in temporaryControllers)
                {
                    try
                    {
                        if (!target.Disconnect() && target.IsConnected)
                            LogManager.LogWarning("Temporary virtual controller disconnect failed; disposal will retry");
                    }
                    catch (Exception ex) { LogManager.LogWarning("Temporary virtual controller disconnect failed: {0}", ex); }

                    try
                    {
                        target.Dispose();
                    }
                    catch (Exception ex) { LogManager.LogWarning("Temporary virtual controller disposal failed: {0}", ex); }
                }

                temporaryControllers.Clear();
                if (count > 0)
                    LogManager.LogInformation("Temporary virtual controller cleanup finished: count={0}, activeDevices={1}", count, ViiperServerManager.ActiveDeviceCount);
            }
        }

        private static VTarget CreateTemporaryControllerTarget()
        {
            lock (temporaryControllerLock)
            {
                temporaryProductIdSeed++;
                if (temporaryProductIdSeed == 0)
                    temporaryProductIdSeed = 1;

                LogManager.LogInformation("Creating temporary virtual controller: VID={0:X4}, PID={1:X4}", VendorId, temporaryProductIdSeed);
                return new Xbox360Target(VendorId, temporaryProductIdSeed);
            }
        }

        private static void SetDSUStatus(bool started)
        {
            if (started)
                DSUServer.Start();
            else
                DSUServer.Stop();
        }

        private static async Task SetVIIPERStatus(bool started, bool restoreController = true, int? port = null)
        {
            BeginControllerOperation();
            await controllerLock.WaitAsync().ConfigureAwait(false);
            try
            {
                LogManager.LogInformation("VIIPER configuration requested: enabled={0}, port={1}, restoreController={2}, serverRunning={3}", started, port ?? ViiperServerManager.Port, restoreController, ViiperServerManager.IsRunning);
                await Task.Run(() =>
                {
                    if (port.HasValue && port.Value is < 1 or > 65535)
                        throw new ArgumentOutOfRangeException(nameof(port));
                    if (!started || (port.HasValue && port.Value != ViiperServerManager.Port))
                    {
                        if (vTarget is VIIPERTarget && vTarget.IsConnected && !vTarget.Disconnect() && started)
                            throw new InvalidOperationException("Could not disconnect the current VIIPER controller.");
                        DisposeTemporaryControllers();
                        ViiperServerManager.Stop();
                    }
                    if (port.HasValue)
                        ViiperServerManager.SetPort(port.Value);
                    if (started)
                        ViiperServerManager.Start();
                }).ConfigureAwait(false);
                if (restoreController && ViiperServerManager.IsRunning && HIDstatus == HIDstatus.Connected)
                    await SetControllerModeCore(HIDmode).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogManager.LogError("VIIPER configuration failed: {0}", ex);
                StatusChanged?.Invoke(VirtualManagerStatus.Failed, 1, 1);
            }
            finally
            {
                LogManager.LogInformation("VIIPER configuration finished: serverRunning={0}, mode={1}, status={2}, activeDevices={3}", ViiperServerManager.IsRunning, HIDmode, HIDstatus, ViiperServerManager.ActiveDeviceCount);
                controllerLock.Release();
                EndControllerOperation();
            }
        }

        private static bool CanUseControllerMode(HIDmode mode)
        {
            if (!ManagerFactory.settingsManager.GetBoolean("VIIPEREnabled"))
            {
                LogManager.LogInformation("Skipping {0}: VIIPER server is disabled", mode);
                return false;
            }

            if (!ViiperServerManager.IsRunning)
            {
                StatusChanged?.Invoke(VirtualManagerStatus.Failed, 1, 1);
                LogManager.LogWarning("Skipping {0}: VIIPER server is not running", mode);
                return false;
            }

            return true;
        }

        public static Task SetControllerMode(HIDmode mode, bool runInBackground = false)
        {
            return SetControllerMode(mode, runInBackground, null);
        }

        private static async Task SetControllerMode(HIDmode mode, bool runInBackground, long? version)
        {
            BeginControllerOperation();

            try
            {
                await controllerLock.WaitAsync().ConfigureAwait(false);
                // A profile request may have been superseded while waiting for device work.
                if (version.HasValue && version.Value != Volatile.Read(ref profileRequestVersion))
                    return;

                LogManager.LogInformation("Virtual mode requested: requested={0}, current={1}, status={2}, cachedConnected={3}", mode, HIDmode, HIDstatus, vTarget?.IsConnected ?? false);
                // Establish request order before scheduling background device work.
                if (runInBackground)
                    await Task.Run(() => SetControllerModeCore(mode)).ConfigureAwait(false);
                else
                    await SetControllerModeCore(mode).ConfigureAwait(false);
                LogManager.LogInformation("Virtual mode finished: requested={0}, current={1}, status={2}, cachedConnected={3}", mode, HIDmode, HIDstatus, vTarget?.IsConnected ?? false);
            }
            catch (Exception ex) { LogManager.LogError("Virtual mode change failed: requested={0}, error={1}", mode, ex); }
            finally
            {
                controllerLock.Release();
                EndControllerOperation();
            }
        }

        public static async Task SetControllerStatus(HIDstatus status, bool runInBackground = false)
        {
            BeginControllerOperation();

            try
            {
                await controllerLock.WaitAsync();
                LogManager.LogInformation("Virtual status requested: requested={0}, current={1}, mode={2}, cachedConnected={3}", status, HIDstatus, HIDmode, vTarget?.IsConnected ?? false);
                if (runInBackground)
                    await Task.Run(() => SetControllerStatusCore(status)).ConfigureAwait(false);
                else
                    await SetControllerStatusCore(status);
                LogManager.LogInformation("Virtual status finished: requested={0}, current={1}, mode={2}, cachedConnected={3}", status, HIDstatus, HIDmode, vTarget?.IsConnected ?? false);
            }
            catch (Exception ex) { LogManager.LogError("Virtual status change failed: requested={0}, error={1}", status, ex); }
            finally
            {
                controllerLock.Release();
                EndControllerOperation();
            }
        }

        private static void BeginControllerOperation()
        {
            if (Interlocked.Increment(ref controllerOperationCount) == 1)
                StatusChanged?.Invoke(VirtualManagerStatus.Processing, 0, 0);
        }

        private static void EndControllerOperation()
        {
            if (Interlocked.Decrement(ref controllerOperationCount) == 0)
                StatusChanged?.Invoke(VirtualManagerStatus.Ready, 0, 0);
        }

        private static async Task SetControllerModeCore(HIDmode mode)
        {
            // If the requested mode is already active, do nothing
            if (HIDmode == mode)
            {
                if (HIDstatus == HIDstatus.Connected && (vTarget is not null && vTarget.IsConnected))
                    return;
                else if (HIDstatus == HIDstatus.Disconnected && (vTarget is null || !vTarget.IsConnected))
                    return;
            }

            // Disconnect and dispose the current virtual controller if it exists
            if (vTarget is not null)
            {
                // Events will be cleared when target is disposed
                if (!vTarget.Disconnect() && vTarget.IsConnected)
                    return;
                vTarget.Dispose();
                vTarget = null;

                NotifyMasterIntervalOverrideChanged();
            }

            // Create a new target based on the requested mode
            vTarget = CreateTarget(mode);

            if (mode == HIDmode.NoController)
            {
                HIDmode = mode;
                ControllerSelected?.Invoke(mode);
                NotifyMasterIntervalOverrideChanged();
                await SetControllerStatusCore(HIDstatus);
                return;
            }

            // If target creation failed, log an error (unless it's the NoController case)
            if (vTarget is null)
            {
                if (mode != HIDmode.NoController)
                    LogManager.LogError("Failed to initialise virtual controller with HIDmode: {0}", mode);
                NotifyMasterIntervalOverrideChanged();
                return;
            }

            if (vTarget is VIIPERTarget && !CanUseControllerMode(mode))
            {
                HIDmode = mode;
                ControllerSelected?.Invoke(mode);
                NotifyMasterIntervalOverrideChanged();
                return;
            }

            AttachTargetHandlers(vTarget);

            // Update the current mode
            HIDmode = mode;

            // Notify subscribers about the controller change
            ControllerSelected?.Invoke(mode);
            NotifyMasterIntervalOverrideChanged();

            await SetControllerStatusCore(HIDstatus);
        }

        private static VTarget? CreateTarget(HIDmode mode)
        {
            return mode switch
            {
                HIDmode.DualShock4Controller => new DualShock4Target(0x054C, 0x05C4),
                HIDmode.DualSenseController => new DualSenseTarget(0x054C, 0x0DF2), // DualSense Edge PID
                HIDmode.SteamDeckController => new SteamDeckTarget(0x28DE, 0x1205),
                HIDmode.SteamController => new SteamControllerTarget(0x28DE, 0x1102),
                HIDmode.SwitchProController => new SwitchProTarget(0x057E, 0x2069),
                HIDmode.Xbox360Controller => new Xbox360Target(VendorId, ProductId),
                _ => null
            };
        }

        private static void AttachTargetHandlers(VTarget target)
        {
            target.Connected += (t) => OnTargetConnected(t);
            target.Disconnected += (t) => OnTargetDisconnected(t);
            target.Vibrated += OnTargetVibrated;
            target.StatusChanged += (t, status, attempt, maxAttempts) => OnTargetConnectStatusChanged(t, status, attempt, maxAttempts);
        }

        private static async Task SetControllerStatusCore(HIDstatus status)
        {
            if (vTarget is null)
            {
                if (status == HIDstatus.Disconnected)
                    HIDstatus = status;
                return;
            }

            if (status == HIDstatus.Connected && vTarget is VIIPERTarget && !CanUseControllerMode(HIDmode))
                return;

            bool success = false;
            switch (status)
            {
                case HIDstatus.Connected:
                    success = vTarget.IsConnected || vTarget.Connect();
                    break;
                case HIDstatus.Disconnected:
                    success = !vTarget.IsConnected || vTarget.Disconnect();
                    break;
            }

            // Only update the internal status if the operation was successful
            if (success)
            {
                HIDstatus = status;
                return;
            }

            string operation = status == HIDstatus.Connected ? "connect" : "disconnect";
            string message = $"Failed to {operation} the virtual controller.";

            ManagerFactory.notificationManager.Add(controllerStatusNotification);

            ToastManager.SendToast(new ToastRequest
            {
                Title = "Virtual controller warning",
                Content = message,
                ActivationCommand = "OpenControllerPage"
            });
        }

        private static void OnTargetConnectStatusChanged(VTarget target, VirtualManagerStatus status, int attempt, int maxAttempts)
        {
            StatusChanged?.Invoke(status, attempt, maxAttempts);
        }

        private static void OnTargetConnected(VTarget target)
        {
            ToastManager.SendToast(new ToastRequest
            {
                Title = $"{target}",
                Content = "is now connected",
                ActivationCommand = "OpenControllerPage"
            }); //, $"controller_{(uint)target.HID}_1", true);
        }

        private static void OnTargetDisconnected(VTarget target)
        {
            ToastManager.SendToast(new ToastRequest
            {
                Title = $"{target}",
                Content = "is now disconnected",
                ActivationCommand = "OpenControllerPage"
            }); //, $"controller_{(uint)target.HID}_0", true);
        }

        private static void OnTargetVibrated(byte LargeMotor, byte SmallMotor)
        {
            Vibrated?.Invoke(LargeMotor, SmallMotor);
        }

        /// <summary>
        /// Sets the system sleep state. When sleeping, UpdateInputs suppresses all virtual
        /// controller reports to prevent them from waking the device.
        /// </summary>
        public static async Task SetSystemSleepState(bool sleeping)
        {
            LogManager.LogInformation("Virtual system sleep state: sleeping={0}, mode={1}, savedMode={2}, status={3}, cachedConnected={4}, serverRunning={5}, activeDevices={6}", sleeping, HIDmode, prevHIDmode, HIDstatus, vTarget?.IsConnected ?? false, ViiperServerManager.IsRunning, ViiperServerManager.ActiveDeviceCount);
            isSystemSleeping = sleeping;
        }

        public static void UpdateInputs(ControllerState controllerState, GamepadMotion gamepadMotion)
        {
            // Skip sending inputs to virtual controller when listening for hotkey inputs
            if (InputsManager.IsListening)
                return;

            if (isSystemSleeping)
                return;

            vTarget?.UpdateInputs(controllerState, gamepadMotion);
        }
    }
}
