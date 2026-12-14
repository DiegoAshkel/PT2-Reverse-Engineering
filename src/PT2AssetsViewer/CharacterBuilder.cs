using System.IO;
using System.Text.RegularExpressions;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2AssetsViewer;

public record PartItem(string Slot, string Id, string Key, List<PtExport> Exports);

/// <summary>Catalog of equipment parts of a race package and merging of parts + weapons into a single skinned mesh (shared race skeleton).</summary>
public static class CharacterBuilder
{
    public static readonly string[] Races = ["MFD", "MMD", "MMK", "SFP", "SFR", "SMP", "SMR", "TFH", "TMF"];
    public static readonly string[] Slots = ["upper", "legs", "boots", "gloves", "head", "face", "hair"];
    public static readonly string[] SlotNames = [Loc.T("Torso"), Loc.T("Legs"), Loc.T("Boots"), Loc.T("Gloves"), Loc.T("Head/helmet"), Loc.T("Face"), Loc.T("Hair")];
    /// <summary>Race code -> full name (Morion = Mo, Sophetio = So, Tempskron = Te).</summary>
    public static readonly Dictionary<string, string> RaceNames = new()
    {
        ["MFD"] = "Morion Female Disciple", ["MMD"] = "Morion Male Disciple", ["MMK"] = "Morion Male Knight",
        ["SFP"] = "Sophetio Female Pilgrim", ["SMP"] = "Sophetio Male Pilgrim", ["SFR"] = "Sophetio Female Rogue", ["SMR"] = "Sophetio Male Rogue",
        ["TFH"] = "Tempskron Female Huntress", ["TMF"] = "Tempskron Male Fighter",
    };
    public static string RaceLabel(string code) => RaceNames.TryGetValue(code, out var n) ? code + " – " + n : code;

    /// <summary>Hand occupation: OneHand = either hand (or one per hand); TwoHand = left hand supports the right one (nothing else can be held);
    /// OffHand = left hand only (shield/orbital), leaving the right hand free for a one-handed weapon.</summary>
    public enum Hands { OneHand, TwoHand, OffHand }

    // Claws are listed as 2H in-game and are shown as a pair (one per hand): the single mesh is attached to SwordR and again to SwordL.
    public static bool IsPair(string pkg) => pkg == "Claws";

    // Which types are 1H/2H is an assumption from the game rules the user described (bow/javelin/spear/staff/greatsword treated as 2H).
    public static readonly (string Pkg, string Label, string DefaultBone, string? Class, Hands Hand)[] WeaponTypes =
    [
        ("Bow", Loc.T("Bow"), "SwordL", "H", Hands.TwoHand), ("Javelin", Loc.T("Javelin"), "SwordR", "K", Hands.TwoHand), ("Spear", Loc.T("Spear"), "SwordR", "J", Hands.TwoHand),
        ("Sword", Loc.T("Sword"), "SwordR", null, Hands.OneHand), ("GSword", Loc.T("Greatsword"), "SwordR", null, Hands.TwoHand),
        ("Hammer", Loc.T("Hammer/axe"), "SwordR", null, Hands.OneHand), ("Dagger", Loc.T("Dagger"), "SwordR", null, Hands.OneHand), ("Claws", Loc.T("Claws (pair)"), "SwordR", "E", Hands.TwoHand),
        ("Staff", Loc.T("Staff"), "SwordR", null, Hands.TwoHand), ("Wand", Loc.T("Wand"), "SwordR", null, Hands.OneHand), ("Shield", Loc.T("Shield/orbital"), "SwordL", null, Hands.OffHand),
    ];

    static readonly Regex PartRx = new(@"^(?<race>[A-Za-z]{3})ge(?<s>d(?:ar|ro|bo|gl|he))(?<id>\d+)(?:_(?<p>[A-Za-z]))?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex FaceHairRx = new(@"^(?<race>[A-Za-z]{3})(?<s>face|hair)_(?<v>\w+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Set key of a torso/legs piece. Standard races: 1xx torso, 2xx legs (2xx -> 1xx). "Alt" races (TMF/MMK): 3xx torso, 4xx legs -> 1xx.</summary>
    static string ArmorKey(string id, bool alt) => id[0] == '2' || (alt && id[0] is '3' or '4') ? "1" + id[1..] : id;

    /// <summary>Set key of boots/gloves: an id equal to an armor key is that set; "alt" races use "12"+suffix (1201 -> 101, 12301 -> 1301); otherwise the leading digit is a slot prefix (1123 -> 123).</summary>
    static string BootsKey(string id, bool alt, HashSet<string> armorKeys)
    {
        if (armorKeys.Contains(id) || id.Length < 2) return id;
        if (alt) return id.Length >= 4 && id.StartsWith("12") ? "1" + id[2..] : id.Length <= 3 ? id : id[1..];
        return id[1..];
    }

    /// <summary>Groups the SkeletalMeshes of a race package by slot and item id (pieces _A/_B stay together). Key = set number shared across slots.</summary>
    public static List<PartItem> Catalog(PtPackage pk)
    {
        var map = new Dictionary<(string, string), PartItem>();
        // Armor (upper/legs) set keys: boots/gloves ids equal to an armor key ("1301") already are the set key; otherwise the leading digit is a slot prefix ("1123" -> set 123).
        // Races with the "3xx/4xx" numbering (TMF, MMK) keep torso at 3xx and legs at 4xx: 301 / 401 -> set 101, 3301 / 4301 -> set 1301; their boots/gloves are 12NN / 123NN ("12" + suffix) and heads 1NN / 13NN.
        var armorKeys = new HashSet<string>();
        bool alt = pk.Exports.Any(x => x.ClassName == "SkeletalMesh" && PartRx.Match(x.Name) is { Success: true } q && q.Groups["s"].Value.ToLowerInvariant() is "dar" or "dro" && q.Groups["id"].Value[0] == '4');
        foreach (var e in pk.Exports.Where(x => x.ClassName == "SkeletalMesh"))
        {
            var am = PartRx.Match(e.Name); if (!am.Success) continue; string asl = am.Groups["s"].Value.ToLowerInvariant()[1..], aid = am.Groups["id"].Value;
            if (asl is "ar" or "ro") armorKeys.Add(ArmorKey(aid, alt));
        }
        foreach (var e in pk.Exports.Where(x => x.ClassName == "SkeletalMesh"))
        {
            string slot, id, key;
            var m = PartRx.Match(e.Name);
            if (m.Success)
            {
                id = m.Groups["id"].Value; string s = m.Groups["s"].Value.ToLowerInvariant()[1..];
                switch (s)
                {
                    case "ar": case "ro": slot = id[0] == '2' || (alt && id[0] == '4') ? "legs" : "upper"; key = ArmorKey(id, alt); break;
                    case "bo": slot = "boots"; key = BootsKey(id, alt, armorKeys); break;
                    case "gl": slot = "gloves"; key = BootsKey(id, alt, armorKeys); break;
                    default: slot = "head"; key = id.Length >= 5 ? id[0] + id[2..] : id; break;   // 12301 = head of set 1301
                }
            }
            else
            {
                var f = FaceHairRx.Match(e.Name); if (!f.Success) continue;
                slot = f.Groups["s"].Value.ToLowerInvariant(); id = f.Groups["v"].Value; key = "";
            }
            if (!map.TryGetValue((slot, id), out var it)) map[(slot, id)] = it = new PartItem(slot, id, key, new());
            it.Exports.Add(e);
        }
        return map.Values.OrderBy(i => i.Slot).ThenBy(i => i.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public sealed class Result
    {
        public PtSkeletalMesh Mesh = null!;
        public string?[] Tex = []; public bool[] Blend = []; public (string, float)[] Alpha = []; public string?[] Spec = [], Env = [];
        public List<string> Log = new();
        public List<FxAnchor> Anchors = new();
        /// <summary>Material slot ranges (first, count) added by each baked weapon, by weapon type.</summary>
        public List<(string Type, int First, int Count)> WeaponMats = new();
    }

    /// <summary>Effect anchor of a baked weapon: the weapon mesh's "Aging" bone (local pos/quat, UE space) expressed relative to the character bone the weapon is attached to.</summary>
    public record FxAnchor(string Type, int Bone, double[] Pos, double[] Quat);

    public record WeaponSel(PtPackage Pkg, PtExport Exp, string Bone, string Type = "");

    /// <summary>Merges the parts (all sharing the race skeleton) into one mesh; weapons are baked rigidly onto a skeleton bone
    /// (vertex' = bindWorld(bone) * vertex, 100% weight), so animation moves them with that bone like in-game attachment.</summary>
    public static Result Build(string race, PtPackage racePkg, IEnumerable<PtExport> parts, IEnumerable<WeaponSel> weapons, MaterialResolver res)
    {
        var r = new Result(); PtSkeletalMesh? baseM = null;
        var pts = new List<float>(); var uv = new List<float>(); var wp = new List<ushort>(); var faces = new List<ushort>();
        var infl = new List<(float, int, int)>(); var tex = new List<string?>(); var blend = new List<bool>(); var alpha = new List<(string, float)>(); var spec = new List<string?>(); var env = new List<string?>();
        Dictionary<string, int>? boneIdx = null;

        void Append(PtSkeletalMesh m, PtPackage ctx, int[]? boneMap, float[]? xf, int rigidBone, bool bodyFallback)
        {
            int pOff = pts.Count / 3, wOff = wp.Count, mOff = tex.Count;
            if (pOff > 60000 || wOff + m.WedgePoint.Length > 65535) throw new InvalidDataException("geometria combinada excede 65535 wedges");
            for (int i = 0; i < m.Points.Length; i += 3)
            {
                if (xf == null) { pts.Add(m.Points[i]); pts.Add(m.Points[i + 1]); pts.Add(m.Points[i + 2]); }
                else { var v = new double[] { m.Points[i], m.Points[i + 1], m.Points[i + 2] }; var q = new double[] { xf[0], xf[1], xf[2], xf[3] }; var rv = Rot(q, v); pts.Add((float)(rv[0] + xf[4])); pts.Add((float)(rv[1] + xf[5])); pts.Add((float)(rv[2] + xf[6])); }
            }
            uv.AddRange(m.WedgeUv);
            foreach (var w in m.WedgePoint) wp.Add((ushort)(w + pOff));
            int nf = m.Faces.Length / 4, maxMat = 0;
            for (int f = 0; f < nf; f++)
            {
                faces.Add((ushort)(m.Faces[f * 4] + wOff)); faces.Add((ushort)(m.Faces[f * 4 + 1] + wOff)); faces.Add((ushort)(m.Faces[f * 4 + 2] + wOff));
                int mt = m.Faces[f * 4 + 3]; maxMat = Math.Max(maxMat, mt); faces.Add((ushort)(mt + mOff));
            }
            if (rigidBone >= 0) { for (int p = 0; p < m.Points.Length / 3; p++) infl.Add((1f, p + pOff, rigidBone)); }
            else foreach (var (w, p, b) in m.Influences) infl.Add((w, p + pOff, boneMap != null ? (b < boneMap.Length ? boneMap[b] : 0) : b));
            int nm = Math.Max(m.MaterialRefs.Length, maxMat + 1);
            for (int mi = 0; mi < nm; mi++)
            {
                int rf = mi < m.MaterialRefs.Length ? m.MaterialRefs[mi] : 0;
                string? t; string mode = "OPAQUE"; float cut = 0.5f; string? sp = null, ev = null;
                if (rf != 0) { t = res.ResolveTexture(ctx, rf); mode = res.LastAlphaMode; cut = res.LastAlphaCutoff; sp = res.LastSpecMask; ev = sp != null ? res.LastEnvMap : null; }
                else t = bodyFallback ? res.ResolveNamed("utx_" + race, race + "body_colorA") : null;
                tex.Add(t); blend.Add(rf != 0 && res.LastUsesAlpha); alpha.Add((mode, cut)); spec.Add(sp); env.Add(ev);
            }
        }

        foreach (var e in parts)
        {
            PtSkeletalMesh? m; try { m = PtSkeletalMesh.Read(racePkg, e); } catch (Exception ex) { r.Log.Add($"{e.Name}: {ex.Message}"); continue; }
            if (m == null || m.Bones.Length == 0) { r.Log.Add($"{e.Name}: sem geometria/esqueleto"); continue; }
            int[]? map = null;
            if (baseM == null) { baseM = m; boneIdx = new(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < m.Bones.Length; i++) boneIdx.TryAdd(m.Bones[i].Name, i); }
            else
            {
                bool same = m.Bones.Length == baseM.Bones.Length && Enumerable.Range(0, m.Bones.Length).All(i => m.Bones[i].Name.Equals(baseM.Bones[i].Name, StringComparison.OrdinalIgnoreCase));
                if (!same) { map = m.Bones.Select(b => boneIdx!.TryGetValue(b.Name, out var ix) ? ix : 0).ToArray(); r.Log.Add($"{e.Name}: esqueleto diferente, ossos remapeados por nome"); }
            }
            try { Append(m, racePkg, map, null, -1, true); r.Log.Add($"{e.Name}: {m.Faces.Length / 4} tris"); } catch (Exception ex) { r.Log.Add($"{e.Name}: {ex.Message}"); }
        }
        if (baseM == null) throw new InvalidDataException("no readable piece");
        var pose = new SkinPose(baseM);
        foreach (var w in weapons)
        {
            PtSkeletalMesh? m; try { m = PtSkeletalMesh.Read(w.Pkg, w.Exp); } catch (Exception ex) { r.Log.Add($"{w.Exp.Name}: {ex.Message}"); continue; }
            if (m == null) { r.Log.Add($"{w.Exp.Name}: unreadable"); continue; }
            if (boneIdx == null || !boneIdx.TryGetValue(w.Bone, out int bi)) { r.Log.Add($"{w.Exp.Name}: bone {w.Bone} does not exist in the skeleton"); continue; }
            var (q, p) = pose.BindWorld(bi);
            int ag = Array.FindIndex(m.Bones, b => b.Name.Equals("Aging", StringComparison.OrdinalIgnoreCase));
            if (ag >= 0) { var aq = GltfSkinExporter.Conj(m.Bones[ag].Quat, ag > 0); r.Anchors.Add(new FxAnchor(w.Type, bi, [m.Bones[ag].Pos[0], m.Bones[ag].Pos[1], m.Bones[ag].Pos[2]], [aq[0], aq[1], aq[2], aq[3]])); }
            int m0 = tex.Count;
            try { Append(m, w.Pkg, null, [(float)q[0], (float)q[1], (float)q[2], (float)q[3], (float)p[0], (float)p[1], (float)p[2]], bi, false); r.Log.Add($"{w.Exp.Name} → {w.Bone}: {m.Faces.Length / 4} tris"); r.WeaponMats.Add((w.Type, m0, tex.Count - m0)); }
            catch (Exception ex) { r.Log.Add($"{w.Exp.Name}: {ex.Message}"); }
        }
        var mesh = new PtSkeletalMesh
        {
            Name = "Character_" + race, Bones = baseM.Bones, Points = pts.ToArray(), WedgeUv = uv.ToArray(), WedgePoint = wp.ToArray(), Faces = faces.ToArray(),
            Influences = infl.ToArray(), MaterialRefs = new int[tex.Count], Lods = 1,
        };
        r.Mesh = mesh; r.Tex = tex.ToArray(); r.Blend = blend.ToArray(); r.Alpha = alpha.ToArray(); r.Spec = spec.ToArray(); r.Env = env.ToArray();
        return r;
    }

    static double[] Rot(double[] q, double[] v)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
        return [v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx)];
    }
}
