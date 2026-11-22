using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using HandheldCompanion.Shared;
using static HandheldCompanion.WinAPI;

namespace HandheldCompanion.Misc
{
    public static class OnScreenKeyboard
    {
        static OnScreenKeyboard()
        {
            var version = Environment.OSVersion.Version;
            switch (version.Major)
            {
                case 6:
                    switch (version.Minor)
                    {
                        case 2:
                            // Windows 10 (ok)
                            break;
                    }
                    break;
                default:
                    break;
            }
        }

        public static void ToggleVisibility()
        {
            ITipInvocation? instance = null;
            try
            {
                Type? type = Type.GetTypeFromCLSID(Guid.Parse("4ce576fa-83dc-4F88-951c-9d0782b4e376"));
                if (type is null)
                    return;

                instance = (ITipInvocation?)Activator.CreateInstance(type);
                if (instance is null)
                    return;

                instance.Toggle(GetDesktopWindow());
            }
            catch (Exception ex)
            {
                LogManager.LogError("Could not toggle Windows touch keyboard: {0}", ex.Message);
            }
            finally
            {
                if (instance is not null)
                    Marshal.ReleaseComObject(instance);
            }
        }

        public static void Show() => _ = TryShowAsync();

        public static async Task<bool> TryShowAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsOpen())
                    return true;

                ToggleVisibility();
                await Task.Delay(200, cancellationToken);
                if (IsOpen())
                    return true;

                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), "Microsoft Shared", "ink", "TabTip.exe");
                using Process? process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                await Task.Delay(200, cancellationToken);
                if (!IsOpen())
                    ToggleVisibility();

                Stopwatch timeout = Stopwatch.StartNew();
                while (timeout.Elapsed < TimeSpan.FromSeconds(2))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (IsOpen())
                        return true;
                    await Task.Delay(100, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                LogManager.LogError("Could not show Windows touch keyboard: {0}", ex.Message);
            }

            return false;
        }

        public static void Hide()
        {
            if (IsOpen())
            {
                ToggleVisibility();
            }
        }


        public static bool Close()
        {
            // find it
            nint handle = FindWindow("IPTIP_Main_Window", string.Empty);
            bool active = handle != IntPtr.Zero;
            if (active)
            {
                // don't check style - just close
                SendMessage(handle, WM_SYSCOMMAND, (IntPtr)SC_CLOSE, IntPtr.Zero);
            }
            return active;
        }

        public static bool IsOpen()
        {
            return GetIsOpen1709() ?? GetIsOpenLegacy();
        }

        private static bool? GetIsOpen1709()
        {
            // if there is a top-level window - the keyboard is closed
            nint wnd = FindWindowEx(IntPtr.Zero, IntPtr.Zero, WindowClass1709, WindowCaption1709);
            if (wnd != IntPtr.Zero)
                return false;

            nint parent = IntPtr.Zero;
            for (; ; )
            {
                parent = FindWindowEx(IntPtr.Zero, parent, WindowParentClass1709);
                if (parent == IntPtr.Zero)
                    return null; // no more windows, keyboard state is unknown

                // if it's a child of a WindowParentClass1709 window - the keyboard is open
                wnd = FindWindowEx(parent, IntPtr.Zero, WindowClass1709, WindowCaption1709);
                if (wnd != IntPtr.Zero)
                    return true;
            }
        }

        private static bool GetIsOpenLegacy()
        {
            nint wnd = FindWindowEx(IntPtr.Zero, IntPtr.Zero, WindowClass);
            if (wnd == IntPtr.Zero)
                return false;

            WindowStyle style = GetWindowStyle(wnd);
            return style.HasFlag(WindowStyle.Visible) && !style.HasFlag(WindowStyle.Disabled);
        }

        private const string WindowClass = "IPTip_Main_Window";
        private const string WindowParentClass1709 = "ApplicationFrameWindow";
        private const string WindowClass1709 = "Windows.UI.Core.CoreWindow";
        private const string WindowCaption1709 = "Microsoft Text Input Application";

        private enum WindowStyle : uint
        {
            Disabled = 0x08000000,
            Visible = 0x10000000,
        }

        private static WindowStyle GetWindowStyle(IntPtr wnd)
        {
            return (WindowStyle)GetWindowLong(wnd, GWL_STYLE);
        }

    }


    [ComImport]
    [Guid("37c994e7-432b-4834-a2f7-dce1f13b834b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITipInvocation
    {
        void Toggle(IntPtr hwnd);
    }
}
