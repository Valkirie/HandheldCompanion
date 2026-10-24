using HandheldCompanion.Shared;
using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace HandheldCompanion.Targets.Viiper;

public sealed class ViiperService : IDisposable
{
    // libviiper has process-global state and can invoke a callback after removal starts.
    // Root one callback for the process; the token rejects callbacks from earlier sessions.
    private static readonly object Sync = new();
    private static readonly LibViiper.FeedbackCallback Callback = OnFeedback;
    private static ViiperService? owner;
    private static long nextSession;
    private readonly Dictionary<(uint Bus, uint Device), (int Port, IntPtr Token)> devices = new();
    private readonly HashSet<uint> buses = new();
    private readonly Channel<(uint Bus, uint Device, IntPtr Token, byte[] Data)> feedback = Channel.CreateBounded<(uint, uint, IntPtr, byte[])>(
        new BoundedChannelOptions(64) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private UsbipDriver? driver;
    private bool initialized;
    private bool disposed;
    private int port;

    public event Action<uint, uint, long, byte[]>? FeedbackReceived;

    public bool IsInitialized { get { lock (Sync) return initialized; } }

    public bool Initialize(string listenAddr = "127.0.0.1:3241")
    {
        lock (Sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (initialized)
                return true;
            if (owner is not null)
                throw new InvalidOperationException("A VIIPER server is already running in this process.");
            if (!IPEndPoint.TryParse(listenAddr, out var endpoint) || !endpoint.Address.Equals(IPAddress.Loopback) || endpoint.Port == 0)
                throw new ArgumentException("The embedded VIIPER server requires 127.0.0.1 and a TCP port from 1 to 65535.", nameof(listenAddr));
            if (LibViiper.viiper_managed_abi() != 1)
                throw new InvalidOperationException("The bundled libviiper.dll has an incompatible managed ABI.");

            driver = new UsbipDriver();
            if (LibViiper.viiper_init(listenAddr) != 0)
            {
                driver.Dispose();
                driver = null;
                LogManager.LogError("VIIPER initialization failed: {0}", LibViiper.GetLastError());
                return false;
            }
            port = endpoint.Port;
            initialized = true;
            Volatile.Write(ref owner, this);
            _ = Task.Run(async () =>
            {
                await foreach (var report in feedback.Reader.ReadAllAsync())
                {
                    lock (Sync)
                    {
                        if (!initialized || !devices.TryGetValue((report.Bus, report.Device), out var device) || device.Token != report.Token)
                            continue;
                    }
                    try { FeedbackReceived?.Invoke(report.Bus, report.Device, report.Token.ToInt64(), report.Data); }
                    catch (Exception ex) { LogManager.LogWarning("VIIPER feedback handler failed: {0}", ex.Message); }
                }
            });
            return true;
        }
    }

    public bool CreateBus(uint busId)
    {
        lock (Sync)
        {
            if (!initialized || busId == 0)
                return false;
            if (buses.Contains(busId))
                return true;
            if (LibViiper.viiper_bus_create(busId) != 0)
            {
                LogManager.LogError("VIIPER bus creation failed: {0}", LibViiper.GetLastError());
                return false;
            }
            buses.Add(busId);
            return true;
        }
    }

    public bool RemoveBus(uint busId)
    {
        lock (Sync)
        {
            if (!initialized || !buses.Contains(busId))
                return false;
            foreach (var key in devices.Keys)
                if (key.Bus == busId)
                    return false;
            if (LibViiper.viiper_bus_remove(busId) != 0)
            {
                LogManager.LogWarning("VIIPER bus removal failed: {0}", LibViiper.GetLastError());
                return false;
            }
            buses.Remove(busId);
            return true;
        }
    }

    public ViiperAddDeviceResult AddDevice(uint busId, string typeName, ushort vid = 0, ushort pid = 0)
    {
        lock (Sync)
        {
            if (!initialized || !buses.Contains(busId) || string.IsNullOrWhiteSpace(typeName))
                return default;
            if (LibViiper.viiper_device_add_ex(busId, typeName, vid, pid, out uint deviceId) != 0)
            {
                LogManager.LogError("VIIPER device creation failed for {0}: {1}", typeName, LibViiper.GetLastError());
                return default;
            }

            try
            {
                IntPtr token = (IntPtr)Interlocked.Increment(ref nextSession);
                if (LibViiper.viiper_device_set_feedback_callback(busId, deviceId, Callback, token) != 0)
                    throw new InvalidOperationException(LibViiper.GetLastError());
                int usbPort = driver!.Attach(busId, deviceId, port);
                devices.Add((busId, deviceId), (usbPort, token));
                LogManager.LogInformation("VIIPER {0} attached on USBIP port {1} (bus={2}, device={3})", typeName, usbPort, busId, deviceId);
                return new ViiperAddDeviceResult(true, deviceId, token.ToInt64());
            }
            catch (Exception ex)
            {
                LogManager.LogError("VIIPER device setup failed: {0}", ex.Message);
                if (LibViiper.viiper_device_remove(busId, deviceId) != 0)
                    LogManager.LogError("VIIPER device rollback failed: {0}", LibViiper.GetLastError());
                return default;
            }
        }
    }

    public bool RemoveDevice(uint busId, uint deviceId)
    {
        lock (Sync)
        {
            if (!initialized || !devices.TryGetValue((busId, deviceId), out var device))
                return false;
            if (device.Port > 0)
            {
                try { driver!.Detach(device.Port); }
                catch (Exception ex)
                {
                    LogManager.LogWarning("VIIPER detach failed: {0}", ex.Message);
                    return false;
                }
                devices[(busId, deviceId)] = (0, device.Token);
            }
            if (LibViiper.viiper_device_remove(busId, deviceId) != 0)
            {
                LogManager.LogError("VIIPER device removal failed: {0}", LibViiper.GetLastError());
                return false;
            }
            devices.Remove((busId, deviceId));
            return true;
        }
    }

    public bool SetInput(uint busId, uint deviceId, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (Sync)
        {
            return initialized && data.Length is > 0 and <= 4096
                && devices.TryGetValue((busId, deviceId), out var device) && device.Port > 0
                && LibViiper.viiper_device_set_input(busId, deviceId, data, data.Length) == 0;
        }
    }

    public string[] GetDeviceTypes()
    {
        lock (Sync)
            return LibViiper.GetDeviceTypes();
    }

    private static void OnFeedback(uint busId, uint deviceId, IntPtr data, int length, IntPtr token)
    {
        try
        {
            var service = Volatile.Read(ref owner);
            if (service is null || data == IntPtr.Zero || length is <= 0 or > 4096)
                return;
            var bytes = new byte[length];
            Marshal.Copy(data, bytes, 0, length);
            // ponytail: 64 queued feedback reports; keep latest state on overflow. Increase only if measured necessary.
            service.feedback.Writer.TryWrite((busId, deviceId, token, bytes));
        }
        catch (Exception ex) { LogManager.LogWarning("VIIPER native feedback failed: {0}", ex.Message); }
    }

    public void Dispose()
    {
        lock (Sync)
        {
            if (disposed)
                return;
            disposed = true;
            try
            {
                if (initialized)
                {
                    Volatile.Write(ref owner, null);
                    foreach (var key in new List<(uint Bus, uint Device)>(devices.Keys))
                        RemoveDevice(key.Bus, key.Device);
                    LibViiper.viiper_shutdown();
                }
            }
            finally
            {
                initialized = false;
                feedback.Writer.TryComplete();
                devices.Clear();
                buses.Clear();
                driver?.Dispose();
                driver = null;
            }
        }
    }
}

public readonly struct ViiperAddDeviceResult(bool success, uint deviceId, long token)
{
    public readonly bool Success = success;
    public readonly uint DeviceId = deviceId;
    public readonly long Token = token;
}
