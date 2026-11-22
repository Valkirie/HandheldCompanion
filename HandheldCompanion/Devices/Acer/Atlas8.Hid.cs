using HidLibrary;
using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace HandheldCompanion.Devices.Acer;

public partial class Atlas8
{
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
        private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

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
            SafeFileHandle handle = CreateFile(device.DevicePath, GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);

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
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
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
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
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
