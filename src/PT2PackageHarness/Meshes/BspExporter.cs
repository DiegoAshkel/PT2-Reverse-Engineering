using System.Globalization;
using System.Text;
using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// Level BSP Model -> OBJ. Layout (verified on Model6 of maps 1913/2115 and brush models):
/// None, BBox(25), Sphere(16), Vectors{ci, vec3}, Points{ci, vec3},
/// Nodes{ci, each: Plane(16) ZoneMask(u64) NodeFlags(u8) 7 x ci [iVertPool,iSurf,iBack,iFront,iPlane,iCollisionBound,iRenderBound] Sphere(16) iZone[2](u8) NumVertices(u8) 5 x i32},
/// Surfs{ci, each: Material ci, PolyFlags u32, 5 x ci [pBase,vNormal,vTextureU,vTextureV,iBrushPoly], Actor ci, Plane(16), LightMapScale f32},
/// Verts{ci, each (pVertex ci, iSide ci)}, NumSharedSides u32, NumZones u32, ... (leaf/lightmap data, not parsed).
/// </summary>
public static class BspExporter
{
    public sealed record Node(float[] Plane, int VertPool, int Surf, int NumVertices);
    public sealed record Surf(int Material, uint Flags, int Base, int Normal, int U, int V);

    public static string Export(PtPackage map, PtExport model, MaterialResolver res, string outDir, string name)
    {
        var ci = CultureInfo.InvariantCulture;
        var r = new ByteReader(map.Data, model.Offset);
        r.U8(); r.Position += 25 + 16;
        int nv = r.CompactIndex(); var vec = new float[nv][];
        for (int i = 0; i < nv; i++) vec[i] = [F(r), F(r), F(r)];
        int np = r.CompactIndex(); var pts = new float[np][];
        for (int i = 0; i < np; i++) pts[i] = [F(r), F(r), F(r)];
        int nn = r.CompactIndex(); var nodes = new Node[nn];
        for (int i = 0; i < nn; i++)
        {
            float[] pl = [F(r), F(r), F(r), F(r)]; r.Position += 8; r.U8();
            int pool = r.CompactIndex(), surf = r.CompactIndex();
            r.CompactIndex(); r.CompactIndex(); r.CompactIndex(); r.CompactIndex(); r.CompactIndex();
            r.Position += 16 + 2; int cnt = r.U8(); r.Position += 20;
            nodes[i] = new Node(pl, pool, surf, cnt);
        }
        int ns = r.CompactIndex(); var surfs = new Surf[ns];
        for (int i = 0; i < ns; i++)
        {
            int mat = r.CompactIndex(); uint fl = r.U32();
            int b = r.CompactIndex(), n = r.CompactIndex(), u = r.CompactIndex(), v = r.CompactIndex(); r.CompactIndex();
            r.CompactIndex(); r.Position += 16 + 4;
            surfs[i] = new Surf(mat, fl, b, n, u, v);
        }
        int nvt = r.CompactIndex(); var vtx = new int[nvt];
        for (int i = 0; i < nvt; i++) { vtx[i] = r.CompactIndex(); r.CompactIndex(); }

        var tex = new Dictionary<int, (string? path, int w, int h)>();
        using var w = new StreamWriter(Path.Combine(outDir, name + "_bsp.obj"), false, new UTF8Encoding(false));
        w.WriteLine($"mtllib {name}_bsp.mtl");
        var mtl = new StringBuilder(); var seen = new HashSet<string>();
        int vb = 0, vt = 0, polys = 0, textured = 0;
        for (int k = 0; k < nn; k++)
        {
            var nd = nodes[k];
            if (nd.NumVertices < 3 || nd.Surf < 0 || nd.Surf >= ns) continue;
            var sf = surfs[nd.Surf];
            if (!tex.TryGetValue(sf.Material, out var t))
            {
                string? path = sf.Material == 0 ? null : res.ResolveTexture(map, sf.Material);
                int tw = 256, th = 256;
                if (path != null) { var pt = res.LoadTexture(map, sf.Material); if (pt != null) { tw = pt.Mips[0].USize; th = pt.Mips[0].VSize; } }
                tex[sf.Material] = t = (path, tw, th);
            }
            string mn = t.path == null ? "untextured" : Path.GetFileNameWithoutExtension(t.path);
            if (seen.Add(mn)) { mtl.AppendLine($"newmtl {mn}").AppendLine("Kd 0.8 0.8 0.8"); if (t.path != null) mtl.AppendLine($"map_Kd {t.path}"); }
            if (t.path != null) textured++;
            var bs = pts[sf.Base]; var uvec = vec[sf.U]; var vvec = vec[sf.V];
            // Positions of this node's polygon.
            var pv = new float[nd.NumVertices][];
            for (int i = 0; i < nd.NumVertices; i++) pv[i] = pts[vtx[nd.VertPool + i]];
            // Orientation: geometric normal (after Y negation) should agree with plane normal.
            float ax = pv[1][0] - pv[0][0], ay = -(pv[1][1] - pv[0][1]), az = pv[1][2] - pv[0][2], bx = pv[2][0] - pv[0][0], by = -(pv[2][1] - pv[0][1]), bz = pv[2][2] - pv[0][2];
            float gx = ay * bz - az * by, gy = az * bx - ax * bz, gz = ax * by - ay * bx;
            bool flip = gx * nd.Plane[0] + gy * -nd.Plane[1] + gz * nd.Plane[2] > 0;   // BSP planes face the empty side; sky box is viewed from inside
            w.WriteLine($"usemtl {mn}");
            for (int i = 0; i < pv.Length; i++)
            {
                w.WriteLine(string.Create(ci, $"v {pv[i][0]} {-pv[i][1]} {pv[i][2]}"));
                float dx = pv[i][0] - bs[0], dy = pv[i][1] - bs[1], dz = pv[i][2] - bs[2];
                float uu = (dx * uvec[0] + dy * uvec[1] + dz * uvec[2]) / t.w, vv = (dx * vvec[0] + dy * vvec[1] + dz * vvec[2]) / t.h;
                w.WriteLine(string.Create(ci, $"vt {uu} {-vv}"));
            }
            for (int i = 1; i + 1 < pv.Length; i++)
                w.WriteLine(flip ? $"f {vb + 1}/{vb + 1} {vb + i + 2}/{vb + i + 2} {vb + i + 1}/{vb + i + 1}" : $"f {vb + 1}/{vb + 1} {vb + i + 1}/{vb + i + 1} {vb + i + 2}/{vb + i + 2}");
            vb += pv.Length; polys++;
        }
        File.WriteAllText(Path.Combine(outDir, name + "_bsp.mtl"), mtl.ToString());
        return $"bsp: vectors={nv} points={np} nodes={nn} surfs={ns} verts={nvt} polygons={polys} textured={textured}";
    }

    private static float F(ByteReader r) => BitConverter.Int32BitsToSingle(r.I32());
}
