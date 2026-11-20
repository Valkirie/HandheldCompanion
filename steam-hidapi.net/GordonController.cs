using hidapi;
using steam_hidapi.net.Hid;
using steam_hidapi.net.Util;
using System;

namespace steam_hidapi.net
{
    public class GordonController : SteamController
    {
        // device configuration
        protected bool _gyro = false;
        protected ushort _idle = 0;
        protected ushort _volt = 0;
        protected byte _battery = 0;
        private volatile int _batteryPercent = -1;

        public Action<GordonControllerInputEventArgs> OnControllerInputReceived;

        public GordonController(ushort vid, ushort pid, ushort inputBufferLen, short index) : base(vid, pid, inputBufferLen, index)
        {
            _hidDevice = new HidDevice(_vid, _pid, inputBufferLen, index)
            {
                OnInputReceived = OnInputReceived
            };
        }

        internal override void OnInputReceived(HidDeviceInputReceivedEventArgs e)
        {
            // this should always be so
            if (e.Length < 3 || (e.Buffer[0] != 1) || (e.Buffer[1] != 0))
                return;

            switch (e.Buffer[2])
            {
                case (byte)SCEventType.INPUT_DATA:
                    {
                        GCInput input = e.Buffer.ToStructure<GCInput>();
                        GordonControllerInputState state = new GordonControllerInputState(input);
                        if (OnControllerInputReceived != null)
                            OnControllerInputReceived(new GordonControllerInputEventArgs(state));
                    }
                    break;
                case (byte)SCEventType.CONNECT:
                    {
                        if (e.Length < 5)
                            return;

                        _batteryPercent = -1;
                        // TODO: how does this event work for wired?
                        byte status = e.Buffer[4];  // 0x01: disconnected, 0x02: connected
                        if (status == 0x02)
                        {
                            // restore previously set configuration
                            SetLizardMode(_lizard);
                            SetGyroscope(_gyro);
                            SetIdleTimeout(_idle);
                        }
                        // TODO: Inform ControllerManager about D/C? Right now connected status in the main UI
                        // is being connected to the wireless dongle rather than the controller itself.
                    }
                    break;
                case (byte)SCEventType.BATTERY:
                    {
                        if (e.Length < 15)
                            return;

                        _volt = BitConverter.ToUInt16(e.Buffer, 12);
                        _battery = e.Buffer[14];  // in %
                        _batteryPercent = _battery <= 100 ? _battery : -1;
                    }
                    break;
                case (byte)SCEventType.DECK_INPUT_DATA:
                    break;
            }
        }

        public override void Open()
        {
            _batteryPercent = -1;
            base.Open();
        }

        public override void Close()
        {
            base.Close();
            _batteryPercent = -1;
        }

        public int? GetBatteryPercent()
        {
            int percent = _batteryPercent;
            if (percent >= 0 && percent <= 100)
                return percent;

            return null;
        }

        public void SetGyroscope(bool gyro)
        {
            _gyro = gyro;

            if (gyro)
            {
                WriteRegister(SCRegister.GYRO_MODE, (ushort)GCGyroMode.ACCEL | (ushort)GCGyroMode.GYRO);
            }
            else
            {
                WriteRegister(SCRegister.GYRO_MODE, (ushort)GCGyroMode.NONE);
            }
        }

        public void SetIdleTimeout(ushort idle)
        {
            _idle = idle;

            WriteRegister(SCRegister.IDLE_TIMEOUT, idle);
        }

        public void TurnOff()
        {
            if (!_hidDevice.IsDeviceValid)
                return;

            byte[] req = new byte[] {
                (byte)SCPacketType.OFF,
                0x04,  // payload size
                0x6f, 0x66, 0x66, 0x21 };

            _hidDevice.RequestFeatureReport(req);
        }

        public void SetLedIntensity(byte value)
        {
            if (value > 100)
                value = 100;

            WriteRegister(SCRegister.LED_INTENSITY, value);
        }

        // TODO: how does it work for wired?
        public (byte, ushort) GetPowerData()
        {
            return (_battery, _volt);
        }
    }
}
