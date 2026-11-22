using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using HandheldCompanion.Views;
using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace HandheldCompanion.Notifications
{
    public class SteamInputsNotification : Notification
    {
        private int executing;

        public SteamInputsNotification() : base(
            Properties.Resources.Hint_SteamInput,
            Properties.Resources.Hint_SteamInputDesc,
            Properties.Resources.Hint_SteamInputAction,
            InfoBarSeverity.Warning)
        { }

        public override async void Execute()
        {
            if (Interlocked.Exchange(ref executing, 1) != 0)
                return;

            Notification? progress = null;
            try
            {
                if (!ManagerFactory.platformManager.IsReady)
                    throw new InvalidOperationException("Steam platform is not ready.");

                ContentDialogResult result = await new Dialog(MainWindow.GetCurrent())
                {
                    Title = Properties.Resources.Hint_SteamInput,
                    Content = Properties.Resources.Hint_SteamRecoveryConfirm,
                    PrimaryButtonText = Properties.Resources.Hint_SteamInputAction,
                    CloseButtonText = Properties.Resources.Dialog_No,
                    DefaultButton = ContentDialogButton.Close
                }.ShowAsync();
                if (result != ContentDialogResult.Primary)
                    return;

                progress = new Notification(Title, Properties.Resources.Hint_SteamRecoveryProgress) { IsIndeterminate = true };
                ManagerFactory.notificationManager.Add(progress);
                await Task.Run(async () =>
                {
                    if (!PlatformManager.Steam.StopProcess())
                        throw new InvalidOperationException("Steam could not be stopped.");
                    await WaitForSteam(false);
                    try
                    {
                        if (!PlatformManager.Steam.SetUseSteamControllerConfigValue(0))
                            throw new InvalidOperationException("Steam configuration could not be saved.");
                    }
                    finally
                    {
                        if (!PlatformManager.Steam.StartProcess())
                            throw new InvalidOperationException("Steam could not be restarted.");
                    }
                    await WaitForSteam(true);
                });
                ManagerFactory.notificationManager.Discard(this);
            }
            catch (Exception ex)
            {
                LogManager.LogError("Steam Input recovery failed: {0}", ex);
                ManagerFactory.notificationManager.Add(new Notification(Title, Properties.Resources.Hint_SteamRecoveryFailed));
            }
            finally
            {
                if (progress is not null)
                    ManagerFactory.notificationManager.Discard(progress);
                Interlocked.Exchange(ref executing, 0);
            }
        }

        private static async Task WaitForSteam(bool running)
        {
            Stopwatch timeout = Stopwatch.StartNew();
            while (PlatformManager.Steam.IsRunning != running)
            {
                if (timeout.Elapsed > TimeSpan.FromSeconds(15))
                    throw new TimeoutException("Timed out waiting for Steam.");
                await Task.Delay(250);
            }
        }
    }
}
