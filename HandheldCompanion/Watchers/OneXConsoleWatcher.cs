using HandheldCompanion.Shared;
using iNKORE.UI.WPF.Modern.Controls;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.TaskScheduler;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Timers;

namespace HandheldCompanion.Watchers
{
    public class OneXConsoleWatcher : ISpaceWatcher
    {
        private static readonly string SettingsDatabase = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "gamerzone", "db", "core.db");
        private static readonly string ExecutablePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OneXConsole", "OneXConsole.exe");

        // OneXConsole is optional on OneXPlayer devices, only watch it where it is installed
        public static bool IsInstalled => File.Exists(ExecutablePath);

        public OneXConsoleWatcher()
        {
            taskNames = new() { "OneXConsole" };
            executableNames = new() { "OneXConsole", "CompatLayerCT" };
            notification = new(
                Properties.Resources.Hint_OneXConsoleCheck,
                Properties.Resources.Hint_OneXConsoleCheckDesc,
                string.Empty,
                InfoBarSeverity.Warning);

            watchdogTimer = new Timer(4000);
            watchdogTimer.Elapsed += WatchdogTimer_Elapsed;
        }

        public override void Enable()
        {
            SetAutoStartup(true);
            // OneXConsole deletes this task when autostart is off, but --startupHidden skips recreating it.
            if (!GetTasks().Any())
                CreateStartupTask();

            base.Enable();
            if (!HasProcesses() && File.Exists(ExecutablePath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(ExecutablePath, "--startupHidden") { UseShellExecute = true })?.Dispose();
                }
                catch (Exception ex)
                {
                    LogManager.LogError("Failed to start OneXConsole: {0}", ex.Message);
                }
            }
        }

        public override void Disable()
        {
            // Stop OneXConsole first so it cannot overwrite the setting when it exits.
            base.Disable();
            SetAutoStartup(false);
        }

        private static void CreateStartupTask()
        {
            string startupScript = Path.Combine(Path.GetDirectoryName(ExecutablePath)!, "resources", "resources", "tools", "OneXConsoleStartup.vbs");
            if (!File.Exists(startupScript))
                return;

            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            string? userSid = identity.User?.Value;
            if (string.IsNullOrEmpty(userSid))
                return;

            try
            {
                using TaskService taskService = new();
                using TaskDefinition definition = taskService.NewTask();
                definition.RegistrationInfo.Author = "OneXConsole";
                definition.Principal.UserId = userSid;
                definition.Principal.LogonType = TaskLogonType.InteractiveToken;
                definition.Principal.RunLevel = TaskRunLevel.Highest;
                definition.Triggers.Add(new LogonTrigger());
                definition.Settings.DisallowStartIfOnBatteries = false;
                definition.Settings.StopIfGoingOnBatteries = false;
                definition.Settings.StartWhenAvailable = true;
                definition.Settings.MultipleInstances = TaskInstancesPolicy.IgnoreNew;
                definition.Settings.Priority = ProcessPriorityClass.Normal;
                definition.Actions.Add(new ExecAction("wscript.exe", $"\"{startupScript}\""));
                using var task = taskService.RootFolder.RegisterTaskDefinition("OneXConsole", definition,
                    TaskCreation.CreateOrUpdate, userSid, null, TaskLogonType.InteractiveToken);
                LogManager.LogInformation("OneXConsole startup task created");
            }
            catch (Exception ex)
            {
                LogManager.LogError("Failed to create OneXConsole startup task: {0}", ex.Message);
            }
        }

        // This preference is authoritative: OneXConsole syncs its scheduled task from it on launch.
        private static void SetAutoStartup(bool enabled)
        {
            if (!File.Exists(SettingsDatabase))
                return;

            try
            {
                SqliteConnectionStringBuilder options = new()
                {
                    DataSource = SettingsDatabase,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false,
                    DefaultTimeout = 5
                };
                using SqliteConnection connection = new(options.ToString());
                connection.Open();
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "UPDATE setting SET autoStartup = $value";
                command.Parameters.AddWithValue("$value", enabled ? 1 : 0);
                int rows = command.ExecuteNonQuery();
                LogManager.LogInformation("OneXConsole autoStartup set to {0} ({1} row(s))", enabled, rows);
            }
            catch (Exception ex)
            {
                LogManager.LogError("Failed to update OneXConsole autoStartup setting: {0}", ex.Message);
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
