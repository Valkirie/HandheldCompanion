using HandheldCompanion.Actions;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using Nefarius.Utilities.DeviceManagement.PnP;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace HandheldCompanion.Controllers
{
    public class IController : IDisposable
    {
        #region events
        public event UserIndexChangedEventHandler? UserIndexChanged;
        public delegate void UserIndexChangedEventHandler(byte UserIndex);

        public event StateChangedEventHandler? StateChanged;
        public delegate void StateChangedEventHandler();

        public event VisibilityChangedEventHandler? VisibilityChanged;
        public delegate void VisibilityChangedEventHandler(bool status);
        #endregion

        // Buttons and axes we should be able to map to.
        // When target controllers have different buttons, this will have to be moved elsewhere.
        protected readonly List<ButtonFlags> TargetButtons =
        [
            ButtonFlags.B1, ButtonFlags.B2, ButtonFlags.B3, ButtonFlags.B4,
            ButtonFlags.DPadUp, ButtonFlags.DPadDown, ButtonFlags.DPadLeft, ButtonFlags.DPadRight,
            ButtonFlags.Start, ButtonFlags.Back, ButtonFlags.Special,
            ButtonFlags.L1, ButtonFlags.R1,
            ButtonFlags.LeftStickClick, ButtonFlags.RightStickClick,
        ];

        protected readonly List<AxisLayoutFlags> TargetAxis =
        [
            AxisLayoutFlags.LeftStick, AxisLayoutFlags.RightStick,
            AxisLayoutFlags.L2, AxisLayoutFlags.R2,
        ];

        protected readonly List<AxisLayoutFlags> SourceAxis =
        [
            // same as target, we assume all controllers have those axes
            AxisLayoutFlags.LeftStick, AxisLayoutFlags.RightStick,
            AxisLayoutFlags.L2, AxisLayoutFlags.R2
        ];

        // Buttons and axes all controllers have that we can map.
        // Additional ones can be added per controller.
        protected readonly List<ButtonFlags> SourceButtons =
        [
            // same as target, we assume all controllers have those buttons
            ButtonFlags.B1, ButtonFlags.B2, ButtonFlags.B3, ButtonFlags.B4,
            ButtonFlags.DPadUp, ButtonFlags.DPadDown, ButtonFlags.DPadLeft, ButtonFlags.DPadRight,
            ButtonFlags.Start, ButtonFlags.Back, ButtonFlags.Special,
            ButtonFlags.L1, ButtonFlags.R1,
            ButtonFlags.LeftStickClick, ButtonFlags.RightStickClick,
            // additional buttons calculated from the above
            /* ButtonFlags.L2Soft, ButtonFlags.R2Soft, ButtonFlags.L2Full, ButtonFlags.R2Full,
            ButtonFlags.LeftStickUp, ButtonFlags.LeftStickDown, ButtonFlags.LeftStickLeft, ButtonFlags.LeftStickRight,
            ButtonFlags.RightStickUp, ButtonFlags.RightStickDown, ButtonFlags.RightStickLeft, ButtonFlags.RightStickRight */
        ];

        public static readonly byte TriggerThreshold = 30;

        protected static readonly FontFamily GlyphFontFamily = new("PromptFont");
        protected static readonly string defaultGlyph = "\u2753";

        public ControllerCapabilities Capabilities = ControllerCapabilities.None;
        protected SortedDictionary<AxisLayoutFlags, Color> ColoredAxis = [];
        protected SortedDictionary<ButtonFlags, Color> ColoredButtons = [];

        public PnPDetails? Details;

        public ButtonState InjectedButtons = new();
        public ControllerState Inputs = new();

        // motion variables
        public byte gamepadIndex = 0;
        public Dictionary<byte, GamepadMotion> gamepadMotions = new();
        protected float aX = 0.0f, aZ = 0.0f, aY = 0.0f;
        protected float gX = 0.0f, gZ = 0.0f, gY = 0.0f;

        protected double VibrationStrength = 1.0d;
        private readonly object rumbleLock = new();
        private CancellationTokenSource? rumbleCts;
        private Task? rumbleTask;
        private int disposeState;

        protected object hidLock = new();

        public volatile bool _disposed = false; // Prevent multiple disposals
        public volatile bool _disposing = false;

        public virtual bool IsReady => true;
        public bool IsPlugged => ControllerManager.IsTargetController(GetInstanceId());

        private bool _IsBusy;
        public bool IsBusy
        {
            get
            {
                return _IsBusy;
            }

            set
            {
                if (value == _IsBusy)
                    return;

                _IsBusy = value;
                StateChanged?.Invoke();
            }
        }

        private byte _UserIndex = 255;
        public virtual byte UserIndex
        {
            get
            {
                return _UserIndex;
            }

            set
            {
                if (value == _UserIndex)
                    return;

                _UserIndex = value;
                UserIndexChanged?.Invoke(value);
            }
        }

        public IController()
        {
            InitializeInputOutput();

            // raise events
            switch (ManagerFactory.settingsManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.settingsManager.Initialized += SettingsManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QuerySettings();
                    break;
            }
        }

        protected virtual void QuerySettings()
        {
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;
        }

        protected virtual void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        { }

        protected virtual void SettingsManager_Initialized()
        {
            QuerySettings();
        }

        protected virtual void InitializeInputOutput()
        { }

        public virtual void AttachDetails(PnPDetails details)
        {
            if (details is null)
                return;

            this.Details = details;
            this.Details.isHooked = true;

            // manage gamepad motion
            if (!IsDummy())
            {
                if (gamepadMotions.Remove(gamepadIndex, out GamepadMotion? gamepadMotion))
                    gamepadMotion.Dispose();

                gamepadMotions[gamepadIndex] = new(details.baseContainerDeviceInstanceId, SensorsManager.ActiveCalibrationMode);
            }
            InitializeInputOutput();
        }

        public virtual void Tick(long ticks, float delta, bool commit = false)
        {
            if (IsBusy || _disposing || _disposed || Inputs is null)
                return;

            Inputs.ButtonState[ButtonFlags.LeftStickLeft] = Inputs.AxisState[AxisFlags.LeftStickX] < -Gamepad.LeftThumbDeadZone;
            Inputs.ButtonState[ButtonFlags.LeftStickRight] = Inputs.AxisState[AxisFlags.LeftStickX] > Gamepad.LeftThumbDeadZone;
            Inputs.ButtonState[ButtonFlags.LeftStickDown] = Inputs.AxisState[AxisFlags.LeftStickY] < -Gamepad.LeftThumbDeadZone;
            Inputs.ButtonState[ButtonFlags.LeftStickUp] = Inputs.AxisState[AxisFlags.LeftStickY] > Gamepad.LeftThumbDeadZone;

            Inputs.ButtonState[ButtonFlags.RightStickLeft] = Inputs.AxisState[AxisFlags.RightStickX] < -Gamepad.RightThumbDeadZone;
            Inputs.ButtonState[ButtonFlags.RightStickRight] = Inputs.AxisState[AxisFlags.RightStickX] > Gamepad.RightThumbDeadZone;
            Inputs.ButtonState[ButtonFlags.RightStickDown] = Inputs.AxisState[AxisFlags.RightStickY] < -Gamepad.RightThumbDeadZone;
            Inputs.ButtonState[ButtonFlags.RightStickUp] = Inputs.AxisState[AxisFlags.RightStickY] > Gamepad.RightThumbDeadZone;
        }

        public bool HasMotionSensor()
        {
            return Capabilities.HasFlag(ControllerCapabilities.MotionSensor);
        }

        public GamepadMotion GetMotionSensor()
        {
            return gamepadMotions[gamepadIndex];
        }

        public virtual bool IsPhysical()
        {
            return !IsVirtual();
        }

        public virtual bool IsVirtual()
        {
            if (Details is not null)
                return Details.isVirtual;
            return true;
        }

        public virtual bool IsInternal()
        {
            return !IsExternal();
        }

        public virtual bool IsExternal()
        {
            if (Details is not null)
                return Details.isExternal;
            return false;
        }

        public virtual bool IsXInput()
        {
            if (Details is not null)
                return Details.isXInput;
            return false;
        }

        public virtual bool IsGaming()
        {
            if (Details is not null)
                return Details.isGaming;
            return false;
        }

        public virtual bool IsDummy()
        {
            return false;
        }

        public virtual ushort GetVendorID()
        {
            if (Details is not null)
                return Details.VendorID;
            return 0;
        }

        public virtual ushort GetProductID()
        {
            if (Details is not null)
                return Details.ProductID;
            return 0;
        }

        public virtual bool IsWireless()
        {
            return IsBluetooth() || IsDongle();
        }

        public virtual bool IsNetwork()
        {
            return false;
        }

        public virtual bool IsBluetooth()
        {
            if (Details is not null)
                return Details.isBluetooth;
            return false;
        }

        public virtual bool IsDongle()
        {
            if (Details is not null)
                return Details.isDongle;
            return false;
        }

        public int GetUserIndex()
        {
            return UserIndex;
        }

        // Percentage from 0 to 100; null when unavailable or unsupported.
        public virtual int? GetBatteryPercent() => null;

        public virtual IReadOnlyList<ControllerBattery> GetBatteries()
        {
            int? percent = GetBatteryPercent();
            if (percent is >= 0 and <= 100)
                return Array.AsReadOnly(new[] { new ControllerBattery(string.Empty, percent, IsConnected: true) });

            return Array.Empty<ControllerBattery>();
        }

        public virtual string GetInstanceId()
        {
            if (Details is not null)
                return Details.deviceInstanceId;
            return string.Empty;
        }

        public virtual string GetPath()
        {
            if (Details is not null)
                return Details.devicePath;
            return string.Empty;
        }

        public virtual string GetContainerInstanceId()
        {
            if (Details is not null)
                return Details.baseContainerDeviceInstanceId;
            return string.Empty;
        }

        public virtual string GetContainerPath()
        {
            if (Details is not null)
                return Details.baseContainerDevicePath;
            return string.Empty;
        }

        public string GetEnumerator()
        {
            if (Details is not null)
                return Details.EnumeratorName;
            return "USB";
        }

        public DateTimeOffset GetLastArrivalDate()
        {
            if (Details is not null)
                return Details.GetLastArrivalDate();
            return new();
        }

        public virtual void InjectState(ButtonState State, bool IsKeyDown, bool IsKeyUp)
        {
            if (State.IsEmpty())
                return;

            foreach (var button in State.Buttons)
                InjectedButtons[button] = IsKeyDown;

            LogManager.LogDebug("Injecting {0} (IsKeyDown:{1}) (IsKeyUp:{2}) to {3}", string.Join(',', State.Buttons),
                IsKeyDown, IsKeyUp, ToString());
        }

        public virtual void InjectButton(ButtonFlags button, bool IsKeyDown, bool IsKeyUp)
        {
            if (button == ButtonFlags.None)
                return;

            InjectedButtons[button] = IsKeyDown;

            LogManager.LogTrace("Injecting {0} (IsKeyDown:{1}) (IsKeyUp:{2}) to {3}", button, IsKeyDown, IsKeyUp,
                ToString());
        }

        public virtual void SetVibrationStrength(uint value, bool rumble = false)
        {
            if (_disposing || _disposed)
                return;

            VibrationStrength = value / 100.0d;
            if (rumble) Rumble();
        }

        public virtual void SetVibration(byte LargeMotor, byte SmallMotor)
        { }

        // let the controller decide itself what motor to use for a specific button
        public virtual void SetHaptic(HapticStrength strength, ButtonFlags button, bool released)
        {
            int delay;
            byte amplitude = byte.MaxValue;

            switch (strength)
            {
                default:
                case HapticStrength.Low:
                    delay = 40;
                    break;

                case HapticStrength.Medium:
                    delay = 80;
                    break;

                case HapticStrength.High:
                    delay = 120;
                    break;
            }

            RumbleHaptic(delay, amplitude, button, released);
        }

        // Select the physical rumble motor associated with the button.
        // Rumble arguments are ordered as delay, large motor, small motor.
        private void RumbleHaptic(int delay, byte amplitude, ButtonFlags button, bool released)
        {
            switch (button)
            {
                // right motor
                case ButtonFlags.B1:
                case ButtonFlags.B2:
                case ButtonFlags.B3:
                case ButtonFlags.B4:
                case ButtonFlags.R1:
                case ButtonFlags.R2Soft:
                case ButtonFlags.Start:
                case ButtonFlags.RightStickClick:
                case ButtonFlags.RightStickTouch:
                case ButtonFlags.RightPadClick:
                case ButtonFlags.RightPadClickUp:
                case ButtonFlags.RightPadClickDown:
                case ButtonFlags.RightPadClickLeft:
                case ButtonFlags.RightPadClickRight:
                    Rumble(delay, 0, amplitude);
                    return;

                // both motors
                case ButtonFlags.TouchpadTouch:
                case ButtonFlags.LeftPadTouch:
                case ButtonFlags.RightPadTouch:
                    Rumble(delay / 4, amplitude, amplitude);
                    break;

                // left motor
                default:
                    Rumble(delay, amplitude, 0);
                    return;
            }
        }

        public virtual bool IsConnected()
        {
            return false;
        }

        public virtual void Rumble(int delay = 125, byte LargeMotor = byte.MaxValue, byte SmallMotor = byte.MaxValue)
        {
            if (_disposing || _disposed)
                return;

            lock (rumbleLock)
            {
                if (_disposing || _disposed)
                    return;

                // Cancel any previous rumble
                rumbleCts?.Cancel();
                rumbleCts = new CancellationTokenSource();

                var token = rumbleCts.Token;
                rumbleTask = Task.Run(async () =>
                {
                    try
                    {
                        SetVibration(LargeMotor, SmallMotor);
                        await Task.Delay(delay, token);
                    }
                    catch (OperationCanceledException) { }
                    finally
                    {
                        try { SetVibration(0, 0); }
                        catch { }
                    }
                }, token);
            }
        }

        public void StopRumble(bool waitForCompletion = true)
        {
            CancellationTokenSource? cts;
            Task? task;

            lock (rumbleLock)
            {
                cts = rumbleCts;
                task = rumbleTask;
                rumbleCts = null;
                rumbleTask = null;
            }

            try { cts?.Cancel(); }
            catch { }

            if (waitForCompletion && task is not null)
            {
                try { task.Wait(1000); }
                catch { }
            }

            try { cts?.Dispose(); }
            catch { }

            try { SetVibration(0, 0); }
            catch { }
        }

        public virtual void Plug()
        {
            ClearInputState();
        }

        public virtual void ClearInputState()
        {
            // Clear all input state to prevent stuck buttons and vibrations
            // Used during suspend/resume from hibernation
            InjectedButtons.Clear();
            Inputs.ButtonState.Clear();
            Inputs.AxisState.Clear();
            StopRumble(waitForCompletion: false);
        }

        public virtual void Unplug()
        {
            ClearInputState();
        }

        public virtual bool IsHidden()
        {
            if (Details is not null)
                return HidHide.IsRegistered(Details.baseContainerDeviceInstanceId);
            return false;
        }

        public virtual void Hide(bool powerCycle = true)
        {
            HideHID();

            if (powerCycle)
                CyclePort();

            // raise event
            VisibilityChanged?.Invoke(true);
        }

        public virtual void Unhide(bool powerCycle = true)
        {
            UnhideHID();

            if (powerCycle)
                CyclePort();

            // raise event
            VisibilityChanged?.Invoke(false);
        }

        public virtual void Gone()
        { }

        public virtual bool CyclePort()
        {
            if (Details is null)
                return false;

            StopRumble();

            // set flag
            bool success = false;

            // set status
            IsBusy = true;
            ControllerManager.PowerCyclers[GetContainerInstanceId()] = true;

            string enumerator = GetEnumerator();
            switch (enumerator)
            {
                case "BTHENUM":
                case "BTHLEDEVICE":
                    {
                        if (Details.Uninstall(false))
                            Task.Delay(3000).Wait();
                        success = Devcon.Refresh();
                    }
                    break;
                case "USB":
                case "HID":
                    success = Details.CyclePort();
                    break;
            }

            if (!success)
            {
                // A failed cycle may not raise device events, so the controller
                // must clear its state here instead of waiting for the manager.
                IsBusy = false;
                ControllerManager.PowerCyclers[GetContainerInstanceId()] = false;
            }

            return success;
        }

        public virtual void SetLightColor(byte R, byte G, byte B)
        { }

        protected void HideHID()
        {
            if (Details is null)
                return;

            /*
            PnPDevice? baseDevice = Details.GetBasePnPDevice();
            if (baseDevice is not null)
            {
                foreach (string instanceId in EnumerateDeviceAndChildren(baseDevice))
                    HidHide.HidePath(instanceId);
            }
            */

            HidHide.HidePath(Details.baseContainerDeviceInstanceId);
            HidHide.HidePath(Details.deviceInstanceId);
        }

        protected void UnhideHID()
        {
            if (Details is null)
                return;

            /*
            PnPDevice? baseDevice = Details.GetBasePnPDevice();
            if (baseDevice is not null)
            {
                foreach (string instanceId in EnumerateDeviceAndChildren(baseDevice))
                    HidHide.UnhidePath(instanceId);
            }
            */

            HidHide.UnhidePath(Details.baseContainerDeviceInstanceId);
            HidHide.UnhidePath(Details.deviceInstanceId);
        }

        private IEnumerable<string> EnumerateDeviceAndChildren(IPnPDevice device)
        {
            // Yield this device
            yield return device.InstanceId;

            // Then recurse into all children
            if (device.Children is { } children)
            {
                foreach (var child in children)
                {
                    foreach (var id in EnumerateDeviceAndChildren(child))
                        yield return id;
                }
            }
        }

        public virtual bool RestoreDrivers()
        {
            return true;
        }

        public virtual async void Calibrate()
        {
            // set flag
            IsBusy = true;

            SensorsManager.Calibrate(gamepadMotions);

            // set flag
            IsBusy = false;
        }

        public virtual string GetFontFamily(ButtonFlags button)
        {
            return "PromptFont";
        }

        public virtual string GetGlyph(ButtonFlags button)
        {
            switch (button)
            {
                case ButtonFlags.DPadUp:
                    return "\u219F";
                case ButtonFlags.DPadDown:
                    return "\u21A1";
                case ButtonFlags.DPadLeft:
                    return "\u219E";
                case ButtonFlags.DPadRight:
                    return "\u21A0";

                case ButtonFlags.LeftStickClick:
                    return "\u21BA";
                case ButtonFlags.RightStickClick:
                    return "\u21BB";
                case ButtonFlags.LeftStickUp:
                    return "\u21BE";
                case ButtonFlags.LeftStickDown:
                    return "\u21C2";
                case ButtonFlags.LeftStickLeft:
                    return "\u21BC";
                case ButtonFlags.LeftStickRight:
                    return "\u21C0";
                case ButtonFlags.RightStickUp:
                    return "\u21BF";
                case ButtonFlags.RightStickDown:
                    return "\u21C3";
                case ButtonFlags.RightStickLeft:
                    return "\u21BD";
                case ButtonFlags.RightStickRight:
                    return "\u21C1";

                case ButtonFlags.VolumeUp:
                    return "\u21fe";
                case ButtonFlags.VolumeDown:
                    return "\u21fd";

                case ButtonFlags.LeftPadTouch:
                    return "\u2268";
                case ButtonFlags.RightPadTouch:
                    return "\u2269";

                case ButtonFlags.LeftPadClick:
                    return "\u2266";
                case ButtonFlags.RightPadClick:
                    return "\u2267";

                case ButtonFlags.LeftPadClickDown:
                    return "\u2274";
                case ButtonFlags.LeftPadClickUp:
                    return "\u2270";
                case ButtonFlags.LeftPadClickRight:
                    return "\u2272";
                case ButtonFlags.LeftPadClickLeft:
                    return "\u226E";

                case ButtonFlags.RightPadClickDown:
                    return "\u2275";
                case ButtonFlags.RightPadClickUp:
                    return "\u2271";
                case ButtonFlags.RightPadClickRight:
                    return "\u2273";
                case ButtonFlags.RightPadClickLeft:
                    return "\u226F";

                case ButtonFlags.L4:
                    return "\u2276";
                case ButtonFlags.L5:
                    return "\u2278";
                case ButtonFlags.R4:
                    return "\u2277";
                case ButtonFlags.R5:
                    return "\u2279";
            }

            return defaultGlyph;
        }

        public virtual string GetGlyph(AxisFlags axis)
        {
            switch (axis)
            {
                case AxisFlags.LeftStickX:
                    return "\u21C4";
                case AxisFlags.LeftStickY:
                    return "\u21C5";
                case AxisFlags.RightStickX:
                    return "\u21C6";
                case AxisFlags.RightStickY:
                    return "\u21F5";

                case AxisFlags.LeftPadX:
                    return "\u226A";
                case AxisFlags.LeftPadY:
                    return "\u226B";
                case AxisFlags.RightPadX:
                    return "\u226C";
                case AxisFlags.RightPadY:
                    return "\u226D";
            }

            return defaultGlyph;
        }

        public virtual string GetGlyph(AxisLayoutFlags axis)
        {
            switch (axis)
            {
                case AxisLayoutFlags.LeftStick:
                    return "\u21CB";
                case AxisLayoutFlags.RightStick:
                    return "\u21CC";

                case AxisLayoutFlags.Gyroscope:
                    return "\u2B94";

                case AxisLayoutFlags.LeftPad:
                    return "\u2264";
                case AxisLayoutFlags.RightPad:
                    return "\u2265";
            }

            return defaultGlyph;
        }

        public GlyphIconInfo GetGlyphIconInfo(ButtonFlags button, int fontIconSize = 14)
        {
            string? glyph = GetGlyph(button);
            return new GlyphIconInfo
            {
                Name = GetButtonName(button),
                Glyph = glyph is not null ? glyph : defaultGlyph,
                FontSize = fontIconSize,
                FontFamily = GlyphFontFamily,
                Color = GetGlyphColor(button)
            };
        }

        public GlyphIconInfo GetGlyphIconInfo(AxisLayoutFlags axis, int fontIconSize = 14)
        {
            string? glyph = GetGlyph(axis);
            return new GlyphIconInfo
            {
                Name = GetAxisName(axis),
                Glyph = glyph is not null ? glyph : defaultGlyph,
                FontSize = fontIconSize,
                FontFamily = GlyphFontFamily,
                Color = GetGlyphColor(axis)
            };
        }

        public Color? GetGlyphColor(ButtonFlags button)
        {
            if (ColoredButtons.TryGetValue(button, out Color color))
                return color;

            return null;
        }

        public Color GetGlyphColor(AxisLayoutFlags axis)
        {
            /* if (AxisBrush.TryGetValue(axis, out Brush brush))
                return brush; */

            return Colors.White;
        }

        private static bool IsTrigger(AxisLayoutFlags axis)
        {
            return axis is AxisLayoutFlags.L2 || axis is AxisLayoutFlags.R2;
        }

        public List<ButtonFlags> GetTargetButtons()
        {
            IEnumerable<ButtonFlags> buttons = Enum.GetValues(typeof(ButtonFlags)).Cast<ButtonFlags>();

            return buttons.Where(a => TargetButtons.Contains(a)).ToList();
        }

        public List<AxisLayoutFlags> GetTargetAxis()
        {
            IEnumerable<AxisLayoutFlags> axis = Enum.GetValues(typeof(AxisLayoutFlags)).Cast<AxisLayoutFlags>();

            return axis.Where(a => TargetAxis.Contains(a) && !IsTrigger(a)).ToList();
        }

        public List<AxisLayoutFlags> GetTargetTriggers()
        {
            IEnumerable<AxisLayoutFlags> axis = Enum.GetValues(typeof(AxisLayoutFlags)).Cast<AxisLayoutFlags>();

            return axis.Where(a => TargetAxis.Contains(a) && IsTrigger(a)).ToList();
        }

        public bool HasSourceButton(ButtonFlags button)
        {
            return SourceButtons.Contains(button);
        }

        public virtual IReadOnlyList<ButtonFlags> GetSourceButtons() => SourceButtons;

        public virtual IReadOnlyList<AxisLayoutFlags> GetSourceAxis() => SourceAxis;

        protected void SetSourceMetadata(IEnumerable<ButtonFlags> buttons, IEnumerable<AxisLayoutFlags> axes)
        {
            SourceButtons.Clear();
            SourceButtons.AddRange(buttons);
            SourceAxis.Clear();
            SourceAxis.AddRange(axes);
        }

        public bool HasSourceButton(List<ButtonFlags> buttons)
        {
            return SourceButtons.Any(buttons.Contains);
        }

        // Persistent inputs that should remain available alone but not become modifiers in mixed hotkey chords.
        public virtual IEnumerable<ButtonFlags> GetMixedHotkeyExcludedButtons()
        {
            return [];
        }

        public bool HasSourceAxis(AxisLayoutFlags axis)
        {
            return SourceAxis.Contains(axis);
        }

        public bool HasSourceAxis(List<AxisLayoutFlags> axis)
        {
            return SourceAxis.Any(axis.Contains);
        }

        public bool HasTargetButton(ButtonFlags button)
        {
            return TargetButtons.Contains(button);
        }

        public bool HasTargetButton(List<ButtonFlags> buttons)
        {
            return TargetButtons.Any(buttons.Contains);
        }

        public bool HasTargetAxis(AxisLayoutFlags axis)
        {
            return TargetAxis.Contains(axis);
        }

        public bool HasTargetAxis(List<AxisLayoutFlags> axis)
        {
            return TargetAxis.Any(axis.Contains);
        }

        public string GetButtonName(ButtonFlags button)
        {
            return GetLocalizedName(button);
        }

        public string GetAxisName(AxisLayoutFlags axis)
        {
            return GetLocalizedName(axis);
        }

        private string GetLocalizedName<T>(T value) where T : Enum
        {
            Type? currentType = GetType();
            string defaultString = value.ToString();

            while (currentType is not null)
            {
                string result = EnumUtils.GetDescriptionFromEnumValue(value, currentType.Name);

                if (!string.Equals(result, defaultString, StringComparison.Ordinal))
                    return result;

                currentType = currentType.BaseType;
            }

            return defaultString;
        }

        public override string ToString()
        {
            if (Details is not null)
                return Details.Name;
            return string.Empty;
        }

        public virtual void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref disposeState, 1) != 0)
                return;

            _disposing = true;

            try
            {
                if (!disposing)
                    return;

                // manage events
                ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
                ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;

                // Dispose Inputs
                Inputs?.Dispose();
                Inputs = null!;

                InjectedButtons?.Dispose();
                InjectedButtons = null!;

                // Dispose gamepad motions
                foreach (var gamepadMotion in gamepadMotions.Values)
                    gamepadMotion.Dispose();
                gamepadMotions.Clear();

                // Clear event handlers to prevent memory leaks
                UserIndexChanged = null;
                StateChanged = null;
                VisibilityChanged = null;
            }
            finally
            {
                _disposed = true;
                _disposing = false;
            }
        }
    }
}
