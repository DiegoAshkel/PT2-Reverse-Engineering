using System.IO;
using PT2PackageHarness.Audio;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2AssetsViewer;

public static class Exporter
{
    public static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    public static string Texture(PtPackage pk, PtExport e, string dir)
    {
        Directory.CreateDirectory(dir);
        var t = PtTexture.Read(pk, e);
        var m = t.Mips[0];
        var rgba = TexDecoder.ToRgba(t.Format, m.USize, m.VSize, m.Data, t.Palette) ?? throw new InvalidDataException("formato sem decodificador: " + t.Format);
        string png = Path.Combine(dir, Safe(e.Name) + ".png");
        ImageWriters.WritePng(png, m.USize, m.VSize, rgba);
        try { ImageWriters.WriteDds(Path.Combine(dir, Safe(e.Name) + ".dds"), t); } catch { }
        return $"{t.Format} {m.USize}x{m.VSize} mips={t.Mips.Count}";
    }

    public static string StaticMesh(PtPackage pk, PtExport e, string dir, MaterialResolver? res)
    {
        Directory.CreateDirectory(dir);
        var m = PtStaticMesh.Read(pk, e);
        var tex = res == null ? null : m.MaterialRefs.Select(rf => rf == 0 ? null : res.ResolveTexture(pk, rf)).ToList();
        m.WriteObj(Path.Combine(dir, Safe(e.Name) + ".obj"), tex);
        return $"verts={m.VertexCount} tris={m.Indices.Length / 3}";
    }

    public static PtMeshAnimation? BestAnim(PtSkeletalMesh m, string meshName, IReadOnlyList<PtMeshAnimation> anims)
    {
        var names = m.Bones.Select(b => b.Name).ToHashSet();
        return anims.FirstOrDefault(a => a.Name.Equals("psa_" + meshName, StringComparison.OrdinalIgnoreCase))
               ?? anims.OrderByDescending(a => a.BoneNames.Count(names.Contains)).FirstOrDefault(a => a.BoneNames.Count(names.Contains) >= names.Count * 0.9);
    }

    public static List<PtMeshAnimation> ReadAnims(PtPackage pk)
    {
        var l = new List<PtMeshAnimation>();
        foreach (var e in pk.Exports.Where(x => x.ClassName == "MeshAnimation")) try { l.Add(PtMeshAnimation.Read(pk, e)); } catch { }
        return l;
    }

    public static (string?[] tex, bool[] blend, (string, float)[] alpha) ResolveMaterials(PtPackage pk, PtSkeletalMesh m, MaterialResolver res)
    {
        int n = m.MaterialRefs.Length;
        var tex = new string?[n]; var blend = new bool[n]; var alpha = new (string, float)[n];
        for (int i = 0; i < n; i++)
        {
            int r = m.MaterialRefs[i];
            tex[i] = r == 0 ? null : res.ResolveTexture(pk, r);
            blend[i] = r != 0 && res.LastUsesAlpha;
            alpha[i] = (res.LastAlphaMode, res.LastAlphaCutoff);
        }
        return (tex, blend, alpha);
    }

    public static string Skeletal(PtPackage pk, PtExport e, string dir, MaterialResolver? res, IReadOnlyList<PtMeshAnimation> anims, PtMeshAnimation? forced = null)
    {
        Directory.CreateDirectory(dir);
        var m = PtSkeletalMesh.Read(pk, e);
        if (m == null || m.Bones.Length == 0) throw new InvalidDataException("geometry or skeleton not found");
        var best = forced ?? BestAnim(m, e.Name, anims);
        string?[]? mt = null; bool[]? mb = null; (string, float)[]? ma = null;
        if (res != null && m.MaterialRefs.Length > 0) (mt, mb, ma) = ResolveMaterials(pk, m, res);
        string rep = GltfSkinExporter.Write(m, best, Path.Combine(dir, Safe(e.Name) + ".gltf"), mt, mb, ma);
        return rep + " anim=" + (best?.Name ?? "none");
    }

    public static string Sound(PtPackage pk, PtExport e, string dir)
    {
        Directory.CreateDirectory(dir);
        var s = PtSound.Read(pk, e);
        string ext = s.FileType.Trim('.').ToLowerInvariant(); if (ext.Length == 0) ext = "wav";
        File.WriteAllBytes(Path.Combine(dir, Safe(e.Name) + "." + ext), s.Data);
        return $"{s.FileType} {s.Data.Length} bytes";
    }
}
