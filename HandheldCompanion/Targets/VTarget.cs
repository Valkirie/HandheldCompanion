using HandheldCompanion.Controllers;
using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using System;

namespace HandheldCompanion.Targets
{
    /// <summary>
    /// Abstract base class for virtual controller targets.
    /// </summary>
    public abstract class VTarget : IDisposable
    {
        public HIDmode HID = HIDmode.NoController;

        public event ConnectedEventHandler? Connected;
        public delegate void ConnectedEventHandler(VTarget target);

        public event DisconnectedEventHandler? Disconnected;
        public delegate void DisconnectedEventHandler(VTarget target);

        public event VibratedEventHandler? Vibrated;
        public delegate void VibratedEventHandler(byte LargeMotor, byte SmallMotor);

        public event ConnectStatusChangedEventHandler? StatusChanged;
        public delegate void ConnectStatusChangedEventHandler(VTarget target, VirtualManagerStatus status, int attempt, int maxAttempts);

        protected void RaiseConnected()
        {
            lastInputReport = Array.Empty<byte>();
            Connected?.Invoke(this);
        }

        protected void RaiseDisconnected()
        {
            lastInputReport = Array.Empty<byte>();
            Disconnected?.Invoke(this);
        }

        protected void RaiseStatusChanged(VirtualManagerStatus status, int attempt, int maxAttempts) => StatusChanged?.Invoke(this, status, attempt, maxAttempts);

        protected bool isDisconnecting;
        protected readonly ushort vendorId;
        protected readonly ushort productId;

        /// <summary>
        /// The fixed byte length of the HID input report for this target.
        /// Each subclass must override this to return its specific report size.
        /// </summary>
        protected abstract int InputLength { get; }

        /// <summary>Pre-allocated report buffer sized to <see cref="InputLength"/>. Allocated once in each subclass constructor.</summary>
        protected byte[] _reportBuffer = Array.Empty<byte>();
        private byte[] lastInputReport = Array.Empty<byte>();

        protected virtual string DeviceType => string.Empty;
        public virtual int? MasterIntervalOverrideHz => null;

        // Targets without gyro/accel fields never need a report for motion alone.
        public virtual bool HasMotion => true;

        public bool IsConnected = false;

        private bool _disposed = false;

        public VTarget(ushort vendorId, ushort productId)
        {
            this.vendorId = vendorId;
            this.productId = productId;
        }

        ~VTarget()
        {
            Dispose(false);
        }

        public override string ToString()
        {
            return EnumUtils.GetDescriptionFromEnumValue(HID);
        }

        protected virtual void SendVibrate(byte LargeMotor, byte SmallMotor)
        {
            Vibrated?.Invoke(LargeMotor, SmallMotor);
        }

        public virtual bool Connect()
        {
            LogManager.LogError("{0} does not implement Connect()", ToString());
            return false;
        }

        public virtual bool Disconnect()
        {
            if (!IsConnected && !isDisconnecting)
                return false;

            isDisconnecting = true;
            IsConnected = false;
            RaiseDisconnected();
            LogManager.LogInformation("{0} disconnected", ToString());
            return true;
        }

        public virtual void UpdateInputs(ControllerState inputs, GamepadMotion gamepadMotion)
        {
            if (!IsConnected)
                return;

            try
            {
                byte[] report = BuildReport(inputs, gamepadMotion);
                // Motion samples must remain continuous, even when their values are identical.
                bool motionNeedsReport = HasMotion && SensorsManager.ActiveSensorFamily != DeviceUtils.SensorFamily.None;
                if (!motionNeedsReport && report.AsSpan().SequenceEqual(lastInputReport))
                    return;

                if (SendInput(report))
                {
                    // BuildReport reuses its buffer; cache only a successful send, not the buffer itself.
                    if (lastInputReport.Length != report.Length)
                        lastInputReport = new byte[report.Length];
                    report.CopyTo(lastInputReport, 0);
                }
                else
                {
                    lastInputReport = Array.Empty<byte>();
                }
            }
            catch (Exception ex)
            {
                lastInputReport = Array.Empty<byte>();
                LogManager.LogError(ex.Message);
            }
        }

        protected virtual byte[] BuildReport(ControllerState inputs, GamepadMotion gamepadMotion)
        {
            throw new NotImplementedException($"{ToString()} does not implement BuildReport()");
        }

        protected virtual bool SendInput(byte[] data)
        {
            return true;
        }

        public virtual unsafe void UpdateReport(long ticks, float delta)
        { }

        public virtual void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;

            if (disposing)
            {
                isDisconnecting = true;
                Disconnect();
                Connected = null;
                Disconnected = null;
                Vibrated = null;
                StatusChanged = null;
            }

            _disposed = true;
        }
    }
}
