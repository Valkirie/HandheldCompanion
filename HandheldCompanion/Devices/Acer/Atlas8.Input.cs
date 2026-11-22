using HandheldCompanion.Controllers;
using HandheldCompanion.Controllers.Acer;
using HandheldCompanion.Inputs;
using HandheldCompanion.Shared;
using HidLibrary;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HandheldCompanion.Devices.Acer;

public partial class Atlas8
{
    // OEM readers and button state belong to this device, not the XInput controller.
    private readonly Dictionary<int, Task> readers = [];
    private readonly Dictionary<ButtonFlags, bool> buttons = [];
    private readonly object inputLock = new();
    private CombinationInput combination;
    private bool guidePressed;
    private bool qamPressed;
    private bool combinationGuide;
    private bool combinationQam;
    private readonly Timer guideRelease;
    private int readGeneration;

    public override XInputController? CreateController(PnPDetails details)
    {
        if (details.isVirtual || details.isExternal || details.VendorID != ControllerVendorId ||
            details.ProductID != productIds[0])
            return null;

        return new AtlasController(details, this);
    }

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
                        guidePressed = false;
                        guideRelease.Change(Timeout.Infinite, Timeout.Infinite);
                        ResetCombinationInput();
                        SetButton(ButtonFlags.OEM3, false);
                        SetButton(ButtonFlags.OEM4, false);
                    }
                    else
                    {
                        qamPressed = false;
                        SetButton(ButtonFlags.OEM2, combinationQam);
                    }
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
                if (left || right)
                {
                    if (!combination.Held)
                    {
                        int nextGeneration = combination.Generation + 1;
                        combination = new CombinationInput(Generation: nextGeneration, Held: true,
                            Buttons: 0, Analog: null, ReleasedAt: 0);
                    }
                    ushort heldButtons = DecodeCombinationButtons(report);
                    combination = combination with { Buttons = heldButtons };
                }
                else if (combination.Held)
                {
                    combination = combination with { Held = false, Buttons = 0, Analog = null,
                        ReleasedAt = Environment.TickCount64 };
                }

                DecodeCombinationFront(report, out bool heldGuide, out bool heldQam);
                combinationGuide = heldGuide;
                combinationQam = heldQam;
                SetButton(ButtonFlags.OEM1, guidePressed || combinationGuide);
                SetButton(ButtonFlags.OEM2, qamPressed || combinationQam);
                SetButton(ButtonFlags.OEM3, right);
                SetButton(ButtonFlags.OEM4, left);
            }
            else if (TryDecodeCombinationAnalog(report, out CombinationAnalog analog))
            {
                // Analog cannot start or resurrect a rear hold; only report 9A owns its lifetime.
                if (combination.Held)
                    combination = combination with { Analog = analog };
            }
            else if (IsGuidePress(report))
            {
                guidePressed = true;
                SetButton(ButtonFlags.OEM1, true);
                guideRelease.Change(KeyPressDelay, Timeout.Infinite);
            }

            return;
        }

        // QAM has native press/release reports on its own collection.
        if (TryDecodeQam(report, out bool pressed))
        {
            qamPressed = pressed;
            SetButton(ButtonFlags.OEM2, qamPressed || combinationQam);
        }
    }

    internal CombinationInput GetCombinationInput()
    {
        lock (inputLock)
        {
            bool held = IsReading && combination.Held;
            CombinationInput snapshot = combination with { Held = held };
            return snapshot;
        }
    }

    private void ReleaseGuide()
    {
        lock (inputLock)
        {
            guidePressed = false;
            SetButton(ButtonFlags.OEM1, combinationGuide);
        }
    }

    private void ResetCombinationInput()
    {
        int nextGeneration = combination.Generation + 1;
        combination = new CombinationInput(Generation: nextGeneration, Held: false,
            Buttons: 0, Analog: null, ReleasedAt: 0);
        combinationGuide = false;
        combinationQam = false;
        SetButton(ButtonFlags.OEM1, guidePressed);
        SetButton(ButtonFlags.OEM2, qamPressed);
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
            guidePressed = false;
            qamPressed = false;
            ResetCombinationInput();

            foreach (ButtonFlags button in buttons.Keys.ToArray())
                SetButton(button, false);
        }
    }

    #endregion
}
