using HandheldCompanion.Commands;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using WindowsInput.Events;

namespace HandheldCompanion
{
    [Serializable]
    public class Hotkey : ICloneable, IDisposable
    {
        public ButtonFlags ButtonFlags { get; set; }

        private ICommands _command = new EmptyCommands();
        public ICommands command
        {
            get { return _command; }
            set
            {
                _command = value;
                this.Name = command.Name;
            }
        }

        private InputsChord[] _inputsChords = [new() { chordType = InputsChordType.Click }];
        public InputsChord[] inputsChords
        {
            get => _inputsChords;
            set
            {
                if (value is null || value.Length == 0 || value.Any(chord => chord is null))
                    throw new JsonSerializationException("A hotkey must contain at least one non-null input chord.");
                _inputsChords = value;
            }
        }

        // Device defaults and internal profile bindings still address the first chord.
        [JsonIgnore]
        public InputsChord inputsChord
        {
            get => inputsChords[0];
            set => inputsChords[0] = value;
        }

        [JsonProperty("inputsChord")]
        private InputsChord LegacyInputsChord
        {
            set => inputsChords = [value];
        }

        [JsonIgnore]
        public InputsChord? ActiveKeyboardChord { get; set; }

        public bool IsPinned { get; set; } = false;
        public int PinIndex { get; set; } = -1;
        public bool IsInternal { get; set; } = false;

        public string Name { get; set; } = string.Empty;
        public Version Version { get; set; } = new();

        [JsonIgnore]
        public string FileName { get; set; } = string.Empty;

        [JsonIgnore]
        public InputsChordType InputsChordType
        {
            get { return inputsChord.chordType; }
            set { inputsChord.chordType = value; }
        }

        private bool _disposed = false; // Prevent multiple disposals

        [JsonIgnore]
        public IEnumerable<KeyboardChord> keyChords
        {
            get
            {
                foreach (InputsChord chord in inputsChords)
                {
                    List<KeyCode> chordDown = chord.KeyState.Where(key => key.IsKeyDown).Select(key => (KeyCode)key.KeyValue).ToList();
                    if (chordDown.Count == 0)
                        continue;

                    List<KeyCode> chordUp = chord.KeyState.Where(key => key.IsKeyUp).Select(key => (KeyCode)key.KeyValue).ToList();
                    yield return new($"Hotkey_{(int)ButtonFlags}", chordDown, chordUp, false, ButtonFlags) { InputChord = chord };
                }
            }
        }

        public Hotkey()
        {
            this.ButtonFlags = ManagerFactory.hotkeysManager.GetAvailableButtonFlag();
            if (this.ButtonFlags == ButtonFlags.None)
                throw new InvalidOperationException("No available ButtonFlags.");
        }

        [JsonConstructor]
        public Hotkey(ButtonFlags buttonFlags)
        {
            this.ButtonFlags = buttonFlags;
        }

        ~Hotkey()
        {
            Dispose(false);
        }

        public override string ToString()
        {
            return Name;
        }

        public string GetFileName()
        {
            return $"{ButtonFlags}.json";
        }

        public void SetChordType(InputsChordType chordType)
        {
            this.inputsChord.chordType = chordType;
        }

        public void SetChordButton(ButtonFlags buttonFlags)
        {
            this.inputsChord.ButtonState[buttonFlags] = true;
        }

        public bool MatchesChord(InputsChord chord)
        {
            return inputsChords.Any(input => input.chordType == chord.chordType &&
                ((!input.ButtonState.IsEmpty() && input.ButtonState.Equals(chord.ButtonState)) ||
                 (chord.ButtonState[ButtonFlags] && ReferenceEquals(input, ActiveKeyboardChord))));
        }

        public object Clone()
        {
            Hotkey hotkey = new(ButtonFlags)
            {
                command = this.command.Clone() as ICommands ?? new EmptyCommands(),
                inputsChords = this.inputsChords.Select(chord => (InputsChord)chord.Clone()).ToArray(),
                IsPinned = this.IsPinned,
                IsInternal = this.IsInternal
            };

            return hotkey;
        }

        public void Execute(bool onKeyDown, bool onKeyUp, bool IsBackground)
        {
            bool Rumble = ManagerFactory.settingsManager.GetBoolean("HotkeyRumbleOnExecution");
            if (Rumble && !IsBackground && !IsInternal)
            {
                double strength = Math.Clamp(ManagerFactory.settingsManager.GetDouble("HotkeyRumbleStrength"), 0, 100) / 100d;
                byte motorStrength = (byte)(byte.MaxValue * strength);
                ControllerManager.GetTarget()?.Rumble(LargeMotor: motorStrength, SmallMotor: motorStrength);
            }

            command?.Execute(command.OnKeyDown && onKeyDown, command.OnKeyUp && onKeyUp, IsBackground);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;

            if (disposing)
            {
                // Free managed resources
                command?.Dispose();

                foreach (InputsChord chord in inputsChords)
                    chord.Dispose();
            }

            _disposed = true;
        }
    }
}