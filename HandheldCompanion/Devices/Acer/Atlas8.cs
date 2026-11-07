using HandheldCompanion.Commands.Functions.HC;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Processors.Intel;
using HandheldCompanion.Shared;
using HidLibrary;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using WindowsInput.Events;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices.Acer;

/// <summary>HC device support for the Acer Predator Atlas 8 (PA08-I51).</summary>
/// <remarks>
/// Protocols adapted from the
/// <see href="https://github.com/KillerPixelCrew/LibHandheld/tree/fdb323d2abf0f9190a4f78611e1878c7b28b1168/src/LibHandheld/Families/Acer">LibHandheld Acer implementation</see>
/// (MIT; notice retained in Devices/Acer/LICENSE), hardware verified on a PA08-I51.
/// Additional OEM input captures and Linux-specific hardware observations come from
/// <see href="https://github.com/ShadowBlip/InputPlumber/issues/759">InputPlumber issue #759</see>.
/// See docs/acer-atlas8.md for the audit scope, HC adaptations, and outstanding hardware validation.
/// </remarks>
public partial class Atlas8 : IDevice
{
    // OEM readers and button state belong to this device, not the XInput controller.
    private readonly Dictionary<int, Task> readers = [];
    private readonly Dictionary<ButtonFlags, bool> buttons = [];
    private readonly object inputLock = new();
    private readonly Timer guideRelease;
    private int readGeneration;
    private bool closing;
    private HidDevice? configuredController;
    private HidStream? commandStream;
    private HidDevice? configuredEc;

    // ponytail: Recovery is in memory; crash recovery needs a persistent firmware-bound journal.
    private byte[]? originalControllerMode;
    private byte[]? originalPowerProfile;
    private byte? originalPowerMode;
    private bool powerChanged;
    private bool controllerChanged;

    // Retain lighting RAM so an update never replaces unrelated profile bytes.
    private byte[]? lighting;
    private int ledBrightness = 100;
    private bool ledEnabled = true;
    private Color leftColor = Colors.White;
    private Color rightColor = Colors.White;
    private byte ledEffect = 1;
    private int ledSpeed = 100;

    private int minimumPower;
    private int maximumPower;
    private int maximumBoost;
    private bool cpuTemperature;
    private bool? originalBatteryProtection;
    private bool batteryChanged;
    private readonly int?[] originalFanBehaviors = new int?[2];
    private readonly int?[] originalFanSpeeds = new int?[2];
    private bool fansChanged;
    private int fanDuty = -1;
    private readonly Timer fanRearm;

    // IPF holds PL1 where the EC path falls to 35 W after about 50 s; the EC keeps Manual open at its maxima.
    private readonly bool hasIPF = IPF.IsPresent();
    private IPF? ipf;
    private int ipfGeneration;
    private bool ipfOpening;
    private long ipfRetryAfter;
    private bool manualOpened;
    private bool ipfApplied;
    private int ipfSustained;
    private int ipfBoost;

    #region Device setup

    public Atlas8()
    {
        ProductModel = "Acer Predator Atlas 8";
        ProductIllustration = "device_acer_atlas8";

        vendorId = ControllerVendorId;
        productIds = [XInputProductId, DInputProductId];

        // Several collections share a PID, so this device keys filters by collection ID.
        // Both controller modes bind their command collection to CommandHidId.
        hidFilters = new()
        {
            { CommandHidId, new HidFilter(unchecked((short)0xFFA0), 1) },
            { DInputCommandHidId, new HidFilter(unchecked((short)0xFFF0), 0x40) },
            { VendorHidId, new HidFilter(unchecked((short)0xFFF1), 0xF5) },
            { QamHidId, new HidFilter(0x88, 1) },
            { EcHidId, new HidFilter(unchecked((short)0xFF05), 1) }
        };
        // nominal limits; the EC supplies the supported range when the device opens
        nTDP = new double[] { 25, 25, 37 };
        cTDP = new double[] { AttendedMinimumWatts, 40 };
        cTDPBoost = 65;

        DevicePowerProfiles[0].TDPOverrideValues = (double[])nTDP.Clone();

        // device specific capacities
        // the hardware probes in Open() withdraw any control the firmware does not confirm
        Capabilities |= DeviceCapabilities.OEMCPU;
        Capabilities |= DeviceCapabilities.InternalSensor;
        Capabilities |= DeviceCapabilities.FanControl;
        Capabilities |= DeviceCapabilities.BatteryChargeLimit;
        Capabilities |= DeviceCapabilities.DynamicLighting;
        Capabilities |= DeviceCapabilities.DynamicLightingBrightness;
        Capabilities |= DeviceCapabilities.DynamicLightingSecondLEDColor;

        // dynamic lighting capacities
        DynamicLightingCapabilities |= LEDLevel.SolidColor;
        DynamicLightingCapabilities |= LEDLevel.Breathing;
        DynamicLightingCapabilities |= LEDLevel.Ambilight;

        // Atlas manual profiles; added tiers use fixed GUIDs so each start finds the same profile
        DevicePowerProfiles.Add(new("Battery Saver", "Atlas manual profile: 8 W sustained, 8 W boost.")
        {
            Default = true,
            DeviceDefault = true,
            OSPowerMode = OSPowerMode.BetterBattery,
            Guid = new Guid("eeb5b374-637b-449c-81e2-bfcfebf96209"),
            TDPOverrideEnabled = true,
            TDPOverrideValues = new[] { 8.0d, 8.0d, 8.0d }
        });

        DevicePowerProfiles.Add(new("Efficiency", "Atlas manual profile: 12 W sustained, 15 W boost.")
        {
            Default = true,
            DeviceDefault = true,
            OSPowerMode = OSPowerMode.BetterBattery,
            Guid = new Guid("606ed085-d7d5-49c4-8a3b-484aaf8f67d2"),
            TDPOverrideEnabled = true,
            TDPOverrideValues = new[] { 12.0d, 12.0d, 15.0d }
        });

        DevicePowerProfiles.Add(new("Light", "Atlas manual profile: 15 W sustained, 20 W boost.")
        {
            Default = true,
            DeviceDefault = true,
            OSPowerMode = OSPowerMode.BetterBattery,
            Guid = new Guid("14d0c1c5-c066-4bb2-93b4-5f627727de63"),
            TDPOverrideEnabled = true,
            TDPOverrideValues = new[] { 15.0d, 15.0d, 20.0d }
        });

        DevicePowerProfiles.Add(new("Quiet", "Atlas manual profile: 20 W sustained, 20 W boost.")
        {
            Default = true,
            DeviceDefault = true,
            OSPowerMode = OSPowerMode.BetterBattery,
            Guid = BetterBatteryGuid,
            TDPOverrideEnabled = true,
            TDPOverrideValues = new[] { 20.0d, 20.0d, 20.0d }
        });

        DevicePowerProfiles.Add(new("Balanced", "Atlas manual profile: 25 W sustained, 37 W boost.")
        {
            Default = true,
            DeviceDefault = true,
            OSPowerMode = OSPowerMode.BetterPerformance,
            Guid = BetterPerformanceGuid,
            TDPOverrideEnabled = true,
            TDPOverrideValues = new[] { 25.0d, 25.0d, 37.0d }
        });

        DevicePowerProfiles.Add(new("Turbo", "Atlas manual profile: 30 W sustained, 37 W boost.")
        {
            Default = true,
            DeviceDefault = true,
            OSPowerMode = OSPowerMode.BestPerformance,
            Guid = BestPerformanceGuid,
            TDPOverrideEnabled = true,
            TDPOverrideValues = new[] { 30.0d, 30.0d, 37.0d }
        });

        DevicePowerProfiles.Add(new("Full Power", "Atlas manual profile: 40 W sustained, 65 W boost.")
        {
            Default = true,
            DeviceDefault = true,
            OSPowerMode = OSPowerMode.BestPerformance,
            Guid = new Guid("fd7195b9-f4c4-49b4-9e31-1848f65ecf2f"),
            TDPOverrideEnabled = true,
            TDPOverrideValues = new[] { 40.0d, 40.0d, 65.0d }
        });

        // Front-left is the Task key (Guide notification), front-right the Predator key (Quick Access lane).
        OEMChords.Add(new KeyboardChord(name: "Guide / Task", button: ButtonFlags.OEM1));
        OEMChords.Add(new KeyboardChord(name: "Predator / Quick Access", button: ButtonFlags.OEM2));
        OEMChords.Add(new KeyboardChord(name: "M1 (right)", button: ButtonFlags.OEM3));
        OEMChords.Add(new KeyboardChord(name: "M2 (left)", button: ButtonFlags.OEM4));

        // Acer's stack injects LeftWin+G about 200 ms after the Guide notification, which opens Game Bar over
        // HC. Guide already arrives as OEM1 from the vendor lane, so the injected chord is only swallowed.
        OEMChords.Add(new KeyboardChord("Win+G", [KeyCode.LWin, KeyCode.G], [KeyCode.G, KeyCode.LWin], true, ButtonFlags.None));

        DeviceHotkeys[typeof(MainWindowCommands)].inputsChord.ButtonState[ButtonFlags.OEM1] = true;
        DeviceHotkeys[typeof(QuickToolsCommands)].inputsChord.ButtonState[ButtonFlags.OEM2] = true;

        // Guide sends a press notification without a corresponding release report.
        guideRelease = new(_ => SetButton(ButtonFlags.OEM1, false));
        fanRearm = new(_ => RearmFans());
    }

    public override bool HasIPF => hasIPF;

    public override void Initialize(bool FirstStart, bool NewUpdate)
    {
        // IPF is the only path that holds sustained power; the EC path and KX fall back to 35 W after about
        // 50 s. Without IPF, HC's default stays. A later user choice stays.
        TDPMethod method = (TDPMethod)ManagerFactory.settingsManager.GetInt("ConfigurableTDPMethod");
        if (hasIPF && (FirstStart || NewUpdate && method == TDPMethod.Default))
            ManagerFactory.settingsManager.SetProperty("ConfigurableTDPMethod", (int)TDPMethod.IPF);

        base.Initialize(FirstStart, NewUpdate);
    }

    #endregion

    #region HID discovery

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

            foreach (var (id, filter) in hidFilters)
            {
                if (id == EcHidId)
                    continue;

                if (caps.UsagePage != filter.UsagePage || caps.Usage != filter.Usage)
                    continue;

                if (!IsSupportedControllerReport(id, candidate.Attributes.ProductId, candidate.Attributes.Version,
                    caps.InputReportByteLength, caps.OutputReportByteLength))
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

    #endregion

    #region Device initialization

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

    private bool ConfigureController()
    {
        if (!hidDevices.TryGetValue(CommandHidId, out HidDevice? command) || !command.IsConnected)
            return true;

        if (ReferenceEquals(command, configuredController))
            return true;

        try
        {
            // The command lane needs reads that time out; see HidStream.
            commandStream?.Dispose();
            commandStream = HidStream.Open(command);

            byte[] mode = ExchangeController(ModePacket(),
                reply => (ControllerCommand)reply[4] == ControllerCommand.ReadModeAck);
            if (mode[5] > 6 || mode[6] > 2)
                throw new IOException("Unsupported Atlas controller mode.");

            // Retain the original modes before enabling native rear-button reports.
            originalControllerMode ??= [mode[5], mode[6]];
            configuredController = command;

            if (mode[5] != 1 || mode[6] != 1)
            {
                controllerChanged = true;
                RequireWrite(ModePacket(1));
                Thread.Sleep(20);

                // DInput and XInput use different PIDs; this handle cannot survive the switch.
                if (command.Attributes.ProductId == DInputProductId)
                    return false;

                byte[] applied = ExchangeController(ModePacket(),
                    reply => (ControllerCommand)reply[4] == ControllerCommand.ReadModeAck);
                if (applied[5] != 1 || applied[6] != 1)
                    throw new IOException("Atlas rear-key mode was not confirmed.");
            }

            lighting = ReadLighting();

            Capabilities |= DeviceCapabilities.DynamicLighting;
            Capabilities |= DeviceCapabilities.DynamicLightingBrightness;
            Capabilities |= DeviceCapabilities.DynamicLightingSecondLEDColor;
        }
        catch (Exception ex)
        {
            // Without a retained lighting section no edit can preserve the other profile bytes.
            Capabilities &= ~DeviceCapabilities.DynamicLighting;
            Capabilities &= ~DeviceCapabilities.DynamicLightingBrightness;
            Capabilities &= ~DeviceCapabilities.DynamicLightingSecondLEDColor;
            LogManager.LogWarning("Atlas controller initialization: {0}", ex.Message);
        }

        return true;
    }

    private void ConfigureEc()
    {
        // Fan discovery needs the EC health mask; without the EC no fan topology is confirmed.
        if (!hidDevices.TryGetValue(EcHidId, out HidDevice? ec) || !ec.IsConnected)
        {
            Capabilities &= ~DeviceCapabilities.FanControl;
            return;
        }

        if (ReferenceEquals(ec, configuredEc))
            return;

        try
        {
            ec.OpenDevice();

            // Power bounds are firmware values, not the processor's advertised TDP range. The PL1 floor is
            // the lower of selector 1 and the attended 8 W; the maxima stay selectors 2 and 4 on every path.
            int min = Math.Min(ReadPowerBound(1), AttendedMinimumWatts);
            int max = ReadPowerBound(2);
            int boost = ReadPowerBound(4);

            if (min <= 0 || max < min || boost < max || boost > 200)
                throw new IOException("Invalid Atlas firmware power bounds.");

            byte[] profile = ExchangeEc(EcPacket(EcCommand.PowerProfile, 2, ManualMode));
            if (profile[5] != ManualMode)
                throw new IOException("Atlas manual profile selector mismatch.");

            byte[] mode = ExchangeEc(EcPacket(EcCommand.OperatingMode, 2));
            if (mode[4] > 3)
                throw new IOException("Unsupported Atlas power mode.");

            // Preserve the entire manual profile, including fields HC does not own.
            originalPowerProfile ??= profile[..25];
            originalPowerMode ??= mode[4];

            minimumPower = min;
            maximumPower = max;
            maximumBoost = boost;
            cTDP = new double[] { min, max };
            cTDPBoost = boost;
            configuredEc = ec;

            byte[] healthReply = ExchangeEc(EcPacket(EcCommand.Health, 1, 0));
            ushort health = BinaryPrimitives.ReadUInt16LittleEndian(healthReply.AsSpan(5));

            // Health bit 0 declares the CPU temperature measurement.
            cpuTemperature = (health & 1) != 0;

            // Only the measured Atlas topology is supported: SYS and SYS2, not CPU/GPU selectors.
            bool fans = false;
            if (health == 0x02CD)
            {
                using ManagementObjectSearcher searcher = new("root\\WMI", "SELECT * FROM AcerGamingFunction");
                using ManagementObjectCollection collection = searcher.Get();

                fans = collection.Count != 0;
            }

            if (fans)
                Capabilities |= DeviceCapabilities.FanControl;
            else
            {
                Capabilities &= ~DeviceCapabilities.FanControl;
                LogManager.LogWarning("Atlas fan control unavailable: health mask 0x{0:X4} or AcerGamingFunction missing", health);
            }
        }
        catch (Exception ex)
        {
            Capabilities &= ~DeviceCapabilities.FanControl;
            LogManager.LogWarning("Atlas EC initialization: {0}", ex.Message);
        }
    }

    private void ConfigureBattery()
    {
        try
        {
            if (ReadBatteryProtection() is bool protection)
            {
                originalBatteryProtection ??= protection;
                Capabilities |= DeviceCapabilities.BatteryChargeLimit;
            }
            else
            {
                Capabilities &= ~DeviceCapabilities.BatteryChargeLimit;
                LogManager.LogWarning("Atlas battery protection unavailable: firmware does not declare it");
            }
        }
        catch (Exception ex)
        {
            Capabilities &= ~DeviceCapabilities.BatteryChargeLimit;
            LogManager.LogWarning("Atlas battery initialization: {0}", ex.Message);
        }
    }

    #endregion

    #region OEM input

    private void StartReader(int id)
    {
        if (!hidDevices.TryGetValue(id, out HidDevice? device) || !device.IsConnected)
            return;

        if (readers.TryGetValue(id, out Task? reader) && !reader.IsCompleted)
            return;

        int generation = readGeneration;
        readers[id] = Task.Run(() => ReadLoopAsync(device, id, generation));
    }

    private async Task ReadLoopAsync(HidDevice device, int id, int generation)
    {
        HidStream? stream = null;

        try
        {
            stream = HidStream.Open(device);

            // A disconnect fails the pending read, and Device_Removed() retires this generation.
            while (IsReading && generation == readGeneration)
            {
                // Bounded, cancelled reads allow disconnect/close to retire this reader promptly.
                byte[]? report = await stream.ReadAsync(100).ConfigureAwait(false);
                if (report is null)
                    continue;

                lock (inputLock)
                {
                    // A previous connection must not publish input after a replacement was bound.
                    if (!IsReading || generation != readGeneration)
                        break;

                    HandleInputReport(id, report);
                }
            }
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas OEM reader stopped: {0}", ex.Message);
        }
        finally
        {
            stream?.Dispose();

            lock (inputLock)
            {
                if (generation == readGeneration)
                {
                    if (id == VendorHidId)
                    {
                        SetButton(ButtonFlags.OEM1, false);
                        SetButton(ButtonFlags.OEM3, false);
                        SetButton(ButtonFlags.OEM4, false);
                    }
                    else
                        SetButton(ButtonFlags.OEM2, false);
                }
            }
        }
    }

    private void HandleInputReport(int id, byte[] report)
    {
        if (id == VendorHidId)
        {
            // Rear reports contain the full held state: M1 is right, M2 is left.
            if (TryDecodeRear(report, out bool left, out bool right))
            {
                SetButton(ButtonFlags.OEM3, right);
                SetButton(ButtonFlags.OEM4, left);
            }
            else if (IsGuidePress(report))
            {
                SetButton(ButtonFlags.OEM1, true);
                guideRelease.Change(KeyPressDelay, Timeout.Infinite);
            }

            return;
        }

        // QAM has native press/release reports on its own collection.
        if (TryDecodeQam(report, out bool pressed))
            SetButton(ButtonFlags.OEM2, pressed);
    }

    private void SetButton(ButtonFlags button, bool pressed)
    {
        lock (inputLock)
        {
            if (buttons.GetValueOrDefault(button) == pressed)
                return;

            buttons[button] = pressed;

            if (pressed)
                KeyPress(button);
            else
                KeyRelease(button);
        }
    }

    private void ReleaseButtons()
    {
        lock (inputLock)
        {
            IsReading = false;
            readGeneration++;
            guideRelease.Change(Timeout.Infinite, Timeout.Infinite);

            foreach (ButtonFlags button in buttons.Keys.ToArray())
                SetButton(button, false);
        }
    }

    protected override void Device_Removed()
    {
        lock (updateLock)
        lock (HidWriteLock)
        {
            foreach (int id in hidDevices.Where(pair => !pair.Value.IsConnected).Select(pair => pair.Key).ToArray())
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

    #endregion

    #region Controller HID commands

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
            byte[]? reply = commandStream.Read((int)Math.Max(1, deadline - Environment.TickCount64));
            if (reply is not null && reply.Length == 64 && reply[0] == 0x10 && reply[3] == 0x3C && matches(reply))
                return reply;
        }

        throw new IOException("Atlas controller reply timed out; command is not retried.");
    }

    #endregion

    #region EC power and temperature

    private byte[] ExchangeEc(byte[] payload)
    {
        if (!hidDevices.TryGetValue(EcHidId, out HidDevice? device) || !device.IsConnected ||
            payload.Length < 4 || payload.Length > Math.Min(64, device.Capabilities.FeatureReportByteLength - 1) ||
            BinaryPrimitives.ReadUInt16LittleEndian(payload) != 0xA000)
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

            byte[] request = new byte[device.Capabilities.FeatureReportByteLength];
            request[0] = 0xA0;
            payload.CopyTo(request, 1);

            if (!WriteFeatureReport(device, request))
                throw new IOException("Atlas EC write failed; effect unknown.");

            // SetFeature alone does not confirm the command; read the matching E000 reply.
            Thread.Sleep(20);

            if (!device.ReadFeatureData(out byte[] reply, 0xA0) ||
                !IsEcReply(reply, (EcCommand)BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2))))
                throw new IOException("Atlas EC acknowledgement failed; effect unknown, not retried.");

            return reply[1..];
        }
        finally
        {
            if (owned)
                mutex.ReleaseMutex();
        }
    }

    private int ReadPowerBound(byte selector)
    {
        byte[] reply = ExchangeEc(PowerBoundPacket(selector));
        if (reply[25] != selector)
            throw new IOException("Atlas power bound selector mismatch.");

        return BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(26));
    }

    public override void set_long_limit(int limit) => SetPowerLimit(limit, false);
    public override void set_short_limit(int limit) => SetPowerLimit(limit, true);

    private bool UseIPFMethod =>
        hasIPF && (TDPMethod)ManagerFactory.settingsManager.GetInt("ConfigurableTDPMethod") == TDPMethod.IPF;

    private void SetPowerLimit(int limit, bool boost)
    {
        int generation;
        TDPMethod method;
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || originalPowerProfile is null || configuredEc is null)
                return;

            method = (TDPMethod)ManagerFactory.settingsManager.GetInt("ConfigurableTDPMethod");
            if (method != TDPMethod.OEM && method != TDPMethod.IPF)
                return;

            if (ipf is not null && !ipf.IsActive)
                CloseIPF();
            generation = ipfGeneration;
        }

        // Opening the session waits for IPF's callbacks, so it never runs under the HID lock.
        bool useIPF = method == TDPMethod.IPF && UseIPFMethod && OpenIPF(generation);

        lock (HidWriteLock)
        {
            if (generation != ipfGeneration ||
                method != (TDPMethod)ManagerFactory.settingsManager.GetInt("ConfigurableTDPMethod") ||
                closing || !DeviceOpen || originalPowerProfile is null || configuredEc is null)
                return;

            try
            {
                // HC's TDP override can reach past the firmware range; apply the nearest supported value.
                limit = Math.Clamp(limit, minimumPower, boost ? maximumBoost : maximumPower);

                if (useIPF && ipf is not null)
                {
                    try
                    {
                        SetIPFLimit(limit, boost);
                    }
                    catch
                    {
                        // Bound the EC before withdrawing a partial or failed IPF request.
                        CloseIPF();
                        throw;
                    }
                    return;
                }

                // An IPF fallback must leave the service available for reconnection.
                if (method == TDPMethod.OEM)
                    IPF.DisablePolicy();

                // Edit the retained manual profile rather than constructing a zero-filled replacement.
                byte[] profile = ExchangeEc(EcPacket(EcCommand.PowerProfile, 2, ManualMode))[..25];
                (int sustained, int fast) = PairLimits(BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(6)),
                    BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(10)), limit, boost);

                ipfSustained = sustained;
                ipfBoost = fast;
                SetEcLimits(sustained, fast, profile);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas power limit: {0}", ex.Message);
            }
        }
    }

    private void SetEcLimits(int sustained, int fast, byte[]? profile = null)
    {
        if (sustained < minimumPower || sustained > maximumPower || fast < sustained || fast > maximumBoost)
            throw new IOException("Atlas manual limits are outside firmware bounds.");

        profile ??= ExchangeEc(EcPacket(EcCommand.PowerProfile, 2, ManualMode))[..25];
        powerChanged = true;
        ExchangeEc(PowerProfilePacket(profile, sustained, fast));
        ExchangeEc(EcPacket(EcCommand.OperatingMode, 1, ManualMode));
        manualOpened = false;
    }

    /// <summary>Requests PL1/PL2 from IPF, retaining bounded EC limits until the request succeeds.</summary>
    /// <remarks>
    /// Every changed limit selects Manual again because the firmware needs the mode switch. IPF keeps an
    /// accepted request by itself, so unchanged watchdog repeats confirm both session liveness and Manual.
    /// </remarks>
    private void SetIPFLimit(int limit, bool boost)
    {
        (int sustained, int fast) = PairLimits(ipfSustained, ipfBoost, limit, boost);

        if (sustained < minimumPower || sustained > maximumPower || fast > maximumBoost)
            throw new IOException("Atlas IPF limits are outside firmware bounds.");

        if (ipf!.IsActive && ipfApplied && sustained == ipfSustained && fast == ipfBoost &&
            ExchangeEc(EcPacket(EcCommand.OperatingMode, 2))[4] == ManualMode)
            return;

        powerChanged = true;
        ipfApplied = false;
        ipfSustained = sustained;
        ipfBoost = fast;

        SetEcLimits(sustained, fast);
        ipf.WriteLimits(sustained, fast);
        if (!ipf.IsActive)
            throw new IOException("Atlas IPF session lost before opening Manual.");

        // Preserve the calibrated maxima -> Manual -> IPF sequence, but only after a live request exists.
        byte[] profile = ExchangeEc(EcPacket(EcCommand.PowerProfile, 2, ManualMode))[..25];
        manualOpened = true;
        ExchangeEc(PowerProfilePacket(profile, maximumPower, maximumBoost));

        ExchangeEc(EcPacket(EcCommand.OperatingMode, 1, ManualMode));
        ipf.WriteLimits(sustained, fast);
        if (!ipf.IsActive)
            throw new IOException("Atlas IPF session lost while applying limits.");

        ipfApplied = true;
    }

    /// <summary>Opens or reconnects IPF; an unavailable session falls back to bounded EC limits.</summary>
    private bool OpenIPF(int generation)
    {
        lock (HidWriteLock)
        {
            if (generation != ipfGeneration || !UseIPFMethod)
                return false;
            if (ipf is not null)
                return ipf.IsActive;

            // The firmware bounds come from the EC; without them no request can be validated.
            if (ipfOpening || Environment.TickCount64 < ipfRetryAfter || closing || !DeviceOpen || configuredEc is null)
                return false;

            ipfOpening = true;
        }

        // The session handshake takes seconds, so it runs without holding a lock;
        // a CloseIPF() meanwhile advances the generation and the stale session is released below.
        IPF? session = null;
        try
        {
            lock (HidWriteLock)
            {
                if (generation != ipfGeneration || closing || !UseIPFMethod)
                    return false;
                // Restore policy only while this selection still owns the hardware transition.
                IPF.RestorePolicy();
            }
            // A restored/restarting service is retried by the watchdog without a blocking service wait.
            if (!IPF.IsRunning())
                return false;

            session = IPF.Open();
            (double sustained, double boost) = session.ReadLimits();

            lock (HidWriteLock)
            {
                if (generation != ipfGeneration || closing || !DeviceOpen || configuredEc is null || !UseIPFMethod)
                    return false;
                if (!session.IsActive)
                    throw new IOException("IPF session stopped during initialization.");

                // Start the pair from IPF's own values; HC's next request replaces one side at a time.
                ipf = session;
                ipf.SessionLost += IPF_SessionLost;
                if (ipfSustained == 0)
                {
                    ipfSustained = Math.Clamp((int)Math.Round(sustained), minimumPower, Math.Max(minimumPower, maximumPower));
                    ipfBoost = Math.Clamp((int)Math.Round(boost), ipfSustained, Math.Max(ipfSustained, maximumBoost));
                }
                ipfApplied = false;
                session = null;
            }

            LogManager.LogInformation("Atlas IPF power path active; IPF reads PL1 {0:0.#} W, PL2 {1:0.#} W", sustained, boost);
            return true;
        }
        catch (Exception ex)
        {
            lock (HidWriteLock)
            {
                if (generation == ipfGeneration)
                    ipfRetryAfter = Environment.TickCount64 + 5000;
            }

            LogManager.LogWarning("Atlas IPF power path unavailable, using the EC firmware path: {0}", ex.Message);
            return false;
        }
        finally
        {
            session?.Dispose();
            lock (HidWriteLock)
                ipfOpening = false;
        }
    }

    private void IPF_SessionLost(IPF session)
    {
        lock (HidWriteLock)
        {
            if (ReferenceEquals(ipf, session))
                CloseIPF();
        }
    }

    /// <summary>Bounds the EC before withdrawing HC's IPF request.</summary>
    private void CloseIPF()
    {
        IPF? session;
        lock (HidWriteLock)
        {
            try
            {
                if (manualOpened && configuredEc is not null)
                    SetEcLimits(ipfSustained, ipfBoost);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas IPF rollback failed; restoring original power mode: {0}", ex.Message);
                RestorePower();
            }

            session = ipf;
            if (session is not null)
                session.SessionLost -= IPF_SessionLost;
            ipf = null;
            ipfGeneration++;
            ipfApplied = false;
            manualOpened = false;
        }

        // Dispose disconnects without joining; native cleanup belongs to the stopped message pump.
        session?.Dispose();
    }

    public override float? ReadCPUTemperature()
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || configuredEc is null || !cpuTemperature)
                return null;

            try
            {
                // Health index 1 is CPU temperature in degrees Celsius.
                byte[] reply = ExchangeEc(EcPacket(EcCommand.Health, 2, 1));
                int temperature = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(7));

                return temperature <= 150 ? temperature : null;
            }
            catch (Exception ex)
            {
                LogManager.LogTrace("Atlas CPU temperature unavailable: {0}", ex.Message);
                return null;
            }
        }
    }

    #endregion

    #region Fan control

    private static ulong GamingCall(string method, ulong value, bool write)
    {
        // Acer getters take uint32; setters take a WMI uint64 encoded as a decimal string.
        object input;
        if (write)
            input = value.ToString(CultureInfo.InvariantCulture);
        else
            input = checked((uint)value);

        ulong? result = WMI.Call<ulong?>("root\\WMI",
            "SELECT * FROM AcerGamingFunction",
            method,
            new() { { "gmInput", input } },
            output =>
            {
                if (output["gmOutput"].Value is not object status)
                    throw new IOException($"Acer {method} returned no status.");

                return Convert.ToUInt64(status);
            });

        if (result is not ulong reply)
            throw new IOException($"Acer {method} returned no status.");

        // The low byte is status, not part of the fan behavior or duty value.
        if ((reply & 0xFF) != 0)
            throw new IOException($"Acer {method} failed: 0x{reply:X}.");

        if (write)
            Thread.Sleep(30);

        return reply;
    }

    public override void SetFanControl(bool enable, int mode = 0)
    {
        lock (HidWriteLock)
        {
            if (!Capabilities.HasFlag(DeviceCapabilities.FanControl) || closing || !DeviceOpen)
                return;

            try
            {
                if (enable && !fansChanged)
                    CaptureFanSettings();

                if (enable)
                {
                    // Behavior 3 enables manual duty for both SYS fans; the re-arm keeps that duty absolute.
                    fansChanged = true;
                    fanDuty = -1;
                    GamingCall("SetGamingFanBehavior", FanBehaviorPacket(3), true);
                    hasAppliedSoftwareFanProfile = true;
                    fanRearm.Change(FanRearmInterval, Timeout.Infinite);
                }
                else if (fansChanged)
                {
                    fanRearm.Change(Timeout.Infinite, Timeout.Infinite);
                    RestoreFans();
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas fan control: {0}", ex.Message);
            }
        }
    }

    private void CaptureFanSettings()
    {
        for (int fan = 0; fan < 2; fan++)
        {
            try
            {
                // SYS/SYS2 use selection bits 1/2 and getter behavior fields at bits 10/12.
                ulong behavior = GamingCall("GetGamingFanBehavior", (ulong)(1 << (fan + 1)), false);
                int value = (int)((behavior >> (10 + fan * 2)) & 3);

                if (value is >= 1 and <= 3)
                    originalFanBehaviors[fan] = value;

                // Only manual behavior has a duty value worth restoring.
                ulong speedReply = GamingCall("GetGamingFanSpeed", (ulong)(fan + 2), false);
                int speed = (int)((speedReply >> 8) & 0xFF);

                if (value == 3 && speed <= 100)
                    originalFanSpeeds[fan] = speed;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas fan original unavailable: {0}", ex.Message);
            }
        }
    }

    public override void SetFanDuty(double percent)
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || !hasAppliedSoftwareFanProfile || !double.IsFinite(percent))
                return;

            try
            {
                // Duty occupies bits 8..15; selectors 2 and 3 address the left/right SYS fans.
                // Duty is an absolute share of full speed, about 70 RPM per percent, never below the stall floor.
                ulong duty = (ulong)Math.Clamp(Math.Round(percent), MinimumFanDuty, 100);

                // HC calls this on every temperature change; the re-arm already holds an unchanged duty.
                if ((int)duty == fanDuty)
                    return;

                fanDuty = -1;
                GamingCall("SetGamingFanSpeed", (duty << 8) | 2, true);
                GamingCall("SetGamingFanSpeed", (duty << 8) | 3, true);
                fanDuty = (int)duty;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas fan duty: {0}", ex.Message);
            }
        }
    }

    /// <summary>Re-arms behavior 3 each interval so the firmware keeps the absolute software duty.</summary>
    /// <remarks>
    /// Without it, the firmware adds the duty to its automatic level about five seconds after the behavior
    /// write, and rewriting only the speed does not hold. A failed re-arm is resolved by readback rather than
    /// repeated blindly: fans the firmware still reports manual stay held, anything else ends the hold.
    /// </remarks>
    private void RearmFans()
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || !fansChanged || !hasAppliedSoftwareFanProfile)
                return;

            try
            {
                GamingCall("SetGamingFanBehavior", FanBehaviorPacket(3), true);
            }
            catch (Exception ex)
            {
                if (!FansManual())
                {
                    hasAppliedSoftwareFanProfile = false;
                    LogManager.LogWarning("Atlas fan manual hold lost: {0}", ex.Message);
                    return;
                }
            }

            fanRearm.Change(FanRearmInterval, Timeout.Infinite);
        }
    }

    private static bool FansManual()
    {
        try
        {
            for (int fan = 0; fan < 2; fan++)
            {
                ulong behavior = GamingCall("GetGamingFanBehavior", (ulong)(1 << (fan + 1)), false);
                if (((behavior >> (10 + fan * 2)) & 3) != 3)
                    return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void RestoreFans()
    {
        bool restored = true;

        for (int fan = 0; fan < 2; fan++)
        {
            try
            {
                int behavior = originalFanBehaviors[fan] ?? 1;
                if (originalFanBehaviors[fan] is null || behavior == 3 && originalFanSpeeds[fan] is null)
                {
                    behavior = 1;
                    LogManager.LogWarning("Atlas fan original unknown; restoring firmware Auto (unverified).");
                }

                // Setter behavior starts at bit 16, unlike the getter's bit 8 layout.
                int behaviorShift = 18 + fan * 2;
                uint selectionMask = 1U << (fan + 1);
                ulong packedBehavior = ((ulong)(uint)behavior << behaviorShift) | selectionMask;

                GamingCall("SetGamingFanBehavior", packedBehavior, true);

                if (behavior == 3 && originalFanSpeeds[fan] is int speed)
                    GamingCall("SetGamingFanSpeed", ((ulong)(uint)speed << 8) | (uint)(fan + 2), true);
            }
            catch (Exception ex)
            {
                restored = false;
                LogManager.LogWarning("Atlas fan {0} restoration failed: {1}", fan + 1, ex.Message);
            }
        }

        if (!restored)
            return;

        fansChanged = false;
        hasAppliedSoftwareFanProfile = false;
        Array.Clear(originalFanBehaviors);
        Array.Clear(originalFanSpeeds);
    }

    #endregion

    #region Battery protection

    private static bool? ReadBatteryProtection()
    {
        // Function bit 0 is optimized charging. It is not a percentage limit or battery bypass.
        return WMI.Call<bool?>("root\\WMI",
            "SELECT * FROM BatteryControl",
            "GetBatteryHealthControlStatus",
            new()
            {
                { "uBatteryNo", (byte)1 },
                { "uFunctionQuery", (byte)1 },
                { "uReserved", new byte[2] }
            },
            output =>
            {
                if (output["uReturn"].Value is not byte[] status || status.Length != 2)
                    return null;

                if (status[0] != 0 || status[1] != 0)
                    return null;

                if (output["uFunctionList"].Value is not byte functions || (functions & 1) == 0)
                    return null;

                if (output["uFunctionStatus"].Value is not byte[] values || values.Length != 5 || values[0] > 1)
                    return null;

                return values[0] == 1;
            });
    }

    public bool SetBatteryChargeLimit(bool enabled)
    {
        lock (HidWriteLock)
        {
            if (closing || !DeviceOpen || originalBatteryProtection is null)
                return false;

            try
            {
                batteryChanged = true;
                WriteBatteryProtection(enabled);
                return true;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Atlas battery protection: {0}", ex.Message);
                return false;
            }
        }
    }

    private static void WriteBatteryProtection(bool enabled)
    {
        bool acknowledged = WMI.Call<bool>("root\\WMI",
            "SELECT * FROM BatteryControl",
            "SetBatteryHealthControl",
            new()
            {
                { "uBatteryNo", (byte)1 },
                { "uFunctionMask", (byte)1 },
                { "uFunctionStatus", enabled ? (byte)1 : (byte)0 },
                { "uReservedIn", new byte[5] }
            },
            output => output["uReturn"].Value is object status && Convert.ToUInt16(status) == 0);

        if (!acknowledged)
            throw new IOException("Atlas battery write was not acknowledged; effect unknown.");
    }

    protected override void QuerySettings()
    {
        SetBatteryChargeLimit(ManagerFactory.settingsManager.GetBoolean("BatteryChargeLimit"));

        base.QuerySettings();
    }

    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "BatteryChargeLimit":
                SetBatteryChargeLimit(Convert.ToBoolean(value));
                break;

            case "ConfigurableTDPMethod":
                // Leaving IPF must withdraw its request, or the lowest request would keep capping the EC path.
                // HC's TDP watchdog re-applies the current limits through the new path.
                lock (HidWriteLock)
                {
                    CloseIPF();
                    ipfRetryAfter = 0;

                    // Only the EC path holds Intel's policy services off; IPF needs them, KX does not own them.
                    if ((TDPMethod)Convert.ToInt32(value) != TDPMethod.OEM)
                        IPF.RestorePolicy();
                }
                break;
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }

    #endregion

    #region Dynamic lighting

    private byte[] ReadLighting()
    {
        // Snapshot all animations before editing any bytes in the selected animation.
        byte[] retained = new byte[LightingLength];

        for (int offset = 0; offset < retained.Length; offset += 55)
        {
            int address = LightingOffset + offset;
            int count = Math.Min(55, retained.Length - offset);

            byte[] reply = ExchangeController(LightingPacket(ControllerCommand.ReadProfile, address, count), response =>
                (ControllerCommand)response[4] == ControllerCommand.ReadProfileAck &&
                response[5] == 1 && response[8] == count &&
                BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(6)) == address);

            reply.AsSpan(9, count).CopyTo(retained.AsSpan(offset));
        }

        AnimationOffset(retained);

        return retained;
    }

    private bool ApplyLighting(bool updateColor = false)
    {
        if (closing || !DeviceOpen || configuredController is null || !configuredController.IsConnected)
            return false;

        try
        {
            lighting ??= ReadLighting();

            byte[] changed;
            if (updateColor)
            {
                changed = EditLighting(lighting, ledEnabled ? ledBrightness : 0, ledEffect, ledSpeed,
                    leftColor.R, leftColor.G, leftColor.B, rightColor.R, rightColor.G, rightColor.B);
            }
            else
            {
                // Off/brightness must not replace the current colors or effect.
                changed = (byte[])lighting.Clone();
                changed[AnimationOffset(changed) + 3] = (byte)(ledEnabled ? ledBrightness : 0);
            }

            // Write only the changed RAM range; never issue the ROM-save command.
            int first = 0;
            int end = changed.Length;

            while (first < end && changed[first] == lighting[first])
                first++;

            while (end > first && changed[end - 1] == lighting[end - 1])
                end--;

            for (int offset = first; offset < end; offset += 55)
            {
                int count = Math.Min(55, end - offset);
                byte[] request = LightingPacket(ControllerCommand.WriteProfileToRam, LightingOffset + offset, count);
                changed.AsSpan(offset, count).CopyTo(request.AsSpan(9));
                RequireWrite(request);
            }

            lighting = changed;
            return true;
        }
        catch (Exception ex)
        {
            lighting = null;
            LogManager.LogWarning("Atlas lighting write failed; retained bytes invalidated: {0}", ex.Message);
            return false;
        }
    }

    public override bool SetLedStatus(bool status)
    {
        lock (HidWriteLock)
        {
            ledEnabled = status;
            return ApplyLighting();
        }
    }

    public override bool SetLedBrightness(int brightness)
    {
        if (brightness is < 0 or > 100)
            return false;

        lock (HidWriteLock)
        {
            ledBrightness = brightness;
            return ApplyLighting();
        }
    }

    public override bool SetLedColor(Color mainColor, Color secondaryColor, LEDLevel level, int speed = 100)
    {
        if (level is not (LEDLevel.SolidColor or LEDLevel.Breathing or LEDLevel.Ambilight) || speed is < 0 or > 100)
            return false;

        lock (HidWriteLock)
        {
            leftColor = mainColor;
            rightColor = secondaryColor;
            ledEffect = level == LEDLevel.Breathing ? (byte)2 : (byte)1;
            ledSpeed = speed;
            return ApplyLighting(true);
        }
    }

    #endregion

    #region Shutdown and restoration

    public override void Close()
    {
        closing = true;

        ManagerFactory.deviceManager.HidDeviceArrived -= EcDeviceUpdated;
        ManagerFactory.deviceManager.HidDeviceRemoved -= EcDeviceUpdated;

        // Stop publishing input before restoring hardware or closing HC-owned handles.
        ReleaseButtons();

        lock (HidWriteLock)
        {
            fanRearm.Change(Timeout.Infinite, Timeout.Infinite);
            if (fansChanged)
                RestoreFans();

            // Withdraw the IPF request and give back Intel's policy services before the EC profile and
            // mode return to their originals.
            CloseIPF();
            IPF.RestorePolicy();
            RestorePower();
            RestoreBattery();
            RestoreController();

            configuredController = configuredEc = null;
            commandStream?.Dispose();
            commandStream = null;
            lighting = null;
            readers.Clear();

            // Keep failed restorations available for a later close/reopen cycle.
            if (!powerChanged)
            {
                originalPowerProfile = null;
                originalPowerMode = null;
            }

            if (!controllerChanged)
                originalControllerMode = null;

            if (!batteryChanged)
                originalBatteryProtection = null;
        }

        DisposeHidDevices();
        base.Close();
    }

    private void RestorePower()
    {
        if (!powerChanged || originalPowerProfile is null)
            return;

        bool profileRestored = false;
        bool modeRestored = false;

        try
        {
            ExchangeEc(PowerProfileWritePacket(originalPowerProfile));
            profileRestored = true;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas power profile restoration failed: {0}", ex.Message);
        }

        // A failed profile restore must not prevent restoring the original operating mode.
        try
        {
            if (originalPowerMode is byte mode)
            {
                ExchangeEc(EcPacket(EcCommand.OperatingMode, 1, mode));
                modeRestored = true;
            }
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas power mode restoration failed: {0}", ex.Message);
        }

        powerChanged = !profileRestored || !modeRestored;
    }

    private void RestoreBattery()
    {
        if (!batteryChanged || originalBatteryProtection is null)
            return;

        try
        {
            WriteBatteryProtection(originalBatteryProtection.Value);
            batteryChanged = false;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas battery restoration failed: {0}", ex.Message);
        }
    }

    private void RestoreController()
    {
        if (!controllerChanged || originalControllerMode is null)
            return;

        if (!hidDevices.TryGetValue(CommandHidId, out HidDevice? command) || !command.IsConnected)
            return;

        try
        {
            RequireWrite(ModePacket(originalControllerMode[0], originalControllerMode[1]));
            controllerChanged = false;
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas controller restoration failed: {0}", ex.Message);
        }
    }

    #endregion
}
