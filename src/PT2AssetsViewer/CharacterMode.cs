using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2AssetsViewer;

// "Montar personagem": race + equipment parts + weapons merged into a single skinned mesh (CharacterBuilder) shown by the regular skeletal viewer.
public partial class MainWindow
{
    sealed class WeaponRow
    {
        public ComboBox Type = new() { Width = 120 }, Item = new() { Width = 130 }, Bone = new() { Width = 90 };
        public PtPackage? Pkg;
    }

    bool _charBuilt, _charBusy; int _charToken;
    ComboBox _agingBox = new() { Width = 80 }, _raceBox = new() { Width = 210 }, _setBox = new() { Width = 80 };
    readonly ComboBox[] _slotBox = new ComboBox[CharacterBuilder.Slots.Length];
    readonly WeaponRow[] _wRows = [new(), new()];
    PtPackage? _charPkg; List<PartItem> _charCat = new(); List<PtMeshAnimation> _charAnims = new();
    string? _charSuggest;

    void AddLabeled(string label, UIElement c)
    {
        CharControls.Children.Add(new TextBlock { Text = label, Margin = new Thickness(8, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
        CharControls.Children.Add(c);
    }

    void BuildCharUi()
    {
        if (_charBuilt) return; _charBuilt = true;
        foreach (var r in CharacterBuilder.Races) _raceBox.Items.Add(CharacterBuilder.RaceLabel(r));
        _raceBox.SelectionChanged += async (_, _) => await OnRaceChanged();
        AddLabeled(Loc.T("Race:"), _raceBox);
        _setBox.SelectionChanged += async (_, _) => { if (_charBusy) return; ApplySetToSlots(); await RebuildCharacter(); };
        AddLabeled(Loc.T("Set:"), _setBox);
        for (int i = 0; i < _slotBox.Length; i++)
        {
            _slotBox[i] = new ComboBox { Width = 90 };
            _slotBox[i].SelectionChanged += async (_, _) => { if (!_charBusy) await RebuildCharacter(); };
            AddLabeled(CharacterBuilder.SlotNames[i] + ":", _slotBox[i]);
        }
        string[] rowLabels = [Loc.T("Right hand:"), Loc.T("Left hand:")];
        for (int w = 0; w < 2; w++)
        {
            var row = _wRows[w]; int wi = w;
            row.Type.Items.Add(Loc.T("(none)")); foreach (var t in CharacterBuilder.WeaponTypes) row.Type.Items.Add(t.Label);
            foreach (var b in new[] { "SwordR", "SwordL", "RHand", "LHand" }) row.Bone.Items.Add(b);
            row.Type.SelectionChanged += async (_, _) => await OnWeaponTypeChanged(wi);
            row.Item.SelectionChanged += async (_, _) => { if (!_charBusy) { SuggestFromWeapon(); await RebuildCharacter(); } };
            row.Bone.SelectionChanged += async (_, _) => { if (!_charBusy) await RebuildCharacter(); };
            AddLabeled(rowLabels[w], row.Type); CharControls.Children.Add(row.Item); CharControls.Children.Add(row.Bone);
        }
        _agingBox.Items.Add(Loc.T("(no aging)")); foreach (var l in AgingFx.Levels) _agingBox.Items.Add("+" + l); _agingBox.SelectedIndex = 0;
        _agingBox.SelectionChanged += (_, _) => { if (!_charBusy) RebuildAging(); };
        AddLabeled(Loc.T("Aging:"), _agingBox);
        var wa = new CheckBox { Content = Loc.T("world axes"), ToolTip = Loc.T("Particles use fixed world axes instead of rotating with the weapon's Aging bone"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        wa.Checked += (_, _) => _fxWorldAxes = true; wa.Unchecked += (_, _) => _fxWorldAxes = false; CharControls.Children.Add(wa);
        var exp = new Button { Content = Loc.T("Export character (glTF)…") }; exp.Click += OnCharExport; CharControls.Children.Add(exp);
        CharControls.Children.Add(new TextBlock { Text = Loc.T("  The animation class (A–N) follows the weapon: the suggested sequence is picked when the weapon changes; all of them stay in the Anim selector."), Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
    }

    async void OnCharMode(object s, RoutedEventArgs e)
    {
        if (_root == null) { StatusText.Text = Loc.T("Select the Data folder first."); return; }
        BuildCharUi();
        SetMode("none"); CharControls.Visibility = Visibility.Visible;
        _curExp = null; ExportBtn.IsEnabled = false;
        if (_raceBox.SelectedIndex < 0) _raceBox.SelectedItem = CharacterBuilder.RaceLabel("TFH"); else await RebuildCharacter();
    }

    string? FindPackage(string name) => Directory.EnumerateFiles(_root!, name + ".ptk", SearchOption.AllDirectories).FirstOrDefault();

    async Task OnRaceChanged()
    {
        if (RaceOf() is not string race || _root == null) return;
        string? path = FindPackage("ukx_" + race); if (path == null) { StatusText.Text = Loc.F("ukx_{0}.ptk not found", race); return; }
        _charBusy = true;
        try
        {
            StatusText.Text = Loc.F("Loading race {0}…", race);
            _charPkg = await GetPackage(path); _curPath = path; _curPkg = _charPkg;
            _charCat = CharacterBuilder.Catalog(_charPkg);
            _charAnims = await Task.Run(() => Exporter.ReadAnims(_charPkg));
            for (int i = 0; i < _slotBox.Length; i++)
            {
                _slotBox[i].Items.Clear(); _slotBox[i].Items.Add(Loc.T("(no piece)"));
                foreach (var it in _charCat.Where(c => c.Slot == CharacterBuilder.Slots[i])) _slotBox[i].Items.Add(it.Exports.Count > 1 ? $"{it.Id} ({it.Exports.Count})" : it.Id);
                _slotBox[i].SelectedIndex = 0;
            }
            var keys = _charCat.Where(c => c.Key.Length > 0).Select(c => c.Key).Distinct().OrderBy(k => k.Length).ThenBy(k => k).ToList();
            _setBox.Items.Clear(); foreach (var k in keys) _setBox.Items.Add(k);
            var fullSets = keys.Where(k => new[] { "upper", "legs", "boots", "gloves" }.All(sl => _charCat.Any(c => c.Slot == sl && c.Key == k))).ToList();
            _setBox.SelectedItem = fullSets.Contains("123") ? "123" : fullSets.FirstOrDefault() ?? keys.FirstOrDefault();
            ApplySetToSlots();
            SelectFirst(5); SelectFirst(6);
        }
        finally { _charBusy = false; }
        await RebuildCharacter();
    }

    void SelectFirst(int slot) { if (_slotBox[slot].Items.Count > 1) _slotBox[slot].SelectedIndex = 1; }

    string? RaceOf() => _raceBox.SelectedItem is string t && t.Length >= 3 ? t[..3] : null;

    static string IdOf(object? sel) => (sel as string ?? "").Split(' ')[0];

    void ApplySetToSlots()
    {
        if (_setBox.SelectedItem is not string key) return;
        bool was = _charBusy; _charBusy = true;
        for (int i = 0; i < 5; i++)
        {
            var it = _charCat.FirstOrDefault(c => c.Slot == CharacterBuilder.Slots[i] && c.Key == key);
            _slotBox[i].SelectedIndex = it == null ? 0 : Math.Max(0, _slotBox[i].Items.IndexOf(it.Exports.Count > 1 ? $"{it.Id} ({it.Exports.Count})" : it.Id));
        }
        _charBusy = was;
    }

    async Task OnWeaponTypeChanged(int w)
    {
        var row = _wRows[w]; int ti = row.Type.SelectedIndex - 1;
        row.Item.Items.Clear(); row.Pkg = null;
        if (EnforceHandRules(w, ti)) return;
        if (ti < 0 || _root == null) { if (!_charBusy) await RebuildCharacter(); return; }
        var wt = CharacterBuilder.WeaponTypes[ti];
        string? path = FindPackage("ukx_" + wt.Pkg); if (path == null) { StatusText.Text = Loc.F("{0} not found", wt.Pkg); return; }
        _charBusy = true;
        try
        {
            row.Pkg = await GetPackage(path);
            foreach (var e in row.Pkg.Exports.Where(x => x.ClassName == "SkeletalMesh").OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) row.Item.Items.Add(e.Name);
            row.Item.SelectedIndex = row.Item.Items.Count > 0 ? 0 : -1;
            row.Bone.SelectedItem = wt.DefaultBone;
        }
        finally { _charBusy = false; }
        SuggestFromWeapon();
        await RebuildCharacter();
    }

    // Hand rules: 2H occupies both hands (left supports right) -> the other row is cleared; shield/orbital only in the left hand;
    // right hand takes 1H/2H weapons; the left hand takes shield/orbital or a 1H weapon (dual wield).
    bool EnforceHandRules(int w, int ti)
    {
        if (ti < 0) return false;
        var wt = CharacterBuilder.WeaponTypes[ti]; var other = _wRows[1 - w]; int oi = other.Type.SelectedIndex - 1;
        string msg = "";
        if (wt.Hand == CharacterBuilder.Hands.TwoHand && oi >= 0) { ClearRow(other); msg = Loc.F("{0} is two-handed: the other hand was cleared.", wt.Label); }
        else if (wt.Hand == CharacterBuilder.Hands.OffHand && w == 0) { StatusText.Text = Loc.T("Shield/orbital goes in the left hand."); bool was = _charBusy; _charBusy = true; _wRows[0].Type.SelectedIndex = 0; _charBusy = was; _wRows[1].Type.SelectedIndex = ti + 1; return true; }
        else if (oi >= 0 && CharacterBuilder.WeaponTypes[oi].Hand == CharacterBuilder.Hands.TwoHand) { ClearRow(other); msg = Loc.T("The two-handed weapon was removed."); }
        if (msg.Length > 0) StatusText.Text = msg;
        return false;
    }

    void ClearRow(WeaponRow r) { bool was = _charBusy; _charBusy = true; r.Type.SelectedIndex = 0; r.Item.Items.Clear(); r.Pkg = null; _charBusy = was; }

    void SuggestFromWeapon()
    {
        int ti = _wRows[0].Type.SelectedIndex - 1;
        if (ti < 0) ti = _wRows[1].Type.SelectedIndex - 1;
        _charSuggest = ti >= 0 ? CharacterBuilder.WeaponTypes[ti].Class : null;
    }

    (PtPackage pk, List<PtExport> parts, List<CharacterBuilder.WeaponSel> weapons, string race)? Selection()
    {
        if (_charPkg == null || RaceOf() is not string race) return null;
        var parts = new List<PtExport>();
        for (int i = 0; i < _slotBox.Length; i++)
        {
            string id = IdOf(_slotBox[i].SelectedItem); if (id.Length == 0 || id == Loc.T("(no piece)")) continue;
            var it = _charCat.FirstOrDefault(c => c.Slot == CharacterBuilder.Slots[i] && c.Id == id);
            if (it != null) parts.AddRange(it.Exports.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase));
        }
        var ws = new List<CharacterBuilder.WeaponSel>();
        foreach (var row in _wRows)
        {
            if (row.Pkg == null || row.Item.SelectedItem is not string nm) continue;
            var ex = row.Pkg.Exports.FirstOrDefault(x => x.ClassName == "SkeletalMesh" && x.Name == nm); if (ex == null) continue;
            string bone = row.Bone.SelectedItem as string ?? "SwordR";
            int ti = row.Type.SelectedIndex - 1; string wtype = ti >= 0 ? CharacterBuilder.WeaponTypes[ti].Pkg : "";
            ws.Add(new CharacterBuilder.WeaponSel(row.Pkg, ex, bone, wtype));
            if (ti >= 0 && CharacterBuilder.IsPair(wtype)) ws.Add(new CharacterBuilder.WeaponSel(row.Pkg, ex, bone == "SwordR" ? "SwordL" : "SwordR", wtype));
        }
        return (_charPkg, parts, ws, race);
    }

    async Task RebuildCharacter()
    {
        var sel = Selection(); if (sel == null || _resolver == null) return;
        int token = ++_charToken; var (pk, parts, weapons, race) = sel.Value;
        if (parts.Count == 0 && weapons.Count == 0) return;
        // keep animation choice and camera across rebuilds
        string? prevSet = _anim?.Name, prevSeq = _anim != null && _seq >= 0 && _seq < _anim.Seqs.Length ? _anim.Seqs[_seq].Name : null;
        bool hadModel = _skel != null; double y = _yaw, p = _pitch, d = _dist; var tg = _target;
        StatusText.Text = Loc.T("Building character…");
        try
        {
            var res = await Task.Run(() => CharacterBuilder.Build(race, pk, parts, weapons, _resolver));
            if (token != _charToken) return;
            var mats = new List<(string?, string)>(); for (int i = 0; i < res.Tex.Length; i++) mats.Add((res.Tex[i], ModeStr(res.Alpha[i].Item1, res.Alpha[i].Item2) + (res.Spec[i] != null ? "|spec=" + res.Spec[i] : "")));
            var info = new StringBuilder(Loc.F("Character {0}  set={1}", race, _setBox.SelectedItem) + "\n" + Loc.T("selection: ") + string.Join(", ", _slotBox.Select(b => b.SelectedItem as string ?? "-")) + "\n"); foreach (var l in res.Log) info.AppendLine("  " + l);
            var preferred = _charAnims.FirstOrDefault(a => a.Name.Equals("psa_" + race, StringComparison.OrdinalIgnoreCase)) ?? Exporter.BestAnim(res.Mesh, "", _charAnims);
            _charLast = res;
            await ShowSkeletalModel(res.Mesh, _charAnims, mats, "Personagem " + race, info, null, preferred);
            CharControls.Visibility = Visibility.Visible;
            string? want = prevSeq;
            if (!hadModel || prevSeq == null) want = SuggestedSequence(preferred);
            if (preferred != null && want != null)
            {
                int k = Array.FindIndex(preferred.Seqs, q => q.Name.Equals(want, StringComparison.OrdinalIgnoreCase));
                if (k >= 0 && k < SeqBox.Items.Count) SeqBox.SelectedIndex = k;
            }
            if (hadModel) { _yaw = y; _pitch = p; _dist = d; _target = tg; UpdateCamera(); }
            RebuildAging();
            InfoBox.Text = info.ToString();
            StatusText.Text = Loc.F("Character {0}: {1} triangles, {2} bones.", race, res.Mesh.Faces.Length / 4, res.Mesh.Bones.Length);
        }
        catch (Exception ex) { StatusText.Text = Loc.F("Build failed: {0}", ex.Message); InfoBox.Text = ex.ToString(); }
    }

    CharacterBuilder.Result? _charLast;

    string? SuggestedSequence(PtMeshAnimation? set)
    {
        if (set == null) return null;
        if (_charSuggest != null)
        {
            foreach (var n in new[] { "ready" + _charSuggest, "stand" + _charSuggest })
                { var q = set.Seqs.FirstOrDefault(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); if (q != null) return q.Name; }
        }
        return set.Seqs.FirstOrDefault(x => x.Name.StartsWith("stand", StringComparison.OrdinalIgnoreCase))?.Name;
    }

    async void OnCharExport(object s, RoutedEventArgs e)
    {
        var sel = Selection(); if (sel == null || _root == null) return;
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Character destination folder") };
        if (d.ShowDialog() != true) return;
        var (pk, parts, weapons, race) = sel.Value; string dir = d.FolderName; var anim = _anim; string root = _root;
        try
        {
            StatusText.Text = Loc.T("Exporting character…");
            string rep = await Task.Run(() =>
            {
                Directory.CreateDirectory(dir);
                var res = CharacterBuilder.Build(race, pk, parts, weapons, new MaterialResolver(root, dir));
                string r = GltfSkinExporter.Write(res.Mesh, anim ?? _charAnims.FirstOrDefault(a => a.Name.Equals("psa_" + race, StringComparison.OrdinalIgnoreCase)), Path.Combine(dir, "Character_" + race + ".gltf"), res.Tex, res.Blend, res.Alpha);
                File.WriteAllLines(Path.Combine(dir, "Character_" + race + "_parts.txt"), res.Log);
                return r;
            });
            StatusText.Text = Loc.F("Character exported to {0} ({1})", dir, rep);
        }
        catch (Exception ex) { StatusText.Text = Loc.F("Export failed: {0}", ex.Message); MessageBox.Show(ex.ToString(), Loc.T("Export character")); }
    }
}
