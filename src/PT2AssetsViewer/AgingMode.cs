using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using PT2PackageHarness.Package;

namespace PT2AssetsViewer;

// Weapon aging particle effects (Priston2Effect.p emitter classes) attached to the weapons' "Aging" bone in the character view.
public partial class MainWindow
{
    PtPackage? _fxPkg; int _fxToken; bool _fxWorldAxes;
    readonly List<(FxInstance fx, CharacterBuilder.FxAnchor a)> _fx = new();

    readonly List<(AgingSurface s, int model, string? tex, string alpha)> _surf = new(); double _surfT, _surfLast;

    void ClearAging()
    {
        foreach (var f in _fx) _scene.Children.Remove(f.fx.Group); _fx.Clear();
        foreach (var (_, m, tex, alpha) in _surf) if (m < _models.Count) { _models[m].Material = MakeMaterial(tex, alpha, TexChk.IsChecked == true); _models[m].BackMaterial = _models[m].Material; }
        _surf.Clear();
    }

    /// <summary>Animated surface veins on the weapon materials (levels 4-10).</summary>
    void BuildSurface(int level, CharacterBuilder.Result res)
    {
        if (AgingSurface.LetterFor(level) is not char L || _root == null || _resolver == null) return;
        string? path = Directory.EnumerateFiles(_root, "EffectTextureA.ptt", SearchOption.AllDirectories).FirstOrDefault(); if (path == null) return;
        var pk = PtPackage.Load(path); int n = 0; string? err = null;
        foreach (var (type, first, count) in res.WeaponMats)
            for (int m = first; m < first + count && m < res.Tex.Length; m++)
            {
                if (res.Tex[m] == null || !_matModel.TryGetValue(m, out int mi)) continue;
                try
                {
                    var surf = new AgingSurface(pk, L, name => { string? rel = _resolver.ResolveNamed("EffectTextureA", name); return rel == null ? null : LoadTex(rel, "BLEND"); });
                    _surf.Add((surf, mi, res.Tex[m], ModeStr(res.Alpha[m].Item1, res.Alpha[m].Item2)));
                    var br = new ImageBrush(surf.Bitmap) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 1, 1), ViewportUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
                    var grp = new MaterialGroup(); grp.Children.Add(_models[mi].Material); grp.Children.Add(new EmissiveMaterial(br)); _models[mi].Material = grp; _models[mi].BackMaterial = grp; n++;
                }
                catch (Exception ex) { err = ex.Message; }
            }
        StatusText.Text = Loc.F("Aging +{0}: surface layer {1} on {2} material(s)", level, L, n) + (err != null ? Loc.F(" (error: {0})", err) : "");
    }

    async void RebuildAging()
    {
        ClearAging(); int token = ++_fxToken;
        int li = _agingBox.SelectedIndex - 1; var res = _charLast;
        if (li < 0 || res == null || _root == null || _resolver == null) return;
        int level = AgingFx.Levels[li]; string root = _root;
        BuildSurface(level, res);
        if (res.Anchors.Count == 0) return;
        try
        {
            if (_fxPkg == null)
            {
                string? path = AgingFx.FindEffectPackage(root); if (path == null) { StatusText.Text = Loc.T("Priston2Effect.p not found (Bin)."); return; }
                StatusText.Text = Loc.T("Loading effects…"); _fxPkg = await GetPackage(path);
            }
            if (token != _fxToken) return;
            var made = new List<(FxInstance, CharacterBuilder.FxAnchor)>(); int skipped = 0; var missing = new List<string>();
            foreach (var a in res.Anchors)
            {
                string? pre = AgingFx.Prefix(a.Type); if (pre == null) continue;
                string cn = pre == "Shield" ? $"ShieldAging{level}a" : $"{pre}Aging{level}a";
                var defs = AgingFx.Load(_fxPkg, cn); if (defs == null) { missing.Add(cn); continue; }
                var fx = new FxInstance(defs, FxTex, LoadFxMesh);
                skipped += fx.Skipped; foreach (var w in fx.SkippedWhy) if (!missing.Contains(w)) missing.Add(w); made.Add((fx, a));
            }
            if (token != _fxToken) return;
            foreach (var (fx, a) in made) { _fx.Add((fx, a)); _scene.Children.Add(fx.Group); }
            StatusText.Text = made.Count == 0 ? Loc.F("Aging +{0}: no effect class ({1})", level, string.Join(", ", missing)) : Loc.F("Aging +{0}: {1} effect(s), {2} emitter(s) not drawn ({3}).", level, made.Count, skipped, string.Join(", ", missing));
            StepAging(0.016f);
        }
        catch (Exception ex) { StatusText.Text = Loc.F("Aging failed: {0}", ex.Message); }
    }

    /// <summary>Raw effect texture (Bgra, straight alpha) by package and name; tries the texture package of the import, then EffectTextureA/B.</summary>
    BitmapSource? FxTex(string? pkg, string? name)
    {
        if (name == null || _resolver == null) return null;
        foreach (var r in new[] { pkg, "EffectTextureA", "EffectTextureB" })
        {
            if (r == null) continue; string? rel = _resolver.ResolveNamed(r, name);
            if (rel != null) return LoadTex(rel, "BLEND");
        }
        return null;
    }

    readonly Dictionary<string, FxMesh?> _fxMeshes = new();
    FxMesh? LoadFxMesh(string? pkg, string name)
    {
        string key = pkg + "/" + name; if (_fxMeshes.TryGetValue(key, out var c)) return c;
        FxMesh? r = null;
        try
        {
            foreach (var pn in new[] { pkg, "EffectMesh", "EffectMesh_a", "EffectEnvMesh_A" })
            {
                if (pn == null) continue;
                string? path = Directory.EnumerateFiles(_root!, pn + ".pts", SearchOption.AllDirectories).FirstOrDefault(); if (path == null) continue;
                var pk = PtPackage.Load(path); var e = pk.Exports.FirstOrDefault(x => x.ClassName == "StaticMesh" && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (e == null) continue;
                var m = PT2PackageHarness.Meshes.PtStaticMesh.Read(pk, e); var idx = new List<int>();
                foreach (var sec in m.Sections) { if (sec.IsStrip != 0) continue; for (int t = 0; t < sec.NumPrimitives; t++) { int b = sec.FirstIndex + t * 3; if (b + 2 >= m.Indices.Length) break; idx.Add(m.Indices[b]); idx.Add(m.Indices[b + 1]); idx.Add(m.Indices[b + 2]); } }
                r = new FxMesh(m.Positions.ToArray(), idx.ToArray()); break;
            }
        }
        catch { }
        _fxMeshes[key] = r; return r;
    }

    static double[] QMulA(double[] a, double[] b) =>
        [a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
         a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]];

    static double[] RotA(double[] q, double[] v)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
        return [v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx)];
    }

    void StepAging(float dt)
    {
        if (_surf.Count > 0) { _surfT += dt; if (_surfT - _surfLast >= 0.05) { _surfLast = _surfT; foreach (var (sf, _, _, _) in _surf) sf.Update(_surfT); } }
        if (_fx.Count == 0 || _pose == null) return;
        var look = Cam.LookDirection; look.Normalize();
        var right = Vector3D.CrossProduct(look, Cam.UpDirection); right.Normalize();
        var up = Vector3D.CrossProduct(right, look); up.Normalize();
        foreach (var (fx, a) in _fx)
        {
            var (q, p) = _pose.CurrentWorld(a.Bone); var off = RotA(q, a.Pos);
            fx.Step(dt, _fxWorldAxes ? [0, 0, 0, 1] : QMulA(q, a.Quat), [p[0] + off[0], p[1] + off[1], p[2] + off[2]], right, up);   // relative coordinate system: particle space follows the bone (position + rotation). World-aligned axes were tried and are wrong (the glow must trail along the blade)
        }
    }
}
