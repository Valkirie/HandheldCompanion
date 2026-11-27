using Fastenshtein;
using Microsoft.WindowsAPICodePack.Shell;
using Microsoft.WindowsAPICodePack.Shell.PropertySystem;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.System.Diagnostics;
using Point = System.Windows.Point;

namespace HandheldCompanion.Utils;

public static class ProcessUtils
{
    #region enums

    public enum BinaryType : uint
    {
        SCS_32BIT_BINARY = 0, // A 32-bit Windows-based application
        SCS_64BIT_BINARY = 6, // A 64-bit Windows-based application.
        SCS_DOS_BINARY = 1, // An MS-DOS based application
        SCS_OS216_BINARY = 5, // A 16-bit OS/2-based application
        SCS_PIF_BINARY = 3, // A PIF file that executes an MS-DOS based application
        SCS_POSIX_BINARY = 4, // A POSIX based application
        SCS_WOW_BINARY = 2 // A 16-bit Windows-based application
    }

    #endregion

    public enum ShowWindowCommands
    {
        Hide = 0,
        Normal = 1,
        Minimized = 2,
        Maximized = 3,
        Restored = 9
    }

    public static string? GetWindowTitle(IntPtr handle)
    {
        const int nChars = 256;
        var Buff = new StringBuilder(nChars);

        if (GetWindowText(handle, Buff, nChars) > 0) return Buff.ToString();
        return null;
    }

    public static Dictionary<string, string> GetAppProperties(string filePath, params string[] propertyNames)
    {
        Dictionary<string, string> AppProperties = [];

        try
        {
            using ShellObject? shellFile = ShellObject.FromParsingName(filePath);
            if (shellFile is null)
                return AppProperties;

            foreach (PropertyInfo property in typeof(ShellProperties.PropertySystem).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                // Each value can open a Shell property store; skip metadata the caller does not need.
                if (propertyNames is { Length: > 0 } && !propertyNames.Contains(property.Name))
                    continue;

                IShellProperty? shellProperty = property.GetValue(shellFile.Properties?.System, null) as IShellProperty;
                object? value = shellProperty?.ValueAsObject;
                if (value is null) continue;
                if (AppProperties.ContainsKey(property.Name)) continue;

                if (value is string[] shellPropertyValues && shellPropertyValues.Length > 0)
                    foreach (var shellPropertyValue in shellPropertyValues)
                        AppProperties[property.Name] = shellPropertyValue;
                else
                    AppProperties[property.Name] = value.ToString() ?? string.Empty;
            }
        }
        catch { }

        return AppProperties;
    }

    public static void GetAppProperties(string filePath, out string ProductName, out string Company)
    {
        Dictionary<string, string> AppProperties = ProcessUtils.GetAppProperties(filePath);
        ProductName = AppProperties.TryGetValue("FileDescription", out var property) ? property : string.Empty;
        Company = AppProperties.ContainsKey("Copyright") ? AppProperties["Copyright"] : string.Empty;
    }

    public static string? GetPathToApp(Process process, bool fast = true)
    {
        if (fast)
        {
            try
            {
                // fast but might trigger Win32Exception
                return process.MainModule?.FileName;
            }
            catch { }
        }
        else
        {
            var query = $"SELECT ExecutablePath, ProcessID FROM Win32_Process WHERE ProcessID = {process.Id}";
            ManagementObjectSearcher searcher = new(query);

            foreach (ManagementObject item in searcher.Get())
                return Convert.ToString(item["ExecutablePath"]);
        }

        return string.Empty;
    }

    public static bool TaskWithTimeout(Action removalAction, TimeSpan timeout)
    {
        try
        {
            Task removalTask = Task.Run(removalAction);
            return removalTask.Wait(timeout);
        }
        catch (Exception)
        {
            // Log exception details
            return false;
        }
    }

    public static string ExecutePowerShellScript(string script)
    {
        try
        {
            using (var process = new Process())
            {
                process.StartInfo.FileName = "powershell.exe";
                process.StartInfo.Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{script}\"";
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.CreateNoWindow = true;
                process.Start();
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(3000);
                return output;
            }
        }
        catch { }

        return string.Empty;
    }

    public static string? GetPathToApp(int pid)
    {
        var size = 1024;
        var sb = new StringBuilder(size);
        var handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;
        var success = QueryFullProcessImageName(handle, 0, sb, ref size);
        CloseHandle(handle);
        if (!success) return null;
        return sb.ToString();
    }

    public static string? GetCommandLine(int processId)
    {
        try
        {
            using ManagementObjectSearcher searcher = new($"select CommandLine from win32_process where processid = {processId}");
            return searcher.Get()
                .Cast<ManagementObject>()
                .Select(process => Convert.ToString(process["CommandLine"]))
                .FirstOrDefault(commandLine => !string.IsNullOrWhiteSpace(commandLine));
        }
        catch
        {
            return null;
        }
    }

    public static string? GetCommandLineArguments(int processId)
    {
        string? commandLine = GetCommandLine(processId);
        if (string.IsNullOrWhiteSpace(commandLine))
            return null;

        int index = 0;
        while (index < commandLine.Length && char.IsWhiteSpace(commandLine[index]))
            index++;

        if (index < commandLine.Length && commandLine[index] == '"')
        {
            index = commandLine.IndexOf('"', index + 1);
            if (index < 0)
                return null;
            index++;
        }
        else
        {
            while (index < commandLine.Length && !char.IsWhiteSpace(commandLine[index]))
                index++;
        }

        return index < commandLine.Length ? commandLine[index..].Trim() : string.Empty;
    }

    // A function that takes an executable name as a parameter and returns an array of Process objects
    public static Process[] GetProcessesByExecutable(string executableName)
    {
        // Get all the processes running on the system
        Process[] allProcesses = Process.GetProcesses();

        // Create a list to store the matching processes
        List<Process> matchingProcesses = [];

        // Loop through each process and check if its executable name matches the parameter
        foreach (Process process in allProcesses)
        {
            try
            {
                // Get the full path of the process executable
                string? processPath = GetPathToApp(process.Id);
                if (string.IsNullOrEmpty(processPath))
                    continue;

                // Get the file name of the process executable
                string processFileName = Path.GetFileName(processPath);

                // Compare the file name with the parameter, ignoring case
                if (string.Equals(processFileName, executableName, StringComparison.OrdinalIgnoreCase))
                {
                    // Add the process to the list of matching processes
                    matchingProcesses.Add(process);
                }
            }
            catch (Exception e)
            {
                // Ignore any exceptions that may occur when accessing the process properties
                Console.WriteLine(e.Message);
            }
        }

        // Convert the list to an array and return it
        return matchingProcesses.ToArray();
    }

    // A function that receives a window name as a string and look for the process that has the closest processName and return it
    public static Process? FindProcessByWindowName(IntPtr hWnd)
    {
        // Get window name
        string? windowName = GetWindowTitle(hWnd);

        if (string.IsNullOrEmpty(windowName))
            return null;

        // Remove non ASCII characters and set ToLower
        windowName = Regex.Replace(windowName, "[^A-Za-z0-9 -]", "").ToLower();

        // Get all the processes that have a window
        IEnumerable<Process> processes = Process.GetProcesses(); //.Where(p => p.MainWindowHandle == IntPtr.Zero);

        // Find the process that has the closest processName to the windowName
        // Use the Levenshtein distance as a measure of similarity
        // https://en.wikipedia.org/wiki/Levenshtein_distance
        int minDistance = int.MaxValue;
        Process? closestProcess = null;

        foreach (Process process in processes)
        {
            // Get the process name
            string processName = process.ProcessName.ToLower();

            // Calculate the Levenshtein distance between the windowName and the processName
            int distance = Levenshtein.Distance(windowName, processName);

            // Update the minimum distance and the closest process if needed
            if (distance < minDistance)
            {
                minDistance = distance;
                closestProcess = process;
            }
        }

        // Return the closest process or null if none was found
        return closestProcess;
    }

    public static IntPtr WaitForVisibleWindow(Process process, int timeout)
    {
        IntPtr windowHandle = IntPtr.Zero;
        DateTime startTime = DateTime.Now;

        while ((DateTime.Now - startTime).TotalSeconds < timeout)
        {
            // Refresh to get updated process info
            process.Refresh();

            if (process.HasExited)
                return windowHandle;

            // First, try the main window handle if it exists and is visible
            if (process.MainWindowHandle != IntPtr.Zero && ProcessUtils.IsWindowVisible(process.MainWindowHandle))
            {
                windowHandle = process.MainWindowHandle;
                break;
            }

            // If the main window handle is not available, try enumerating all windows on each thread
            foreach (ProcessThread thread in process.Threads)
            {
                EnumThreadWindows((uint)thread.Id, (hWnd, lParam) =>
                {
                    if (IsWindowVisible(hWnd))
                    {
                        windowHandle = hWnd;
                        return false; // Stop enumerating since we've found a visible window
                    }
                    return true; // Continue enumerating
                }, IntPtr.Zero);

                if (windowHandle != IntPtr.Zero)
                    break;
            }

            // Exit the loop if a valid window handle was found
            if (windowHandle != IntPtr.Zero)
                break;

            // Wait a short interval before trying again
            Thread.Sleep(1000);
        }

        return windowHandle;
    }

    /// <summary>
    /// Retrieves all child processes of a given process.
    /// </summary>
    public static List<Process> GetChildProcesses(int pId)
    {
        return new ManagementObjectSearcher($"select processid from win32_process Where parentprocessid = {pId}")
            .Get()
            .Cast<ManagementObject>()
            .Select(mo => Process.GetProcessById(Convert.ToInt32(mo["ProcessID"])))
            .ToList();
    }

    /// <summary>
    /// Retrieves all child processes ids of a given process.
    /// </summary>
    public static List<int> GetChildIds(int pId)
    {
        return new ManagementObjectSearcher($"select processid from win32_process Where parentprocessid = {pId}")
            .Get()
            .Cast<ManagementObject>()
            .Select(mo => Convert.ToInt32(mo["ProcessID"]))
            .ToList();
    }

    public static WINDOWPLACEMENT GetPlacement(IntPtr hwnd)
    {
        var placement = new WINDOWPLACEMENT();
        placement.length = Marshal.SizeOf(placement);
        GetWindowPlacement(hwnd, ref placement);
        return placement;
    }

    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public ShowWindowCommands showCmd;
        public Point ptMinPosition;
        public Point ptMaxPosition;
        public Rectangle rcNormalPosition;
    }

    public class FindHostedProcess
    {
        // Speical handling needs for UWP to get the child window process
        private const string UWPFrameHostApp = "ApplicationFrameHost.exe";
        private const int HostedProcessRetryCount = 3;
        private const int HostedProcessRetryDelayMs = 50;
        private static readonly TimeSpan HostedProcessCacheLifetime = TimeSpan.FromSeconds(2);
        private static readonly ConcurrentDictionary<IntPtr, HostedProcessCacheEntry> HostedProcessesCache = new();

        public FindHostedProcess(IntPtr hWnd)
        {
            try
            {
                if (hWnd == IntPtr.Zero)
                    return;

                uint processId = (uint)WinAPI.GetWindowProcessId(hWnd);
                if (processId == 0)
                    return;

                if (TryGetCachedProcess(hWnd, processId, out ProcessDiagnosticInfo? cachedProcess))
                {
                    _realProcess = cachedProcess;
                    return;
                }

                // try and get the process
                _realProcess = TryGetProcess(processId);

                // Get real process for UWP frame host windows
                if (_realProcess is not null && _realProcess.ExecutableFileName == UWPFrameHostApp)
                {
                    for (int attempt = 0; attempt < HostedProcessRetryCount && _realProcess?.ExecutableFileName == UWPFrameHostApp; attempt++)
                    {
                        EnumChildWindows(hWnd, ChildWindowCallback, IntPtr.Zero);

                        if (_realProcess?.ExecutableFileName != UWPFrameHostApp)
                            break;

                        Thread.Sleep(HostedProcessRetryDelayMs);
                    }
                }

                // failed to retrieve process or still on the frame host
                if (_realProcess is null || _realProcess.ExecutableFileName == UWPFrameHostApp)
                {
                    // use Levenshtein to find the process with closest name only as a last resort
                    Process? process = FindProcessByWindowName(hWnd);
                    if (process is not null)
                        _realProcess = TryGetProcess((uint)process.Id) ?? _realProcess;
                }

                if (_realProcess is not null)
                    HostedProcessesCache[hWnd] = new HostedProcessCacheEntry(_realProcess, processId, Environment.TickCount64);
            }
            catch
            {
                _realProcess = null;
            }
        }

        public ProcessDiagnosticInfo? _realProcess { get; private set; }

        private bool ChildWindowCallback(IntPtr hWnd, IntPtr lparam)
        {
            uint processId = (uint)WinAPI.GetWindowProcessId(hWnd);
            if (processId == 0)
                return true;

            ProcessDiagnosticInfo? childProcess = TryGetProcess(processId);
            if (childProcess is null)
                return true;

            if (childProcess.ExecutableFileName != UWPFrameHostApp)
            {
                _realProcess = childProcess;
                return false;
            }

            return true;
        }

        private static ProcessDiagnosticInfo? TryGetProcess(uint processId)
        {
            try
            {
                return ProcessDiagnosticInfo.TryGetForProcessId(processId);
            }
            catch
            {
                return null;
            }
        }

        private static bool TryGetCachedProcess(IntPtr hWnd, uint processId, out ProcessDiagnosticInfo? process)
        {
            process = null;

            if (!HostedProcessesCache.TryGetValue(hWnd, out HostedProcessCacheEntry? cacheEntry))
                return false;

            if (Environment.TickCount64 - cacheEntry.Timestamp > HostedProcessCacheLifetime.TotalMilliseconds)
            {
                HostedProcessesCache.TryRemove(hWnd, out _);
                return false;
            }

            if (cacheEntry.WindowProcessId != processId)
            {
                HostedProcessesCache.TryRemove(hWnd, out _);
                return false;
            }

            process = cacheEntry.Process;
            return process is not null;
        }

        private sealed class HostedProcessCacheEntry(ProcessDiagnosticInfo process, uint windowProcessId, long timestamp)
        {
            public ProcessDiagnosticInfo Process { get; } = process;
            public uint WindowProcessId { get; } = windowProcessId;
            public long Timestamp { get; } = timestamp;
        }
    }

    #region imports

    [DllImport("kernel32.dll")]
    public static extern bool GetBinaryType(string lpApplicationName, out BinaryType lpBinaryType);

    [DllImport("Kernel32.dll")]
    private static extern uint
        QueryFullProcessImageName(IntPtr hProcess, uint flags, StringBuilder text, out uint size);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumChildWindows(IntPtr hwnd, WindowEnumProc callback, IntPtr lParam);
    public delegate bool WindowEnumProc(IntPtr hwnd, IntPtr lparam);

    public static bool SetForegroundWindow(IntPtr handle)
    {
        return WinAPI.SetForegroundWindow(handle);
    }

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool EnumThreadWindows(uint dwThreadId, EnumThreadDelegate lpfn, IntPtr lParam);
    public delegate bool EnumThreadDelegate(IntPtr hWnd, IntPtr lParam);

    public static bool ShowWindow(IntPtr handle, int nCmdShow)
    {
        return WinAPI.ShowWindow(handle, nCmdShow);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    public static bool IsIconic(IntPtr handle)
    {
        return WinAPI.IsIconic(handle);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(
        IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint processAccess,
        bool bInheritHandle,
        int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryFullProcessImageName(
        IntPtr hProcess,
        int dwFlags,
        StringBuilder lpExeName,
        ref int lpdwSize);

    private const int QueryLimitedInformation = 0x00001000;

    [ComImport]
    [Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376")]
    public class UIHostNoLaunch
    {
    }

    [ComImport]
    [Guid("37c994e7-432b-4834-a2f7-dce1f13b834b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITipInvocation
    {
        void Toggle(IntPtr hwnd);
    }

    public static IntPtr GetDesktopWindow()
    {
        return WinAPI.GetDesktopWindow();
    }

    [DllImport("ntdll.dll", EntryPoint = "NtSuspendProcess", SetLastError = true, ExactSpelling = false)]
    public static extern UIntPtr NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll", EntryPoint = "NtResumeProcess", SetLastError = true, ExactSpelling = false)]
    public static extern UIntPtr NtResumeProcess(IntPtr processHandle);

    #endregion
}

public static class IconUtilities
{
    public static ImageSource ToImageSource(this Icon icon)
    {
        var bitmap = icon.ToBitmap();
        var hBitmap = bitmap.GetHbitmap();

        BitmapSource wpfBitmap = Imaging.CreateBitmapSourceFromHBitmap(
            hBitmap,
            IntPtr.Zero,
            Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());

        if (!WinAPI.DeleteObject(hBitmap)) throw new Win32Exception();

        // Freeze to make it cross-thread accessible
        wpfBitmap.Freeze();

        return wpfBitmap;
    }
}