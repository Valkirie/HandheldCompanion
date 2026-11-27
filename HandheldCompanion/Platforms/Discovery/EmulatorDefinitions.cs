using HandheldCompanion.Shared;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HandheldCompanion.Platforms.Discovery;

public static class EmulatorDefinitions
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly string BundledConfigsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "Emulators");
    public static string ConfigsDirectory { get; } = Path.Combine(App.SettingsPath, "emulators", "definitions");

    public static GamePlatform AllPlatforms => All
        .Where(definition => IsConcretePlatform(definition.PlatformType))
        .Aggregate(GamePlatform.Generic, (platform, definition) => platform | definition.PlatformType);

    public static bool IsConcretePlatform(GamePlatform platform)
    {
        long value = (long)platform;
        return Enum.IsDefined(typeof(GamePlatform), platform) && value > 0 &&
            (value & (value - 1)) == 0 && GamePlatform.Emulators.HasFlag(platform);
    }

    public static EmulatorDefinition[] All = Array.Empty<EmulatorDefinition>();
    private static HashSet<string> bundledIds = new(StringComparer.OrdinalIgnoreCase);
    public static event Action<EmulatorDefinition>? DefinitionAdded;
    public static event Action<EmulatorDefinition>? DefinitionRemoved;
    public static event Action<EmulatorDefinition>? DefinitionUpdated;

    static EmulatorDefinitions()
    {
        Reload();
    }

    public static void Reload()
    {
        EmulatorDefinition[] previous = All;
        All = LoadDefinitions();

        foreach (EmulatorDefinition definition in previous)
        {
            if (!All.Any(current => current.Id == definition.Id))
                DefinitionRemoved?.Invoke(definition);
        }

        foreach (EmulatorDefinition definition in All)
        {
            EmulatorDefinition? previousDefinition = previous.FirstOrDefault(current => current.Id == definition.Id);
            if (previousDefinition is null)
                DefinitionAdded?.Invoke(definition);
            else
                DefinitionUpdated?.Invoke(definition);
        }
    }

    public static string GetUserDefinitionPath(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id is "." or ".." || Path.GetFileName(id) != id)
            throw new ArgumentException("Definition ID must be a valid filename.", nameof(id));
        if (id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Definition ID contains invalid filename characters.", nameof(id));

        return Path.Combine(ConfigsDirectory, $"{id}.json");
    }

    public static bool IsBundledDefinition(string id) => bundledIds.Contains(id);

    public static bool HasUserOverride(string id) => File.Exists(GetUserDefinitionPath(id));

    private static EmulatorDefinition[] LoadDefinitions()
    {
        if (!Directory.Exists(BundledConfigsDirectory))
            throw new DirectoryNotFoundException($"Bundled emulator definitions were not found: {BundledConfigsDirectory}");

        Directory.CreateDirectory(ConfigsDirectory);
        Dictionary<string, EmulatorDefinition> definitions = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> bundled = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> userIds = new(StringComparer.OrdinalIgnoreCase);

        LoadDirectory(BundledConfigsDirectory, definitions, bundled, userIds, replaceExisting: false);
        LoadDirectory(ConfigsDirectory, definitions, bundled, userIds, replaceExisting: true);

        if (definitions.Count == 0)
            throw new InvalidOperationException($"No emulator definitions were found in: {BundledConfigsDirectory}");

        bundledIds = bundled;
        return definitions.Values.OrderBy(definition => definition.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void LoadDirectory(
        string directory,
        Dictionary<string, EmulatorDefinition> definitions,
        HashSet<string> bundled,
        HashSet<string> userIds,
        bool replaceExisting)
    {
        foreach (string filePath in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            EmulatorDefinition? definition = LoadDefinition(filePath);
            if (definition is null)
                continue;

            if (!replaceExisting && definitions.ContainsKey(definition.Id))
                throw new InvalidDataException($"Duplicate bundled emulator definition ID: {definition.Id}");

            if (replaceExisting && !string.Equals(
                Path.GetFullPath(filePath),
                Path.GetFullPath(GetUserDefinitionPath(definition.Id)),
                StringComparison.OrdinalIgnoreCase))
            {
                LogManager.LogError("User emulator definition file must be named after its ID: {0}", filePath);
                continue;
            }

            if (replaceExisting && !userIds.Add(definition.Id))
            {
                LogManager.LogError("Duplicate user emulator definition ID ignored: {0}", definition.Id);
                continue;
            }

            definitions[definition.Id] = definition;
            if (!replaceExisting)
                bundled.Add(definition.Id);
        }
    }

    private static EmulatorDefinition? LoadDefinition(string filePath)
    {
        try
        {
            string json = File.ReadAllText(filePath);
            EmulatorDefinition? definition = JsonSerializer.Deserialize<EmulatorDefinition>(json, SerializerOptions);
            if (definition is null || string.IsNullOrWhiteSpace(definition.Id) || string.IsNullOrWhiteSpace(definition.Name))
                throw new JsonException("The definition must contain non-empty Id and Name values.");

            _ = GetUserDefinitionPath(definition.Id);

            return definition;
        }
        catch (Exception ex)
        {
            LogManager.LogError("Failed to load emulator definition '{0}': {1}", filePath, ex.Message);
            return null;
        }
    }
}
