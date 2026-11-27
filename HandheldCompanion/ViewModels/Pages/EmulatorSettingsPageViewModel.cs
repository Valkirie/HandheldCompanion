using HandheldCompanion.Platforms;
using HandheldCompanion.Platforms.Discovery;
using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using HandheldCompanion.Views;
using HandheldCompanion.Views.Pages;
using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;

namespace HandheldCompanion.ViewModels;

public sealed class EmulatorSettingsFileViewModel : BaseViewModel
{
    public string Id { get; }
    public string Name { get; private set; }
    public bool CanDelete => EmulatorDefinitions.HasUserOverride(Id) || !EmulatorDefinitions.IsBundledDefinition(Id);

    public EmulatorSettingsFileViewModel(string id, string name)
    {
        Id = id;
        Name = name;
    }

    public void UpdateName(string name)
    {
        if (Name == name)
            return;

        Name = name;
        OnPropertyChanged(nameof(Name));
    }

    public void RefreshCanDelete() => OnPropertyChanged(nameof(CanDelete));

    public override string ToString() => Name;
}

public sealed class EmulatorInstallationViewModel : BaseViewModel
{
    private readonly Action<EmulatorInstallationViewModel> _changed;

    public string Id { get; }
    public string DefinitionId { get; }
    public string ExecutablePath { get; }
    public ObservableCollection<string> RomDirectories { get; } = [];
    public DelegateCommand AddRomDirectoryCommand { get; }
    public DelegateCommand<string> RemoveRomDirectoryCommand { get; }

    public EmulatorInstallationViewModel(EmulatorInstallationRegistration registration, Action<EmulatorInstallationViewModel> changed)
    {
        Id = registration.Id;
        DefinitionId = registration.DefinitionId;
        ExecutablePath = registration.ExecutablePath;
        _changed = changed;

        foreach (string directory in registration.RomDirectories)
            RomDirectories.Add(directory);

        RomDirectories.CollectionChanged += (_, _) => _changed(this);
        AddRomDirectoryCommand = new DelegateCommand(AddRomDirectory);
        RemoveRomDirectoryCommand = new DelegateCommand<string>(directory =>
        {
            if (directory is not null)
                RomDirectories.Remove(directory);
        });
    }

    public EmulatorInstallationRegistration ToModel() => new()
    {
        Id = Id,
        DefinitionId = DefinitionId,
        ExecutablePath = ExecutablePath,
        RomDirectories = RomDirectories.ToArray()
    };

    private void AddRomDirectory()
    {
        FileUtils.CommonFolderDialog(out string? path, RomDirectories.LastOrDefault());
        if (string.IsNullOrWhiteSpace(path))
            return;

        string normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (RomDirectories.Any(directory => string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), normalizedPath, StringComparison.OrdinalIgnoreCase)))
            return;

        RomDirectories.Add(normalizedPath);
    }
}

public sealed record EmulatorSettingsNotice(string Title, string Message, InfoBarSeverity Severity);

public sealed class StringListViewModel : BaseViewModel
{
    private string _text = string.Empty;
    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value);
    }

    public StringListViewModel() { }
    public StringListViewModel(IEnumerable<string> values) => Text = string.Join(Environment.NewLine, values);
    public string[] Values => Text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class ConfigLocationViewModel : BaseViewModel
{
    private ConfigRoot _root;
    private string _relativePath = string.Empty;
    public ConfigRoot Root { get => _root; set => SetProperty(ref _root, value); }
    public string RelativePath { get => _relativePath; set => SetProperty(ref _relativePath, value); }
    public StringListViewModel Files { get; } = new();
    public StringListViewModel ContentKeys { get; } = new();

    public ConfigLocation ToModel() => new() { Root = Root, RelativePath = RelativePath, Files = Files.Values, ContentKeys = ContentKeys.Values };
    public static ConfigLocationViewModel FromModel(ConfigLocation model) => new() { Root = model.Root, RelativePath = model.RelativePath, Files = { Text = string.Join(Environment.NewLine, model.Files) }, ContentKeys = { Text = string.Join(Environment.NewLine, model.ContentKeys) } };
}

public sealed class PortableLocationViewModel : BaseViewModel
{
    private string _marker = string.Empty;
    private string _configPath = string.Empty;
    public string Marker { get => _marker; set => SetProperty(ref _marker, value); }
    public string ConfigPath { get => _configPath; set => SetProperty(ref _configPath, value); }
    public StringListViewModel Files { get; } = new();
    public PortableLocation ToModel() => new() { Marker = Marker, ConfigPath = ConfigPath, Files = Files.Values };
    public static PortableLocationViewModel FromModel(PortableLocation model) => new() { Marker = model.Marker, ConfigPath = model.ConfigPath, Files = { Text = string.Join(Environment.NewLine, model.Files) } };
}

public sealed class RomMetadataViewModel : BaseViewModel
{
    private string _relativePath = string.Empty;
    private string _elementName = string.Empty;
    private bool _searchParentDirectories;
    public string RelativePath { get => _relativePath; set => SetProperty(ref _relativePath, value); }
    public string ElementName { get => _elementName; set => SetProperty(ref _elementName, value); }
    public StringListViewModel RelativePaths { get; } = new();
    public bool SearchParentDirectories { get => _searchParentDirectories; set => SetProperty(ref _searchParentDirectories, value); }
    public RomMetadataRule ToModel() => new() { RelativePath = RelativePath, ElementName = ElementName, RelativePaths = RelativePaths.Values, SearchParentDirectories = SearchParentDirectories };
    public static RomMetadataViewModel FromModel(RomMetadataRule model) => new() { RelativePath = model.RelativePath, ElementName = model.ElementName, RelativePaths = { Text = string.Join(Environment.NewLine, model.RelativePaths) }, SearchParentDirectories = model.SearchParentDirectories };
}

public sealed class EmulatorDefinitionViewModel : BaseViewModel
{
    private string _id = string.Empty;
    private string _name = string.Empty;
    private GamePlatform _platformType;
    private string _platformColor = "#666666";
    private string _platformGlyph = "\uF712";
    private string _platformFont = "Simple Icons Fit";
    private double _platformFontSize = 22;
    private string _argumentPrefix = string.Empty;
    private LaunchArgumentMode _launchArgumentMode;
    private string _argumentTemplate = "{rom}";
    private bool _directoryRoms;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public GamePlatform PlatformType { get => _platformType; set => SetProperty(ref _platformType, value); }
    public string PlatformColor { get => _platformColor; set => SetProperty(ref _platformColor, value); }
    public string PlatformGlyph
    {
        get => _platformGlyph;
        set
        {
            if (SetProperty(ref _platformGlyph, value))
                OnPropertyChanged(nameof(PlatformGlyphText));
        }
    }
    public string PlatformGlyphText
    {
        get
        {
            if (_platformGlyph.Length == 1 && char.IsControl(_platformGlyph[0]) == false && _platformGlyph[0] >= '\uE000')
                return $"\\u{(int)_platformGlyph[0]:X4}";

            return _platformGlyph;
        }
        set
        {
            if (value.StartsWith("\\u", StringComparison.OrdinalIgnoreCase) && value.Length == 6 &&
                int.TryParse(value[2..], System.Globalization.NumberStyles.HexNumber, null, out int codePoint))
            {
                PlatformGlyph = char.ConvertFromUtf32(codePoint);
            }
            else
            {
                PlatformGlyph = value;
            }
        }
    }
    public string PlatformFont { get => _platformFont; set => SetProperty(ref _platformFont, value); }
    public double PlatformFontSize { get => _platformFontSize; set => SetProperty(ref _platformFontSize, value); }
    public StringListViewModel Executables { get; } = new();
    public StringListViewModel ProductNames { get; } = new();
    public ObservableCollection<ConfigLocationViewModel> Configurations { get; } = [];
    public ObservableCollection<PortableLocationViewModel> PortableLocations { get; } = [];
    public StringListViewModel RomExtensions { get; } = new();
    public string ArgumentPrefix { get => _argumentPrefix; set => SetProperty(ref _argumentPrefix, value); }
    public LaunchArgumentMode LaunchArgumentMode { get => _launchArgumentMode; set => SetProperty(ref _launchArgumentMode, value); }
    public string ArgumentTemplate { get => _argumentTemplate; set => SetProperty(ref _argumentTemplate, value); }
    public bool DirectoryRoms { get => _directoryRoms; set => SetProperty(ref _directoryRoms, value); }
    public ObservableCollection<RomMetadataViewModel> RomMetadata { get; } = [];

    public EmulatorDefinition ToModel() => new()
    {
        Id = Id.Trim(),
        Name = Name.Trim(),
        PlatformType = PlatformType,
        PlatformColor = PlatformColor.Trim(),
        PlatformGlyph = PlatformGlyph,
        PlatformFont = PlatformFont,
        PlatformFontSize = PlatformFontSize,
        Executables = Executables.Values,
        ProductNames = ProductNames.Values,
        Configurations = Configurations.Select(x => x.ToModel()).ToArray(),
        PortableLocations = PortableLocations.Select(x => x.ToModel()).ToArray(),
        RomExtensions = RomExtensions.Values,
        ArgumentPrefix = ArgumentPrefix,
        LaunchArgumentMode = LaunchArgumentMode,
        ArgumentTemplate = ArgumentTemplate,
        RomMetadata = RomMetadata.FirstOrDefault()?.ToModel(),
        DirectoryRoms = DirectoryRoms
    };

    public static EmulatorDefinitionViewModel FromModel(EmulatorDefinition model)
    {
        var result = new EmulatorDefinitionViewModel { Id = model.Id, Name = model.Name, PlatformType = model.PlatformType, PlatformColor = model.PlatformColor, PlatformGlyph = model.PlatformGlyph, PlatformFont = model.PlatformFont, PlatformFontSize = model.PlatformFontSize, ArgumentPrefix = model.ArgumentPrefix, LaunchArgumentMode = model.LaunchArgumentMode, ArgumentTemplate = model.ArgumentTemplate, DirectoryRoms = model.DirectoryRoms };
        result.Executables.Text = string.Join(Environment.NewLine, model.Executables); result.ProductNames.Text = string.Join(Environment.NewLine, model.ProductNames); result.RomExtensions.Text = string.Join(Environment.NewLine, model.RomExtensions);
        foreach (ConfigLocation item in model.Configurations) result.Configurations.Add(ConfigLocationViewModel.FromModel(item));
        foreach (PortableLocation item in model.PortableLocations) result.PortableLocations.Add(PortableLocationViewModel.FromModel(item));
        if (model.RomMetadata is not null)
            result.RomMetadata.Add(RomMetadataViewModel.FromModel(model.RomMetadata));
        return result;
    }
}
/// <summary>
/// Provides the data and commands used to manage emulator definition files.
/// </summary>
/// <remarks>
/// The selected definition is exposed as editable view-model data. Changes to
/// the definition and its nested settings are persisted immediately, so the
/// page does not require a separate save operation.
/// </remarks>
public sealed class EmulatorSettingsPageViewModel : BaseViewModel
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly string _directory = EmulatorDefinitions.ConfigsDirectory;
    private EmulatorSettingsFileViewModel? _selectedFile;
    private EmulatorDefinitionViewModel? _definition;
    private string _statusText = string.Empty;
    private string _statusTitle = string.Empty;
    private InfoBarSeverity _statusSeverity = InfoBarSeverity.Informational;

    public ObservableCollection<EmulatorSettingsFileViewModel> Files { get; } = [];
    public Array PlatformTypes => Enum.GetValues<GamePlatform>().Where(EmulatorDefinitions.IsConcretePlatform).ToArray();
    public Array ConfigRoots => Enum.GetValues<ConfigRoot>();
    public Array LaunchArgumentModes => Enum.GetValues<LaunchArgumentMode>();
    public EmulatorDefinitionViewModel? Definition { get => _definition; private set => SetProperty(ref _definition, value); }
    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (SetProperty(ref _statusText, value))
                OnPropertyChanged(nameof(IsStatusInfoBarOpen));
        }
    }
    public string StatusTitle { get => _statusTitle; private set => SetProperty(ref _statusTitle, value); }
    public InfoBarSeverity StatusSeverity { get => _statusSeverity; private set => SetProperty(ref _statusSeverity, value); }
    public bool IsStatusInfoBarOpen => !string.IsNullOrWhiteSpace(StatusText);
    public ObservableCollection<EmulatorSettingsNotice> GuidanceNotices { get; } = [];
    public ObservableCollection<EmulatorInstallationViewModel> Installations { get; } = [];
    public bool CanScanSelectedEmulator => Definition is not null &&
        EmulatorDefinitions.IsConcretePlatform(Definition.PlatformType) &&
        Definition.LaunchArgumentMode != LaunchArgumentMode.Unsupported &&
        Installations.Any(installation =>
            File.Exists(installation.ExecutablePath) &&
            string.Equals(Path.GetExtension(installation.ExecutablePath), ".exe", StringComparison.OrdinalIgnoreCase) &&
            installation.RomDirectories.Any(Directory.Exists));
    public EmulatorSettingsFileViewModel? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (!SetProperty(ref _selectedFile, value))
                return;

            OnPropertyChanged(nameof(IsFileManagementEnabled));
            OnPropertyChanged(nameof(CanDeleteSelectedFile));
            OnPropertyChanged(nameof(CanScanSelectedEmulator));
            ClearStatus();
            ClearGuidance();
            if (value is not null)
            {
                LoadDefinition(value.Id);
                LoadInstallations(value.Id);
            }
            else
            {
                UnsubscribeDefinition();
                Definition = null;
                Installations.Clear();
                ClearStatus();
            }
        }
    }
    public bool IsFileManagementEnabled => SelectedFile is not null;
    public bool CanDeleteSelectedFile => SelectedFile?.CanDelete == true;
    public DelegateCommand NewCommand { get; }
    public DelegateCommand DeleteCommand { get; }
    public DelegateCommand SaveCommand { get; }
    public DelegateCommand AddConfigurationCommand { get; }
    public DelegateCommand<ConfigLocationViewModel> RemoveConfigurationCommand { get; }
    public DelegateCommand AddPortableLocationCommand { get; }
    public DelegateCommand<PortableLocationViewModel> RemovePortableLocationCommand { get; }
    public DelegateCommand AddRomMetadataCommand { get; }
    public DelegateCommand<RomMetadataViewModel> RemoveRomMetadataCommand { get; }
    public DelegateCommand AddInstallationCommand { get; }
    public DelegateCommand<EmulatorInstallationViewModel> RemoveInstallationCommand { get; }
    public DelegateCommand ScanEmulatorCommand { get; }

    /// <summary>
    /// Initializes the emulator settings view model and loads the available definitions.
    /// </summary>
    public EmulatorSettingsPageViewModel()
    {
        NewCommand = new DelegateCommand(NewFile);
        DeleteCommand = new DelegateCommand(DeleteFile);
        SaveCommand = new DelegateCommand(SaveFile);

        AddConfigurationCommand = new DelegateCommand(() => Definition?.Configurations.Add(new ConfigLocationViewModel()));
        RemoveConfigurationCommand = new DelegateCommand<ConfigLocationViewModel>(item => Definition?.Configurations.Remove(item));
        AddPortableLocationCommand = new DelegateCommand(() => Definition?.PortableLocations.Add(new PortableLocationViewModel()));
        RemovePortableLocationCommand = new DelegateCommand<PortableLocationViewModel>(item => Definition?.PortableLocations.Remove(item));
        AddRomMetadataCommand = new DelegateCommand(() => { if (Definition is not null && Definition.RomMetadata.Count == 0) Definition.RomMetadata.Add(new RomMetadataViewModel()); });
        RemoveRomMetadataCommand = new DelegateCommand<RomMetadataViewModel>(item => Definition?.RomMetadata.Remove(item));
        AddInstallationCommand = new DelegateCommand(AddInstallation);
        RemoveInstallationCommand = new DelegateCommand<EmulatorInstallationViewModel>(RemoveInstallation);
        ScanEmulatorCommand = new DelegateCommand(ScanSelectedEmulator);

        LoadFiles();
    }

    private void LoadFiles(string? selectedId = null)
    {
        Files.Clear();
        foreach (EmulatorDefinition definition in EmulatorDefinitions.All)
            Files.Add(new(definition.Id, definition.Name));

        SelectedFile = Files.FirstOrDefault(file => string.Equals(file.Id, selectedId, StringComparison.OrdinalIgnoreCase))
            ?? Files.FirstOrDefault();
    }

    private void LoadDefinition(string id)
    {
        EmulatorDefinition? definition = EmulatorDefinitions.All.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (definition is null)
            throw new InvalidOperationException($"Emulator definition '{id}' was not found after reload.");

        UnsubscribeDefinition();
        Definition = EmulatorDefinitionViewModel.FromModel(definition);
        SubscribeDefinition();
    }

    private void RefreshGuidance()
    {
        OnPropertyChanged(nameof(CanScanSelectedEmulator));
        if (SelectedFile is null || Definition is null)
        {
            ClearGuidance();
            return;
        }

        bool hasMissingSteps = false;
        if (string.IsNullOrWhiteSpace(Definition.Name))
        {
            GuidanceNotices.Add(new("Name required", "Enter a name before saving this definition.", InfoBarSeverity.Warning));
            hasMissingSteps = true;
        }
        if (!EmulatorDefinitions.IsConcretePlatform(Definition.PlatformType))
        {
            GuidanceNotices.Add(new("Platform required", "Choose an emulator platform before registering its profile.", InfoBarSeverity.Warning));
            hasMissingSteps = true;
        }

        if (Installations.Count == 0)
        {
            GuidanceNotices.Add(new("Installation required", "Add the emulator executable to create its parent profile.", InfoBarSeverity.Warning));
            hasMissingSteps = true;
        }
        else
        {
            EmulatorInstallationViewModel[] validInstallations = Installations
                .Where(installation => File.Exists(installation.ExecutablePath) &&
                    string.Equals(Path.GetExtension(installation.ExecutablePath), ".exe", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            int unavailableInstallations = Installations.Count - validInstallations.Length;
            if (unavailableInstallations > 0)
            {
                GuidanceNotices.Add(new("Executable unavailable", $"{unavailableInstallations} registered executable(s) are missing. Remove and add their current paths.", InfoBarSeverity.Warning));
                hasMissingSteps = true;
            }

            if (Definition.LaunchArgumentMode != LaunchArgumentMode.Unsupported && validInstallations.Length > 0)
            {
                int existingRomDirectories = validInstallations
                    .SelectMany(installation => installation.RomDirectories)
                    .Count(Directory.Exists);
                int configuredRomDirectories = validInstallations.Sum(installation => installation.RomDirectories.Count);
                if (existingRomDirectories == 0)
                {
                    GuidanceNotices.Add(new("ROM folder required", "Add a ROM folder or correct emulator settings before scanning the Library.", InfoBarSeverity.Warning));
                    hasMissingSteps = true;
                }
                else if (existingRomDirectories < configuredRomDirectories)
                {
                    GuidanceNotices.Add(new("ROM folder unavailable", $"{configuredRomDirectories - existingRomDirectories} configured ROM folder(s) are missing. Remove or update their paths.", InfoBarSeverity.Warning));
                    hasMissingSteps = true;
                }
            }
        }

        if (hasMissingSteps)
            return;

        int installationCount = Installations.Count;
        if (Definition.LaunchArgumentMode == LaunchArgumentMode.Unsupported)
        {
            GuidanceNotices.Add(new(
                "Installation ready",
                $"{installationCount} installation(s) registered. ROM scanning is unsupported for this definition.",
                InfoBarSeverity.Success));
            return;
        }

        int romDirectoryCount = Installations
            .SelectMany(installation => installation.RomDirectories)
            .Count(Directory.Exists);
        GuidanceNotices.Add(new(
            "Ready to scan",
            $"{installationCount} installation(s) and {romDirectoryCount} ROM folder(s) ready. Scan from the Library page.",
            InfoBarSeverity.Success));
    }

    private void ClearGuidance() => GuidanceNotices.Clear();

    private void SetStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusTitle = title;
        StatusSeverity = severity;
        StatusText = message;
    }

    private void ClearStatus() => SetStatus(string.Empty, string.Empty, InfoBarSeverity.Informational);

    private void ScanSelectedEmulator()
    {
        if (SelectedFile is null || Definition is null)
            return;

        if (!CanScanSelectedEmulator)
        {
            SetStatus("Emulator is not ready to scan", "Register a valid emulator executable and an existing ROM folder first.", InfoBarSeverity.Warning);
            return;
        }

        LibraryPage? libraryPage = MainWindow.libraryPage;
        if (libraryPage?.DataContext is not LibraryPageViewModel libraryViewModel)
        {
            SetStatus("Library unavailable", "The Library page is not available to scan this emulator.", InfoBarSeverity.Error);
            return;
        }

        string targetId = SelectedFile.Id;
        MainWindow.NavView_Navigate(libraryPage);
        libraryPage.Dispatcher.BeginInvoke(
            DispatcherPriority.ApplicationIdle,
            new Action(() => libraryViewModel.ScanLibraryCommand.Execute(targetId)));
    }

    private void SubscribeDefinition()
    {
        if (Definition is null)
            return;

        Definition.PropertyChanged += Definition_PropertyChanged;
        Definition.Executables.PropertyChanged += Definition_PropertyChanged;
        Definition.ProductNames.PropertyChanged += Definition_PropertyChanged;
        Definition.RomExtensions.PropertyChanged += Definition_PropertyChanged;
        SubscribeCollection(Definition.Configurations);
        SubscribeCollection(Definition.PortableLocations);
        SubscribeCollection(Definition.RomMetadata);
    }

    private void UnsubscribeDefinition()
    {
        if (Definition is null)
            return;

        Definition.PropertyChanged -= Definition_PropertyChanged;
        Definition.Executables.PropertyChanged -= Definition_PropertyChanged;
        Definition.ProductNames.PropertyChanged -= Definition_PropertyChanged;
        Definition.RomExtensions.PropertyChanged -= Definition_PropertyChanged;
        UnsubscribeCollection(Definition.Configurations);
        UnsubscribeCollection(Definition.PortableLocations);
        UnsubscribeCollection(Definition.RomMetadata);
    }

    private void SubscribeCollection<T>(ObservableCollection<T> collection) where T : BaseViewModel
    {
        collection.CollectionChanged += Collection_CollectionChanged;
        foreach (T item in collection)
            SubscribeItem(item);
    }

    private void UnsubscribeCollection<T>(ObservableCollection<T> collection) where T : BaseViewModel
    {
        collection.CollectionChanged -= Collection_CollectionChanged;
        foreach (T item in collection)
            UnsubscribeItem(item);
    }

    private void SubscribeItem(BaseViewModel item)
    {
        item.PropertyChanged += Definition_PropertyChanged;
        if (item is ConfigLocationViewModel config)
        {
            config.Files.PropertyChanged += Definition_PropertyChanged;
            config.ContentKeys.PropertyChanged += Definition_PropertyChanged;
        }
        else if (item is PortableLocationViewModel portable)
        {
            portable.Files.PropertyChanged += Definition_PropertyChanged;
        }
        else if (item is RomMetadataViewModel metadata)
        {
            metadata.RelativePaths.PropertyChanged += Definition_PropertyChanged;
        }
    }

    private void UnsubscribeItem(BaseViewModel item)
    {
        item.PropertyChanged -= Definition_PropertyChanged;
        if (item is ConfigLocationViewModel config)
        {
            config.Files.PropertyChanged -= Definition_PropertyChanged;
            config.ContentKeys.PropertyChanged -= Definition_PropertyChanged;
        }
        else if (item is PortableLocationViewModel portable)
        {
            portable.Files.PropertyChanged -= Definition_PropertyChanged;
        }
        else if (item is RomMetadataViewModel metadata)
        {
            metadata.RelativePaths.PropertyChanged -= Definition_PropertyChanged;
        }
    }

    private void Collection_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (BaseViewModel item in e.OldItems)
                UnsubscribeItem(item);

        if (e.NewItems is not null)
            foreach (BaseViewModel item in e.NewItems)
                SubscribeItem(item);

        SaveFile();
    }

    private void Definition_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(CanScanSelectedEmulator));
        SaveFile();
    }

    private void NewFile()
    {
        string id = "new-emulator";
        int suffix = 1;

        while (File.Exists(EmulatorDefinitions.GetUserDefinitionPath(id)) ||
            EmulatorDefinitions.All.Any(definition => string.Equals(definition.Id, id, StringComparison.OrdinalIgnoreCase)))
            id = $"new-emulator-{suffix++}";

        string filePath = EmulatorDefinitions.GetUserDefinitionPath(id);
        File.WriteAllText(filePath, JsonSerializer.Serialize(new EmulatorDefinition { Id = id, Name = "New Emulator", PlatformType = GamePlatform.Generic }, SerializerOptions));
        EmulatorDefinitions.Reload();
        LoadFiles(id);
    }

    private void SaveFile()
    {
        if (SelectedFile is null || Definition is null)
            return;

        try
        {
            EmulatorDefinition model = Definition.ToModel();
            if (!string.Equals(model.Id, SelectedFile.Id, StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("Definition ID cannot be changed", "Definition IDs are fixed to keep installations and scan targets linked.", InfoBarSeverity.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(model.Name))
            {
                SetStatus("Name required", "Enter a name before saving this definition.", InfoBarSeverity.Warning);
                RefreshGuidance();
                return;
            }

            if (!EmulatorDefinitions.IsConcretePlatform(model.PlatformType))
            {
                SetStatus("Platform required", "Choose one concrete emulator platform before saving.", InfoBarSeverity.Warning);
                RefreshGuidance();
                return;
            }

            string temporaryPath = EmulatorDefinitions.GetUserDefinitionPath(SelectedFile.Id) + ".tmp";
            string userPath = EmulatorDefinitions.GetUserDefinitionPath(SelectedFile.Id);
            Directory.CreateDirectory(_directory);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(model, SerializerOptions));
            File.Move(temporaryPath, userPath, true);

            EmulatorDefinitions.Reload();
            EnsureEmulatorProfiles(model);
            SelectedFile.UpdateName(model.Name);
            SelectedFile.RefreshCanDelete();
            OnPropertyChanged(nameof(CanDeleteSelectedFile));
            SetStatus("Definition saved", "Changes were saved to your user settings.", InfoBarSeverity.Success);
            RefreshGuidance();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogManager.LogError("Could not save: {0}", ex.Message);
            SetStatus("Could not save definition", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void DeleteFile()
    {
        if (SelectedFile is null || !SelectedFile.CanDelete)
            return;

        try
        {
            string id = SelectedFile.Id;
            string userPath = EmulatorDefinitions.GetUserDefinitionPath(id);
            bool isBundled = EmulatorDefinitions.IsBundledDefinition(id);

            if (File.Exists(userPath))
                File.Delete(userPath);

            EmulatorDefinitions.Reload();
            string? cleanupError = null;
            if (!isBundled)
            {
                try
                {
                    List<EmulatorInstallationRegistration> remainingInstallations = EmulatorInstallationRegistry.Load()
                        .Where(registration => !string.Equals(registration.DefinitionId, id, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    EmulatorInstallationRegistry.Save(remainingInstallations);
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    LogManager.LogError("Could not clean up emulator installations: {0}", ex.Message);
                    cleanupError = ex.Message;
                }
            }

            LoadFiles(id);
            if (cleanupError is not null)
                SetStatus("Definition removed; installations need cleanup", $"Definition removed, but installation registrations could not be cleaned up: {cleanupError}", InfoBarSeverity.Warning);
            else if (isBundled)
                SetStatus("Built-in definition restored", "The user override was removed.", InfoBarSeverity.Success);
            else
                SetStatus("Definition removed", "The custom definition and its installation registrations were removed.", InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogManager.LogError("Could not delete: {0}", ex.Message);
            SetStatus("Could not remove definition", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void LoadInstallations(string definitionId)
    {
        Installations.Clear();
        try
        {
            foreach (EmulatorInstallationRegistration registration in EmulatorInstallationRegistry.Load()
                .Where(registration => string.Equals(registration.DefinitionId, definitionId, StringComparison.OrdinalIgnoreCase)))
                Installations.Add(new(registration, SaveInstallationChanges));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LogManager.LogError("Could not load emulator installations: {0}", ex.Message);
            SetStatus("Could not load installations", ex.Message, InfoBarSeverity.Error);
            return;
        }

        RefreshGuidance();
    }

    private void AddInstallation()
    {
        if (SelectedFile is null)
            return;

        FileUtils.CommonFileDialog(out string? path, out _, out _);
        if (string.IsNullOrWhiteSpace(path))
            return;

        string normalizedPath = Path.GetFullPath(path);
        if (!File.Exists(normalizedPath) || !string.Equals(Path.GetExtension(normalizedPath), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Invalid emulator executable", "Select an existing emulator executable or a shortcut that resolves to one.", InfoBarSeverity.Warning);
            return;
        }

        if (Installations.Any(installation => string.Equals(installation.ExecutablePath, normalizedPath, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("Installation already registered", "That executable is already registered for this emulator.", InfoBarSeverity.Informational);
            return;
        }

        string[] romDirectories = [];
        string? detectionError = null;
        bool supportsRomLaunching = Definition?.LaunchArgumentMode != LaunchArgumentMode.Unsupported;
        if (Definition is not null && supportsRomLaunching)
        {
            try
            {
                romDirectories = EmulatorDiscoveryService.DiscoverRomDirectories(Definition.ToModel(), normalizedPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                LogManager.LogError("Could not detect emulator ROM folders: {0}", ex.Message);
                detectionError = ex.Message;
            }
        }

        EmulatorInstallationRegistration registration = new()
        {
            Id = Guid.NewGuid().ToString("N"),
            DefinitionId = SelectedFile.Id,
            ExecutablePath = normalizedPath,
            RomDirectories = romDirectories
        };
        EmulatorInstallationViewModel installationViewModel = new(registration, SaveInstallationChanges);
        Installations.Add(installationViewModel);
        if (!SaveInstallations(SelectedFile.Id))
        {
            Installations.Remove(installationViewModel);
            return;
        }

        if (Definition is not null)
            EnsureEmulatorProfiles(Definition.ToModel());

        RefreshGuidance();
        if (!supportsRomLaunching)
            SetStatus("Installation saved", "This definition does not support ROM launching, so ROM folders are not required.", InfoBarSeverity.Success);
        else if (detectionError is not null)
            SetStatus("ROM folder detection failed", $"The installation was saved, but its settings could not be read: {detectionError}", InfoBarSeverity.Warning);
        else
        {
            string detectionMessage = romDirectories.Length == 0
                ? "The installation was saved, but no ROM folders were found in its settings. Add a ROM folder if needed."
                : $"The installation was saved with {romDirectories.Length} ROM folder(s) detected from its settings.";
            SetStatus("Installation saved", detectionMessage, romDirectories.Length == 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
    }

    private void RemoveInstallation(EmulatorInstallationViewModel? installation)
    {
        if (installation is null || !Installations.Remove(installation))
            return;

        if (!SaveInstallations(installation.DefinitionId))
            Installations.Add(installation);
        else
            RefreshGuidance();
    }

    private void SaveInstallationChanges(EmulatorInstallationViewModel installation)
    {
        if (SaveInstallations(installation.DefinitionId))
            RefreshGuidance();
    }

    private bool SaveInstallations(string definitionId)
    {
        OnPropertyChanged(nameof(CanScanSelectedEmulator));
        try
        {
            List<EmulatorInstallationRegistration> registrations = EmulatorInstallationRegistry.Load()
                .Where(registration => !string.Equals(registration.DefinitionId, definitionId, StringComparison.OrdinalIgnoreCase))
                .ToList();
            registrations.AddRange(Installations
                .Where(installation => string.Equals(installation.DefinitionId, definitionId, StringComparison.OrdinalIgnoreCase))
                .Select(installation => installation.ToModel()));
            EmulatorInstallationRegistry.Save(registrations);
            SetStatus("Installations saved", "Installation and ROM folder changes were saved to your user settings.", InfoBarSeverity.Success);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            LogManager.LogError("Could not save emulator installations: {0}", ex.Message);
            SetStatus("Could not save installations", ex.Message, InfoBarSeverity.Error);
            return false;
        }
    }

    private void EnsureEmulatorProfiles(EmulatorDefinition definition)
    {
        if (!EmulatorDefinitions.IsConcretePlatform(definition.PlatformType))
            return;

        foreach (EmulatorInstallationViewModel installation in Installations)
        {
            string executablePath = installation.ExecutablePath;
            if (!File.Exists(executablePath) ||
                !string.Equals(Path.GetExtension(executablePath), ".exe", StringComparison.OrdinalIgnoreCase))
                continue;

            bool profileExists = ManagerFactory.profileManager.GetProfiles().Any(profile =>
                !profile.Default && !profile.IsSubProfile &&
                (EmulatorInstallationRegistry.PathsEqual(profile.Path, executablePath) ||
                    profile.Executables.Any(executable => EmulatorInstallationRegistry.PathsEqual(executable, executablePath))));
            if (profileExists)
                continue;

            Profile profile = new(executablePath)
            {
                Name = definition.Name,
                PlatformType = definition.PlatformType,
                LaunchString = executablePath,
                Executables = [executablePath]
            };
            ManagerFactory.profileManager.UpdateOrCreateProfile(profile, UpdateSource.Creation);
        }
    }

}
