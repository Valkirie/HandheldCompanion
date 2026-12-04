using Gma.System.MouseKeyHook;
using GregsStack.InputSimulatorStandard.Native;
using HandheldCompanion.Commands;
using HandheldCompanion.Controllers;
using HandheldCompanion.Devices;
using HandheldCompanion.Devices.MSI;
using HandheldCompanion.Inputs;
using HandheldCompanion.Shared;
using HandheldCompanion.Simulators;
using PrecisionTiming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using WindowsInput.Events;
using ButtonState = HandheldCompanion.Inputs.ButtonState;
using Timer = System.Timers.Timer;

namespace HandheldCompanion.Managers;

public static class InputsManager
{
    #region events
    public delegate void InitializedEventHandler();
    public static event InitializedEventHandler? Initialized;

    public delegate void StartedListeningEventHandler(ButtonFlags buttonFlags, InputsChordTarget chordTarget);
    public static event StartedListeningEventHandler? StartedListening;

    public delegate void StoppedListeningEventHandler(ButtonFlags buttonFlags, InputsChord storedChord);
    public static event StoppedListeningEventHandler? StoppedListening;

    public delegate void CommandExecutedEventHandler(Hotkey hotkey, ICommands command);
    public static event CommandExecutedEventHandler? CommandExecuted;
    #endregion

    private const short TIME_FLUSH = 5;             // default interval between buffer flush
    private const short TIME_FLUSH_HUMAN = 35;      // default interval between buffer flush when typing
    private const short TIME_FLUSH_HOTKEY = 150;    // extended buffer flush interval when expecting another chord key
    private const short TIME_NEXT = 500;            // default interval before submitting output keys used in combo
    private const short TIME_LONG = 600;            // default interval between two inputs from a chord
                                                    // default interval before considering a chord as hold
    private const short TIME_EXPIRED = 2000;        // default interval before considering a chord as expired if no input is detected

    private const uint LLKHF_INJECTED = 0x00000010;
    private const uint LLKHF_LOWER_IL_INJECTED = 0x00000002;
    private const string BLOCK_MSI_CLAW_WIN_G_HOTKEY_SETTING = "BlockMsiClawWinGHotkey";
    private static readonly UIntPtr KeyboardReplayMarker = new(0x48435250u);

    // Gamepad variables
    private static readonly PrecisionTimer BufferFlushTimer;
    private static readonly Timer ListenerTimer;
    private static readonly Timer InputsChordHoldTimer;

    private static ButtonState buttonState = new();
    private static ButtonState prevState = new();
    private static readonly KeyboardChord[] GenericKeyboardChords =
    [
        new("VolumeDown", [(KeyCode)Keys.VolumeDown], [(KeyCode)Keys.VolumeDown], button: ButtonFlags.VolumeDown) { passthrough = true },
        new("VolumeUp", [(KeyCode)Keys.VolumeUp], [(KeyCode)Keys.VolumeUp], button: ButtonFlags.VolumeUp) { passthrough = true }
    ];

    // InputsChord variables
    private static InputsChord currentChord = new();
    private static InputsChord successChord = new();
    private static InputsChord bufferChord = new();

    // Hotkey variables
    public static bool IsListening = false;
    public static bool IsInput = false;

    // Keyboard vars
    private static IKeyboardMouseEvents? m_GlobalHook = null!;

    private static readonly Dictionary<bool, List<KeyEventArgsExt>> BufferKeys = new() { { true, new() }, { false, new() } };
    private static readonly List<KeyboardChord> successkeyChords = [];
    private static readonly Dictionary<bool, short> KeyIndexOEM = new() { { true, 0 }, { false, 0 } };
    private static readonly Dictionary<bool, short> KeyIndexHotkey = new() { { true, 0 }, { false, 0 } };
    private static readonly Dictionary<bool, bool> KeyUsed = new() { { true, false }, { false, false } };
    private static readonly HashSet<Keys> ReplayedModifiersDown = [];
    private static readonly object KeyboardBufferLock = new();
    private static readonly ClawFirmware.MSI MsiFirmwareWorkaround = new();
    private static int? PendingAltGrControlTimestamp;
    private static Keys? PendingAltGrControlKey;
    private static Keys? AltGrControlKey;

    public static bool IsInitialized;

    private static bool IsKeyDown;
    private static bool IsKeyUp;

    /*
     * InputsManager v4
     * Note: Here be dragons. Thou art forewarned
     * Todo: Modify the InputSimulator library to extend its capacities with ModifiedKeyDown and ModifiedKeyUp
     *       https://github.com/GregsStack/InputSimulatorStandard
     */

    static InputsManager()
    {
        BufferFlushTimer = new PrecisionTimer();
        ConfigureBufferFlushTimer(TIME_FLUSH);

        InitGlobalHook();

        InputsChordHoldTimer = new Timer(TIME_LONG)
        {
            AutoReset = false
        };
        InputsChordHoldTimer.Elapsed += (sender, e) => InputsChordHold_Elapsed();

        ListenerTimer = new Timer(TIME_EXPIRED)
        {
            AutoReset = false
        };
        ListenerTimer.Elapsed += (sender, e) => ExpiredListening();
    }

    private static void InputsChordHold_Elapsed()
    {
        // triggered when key is pressed for a long time
        currentChord.chordType = InputsChordType.Long;

        if (CheckForSequence(true, false))
            successChord.chordType = InputsChordType.Long;
    }

    private static bool CheckForSequence(bool IsKeyDown, bool IsKeyUp)
    {
        // skip if empty
        if (currentChord.ButtonState.IsEmpty() && currentChord.KeyState.Count == 0)
            return false;

        if (IsListening)
        {
            // set flag
            bool existsCheck = false;

            List<KeyCode> chord = currentChord.KeyState.Select(key => (KeyCode)key.KeyValue).ToList();
            foreach (KeyboardChord OEMChord in GetKeyboardChords())
            {
                // compare ordered enumerable
                List<KeyCode> chord_keys = OEMChord.GetChord(IsKeyDown);
                if (chord_keys.Count == 0)
                    continue;

                existsCheck = chord_keys.All(x => chord.Any(y => x == y));

                if (existsCheck)
                    break;
            }

            if (existsCheck)
                currentChord.KeyState.Clear();
        }

        // stop timers on KeyUp
        if (IsKeyUp)
        {
            InputsChordHoldTimer.Stop();
        }

        if (!IsListening)
        {
            // set flag
            bool success = false;

            IEnumerable<Hotkey> hotkeys = ManagerFactory.hotkeysManager.GetHotkeys().Where(hk => hk.MatchesChord(currentChord));
            foreach (Hotkey hotkey in hotkeys)
            {
                switch (currentChord.chordType)
                {
                    case InputsChordType.Click:
                        {
                            if (!hotkey.command.OnKeyDown && IsKeyDown)
                                continue;

                            if (!hotkey.command.OnKeyUp && IsKeyUp)
                                continue;
                        }
                        break;

                    case InputsChordType.Long:
                        {
                            if (IsKeyUp)
                            {
                                if (hotkey.command is KeyboardCommands)
                                    break;
                                else
                                    continue;
                            }
                        }
                        break;
                }

                // Discard native fallback only when a gesture actually executes.
                lock (KeyboardBufferLock)
                    BufferKeys[true].Clear();

                // execute command
                hotkey.Execute(IsKeyDown, IsKeyUp, false);

                // raise event
                CommandExecuted?.Invoke(hotkey, hotkey.command);

                // set flag
                success = true;
            }

            return success;
        }
        else
        {
            switch (IsKeyDown)
            {
                case true:
                    {
                        if (currentChord.chordType == InputsChordType.Long)
                            StopListening();
                    }
                    break;
                case false:
                    {
                        StopListening();
                    }
                    break;
            }
        }

        return false;
    }

    private static void SetInterval(PrecisionTimer timer, short interval)
    {
        if (timer.GetPeriod() == interval)
            return;

        if (timer.IsRunning())
            timer.Stop();

        ConfigureBufferFlushTimer(interval);
    }

    private static void ConfigureBufferFlushTimer(short interval)
    {
        BufferFlushTimer.SetInterval(new Action(ReleaseKeyboardBuffer), interval, false, interval, TimerMode.OneShot, true);
    }

    private static KeyEventArgsExt prevKeyEvent = new(Keys.None);

    private static void M_GlobalHook_KeyEvent(object? sender, KeyEventArgs e)
    {
        KeyEventArgsExt args = (KeyEventArgsExt)e;
        if (args.ExtraInfo == KeyboardReplayMarker)
            return;

        lock (KeyboardBufferLock)
            M_GlobalHook_KeyEventLocked(args, e);
    }

    private static void M_GlobalHook_KeyEventLocked(KeyEventArgsExt args, KeyEventArgs e)
    {
        // don't catch keyboard inputs until user is logged-in
        if (SystemManager.IsSessionLocked)
        {
            MsiFirmwareWorkaround.Reset();
            return;
        }

        bool isInjected = (args.Flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) != 0;
        bool fromPhysicalKeyboard = !isInjected;

        if (fromPhysicalKeyboard)
        {
            if (args.IsKeyDown)
            {
                if (args.KeyCode is Keys.LControlKey or Keys.ControlKey)
                {
                    PendingAltGrControlTimestamp = args.Timestamp;
                    PendingAltGrControlKey = args.KeyCode;
                }
                else
                {
                    if (args.KeyCode == Keys.RMenu && PendingAltGrControlTimestamp == args.Timestamp && PendingAltGrControlKey is Keys controlKey)
                        AltGrControlKey = controlKey;

                    PendingAltGrControlTimestamp = null;
                    PendingAltGrControlKey = null;
                }
            }
            else if (args.IsKeyUp && IsModifierKey(args))
            {
                if (args.KeyCode == PendingAltGrControlKey)
                {
                    PendingAltGrControlTimestamp = null;
                    PendingAltGrControlKey = null;
                }

                ReleaseReplayedModifier(args.KeyCode);

                if (args.KeyCode == Keys.RMenu && AltGrControlKey is Keys controlKey)
                {
                    AltGrControlKey = null;
                    ReleaseReplayedModifier(controlKey);
                }
            }
        }

        if (MsiFirmwareWorkaround.ProcessKeyboardEvent(args, isInjected))
            return;

        KeyCode hookKey = (KeyCode)args.KeyValue;

        // pause buffer flush timer
        BufferFlushTimer.Stop();

        // set flag
        KeyUsed[args.IsKeyDown] = false;

        if (args.IsKeyUp)
        {
            if (IsListening)
            {
                if (currentChord.chordTarget != InputsChordTarget.Output)
                {
                    // check if key is used by OEM chords
                    bool silenced = false;
                    foreach (KeyboardChord? pair in GetKeyboardChords(!isInjected))
                    {
                        List<KeyCode> chord = pair.chords[args.IsKeyDown];
                        KeyCode chordKey = chord.FirstOrDefault();
                        if (chordKey == hookKey && pair.silenced)
                        {
                            silenced = true;
                            args.SuppressKeyPress = true;
                            break;
                        }
                    }

                    // Modifier releases must not end the listening sequence.
                    if (!silenced && !IsModifierKey(args))
                        CheckForSequence(args.IsKeyDown, args.IsKeyUp);
                }
            }

            foreach (KeyboardChord? chord in successkeyChords.Where(chord => chord.chords[false].Contains(hookKey)).ToList())
            {
                args.SuppressKeyPress = true;

                foreach (KeyCode keyCode in chord.chords[args.IsKeyUp])
                    BufferKeys[args.IsKeyDown].Add(new KeyEventArgsExt((Keys)keyCode, args.ScanCode, args.Timestamp, args.IsKeyDown, args.IsKeyUp, false, args.Flags));

                // calls current controller (if connected)
                IController? controller = ControllerManager.GetTarget();
                controller?.InjectState(chord.state, args.IsKeyDown, args.IsKeyUp);

                // remove chord
                successkeyChords.Remove(chord);
            }
        }
        else if (args.IsKeyDown)
        {
            if (successkeyChords.Any(chord => chord.chords[true].Contains(hookKey)))
            {
                args.SuppressKeyPress = true;
                if (BufferKeys[true].Any(key => key.KeyValue == args.KeyValue))
                    BufferKeys[true].Add(args);
                return;
            }

            // check if key is already stored, skip rest of the code
            if (BufferKeys[args.IsKeyDown].Any(key => key.KeyValue == args.KeyValue && key.IsKeyUp == args.IsKeyUp && key.IsKeyDown == args.IsKeyDown))
            {
                // check if key is used in a chord, suppress it
                if (successkeyChords.Any(chord => chord.chords[args.IsKeyDown].Contains((KeyCode)args.KeyCode)))
                    args.SuppressKeyPress = true;

                goto Done;
            }
        }

        // check if we're listening for keyboard inputs
        if (IsListening)
        {
            args.SuppressKeyPress = true;

            /*
            if (currentChord.HasKey(args))
                return;
            */

            if (prevKeyEvent.KeyCode == args.KeyCode && prevKeyEvent.IsKeyDown == args.IsKeyDown)
                return;

            // reset hold timer
            InputsChordHoldTimer.Stop();
            InputsChordHoldTimer.Start();

            // reset listener timer
            ListenerTimer.Stop();
            ListenerTimer.Start();

            // update previous key
            prevKeyEvent = args;

            // add key to chord
            currentChord.AddKey(args);
        }

        if (args.IsKeyDown)
        {
            KeyboardChord? matchedOEMChord = null;
            bool hotkeyMatched = false;

            // check if key is used by OEM chords
            foreach (KeyboardChord? pair in GetKeyboardChords(!isInjected))
            {
                List<KeyCode> chord = pair.chords[args.IsKeyDown];
                if (KeyIndexOEM[args.IsKeyDown] >= chord.Count)
                    continue;

                KeyCode chordKey = chord[KeyIndexOEM[args.IsKeyDown]];
                if (chordKey == hookKey)
                {
                    KeyUsed[args.IsKeyDown] = true;
                    KeyIndexOEM[args.IsKeyDown]++;
                    matchedOEMChord = pair;
                    break;
                }
            }

            // check if key is used by hotkey chords
            foreach (KeyboardChord pair in ManagerFactory.hotkeysManager.GetHotkeys().SelectMany(hotkey => hotkey.keyChords))
            {
                List<KeyCode> chord = pair.chords[args.IsKeyDown];
                if (KeyIndexHotkey[args.IsKeyDown] >= chord.Count)
                    continue;

                KeyCode chordKey = chord[KeyIndexHotkey[args.IsKeyDown]];
                if (chordKey == hookKey)
                {
                    KeyUsed[args.IsKeyDown] = true;
                    KeyIndexHotkey[args.IsKeyDown]++;
                    hotkeyMatched = true;
                    break;
                }
            }

            // Detect broken chord sequences: we were mid-chord but current key didn't advance it
            bool chordBroken = false;
            if (matchedOEMChord is null && KeyIndexOEM[args.IsKeyDown] > 0)
            {
                KeyIndexOEM[args.IsKeyDown] = 0;
                chordBroken = true;
            }
            if (!hotkeyMatched && KeyIndexHotkey[args.IsKeyDown] > 0)
            {
                KeyIndexHotkey[args.IsKeyDown] = 0;
                chordBroken = true;
            }

            // Determine flush interval once after both loops so they never overwrite each other
            if (matchedOEMChord is not null || hotkeyMatched)
            {
                short flushInterval = TIME_FLUSH;
                if (matchedOEMChord is not null)
                    flushInterval = Math.Max(flushInterval, matchedOEMChord.flushInterval);
                if (hotkeyMatched)
                    flushInterval = Math.Max(flushInterval, TIME_FLUSH_HOTKEY);
                SetInterval(BufferFlushTimer, flushInterval);
            }
            else if (chordBroken)
            {
                // chord broke — flush buffered keys as fast as possible
                SetInterval(BufferFlushTimer, TIME_FLUSH);
            }

            // if key is used or previous key was, we need to maintain key(s) order
            if (KeyUsed[args.IsKeyDown] || KeyIndexOEM[args.IsKeyDown] > 0 || KeyIndexHotkey[args.IsKeyDown] > 0)
            {
                args.SuppressKeyPress = true;

                // add key to buffer
                BufferKeys[args.IsKeyDown].Add(args);

                // prepare list
                List<KeyCode> buffer_keys = GetChord(BufferKeys[args.IsKeyDown]);

                // check if we have matching OEM chords
                if (KeyIndexOEM[args.IsKeyDown] != 0)
                {
                    foreach (KeyboardChord? chord in GetKeyboardChords(!isInjected).Where(a => a.chords[args.IsKeyDown].Count == buffer_keys.Count))
                    {
                        // compare ordered enumerable
                        List<KeyCode> chord_keys = chord.GetChord(args.IsKeyDown);
                        if (chord_keys.Count == 0 || chord.silenced)
                        {
                            if (chord.silenced)
                                args.SuppressKeyPress = true;
                            else
                                continue;
                        }

                        bool existsCheck = chord_keys.All(x => buffer_keys.Any(y => x == y));
                        if (existsCheck)
                        {
                            // reset index
                            KeyIndexOEM[args.IsKeyDown] = 0;

                            if (!chord.passthrough || IsListening)
                                BufferKeys[args.IsKeyDown].Clear();

                            if (!chord.silenced)
                            {
                                // store successful hotkey
                                successkeyChords.Add(chord);

                                // calls current controller (if connected)
                                IController? controller = ControllerManager.GetTarget();
                                controller?.InjectState(chord.state, args.IsKeyDown, args.IsKeyUp);
                            }

                            return;
                        }
                    }
                }

                // check if we have matching hotkey chords
                if (KeyIndexHotkey[args.IsKeyDown] != 0)
                {
                    if (args.IsKeyDown)
                    {
                        foreach (var candidate in ManagerFactory.hotkeysManager.GetHotkeys()
                            .SelectMany(hotkey => hotkey.keyChords.Select(chord => (Hotkey: hotkey, Chord: chord)))
                            .Where(candidate => candidate.Chord.chords[args.IsKeyDown].Count == buffer_keys.Count))
                        {
                            KeyboardChord chord = candidate.Chord;

                            // compare ordered enumerable
                            List<KeyCode> chord_keys = chord.GetChord(args.IsKeyDown);
                            if (chord_keys.Count == 0)
                                continue;

                            bool existsCheck = chord_keys.All(x => buffer_keys.Any(y => x == y));
                            if (existsCheck)
                            {
                                // reset index
                                KeyIndexHotkey[args.IsKeyDown] = 0;

                                // store successful hotkey
                                successkeyChords.Add(chord);
                                candidate.Hotkey.ActiveKeyboardChord = chord.InputChord;

                                IController? controller = ControllerManager.GetTarget();
                                controller?.InjectState(chord.state, args.IsKeyDown, args.IsKeyUp);

                                return;
                            }
                        }
                    }
                }
            }
            else if (chordBroken && BufferKeys[args.IsKeyDown].Count > 0)
            {
                // Chord broke and buffer still has keys from the failed sequence —
                // suppress this key too so buffered keys replay in correct order
                args.SuppressKeyPress = true;
                BufferKeys[args.IsKeyDown].Add(args);
            }
        }
        else if (BufferKeys[true].Count != 0 && !BufferKeys[false].Any(key => key.KeyValue == args.KeyValue))
        {
            BufferKeys[false].Add(args);
        }

    Done:
        if (BufferKeys[true].Count > 0 || BufferKeys[false].Count > 0)
            BufferFlushTimer.Start();
    }

    private static IEnumerable<KeyboardChord> GetKeyboardChords(bool includeGeneric = true)
    {
        foreach (KeyboardChord chord in IDevice.GetCurrent().OEMChords)
            yield return chord;

        if (!includeGeneric || ControllerManager.GetTarget() is null)
            yield break;

        bool recordingInput = IsListening && currentChord.chordTarget == InputsChordTarget.Input;
        foreach (KeyboardChord chord in GenericKeyboardChords)
        {
            bool assigned = !IsListening && ManagerFactory.hotkeysManager.GetHotkeys().Any(hotkey => hotkey.inputsChords.Any(input => input.ButtonState.ContainsTrue(chord.state)));
            if (recordingInput || assigned)
                yield return chord;
        }
    }

    private static void ReleaseReplayedModifier(Keys key)
    {
        lock (KeyboardBufferLock)
        {
            if (ReplayedModifiersDown.Remove(key))
                ReplayKeyUp(key);
        }
    }

    private static void ReleaseReplayedModifiers()
    {
        lock (KeyboardBufferLock)
        {
            Keys[] modifiers = ReplayedModifiersDown.ToArray();
            ReplayedModifiersDown.Clear();

            foreach (Keys modifier in modifiers)
                ReplayKeyUp(modifier);
        }
    }

    private static void ReleaseKeyboardBuffer()
    {
        lock (KeyboardBufferLock)
        {
            // Send all key inputs (first downs, then ups)
            foreach (bool IsKeyDown in new[] { true, false })
            {
                if (BufferKeys[IsKeyDown].Count == 0)
                    continue;

                // reset indexes used for chord matching
                KeyIndexOEM[IsKeyDown] = 0;
                KeyIndexHotkey[IsKeyDown] = 0;

                List<KeyEventArgsExt> keys = BufferKeys[IsKeyDown]
                    .OrderBy(a => a.Timestamp)
                    .ToList();

                for (int i = 0; i < keys.Count; i++)
                {
                    KeyEventArgsExt args = keys[i];
                    switch (IsKeyDown)
                    {
                        case true:
                            if (IsModifierKey(args))
                                ReplayedModifiersDown.Add(args.KeyCode);

                            KeyboardSimulator.KeyDown(args, KeyboardReplayMarker);
                            break;

                        case false:
                            if (IsModifierKey(args))
                                ReplayedModifiersDown.Remove(args.KeyCode);

                            KeyboardSimulator.KeyUp(args, KeyboardReplayMarker);
                            break;
                    }
                }

                // clear buffer for this direction
                BufferKeys[IsKeyDown].Clear();
            }
        }
    }

    private static void ReplayKeyUp(Keys key)
    {
        KeyboardSimulator.KeyUp((VirtualKeyCode)key, KeyboardReplayMarker);
    }

    private static List<KeyCode> GetChord(List<KeyEventArgsExt> args)
    {
        if (args is null) return new List<KeyCode>();
        return args
            .Where(a => a is not null)
            .Select(a => (KeyCode)a.KeyValue)
            .OrderBy(key => key)
            .ToList();
    }

    public static void Start()
    {
        if (IsInitialized)
            return;

        ControllerManager.InputsUpdated += UpdateInputs;
        m_GlobalHook?.KeyDown += M_GlobalHook_KeyEvent;
        m_GlobalHook?.KeyUp += M_GlobalHook_KeyEvent;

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

        IsInitialized = true;
        Initialized?.Invoke();

        LogManager.LogInformation("{0} has started", "InputsManager");
    }

    public static void Stop(bool OS)
    {
        if (!IsInitialized)
            return;

        ControllerManager.InputsUpdated -= UpdateInputs;
        ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
        ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
        m_GlobalHook?.KeyDown -= M_GlobalHook_KeyEvent;
        m_GlobalHook?.KeyUp -= M_GlobalHook_KeyEvent;

        lock (KeyboardBufferLock)
        {
            BufferFlushTimer.Stop();
            BufferKeys[true].Clear();
            BufferKeys[false].Clear();
            ReleaseReplayedModifiers();
            PendingAltGrControlTimestamp = null;
            PendingAltGrControlKey = null;
            AltGrControlKey = null;
        }

        MsiFirmwareWorkaround.Enabled = false;

        if (OS)
            DisposeGlobalHook();

        IsInitialized = false;

        LogManager.LogInformation("{0} has stopped", "InputsManager");
    }

    private static void SettingsManager_Initialized() => QuerySettings();

    private static void QuerySettings()
    {
        ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;
        SettingsManager_SettingValueChanged(
            BLOCK_MSI_CLAW_WIN_G_HOTKEY_SETTING,
            ManagerFactory.settingsManager.GetBoolean(BLOCK_MSI_CLAW_WIN_G_HOTKEY_SETTING),
            false,
            false);
    }

    private static void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        if (name == BLOCK_MSI_CLAW_WIN_G_HOTKEY_SETTING)
            MsiFirmwareWorkaround.Enabled = Convert.ToBoolean(value) && IDevice.GetCurrent() is ClawA1M;
    }

    private static void InitGlobalHook()
    {
        if (m_GlobalHook is not null)
            return;

        m_GlobalHook = Hook.GlobalEvents();
    }

    private static void DisposeGlobalHook()
    {
        if (m_GlobalHook is null)
            return;

        m_GlobalHook.Dispose();
        m_GlobalHook = null;
    }

    private static void UpdateInputs(ControllerState controllerState, bool IsMapped)
    {
        // skip if inputs were remapped
        if (IsMapped)
            return;

        // prepare button state
        ButtonState.Overwrite(controllerState.ButtonState, buttonState);

        // remove mixed hotkey excluded buttons
        RemoveMixedHotkeyExcludedButtons(buttonState);

        // update previous state
        if (prevState.Equals(buttonState))
            return;
        ButtonState.Overwrite(buttonState, prevState);

        // half-press should be removed if full-press is also present
        RemoveHalfPressIfFullPress(ButtonFlags.L2Full, ButtonFlags.L2Soft);
        RemoveHalfPressIfFullPress(ButtonFlags.R2Full, ButtonFlags.R2Soft);
        RemoveHalfPressIfFullPress(ButtonFlags.LeftStickClick, ButtonFlags.LeftStickTouch);
        RemoveHalfPressIfFullPress(ButtonFlags.RightStickClick, ButtonFlags.RightStickTouch);
        RemoveHalfPressIfFullPress(ButtonFlags.LeftPadClick, ButtonFlags.LeftPadTouch);
        RemoveHalfPressIfFullPress(ButtonFlags.RightPadClick, ButtonFlags.RightPadTouch);

        // reset hold timer
        InputsChordHoldTimer.Stop();
        InputsChordHoldTimer.Start();

        // reset listener timer
        if (IsListening)
        {
            ListenerTimer.Stop();
            ListenerTimer.Start();
        }

        // IsKeyDown
        if (!buttonState.IsEmpty())
        {
            if (!successChord.ButtonState.IsEmpty())
            {
                if (!buttonState.Contains(successChord.ButtonState))
                {
                    IsKeyDown = false;
                    IsKeyUp = true;
                    currentChord.chordType = successChord.chordType;

                    goto Done;
                }
            }

            bufferChord.ButtonState.AddRange(buttonState);

            currentChord.chordType = InputsChordType.Click;

            IsKeyDown = true;
            IsKeyUp = false;
        }
        // IsKeyUp
        else if (IsKeyDown && !currentChord.ButtonState.Equals(buttonState))
        {
            IsKeyDown = false;
            IsKeyUp = true;

            if (!successChord.ButtonState.IsEmpty())
            {
                currentChord.chordType = successChord.chordType;
            }
        }

    Done:
        // Remove persistent inputs after merging so sensor-only chords can become mixed chords.
        RemoveMixedHotkeyExcludedButtons(bufferChord.ButtonState);
        ButtonState.Overwrite(bufferChord.ButtonState, currentChord.ButtonState);

        if (CheckForSequence(IsKeyDown, IsKeyUp))
        {
            successChord = new() { chordType = currentChord.chordType };
            ButtonState.Overwrite(currentChord.ButtonState, successChord.ButtonState);
        }

        if ((buttonState.IsEmpty() || !successChord.ButtonState.IsEmpty()) && IsKeyUp)
        {
            currentChord.ButtonState.Clear();
            bufferChord.ButtonState.Clear();
            successChord.ButtonState.Clear();
        }
    }

    private static void RemoveHalfPressIfFullPress(ButtonFlags fullPress, ButtonFlags halfPress)
    {
        if (currentChord.ButtonState[fullPress])
        {
            currentChord.ButtonState[halfPress] = false;
            bufferChord.ButtonState[halfPress] = false;
            buttonState[halfPress] = false;
        }
    }

    private static void RemoveMixedHotkeyExcludedButtons(ButtonState state)
    {
        IEnumerable<ButtonFlags> excludedButtons = ControllerManager.GetTarget()?.GetMixedHotkeyExcludedButtons() ?? [];
        // Keep filtering through release while the mixed chord is still buffered.
        if (!excludedButtons.Any() ||
            (!state.Buttons.Any(button => !excludedButtons.Contains(button)) &&
             !bufferChord.ButtonState.Buttons.Any(button => !excludedButtons.Contains(button))))
            return;

        foreach (ButtonFlags button in excludedButtons)
            state[button] = false;
    }

    private static bool IsModifierKey(Keys key)
    {
        switch (key)
        {
            case Keys.LControlKey:
            case Keys.RControlKey:
            case Keys.ControlKey:
            case Keys.LMenu:      // Left Alt
            case Keys.RMenu:      // Right Alt / AltGr
            case Keys.Menu:       // Generic Alt
            case Keys.LShiftKey:
            case Keys.RShiftKey:
            case Keys.ShiftKey:
                return true;

            default:
                return false;
        }
    }

    private static bool IsModifierKey(KeyEventArgsExt args)
    {
        return IsModifierKey(args.KeyCode);
    }

    private static ButtonFlags currentButtonFlags = ButtonFlags.None;
    public static ButtonFlags ListeningButtonFlags => currentButtonFlags;
    public static int ListeningChordIndex { get; private set; }
    public static void StartListening(ButtonFlags buttonFlags, InputsChordTarget chordTarget, int chordIndex = 0)
    {
        // force expiration on previous listener, if any
        if (IsListening)
            StopListening();

        // set flag
        IsListening = true;

        // set variable
        currentButtonFlags = buttonFlags;
        ListeningChordIndex = chordIndex;
        prevKeyEvent = new(Keys.None);

        // reset chords
        currentChord = new()
        {
            chordType = InputsChordType.Click,
            chordTarget = chordTarget,
        };
        successChord = new();
        bufferChord = new();

        // raise event
        StartedListening?.Invoke(buttonFlags, chordTarget);

        ListenerTimer.Start();
    }

    public static void StopListening()
    {
        // set flag
        IsListening = false;

        ListenerTimer.Stop();

        // the below logic is here to make sure every KeyDown has an equivalent KeyUp
        List<InputsKey> missingOutputs = [];

        foreach (InputsKey inputsKey in currentChord.KeyState.Where(k => k.IsKeyDown))
        {
            bool hasUp = currentChord.KeyState.Any(k => k.KeyValue == inputsKey.KeyValue && k.IsKeyUp);
            if (!hasUp)
            {
                missingOutputs.Add(new()
                {
                    KeyValue = inputsKey.KeyValue,
                    ScanCode = inputsKey.ScanCode,
                    IsExtendedKey = inputsKey.IsExtendedKey,
                    IsKeyDown = false,
                    IsKeyUp = true,
                    Timestamp = inputsKey.Timestamp,
                });
            }
        }

        // invert order to make sure key are released in right order
        missingOutputs.Reverse();
        foreach (InputsKey inputsKey in missingOutputs)
            currentChord.KeyState.Add(inputsKey);

        // check if we contain OEM buttons
        foreach (ButtonFlags buttonFlags in GetKeyboardChords().SelectMany(chord => chord.state.Buttons))
            if (currentChord.ButtonState.Buttons.Contains(buttonFlags))
                currentChord.KeyState.Clear();

        // remove hotkey chord
        currentChord.ButtonState[currentButtonFlags] = false;

        // raise event
        StoppedListening?.Invoke(currentButtonFlags, currentChord);

        // reset variable
        currentButtonFlags = ButtonFlags.None;
        prevKeyEvent = new(Keys.None);

        // reset chords
        currentChord = new();
        successChord = new();
        bufferChord = new();
    }

    private static void ExpiredListening()
    {
        StopListening();
    }
}