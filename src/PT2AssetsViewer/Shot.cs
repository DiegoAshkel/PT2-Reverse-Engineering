using System.IO;
using PT2PackageHarness.Meshes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PT2AssetsViewer;

// Headless verification: PT2AssetsViewer.exe --shot <pkgFile> <Class> <AssetName> <out.png> [sequenceName timeSeconds]
public partial class MainWindow
{
    async void RunShotIfRequested()
    {
        var a = Environment.GetCommandLineArgs().ToList(); int i = a.IndexOf("--shot");
        if (i < 0 || a.Count < i + 5) return;
        try
        {
            string path = a[i + 1], cls = a[i + 2], name = a[i + 3], outPng = a[i + 4];
            if (cls == "Char")
            {
                // --shot x Char <race> out.png [--set N] [--weapon Type:Name[:Bone]] [--weapon2 Type:Name[:Bone]] [--seq name t] [--yaw y p]
                string GetOpt(string n) { int k = a.IndexOf(n); return k >= 0 && k + 1 < a.Count ? a[k + 1] : ""; }
                BuildCharUi(); OnCharMode(this, new RoutedEventArgs());
                for (int w = 0; w < 200 && _charLast == null; w++) await Task.Delay(200);   // default race (TFH) load finishes first, otherwise it overwrites the requested race
                if (name != "TFH") { _charLast = null; _raceBox.SelectedItem = CharacterBuilder.RaceLabel(name); for (int w = 0; w < 200 && _charLast == null; w++) await Task.Delay(200); }
                for (int w = 0; w < 100 && (_charBusy || !(_curPath ?? "").Contains("ukx_" + name, StringComparison.OrdinalIgnoreCase)); w++) await Task.Delay(200);
                await Task.Delay(1500);
                if (GetOpt("--set") != "") { _setBox.SelectedItem = GetOpt("--set"); await Task.Delay(2500); }
                if (GetOpt("--only") != "") { var keep = GetOpt("--only").Split(','); for (int si = 0; si < _slotBox.Length; si++) if (!keep.Contains(CharacterBuilder.Slots[si])) _slotBox[si].SelectedIndex = 0; await Task.Delay(2500); }
                for (int wi = 0; wi < 2; wi++)
                {
                    var spec = GetOpt(wi == 0 ? "--weapon" : "--weapon2"); if (spec == "") continue;
                    var pr = spec.Split(':'); int ti = Array.FindIndex(CharacterBuilder.WeaponTypes, t => t.Pkg.Equals(pr[0], StringComparison.OrdinalIgnoreCase));
                    _wRows[wi].Type.SelectedIndex = ti + 1; await Task.Delay(3000);
                    if (pr.Length > 1 && pr[1] != "") _wRows[wi].Item.SelectedItem = pr[1];
                    if (pr.Length > 2) _wRows[wi].Bone.SelectedItem = pr[2];
                    await Task.Delay(2500);
                }
                int sq = a.IndexOf("--seq");
                if (sq >= 0 && _anim != null)
                {
                    int k = Array.FindIndex(_anim.Seqs, q => q.Name.Equals(a[sq + 1], StringComparison.OrdinalIgnoreCase));
                    if (k >= 0) { PlayBtn.IsChecked = false; SeqBox.SelectedIndex = k; _time = float.Parse(a[sq + 2], System.Globalization.CultureInfo.InvariantCulture); ApplyPose(); Frame(_skinned); }
                }
                int yw = a.IndexOf("--yaw"); if (yw >= 0) { _yaw = double.Parse(a[yw + 1], System.Globalization.CultureInfo.InvariantCulture); _pitch = double.Parse(a[yw + 2], System.Globalization.CultureInfo.InvariantCulture); UpdateCamera(); }
                string lk = GetOpt("--look"); if (lk != "") { var lp = a[a.IndexOf("--look") + 1].Split(','); var ci = System.Globalization.CultureInfo.InvariantCulture; _target = new System.Windows.Media.Media3D.Point3D(double.Parse(lp[0], ci), double.Parse(lp[1], ci), double.Parse(lp[2], ci)); _dist = double.Parse(lp[3], ci); UpdateCamera(); }
                string ag = GetOpt("--aging");
                if (ag != "")
                {
                    _agingBox.SelectedIndex = int.Parse(ag) - 3; await Task.Delay(4000);
                    for (int ii = 0; ii < 45; ii++) { ApplyPose(); StepAging(1f / 30f); }
                    File.WriteAllText(outPng + ".aging.txt", $"surfaces={_surf.Count} {string.Join("|", _surf.Select(q => q.s.Info))} particles={_fx.Sum(f => f.fx.ParticleCount)} instances={_fx.Count}\n" + StatusText.Text + "\n" + string.Join("\n", _fx.Take(1).SelectMany(q => q.fx.Defs).Select(d => { var l = new List<string>(); foreach (var f in new[] { 0.05f, 0.5f, 0.95f }) { d.ColorAt(f, out var r, out var g, out var b); l.Add($"f={f}: rgb=({r:F2},{g:F2},{b:F2}) a={d.AlphaAt(f):F2}"); } return $"{d.TexName} size={d.Size[0]}..{d.Size[1]} max={d.Max} life={d.Life[0]}..{d.Life[1]} useColor={d.UseColor} colors={d.Colors.Length} " + string.Join("; ", l); })));
                    if (a.Contains("--nofx")) { foreach (var f in _fx) _scene.Children.Remove(f.fx.Group); _fx.Clear(); }
                }
                int exi = a.IndexOf("--export");
                if (exi >= 0)
                {
                    var sl = Selection()!.Value; string dd = a[exi + 1]; var an = _anim; var rr = _root!;
                    var rep = await Task.Run(() => { Directory.CreateDirectory(dd); var res = CharacterBuilder.Build(sl.race, sl.pk, sl.parts, sl.weapons, new MaterialResolver(rr, dd)); return GltfSkinExporter.Write(res.Mesh, an, Path.Combine(dd, "c.gltf"), res.Tex, res.Blend, res.Alpha); });
                    File.WriteAllText(outPng + ".export.txt", rep);
                }
                PlayBtn.IsChecked = false; await Task.Delay(800); View3D.UpdateLayout();
                var rt2 = new RenderTargetBitmap((int)View3D.ActualWidth, (int)View3D.ActualHeight, 96, 96, PixelFormats.Pbgra32); rt2.Render(View3D);
                var en2 = new PngBitmapEncoder(); en2.Frames.Add(BitmapFrame.Create(rt2)); using (var f3 = File.Create(outPng)) en2.Save(f3);
                File.WriteAllText(outPng + ".txt", InfoBox.Text + "\n" + StatusText.Text + $"\ntarget={_target} radius={_radius:F2} dist={_dist:F2}");
                Application.Current.Shutdown(); return;
            }
            if (cls == "Fx")
            {
                BuildFxUi(); if (_root == null) _root = Environment.GetEnvironmentVariable("PT2_DATA");
                await EnsureFxPkg(); SetMode("3d"); _fxFilter.Text = ""; _fxMode = true;
                _fxAll = _fxPkg!.Exports.Where(x => x.ClassName == "Class").Select(x => x.Name).ToList();
                _fxClassBox.Items.Clear(); _fxClassBox.Items.Add(name); _fxClassBox.SelectedIndex = 0; await Task.Delay(3000);
                int yf = a.IndexOf("--yaw"); if (yf >= 0) { _yaw = double.Parse(a[yf + 1], System.Globalization.CultureInfo.InvariantCulture); _pitch = double.Parse(a[yf + 2], System.Globalization.CultureInfo.InvariantCulture); UpdateCamera(); }
                for (int ii = 0; ii < 60; ii++) StepFxPreview(1f / 30f);
                int exf = a.IndexOf("--export"); if (exf >= 0 && _fxDefs != null) File.WriteAllText(outPng + ".export.txt", FxExport.Export(_fxName, _fxDefs, FxTex, a[exf + 1], 50, LoadFxMesh));
                await Task.Delay(800); View3D.UpdateLayout();
                var rtf = new RenderTargetBitmap((int)View3D.ActualWidth, (int)View3D.ActualHeight, 96, 96, PixelFormats.Pbgra32); rtf.Render(View3D);
                var enf = new PngBitmapEncoder(); enf.Frames.Add(BitmapFrame.Create(rtf)); using (var f4 = File.Create(outPng)) enf.Save(f4);
                File.WriteAllText(outPng + ".txt", InfoBox.Text + "\n" + StatusText.Text);
                Application.Current.Shutdown(); return;
            }
            if (cls == "Map")
            {
                _curPath = path; EnterMapMode(path);
                int yi = a.IndexOf("--yaw"); if (yi >= 0) { _yaw = double.Parse(a[yi + 1], System.Globalization.CultureInfo.InvariantCulture); _pitch = double.Parse(a[yi + 2], System.Globalization.CultureInfo.InvariantCulture); }
                MapSkyChk.IsChecked = a.Contains("--sky"); MapTreeChk.IsChecked = a.Contains("--trees");
                await LoadMapAsync(); UpdateCamera();
                await Task.Delay(1500); View3D.UpdateLayout();
                var rt = new RenderTargetBitmap((int)View3D.ActualWidth, (int)View3D.ActualHeight, 96, 96, PixelFormats.Pbgra32); rt.Render(View3D);
                var en = new PngBitmapEncoder(); en.Frames.Add(BitmapFrame.Create(rt)); using (var f2 = File.Create(outPng)) en.Save(f2);
                File.WriteAllText(outPng + ".txt", InfoBox.Text + "\n" + HudText.Text);
                Application.Current.Shutdown(); return;
            }
            var pk = await GetPackage(path);
            _curPath = path; _curPkg = pk; _curExp = pk.Exports.First(x => x.ClassName == cls && x.Name == name);
            await ShowAsset(pk, _curExp, _selToken);
            if (a.Count > i + 6 && _anim != null)
            {
                int k = Array.FindIndex(_anim.Seqs, q => q.Name.Equals(a[i + 5], StringComparison.OrdinalIgnoreCase));
                if (k >= 0) { PlayBtn.IsChecked = false; SeqBox.SelectedIndex = k; _time = float.Parse(a[i + 6], System.Globalization.CultureInfo.InvariantCulture); ApplyPose(); }
            }
            PlayBtn.IsChecked = false;
            int oi = a.IndexOf("--out");
            if (oi >= 0) { var rep = await Task.Run(() => ExportOne(pk, _curExp, a[oi + 1], null, cls == "SkeletalMesh" ? _anim : null)); File.WriteAllText(outPng + ".export.txt", rep); }
            await Task.Delay(500);
            FrameworkElement el = View3D.Visibility == Visibility.Visible ? View3D : ImageHost;
            el.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, PixelFormats.Pbgra32); rtb.Render(el);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(outPng)) enc.Save(fs);
            File.WriteAllText(outPng + ".txt", InfoBox.Text);
        }
        catch (Exception ex) { File.WriteAllText(a[i + 4] + ".err", ex.ToString()); }
        Application.Current.Shutdown();
    }
}
