using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Platforms;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using HandheldCompanion.Views.Windows;
using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HandheldCompanion.Helpers;

public static class QuickSleep
{
    // Native callbacks never marshal to the UI while holding these locks.
    private static readonly object lifecycle = new();
    private static readonly object stateLock = new();
    private static readonly bool modernStandby = !PowerActionsHelper.IsSleepAvailable();
    private static readonly List<SafeProcessHandle> suspendedHandles = [];
    private static readonly Dictionary<int, ProcessEx> localProcesses = [];
    private static readonly Timer resumeRetry = new(_ => RestoreAndThaw(false), null, Timeout.Infinite, Timeout.Infinite);
    private static ProcessEx? pendingGame;
    private static nint gameWindow;
    private static nint quickToolsWindow;
    private static bool bringToFront;
    private static bool started;
    private static bool watching;
    private static bool stopping;
    private static int busy;
    private static int lastDisplayState = -1;
    private static long requestedTick = long.MinValue;
    private static IntPtr registration;

    public static void Start()
    {
        lock (lifecycle)
        {
            if (started || stopping)
                return;

            SleepPowerPolicy.RestoreIfNeeded();
            SleepPowerPolicy.SetHibernateToggle(ManagerFactory.settingsManager.GetBoolean("SleepHibernate"));
            lock (stateLock)
                started = true;
            SystemManager.SystemStatusChanged += SystemManager_SystemStatusChanged;
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;
            ManagerFactory.processManager.ForegroundChanged += ProcessManager_ForegroundChanged;
            ManagerFactory.processManager.ProcessStopped += ProcessManager_ProcessStopped;
            UIHelper.TryBeginInvoke(() => Interlocked.Exchange(ref quickToolsWindow, OverlayQuickTools.GetCurrent()?.GetHandle() ?? 0));
            UpdateWatcher(modernStandby);
            _ = Task.Run(WarmForeground);
        }
    }

    public static void Stop()
    {
        lock (lifecycle)
        {
            stopping = true;
            lock (stateLock)
                started = false;
            SystemManager.SystemStatusChanged -= SystemManager_SystemStatusChanged;
            ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
            ManagerFactory.processManager.ForegroundChanged -= ProcessManager_ForegroundChanged;
            ManagerFactory.processManager.ProcessStopped -= ProcessManager_ProcessStopped;
            UpdateWatcher(false);
            RestoreAndThaw(false);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                lock (stateLock)
                {
                    if (suspendedHandles.Count == 0)
                        break;
                }
                Thread.Sleep(100);
                RestoreAndThaw(false);
            }
            lock (stateLock)
            {
                foreach (ProcessEx process in localProcesses.Values)
                    process.Dispose();
                localProcesses.Clear();
            }
        }
    }

    private static void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        if (name != "SleepHibernate")
            return;

        // Settings events may originate on the UI thread; powercfg and disk I/O must not run there.
        _ = Task.Run(() =>
        {
            lock (lifecycle)
            {
                if (!started)
                    return;
                bool enabled = ManagerFactory.settingsManager.GetBoolean("SleepHibernate");
                if (!enabled)
                    SleepPowerPolicy.RestoreIfNeeded();
                SleepPowerPolicy.SetHibernateToggle(enabled);
            }
        });
    }

    public static Task Run() => Task.Run(RunCore);

    private static void RunCore()
    {
        if (Interlocked.Exchange(ref busy, 1) != 0)
            return;
        try
        {
            lock (stateLock)
            {
                if (!started)
                    return;
                SleepPowerPolicy.ApplyForSleep();
                if (modernStandby)
                {
                    Interlocked.Exchange(ref requestedTick, Environment.TickCount64);
                    if (!watching || !PowerActionsHelper.TurnDisplayOff())
                    {
                        Interlocked.Exchange(ref requestedTick, long.MinValue);
                        SleepPowerPolicy.RestoreIfNeeded();
                        LogManager.LogWarning("[QuickSleep] Could not request Modern Standby.");
                    }
                    return;
                }
                FreezeNow();
            }

            bool slept = false;
            try
            {
                slept = PowerActionsHelper.Sleep(force: false);
            }
            finally
            {
                RestoreAndThaw(slept);
            }
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("[QuickSleep] Sleep request failed: {0}", ex.Message);
            RestoreAndThaw(false);
        }
        finally
        {
            Interlocked.Exchange(ref busy, 0);
        }
    }

    private static readonly Guid DisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    private const uint DeviceNotifyCallback = 2;
    private const uint PowerSettingChange = 0x8013;
    private static readonly DisplayCallback displayCallback = OnDisplayCallback;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint DisplayCallback(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct SubscribeParameters
    {
        public DisplayCallback Callback;
        public IntPtr Context;
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerSettingRegisterNotification(ref Guid guid, uint flags, ref SubscribeParameters recipient, out IntPtr handle);
    [DllImport("powrprof.dll")]
    private static extern uint PowerSettingUnregisterNotification(IntPtr handle);

    // Called under lifecycle only; unregister must not hold stateLock, since it waits for callbacks.
    private static void UpdateWatcher(bool enabled)
    {
        if (enabled && registration == IntPtr.Zero)
        {
            lock (stateLock)
            {
                lastDisplayState = -1;
                watching = true;
            }
            Guid guid = DisplayState;
            SubscribeParameters recipient = new() { Callback = displayCallback };
            uint error = PowerSettingRegisterNotification(ref guid, DeviceNotifyCallback, ref recipient, out registration);
            if (error != 0)
            {
                registration = IntPtr.Zero;
                lock (stateLock)
                    watching = false;
                LogManager.LogWarning("[QuickSleep] Display notification registration failed: {0}", error);
            }
        }
        else if (!enabled)
        {
            lock (stateLock)
                watching = false;
            if (registration != IntPtr.Zero)
            {
                PowerSettingUnregisterNotification(registration);
                registration = IntPtr.Zero;
            }
        }
    }

    private static uint OnDisplayCallback(IntPtr context, uint type, IntPtr setting)
    {
        if (type != PowerSettingChange || setting == IntPtr.Zero)
            return 0;
        try
        {
            // POWERBROADCAST_SETTING: GUID at 0, data length at 16, DWORD display state at 20.
            Guid guid = Marshal.PtrToStructure<Guid>(setting);
            int dataLength = Marshal.ReadInt32(setting, 16);
            if (guid != DisplayState || dataLength != sizeof(int))
                return 0;
            int state = Marshal.ReadInt32(setting, 20);
            if (state is not (0 or 1))
                return 0;
            lock (stateLock)
            {
                if (!started || !watching || state == lastDisplayState)
                    return 0;
                lastDisplayState = state;
                if (state == 0)
                {
                    long tick = Interlocked.Exchange(ref requestedTick, long.MinValue);
                    bool requested = tick != long.MinValue && Environment.TickCount64 - tick <= 10000;
                    if (requested || ShouldFreezeOnDisplayOff())
                    {
                        SleepPowerPolicy.ApplyForSleep();
                        FreezeNow();
                    }
                }
                else
                {
                    RestoreAndThaw(true);
                }
            }
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("[QuickSleep] Display notification failed: {0}", ex.Message);
        }
        return 0;
    }

    private static readonly Guid VideoGroup = new("7516B95F-F776-4464-8C53-06167F40CC99");
    private static readonly Guid VideoIdle = new("3C0BC021-C8A8-4E07-A973-6B14CBCB2B7E");
    private static readonly Guid StandbyIdle = new("29F6C1DB-86DA-48C5-9FDB-F2B67B1F44DA");
    private static readonly Guid ButtonsGroup = new("4F971E89-EEBD-4455-A8DE-9E59040E7347");
    private static readonly Guid PowerButtonAction = new("7648EFA3-DD9C-4E3E-B566-50F929386280");

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }
    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, out uint output, uint outputLength);

    private static bool ShouldFreezeOnDisplayOff()
    {
        PowerIndexType index = PowerActionsHelper.IsOnAC() ? PowerIndexType.AC : PowerIndexType.DC;
        if (!PowerScheme.GetActiveScheme(out Guid scheme)
            || !PowerScheme.GetValue(index, scheme, VideoGroup, VideoIdle, out uint displayTimeout)
            || !PowerScheme.GetValue(index, scheme, PowerSubGroup.SUB_SLEEP, StandbyIdle, out uint sleepTimeout))
            return false;
        LastInputInfo input = new() { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref input))
            return false;
        TimeSpan idle = TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - input.Time));
        bool displayRequired = CallNtPowerInformation(16, IntPtr.Zero, 0, out uint state, sizeof(uint)) == 0 && (state & 2) != 0;
        bool manual = displayTimeout == 0 || idle < TimeSpan.FromSeconds(displayTimeout - Math.Min(displayTimeout, 5u)) || displayRequired;
        if (manual)
        {
            return PowerScheme.GetValue(index, scheme, ButtonsGroup, PowerButtonAction, out uint action) && action != 4;
        }
        // ponytail: display-off is a standby heuristic; use native standby-session notifications if Windows exposes a reliable trigger.
        return sleepTimeout != 0 && sleepTimeout <= displayTimeout;
    }

    private static void SystemManager_SystemStatusChanged(SystemManager.SystemStatus status, SystemManager.SystemStatus previous)
    {
        lock (stateLock)
        {
            if (!started)
                return;
            if (status == SystemManager.SystemStatus.SystemPending && previous == SystemManager.SystemStatus.SystemReady)
            {
                SleepPowerPolicy.ApplyForSleep();
                FreezeNow();
            }
            else if (status == SystemManager.SystemStatus.SystemReady && previous == SystemManager.SystemStatus.SystemPending)
            {
                RestoreAndThaw(true);
            }
        }
    }

    private static void FreezeNow()
    {
        if (pendingGame is not null || suspendedHandles.Count != 0)
            return;
        try
        {
            (nint window, bool wasInFront) = FindTargetWindow();
            ProcessEx? game = ResolveProcess(window);
            if (game?.Process is null || game.Process.HasExited || game.IsSuspended || !WantsSuspend(game))
                return;
            List<SnapshotEntry> snapshot = TakeProcessSnapshot();
            string? antiCheat = IsAntiCheatProtected(game, snapshot);
            bool explicitOn = GetSuspendMode(game) == SuspendOnSleepMode.On;
            if (antiCheat is not null && !explicitOn)
            {
                LogManager.LogInformation("[QuickSleep] Leaving {0} running: {1}", game.Executable, antiCheat);
            }
            else
            {
                if (antiCheat is not null)
                    LogManager.LogWarning("[QuickSleep] Profile explicitly suspends {0} despite {1}; anti-cheat may penalize this.", game.Executable, antiCheat);
                foreach (SnapshotEntry entry in snapshot)
                {
                    if (entry.ParentId == game.ProcessId && entry.ProcessId != game.ProcessId)
                        SuspendHandle(entry.ProcessId);
                }
                if (!SuspendHandle(game.ProcessId))
                {
                    ResumeHandles();
                    return;
                }
                LogManager.LogInformation("[QuickSleep] Froze {0} and {1} children.", game.Executable, suspendedHandles.Count - 1);
            }
            pendingGame = game;
            gameWindow = window;
            bringToFront = wasInFront;
        }
        catch (Exception ex)
        {
            ResumeHandles();
            LogManager.LogWarning("[QuickSleep] Could not freeze game: {0}", ex.Message);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
    [DllImport("ntdll.dll", EntryPoint = "NtSuspendProcess")]
    private static extern int SuspendNative(SafeProcessHandle handle);
    [DllImport("ntdll.dll", EntryPoint = "NtResumeProcess")]
    private static extern int ResumeNative(SafeProcessHandle handle);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    private static bool SuspendHandle(int processId)
    {
        // Retain the exact kernel object through resume, including when a PID is reused or the parent exits.
        SafeProcessHandle handle = OpenProcess(0x0800 | 0x00100000, false, processId);
        if (!handle.IsInvalid && SuspendNative(handle) == 0)
        {
            suspendedHandles.Add(handle);
            return true;
        }
        handle.Dispose();
        return false;
    }

    private static void ResumeHandles()
    {
        for (int i = suspendedHandles.Count - 1; i >= 0; i--)
        {
            SafeProcessHandle handle = suspendedHandles[i];
            if (WaitForSingleObject(handle, 0) != 0 && ResumeNative(handle) != 0)
            {
                LogManager.LogWarning("[QuickSleep] Resume failed; retaining handle for retry.");
                continue;
            }
            suspendedHandles.RemoveAt(i);
            handle.Dispose();
        }
        if (suspendedHandles.Count != 0)
            resumeRetry.Change(1000, Timeout.Infinite);
    }

    private static void RestoreAndThaw(bool refocus)
    {
        lock (stateLock)
        {
            SleepPowerPolicy.RestoreIfNeeded();
            ResumeHandles();
            if (suspendedHandles.Count != 0)
            {
                resumeRetry.Change(1000, Timeout.Infinite);
                return;
            }
            resumeRetry.Change(Timeout.Infinite, Timeout.Infinite);
            ProcessEx? game = pendingGame;
            nint window = gameWindow;
            bool focus = refocus && bringToFront;
            pendingGame = null;
            gameWindow = 0;
            bringToFront = false;
            if (game is not null && focus)
                _ = Refocus(game, window);
        }
    }

    private static async Task Refocus(ProcessEx game, nint window)
    {
        try
        {
            await Task.Delay(500).ConfigureAwait(false);
            lock (stateLock)
            {
                if (!started || pendingGame is not null || game.Process is null || game.Process.HasExited
                    || !WinAPI.IsWindow(window) || ResolveProcess(window)?.ProcessId != game.ProcessId)
                    return;
                if (ProcessUtils.IsIconic(window))
                    ProcessUtils.ShowWindow(window, (int)ProcessUtils.ShowWindowCommands.Restored);
                ProcessUtils.SetForegroundWindow(window);
            }
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("[QuickSleep] Refocus failed: {0}", ex.Message);
        }
    }

    private readonly record struct SnapshotEntry(int ProcessId, int ParentId, string Executable);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Executable;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static List<SnapshotEntry> TakeProcessSnapshot()
    {
        List<SnapshotEntry> entries = [];
        IntPtr snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == new IntPtr(-1))
            return entries;
        try
        {
            ProcessEntry entry = new() { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (bool ok = Process32First(snapshot, ref entry); ok; ok = Process32Next(snapshot, ref entry))
                entries.Add(new((int)entry.ProcessId, (int)entry.ParentId, entry.Executable ?? string.Empty));
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return entries;
    }

    private static readonly (string Path, string Name)[] AntiCheatMarkers =
    [
        ("EasyAntiCheat", "Easy Anti-Cheat"), ("start_protected_game.exe", "Easy Anti-Cheat"),
        ("EasyAntiCheat_x64.dll", "Easy Anti-Cheat"), ("BattlEye", "BattlEye"),
        ("EAAntiCheat", "EA Javelin"), (Path.Combine("__Installer", "EAAntiCheat"), "EA Javelin"),
        ("GameGuard", "nProtect GameGuard"), (Path.Combine("pb", "pbcl.dll"), "PunkBuster")
    ];
    private static readonly Dictionary<string, string> SessionAntiCheatProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EasyAntiCheat.exe"] = "Easy Anti-Cheat", ["EasyAntiCheat_EOS.exe"] = "Easy Anti-Cheat",
        ["BEService.exe"] = "BattlEye", ["BEService_x64.exe"] = "BattlEye",
        ["EAAntiCheat.GameService.exe"] = "EA Javelin", ["SGuard64.exe"] = "Anti-Cheat Expert",
        ["SGuardSvc64.exe"] = "Anti-Cheat Expert", ["GameMon.des"] = "nProtect GameGuard", ["GameMon64.des"] = "nProtect GameGuard"
    };
    private static readonly HashSet<string> LibraryRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "common", "steamapps", "SteamLibrary", "Steam", "Program Files", "Program Files (x86)", "Epic Games",
        "GOG Games", "GOG Galaxy", "XboxGames", "EA Games", "Ubisoft Game Launcher", "games", "Riot Games", "HoYoPlay"
    };
    private static readonly ConcurrentDictionary<int, (string Path, string? AntiCheat)> markerCache = new();

    private static void ProcessManager_ForegroundChanged(ProcessEx? game, ProcessEx? background, ProcessEx.ProcessFilter filter)
    {
        if (game is not null && game.ProcessId != Environment.ProcessId)
            _ = Task.Run(() => GetMarkerAntiCheat(game));
    }
    private static void ProcessManager_ProcessStopped(ProcessEx game)
    {
        markerCache.TryRemove(game.ProcessId, out _);
    }
    private static void WarmForeground()
    {
        try
        {
            lock (stateLock)
            {
                if (!started)
                    return;
                (nint window, _) = FindTargetWindow();
                ProcessEx? game = ResolveProcess(window);
                if (game is not null)
                    GetMarkerAntiCheat(game);
            }
        }
        catch (Exception ex)
        {
            LogManager.LogDebug("[QuickSleep] Foreground cache: {0}", ex.Message);
        }
    }

    private static string? GetMarkerAntiCheat(ProcessEx game)
    {
        string path = game.Path ?? string.Empty;
        if (markerCache.TryGetValue(game.ProcessId, out var cached) && cached.Path == path)
            return cached.AntiCheat;
        string? found = null;
        try
        {
            DirectoryInfo? directory = Directory.GetParent(path);
            for (int depth = 0; depth < 4 && directory?.Parent is not null && !LibraryRoots.Contains(directory.Name); depth++)
            {
                foreach ((string marker, string name) in AntiCheatMarkers)
                {
                    string candidate = Path.Combine(directory.FullName, marker);
                    if (File.Exists(candidate) || Directory.Exists(candidate))
                    {
                        found = name;
                        break;
                    }
                }
                if (found is not null)
                    break;
                directory = directory.Parent;
            }
        }
        catch (Exception ex)
        {
            // Unknown protection is not permission to suspend a game under the global default.
            found = "anti-cheat check failed: " + ex.Message;
        }
        markerCache[game.ProcessId] = (path, found);
        return found;
    }

    private static string? IsAntiCheatProtected(ProcessEx game, List<SnapshotEntry> snapshot)
    {
        string? marker = GetMarkerAntiCheat(game);
        if (marker is not null)
            return marker;
        foreach (SnapshotEntry entry in snapshot)
        {
            if (SessionAntiCheatProcesses.TryGetValue(entry.Executable, out string? name))
                return name;
        }
        string path = game.Path ?? string.Empty;
        if (game.Platform == GamePlatform.RiotGames && IsServiceRunning("vgc"))
            return "Riot Vanguard";
        if (path.Contains("Call of Duty", StringComparison.OrdinalIgnoreCase) && IsServiceRunning("atvi-brynhildr"))
            return "Ricochet";
        if ((game.Executable.Equals("cs2.exe", StringComparison.OrdinalIgnoreCase) || game.Executable.Equals("csgo.exe", StringComparison.OrdinalIgnoreCase)) && IsServiceRunning("FACEIT"))
            return "FACEIT";
        if ((path.Contains("HoYoPlay", StringComparison.OrdinalIgnoreCase) || path.Contains("miHoYo", StringComparison.OrdinalIgnoreCase) || path.Contains("Genshin Impact", StringComparison.OrdinalIgnoreCase))
            && (IsServiceRunning("mhyprot2") || IsServiceRunning("mhyprot3")))
            return "HoYoverse";
        return null;
    }
    private static bool IsServiceRunning(string name)
    {
        try
        {
            using ServiceController service = new(name);
            return service.Status == ServiceControllerStatus.Running;
        }
        catch
        {
            return false;
        }
    }

    private static readonly HashSet<string> PlatformHelpers = new(StringComparer.OrdinalIgnoreCase)
    {
        "gameoverlayui.exe", "gameoverlayui64.exe", "steamerrorreporter.exe", "GalaxyClient Helper.exe",
        "RiotClientServices.exe", "RiotClientUx.exe", "RiotClientUxRender.exe", "Riot Client.exe", "EOSOverlayRenderer-Win64-Shipping.exe"
    };

    private static ProcessEx? ResolveProcess(nint window)
    {
        if (window == 0)
            return null;
        int processId = GetWindowProcessId(window);
        if (GetWindowClass(window) == "ApplicationFrameWindow")
        {
            var hosted = new ProcessUtils.FindHostedProcess(window)._realProcess;
            if (hosted is not null)
                processId = (int)hosted.ProcessId;
        }
        if (processId == 0 || processId == Environment.ProcessId)
            return null;
        ProcessEx? tracked = ProcessManager.GetProcess(processId);
        if (tracked is not null)
            return tracked;
        if (localProcesses.TryGetValue(processId, out ProcessEx? cached))
            return cached;
        Process process = Process.GetProcessById(processId);
        try
        {
            string? path = ProcessUtils.GetPathToApp(processId);
            if (process.HasExited || string.IsNullOrEmpty(path))
            {
                process.Dispose();
                return null;
            }
            string executable = Path.GetFileName(path);
            ProcessEx local = new(process, path, executable, ProcessManager.GetFilter(executable, path));
            local.Platform = PlatformManager.GetPlatform(local);
            localProcesses.Add(processId, local);
            return local;
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    private static bool IsGameCandidate(ProcessEx game, nint window)
    {
        if (game.Process is null || game.Process.HasExited || game.IsSuspended || game.IsLauncher || PlatformHelpers.Contains(game.Executable))
            return false;
        ProcessEx.ProcessFilter filter = ProcessManager.GetFilter(game.Executable, game.Path ?? string.Empty, string.Empty, GetWindowClass(window));
        if (filter is ProcessEx.ProcessFilter.HandheldCompanion or ProcessEx.ProcessFilter.Restricted or ProcessEx.ProcessFilter.Desktop)
            return false;
        return !PlatformManager.GamingPlatforms.Any(platform => game.Executable.Equals(platform.ExecutableName, StringComparison.OrdinalIgnoreCase));
    }

    private static (nint Window, bool WasInFront) FindTargetWindow()
    {
        foreach (var entry in localProcesses.ToArray())
        {
            if (entry.Value.Process is null || entry.Value.Process.HasExited)
            {
                localProcesses.Remove(entry.Key);
                markerCache.TryRemove(entry.Key, out _);
                entry.Value.Dispose();
            }
        }
        List<nint> windows = [];
        WinAPI.EnumWindows((window, _) => { windows.Add(window); return true; }, IntPtr.Zero);
        nint foreground = WinAPI.GetForegroundWindow();
        nint quickTools = Interlocked.CompareExchange(ref quickToolsWindow, 0, 0);
        nint direct = foreground;
        if (foreground != 0 && foreground == quickTools)
            direct = windows.FirstOrDefault(IsEligibleWindow);
        if (IsEligibleWindow(direct) && Rank(direct) > 0)
            return (direct, true);
        nint best = 0;
        int bestRank = 0;
        foreach (nint window in windows)
        {
            if (!IsEligibleWindow(window))
                continue;
            int rank = Rank(window);
            if (rank > bestRank)
            {
                best = window;
                bestRank = rank;
            }
        }
        return (best, false);
    }

    private static int Rank(nint window)
    {
        try
        {
            ProcessEx? game = ResolveProcess(window);
            if (game is null || !IsGameCandidate(game, window))
                return 0;
            if (!string.IsNullOrEmpty(game.Path) && !ManagerFactory.profileManager.GetProfileFromPath(game.Path, true).Default)
                return 3;
            if (game.Platform != GamePlatform.Generic)
                return 2;
            return CoversMonitor(window) ? 1 : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static bool IsEligibleWindow(nint window)
    {
        if (window == 0 || window == GetShellWindow() || window == WinAPI.GetDesktopWindow() || GetWindowProcessId(window) == Environment.ProcessId)
            return false;
        if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;
        if ((WinAPI.GetWindowLong(window, WinAPI.GWL_EXSTYLE) & WinAPI.WS_EX_TOOLWINDOW) != 0)
            return false;
        return (ProcessUtils.IsWindowVisible(window) || ProcessUtils.IsIconic(window))
            && GetWindowClass(window) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    public static bool WantsSuspend(ProcessEx game)
    {
        return GetSuspendMode(game) switch
        {
            SuspendOnSleepMode.On => true,
            SuspendOnSleepMode.Off => false,
            _ => ManagerFactory.settingsManager.GetBoolean("SuspendOnSleep")
        };
    }
    private static SuspendOnSleepMode GetSuspendMode(ProcessEx game)
    {
        if (string.IsNullOrEmpty(game.Path))
            return SuspendOnSleepMode.Inherit;
        return ManagerFactory.profileManager.GetProfileFromPath(game.Path, true).SuspendOnSleep;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    private static bool CoversMonitor(nint window)
    {
        if (IsZoomed(window) && (WinAPI.GetWindowLong(window, -16) & 0x00C00000) == 0x00C00000)
            return false;
        IntPtr monitor = MonitorFromWindow(window, 0);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info) || !GetWindowRect(window, out Rect rect))
            return false;
        return rect.Left <= info.Monitor.Left && rect.Top <= info.Monitor.Top && rect.Right >= info.Monitor.Right && rect.Bottom >= info.Monitor.Bottom;
    }
    private static string GetWindowClass(nint window)
    {
        StringBuilder name = new(256);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }
    private static int GetWindowProcessId(nint window)
    {
        WinAPI.GetWindowThreadProcessId(window, out int processId);
        return processId;
    }
}
