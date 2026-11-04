#:property TargetFramework=net10.0-windows10.0.19041.0
#:property UseWPF=true
#:property PublishAot=false
#:property PublishTrimmed=false
#:property Platform=x64
#:property PlatformTarget=x64
#:project ../HandheldCompanion/HandheldCompanion.csproj

using HandheldCompanion;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

// Run from PowerShell at the repo root: dotnet run --file tests/ProfileFileNames.cs -p:Platform=x64 -p:SolutionDir="$PWD/"
internal static class ProfileFileNames
{
    [STAThread]
    private static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "HC-profile-names-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        App.SettingsPath = root;
        File.WriteAllText(Path.Combine(root, "check.json"), "{}");
        LogManager.Initialize(Path.Combine(root, "check"));
        ProfileManager manager = ManagerFactory.profileManager;
        manager.profileWatcher.EnableRaisingEvents = false;
        string directory = Path.Combine(root, "profiles");

        void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        Profile Add(string name, Guid parent = default)
        {
            Profile profile = new() { Name = name, IsSubProfile = parent != Guid.Empty, ParentGuid = parent };
            manager.profiles[profile.Guid] = profile;
            manager.SerializeProfile(profile);
            Check(File.Exists(Path.Combine(directory, profile.FileName)), "Profile was not saved: " + name);
            return profile;
        }

        string Read(Profile profile) => File.ReadAllText(Path.Combine(directory, profile.FileName));

        try
        {
            Profile first = Add("Game");
            string firstJson = Read(first);
            Profile second = Add("game");
            Check(second.Name == "game (2)", "Case-insensitive duplicate was not numbered.");
            Profile third = Add("Game");
            Check(third.Name == "Game (3)", "Existing numbered name was not skipped.");
            Check(Read(first) == firstJson, "Duplicate replaced the original file.");

            Add("Invalid:Name");
            Profile sanitized = Add("Invalid?Name");
            Check(sanitized.Name == "Invalid?Name (2)", "Sanitized filename collision was not numbered.");

            File.WriteAllText(Path.Combine(directory, "Unloaded.json"), "unloaded file");
            Profile unloaded = Add("Unloaded");
            Check(unloaded.Name == "Unloaded (2)", "Unregistered disk file was overwritten.");

            Profile child = Add("Variant", first.Guid);
            Profile sibling = Add("Variant", first.Guid);
            Check(sibling.Name == "Variant (2)", "Sibling collision was not numbered.");
            Profile anotherChild = Add("Variant", second.Guid);
            Check(anotherChild.Name == "Variant", "Different parents unnecessarily share a name namespace.");
            string oldChildFile = child.FileName;
            Add("Renamed - Variant");
            first.Name = "Renamed";
            manager.SetFavorite(child);
            Check(child.Name == "Variant (3)", "Favorite serialization bypassed child collision protection.");
            Check(!File.Exists(Path.Combine(directory, oldChildFile)), "Old child file remained after successful rename.");

            Profile reserved = Add("Reserved");
            reserved.Name = "Moved";
            Profile oldName = Add("Reserved");
            Check(oldName.Name == "Reserved (2)", "Persisted filename was not reserved during rename.");
            manager.SerializeProfile(reserved);
            Check(!File.Exists(Path.Combine(directory, "Reserved.json")), "Successful rename did not remove the old file.");

            string savedName = reserved.FileName;
            string savedJson = Read(reserved);
            reserved.Name = "Blocked";
            Directory.CreateDirectory(Path.Combine(directory, "Blocked.json"));
            manager.SerializeProfile(reserved);
            Check(reserved.FileName == savedName && Read(reserved) == savedJson, "Failed rename lost the previous file or filename.");
            Directory.Delete(Path.Combine(directory, "Blocked.json"));
            manager.SerializeProfile(reserved);
            Check(reserved.FileName == "Blocked.json", "Failed rename could not be retried.");

            Profile replacement = new() { Guid = second.Guid, Name = second.Name, FileName = second.FileName, Arguments = "replacement" };
            manager.profiles[replacement.Guid] = replacement;
            manager.SerializeProfile(replacement);
            manager.SerializeProfile(second);
            manager.UpdateOrCreateProfile(second, UpdateSource.LibraryUpdate);
            Check(ReferenceEquals(manager.profiles[replacement.Guid], replacement), "Stale artwork replaced the new instance.");
            Check(JObject.Parse(Read(replacement))["Arguments"]?.Value<string>() == "replacement", "Stale instance replaced the new file.");

            Parallel.For(0, 8, _ => Add("Concurrent"));
            Profile[] concurrent = manager.profiles.Values.Where(p => p.Name.StartsWith("Concurrent")).ToArray();
            Check(concurrent.Length == 8 && concurrent.Select(p => p.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 8,
                "Concurrent writers selected the same filename.");
            Check(!Directory.GetFiles(directory).Any(p => !p.EndsWith(".json", StringComparison.OrdinalIgnoreCase)), "Temporary save files leaked.");
            Console.WriteLine("Profile filename regression checks passed.");
        }
        finally
        {
            foreach (IManager item in ManagerFactory.Managers)
            {
                if (item is ProfileManager profiles)
                    profiles.profileWatcher.Dispose();
            }
            Directory.Delete(root, true);
        }
    }
}
