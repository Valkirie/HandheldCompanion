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
    private readonly HashSet<(uint Bus, uint Device)> pendingCleanup = new();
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

            LogManager.LogInformation("VIIPER opening USBIP driver for {0}", listenAddr);
            driver = new UsbipDriver();
            LogManager.LogInformation("VIIPER USBIP driver opened; starting native server on {0}", listenAddr);
            if (LibViiper.viiper_init(listenAddr) != 0)
            {
                driver.Dispose();
                driver = null;
                LogManager.LogError("VIIPER initialization failed: {0}", LibViiper.GetLastError());
                return false;
            }
            port = endpoint.Port;
            try
            {
                int removed = driver.ReconcileImports(port);
                LogManager.LogInformation("VIIPER reconciled {0} stale USBIP imports on server port {1}", removed, port);
            }
            catch
            {
                LibViiper.viiper_shutdown();
                driver.Dispose();
                driver = null;
                throw;
            }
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
            foreach (var key in new List<(uint Bus, uint Device)>(pendingCleanup))
                if (!RemoveDevice(key.Bus, key.Device))
                    return default;
            LogManager.LogInformation("VIIPER device creation requested: type={0}, VID={1:X4}, PID={2:X4}, bus={3}", typeName, vid, pid, busId);
            if (LibViiper.viiper_device_add_ex(busId, typeName, vid, pid, out uint deviceId) != 0)
            {
                LogManager.LogError("VIIPER device creation failed for {0}: {1}", typeName, LibViiper.GetLastError());
                return default;
            }

            IntPtr token = (IntPtr)Interlocked.Increment(ref nextSession);
            devices.Add((busId, deviceId), (0, token));
            try
            {
                driver!.ReconcileImports(port, busId, deviceId);
                if (LibViiper.viiper_device_set_feedback_callback(busId, deviceId, Callback, token) != 0)
                    throw new InvalidOperationException(LibViiper.GetLastError());
                LogManager.LogInformation("VIIPER USBIP attach requested: bus={0}, device={1}, serverPort={2}, token={3}", busId, deviceId, port, token);
                int usbPort = driver!.Attach(busId, deviceId, port);
                devices[(busId, deviceId)] = (usbPort, token);
                LogManager.LogInformation("VIIPER {0} attached on USBIP port {1} (bus={2}, device={3})", typeName, usbPort, busId, deviceId);
                return new ViiperAddDeviceResult(true, deviceId, token.ToInt64());
            }
            catch (Exception ex)
            {
                LogManager.LogError("VIIPER device setup failed: bus={0}, device={1}, error={2}", busId, deviceId, ex);
                pendingCleanup.Add((busId, deviceId));
                if (!RemoveDevice(busId, deviceId))
                    LogManager.LogError("VIIPER device rollback pending: bus={0}, device={1}; ownership retained for retry", busId, deviceId);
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
            LogManager.LogInformation("VIIPER device removal requested: bus={0}, device={1}, usbPort={2}, token={3}", busId, deviceId, device.Port, device.Token);
            try { driver!.ReconcileImports(port, busId, deviceId); }
            catch (Exception ex)
            {
                LogManager.LogWarning("VIIPER detach failed: bus={0}, device={1}, usbPort={2}, error={3}", busId, deviceId, device.Port, ex);
                return false;
            }
            devices[(busId, deviceId)] = (0, device.Token);
            if (LibViiper.viiper_device_remove(busId, deviceId) != 0)
            {
                LogManager.LogError("VIIPER device removal failed after USBIP detach: bus={0}, device={1}, error={2}", busId, deviceId, LibViiper.GetLastError());
                return false;
            }
            devices.Remove((busId, deviceId));
            pendingCleanup.Remove((busId, deviceId));
            LogManager.LogInformation("VIIPER device removed: bus={0}, device={1}, remainingDevices={2}", busId, deviceId, devices.Count);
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
                        if (!RemoveDevice(key.Bus, key.Device))
                            LogManager.LogError("VIIPER shutdown could not reconcile bus={0}, device={1}; startup reconciliation will retry", key.Bus, key.Device);
                    LibViiper.viiper_shutdown();
                }
            }
            finally
            {
                initialized = false;
                feedback.Writer.TryComplete();
                devices.Clear();
                pendingCleanup.Clear();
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
