using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using PT2AssetsViewer;

namespace PT2AssetsViewerMG;

/// <summary>--selftest [reportDir]: drives the REAL window (UI widgets + keyboard handlers + resize) through every feature, checks invariants after each step,
/// saves screenshots of the back buffer and exits with the number of failed checks as exit code.</summary>
public sealed partial class ViewerGame
{
    IEnumerator<int>? _script; int _wait; int _pass, _fail; string? _snap; string _reportDir = ""; readonly List<string> _log = new(); int _frames2; DateTime _t0;

    void StartSelfTest()
    {
        _reportDir = _o["selftest"] == "1" ? Path.Combine(Path.GetTempPath(), "PT2AssetsViewerMG", "selftest") : _o["selftest"]; Directory.CreateDirectory(_reportDir);
        _script = Script(); _t0 = DateTime.Now;
    }

    void StepSelfTest()
    {
        if (_script == null) return;
        if (_wait > 0) { _wait--; return; }
        try
        {
            if (_script.MoveNext()) _wait = _script.Current;
            else FinishSelfTest();
        }
        catch (Exception ex) { Check(false, "script exception: " + ex); FinishSelfTest(); }
    }

    void FinishSelfTest()
    {
        _script = null; double secs = (DateTime.Now - _t0).TotalSeconds;
        _log.Add($"\nRESULT: {_pass} ok, {_fail} failed; {_frames2} frames in {secs:0.0}s ({_frames2 / Math.Max(0.1, secs):0.0} avg fps)");
        File.WriteAllLines(Path.Combine(_reportDir, "selftest.txt"), _log); Console.WriteLine(string.Join("\n", _log.TakeLast(40)));
        Environment.ExitCode = _fail; Exit();
    }

    void Check(bool ok, string what, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        var line = (ok ? "  ok   " : "  FAIL ") + what + (ok || detail == "" ? "" : "  -> " + detail); _log.Add(line); Console.WriteLine(line);
    }

    void Snap(string name) { _snap = Path.Combine(_reportDir, name + ".png"); _log.Add($"  snap {name}: {_status}"); }

    void CaptureIfRequested()
    {
        _frames2++;
        if (_snap == null) return;
        var gd = GraphicsDevice; int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight; var data = new Color[w * h];
        gd.GetBackBufferData(data); using var tex = new Texture2D(gd, w, h); tex.SetData(data); using var fs = File.Create(_snap); tex.SaveAsPng(fs, w, h); _snap = null;
    }

    static void SetCombo(Myra.Graphics2D.UI.ComboView cb, int i) => cb.SelectedIndex = i;

    string? ComboText(Myra.Graphics2D.UI.ComboView cb) => cb.SelectedIndex is int i && i >= 0 && i < cb.Widgets.Count ? (cb.Widgets[i] as Myra.Graphics2D.UI.Label)?.Text : null;

    bool Healthy(out string why)
    {
        why = "";
        if (_status.StartsWith("Failed")) { why = _status; return false; }
        if (_res == null || _res.Mesh.Faces.Length == 0) { why = "sem malha"; return false; }
        if (_pos.Any(v => !float.IsFinite(v))) { why = "NaN/∞ positions after skinning"; return false; }
        return true;
    }

    int Tris => _res?.Mesh.Faces.Length / 4 ?? 0;

    IEnumerator<int> Script()
    {
        yield return 4;
        Check(Healthy(out var w0), "carga inicial", w0); Check(_desktop != null, "painel UI criado");
        Check(_cRace.Widgets.Count == CharacterBuilder.Races.Length, "race list has 9 entries");
        Snap("01_inicial"); yield return 3;

        // ---- races through the UI combo
        for (int r = 0; r < CharacterBuilder.Races.Length; r++)
        {
            int target = (r + 1) % CharacterBuilder.Races.Length; SetCombo(_cRace, target); yield return 3;
            Check(Healthy(out var w), $"race {CharacterBuilder.Races[target]} via UI", w);
            Check(_raceIdx == target && ComboText(_cSet) == _sets[_setIdx], $"  UI in sync after switching to {CharacterBuilder.Races[target]}");
            Check(_anim != null && _seq >= 0, $"  {CharacterBuilder.Races[target]}: animation selected ({_anim?.Name}/{(_anim != null && _seq >= 0 ? _anim.Seqs[_seq].Name : "-")})");
            if (r % 4 == 0) { Snap($"02_raca_{CharacterBuilder.Races[target]}"); yield return 3; }
        }

        // ---- back to MFD, sets via UI
        SetCombo(_cRace, Array.IndexOf(CharacterBuilder.Races, "MFD")); yield return 3;
        int[] pick = [0, _sets.Count / 2, _sets.Count - 1, _sets.IndexOf("1301")];
        foreach (int si in pick.Where(x => x >= 0).Distinct())
        {
            SetCombo(_cSet, si); yield return 3;
            Check(Healthy(out var w), $"set {_sets[si]} via UI", w);
            Check(_slotId[0] == (_cat.FirstOrDefault(c => c.Slot == "upper" && c.Key == _sets[si])?.Id), $"  tronco do set {_sets[si]} aplicado");
        }
        SetCombo(_cSet, _sets.IndexOf("1301")); yield return 3; Snap("03_mfd_1301");
        yield return 3;

        // ---- per-slot items, hair/face modes
        int trisAll = Tris; Check(_slotId[4] == "12301", "set 1301 brings crown 12301 (head)");
        SetCombo(_cSlot[4], 0); yield return 3; Check(Healthy(out var w1) && _slotId[4] == null && Tris < trisAll, "removing the helmet via UI reduces triangles", w1);
        int noHelmTris = Tris; HandleKey(Keys.H, 1); yield return 3; Check(Healthy(out w1) && _hairMode == 1 && Tris == noHelmTris, "H: auto without helmet already shows hair (= forced)", w1);
        HandleKey(Keys.H, 1); yield return 3; Check(_hairMode == 2 && Tris < noHelmTris, "H: hidden hair reduces triangles");
        HandleKey(Keys.H, 1); yield return 3; Check(_hairMode == 0, "H: back to automatic");
        int withFace = Tris; HandleKey(Keys.F, 1); yield return 3; Check(Healthy(out w1) && Tris < withFace, "F: hiding the face reduces triangles", w1);
        HandleKey(Keys.F, 1); yield return 3; Check(Tris == withFace, "F: rosto de volta");
        SetCombo(_cSlot[4], _cSlot[4].Widgets.Count - 1); yield return 3; Check(Healthy(out w1) && _slotId[4] != null, "escolher elmo pela UI", w1);
        SetCombo(_cSet, _sets.IndexOf("1301")); yield return 3;

        // ---- weapons: every type through the UI
        int baseTris = Tris;
        for (int t = 1; t <= CharacterBuilder.WeaponTypes.Length; t++)
        {
            SetCombo(_cWType, t); yield return 3; string tn = CharacterBuilder.WeaponTypes[t - 1].Pkg;
            Check(Healthy(out var w) && _wItems.Count > 0, $"arma {tn}: carregada ({_wItems.Count} modelos)", w);
            Check(_res!.WeaponMats.Count == (CharacterBuilder.IsPair(tn) ? 2 : 1) && Tris > baseTris, $"  {tn}: {(CharacterBuilder.IsPair(tn) ? "pair" : "one")} of weapon(s) baked into the mesh");
            if (_wItems.Count > 1) { SetCombo(_cWItem, 1); yield return 2; Check(Healthy(out w), $"  {tn}: segundo modelo ({_wItems[1]})", w); }
        }

        // ---- aging through every level with claws (pair) and a bow
        SetCombo(_cRace, Array.IndexOf(CharacterBuilder.Races, "SFP")); yield return 3;
        SetCombo(_cWType, Array.FindIndex(CharacterBuilder.WeaponTypes, x => x.Pkg == "Claws") + 1); yield return 3;
        for (int lv = 4; lv <= 19; lv++)
        {
            SetCombo(_cAging, lv - 3); yield return 6;
            Check(Healthy(out var w) && _aging == lv, $"aging +{lv}: sem falhas", w);
            Check(_runners.Count == _res!.Anchors.Count && _runners.All(x => x.r.Count > 0), $"  +{lv}: {_runners.Count} effects with particles ({string.Join(",", _runners.Select(x => x.r.Count))})");
            bool surf = AgingSurfaceInfo.LetterFor(lv) != null; Check(surf == (_ovMats.Count > 0), $"  +{lv}: surface layer {(surf ? "present" : "absent")} ({_ovMats.Count} materials)");
            if (lv is 5 or 9 or 17 or 19) { Snap($"04_aging_{lv}"); yield return 3; }
        }
        SetCombo(_cAging, 0); yield return 3; Check(_runners.Count == 0 && _ovMats.Count == 0, "aging desligado limpa efeitos");
        SetCombo(_cWType, Array.FindIndex(CharacterBuilder.WeaponTypes, x => x.Pkg == "Bow") + 1); yield return 3;
        HandleKey(Keys.A, 1); yield return 6; Check(Healthy(out var wb) && _aging == 4 && _runners.Count == 1, "A: aging +4 com arco", wb);
        HandleKey(Keys.A, -1); yield return 3; Check(_aging == 0, "Shift+A: volta ao sem aging");

        // ---- every animation sequence of the race: skinning must stay finite
        int bad = 0; string badName = ""; var anim = _anim!;
        for (int q = 0; q < anim.Seqs.Length; q++)
        {
            SetCombo(_cSeq, q); yield return 1;
            if (!_pos.All(v => float.IsFinite(v))) { bad++; badName = anim.Seqs[q].Name; }
        }
        Check(bad == 0, $"all {anim.Seqs.Length} animation sequences produce finite positions", $"{bad} invalid, e.g.: {badName}");

        // ---- pause / keys N P R S W I
        int seq0 = _seq; HandleKey(Keys.N, 1); yield return 1; Check(_seq == (seq0 + 1) % anim.Seqs.Length, "N: next sequence");
        HandleKey(Keys.P, 1); yield return 1; Check(_seq == seq0, "P: previous sequence");
        HandleKey(Keys.Space, 1); float t0 = _time; yield return 8; Check(_paused && Math.Abs(_time - t0) < 1e-6, "Space: pause freezes the animation time");
        HandleKey(Keys.Space, 1); yield return 8; Check(!_paused && _time != t0, "Space: resumes");
        int race0 = _raceIdx; HandleKey(Keys.R, 1); yield return 3; Check(Healthy(out var wr) && _raceIdx == (race0 + 1) % 9, "R: next race", wr);
        HandleKey(Keys.R, -1); yield return 3; Check(_raceIdx == race0, "Shift+R: previous race");
        int set0 = _setIdx; HandleKey(Keys.S, 1); yield return 3; Check(Healthy(out wr) && _setIdx == (set0 + 1) % _sets.Count, "S: next set", wr);
        HandleKey(Keys.W, 1); yield return 3; Check(Healthy(out wr), "W: next weapon", wr);
        HandleKey(Keys.I, 1); yield return 3; Check(Healthy(out wr), "I: next model", wr);

        // ---- camera + window resize
        _yaw = 2.2f; _pitch = -0.4f; _dist = 150; yield return 3; Check(Healthy(out wr), "camera at another angle", wr); Snap("05_camera"); yield return 3;
        foreach (var (rw, rh) in new[] { (800, 600), (1600, 900), (1100, 800) })
        {
            _gdm.PreferredBackBufferWidth = rw; _gdm.PreferredBackBufferHeight = rh; _gdm.ApplyChanges(); yield return 4;
            Check(Healthy(out wr) && GraphicsDevice.PresentationParameters.BackBufferWidth == rw, $"redimensionar janela para {rw}x{rh}", wr);
            if (rw == 800) { Snap("06_resize_800"); yield return 3; }
        }
    }
}
