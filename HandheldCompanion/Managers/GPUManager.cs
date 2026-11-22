using HandheldCompanion.ADLX;
using HandheldCompanion.GraphicsProcessingUnit;
using HandheldCompanion.IGCL;
using HandheldCompanion.Managers.Desktop;
using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using HandheldCompanion.Watchers;
using SharpDX.Direct3D9;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;
using static HandheldCompanion.IGCL.IGCLBackend;

namespace HandheldCompanion.Managers
{
    public class GPUManager : IManager
    {
        #region events
        public event HookedEventHandler? Hooked;
        public delegate void HookedEventHandler(GPU GPU);

        public event UnhookedEventHandler? Unhooked;
        public delegate void UnhookedEventHandler(GPU GPU);
        #endregion

        public static bool IsLoaded_IGCL = false;
        public static bool IsLoaded_ADLX = false;

        private static GPU? currentGPU;

        // the driver doesn't report the integer scaling type, remember the last one applied
        private byte? appliedIntegerScalingType;
        private readonly object _graphicsLock = new();
        private ResolvedGraphics _lastGraphics;
        private static ConcurrentDictionary<AdapterInformation, GPU> DisplayGPU = new();

        private bool _gpuManagementEnabled = true;

        // watcher(s)
        private AMDSettingsWatcher AMDSettingsWatcher = new();

        // Coalesced reconciliation to avoid cross-manager "busy" waits
        private readonly object _reconcileLock = new();
        private bool _reconcileRunning;
        private bool _reconcileRequested;
        private DesktopScreen? _lastPrimaryScreen;

        public override async void Start()
        {
            if (Status.HasFlag(ManagerStatus.Initializing) || Status.HasFlag(ManagerStatus.Initialized))
                return;

            base.PrepareStart();

            if (!IsLoaded_IGCL && GPU.HasIntelGPU())
            {
                // attempt to start Intel GPU service if not already running
                try
                {
                    using (ServiceController sc = new ServiceController(IntelGPU.serviceName))
                    {
                        if (sc.Status == ServiceControllerStatus.Stopped)
                        {
                            LogManager.LogInformation("Starting {0} service...", IntelGPU.serviceName);
                            sc.Start();
                        }
                        else if (sc.Status == ServiceControllerStatus.StartPending)
                        {
                            LogManager.LogInformation("Waiting for {0} service to start...", IntelGPU.serviceName);
                        }

                        if (sc.Status != ServiceControllerStatus.Running)
                            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(7));
                    }
                }
                catch (Exception ex)
                {
                    LogManager.LogWarning("Failed to start {0}: {1}", IntelGPU.serviceName, ex.Message);
                }

                if (!IntelGPU.HasServiceStatus(ServiceControllerStatus.Running))
                    LogManager.LogError("{0} is not ready. Some GPU related features might not work as expected", IntelGPU.serviceName);

                // try to initialized IGCL
                IsLoaded_IGCL = IGCLBackend.Initialize();

                if (IsLoaded_IGCL)
                    LogManager.LogInformation("{0} was successfully initialized", "IGCL");
                else
                    LogManager.LogError("Failed to initialize {0}", "IGCL");
            }

            if (!IsLoaded_ADLX && GPU.HasAMDGPU())
            {
                // try to initialized ADLX
                IsLoaded_ADLX = ADLXBackend.SafeIntializeAdlx();

                if (IsLoaded_ADLX)
                    LogManager.LogInformation("{0} {1} was successfully initialized", "ADLX", ADLXBackend.GetVersion());
                else
                    LogManager.LogError("Failed to initialize {0}", "ADLX");
            }

            AMDSettingsWatcher.Start();

            // todo: check if usefull on resume
            // it could be DeviceManager_DisplayAdapterArrived is called already, making this redundant
            currentGPU?.Start();

            // manage events
            ManagerFactory.multimediaManager.PrimaryScreenChanged += MultimediaManager_PrimaryScreenChanged;

            // raise events
            switch (ManagerFactory.profileManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.profileManager.Initialized += ProfileManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QueryProfile();
                    break;
            }
            switch (ManagerFactory.powerProfileManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.powerProfileManager.Initialized += PowerProfileManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QueryPowerProfile();
                    break;
            }

            switch (ManagerFactory.deviceManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.deviceManager.Initialized += DeviceManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QueryDevices();
                    break;
            }

            switch (ManagerFactory.settingsManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.settingsManager.Initialized += SettingsManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QuerySettings();
                    break;
            }

            base.Start();

            // anything resolved or hooked while starting was skipped
            ApplyCurrentGraphics();
        }

        public override void Stop()
        {
            if (Status.HasFlag(ManagerStatus.Halting) || Status.HasFlag(ManagerStatus.Halted))
                return;

            base.PrepareStop();

            // manage events
            ManagerFactory.profileManager.Applied -= ProfileManager_Applied;
            ManagerFactory.profileManager.Updated -= ProfileManager_Updated;
            ManagerFactory.profileManager.Initialized -= ProfileManager_Initialized;
            ManagerFactory.powerProfileManager.Applied -= PowerProfileManager_Applied;
            ManagerFactory.powerProfileManager.Discarded -= PowerProfileManager_Discarded;
            ManagerFactory.powerProfileManager.OverridesApplied -= PowerProfileManager_OverridesApplied;
            ManagerFactory.powerProfileManager.Initialized -= PowerProfileManager_Initialized;
            ManagerFactory.deviceManager.DisplayAdapterArrived -= DeviceManager_DisplayAdapterArrived;
            ManagerFactory.deviceManager.DisplayAdapterRemoved -= DeviceManager_DisplayAdapterRemoved;
            ManagerFactory.deviceManager.Initialized -= DeviceManager_Initialized;
            ManagerFactory.multimediaManager.PrimaryScreenChanged -= MultimediaManager_PrimaryScreenChanged;
            ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
            ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;

            lock (_graphicsLock)
            {
                if (_gpuManagementEnabled && currentGPU is not null)
                {
                    try
                    {
                        if (_lastGraphics.RSR.IsEnabled && currentGPU is AMDGPU amdGPU && amdGPU.GetRSR())
                            amdGPU.SetRSR(false);
                        if (_lastGraphics.IntegerScaling.IsEnabled && currentGPU.GetIntegerScaling())
                            currentGPU.SetIntegerScaling(false, 0);
                        if (_lastGraphics.RIS.IsEnabled && currentGPU.GetImageSharpening())
                            currentGPU.SetImageSharpening(false);
                    }
                    catch (Exception ex)
                    {
                        LogManager.LogError("Failed to clean up profile graphics: {0}", ex.Message);
                    }
                }
                _lastGraphics = default;
                appliedIntegerScalingType = null;
            }

            foreach (GPU gpu in DisplayGPU.Values)
                gpu.Stop();

            if (IsLoaded_IGCL)
            {
                IGCLBackend.Terminate();
                IsLoaded_IGCL = false;
            }

            if (IsLoaded_ADLX)
            {
                ADLXBackend.CloseAdlx();
                IsLoaded_ADLX = false;
            }

            AMDSettingsWatcher.Stop();
            AMDSettingsWatcher.Dispose();

            base.Stop();
        }

        private void QuerySettings()
        {
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

            // raise events
            SettingsManager_SettingValueChanged("GPUManagementEnabled", ManagerFactory.settingsManager.GetString("GPUManagementEnabled"), false, true);
        }

        private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            switch (name)
            {
                case "GPUManagementEnabled":
                    _gpuManagementEnabled = Convert.ToBoolean(value);
                    if (_gpuManagementEnabled)
                    {
                        // re-apply current profile GPU settings when management is re-enabled
                        Profile? profile = ManagerFactory.profileManager.GetCurrent();
                        if (profile is not null)
                            ProfileManager_Applied(profile, UpdateSource.Background);

                        ApplyCurrentGraphics();
                    }
                    break;
            }
        }

        private void SettingsManager_Initialized()
        {
            QuerySettings();
        }

        private void QueryProfile()
        {
            // manage events
            ManagerFactory.profileManager.Applied += ProfileManager_Applied;
            ManagerFactory.profileManager.Updated += ProfileManager_Updated;

            ProfileManager_Applied(ManagerFactory.profileManager.GetCurrent(), UpdateSource.Background);
        }

        private void ProfileManager_Initialized()
        {
            QueryProfile();
        }

        private void QueryPowerProfile()
        {
            // manage events
            ManagerFactory.powerProfileManager.Applied += PowerProfileManager_Applied;
            ManagerFactory.powerProfileManager.Discarded += PowerProfileManager_Discarded;
            ManagerFactory.powerProfileManager.OverridesApplied += PowerProfileManager_OverridesApplied;

            PowerProfileManager_Applied(ManagerFactory.powerProfileManager.GetCurrent(), UpdateSource.Background);
            ApplyCurrentGraphics();
        }

        private void PowerProfileManager_OverridesApplied(Profile gameProfile, int powerLineStatus, UpdateSource source)
        {
            // graphics follow the game profile and power state, profile activation and power state changes alike
            ApplyGraphics(ManagerFactory.powerProfileManager.ResolveGraphics(gameProfile, powerLineStatus));
        }

        private void PowerProfileManager_Applied(PowerProfile profile, UpdateSource source)
        {
            if (!IsReady || !_gpuManagementEnabled || currentGPU is null)
                return;

            if (currentGPU is IntelGPU intelGPU)
            {
                intelGPU.SetEnduranceGaming(profile.IntelEnduranceGamingEnabled ? ctl_3d_endurance_gaming_control_t.AUTO : ctl_3d_endurance_gaming_control_t.OFF, (ctl_3d_endurance_gaming_mode_t)profile.IntelEnduranceGamingPreset);
            }
        }

        private void PowerProfileManager_Discarded(PowerProfile profile, bool swapped)
        {
            if (!IsReady || !_gpuManagementEnabled || currentGPU is null)
                return;

            // don't bother discarding settings, new one will be enforce shortly
            if (swapped)
                return;

            if (currentGPU is IntelGPU intelGPU)
            {
                intelGPU.SetEnduranceGaming(ctl_3d_endurance_gaming_control_t.OFF, ctl_3d_endurance_gaming_mode_t.PERFORMANCE);
            }
        }

        private void PowerProfileManager_Initialized()
        {
            QueryPowerProfile();
        }

        private void DeviceManager_Initialized()
        {
            QueryDevices();
        }

        private void QueryDevices()
        {
            // manage events
            ManagerFactory.deviceManager.DisplayAdapterArrived += DeviceManager_DisplayAdapterArrived;
            ManagerFactory.deviceManager.DisplayAdapterRemoved += DeviceManager_DisplayAdapterRemoved;

            // use ConcurrentDictionary's thread-safe operations to avoid collection errors
            foreach (KeyValuePair<Guid, AdapterInformation> kvp in ManagerFactory.deviceManager.displayAdapters)
                DeviceManager_DisplayAdapterArrived(kvp.Value);
        }

        private void GPUConnect(GPU GPU)
        {
            LogManager.LogInformation("Connecting DisplayAdapter {0}", GPU.ToString());

            // update current GPU
            currentGPU = GPU;
            appliedIntegerScalingType = null;

            GPU.ImageSharpeningChanged += CurrentGPU_ImageSharpeningChanged;
            GPU.GPUScalingChanged += CurrentGPU_GPUScalingChanged;
            GPU.IntegerScalingChanged += CurrentGPU_IntegerScalingChanged;

            if (GPU is AMDGPU amdGPU)
            {
                amdGPU.RSRStateChanged += CurrentGPU_RSRStateChanged;
                amdGPU.AFMFStateChanged += CurrentGPU_AFMFStateChanged;
                amdGPU.AFMF21StateChanged += CurrentGPU_AFMF21StateChanged;
            }
            else if (GPU is IntelGPU intelGPU)
            {
                intelGPU.EnduranceGamingState += IntelGPU_EnduranceGamingState;
            }

            if (GPU.IsInitialized)
            {
                GPU.Start();
                Hooked?.Invoke(GPU);

                LogManager.LogInformation("Hooked DisplayAdapter: {0}", GPU.ToString());

                // a new or reconnected adapter gets the current graphics
                ApplyCurrentGraphics();
            }
        }

        private void GPUDisconnect(GPU GPU)
        {
            LogManager.LogInformation("Disconnecting DisplayAdapter {0}", GPU.ToString());

            if (currentGPU == GPU)
                Unhooked?.Invoke(GPU);

            GPU.ImageSharpeningChanged -= CurrentGPU_ImageSharpeningChanged;
            GPU.GPUScalingChanged -= CurrentGPU_GPUScalingChanged;
            GPU.IntegerScalingChanged -= CurrentGPU_IntegerScalingChanged;

            if (GPU is AMDGPU amdGPU)
            {
                amdGPU.RSRStateChanged -= CurrentGPU_RSRStateChanged;
                amdGPU.AFMFStateChanged -= CurrentGPU_AFMFStateChanged;
                amdGPU.AFMF21StateChanged -= CurrentGPU_AFMF21StateChanged;
            }
            else if (GPU is IntelGPU intelGPU)
            {
                intelGPU.EnduranceGamingState -= IntelGPU_EnduranceGamingState;
            }

            GPU.Stop();
        }

        private void DeviceManager_DisplayAdapterArrived(AdapterInformation adapterInformation)
        {
            // GPU is already part of the dictionary
            if (DisplayGPU.ContainsKey(adapterInformation))
                return;

            GPU? newGPU = null;

            if ((adapterInformation.Details.Description.Contains("Advanced Micro Devices") || adapterInformation.Details.Description.Contains("AMD")) && IsLoaded_ADLX)
            {
                newGPU = new AMDGPU(adapterInformation);
            }
            else if (adapterInformation.Details.Description.Contains("Intel") && IsLoaded_IGCL)
            {
                newGPU = new IntelGPU(adapterInformation);
            }
            else
            {
                newGPU = new UnknownGPU(adapterInformation);
                LogManager.LogError("Unsupported DisplayAdapter: {0}, VendorID:{1}, DeviceId:{2}", adapterInformation.Details.Description, adapterInformation.Details.VendorId, adapterInformation.Details.DeviceId);
            }

            if (!newGPU.IsInitialized)
            {
                LogManager.LogError("Failed to initialize DisplayAdapter: {0}, VendorID:{1}, DeviceId:{2}", adapterInformation.Details.Description, adapterInformation.Details.VendorId, adapterInformation.Details.DeviceId);
                return;
            }

            LogManager.LogInformation("Detected DisplayAdapter: {0}, VendorID:{1}, DeviceId:{2}", adapterInformation.Details.Description, adapterInformation.Details.VendorId, adapterInformation.Details.DeviceId);

            // Add to dictionary
            DisplayGPU.TryAdd(adapterInformation, newGPU);

            // request a reconciliation pass
            RequestReconcile();
        }

        private void MultimediaManager_PrimaryScreenChanged(DesktopScreen screen)
        {
            // store latest primary screen
            lock (_reconcileLock)
                _lastPrimaryScreen = screen;

            // request a reconciliation pass
            RequestReconcile();
        }

        private void RequestReconcile()
        {
            bool shouldReconcile;
            lock (_reconcileLock)
            {
                _reconcileRequested = true;

                shouldReconcile = !_reconcileRunning;

                if (shouldReconcile)
                    _reconcileRunning = true;
            }

            if (!shouldReconcile)
                return;

            _ = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        DesktopScreen? screen;
                        lock (_reconcileLock)
                        {
                            if (!_reconcileRequested)
                            {
                                _reconcileRunning = false;
                                return;
                            }

                            _reconcileRequested = false;
                            screen = _lastPrimaryScreen ?? ManagerFactory.multimediaManager.PrimaryDesktop;
                        }

                        if (screen is null)
                            continue;

                        TryConnectPrimaryGpu(screen);
                    }
                }
                catch
                {
                    // Best-effort: never let reconciliation crash background thread.
                    lock (_reconcileLock)
                        _reconcileRunning = false;
                }
            });
        }

        private void TryConnectPrimaryGpu(DesktopScreen screen)
        {
            // Map the primary screen to a GPU adapter.
            AdapterInformation? key = DisplayGPU.Keys.FirstOrDefault(a => a.Details.DeviceName == screen.screen?.DeviceName);
            if (key is null)
                return;

            if (!DisplayGPU.TryGetValue(key, out GPU? gpu) || gpu is null)
                return;

            LogManager.LogInformation("Retrieved DisplayAdapter: {0} for screen: {1}", gpu.ToString(), screen.ToString());

            if (currentGPU == gpu)
                return;

            if (currentGPU is not null)
                GPUDisconnect(currentGPU);

            GPUConnect(gpu);
        }

        private void DeviceManager_DisplayAdapterRemoved(AdapterInformation adapterInformation)
        {
            if (DisplayGPU.TryRemove(adapterInformation, out GPU? gpu))
            {
                GPUDisconnect(gpu);
                gpu.Dispose();
            }
        }

        public static GPU? GetCurrent()
        {
            return currentGPU;
        }

        private void CurrentGPU_RSRStateChanged(bool Supported, bool Enabled, int Sharpness)
        {
            if (!IsReady || !_gpuManagementEnabled)
                return;

            // a group without an override is left as the driver has it
            if (ManagerFactory.powerProfileManager.GetGraphics().RSR.Values is not RSROverride rsr || currentGPU is not AMDGPU amdGPU)
                return;

            if (Enabled != rsr.Enabled)
                amdGPU.SetRSR(rsr.Enabled);
            if (Sharpness != rsr.Sharpness)
                amdGPU.SetRSRSharpness(rsr.Sharpness);
        }

        private void CurrentGPU_AFMFStateChanged(bool Supported, bool Enabled)
        {
            if (!IsReady || !_gpuManagementEnabled)
                return;

            if (ManagerFactory.powerProfileManager.GetGraphics().AFMF.Values is not AFMFOverride afmf || currentGPU is not AMDGPU amdGPU)
                return;

            if (Enabled != afmf.Enabled)
                amdGPU.SetAFMF(afmf.Enabled);
        }

        private void CurrentGPU_AFMF21StateChanged(bool AlgorithmSupported, int Algorithm, int SearchMode, int PerformanceMode, int FastMotionResponse)
        {
            if (!IsReady || !_gpuManagementEnabled)
                return;

            if (ManagerFactory.powerProfileManager.GetGraphics().AFMF.Values is not AFMFOverride afmf || currentGPU is not AMDGPU amdGPU || !AlgorithmSupported)
                return;

            if (Algorithm != afmf.Algorithm)
                amdGPU.SetAFMFAlgorithm(afmf.Algorithm);
            if (SearchMode != afmf.SearchMode)
                amdGPU.SetAFMFSearchMode(afmf.SearchMode);
            if (PerformanceMode != afmf.PerformanceMode)
                amdGPU.SetAFMFPerformanceMode(afmf.PerformanceMode);
            if (FastMotionResponse != afmf.FastMotionResponse)
                amdGPU.SetAFMFFastMotionResponse(afmf.FastMotionResponse);
        }

        private void CurrentGPU_IntegerScalingChanged(bool Supported, bool Enabled)
        {
            if (!IsReady || !_gpuManagementEnabled)
                return;

            if (ManagerFactory.powerProfileManager.GetGraphics().IntegerScaling.Values is not IntegerScalingOverride integerScaling || currentGPU is null)
                return;

            if (Enabled != integerScaling.Enabled)
            {
                if (currentGPU.SetIntegerScaling(integerScaling.Enabled, integerScaling.Type) && integerScaling.Enabled)
                    appliedIntegerScalingType = integerScaling.Type;
            }
        }

        private void CurrentGPU_GPUScalingChanged(bool Supported, bool Enabled, int Mode)
        {
            if (!IsReady || !_gpuManagementEnabled)
                return;

            if (ManagerFactory.powerProfileManager.GetGraphics().Scaling.Values is not ScalingOverride scaling || currentGPU is null)
                return;

            if (Enabled != scaling.Enabled)
                currentGPU.SetGPUScaling(scaling.Enabled);
            if (Mode != scaling.ScalingMode)
                currentGPU.SetScalingMode(scaling.ScalingMode);
        }

        private void IntelGPU_EnduranceGamingState(bool Supported, ctl_3d_endurance_gaming_control_t Control, ctl_3d_endurance_gaming_mode_t Mode)
        {
            if (!IsReady || !_gpuManagementEnabled)
                return;

            // todo: use PowerProfileManager events
            PowerProfile? powerProfile = ManagerFactory.powerProfileManager.GetCurrent();
            if (powerProfile is null || currentGPU is not IntelGPU intelGPU)
                return;

            bool IntelEnduranceGamingEnabled = Control == ctl_3d_endurance_gaming_control_t.ON || Control == ctl_3d_endurance_gaming_control_t.AUTO;
            if (IntelEnduranceGamingEnabled != powerProfile.IntelEnduranceGamingEnabled)
                intelGPU.SetEnduranceGaming(powerProfile.IntelEnduranceGamingEnabled ? ctl_3d_endurance_gaming_control_t.AUTO : ctl_3d_endurance_gaming_control_t.OFF, (ctl_3d_endurance_gaming_mode_t)powerProfile.IntelEnduranceGamingPreset);
        }

        private void CurrentGPU_ImageSharpeningChanged(bool Enabled, int Sharpness)
        {
            if (!IsReady || !_gpuManagementEnabled)
                return;

            if (ManagerFactory.powerProfileManager.GetGraphics().RIS.Values is not RISOverride ris || currentGPU is null)
                return;

            if (Enabled != ris.Enabled)
                currentGPU.SetImageSharpening(ris.Enabled);
            if (Sharpness != ris.Sharpness)
                currentGPU.SetImageSharpeningSharpness(ris.Sharpness);
        }

        private void ProfileManager_Applied(Profile? profile, UpdateSource source)
        {
            if (!IsReady || currentGPU is null || profile is null)
                return;

            if (!_gpuManagementEnabled)
                return;

            try
            {
                if (!string.IsNullOrEmpty(profile.Executable) && currentGPU.HasPrebuiltShaderDownload(out bool perAppSupported) && perAppSupported)
                    currentGPU.SetPrebuiltShaderDownload(profile.Executable, profile.PrebuiltShaderDownloadEnabled);
            }
            catch { }
        }

        private void ApplyCurrentGraphics()
        {
            if (ManagerFactory.powerProfileManager.IsReady)
                ApplyGraphics(ManagerFactory.powerProfileManager.GetGraphics());
        }

        /// <summary>
        /// Applies the resolved graphics groups. A group without an override on any layer is left as the driver has it,
        /// EA's discard cleanup is retained on shutdown.
        /// </summary>
        private void ApplyGraphics(ResolvedGraphics graphics)
        {
            lock (_graphicsLock)
                ApplyGraphicsCore(graphics);
        }

        private void ApplyGraphicsCore(ResolvedGraphics graphics)
        {
            if (!IsReady || currentGPU is null)
                return;

            if (!_gpuManagementEnabled)
                return;

            _lastGraphics = graphics;
            try
            {
                // apply GPU Scaling
                // apply scaling mode
                if (graphics.Scaling.Values is ScalingOverride scaling)
                {
                    if (scaling.Enabled)
                    {
                        if (!currentGPU.GetGPUScaling())
                            currentGPU.SetGPUScaling(true);

                        if (currentGPU.GetScalingMode() != scaling.ScalingMode)
                            currentGPU.SetScalingMode(scaling.ScalingMode);
                    }
                    else if (currentGPU.GetGPUScaling())
                    {
                        currentGPU.SetGPUScaling(false);
                    }
                }

                // apply RSR / AFMF
                if (currentGPU is AMDGPU amdGPU)
                {
                    if (graphics.RSR.Values is RSROverride rsr)
                    {
                        if (rsr.Enabled)
                        {
                            if (!amdGPU.GetRSR())
                                amdGPU.SetRSR(true);

                            if (amdGPU.GetRSRSharpness() != rsr.Sharpness)
                                amdGPU.SetRSRSharpness(rsr.Sharpness);
                        }
                        else if (amdGPU.GetRSR())
                        {
                            amdGPU.SetRSR(false);
                        }
                    }

                    if (graphics.AFMF.Values is AFMFOverride afmf)
                    {
                        if (afmf.Enabled)
                        {
                            if (!amdGPU.GetAFMF())
                                amdGPU.SetAFMF(true);

                            if (!amdGPU.GetAntiLag())
                                amdGPU.SetAntiLag(true);

                            // apply AFMF 2.1 sub-controls when supported
                            if (amdGPU.GetAFMFAlgorithmSupport())
                            {
                                if (amdGPU.GetAFMFAlgorithm() != afmf.Algorithm)
                                    amdGPU.SetAFMFAlgorithm(afmf.Algorithm);
                                if (amdGPU.GetAFMFSearchMode() != afmf.SearchMode)
                                    amdGPU.SetAFMFSearchMode(afmf.SearchMode);
                                if (amdGPU.GetAFMFPerformanceMode() != afmf.PerformanceMode)
                                    amdGPU.SetAFMFPerformanceMode(afmf.PerformanceMode);
                                if (amdGPU.GetAFMFFastMotionResponse() != afmf.FastMotionResponse)
                                    amdGPU.SetAFMFFastMotionResponse(afmf.FastMotionResponse);
                            }
                        }
                        else if (amdGPU.GetAFMF())
                        {
                            amdGPU.SetAFMF(false);
                        }
                    }
                }

                // apply Integer Scaling
                if (graphics.IntegerScaling.Values is IntegerScalingOverride integerScaling)
                {
                    if (integerScaling.Enabled)
                    {
                        // a type change while enabled needs a new set too
                        if ((!currentGPU.GetIntegerScaling() || appliedIntegerScalingType != integerScaling.Type)
                            && currentGPU.SetIntegerScaling(true, integerScaling.Type))
                            appliedIntegerScalingType = integerScaling.Type;
                    }
                    else if (currentGPU.GetIntegerScaling())
                    {
                        currentGPU.SetIntegerScaling(false, 0);
                    }
                }

                // apply image sharpening
                if (graphics.RIS.Values is RISOverride ris)
                {
                    if (ris.Enabled)
                    {
                        if (!currentGPU.GetImageSharpening())
                            currentGPU.SetImageSharpening(true);

                        if (currentGPU.GetImageSharpeningSharpness() != ris.Sharpness)
                            currentGPU.SetImageSharpeningSharpness(ris.Sharpness);
                    }
                    else if (currentGPU.GetImageSharpening())
                    {
                        currentGPU.SetImageSharpening(false);
                    }
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError("Failed to apply profile graphics: {0}", ex.Message);
            }
        }

        // todo: moveme
        private void ProfileManager_Updated(Profile profile, UpdateSource source, bool isCurrent)
        {
            ProcessEx.SetAppCompatFlag(profile.Path, ProcessEx.DisabledMaximizedWindowedValue, !profile.FullScreenOptimization);
            ProcessEx.SetAppCompatFlag(profile.Path, ProcessEx.HighDPIAwareValue, !profile.HighDPIAware);
        }
    }
}
