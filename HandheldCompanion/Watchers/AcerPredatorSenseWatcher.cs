using HandheldCompanion.Shared;
using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Collections.Generic;
using System.Timers;
using Windows.Management.Deployment;
using DeploymentPackageStatus = Windows.Management.Deployment.PackageStatus;

namespace HandheldCompanion.Watchers
{
    /// <summary>Predator Sense for Handheld on the Atlas 7/8 (PA07-I51/PA08-I51).</summary>
    /// <remarks>
    /// Targets are the attended 2026-10-27 disable set from LibHandheld's Acer OEM_INPUT_AND_DISABLE.md:
    /// ten services, three root tasks and two MSIX packages. Stopping processes and services alone is not
    /// enough, because Handheld.Widget is a Game Bar widget that Windows activates again after sign-in, so
    /// both packages are disabled with the package Disabled status, which keeps their files installed.
    /// The controller keyboard stays enabled. Its Win+Tab and F22 hold inputs are intercepted through
    /// the device's OEMChords, alongside the independent HID short-tap events.
    /// </remarks>
    public class AcerPredatorSenseWatcher : ISpaceWatcher
    {
        private static readonly List<string> packageFamilies = new()
        {
            "ULICTekInc.PredatorSenseforHandHeld_nt9dgb7efx6bt",
            "ULICTekInc.PredatorSenseforHandHeldWidget_nt9dgb7efx6bt"
        };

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
            base.Enable();
        }

        public override void Disable()
        {
            RestartRequired = false;

            // Block package activation first so the widget cannot return once its process is stopped.
            SetPackagesDisabled(true);
            base.Disable();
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
