using HandheldCompanion.Shared;
using Microsoft.Win32.SafeHandles;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace HandheldCompanion.Targets.Viiper;

internal sealed class UsbipDriver : IDisposable
{
    internal const int ImportedDeviceSize = 1132;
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
        WriteLocation(request, "127.0.0.1", port.ToString(CultureInfo.InvariantCulture), $"{busId.ToString(CultureInfo.InvariantCulture)}-{deviceId.ToString(CultureInfo.InvariantCulture)}");
        return request;
    }

    internal static byte[] CreateStopRequest(string host, string service, string busId)
    {
        // base(4) + imported_device_location(1100) + count(4).
        var request = new byte[1108];
        BinaryPrimitives.WriteInt32LittleEndian(request, request.Length);
        WriteLocation(request, host, service, busId);
        return request;
    }

    private static void WriteLocation(byte[] request, string host, string service, string busId)
    {
        WriteAscii(busId, request.AsSpan(12, 32));
        WriteAscii(service, request.AsSpan(44, 32));
        WriteAscii(host, request.AsSpan(76, 1025));
    }

    private static void WriteAscii(string value, Span<byte> destination)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        if (value.Length >= destination.Length)
            throw new ArgumentOutOfRangeException(nameof(value));
        foreach (char character in value)
            if (character <= ' ' || character > 127)
                throw new ArgumentException("USBIP locations must contain non-whitespace ASCII characters.", nameof(value));
        Encoding.ASCII.GetBytes(value, destination);
    }

    internal static List<(int Port, string BusId, string Service, string Host)> ParseImports(byte[] response, int returned)
    {
        if (returned < 4 || returned > response.Length || (returned - 4) % ImportedDeviceSize != 0)
            throw new IOException("USBIP returned a malformed import list.");
        var imports = new List<(int Port, string BusId, string Service, string Host)>();
        for (int offset = 4; offset < returned; offset += ImportedDeviceSize)
        {
            int port = BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(offset));
            if (port <= 0)
                throw new IOException("USBIP returned an invalid imported port.");
            imports.Add((port, ReadAscii(response.AsSpan(offset + 8, 32)),
                ReadAscii(response.AsSpan(offset + 40, 32)), ReadAscii(response.AsSpan(offset + 72, 1025))));
        }
        return imports;
    }

    private static string ReadAscii(ReadOnlySpan<byte> value)
    {
        int end = value.IndexOf((byte)0);
        if (end < 0)
            throw new IOException("USBIP returned an unterminated location.");
        foreach (byte character in value[..end])
            if (character > 127)
                throw new IOException("USBIP returned a non-ASCII location.");
        return Encoding.ASCII.GetString(value[..end]);
    }

    internal static bool MatchesEndpoint(string host, string service, string busId, int serverPort, string? export = null)
    {
        if (!int.TryParse(service, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port != serverPort)
            return false;
        if (!host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            if (!IPAddress.TryParse(host, out var address))
                return false;
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            if (!address.Equals(IPAddress.Loopback))
                return false;
        }
        string[] ids = busId.Split('-');
        return ids.Length == 2 && uint.TryParse(ids[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint bus) && bus > 0
            && uint.TryParse(ids[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint device) && device > 0
            && (export is null || busId == export);
    }

    private List<(int Port, string BusId, string Service, string Host)> GetImports()
    {
        // ponytail: cap enumeration at 4096 imports; extend the cap if the driver supports larger hubs.
        for (int count = 64; count <= 4096; count *= 2)
        {
            var response = new byte[4 + count * ImportedDeviceSize];
            BinaryPrimitives.WriteInt32LittleEndian(response, 4 + ImportedDeviceSize);
            if (DeviceIoControl(handle, 0x22E008, response, 4, response, response.Length, out int returned, IntPtr.Zero))
                return ParseImports(response, returned);
            int error = Marshal.GetLastWin32Error();
            if (error is not 122 and not 234) // ERROR_INSUFFICIENT_BUFFER / ERROR_MORE_DATA
                throw new Win32Exception(error, "USBIP import enumeration failed.");
        }
        throw new IOException("USBIP import list exceeds the supported diagnostic bound.");
    }

    private void StopAttachAttempts(string host, string service, string busId)
    {
        byte[] request = CreateStopRequest(host, service, busId);
        if (!DeviceIoControl(handle, 0x22E014, request, request.Length, request, request.Length, out int returned, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "USBIP targeted reconnect cancellation failed.");
        if (returned != request.Length)
            throw new IOException("USBIP returned an invalid reconnect cancellation response.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(1104));
        if (count > 0)
            LogManager.LogInformation("USBIP reconnect requests cancelled: host={0}, service={1}, export={2}, count={3}", host, service, busId, count);
    }

    public int ReconcileImports(int serverPort, uint busId = 0, uint deviceId = 0)
    {
        if (serverPort is < 1 or > 65535 || (busId == 0) != (deviceId == 0))
            throw new ArgumentOutOfRangeException(nameof(serverPort));
        string? export = null;
        string service = serverPort.ToString(CultureInfo.InvariantCulture);
        if (busId != 0)
        {
            export = $"{busId.ToString(CultureInfo.InvariantCulture)}-{deviceId.ToString(CultureInfo.InvariantCulture)}";
            StopAttachAttempts("127.0.0.1", service, export);
            StopAttachAttempts("localhost", service, export);
            StopAttachAttempts("::ffff:127.0.0.1", service, export);
        }
        int removed = 0;
        foreach (var import in GetImports())
        {
            if (!MatchesEndpoint(import.Host, import.Service, import.BusId, serverPort, export))
                continue;
            StopAttachAttempts(import.Host, import.Service, import.BusId);
            Detach(import.Port);
            StopAttachAttempts(import.Host, import.Service, import.BusId);
            removed++;
        }
        return removed;
    }

    public int Attach(uint busId, uint deviceId, int port)
    {
        byte[] request = CreateAttachRequest(busId, deviceId, port);
        // ONCE disables initial retries only; socket loss can still queue driver reconnects.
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
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, [In] byte[]? input, int inputLength, [Out] byte[]? output, int outputLength, out int returned, IntPtr overlapped);
}
