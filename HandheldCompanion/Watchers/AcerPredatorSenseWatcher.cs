using HandheldCompanion.Shared;
using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Collections.Generic;
using System.Management;
using System.Timers;
using Windows.Management.Deployment;
using DeploymentPackageStatus = Windows.Management.Deployment.PackageStatus;

namespace HandheldCompanion.Watchers
{
    /// <summary>Predator Sense for Handheld on the Atlas 8 (PA08-I51).</summary>
    /// <remarks>
    /// Targets are the attended 2026-10-27 disable set from LibHandheld's Acer OEM_INPUT_AND_DISABLE.md:
    /// ten services, three root tasks and two MSIX packages. Stopping processes and services alone is not
    /// enough, because Handheld.Widget is a Game Bar widget that Windows activates again after sign-in, so
    /// both packages are disabled with the package Disabled status, which keeps their files installed.
    /// The controller's dedicated keyboard leaf is disabled with them: it sends Win+Tab on a front-left hold
    /// and F22 on a front-right hold for Predator Sense. It refuses a normal disable, so pnputil forces it,
    /// which applies at the next restart. Only that exact collection under the built-in controller is
    /// changed, never the composite parent or a shared keyboard driver.
    /// </remarks>
    public class AcerPredatorSenseWatcher : ISpaceWatcher
    {
        private static readonly List<string> packageFamilies = new()
        {
            "ULICTekInc.PredatorSenseforHandHeld_nt9dgb7efx6bt",
            "ULICTekInc.PredatorSenseforHandHeldWidget_nt9dgb7efx6bt"
        };

        // Instance suffixes are machine-local; the collection is resolved by its exact device ID prefix.
        private const string KeyboardDeviceId = @"HID\VID_0502&PID_F901&MI_02&COL01\";
        private static readonly Guid KeyboardClassGuid = new("4d36e96b-e325-11ce-bfc1-08002be10318");
        private const int ProblemDisabled = 22;

        public AcerPredatorSenseWatcher()
        {
            serviceNames = new()
            {
                "AASHHSvc", "AcerCCAgentSvis", "AcerDeviceEnablingServiceV2", "AcerHandheld.Service",
                "AcerLightingServiceHH", "AcerORDService", "AcerServiceSvc", "AFZsvc", "ALSSvc", "UEIPSvc"
            };
            taskNames = new() { "PredatorHandheldLauncher", "UEIPInvitation", "UbtFrameworkService" };
            executableNames = new() { "Handheld.Desktop", "Handheld.Widget" };

            // set notification
            notification = new(
                Properties.Resources.Hint_AcerPredatorSenseCheck,
                Properties.Resources.Hint_AcerPredatorSenseCheckDesc,
                string.Empty,
                InfoBarSeverity.Warning);

            // prepare timer
            watchdogTimer = new Timer(4000);
            watchdogTimer.Elapsed += WatchdogTimer_Elapsed;
        }

        public override void Enable()
        {
            RestartRequired = false;

            // Allow package activation again before the services that launch it come back.
            SetPackagesDisabled(false);
            SetKeyboardDisabled(false);
            base.Enable();
        }

        public override void Disable()
        {
            RestartRequired = false;

            // Block package activation first so the widget cannot return once its process is stopped.
            SetPackagesDisabled(true);
            SetKeyboardDisabled(true);
            base.Disable();
        }

        private void SetKeyboardDisabled(bool disabled)
        {
            try
            {
                using ManagementObjectSearcher searcher = new(@"root\CIMV2",
                    @"SELECT PNPDeviceID, ClassGuid, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'HID\\VID[_]0502&PID[_]F901&MI[_]02&COL01\\%'");

                foreach (ManagementBaseObject device in searcher.Get())
                {
                    using (device)
                    {
                        string? instanceId = device["PNPDeviceID"] as string;
                        if (string.IsNullOrEmpty(instanceId) || !instanceId.StartsWith(KeyboardDeviceId, StringComparison.OrdinalIgnoreCase))
                            continue;

                        // Only the keyboard-class leaf; never a sibling collection of the same interface.
                        if (!Guid.TryParse(device["ClassGuid"] as string, out Guid classGuid) || classGuid != KeyboardClassGuid)
                            continue;

                        // A change pending restart reports neither state, so only a settled state is skipped.
                        int problem = Convert.ToInt32(device["ConfigManagerErrorCode"]);
                        if (disabled ? problem == ProblemDisabled : problem == 0)
                            continue;

                        bool rebootRequired;
                        bool success = disabled
                            ? PnPUtil.ForceDisableDevice(instanceId, out rebootRequired)
                            : PnPUtil.EnableDevice(instanceId, out rebootRequired);

                        // An in-use leaf keeps its state until restart even after an accepted change, and
                        // pnputil's text is localized, so the device's own state decides.
                        if (success && !rebootRequired)
                            rebootRequired = IsDisabled(instanceId) != disabled;

                        RestartRequired |= rebootRequired;

                        if (success)
                            LogManager.LogInformation("Predator Sense keyboard {0} {1}{2}", instanceId, disabled ? "disabled" : "enabled", rebootRequired ? " after restart" : string.Empty);
                        else
                            LogManager.LogError("Failed to {0} Predator Sense keyboard {1}", disabled ? "disable" : "enable", instanceId);
                    }
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError("Failed to change the Predator Sense keyboard: {0}", ex.Message);
            }
        }

        private static bool IsDisabled(string instanceId)
        {
            string escaped = instanceId.Replace(@"\", @"\\").Replace("'", @"\'");
            using ManagementObjectSearcher searcher = new(@"root\CIMV2",
                $"SELECT ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPDeviceID = '{escaped}'");

            foreach (ManagementBaseObject device in searcher.Get())
            {
                using (device)
                    return Convert.ToInt32(device["ConfigManagerErrorCode"]) == ProblemDisabled;
            }

            return false;
        }

        private static void SetPackagesDisabled(bool disabled)
        {
            try
            {
                PackageManager packageManager = new();
                foreach (string family in packageFamilies)
                {
                    foreach (Windows.ApplicationModel.Package package in packageManager.FindPackagesForUser(string.Empty, family))
                    {
                        try
                        {
                            if (package.Status.Disabled == disabled)
                                continue;

                            // Only the Disabled bit changes; other package status flags are retained.
                            if (disabled)
                                packageManager.SetPackageStatus(package.Id.FullName, DeploymentPackageStatus.Disabled);
                            else
                                packageManager.ClearPackageStatus(package.Id.FullName, DeploymentPackageStatus.Disabled);

                            LogManager.LogInformation("Predator Sense package {0} {1}", package.Id.FullName, disabled ? "disabled" : "enabled");
                        }
                        catch (Exception ex)
                        {
                            LogManager.LogError("Failed to change Predator Sense package {0}: {1}", package.Id.FullName, ex.Message);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError("Failed to enumerate Predator Sense packages: {0}", ex.Message);
            }
        }

        public override void Start()
        {
            watchdogTimer?.Start();
            base.Start();
        }

        public override void Stop()
        {
            watchdogTimer?.Stop();
            base.Stop();
        }

        private void WatchdogTimer_Elapsed(object? sender, ElapsedEventArgs e)
        {
            bool status = IsRunning;
            if (status != prevStatus)
            {
                prevStatus = status;
                UpdateStatus(status);
            }
        }
    }
}
