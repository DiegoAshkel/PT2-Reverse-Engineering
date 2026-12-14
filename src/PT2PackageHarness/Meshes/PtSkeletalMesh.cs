using System.Globalization;
using System.Text;
using PT2PackageHarness.Package;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// SkeletalMesh (.ptk) bind-pose geometry, recovered by experiment (format is not documented):
/// the object has no properties (starts with 'None'), then BBox(25) + Sphere(16) + many nested LAZY ARRAYS.
/// Lazy array = u32 absolute end offset (file coordinates) + compact-index count + elements.
/// Each LOD stores three adjacent lazy arrays: Wedges (count x 10 B {u16 iPoint, float U, float V}),
/// Faces (count x 8 B {u16 wedge0, wedge1, wedge2, u16 materialIndex}) and Points (count x 12 B vec3).
/// The triple with the most wedges is LOD 0. Skeleton, weights and animation are NOT decoded here.
/// </summary>
public sealed class PtSkeletalMesh
{
    public string Name = "";
    public bool InfluencesFromWedges;
    public (float, int, int)[]? WedgeInfluences;
    public float[] Points = [];              // xyz
    public float[] WedgeUv = [];             // uv per wedge
    public ushort[] WedgePoint = [];
    public ushort[] Faces = [];              // 4 per face: w0 w1 w2 material
    public int Lods;
    public sealed record Bone(string Name, float[] Quat, float[] Pos, int Parent);
    public Bone[] Bones = [];
    public int[] MaterialRefs = [];          // object refs (negative = import), indexed by face material index
    public (float W, int Point, int Bone)[] Influences = [];

    public static PtSkeletalMesh? Read(PtPackage pkg, PtExport e)
    {
        var d = pkg.Data; int s = e.Offset, end = e.Offset + e.Size;
        // lazy candidates: position -> (end, count, stride, dataStart)
        var lazy = new Dictionary<int, (int End, int Count, int Stride, int Data)>();
        for (int p = s; p < end - 8; p++)
        {
            long v = BitConverter.ToUInt32(d, p);
            if (v <= p + 4 || v > end) continue;
            int q = p + 4;
            int c, l;
            try { var r = new ByteReader(d, q); c = r.CompactIndex(); l = r.Position - q; } catch { continue; }
            if (c <= 0 || c > 200000) continue;
            long len = v - (q + l);
            if (len <= 0 || len % c != 0) continue;
            int stride = (int)(len / c);
            if (stride is 8 or 10 or 12) lazy[p] = ((int)v, c, stride, q + l);
        }
        var best = default((int W, int F, int P, int Wc, int Fc, int Pc));
        bool found = false;
        foreach (var (p, w) in lazy)
        {
            if (w.Stride != 10) continue;
            if (!lazy.TryGetValue(w.End, out var f) || f.Stride != 8) continue;
            if (!lazy.TryGetValue(f.End, out var pt) || pt.Stride != 12) continue;
            if (!found || w.Count > best.Wc) { best = (p, w.End, f.End, w.Count, f.Count, pt.Count); found = true; }
        }
        if (Environment.GetEnvironmentVariable("PT_DBG") != null) Console.Error.WriteLine($"dbg {e.Name} lazyFound={found} W={best.Wc} F={best.Fc} P={best.Pc}");
        if (!found) return ReadInline(pkg, e);
        var W = lazy[best.W]; var F = lazy[best.F]; var P = lazy[best.P];
        var m = new PtSkeletalMesh { Name = e.Name, Lods = lazy.Count(kv => kv.Value.Stride == 10 && lazy.ContainsKey(kv.Value.End) && lazy[kv.Value.End].Stride == 8) };
        m.Points = new float[P.Count * 3];
        for (int i = 0; i < m.Points.Length; i++) m.Points[i] = BitConverter.ToSingle(d, P.Data + i * 4);
        m.WedgeUv = new float[W.Count * 2]; m.WedgePoint = new ushort[W.Count];
        for (int i = 0; i < W.Count; i++)
        {
            int o = W.Data + i * 10;
            m.WedgePoint[i] = BitConverter.ToUInt16(d, o);
            m.WedgeUv[i * 2] = BitConverter.ToSingle(d, o + 2); m.WedgeUv[i * 2 + 1] = BitConverter.ToSingle(d, o + 6);
        }
        m.Faces = new ushort[F.Count * 4];
        for (int i = 0; i < m.Faces.Length; i++) m.Faces[i] = BitConverter.ToUInt16(d, F.Data + i * 2);
        // influences: stride-8 lazy array ending where the wedge array begins: {float weight, u16 point, u16 bone}
        foreach (var (p0, v) in lazy)
            if (v.Stride == 8 && v.End == best.W)
            {
                m.Influences = new (float, int, int)[v.Count];
                for (int i = 0; i < v.Count; i++) { int o = v.Data + i * 8; m.Influences[i] = (BitConverter.ToSingle(d, o), BitConverter.ToUInt16(d, o + 4), BitConverter.ToUInt16(d, o + 6)); }
                break;
            }
        m.Bones = ReadBones(pkg, s, end);
        m.MaterialRefs = ReadMaterials(pkg, s, end);
        // sanity
        if (m.WedgePoint.Any(x => x >= P.Count) || m.Faces.Where((_, i) => i % 4 < 3).Any(x => x >= W.Count)) return null;
        return m;
    }

    /// <summary>
    /// "Inline" layout (equipment variants whose lazy wedge/face/influence arrays are empty; also present, redundantly, in normal meshes). Per LOD, in file order:
    /// [ci 3W+1][W x {u32 flag, float U, float V}] [ff ff ff ff] [ci V][V x {vec3 pos, u32 packed normal}] [..section header..] [ci 3F][3F x u16 wedge idx] [..] [ci V][V x {float w, u16 point, u16 bone}].
    /// Wedge->point: flag top nibble 0x0 or 0x8 introduces the next sequential point (0x8 also appends it to table T); 0xF -> point = T[(flag &amp; 0xFFFF)/6].
    /// Verified: reproduces the lazy wedge table of a normal mesh 391/391. Material index per face is not available here (all 0).
    /// </summary>
    public static PtSkeletalMesh? ReadInline(PtPackage pkg, PtExport e)
    {
        var d = pkg.Data; int s = e.Offset, end = e.Offset + e.Size;
        if (end - s < 100) return null;
        float[] bb = new float[6]; for (int k = 0; k < 6; k++) bb[k] = BitConverter.ToSingle(d, s + 1 + k * 4);
        for (int p = s + 41; p < end - 40; p++)
        {
            if (d[p] != 0xFF || d[p + 1] != 0xFF || d[p + 2] != 0xFF || d[p + 3] != 0xFF) continue;
            int V, l, vs;
            try { var r = new ByteReader(d, p + 4); V = r.CompactIndex(); l = r.Position - (p + 4); vs = r.Position; } catch { continue; }
            if (V < 3 || V > 30000 || vs + V * 16 > end) continue;
            bool okv = true; // bbox can be stale (MMKGeDar338_B), so only sanity-check magnitude; the exact-V wedge check is the real validator
            for (int i = 0; i < Math.Min(V, 8) && okv; i++)
                for (int k = 0; k < 3; k++) { float f = BitConverter.ToSingle(d, vs + i * 16 + k * 4); if (!float.IsFinite(f) || Math.Abs(f) > 20000) okv = false; }
            if (!okv) continue;
            // wedge array ends at p: ci c (dwords incl. the ff ff ff ff marker) then variable-size records
            // {u32 flag, (flag>>28 != 15 ? (flag>>28 & 7) extra u32 : 0), float U, float V}; walk forward until landing exactly on p.
            int W = 0, ws = 0;
            var wf = new List<(uint flag, float u, float v, uint[] ex)>();
            for (int cp = p - 12; cp > s + 20 && W == 0; cp--)
            {
                int c, len;
                try { var r = new ByteReader(d, cp); c = r.CompactIndex(); len = r.Position - cp; } catch { continue; }
                if (len > 3 || c < 10 || cp + len + c * 4 != p + 4) continue;
                var tmp = new List<(uint, float, float, uint[])>(); int q = cp + len; bool okw = true;
                while (q < p)
                {
                    if (q + 12 > p) { okw = false; break; }
                    uint fl = BitConverter.ToUInt32(d, q); uint nb = fl >> 28; q += 4;
                    var exs = new uint[nb != 15 ? (int)(nb & 7) : 0];
                    for (int xi = 0; xi < exs.Length; xi++) { if (q + 4 > p) break; exs[xi] = BitConverter.ToUInt32(d, q); q += 4; }
                    if (q + 8 > p) { okw = false; break; }
                    float u = BitConverter.ToSingle(d, q), v2 = BitConverter.ToSingle(d, q + 4); q += 8;
                    if (!float.IsFinite(u) || !float.IsFinite(v2) || Math.Abs(u) > 1000 || Math.Abs(v2) > 1000) { okw = false; break; }
                    tmp.Add((fl, u, v2, exs));
                }
                if (okw && q == p && tmp.Count >= 3)
                {
                    // the true array is the one whose wedge flags introduce exactly V distinct points
                    int cnt = 0; var tt = new List<int>(); bool okm = true;
                    foreach (var (fl, _, _, _) in tmp)
                    {
                        if ((fl >> 28) == 0xF) { int k = (int)(fl & 0xFFFF) / 6; if (k >= tt.Count) { okm = false; break; } }
                        else { if ((fl & 0x80000000) != 0) tt.Add(cnt); cnt++; }
                    }
                    if (okm && cnt == V) { W = tmp.Count; ws = cp + len; wf = tmp; }
                }
            }
            if (Environment.GetEnvironmentVariable("PT_DBG") != null) Console.Error.WriteLine($"dbg {e.Name} p={p-s} V={V} W={W}");
            if (W == 0) continue;
            // faces after the vertex stream
            int ve = vs + V * 16, F = 0, fs = 0, fe = 0, fq = 0;
            for (int q = ve; q < ve + 1500 && q < end - 8; q++)
            {
                try
                {
                    var r = new ByteReader(d, q); int c = r.CompactIndex(); int fo = r.Position;
                    if (c < 3 || c % 3 != 0 || c > 90000 || fo + c * 2 > end) continue;
                    bool ok = true; for (int i = 0; i < c && ok; i++) if (BitConverter.ToUInt16(d, fo + i * 2) >= W) ok = false;
                    if (ok && c / 3 > F) { F = c / 3; fs = fo; fe = fo + c * 2; fq = q; }
                }
                catch { }
            }
            if (F == 0) continue;
            var m = new PtSkeletalMesh { Name = e.Name, Lods = 1 };
            m.Points = new float[V * 3];
            for (int i = 0; i < V; i++) for (int k = 0; k < 3; k++) m.Points[i * 3 + k] = BitConverter.ToSingle(d, vs + i * 16 + k * 4);
            m.WedgeUv = new float[W * 2]; m.WedgePoint = new ushort[W];
            var T = new List<int>(); int counter = 0;
            var wInf = new List<(float, int, int)>();
            for (int i = 0; i < W; i++)
            {
                uint u = wf[i].flag;
                int pt;
                if ((u >> 28) == 0xF) { int k = (int)(u & 0xFFFF) / 6; if (k >= T.Count) return null; pt = T[k]; }
                else
                {
                    pt = counter++; if ((u & 0x80000000) != 0) T.Add(pt);
                    // skinning packed in the wedge flag: [nibble: 4b][weight: 16b][bone*6: 12b]; nibble&7 = number of extra entries
                    var ents = new List<uint> { u }; ents.AddRange(wf[i].ex);
                    var tmpI = ents.Select(en => (w: ((en >> 12) & 0xFFFF) / 65535f, b: (int)(en & 0xFFF) / 6)).ToList();
                    float tot = tmpI.Sum(t => t.w); if (tot <= 0) tot = 1;
                    foreach (var t in tmpI) wInf.Add((t.w / tot, pt, t.b));
                }
                if (pt >= V) return null;
                m.WedgePoint[i] = (ushort)pt;
                m.WedgeUv[i * 2] = wf[i].u; m.WedgeUv[i * 2 + 1] = wf[i].v;
            }
            m.Faces = new ushort[F * 4];
            for (int f = 0; f < F; f++) { m.Faces[f * 4] = BitConverter.ToUInt16(d, fs + f * 6); m.Faces[f * 4 + 1] = BitConverter.ToUInt16(d, fs + f * 6 + 2); m.Faces[f * 4 + 2] = BitConverter.ToUInt16(d, fs + f * 6 + 4); m.Faces[f * 4 + 3] = 0; }
            ApplySections(d, fq, F, m.Faces, ve);
            m.Bones = ReadBones(pkg, s, end);
            m.MaterialRefs = ReadMaterials(pkg, s, end);
            // influences: ci V + V x 8 B shortly after the faces
            for (int q = fe; q < fe + 400 && q < end - 8; q++)
            {
                try
                {
                    var r = new ByteReader(d, q); int c = r.CompactIndex(); int io = r.Position;
                    if (c < V || c > V * 6 || io + c * 8 > end) continue;
                    bool ok = true;
                    for (int i = 0; i < c && ok; i++)
                    {
                        float w = BitConverter.ToSingle(d, io + i * 8); int pt = BitConverter.ToUInt16(d, io + i * 8 + 4), bn = BitConverter.ToUInt16(d, io + i * 8 + 6);
                        if (!(w >= 0 && w <= 1.0001f) || pt >= V || (m.Bones.Length > 0 && bn >= m.Bones.Length)) ok = false;
                    }
                    if (!ok) continue;
                    m.Influences = new (float, int, int)[c];
                    for (int i = 0; i < c; i++) m.Influences[i] = (BitConverter.ToSingle(d, io + i * 8), BitConverter.ToUInt16(d, io + i * 8 + 4), BitConverter.ToUInt16(d, io + i * 8 + 6));
                    break;
                }
                catch { }
            }
            m.WedgeInfluences = wInf.ToArray();
            if (m.Influences.Length == 0 && wInf.Count > 0 && m.Bones.Length > 0 && wInf.All(t => t.Item3 < m.Bones.Length)) { m.Influences = wInf.ToArray(); m.InfluencesFromWedges = true; }
            return m;
        }
        return null;
    }

    /// <summary>
    /// Section table right before the face ci (ends 1 byte before it): consecutive 9 x u16 records {mat, a, b, c, d, e, f, firstFace, numFaces}.
    /// Walk backwards from the last record while firstFace/numFaces chain up to F; first record has firstFace 0. Assigns the material of each face range.
    /// </summary>
    private static void ApplySections(byte[] d, int fq, int F, ushort[] faces, int lowBound)
    {
        var recs = new List<(int mat, int first, int num)>();
        int pos = fq - 1, expectEnd = F;
        while (pos - 18 >= lowBound)
        {
            int r = pos - 18;
            int first = BitConverter.ToUInt16(d, r + 14), num = BitConverter.ToUInt16(d, r + 16), mat = BitConverter.ToUInt16(d, r);
            if (first + num != expectEnd || mat > 64) { recs.Clear(); return; }
            recs.Add((mat, first, num));
            if (first == 0) break;
            expectEnd = first; pos = r;
        }
        if (recs.Count == 0 || recs[^1].first != 0) return;
        foreach (var (mat, first, num) in recs)
            for (int f = first; f < first + num && f < F; f++) faces[f * 4 + 3] = (ushort)mat;
    }

    /// <summary>Materials: ci n followed by n compact-index object refs (imports of class Texture/Shader/FinalBlend/Combiner...), found within the first bytes after the bounds.</summary>
    private static int[] ReadMaterials(PtPackage pkg, int s, int end)
    {
        var d = pkg.Data; int[]? best = null; int bestScore = -1;
        // the real array normally sits at a fixed offset (after '04 00 00 00 xx 06 00 00 00'); try it first, then scan
        foreach (int p in Enumerable.Range(s + 41, Math.Max(0, Math.Min(end - 4, s + 160) - (s + 41))).Prepend(s + 0x33))
        {
            try
            {
                var r = new ByteReader(d, p);
                int n = r.CompactIndex();
                if (n < 1 || n > 32) continue;
                var refs = new int[n]; bool ok = true;
                for (int i = 0; i < n && ok; i++)
                {
                    int v = r.CompactIndex();
                    if (v == 0) { refs[i] = 0; continue; }
                    if (v > 0 || -v - 1 >= pkg.Imports.Length) { ok = false; break; }
                    var cn = pkg.Imports[-v - 1].ClassName;
                    if (cn is not ("Texture" or "Shader" or "FinalBlend" or "Combiner" or "ColorModifier" or "TexPanner" or "TexScaler" or "TexRotator" or "TexOscillator" or "ConstantColor" or "Material")) ok = false;
                    refs[i] = v;
                }
                if (ok && p == s + 0x33 && refs.Any(x => x != 0)) return refs;
                if (ok && refs.Any(x => x != 0)) { int sc = refs.Count(x => x != 0); if (sc > bestScore) { bestScore = sc; best = refs; } } // the true array has the most resolvable slots (false candidates near the header can be shorter)
            }
            catch { }
        }
        if (best != null) return best;
        return [];
    }

    /// <summary>RefSkeleton: ci count, then per bone {FName ci, u32 flags, quat(16), pos(12), float length, vec3 size(12), i32 numChildren, i32 parent}.</summary>
    private static Bone[] ReadBones(PtPackage pkg, int s, int end)
    {
        var d = pkg.Data;
        for (int p = s + 40; p < end - 60; p++)
        {
            try
            {
                var r = new ByteReader(d, p);
                int n = r.CompactIndex();
                if (n < 1 || n > 400) continue;
                var list = new Bone[n]; bool ok = true;
                for (int i = 0; i < n && ok; i++)
                {
                    int nm = r.CompactIndex();
                    if (nm < 0 || nm >= pkg.Names.Length || r.Position + 4 + 44 + 8 + 16 > end) { ok = false; break; }
                    r.Position += 4;
                    var q = new float[4]; for (int k = 0; k < 4; k++) q[k] = BitConverter.ToSingle(d, r.Position + k * 4);
                    var pos = new float[3]; for (int k = 0; k < 3; k++) pos[k] = BitConverter.ToSingle(d, r.Position + 16 + k * 4);
                    double nq = q.Sum(x => (double)x * x);
                    if (!q.All(float.IsFinite) || !pos.All(float.IsFinite) || Math.Abs(nq - 1) > 0.02) { ok = false; break; }
                    r.Position += 44;
                    int nc = r.I32(), par = r.I32();
                    if (nc < 0 || nc > 1000 || par < 0 || par >= n || (i == 0 && par != 0)) { ok = false; break; }
                    list[i] = new Bone(pkg.Names[nm], q, pos, par);
                }
                if (ok) return list;
            }
            catch { }
        }
        return [];
    }

    /// <summary>Writes OBJ (one vertex per wedge so UVs are exact). Y negated + winding flipped like the other exporters.</summary>
    public void WriteObj(string path)
    {
        var ci = CultureInfo.InvariantCulture;
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        w.WriteLine($"mtllib {Name}.mtl");
        w.WriteLine($"o {Name}");
        for (int i = 0; i < WedgePoint.Length; i++)
        {
            int p = WedgePoint[i] * 3;
            w.WriteLine(string.Create(ci, $"v {Points[p]} {-Points[p + 1]} {Points[p + 2]}"));
        }
        for (int i = 0; i < WedgePoint.Length; i++) w.WriteLine(string.Create(ci, $"vt {WedgeUv[i * 2]} {1 - WedgeUv[i * 2 + 1]}"));
        int cur = -1;
        for (int f = 0; f < Faces.Length / 4; f++)
        {
            int mat = Faces[f * 4 + 3];
            if (mat != cur) { w.WriteLine($"usemtl mat{mat}"); cur = mat; }
            int a = Faces[f * 4] + 1, b = Faces[f * 4 + 1] + 1, c = Faces[f * 4 + 2] + 1;
            w.WriteLine($"f {a}/{a} {c}/{c} {b}/{b}");
        }
    }
}
