using HandheldCompanion.Inputs;
using HandheldCompanion.Utils;
using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace HandheldCompanion.Actions
{
    public enum OutputShape
    {
        Default = 0,
        Circle = 1,
        Cross = 2,
        Square = 3,
    }

    [Serializable]
    public sealed class AxisActions : GyroActions
    {
        public AxisLayoutFlags Axis;

        public short ButtonX = 0;
        public short ButtonY = 0;

        // Deadzone / anti-deadzone settings (percent, 0..100)
        public int AxisAntiDeadZone = 0;
        public int AxisDeadZoneInner = 0;
        public int AxisDeadZoneOuter = 0;
        public OutputShape OutputShape = OutputShape.Default;

        public float GyroMaxTurnSpeed = 360.0f;

        public bool InvertHorizontal = false;
        public bool InvertVertical = false;

        public AxisActions()
        {
            actionType = ActionType.Joystick;
        }

        public AxisActions(AxisLayoutFlags axis) : this()
        {
            Axis = axis;
        }

        public float XOuput { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => outVector.X; }
        public float YOuput { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => outVector.Y; }

        public override void Execute(ButtonFlags button, bool value, ShiftSlot shiftSlot, float delta)
        {
            base.Execute(button, value, shiftSlot, delta);

            if (!outBool)
            {
                outVector = Vector2.Zero;
                return;
            }

            outVector = new Vector2(ButtonX, ButtonY);
            ApplyAxisModifiers();
        }

        public override void Execute(AxisLayout layout, ShiftSlot shiftSlot, float delta)
        {
            Execute(layout, touched: false, shiftSlot, delta);
        }

        public void Execute(AxisLayout layout, bool touched, ShiftSlot shiftSlot, float delta)
        {
            outVector = Vector2.Clamp(layout.vector, new Vector2(short.MinValue), new Vector2(short.MaxValue));
            base.Execute(layout, shiftSlot, delta);

            ApplyAxisModifiers();
            UpdateMovementHaptics(layout.flags, touched && !axisSlotDisabled, outVector);
        }

        public Vector2 ExecuteGyro(AxisLayout layout, Vector2 current, ShiftSlot shiftSlot, float delta)
        {
            if (MotionInput == MotionInput.JoystickSteering)
            {
                Execute(layout, shiftSlot, delta);
                float stickNorm = Math.Clamp(current.Length() / short.MaxValue, 0f, 1f);
                return current + outVector * MathF.Max(0f, gyroWeight - stickNorm);
            }

            if (!float.IsFinite(layout.vector.X) || !float.IsFinite(layout.vector.Y) ||
                !float.IsFinite(GyroMaxTurnSpeed) || GyroMaxTurnSpeed <= 0f ||
                !float.IsFinite(gyroWeight) || gyroWeight <= 0f)
                return current;

            // MotionManager encodes sensitivity-adjusted degrees/second with a 1000x gain.
            outVector = layout.vector / 1000f / GyroMaxTurnSpeed * short.MaxValue;
            base.Execute(layout, shiftSlot, delta);
            ApplyAxisModifiers(applyAntiDeadzone: false);
            if (outVector == Vector2.Zero)
                return current;

            int deadzone = Math.Clamp(AxisAntiDeadZone, 0, 100);
            Vector2 stickVelocity = InputUtils.ThumbScaledRadialInnerOuterDeadzone(current, deadzone, 0);
            // ponytail: assume linear game response outside its radial inner deadzone; nonlinear calibration needs a measured inverse curve.
            Vector2 combined = InputUtils.ImproveCircularity(stickVelocity + outVector * gyroWeight);
            // Do not amplify floating-point cancellation residue into the game's deadzone edge.
            if (stickVelocity != Vector2.Zero && combined.LengthSquared() < 0.25f)
                return Vector2.Zero;
            return InputUtils.ApplyAntiDeadzone(combined, deadzone);
        }

        private void ApplyAxisModifiers(bool applyAntiDeadzone = true)
        {
            if (outVector == Vector2.Zero) return;

            // Apply radial deadzones
            outVector = InputUtils.ThumbScaledRadialInnerOuterDeadzone(outVector, AxisDeadZoneInner, AxisDeadZoneOuter);

            // Apply anti-deadzone
            if (applyAntiDeadzone)
                outVector = InputUtils.ApplyAntiDeadzone(outVector, AxisAntiDeadZone);

            // Apply response curve
            ApplyResponseCurve();

            // Reshape the output
            outVector = OutputShape switch
            {
                OutputShape.Circle => InputUtils.ImproveCircularity(outVector),
                OutputShape.Cross => InputUtils.ImproveCircularity(InputUtils.CrossDeadzoneMapping(outVector, AxisDeadZoneInner, AxisDeadZoneOuter)),
                OutputShape.Square => InputUtils.ImproveSquare(outVector),

                _ => outVector,
            };

            // Axis inversion
            if (InvertHorizontal) outVector.X = -outVector.X;
            if (InvertVertical) outVector.Y = -outVector.Y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector2 GetValue() => outVector;
    }
}
