using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2AssetsViewer;

// 3D scene of a .ptm: runs the harness exporters (terrain, StaticMeshActors, brushes, BSP skybox, antiportals) into a cache folder and loads the OBJs.
public partial class MainWindow
{
    string? _mapPath;
    readonly List<(GeometryModel3D model, string? tex, Color color)> _mapModels = new();
    readonly List<string> _mapLayerOf = new();

    void EnterMapMode(string path)
    {
        _mapPath = path;
        SetMode("3d"); ResetScene(); _mapModels.Clear();
        Controls.Visibility = Visibility.Collapsed; MapControls.Visibility = Visibility.Visible;
        HudText.Text = Path.GetFileName(path) + " — clique em \"Carregar cena 3D\"";
    }

    async void OnMapLoad(object s, RoutedEventArgs e) => await LoadMapAsync();

    async Task LoadMapAsync()
    {
        if (_mapPath == null || _root == null) return;
        string path = _mapPath, root = _root, nm = Path.GetFileNameWithoutExtension(path);
        string outDir = Path.Combine(_cache, "maps", nm);
        bool terrain = MapTerrainChk.IsChecked == true, actors = MapActorsChk.IsChecked == true, col = MapColChk.IsChecked == true,
             trees = MapTreeChk.IsChecked == true, brushes = MapBrushChk.IsChecked == true, sky = MapSkyChk.IsChecked == true, anti = MapAntiChk.IsChecked == true;
        int max = int.TryParse(MapMaxBox.Text, out var mx) && mx > 0 ? mx : int.MaxValue;
        MapLoadBtn.IsEnabled = false; var log = new System.Text.StringBuilder();
        try
        {
            StatusText.Text = Loc.F("Building scene {0}…", nm);
            var layers = await Task.Run(() =>
            {
                if (Directory.Exists(outDir)) try { Directory.Delete(outDir, true); } catch { }
                var ex = new SceneExporter(root, outDir);
                var res = new List<(string layer, string obj, Color color)>();
                if (terrain) { try { log.AppendLine(ex.ExportTerrain(path, nm, 1024)); res.Add(("terrain", Path.Combine(outDir, nm + "_terrain.obj"), Colors.Gray)); } catch (Exception x) { log.AppendLine("terrain: " + x.Message); } }
                if (actors) { ex.Export(path, nm, max, col); log.AppendLine($"actors: total={ex.Actors} placed={ex.Placed} noMesh={ex.SkippedNoMesh} collision={ex.SkippedCollision} limited={ex.SkippedLimit} failed={ex.Failed} tris={ex.Triangles} missing packages=[{string.Join(",", ex.MissingMeshPackages)}]"); res.Add(("actors", Path.Combine(outDir, nm + ".obj"), Color.FromRgb(190, 190, 195))); }
                if (trees) { var tr = TreeExporter.Export(PtPackage.Load(path), root, new MaterialResolver(root, outDir), outDir, nm, FindTreeGen(), 1f); log.AppendLine(tr); res.Add(("trees", Path.Combine(outDir, nm + "_trees.obj"), Color.FromRgb(70, 140, 70))); }
                if (brushes) { var r = BrushExporter.Export(PtPackage.Load(path), outDir, nm); log.AppendLine($"brushes: {r.found} actors, {r.polysTotal} polygons"); res.Add(("brushes", Path.Combine(outDir, nm + "_brushes.obj"), Color.FromRgb(120, 170, 230))); }
                if (sky) { log.AppendLine(ex.ExportBsp(path, nm)); res.Add(("skybox", Path.Combine(outDir, nm + "_bsp.obj"), Color.FromRgb(150, 200, 255))); }
                if (anti) { log.AppendLine(AntiPortalExporter.Export(PtPackage.Load(path), outDir, nm)); res.Add(("antiportals", Path.Combine(outDir, nm + "_antiportals.obj"), Color.FromRgb(230, 90, 90))); }
                return res;
            });
            _mapOut = outDir; MapExportBtn.IsEnabled = true;
            StatusText.Text = Loc.T("Loading geometry…");
            var loaded = await Task.Run(() => layers.Where(l => File.Exists(l.obj)).Select(l => (l.layer, l.color, parts: ObjLoader.Load(l.obj))).ToList());
            ResetScene(); _mapModels.Clear(); _mapLayerOf.Clear();
            var all = new List<float>(); long tris = 0;
            bool useTex = MapTexChk.IsChecked == true;
            foreach (var (layer, color, parts) in loaded)
            {
                foreach (var p in parts)
                {
                    var g = new MeshGeometry3D { Positions = new Point3DCollection(p.Pos.Count / 3), TriangleIndices = new Int32Collection(p.Idx) };
                    for (int i = 0; i < p.Pos.Count; i += 3) ((Point3DCollection)g.Positions).Add(new Point3D(p.Pos[i], p.Pos[i + 1], p.Pos[i + 2]));
                    if (p.HasUv) { var uv = new PointCollection(p.Uv.Count / 2); for (int i = 0; i < p.Uv.Count; i += 2) uv.Add(new Point(p.Uv[i], p.Uv[i + 1])); g.TextureCoordinates = uv; }
                    var gm = new GeometryModel3D(g, MapMaterial(p.Texture, color, useTex, layer == "terrain")); gm.BackMaterial = gm.Material;
                    _scene.Children.Add(gm); _mapModels.Add((gm, p.Texture, color)); _mapLayerOf.Add(layer); tris += p.Idx.Count / 3;
                    for (int i = 0; i < p.Pos.Count; i += 3 * 7) { all.Add(p.Pos[i]); all.Add(p.Pos[i + 1]); all.Add(p.Pos[i + 2]); }
                }
            }
            _statPos = all.ToArray(); _stat = null; _skel = null;
            Frame(Trim(_statPos));
            HudText.Text = Loc.F("{0}: {1:N0} triangles, {2} materials", nm, tris, _mapModels.Count);
            InfoBox.Text = $"Mapa {nm}\ncache: {outDir}\n\n{log}";
            StatusText.Text = Loc.F("Scene {0} loaded ({1:N0} triangles).", nm, tris);
        }
        catch (Exception ex) { StatusText.Text = Loc.F("Scene failed: {0}", ex.Message); InfoBox.Text = ex.ToString(); }
        finally { MapLoadBtn.IsEnabled = true; }
    }

    // drop outliers (stray actors far from the map) when framing: keep the 1%..99% range per axis
    static float[] Trim(float[] p)
    {
        int n = p.Length / 3; if (n < 100) return p;
        var lo = new float[3]; var hi = new float[3];
        for (int k = 0; k < 3; k++) { var a = new float[n]; for (int i = 0; i < n; i++) a[i] = p[i * 3 + k]; Array.Sort(a); lo[k] = a[n / 100]; hi[k] = a[n - 1 - n / 100]; }
        return [lo[0], lo[1], lo[2], hi[0], hi[1], hi[2]];
    }

    static string? FindTreeGen()
    {
        string b = AppContext.BaseDirectory;
        foreach (var rel in new[] { "../../../../PT2TreeGen/bin/Debug/net8.0/PT2TreeGen.dll", "../../../../PT2TreeGen/bin/Release/net8.0/PT2TreeGen.dll", "../../../../../PT2TreeGen/bin/Debug/net8.0/PT2TreeGen.dll" })
        { string p = Path.GetFullPath(Path.Combine(b, rel)); if (File.Exists(p)) return p; }
        return null;
    }

    string? _mapOut;

    void OnMapExport(object s, RoutedEventArgs e)
    {
        if (_mapOut == null || !Directory.Exists(_mapOut)) return;
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Scene destination folder (OBJ + textures)") };
        if (d.ShowDialog() != true) return;
        string dest = Path.Combine(d.FolderName, Path.GetFileName(_mapOut)); int n = 0;
        foreach (var f in Directory.EnumerateFiles(_mapOut, "*.*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(_mapOut, f);
            if (rel.StartsWith("trees_cache")) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dest, rel))!); File.Copy(f, Path.Combine(dest, rel), true); n++;
        }
        StatusText.Text = Loc.F("Scene exported: {0} files in {1}", n, dest);
    }

    Material MapMaterial(string? tex, Color color, bool useTex, bool opaque = false)
    {
        var bmp = useTex && tex != null ? LoadTex(tex, opaque ? "OPAQUE" : "BLEND") : null;
        Brush b = bmp != null ? new ImageBrush(bmp) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 1, 1), ViewportUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill } : new SolidColorBrush(color);
        b.Freeze(); return new DiffuseMaterial(b);
    }

    void OnMapTexToggle(object s, RoutedEventArgs e)
    {
        bool useTex = MapTexChk.IsChecked == true;
        for (int i = 0; i < _mapModels.Count; i++) { var (m, tex, color) = _mapModels[i]; m.Material = MapMaterial(tex, color, useTex, _mapLayerOf[i] == "terrain"); m.BackMaterial = m.Material; }
    }
}
