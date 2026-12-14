using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2AssetsViewer;

/// <summary>One running effect instance: CPU particle simulation (anchor-relative) drawn as camera-facing quads (sprites) or transformed mesh copies
/// (mesh emitters), binned by relative age so that colour/fade (functions of age only) are baked into per-bin tinted bitmaps/brushes
/// (WPF has no per-vertex colour and no additive blending).</summary>
public sealed class FxInstance
{
    const int NB = 10; public static float Gain = 1.7f;   // alpha blending stand-in for additive accumulation
    sealed class P { public float Age, Life, Size0, Spin0, SpinRate, RevRate; public double[] SpinV = new double[3]; public double[] Pos = new double[3], Vel = new double[3]; }
    sealed class Em { public FxEmitter D = null!; public List<P> Ps = new(); public double Acc; public bool Burst; public FxMesh? Mesh; public GeometryModel3D[] Models = new GeometryModel3D[NB]; public MeshGeometry3D[] Geoms = new MeshGeometry3D[NB]; }
    readonly List<Em> _em = new(); readonly Random _rnd = new(1234);
    public readonly Model3DGroup Group = new();
    public int ParticleCount => _em.Sum(e => e.Ps.Count(p => p.Age >= 0));
    public IEnumerable<FxEmitter> Defs => _em.Select(e => e.D);
    public int Skipped; public List<string> SkippedWhy = new();

    public FxInstance(List<FxEmitter> defs, Func<string?, string?, BitmapSource?> texLoader, Func<string?, string?, FxMesh?>? meshLoader = null)
    {
        foreach (var d in defs)
        {
            var em = new Em { D = d };
            if (d.Kind == "MeshEmitter")
            {
                em.Mesh = d.MeshName == null ? null : meshLoader?.Invoke(d.MeshPkg, d.MeshName);
                if (em.Mesh == null) { Skipped++; SkippedWhy.Add("mesh " + d.MeshPkg + "/" + d.MeshName); continue; }
                for (int bi = 0; bi < NB; bi++)
                {
                    float f = (bi + 0.5f) / NB; d.ColorAt(f, out float cr, out float cg, out float cb);
                    float cm = (d.ColorMult[0][0] + d.ColorMult[0][1]) / 2; byte a = (byte)Math.Clamp(d.AlphaAt(f) * 255f * 0.12f, 0, 255);
                    var br = new SolidColorBrush(Color.FromArgb(a, (byte)Math.Clamp(cr * cm * 255, 0, 255), (byte)Math.Clamp(cg * cm * 255, 0, 255), (byte)Math.Clamp(cb * cm * 255, 0, 255))); br.Freeze();
                    var g = new MeshGeometry3D(); em.Geoms[bi] = g; var m = new EmissiveMaterial(br);
                    em.Models[bi] = new GeometryModel3D(g, m) { BackMaterial = m }; Group.Children.Add(em.Models[bi]);
                }
                _em.Add(em); continue;
            }
            if (d.Kind != "SpriteEmitter" || d.TexName == null) { Skipped++; SkippedWhy.Add(d.Kind + ":" + (d.MeshName ?? "?")); continue; }
            var src = texLoader(d.TexPkg, d.TexName); if (src == null) { Skipped++; SkippedWhy.Add("tex " + d.TexPkg + "/" + d.TexName); continue; }
            var fc = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0); int w = fc.PixelWidth, h = fc.PixelHeight; var px = new byte[w * h * 4]; fc.CopyPixels(px, w * 4, 0);
            bool hasAlpha = false; for (int i = 3; i < px.Length; i += 4) if (px[i] != 255) { hasAlpha = true; break; }
            for (int bi = 0; bi < NB; bi++)
            {
                float f = (bi + 0.5f) / NB; d.ColorAt(f, out float cr, out float cg, out float cb); float al = d.AlphaAt(f);
                if (d.DrawStyle == 5) { cr *= 0.2f; cg *= 0.2f; cb *= 0.2f; }   // Darken: smoke-like dark tint
                var o = new byte[px.Length]; float gain = d.Additive ? Gain : 1.5f;
                for (int i = 0; i < px.Length; i += 4)
                {
                    float cov = d.Additive || !hasAlpha ? Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) / 255f * (px[i + 3] / 255f) : px[i + 3] / 255f;   // additive-like: brightness acts as coverage
                    o[i] = (byte)(cb * 255); o[i + 1] = (byte)(cg * 255); o[i + 2] = (byte)(cr * 255); o[i + 3] = (byte)Math.Clamp(cov * al * 255f * gain, 0, 255);
                }
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, o, w * 4); bmp.Freeze();
                var br = new ImageBrush(bmp) { Stretch = Stretch.Fill }; br.Freeze();
                var g = new MeshGeometry3D(); em.Geoms[bi] = g;
                var m = new EmissiveMaterial(br);
                em.Models[bi] = new GeometryModel3D(g, m) { BackMaterial = m }; Group.Children.Add(em.Models[bi]);
            }
            _em.Add(em);
        }
        for (int i = 0; i < 40; i++) Sim(0.05f);   // warm-up so that the effect is already "full" when shown
    }

    float R(float[] r) => r[0] + (float)_rnd.NextDouble() * (r[1] - r[0]);

    void Spawn(Em e)
    {
        var d = e.D; var p = new P { Life = Math.Max(0.05f, R(d.Life)), Size0 = Math.Max(0.001f, R(d.Size)), Spin0 = R(d.StartSpin), SpinRate = d.Spin ? R(d.SpinsPerSec) : 0, RevRate = d.UseRevolution ? R(d.RevolutionZ) : 0 };
        p.Age = -Math.Max(0, R(d.InitialDelay));
        if (d.Sphere)
        {
            double rad = R(d.SphereRadius), u = _rnd.NextDouble() * 2 - 1, th = _rnd.NextDouble() * Math.PI * 2, s = Math.Sqrt(1 - u * u);
            p.Pos = [d.Offset[0] + rad * s * Math.Cos(th), d.Offset[1] + rad * s * Math.Sin(th), d.Offset[2] + rad * u];
        }
        else p.Pos = [d.Offset[0] + R(d.LocRange[0]), d.Offset[1] + R(d.LocRange[1]), d.Offset[2] + R(d.LocRange[2])];
        p.Vel = [R(d.Vel[0]), R(d.Vel[1]), R(d.Vel[2])];
        p.SpinV = [R(d.StartSpinVec[0]), R(d.StartSpinVec[1]), R(d.StartSpinVec[2])];
        e.Ps.Add(p);
    }

    void Sim(float dt)
    {
        foreach (var e in _em)
        {
            var d = e.D;
            for (int i = e.Ps.Count - 1; i >= 0; i--)
            {
                var p = e.Ps[i]; p.Age += dt; if (p.Age >= p.Life) { e.Ps.RemoveAt(i); continue; }
                if (p.Age < 0) continue;
                for (int k = 0; k < 3; k++) { p.Vel[k] += d.Accel[k] * dt; p.Pos[k] += p.Vel[k] * dt; }
            }
            if (!d.Respawn) { if (e.Ps.Count == 0) for (int i = 0; i < d.Max; i++) Spawn(e); continue; }   // one-shot emitters: the game keeps re-creating the effect (AgingKeepingFX), so the burst repeats when it ends
            // steady state: Max particles alive with the mean lifetime (RespawnDeadParticles)
            double meanLife = Math.Max(0.05, (d.Life[0] + d.Life[1]) / 2), rate = d.Max / meanLife;
            e.Acc += rate * dt;
            while (e.Acc >= 1) { e.Acc -= 1; if (e.Ps.Count < d.Max) Spawn(e); }
        }
    }

    static double[] Rot(double[] q, double[] v)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
        return [v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx)];
    }

    /// <summary>Advance the simulation and rebuild the geometry. anchorQ/anchorP: UE-space world transform of the effect anchor (relative coordinate system).</summary>
    public void Step(float dt, double[] anchorQ, double[] anchorP, Vector3D camRight, Vector3D camUp)
    {
        Sim(Math.Min(dt, 0.1f));
        foreach (var e in _em)
        {
            var d = e.D; var pos = new Point3DCollection[NB]; var idx = new Int32Collection[NB]; var uv = new PointCollection[NB];
            for (int b = 0; b < NB; b++) { pos[b] = new Point3DCollection(); idx[b] = new Int32Collection(); uv[b] = new PointCollection(); }
            foreach (var p in e.Ps)
            {
                if (p.Age < 0) continue;
                float f = p.Age / p.Life; int b = Math.Min(NB - 1, (int)(f * NB));
                var lp = p.Pos;
                if (p.RevRate != 0) { double a = p.RevRate * p.Age * Math.PI * 2, c = Math.Cos(a), s = Math.Sin(a); double rx = lp[0] - d.Offset[0], ry = lp[1] - d.Offset[1]; lp = [d.Offset[0] + rx * c - ry * s, d.Offset[1] + rx * s + ry * c, lp[2]]; }
                var w = Rot(anchorQ, lp); double wx = anchorP[0] + w[0], wy = anchorP[1] + w[1], wz = anchorP[2] + w[2];
                double scale = p.Size0 * d.SizeAt(f);
                if (e.Mesh != null)
                {
                    var q = anchorQ;
                    // StartSpinRange = initial 3D rotation (turns) of the mesh: roll X, pitch Y, yaw Z (the drop_item cone points along local Z; pitch 0.25 lays it along +X, the flow direction)
                    double ax = p.SpinV[0] * Math.PI * 2, ay = p.SpinV[1] * Math.PI * 2, az = (p.SpinV[2] + p.SpinRate * p.Age) * Math.PI * 2;
                    double cx = Math.Cos(ax), sx = Math.Sin(ax), cy = Math.Cos(ay), sy = Math.Sin(ay), cz = Math.Cos(az), sz = Math.Sin(az);
                    int bi0 = pos[b].Count;
                    for (int i = 0; i + 2 < e.Mesh.Pos.Length; i += 3)
                    {
                        double x = e.Mesh.Pos[i] * scale, y = e.Mesh.Pos[i + 1] * scale, z = e.Mesh.Pos[i + 2] * scale;
                        double y1 = y * cx - z * sx, z1 = y * sx + z * cx;            // Rx
                        double x2 = x * cy + z1 * sy, z2 = -x * sy + z1 * cy;         // Ry
                        double x3 = x2 * cz - y1 * sz, y3 = x2 * sz + y1 * cz;        // Rz
                        var v = Rot(q, [x3, y3, z2]);
                        pos[b].Add(new Point3D(wx + v[0], wz + v[2], wy + v[1]));
                    }
                    foreach (var ix in e.Mesh.Idx) idx[b].Add(bi0 + ix);
                    continue;
                }
                var cpt = new Point3D(wx, wz, wy);   // UE (x,y,z) -> viewer (x,z,y)
                double half = scale * 0.5, ang2 = (p.Spin0 + p.SpinRate * p.Age) * Math.PI * 2, ca2 = Math.Cos(ang2), sa2 = Math.Sin(ang2);
                var rv = (camRight * ca2 + camUp * sa2) * half; var uvv = (camUp * ca2 - camRight * sa2) * half;
                int bi = pos[b].Count;
                pos[b].Add(cpt - rv - uvv); pos[b].Add(cpt + rv - uvv); pos[b].Add(cpt + rv + uvv); pos[b].Add(cpt - rv + uvv);
                double u0 = 0, v0 = 0, u1 = 1, v1 = 1;
                if (d.TexU * d.TexV > 1)
                {
                    int n = d.TexU * d.TexV, s0 = d.SubStart >= 0 ? d.SubStart : 0, s1 = d.SubEnd >= 0 ? d.SubEnd : n - 1;
                    int fr = Math.Clamp(s0 + (int)(f * (s1 - s0 + 1)), 0, n - 1); int col = fr % d.TexU, row = fr / d.TexU;
                    u0 = (double)col / d.TexU; u1 = (col + 1.0) / d.TexU; v0 = (double)row / d.TexV; v1 = (row + 1.0) / d.TexV;
                }
                uv[b].Add(new Point(u0, v1)); uv[b].Add(new Point(u1, v1)); uv[b].Add(new Point(u1, v0)); uv[b].Add(new Point(u0, v0));
                idx[b].Add(bi); idx[b].Add(bi + 1); idx[b].Add(bi + 2); idx[b].Add(bi); idx[b].Add(bi + 2); idx[b].Add(bi + 3);
            }
            for (int b = 0; b < NB; b++) { e.Geoms[b].Positions = pos[b]; if (e.Mesh == null) e.Geoms[b].TextureCoordinates = uv[b]; e.Geoms[b].TriangleIndices = idx[b]; }
        }
    }
}
