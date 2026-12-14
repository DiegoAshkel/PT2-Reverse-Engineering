using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// Resolves object references (imports across packages) to a diffuse Texture and writes it as PNG.
/// Import chain: Package(root, file name) -> optional group Package(s) -> object. The root name maps to a .ptt file under the data root.
/// Material wrappers (Shader/Combiner/FinalBlend/Tex*/ColorModifier...) are followed through their object-reference properties.
/// </summary>
public sealed class MaterialResolver
{
    private static readonly string[] FollowOrder = ["Diffuse", "Material", "Material1", "Material2", "Opacity", "Specular", "SpecularityMask"];
    private readonly Dictionary<(string, int), int> _texAlpha = new(); // 0 none, 1 bMasked, 2 bAlphaTexture
    private float _fbCut; private bool _opac; private int _texKind;
    private readonly Dictionary<string, string> _pkgFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PtPackage?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, int), string?> _written = new();
    private readonly string _texDir;
    public string TexSubdir { get; }
    public int Resolved, Unresolved;
    public HashSet<string> Missing { get; } = new();

    public MaterialResolver(string dataRoot, string outDir, string texSubdir = "textures")
    {
        foreach (var f in Directory.EnumerateFiles(dataRoot, "*.ptt", SearchOption.AllDirectories))
            _pkgFiles.TryAdd(Path.GetFileNameWithoutExtension(f), f);
        TexSubdir = texSubdir;
        _texDir = Path.Combine(outDir, texSubdir);
        Directory.CreateDirectory(_texDir);
    }

    private PtPackage? Load(string root)
    {
        if (_cache.TryGetValue(root, out var p)) return p;
        if (_cache.Count > 6) _cache.Clear();   // packages are large (up to 45 MB); keep memory bounded
        try { p = _pkgFiles.TryGetValue(root, out var path) ? PtPackage.Load(path) : null; } catch { p = null; }
        _cache[root] = p;
        return p;
    }

    /// <summary>Returns PNG path relative to the output dir, or null.</summary>
    /// <summary>True if the last resolved material chain makes the diffuse alpha meaningful as opacity (texture flagged bMasked/bAlphaTexture, a FinalBlend, or a Shader with an Opacity input). A Shader with only Diffuse/Specular/SpecularityMask over an unflagged texture uses the alpha as specular mask, so it is opaque.</summary>
    public bool LastUsesAlpha => LastAlphaMode != "OPAQUE";
    /// <summary>glTF alpha mode of the last resolved chain: BLEND (texture bAlphaTexture: translucent), MASK (FinalBlend AlphaTest with its AlphaRef, Opacity input, or texture bMasked), else OPAQUE. A Shader over an unflagged texture uses alpha only as specular mask.</summary>
    public string LastAlphaMode { get; private set; } = "OPAQUE";
    public float LastAlphaCutoff { get; private set; } = 0.5f;
    /// <summary>PNG (relative) of the Shader SpecularityMask texture of the last chain when it differs from the diffuse (metal/gloss areas), else null.</summary>
    public string? LastSpecMask { get; private set; }
    private string? _spec, _env, _cube;
    /// <summary>PNG (relative) of the Shader Specular (TexEnvMap) texture of the last chain, else null.</summary>
    public string? LastEnvMap { get; private set; }

    public string? ResolveTexture(PtPackage ctx, int objectRef, string? fallbackName = null)
    {
        _fbCut = -1f; _opac = false; _texKind = 0; _spec = null; _env = null; _cube = null;
        var r = ResolveTextureCore(ctx, objectRef, fallbackName);
        LastSpecMask = _spec != null && _spec != r ? _spec : null; LastEnvMap = _env;
        if (_fbCut >= 0) { LastAlphaMode = "MASK"; LastAlphaCutoff = Math.Max(_fbCut, 1f / 255f); } // the FinalBlend decides the final output
        else if (_texKind == 2) { LastAlphaMode = "BLEND"; LastAlphaCutoff = 0.5f; }
        else if (_opac || _texKind == 1) { LastAlphaMode = "MASK"; LastAlphaCutoff = 0.5f; }
        else { LastAlphaMode = "OPAQUE"; LastAlphaCutoff = 0.5f; }
        return r;
    }

    private string? ResolveTextureCore(PtPackage ctx, int objectRef, string? fallbackName, string? ctxRoot = null)
    {
        var res = Follow(ctx, objectRef, 0, ctxRoot);
        if (res == null) { Unresolved++; return null; }
        var (pkg, exp, rootName) = res.Value;
        if (exp.ClassName == "Cubemap") { _cube = rootName + "/" + exp.Name; return null; }
        string rel = Path.Combine(TexSubdir, Sanitize(rootName + "__" + exp.Name) + ".png").Replace('\\', '/');
        var key = (rootName + "/" + exp.Name, exp.Index);
        if (_texAlpha.TryGetValue(key, out var ta)) _texKind = ta;
        if (_written.TryGetValue((rootName + "/" + exp.Name, exp.Index), out var done)) { Resolved++; return done; }
        string? result = null;
        try
        {
            var t = PtTexture.Read(pkg, exp);
            int kind = t.Properties.ContainsKey("bAlphaTexture") ? 2 : t.Properties.ContainsKey("bMasked") ? 1 : 0; // authoritative: textures whose alpha is opacity carry these flags
            _texAlpha[key] = kind; _texKind = kind;
            var m = t.Mips[0];
            var rgba = TexDecoder.ToRgba(t.Format, m.USize, m.VSize, m.Data, t.Palette);
            if (Environment.GetEnvironmentVariable("PT_DBG4") != null && rgba != null) { int lo = 0; for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] < 128) lo++; Console.Error.WriteLine($"TEX {exp.Name} fmt={t.Format} lowAlpha={(double)lo / (rgba.Length / 4):F2} props={string.Join(',', t.Properties.Keys.Where(k => k != "Palette"))}"); }
            if (rgba != null) { ImageWriters.WritePng(Path.Combine(_texDir, Path.GetFileName(rel)), m.USize, m.VSize, rgba); result = rel; }
        }
        catch { }
        _written[(rootName + "/" + exp.Name, exp.Index)] = result;
        if (result != null) Resolved++; else Unresolved++;
        return result;
    }

    /// <summary>Resolves a texture by package root file name (e.g. "utx_TFH") and export name, writing the PNG like ResolveTexture. Used for engine-injected skins.</summary>
    public string? ResolveNamed(string root, string texName)
    {
        LastAlphaMode = "OPAQUE"; LastAlphaCutoff = 0.5f;
        var pkg = Load(root); if (pkg == null) { Missing.Add(root); return null; }
        var exp = pkg.Exports.FirstOrDefault(x => x.ClassName == "Texture" && x.Name.Equals(texName, StringComparison.OrdinalIgnoreCase));
        if (exp == null) return null;
        string rel = Path.Combine(TexSubdir, Sanitize(root + "__" + exp.Name) + ".png").Replace('\\', '/');
        if (_written.TryGetValue((root + "/" + exp.Name, exp.Index), out var done)) return done;
        string? result = null;
        try
        {
            var t = PtTexture.Read(pkg, exp); var m = t.Mips[0];
            var rgba = TexDecoder.ToRgba(t.Format, m.USize, m.VSize, m.Data, t.Palette);
            if (rgba != null) { ImageWriters.WritePng(Path.Combine(_texDir, Path.GetFileName(rel)), m.USize, m.VSize, rgba); result = rel; }
        }
        catch { }
        _written[(root + "/" + exp.Name, exp.Index)] = result;
        return result;
    }

    /// <summary>Loads the Texture an object reference points to (through wrapper materials), without writing any file.</summary>
    public PtTexture? LoadTexture(PtPackage ctx, int objectRef)
    {
        var res = Follow(ctx, objectRef, 0);
        if (res == null) return null;
        try { return PtTexture.Read(res.Value.Item1, res.Value.Item2); } catch { return null; }
    }

    private (PtPackage, PtExport, string)? Follow(PtPackage ctx, int r, int depth, string? ctxRoot = null)
    {
        if (r == 0 || depth > 8) return null;
        PtPackage pkg; PtExport? exp; string root;
        if (r > 0)
        {
            if (r > ctx.Exports.Length) return null;
            pkg = ctx; exp = ctx.Exports[r - 1]; root = ctxRoot ?? "(local)";
        }
        else
        {
            int ii = -r - 1;
            if (ii >= ctx.Imports.Length) return null;
            // Walk to the root package of the import chain.
            string group = ""; int k = ii; string objName = ctx.Imports[ii].ObjectName; var imp = ctx.Imports[ii];
            var chain = new List<string>();
            while (ctx.Imports[k].Package != 0) { k = -ctx.Imports[k].Package - 1; if (k < 0 || k >= ctx.Imports.Length) return null; chain.Add(ctx.Imports[k].ObjectName); }
            root = ctx.Imports[k].ObjectName;
            group = chain.Count > 1 ? chain[0] : "";
            var groupPath = chain.Take(Math.Max(0, chain.Count - 1)).ToList();   // immediate group first, root package excluded
            var target = Load(root);
            if (target == null) { Missing.Add(root); return null; }
            pkg = target;
            // names compare case-insensitively: imports say "Tora" while the export is "tora" (UE names are case-insensitive)
            var cmp = StringComparison.OrdinalIgnoreCase;
            exp = (groupPath.Count > 1 ? pkg.Exports.FirstOrDefault(x => x.Name.Equals(objName, cmp) && x.ClassName == imp.ClassName && GroupPathMatches(pkg, x, groupPath)) : null)
                  ?? pkg.Exports.FirstOrDefault(x => x.Name.Equals(objName, cmp) && x.ClassName == imp.ClassName && (group == "" || GroupName(pkg, x).Equals(group, cmp)))
                  ?? pkg.Exports.FirstOrDefault(x => x.Name.Equals(objName, cmp) && x.ClassName == imp.ClassName)
                  ?? pkg.Exports.FirstOrDefault(x => x.Name.Equals(objName, cmp) && x.ClassName != "Package");
            if (exp == null) return null;
        }
        if (exp.ClassName == "Texture" || exp.ClassName == "Cubemap") return (pkg, exp, root);
        // Wrapper material: follow its object-reference properties.
        try
        {
            var rr = new ByteReader(pkg.Data, exp.Offset);
            var props = new Dictionary<string, string>();
            PtTexture.ReadPropertyBlock(pkg, rr, exp.Offset + exp.Size, props, out _);
            if (props.ContainsKey("Opacity")) _opac = true;
            if (exp.ClassName == "FinalBlend")
            {
                // FinalBlend: AlphaTest (bool, stored in the tag) + AlphaRef byte; default frame-buffer blend is overwrite, so alpha is only tested against AlphaRef
                float cut = 0f; // AlphaRef absent = default 0 (UE2 byte default): only fully transparent texels are rejected
                if (props.TryGetValue("AlphaRef", out var ar) && ar.Length >= 2) cut = Convert.ToInt32(ar[..2], 16) / 255f;
                if (props.ContainsKey("AlphaTest")) _fbCut = Math.Max(_fbCut, cut); else if (props.ContainsKey("FrameBufferBlending")) _opac = true; /* no AlphaTest and default FB_Overwrite: the texture alpha is not opacity (armor chains use it as combiner mask) */
            }
            if (Environment.GetEnvironmentVariable("PT_DBG2") != null) Console.Error.WriteLine($"    wrapper {exp.ClassName} {exp.Name}: " + string.Join(" ", props.Select(kv => kv.Key + "=" + kv.Value + RefDbg(pkg, kv.Value))));
            if (exp.ClassName == "Shader" && _spec == null && props.ContainsKey("Specular") && props.TryGetValue("SpecularityMask", out var smHex) && smHex.Length is >= 2 and <= 8)
            {
                int k0 = _texKind; bool o0 = _opac; float f0 = _fbCut;
                try { _spec = ResolveTextureCore(pkg, new ByteReader(Convert.FromHexString(smHex)).CompactIndex(), null, root); } catch { }
                if (props.TryGetValue("Specular", out var spHex) && spHex.Length is >= 2 and <= 8) try { _cube = null; _env = ResolveTextureCore(pkg, new ByteReader(Convert.FromHexString(spHex)).CompactIndex(), null, root); if (_env == null && _cube != null) _env = "cube:" + _cube; } catch { }
                _texKind = k0; _opac = o0; _fbCut = f0;
            }
            foreach (var n in FollowOrder)
                if (props.TryGetValue(n, out var hex) && hex.Length is >= 2 and <= 8)
                {
                    int next = new ByteReader(Convert.FromHexString(hex)).CompactIndex();
                    var res = Follow(pkg, next, depth + 1, root);
                    if (res != null) return res;
                }
        }
        catch { }
        return null;
    }

    private static string RefDbg(PtPackage pkg, string hex)
    {
        try { if (hex.Length is < 2 or > 8) return ""; int r = new ByteReader(Convert.FromHexString(hex)).CompactIndex(); if (r < 0 && -r - 1 < pkg.Imports.Length) return "(" + pkg.Imports[-r - 1].ClassName + ":" + pkg.Imports[-r - 1].ObjectName + ")"; if (r > 0 && r <= pkg.Exports.Length) return "(exp " + pkg.Exports[r - 1].ClassName + ":" + pkg.Exports[r - 1].Name + ")"; } catch { }
        return "";
    }

    /// <summary>True if the export's chain of enclosing groups equals the import's (immediate group first). Group names such as "MorionFemininoDisciple" repeat in every armor set, so the full path disambiguates.</summary>
    private static bool GroupPathMatches(PtPackage pkg, PtExport e, List<string> path)
    {
        int cur = e.Package;
        foreach (var g in path)
        {
            if (cur <= 0 || cur > pkg.Exports.Length) return false;
            var ge = pkg.Exports[cur - 1]; if (!ge.Name.Equals(g, StringComparison.OrdinalIgnoreCase)) return false; cur = ge.Package;
        }
        return true;
    }

    private static string GroupName(PtPackage pkg, PtExport e) =>
        e.Package > 0 && e.Package <= pkg.Exports.Length ? pkg.Exports[e.Package - 1].Name : "";

    private static string Sanitize(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
