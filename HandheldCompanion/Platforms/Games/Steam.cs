using GameLib.Core;
using GameLib.Plugin.Steam;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using HandheldCompanion.Watchers;
using Microsoft.Win32;
using Nefarius.Utilities.DeviceManagement.Drivers;
using Nefarius.Utilities.DeviceManagement.PnP;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Timers;

namespace HandheldCompanion.Platforms.Games;

public class Steam : IPlatform
{
    private readonly RegistryWatcher SteamActiveUserWatcher = new(WatchedRegistry.CurrentUser, @"SOFTWARE\\Valve\\Steam\\ActiveProcess\\", "ActiveUser");
    private FileSystemWatcher SteamActiveUserFileWatcher = new();
    private Timer? debounceTimer;

    private readonly int SteamAppsId = 413080;
    private SteamWatcher steamWatcher = new SteamWatcher();

    // GameLib
    private SteamLauncher steamLauncher = new(new LauncherOptions());
    public override string Name => steamLauncher.Name;
    public override string PlatformColor => "#1B2838";
    public override string PlatformGlyph => "\uF523";
    public override string InstallPath => steamLauncher.InstallDir;
    public override string ExecutablePath => steamLauncher.Executable;
    public override string ExecutableName => Path.GetFileName(ExecutablePath);
    public override bool IsInstalled => steamLauncher.IsInstalled;

    public Steam()
    {
        PlatformType = GamePlatform.Steam;

        // refresh library
        Refresh();

        // store specific modules
        Modules =
        [
            "steam.exe",
            "steamwebhelper.exe",
            "gameoverlayrenderer.dll",
            "gameoverlayrenderer64.dll",
            "steamclient.dll",
            "steamclient64.dll"
        ];

        BlacklistIds =
        [
            "228980",
        ];

        if (!IsInstalled)
        {
            LogManager.LogWarning("Steam is not available. You can get it from: {0}", "https://cdn.akamai.steamstatic.com/client/installer/SteamSetup.exe");
            return;
        }

        // Initialize debounce timer
        debounceTimer = new Timer(1000); // 1 second delay
        debounceTimer.AutoReset = false; // Trigger only once per activation
        debounceTimer.Elapsed += DebounceTimer_Elapsed;
    }

    public override bool Start()
    {
        SteamActiveUserWatcher.RegistryChanged += ActiveUserWatcher_RegistryChanged;
        SteamActiveUserWatcher.StartWatching();
        steamWatcher.Start();

        return base.Start();
    }

    public override bool Stop(bool kill = false)
    {
        SteamActiveUserWatcher.StopWatching();
        steamWatcher.Stop();
        steamWatcher.Dispose();

        SteamActiveUserFileWatcher.Changed -= FileWatcher_Changed;
        SteamActiveUserFileWatcher.Dispose();

        debounceTimer?.Stop();
        if (kill)
        {
            debounceTimer?.Dispose();
            debounceTimer = null;
        }

        return base.Stop();
    }

    public override void Refresh()
    {
        steamLauncher?.Refresh();
    }

    private void ActiveUserWatcher_RegistryChanged(object? sender, RegistryChangedEventArgs e)
    {
        // pull user id
        int userId = GetActiveProcessValue();
        if (userId == 0)
            return;

        // update paths
        SettingsPath = Path.Combine(InstallPath, "userdata", userId.ToString(), "config", "localconfig.vdf");
        if (!File.Exists(SettingsPath))
            return;

        // tear down the old watcher
        if (SteamActiveUserFileWatcher != null)
        {
            SteamActiveUserFileWatcher.Changed -= FileWatcher_Changed;
            SteamActiveUserFileWatcher.Dispose();
        }

        // update file watcher
        string? settingsDirectory = Path.GetDirectoryName(SettingsPath);
        if (string.IsNullOrEmpty(settingsDirectory))
            return;

        SteamActiveUserFileWatcher = new()
        {
            Path = settingsDirectory,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
            EnableRaisingEvents = true,
            IncludeSubdirectories = true,
        };
        SteamActiveUserFileWatcher.Changed += FileWatcher_Changed;

        ActiveFileWatch_Changed();
    }

    private void FileWatcher_Changed(object sender, FileSystemEventArgs e)
    {
        if (debounceTimer is null)
            return;

        try
        {
            // Restart the debounce timer whenever a change is detected
            debounceTimer.Stop();
            debounceTimer.Start();
        }
        catch { }
    }

    private void DebounceTimer_Elapsed(object? sender, ElapsedEventArgs e)
    {
        ActiveFileWatch_Changed();
    }

    private void ActiveFileWatch_Changed()
    {
        int SteamInput = GetUseSteamControllerConfigValue();
        SettingsValueChaned("UseSteamControllerConfig", SteamInput);
    }

    private int GetActiveProcessValue()
    {
        try
        {
            using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess"))
            {
                if (key != null)
                {
                    object? value = key.GetValue("ActiveUser");
                    if (value is int vInt)
                        return vInt;
                }
            }
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error reading registry: {0}", ex.Message);
        }

        return 0;
    }

    public int GetUseSteamControllerConfigValue()
    {
        try
        {
            // get settings content
            string content = File.ReadAllText(SettingsPath);

            string pattern = @"""apps""\s*\{.*?""413080""\s*\{.*?""UseSteamControllerConfig""\s*""(\d+)""";
            Match match = Regex.Match(content, pattern, RegexOptions.Singleline);

            if (match.Success)
            {
                return int.Parse(match.Groups[1].Value);
            }

            return 0;
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error reading file {0}: {1}", SettingsPath, ex.Message);
            return 0;
        }
    }

    public bool SetUseSteamControllerConfigValue(int newValue)
    {
        if (newValue < 0 || newValue > 2)
            return false;

        string temporaryPath = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // get settings content
            string content = File.ReadAllText(SettingsPath);

            // Pattern to match the UseSteamControllerConfig value for app ID 413080
            string pattern = @"""apps""\s*\{.*?""413080""\s*\{.*?""UseSteamControllerConfig""\s*""(\d+)""";
            if (!Regex.IsMatch(content, pattern, RegexOptions.Singleline))
                return false;

            // Replace the matched value with the new value
            string updatedContent = Regex.Replace(content, pattern, m =>
            {
                int offset = m.Groups[1].Index - m.Index;
                return m.Value[..offset] + newValue + m.Value[(offset + m.Groups[1].Length)..];
            }, RegexOptions.Singleline);

            if (updatedContent == content)
                return true;

            File.WriteAllText(temporaryPath, updatedContent);
            File.Replace(temporaryPath, SettingsPath, SettingsPath + ".hc.bak");

            return true;
        }
        catch (Exception ex)
        {
            LogManager.LogError("Error updating file {0}: {1}", SettingsPath, ex.Message);
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch (Exception ex)
            {
                LogManager.LogError("Could not remove Steam configuration temporary file {0}: {1}", temporaryPath, ex.Message);
            }
        }
    }

    public bool HasXboxDriversInstalled()
    {
        bool driversCheck = FilterDrivers.GetDeviceClassUpperFilters(DeviceClassIds.XnaComposite).Any(f => f.Equals("steamxbox"));
        bool registryCheck = RegistryUtils.SearchForKeyValue(@"SYSTEM\CurrentControlSet\Enum\ROOT\SYSTEM", "Service", "steamxbox");
        return driversCheck || registryCheck;
    }

    public override bool StartProcess()
    {
        return steamLauncher.Start();
    }

    public override bool StopProcess()
    {
        steamLauncher.Stop();
        return true;
    }

    public override IEnumerable<IGame> GetGames()
    {
        return steamLauncher.Games.Where(game => !BlacklistIds.Contains(game.Id));
    }

    public override Image GetLogo()
    {
        return steamLauncher.Logo;
    }
}