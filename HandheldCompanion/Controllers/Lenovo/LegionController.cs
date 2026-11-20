using HandheldCompanion.Devices;
using HandheldCompanion.Devices.Lenovo;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace HandheldCompanion.Controllers.Lenovo
{
    public class LegionController : LegionControllerBase
    {
        // Import the user32.dll library
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref uint pvParam, uint fWinIni);

        [Flags]
        private enum FrontEnum
        {
            None = 0,
            LegionR = 0x40,
            LegionL = 0x80,
        }

        [Flags]
        private enum ExtraEnum
        {
            None = 0,
            Page = 0x20,
            Desktop = 0x40,
            ScrollClick = 0x80,
        }

        [Flags]
        private enum ScrollEnum
        {
            None = 128,
            ScrollUp = 129,
            ScrollDown = 255,
        }

        [Flags]
        private enum BackEnum
        {
            None = 0,
            M3 = 4,
            M2 = 8,
            M1 = 16,
            Y3 = 32,
            Y2 = 64,
            Y1 = 128,
        }

        private enum ControllerState
        {
            Unk0 = 0,
            Unk1 = 1,
            Wired = 2,
            Wireless = 3,
        }

        private byte FRONT_IDX = 18;
        private byte BACK_IDX = 20;
        private byte EXTRA_IDX = 21;
        private byte SCROLL_IDX = 25;
        private byte TOUCH_IDX = 26;

        private byte LCONTROLLER_STATE_IDX = 12;
        private byte RCONTROLLER_STATE_IDX = 13;

        private byte LCONTROLLER_TIMESTAMP = 32;
        private byte LCONTROLLER_ACCE_IDX = 35;
        private byte LCONTROLLER_GYRO_IDX = 41;

        private byte RCONTROLLER_TIMESTAMP = 45;
        private byte RCONTROLLER_ACCE_IDX = 48;
        private byte RCONTROLLER_GYRO_IDX = 54;

        #region TouchVariables
        private bool touchpadTouched = false;
        private DateTime touchStartTime;
        private DateTime lastTapTime = DateTime.MinValue;
        private const int doubleTapMaxDistance = 240;   // Example threshold distance
        private uint doubleTapMaxTime = 500;            // Maximum time between taps in milliseconds
        private uint longTapDuration = 500;             // Threshold for a long tap in milliseconds
        private const int longTapMaxMovement = 50;      // Maximum movement allowed for a long tap
        private bool longTapTriggered = false;
        private bool doubleTapPending = false;
        private bool doubleTapped = false;
        private int touchStartX, touchStartY;
        private int lastTapX, lastTapY;
        private int lastKnownX, lastKnownY;
        #endregion

        public override bool IsReady => IsWireless() || IsWired();

        private IReadOnlyList<ControllerBattery> batteries = Array.Empty<ControllerBattery>();

        public override IReadOnlyList<ControllerBattery> GetBatteries()
        {
            if (_disposing || _disposed || Controller?.Reading != true || !Controller.IsDeviceValid || IsVirtual())
                return Array.Empty<ControllerBattery>();

            return Volatile.Read(ref batteries);
        }

        protected override void Open()
        {
            Volatile.Write(ref batteries, Array.Empty<ControllerBattery>());
            base.Open();
        }

        protected override void Close()
        {
            base.Close();
            Volatile.Write(ref batteries, Array.Empty<ControllerBattery>());
        }

        public override void Gone()
        {
            base.Gone();
            Volatile.Write(ref batteries, Array.Empty<ControllerBattery>());
        }

        protected override void Controller_OnControllerInputReceived(byte[] Data)
        {
            base.Controller_OnControllerInputReceived(Data);
            if (!TryReadBatteries(Data, out ControllerBattery left, out ControllerBattery right))
                return;

            var previous = Volatile.Read(ref batteries);
            if (previous.Count == 2 && previous[0] == left && previous[1] == right)
                return;

            Volatile.Write(ref batteries, Array.AsReadOnly(new[] { left, right }));
        }

        // GoTweaks 99ed5f5 battery protocol; source and MIT notice: docs/controller-batteries.md.
        internal static bool TryReadBatteries(byte[] report, out ControllerBattery left, out ControllerBattery right)
        {
            left = default;
            right = default;
            if (report.Length < 14 || report[0] != 0x04)
                return false;

            int batteryOffset;
            int connectionOffset;
            if (report[1] == 0x00 && report[2] == 0xA1)
            {
                batteryOffset = 3;
                connectionOffset = 10;
            }
            else if (report[1] == 0x3C && report[2] == 0x74)
            {
                batteryOffset = 5;
                connectionOffset = 12;
            }
            else
            {
                return false;
            }

            left = ReadBattery("L", batteryOffset, connectionOffset);
            right = ReadBattery("R", batteryOffset + 2, connectionOffset + 1);
            return true;

            ControllerBattery ReadBattery(string label, int offset, int connection)
            {
                bool? connected = null;
                bool? docked = null;
                switch (report[connection])
                {
                    case 0x01: connected = false; docked = false; break;
                    case 0x02: connected = true; docked = true; break;
                    case 0x03: connected = true; docked = false; break;
                }

                int? percent = null;
                bool? charging = null;
                if (connected == true)
                {
                    if (report[offset] <= 100)
                        percent = report[offset];

                    if (report[offset + 1] == 0x01)
                        charging = false;
                    else if (report[offset + 1] == 0x02)
                        charging = true;
                }

                return new ControllerBattery(label, percent, charging, connected, docked);
            }
        }

        public LegionController() : base()
        { }

        public LegionController(PnPDetails details) : base(details)
        {
            // Capabilities
            Capabilities |= ControllerCapabilities.MotionSensor;

            // get long press time from system settings
            SystemParametersInfo(0x006A, 0, ref longTapDuration, 0);
            SystemParametersInfo(0x006A, 0, ref doubleTapMaxTime, 0);
        }

        public override string ToString() => "Legion Controller";

        protected override void InitializeInputOutput()
        {
            // Additional controller specific source buttons
            SourceButtons.Add(ButtonFlags.RightPadTouch);
            SourceButtons.Add(ButtonFlags.RightPadClick);
            SourceButtons.Add(ButtonFlags.RightPadClickDown);

            SourceButtons.Add(ButtonFlags.R4);
            SourceButtons.Add(ButtonFlags.R5);
            SourceButtons.Add(ButtonFlags.L4);
            SourceButtons.Add(ButtonFlags.L5);

            SourceButtons.Add(ButtonFlags.B5);
            SourceButtons.Add(ButtonFlags.B6);
            SourceButtons.Add(ButtonFlags.B7);
            SourceButtons.Add(ButtonFlags.B8);

            SourceButtons.Add(ButtonFlags.B9);
            SourceButtons.Add(ButtonFlags.B10);
            SourceButtons.Add(ButtonFlags.B11);

            // Legion Controllers do not have the Special button
            SourceButtons.Remove(ButtonFlags.Special);

            SourceAxis.Add(AxisLayoutFlags.RightPad);
            SourceAxis.Add(AxisLayoutFlags.Gyroscope);
        }

        public bool IsWired() =>
            GetStatus(LCONTROLLER_STATE_IDX) == (byte)ControllerState.Wired ||
            GetStatus(RCONTROLLER_STATE_IDX) == (byte)ControllerState.Wired;

        public override bool IsWireless() =>
            GetStatus(LCONTROLLER_STATE_IDX) == (byte)ControllerState.Wireless ||
            GetStatus(RCONTROLLER_STATE_IDX) == (byte)ControllerState.Wireless || base.IsWireless();

        /// <summary>
        /// Detects if the HID report is misaligned (borked state).
        /// When byte 1 equals 0, the report is shifted by 2 bytes.
        /// </summary>
        public bool IsHidReportMisaligned() => Controller?.GetStatus(1) == 0;

        public override bool IsExternal() => false;

        protected override void QuerySettings()
        {
            SettingsManager_SettingValueChanged("LegionControllerGyroIndex", ManagerFactory.settingsManager.GetInt("LegionControllerGyroIndex"), false, true);
            base.QuerySettings();
        }

        protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            switch (name)
            {
                case "LegionControllerGyroIndex":
                    SetGyroIndex(Convert.ToInt32(value));
                    break;
            }

            base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
        }

        public override void AttachDetails(PnPDetails details)
        {
            base.AttachDetails(details);

            // (un)plug controller if needed
            bool WasPlugged = Controller?.Reading == true && Controller?.IsDeviceValid == true;
            if (WasPlugged) Close();

            // create controller
            Controller = new(details.VendorID, details.ProductID);

            // open controller as we need to check if it's ready by polling the hiddevice
            Open();

            switch (Controller.DeviceVersion)
            {
                case 256: // as of 04/02/2026
                    break;
            }

            if (IsHidReportMisaligned())
                LogManager.LogWarning("Legion Controller HID report misalignment detected. Device should be restarted.");

            // manage gamepad motion from right controller
            gamepadMotions[1] = new($"{details.baseContainerDeviceInstanceId}\\{LegionGoTablet.RightJoyconIndex}", SensorsManager.ActiveCalibrationMode);
        }

        public override void Tick(long ticks, float delta, bool commit)
        {
            if (IsBusy || !IsPlugged || _disposing || _disposed)
                return;

            if (!UpdateState())
                return;

            ParseHidState(delta);
            TickInputs(ticks, delta, commit);
        }

        protected virtual void ParseHidState(float delta)
        {
            FrontEnum frontButton = (FrontEnum)data[FRONT_IDX];
            Inputs.ButtonState[ButtonFlags.OEM1] = frontButton.HasFlag(FrontEnum.LegionR);
            Inputs.ButtonState[ButtonFlags.OEM2] = frontButton.HasFlag(FrontEnum.LegionL);

            if (IsControllerSwap)
                ApplyControllerSwap();

            BackEnum backButton = (BackEnum)data[BACK_IDX];
            Inputs.ButtonState[ButtonFlags.R4] = backButton.HasFlag(BackEnum.M3);
            Inputs.ButtonState[ButtonFlags.R5] = backButton.HasFlag(BackEnum.Y3);
            Inputs.ButtonState[ButtonFlags.L4] = backButton.HasFlag(BackEnum.Y1);
            Inputs.ButtonState[ButtonFlags.L5] = backButton.HasFlag(BackEnum.Y2);
            Inputs.ButtonState[ButtonFlags.B5] = backButton.HasFlag(BackEnum.M2);
            Inputs.ButtonState[ButtonFlags.B11] = backButton.HasFlag(BackEnum.M1);

            ExtraEnum extraButton = (ExtraEnum)data[EXTRA_IDX];
            Inputs.ButtonState[ButtonFlags.B9] = extraButton.HasFlag(ExtraEnum.Page);
            Inputs.ButtonState[ButtonFlags.B10] = extraButton.HasFlag(ExtraEnum.Desktop);
            Inputs.ButtonState[ButtonFlags.B6] = extraButton.HasFlag(ExtraEnum.ScrollClick);

            ScrollEnum scrollEnum = (ScrollEnum)data[SCROLL_IDX];
            Inputs.ButtonState[ButtonFlags.B7] = scrollEnum.HasFlag(ScrollEnum.ScrollUp);
            Inputs.ButtonState[ButtonFlags.B8] = scrollEnum.HasFlag(ScrollEnum.ScrollDown);

            // handle touchpad if passthrough is off
            if (!IsPassthrough)
            {
                // Right Pad
                ushort TouchpadX = (ushort)(data[TOUCH_IDX] << 8 | data[TOUCH_IDX + 1]);
                ushort TouchpadY = (ushort)(data[TOUCH_IDX + 2] << 8 | data[TOUCH_IDX + 3]);
                bool touched = TouchpadX != 0 || TouchpadY != 0;

                HandleTouchpadInput(touched, TouchpadX, TouchpadY);
            }

            for (byte idx = 0; idx <= 1; ++idx)
            {
                switch (idx)
                {
                    default:
                    case 0: // LeftJoycon
                        {
                            aX = (short)(data[LCONTROLLER_ACCE_IDX] << 8 | data[LCONTROLLER_ACCE_IDX + 1]) * -(4.0f / short.MaxValue);
                            aZ = (short)(data[LCONTROLLER_ACCE_IDX + 2] << 8 | data[LCONTROLLER_ACCE_IDX + 3]) * -(4.0f / short.MaxValue);
                            aY = (short)(data[LCONTROLLER_ACCE_IDX + 4] << 8 | data[LCONTROLLER_ACCE_IDX + 5]) * -(4.0f / short.MaxValue);

                            gX = (short)(data[LCONTROLLER_GYRO_IDX] << 8 | data[LCONTROLLER_GYRO_IDX + 1]) * -(2000.0f / short.MaxValue);
                            // todo: invert gZ on LGO2
                            gZ = (short)(data[LCONTROLLER_GYRO_IDX + 2] << 8 | data[LCONTROLLER_GYRO_IDX + 3]) * -(2000.0f / short.MaxValue);
                            gY = (short)(data[LCONTROLLER_GYRO_IDX + 4] << 8 | data[LCONTROLLER_GYRO_IDX + 5]) * -(2000.0f / short.MaxValue);
                        }
                        break;

                    case 1: // RightJoycon
                        {
                            aX = (short)(data[RCONTROLLER_ACCE_IDX + 2] << 8 | data[RCONTROLLER_ACCE_IDX + 3]) * -(4.0f / short.MaxValue);
                            aZ = (short)(data[RCONTROLLER_ACCE_IDX] << 8 | data[RCONTROLLER_ACCE_IDX + 1]) * (4.0f / short.MaxValue);
                            aY = (short)(data[RCONTROLLER_ACCE_IDX + 4] << 8 | data[RCONTROLLER_ACCE_IDX + 5]) * -(4.0f / short.MaxValue);

                            gX = (short)(data[RCONTROLLER_GYRO_IDX + 2] << 8 | data[RCONTROLLER_GYRO_IDX + 3]) * -(2000.0f / short.MaxValue);
                            gZ = (short)(data[RCONTROLLER_GYRO_IDX] << 8 | data[RCONTROLLER_GYRO_IDX + 1]) * (2000.0f / short.MaxValue);
                            gY = (short)(data[RCONTROLLER_GYRO_IDX + 4] << 8 | data[RCONTROLLER_GYRO_IDX + 5]) * -(2000.0f / short.MaxValue);
                        }
                        break;
                }

                // store motion from user selected gyro (left, right)
                if (idx == gamepadIndex)
                {
                    Inputs.GyroState.SetGyroscope(gX, gY, gZ);
                    Inputs.GyroState.SetAccelerometer(aX, aY, aZ);
                }

                // compute motion from controller
                if (gamepadMotions.TryGetValue(idx, out GamepadMotion? gamepadMotion))
                    gamepadMotion.ProcessMotion(gX, gY, gZ, aX, aY, aZ, delta);
            }
        }

        public void HandleTouchpadInput(bool touched, ushort TouchpadX, ushort TouchpadY)
        {
            if (IsPassthrough)
                return;

            DateTime now = DateTime.UtcNow;
            int x = TouchpadX;
            int y = TouchpadY;

            if (touched)
            {
                lastKnownX = x; lastKnownY = y;
                Inputs.AxisState[AxisFlags.RightPadX] =
                    (short)InputUtils.MapRange((short)x, 0, 1000, short.MinValue, short.MaxValue);
                Inputs.AxisState[AxisFlags.RightPadY] =
                    (short)InputUtils.MapRange((short)-y, 0, 1000, short.MinValue, short.MaxValue);
            }
            else
            {
                Inputs.AxisState[AxisFlags.RightPadX] = 0;
                Inputs.AxisState[AxisFlags.RightPadY] = 0;
            }

            // One-frame left-click pulse (single tap only)
            bool pulseLeftClick = false;

            // Held left-click via double-tap (latched while finger stays down)
            bool holdLeftClick = doubleTapped && touched;

            // ---------- DOWN edge ----------
            if (touched && !touchpadTouched)
            {
                touchpadTouched = true;
                touchStartTime = now;
                touchStartX = x; touchStartY = y;
                longTapTriggered = false;

                // Second tap?
                bool inTime = (now - lastTapTime).TotalMilliseconds <= (doubleTapMaxTime > 0 ? doubleTapMaxTime : 300);
                int dx = x - lastTapX, dy = y - lastTapY;
                int dist2 = dx * dx + dy * dy;
                int dt = (doubleTapMaxDistance > 0 ? doubleTapMaxDistance : 240);
                int dt2 = dt * dt;

                if (doubleTapPending && inTime && dist2 <= dt2)
                {
                    // Confirm double-tap: start held LEFT (no pulse)
                    doubleTapPending = false;
                    doubleTapped = true;
                    holdLeftClick = true;
                }
                else
                {
                    // Fresh first tap candidate
                    doubleTapPending = false;
                    doubleTapped = false;
                }
            }

            // ---------- HELD (finger down) ----------
            if (touched && touchpadTouched)
            {
                // Long press allowed only if NOT arming/executing double-tap
                bool longPressAllowed = !doubleTapped && !doubleTapPending;

                if (longPressAllowed && !longTapTriggered)
                {
                    double heldMs = (now - touchStartTime).TotalMilliseconds;
                    int mdx = x - touchStartX, mdy = y - touchStartY;
                    int move2 = mdx * mdx + mdy * mdy;
                    int lt = (longTapMaxMovement > 0 ? longTapMaxMovement : 50);
                    int lt2 = lt * lt;

                    if (heldMs >= (longTapDuration > 0 ? longTapDuration : 500) && move2 <= lt2)
                    {
                        longTapTriggered = true;
                        Inputs.ButtonState[ButtonFlags.RightPadClickDown] = true; // right-click hold
                        doubleTapPending = false; // no single tap anymore
                    }
                }

                // If not long-pressing, ensure right-click hold isn't stuck
                if (!longTapTriggered)
                    Inputs.ButtonState[ButtonFlags.RightPadClickDown] = false;
            }

            // ---------- UP edge ----------
            if (!touched && touchpadTouched)
            {
                Inputs.ButtonState[ButtonFlags.RightPadClickDown] = false; // end any hold

                if (doubleTapped)
                {
                    // Finish double-tap contact: stop held left
                    doubleTapped = false;
                    doubleTapPending = false;
                    holdLeftClick = false;
                }
                else if (!longTapTriggered)
                {
                    // Candidate single tap: start double-tap window
                    lastTapTime = now;
                    lastTapX = lastKnownX; lastTapY = lastKnownY;
                    doubleTapPending = true;
                }
                else
                {
                    // Long press ended
                    longTapTriggered = false;
                    doubleTapPending = false;
                }

                touchpadTouched = false;
            }

            // ---------- Deferred single tap (no 2nd tap arrived) ----------
            if (!touched && doubleTapPending)
            {
                if ((now - lastTapTime).TotalMilliseconds > (doubleTapMaxTime > 0 ? doubleTapMaxTime : 300))
                {
                    int mdx = lastKnownX - touchStartX, mdy = lastKnownY - touchStartY;
                    int move2 = mdx * mdx + mdy * mdy;
                    int lt = (longTapMaxMovement > 0 ? longTapMaxMovement : 50);
                    int lt2 = lt * lt;

                    pulseLeftClick = move2 <= lt2;     // single-tap left click
                    doubleTapPending = false;
                }
            }

            // --- Outputs this frame ---
            // Left click: either a held click (double-tap) or a one-frame pulse (single tap)
            Inputs.ButtonState[ButtonFlags.RightPadClick] = holdLeftClick || pulseLeftClick;

            // Right-click (tap-and-hold)
            // (already set/cleared above via RightPadClickDown)

            // Touch flag:
            // - True whenever the pad is touched and NO click this frame,
            // - OR during a double-tap hold (you asked for Touch + Click both true then).
            bool anyClickThisFrame = Inputs.ButtonState[ButtonFlags.RightPadClickDown]
                                   || holdLeftClick
                                   || pulseLeftClick;

            Inputs.ButtonState[ButtonFlags.RightPadTouch] =
                touched && (doubleTapped || !anyClickThisFrame);

            // Safety: avoid stuck holds when idle
            if (!touched && !longTapTriggered)
                Inputs.ButtonState[ButtonFlags.RightPadClickDown] = false;
        }

        public void SetGyroIndex(int idx)
        {
            gamepadIndex = (byte)idx;
        }

        public override bool CyclePort()
        {
            if (IsWireless())
            {
                if (IDevice.GetCurrent() is LegionGoTablet device)
                {
                    // Switching to DInput disconnects XInput immediately. The DInput
                    // arrival path below restores XInput after the new endpoint exists.
                    IsBusy = true;
                    ControllerManager.PowerCyclers[GetContainerInstanceId()] = true;

                    if (this is LegionControllerXInput)
                        return device.ApplyGamepadMode(LegionGoTablet.GamepadMode.DInput);
                    else
                        return device.ApplyGamepadMode(LegionGoTablet.GamepadMode.XInput);
                }
            }

            return base.CyclePort();
        }

        public override string GetFontFamily(ButtonFlags button)
        {
            switch (button)
            {
                case ButtonFlags.B9:    // Page
                case ButtonFlags.B10:   // Desktop
                    return "Segoe Fluent Icons";
            }

            return base.GetFontFamily(button);
        }

        public override string GetGlyph(ButtonFlags button)
        {
            switch (button)
            {
                case ButtonFlags.B1:
                    return "\u21D3";
                case ButtonFlags.B2:
                    return "\u21D2";
                case ButtonFlags.B3:
                    return "\u21D0";
                case ButtonFlags.B4:
                    return "\u21D1";
                case ButtonFlags.L1:
                    return "\u2198";
                case ButtonFlags.R1:
                    return "\u2199";
                case ButtonFlags.Back:
                    return "\u21FA";
                case ButtonFlags.Start:
                    return "\u21FB";
                case ButtonFlags.L2Soft:
                    return "\u21DC";
                case ButtonFlags.L2Full:
                    return "\u2196";
                case ButtonFlags.R2Soft:
                    return "\u21DD";
                case ButtonFlags.R2Full:
                    return "\u2197";
                case ButtonFlags.Special:
                    return "\uE001";
                case ButtonFlags.B11:
                    return "\u2212";        // M1
                case ButtonFlags.B5:
                    return "\u2213";        // M2
                case ButtonFlags.B6:
                    return "\u2206";        // Scroll click
                case ButtonFlags.B7:
                    return "\u27F0";        // Scroll up
                case ButtonFlags.B8:
                    return "\u27F1";        // Scroll down
                case ButtonFlags.B9:
                    return "\ueca5";        // Page
                case ButtonFlags.B10:
                    return "\ue75f";        // Desktop
            }

            return base.GetGlyph(button);
        }

        public override string GetGlyph(AxisFlags axis)
        {
            switch (axis)
            {
                case AxisFlags.L2:
                    return "\u2196";
                case AxisFlags.R2:
                    return "\u2197";
            }

            return base.GetGlyph(axis);
        }

        public override string GetGlyph(AxisLayoutFlags axis)
        {
            switch (axis)
            {
                case AxisLayoutFlags.L2:
                    return "\u2196";
                case AxisLayoutFlags.R2:
                    return "\u2197";
            }

            return base.GetGlyph(axis);
        }
    }
}