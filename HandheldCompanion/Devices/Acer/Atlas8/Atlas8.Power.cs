using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Processors.Intel;
using HandheldCompanion.Shared;
using HidLibrary;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Management;

namespace HandheldCompanion.Devices.Acer;
public partial class Atlas8
{
    private byte[]? originalPowerProfile;
    private byte? originalPowerMode;
    private bool powerChanged;
    private int minimumPower;
    private int maximumPower;
    private int maximumBoost;
    private bool cpuTemperature;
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
    protected virtual int MinimumPowerWatts => AttendedMinimumWatts;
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
            int reportedMinimum = ReadPowerBound(1);
            int min = Math.Min(reportedMinimum, MinimumPowerWatts);
            int max = ReadPowerBound(2);
            int boost = ReadPowerBound(4);
            if (min <= 0 || max < min || boost < max || boost > 200)
                throw new IOException("Invalid Atlas firmware power bounds.");
            byte[] profileRequest = EcPacket(EcCommand.PowerProfile, 2, ManualMode);
            byte[] profile = ExchangeEc(profileRequest);
            if (profile[5] != ManualProfileId)
                throw new IOException("Atlas manual profile selector mismatch.");
            byte[] modeRequest = EcPacket(EcCommand.OperatingMode, 2);
            byte[] mode = ExchangeEc(modeRequest);
            if (mode[4] > 3)
                throw new IOException("Unsupported Atlas power mode.");
            // Preserve the entire manual profile, including fields HC does not own.
            originalPowerProfile ??= profile.AsSpan(0, 25).ToArray();
            originalPowerMode ??= mode[4];
            minimumPower = min;
            maximumPower = max;
            maximumBoost = boost;
            cTDP = new double[]
            {
                min,
                max
            };
            cTDPBoost = boost;
            configuredEc = ec;
            byte[] healthRequest = EcPacket(EcCommand.Health, 1, 0);
            byte[] healthReply = ExchangeEc(healthRequest);
            ushort health = BinaryPrimitives.ReadUInt16LittleEndian(healthReply.AsSpan(5, 2));
            // Health bit 0 declares the CPU temperature measurement.
            cpuTemperature = (health & 1) != 0;
            // Only the measured Atlas topology is supported: SYS and SYS2, not CPU/GPU selectors.
            bool fans = false;
            if (SupportsSoftwareFans && health == 0x02CD)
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

    private int ReadPowerBound(byte selector)
    {
        byte[] request = PowerBoundPacket(selector);
        byte[] reply = ExchangeEc(request);
        if (reply[25] != selector)
            throw new IOException("Atlas power bound selector mismatch.");
        int powerBound = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(26, 2));
        return powerBound;
    }

    public override void set_long_limit(int limit) => SetPowerLimit(limit, false);
    public override void set_short_limit(int limit) => SetPowerLimit(limit, true);
    protected virtual byte ManualProfileId => ManualMode;

    protected virtual byte? StockModeForLimits(int sustained, int boost) => null;
    private bool UseIPFMethod
    {
        get
        {
            if (!hasIPF)
                return false;
            TDPMethod method = (TDPMethod)ManagerFactory.settingsManager.GetInt("ConfigurableTDPMethod");
            return method == TDPMethod.IPF;
        }
    }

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
        bool useIPF = false;
        if (method == TDPMethod.IPF && UseIPFMethod)
            useIPF = OpenIPF(generation);
        lock (HidWriteLock)
        {
            if (generation != ipfGeneration || method != (TDPMethod)ManagerFactory.settingsManager.GetInt("ConfigurableTDPMethod") || closing || !DeviceOpen || originalPowerProfile is null || configuredEc is null)
                return;
            try
            {
                // HC's TDP override can reach past the firmware range; apply the nearest supported value.
                int upperLimit = maximumPower;
                if (boost)
                    upperLimit = maximumBoost;
                limit = Math.Clamp(limit, minimumPower, upperLimit);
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
                byte[] profile = ReadManualProfile();
                int storedSustained = BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(6, 2));
                int storedBoost = BinaryPrimitives.ReadUInt16LittleEndian(profile.AsSpan(10, 2));
                (int sustained, int fast) = PairLimits(storedSustained, storedBoost, limit, boost);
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
        profile ??= ReadManualProfile();
        powerChanged = true;
        byte[] profileRequest = PowerProfilePacket(profile, sustained, fast, ManualProfileId);
        ExchangeEc(profileRequest);
        byte[] modeRequest = EcPacket(EcCommand.OperatingMode, 1, ManualMode);
        ExchangeEc(modeRequest);
        manualOpened = false;
    }

    private byte[] ReadManualProfile()
    {
        byte[] request = EcPacket(EcCommand.PowerProfile, 2, ManualMode);
        byte[] reply = ExchangeEc(request);
        byte[] profile = reply.AsSpan(0, 25).ToArray();
        if (profile[5] != ManualProfileId)
            throw new IOException("Atlas manual profile selector mismatch.");
        return profile;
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
        byte? stockMode = StockModeForLimits(sustained, fast);
        if (ipf!.IsActive && ipfApplied && sustained == ipfSustained && fast == ipfBoost)
        {
            byte[] modeQuery = EcPacket(EcCommand.OperatingMode, 2);
            byte[] modeReply = ExchangeEc(modeQuery);
            byte currentMode = modeReply[4];
            byte expectedMode = stockMode ?? ManualMode;
            if (currentMode == expectedMode)
                return;
        }

        powerChanged = true;
        ipfApplied = false;
        ipfSustained = sustained;
        ipfBoost = fast;
        if (stockMode is byte mode)
        {
            // Atlas 7's stock fan table can carry these limits without opening the loud Manual table.
            // Leaving an opened Manual profile first bounds it before any IPF request is withdrawn.
            if (manualOpened)
                SetEcLimits(sustained, fast);
            byte[] stockModeRequest = EcPacket(EcCommand.OperatingMode, 1, mode);
            ExchangeEc(stockModeRequest);
            ipf.WriteLimits(sustained, fast);
            if (!ipf.IsActive)
                throw new IOException("Atlas IPF session lost while applying stock-mode limits.");
            ipfApplied = true;
            return;
        }

        SetEcLimits(sustained, fast);
        ipf.WriteLimits(sustained, fast);
        if (!ipf.IsActive)
            throw new IOException("Atlas IPF session lost before opening Manual.");
        // Preserve the calibrated maxima -> Manual -> IPF sequence, but only after a live request exists.
        byte[] profile = ReadManualProfile();
        manualOpened = true;
        byte[] maximumLimitsRequest = PowerProfilePacket(profile, maximumPower, maximumBoost, ManualProfileId);
        ExchangeEc(maximumLimitsRequest);
        byte[] manualModeRequest = EcPacket(EcCommand.OperatingMode, 1, ManualMode);
        ExchangeEc(manualModeRequest);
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
                    int roundedSustained = (int)Math.Round(sustained);
                    int roundedBoost = (int)Math.Round(boost);
                    int sustainedCeiling = Math.Max(minimumPower, maximumPower);
                    ipfSustained = Math.Clamp(roundedSustained, minimumPower, sustainedCeiling);
                    int boostCeiling = Math.Max(ipfSustained, maximumBoost);
                    ipfBoost = Math.Clamp(roundedBoost, ipfSustained, boostCeiling);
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
                byte[] request = EcPacket(EcCommand.Health, 2, 1);
                byte[] reply = ExchangeEc(request);
                int temperature = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(7, 2));
                if (temperature > 150)
                    return null;
                return temperature;
            }
            catch (Exception ex)
            {
                LogManager.LogTrace("Atlas CPU temperature unavailable: {0}", ex.Message);
                return null;
            }
        }
    }

    private void RestorePower()
    {
        if (!powerChanged || originalPowerProfile is null)
            return;
        bool profileRestored = false;
        bool modeRestored = false;
        try
        {
            byte[] profileRequest = PowerProfileWritePacket(originalPowerProfile, ManualProfileId);
            ExchangeEc(profileRequest);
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
                byte[] modeRequest = EcPacket(EcCommand.OperatingMode, 1, mode);
                ExchangeEc(modeRequest);
                modeRestored = true;
            }
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("Atlas power mode restoration failed: {0}", ex.Message);
        }

        powerChanged = !profileRestored || !modeRestored;
    }

    // Selector 1 advertises 10 W, but Manual stores 8 W and it runs on the PA08-I51; Arc G3 cTDP also starts at 8 W.
    internal const int AttendedMinimumWatts = 8;
    /// <summary>Replaces one side of the PL1/PL2 pair, keeping PL2 at least PL1.</summary>
    /// <remarks>HC applies PL1 and PL2 as separate requests, so the pair must stay valid between them.</remarks>
    internal static (int Sustained, int Boost) PairLimits(int sustained, int boost, int limit, bool isBoost)
    {
        if (isBoost)
        {
            int adjustedSustained = Math.Min(sustained, limit);
            return (adjustedSustained, limit);
        }

        int adjustedBoost = Math.Max(boost, limit);
        return (limit, adjustedBoost);
    }
}
