// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Text.Json;
namespace ZPassage;
// Separate from profiles.json: older installers cannot erase these preferences.
public static class AppearancePreferences
{
    public static readonly string[] Modes = { "mica-alt", "mica", "acrylic", "solid" };
    private static string PathFor(ProfileStore store) => Path.Combine(store.Root, "appearance-v1.json");
    public static string Load(ProfileStore store)
    {
        try {
            var path = PathFor(store);
            if (!File.Exists(path) || new FileInfo(path).Length > 4096) return Modes[0];
            var mode = JsonSerializer.Deserialize<string>(File.ReadAllBytes(path));
            return Modes.Contains(mode) ? mode! : Modes[0];
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return Modes[0]; }
    }
    public static void Save(ProfileStore store, string mode)
    {
        if (!Modes.Contains(mode)) throw new InvalidDataException("Invalid background material.");
        ProfileStore.AtomicWrite(PathFor(store), JsonSerializer.SerializeToUtf8Bytes(mode));
    }
}
