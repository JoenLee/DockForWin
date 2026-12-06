using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using DockForWindows.Models;
using DockForWindows.Services;

internal static class ReleaseDefaultsChecks
{
    public static int Run()
    {
        string profile = Path.Combine(Path.GetTempPath(), "DockForWin-release-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
            using var resource = typeof(SettingsService).Assembly.GetManifestResourceStream("DockForWindows.Resources.ReleaseDefaults.json")!;
            var expected = JsonSerializer.Deserialize<DockSettings>(resource, options)!;
            expected.Normalize();
            var store = new SettingsService(profile);
            var actual = store.Load();
            void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
            Require(actual.Language == "en-US" && actual.InterfaceAccent == "#B65980", "Language/accent mismatch");
            Require(JsonSerializer.Serialize(actual.Appearance, options) == JsonSerializer.Serialize(expected.Appearance, options), "Dock appearance mismatch");
            Require(JsonSerializer.Serialize(actual.ControlCenter, options) == JsonSerializer.Serialize(expected.ControlCenter, options), "Control center styles/layout mismatch");
            Require(JsonSerializer.Serialize(actual.Launchpad, options) == JsonSerializer.Serialize(expected.Launchpad, options), "Launchpad style mismatch");
            Require(actual.RecentApps.Count == 0 && actual.LaunchpadGroups.Count == 0 && actual.Widgets is null && actual.MonitorDevice == "", "Personal data in fresh profile");
            Require(!actual.StartWithWindows && !actual.HideTaskbarApplications, "Machine integration enabled by default");
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
            Require(actual.Pins.Count >= 3 && actual.Pins.All(p => p.Target.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || p.Target is "shell:Downloads" or "shell:RecycleBinFolder"), "Non-system default pin");
            Require(actual.Pins.All(p => p.ManagedShortcut == "" && p.SourceShortcut == "" && p.IconLocation == ""), "Personal shortcut metadata");
            var preferences = actual.Copy();
            preferences.Pins.Clear();
            Require(JsonSerializer.Serialize(preferences, options) == JsonSerializer.Serialize(expected, options), "Complete preferences mismatch");
            actual.Language = "zh-CN";
            actual.InterfaceAccent = "#123456";
            actual.Pins.Clear();
            actual.Pins.Add(new PinnedItem { Name = "Existing user item", Target = "shell:Personal" });
            store.Save(actual);
            var loaded = store.Load();
            Require(loaded.Language == "zh-CN" && loaded.InterfaceAccent == "#123456" && loaded.Pins.Single().Target == "shell:Personal", "Existing profile overwritten by defaults");
            using var icon = typeof(SettingsService).Assembly.GetManifestResourceStream("DockForWindows.Assets.DockForWindows.ico")!;
            using var reader = new BinaryReader(icon);
            Require(reader.ReadUInt16() == 0 && reader.ReadUInt16() == 1 && reader.ReadUInt16() == 7, "Missing multi-resolution icon");
            icon.Position = 0;
            using var parsedIcon = new System.Drawing.Icon(icon, 256, 256);
            using var bitmap = parsedIcon.ToBitmap();
            Require(bitmap.GetPixel(0, 0).A == 0 && bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2).A == 255, "Icon corners are not transparent");
            Console.WriteLine("PASS release styles, language, portable system pins, privacy, existing profile preservation and 7 icon sizes");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("FAIL release defaults: " + ex); return 1; }
        finally { if (Directory.Exists(profile)) Directory.Delete(profile, true); }
    }
}
