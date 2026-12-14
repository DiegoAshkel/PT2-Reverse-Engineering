using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PT2PackageHarness.Package;

namespace PT2PackageHarness.Meshes;

/// <summary>CSV catalog of every MeshAnimation sequence in the game packages, with name classification, timing, root speed, notifies and the models that use it.</summary>
public static class AnimCatalog
{
    private sealed record EpNotify(float Time, string Class, string Name);

    public static void Run(string dataRoot, string pt2AnimP, string csvPath)
    {
        var ci = CultureInfo.InvariantCulture;
        // --- EP_AnimData (PT2Anim.p): per model + sequence notifies ---
        var ep = new Dictionary<(string, string), List<EpNotify>>();
        if (File.Exists(pt2AnimP))
        {
            var pa = PtPackage.Load(pt2AnimP);
            foreach (var e in pa.Exports.Where(x => x.ClassName == "EP_AnimData"))
            {
                try
                {
                    var m = Regex.Match(e.Name, @"^(.*?)AnimData\d+$"); if (!m.Success) continue;
                    var tags = TagStream.Read(pa, new ByteReader(pa.Data, e.Offset), e.Offset + e.Size);
                    var seqTag = tags.FirstOrDefault(t => t.Name == "AnimSeq"); if (seqTag == null) continue;
                    string seq = pa.Names[new ByteReader(seqTag.Data).CompactIndex()];
                    var list = new List<EpNotify>();
                    var nt = tags.FirstOrDefault(t => t.Name == "Notifys");
                    if (nt != null) list.AddRange(ParseNotifys(pa, nt.Data));
                    ep[(m.Groups[1].Value.ToLowerInvariant(), seq.ToLowerInvariant())] = list;
                }
                catch { }
            }
        }
        // global pre-pass: every skeletal mesh (package, name, bone-name set) for skeleton-compatibility matching
        var allMeshes = new List<(string Pkg, string Name, HashSet<string> Bones)>();
        foreach (var f0 in Directory.EnumerateFiles(dataRoot, "*.ptk", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            PtPackage pk0; try { pk0 = PtPackage.Load(f0); } catch { continue; }
            foreach (var me in pk0.Exports.Where(x => x.ClassName == "SkeletalMesh"))
            {
                try
                {
                    var sm = PtSkeletalMesh.Read(pk0, me);
                    if (sm == null || sm.Bones.Length < 1) continue;
                    allMeshes.Add((Path.GetFileName(f0), me.Name, sm.Bones.Select(b => b.Name.ToLowerInvariant()).ToHashSet()));
                }
                catch { }
            }
        }
        Console.WriteLine($"skeletal meshes indexed: {allMeshes.Count}");
        var sb = new StringBuilder();
        sb.AppendLine("package;anim_set;sequence;category;weapon_class;direction;variant;start_frame;frames;rate_fps;duration_s;bones;max_keys;root_speed_x;root_speed_y;root_speed_z;groups;ptk_notify_count;ptk_notify_funcs;ep_model;ep_notify_count;ep_notify_times;ep_notify_classes;sets_in_package;models_match;models_count;model_examples");
        int rows = 0;
        foreach (var f in Directory.EnumerateFiles(dataRoot, "*.ptk", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            PtPackage pk; try { pk = PtPackage.Load(f); } catch { continue; }
            var sets = pk.Exports.Where(x => x.ClassName == "MeshAnimation").ToList();
            if (sets.Count == 0) continue;
            var meshes = pk.Exports.Where(x => x.ClassName == "SkeletalMesh").Select(x => x.Name).ToList();
            foreach (var se in sets)
            {
                PtMeshAnimation a; try { a = PtMeshAnimation.Read(pk, se); } catch { continue; }
                string suffix = se.Name.StartsWith("psa_", StringComparison.OrdinalIgnoreCase) ? se.Name[4..] : se.Name;
                // which meshes use this set: same name, same prefix, else every mesh of the package when it has a single set
                List<string> users; string how;
                var exact = meshes.Where(n => n.Equals(suffix, StringComparison.OrdinalIgnoreCase)).ToList();
                var pref = meshes.Where(n => n.StartsWith(suffix, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count > 0 && pref.Count <= 1) { users = exact; how = "exact"; }
                else if (pref.Count > 0) { users = pref; how = "prefix"; }
                else if (sets.Count == 1) { users = meshes; how = "package"; }
                else
                {
                    // skeleton match: every bone of the mesh exists in the animation set (how the engine binds by name); same package first
                    var an = a.BoneNames.Select(x => x.ToLowerInvariant()).ToHashSet();
                    string pn = Path.GetFileName(f);
                    var comp = allMeshes.Where(m => m.Bones.IsSubsetOf(an) && (m.Bones.Count >= 4 || (m.Pkg == pn && (an.Count <= 3 || (an.Count <= 8 && m.Bones.Count >= 3))))).OrderBy(m => m.Pkg == pn ? 0 : 1).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
                    if (comp.Count > 0) { users = comp.Select(m => m.Pkg == pn ? m.Name : m.Pkg + ":" + m.Name).ToList(); how = comp.Any(m => m.Pkg == pn) ? "skeleton" : "skeleton_xpkg"; }
                    else
                    {
                        string nsuf = NormName(suffix);
                        var fz = nsuf.Length < 4 ? new List<(string Pkg, string Name, HashSet<string> Bones)>() : allMeshes.Where(m => { var nm = NormName(m.Name); return nm.Length >= 4 && (nm.Contains(nsuf) || nsuf.Contains(nm)); })
                            .OrderBy(m => m.Pkg == pn ? 0 : 1).ToList();
                        if (fz.Count > 0) { users = fz.Select(m => m.Pkg == pn ? m.Name : m.Pkg + ":" + m.Name).ToList(); how = "name_fuzzy"; }
                        else
                        {
                            // partial skeleton: >=90% of the mesh bones (min 8) exist in the set
                            var part = allMeshes.Where(m => m.Bones.Count >= 8 && m.Bones.Count(b => an.Contains(b)) >= 0.9 * m.Bones.Count)
                                .OrderByDescending(m => m.Bones.Count(b => an.Contains(b)) / (double)m.Bones.Count).ThenBy(m => m.Pkg == pn ? 0 : 1).ToList();
                            if (part.Count > 0) { users = part.Select(m => m.Pkg == pn ? m.Name : m.Pkg + ":" + m.Name).ToList(); how = "skeleton_partial"; }
                            else { users = []; how = "unknown"; }
                        }
                    }
                }
                string epModel = suffix.ToLowerInvariant();
                for (int i = 0; i < a.Seqs.Length; i++)
                {
                    var s = a.Seqs[i];
                    var (cat, cls, dir, variant) = Classify(s.Name);
                    float fps = s.Rate, dur = fps > 0 ? s.Frames / fps : 0;
                    var chunk = i < a.Moves.Length ? a.Moves[i] : null;
                    int maxKeys = chunk == null ? 0 : chunk.Tracks.Length == 0 ? 0 : chunk.Tracks.Max(t => t.Quat.Length / 4);
                    ep.TryGetValue((epModel, s.Name.ToLowerInvariant()), out var en);
                    string Q(string v) => "\"" + v.Replace("\"", "\"\"") + "\"";
                    sb.Append(string.Join(';', Q(Path.GetFileName(f)), Q(se.Name), Q(s.Name), cat, cls, dir, variant,
                        s.Start.ToString(ci), s.Frames.ToString(ci), fps.ToString("0.###", ci), dur.ToString("0.###", ci),
                        a.BoneNames.Length.ToString(ci), maxKeys.ToString(ci),
                        chunk == null ? "" : chunk.RootSpeed[0].ToString("0.###", ci), chunk == null ? "" : chunk.RootSpeed[1].ToString("0.###", ci), chunk == null ? "" : chunk.RootSpeed[2].ToString("0.###", ci),
                        Q(string.Join('|', s.Groups)), s.Notifys.Length.ToString(ci), Q(string.Join('|', s.Notifys.Select(n => n.Func).Distinct())),
                        en == null ? "" : Q(epModel), en == null ? "" : en.Count.ToString(ci),
                        en == null ? "" : Q(string.Join('|', en.Select(n => n.Time.ToString("0.##", ci)))),
                        en == null ? "" : Q(string.Join('|', en.Select(n => n.Class).Distinct())),
                        sets.Count.ToString(ci), how, users.Count.ToString(ci), Q(string.Join('|', users.Take(6)))));
                    sb.AppendLine(); rows++;
                }
            }
        }
        File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(true));
        Console.WriteLine($"{rows} sequences -> {csvPath}");
    }

    private static string NormName(string n)
    {
        n = n.ToLowerInvariant();
        foreach (var w in new[] { "psa_", "psk_", "psg_", "_mesh", "_mash", "ani_", "anims", "anim", "ani", "mon_", "_h" }) n = n.Replace(w, "");
        return new string(n.Where(char.IsLetterOrDigit).ToArray());
    }

    // Notifys: ci count, then per element property tags {Time float, Notify object ref, ...} terminated by None.
    private static List<EpNotify> ParseNotifys(PtPackage pa, byte[] d)
    {
        var res = new List<EpNotify>();
        var r = new ByteReader(d); int n = r.CompactIndex();
        for (int k = 0; k < n; k++)
        {
            float t = 0; int obj = 0;
            while (true)
            {
                int ni = r.CompactIndex(); string nm = pa.Names[ni]; if (nm == "None") break;
                byte info = r.U8(); int type = info & 15, sc = (info >> 4) & 7; bool arr = (info & 0x80) != 0;
                if (type == 10) r.CompactIndex();
                int size = 0;
                if (type != 3 || sc >= 5) size = sc switch { 0 => 1, 1 => 2, 2 => 4, 3 => 12, 4 => 16, 5 => r.U8(), 6 => r.U16(), _ => r.I32() };
                if (arr && type != 3) { byte c = r.U8(); if (c >= 0x80) r.Position += (c & 0xC0) == 0x80 ? 1 : 3; }
                int p0 = r.Position;
                if (nm == "Time" && size == 4) t = BitConverter.ToSingle(d, p0);
                if (nm == "Notify" && size >= 1) obj = new ByteReader(d, p0).CompactIndex();
                r.Position += size;
            }
            string cls = "?", name = "";
            if (obj > 0 && obj <= pa.Exports.Length) { cls = pa.Exports[obj - 1].ClassName; name = pa.Exports[obj - 1].Name; }
            else if (obj < 0 && -obj - 1 < pa.Imports.Length) { cls = pa.Imports[-obj - 1].ClassName; name = pa.Imports[-obj - 1].ObjectName; }
            res.Add(new EpNotify(t, cls, name));
        }
        return res;
    }

    /// <summary>(category, weapon class letter, direction, variant number) from the sequence name conventions.</summary>
    public static (string Cat, string Cls, string Dir, string Var) Classify(string name)
    {
        Match m;
        if ((m = Regex.Match(name, @"^attack([A-Z])(\d+)$", RegexOptions.IgnoreCase)).Success) return ("attack", m.Groups[1].Value.ToUpperInvariant(), "", m.Groups[2].Value);
        if ((m = Regex.Match(name, @"^ready([A-Z])$", RegexOptions.IgnoreCase)).Success) return ("ready", m.Groups[1].Value.ToUpperInvariant(), "", "");
        if ((m = Regex.Match(name, @"^stand([A-Z])(\d+)$", RegexOptions.IgnoreCase)).Success) return ("stand", m.Groups[1].Value.ToUpperInvariant(), "", m.Groups[2].Value);
        if ((m = Regex.Match(name, @"^run(D?)([A-Z])([FBLR]{1,2})(\d+)$", RegexOptions.IgnoreCase)).Success)
            return (m.Groups[1].Value != "" ? "run_diagonal" : "run", m.Groups[2].Value.ToUpperInvariant(), m.Groups[3].Value.ToUpperInvariant(), m.Groups[4].Value);
        if ((m = Regex.Match(name, @"^run([FBLR])(\d+)$", RegexOptions.IgnoreCase)).Success) return ("run", "", m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value);
        if ((m = Regex.Match(name, @"^walk([A-Z])([FBLR]?)(\d+)$", RegexOptions.IgnoreCase)).Success) return ("walk", m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.ToUpperInvariant(), m.Groups[3].Value);
        if ((m = Regex.Match(name, @"^(?:M_)?(.*?)-([A-Z]{1,2})$")).Success && name.StartsWith("M_", StringComparison.Ordinal)) return ("skill_melee", m.Groups[2].Value, "", "");
        if ((m = Regex.Match(name, @"^M_(.*)-([A-Z])$")).Success) return ("skill_melee", m.Groups[2].Value, "", "");
        if ((m = Regex.Match(name, @"^(PoisonArrow|[A-Za-z]+)-([A-Z])$")).Success) return ("skill", m.Groups[2].Value, "", "");
        if ((m = Regex.Match(name, @"^(jump)([SE])([A-Z])([FBLR]{0,2})$", RegexOptions.IgnoreCase)).Success) return ("jump_" + (m.Groups[2].Value.ToUpperInvariant() == "S" ? "start" : "end"), m.Groups[3].Value.ToUpperInvariant(), m.Groups[4].Value.ToUpperInvariant(), "");
        if ((m = Regex.Match(name, @"^falling([A-Z])([FBLR]?)$", RegexOptions.IgnoreCase)).Success) return ("falling", m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.ToUpperInvariant(), "");
        string low = name.ToLowerInvariant();
        string cat = low.StartsWith("casting") ? "casting" : low.StartsWith("e_") || low.StartsWith("emo") ? "emote" : low.StartsWith("damage") ? "damage" : low.StartsWith("dead") ? "dead" :
            low.StartsWith("down") ? "down" : low.StartsWith("knockback") ? "knockback" : low.StartsWith("turn") ? "turn" : low.StartsWith("mount") ? "mount" : low.StartsWith("rest") ? "rest" :
            low.StartsWith("stand") ? "stand" : low.StartsWith("run") ? "run" : low.StartsWith("walk") ? "walk" : low.StartsWith("jump") ? "jump" : low.StartsWith("resurrection") ? "resurrection" :
            low.StartsWith("stun") ? "stun" : low.StartsWith("attack") ? "attack" : low.StartsWith("ready") ? "ready" : "other";
        return (cat, "", "", "");
    }
}
