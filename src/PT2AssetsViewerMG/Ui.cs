using Microsoft.Xna.Framework;
using Myra;
using Myra.Graphics2D.Brushes;
using Myra.Graphics2D.UI;
using PT2AssetsViewer;

namespace PT2AssetsViewerMG;

/// <summary>Selection panel (Myra UI): race, set, per-slot items, weapon type/item, aging level, animation, pause.</summary>
public sealed partial class ViewerGame
{
    Desktop? _desktop; bool _uiBusy;
    ComboView _cRace = null!, _cSet = null!, _cWType = null!, _cWItem = null!, _cAging = null!, _cSeq = null!;
    readonly ComboView[] _cSlot = new ComboView[CharacterBuilder.Slots.Length];
    readonly Dictionary<ComboView, string> _sig = new();
    CheckButton _chkPause = null!; Label _lblStatus = null!;

    ComboView Combo(string caption, VerticalStackPanel parent, Action<int> onChange)
    {
        parent.Widgets.Add(new Label { Text = caption, TextColor = Color.LightGray });
        var cb = new ComboView { Width = 250 };
        cb.SelectedIndexChanged += (_, _) => { if (_uiBusy || cb.SelectedIndex == null) return; Safe(() => onChange(cb.SelectedIndex.Value)); };
        parent.Widgets.Add(cb); return cb;
    }

    void BuildUi()
    {
        MyraEnvironment.Game = this; _desktop = new Desktop();
        var stack = new VerticalStackPanel { Spacing = 3 };
        _cRace = Combo(Loc.T("Race"), stack, i => { _raceIdx = i; _anim = null; _seq = -1; LoadRace(null); Rebuild(); });
        _cSet = Combo(Loc.T("Set (fills the pieces)"), stack, i => { _setIdx = i; ApplySet(); Rebuild(); });
        for (int k = 0; k < _cSlot.Length; k++) { int slot = k; _cSlot[k] = Combo(CharacterBuilder.SlotNames[k], stack, i => { var ids = SlotIds(slot); _slotId[slot] = i == 0 ? null : ids[i - 1]; Rebuild(); }); }
        _cWType = Combo(Loc.T("Weapon"), stack, i => { _wType = i; LoadWeaponItems(); Rebuild(); });
        _cWItem = Combo(Loc.T("Weapon model"), stack, i => { _wItem = i; Rebuild(); });
        _cAging = Combo("Aging", stack, i => { _aging = i == 0 ? 0 : i + 3; RebuildFx(); _status = $"aging +{_aging}"; UpdateTitle(); });
        _cSeq = Combo(Loc.T("Animation"), stack, i => { _seq = i; _time = 0; });
        _chkPause = new CheckButton { Content = new Label { Text = Loc.T("Pause animation") } }; _chkPause.PressedChanged += (_, _) => { if (!_uiBusy) _paused = _chkPause.IsPressed; };
        stack.Widgets.Add(_chkPause);
        _lblStatus = new Label { Text = "", Wrap = true, Width = 250, TextColor = Color.Gold }; stack.Widgets.Add(_lblStatus);
        stack.Widgets.Add(new Label { Text = Loc.T("Mouse: drag rotates, wheel = zoom, right button = height.") + "\n" + Loc.T("Keys: R S W I H F A N P space (Shift = reverse)"), Wrap = true, Width = 250, TextColor = Color.Gray });
        var panel = new Panel { Width = 270, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, Padding = new Myra.Graphics2D.Thickness(8), Background = new SolidBrush(new Color(0, 0, 0, 170)) };
        var scroll = new ScrollViewer { Content = stack, ShowHorizontalScrollBar = false }; panel.Widgets.Add(scroll);
        _desktop.Root = panel;
    }

    List<string> SlotIds(int slot) => _cat.Where(c => c.Slot == CharacterBuilder.Slots[slot]).Select(c => c.Id).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Fills a combo only when its item list changed; selection is always synced.</summary>
    void Fill(ComboView cb, IReadOnlyList<string> items, int selected)
    {
        string sig = string.Join("\u0001", items);
        if (!_sig.TryGetValue(cb, out var old) || old != sig)
        {
            cb.Widgets.Clear(); foreach (var t in items) cb.Widgets.Add(new Label { Text = t }); _sig[cb] = sig;
        }
        if (items.Count > 0 && cb.SelectedIndex != selected) cb.SelectedIndex = Math.Clamp(selected, 0, items.Count - 1);
    }

    void RefreshUi()
    {
        if (_desktop == null || _uiBusy || _cat.Count == 0) return;
        _uiBusy = true;
        try
        {
            Fill(_cRace, CharacterBuilder.Races.Select(CharacterBuilder.RaceLabel).ToList(), _raceIdx);
            Fill(_cSet, _sets, _setIdx);
            for (int k = 0; k < _cSlot.Length; k++)
            {
                var ids = SlotIds(k); var items = new List<string> { Loc.T("(no piece)") }; items.AddRange(ids);
                Fill(_cSlot[k], items, _slotId[k] == null ? 0 : ids.IndexOf(_slotId[k]!) + 1);
            }
            Fill(_cWType, new[] { Loc.T("(none)") }.Concat(CharacterBuilder.WeaponTypes.Select(t => t.Label)).ToList(), _wType);
            Fill(_cWItem, _wItems.Count > 0 ? _wItems : new List<string> { "-" }, _wItem);
            Fill(_cAging, new[] { "(sem aging)" }.Concat(AgingFx.Levels.Select(l => "+" + l)).ToList(), _aging < 4 ? 0 : _aging - 3);
            Fill(_cSeq, _anim != null ? _anim.Seqs.Select(q => q.Name).ToList() : new List<string> { "-" }, Math.Max(0, _seq));
            _chkPause.IsPressed = _paused; _lblStatus.Text = _status;
        }
        finally { _uiBusy = false; }
    }
}
