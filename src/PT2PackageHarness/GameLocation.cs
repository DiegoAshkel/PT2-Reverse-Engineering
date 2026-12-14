using System.Text.Json;

namespace PT2PackageHarness;

/// <summary>
/// Finds the Priston Tale 2 install folder (the one containing <c>Data</c> and <c>Bin</c>) so nothing has to be hard-coded.
/// Lookup order: explicit path (command line / UI) → env <c>PT2_DATA</c> (Data folder) → env <c>PT2_GAME_DIR</c> (game folder)
/// → saved setting (<c>%APPDATA%\PT2ReverseEngineering\settings.json</c>) → Windows registry written by the game installer
/// → common install locations. The first candidate whose <c>Data</c> folder exists wins.
/// </summary>
public static class GameLocation
{
    const string RegistryKey = @"SOFTWARE\WOW6432Node\Yedang Online\PristonTale2";
    static readonly string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PT2ReverseEngineering", "settings.json");

    /// <summary>Accepts either the game folder or its Data folder and returns the game folder.</summary>
    public static string Normalize(string path)
    {
        path = Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\', '/');
        if (!Directory.Exists(Path.Combine(path, "Data")) && string.Equals(Path.GetFileName(path), "Data", StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(path)!;
        return path;
    }

    public static string DataDir(string gameDir) => Path.Combine(gameDir, "Data");
    public static string BinDir(string gameDir) => Path.Combine(gameDir, "Bin");

    /// <summary>Returns the game folder, or null if none of the sources points to an existing Data folder.</summary>
    public static string? FindGameDir(string? explicitPath = null)
    {
        foreach (var c in Candidates(explicitPath))
        {
            try { var g = Normalize(c); if (Directory.Exists(DataDir(g))) return g; } catch { }
        }
        return null;
    }

    /// <summary>Returns the Data folder (what the viewers/tests browse), or null if the game was not found.</summary>
    public static string? FindDataDir(string? explicitPath = null) => FindGameDir(explicitPath) is { } g ? DataDir(g) : null;

    /// <summary>Remembers the game folder (or Data folder) for the next run of any project.</summary>
    public static void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            var all = ReadAll(); all["GameDir"] = Normalize(path);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* settings are best-effort */ }
    }

    static IEnumerable<string> Candidates(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath)) yield return explicitPath;
        if (Environment.GetEnvironmentVariable("PT2_DATA") is { Length: > 0 } d) yield return d;
        if (Environment.GetEnvironmentVariable("PT2_GAME_DIR") is { Length: > 0 } g) yield return g;
        if (ReadSaved() is { } s) yield return s;
        if (ReadRegistry() is { } r) yield return r;
        foreach (var drive in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed).Select(x => x.Name))
        {
            yield return Path.Combine(drive, "Games", "PT2");
            yield return Path.Combine(drive, "PT2");
            yield return Path.Combine(drive, "Program Files (x86)", "PristonTale2");
            yield return Path.Combine(drive, "Program Files (x86)", "Yedang Online", "PristonTale2");
        }
    }

    /// <summary>Reads a value from the shared settings file (keys: GameDir, Language).</summary>
    public static string? ReadSetting(string key) => ReadAll().GetValueOrDefault(key);

    static string? ReadSaved() => ReadSetting("GameDir");

    static Dictionary<string, string> ReadAll()
    {
        try { return File.Exists(SettingsPath) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SettingsPath)) ?? new() : new(); }
        catch { return new(); }
    }

    static string? ReadRegistry()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(RegistryKey);
            return k?.GetValue("Directory") as string;
        }
        catch { return null; }
    }
}
