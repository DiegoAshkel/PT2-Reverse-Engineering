using System.IO;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;


namespace PT2AssetsViewer;

/// <summary>Decoded UE2 particle emitter (SpriteEmitter) of an aging effect class in Priston2Effect.p.</summary>
public sealed class FxEmitter
{
    public string Kind = "";                 // SpriteEmitter / MeshEmitter ...
    public string? TexName, TexPkg, MeshName, MeshPkg;
    public float[] InitialDelay = [0, 0], RevolutionZ = [0, 0];
    public float[][] ColorMult = [[1, 1], [1, 1], [1, 1]];
    public int DrawStyle = 0, TexU = 1, TexV = 1, SubStart = -1, SubEnd = -1, CoordSystem = 1;
    public bool TwoSided, UseRevolution, Respawn = true;
    /// <summary>true when the draw style is additive-like (Regular/Translucent/Brighten); Darken/Modulated/AlphaBlend use normal alpha.</summary>
    public bool Additive => DrawStyle is 0 or 3 or 6;
    public int Max = 10;
    public float[][] StartSpinVec = [[0, 0], [0, 0], [0, 0]];
    public float[][] SizeVec = [[10, 10], [10, 10], [10, 10]];
    public float[] Life = [1, 1], Size = [10, 10], SpinsPerSec = [0, 0], StartSpin = [0, 0], SphereRadius = [0, 0];
    public float[][] Vel = [[0, 0], [0, 0], [0, 0]], LocRange = [[0, 0], [0, 0], [0, 0]];
    public float[] Offset = [0, 0, 0], Accel = [0, 0, 0];
    public float Opacity = 1, FadeInEnd = 0, FadeOutStart = 1;
    public bool FadeIn, FadeOut, UseColor, UseSize, Sphere, Spin;
    public int SizeRepeats = 1;
    public (float t, byte r, byte g, byte b)[] Colors = [];
    public (float t, float s)[] Sizes = [];

    public float ColorAt(float f, out float r, out float g, out float b)
    {
        r = g = b = 1; if (!UseColor || Colors.Length == 0) return 1;
        int i = 0; while (i + 1 < Colors.Length && Colors[i + 1].t <= f) i++;
        var a = Colors[i]; var c = Colors[Math.Min(i + 1, Colors.Length - 1)]; float span = c.t - a.t, k = span > 1e-6f ? Math.Clamp((f - a.t) / span, 0, 1) : 0;
        r = (a.r + (c.r - a.r) * k) / 255f; g = (a.g + (c.g - a.g) * k) / 255f; b = (a.b + (c.b - a.b) * k) / 255f; return 1;
    }

    public float SizeAt(float f)
    {
        if (!UseSize || Sizes.Length == 0) return 1;
        if (SizeRepeats > 1) f = (f * SizeRepeats) % 1f;
        int i = 0; while (i + 1 < Sizes.Length && Sizes[i + 1].t <= f) i++;
        var a = Sizes[i]; var c = Sizes[Math.Min(i + 1, Sizes.Length - 1)]; float span = c.t - a.t, k = span > 1e-6f ? Math.Clamp((f - a.t) / span, 0, 1) : 0;
        return a.s + (c.s - a.s) * k;
    }

    /// <summary>Opacity multiplier for relative age f (constant Opacity x fade in/out).</summary>
    public float AlphaAt(float f)
    {
        float a = Opacity;
        if (FadeIn && FadeInEnd > 1e-4f && f < FadeInEnd) a *= f / FadeInEnd;
        if (FadeOut && f > FadeOutStart) a *= Math.Clamp((1 - f) / Math.Max(1e-4f, 1 - FadeOutStart), 0, 1);
        return Math.Clamp(a, 0, 1);
    }
}

public static class AgingFx
{
    /// <summary>Weapon package type -> prefix of the effect class (<c>&lt;prefix&gt;Aging&lt;level&gt;a</c>), as built by PlayGame.GetAgingName.</summary>
    public static string? Prefix(string weaponPkg) => weaponPkg switch
    {
        "Bow" => "Bow", "Javelin" => "Javelin", "Spear" => "Spear", "Sword" => "Sword", "GSword" => "Gsword", "Hammer" => "Hammer",
        "Dagger" => "Dagger", "Claws" => "Claw", "Staff" => "Staff", "Wand" => "Wand", "Shield" => "Shield", _ => null,
    };

    public static readonly int[] Levels = Enumerable.Range(4, 16).ToArray();

    static float F(byte[] d, int o = 0) => BitConverter.ToSingle(d, o);

    static float[] Range(PtPackage pk, byte[] d)
    {
        float mn = 0, mx = 0;
        try { foreach (var t in TagStream.Read(pk, new ByteReader(d), d.Length)) if (t.Data.Length >= 4) { if (t.Name == "Min") mn = F(t.Data); else if (t.Name == "Max") mx = F(t.Data); } } catch { }
        return [mn, mx];
    }

    static float[][] RangeVec(PtPackage pk, byte[] d)
    {
        var r = new float[3][] { [0, 0], [0, 0], [0, 0] };
        try { foreach (var t in TagStream.Read(pk, new ByteReader(d), d.Length)) { int k = t.Name switch { "X" => 0, "Y" => 1, "Z" => 2, _ => -1 }; if (k >= 0) r[k] = Range(pk, t.Data); } } catch { }
        return r;
    }

    static float[] Vec(byte[] d) => d.Length >= 12 ? [F(d, 0), F(d, 4), F(d, 8)] : [0, 0, 0];

    static (string name, string? pkg) RefName(PtPackage pk, int r)
    {
        if (r < 0 && -r - 1 < pk.Imports.Length)
        {
            var im = pk.Imports[-r - 1]; string? p = null;
            int pr = im.Package, guard = 0; while (pr < 0 && -pr - 1 < pk.Imports.Length && guard++ < 8) { var pi = pk.Imports[-pr - 1]; p = pi.ObjectName; pr = pi.Package; }   // climb groups up to the top-level package
            return (im.ObjectName, p);
        }
        return r > 0 && r - 1 < pk.Exports.Length ? (pk.Exports[r - 1].Name, null) : ("", null);
    }

    /// <summary>Elements of an array-of-struct property: count, then one tag stream per element.</summary>
    static List<List<Tag>> StructArray(PtPackage pk, byte[] d)
    {
        var res = new List<List<Tag>>();
        try
        {
            var r = new ByteReader(d); int n = r.CompactIndex();
            for (int i = 0; i < n && r.Position < d.Length; i++) res.Add(TagStream.Read(pk, r, d.Length));
        }
        catch { }
        return res;
    }

    public static string? FindEffectPackage(string dataRoot)
    {
        string? bin = Directory.GetParent(dataRoot.TrimEnd('\\', '/'))?.FullName;
        foreach (var d in new[] { bin == null ? null : Path.Combine(bin, "Bin"), Path.Combine(dataRoot, "..", "Bin") })
            if (d != null && File.Exists(Path.Combine(d, "Priston2Effect.p"))) return Path.Combine(d, "Priston2Effect.p");
        return null;
    }

    /// <summary>Decodes the emitters of an effect class (outer = class). Null if the class does not exist.</summary>
    public static List<FxEmitter>? Load(PtPackage pk, string className)
    {
        var cls = pk.Exports.FirstOrDefault(x => x.ClassName == "Class" && x.Name.Equals(className, StringComparison.OrdinalIgnoreCase));
        if (cls == null) return null;
        var list = new List<FxEmitter>();
        foreach (var e in pk.Exports.Where(x => x.Package == cls.Index + 1 && x.ClassName.EndsWith("Emitter")))
        {
            var em = new FxEmitter { Kind = e.ClassName };
            try
            {
                foreach (var t in TagStream.Read(pk, new ByteReader(pk.Data, e.Offset), e.Offset + e.Size))
                {
                    switch (t.Name)
                    {
                        case "Texture" when t.Type == 5: (em.TexName, em.TexPkg) = RefName(pk, TagStream.Ref(t.Data)); break;
                        case "StaticMesh" when t.Type == 5: (em.MeshName, em.MeshPkg) = RefName(pk, TagStream.Ref(t.Data)); break;
                        case "InitialDelayRange": em.InitialDelay = Range(pk, t.Data); break;
                        case "RevolutionsPerSecondRange": em.RevolutionZ = RangeVec(pk, t.Data)[2]; break;
                        case "ColorMultiplierRange": em.ColorMult = RangeVec(pk, t.Data); break;
                        case "DrawStyle": em.DrawStyle = t.Data[0]; break;
                        case "RenderTwoSided": em.TwoSided = t.ArrayIndex == 1; break;
                        case "UseRevolution": em.UseRevolution = t.ArrayIndex == 1; break;
                        case "RespawnDeadParticles": em.Respawn = t.ArrayIndex == 1; break;
                        case "TextureUSubdivisions": em.TexU = Math.Max(1, BitConverter.ToInt32(t.Data)); break;
                        case "TextureVSubdivisions": em.TexV = Math.Max(1, BitConverter.ToInt32(t.Data)); break;
                        case "SubdivisionStart": em.SubStart = BitConverter.ToInt32(t.Data); break;
                        case "SubdivisionEnd": em.SubEnd = BitConverter.ToInt32(t.Data); break;
                        case "CoordinateSystem": em.CoordSystem = t.Data[0]; break;
                        case "MaxParticles": em.Max = BitConverter.ToInt32(t.Data); break;
                        case "LifetimeRange": em.Life = Range(pk, t.Data); break;
                        case "StartSizeRange": em.SizeVec = RangeVec(pk, t.Data); em.Size = em.SizeVec[0]; break;
                        case "SpinsPerSecondRange": em.SpinsPerSec = RangeVec(pk, t.Data)[0]; break;
                        case "StartSpinRange": em.StartSpinVec = RangeVec(pk, t.Data); em.StartSpin = em.StartSpinVec[0]; break;
                        case "SphereRadiusRange": em.SphereRadius = Range(pk, t.Data); break;
                        case "StartVelocityRange": em.Vel = RangeVec(pk, t.Data); break;
                        case "StartLocationRange": em.LocRange = RangeVec(pk, t.Data); break;
                        case "StartLocationOffset": em.Offset = Vec(t.Data); break;
                        case "Acceleration": em.Accel = Vec(t.Data); break;
                        case "Opacity": em.Opacity = F(t.Data); break;
                        case "FadeInEndTime": em.FadeInEnd = F(t.Data); break;
                        case "FadeOutStartTime": em.FadeOutStart = F(t.Data); break;
                        case "FadeIn": em.FadeIn = t.ArrayIndex == 1; break;
                        case "FadeOut": em.FadeOut = t.ArrayIndex == 1; break;
                        case "UseColorScale": em.UseColor = t.ArrayIndex == 1; break;
                        case "UseSizeScale": em.UseSize = t.ArrayIndex == 1; break;
                        case "SpinParticles": em.Spin = t.ArrayIndex == 1; break;
                        case "StartLocationShape": em.Sphere = t.Data.Length > 0 && t.Data[0] == 1; break;
                        case "SizeScaleRepeats": em.SizeRepeats = Math.Max(1, (int)Math.Round(F(t.Data))); break;
                        case "ColorScale":
                            em.Colors = StructArray(pk, t.Data).Select(el =>
                            {
                                float tm = 0; byte b = 255, g = 255, r = 255;
                                foreach (var x in el) { if (x.Name == "RelativeTime") tm = F(x.Data); else if (x.Name == "Color" && x.Data.Length >= 3) { b = x.Data[0]; g = x.Data[1]; r = x.Data[2]; } }   // UnrealScript Color = B,G,R,A
                                return (tm, r, g, b);
                            }).OrderBy(c => c.tm).ToArray();
                            break;
                        case "SizeScale":
                            em.Sizes = StructArray(pk, t.Data).Select(el =>
                            {
                                float tm = 0, sz = 1;
                                foreach (var x in el) { if (x.Name == "RelativeTime") tm = F(x.Data); else if (x.Name == "RelativeSize") sz = F(x.Data); }
                                return (tm, sz);
                            }).OrderBy(c => c.tm).ToArray();
                            break;
                    }
                }
            }
            catch { }
            list.Add(em);
        }
        return list;
    }
}

/// <summary>Static mesh of a MeshEmitter in UE space (xyz triplets, triangle indices; optional UVs and texture path relative to the resolver cache).</summary>
public sealed record FxMesh(float[] Pos, int[] Idx, float[]? Uv = null, string? Tex = null);

/// <summary>Non-WPF reader of the animated weapon-surface layer definition (see AgingSurface): the two TexPanner textures of EffectTextureA's agingweapon_X_combiner and their scroll (uv/second).</summary>
public static class AgingSurfaceInfo
{
    public static char? LetterFor(int level) => level is >= 4 and <= 6 ? 'A' : level is 7 or 8 ? 'B' : level is 9 or 10 ? 'C' : null;

    public static (string tex, double dx, double dy)[] Read(PtPackage fxTex, char letter)
    {
        var comb = fxTex.Exports.FirstOrDefault(x => x.ClassName == "Combiner" && x.Name.Equals($"agingweapon_{letter}_combiner", StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidDataException("combiner agingweapon_" + letter + " not found");
        var refs = new List<int>();
        foreach (var t in TagStream.Read(fxTex, new ByteReader(fxTex.Data, comb.Offset), comb.Offset + comb.Size)) if ((t.Name == "Material1" || t.Name == "Material2") && t.Type == 5) refs.Add(TagStream.Ref(t.Data));
        if (refs.Count < 2) throw new InvalidDataException("combiner sem dois materiais");
        var res = new (string, double, double)[2];
        for (int k = 0; k < 2; k++)
        {
            var pan = fxTex.Exports[refs[k] - 1]; double yaw = 0, rate = 0; string? texName = null;
            foreach (var t in TagStream.Read(fxTex, new ByteReader(fxTex.Data, pan.Offset), pan.Offset + pan.Size))
            {
                if (t.Name == "PanDirection" && t.Data.Length >= 12) yaw = BitConverter.ToInt32(t.Data, 4) / 65536.0 * Math.PI * 2;
                else if (t.Name == "PanRate" && t.Data.Length >= 4) rate = BitConverter.ToSingle(t.Data, 0);
                else if (t.Name == "Material" && t.Type == 5) { int r = TagStream.Ref(t.Data); if (r > 0) texName = fxTex.Exports[r - 1].Name; }
            }
            res[k] = (texName ?? throw new InvalidDataException("pan sem textura"), Math.Cos(yaw) * rate, Math.Sin(yaw) * rate);
        }
        return res;
    }
}
