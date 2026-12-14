using System.Globalization;
using System.Text;
using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2PackageHarness.Meshes;

/// <summary>NumPrimitives (last u16) is the real triangle count; NumTriangles differs in a few meshes (observed in 10 of 6404).</summary>
public sealed record MeshSection(uint IsStrip, int FirstIndex, int MinIndex, int MaxIndex, int NumTriangles, int NumPrimitives);

/// <summary>
/// UT2004-style StaticMesh export (observed layout):
/// props | BBox(25) | Sphere(16) | sections ci{14 bytes} | BBox(25) | vertices ci{pos,normal 24B}
/// | 2 x color stream {u32 rev, ci n, 4n} | UV streams {u32 rev, ci n, n x {ci count, 8*count, u32 coordIndex, u32 1}}
/// | index buffer {ci n, u16 x n} | (remaining streams not parsed).
/// </summary>
public sealed class PtStaticMesh
{
    public string Name { get; init; } = "";
    public float[] BoundsMin = new float[3], BoundsMax = new float[3];
    public List<MeshSection> Sections { get; } = new();
    public float[] Positions = [], Normals = [], Uv0 = [];
    public int UvStreamCount;
    public ushort[] Indices = [];
    public List<string> MaterialNames { get; } = new();
    /// <summary>Raw object reference per section (negative = import, positive = export).</summary>
    public List<int> MaterialRefs { get; } = new();
    public int UnparsedBytes;

    public int VertexCount => Positions.Length / 3;

    public static PtStaticMesh Read(PtPackage pkg, PtExport e)
    {
        var r = new ByteReader(pkg.Data, e.Offset);
        int end = e.Offset + e.Size;
        var props = new Dictionary<string, string>();
        PtTexture.ReadPropertyBlock(pkg, r, end, props, out _);
        var m = new PtStaticMesh { Name = e.Name };

        if (props.TryGetValue("Materials", out var mh)) ParseMaterials(pkg, Convert.FromHexString(mh), m.MaterialNames, m.MaterialRefs);

        float F() => BitConverter.Int32BitsToSingle(r.I32());
        for (int i = 0; i < 3; i++) m.BoundsMin[i] = F();
        for (int i = 0; i < 3; i++) m.BoundsMax[i] = F();
        r.U8(); r.Position += 16;

        int ns = r.CompactIndex();
        if (ns < 0 || ns > 1024) throw new InvalidDataException($"Implausible section count {ns}.");
        for (int i = 0; i < ns; i++)
            m.Sections.Add(new MeshSection(r.U32(), r.U16(), r.U16(), r.U16(), r.U16(), r.U16()));
        r.Position += 25;

        int vc = r.CompactIndex();
        if (vc < 0 || (long)vc * 24 > end - r.Position) throw new InvalidDataException($"Implausible vertex count {vc}.");
        m.Positions = new float[vc * 3]; m.Normals = new float[vc * 3];
        for (int i = 0; i < vc; i++)
        {
            for (int k = 0; k < 3; k++) m.Positions[i * 3 + k] = F();
            for (int k = 0; k < 3; k++) m.Normals[i * 3 + k] = F();
        }

        for (int s = 0; s < 2; s++)
        {
            r.U32(); int c = r.CompactIndex();
            if (c < 0 || (long)c * 4 > end - r.Position) throw new InvalidDataException("Bad color stream.");
            r.Position += c * 4;
        }

        r.U32(); int nuv = r.CompactIndex();
        if (nuv < 0 || nuv > 8) throw new InvalidDataException($"Implausible UV stream count {nuv}.");
        m.UvStreamCount = nuv;
        for (int s = 0; s < nuv; s++)
        {
            int c = r.CompactIndex();
            if (c != vc) throw new InvalidDataException($"UV stream {s} has {c} entries, expected {vc}.");
            if (s == 0) { m.Uv0 = new float[c * 2]; for (int i = 0; i < c * 2; i++) m.Uv0[i] = F(); }
            else r.Position += c * 8;
            r.U32(); r.U32();
        }

        int ni = r.CompactIndex();
        if (ni < 0 || (long)ni * 2 > end - r.Position) throw new InvalidDataException($"Implausible index count {ni}.");
        m.Indices = new ushort[ni];
        for (int i = 0; i < ni; i++) m.Indices[i] = r.U16();
        m.UnparsedBytes = end - r.Position;

        // Consistency checks.
        foreach (var idx in m.Indices) if (idx >= vc) throw new InvalidDataException($"Index {idx} >= vertex count {vc}.");
        foreach (var s in m.Sections)
        {
            if (s.IsStrip != 0) continue;
            if (s.FirstIndex + (long)s.NumPrimitives * 3 > ni) throw new InvalidDataException($"Section {s} exceeds index buffer ({ni} indices, {vc} verts, {m.Sections.Count} sections).");
        }
        return m;
    }

    private static void ParseMaterials(PtPackage pkg, byte[] d, List<string> outNames, List<int> outRefs)
    {
        // Array of tag-streams: ci count, then per element: tags (EnableCollision bool, Material object ref) until None.
        var r = new ByteReader(d);
        int n = r.CompactIndex();
        for (int i = 0; i < n; i++)
        {
            string mat = ""; int matRef = 0;
            while (true)
            {
                string pn = pkg.Names[r.CompactIndex()];
                if (pn == "None") break;
                byte info = r.U8(); int type = info & 15, sc = (info >> 4) & 7;
                int size = (type != 3 || sc >= 5) ? sc switch { 0 => 1, 1 => 2, 2 => 4, 3 => 12, 4 => 16, 5 => r.U8(), 6 => r.U16(), _ => r.I32() } : 0;
                if (pn == "Material" && type == 5)
                {
                    int p0 = r.Position, o = r.CompactIndex(); matRef = o;
                    mat = o < 0 && -o - 1 < pkg.Imports.Length ? pkg.Imports[-o - 1].ObjectName
                        : o > 0 && o - 1 < pkg.Exports.Length ? pkg.Exports[o - 1].Name : "";
                    r.Position = p0 + size;
                }
                else r.Position += size;
            }
            outNames.Add(mat); outRefs.Add(matRef);
        }
    }

    /// <summary>Writes OBJ+MTL (no textures). Coordinates: UE (X fwd, Y right, Z up, left-handed) -> Y negated, winding flipped.</summary>
    public void WriteObj(string objPath, IReadOnlyList<string?>? textures = null)
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        string mtl = Path.ChangeExtension(objPath, ".mtl");
        sb.AppendLine($"mtllib {Path.GetFileName(mtl)}").AppendLine($"o {Name}");
        for (int i = 0; i < VertexCount; i++) sb.AppendLine(string.Create(ci, $"v {Positions[i*3]} {-Positions[i*3+1]} {Positions[i*3+2]}"));
        bool uv = Uv0.Length == VertexCount * 2;
        if (uv) for (int i = 0; i < VertexCount; i++) sb.AppendLine(string.Create(ci, $"vt {Uv0[i*2]} {1 - Uv0[i*2+1]}"));
        for (int i = 0; i < VertexCount; i++) sb.AppendLine(string.Create(ci, $"vn {Normals[i*3]} {-Normals[i*3+1]} {Normals[i*3+2]}"));
        string V(int i) { int k = i + 1; return uv ? $"{k}/{k}/{k}" : $"{k}//{k}"; }
        for (int si = 0; si < Sections.Count; si++)
        {
            var s = Sections[si];
            string mn = si < MaterialNames.Count && MaterialNames[si].Length > 0 ? MaterialNames[si] : $"section{si}";
            sb.AppendLine($"g {mn}").AppendLine($"usemtl {mn}");
            if (s.IsStrip != 0) continue;
            for (int t = 0; t < s.NumPrimitives; t++)
            {
                int b = s.FirstIndex + t * 3;
                sb.AppendLine($"f {V(Indices[b])} {V(Indices[b + 2])} {V(Indices[b + 1])}");
            }
        }
        File.WriteAllText(objPath, sb.ToString());
        var ms = new StringBuilder(); var written = new HashSet<string>();
        for (int si = 0; si < Sections.Count; si++)
        {
            string mn = si < MaterialNames.Count && MaterialNames[si].Length > 0 ? MaterialNames[si] : $"section{si}";
            if (!written.Add(mn)) continue;
            ms.AppendLine($"newmtl {mn}").AppendLine("Kd 0.8 0.8 0.8");
            if (textures != null && si < textures.Count && textures[si] != null) ms.AppendLine($"map_Kd {textures[si]}");
        }
        File.WriteAllText(mtl, ms.ToString());
    }
}
