using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using PT2PackageHarness.Package;

namespace PT2AssetsViewer;

// "Efeitos de partículas": preview of any effect class of Priston2Effect.p without a character, with .effect export (RuniaTale format).
public partial class MainWindow
{
    bool _fxBuilt, _fxMode; FxInstance? _fxPreview; List<FxEmitter>? _fxDefs; string _fxName = "";
    readonly TextBox _fxFilter = new() { Width = 150, Text = "aging" };
    readonly ComboBox _fxClassBox = new() { Width = 220 };
    List<string> _fxAll = new();

    void BuildFxUi()
    {
        if (_fxBuilt) return; _fxBuilt = true;
        FxControls.Children.Add(new TextBlock { Text = Loc.T("Filter:"), Margin = new Thickness(8, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
        _fxFilter.TextChanged += (_, _) => FillFxList();
        FxControls.Children.Add(_fxFilter);
        FxControls.Children.Add(new TextBlock { Text = Loc.T("Effect:"), Margin = new Thickness(8, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
        _fxClassBox.SelectionChanged += async (_, _) => await ShowFxClass();
        FxControls.Children.Add(_fxClassBox);
        var rs = new Button { Content = Loc.T("Restart"), Margin = new Thickness(8, 0, 0, 0) }; rs.Click += async (_, _) => await ShowFxClass(); FxControls.Children.Add(rs);
        var ex = new Button { Content = Loc.T("Export .effect…"), Margin = new Thickness(8, 0, 0, 0) }; ex.Click += OnFxExport; FxControls.Children.Add(ex);
        var exa = new Button { Content = Loc.T("Export all in filter…"), Margin = new Thickness(8, 0, 0, 0) }; exa.Click += OnFxExportAll; FxControls.Children.Add(exa);
        FxControls.Children.Add(new TextBlock { Text = Loc.T("  RuniaTale format: particles_<effect>.effect + particles_tex/*.png"), Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center });
    }

    async Task<bool> EnsureFxPkg()
    {
        if (_fxPkg != null) return true; if (_root == null) { StatusText.Text = Loc.T("Select the Data folder first."); return false; }
        string? path = AgingFx.FindEffectPackage(_root); if (path == null) { StatusText.Text = Loc.T("Priston2Effect.p not found (Bin)."); return false; }
        StatusText.Text = Loc.T("Loading effects…"); _fxPkg = await GetPackage(path); return true;
    }

    async void OnFxMode(object s, RoutedEventArgs e)
    {
        BuildFxUi(); if (!await EnsureFxPkg()) return;
        ClearAging(); SetMode("3d"); _fxMode = true; _curExp = null; ExportBtn.IsEnabled = false; FxControls.Visibility = Visibility.Visible;
        var withEm = _fxPkg!.Exports.Where(x => x.ClassName.EndsWith("Emitter")).Select(x => x.Package).ToHashSet();
        _fxAll = _fxPkg.Exports.Where(x => x.ClassName == "Class" && withEm.Contains(x.Index + 1)).Select(x => x.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        FillFxList();
    }

    void FillFxList()
    {
        string f = _fxFilter.Text.Trim(); var l = _fxAll.Where(n => f.Length == 0 || n.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
        _fxClassBox.Items.Clear(); foreach (var n in l) _fxClassBox.Items.Add(n);
        StatusText.Text = Loc.F("{0} effect(s) of {1}", l.Count, _fxAll.Count);
        if (l.Count > 0) _fxClassBox.SelectedIndex = Math.Max(0, l.IndexOf("ClawAging19a"));
    }

    async Task ShowFxClass()
    {
        if (_fxClassBox.SelectedItem is not string cn || _fxPkg == null || _resolver == null) return;
        var defs = AgingFx.Load(_fxPkg, cn); if (defs == null) return;
        SetMode("3d"); _fxMode = true; ResetScene(); _skel = null; _stat = null; _fxName = cn; _fxDefs = defs;
        FxControls.Visibility = Visibility.Visible;
        var fx = await Task.Run(() => (FxInstance?)null);   // (instance is built on the UI thread: WPF freezables)
        _fxPreview = new FxInstance(defs, FxTex, LoadFxMesh); _scene.Children.Add(_fxPreview.Group);
        AddFxAxes();
        var info = new StringBuilder(Loc.F("{0}: {1} emitter(s)", cn, defs.Count) + (_fxPreview.Skipped > 0 ? Loc.F(", {0} not drawn: {1}", _fxPreview.Skipped, string.Join(", ", _fxPreview.SkippedWhy)) : "") + "\n");
        foreach (var d in defs) info.AppendLine($"  {d.Kind,-14} tex={d.TexName ?? d.MeshName,-16} max={d.Max,4} life={d.Life[0]:0.##}..{d.Life[1]:0.##}s size={d.Size[0]:0.##}..{d.Size[1]:0.##} {(d.Additive ? "additive" : "alpha")}{(d.TexU * d.TexV > 1 ? $" sprites {d.TexU}x{d.TexV}" : "")}{(d.Respawn ? "" : " one-shot")}");
        InfoBox.Text = info.ToString(); HudText.Text = cn;
        _yaw = 0.5; _pitch = 0.2; Frame([-110, -30, -110, 110, 150, 110]);
        _sw.Restart(); _lastTick = TimeSpan.Zero;
        StatusText.Text = cn;
    }

    void AddFxAxes()
    {
        var g = new MeshGeometry3D(); void Bar(Point3D a, Point3D b, double t) { int i = g.Positions.Count; var d = b - a; var n = Vector3D.CrossProduct(d, Math.Abs(d.Y) < 0.9 * d.Length ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0)); n.Normalize(); n *= t; foreach (var p in new[] { a - n, a + n, b + n, b - n }) g.Positions.Add(p); foreach (var k in new[] { 0, 1, 2, 0, 2, 3 }) g.TriangleIndices.Add(i + k); }
        Bar(new(-60, 0, 0), new(60, 0, 0), 0.4); Bar(new(0, 0, -60), new(0, 0, 60), 0.4);
        _scene.Children.Add(new GeometryModel3D(g, new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(70, 70, 80)))) { BackMaterial = new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(70, 70, 80))) });
    }

    void StepFxPreview(float dt)
    {
        if (_fxPreview == null) return;
        var look = Cam.LookDirection; look.Normalize(); var right = Vector3D.CrossProduct(look, Cam.UpDirection); right.Normalize(); var up = Vector3D.CrossProduct(right, look); up.Normalize();
        _fxPreview.Step(dt, [0, 0, 0, 1], [0, 0, 0], right, up);
    }

    async void OnFxExport(object s, RoutedEventArgs e)
    {
        if (_fxDefs == null) return;
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Destination folder (.effect + particles_tex)") }; if (d.ShowDialog() != true) return;
        string rep = FxExport.Export(_fxName, _fxDefs, FxTex, d.FolderName, 50, LoadFxMesh); StatusText.Text = Loc.F("Exported: {0}", d.FolderName); InfoBox.Text = rep; await Task.CompletedTask;
    }

    async void OnFxExportAll(object s, RoutedEventArgs e)
    {
        if (_fxPkg == null) return;
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Destination folder (all effects in the filter)") }; if (d.ShowDialog() != true) return;
        var names = _fxClassBox.Items.Cast<string>().ToList(); var sb = new StringBuilder(); int ok = 0;
        foreach (var n in names)
        {
            var defs = AgingFx.Load(_fxPkg, n); if (defs == null) continue;
            try { string r = FxExport.Export(n, defs, FxTex, d.FolderName, 50, LoadFxMesh); sb.AppendLine(r.Split('\n')[0]); ok++; } catch (Exception ex) { sb.AppendLine(n + ": " + ex.Message); }
            StatusText.Text = Loc.F("Exporting {0}/{1}…", ok, names.Count); await Task.Yield();
        }
        InfoBox.Text = sb.ToString(); StatusText.Text = Loc.F("{0} effect(s) exported to {1}", ok, d.FolderName);
    }
}
