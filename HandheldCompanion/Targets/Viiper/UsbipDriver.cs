using Microsoft.Win32.SafeHandles;
using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace HandheldCompanion.Targets.Viiper;

internal sealed class UsbipDriver : IDisposable
{
    private static readonly Guid InterfaceId = new("B4030C06-DC5F-4FCC-87EB-E5515A0935C0");
    private readonly SafeFileHandle handle;

    public UsbipDriver()
    {
        Guid guid = InterfaceId;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint result = CM_Get_Device_Interface_List_SizeW(out uint length, ref guid, null, 0);
            if (result != 0)
                throw new IOException($"USBIP discovery failed (CONFIGRET 0x{result:X}).");

            var paths = new char[checked((int)length)];
            result = CM_Get_Device_Interface_ListW(ref guid, null, paths, length, 0);
            if (result == 0x1A) // CR_BUFFER_SMALL: the device list changed between calls.
                continue;
            if (result != 0)
                throw new IOException($"USBIP discovery failed (CONFIGRET 0x{result:X}).");

            int end = Array.IndexOf(paths, '\0');
            if (end <= 0)
                throw new IOException("USBIP UDE driver not found. Install USBIP 0.9.8.1 or newer and restart Windows.");

            handle = CreateFileW(new string(paths, 0, end), 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error, "Cannot open the USBIP UDE driver.");
            }
            return;
        }
        throw new IOException("USBIP device list kept changing during discovery.");
    }

    internal static byte[] CreateAttachRequest(uint busId, uint deviceId, int port)
    {
        if (busId == 0 || deviceId == 0 || port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "A nonzero bus/device and valid TCP port are required.");

        // usbip-win2 v.0.9.8.1 vhci.h: base + imported_device_location + serial + bool.
        // The inherited location has three tail-padding bytes before serial, hence 1124, not 1120.
        var request = new byte[1124];
        BinaryPrimitives.WriteInt32LittleEndian(request, request.Length);
        Encoding.ASCII.GetBytes($"{busId.ToString(CultureInfo.InvariantCulture)}-{deviceId.ToString(CultureInfo.InvariantCulture)}", request.AsSpan(12, 31));
        Encoding.ASCII.GetBytes(port.ToString(CultureInfo.InvariantCulture), request.AsSpan(44, 31));
        Encoding.ASCII.GetBytes("127.0.0.1", request.AsSpan(76, 1024));
        return request;
    }

    public int Attach(uint busId, uint deviceId, int port)
    {
        byte[] request = CreateAttachRequest(busId, deviceId, port);
        // PLUGIN_HARDWARE_ONCE: no background reconnect to a removed/reused bus ID.
        if (!DeviceIoControl(handle, 0x22E018, request, request.Length, request, request.Length, out int returned, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "USBIP attach failed. USBIP 0.9.8.1 or newer is required.");

        int usbPort = BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(4));
        if (returned < 8 || usbPort <= 0)
            throw new IOException("USBIP returned an invalid attach response.");
        return usbPort;
    }

    public void Detach(int port)
    {
        if (port <= 0)
            throw new ArgumentOutOfRangeException(nameof(port));

        var request = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(request, request.Length);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(4), port);
        if (!DeviceIoControl(handle, 0x22E004, request, request.Length, null, 0, out _, IntPtr.Zero))
        {
            int error = Marshal.GetLastWin32Error();
            if (error != 1167) // ERROR_DEVICE_NOT_CONNECTED: it was already unplugged.
                throw new Win32Exception(error, $"USBIP detach failed for port {port}.");
        }
    }

    public void Dispose() => handle.Dispose();

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid guid, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string? deviceId, [Out] char[] buffer, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, [In] byte[] input, int inputLength, [Out] byte[]? output, int outputLength, out int returned, IntPtr overlapped);
}
