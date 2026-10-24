using HandheldCompanion.Controllers;
using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using System;
using System.Threading;

namespace HandheldCompanion.Targets;

public abstract class VIIPERTarget : VTarget
{
    private readonly object sync = new();
    private ViiperDeviceHandle? device;
    private Timer? rumbleTimer;
    private long rumbleVersion;
    private bool disposed;

    public VIIPERTarget(ushort vendorId, ushort productId) : base(vendorId, productId)
    {
    }

    protected override bool SendInput(byte[] data)
    {
        lock (sync)
            return IsConnected && !isDisconnecting && device.HasValue && ViiperServerManager.SetInput(device.Value, data);
    }

    protected override void SendVibrate(byte largeMotor, byte smallMotor)
    {
        lock (sync)
        {
            rumbleVersion++;
            rumbleTimer?.Dispose();
            rumbleTimer = null;
            base.SendVibrate(largeMotor, smallMotor);
        }
    }

    protected void SendVibrate(byte largeMotor, byte smallMotor, int durationMilliseconds)
    {
        lock (sync)
        {
            SendVibrate(largeMotor, smallMotor);
            long version = rumbleVersion;
            rumbleTimer = new Timer(_ =>
            {
                lock (sync)
                {
                    if (!IsConnected || version != rumbleVersion)
                        return;
                    try { SendVibrate(0, 0); }
                    catch (Exception ex) { LogManager.LogWarning("VIIPER rumble stop failed: {0}", ex.Message); }
                }
            }, null, Math.Max(durationMilliseconds, 1), Timeout.Infinite);
        }
    }

    protected virtual void HandleOutput(byte[] buffer)
    {
        if (buffer.Length >= 2)
            SendVibrate(buffer[0], buffer[1]);
    }

    private void HandleOutput(ViiperDeviceHandle handle, byte[] buffer)
    {
        lock (sync)
        {
            if (IsConnected && !isDisconnecting && device == handle)
                HandleOutput(buffer);
        }
    }

    public override bool Connect()
    {
        lock (sync)
        {
            if (disposed)
                return false;
            if (IsConnected)
                return true;
            if (string.IsNullOrWhiteSpace(DeviceType) || !ViiperServerManager.TryCreateDevice(DeviceType, vendorId, productId, out var handle))
            {
                RaiseStatusChanged(VirtualManagerStatus.Failed, 1, 1);
                LogManager.LogWarning("VIIPER could not connect {0}", ToString());
                return false;
            }
            device = handle;
            isDisconnecting = false;
            ViiperServerManager.FeedbackReceived += HandleOutput;
            ViiperServerManager.Stopped += ServerStopped;
            IsConnected = true;
            RaiseConnected();
            RaiseStatusChanged(VirtualManagerStatus.Connected, 1, 1);
            return true;
        }
    }

    public override bool Disconnect()
    {
        lock (sync)
        {
            if (!device.HasValue)
                return false;
            isDisconnecting = true;
            if (ViiperServerManager.IsRunning && !ViiperServerManager.RemoveDevice(device.Value))
            {
                isDisconnecting = false;
                LogManager.LogWarning("VIIPER could not disconnect {0}; retaining device ownership for retry", ToString());
                return false;
            }
            ServerStopped();
            return true;
        }
    }

    private void ServerStopped()
    {
        lock (sync)
        {
            ViiperServerManager.FeedbackReceived -= HandleOutput;
            ViiperServerManager.Stopped -= ServerStopped;
            bool wasConnected = IsConnected;
            device = null;
            IsConnected = false;
            isDisconnecting = false;
            SendVibrate(0, 0);
            if (wasConnected)
                RaiseDisconnected();
        }
    }

    public override void UpdateInputs(ControllerState inputs, GamepadMotion gamepadMotion)
    {
        lock (sync)
            base.UpdateInputs(inputs, gamepadMotion);
    }

    protected override void Dispose(bool disposing)
    {
        lock (sync)
        {
            if (disposed)
                return;
            if (disposing)
            {
                if (device.HasValue && !Disconnect())
                {
                    LogManager.LogWarning("VIIPER will retry disposal of {0} at server shutdown", ToString());
                    ServerStopped();
                }
                rumbleTimer?.Dispose();
            }
            base.Dispose(disposing);
            disposed = true;
        }
    }
}
