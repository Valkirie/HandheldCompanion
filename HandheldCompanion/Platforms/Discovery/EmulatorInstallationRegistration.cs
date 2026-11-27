using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HandheldCompanion.Platforms.Discovery;

public sealed class EmulatorInstallationRegistration
{
    public required string Id { get; init; }
    public required string DefinitionId { get; init; }
    public required string ExecutablePath { get; init; }
    public string[] RomDirectories { get; init; } = [];
}

public static class EmulatorInstallationRegistry
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private static string RegistryPath => Path.Combine(HandheldCompanion.App.SettingsPath, "emulators", "installations.json");

    public static bool PathsEqual(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
            return false;

        try
        {
            string firstFullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(first));
            string secondFullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(second));
            return string.Equals(firstFullPath, secondFullPath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static List<EmulatorInstallationRegistration> Load()
    {
        if (!File.Exists(RegistryPath))
            return [];

        List<EmulatorInstallationRegistration> registrations =
            JsonSerializer.Deserialize<List<EmulatorInstallationRegistration>>(File.ReadAllText(RegistryPath)) ?? [];
        List<EmulatorInstallationRegistration> normalizedRegistrations = new(registrations.Count);

        foreach (EmulatorInstallationRegistration? registration in registrations)
        {
            if (registration is null || string.IsNullOrWhiteSpace(registration.Id) ||
                string.IsNullOrWhiteSpace(registration.DefinitionId) ||
                string.IsNullOrWhiteSpace(registration.ExecutablePath) || registration.RomDirectories is null ||
                registration.RomDirectories.Any(string.IsNullOrWhiteSpace))
                throw new JsonException("Emulator installation registrations must include an ID, definition ID, executable path, and valid ROM folders.");

            try
            {
                normalizedRegistrations.Add(new EmulatorInstallationRegistration
                {
                    Id = registration.Id,
                    DefinitionId = registration.DefinitionId,
                    ExecutablePath = Path.GetFullPath(registration.ExecutablePath),
                    RomDirectories = registration.RomDirectories
                        .Select(directory => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray()
                });
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new JsonException("Emulator installation registrations contain an invalid path.", ex);
            }
        }

        if (registrations.Select(registration => registration.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != registrations.Count)
            throw new JsonException("Emulator installation registration IDs must be unique.");

        return normalizedRegistrations;
    }

    public static void Save(IEnumerable<EmulatorInstallationRegistration> registrations)
    {
        List<EmulatorInstallationRegistration> entries = registrations.ToList();
        if (entries.Any(registration => registration is null ||
            string.IsNullOrWhiteSpace(registration.Id) ||
            string.IsNullOrWhiteSpace(registration.DefinitionId) ||
            string.IsNullOrWhiteSpace(registration.ExecutablePath) || registration.RomDirectories is null ||
            registration.RomDirectories.Any(string.IsNullOrWhiteSpace)))
            throw new ArgumentException("Every emulator installation requires an ID, definition ID, and executable path.", nameof(registrations));

        if (entries.Select(registration => registration.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Count)
            throw new ArgumentException("Emulator installation registration IDs must be unique.", nameof(registrations));

        try
        {
            foreach (EmulatorInstallationRegistration registration in entries)
            {
                _ = Path.GetFullPath(registration.ExecutablePath);
                foreach (string romDirectory in registration.RomDirectories)
                    _ = Path.GetFullPath(romDirectory);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArgumentException("Emulator installation registrations contain an invalid path.", nameof(registrations), ex);
        }

        string directory = Path.GetDirectoryName(RegistryPath)!;
        Directory.CreateDirectory(directory);
        string temporaryPath = RegistryPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(entries, SerializerOptions));
        File.Move(temporaryPath, RegistryPath, true);
    }
}