using HandheldCompanion.Shared;
using HandheldCompanion.Targets.Viiper;
using System;
using System.Collections.Generic;

namespace HandheldCompanion.Managers;

public static class ViiperServerManager
{
    private static readonly object Sync = new();
    private static readonly Dictionary<long, ViiperDeviceHandle> devices = new();
    private static ViiperService? service;
    private static uint nextBusId;
    private static uint? busId;
    private static int? configuredPort;

    public static string Host => "127.0.0.1";
    public static int Port { get; private set; } = 3241;
    public static bool IsRunning { get { lock (Sync) return service is not null; } }
    public static int ActiveDeviceCount { get { lock (Sync) return devices.Count; } }

    internal static event Action<ViiperDeviceHandle, byte[]>? FeedbackReceived;
    public delegate void StartedEventHandler();
    public static event StartedEventHandler? Started;
    public delegate void StoppedEventHandler();
    public static event StoppedEventHandler? Stopped;
    public delegate void FailedEventHandler(string reason);
    public static event FailedEventHandler? Failed;

    public static void SetPort(int port)
    {
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));
        lock (Sync)
        {
            if (service is not null && port != Port)
                throw new InvalidOperationException("Stop VIIPER before changing its port.");
            Port = port;
            configuredPort = port;
        }
    }

    public static void Start()
    {
        string? failure = null;
        lock (Sync)
        {
            if (service is not null)
                return;
            _ = UsbipDiagnostics.RequestSnapshot("VIIPER startup");
            var candidate = new ViiperService();
            try
            {
                string host = ManagerFactory.settingsManager.GetString("VIIPERHost");
                if (!string.IsNullOrWhiteSpace(host) && host != Host && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The embedded VIIPER server supports loopback only. Set VIIPERHost to 127.0.0.1.");
                int port = configuredPort ?? ManagerFactory.settingsManager.GetInt("VIIPERPort");
                if (port is < 1 or > 65535)
                    throw new InvalidOperationException("VIIPERPort must be from 1 to 65535.");
                Port = port;
                if (!candidate.Initialize($"{Host}:{Port}"))
                    throw new InvalidOperationException("libviiper could not start; see the log for details.");
                candidate.FeedbackReceived += Service_FeedbackReceived;
                service = candidate;
            }
            catch (Exception ex)
            {
                candidate.Dispose();
                failure = ex.Message;
                LogManager.LogError("VIIPER startup failed: {0}", ex);
            }
        }
        if (failure is not null)
            Failed?.Invoke(failure);
        else
        {
            LogManager.LogInformation("VIIPER server started on {0}:{1}", Host, Port);
            Started?.Invoke();
        }
    }

    public static void Stop()
    {
        lock (Sync)
        {
            if (service is null)
                return;
            try
            {
                service.FeedbackReceived -= Service_FeedbackReceived;
                service.Dispose();
            }
            catch (Exception ex) { LogManager.LogError("VIIPER shutdown failed: {0}", ex.Message); }
            finally
            {
                service = null;
                busId = null;
                devices.Clear();
            }
        }
        LogManager.LogInformation("VIIPER server stopped");
        _ = UsbipDiagnostics.RequestSnapshot("VIIPER stopped");
        Stopped?.Invoke();
    }

    internal static bool TryCreateDevice(string typeName, ushort vendorId, ushort productId, out ViiperDeviceHandle handle)
    {
        lock (Sync)
        {
            handle = default;
            if (service is null)
                return false;
            if (!busId.HasValue)
            {
                uint next = checked(++nextBusId);
                if (!service.CreateBus(next))
                    return false;
                busId = next;
            }
            var added = service.AddDevice(busId.Value, typeName, vendorId, productId);
            _ = UsbipDiagnostics.RequestSnapshot($"VIIPER export creation: bus={busId.Value}, device={added.DeviceId}, success={added.Success}");
            if (!added.Success)
            {
                if (devices.Count == 0)
                {
                    if (service.RemoveBus(busId.Value))
                        busId = null;
                }
                return false;
            }
            handle = new ViiperDeviceHandle(busId.Value, added.DeviceId, vendorId, productId, added.Token);
            devices.Add(handle.Token, handle);
            return true;
        }
    }

    internal static bool SetInput(ViiperDeviceHandle handle, byte[] data)
    {
        lock (Sync)
            return service is not null && devices.TryGetValue(handle.Token, out var current) && current == handle
                && service.SetInput(handle.BusId, handle.DeviceId, data);
    }

    internal static bool RemoveDevice(ViiperDeviceHandle handle)
    {
        lock (Sync)
        {
            if (service is null || !devices.TryGetValue(handle.Token, out var current) || current != handle)
                return false;
            bool removed = service.RemoveDevice(handle.BusId, handle.DeviceId);
            _ = UsbipDiagnostics.RequestSnapshot($"VIIPER export removal: bus={handle.BusId}, device={handle.DeviceId}, token={handle.Token}, success={removed}");
            if (!removed)
                return false;
            devices.Remove(handle.Token);
            if (devices.Count == 0)
            {
                if (!service.RemoveBus(handle.BusId))
                    LogManager.LogWarning("VIIPER could not remove empty bus {0}", handle.BusId);
                else
                    busId = null;
            }
            return true;
        }
    }

    private static void Service_FeedbackReceived(uint bus, uint device, long token, byte[] data)
    {
        ViiperDeviceHandle handle;
        lock (Sync)
        {
            if (!devices.TryGetValue(token, out handle) || handle.BusId != bus || handle.DeviceId != device)
                return;
        }
        FeedbackReceived?.Invoke(handle, data);
    }
}
