using HandheldCompanion.Inputs;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace HandheldCompanion.Controllers;

public class XInputController : IController, IXInputController
{
    private Controller? Controller;
    private Gamepad Gamepad;

    private XInputStateSecret State;
    public static int MaxControllers = 4;

    public XInputController()
    { }

    public XInputController(PnPDetails details)
    {
        if (details is null)
            throw new Exception("XInputController PnPDetails is null");

        AttachDetails(details);

        // UI
        ColoredButtons.Add(ButtonFlags.B1, Color.FromArgb(255, 81, 191, 61));
        ColoredButtons.Add(ButtonFlags.B2, Color.FromArgb(255, 217, 65, 38));
        ColoredButtons.Add(ButtonFlags.B3, Color.FromArgb(255, 26, 159, 255));
        ColoredButtons.Add(ButtonFlags.B4, Color.FromArgb(255, 255, 200, 44));

        // Capabilities
        Capabilities |= ControllerCapabilities.Rumble;
    }

    public override void AttachDetails(PnPDetails details)
    {
        AttachController(details.XInputUserIndex);

        base.AttachDetails(details);
    }

    public override void Dispose()
    {
        base.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopRumble();
            Unplug();

            // don't dispose dummy controllers
            if (!IsDummy())
                Controller = null;
        }

        base.Dispose(disposing);
    }

    public override string ToString()
    {
        var baseName = base.ToString();
        if (!string.IsNullOrEmpty(baseName))
            return baseName;
        return $"XInput Controller {(UserIndex)UserIndex}";
    }

    public override void Tick(long ticks, float delta, bool commit)
    {
        if (Inputs is null || IsBusy || !IsPlugged || _disposing || _disposed)
            return;

        if (!commit)
            UpdateState();
        else
            base.Tick(ticks, delta);
    }

    protected virtual bool UpdateState()
    {
        ButtonState.Overwrite(InjectedButtons, Inputs.ButtonState);

        if (Controller is null)
            return false;

        try
        {
            var state = Controller.GetState();
            Gamepad = state.Gamepad;

            if (SourceButtons.Contains(ButtonFlags.Special))
            {
                XInputGetStateSecret14(UserIndex, out State);
                if (State.wButtons.HasFlag(XInputStateButtons.Xbox))
                    Gamepad.Buttons |= (GamepadButtonFlags)XInputStateButtons.Xbox;
            }

            Gamepad = TransformGamepad(state.PacketNumber, Gamepad);

            Inputs.ButtonState[ButtonFlags.B1] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.A);
            Inputs.ButtonState[ButtonFlags.B2] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.B);
            Inputs.ButtonState[ButtonFlags.B3] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.X);
            Inputs.ButtonState[ButtonFlags.B4] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.Y);

            Inputs.ButtonState[ButtonFlags.Start] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.Start);
            Inputs.ButtonState[ButtonFlags.Back] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.Back);

            Inputs.ButtonState[ButtonFlags.L2Soft] |= Gamepad.LeftTrigger > TriggerThreshold;
            Inputs.ButtonState[ButtonFlags.R2Soft] |= Gamepad.RightTrigger > TriggerThreshold;

            Inputs.ButtonState[ButtonFlags.L2Full] |= Gamepad.LeftTrigger > TriggerThreshold * 8;
            Inputs.ButtonState[ButtonFlags.R2Full] |= Gamepad.RightTrigger > TriggerThreshold * 8;

            Inputs.ButtonState[ButtonFlags.LeftStickClick] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.LeftThumb);
            Inputs.ButtonState[ButtonFlags.RightStickClick] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.RightThumb);

            Inputs.ButtonState[ButtonFlags.L1] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.LeftShoulder);
            Inputs.ButtonState[ButtonFlags.R1] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.RightShoulder);

            Inputs.ButtonState[ButtonFlags.DPadUp] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.DPadUp);
            Inputs.ButtonState[ButtonFlags.DPadDown] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.DPadDown);
            Inputs.ButtonState[ButtonFlags.DPadLeft] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.DPadLeft);
            Inputs.ButtonState[ButtonFlags.DPadRight] |= Gamepad.Buttons.HasFlag(GamepadButtonFlags.DPadRight);

            if (SourceButtons.Contains(ButtonFlags.Special))
                Inputs.ButtonState[ButtonFlags.Special] |= Gamepad.Buttons.HasFlag((GamepadButtonFlags)XInputStateButtons.Xbox);

            Inputs.AxisState[AxisFlags.LeftStickX] = Gamepad.LeftThumbX;
            Inputs.AxisState[AxisFlags.LeftStickY] = Gamepad.LeftThumbY;
            Inputs.AxisState[AxisFlags.RightStickX] = Gamepad.RightThumbX;
            Inputs.AxisState[AxisFlags.RightStickY] = Gamepad.RightThumbY;
            Inputs.AxisState[AxisFlags.L2] = Gamepad.LeftTrigger;
            Inputs.AxisState[AxisFlags.R2] = Gamepad.RightTrigger;

            return true;
        }
        catch
        {
            return false;
        }
    }

    protected virtual Gamepad TransformGamepad(int packetNumber, Gamepad gamepad) => gamepad;

    public override IReadOnlyList<ControllerBattery> GetBatteries()
    {
        var controller = Controller;
        if (controller is null || _disposing || _disposed)
            return Array.Empty<ControllerBattery>();

        try
        {
            ControllerBattery? battery = ReadBatteryInformation(controller.GetBatteryInformation(BatteryDeviceType.Gamepad));
            if (battery.HasValue)
                return Array.AsReadOnly(new[] { battery.Value });
        }
        catch
        {
            // Battery information is not supported by every XInput driver.
        }

        return Array.Empty<ControllerBattery>();
    }

    internal static ControllerBattery? ReadBatteryInformation(BatteryInformation information)
    {
        if (information.BatteryType is not (BatteryType.Alkaline or BatteryType.Nimh))
            return null;

        ControllerBatteryLevel? level = information.BatteryLevel switch
        {
            BatteryLevel.Empty => ControllerBatteryLevel.Empty,
            BatteryLevel.Low => ControllerBatteryLevel.Low,
            BatteryLevel.Medium => ControllerBatteryLevel.Medium,
            BatteryLevel.Full => ControllerBatteryLevel.Full,
            _ => null
        };

        if (!level.HasValue)
            return null;

        return new ControllerBattery(string.Empty, null, IsConnected: true, Level: level);
    }

    public override bool IsConnected()
    {
        if (Controller is not null)
            return Controller.IsConnected;

        return false;
    }

    public override void SetVibration(byte LargeMotor, byte SmallMotor)
    {
        if (!IsConnected())
            return;

        try
        {
            ushort LeftMotorSpeed = (ushort)((double)LargeMotor / byte.MaxValue * ushort.MaxValue * VibrationStrength);
            ushort RightMotorSpeed = (ushort)((double)SmallMotor / byte.MaxValue * ushort.MaxValue * VibrationStrength);

            Vibration vibration = new Vibration { LeftMotorSpeed = LeftMotorSpeed, RightMotorSpeed = RightMotorSpeed };
            Controller?.SetVibration(vibration);
        }
        catch { }
    }

    public virtual void AttachController(byte userIndex)
    {
        // Never create Controller(UserIndex.Any)
        if (userIndex == byte.MaxValue)
            return;

        // Skip if UserIndex is identical to the current one and controller is already connected
        if (UserIndex == userIndex && Controller?.IsConnected == true)
            return;

        // Update UserIndex and create a new Controller instance
        UserIndex = userIndex;
        Controller = new((UserIndex)userIndex);
    }

    public override void Hide(bool powerCycle = true)
    {
        base.Hide(powerCycle);
    }

    public override void Unhide(bool powerCycle = true)
    {
        base.Unhide(powerCycle);
    }

    public override string GetGlyph(ButtonFlags button)
    {
        switch (button)
        {
            case ButtonFlags.B1:
                return "\u21D3"; // Button A
            case ButtonFlags.B2:
                return "\u21D2"; // Button B
            case ButtonFlags.B3:
                return "\u21D0"; // Button X
            case ButtonFlags.B4:
                return "\u21D1"; // Button Y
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

    #region struct

    [StructLayout(LayoutKind.Explicit)]
    protected struct XInputGamepad
    {
        [MarshalAs(UnmanagedType.I2)]
        [FieldOffset(0)]
        public short wButtons;

        [MarshalAs(UnmanagedType.I1)]
        [FieldOffset(2)]
        public byte bLeftTrigger;

        [MarshalAs(UnmanagedType.I1)]
        [FieldOffset(3)]
        public byte bRightTrigger;

        [MarshalAs(UnmanagedType.I2)]
        [FieldOffset(4)]
        public short sThumbLX;

        [MarshalAs(UnmanagedType.I2)]
        [FieldOffset(6)]
        public short sThumbLY;

        [MarshalAs(UnmanagedType.I2)]
        [FieldOffset(8)]
        public short sThumbRX;

        [MarshalAs(UnmanagedType.I2)]
        [FieldOffset(10)]
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    protected struct XInputVibration
    {
        [MarshalAs(UnmanagedType.I2)] public ushort LeftMotorSpeed;

        [MarshalAs(UnmanagedType.I2)] public ushort RightMotorSpeed;
    }

    [StructLayout(LayoutKind.Explicit)]
    protected struct XInputCapabilities
    {
        [MarshalAs(UnmanagedType.I1)]
        [FieldOffset(0)]
        private readonly byte Type;

        [MarshalAs(UnmanagedType.I1)]
        [FieldOffset(1)]
        public byte SubType;

        [MarshalAs(UnmanagedType.I2)]
        [FieldOffset(2)]
        public short Flags;

        [FieldOffset(4)] public XInputGamepad Gamepad;

        [FieldOffset(16)] public XInputVibration Vibration;
    }

    [StructLayout(LayoutKind.Sequential)]
    protected struct XInputCapabilitiesEx
    {
        public XInputCapabilities Capabilities;
        [MarshalAs(UnmanagedType.U2)] public ushort VendorId;
        [MarshalAs(UnmanagedType.U2)] public ushort ProductId;
        [MarshalAs(UnmanagedType.U2)] public ushort REV;
        [MarshalAs(UnmanagedType.U4)] public uint XID;
    }

    [StructLayout(LayoutKind.Sequential)]
    protected struct XInputStateSecret
    {
        public uint eventCount;
        public XInputStateButtons wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    protected struct XInputBaseBusInformation
    {
        [MarshalAs(UnmanagedType.U2)]
        UInt16 VID;
        [MarshalAs(UnmanagedType.U2)]
        UInt16 PID;
        [MarshalAs(UnmanagedType.U4)]
        UInt32 a3;
        [MarshalAs(UnmanagedType.U4)]
        UInt32 Flags; // probably
        [MarshalAs(UnmanagedType.U1)]
        byte a4;
        [MarshalAs(UnmanagedType.U1)]
        byte a5;
        [MarshalAs(UnmanagedType.U1)]
        byte a6;
        [MarshalAs(UnmanagedType.U1)]
        byte reserved;
    }

    [Flags]
    protected enum XInputStateButtons : ushort
    {
        None = 0,
        Xbox = 1024
    }

    #endregion

    #region imports

    [DllImport("xinput1_4.dll", EntryPoint = "#108")]
    protected static extern int XInputGetCapabilitiesEx
    (
        int a1, // [in] unknown, should probably be 1
        int dwUserIndex, // [in] Index of the gamer associated with the device
        int dwFlags, // [in] Input flags that identify the device type
        ref XInputCapabilitiesEx pCapabilities // [out] Receives the capabilities
    );

    [DllImport("xinput1_3.dll", EntryPoint = "#100")]
    protected static extern int XInputGetStateSecret13(int playerIndex, out XInputStateSecret struc);

    [DllImport("xinput1_4.dll", EntryPoint = "#100")]
    protected static extern int XInputGetStateSecret14(int playerIndex, out XInputStateSecret struc);

    [DllImport("xinput1_4.dll", EntryPoint = "#104")]
    protected static extern int XInputGetBaseBusInformation(int dwUserIndex, ref XInputBaseBusInformation pInfo);
    #endregion
}