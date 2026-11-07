using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace HandheldCompanion.Processors.Intel;

/// <summary>
/// Requests the CPU RAPL power limits from Intel's Innovation Platform Framework (IPF) over its elevated
/// IPC session. IPF applies them itself through its Intel-signed driver (it writes the MCHBAR mirror), so
/// Memory Integrity can stay on and IPF has no competing value of its own to undo.
/// </summary>
/// <remarks>
/// Ported from the
/// <see href="https://github.com/KillerPixelCrew/LibHandheld/blob/fdb323d2abf0f9190a4f78611e1878c7b28b1168/src/LibHandheld/Internal/Transports/IntelIpfTransport.cs">LibHandheld IPF transport</see>
/// (MIT; notice retained in Devices/Acer/LICENSE); the interface, structures and errors are documented in
/// its docs/intel-ipf.md.
/// IPC mode of ipfipc.dll, as Intel's ipf_apploader drives it (github.com/intel/dptf, Apache-2.0):
/// GetIpcInterface -> Ipc_Init -> Ipc_SetAppIface -> IpcSession_Create("pipe://ipfsrv.elevated") ->
/// IpcSession_Connect, then IpcSession_WaitForStop on its own thread as the message pump. The server then
/// calls AppCreate (handing over the primitive function) and ParticipantCreate/DomainCreate; the TCPU
/// participant's first domain is the package (PKG). Limits go through SET_RAPL_POWER_LIMIT (130) with the
/// instance selecting PL1 (0) or PL2 (1), as DPTF does. The elevated role may set but not clear, and IPF
/// drops a client's request when its session closes, so disconnecting is the release. IPF arbitrates RAPL
/// limits across clients and the lowest request wins. Verified on an Atlas PA08-I51 with IPF 2.3 (2026-11-01).
/// </remarks>
public sealed unsafe class IPF : IDisposable
{
    private const int EsifOk = 0;
    private const int GetRaplPowerLimit = 38;
    private const int SetRaplPowerLimit = 130;
    private const int SetRaplPowerLimitEnable = 222;
    private const uint EsifDataUint32 = 3;
    private const uint EsifDataString = 8;
    private const uint EsifDataPower = 26;
    private const byte Pl1 = 0;
    private const byte Pl2 = 1;
    private const string CpuParticipant = "TCPU";
    private const string ElevatedServer = "pipe://ipfsrv.elevated";
    private const string ServiceName = "ipfsvc";
    private const string AppName = "HandheldCompanion";
    private const string AppDescription = "Handheld Companion power limits";
    private const string AppVersion = "1.0.0";

    // IPF_SDK_VERSION from Intel's public ipf_sdk_version.h; any 1.0.x not newer than the server is accepted.
    private const string ClientSdkVersion = "1.0.11402";

    // IpcInterface (pack 1): hdr 8 + 3 x char[20] + 8 function pointers.
    private const int IpcInterfaceSize = 132;
    private const int IpcFunctions = 68;

    // AppInterfaceSet (pack 1): hdr 8 + AppInterface 15 pointers + EsifInterface 8 pointers.
    private const int AppInterfaceSetSize = 192;
    private const int SessionInfoSize = 4 + 64 + 20 + 64 + 1024 + 260 + 20;

    private static readonly object lifecycleLock = new();
    private static IPF? owner;
    private readonly object updateLock = new();
    private readonly List<Delegate> rooted = [];
    private IntPtr library;
    private byte* iface;
    private byte* set;
    private byte* info;
    private ulong session = ulong.MaxValue;
    private bool initialized;
    private bool connected;
    private Thread? pump;
    private volatile bool disposed;
    private bool pumpStopped = true;
    private int sessionLost;

    public event Action<IPF>? SessionLost;
    public bool IsActive => !disposed && created && Volatile.Read(ref sessionLost) == 0 && cpu != 0 && cpuDomain != 0;

    // Captured from the server's callbacks on the IPC thread.
    private volatile bool created;
    private ulong esifHandle;
    private IntPtr primitive;
    private ulong cpu;
    private ulong cpuDomain;

    private IPF()
    { }

    /// <summary>Whether Intel's IPF client library and service are installed; nothing is loaded or run.</summary>
    public static bool IsPresent()
    {
        if (ResolveIpc() is null)
            return false;

        try
        {
            using ServiceController service = new(ServiceName);
            _ = service.Status;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Whether ipfsvc runs; its elevated listener only accepts sessions while it does.</summary>
    public static bool IsRunning()
    {
        try
        {
            using ServiceController service = new(ServiceName);
            return service.Status == ServiceControllerStatus.Running;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Waits for ipfsvc; a restored service takes a few seconds before its listener accepts a session.</summary>
    public static bool WaitForRunning(TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (!IsRunning())
        {
            if (DateTime.UtcNow >= deadline)
                return false;

            Thread.Sleep(250);
        }

        return true;
    }

    #region Intel policy services

    // IPF and DTT both run the policy that lowers MCHBAR PL1 on firmware power paths.
    private static readonly string[] PolicyServices = ["ipfsvc", "esifsvc"];
    private static readonly object policyLock = new();
    private const string PolicySetting = "IntelPolicyOriginal";
    private static bool policyRestartReported;

    /// <summary>Whether HC disabled the policy services and still holds their originals.</summary>
    public static bool PolicyDisabled => !string.IsNullOrEmpty(ManagerFactory.settingsManager.GetString(PolicySetting));

    /// <summary>Disables and stops IPF/DTT while a firmware path owns the limits.</summary>
    /// <remarks>
    /// On the Atlas, IPF lowered MCHBAR PL1 every few seconds and pulled sustained power to 35 W on the EC
    /// path (LibHandheld PROVENANCE.md, 2026-10-31). The first original start mode and run state are saved
    /// before any change and kept until restored, so a crash cannot leave Intel's services disabled.
    /// </remarks>
    public static void DisablePolicy()
    {
        lock (policyLock)
        {
            string saved = ManagerFactory.settingsManager.GetString(PolicySetting);
            if (!string.IsNullOrEmpty(saved))
            {
                if (!ManagerFactory.settingsManager.TrySetProperty(PolicySetting, saved, force: true, notify: false))
                {
                    LogManager.LogWarning("Intel policy services left running: recovery journal could not be saved.");
                    return;
                }
                KeepPolicyOff();
                return;
            }

            List<string> originals = [];
            foreach (string name in PolicyServices)
            {
                try
                {
                    using ServiceController service = new(name);
                    originals.Add($"{name}:{(int)service.StartType}:{(service.Status == ServiceControllerStatus.Stopped ? 0 : 1)}");
                }
                catch (InvalidOperationException)
                {
                    // service is not installed
                }
            }

            if (originals.Count == 0)
                return;

            if (!ManagerFactory.settingsManager.TrySetProperty(PolicySetting, string.Join(";", originals), force: true, notify: false))
            {
                LogManager.LogWarning("Intel policy services left running: recovery journal could not be saved.");
                return;
            }

            foreach (string name in PolicyServices)
            {
                try
                {
                    using ServiceController service = new(name);
                    _ = service.Status;
                    if (!ServiceUtils.ChangeStartMode(service, ServiceStartMode.Disabled, out string error))
                        throw new IOException(error);

                    if (service.Status != ServiceControllerStatus.Stopped)
                        service.Stop();
                }
                catch (InvalidOperationException)
                {
                    // service is not installed
                }
                catch (Exception ex)
                {
                    LogManager.LogWarning("{0} could not be disabled: {1}", name, ex.Message);
                }
            }

            policyRestartReported = false;
            LogManager.LogInformation("Disabled and stopped {0} while the firmware path owns the power limits", string.Join(", ", PolicyServices));
        }
    }

    /// <summary>Stops the policy services again if something restarted them while HC holds them off.</summary>
    public static void KeepPolicyOff()
    {
        if (!PolicyDisabled)
            return;

        foreach (string name in PolicyServices)
        {
            try
            {
                using ServiceController service = new(name);
                if (service.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)
                    continue;

                if (!policyRestartReported)
                {
                    policyRestartReported = true;
                    LogManager.LogWarning("{0} was started again while HC owns the power limits; stopping it", name);
                }

                service.Stop();
            }
            catch (InvalidOperationException)
            {
                // service is not installed
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("{0} could not be kept off: {1}", name, ex.Message);
            }
        }
    }

    /// <summary>Restores the saved start mode and run state; an incomplete restore keeps the record for the next start.</summary>
    public static void RestorePolicy()
    {
        lock (policyLock)
        {
            string saved = ManagerFactory.settingsManager.GetString(PolicySetting);
            if (string.IsNullOrEmpty(saved))
                return;

            bool restored = true;
            foreach (string entry in saved.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = entry.Split(':');
                if (fields.Length != 3 || !int.TryParse(fields[1], out int mode) || !Enum.IsDefined((ServiceStartMode)mode))
                    continue;

                using ServiceController service = new(fields[0]);
                try
                {
                    // Accessing Status will throw if the service does not exist
                    _ = service.Status;
                }
                catch (InvalidOperationException)
                {
                    // service was uninstalled since the record was saved
                    continue;
                }

                try
                {
                    if (!ServiceUtils.ChangeStartMode(service, (ServiceStartMode)mode, out string error))
                        throw new IOException(error);

                    if (fields[2] == "1")
                    {
                        // a service stopped moments ago may still be stopping; keep the record and retry later
                        if (service.Status == ServiceControllerStatus.StopPending)
                            throw new IOException("service is still stopping");

                        if (service.Status == ServiceControllerStatus.Stopped)
                            service.Start();
                    }
                }
                catch (Exception ex)
                {
                    restored = false;
                    LogManager.LogWarning("{0} could not be restored: {1}", fields[0], ex.Message);
                }
            }

            if (!restored)
                return;

            if (!ManagerFactory.settingsManager.TrySetProperty(PolicySetting, string.Empty, force: true, notify: false))
            {
                LogManager.LogWarning("Intel policy services restored, but recovery journal could not be cleared.");
                return;
            }
            LogManager.LogInformation("Restored {0}", string.Join(", ", PolicyServices));
        }
    }

    #endregion

    /// <summary>Opens the elevated IPF session and waits for the CPU participant; ipfsvc must be running.</summary>
    public static IPF Open()
    {
        IPF transport = new();
        lock (lifecycleLock)
        {
            if (owner is not null)
                throw new IOException("The previous IPF session has not finished releasing the IPC library.");
            owner = transport;
        }
        try
        {
            transport.Connect();
            return transport;
        }
        catch
        {
            transport.Dispose();
            throw;
        }
    }

    /// <summary>Reads PL1/PL2 as IPF reports them, in watts.</summary>
    public (double Sustained, double Boost) ReadLimits()
    {
        lock (updateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return (Get(Pl1) / 1000.0, Get(Pl2) / 1000.0);
        }
    }

    /// <summary>Enables PL1 and PL2 and requests both, PL2 first; sent once, never retried.</summary>
    public void WriteLimits(int sustainedWatts, int boostWatts)
    {
        lock (updateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Set(SetRaplPowerLimitEnable, 1, EsifDataUint32, Pl1);
            Set(SetRaplPowerLimitEnable, 1, EsifDataUint32, Pl2);
            Set(SetRaplPowerLimit, checked((uint)boostWatts * 1000), EsifDataPower, Pl2);
            Set(SetRaplPowerLimit, checked((uint)sustainedWatts * 1000), EsifDataPower, Pl1);
        }
    }

    /// <summary>Disconnects; the message pump releases native resources only after it exits.</summary>
    public void Dispose()
    {
        lock (updateLock)
        {
            if (disposed)
                return;

            disposed = true;
            try
            {
                IntPtr* fn = iface is null ? null : (IntPtr*)(iface + IpcFunctions);
                if (connected && fn is not null)
                {
                    ((delegate* unmanaged[Cdecl]<ulong, void>)fn[6])(session);
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("IPF session teardown failed: {0}", ex.Message);
            }

            // Disconnect may wake the pump before returning; its cleanup takes this same lock.
            if (pumpStopped)
                ReleaseNativeResources();
        }
    }

    private void ReleaseNativeResources()
    {
        try
        {
            IntPtr* fn = iface is null ? null : (IntPtr*)(iface + IpcFunctions);
            if (session != ulong.MaxValue && session != 0 && fn is not null)
                ((delegate* unmanaged[Cdecl]<ulong, void>)fn[4])(session);
            if (initialized && fn is not null)
                ((delegate* unmanaged[Cdecl]<void>)fn[1])();
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("IPF native cleanup failed: {0}", ex.Message);
            // Keep SDK ownership and callback roots when native teardown is uncertain.
            return;
        }

        NativeMemory.Free(info);
        NativeMemory.Free(set);
        NativeMemory.Free(iface);
        info = null;
        set = null;
        iface = null;
        if (library != IntPtr.Zero)
        {
            NativeLibrary.Free(library);
            library = IntPtr.Zero;
        }
        rooted.Clear();
        lock (lifecycleLock)
        {
            if (ReferenceEquals(owner, this))
                owner = null;
        }
    }

    private void RunPump(ulong current, IntPtr waitForStop)
    {
        try
        {
            ((delegate* unmanaged[Cdecl]<ulong, void>)waitForStop)(current);
        }
        finally
        {
            InvalidateSession();
            lock (updateLock)
            {
                pumpStopped = true;
                if (disposed)
                    ReleaseNativeResources();
            }
        }
    }

    private void InvalidateSession()
    {
        if (Interlocked.Exchange(ref sessionLost, 1) != 0)
            return;

        // Hardware recovery must not block a native callback or the IPC message pump.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { SessionLost?.Invoke(this); }
            catch (Exception ex) { LogManager.LogWarning("IPF session recovery failed: {0}", ex.Message); }
        });
    }

    private void Connect()
    {
        string path = ResolveIpc() ?? throw new IOException("Intel IPF (ipfipc.dll) is not installed.");
        library = NativeLibrary.Load(path);

        iface = (byte*)NativeMemory.AllocZeroed(256);
        *(uint*)iface = 8; // eIfaceTypeIpfIpc
        *(ushort*)(iface + 4) = 1; // IPC_INTERFACE_VERSION
        *(ushort*)(iface + 6) = IpcInterfaceSize;
        Put(iface + 48, ClientSdkVersion); // Ipc_ClientSdkVersion
        var getInterface = (delegate* unmanaged[Cdecl]<byte*, int>)NativeLibrary.GetExport(library, "GetIpcInterface");
        Check(getInterface(iface), "GetIpcInterface");

        IntPtr* fn = (IntPtr*)(iface + IpcFunctions);
        Check(((delegate* unmanaged[Cdecl]<int>)fn[0])(), "Ipc_Init");
        initialized = true;

        BuildAppInterfaceSet();
        Check(((delegate* unmanaged[Cdecl]<byte*, int>)fn[2])(set), "Ipc_SetAppIface");

        info = (byte*)NativeMemory.AllocZeroed(SessionInfoSize);
        *(uint*)info = 1;
        Put(info + 4, AppName);
        Put(info + 4 + 64, AppVersion);
        Put(info + 4 + 64 + 20, AppDescription);
        Put(info + 4 + 64 + 20 + 64 + 1024, ElevatedServer);
        session = ((delegate* unmanaged[Cdecl]<byte*, ulong>)fn[3])(info);
        if (session == ulong.MaxValue || session == 0)
            throw new IOException("IPF did not create a session for its elevated server.");

        Check(((delegate* unmanaged[Cdecl]<ulong, int>)fn[5])(session), "IpcSession_Connect");
        connected = true;

        // IpcSession_WaitForStop is the message pump that dispatches the server's App calls until the session
        // closes; Intel's loader runs it right after Connect.
        ulong current = session;
        IntPtr waitForStop = fn[7];
        pump = new Thread(() => RunPump(current, waitForStop))
        {
            IsBackground = true,
            Name = "HandheldCompanion IPF session"
        };
        pumpStopped = false;
        try { pump.Start(); }
        catch
        {
            pumpStopped = true;
            throw;
        }

        // The server introduces the app and its participants within about 0.1 s on the Atlas.
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!IsActive && Volatile.Read(ref sessionLost) == 0 && DateTime.UtcNow < deadline)
            Thread.Sleep(25);

        if (!IsActive || primitive == IntPtr.Zero)
            throw new IOException("IPF connected but never created the application session.");

        if (cpu == 0 || cpuDomain == 0)
            throw new IOException("IPF did not report its TCPU participant.");

        LogManager.LogInformation("IPF elevated session open; TCPU {0}, domain {1}", cpu, cpuDomain);
    }

    private uint Get(byte instance)
    {
        uint value = 0u;
        EsifData response = new() { Type = EsifDataPower, Buf = (IntPtr)(&value), BufLen = sizeof(uint) };
        EsifData request = default;
        Check(Primitive(&request, &response, GetRaplPowerLimit, instance), $"GET_RAPL_POWER_LIMIT/{instance}");
        return value;
    }

    private void Set(int primitiveId, uint value, uint type, byte instance)
    {
        uint data = value;
        EsifData request = new() { Type = type, Buf = (IntPtr)(&data), BufLen = sizeof(uint), DataLen = sizeof(uint) };
        EsifData response = default;
        Check(Primitive(&request, &response, primitiveId, instance), $"primitive {primitiveId}/{instance}");
    }

    private int Primitive(EsifData* request, EsifData* response, int primitiveId, byte instance)
    {
        if (!IsActive)
            throw new IOException("IPF session is no longer active.");
        var call = (delegate* unmanaged[Cdecl]<ulong, ulong, ulong, EsifData*, EsifData*, int, byte, int>)primitive;
        return call(esifHandle, cpu, cpuDomain, request, response, primitiveId, instance);
    }

    /// <summary>Fills the 15 AppInterface callbacks; the EsifInterface half is the server's.</summary>
    private void BuildAppInterfaceSet()
    {
        set = (byte*)NativeMemory.AllocZeroed(AppInterfaceSetSize);
        *(uint*)set = 0; // eIfaceTypeApplication
        *(ushort*)(set + 4) = 4; // APP_INTERFACE_VERSION: 64-bit handles
        *(ushort*)(set + 6) = AppInterfaceSetSize;

        IntPtr* app = (IntPtr*)(set + 8);
        app[0] = Root<AppCreateDelegate>(OnCreate);
        app[1] = Root<HandleDelegate>(_ =>
        {
            InvalidateSession();
            return EsifOk;
        });
        app[2] = Root<HandleDelegate>(_ => EsifOk);
        app[3] = Root<HandleDelegate>(_ => EsifOk);
        app[4] = Root<StringDelegate>(data => WriteString(data, AppVersion));
        app[5] = Root<CommandDelegate>((_, _, _, _) => EsifOk);
        app[6] = Root<IntroDelegate>((_, data) => WriteString(data, AppName));
        app[7] = Root<StringDelegate>(data => WriteString(data, AppDescription));
        app[8] = Root<StringDelegate>(data => WriteString(data, AppName));
        app[9] = Root<StatusDelegate>((_, _, _, _) => EsifOk);
        app[10] = Root<ParticipantCreateDelegate>(OnParticipant);
        app[11] = Root<Handle2Delegate>((_, participant) =>
        {
            if (participant == cpu)
                InvalidateSession();
            return EsifOk;
        });
        app[12] = Root<DomainCreateDelegate>(OnDomain);
        app[13] = Root<Handle3Delegate>((_, participant, domain) =>
        {
            if (participant == cpu && domain == cpuDomain)
                InvalidateSession();
            return EsifOk;
        });
        app[14] = Root<EventDelegate>((_, _, _, _, _) => EsifOk);
    }

    private int OnCreate(byte* interfaceSet, ulong handle, ulong* appHandle, IntPtr appData, int state)
    {
        esifHandle = handle;
        *appHandle = 0x48434F4D; // 'HCOM'

        // EsifInterface follows the 15 AppInterface pointers; its third pointer is fPrimitiveFuncPtr.
        primitive = ((IntPtr*)(interfaceSet + 8 + (15 * 8)))[2];
        created = true;
        return EsifOk;
    }

    private int OnParticipant(ulong app, ulong participant, IntPtr data, int state)
    {
        // AppParticipantData (pack 1): version + reserved (4), EsifData fDriverType, fDeviceType, fName.
        if (string.Equals(EsifString(data, 4 + (2 * sizeof(EsifData))), CpuParticipant, StringComparison.OrdinalIgnoreCase))
            cpu = participant;

        return EsifOk;
    }

    private int OnDomain(ulong app, ulong participant, ulong domain, IntPtr data, int state)
    {
        // The participant's first domain is its package domain (D0, "PKG" on TCPU).
        if (participant == cpu && cpuDomain == 0)
            cpuDomain = domain;

        return EsifOk;
    }

    private static string EsifString(IntPtr data, int offset)
    {
        if (data == IntPtr.Zero)
            return string.Empty;

        IntPtr buf = Marshal.ReadIntPtr(data, offset + 4);
        return buf == IntPtr.Zero ? string.Empty : Marshal.PtrToStringAnsi(buf) ?? string.Empty;
    }

    private static int WriteString(EsifData* data, string value)
    {
        if (data is null || data->Buf == IntPtr.Zero || data->BufLen == 0)
            return EsifOk;

        byte[] bytes = Encoding.ASCII.GetBytes(value + '\0');
        int count = Math.Min(bytes.Length, (int)data->BufLen);
        Marshal.Copy(bytes, 0, data->Buf, count);
        data->DataLen = (uint)count;
        data->Type = EsifDataString;
        return EsifOk;
    }

    private static void Put(byte* target, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        Marshal.Copy(bytes, 0, (IntPtr)target, bytes.Length);
    }

    private IntPtr Root<T>(T callback) where T : Delegate
    {
        // The server calls these from its own thread for the session's lifetime; keep them alive.
        rooted.Add(callback);
        return Marshal.GetFunctionPointerForDelegate(callback);
    }

    private static void Check(int rc, string what)
    {
        if (rc != EsifOk)
            throw new IOException($"{what} failed with ESIF error 0x{rc:X}.");
    }

    private static string? ResolveIpc()
    {
        string store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32",
            "DriverStore", "FileRepository");

        if (!Directory.Exists(store))
            return null;

        return Directory.EnumerateDirectories(store, "ipf_cpu.inf_*")
            .Select(directory => Path.Combine(directory, "ipfipc.dll"))
            .FirstOrDefault(File.Exists);
    }

    // esif_data is declared under #pragma pack(1): type@0, buf_ptr@4, buf_len@12, data_len@16 (20 bytes).
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct EsifData
    {
        public uint Type;
        public IntPtr Buf;
        public uint BufLen;
        public uint DataLen;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AppCreateDelegate(byte* interfaceSet, ulong handle, ulong* appHandle, IntPtr appData, int state);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int HandleDelegate(ulong handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Handle2Delegate(ulong first, ulong second);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Handle3Delegate(ulong first, ulong second, ulong third);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StringDelegate(EsifData* data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IntroDelegate(ulong app, EsifData* data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CommandDelegate(ulong app, uint argc, EsifData* argv, EsifData* response);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StatusDelegate(ulong app, int command, uint input, EsifData* output);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ParticipantCreateDelegate(ulong app, ulong participant, IntPtr data, int state);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DomainCreateDelegate(ulong app, ulong participant, ulong domain, IntPtr data, int state);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EventDelegate(ulong app, ulong participant, ulong domain, EsifData* data, EsifData* guid);
}
