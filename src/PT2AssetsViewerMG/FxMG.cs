using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PT2AssetsViewer;

namespace PT2AssetsViewerMG;

/// <summary>One running aging effect (all emitters of an effect class) for the MonoGame viewer: CPU particle simulation relative to the weapon's Aging
/// bone, drawn as camera-facing quads / transformed mesh copies with per-vertex colour and the emitter's real blend mode.</summary>
public sealed class FxRunner
{
    sealed class P { public float Age, Life, Size0, Spin0, SpinRate, RevRate, Mult0, Mult1, Mult2; public double[] SpinV = new double[3], Sz = new double[3], Pos = new double[3], Vel = new double[3]; }
    sealed class Em { public FxEmitter D = null!; public List<P> Ps = new(); public double Acc; public FxMesh? Mesh; public Texture2D? Tex; public bool Flip; }
    readonly List<Em> _em = new(); readonly Random _rnd = new(1234);
    public int Count => _em.Sum(e => e.Ps.Count(p => p.Age >= 0));
    public int Skipped; public List<string> SkippedWhy = new();
    /// <summary>Global multipliers applied to the mesh-emitter ("cone") alpha and size.</summary>
    public static Texture2D? White;
    public static float ConeAlpha = 0.2f, ConeScale = 0.6f;

    static readonly BlendState Add = new() { ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One, AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.One };
    static readonly BlendState Brighten = new() { ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceColor, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
    static readonly BlendState Darken = new() { ColorSourceBlend = Blend.Zero, ColorDestinationBlend = Blend.InverseSourceColor, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
    static readonly BlendState Alpha = new() { ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceAlpha, AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha };

    public FxRunner(List<FxEmitter> defs, Func<string?, string?, Texture2D?> spriteTex, Func<string?, string, (FxMesh? mesh, Texture2D? tex)> meshLoader)
    {
        foreach (var d in defs)
        {
            var em = new Em { D = d };
            if (d.Kind == "MeshEmitter")
            {
                if (d.MeshName == null) { Skipped++; continue; }
                (em.Mesh, em.Tex) = meshLoader(d.MeshPkg, d.MeshName);
                if (em.Mesh == null) { Skipped++; SkippedWhy.Add("mesh " + d.MeshPkg + "/" + d.MeshName); continue; }
                // The cone (drop_item) must fly along the particle velocity: when the emitter's pitch points it against +X travel, flip it.
                float vx = (d.Vel[0][0] + d.Vel[0][1]) / 2, pitch = (d.StartSpinVec[1][0] + d.StartSpinVec[1][1]) / 2;
                em.Flip = vx > 0 && pitch < 0;
            }
            else if (d.Kind != "SpriteEmitter" || d.TexName == null) { Skipped++; SkippedWhy.Add(d.Kind); continue; }
            else { em.Tex = spriteTex(d.TexPkg, d.TexName); if (em.Tex == null) { Skipped++; SkippedWhy.Add("tex " + d.TexName); continue; } }
            _em.Add(em);
        }
        for (int i = 0; i < 40; i++) Sim(0.05f);
    }

    float R(float[] r) => r[0] + (float)_rnd.NextDouble() * (r[1] - r[0]);

    void Spawn(Em e)
    {
        var d = e.D; var p = new P { Life = Math.Max(0.05f, R(d.Life)), Size0 = Math.Max(0.001f, R(d.Size)), Spin0 = R(d.StartSpin), SpinRate = d.Spin ? R(d.SpinsPerSec) : 0, RevRate = d.UseRevolution ? R(d.RevolutionZ) : 0 };
        p.Age = -Math.Max(0, R(d.InitialDelay));
        p.Mult0 = R(d.ColorMult[0]); p.Mult1 = R(d.ColorMult[1]); p.Mult2 = R(d.ColorMult[2]);
        if (d.Sphere)
        {
            double rad = R(d.SphereRadius), u = _rnd.NextDouble() * 2 - 1, th = _rnd.NextDouble() * Math.PI * 2, s = Math.Sqrt(1 - u * u);
            p.Pos = [d.Offset[0] + rad * s * Math.Cos(th), d.Offset[1] + rad * s * Math.Sin(th), d.Offset[2] + rad * u];
        }
        else p.Pos = [d.Offset[0] + R(d.LocRange[0]), d.Offset[1] + R(d.LocRange[1]), d.Offset[2] + R(d.LocRange[2])];
        p.Vel = [R(d.Vel[0]), R(d.Vel[1]), R(d.Vel[2])];
        p.SpinV = [R(d.StartSpinVec[0]), R(d.StartSpinVec[1]), R(d.StartSpinVec[2])];
        p.Sz = [R(d.SizeVec[0]), R(d.SizeVec[1]), R(d.SizeVec[2])];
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
            if (!d.Respawn) { if (e.Ps.Count == 0) for (int i = 0; i < d.Max; i++) Spawn(e); continue; }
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
    public static double[] QMul(double[] a, double[] b) =>
        [a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
         a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]];
    public static double[] RotQ(double[] q, double[] v) => Rot(q, v);

    static BlendState BlendFor(FxEmitter d) => d.DrawStyle switch { 5 => Darken, 6 => Brighten, 0 or 3 => Add, _ => Alpha };

    /// <summary>Simulates dt seconds and draws all emitters. anchorQ/anchorP: UE-space transform of the Aging anchor (relative coordinate system).</summary>
    public void Draw(GraphicsDevice gd, Effect fx, float dt, double[] anchorQ, double[] anchorP, Vector3 camRight, Vector3 camUp)
    {
        Sim(Math.Min(dt, 0.1f));
        var vs = new List<VertexPositionColorTexture>(); var ix = new List<int>();
        foreach (var e in _em)
        {
            var d = e.D; vs.Clear(); ix.Clear();
            foreach (var p in e.Ps)
            {
                if (p.Age < 0) continue;
                float f = p.Age / p.Life; d.ColorAt(f, out float cr, out float cg, out float cb);
                float al = d.AlphaAt(f), sc = d.SizeAt(f);
                cr *= p.Mult0; cg *= p.Mult1; cb *= p.Mult2;
                var lp = p.Pos;
                if (p.RevRate != 0) { double a = p.RevRate * p.Age * Math.PI * 2, c = Math.Cos(a), s = Math.Sin(a); double rx = lp[0] - d.Offset[0], ry = lp[1] - d.Offset[1]; lp = [d.Offset[0] + rx * c - ry * s, d.Offset[1] + rx * s + ry * c, lp[2]]; }
                var w = Rot(anchorQ, lp); double wx = anchorP[0] + w[0], wy = anchorP[1] + w[1], wz = anchorP[2] + w[2];   // UE -> viewer (x, z, y)
                if (e.Mesh != null)
                {
                    float ma = al * ConeAlpha; var col = new Color(Math.Clamp(cr, 0, 1), Math.Clamp(cg, 0, 1), Math.Clamp(cb, 0, 1), Math.Clamp(ma, 0, 1));
                    double sx = p.Sz[0] * sc * ConeScale, sy = p.Sz[1] * sc * ConeScale, sz = p.Sz[2] * sc * ConeScale;
                    double pitchSign = e.Flip ? -1 : 1;
                    double ax = p.SpinV[0] * Math.PI * 2, ay = p.SpinV[1] * pitchSign * Math.PI * 2, az = (p.SpinV[2] + p.SpinRate * p.Age) * Math.PI * 2;
                    double cx = Math.Cos(ax), sxn = Math.Sin(ax), cy = Math.Cos(ay), syn = Math.Sin(ay), cz = Math.Cos(az), szn = Math.Sin(az);
                    int b0 = vs.Count;
                    for (int i = 0, k = 0; i + 2 < e.Mesh.Pos.Length; i += 3, k++)
                    {
                        double x = e.Mesh.Pos[i] * sx, y = e.Mesh.Pos[i + 1] * sy, z = e.Mesh.Pos[i + 2] * sz;
                        double y1 = y * cx - z * sxn, z1 = y * sxn + z * cx;
                        double x2 = x * cy + z1 * syn, z2 = -x * syn + z1 * cy;
                        double x3 = x2 * cz - y1 * szn, y3 = x2 * szn + y1 * cz;
                        var v = Rot(anchorQ, [x3, y3, z2]);
                        var uv = e.Mesh.Uv != null && k * 2 + 1 < e.Mesh.Uv.Length ? new Vector2(e.Mesh.Uv[k * 2], e.Mesh.Uv[k * 2 + 1]) : Vector2.Zero;
                        vs.Add(new VertexPositionColorTexture(new Vector3((float)(wx + v[0]), (float)(wz + v[2]), (float)(wy + v[1])), col, uv));
                    }
                    foreach (var q in e.Mesh.Idx) ix.Add(b0 + q);
                    continue;
                }
                var colr = new Color(Math.Clamp(cr, 0, 1), Math.Clamp(cg, 0, 1), Math.Clamp(cb, 0, 1), Math.Clamp(al, 0, 1));
                var c0 = new Vector3((float)wx, (float)wz, (float)wy);
                float half = p.Size0 * sc * 0.5f; double ang = (p.Spin0 + p.SpinRate * p.Age) * Math.PI * 2, ca = Math.Cos(ang), sa = Math.Sin(ang);
                var rv = (camRight * (float)ca + camUp * (float)sa) * half; var uvv = (camUp * (float)ca - camRight * (float)sa) * half;
                float u0 = 0, v0 = 0, u1 = 1, v1 = 1;
                if (d.TexU * d.TexV > 1)
                {
                    int n = d.TexU * d.TexV, s0 = d.SubStart >= 0 ? d.SubStart : 0, s1 = d.SubEnd >= 0 ? d.SubEnd : n - 1;
                    int fr = Math.Clamp(s0 + (int)(f * (s1 - s0 + 1)), 0, n - 1), col = fr % d.TexU, row = fr / d.TexU;
                    u0 = (float)col / d.TexU; u1 = (col + 1f) / d.TexU; v0 = (float)row / d.TexV; v1 = (row + 1f) / d.TexV;
                }
                int bi = vs.Count;
                vs.Add(new(c0 - rv - uvv, colr, new Vector2(u0, v1))); vs.Add(new(c0 + rv - uvv, colr, new Vector2(u1, v1)));
                vs.Add(new(c0 + rv + uvv, colr, new Vector2(u1, v0))); vs.Add(new(c0 - rv + uvv, colr, new Vector2(u0, v0)));
                ix.AddRange([bi, bi + 1, bi + 2, bi, bi + 2, bi + 3]);
            }
            if (ix.Count == 0) continue;
            gd.BlendState = e.Mesh != null ? (d.DrawStyle == 6 ? Brighten : BlendFor(d)) : BlendFor(d);
            fx.Parameters["Tex"].SetValue(e.Tex ?? White); fx.CurrentTechnique.Passes[0].Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vs.ToArray(), 0, vs.Count, ix.ToArray(), 0, ix.Count / 3);
        }
    }
}
