using iNKORE.UI.WPF.Modern.Controls;
using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using System;
using System.Diagnostics;

namespace HandheldCompanion.Notifications
{
    public class PawnIONotInstalledNotification : Notification
    {
        public PawnIONotInstalledNotification() : base(
            Properties.Resources.Hint_PawnIOMissing,
            Properties.Resources.Hint_PawnIOMissingDesc,
            Properties.Resources.Hint_PawnIOHelp,
            InfoBarSeverity.Warning)
        { }

        public override void Execute()
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://pawnio.eu/") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                LogManager.LogError("Could not open PawnIO help: {0}", ex);
                ManagerFactory.notificationManager.Add(new Notification(Title, Properties.Resources.Hint_PawnIOHelpFailed));
            }
        }
    }
}
