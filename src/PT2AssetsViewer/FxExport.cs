using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PT2AssetsViewer;

/// <summary>Exports a PT2 aging/effect class (Priston2Effect.p) as a RuniaTale "particles_&lt;class&gt;.effect" (JSON v2) plus its PNG textures.
/// Axes: UE (x,y,z; Z up) -> effect (x,z,y; Y up); distances divided by <c>unit</c> (50 UE units per metre, as scripts/tools/effect_tools.py).</summary>
public static class FxExport
{
    /// <summary>Alpha of the exported cone trail relative to the file value (the cone is translucent in game; matches FxRunner.ConeAlpha in the MonoGame viewer).</summary>
    public static double ConeAlpha = 0.2;
    /// <summary>Size of the cone relative to the file value (same tuning as FxRunner.ConeScale).</summary>
    public static double ConeScale = 0.6;

    /// <summary>Soft round blob (radial falloff) used by the cone trail particles.</summary>
    static BitmapSource SoftTexture()
    {
        const int N = 64; var px = new byte[N * N * 4];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                double dx = (x + 0.5) / N * 2 - 1, dy = (y + 0.5) / N * 2 - 1, r = Math.Sqrt(dx * dx + dy * dy), a = r >= 1 ? 0 : Math.Pow(1 - r * r, 2);
                int i = (y * N + x) * 4; px[i] = px[i + 1] = px[i + 2] = 255; px[i + 3] = (byte)Math.Clamp(a * 255, 0, 255);
            }
        var b = BitmapSource.Create(N, N, 96, 96, PixelFormats.Bgra32, null, px, N * 4); b.Freeze(); return b;
    }

    static double Rd(double v) => Math.Round(v, 4);
    static double[] M(double[] ue) => [Rd(ue[0]), Rd(ue[2]), Rd(ue[1])];   // (x,y,z) -> (x,z,y)
    static string Safe(string s) => System.Text.RegularExpressions.Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9_]+", "_");

    /// <summary>Writes the effect and its textures into outDir; returns a report (one line per emitter, plus skipped ones).</summary>
    public static string Export(string className, List<FxEmitter> defs, Func<string?, string?, BitmapSource?> texLoader, string outDir, double unit = 50, Func<string?, string?, FxMesh?>? meshLoader = null)
    {
        Directory.CreateDirectory(outDir); string texDir = Path.Combine(outDir, "particles_tex"); var rep = new StringBuilder();
        var ems = new List<Dictionary<string, object>>(); var written = new HashSet<string>(); int idx = 0;
        foreach (var d in defs)
        {
            idx++;
            bool isMesh = d.Kind == "MeshEmitter"; FxMesh? fm = null;
            if (isMesh) { fm = d.MeshName == null ? null : meshLoader?.Invoke(d.MeshPkg, d.MeshName); if (fm == null) { rep.AppendLine($"  skipped: MeshEmitter {d.MeshName} (mesh not loaded)"); continue; } }
            else if (d.Kind != "SpriteEmitter" || d.TexName == null) { rep.AppendLine($"  ignorado: {d.Kind} {d.MeshName}"); continue; }
            var src = isMesh ? SoftTexture() : texLoader(d.TexPkg, d.TexName!); if (src == null) { rep.AppendLine($"  skipped: texture {d.TexPkg}/{d.TexName} not found"); continue; }
            Directory.CreateDirectory(texDir);
            string tn = isMesh ? "particles_soft" : "particles_" + Safe(d.TexName!); string texRel; var e = new Dictionary<string, object>();
            int frames = d.TexU * d.TexV;
            var fc = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0); int w = fc.PixelWidth, h = fc.PixelHeight; var px = new byte[w * h * 4]; fc.CopyPixels(px, w * 4, 0);
            if (d.Additive && !isMesh) { bool opaque = true; for (int i = 3; i < px.Length; i += 4) if (px[i] != 255) { opaque = false; break; } if (opaque) for (int i = 0; i < px.Length; i += 4) px[i + 3] = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])); }   // additive without alpha: brightness = alpha
            void Save(string file, byte[] data, int ww, int hh)
            {
                if (!written.Add(file)) return;
                var bmp = BitmapSource.Create(ww, hh, 96, 96, PixelFormats.Bgra32, null, data, ww * 4); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.Combine(texDir, file)); enc.Save(fs);
            }
            double meanLife = Math.Max(0.05, (d.Life[0] + d.Life[1]) / 2);
            if (frames > 1)
            {
                int fw = w / d.TexU, fh = h / d.TexV, s0 = d.SubStart >= 0 ? d.SubStart : 0, s1 = d.SubEnd >= 0 ? d.SubEnd : frames - 1;
                for (int k = s0; k <= s1; k++)
                {
                    var fp = new byte[fw * fh * 4]; int cx = (k % d.TexU) * fw, cy = (k / d.TexU) * fh;
                    for (int y = 0; y < fh; y++) Array.Copy(px, ((cy + y) * w + cx) * 4, fp, y * fw * 4, fw * 4);
                    Save($"{tn}_{k}.png", fp, fw, fh);
                }
                texRel = $"particles_tex/{tn}_%d.png";
                e["sequence"] = new Dictionary<string, object> { ["first"] = s0, ["count"] = s1 - s0 + 1, ["fps"] = Rd((s1 - s0 + 1) / meanLife), ["pivot"] = new[] { 0.5, 0.5 } };
            }
            else { Save(tn + ".png", px, w, h); texRel = $"particles_tex/{tn}.png"; }

            double sizeMean = (d.Size[0] + d.Size[1]) / 2 / unit;
            double coneLen = 0, coneW = 0;
            if (isMesh)
            {   // The cone (drop_item, tip along its local +Z, scaled per axis by StartSizeRange) is exported as a TRAIL: an invisible parent particle flies along the
                // flow (+X) and drops soft blobs that grow and fade with age, which draws a flame cone pointing forward (wide at the back, tip at the head),
                // independent of the camera (a billboard sprite cannot be aligned to a world axis).
                double ex = 0, ey = 0, mnz = double.MaxValue, mxz = double.MinValue;
                for (int i = 0; i + 2 < fm!.Pos.Length; i += 3) { ex = Math.Max(ex, Math.Abs(fm.Pos[i])); ey = Math.Max(ey, Math.Abs(fm.Pos[i + 1])); mnz = Math.Min(mnz, fm.Pos[i + 2]); mxz = Math.Max(mxz, fm.Pos[i + 2]); }
                double sx = (d.SizeVec[0][0] + d.SizeVec[0][1]) / 2, sy = (d.SizeVec[1][0] + d.SizeVec[1][1]) / 2, sz = (d.SizeVec[2][0] + d.SizeVec[2][1]) / 2;
                coneLen = (mxz - mnz) * sz / unit * ConeScale; coneW = Math.Max(ex * sx, ey * sy) * 2 / unit * ConeScale;
                sizeMean = 0.02;
            }
            e["name"] = isMesh ? $"Mesh{idx - 1}_{d.MeshName}_cone" : $"{d.Kind.Replace("Emitter", "")}{idx - 1}_{d.TexName}";
            e["space"] = "3D"; e["blendMode"] = d.Additive ? "Additive" : "Alpha"; e["lifetime"] = new[] { Rd(d.Life[0]), Rd(d.Life[1]) };
            e["maxParticles"] = d.Max;
            e["emissionRate"] = Rd(d.Max / meanLife);   // one-shot emitters (RespawnDeadParticles=false) are exported as continuous: the game re-creates the effect periodically
            e["position"] = M([d.Offset[0] / unit, d.Offset[1] / unit, d.Offset[2] / unit]);
            if (d.Sphere) e["shape"] = new Dictionary<string, object> { ["type"] = "sphere", ["radius"] = Rd(d.SphereRadius[1] / unit), ["inner"] = Rd(d.SphereRadius[0] / unit) };
            else e["positionVariance"] = M([(d.LocRange[0][1] - d.LocRange[0][0]) / 2 / unit, (d.LocRange[1][1] - d.LocRange[1][0]) / 2 / unit, (d.LocRange[2][1] - d.LocRange[2][0]) / 2 / unit]);
            e["velocity"] = new Dictionary<string, object>
            {
                ["min"] = M([d.Vel[0][0] / unit, d.Vel[1][0] / unit, d.Vel[2][0] / unit]), ["max"] = M([d.Vel[0][1] / unit, d.Vel[1][1] / unit, d.Vel[2][1] / unit]),
            };
            if (d.Accel[2] != 0) e["gravity"] = Rd(d.Accel[2] / unit);
            var sc = new List<double[]>();
            for (int k = 0; k <= 8; k++) { float t = k / 8f; sc.Add([Rd(t), Rd(sizeMean * (d.UseSize && d.Sizes.Length > 0 ? d.SizeAt(t) : 1))]); }
            e["sizeCurve"] = sc;
            e["size"] = new Dictionary<string, object> { ["start"] = sc[0][1], ["end"] = sc[^1][1], ["variance"] = Rd((d.Size[1] - d.Size[0]) / 2 / unit) };
            var cc = new List<double[]>();
            // ColorMultiplierRange (mean per channel; the mesh stand-in uses the R mean for all channels) and softer alpha for the mesh stand-in.
            // RuniaTale only has Additive/Alpha: PT2 "Darken" (DrawStyle 5, dst*(1-src): the black veins of +19) is approximated by Alpha with a near-black tint.
            float mR = (d.ColorMult[0][0] + d.ColorMult[0][1]) / 2, mG = isMesh ? mR : (d.ColorMult[1][0] + d.ColorMult[1][1]) / 2, mB = isMesh ? mR : (d.ColorMult[2][0] + d.ColorMult[2][1]) / 2;
            float amul = isMesh ? 0.6f : 1f, dk = d.DrawStyle == 5 ? 0.08f : 1f;
            for (int k = 0; k <= 8; k++) { float t = k / 8f; d.ColorAt(t, out float r, out float g, out float b); cc.Add([Rd(t), Rd(Math.Min(1, r * mR) * dk), Rd(Math.Min(1, g * mG) * dk), Rd(Math.Min(1, b * mB) * dk), Rd(d.AlphaAt(t) * amul)]); }
            var coneCols = cc.Select(r => (double[])r.Clone()).ToList();
            if (isMesh) foreach (var r in cc) r[4] = 0;   // the parent particle itself is invisible
            e["colorCurve"] = cc;
            e["color"] = new Dictionary<string, object> { ["start"] = cc[0][1..], ["end"] = cc[^1][1..] };
            if (d.Spin && (d.SpinsPerSec[0] != 0 || d.SpinsPerSec[1] != 0)) e["angularVelocity"] = new[] { Rd(d.SpinsPerSec[0] * Math.PI * 2), Rd(d.SpinsPerSec[1] * Math.PI * 2) };
            if (!isMesh && (d.StartSpin[0] != 0 || d.StartSpin[1] != 0)) e["rotationDeg"] = new[] { Rd(d.StartSpin[0] * 360), Rd(d.StartSpin[1] * 360) };
            if (d.InitialDelay[1] > 0) e["startDelay"] = Rd(d.InitialDelay[0]);
            if (d.CoordSystem == 1) e["simulation"] = "local";
            e["texture"] = texRel;
            ems.Add(e);
            if (isMesh)
            {
                string childName = e["name"] + "_trail"; double vx = Math.Max(0.5, (d.Vel[0][0] + d.Vel[0][1]) / 2 / unit);
                double life = Math.Clamp(coneLen / vx, 0.12, 1.0), peak = Math.Min(1.0, ConeAlpha * 1.75);   // overlapping additive blobs: a bit above the single-cone alpha
                e["emissionRate"] = Rd(Math.Min(d.Max, 24) / meanLife); e["maxParticles"] = Math.Min(d.Max, 24);
                e["trail"] = new Dictionary<string, object> { ["emitter"] = childName, ["rate"] = 25, ["inherit"] = 0.0 };
                var csz = new List<double[]>(); var ccc = new List<double[]>();
                for (int k = 0; k <= 8; k++)
                {
                    double t = k / 8.0, a = d.AlphaAt((float)t) * 0 + peak * (1 - t);   // brightest at the head, fading along the tail
                    csz.Add([Rd(t), Rd(coneW * (0.15 + 0.85 * t))]); var cr = coneCols[k]; ccc.Add([Rd(t), cr[1], cr[2], cr[3], Rd(a)]);
                }
                ems.Add(new Dictionary<string, object>
                {
                    ["name"] = childName, ["child"] = true, ["space"] = "3D", ["blendMode"] = "Additive", ["lifetime"] = new[] { Rd(life), Rd(life) },
                    ["maxParticles"] = 600, ["emissionRate"] = 0, ["position"] = new[] { 0.0, 0.0, 0.0 }, ["velocity"] = new Dictionary<string, object> { ["min"] = new[] { 0.0, 0.0, 0.0 }, ["max"] = new[] { 0.0, 0.0, 0.0 } },
                    ["sizeCurve"] = csz, ["size"] = new Dictionary<string, object> { ["start"] = csz[0][1], ["end"] = csz[^1][1], ["variance"] = 0.0 },
                    ["colorCurve"] = ccc, ["color"] = new Dictionary<string, object> { ["start"] = ccc[0][1..], ["end"] = ccc[^1][1..] },
                    ["simulation"] = "local", ["texture"] = texRel,
                });
                rep.AppendLine($"    + {childName}: cone de {coneLen:0.###} m x {coneW:0.###} m como rastro (vida {life:0.##}s, alfa {peak:0.##})");
            }
            rep.AppendLine($"  {e["name"]}{(isMesh ? " (mesh -> invisible parent + cone trail)" : "")}: max={d.Max} life={d.Life[0]:0.##}..{d.Life[1]:0.##}s {(d.Additive ? "additive" : d.DrawStyle == 5 ? "dark alpha (darken)" : "alpha")}{(frames > 1 ? $" sequence of {frames} frames" : "")}");
        }
        var root = new Dictionary<string, object>
        {
            ["version"] = 2, ["name"] = className, ["description"] = $"Exportado do PT2 (Priston2Effect.p {className})", ["loop"] = true, ["emitters"] = ems,
        };
        string file = Path.Combine(outDir, "particles_" + Safe(className) + ".effect");
        File.WriteAllText(file, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }) + "\n", new UTF8Encoding(false));
        return $"{file}: {ems.Count} emissor(es)\n" + rep;
    }
}
