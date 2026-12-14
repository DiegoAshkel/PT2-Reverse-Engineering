using PT2PackageHarness.IO;
using PT2PackageHarness.Crypto;
using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;
using PT2PackageHarness.Audio;
using PT2PackageHarness.Meshes;

static void PrintUsage()
{
    Console.WriteLine("""
PT2 Package Harness
Usage:
  dotnet run -- selftest
  dotnet run -- inspect <file> <key-hex> [--offset <n>] [--window-offset <n>] [--window-length <n>]

key-hex:
  97-byte key for OffsetKeyed transform (Decrypt family)
  35-byte key for Xor35 transform

Options:
  --offset          Logical cipher offset passed to the transform (default 0)
  --window-offset   Physical start offset in the source file (default 0)
  --window-length   Length of the bounded archive (default: remaining file)

The key must be extracted from the corresponding Core.dll image.
This tool does not assume Decrypt and DecryptPTX use the same key.
""");
}

try
{
    if (args.Length == 0 || args[0].Equals("help", StringComparison.OrdinalIgnoreCase))
    {
        PrintUsage();
        return;
    }

    if (args[0].Equals("selftest", StringComparison.OrdinalIgnoreCase))
    {
        SelfTest.Run();
        return;
    }

    if (args[0].Equals("multimat", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
    {
        var pk = PtPackage.Load(args[1]);
        foreach (var e in pk.Exports.Where(x => x.ClassName == "SkeletalMesh"))
        {
            try
            {
                var m = PtSkeletalMesh.Read(pk, e); if (m == null) continue;
                var cnt = new int[Math.Max(1, m.MaterialRefs.Length)];
                for (int f = 0; f < m.Faces.Length / 4; f++) { int mi = m.Faces[f * 4 + 3]; if (mi < cnt.Length) cnt[mi]++; }
                var mi2 = PtSkeletalMesh.ReadInline(pk, e);
                string cmp = "inline=none";
                if (mi2 != null && mi2.Faces.Length == m.Faces.Length) { int bad = 0; for (int f = 0; f < m.Faces.Length / 4; f++) if (m.Faces[f * 4 + 3] != mi2.Faces[f * 4 + 3]) bad++; cmp = $"inlineMatMismatch={bad}"; }
                else if (mi2 != null) cmp = $"inlineFaces={mi2.Faces.Length / 4}";
                Console.WriteLine($"{cmp} [{e.Index}] {e.Name} mats={m.MaterialRefs.Length} faces={m.Faces.Length / 4} perMat={string.Join(",", cnt)} off={e.Offset}");
            }
            catch { }
        }
        return;
    }

    if (args[0].Equals("infcheck", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
    {
        var pk = PtPackage.Load(args[1]);
        foreach (var e in pk.Exports.Where(x => x.ClassName == "SkeletalMesh"))
        {
            try
            {
                var m = PtSkeletalMesh.Read(pk, e); if (m == null) continue;
                var mi = PtSkeletalMesh.ReadInline(pk, e);
                if (mi?.WedgeInfluences != null && m.Influences.Length == 0) Console.WriteLine($"   dbg wedgeInf n={mi.WedgeInfluences.Length} maxBone={mi.WedgeInfluences.Max(t => t.Item3)} bones={mi.Bones.Length} minW={mi.WedgeInfluences.Min(t => t.Item1)}");
                int V = m.Points.Length / 3;
                string Stats(PtSkeletalMesh x)
                {
                    if (x.Influences == null) return "noinf";
                    var sum = new double[V]; var cnt = new int[V]; int badBone = 0;
                    foreach (var (w, pt, b) in x.Influences) { if (pt < V) { sum[pt] += w; cnt[pt]++; } if (b >= x.Bones.Length) badBone++; }
                    int none = cnt.Count(c => c == 0), badSum = sum.Where((s2, i) => cnt[i] > 0 && Math.Abs(s2 - 1) > 0.02).Count();
                    return $"used={x.Influences.Select(t => t.Item3).Distinct().Count()} inf={x.Influences.Length} noInfPts={none} sum!=1:{badSum} badBone={badBone} bones={x.Bones.Length}";
                }
                string same = "";
                if (mi?.Influences != null && m.Influences != null && !ReferenceEquals(m, mi))
                {
                    var a = m.Influences.OrderBy(t => t.Item2).ThenBy(t => t.Item3).ThenBy(t => t.Item1).ToArray();
                    var b2 = mi.Influences.OrderBy(t => t.Item2).ThenBy(t => t.Item3).ThenBy(t => t.Item1).ToArray();
                    same = a.Length == b2.Length && a.SequenceEqual(b2) ? " lazy==inline" : $" lazy({a.Length})!=inline({b2.Length})";
                }
                string wcmp = "";
                if (mi?.WedgeInfluences != null && m.Influences.Length > 0 && !m.InfluencesFromWedges && mi.Points.Length == m.Points.Length)
                {
                    var A = m.Influences.GroupBy(t => t.Item2).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Item3).ToArray());
                    var B = mi.WedgeInfluences.GroupBy(t => t.Item2).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Item3).ToArray());
                    int badp = 0;
                    foreach (var (pt, a) in A)
                    {
                        if (!B.TryGetValue(pt, out var bb2) || bb2.Length != a.Length) { badp++; continue; }
                        for (int i = 0; i < a.Length; i++) if (a[i].Item3 != bb2[i].Item3 || Math.Abs(a[i].Item1 - bb2[i].Item1) > 0.01f) { badp++; break; }
                    }
                    wcmp = $" wedgeInf: points={A.Count} bad={badp}";
                }
                Console.WriteLine($"[{e.Index}] {e.Name} {Stats(m)}{same}{wcmp}");
            }
            catch { }
        }
        return;
    }

    if (args[0].Equals("hex", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        var pk = PtPackage.Load(args[1]);
        var e = pk.Exports[int.Parse(args[2])];
        Console.WriteLine($"[{e.Index}] {e.ClassName} {e.Name} size={e.Size} outer={e.Package}");
        var sp = pk.Data.AsSpan(e.Offset, e.Size);
        for (int i = 0; i < sp.Length; i += 16) Console.WriteLine($"{i:x4}: {Convert.ToHexString(sp.Slice(i, Math.Min(16, sp.Length - i)))}");
        return;
    }

    if (args[0].Equals("export-skel", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // export-skel <ptk> <outDir> [nameFilter] [max]  : bind-pose LOD0 geometry of SkeletalMesh objects
        var pk = PtPackage.Load(args[1]);
        Directory.CreateDirectory(args[2]);
        string? filt = args.Length > 3 && args[3] != "*" ? args[3] : null;
        int max = args.Length > 4 ? int.Parse(args[4]) : int.MaxValue, ok = 0, fail = 0;
        string dataRootS = GetStringOption(args, "--data") ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, ".."));
        var resolverS = args.Contains("--no-textures") ? null : new PT2PackageHarness.Meshes.MaterialResolver(dataRootS, args[2]);
        foreach (var e in pk.Exports.Where(x => x.ClassName == "SkeletalMesh" && (filt == null || x.Name.Contains(filt, StringComparison.OrdinalIgnoreCase))))
        {
            if (ok >= max) break;
            try
            {
                var m = PT2PackageHarness.Meshes.PtSkeletalMesh.Read(pk, e);
                if (m == null) { fail++; Console.WriteLine($"  {e.Name}: geometry not found"); continue; }
                m.WriteObj(Path.Combine(args[2], e.Name + ".obj"));
                if (resolverS != null && m.MaterialRefs.Length > 0)
                {
                    var sbm = new System.Text.StringBuilder("");
                    for (int mi = 0; mi < m.MaterialRefs.Length; mi++)
                    {
                        string? tx = m.MaterialRefs[mi] == 0 ? null : resolverS.ResolveTexture(pk, m.MaterialRefs[mi]);
                        sbm.AppendLine($"newmtl mat{mi}").AppendLine("Kd 0.8 0.8 0.8");
                        if (tx != null) sbm.AppendLine($"map_Kd {tx}");
                    }
                    File.WriteAllText(Path.Combine(args[2], e.Name + ".mtl"), sbm.ToString());
                }
                ok++;
                Console.WriteLine($"  {e.Name}: points={m.Points.Length / 3} wedges={m.WedgePoint.Length} faces={m.Faces.Length / 4} lods={m.Lods}");
            }
            catch (Exception ex) { fail++; Console.WriteLine($"  {e.Name}: {ex.Message}"); }
        }
        Console.WriteLine($"skeletal meshes exported={ok} failed={fail}");
        return;
    }

    if (args[0].Equals("names", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        var pk = PtPackage.Load(args[1]);
        foreach (var a in args.Skip(2)) { int i = int.Parse(a); Console.WriteLine($"{i}: {(i >= 0 && i < pk.Names.Length ? pk.Names[i] : "?")}"); }
        return;
    }

    if (args[0].Equals("anim-csv", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // anim-csv <dataRoot> <out.csv> [PT2Anim.p]: catalog of every MeshAnimation sequence
        PT2PackageHarness.Meshes.AnimCatalog.Run(args[1], args.Length > 3 ? args[3] : Path.Combine(args[1], "..", "Bin", "PT2Anim.p"), args[2]);
        return;
    }

    if (args[0].Equals("export-anim", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // export-anim <ptk> <outDir> [meshFilter|*] [max] : skinned glTF (skeleton + weights + animations of the best-matching MeshAnimation in the same package)
        var pk = PtPackage.Load(args[1]);
        Directory.CreateDirectory(args[2]);
        string? filt = args.Length > 3 && args[3] != "*" ? args[3] : null;
        int max = args.Length > 4 ? int.Parse(args[4]) : int.MaxValue, ok = 0, fail = 0;
        string dataRootA = GetStringOption(args, "--data") ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, ".."));
        var resolver = args.Contains("--no-textures") ? null : new PT2PackageHarness.Meshes.MaterialResolver(dataRootA, args[2]);
        var anims = new List<PT2PackageHarness.Meshes.PtMeshAnimation>();
        foreach (var e in pk.Exports.Where(x => x.ClassName == "MeshAnimation"))
            try { anims.Add(PT2PackageHarness.Meshes.PtMeshAnimation.Read(pk, e)); } catch (Exception ex) { Console.WriteLine($"  anim {e.Name}: {ex.Message}"); }
        foreach (var e in pk.Exports.Where(x => x.ClassName == "SkeletalMesh" && (filt == null || x.Name.Contains(filt, StringComparison.OrdinalIgnoreCase))))
        {
            if (ok >= max) break;
            try
            {
                var m = PT2PackageHarness.Meshes.PtSkeletalMesh.Read(pk, e);
                if (m == null || m.Bones.Length == 0) { fail++; Console.WriteLine($"  {e.Name}: geometry or skeleton not found"); continue; }
                var names = m.Bones.Select(b => b.Name).ToHashSet();
                var best = anims.Where(a => a.Name.Equals("psa_" + e.Name, StringComparison.OrdinalIgnoreCase)).FirstOrDefault()
                           ?? anims.OrderByDescending(a => a.BoneNames.Count(names.Contains)).FirstOrDefault(a => a.BoneNames.Count(names.Contains) >= names.Count * 0.9);
                string?[]? mt = null; bool[]? mb = null; (string, float)[]? malpha = null;
                if (resolver != null && m.MaterialRefs.Length > 0)
                {
                    var mbl = new bool[m.MaterialRefs.Length]; malpha = new (string, float)[m.MaterialRefs.Length]; mt = new string?[m.MaterialRefs.Length];
                    for (int mi = 0; mi < mt.Length; mi++) { int r = m.MaterialRefs[mi]; mt[mi] = r == 0 ? null : resolver.ResolveTexture(pk, r); mbl[mi] = r != 0 && resolver.LastUsesAlpha; malpha[mi] = (resolver.LastAlphaMode, resolver.LastAlphaCutoff); if (Environment.GetEnvironmentVariable("PT_DBG3") != null && r != 0) { bool old = r < 0 && pk.Imports[-r - 1].ClassName != "Texture"; Console.Error.WriteLine($"ALPHA {Path.GetFileName(args[1])} {e.Name} mat{mi} old={(old ? 1 : 0)} new={(mbl[mi] ? 1 : 0)} faces={Enumerable.Range(0, m.Faces.Length / 4).Count(f => m.Faces[f * 4 + 3] == mi)}"); } }
                    if (Environment.GetEnvironmentVariable("PT_DBG") != null) for (int i = 0; i < mt.Length; i++) { int r = m.MaterialRefs[i]; Console.Error.WriteLine($"  {Path.GetFileName(args[1])} {e.Name} mat{i} ref={r} {(mt[i] == null ? "UNRESOLVED" : "ok")} faces={Enumerable.Range(0, m.Faces.Length / 4).Count(f => m.Faces[f * 4 + 3] == i)} " + (r < 0 ? pk.Imports[-r - 1].ClassName + " " + pk.Imports[-r - 1].ObjectName : r > 0 ? pk.Exports[r - 1].ClassName + " " + pk.Exports[r - 1].Name : "0")); }
                    mb = mbl;
                }
                string rep = PT2PackageHarness.Meshes.GltfSkinExporter.Write(m, best, Path.Combine(args[2], e.Name + ".gltf"), mt, mb, malpha);
                if (args.Contains("--discard")) { File.Delete(Path.Combine(args[2], e.Name + ".gltf")); File.Delete(Path.Combine(args[2], e.Name + ".bin")); }
                Console.WriteLine($"  {e.Name}: {rep} anim={(best?.Name ?? "none")}");
                ok++;
            }
            catch (Exception ex) { fail++; Console.WriteLine($"  {e.Name}: {ex.Message}"); }
        }
        if (resolver != null && resolver.Missing.Count > 0) Console.WriteLine("missing packages: " + string.Join(", ", resolver.Missing));
        Console.WriteLine($"skinned meshes exported={ok} failed={fail}");
        return;
    }

    if (args[0].Equals("imports", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
    {
        var pk = PtPackage.Load(args[1]);
        for (int i = 0; i < pk.Imports.Length; i++) { var im = pk.Imports[i]; Console.WriteLine($"{-(i + 1)}: {im.ClassName} {im.ObjectName} pkg={im.Package}"); }
        return;
    }

    if (args[0].Equals("animref", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        var pk = PtPackage.Load(args[1]);
        var e = pk.Exports.First(x => x.Name == args[2]);
        var anims = pk.Exports.Where(x => x.ClassName == "MeshAnimation").ToList();
        foreach (var a in anims)
        {
            int idx = a.Index + 1;
            for (int p = e.Offset; p < e.Offset + e.Size - 5; p++)
            {
                try { var r = new PT2PackageHarness.Package.ByteReader(pk.Data, p); if (r.CompactIndex() == idx && r.Position - p <= 2) Console.WriteLine($"{a.Name} ref={idx} at -{e.Offset + e.Size - p} len={r.Position - p}"); } catch { }
            }
        }
        return;
    }

    if (args[0].Equals("boneoverlap", StringComparison.OrdinalIgnoreCase) && args.Length >= 4)
    {
        // boneoverlap <dataRoot> <setPkgFile> <setName>: best bone-name overlap of every skeletal mesh vs the set
        var pa = PtPackage.Load(args[2]);
        var se = pa.Exports.First(x => x.ClassName == "MeshAnimation" && x.Name == args[3]);
        var an = PT2PackageHarness.Meshes.PtMeshAnimation.Read(pa, se).BoneNames.Select(x => x.ToLowerInvariant()).ToHashSet();
        Console.WriteLine("set bones: " + string.Join(",", an.Take(60)));
        var res = new List<(double, int, string)>();
        foreach (var f in Directory.EnumerateFiles(args[1], "*.ptk", SearchOption.AllDirectories))
        {
            PtPackage pk; try { pk = PtPackage.Load(f); } catch { continue; }
            foreach (var me in pk.Exports.Where(x => x.ClassName == "SkeletalMesh"))
                try { var sm = PT2PackageHarness.Meshes.PtSkeletalMesh.Read(pk, me); if (sm == null || sm.Bones.Length < 8) continue; int hit = sm.Bones.Count(b => an.Contains(b.Name.ToLowerInvariant())); res.Add((hit / (double)sm.Bones.Length, sm.Bones.Length, Path.GetFileName(f) + ":" + me.Name)); } catch { }
        }
        foreach (var x in res.OrderByDescending(x => x.Item1).Take(12)) Console.WriteLine($"{x.Item1:0.00} nb={x.Item2} {x.Item3}");
        return;
    }

    if (args[0].Equals("unreadable", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
    {
        foreach (var f in Directory.EnumerateFiles(args[1], "*.ptk", SearchOption.AllDirectories))
        {
            PtPackage pk; try { pk = PtPackage.Load(f); } catch { continue; }
            foreach (var me in pk.Exports.Where(x => x.ClassName == "SkeletalMesh"))
            { string why = ""; try { var sm = PT2PackageHarness.Meshes.PtSkeletalMesh.Read(pk, me); if (sm == null) why = "null"; else if (sm.Bones.Length < 1) why = "nobones"; } catch (Exception ex) { why = ex.Message; }
              if (why != "") Console.WriteLine($"{Path.GetFileName(f)}:{me.Name} size={me.Size} {why}"); }
        }
        return;
    }

    if (args[0].Equals("meshbones", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        var pk = PtPackage.Load(args[1]);
        foreach (var me in pk.Exports.Where(x => x.ClassName == "SkeletalMesh" && x.Name.Contains(args[2], StringComparison.OrdinalIgnoreCase)))
        { var sm = PT2PackageHarness.Meshes.PtSkeletalMesh.Read(pk, me); Console.WriteLine($"{me.Name}: " + (sm == null ? "null" : string.Join(",", sm.Bones.Select(b => b.Name)))); }
        return;
    }

    if (args[0].Equals("boneverts", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        var pk = PtPackage.Load(args[1]);
        foreach (var me in pk.Exports.Where(x => x.ClassName == "SkeletalMesh" && x.Name.Equals(args[2], StringComparison.OrdinalIgnoreCase)))
        {
            var sm = PT2PackageHarness.Meshes.PtSkeletalMesh.Read(pk, me); if (sm == null) continue;
            Console.WriteLine($"{me.Name}: points={sm.Points.Length / 3} faces={sm.Faces.Length / 4} mats={string.Join(",", sm.MaterialRefs)}");
            for (int b = 0; b < sm.Bones.Length; b++)
            {
                var inf = sm.Influences.Where(i => i.Bone == b).ToArray(); var bn = sm.Bones[b];
                string bb = "";
                if (inf.Length > 0) { var pts = inf.Select(i => i.Point).Distinct().ToArray(); bb = $" verts={pts.Length} x[{pts.Min(i => sm.Points[i * 3]):F1},{pts.Max(i => sm.Points[i * 3]):F1}] y[{pts.Min(i => sm.Points[i * 3 + 1]):F1},{pts.Max(i => sm.Points[i * 3 + 1]):F1}] z[{pts.Min(i => sm.Points[i * 3 + 2]):F1},{pts.Max(i => sm.Points[i * 3 + 2]):F1}]"; }
                Console.WriteLine($"  {bn.Name} parent={bn.Parent} pos=({bn.Pos[0]:F1},{bn.Pos[1]:F1},{bn.Pos[2]:F1}) infl={inf.Length}{bb}");
            }
        }
        return;
    }

    if (args[0].Equals("effect", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // effect <pkg> <className> : emitters (outer = class) with decoded key properties
        var pk = PtPackage.Load(args[1]);
        string RefName(int r) => r < 0 ? (-r - 1 < pk.Imports.Length ? pk.Imports[-r - 1].ClassName + ":" + pk.Imports[-r - 1].ObjectName : "imp?" + r) : r > 0 ? (r - 1 < pk.Exports.Length ? pk.Exports[r - 1].ClassName + ":" + pk.Exports[r - 1].Name : "exp?" + r) : "null";
        foreach (var cls in pk.Exports.Where(x => x.ClassName == "Class" && x.Name.Equals(args[2], StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"== {cls.Name} [{cls.Index}]");
            foreach (var e in pk.Exports.Where(x => x.Package == cls.Index + 1))
            {
                Console.WriteLine($"  [{e.Index}] {e.ClassName} {e.Name}");
                try
                {
                    var r = new PT2PackageHarness.Package.ByteReader(pk.Data, e.Offset);
                    foreach (var t in PT2PackageHarness.Meshes.TagStream.Read(pk, r, e.Offset + e.Size))
                    {
                        string v = t.Type switch { 5 => RefName(PT2PackageHarness.Meshes.TagStream.Ref(t.Data)), 4 when t.Data.Length == 4 => BitConverter.ToSingle(t.Data).ToString("G5", System.Globalization.CultureInfo.InvariantCulture), 2 when t.Data.Length == 4 => BitConverter.ToInt32(t.Data).ToString(), 1 => t.Data.Length > 0 ? t.Data[0].ToString() : "", 3 => "true", 10 when t.Data.Length == 12 => string.Join(",", PT2PackageHarness.Meshes.TagStream.Floats(t.Data).Select(f => f.ToString("G5", System.Globalization.CultureInfo.InvariantCulture))), _ => Convert.ToHexString(t.Data) };
                        Console.WriteLine($"      {t.Name}[{t.ArrayIndex}]={v}");
                    }
                }
                catch (Exception ex) { Console.WriteLine("      ERR " + ex.Message); }
            }
        }
        return;
    }

    if (args[0].Equals("aging-csv", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // aging-csv <Priston2Effect.p> <out.csv> [nameRegex]: one row per effect class (default: names containing "aging") with decoded emitter summary
        var pk = PtPackage.Load(args[1]);
        var rx = new System.Text.RegularExpressions.Regex(args.Length > 3 ? args[3] : "aging", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        string RefName(int r) => r < 0 ? (-r - 1 < pk.Imports.Length ? pk.Imports[-r - 1].ObjectName : "?") : r > 0 && r - 1 < pk.Exports.Length ? pk.Exports[r - 1].Name : "";
        var colRx = new System.Text.RegularExpressions.Regex("0524[0-9A-F]{8}042A04([0-9A-F]{8})");
        string Rgb(string bgra) => bgra[4..6] + bgra[2..4] + bgra[0..2];
        var sbc = new System.Text.StringBuilder("class,weapon,level,variant,emitters,sprite,mesh,beam,ribbon,max_particles_sum,textures,static_meshes,first_color_start,first_color_end\n");
        var emByOuter = pk.Exports.Where(x => x.ClassName.EndsWith("Emitter")).ToLookup(x => x.Package);
        foreach (var cls in pk.Exports.Where(x => x.ClassName == "Class" && rx.IsMatch(x.Name)).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            var ems = emByOuter[cls.Index + 1].ToList(); int sp = 0, me = 0, be = 0, ri = 0, max = 0; var tex = new SortedSet<string>(); var meshes = new SortedSet<string>(); string c0 = "", c1 = "";
            foreach (var e in ems)
            {
                if (e.ClassName == "SpriteEmitter") sp++; else if (e.ClassName == "MeshEmitter") me++; else if (e.ClassName == "BeamEmitter") be++; else if (e.ClassName == "RibbonEmitter") ri++;
                try
                {
                    foreach (var t in PT2PackageHarness.Meshes.TagStream.Read(pk, new PT2PackageHarness.Package.ByteReader(pk.Data, e.Offset), e.Offset + e.Size))
                    {
                        if (t.Name == "Texture" && t.Type == 5) tex.Add(RefName(PT2PackageHarness.Meshes.TagStream.Ref(t.Data)));
                        else if (t.Name == "StaticMesh" && t.Type == 5) meshes.Add(RefName(PT2PackageHarness.Meshes.TagStream.Ref(t.Data)));
                        else if (t.Name == "MaxParticles" && t.Data.Length == 4) max += BitConverter.ToInt32(t.Data);
                        else if (t.Name == "ColorScale" && c0 == "") { var h = Convert.ToHexString(t.Data); var ms = colRx.Matches(h); if (ms.Count > 0) { c0 = Rgb(ms[0].Groups[1].Value); c1 = Rgb(ms[^1].Groups[1].Value); } }
                    }
                }
                catch { }
            }
            var nm = System.Text.RegularExpressions.Regex.Match(cls.Name, @"^(?<w>.*?)Aging(?<l>\d+)(?<v>.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            sbc.AppendLine(string.Join(",", cls.Name, nm.Success ? nm.Groups["w"].Value : "", nm.Success ? nm.Groups["l"].Value : "", nm.Success ? nm.Groups["v"].Value : "", ems.Count, sp, me, be, ri, max, string.Join("|", tex), string.Join("|", meshes), c0, c1));
        }
        File.WriteAllText(args[2], sbc.ToString()); Console.WriteLine("rows written: " + (sbc.ToString().Split('\n').Length - 2));
        return;
    }

    if (args[0].Equals("findref", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // findref <pkg> <objectRef> : exports whose bytes contain the compact-index encoding of the object reference (negative = import)
        var pk = PtPackage.Load(args[1]); int r = int.Parse(args[2]); bool neg = r < 0; int v = Math.Abs(r);
        var enc = new List<byte>(); byte b0 = (byte)((neg ? 0x80 : 0) | (v > 0x3F ? 0x40 : 0) | (v & 0x3F)); enc.Add(b0); v >>= 6;
        while (v > 0) { byte b = (byte)(v & 0x7F); v >>= 7; if (v > 0) b |= 0x80; enc.Add(b); }
        var pat = enc.ToArray();
        foreach (var e in pk.Exports)
        {
            var sp = pk.Data.AsSpan(e.Offset, e.Size); int at = sp.IndexOf(pat);
            if (at >= 0) Console.WriteLine($"[{e.Index}] {e.ClassName} {e.Name} outer={e.Package} size={e.Size} at={at}");
        }
        return;
    }

    if (args[0].Equals("findname", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        foreach (var f in Directory.EnumerateFiles(args[1], "*.*", SearchOption.AllDirectories))
        {
            PtPackage pk; try { pk = PtPackage.Load(f); } catch { continue; }
            var hits = pk.Names.Where(n => n.Contains(args[2], StringComparison.OrdinalIgnoreCase)).Take(5).ToList();
            var ex = pk.Exports.Where(x => x.Name.Contains(args[2], StringComparison.OrdinalIgnoreCase)).Select(x => x.ClassName + ":" + x.Name).Take(5).ToList();
            if (hits.Count > 0 || ex.Count > 0) Console.WriteLine($"{f} names=[{string.Join(",", hits)}] exports=[{string.Join(",", ex)}]");
        }
        return;
    }

    if (args[0].Equals("tags", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // tags <pkg> <exportClassName|index> [max]: dump property tags of actor-style exports
        var pk = PtPackage.Load(args[1]);
        int max = args.Length > 3 ? int.Parse(args[3]) : 3, shown = 0;
        foreach (var e in pk.Exports)
        {
            if (!(e.ClassName == args[2] || e.Index.ToString() == args[2])) continue;
            if (shown++ >= max) break;
            Console.WriteLine($"[{e.Index}] {e.ClassName} {e.Name} names[0]={pk.Names[0]}");
            try
            {
                var r = new PT2PackageHarness.Package.ByteReader(pk.Data, e.Offset);
                if (!(args.Length > 4 && args[4] == "raw")) { r.CompactIndex(); r.CompactIndex(); r.Position += 13; }
                foreach (var t in PT2PackageHarness.Meshes.TagStream.Read(pk, r, e.Offset + e.Size))
                    Console.WriteLine($"   {t.Name}[{t.ArrayIndex}] type={t.Type} {Convert.ToHexString(t.Data)}");
            }
            catch (Exception ex) { Console.WriteLine("   ERR " + ex.Message); }
        }
        return;
    }

    if (args[0].Equals("list", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
    {
        var pk = PtPackage.Load(args[1]);
        Console.WriteLine($"{args[1]}: v{pk.Version}/{pk.Licensee} names={pk.Names.Length} imports={pk.Imports.Length} exports={pk.Exports.Length}");
        foreach (var e in pk.Exports) Console.WriteLine($"  [{e.Index}] {e.ClassName,-16} {e.Name,-32} off={e.Offset} size={e.Size}");
        return;
    }

    if (args[0].Equals("export", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        var pk = PtPackage.Load(args[1]);
        Directory.CreateDirectory(args[2]);
        int ok = 0, fail = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in pk.Exports.Where(x => x.ClassName == "Texture"))
        {
            try
            {
                var t = PtTexture.Read(pk, e);
                var m = t.Mips[0];
                string safe = string.Concat(e.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                string b = Path.Combine(args[2], safe);
                if (!used.Add(safe)) b += "_" + e.Index;
                var rgba = TexDecoder.ToRgba(t.Format, m.USize, m.VSize, m.Data, t.Palette);
                if (rgba != null) ImageWriters.WritePng(b + ".png", m.USize, m.VSize, rgba);
                bool dds = ImageWriters.WriteDds(b + ".dds", t);
                Console.WriteLine($"{e.Name}: {t.Format} {m.USize}x{m.VSize} mips={t.Mips.Count} png={(rgba != null)} dds={dds}");
                if (rgba != null || dds) ok++; else fail++;
            }
            catch (Exception ex) { Console.WriteLine($"{e.Name}: FAILED {ex.Message}"); fail++; }
        }
        Console.WriteLine($"exported={ok} failed={fail}");
        return;
    }

    if (args[0].Equals("export-sounds", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        // <file.pta | dir> <outdir>: one subfolder per package.
        var files = Directory.Exists(args[1]) ? Directory.EnumerateFiles(args[1], "*.pta", SearchOption.AllDirectories).ToArray() : [args[1]];
        int ok = 0, fail = 0; long bytes = 0; var types = new SortedDictionary<string, int>(); int riff = 0;
        foreach (var f in files)
        {
            var pk = PtPackage.Load(f);
            string dir = Path.Combine(args[2], Path.GetFileNameWithoutExtension(f));
            Directory.CreateDirectory(dir);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in pk.Exports.Where(x => x.ClassName == "Sound"))
            {
                try
                {
                    var snd = PtSound.Read(pk, e);
                    string safe = string.Concat(e.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                    if (!used.Add(safe)) safe += "_" + e.Index;
                    File.WriteAllBytes(Path.Combine(dir, safe + "." + snd.FileType.ToLowerInvariant()), snd.Data);
                    types[snd.FileType] = types.GetValueOrDefault(snd.FileType) + 1;
                    if (snd.Data.Length > 4 && snd.Data[0] == 'R' && snd.Data[1] == 'I' && snd.Data[2] == 'F' && snd.Data[3] == 'F') riff++;
                    bytes += snd.Data.Length; ok++;
                }
                catch (Exception ex) { fail++; if (fail <= 10) Console.WriteLine($"{Path.GetFileName(f)}:{e.Name}: {ex.Message}"); }
            }
        }
        Console.WriteLine($"sounds exported={ok} failed={fail} bytes={bytes} riff-header={riff}");
        foreach (var kv in types) Console.WriteLine($"  {kv.Key}: {kv.Value}");
        return;
    }

    if (args[0].Equals("export-map", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        string dataRoot = GetStringOption(args, "--data") ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, ".."));
        int max = args.Contains("--no-actors") ? 0 : (int)GetLongOption(args, "--max-actors", int.MaxValue);
        var ex = new SceneExporter(dataRoot, args[2]);
        string nm = Path.GetFileNameWithoutExtension(args[1]);
        if (!args.Contains("--no-actors")) ex.Export(args[1], nm, max, args.Contains("--include-collision"));
        if (!args.Contains("--no-brushes"))
        {
            var (ba, bp, bbad, bno) = BrushExporter.Export(PtPackage.Load(args[1]), args[2], nm);
            Console.WriteLine($"  brushes: actors={ba} polys={bp} badPolys={bbad} modelWithoutPolys={bno}");
        }
        if (!args.Contains("--no-bsp")) Console.WriteLine("  " + ex.ExportBsp(args[1], nm));
        Console.WriteLine("  " + AntiPortalExporter.Export(PtPackage.Load(args[1]), args[2], nm));
        if (!args.Contains("--no-trees"))
            Console.WriteLine("  " + TreeExporter.Export(PtPackage.Load(args[1]), dataRoot, new MaterialResolver(dataRoot, args[2]), args[2], nm, GetStringOption(args, "--treegen"), (float)(GetLongOption(args, "--tree-scale", 1))));
        if (!args.Contains("--no-terrain")) Console.WriteLine("  " + ex.ExportTerrain(args[1], nm, (int)GetLongOption(args, "--bake", 2048)));
        Console.WriteLine($"{nm}: actors={ex.Actors} placed={ex.Placed} noMesh={ex.SkippedNoMesh} collisionProxies={ex.SkippedCollision} limited={ex.SkippedLimit} failed={ex.Failed} verts={ex.Vertices} tris={ex.Triangles} missingMeshPackages=[{string.Join(",", ex.MissingMeshPackages)}]");
        return;
    }

    if (args[0].Equals("scan-meshes", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
    {
        var files = Directory.Exists(args[1]) ? Directory.EnumerateFiles(args[1], "*.pts", SearchOption.AllDirectories).ToArray() : [args[1]];
        int ok = 0, fail = 0, rest = 0, multiUv = 0; long verts = 0, tris = 0; var errs = new Dictionary<string, int>();
        foreach (var f in files)
        {
            PtPackage pk;
            try { pk = PtPackage.Load(f); } catch (Exception ex) { Console.WriteLine($"{f}: {ex.Message}"); continue; }
            foreach (var e in pk.Exports.Where(x => x.ClassName == "StaticMesh"))
            {
                try
                {
                    var m = PtStaticMesh.Read(pk, e); ok++; verts += m.VertexCount; tris += m.Indices.Length / 3;
                    if (m.UnparsedBytes > 0) rest++;
                    if (m.UvStreamCount > 1) multiUv++;
                }
                catch (Exception ex)
                {
                    fail++; string k = System.Text.RegularExpressions.Regex.Replace(ex.Message, @"\d+", "N");
                    errs[k] = errs.GetValueOrDefault(k) + 1;
                    if (fail <= 5) Console.WriteLine($"{Path.GetFileName(f)}:{e.Name}: {ex.Message}");
                }
            }
        }
        Console.WriteLine($"meshes ok={ok} fail={fail} withTrailingData={rest} multiUV={multiUv} verts={verts} tris={tris}");
        foreach (var kv in errs.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Value}x {kv.Key}");
        return;
    }

    if (args[0].Equals("export-meshes", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
    {
        var pk = PtPackage.Load(args[1]);
        Directory.CreateDirectory(args[2]);
        int ok = 0, fail = 0, lim = args.Length > 3 && int.TryParse(args[3], out var l0) ? l0 : int.MaxValue;
        // Textures are linked when a Data root is given (--data <dir>) or inferred as the parent of the .pts folder.
        string dataRoot = GetStringOption(args, "--data") ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, ".."));
        bool link = !args.Contains("--no-textures");
        var resolver = link ? new MaterialResolver(dataRoot, args[2]) : null; int noMat = 0, failedRefs = 0;
        foreach (var e in pk.Exports.Where(x => x.ClassName == "StaticMesh").Take(lim))
        {
            try
            {
                var m = PtStaticMesh.Read(pk, e);
                string safe = string.Concat(e.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                var tex = resolver == null ? null : m.MaterialRefs.Select(rf => { if (rf == 0) { noMat++; return (string?)null; } var t = resolver.ResolveTexture(pk, rf); if (t == null && failedRefs++ < 8) Console.WriteLine($"   unresolved: {e.Name} ref={rf} {(rf < 0 && -rf - 1 < pk.Imports.Length ? pk.Imports[-rf - 1].ClassName + ':' + pk.Imports[-rf - 1].ObjectName : "export")}"); return t; }).ToList();
                m.WriteObj(Path.Combine(args[2], safe + ".obj"), tex);
                Console.WriteLine($"{e.Name}: verts={m.VertexCount} tris={m.Indices.Length / 3} sections={m.Sections.Count} textured={(tex == null ? "-" : tex.Count(t => t != null) + "/" + tex.Count)}");
                ok++;
            }
            catch (Exception ex) { Console.WriteLine($"{e.Name}: FAILED {ex.Message}"); fail++; }
        }
        Console.WriteLine($"exported={ok} failed={fail}" + (resolver == null ? "" : $" textures resolved={resolver.Resolved} unresolved={resolver.Unresolved} missingPackages=[{string.Join(",", resolver.Missing)}] sectionsWithoutMaterial={noMat}"));
        return;
    }

    if (args[0].Equals("scan", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
    {
        var fmts = new SortedDictionary<string, int>(); int files = 0, bad = 0, texCount = 0, texFail = 0;
        foreach (var f in Directory.EnumerateFiles(args[1], "*.*", SearchOption.AllDirectories)
                     .Where(x => x.EndsWith(".ptt", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var pk = PtPackage.Load(f); files++;
                foreach (var e in pk.Exports.Where(x => x.ClassName == "Texture"))
                {
                    texCount++;
                    try { var t = PtTexture.Read(pk, e); var k = t.Format.ToString(); fmts[k] = fmts.GetValueOrDefault(k) + 1;
                          if (args.Length > 2 && k == args[2] && fmts[k] <= 3) Console.WriteLine($"  {k}: {f} :: {e.Name} {t.Mips[0].USize}x{t.Mips[0].VSize} mips={t.Mips.Count} bytes={t.Mips[0].Data.Length} props={string.Join(",", t.Properties.Keys)}"); }
                    catch (Exception ex) { texFail++; if (texFail <= 10) Console.WriteLine($"{Path.GetFileName(f)}:{e.Name}: {ex.Message}"); }
                }
            }
            catch (Exception ex) { bad++; Console.WriteLine($"{f}: {ex.Message}"); }
        }
        Console.WriteLine($"files={files} bad={bad} textures={texCount} texFail={texFail}");
        foreach (var kv in fmts) Console.WriteLine($"  {kv.Key}: {kv.Value}");
        return;
    }

    if (!args[0].Equals("inspect", StringComparison.OrdinalIgnoreCase) || args.Length < 3)
    {
        PrintUsage();
        Environment.ExitCode = 2;
        return;
    }

    string path = args[1];
    byte[] key = Convert.FromHexString(args[2].Replace(" ", "").Replace("-", ""));
    long cipherOffset = GetLongOption(args, "--offset", 0);
    long windowOffset = GetLongOption(args, "--window-offset", 0);

    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    long windowLength = GetLongOption(args, "--window-length", file.Length - windowOffset);

    if (windowOffset < 0 || windowLength < 0 || windowOffset > file.Length - windowLength)
        throw new ArgumentOutOfRangeException(nameof(windowOffset), "Window lies outside the input file.");

    using var bounded = new BoundedStream(file, windowOffset, windowLength, leaveOpen: true);

    IByteTransform transform = key.Length switch
    {
        97 => new OffsetKeyedTransform(key),
        35 => new Xor35Transform(key),
        _ => throw new ArgumentException($"Unsupported key length {key.Length}; expected 97 or 35 bytes.")
    };

    using var decrypted = new DecryptingStream(bounded, transform, cipherOffset, leaveOpen: true);
    PackageSummary summary = PackageSummaryReader.Read(decrypted, decrypted.Length);

    Console.WriteLine(summary);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message}");
    Environment.ExitCode = 1;
}

static string? GetStringOption(string[] a, string name)
{
    for (int i = 0; i < a.Length - 1; i++) if (a[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return a[i + 1];
    return null;
}

static long GetLongOption(string[] arguments, string name, long defaultValue)
{
    for (int i = 0; i < arguments.Length - 1; i++)
    {
        if (arguments[i].Equals(name, StringComparison.OrdinalIgnoreCase))
            return long.Parse(arguments[i + 1], System.Globalization.CultureInfo.InvariantCulture);
    }
    return defaultValue;
}

internal static class SelfTest
{
    public static void Run()
    {
        // Verify transform is deterministic across different read chunk sizes.
        byte[] key = Enumerable.Range(0, 97).Select(i => (byte)(i * 7 + 3)).ToArray();
        byte[] plain = new byte[4096];
        new Random(12345).NextBytes(plain);

        OffsetKeyedTransform transform = new(key);
        byte[] encrypted = EncryptForTest(plain, key, 11);

        byte[] decryptedWhole = (byte[])encrypted.Clone();
        transform.Transform(decryptedWhole, 0, decryptedWhole.Length, 11);
        Assert(plain.SequenceEqual(decryptedWhole), "Decrypt transform did not recover the synthetic plaintext.");

        using var backing = new MemoryStream(encrypted);
        using var bounded = new BoundedStream(backing, 17, 3000, leaveOpen: true);
        using var stream = new DecryptingStream(bounded, transform, 11, leaveOpen: true);

        byte[] actual = new byte[(int)stream.Length];
        int total = 0;
        int[] chunks = [1, 7, 64, 3, 511, 1024];
        int index = 0;
        while (total < actual.Length)
        {
            int requested = Math.Min(chunks[index++ % chunks.Length], actual.Length - total);
            int read = stream.Read(actual, total, requested);
            if (read == 0) break;
            total += read;
        }

        byte[] expected = encrypted.AsSpan(17, 3000).ToArray();
        transform.Transform(expected, 0, expected.Length, 11);
        Assert(total == actual.Length, "Unexpected short read.");
        Assert(expected.SequenceEqual(actual), "Chunked DecryptingStream output differs from buffer transform.");

        stream.Position = 123;
        byte[] probe = new byte[29];
        int probeRead = stream.Read(probe, 0, probe.Length);
        byte[] expectedProbe = encrypted.AsSpan(17 + 123, probeRead).ToArray();
        transform.Transform(expectedProbe, 0, expectedProbe.Length, 11 + 123);
        Assert(expectedProbe.SequenceEqual(probe.AsSpan(0, probeRead).ToArray()), "Seek/read cipher offset continuity failed.");

        // Compact index vectors (UE2): 0x05 -> 5, 0x85 -> -5, 0x40 0x80 0x02 -> 16384 (observed in samples).
        Assert(new ByteReader([0x05]).CompactIndex() == 5, "CompactIndex 5");
        Assert(new ByteReader([0x85]).CompactIndex() == -5, "CompactIndex -5");
        Assert(new ByteReader([0x40, 0x80, 0x02]).CompactIndex() == 16384, "CompactIndex 16384");

        // Package magic round trip through the embedded key: decrypt(encrypt(x)) with the 3-arg formula.
        byte[] pt = [0xC1, 0x83, 0x2A, 0x9E, 0x80, 0, 0x1D, 0, 1, 0, 0, 0];
        byte[] ct = new byte[pt.Length];
        for (int i = 0; i < pt.Length; i++) ct[i] = (byte)((pt[i] ^ PtKey.Decrypt97[i % 97]) + (i % 34));
        Assert(ct.AsSpan(0, 4).SequenceEqual(new byte[] { 0xA3, 0xE2, 0x8A, 0x80 }), "Embedded key does not reproduce observed file prefix A3 E2 8A 80.");
        Assert(PtPackage.Decrypt(ct).AsSpan().SequenceEqual(pt), "Package decrypt round trip.");

        // DXT1: one 4x4 block, c0=0xF800 (red), c1=0x001F (blue), all indices 0 -> opaque red.
        byte[] blk = [0x00, 0xF8, 0x1F, 0x00, 0, 0, 0, 0];
        var px = TexDecoder.ToRgba(TexFormat.DXT1, 4, 4, blk)!;
        Assert(px[0] == 255 && px[1] == 0 && px[2] == 0 && px[3] == 255, "DXT1 red block.");

        Console.WriteLine("SELFTEST PASS");
        Console.WriteLine("- Offset-keyed encrypt/decrypt vector");
        Console.WriteLine("- BoundedStream window");
        Console.WriteLine("- DecryptingStream chunked reads");
        Console.WriteLine("- DecryptingStream seek and logical offset");
        Console.WriteLine("- CompactIndex, embedded key vs. observed file prefix, DXT1 block");
    }

    private static byte[] EncryptForTest(byte[] plain, byte[] key, long logicalOffset)
    {
        byte[] encrypted = (byte[])plain.Clone();
        for (int i = 0; i < encrypted.Length; i++)
        {
            long position = logicalOffset + i;
            byte value = (byte)(encrypted[i] ^ key[(int)(position % 97)]);
            encrypted[i] = unchecked((byte)(value + (int)(position % 34)));
        }
        return encrypted;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
