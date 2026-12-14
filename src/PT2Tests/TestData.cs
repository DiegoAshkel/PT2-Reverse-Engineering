using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2Tests;

/// <summary>Game data lookup. Data-dependent tests are skipped when the PT2 data folder is absent (set PT2_DATA to override).</summary>
public static class TestData
{
    public static readonly string Root = PT2PackageHarness.GameLocation.FindDataDir() ?? "<PT2 Data folder not found>";
    public static bool Available => Directory.Exists(Root);
    static readonly Dictionary<string, PtPackage> Cache = new();

    public static string Find(string file) => Directory.EnumerateFiles(Root, file, SearchOption.AllDirectories).First();
    public static PtPackage Pkg(string name, string ext = "ptk")
    {
        lock (Cache) { if (!Cache.TryGetValue(name, out var p)) Cache[name] = p = PtPackage.Load(Find(name + "." + ext)); return p; }
    }
    public static PtPackage Race(string r) => Pkg("ukx_" + r);

    public static string Temp(string name) { var d = Path.Combine(Path.GetTempPath(), "PT2Tests", name); Directory.CreateDirectory(d); return d; }
    public static MaterialResolver Resolver(string name) => new(Root, Temp(name));
}

/// <summary>[Fact] that is skipped when the game data is not installed.</summary>
public sealed class DataFactAttribute : FactAttribute
{
    public DataFactAttribute() { if (!TestData.Available) Skip = "PT2 data folder not found (" + TestData.Root + ")"; }
}

/// <summary>[Theory] that is skipped when the game data is not installed.</summary>
public sealed class DataTheoryAttribute : TheoryAttribute
{
    public DataTheoryAttribute() { if (!TestData.Available) Skip = "PT2 data folder not found (" + TestData.Root + ")"; }
}
