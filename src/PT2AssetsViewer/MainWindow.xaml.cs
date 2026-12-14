using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Microsoft.Win32;
using PT2PackageHarness.Audio;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2AssetsViewer;

public record FileTag(string Path);
public record GroupTag(string Path, string ClassName);
public record AssetTag(string Path, int Index);

public partial class MainWindow : Window
{
    static readonly string[] Exts = [".ptt", ".pts", ".ptk", ".ptm", ".pta"];
    string? _root;
    readonly Dictionary<string, PtPackage> _pkgs = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> _pkgOrder = new();
    readonly string _cache = Path.Combine(Path.GetTempPath(), "PT2AssetsViewer", "cache");
    MaterialResolver? _resolver;
    CancellationTokenSource? _cts;
    int _selToken;

    // current selection
    string? _curPath; PtPackage? _curPkg; PtExport? _curExp;
    PtTexture? _curTex; byte[]? _curSound; System.Media.SoundPlayer? _player;

    // 3D state
    readonly Model3DGroup _scene = new();
    PtSkeletalMesh? _skel; PtStaticMesh? _stat; SkinPose? _pose;
    List<PtMeshAnimation> _anims = new(); PtMeshAnimation? _anim; int _seq = -1; float _time, _dur;
    readonly List<MeshGeometry3D> _geoms = new(); readonly List<int[]> _geomWedges = new(); readonly List<GeometryModel3D> _models = new();
    readonly List<(string? tex, string alpha)> _geomMat = new();
    float[] _skinned = [];
    float[] _statPos = [];
    GeometryModel3D? _boneModel;
    double _yaw = 0.6, _pitch = 0.3, _dist = 5, _radius = 1; Point3D _target;
    Point _last; bool _rot, _pan; bool _updatingSlider;
    readonly Stopwatch _sw = new(); TimeSpan _lastTick;
    readonly Dictionary<(string, string), BitmapSource> _bmpCache = new();
    PtMeshAnimation? _gridAnim;

    public MainWindow()
    {
        InitializeComponent(); LocWpf.Translate(this);
        SceneVisual.Content = _scene;
        CompositionTarget.Rendering += OnFrame;
        PreviewKeyDown += (_, k) => { if (!(Keyboard.FocusedElement is TextBox)) _keys.Add(k.Key); };
        PreviewKeyUp += (_, k) => _keys.Remove(k.Key);
        Deactivated += (_, _) => _keys.Clear();
        Loaded += (_, _) => ImageHost.SizeChanged += (_, _) => ApplyZoom();
        Directory.CreateDirectory(_cache);
        Loaded += (_, _) => { if (PT2PackageHarness.GameLocation.FindDataDir(ArgValue("--root")) is { } dataDir) SetRoot(dataDir); RunShotIfRequested(); };
        Closing += (_, _) => { _player?.Stop(); };
    }

    // ------------------------------------------------------------------ tree
    void OnBrowse(object s, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = Loc.T("PT2 Data folder") };
        if (d.ShowDialog() == true)
        {
            var data = PT2PackageHarness.GameLocation.FindDataDir(d.FolderName) ?? d.FolderName;   // accepts the game folder or the Data folder
            SetRoot(data); PT2PackageHarness.GameLocation.Save(data);                               // remembered for the next run
        }
    }

    static string? ArgValue(string name) { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    void SetRoot(string root)
    {
        _root = root; RootText.Text = root; _pkgs.Clear(); _pkgOrder.Clear();
        _resolver = new MaterialResolver(root, _cache);
        BuildTree();
    }

    void OnFilterChanged(object s, TextChangedEventArgs e) { if (_root != null) BuildTree(); }

    string Filter => FilterBox.Text.Trim();

    void BuildTree()
    {
        Tree.Items.Clear();
        if (_root == null) return;
        var files = Directory.EnumerateFiles(_root, "*.*", SearchOption.AllDirectories)
            .Where(f => Exts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        string flt = Filter;
        foreach (var grp in files.GroupBy(f => Path.GetRelativePath(_root, Path.GetDirectoryName(f)!)))
        {
            var top = new TreeViewItem { Header = (grp.Key == "." ? "(raiz)" : grp.Key), Foreground = Brushes.Gainsboro, FontWeight = FontWeights.SemiBold };
            foreach (var f in grp)
            {
                bool nameHit = flt.Length == 0 || Path.GetFileName(f).Contains(flt, StringComparison.OrdinalIgnoreCase);
                bool expHit = flt.Length > 0 && _pkgs.TryGetValue(f, out var lp) && lp.Exports.Any(x => x.Name.Contains(flt, StringComparison.OrdinalIgnoreCase));
                if (!nameHit && !expHit) continue;
                var fi = new TreeViewItem { Header = $"{Path.GetFileName(f)}  ({new FileInfo(f).Length / 1048576.0:0.0} MB)", Tag = new FileTag(f), Foreground = Brushes.Gainsboro };
                fi.Items.Add(new TreeViewItem { Header = "…" });
                fi.Expanded += OnNodeExpanded;
                top.Items.Add(fi);
                if (expHit) { PopulateFile(fi); fi.IsExpanded = true; }
            }
            if (top.Items.Count > 0) { top.IsExpanded = flt.Length > 0; Tree.Items.Add(top); }
        }
        StatusText.Text = Loc.F("{0} packages in {1}", files.Count, _root);
    }

    async void OnNodeExpanded(object s, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TreeViewItem ti || !ReferenceEquals(s, ti)) return;
        if (ti.Items.Count == 1 && ti.Items[0] is TreeViewItem ph && ph.Header as string == "…")
        {
            if (ti.Tag is FileTag ft)
            {
                ph.Header = Loc.T("loading…");
                try { await GetPackage(ft.Path); ti.Items.Clear(); PopulateFile(ti); }
                catch (Exception ex) { ph.Header = Loc.F("Error: {0}", ex.Message); }
            }
            else if (ti.Tag is GroupTag gt) { ti.Items.Clear(); PopulateGroup(ti, gt); }
        }
        e.Handled = true;
    }

    void PopulateFile(TreeViewItem fi)
    {
        var ft = (FileTag)fi.Tag; var pk = _pkgs[ft.Path]; fi.Items.Clear();
        foreach (var g in pk.Exports.GroupBy(x => x.ClassName).OrderByDescending(g => g.Count()))
        {
            var gi = new TreeViewItem { Header = $"{g.Key}  ({g.Count()})", Tag = new GroupTag(ft.Path, g.Key), Foreground = Brushes.LightSteelBlue };
            gi.Items.Add(new TreeViewItem { Header = "…" });
            gi.Expanded += OnNodeExpanded;
            fi.Items.Add(gi);
            if (Filter.Length > 0 && g.Any(x => x.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase))) { gi.Items.Clear(); PopulateGroup(gi, (GroupTag)gi.Tag); gi.IsExpanded = true; }
        }
    }

    void PopulateGroup(TreeViewItem gi, GroupTag gt)
    {
        var pk = _pkgs[gt.Path]; string flt = Filter;
        foreach (var x in pk.Exports.Where(x => x.ClassName == gt.ClassName && (flt.Length == 0 || x.Name.Contains(flt, StringComparison.OrdinalIgnoreCase))))
            gi.Items.Add(new TreeViewItem { Header = x.Name, Tag = new AssetTag(gt.Path, x.Index), Foreground = Brushes.Gainsboro });
    }

    readonly Dictionary<string, Task<PtPackage>> _loading = new(StringComparer.OrdinalIgnoreCase);
    async Task<PtPackage> GetPackage(string path)
    {
        if (_pkgs.TryGetValue(path, out var p)) return p;
        if (!_loading.TryGetValue(path, out var t))
        {
            StatusText.Text = Loc.F("Loading {0}…", Path.GetFileName(path));
            _loading[path] = t = Task.Run(() => PtPackage.Load(path));
        }
        PtPackage r;
        try { r = await t; }
        finally { _loading.Remove(path); }
        _pkgs[path] = r; _pkgOrder.Remove(path); _pkgOrder.Add(path);
        while (_pkgOrder.Count > 12) { var old = _pkgOrder[0]; _pkgOrder.RemoveAt(0); if (old != _curPath) _pkgs.Remove(old); }
        StatusText.Text = Path.GetFileName(path) + ": " + r.Exports.Length + " exports";
        return r;
    }

    async void OnTreeSelected(object s, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Tree.SelectedItem is not TreeViewItem ti) return;
        int token = ++_selToken;
        try
        {
            if (ti.Tag is AssetTag at)
            {
                var pk = await GetPackage(at.Path); if (token != _selToken) return;
                _curPath = at.Path; _curPkg = pk; _curExp = pk.Exports[at.Index];
                ExportBtn.IsEnabled = true; ExportPkgBtn.IsEnabled = true;
                await ShowAsset(pk, _curExp, token);
            }
            else if (ti.Tag is FileTag ft)
            {
                var pk = await GetPackage(ft.Path); if (token != _selToken) return;
                _curPath = ft.Path; _curPkg = pk; _curExp = null; ExportBtn.IsEnabled = false; ExportPkgBtn.IsEnabled = true;
                SetMode("none"); StopSound();
                if (ft.Path.EndsWith(".ptm", StringComparison.OrdinalIgnoreCase)) EnterMapMode(ft.Path);
                var sb = new StringBuilder($"{Path.GetFileName(ft.Path)}\nversion {pk.Version}/{pk.Licensee}  names={pk.Names.Length} imports={pk.Imports.Length} exports={pk.Exports.Length}\n\n");
                foreach (var g in pk.Exports.GroupBy(x => x.ClassName).OrderByDescending(g => g.Count())) sb.AppendLine($"{g.Key,-22} {g.Count(),6}  {g.Sum(x => (long)x.Size) / 1024} KB");
                InfoBox.Text = sb.ToString();
            }
        }
        catch (Exception ex) { InfoBox.Text = "ERROR: " + ex; StatusText.Text = Loc.F("Error: {0}", ex.Message); }
    }

    // ------------------------------------------------------------------ preview
    void SetMode(string mode)
    {
        MapControls.Visibility = Visibility.Collapsed; CharControls.Visibility = Visibility.Collapsed; FxControls.Visibility = Visibility.Collapsed; _fxMode = false; _fxPreview = null;
        ImageHost.Visibility = mode == "image" ? Visibility.Visible : Visibility.Collapsed;
        View3D.Visibility = mode == "3d" ? Visibility.Visible : Visibility.Collapsed;
        GridHost.Visibility = mode == "grid" ? Visibility.Visible : Visibility.Collapsed;
        SoundHost.Visibility = mode == "sound" ? Visibility.Visible : Visibility.Collapsed;
        Controls.Visibility = mode == "image" || mode == "3d" ? Visibility.Visible : Visibility.Collapsed;
        if (mode != "3d") { _skel = null; _stat = null; }
        bool img = mode == "image", d3 = mode == "3d", sk = d3 && _skel != null;
        foreach (var c in new UIElement[] { MipLabel, MipBox, AlphaChk, ZoomLabel, ZoomBox }) c.Visibility = img ? Visibility.Visible : Visibility.Collapsed;
        TexChk.Visibility = d3 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var c in new UIElement[] { BonesChk, AnimLabel, AnimSetBox, SeqBox, PlayBtn, TimeSlider, SpeedBox }) c.Visibility = sk ? Visibility.Visible : Visibility.Collapsed;
    }

    async Task ShowAsset(PtPackage pk, PtExport e, int token)
    {
        StopSound();
        var info = new StringBuilder($"[{e.Index}] {e.ClassName} {e.Name}\npacote: {Path.GetFileName(_curPath!)}   offset={e.Offset} size={e.Size}\n");
        switch (e.ClassName)
        {
            case "Texture": ShowTexture(pk, e, info); break;
            case "StaticMesh": await ShowStaticMesh(pk, e, info); break;
            case "SkeletalMesh": await ShowSkeletal(pk, e, info, null); break;
            case "MeshAnimation": ShowAnimation(pk, e, info); break;
            case "Sound": ShowSound(pk, e, info); break;
            default:
                SetMode("none");
                info.AppendLine("\n(no viewer for this class; showing the first bytes)\n");
                var n = Math.Min(512, e.Size); var sp = pk.Data.AsSpan(e.Offset, n);
                for (int i = 0; i < n; i += 16) { info.Append($"{i:x4}: "); for (int k = i; k < Math.Min(n, i + 16); k++) info.Append($"{sp[k]:x2} "); info.AppendLine(); }
                break;
        }
        if (token == _selToken) InfoBox.Text = info.ToString();
    }

    // ---- textures
    void ShowTexture(PtPackage pk, PtExport e, StringBuilder info)
    {
        SetMode("image");
        _curTex = PtTexture.Read(pk, e);
        info.AppendLine($"format={_curTex.Format}  mips={_curTex.Mips.Count}  {_curTex.Mips[0].USize}x{_curTex.Mips[0].VSize}");
        foreach (var kv in _curTex.Properties) info.AppendLine($"  {kv.Key} = {(kv.Value.Length > 60 ? kv.Value[..60] + "…" : kv.Value)}");
        MipBox.Items.Clear();
        for (int i = 0; i < _curTex.Mips.Count; i++) MipBox.Items.Add($"{i}: {_curTex.Mips[i].USize}x{_curTex.Mips[i].VSize}");
        MipBox.SelectedIndex = 0;
    }

    void OnMipChanged(object s, SelectionChangedEventArgs e) => RenderTexture();
    void OnAlphaChanged(object s, RoutedEventArgs e) => RenderTexture();
    void OnZoomChanged(object s, SelectionChangedEventArgs e) => ApplyZoom();

    void RenderTexture()
    {
        if (_curTex == null || MipBox.SelectedIndex < 0) return;
        var m = _curTex.Mips[MipBox.SelectedIndex];
        var rgba = TexDecoder.ToRgba(_curTex.Format, m.USize, m.VSize, m.Data, _curTex.Palette);
        if (rgba == null) { Img.Source = null; StatusText.Text = Loc.F("no decoder for format: {0}", _curTex.Format); return; }
        var bgra = new byte[rgba.Length]; bool a = AlphaChk.IsChecked == true;
        for (int i = 0; i < rgba.Length; i += 4) { bgra[i] = rgba[i + 2]; bgra[i + 1] = rgba[i + 1]; bgra[i + 2] = rgba[i]; bgra[i + 3] = a ? rgba[i + 3] : (byte)255; }
        var bs = BitmapSource.Create(m.USize, m.VSize, 96, 96, PixelFormats.Bgra32, null, bgra, m.USize * 4); bs.Freeze();
        Img.Source = bs; ApplyZoom();
    }

    void ApplyZoom()
    {
        if (Img.Source is not BitmapSource bs) return;
        double[] z = [0, .25, .5, 1, 2]; int i = Math.Max(0, ZoomBox.SelectedIndex);
        if (i == 0)
        {
            double f = Math.Min(Math.Max(100, ImageHost.ActualWidth - 20) / bs.PixelWidth, Math.Max(100, ImageHost.ActualHeight - 20) / bs.PixelHeight);
            f = Math.Min(f, 8); Img.Width = bs.PixelWidth * f; Img.Height = bs.PixelHeight * f;
        }
        else { Img.Width = bs.PixelWidth * z[i]; Img.Height = bs.PixelHeight * z[i]; }
        Img.Stretch = Stretch.Fill;
    }

    // ---- sound
    void ShowSound(PtPackage pk, PtExport e, StringBuilder info)
    {
        SetMode("sound");
        var s = PtSound.Read(pk, e); _curSound = s.Data;
        info.AppendLine($"type={s.FileType}  {s.Data.Length} bytes");
        if (s.Data.Length > 44 && s.Data[0] == 'R' && s.Data[1] == 'I')
        {
            int ch = BitConverter.ToInt16(s.Data, 22), sr = BitConverter.ToInt32(s.Data, 24), bps = BitConverter.ToInt16(s.Data, 34), br = BitConverter.ToInt32(s.Data, 28);
            info.AppendLine($"WAV: {ch} channel(s), {sr} Hz, {bps} bits" + (br > 0 ? $", ~{(s.Data.Length - 44.0) / br:0.00}s" : ""));
        }
    }
    void OnPlaySound(object s, RoutedEventArgs e)
    {
        if (_curSound == null) return;
        try { StopSound(); _player = new System.Media.SoundPlayer(new MemoryStream(_curSound)); _player.Play(); }
        catch (Exception ex) { StatusText.Text = Loc.F("cannot play: {0}", ex.Message); }
    }
    void OnStopSound(object s, RoutedEventArgs e) => StopSound();
    void StopSound() { try { _player?.Stop(); } catch { } _player = null; }

    // ---- animation table
    void ShowAnimation(PtPackage pk, PtExport e, StringBuilder info)
    {
        var a = PtMeshAnimation.Read(pk, e);
        info.AppendLine($"bones={a.BoneNames.Length}  sequences={a.Seqs.Length}");
        _gridAnim = null;
        SeqGrid.ItemsSource = a.Seqs.Select((q, i) => new { Idx = i, Name = q.Name, Frames = q.Frames, Rate = q.Rate, Duration = q.Rate > 0 ? Math.Round(q.Frames / q.Rate, 3) : 0, Notifies = q.Notifys.Length, Groups = string.Join('|', q.Groups) }).ToList();
        _gridAnim = a;
        SetMode("grid");
        int n = pk.Exports.Count(x => x.ClassName == "SkeletalMesh");
        info.AppendLine(n > 0 ? $"{n} SkeletalMesh in the package — select a row to preview it on a compatible mesh." : "no SkeletalMesh in this package (the mesh that uses this animation is in another package — see animations_catalog.csv).");
    }

    async void OnSeqGridSelected(object s, SelectionChangedEventArgs e)
    {
        if (_gridAnim == null || _curPkg == null || SeqGrid.SelectedIndex < 0) return;
        int idx = SeqGrid.SelectedIndex; var pk = _curPkg; var ga = _gridAnim;
        var names = ga.BoneNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        PtExport? best = null;
        foreach (var me in pk.Exports.Where(x => x.ClassName == "SkeletalMesh"))
        {
            var m = await Task.Run(() => { try { return PtSkeletalMesh.Read(pk, me); } catch { return null; } });
            if (m != null && m.Bones.Length > 0 && m.Bones.All(b => names.Contains(b.Name))) { best = me; break; }
        }
        if (best == null) { StatusText.Text = Loc.T("no compatible mesh in this package"); return; }
        var info = new StringBuilder($"preview of {ga.Name}/{ga.Seqs[idx].Name} on {best.Name}\n");
        await ShowSkeletal(pk, best, info, (ga.Name, idx));
        InfoBox.Text = info.ToString();
    }

    // ------------------------------------------------------------------ 3D
    public static string ModeStr(string mode, float cut) => mode == "MASK" ? "MASK:" + cut.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : mode;

    BitmapSource? LoadTex(string rel, string mode)
    {
        string full = Path.IsPathRooted(rel) ? rel : Path.Combine(_cache, rel.Replace('/', '\\'));
        if (_bmpCache.TryGetValue((full, mode), out var c)) return c;
        if (!File.Exists(full)) return null;
        try
        {
            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(full); bi.EndInit();
            BitmapSource r = bi;
            if (mode == "OPAQUE") r = new FormatConvertedBitmap(bi, PixelFormats.Bgr32, null, 0);
            else if (mode.StartsWith("MASK"))
            {
                // WPF has no alpha test: bake it (alpha >= cutoff -> opaque, else transparent)
                float cut = 0.5f; var parts = mode.Split(':'); if (parts.Length > 1) float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out cut);
                byte thr = (byte)Math.Clamp((int)Math.Round(cut * 255), 1, 255);
                var fc = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
                int w = fc.PixelWidth, h = fc.PixelHeight; var px = new byte[w * h * 4]; fc.CopyPixels(px, w * 4, 0);
                BleedColor(px, w, h, thr);
                for (int i = 3; i < px.Length; i += 4) px[i] = px[i] >= thr ? (byte)255 : (byte)0;
                r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            }
            else if (mode == "BLEND")
            {
                var fc = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
                int w = fc.PixelWidth, h = fc.PixelHeight; var px = new byte[w * h * 4]; fc.CopyPixels(px, w * 4, 0);
                BleedColor(px, w, h, 16);
                r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            }
            r.Freeze(); _bmpCache[(full, mode)] = r; if (_bmpCache.Count > 400) _bmpCache.Clear();
            return r;
        }
        catch { return null; }
    }

    /// <summary>Spreads the colour of texels with alpha >= thr into neighbouring texels below it (alpha untouched), so bilinear filtering at cut-out edges does not blend in the black/garbage RGB stored under transparent texels (dark fringes on cloth and feathers).</summary>
    static void BleedColor(byte[] px, int w, int h, byte thr)
    {
        var valid = new bool[w * h]; for (int i = 0; i < valid.Length; i++) valid[i] = px[i * 4 + 3] >= thr;
        for (int pass = 0; pass < 6; pass++)
        {
            var nv = (bool[])valid.Clone(); var np = (byte[])px.Clone(); bool any = false;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x; if (valid[i]) continue;
                int sb = 0, sg = 0, sr = 0, n = 0;
                for (int dy = -1; dy <= 1; dy++) { int yy = y + dy; if (yy < 0 || yy >= h) continue; for (int dx = -1; dx <= 1; dx++) { int xx = x + dx; if (xx < 0 || xx >= w) continue; int j = yy * w + xx; if (!valid[j]) continue; sb += px[j * 4]; sg += px[j * 4 + 1]; sr += px[j * 4 + 2]; n++; } }
                if (n > 0) { np[i * 4] = (byte)(sb / n); np[i * 4 + 1] = (byte)(sg / n); np[i * 4 + 2] = (byte)(sr / n); nv[i] = true; any = true; }
            }
            Array.Copy(np, px, px.Length); valid = nv; if (!any) break;
        }
    }

    Material MakeMaterial(string? tex, string alpha, bool useTex)
    {
        string? specRel = null; int bar = alpha.IndexOf("|spec=");
        if (bar >= 0) { specRel = alpha[(bar + 6)..]; alpha = alpha[..bar]; }
        var mat = MakeDiffuse(tex, alpha, useTex);
        if (specRel != null && useTex && !(BonesChk.IsChecked == true && _skel != null))
        {
            var sb = LoadTex(specRel, "OPAQUE");
            if (sb != null)
            {
                var sbr = new ImageBrush(sb) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 1, 1), ViewportUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill }; sbr.Freeze();
                var g = new MaterialGroup(); g.Children.Add(mat); g.Children.Add(new SpecularMaterial(sbr, 40)); return g;
            }
        }
        return mat;
    }

    Material MakeDiffuse(string? tex, string alpha, bool useTex)
    {
        bool bones = BonesChk.IsChecked == true && _skel != null;
        Brush b;
        var bmp = useTex && tex != null ? LoadTex(tex, alpha) : null;
        if (bmp != null) b = new ImageBrush(bmp) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 1, 1), ViewportUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
        else b = new SolidColorBrush(Color.FromRgb(178, 178, 186));
        if (bones) b.Opacity = 0.25;
        b.Freeze();
        return new DiffuseMaterial(b);
    }

    void ResetScene()
    {
        _matModel.Clear(); _scene.Children.Clear(); _geoms.Clear(); _geomWedges.Clear(); _models.Clear(); _geomMat.Clear(); _boneModel = null;
        _scene.Children.Add(new AmbientLight(Color.FromRgb(120, 120, 120)));
        _scene.Children.Add(new DirectionalLight(Color.FromRgb(210, 210, 210), new Vector3D(-1, -1, -1)));
    }

    GeometryModel3D AddGeom(MeshGeometry3D g, int[] wedges, string? tex, string alpha)
    {
        var gm = new GeometryModel3D(g, MakeMaterial(tex, alpha, TexChk.IsChecked == true));
        gm.BackMaterial = gm.Material;
        _geoms.Add(g); _geomWedges.Add(wedges); _models.Add(gm); _geomMat.Add((tex, alpha)); _scene.Children.Add(gm);
        return gm;
    }

    void OnRebuild3D(object s, RoutedEventArgs e)
    {
        for (int i = 0; i < _models.Count; i++) { _models[i].Material = MakeMaterial(_geomMat[i].tex, _geomMat[i].alpha, TexChk.IsChecked == true); _models[i].BackMaterial = _models[i].Material; }
        UpdateBones();
    }

    void Frame(float[] pos)
    {
        float[] mn = [float.MaxValue, float.MaxValue, float.MaxValue], mx = [float.MinValue, float.MinValue, float.MinValue];
        for (int i = 0; i + 2 < pos.Length; i += 3) for (int k = 0; k < 3; k++) { mn[k] = Math.Min(mn[k], pos[i + k]); mx[k] = Math.Max(mx[k], pos[i + k]); }
        if (mn[0] > mx[0]) { mn = [-1, -1, -1]; mx = [1, 1, 1]; }
        _target = new Point3D((mn[0] + mx[0]) / 2, (mn[1] + mx[1]) / 2, (mn[2] + mx[2]) / 2);
        _radius = Math.Max(0.001, Math.Sqrt(Math.Pow(mx[0] - mn[0], 2) + Math.Pow(mx[1] - mn[1], 2) + Math.Pow(mx[2] - mn[2], 2)) / 2);
        double aspect = View3D.ActualWidth > 10 && View3D.ActualHeight > 10 ? View3D.ActualWidth / View3D.ActualHeight : 1.6;
        double hf = Cam.FieldOfView * Math.PI / 180, vf = 2 * Math.Atan(Math.Tan(hf / 2) / aspect), f = Math.Min(hf, vf);
        _dist = _radius / Math.Sin(f / 2) * 1.08; UpdateCamera();
    }

    void UpdateCamera()
    {
        var off = new Vector3D(Math.Cos(_pitch) * Math.Sin(_yaw), Math.Sin(_pitch), Math.Cos(_pitch) * Math.Cos(_yaw)) * _dist;
        Cam.Position = _target + off; Cam.LookDirection = -off; Cam.UpDirection = new Vector3D(0, 1, 0);
        Cam.NearPlaneDistance = Math.Max(0.001, _dist * 0.01); Cam.FarPlaneDistance = _dist * 100 + _radius * 10;
        if (_scene.Children.Count > 1 && _scene.Children[1] is DirectionalLight dl) dl.Direction = -off + new Vector3D(0.3 * _dist, -0.2 * _dist, 0);
    }

    void On3DDown(object s, MouseButtonEventArgs e)
    {
        View3D.Focus(); View3D.CaptureMouse(); _last = e.GetPosition(View3D);
        if (e.ClickCount == 2) { Frame(CurrentPositions()); return; }
        _rot = e.ChangedButton == MouseButton.Left; _pan = !_rot;
    }
    void On3DUp(object s, MouseButtonEventArgs e) { _rot = _pan = false; View3D.ReleaseMouseCapture(); }
    void On3DMove(object s, MouseEventArgs e)
    {
        if (!_rot && !_pan) return;
        var p = e.GetPosition(View3D); double dx = p.X - _last.X, dy = p.Y - _last.Y; _last = p;
        if (_rot) { _yaw -= dx * 0.01; _pitch = Math.Clamp(_pitch + dy * 0.01, -1.5, 1.5); }
        else
        {
            var right = Vector3D.CrossProduct(Cam.LookDirection, Cam.UpDirection); right.Normalize();
            var up = Vector3D.CrossProduct(right, Cam.LookDirection); up.Normalize();
            double k = _dist * 0.0015; _target += right * (-dx * k) + up * (dy * k);
        }
        UpdateCamera();
    }
    void FlyCamera(float dt)
    {
        var look = Cam.LookDirection; look.Normalize();
        var right = Vector3D.CrossProduct(look, new Vector3D(0, 1, 0)); right.Normalize();
        var mv = new Vector3D();
        if (_keys.Contains(Key.W)) mv += look; if (_keys.Contains(Key.S)) mv -= look;
        if (_keys.Contains(Key.D)) mv += right; if (_keys.Contains(Key.A)) mv -= right;
        if (_keys.Contains(Key.E)) mv += new Vector3D(0, 1, 0); if (_keys.Contains(Key.Q)) mv -= new Vector3D(0, 1, 0);
        if (mv.LengthSquared < 1e-9) return;
        bool fast = _keys.Contains(Key.LeftShift) || _keys.Contains(Key.RightShift);
        _target += mv * (_radius * (fast ? 1.6 : 0.4) * dt); UpdateCamera();
    }

    void On3DWheel(object s, MouseWheelEventArgs e) { _dist = Math.Max(_radius * 0.05, _dist * Math.Pow(0.9, e.Delta / 120.0)); UpdateCamera(); }
    float[] CurrentPositions() => _skel != null ? _skinned : _stat != null ? _statPos : [];

    // ---- static mesh
    async Task ShowStaticMesh(PtPackage pk, PtExport e, StringBuilder info)
    {
        var m = await Task.Run(() => PtStaticMesh.Read(pk, e));
        var mats = await Task.Run(() => m.MaterialRefs.Select(rf =>
        {
            if (rf == 0 || _resolver == null) return ((string?)null, "OPAQUE");
            var t = _resolver.ResolveTexture(pk, rf); return (t, ModeStr(_resolver.LastAlphaMode, _resolver.LastAlphaCutoff));
        }).ToList());
        SetMode("3d"); _stat = m; _skel = null; _pose = null; _anim = null; ResetScene();
        SetMode("3d");
        int nv = m.VertexCount; _statPos = new float[nv * 3];
        for (int i = 0; i < nv; i++) { _statPos[i * 3] = m.Positions[i * 3]; _statPos[i * 3 + 1] = m.Positions[i * 3 + 2]; _statPos[i * 3 + 2] = m.Positions[i * 3 + 1]; }
        var pc = new Point3DCollection(nv); for (int i = 0; i < nv; i++) pc.Add(new Point3D(_statPos[i * 3], _statPos[i * 3 + 1], _statPos[i * 3 + 2])); pc.Freeze();
        PointCollection? uv = null;
        if (m.Uv0.Length == nv * 2) { uv = new PointCollection(nv); for (int i = 0; i < nv; i++) uv.Add(new Point(m.Uv0[i * 2], m.Uv0[i * 2 + 1])); uv.Freeze(); }
        Vector3DCollection? nc = null;
        if (m.Normals.Length == nv * 3) { nc = new Vector3DCollection(nv); for (int i = 0; i < nv; i++) nc.Add(new Vector3D(m.Normals[i * 3], m.Normals[i * 3 + 2], m.Normals[i * 3 + 1])); nc.Freeze(); }
        int tris = 0;
        for (int si = 0; si < m.Sections.Count; si++)
        {
            var sec = m.Sections[si]; if (sec.IsStrip != 0) continue;
            var g = new MeshGeometry3D { Positions = pc };
            if (uv != null) g.TextureCoordinates = uv;
            if (nc != null) g.Normals = nc;
            var idx = new Int32Collection(sec.NumPrimitives * 3);
            for (int t = 0; t < sec.NumPrimitives; t++)
            {
                int b = sec.FirstIndex + t * 3; if (b + 2 >= m.Indices.Length) break;
                idx.Add(m.Indices[b]); idx.Add(m.Indices[b + 2]); idx.Add(m.Indices[b + 1]); tris++;
            }
            g.TriangleIndices = idx;
            var mt = si < mats.Count ? mats[si] : ((string?)null, "OPAQUE");
            AddGeom(g, [], mt.Item1, mt.Item2);
        }
        info.AppendLine($"vertices={nv}  triangles={tris}  sections={m.Sections.Count}  UV streams={m.UvStreamCount}");
        for (int i = 0; i < m.MaterialNames.Count; i++) info.AppendLine($"  material {i}: {m.MaterialNames[i]}  texture={(i < mats.Count ? mats[i].Item1 ?? "-" : "-")} alpha={(i < mats.Count ? mats[i].Item2 : "-")}");
        HudText.Text = $"{e.Name}  {tris} tris";
        Frame(_statPos);
    }

    // ---- skeletal mesh
    async Task ShowSkeletal(PtPackage pk, PtExport e, StringBuilder info, (string set, int seq)? pick)
    {
        var (m, anims, mats) = await Task.Run(() =>
        {
            var sm = PtSkeletalMesh.Read(pk, e);
            if (sm == null || sm.Bones.Length == 0) return (sm, new List<PtMeshAnimation>(), new List<(string?, string)>());
            var an = Exporter.ReadAnims(pk);
            var ml = new List<(string?, string)>();
            foreach (var r in sm.MaterialRefs)
            {
                if (r == 0 || _resolver == null) { ml.Add((null, "OPAQUE")); continue; }
                var t = _resolver.ResolveTexture(pk, r); ml.Add((t, ModeStr(_resolver.LastAlphaMode, _resolver.LastAlphaCutoff)));
            }
            return (sm, an, ml);
        });
        if (m == null || m.Bones.Length == 0) { SetMode("none"); info.AppendLine("SkeletalMesh without readable geometry/skeleton."); return; }
        await ShowSkeletalModel(m, anims, mats, e.Name, info, pick, null);
    }

    async Task ShowSkeletalModel(PtSkeletalMesh m, List<PtMeshAnimation> anims, List<(string?, string)> mats, string title, StringBuilder info, (string set, int seq)? pick, PtMeshAnimation? preferred)
    {
        _skel = m; _stat = null; _anims = anims; _pose = new SkinPose(m); _anim = null; _seq = -1; _time = 0;
        SetMode("3d"); ResetScene();
        _skinned = new float[m.WedgePoint.Length * 3]; Array.Copy(_pose.BindPositions, _skinned, _skinned.Length);
        var byMat = new SortedDictionary<int, List<int>>();
        int nf = m.Faces.Length / 4;
        for (int f = 0; f < nf; f++)
        {
            int mt = m.Faces[f * 4 + 3];
            if (!byMat.TryGetValue(mt, out var l)) byMat[mt] = l = new();
            l.Add(m.Faces[f * 4]); l.Add(m.Faces[f * 4 + 2]); l.Add(m.Faces[f * 4 + 1]);
        }
        foreach (var (mt, tri) in byMat)
        {
            var remap = new Dictionary<int, int>(); var wedges = new List<int>(); var idx = new Int32Collection(tri.Count); var uv = new PointCollection();
            foreach (var w in tri)
            {
                if (!remap.TryGetValue(w, out var ni)) { ni = wedges.Count; remap[w] = ni; wedges.Add(w); uv.Add(new Point(m.WedgeUv[w * 2], m.WedgeUv[w * 2 + 1])); }
                idx.Add(ni);
            }
            var g = new MeshGeometry3D { TextureCoordinates = uv, TriangleIndices = idx };
            var mm = mt < mats.Count ? mats[mt] : ((string?)null, "OPAQUE");
            AddGeom(g, wedges.ToArray(), mm.Item1, mm.Item2); _matModel[mt] = _models.Count - 1;
        }
        _boneModel = new GeometryModel3D(new MeshGeometry3D(), new EmissiveMaterial(Brushes.Gold)) { BackMaterial = new EmissiveMaterial(Brushes.Gold) };
        _scene.Children.Add(_boneModel);
        info.AppendLine($"bones={m.Bones.Length}  vertices(wedges)={m.WedgePoint.Length}  triangles={nf}  materials used={byMat.Count}");
        for (int i = 0; i < mats.Count; i++) info.AppendLine($"  material {i}: texture={mats[i].Item1 ?? "-"} alpha={mats[i].Item2}");
        _updatingSlider = true;
        AnimSetBox.Items.Clear(); AnimSetBox.Items.Add("(pose de bind)");
        foreach (var a in anims) AnimSetBox.Items.Add($"{a.Name}  [{a.Seqs.Length}]");
        var best = pick != null ? anims.FirstOrDefault(a => a.Name == pick.Value.set) : (preferred ?? Exporter.BestAnim(m, title, anims));
        _updatingSlider = false;
        HudText.Text = $"{title}  {nf} tris  {m.Bones.Length} ossos";
        Frame(_skinned);
        _sw.Restart(); _lastTick = TimeSpan.Zero;
        AnimSetBox.SelectedIndex = best == null ? 0 : anims.IndexOf(best) + 1;
        if (pick != null && best != null && pick.Value.seq < SeqBox.Items.Count) SeqBox.SelectedIndex = pick.Value.seq;
        info.AppendLine(best == null ? "animation: none compatible in this package" : $"animation: {best.Name} ({best.Seqs.Length} sequences)");
        ApplyPose(); Frame(_skinned);
        await Task.CompletedTask;
    }

    void OnAnimSetChanged(object s, SelectionChangedEventArgs e)
    {
        if (_updatingSlider) return;
        int i = AnimSetBox.SelectedIndex; _anim = i <= 0 || i > _anims.Count ? null : _anims[i - 1];
        SeqBox.Items.Clear();
        if (_anim != null)
            for (int k = 0; k < _anim.Seqs.Length; k++) { var q = _anim.Seqs[k]; SeqBox.Items.Add($"{q.Name}  ({(q.Rate > 0 ? q.Frames / q.Rate : 0):0.00}s, {q.Frames}f)"); }
        if (_anim != null && SeqBox.Items.Count > 0)
        {
            int pref = Enumerable.Range(0, _anim.Seqs.Length).FirstOrDefault(k => _anim.Seqs[k].Name.Contains("stand", StringComparison.OrdinalIgnoreCase) || _anim.Seqs[k].Name.Contains("ready", StringComparison.OrdinalIgnoreCase));
            SeqBox.SelectedIndex = pref;
        }
        else { _seq = -1; _dur = 0; ApplyPose(); }
    }

    void OnSeqChanged(object s, SelectionChangedEventArgs e)
    {
        if (_updatingSlider) return;
        _seq = SeqBox.SelectedIndex; _time = 0;
        _dur = _anim != null && _seq >= 0 ? SkinPose.Duration(_anim, _seq) : 0;
        _updatingSlider = true; TimeSlider.Maximum = Math.Max(0.01, _dur); TimeSlider.Value = 0; _updatingSlider = false;
        ApplyPose();
    }
    void OnPlayToggle(object s, RoutedEventArgs e) { PlayBtn.Content = PlayBtn.IsChecked == true ? "⏸" : "▶"; }
    void OnTimeSlider(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSlider) return;
        _time = (float)TimeSlider.Value; PlayBtn.IsChecked = false; PlayBtn.Content = "▶"; ApplyPose();
    }

    readonly HashSet<Key> _keys = new();
    readonly Dictionary<int, int> _matModel = new();   // skeletal material slot -> index in _models

    void OnFrame(object? s, EventArgs e)
    {
        var now = _sw.Elapsed; float dt = (float)(now - _lastTick).TotalSeconds; _lastTick = now;
        if (_keys.Count > 0 && View3D.Visibility == Visibility.Visible) FlyCamera(Math.Min(dt, 0.1f));
        if ((_fx.Count > 0 || _surf.Count > 0) && View3D.Visibility == Visibility.Visible) StepAging(dt);
        if (_fxPreview != null && View3D.Visibility == Visibility.Visible) StepFxPreview(dt);
        if (_skel == null || _pose == null || View3D.Visibility != Visibility.Visible || PlayBtn.IsChecked != true || _anim == null || _seq < 0 || _dur <= 0) return;
        float sp = SpeedBox.SelectedIndex switch { 0 => 0.25f, 1 => 0.5f, 3 => 2f, _ => 1f };
        _time += Math.Min(dt, 0.1f) * sp; if (_time > _dur) _time %= _dur;
        _updatingSlider = true; TimeSlider.Value = _time; _updatingSlider = false;
        ApplyPose();
    }

    void ApplyPose()
    {
        if (_skel == null || _pose == null) return;
        _pose.Evaluate(_anim, _seq, _time, _skinned);
        for (int g = 0; g < _geoms.Count; g++)
        {
            var w = _geomWedges[g]; var pc = new Point3DCollection(w.Length);
            foreach (var wi in w) pc.Add(new Point3D(_skinned[wi * 3], _skinned[wi * 3 + 1], _skinned[wi * 3 + 2]));
            _geoms[g].Positions = pc;
        }
        UpdateBones();
    }

    void UpdateBones()
    {
        if (_boneModel == null) return;
        if (BonesChk.IsChecked != true || _pose?.LastBones == null || _pose.LastBoneParents == null) { _boneModel.Geometry = new MeshGeometry3D(); return; }
        var b = _pose.LastBones; var par = _pose.LastBoneParents; var g = new MeshGeometry3D(); double th = Math.Max(_radius * 0.006, 1e-4);
        var pos = new Point3DCollection(); var idx = new Int32Collection();
        for (int i = 0; i < par.Length; i++)
        {
            if (par[i] < 0 || par[i] == i) continue;
            var a = new Point3D(b[par[i] * 3], b[par[i] * 3 + 1], b[par[i] * 3 + 2]); var c = new Point3D(b[i * 3], b[i * 3 + 1], b[i * 3 + 2]);
            var d = c - a; if (d.LengthSquared < 1e-12) continue;
            var n1 = Vector3D.CrossProduct(d, Math.Abs(d.Y) < 0.9 * d.Length ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0)); n1.Normalize(); n1 *= th;
            var n2 = Vector3D.CrossProduct(d, n1); n2.Normalize(); n2 *= th;
            int o = pos.Count; pos.Add(a + n1); pos.Add(a - n1); pos.Add(c); pos.Add(a + n2); pos.Add(a - n2);
            foreach (var t in new[] { 0, 1, 2, 3, 4, 2 }) idx.Add(o + t);
        }
        g.Positions = pos; g.TriangleIndices = idx; _boneModel.Geometry = g;
    }

    // ------------------------------------------------------------------ export
    void OnCancel(object s, RoutedEventArgs e) => _cts?.Cancel();

    async void OnExportAsset(object s, RoutedEventArgs e)
    {
        if (_curPkg == null || _curExp == null) return;
        var d = new OpenFolderDialog { Title = Loc.T("Export destination folder") };
        if (d.ShowDialog() != true) return;
        string dir = d.FolderName; var pk = _curPkg; var exp = _curExp;
        var forced = exp.ClassName == "SkeletalMesh" ? _anim : null;
        try
        {
            StatusText.Text = Loc.F("Exporting {0}…", exp.Name);
            string rep = await Task.Run(() => ExportOne(pk, exp, dir, null, forced));
            StatusText.Text = Loc.F("Exported: {0} → {1}  ({2})", exp.Name, dir, rep);
        }
        catch (Exception ex) { StatusText.Text = Loc.F("Export failed: {0}", ex.Message); MessageBox.Show(ex.ToString(), Loc.T("Export")); }
    }

    static readonly HashSet<string> Exportable = ["Texture", "StaticMesh", "SkeletalMesh", "Sound"];

    string ExportOne(PtPackage pk, PtExport e, string dir, List<PtMeshAnimation>? anims, PtMeshAnimation? forced = null)
    {
        var res = new MaterialResolver(_root!, dir);
        switch (e.ClassName)
        {
            case "Texture": return Exporter.Texture(pk, e, dir);
            case "StaticMesh": return Exporter.StaticMesh(pk, e, dir, res);
            case "SkeletalMesh": return Exporter.Skeletal(pk, e, dir, res, anims ?? Exporter.ReadAnims(pk), forced);
            case "Sound": return Exporter.Sound(pk, e, dir);
            default: throw new NotSupportedException("classe sem exportador: " + e.ClassName);
        }
    }

    async void OnExportPackage(object s, RoutedEventArgs e)
    {
        if (_curPkg == null || _curPath == null || _root == null) return;
        var d = new OpenFolderDialog { Title = Loc.T("Destination folder (a subfolder is created per package)") };
        if (d.ShowDialog() != true) return;
        var pk = _curPkg; string baseDir = Path.Combine(d.FolderName, Path.GetFileNameWithoutExtension(_curPath));
        var items = pk.Exports.Where(x => Exportable.Contains(x.ClassName)).ToList();
        if (items.Count == 0) { StatusText.Text = Loc.T("Nothing exportable in this package."); return; }
        if (items.Count > 300 && MessageBox.Show(Loc.F("{0} assets will be exported to {1}. Continue?", items.Count, baseDir), Loc.T("Export package"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _cts = new CancellationTokenSource(); var ct = _cts.Token;
        Progress.Visibility = CancelBtn.Visibility = Visibility.Visible; Progress.Maximum = items.Count; Progress.Value = 0;
        ExportPkgBtn.IsEnabled = ExportBtn.IsEnabled = false;
        int ok = 0, fail = 0;
        try
        {
            await Task.Run(() =>
            {
                var anims = items.Any(x => x.ClassName == "SkeletalMesh") ? Exporter.ReadAnims(pk) : null;
                var log = new StringBuilder();
                foreach (var it in items)
                {
                    if (ct.IsCancellationRequested) break;
                    string dir = Path.Combine(baseDir, it.ClassName);
                    try { ExportOne(pk, it, dir, anims); ok++; }
                    catch (Exception ex) { fail++; log.AppendLine($"{it.ClassName} {it.Name}: {ex.Message}"); }
                    int done = ok + fail;
                    if (done % 5 == 0 || done == items.Count) Dispatcher.Invoke(() => { Progress.Value = done; StatusText.Text = Loc.F("Exporting {0}/{1} ({2} failed)…", done, items.Count, fail); });
                }
                Directory.CreateDirectory(baseDir); File.WriteAllText(Path.Combine(baseDir, "export_log.txt"), log.ToString());
            });
            StatusText.Text = Loc.F("Package exported to {0}: {1} ok, {2} failed", baseDir, ok, fail) + (ct.IsCancellationRequested ? Loc.T(" (cancelled)") : "");
        }
        catch (Exception ex) { StatusText.Text = Loc.F("Failed: {0}", ex.Message); }
        finally { Progress.Visibility = CancelBtn.Visibility = Visibility.Collapsed; ExportPkgBtn.IsEnabled = true; ExportBtn.IsEnabled = _curExp != null; }
    }
}
