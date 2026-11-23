using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace HandheldCompanion.Helpers;

public static class SleepPowerPolicy
{
    public const int NeverMinutes = -1;
    public const int DefaultBatteryPercent = 5;
    public const int DefaultAtMinutes = 4 * 60;
    public const string EnabledHiberfilSetting = "SleepHibernateEnabledHiberfil";
    private static readonly object gate = new();
    private static readonly Guid BatteryGroup = new("e73a048d-bf27-4f12-9731-8b6278e9fce4");
    private static readonly Guid CriticalLevel = new("9A66D8D7-4FF7-4EF9-B5A2-5A326CA2A469");
    private static readonly Guid CriticalAction = new("637EA02F-BBCB-4015-8E2C-A1C7B9C0B546");
    private static readonly (string Key, Guid Group, Guid Setting)[] Settings =
    [
        ("CriticalLevel", BatteryGroup, CriticalLevel),
        ("CriticalAction", BatteryGroup, CriticalAction),
        ("HibernateAfter", PowerSubGroup.SUB_SLEEP, SleepSetting.HIBERNATE_TIMEOUT)
    ];
    private static string CacheFile => Path.Combine(App.SettingsPath, "cache", "sleep_power_snapshot.json");
    private sealed class Snapshot
    {
        public Guid Scheme { get; set; }
        public Dictionary<string, uint> Values { get; set; } = new();
    }
    private static Snapshot? snapshot;
    private static bool applied;

    public static void ApplyForSleep()
    {
        if (!ManagerFactory.settingsManager.GetBoolean("SleepHibernate") || PowerActionsHelper.IsOnAC()
            || !PowerActionsHelper.IsHibernateAvailable())
            return;
        lock (gate)
        {
            if (applied)
                return;
            // Never replace an unrecovered snapshot with the already-modified Windows values.
            if (!RestoreLocked() || !PowerScheme.GetActiveScheme(out Guid scheme))
                return;
            int atMinutes = ManagerFactory.settingsManager.GetInt("SleepHibernateAtMinutes");
            Snapshot captured = new() { Scheme = scheme };
            foreach (var setting in Settings)
            {
                if (setting.Key == "HibernateAfter" && atMinutes == NeverMinutes)
                    continue;
                if (!PowerScheme.GetValue(PowerIndexType.DC, scheme, setting.Group, setting.Setting, out uint value))
                    return;
                captured.Values[setting.Key] = value;
            }
            snapshot = captured;
            if (!PersistSnapshot())
            {
                snapshot = null;
                return;
            }
            int percent = Math.Clamp(ManagerFactory.settingsManager.GetInt("SleepHibernateBatteryPercent"), 1, 50);
            bool success = PowerScheme.SetValue(PowerIndexType.DC, scheme, BatteryGroup, CriticalLevel, (uint)percent);
            success &= PowerScheme.SetValue(PowerIndexType.DC, scheme, BatteryGroup, CriticalAction, 2);
            if (atMinutes != NeverMinutes)
            {
                uint seconds = HibernateAfterSeconds(atMinutes, DateTime.Now);
                success &= PowerScheme.SetValue(PowerIndexType.DC, scheme, PowerSubGroup.SUB_SLEEP, SleepSetting.HIBERNATE_TIMEOUT, seconds);
            }
            success &= ActivateIfCurrent(scheme);
            if (!success)
            {
                LogManager.LogWarning("[SleepPowerPolicy] Apply failed; restoring captured values.");
                RestoreLocked();
                return;
            }
            applied = true;
        }
    }

    // Separate clock input keeps midnight rollover and the one-hour minimum directly testable.
    internal static uint HibernateAfterSeconds(int atMinutes, DateTime now)
    {
        int minutes = Math.Clamp(atMinutes, 0, 24 * 60 - 1);
        DateTime target = now.Date.AddMinutes(minutes);
        if (target <= now)
            target = target.AddDays(1);
        return (uint)Math.Max(TimeSpan.FromHours(1).TotalSeconds, (target - now).TotalSeconds);
    }

    public static void RestoreIfNeeded()
    {
        lock (gate)
            RestoreLocked();
    }

    private static bool RestoreLocked()
    {
        if (snapshot is null && File.Exists(CacheFile))
        {
            try
            {
                snapshot = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(CacheFile));
                if (snapshot is null || snapshot.Scheme == Guid.Empty || snapshot.Values is null || snapshot.Values.Count == 0)
                    throw new InvalidDataException("Invalid sleep power snapshot.");
            }
            catch (Exception ex)
            {
                snapshot = null;
                LogManager.LogWarning("[SleepPowerPolicy] Cannot load recovery snapshot; leaving it intact: {0}", ex.Message);
                return false;
            }
        }
        if (snapshot is null)
            return true;
        bool success = true;
        foreach (var setting in Settings)
        {
            if (snapshot.Values.TryGetValue(setting.Key, out uint value))
                success &= PowerScheme.SetValue(PowerIndexType.DC, snapshot.Scheme, setting.Group, setting.Setting, value);
        }
        success &= ActivateIfCurrent(snapshot.Scheme);
        applied = false;
        if (!success)
        {
            LogManager.LogWarning("[SleepPowerPolicy] Restore failed; keeping snapshot for retry.");
            return false;
        }
        try
        {
            File.Delete(CacheFile);
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("[SleepPowerPolicy] Cannot remove recovery snapshot: {0}", ex.Message);
            return false;
        }
        snapshot = null;
        return true;
    }

    private static bool ActivateIfCurrent(Guid scheme)
    {
        // Restoring an inactive scheme must not switch the user's current power plan.
        if (!PowerScheme.GetActiveScheme(out Guid active))
            return false;
        return active != scheme || PowerScheme.SetActiveScheme(scheme);
    }

    private static bool PersistSnapshot()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
            string temporary = CacheFile + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot));
            File.Move(temporary, CacheFile, overwrite: false);
            return true;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("[SleepPowerPolicy] Cannot persist snapshot; Windows settings unchanged: {0}", ex.Message);
            return false;
        }
    }

    public static void SetHibernateToggle(bool enabled)
    {
        lock (gate)
        {
            if (enabled)
            {
                if (PowerActionsHelper.IsHibernateAvailable())
                    return;
                // Persist ownership first, so a crash after powercfg can still be recovered.
                if (!ManagerFactory.settingsManager.TrySetProperty(EnabledHiberfilSetting, true))
                    return;
                if (!RunPowerCfg("/h on"))
                    LogManager.LogWarning("[SleepPowerPolicy] Could not enable hibernation.");
            }
            else if (ManagerFactory.settingsManager.GetBoolean(EnabledHiberfilSetting) && RestoreLocked())
            {
                if (RunPowerCfg("/h off"))
                    ManagerFactory.settingsManager.SetProperty(EnabledHiberfilSetting, false);
            }
        }
    }

    private static bool RunPowerCfg(string arguments)
    {
        try
        {
            using Process process = new()
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            if (!process.Start())
                return false;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                process.Kill();
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("[SleepPowerPolicy] powercfg failed: {0}", ex.Message);
            return false;
        }
    }
}
