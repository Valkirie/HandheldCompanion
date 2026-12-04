using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Utils;
using System.Collections.ObjectModel;
using System.Windows.Controls;
using System.Windows.Input;

namespace HandheldCompanion.ViewModels;

public class HotkeyChordViewModel : BaseViewModel
{
    private readonly HotkeyViewModel owner;
    private int index;
    private InputsChord Chord => owner.Hotkey.inputsChords[index];

    public ObservableCollection<GlyphIconInfo> TriggerChordParts { get; } = [];
    public string InputsChordType => EnumUtils.GetDescriptionFromEnumValue(Chord.chordType);
    public bool IsListening => owner.IsListening && InputsManager.ListeningChordIndex == index;
    public ICommand DefineCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand RemoveCommand { get; }

    public HotkeyChordViewModel(HotkeyViewModel owner, int index)
    {
        this.owner = owner;
        this.index = index;
        DefineCommand = new AsyncDelegateCommand(() => owner.DefineInputChord(Chord));
        ClearCommand = new DelegateCommand(() => owner.ClearInputChord(Chord));
        RemoveCommand = new DelegateCommand<Button>(button =>
        {
            if (owner.Hotkey.inputsChords.Length > 1)
                button?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            owner.ClearInputChord(Chord, remove: true);
        });
    }

    public void Refresh(int index)
    {
        this.index = index;
        TriggerChordParts.Clear();
        foreach (GlyphIconInfo part in HotkeyViewModel.BuildTriggerChordParts(ControllerManager.GetTargetOrDefault(), Chord))
            TriggerChordParts.Add(part);
        OnPropertyChanged(nameof(InputsChordType));
        OnPropertyChanged(nameof(IsListening));
    }
}