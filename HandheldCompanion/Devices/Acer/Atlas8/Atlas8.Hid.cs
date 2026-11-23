using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Processors.Intel;
using HidLibrary;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas8
{
    private HidDevice? configuredController;
    private HidStream? commandStream;
    private HidDevice? configuredEc;
    public override bool IsReady()
    {
        lock (updateLock)
            lock (HidWriteLock)
            {
                FindControllerDevices();
                FindEcDevice();
                return hidDevices.Values.Any(device => device.IsConnected);
            }
    }

    private void FindControllerDevices()
    {
        foreach (HidDevice candidate in GetHidDevices(vendorId, productIds, 0))
        {
            int collectionId = 0;
            var caps = candidate.Capabilities;
            foreach (var(id, filter)in hidFilters)
            {
                if (id == EcHidId)
                    continue;
                if (caps.UsagePage != filter.UsagePage || caps.Usage != filter.Usage)
                    continue;
                if (!IsSupportedControllerReport(id, candidate.Attributes.ProductId, candidate.Attributes.Version, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength))
                    continue;
                // OEM reports come from separate USB interfaces, not the command reader.
                if (id == VendorHidId && !candidate.DevicePath.Contains("mi_01", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (id == QamHidId && !candidate.DevicePath.Contains("mi_02", StringComparison.OrdinalIgnoreCase))
                    continue;
                collectionId = id;
                if (id == DInputCommandHidId)
                    collectionId = CommandHidId;
                break;
            }

            Bind(collectionId, candidate);
        }
    }

    private void FindEcDevice()
    {
        // The EC has its own vendor and is not part of the controller's USB device.
        HidFilter filter = hidFilters[EcHidId];
        foreach (HidDevice candidate in GetHidDevices(EcVendorId, EcProductId, 29))
        {
            if (candidate.Capabilities.UsagePage != filter.UsagePage || candidate.Capabilities.Usage != filter.Usage)
            {
                candidate.Dispose();
                continue;
            }

            Bind(EcHidId, candidate);
        }
    }

    private void Bind(int id, HidDevice candidate)
    {
        if (id == 0 || hidDevices.TryGetValue(id, out HidDevice? current) && current.IsConnected)
        {
            candidate.Dispose();
            return;
        }

        if (hidDevices.Remove(id, out HidDevice? disconnected))
            disconnected.Dispose();
        hidDevices[id] = candidate;
    }

    public override bool Open()
    {
        closing = false;
        ipfRetryAfter = 0;
        if (!base.Open())
            return false;
        // A saved policy original means HC did not close normally; restore it before choosing a path.
        IPF.RestorePolicy();
        IsReady();
        ConfigureHardware();
        return true;
    }

    public override void OpenEvents()
    {
        ManagerFactory.deviceManager.HidDeviceArrived += EcDeviceUpdated;
        ManagerFactory.deviceManager.HidDeviceRemoved += EcDeviceUpdated;
        base.OpenEvents();
    }

    private void EcDeviceUpdated(PnPDetails device, Guid interfaceGuid)
    {
        if (device.VendorID != EcVendorId || device.ProductID != EcProductId)
            return;
        Device_Removed();
    }

    protected override void Device_Inserted(bool reScan = false)
    {
        if (closing || !DeviceOpen)
            return;
        IsReady();
        ConfigureHardware();
    }

    private void ConfigureHardware()
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen)
                return;
            // A mode change can replace the controller. Wait for HC's arrival event before reading it.
            if (!ConfigureController())
                return;
            ConfigureEc();
            ConfigureBattery();
            IsReading = true;
            StartReader(VendorHidId);
            StartReader(QamHidId);
        }
    }

    protected override void Device_Removed()
    {
        lock (updateLock)
            lock (HidWriteLock)
            {
                int[] disconnectedIds = hidDevices.Where(pair => !pair.Value.IsConnected).Select(pair => pair.Key).ToArray();
                foreach (int id in disconnectedIds)
                {
                    hidDevices.Remove(id, out HidDevice? disconnected);
                    disconnected?.Dispose();
                }

                if (!hidDevices.ContainsKey(CommandHidId))
                {
                    configuredController = null;
                    commandStream?.Dispose();
                    commandStream = null;
                    lighting = null;
                }

                if (!hidDevices.ContainsKey(EcHidId))
                    configuredEc = null;
                ReleaseButtons();
                readers.Clear();
            }

        if (!closing)
            Device_Inserted(true);
    }

    private void RequireWrite(byte[] packet)
    {
        if (commandStream is null || !commandStream.Write(packet, 1000))
            throw new IOException("Atlas controller write failed; effect unknown, not retried.");
    }

    private byte[] ExchangeController(byte[] packet, Func<byte[], bool> matches)
    {
        if (commandStream is null || !hidDevices.TryGetValue(CommandHidId, out HidDevice? device) || !device.IsConnected)
            throw new IOException("Atlas command HID is unavailable.");
        // This handle also receives other clients' replies. Drain only this command collection, never
        // the independent OEM input readers.
        commandStream.Flush();
        RequireWrite(packet);
        long deadline = Environment.TickCount64 + 1000;
        while (Environment.TickCount64 < deadline)
        {
            long remainingMilliseconds = deadline - Environment.TickCount64;
            int readTimeout = (int)Math.Max(1, remainingMilliseconds);
            byte[]? reply = commandStream.Read(readTimeout);
            if (reply is not null && reply.Length == 64 && reply[0] == 0x10 && reply[3] == 0x3C && matches(reply))
                return reply;
        }

        throw new IOException("Atlas controller reply timed out; command is not retried.");
    }

    protected byte[] ExchangeEc(byte[] payload)
    {
        if (!hidDevices.TryGetValue(EcHidId, out HidDevice? device) || !device.IsConnected || payload.Length < 4 || payload.Length > Math.Min(64, device.Capabilities.FeatureReportByteLength - 1) || BinaryPrimitives.ReadUInt16LittleEndian(payload) != 0xA000)
            throw new IOException("Atlas EC request or endpoint is unavailable.");
        using Mutex mutex = new(false, "Global\\ECHIDFeatureVID_1025&PID_174B");
        bool owned = false;
        try
        {
            // Acer's service uses the same mutex. Keep ownership through the acknowledgement.
            try
            {
                owned = mutex.WaitOne(1000);
            }
            catch (AbandonedMutexException)
            {
                owned = true;
            }

            if (!owned)
                throw new TimeoutException("Atlas EC is busy; no request dispatched.");
            byte[] request = EcFeaturePacket(payload, device.Capabilities.FeatureReportByteLength);
            if (!WriteFeatureReport(device, request))
                throw new IOException("Atlas EC write failed; effect unknown.");
            // SetFeature alone does not confirm the command; read the matching E000 reply.
            Thread.Sleep(20);
            ushort commandCode = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2, 2));
            EcCommand command = (EcCommand)commandCode;
            if (!device.ReadFeatureData(out byte[] reply, 0xA0) || !IsEcReply(reply, command))
                throw new IOException("Atlas EC acknowledgement failed; effect unknown, not retried.");
            byte[] replyPayload = reply.AsSpan(1).ToArray();
            return replyPayload;
        }
        finally
        {
            if (owned)
                mutex.ReleaseMutex();
        }
    }

    /// <summary>An overlapped HID handle whose reads time out and cancel.</summary>
    /// <remarks>
    /// HidLibrary's OpenDevice() opens non-overlapped handles, where Read(timeout) ignores the timeout and
    /// blocks until a report arrives; the idle command lane would then hold the HID lock forever. As in
    /// LibHandheld's AcerControllerTransport, the Atlas lanes are async FileStreams: a timed-out read is
    /// cancelled with CancelIoEx, so it neither consumes a later reply nor outlives its caller, and the
    /// command lane is drained with HidD_FlushQueue, which never touches the separate OEM readers.
    /// </remarks>
    private sealed class HidStream : IDisposable
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_FlushQueue(SafeFileHandle HidDeviceObject);
        private readonly SafeFileHandle handle;
        private readonly FileStream stream;
        private readonly int inputLength;
        private HidStream(SafeFileHandle handle, int inputLength)
        {
            this.handle = handle;
            this.inputLength = inputLength;
            stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
        }

        public static HidStream Open(HidDevice device)
        {
            SafeFileHandle handle = CreateFile(device.DevicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (handle.IsInvalid)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Atlas HID collection could not be opened.");
            return new HidStream(handle, device.Capabilities.InputReportByteLength);
        }

        /// <summary>Discards queued input reports on this handle only.</summary>
        public void Flush()
        {
            if (!HidD_FlushQueue(handle))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Atlas HID input queue could not be flushed.");
        }

        /// <summary>Reads one complete input report, including its ID, or returns null when the timeout elapses.</summary>
        public async Task<byte[]?> ReadAsync(int timeout)
        {
            byte[] buffer = new byte[inputLength];
            using CancellationTokenSource cancellation = new(timeout);
            try
            {
                int read = await stream.ReadAsync(buffer, cancellation.Token).ConfigureAwait(false);
                if (read == buffer.Length)
                    return buffer;
                byte[] partialReport = buffer.AsSpan(0, read).ToArray();
                return partialReport;
            }
            catch (OperationCanceledException)when (cancellation.IsCancellationRequested)
            {
                return null;
            }
        }

        public byte[]? Read(int timeout)
        {
            Task<byte[]?> readTask = ReadAsync(timeout);
            var awaiter = readTask.GetAwaiter();
            return awaiter.GetResult();
        }

        /// <summary>Writes one complete output report; a write that does not finish in time is cancelled.</summary>
        public bool Write(byte[] report, int timeout)
        {
            using CancellationTokenSource cancellation = new(timeout);
            try
            {
                ValueTask writeOperation = stream.WriteAsync(report, cancellation.Token);
                Task writeTask = writeOperation.AsTask();
                var awaiter = writeTask.GetAwaiter();
                awaiter.GetResult();
                return true;
            }
            catch (OperationCanceledException)when (cancellation.IsCancellationRequested)
            {
                return false;
            }
        }

        public void Dispose()
        {
            stream.Dispose();
            handle.Dispose();
        }
    }
}
