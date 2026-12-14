using System.Globalization;
using System.Text;
using PT2PackageHarness.Package;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// CSG brush actors (Brush, BlockingVolume, WarpVolume, BeaconVolume...) -> OBJ in world space.
/// Actor tag 'Brush' -> Model export. A Model's Polys export is found by the byte pattern
/// [NumSharedSides u32][NumZones u32 = 0][compact index of Polys export] (verified on brush models of map 2115; zones != 0 not handled).
/// UPolys: None, DbNum u32, DbMax u32, then DbNum x FPoly {n ci, Base, Normal, TextureU, TextureV (vec3 each), n x vec3,
/// PolyFlags u32, Actor ci, Material ci, ItemName ci, iLink ci, iBrushPoly ci, LightMapScale f32}.
/// </summary>
public static class BrushExporter
{
    public sealed record Poly(float[][] Verts, float[] Normal, uint Flags);

    public static (int found, int polysTotal, int unparsed, int noPolys) Export(PtPackage map, string outDir, string name)
    {
        var ci = CultureInfo.InvariantCulture;
        var polysIdx = map.Exports.Select((e, i) => (e, i)).Where(t => t.e.ClassName == "Polys").Select(t => t.i + 1).ToArray();
        int vBase = 0, actors = 0, polyCount = 0, bad = 0, noPolys = 0;
        var mtlColors = new Dictionary<string, string>();
        using var w = new StreamWriter(Path.Combine(outDir, name + "_brushes.obj"), false, new UTF8Encoding(false));
        using var csv = new StreamWriter(Path.Combine(outDir, name + "_brushes.csv"), false, new UTF8Encoding(false));
        csv.WriteLine("actor,class,x,y,z,pitch,yaw,roll,polys");
        w.WriteLine($"mtllib {name}_brushes.mtl");

        foreach (var e in map.Exports)
        {
            if (e.ClassName is "StaticMeshActor" or "TerrainInfo" or "LevelInfo" or "StaticMeshInstance" or "Polys" or "Model") continue;
            List<Tag> tags;
            try
            {
                var r = new ByteReader(map.Data, e.Offset);
                r.CompactIndex(); r.CompactIndex(); r.Position += 13;
                tags = TagStream.Read(map, r, e.Offset + e.Size);
            }
            catch { continue; }
            var bt = tags.FirstOrDefault(t => t.Name == "Brush" && t.Type == 5);
            if (bt == null) continue;
            int mref = TagStream.Ref(bt.Data);
            if (mref <= 0 || mref > map.Exports.Length || map.Exports[mref - 1].ClassName != "Model") continue;
            var polys = FindPolys(map, map.Exports[mref - 1], polysIdx);
            if (polys == null) { noPolys++; continue; }
            List<Poly> list;
            try { list = ReadPolys(map, polys); } catch { bad++; continue; }

            float[] V3(string n, float d) => tags.Where(t => t.Name == n).Select(t => TagStream.Floats(t.Data)).FirstOrDefault(f => f.Length == 3) ?? [d, d, d];
            float[] loc = V3("Location", 0), pre = V3("PrePivot", 0);
            int[] rot = [0, 0, 0];
            var rt = tags.FirstOrDefault(t => t.Name == "Rotation");
            if (rt != null && rt.Data.Length == 12) for (int i = 0; i < 3; i++) rot[i] = BitConverter.ToInt32(rt.Data, i * 4);
            float[] main = ScaleOf(map, tags, "MainScale"), post = ScaleOf(map, tags, "PostScale");
            var actor = new PtActor(e.Name, 0, loc, rot, [main[0] * post[0], main[1] * post[1], main[2] * post[2]], 1f, pre);

            string cls = e.ClassName;
            mtlColors.TryAdd(cls, cls switch { "BlockingVolume" => "0.9 0.2 0.2", "WarpVolume" => "0.2 0.4 0.95", "BeaconVolume" => "0.2 0.8 0.3", "Brush" => "0.7 0.7 0.7", _ => "0.9 0.7 0.1" });
            w.WriteLine($"g {cls}_{e.Name}"); w.WriteLine($"usemtl {cls}");
            Span<float> o = stackalloc float[3];
            foreach (var p in list)
            {
                var tv = new float[p.Verts.Length][];
                for (int i = 0; i < p.Verts.Length; i++) { actor.Transform(p.Verts[i], o); tv[i] = [o[0], -o[1], o[2]]; w.WriteLine(string.Create(ci, $"v {tv[i][0]} {tv[i][1]} {tv[i][2]}")); }
                // Orient so the geometric normal agrees with the (transformed, Y-negated) poly normal.
                bool flip = false;
                if (tv.Length >= 3)
                {
                    float ax = tv[1][0] - tv[0][0], ay = tv[1][1] - tv[0][1], az = tv[1][2] - tv[0][2], bx = tv[2][0] - tv[0][0], by = tv[2][1] - tv[0][1], bz = tv[2][2] - tv[0][2];
                    float gx = ay * bz - az * by, gy = az * bx - ax * bz, gz = ax * by - ay * bx;
                    flip = gx * p.Normal[0] + gy * -p.Normal[1] + gz * p.Normal[2] < 0;   // rotation of normal ignored: only meaningful for unrotated brushes
                    if (rot[0] != 0 || rot[1] != 0 || rot[2] != 0) flip = false;
                }
                for (int i = 1; i + 1 < p.Verts.Length; i++)
                    w.WriteLine(flip ? $"f {vBase + 1} {vBase + i + 2} {vBase + i + 1}" : $"f {vBase + 1} {vBase + i + 1} {vBase + i + 2}");
                vBase += p.Verts.Length; polyCount++;
            }
            csv.WriteLine(string.Create(ci, $"{e.Name},{cls},{loc[0]},{loc[1]},{loc[2]},{rot[0]},{rot[1]},{rot[2]},{list.Count}"));
            actors++;
        }
        File.WriteAllText(Path.Combine(outDir, name + "_brushes.mtl"), string.Concat(mtlColors.Select(kv => $"newmtl {kv.Key}\nKd {kv.Value}\n")));
        return (actors, polyCount, bad, noPolys);
    }

    private static float[] ScaleOf(PtPackage map, List<Tag> tags, string name)
    {
        var t = tags.FirstOrDefault(x => x.Name == name);
        if (t == null) return [1, 1, 1];
        try
        {
            var sub = TagStream.Read(map, new ByteReader(t.Data), t.Data.Length);
            var s = sub.FirstOrDefault(x => x.Name == "Scale" && x.Data.Length == 12);
            return s == null ? [1, 1, 1] : TagStream.Floats(s.Data);
        }
        catch { return [1, 1, 1]; }
    }

    private static PtExport? FindPolys(PtPackage map, PtExport model, int[] polysIdx)
    {
        var body = map.Data.AsSpan(model.Offset, model.Size);
        foreach (int pi in polysIdx)
        {
            var enc = EncodeCompact(pi);
            for (int p = 8; p + enc.Length <= body.Length; p++)
            {
                if (!body.Slice(p, enc.Length).SequenceEqual(enc)) continue;
                if (BitConverter.ToUInt32(body.Slice(p - 4, 4)) != 0) continue;      // NumZones == 0
                if (BitConverter.ToUInt32(body.Slice(p - 8, 4)) > 64) continue;      // NumSharedSides plausible
                return map.Exports[pi - 1];
            }
        }
        return null;
    }

    private static byte[] EncodeCompact(int v)
    {
        var o = new List<byte>(); int first = v & 0x3F; v >>= 6;
        if (v == 0) return [(byte)first];
        o.Add((byte)(first | 0x40));
        while (true) { int b = v & 0x7F; v >>= 7; if (v != 0) o.Add((byte)(b | 0x80)); else { o.Add((byte)b); break; } }
        return o.ToArray();
    }

    private static List<Poly> ReadPolys(PtPackage map, PtExport e)
    {
        var r = new ByteReader(map.Data, e.Offset);
        r.U8(); int n = r.I32(); r.I32();
        if (n < 0 || n > 100000) throw new InvalidDataException("Implausible poly count.");
        float F() => BitConverter.Int32BitsToSingle(r.I32());
        var list = new List<Poly>(n);
        for (int k = 0; k < n; k++)
        {
            int nv = r.CompactIndex();
            if (nv < 0 || nv > 64) throw new InvalidDataException($"Implausible vertex count {nv}.");
            r.Position += 12;
            float[] nor = [F(), F(), F()];
            r.Position += 24;
            var vs = new float[nv][];
            for (int i = 0; i < nv; i++) vs[i] = [F(), F(), F()];
            uint flags = r.U32();
            r.CompactIndex(); r.CompactIndex(); r.CompactIndex(); r.CompactIndex(); r.CompactIndex();
            r.Position += 4;
            list.Add(new Poly(vs, nor, flags));
        }
        if (r.Position != e.Offset + e.Size) throw new InvalidDataException($"{e.Offset + e.Size - r.Position} unparsed bytes in Polys.");
        return list;
    }
}
