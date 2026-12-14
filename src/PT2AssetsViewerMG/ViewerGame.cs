using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using PT2AssetsViewer;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2AssetsViewerMG;

/// <summary>MonoGame port, step 2: selection by keyboard (race/set/weapon/hair), weapons baked onto bones, depth-sorted blend pass,
/// real alpha test and a masked specular shader (Char.fx).
/// Mouse: left-drag orbit, wheel zoom, right-drag raise/lower. Keys (Shift = backwards): R race, S set, W weapon type, I weapon item, H hair, F face, N/P sequence, Space pause.</summary>
public sealed partial class ViewerGame : Game
{
    readonly Dictionary<string, string> _o;
    readonly GraphicsDeviceManager _gdm;
    readonly string _root, _cache;
    // selection
    int _raceIdx, _setIdx, _wType, _wItem; int _hairMode; readonly string?[] _slotId = new string?[CharacterBuilder.Slots.Length];   // hair: 0 auto (hidden when a head piece is worn, as in the game), 1 on, 2 off
    List<PartItem> _cat = new(); List<string> _sets = new(); List<string> _wItems = new();
    readonly Dictionary<string, PtPackage> _pkgs = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Texture2D?> _texCache = new();
    MaterialResolver _resolver = null!;
    // model
    CharacterBuilder.Result? _res; SkinPose? _pose; PtMeshAnimation? _anim; List<PtMeshAnimation> _anims = new(); int _seq = -1; float _time; bool _paused;
    VertexPositionNormalTexture[] _verts = []; float[] _pos = [];
    DynamicVertexBuffer? _vb; IndexBuffer? _ib; DynamicIndexBuffer? _bib; int[] _blendIdx = [];
    readonly List<(int mat, int start, int tris)> _ranges = new(); (int a, int b, int c, int mat)[] _blendTris = [];
    Texture2D?[] _tex = [], _spec = []; TextureCube?[] _env = []; readonly Dictionary<string, TextureCube?> _cubes = new(); Texture2D?[] _ov = new Texture2D?[2]; Vector2[] _ovPan = new Vector2[2]; HashSet<int> _ovMats = new(); float _clock; Texture2D _white = null!;
    Effect _fx = null!, _fxe = null!;
    int _aging; PtPackage? _fxPkg; readonly List<(FxRunner r, CharacterBuilder.FxAnchor a)> _runners = new(); readonly Dictionary<string, (FxMesh?, Texture2D?)> _fxMeshes = new();
    float _yaw = 0.5f, _pitch = 0.15f, _dist = 340; Vector3 _target = new(0, 80, 0);
    MouseState _ms; KeyboardState _ks; string _status = "";
    RenderTarget2D? _shotRt; int _frames; readonly string? _shotPath;

    public ViewerGame(Dictionary<string, string> o)
    {
        _o = o; _shotPath = o.GetValueOrDefault("shot");
        _root = PT2PackageHarness.GameLocation.FindDataDir(o.GetValueOrDefault("root"))
            ?? throw new DirectoryNotFoundException(Loc.T("PT2 game folder not found. Use --root <game folder or Data>, the PT2_GAME_DIR/PT2_DATA variable, or open PT2AssetsViewer and pick the folder (it is saved)."));
        if (o.ContainsKey("root")) PT2PackageHarness.GameLocation.Save(_root);
        _cache = Path.Combine(Path.GetTempPath(), "PT2AssetsViewerMG", "cache"); Directory.CreateDirectory(_cache);
        _gdm = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1100, PreferredBackBufferHeight = 800, PreferMultiSampling = true, GraphicsProfile = GraphicsProfile.HiDef };
        Content.RootDirectory = "Content"; IsMouseVisible = true; Window.AllowUserResizing = true;
        if (o.TryGetValue("yaw", out var y)) _yaw = F(y) * MathF.PI / 180;
        if (o.TryGetValue("look", out var lk)) { var v = lk.Split(',').Select(F).ToArray(); _target = new(v[0], v[1], v[2]); _dist = v[3]; }
        if (o.TryGetValue("conealpha", out var ca)) FxRunner.ConeAlpha = F(ca); if (o.TryGetValue("conescale", out var cs)) FxRunner.ConeScale = F(cs);
        _hairMode = o.ContainsKey("nohair") ? 2 : o.ContainsKey("hair") ? 1 : 0; _noFace = o.ContainsKey("noface");
    }
    static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    protected override void LoadContent()
    {
        _white = new Texture2D(GraphicsDevice, 1, 1); _white.SetData([new Color(200, 200, 200, 255)]);
        _fx = Content.Load<Effect>("Char"); _fxe = Content.Load<Effect>("Fx"); FxRunner.White = new Texture2D(GraphicsDevice, 1, 1); FxRunner.White.SetData([Color.White]);
        _fx.Parameters["Light0Dir"].SetValue(Vector3.Normalize(new Vector3(-0.4f, -0.5f, -0.8f))); _fx.Parameters["Light0Col"].SetValue(new Vector3(0.6f));
        _fx.Parameters["Light1Dir"].SetValue(Vector3.Normalize(new Vector3(0.6f, -0.2f, 0.7f))); _fx.Parameters["Light1Col"].SetValue(new Vector3(0.25f));
        _fx.Parameters["Ambient"].SetValue(new Vector3(0.55f)); _fx.Parameters["SpecPower"].SetValue(24f); _fx.Parameters["SpecGain"].SetValue(0.9f);
        _resolver = new MaterialResolver(_root, _cache);
        if (_shotPath == null || _o.ContainsKey("ui")) BuildUi();
        _raceIdx = Math.Max(0, Array.IndexOf(CharacterBuilder.Races, _o.GetValueOrDefault("race", "TFH").ToUpperInvariant()));
        if (_o.TryGetValue("aging", out var ag)) _aging = int.Parse(ag);
        if (_o.ContainsKey("selftest")) StartSelfTest();
        try { LoadRace(_o.GetValueOrDefault("set", null)); if (_o.TryGetValue("weapon", out var w)) PickWeapon(w, _o.GetValueOrDefault("item", null)); Rebuild(); }
        catch (Exception ex) { _status = "Failed: " + ex.Message; Console.Error.WriteLine(ex); }
    }

    PtPackage Pkg(string name)
    {
        if (_pkgs.TryGetValue(name, out var p)) return p;
        string path = Directory.EnumerateFiles(_root, "ukx_" + name + ".ptk", SearchOption.AllDirectories).First();
        if (_pkgs.Count > 10) _pkgs.Clear();
        return _pkgs[name] = PtPackage.Load(path);
    }

    string Race => CharacterBuilder.Races[_raceIdx];

    void LoadRace(string? set)
    {
        var pk = Pkg(Race); _cat = CharacterBuilder.Catalog(pk); _anims = Exporter.ReadAnims(pk);
        _sets = _cat.Where(c => c.Key.Length > 0).Select(c => c.Key).Distinct().OrderBy(k => k.Length).ThenBy(k => k).ToList();
        _setIdx = Math.Max(0, _sets.IndexOf(set ?? (_sets.Contains("123") ? "123" : _sets.FirstOrDefault() ?? "")));
        _anim = _anims.FirstOrDefault(a => a.Name.Equals("psa_" + Race, StringComparison.OrdinalIgnoreCase));
        _wType = 0; _wItems.Clear();
        for (int i = 5; i < 7; i++) _slotId[i] = _cat.FirstOrDefault(c => c.Slot == CharacterBuilder.Slots[i])?.Id;
        if (_noFace) _slotId[5] = null;
        ApplySet();
    }
    bool _noFace, _dragFromUi;

    /// <summary>Fills the armor slots (upper, legs, boots, gloves, head) from the selected set key.</summary>
    void ApplySet()
    {
        string key = _sets.Count > 0 ? _sets[_setIdx] : "";
        for (int i = 0; i < 5; i++) _slotId[i] = _cat.FirstOrDefault(c => c.Slot == CharacterBuilder.Slots[i] && c.Key == key)?.Id;
    }

    void PickWeapon(string type, string? item)
    {
        int ti = Array.FindIndex(CharacterBuilder.WeaponTypes, t => t.Pkg.Equals(type, StringComparison.OrdinalIgnoreCase)); _wType = ti + 1; LoadWeaponItems();
        if (item != null) _wItem = Math.Max(0, _wItems.FindIndex(x => x.Equals(item, StringComparison.OrdinalIgnoreCase)));
    }

    void LoadWeaponItems()
    {
        _wItems.Clear(); _wItem = 0; if (_wType == 0) return;
        _wItems = Pkg(CharacterBuilder.WeaponTypes[_wType - 1].Pkg).Exports.Where(x => x.ClassName == "SkeletalMesh").Select(x => x.Name).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    Texture2D?[] LoadMatTextures()
    {
        var r = new Texture2D?[_res!.Tex.Length];
        for (int i = 0; i < r.Length; i++)
        {
            var (mode, cut) = _res.Alpha[i]; byte thr = 0;
            if (mode == "MASK") thr = (byte)Math.Clamp((int)Math.Round(cut * 255), 1, 255); else if (mode == "BLEND") thr = 16;
            r[i] = LoadTex(_res.Tex[i], thr);
        }
        return r;
    }

    Texture2D? LoadTex(string? rel, byte bleed = 0)
    {
        if (rel == null) return null;
        string ck = bleed == 0 ? rel : rel + "#" + bleed;
        if (_texCache.TryGetValue(ck, out var t)) return t;
        string full = Path.IsPathRooted(rel) ? rel : Path.Combine(_cache, rel.Replace('/', '\\'));
        if (File.Exists(full))
        {
            // Texture2D.FromStream zeroes the colour of alpha=0 texels; many PT2 textures keep a gloss/mask in alpha (0 = valid skin colour), so decode ourselves.
            using var fs = File.OpenRead(full); var img = StbImageSharp.ImageResult.FromStream(fs, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            if (bleed > 0) TexUtil.BleedColor(img.Data, img.Width, img.Height, bleed);
            t = new Texture2D(GraphicsDevice, img.Width, img.Height); t.SetData(img.Data);
        }
        else t = null;
        return _texCache[ck] = t;
    }

    TextureCube? LoadCube(string? rel)
    {
        if (rel == null || !rel.StartsWith("cube:")) return null;
        if (_cubes.TryGetValue(rel, out var c)) return c;
        var parts = rel[5..].Split('/'); var faces = new Texture2D?[6];
        for (int i = 0; i < 6; i++) faces[i] = LoadTex(_resolver.ResolveNamed(parts[0], parts[1] + "_" + i));
        if (faces.Any(f => f == null)) { Console.WriteLine("cubemap incompleto " + rel); return _cubes[rel] = null; }
        int sz = faces[0]!.Width; c = new TextureCube(GraphicsDevice, sz, false, SurfaceFormat.Color);
        CubeMapFace[] order = [CubeMapFace.PositiveX, CubeMapFace.NegativeX, CubeMapFace.PositiveY, CubeMapFace.NegativeY, CubeMapFace.PositiveZ, CubeMapFace.NegativeZ];
        for (int i = 0; i < 6; i++) { var px = new Color[sz * sz]; if (faces[i]!.Width == sz) faces[i]!.GetData(px); c.SetData(order[i], px); }
        Console.WriteLine($"cubemap {rel} {sz}px");
        return _cubes[rel] = c;
    }

    void Rebuild()
    {
        var pk = Pkg(Race); string key = _sets.Count > 0 ? _sets[_setIdx] : "";
        var parts = new List<PtExport>();
        bool hair = _hairMode == 1 || _hairMode == 0 && _slotId[4] == null;
        for (int i = 0; i < _slotId.Length; i++)
        {
            if (i == 6 && !hair) continue; var id = _slotId[i]; if (id == null) continue;
            var it = _cat.FirstOrDefault(c => c.Slot == CharacterBuilder.Slots[i] && c.Id == id);
            if (it != null) parts.AddRange(it.Exports.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase));
        }
        var weapons = new List<CharacterBuilder.WeaponSel>(); string wname = "-";
        if (_wType > 0 && _wItems.Count > 0)
        {
            var wt = CharacterBuilder.WeaponTypes[_wType - 1]; var wp = Pkg(wt.Pkg); wname = _wItems[_wItem];
            var ex = wp.Exports.First(x => x.ClassName == "SkeletalMesh" && x.Name == wname);
            string bone = wt.DefaultBone; weapons.Add(new(wp, ex, bone, wt.Pkg));
            if (CharacterBuilder.IsPair(wt.Pkg)) weapons.Add(new(wp, ex, bone == "SwordR" ? "SwordL" : "SwordR", wt.Pkg));
        }
        _res = CharacterBuilder.Build(Race, pk, parts, weapons, _resolver);
        var m = _res.Mesh; _pose = new SkinPose(m);
        _anim ??= Exporter.BestAnim(m, "", _anims);
        string? want = _wType > 0 ? "ready" + (CharacterBuilder.WeaponTypes[_wType - 1].Class ?? "") : null, prev = _anim != null && _seq >= 0 && _seq < _anim.Seqs.Length ? _anim.Seqs[_seq].Name : null;
        if (_anim != null)
        {
            int k = -1;
            if (_o.TryGetValue("seq", out var sq)) k = Array.FindIndex(_anim.Seqs, s => s.Name.Equals(sq, StringComparison.OrdinalIgnoreCase));
            if (k < 0 && want != null && want != "ready") k = Array.FindIndex(_anim.Seqs, s => s.Name.Equals(want, StringComparison.OrdinalIgnoreCase));
            if (k < 0 && prev != null) k = Array.FindIndex(_anim.Seqs, s => s.Name == prev);
            if (k < 0) k = Math.Max(0, Array.FindIndex(_anim.Seqs, s => s.Name.StartsWith("stand", StringComparison.OrdinalIgnoreCase)));
            _seq = k;
        }
        _tex = LoadMatTextures(); _spec = _res.Spec.Select(x => LoadTex(x)).ToArray(); _env = _res.Env.Select(LoadCube).ToArray();
        int nw = m.WedgePoint.Length, nf = m.Faces.Length / 4;
        _verts = new VertexPositionNormalTexture[nw]; _pos = new float[nw * 3];
        for (int i = 0; i < nw; i++) _verts[i].TextureCoordinate = new Vector2(m.WedgeUv[i * 2], m.WedgeUv[i * 2 + 1]);
        bool IsBlend(int mat) => mat < _res.Alpha.Length && _res.Alpha[mat].Item1 == "BLEND";
        var idx = new List<int>(); _ranges.Clear(); var bl = new List<(int, int, int, int)>();
        foreach (var g in Enumerable.Range(0, nf).GroupBy(f => (int)m.Faces[f * 4 + 3]).OrderBy(g => g.Key))
        {
            if (IsBlend(g.Key)) { foreach (int f in g) bl.Add((m.Faces[f * 4], m.Faces[f * 4 + 1], m.Faces[f * 4 + 2], g.Key)); continue; }
            int st = idx.Count; foreach (int f in g) { idx.Add(m.Faces[f * 4]); idx.Add(m.Faces[f * 4 + 1]); idx.Add(m.Faces[f * 4 + 2]); }
            _ranges.Add((g.Key, st, (idx.Count - st) / 3));
        }
        _blendTris = bl.ToArray(); _blendIdx = new int[bl.Count * 3];
        _ib?.Dispose(); _bib?.Dispose(); _vb?.Dispose();
        _ib = new IndexBuffer(GraphicsDevice, IndexElementSize.ThirtyTwoBits, Math.Max(3, idx.Count), BufferUsage.WriteOnly); if (idx.Count > 0) _ib.SetData(idx.ToArray());
        _bib = new DynamicIndexBuffer(GraphicsDevice, IndexElementSize.ThirtyTwoBits, Math.Max(3, _blendIdx.Length), BufferUsage.WriteOnly);
        _vb = new DynamicVertexBuffer(GraphicsDevice, typeof(VertexPositionNormalTexture), nw, BufferUsage.WriteOnly);
        if (_o.ContainsKey("uvdbg")) foreach (var g in Enumerable.Range(0, nf).GroupBy(f => (int)m.Faces[f * 4 + 3]))
        {
            float mnu = 1e9f, mxu = -1e9f, mnv = 1e9f, mxv = -1e9f; int bad = 0;
            foreach (int f in g) for (int k = 0; k < 3; k++) { int w = m.Faces[f * 4 + k]; float u = m.WedgeUv[w * 2], v = m.WedgeUv[w * 2 + 1]; if (!float.IsFinite(u) || !float.IsFinite(v)) { bad++; continue; } mnu = Math.Min(mnu, u); mxu = Math.Max(mxu, u); mnv = Math.Min(mnv, v); mxv = Math.Max(mxv, v); }
            Console.WriteLine($"  uv mat {g.Key}: u[{mnu},{mxu}] v[{mnv},{mxv}] bad={bad} tris={g.Count()}");
        }
        for (int i = 0; i < _res.Tex.Length; i++) Console.WriteLine($"  mat {i}: {_res.Alpha[i].Item1} {_res.Tex[i]} spec={_res.Spec[i] != null}");
        Console.WriteLine("env: " + string.Join(",", _res.Env.Where(x => x != null).Distinct()));
        _status = $"{Race} set {key} | arma {(_wType > 0 ? CharacterBuilder.WeaponTypes[_wType - 1].Pkg + ":" + wname : "-")} | {nf} tris ({_blendTris.Length} blend) | {_tex.Count(t => t != null)}/{_tex.Length} tex, {_spec.Count(t => t != null)} spec | seq {(_anim != null && _seq >= 0 ? _anim.Seqs[_seq].Name : "-")}";
        RebuildFx();
        Console.WriteLine(_status);
        if (_o.ContainsKey("listsets")) Console.WriteLine("sets: " + string.Join(" ", _sets));
        UpdateTitle();
    }

    Texture2D? FxSprite(string? pkg, string? name)
    {
        if (name == null) return null;
        foreach (var r in new[] { pkg, "EffectTextureA", "EffectTextureB" })
        {
            if (r == null) continue; string? rel = _resolver.ResolveNamed(r, name);
            if (rel != null) return LoadTex(rel);
        }
        return null;
    }

    (FxMesh?, Texture2D?) FxMeshLoad(string? pkg, string name)
    {
        string key = pkg + "/" + name; if (_fxMeshes.TryGetValue(key, out var c)) return c;
        (FxMesh?, Texture2D?) r = (null, null);
        foreach (var pn in new[] { pkg, "EffectMesh", "EffectMesh_a", "EffectEnvMesh_A" })
        {
            if (pn == null) continue;
            string? path = Directory.EnumerateFiles(_root, pn + ".pts", SearchOption.AllDirectories).FirstOrDefault(); if (path == null) continue;
            var pk = PtPackage.Load(path); var e = pk.Exports.FirstOrDefault(x => x.ClassName == "StaticMesh" && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (e == null) continue;
            var m = PtStaticMesh.Read(pk, e); var idx = new List<int>();
            foreach (var sec in m.Sections) { if (sec.IsStrip != 0) continue; for (int t = 0; t < sec.NumPrimitives; t++) { int b = sec.FirstIndex + t * 3; if (b + 2 >= m.Indices.Length) break; idx.Add(m.Indices[b]); idx.Add(m.Indices[b + 1]); idx.Add(m.Indices[b + 2]); } }
            string? tex = null; if (m.MaterialRefs.Count > 0 && m.MaterialRefs[0] != 0) tex = _resolver.ResolveTexture(pk, m.MaterialRefs[0]);
            Console.WriteLine($"fx mesh {name}: {m.VertexCount} verts, {idx.Count / 3} tris, uv={m.Uv0.Length / 2}, mats=[{string.Join(",", m.MaterialNames)}], tex={tex}");
            r = (new FxMesh(m.Positions.ToArray(), idx.ToArray(), m.Uv0.Length > 0 ? m.Uv0.ToArray() : null, tex), LoadTex(tex)); break;
        }
        return _fxMeshes[key] = r;
    }

    void RebuildFx()
    {
        _runners.Clear(); _ovMats.Clear(); if (_res == null || _aging < 4) return;
        if (AgingSurfaceInfo.LetterFor(_aging) is char L)
        {
            string? ep = Directory.EnumerateFiles(_root, "EffectTextureA.ptt", SearchOption.AllDirectories).FirstOrDefault();
            if (ep != null)
            {
                var info = AgingSurfaceInfo.Read(PtPackage.Load(ep), L);
                for (int k = 0; k < 2; k++) { _ov[k] = LoadTex(_resolver.ResolveNamed("EffectTextureA", info[k].tex)); _ovPan[k] = new Vector2((float)info[k].dx, (float)info[k].dy); }
                foreach (var (type, first, count) in _res.WeaponMats) for (int m = first; m < first + count && m < _res.Tex.Length; m++) if (_res.Tex[m] != null) _ovMats.Add(m);
                Console.WriteLine($"surface {L}: {info[0].tex} / {info[1].tex}, {_ovMats.Count} materials");
            }
        }
        _fxPkg ??= PtPackage.Load(AgingFx.FindEffectPackage(_root) ?? throw new FileNotFoundException("Priston2Effect.p"));
        foreach (var a in _res.Anchors)
        {
            string? pre = AgingFx.Prefix(a.Type); if (pre == null) continue;
            var defs = AgingFx.Load(_fxPkg, $"{pre}Aging{_aging}a"); if (defs == null) continue;
            var r = new FxRunner(defs, FxSprite, FxMeshLoad); _runners.Add((r, a));
            Console.WriteLine($"aging +{_aging} {a.Type}: {defs.Count} emissores, {r.Skipped} ignorados {string.Join(",", r.SkippedWhy)}");
        }
        _status += $" | aging +{_aging}";
    }

    void UpdateTitle() { Window.Title = "PT2 MG – " + _status; RefreshUi(); }

    void Safe(Action a) { try { a(); } catch (Exception ex) { _status = "Failed: " + ex.Message; Console.Error.WriteLine(ex); UpdateTitle(); } }

    protected override void Update(GameTime gt)
    {
        var ms = Mouse.GetState(); var ks = Keyboard.GetState(); bool shift = ks.IsKeyDown(Keys.LeftShift) || ks.IsKeyDown(Keys.RightShift); int dir = shift ? -1 : 1;
        if (ks.IsKeyDown(Keys.Escape)) Exit();
        if (IsActive && _shotPath == null)
        {
            int dx = ms.X - _ms.X, dy = ms.Y - _ms.Y; bool overUi = _desktop?.IsMouseOverGUI ?? false;
            if (overUi) { dx = dy = 0; }
            if (!overUi && !_dragFromUi && ms.LeftButton == ButtonState.Pressed && _ms.LeftButton == ButtonState.Pressed) { _yaw -= dx * 0.01f; _pitch = Math.Clamp(_pitch + dy * 0.01f, -1.4f, 1.4f); }
            if (!overUi && ms.RightButton == ButtonState.Pressed && _ms.RightButton == ButtonState.Pressed) _target.Y += dy * 0.5f;
            if (!overUi) _dist = Math.Clamp(_dist * MathF.Pow(0.999f, ms.ScrollWheelValue - _ms.ScrollWheelValue), 30, 2000);
            if (ms.LeftButton == ButtonState.Pressed && _ms.LeftButton == ButtonState.Released) _dragFromUi = overUi;
            foreach (var k in HotKeys) if (Pressed(ks, k)) HandleKey(k, dir);
        }
        _ms = ms; _ks = ks;
        _clock += (float)gt.ElapsedGameTime.TotalSeconds; if (_shotPath != null) _clock = 1.3f;
        if (!_paused && _anim != null && _seq >= 0) { float d = SkinPose.Duration(_anim, _seq); _time += (float)gt.ElapsedGameTime.TotalSeconds; if (d > 0) _time %= d; }
        base.Update(gt);
    }
    static readonly Keys[] HotKeys = [Keys.N, Keys.P, Keys.Space, Keys.R, Keys.S, Keys.W, Keys.I, Keys.H, Keys.A, Keys.F];

    /// <summary>Keyboard shortcuts (also driven by --selftest). dir = +1 / -1 (Shift).</summary>
    void HandleKey(Keys key, int dir)
    {
        switch (key)
        {
            case Keys.N when _anim != null: _seq = (_seq + dir + _anim.Seqs.Length) % _anim.Seqs.Length; _time = 0; _status = $"seq {_anim.Seqs[_seq].Name}"; UpdateTitle(); break;
            case Keys.P when _anim != null: _seq = (_seq - dir + _anim.Seqs.Length) % _anim.Seqs.Length; _time = 0; _status = $"seq {_anim.Seqs[_seq].Name}"; UpdateTitle(); break;
            case Keys.Space: _paused = !_paused; UpdateTitle(); break;
            case Keys.R: Safe(() => { _raceIdx = (_raceIdx + dir + CharacterBuilder.Races.Length) % CharacterBuilder.Races.Length; _anim = null; _seq = -1; LoadRace(null); Rebuild(); }); break;
            case Keys.S when _sets.Count > 0: Safe(() => { _setIdx = (_setIdx + dir + _sets.Count) % _sets.Count; ApplySet(); Rebuild(); }); break;
            case Keys.W: Safe(() => { int n = CharacterBuilder.WeaponTypes.Length + 1; _wType = (_wType + dir + n) % n; LoadWeaponItems(); Rebuild(); }); break;
            case Keys.I when _wItems.Count > 0: Safe(() => { _wItem = (_wItem + dir + _wItems.Count) % _wItems.Count; Rebuild(); }); break;
            case Keys.H: Safe(() => { _hairMode = (_hairMode + 1) % 3; Rebuild(); }); break;
            case Keys.A: Safe(() => { _aging = _aging < 4 ? (dir > 0 ? 4 : 19) : _aging + dir; if (_aging > 19 || _aging < 4) _aging = 0; RebuildFx(); _status = $"aging +{_aging}"; UpdateTitle(); }); break;
            case Keys.F: Safe(() => { _slotId[5] = _slotId[5] == null ? _cat.FirstOrDefault(c => c.Slot == "face")?.Id : null; Rebuild(); }); break;
        }
    }

    bool Pressed(KeyboardState k, Keys key) => k.IsKeyDown(key) && _ks.IsKeyUp(key);

    void Skin()
    {
        if (_pose == null || _vb == null || _res == null) return;
        _pose.Evaluate(_anim, _seq, _time, _pos);
        int nw = _verts.Length; for (int i = 0; i < nw; i++) { _verts[i].Position = new Vector3(_pos[i * 3], _pos[i * 3 + 1], _pos[i * 3 + 2]); _verts[i].Normal = Vector3.Zero; }
        var f = _res.Mesh.Faces;
        for (int t = 0; t < f.Length / 4; t++)
        {
            ushort a = f[t * 4], b = f[t * 4 + 1], c = f[t * 4 + 2];
            var n = Vector3.Cross(_verts[b].Position - _verts[a].Position, _verts[c].Position - _verts[a].Position);
            _verts[a].Normal += n; _verts[b].Normal += n; _verts[c].Normal += n;
        }
        for (int i = 0; i < nw; i++) { var n = _verts[i].Normal; _verts[i].Normal = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY; }
        _vb.SetData(_verts, 0, nw, SetDataOptions.Discard);
    }

    void Setup(int mat, float alphaRef, bool blend)
    {
        var tex = (mat >= 0 && mat < _tex.Length ? _tex[mat] : null) ?? _white; var sp = mat >= 0 && mat < _spec.Length ? _spec[mat] : null;
        _fx.Parameters["Tex"].SetValue(tex); _fx.Parameters["AlphaRef"].SetValue(alphaRef); _fx.Parameters["UseAlpha"].SetValue(blend ? 1f : 0f);
        _fx.Parameters["HasSpec"].SetValue(sp != null ? 1f : 0f); if (sp != null) _fx.Parameters["SpecTex"].SetValue(sp);
        var ev = mat >= 0 && mat < _env.Length ? _env[mat] : null;
        _fx.Parameters["HasEnv"].SetValue(sp != null && ev != null ? 1f : 0f); if (ev != null) _fx.Parameters["EnvTex"].SetValue(ev);
        bool ov = _ovMats.Contains(mat) && _ov[0] != null && _ov[1] != null;
        _fx.Parameters["HasOv"].SetValue(ov ? 1f : 0f);
        if (ov) { _fx.Parameters["Ov1Tex"].SetValue(_ov[0]); _fx.Parameters["Ov2Tex"].SetValue(_ov[1]); _fx.Parameters["OvPan1"].SetValue(_ovPan[0]); _fx.Parameters["OvPan2"].SetValue(_ovPan[1]); _fx.Parameters["OvTime"].SetValue(_clock); }
        _fx.CurrentTechnique.Passes[0].Apply();
    }

    void Scene(int w, int h)
    {
        var gd = GraphicsDevice; gd.Clear(new Color(38, 40, 46));
        int px0 = _desktop != null ? PanelW : 0; if (px0 > 0) { gd.Viewport = new Viewport(px0, 0, w - px0, h); w -= px0; }
        if (_vb == null || _ib == null || _res == null) return;
        Skin();
        var eye = _target + _dist * new Vector3(MathF.Sin(_yaw) * MathF.Cos(_pitch), MathF.Sin(_pitch), MathF.Cos(_yaw) * MathF.Cos(_pitch));
        var view = Matrix.CreateLookAt(eye, _target, Vector3.Up); var proj = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(35), (float)w / h, 5, 5000);
        _fx.Parameters["ViewProj"].SetValue(view * proj); _fx.Parameters["EyePos"].SetValue(eye); _vp = view * proj;
        gd.SetVertexBuffer(_vb); gd.RasterizerState = RasterizerState.CullNone; gd.SamplerStates[0] = SamplerState.AnisotropicWrap; gd.SamplerStates[1] = SamplerState.LinearWrap;
        gd.DepthStencilState = DepthStencilState.Default; gd.Indices = _ib;
        foreach (var (mat, start, tris) in _ranges)
        {
            if (_o.TryGetValue("hidemat", out var hm) && hm.Split(',').Contains(mat.ToString())) continue;
            if (_o.TryGetValue("onlymat", out var om) && !om.Split(',').Contains(mat.ToString())) continue;
            var (mode, cut) = mat < _res.Alpha.Length ? _res.Alpha[mat] : ("OPAQUE", 0.5f);
            gd.BlendState = mode == "MASK" ? BlendState.NonPremultiplied : BlendState.Opaque;
            Setup(mat, mode == "MASK" ? cut : -1f, false);
            gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, start, tris);
        }
        _lastView = view; _lastEye = eye;
        if (_blendTris.Length > 0 && _bib != null)
        {
            // back-to-front by triangle centroid distance to the eye
            var order = new (float d, int i)[_blendTris.Length];
            for (int i = 0; i < order.Length; i++)
            {
                var (a, b, c, _) = _blendTris[i]; order[i] = (Vector3.DistanceSquared((_verts[a].Position + _verts[b].Position + _verts[c].Position) / 3f, eye), i);
            }
            Array.Sort(order, (x, y) => y.d.CompareTo(x.d));
            for (int k = 0; k < order.Length; k++) { var t = _blendTris[order[k].i]; _blendIdx[k * 3] = t.a; _blendIdx[k * 3 + 1] = t.b; _blendIdx[k * 3 + 2] = t.c; }
            _bib.SetData(_blendIdx, 0, _blendIdx.Length, SetDataOptions.Discard); gd.Indices = _bib;
            gd.DepthStencilState = DepthStencilState.DepthRead; gd.BlendState = BlendState.NonPremultiplied;
            int runStart = 0;
            for (int k = 1; k <= order.Length; k++)
            {
                if (k < order.Length && _blendTris[order[k].i].mat == _blendTris[order[runStart].i].mat) continue;
                Setup(_blendTris[order[runStart].i].mat, -1f, true);
                gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, runStart * 3, k - runStart); runStart = k;
            }
        }
    }

    const int PanelW = 270;
    Matrix _vp, _lastView; Vector3 _lastEye;

    void DrawFx(float dt, Matrix viewProj)
    {
        if (_runners.Count == 0 || _pose == null) return;
        var gd = GraphicsDevice; gd.DepthStencilState = DepthStencilState.DepthRead; gd.RasterizerState = RasterizerState.CullNone; gd.SamplerStates[0] = SamplerState.LinearClamp;
        _fxe.Parameters["ViewProj"].SetValue(viewProj);
        var right = new Vector3(_lastView.M11, _lastView.M21, _lastView.M31); var up = new Vector3(_lastView.M12, _lastView.M22, _lastView.M32);
        foreach (var (r, a) in _runners)
        {
            var (q, p) = _pose!.CurrentWorld(a.Bone); var off = FxRunner.RotQ(q, a.Pos);
            r.Draw(gd, _fxe, dt, FxRunner.QMul(q, a.Quat), [p[0] + off[0], p[1] + off[1], p[2] + off[2]], right, up);
        }
    }

    protected override void Draw(GameTime gt)
    {
        if (_shotPath != null)
        {
            _shotRt ??= new RenderTarget2D(GraphicsDevice, 1024, 1024, false, SurfaceFormat.Color, DepthFormat.Depth24, 4, RenderTargetUsage.DiscardContents);
            GraphicsDevice.SetRenderTarget(_shotRt); Scene(1024, 1024); DrawFx(0.05f, _vp); GraphicsDevice.Viewport = new Viewport(0, 0, 1024, 1024); if (_o.ContainsKey("ui")) _desktop?.Render(); GraphicsDevice.SetRenderTarget(null);
            if (++_frames >= 3) { using var fs = File.Create(_shotPath); _shotRt.SaveAsPng(fs, 1024, 1024); Console.WriteLine("shot: " + _shotPath); Exit(); }
        }
        else { Scene(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height); DrawFx((float)gt.ElapsedGameTime.TotalSeconds, _vp); GraphicsDevice.Viewport = new Viewport(0, 0, GraphicsDevice.PresentationParameters.BackBufferWidth, GraphicsDevice.PresentationParameters.BackBufferHeight); _desktop?.Render(); }
        CaptureIfRequested(); StepSelfTest();   // the self-test script advances per DRAWN frame (Update may run several times per Draw)
        base.Draw(gt);
    }
}
