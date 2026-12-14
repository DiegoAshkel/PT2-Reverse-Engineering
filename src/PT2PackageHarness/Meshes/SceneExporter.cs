using System.Globalization;
using System.Text;
using PT2PackageHarness.Package;

namespace PT2PackageHarness.Meshes;

/// <summary>Exports all StaticMeshActors of a .ptm as one textured OBJ (instances transformed), plus placements.csv.</summary>
public sealed class SceneExporter
{
    private readonly string _dataRoot, _outDir;
    private readonly Dictionary<string, string> _pts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PtPackage?> _ptsCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly MaterialResolver _mats;

    public int Actors, Placed, SkippedNoMesh, SkippedCollision, SkippedLimit, Failed;
    public long Vertices, Triangles;
    public HashSet<string> MissingMeshPackages { get; } = new();

    public SceneExporter(string dataRoot, string outDir)
    {
        _dataRoot = dataRoot; _outDir = outDir;
        foreach (var f in Directory.EnumerateFiles(dataRoot, "*.pts", SearchOption.AllDirectories)) _pts.TryAdd(Path.GetFileNameWithoutExtension(f), f);
        _mats = new MaterialResolver(dataRoot, outDir);
        Directory.CreateDirectory(outDir);
    }

    private sealed class MeshEntry { public PtStaticMesh Mesh = null!; public string?[] Tex = []; public int VtBase = -1; public bool Collision; }

    public void Export(string ptmPath, string name, int maxActors = int.MaxValue, bool includeCollision = false)
    {
        var map = PtPackage.Load(ptmPath);
        var meshes = new Dictionary<string, MeshEntry?>();
        var ci = CultureInfo.InvariantCulture;
        using var obj = new StreamWriter(Path.Combine(_outDir, name + ".obj"), false, new UTF8Encoding(false));
        using var csv = new StreamWriter(Path.Combine(_outDir, name + "_placements.csv"), false, new UTF8Encoding(false));
        csv.WriteLine("actor,mesh,x,y,z,pitch,yaw,roll,sx,sy,sz,drawscale");
        obj.WriteLine($"mtllib {name}.mtl");
        var usedMats = new Dictionary<string, string?>();
        int vBase = 0, vtCount = 0;
        Span<float> o = stackalloc float[3];

        foreach (var e in map.Exports.Where(x => x.ClassName == "StaticMeshActor"))
        {
            Actors++;
            if (Placed >= maxActors) { SkippedLimit++; continue; }
            try
            {
                var a = PtActor.Read(map, e);
                if (a.MeshRef >= 0 || -a.MeshRef - 1 >= map.Imports.Length) { SkippedNoMesh++; continue; }
                string key = a.MeshRef.ToString(ci);
                if (!meshes.TryGetValue(key, out var me)) { me = LoadMesh(map, a.MeshRef); meshes[key] = me; }
                if (me == null) { SkippedNoMesh++; continue; }
                if (me.Collision && !includeCollision) { SkippedCollision++; continue; }

                var m = me.Mesh;
                if (me.VtBase < 0 && m.Uv0.Length == m.VertexCount * 2)
                {
                    me.VtBase = vtCount;
                    for (int i = 0; i < m.VertexCount; i++) obj.WriteLine(string.Create(ci, $"vt {m.Uv0[i * 2]} {1 - m.Uv0[i * 2 + 1]}"));
                    vtCount += m.VertexCount;
                }
                obj.WriteLine($"o {e.Name}_{m.Name}");
                for (int i = 0; i < m.VertexCount; i++)
                {
                    a.Transform(m.Positions.AsSpan(i * 3, 3), o);
                    obj.WriteLine(string.Create(ci, $"v {o[0]} {-o[1]} {o[2]}"));
                }
                for (int si = 0; si < m.Sections.Count; si++)
                {
                    var s = m.Sections[si];
                    if (s.IsStrip != 0) continue;
                    string? tex = si < me.Tex.Length ? me.Tex[si] : null;
                    string mn = tex == null ? "untextured" : Path.GetFileNameWithoutExtension(tex);
                    usedMats[mn] = tex;
                    obj.WriteLine($"usemtl {mn}");
                    for (int t = 0; t < s.NumPrimitives; t++)
                    {
                        int b = s.FirstIndex + t * 3;
                        string V(int idx) => me.VtBase >= 0 ? $"{vBase + idx + 1}/{me.VtBase + idx + 1}" : $"{vBase + idx + 1}";
                        obj.WriteLine($"f {V(m.Indices[b])} {V(m.Indices[b + 2])} {V(m.Indices[b + 1])}");
                        Triangles++;
                    }
                }
                vBase += m.VertexCount; Vertices += m.VertexCount; Placed++;
                csv.WriteLine(string.Create(ci, $"{e.Name},{m.Name},{a.Location[0]},{a.Location[1]},{a.Location[2]},{a.Rotation[0]},{a.Rotation[1]},{a.Rotation[2]},{a.Scale3D[0]},{a.Scale3D[1]},{a.Scale3D[2]},{a.DrawScale}"));
            }
            catch (Exception ex) { Failed++; if (Failed <= 5) Console.WriteLine($"  actor {e.Name}: {ex.Message}"); }
        }

        var sb = new StringBuilder();
        foreach (var (mn, tex) in usedMats) { sb.AppendLine($"newmtl {mn}").AppendLine("Kd 0.8 0.8 0.8"); if (tex != null) sb.AppendLine($"map_Kd {tex}"); }
        File.WriteAllText(Path.Combine(_outDir, name + ".mtl"), sb.ToString());
    }

    public string ExportTerrain(string ptmPath, string name, int bake)
    {
        var map = PtPackage.Load(ptmPath);
        var info = map.Exports.FirstOrDefault(x => x.ClassName == "TerrainInfo");
        if (info == null) return "no TerrainInfo in this map";
        return TerrainExporter.Export(map, info, _mats, _outDir, name, bake);
    }

    public string ExportBsp(string ptmPath, string name)
    {
        var map = PtPackage.Load(ptmPath);
        var model = map.Exports.Where(x => x.ClassName == "Model").OrderByDescending(x => x.Size).FirstOrDefault();
        return model == null ? "no Model in this map" : BspExporter.Export(map, model, _mats, _outDir, name);
    }

    private MeshEntry? LoadMesh(PtPackage map, int meshRef)
    {
        int k = -meshRef - 1;
        string objName = map.Imports[k].ObjectName, group = "";
        var chain = new List<string>();
        while (map.Imports[k].Package != 0) { k = -map.Imports[k].Package - 1; if (k < 0 || k >= map.Imports.Length) return null; chain.Add(map.Imports[k].ObjectName); }
        string root = map.Imports[k].ObjectName;
        if (chain.Count > 1) group = chain[0];
        if (!_ptsCache.TryGetValue(root, out var pk))
        {
            if (_ptsCache.Count > 3) _ptsCache.Clear();
            try { pk = _pts.TryGetValue(root, out var path) ? PtPackage.Load(path) : null; } catch { pk = null; }
            _ptsCache[root] = pk;
        }
        if (pk == null) { MissingMeshPackages.Add(root); return null; }
        var exp = pk.Exports.FirstOrDefault(x => x.ClassName == "StaticMesh" && x.Name == objName && (group == "" || Grp(pk, x) == group))
                  ?? pk.Exports.FirstOrDefault(x => x.ClassName == "StaticMesh" && x.Name == objName);
        if (exp == null) return null;
        var mesh = PtStaticMesh.Read(pk, exp);
        var tex = mesh.MaterialRefs.Select(r => r == 0 ? null : _mats.ResolveTexture(pk, r)).ToArray();
        return new MeshEntry { Mesh = mesh, Tex = tex, Collision = tex.All(t => t == null) };
    }

    private static string Grp(PtPackage p, PtExport e) => e.Package > 0 && e.Package <= p.Exports.Length ? p.Exports[e.Package - 1].Name : "";
}
