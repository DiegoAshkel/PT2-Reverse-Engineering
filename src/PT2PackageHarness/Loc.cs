using System.Globalization;
using System.Reflection;
using System.Resources;

namespace PT2PackageHarness;

/// <summary>
/// Minimal localization. Source strings are US English (en-US); other languages live in <c>Resources/Strings.&lt;culture&gt;.resx</c>
/// and are looked up with the English text as the key (a missing key falls back to the English text).
/// Language order: <c>--lang xx-YY</c> argument → env <c>PT2_LANG</c> → "Language" in settings.json → OS UI language → en-US.
/// </summary>
public static class Loc
{
    static readonly ResourceManager Rm = new("PT2PackageHarness.Resources.Strings", typeof(Loc).Assembly);
    static CultureInfo _ui = Detect();

    public static CultureInfo Culture => _ui;
    public static void SetLanguage(string name) { try { _ui = CultureInfo.GetCultureInfo(name); } catch (CultureNotFoundException) { } }

    /// <summary>Translates a US English string (returns it unchanged for en-US or when no translation exists).</summary>
    public static string T(string en)
    {
        if (_ui.TwoLetterISOLanguageName == "en") return en;
        try { return Rm.GetString(en, _ui) ?? en; } catch (MissingManifestResourceException) { return en; }
    }

    /// <summary>Translates a composite format string and formats it with the active culture.</summary>
    public static string F(string en, params object?[] args) => string.Format(_ui, T(en), args);

    static CultureInfo Detect()
    {
        var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "--lang");
        string? n = i >= 0 && i + 1 < a.Length ? a[i + 1] : Environment.GetEnvironmentVariable("PT2_LANG") ?? GameLocation.ReadSetting("Language");
        try { if (!string.IsNullOrWhiteSpace(n)) return CultureInfo.GetCultureInfo(n); } catch (CultureNotFoundException) { }
        var os = CultureInfo.CurrentUICulture;
        return os.TwoLetterISOLanguageName == "pt" ? CultureInfo.GetCultureInfo("pt-BR") : CultureInfo.GetCultureInfo("en-US");
    }
}
