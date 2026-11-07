using HandheldCompanion.Devices;
using HandheldCompanion.Misc;
using HandheldCompanion.Processors;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace HandheldCompanion.Managers
{
    public class PowerProfileManager : IManager
    {
        private object profileLock = new();
        private readonly object profileTransitionLock = new();
        private PowerProfile? currentProfile;
        private bool streamingPowerOverride;

        public ConcurrentDictionary<Guid, PowerProfile> profiles = [];

        public PowerProfileManager()
        {
            // initialize path
            ManagerPath = Path.Combine(App.SettingsPath, "powerprofiles");

            // create path
            if (!Directory.Exists(ManagerPath))
                Directory.CreateDirectory(ManagerPath);
        }

        public override void Start()
        {
            if (Status.HasFlag(ManagerStatus.Initializing) || Status.HasFlag(ManagerStatus.Initialized))
                return;

            base.PrepareStart();

            // process existing profiles
            string[] fileEntries = Directory.GetFiles(ManagerPath, "*.json", SearchOption.AllDirectories);
            foreach (var fileName in fileEntries)
                ProcessProfile(fileName);

            foreach (PowerProfile profile in IDevice.GetCurrent().DevicePowerProfiles)
            {
                if ((profile.Default || profile.DeviceDefault) && !profiles.ContainsKey(profile.Guid))
                    UpdateOrCreateProfile(profile, UpdateSource.Serializer);
            }

            // manage events
            SystemManager.Initialized += SystemManager_Initialized;

            // raise events
            if (SystemManager.IsInitialized)
                SystemManager_Initialized();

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

            switch (ManagerFactory.platformManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.platformManager.Initialized += PlatformManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QueryPlatforms();
                    break;
            }

            base.Start();
        }

        private void SystemManager_Initialized()
        {
            // manage events
            SystemManager.PowerLineStatusChanged += SystemManager_PowerLineStatusChanged;

            SystemManager_PowerLineStatusChanged(SystemInformation.PowerStatus.PowerLineStatus, SystemInformation.PowerStatus.PowerLineStatus);
        }

        private void QueryPlatforms()
        {
            // manage events
            PlatformManager.LibreHardware.CPUTemperatureChanged += LibreHardwareMonitor_CpuTemperatureChanged;
            PlatformManager.LibreHardware.GPUTemperatureChanged += LibreHardwareMonitor_GpuTemperatureChanged;
        }

        private void PlatformManager_Initialized()
        {
            QueryPlatforms();
        }

        private void QueryProfile()
        {
            // manage events
            ManagerFactory.profileManager.Applied += ProfileManager_Applied;
            ManagerFactory.profileManager.Discarded += ProfileManager_Discarded;

            ProfileManager_Applied(ManagerFactory.profileManager.GetCurrent(), UpdateSource.Background);
        }

        private void ProfileManager_Initialized()
        {
            QueryProfile();
        }

        private void SettingsManager_Initialized()
        {
            QuerySettings();
        }

        private void QuerySettings()
        {
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

            // raise events
            SettingsManager_SettingValueChanged("ConfigurableTDPOverrideDown", ManagerFactory.settingsManager.GetString("ConfigurableTDPOverrideDown"), false, true);
            SettingsManager_SettingValueChanged("ConfigurableTDPOverrideUp", ManagerFactory.settingsManager.GetString("ConfigurableTDPOverrideUp"), false, true);
        }

        public override void Stop()
        {
            if (Status.HasFlag(ManagerStatus.Halting) || Status.HasFlag(ManagerStatus.Halted))
                return;

            base.PrepareStop();

            // manage events
            PlatformManager.LibreHardware.CPUTemperatureChanged -= LibreHardwareMonitor_CpuTemperatureChanged;
            PlatformManager.LibreHardware.GPUTemperatureChanged -= LibreHardwareMonitor_GpuTemperatureChanged;
            ManagerFactory.profileManager.Applied -= ProfileManager_Applied;
            ManagerFactory.profileManager.Discarded -= ProfileManager_Discarded;
            ManagerFactory.profileManager.Initialized -= ProfileManager_Initialized;
            SystemManager.Initialized -= SystemManager_Initialized;
            SystemManager.PowerLineStatusChanged -= SystemManager_PowerLineStatusChanged;
            ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;

            base.Stop();
        }

        private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            // Only process relevant setting names.
            if (name != "ConfigurableTDPOverrideDown" && name != "ConfigurableTDPOverrideUp")
                return;

            if (value is null)
                return;

            double threshold = Convert.ToDouble(value);

            // Define the condition based on the setting name.
            Func<double, double, bool> shouldUpdate = name == "ConfigurableTDPOverrideDown"
                ? ((current, limit) => current < limit)
                : ((current, limit) => current > limit);

            foreach (PowerProfile profile in profiles.Values)
            {
                bool updated = false;

                // Prevent null reference if TDPOverrideValues is null.
                if (profile.TDPOverrideValues == null)
                    continue;

                /*
                if (profile.IsDeviceDefault())
                    continue;
                */

                // Loop through all override values
                for (int i = 0; i < profile.TDPOverrideValues.Length; i++)
                {
                    // PL2 has its own ceiling where the device declares one
                    double limit = name == "ConfigurableTDPOverrideUp" && i == (int)PowerType.Fast
                        ? PerformanceManager.GetBoostTDP(threshold)
                        : threshold;

                    if (shouldUpdate(profile.TDPOverrideValues[i], limit))
                    {
                        profile.TDPOverrideValues[i] = limit;
                        updated = true;
                    }
                }

                if (updated)
                    UpdateOrCreateProfile(profile, UpdateSource.Background);
            }
        }

        private void LibreHardwareMonitor_CpuTemperatureChanged(float? value)
        {
            UpdateSoftwareFan();
        }

        private void LibreHardwareMonitor_GpuTemperatureChanged(float? value)
        {
            if (GPUManager.GetCurrent()?.IsEmbedded() ?? false)
                UpdateSoftwareFan();
        }

        private void UpdateSoftwareFan()
        {
            float? temperature = PlatformManager.LibreHardware.GetCPUTemperature();
            if (GPUManager.GetCurrent()?.IsEmbedded() ?? false)
            {
                float? gpuTemperature = PlatformManager.LibreHardware.GetGPUTemperature();
                if (gpuTemperature.HasValue && (!temperature.HasValue || gpuTemperature > temperature))
                    temperature = gpuTemperature;
            }

            lock (profileLock)
            {
                if (currentProfile is null || currentProfile.FanProfile is null || !temperature.HasValue)
                    return;

                // update fan profile
                currentProfile.FanProfile.SetTemperature(temperature.Value);

                switch (currentProfile.FanProfile.fanMode)
                {
                    default:
                    case FanMode.Hardware:
                        return;
                    case FanMode.Software:
                        double fanSpeed = currentProfile.FanProfile.GetFanSpeed();
                        IDevice.GetCurrent().SetFanDuty(fanSpeed);
                        return;
                }
            }
        }

        private void SystemManager_PowerLineStatusChanged(PowerLineStatus prevPowerLineStatus, PowerLineStatus powerLineStatus)
        {
            if (!ManagerFactory.profileManager.IsReady)
                return;

            // Get current profile
            Profile profile = ManagerFactory.profileManager.GetCurrent();
            ProfileManager_Applied(profile, UpdateSource.Background);
        }

        private void ApplyProfile(PowerProfile profile, UpdateSource source)
        {
            lock (profileTransitionLock)
            {
                lock (profileLock)
                    currentProfile = profile;

                // apply device-specific power profile behavior before other subscribers
                IDevice.GetCurrent().PowerProfileManager_Applied(profile, source);

                Applied?.Invoke(profile, source);

                LogManager.LogInformation("Power profile {0} applied", profile.Name);
            }
        }

        private void ProfileManager_Applied(Profile profile, UpdateSource source)
        {
            lock (profileTransitionLock)
            {
                // Get the power status
                PowerStatus powerStatus = SystemInformation.PowerStatus;

                // Get the power profile
                int powerLineStatus;
                lock (profileLock)
                    powerLineStatus = streamingPowerOverride ? (int)PowerLineStatus.Offline : (int)powerStatus.PowerLineStatus;

                PowerProfile powerProfile = GetProfile(profile.PowerProfiles[powerLineStatus]);
                if (powerProfile is null)
                    return;

                ApplyProfile(powerProfile, source);
            }
        }

        private void ProfileManager_Discarded(Profile profile, bool swapped, Profile nextProfile)
        {
            lock (profileTransitionLock)
            {
                PowerProfile? powerProfile;
                lock (profileLock)
                {
                    powerProfile = currentProfile;
                    currentProfile = null;
                }

                if (powerProfile is null)
                    return;

                // don't bother discarding settings, new one will be enforce shortly
                Discarded?.Invoke(powerProfile, swapped);
            }
        }

        private void ProcessProfile(string fileName)
        {
            PowerProfile? profile = null;

            try
            {
                string rawName = Path.GetFileNameWithoutExtension(fileName);
                if (string.IsNullOrEmpty(rawName))
                    throw new Exception("Profile has an incorrect file name.");

                string outputraw = File.ReadAllText(fileName);
                JObject jObject = JObject.Parse(outputraw);

                // latest pre-versionning release
                Version version = new("0.15.0.4");
                if (jObject.TryGetValue("Version", out var value))
                    version = new Version(value.ToString());

                profile = JsonConvert.DeserializeObject<PowerProfile>(outputraw, new JsonSerializerSettings
                {
                    TypeNameHandling = TypeNameHandling.All
                });
            }
            catch (Exception ex)
            {
                LogManager.LogError("Could not parse power profile: {0}. {1}", fileName, ex.Message);
            }

            // failed to parse
            if (profile is null || profile.Name is null)
            {
                LogManager.LogError("Failed to parse power profile: {0}", fileName);
                return;
            }

            // store fileName (needed for rename-safe serialization)
            profile.FileName = Path.GetFileName(fileName);

            UpdateOrCreateProfile(profile, UpdateSource.Serializer);
        }

        public void UpdateOrCreateProfile(PowerProfile profile, UpdateSource source)
        {
            if (string.IsNullOrWhiteSpace(profile.Name))
                return;

            switch (source)
            {
                case UpdateSource.Serializer:
                    LogManager.LogInformation("Loaded power profile: {0}", profile.Name);
                    break;

                default:
                    LogManager.LogInformation("Attempting to update/create power profile: {0}", profile.Name);
                    break;
            }

            // update database
            profiles[profile.Guid] = profile;

            // raise event
            Updated?.Invoke(profile, source);

            if (source == UpdateSource.Serializer)
                return;

            lock (profileTransitionLock)
            {
                // warn owner
                bool isCurrent;
                lock (profileLock)
                    isCurrent = profile.Guid == currentProfile?.Guid;

                if (isCurrent)
                    ApplyProfile(profile, source);
            }

            // serialize profile
            SerializeProfile(profile);
        }

        public string GetProfileName(string nameTemplate)
        {
            string template = (nameTemplate ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(template))
                template = "Manual mode {0}";

            bool hasPlaceholder = template.Contains("{0}");

            // Build a case-insensitive set of existing filenames (current + disk)
            HashSet<string> existingFiles = new(StringComparer.OrdinalIgnoreCase);

            foreach (PowerProfile p in profiles.Values)
                existingFiles.Add(p.GetFileName());

            foreach (string path in Directory.GetFiles(ManagerPath, "*.json", SearchOption.TopDirectoryOnly))
                existingFiles.Add(Path.GetFileName(path));

            int idx = 1;
            while (true)
            {
                string candidateName = hasPlaceholder ? string.Format(template, idx) : $"{template} {idx}";
                string candidateFile = $"{FileUtils.MakeValidFileName(candidateName)}.json";
                if (string.IsNullOrWhiteSpace(candidateFile) || candidateFile.Equals(".json", StringComparison.OrdinalIgnoreCase))
                    candidateFile = $"Manual mode {idx}.json";

                if (!existingFiles.Contains(candidateFile))
                    return candidateName;

                idx++;
            }
        }

        public bool Contains(Guid guid)
        {
            return profiles.ContainsKey(guid);
        }

        public bool Contains(PowerProfile profile)
        {
            return profiles.ContainsKey(profile.Guid);
        }

        public PowerProfile GetProfile(Guid guid)
        {
            if (profiles.TryGetValue(guid, out var profile))
                return profile;

            return GetDefault();
        }

        private bool HasDefault()
        {
            return profiles.Values.Count(a => a.Default && a.Guid == Guid.Empty) != 0;
        }

        public PowerProfile GetDefault()
        {
            if (HasDefault())
                return profiles.Values.FirstOrDefault(a => a.Default && a.Guid == Guid.Empty) ?? new PowerProfile();

            return new PowerProfile();
        }

        public PowerProfile GetCurrent()
        {
            if (!Monitor.TryEnter(profileLock, TimeSpan.FromSeconds(2)))
                return GetDefault();

            try
            {
                if (currentProfile is not null)
                    return currentProfile;

                return GetDefault();
            }
            finally
            {
                Monitor.Exit(profileLock);
            }
        }

        public void SetStreamingPowerOverride(bool enabled)
        {
            lock (profileTransitionLock)
            {
                lock (profileLock)
                {
                    if (streamingPowerOverride == enabled)
                        return;

                    streamingPowerOverride = enabled;
                }

                if (ManagerFactory.profileManager.IsReady)
                    ProfileManager_Applied(ManagerFactory.profileManager.GetCurrent(), UpdateSource.Background);
            }
        }

        public void SerializeProfile(PowerProfile profile)
        {
            // prepare for writing
            string profilePath = Path.Combine(ManagerPath, profile.GetFileName());

            // update profile version to current build
            profile.Version = App.CurrentVersion;

            var jsonString = JsonConvert.SerializeObject(profile, Formatting.Indented, new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.All
            });

            try
            {
                // delete old file if fileName has changed (rename scenario)
                if (!string.IsNullOrEmpty(profile.FileName) &&
                    !profile.FileName.Equals(profile.GetFileName(), StringComparison.InvariantCultureIgnoreCase))
                {
                    string oldPath = Path.Combine(ManagerPath, profile.FileName);
                    File.Delete(oldPath);
                }

                if (FileUtils.IsFileWritable(profilePath))
                {
                    // update profile filename
                    profile.FileName = profile.GetFileName();

                    File.WriteAllText(profilePath, jsonString);
                }
            }
            catch { }
        }

        public void DeleteProfile(PowerProfile profile)
        {
            string profilePath = Path.Combine(ManagerPath, profile.GetFileName());

            if (profiles.ContainsKey(profile.Guid))
            {
                lock (profileTransitionLock)
                {
                    profiles.Remove(profile.Guid, out _);

                    // raise event
                    Discarded?.Invoke(profile, false);

                    // raise event(s)
                    Deleted?.Invoke(profile);
                }

                // send toast
                // todo: localize me
                ToastManager.SendToast(new ToastRequest
                {
                    Title = $"Power Profile {profile.FileName} deleted",
                    ActivationCommand = "OpenPerformancePage"
                });

                LogManager.LogInformation("Deleted power profile {0}", profilePath);

                // actually delete the file
                FileUtils.FileDelete(profilePath);
            }
        }

        public PowerProfile CloneProfile(PowerProfile source)
        {
            // Deep clone the profile by serializing and deserializing
            string json = JsonConvert.SerializeObject(source);
            return JsonConvert.DeserializeObject<PowerProfile>(json) ?? new PowerProfile();
        }

        #region events
        public event DeletedEventHandler? Deleted;
        public delegate void DeletedEventHandler(PowerProfile profile);

        public event UpdatedEventHandler? Updated;
        public delegate void UpdatedEventHandler(PowerProfile profile, UpdateSource source);

        public event AppliedEventHandler? Applied;
        public delegate void AppliedEventHandler(PowerProfile profile, UpdateSource source);

        public event DiscardedEventHandler? Discarded;
        public delegate void DiscardedEventHandler(PowerProfile profile, bool swapped);
        #endregion
    }
}
