using System.Globalization;
using System.Text;
using PT2PackageHarness.Package;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// AntiPortalActor -> ConvexVolume (tag 'AntiPortal' object ref). The ConvexVolume payload has no property stream; its first
/// vertex list is found heuristically: compact-index count n (3..64) followed by n finite vec3 with a sane range
/// (in the 1913 volumes this is a flat rectangle of 4 points, 40000 x 20000 UU, followed by the same polygon's plane and the rest of the hull).
/// Output: world-space polygons in &lt;map&gt;_antiportals.obj.
/// </summary>
public static class AntiPortalExporter
{
    public static string Export(PtPackage map, string outDir, string name)
    {
        var ci = CultureInfo.InvariantCulture;
        int actors = 0, ok = 0, bad = 0, vBase = 0;
        using var w = new StreamWriter(Path.Combine(outDir, name + "_antiportals.obj"), false, new UTF8Encoding(false));
        w.WriteLine($"mtllib {name}_antiportals.mtl");
        Span<float> o = stackalloc float[3];
        foreach (var e in map.Exports.Where(x => x.ClassName == "AntiPortalActor"))
        {
            actors++;
            try
            {
                var r = new ByteReader(map.Data, e.Offset);
                r.CompactIndex(); r.CompactIndex(); r.Position += 13;
                var tags = TagStream.Read(map, r, e.Offset + e.Size);
                var at = tags.FirstOrDefault(t => t.Name == "AntiPortal");
                if (at == null) { bad++; continue; }
                int vr = TagStream.Ref(at.Data);
                if (vr <= 0 || vr > map.Exports.Length || map.Exports[vr - 1].ClassName != "ConvexVolume") { bad++; continue; }
                var pts = FirstPolygon(map, map.Exports[vr - 1]);
                if (pts == null) { bad++; continue; }
                var a = PtActor.Read(map, e);
                w.WriteLine($"g {e.Name}");
                w.WriteLine("usemtl antiportal");
                foreach (var p in pts) { a.Transform(p, o); w.WriteLine(string.Create(ci, $"v {o[0]} {-o[1]} {o[2]}")); }
                // fan, double-sided
                var fa = new StringBuilder("f"); var fb = new StringBuilder("f");
                for (int i = 0; i < pts.Count; i++) { fa.Append(' ').Append(vBase + i + 1); fb.Append(' ').Append(vBase + pts.Count - i); }
                w.WriteLine(fa); w.WriteLine(fb);
                vBase += pts.Count; ok++;
            }
            catch { bad++; }
        }
        File.WriteAllText(Path.Combine(outDir, name + "_antiportals.mtl"), "newmtl antiportal\nKd 0.9 0.2 0.9\n");
        return $"antiportals: actors={actors} exported={ok} failed={bad}";
    }

    public static List<float[]>? FirstPolygon(PtPackage map, PtExport v)
    {
        var d = map.Data; int end = v.Offset + v.Size;
        for (int p = v.Offset; p < end - 13; p++)
        {
            int n = d[p];
            if (n < 3 || n > 64 || p + 1 + n * 12 > end) continue;
            var list = new List<float[]>(); bool good = true; bool any = false;
            for (int i = 0; i < n && good; i++)
            {
                var f = new float[3];
                for (int k = 0; k < 3; k++)
                {
                    f[k] = BitConverter.ToSingle(d, p + 1 + i * 12 + k * 4);
                    if (!float.IsFinite(f[k]) || Math.Abs(f[k]) > 1e6f || (f[k] != 0 && Math.Abs(f[k]) < 1e-3f)) good = false;
                    if (f[k] != 0) any = true;
                }
                list.Add(f);
            }
            if (good && any) return list;
        }
        return null;
    }
}
