using System.Text.Json;
using PT2AssetsViewer;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2Tests;

public class CatalogTests
{
    static List<PartItem> Cat(string race) => CharacterBuilder.Catalog(TestData.Race(race));

    [DataFact]
    public void Mfd_HeadPiece12301_BelongsToSet1301()
    {
        var head = Cat("MFD").Single(c => c.Slot == "head" && c.Id == "12301");
        Assert.Equal("1301", head.Key);
    }

    [DataFact]
    public void Mfd_BootsAndGloves1301_AreSet1301_NotPhantom301()
    {
        var cat = Cat("MFD");
        Assert.Equal("1301", cat.Single(c => c.Slot == "boots" && c.Id == "1301").Key);
        Assert.Equal("1301", cat.Single(c => c.Slot == "gloves" && c.Id == "1301").Key);
        Assert.DoesNotContain(cat, c => c.Key == "301");
    }

    [DataFact]
    public void Tfh_BootsPrefixDigitIsStripped_ForSet123()
    {
        var cat = Cat("TFH");
        Assert.Equal("123", cat.Single(c => c.Slot == "boots" && c.Id == "1123").Key);
        Assert.Equal("123", cat.Single(c => c.Slot == "legs" && c.Id == "223").Key);   // legs 2xx -> 1xx key (223 -> 123)
    }

    [DataFact]
    public void Catalog_FaceAndHairHaveNoSetKey_AndPiecesStayGrouped()
    {
        var cat = Cat("TFH");
        Assert.All(cat.Where(c => c.Slot is "face" or "hair"), c => Assert.Equal("", c.Key));
        Assert.True(cat.Single(c => c.Slot == "upper" && c.Id == "123").Exports.Count >= 2, "pieces _A/_B stay together");
    }
}

public class ResolverTests
{
    [DataFact]
    public void SfpArmorSet90_IsOpaque_AndHasSpecularMaskAndCubemapEnv()
    {
        var res = TestData.Resolver("resolver");
        var parts = CharacterBuilder.Catalog(TestData.Race("SFP")).Where(c => c.Key == "90" && c.Slot is "upper" or "legs").SelectMany(c => c.Exports).ToList();
        Assert.NotEmpty(parts);
        var r = CharacterBuilder.Build("SFP", TestData.Race("SFP"), parts, [], res);
        var armor = Enumerable.Range(0, r.Tex.Length).Where(i => r.Tex[i]?.Contains("GeDro") == true).ToList();
        Assert.NotEmpty(armor);
        Assert.All(armor, i => Assert.Equal("OPAQUE", r.Alpha[i].Item1));      // FinalBlend without AlphaTest = overwrite: texture alpha is NOT opacity
        Assert.Contains(armor, i => r.Spec[i] != null);                         // Shader SpecularityMask
        Assert.Contains(armor, i => r.Env[i] == "cube:RFCube/Metal_A");         // Shader.Specular = TexEnvMap -> Cubemap
    }

    [DataFact]
    public void Resolver_WritesPngs_ForEveryResolvedTexture()
    {
        var res = TestData.Resolver("resolver2");
        var r = CharacterBuilder.Build("TFH", TestData.Race("TFH"), CharacterBuilder.Catalog(TestData.Race("TFH")).Where(c => c.Key == "123").SelectMany(c => c.Exports), [], res);
        Assert.All(r.Tex.Where(t => t != null), t => Assert.True(File.Exists(Path.Combine(TestData.Temp("resolver2"), t!)), t));
    }
}

public class AgingDataTests
{
    static PtPackage Fx() => PtPackage.Load(AgingFx.FindEffectPackage(TestData.Root) ?? throw new FileNotFoundException("Priston2Effect.p"));

    [DataFact]
    public void ClawAging19a_HasDarkenBurnEmitter_AndSmallCone()
    {
        var defs = AgingFx.Load(Fx(), "ClawAging19a")!;
        Assert.Equal(9, defs.Count);
        var burn = defs.Single(d => d.TexName == "fire_burn02");
        Assert.Equal(5, burn.DrawStyle);                     // Darken -> the black veins
        Assert.Equal((3, 3), (burn.TexU, burn.TexV));
        var cone = defs.Single(d => d.Kind == "MeshEmitter");
        Assert.Equal("drop_item", cone.MeshName);
        Assert.Equal(6, cone.DrawStyle);                     // Brighten
        Assert.Equal(-0.25f, cone.StartSpinVec[1][0], 3);    // pitch -0.25 (cone trails against +X travel -> flipped by the viewer)
        Assert.Equal(0.2f, cone.SizeVec[0][0], 3); Assert.Equal(0.3f, cone.SizeVec[2][0], 3);   // per-axis size X/Y/Z
    }

    [DataFact]
    public void EveryLevel4To19_HasAnEffectClass_ForEveryWeaponPrefix()
    {
        var pk = Fx();
        foreach (var pre in new[] { "Bow", "Claw", "Sword", "Staff" })
            foreach (var lv in AgingFx.Levels) Assert.NotNull(AgingFx.Load(pk, $"{pre}Aging{lv}a"));
    }

    [DataFact]
    public void Level19_DiffersFromLevel16_ByBurnTexture()
    {
        var pk = Fx();
        Assert.Contains(AgingFx.Load(pk, "ClawAging19a")!, d => d.TexName == "fire_burn02");
        Assert.DoesNotContain(AgingFx.Load(pk, "ClawAging16a")!, d => d.TexName == "fire_burn02");
    }

    [DataFact]
    public void SurfaceLayerC_ReadsTwoScrollingTextures()
    {
        var pk = PtPackage.Load(TestData.Find("EffectTextureA.ptt"));
        var info = AgingSurfaceInfo.Read(pk, 'C');
        Assert.Equal(2, info.Length);
        Assert.All(info, i => { Assert.StartsWith("aging_weapon_C", i.tex); Assert.True(Math.Abs(i.dx) + Math.Abs(i.dy) > 0, "must scroll"); });
    }
}

public class BuilderAndSkinTests
{
    static CharacterBuilder.Result Build(string race, string set, string? weaponPkg = null, string? item = null)
    {
        var pk = TestData.Race(race); var parts = CharacterBuilder.Catalog(pk).Where(c => c.Key == set || c.Slot is "face" or "hair").SelectMany(c => c.Exports).ToList();
        var ws = new List<CharacterBuilder.WeaponSel>();
        if (weaponPkg != null)
        {
            var wp = TestData.Pkg("ukx_" + weaponPkg); var ex = wp.Exports.First(e => e.ClassName == "SkeletalMesh" && (item == null || e.Name == item));
            var wt = CharacterBuilder.WeaponTypes.First(t => t.Pkg == weaponPkg);
            ws.Add(new(wp, ex, wt.DefaultBone, weaponPkg)); if (CharacterBuilder.IsPair(weaponPkg)) ws.Add(new(wp, ex, "SwordL", weaponPkg));
        }
        return CharacterBuilder.Build(race, pk, parts, ws, TestData.Resolver("builder"));
    }

    [DataFact]
    public void Build_MeshIsConsistent()
    {
        var r = Build("MFD", "1301"); var m = r.Mesh; int nPts = m.Points.Length / 3;
        Assert.True(m.Faces.Length % 4 == 0);
        Assert.All(m.WedgePoint, p => Assert.InRange(p, 0, nPts - 1));
        for (int f = 0; f < m.Faces.Length / 4; f++)
        {
            for (int k = 0; k < 3; k++) Assert.InRange(m.Faces[f * 4 + k], 0, m.WedgePoint.Length - 1);
            Assert.InRange(m.Faces[f * 4 + 3], 0, r.Tex.Length - 1);
        }
        Assert.Equal(m.WedgePoint.Length * 2, m.WedgeUv.Length);
        Assert.All(m.Influences, i => { Assert.InRange(i.Item2, 0, nPts - 1); Assert.InRange(i.Item3, 0, m.Bones.Length - 1); });
        Assert.Equal(r.Tex.Length, r.Alpha.Length); Assert.Equal(r.Tex.Length, r.Spec.Length); Assert.Equal(r.Tex.Length, r.Env.Length);
    }

    [DataFact]
    public void Build_Claws_AreBakedAsPair_WithTwoAnchors()
    {
        var r = Build("SFP", "90", "Claws", "ClawR");
        Assert.Equal(2, r.Anchors.Count); Assert.Equal(2, r.WeaponMats.Count);
        Assert.All(r.Anchors, a => Assert.Equal("Claws", a.Type));
        Assert.NotEqual(r.Anchors[0].Bone, r.Anchors[1].Bone);   // one per hand
        Assert.All(r.WeaponMats, w => Assert.True(w.Count > 0 && w.First + w.Count <= r.Tex.Length));
    }

    [DataFact]
    public void SkinPose_BindMatchesMeshPoints_AndAnimationMovesTheMesh()
    {
        var pk = TestData.Race("TFH"); var r = Build("TFH", "123"); var pose = new SkinPose(r.Mesh);
        var dst = new float[r.Mesh.WedgePoint.Length * 3];
        pose.Evaluate(null, 0, 0, dst);
        for (int i = 0; i < 30; i++) { int p = r.Mesh.WedgePoint[i]; Assert.Equal(r.Mesh.Points[p * 3], dst[i * 3], 3); Assert.Equal(r.Mesh.Points[p * 3 + 2], dst[i * 3 + 1], 3); Assert.Equal(r.Mesh.Points[p * 3 + 1], dst[i * 3 + 2], 3); }
        var anim = Exporter.ReadAnims(pk).First(a => a.Name.Equals("psa_TFH", StringComparison.OrdinalIgnoreCase));
        int seq = Array.FindIndex(anim.Seqs, s => s.Name.StartsWith("stand", StringComparison.OrdinalIgnoreCase)); Assert.True(seq >= 0);
        Assert.True(SkinPose.Duration(anim, seq) > 0);
        var moved = new float[dst.Length]; pose.Evaluate(anim, seq, SkinPose.Duration(anim, seq) * 0.5f, moved);
        Assert.All(moved, v => Assert.True(float.IsFinite(v)));
        Assert.Contains(Enumerable.Range(0, dst.Length), i => Math.Abs(moved[i] - dst[i]) > 0.01f);
    }
}

public class ExportTests
{
    [DataFact]
    public void CharacterGltf_IsStructurallyValid()
    {
        var pk = TestData.Race("TFH"); var dir = TestData.Temp("gltf"); var res = new MaterialResolver(TestData.Root, dir);
        var parts = CharacterBuilder.Catalog(pk).Where(c => c.Key == "123" || c.Slot is "face" or "hair").SelectMany(c => c.Exports);
        var bow = TestData.Pkg("ukx_Bow"); var wt = CharacterBuilder.WeaponTypes.First(t => t.Pkg == "Bow");
        var r = CharacterBuilder.Build("TFH", pk, parts, [new(bow, bow.Exports.First(e => e.ClassName == "SkeletalMesh"), wt.DefaultBone, "Bow")], res);
        var anim = Exporter.ReadAnims(pk).First(a => a.Name.Equals("psa_TFH", StringComparison.OrdinalIgnoreCase));
        string path = Path.Combine(dir, "c.gltf"); GltfSkinExporter.Write(r.Mesh, anim, path, r.Tex, r.Blend, r.Alpha);

        using var doc = JsonDocument.Parse(File.ReadAllText(path)); var root = doc.RootElement;
        Assert.Equal("2.0", root.GetProperty("asset").GetProperty("version").GetString());
        // buffers: files exist and have the declared length
        long totalBuf = 0; var bufLens = new List<long>();
        foreach (var b in root.GetProperty("buffers").EnumerateArray())
        {
            string uri = b.GetProperty("uri").GetString()!; long len = b.GetProperty("byteLength").GetInt64(); bufLens.Add(len);
            long actual = uri.StartsWith("data:") ? (uri[(uri.IndexOf(',') + 1)..].Length * 3L / 4) : new FileInfo(Path.Combine(dir, uri)).Length;
            Assert.InRange(actual, len - 3, len + 3); totalBuf += len;
        }
        Assert.True(totalBuf > 0);
        // bufferViews / accessors stay inside their buffers
        var views = root.GetProperty("bufferViews").EnumerateArray().ToList();
        foreach (var v in views) Assert.True(v.GetProperty("byteOffset").GetInt64() + v.GetProperty("byteLength").GetInt64() <= bufLens[v.GetProperty("buffer").GetInt32()]);
        var accessors = root.GetProperty("accessors").EnumerateArray().ToList();
        Assert.All(accessors, a => { Assert.InRange(a.GetProperty("bufferView").GetInt32(), 0, views.Count - 1); Assert.True(a.GetProperty("count").GetInt32() > 0); });
        // mesh primitives reference valid accessors/materials
        int nMat = root.GetProperty("materials").GetArrayLength();
        foreach (var prim in root.GetProperty("meshes").EnumerateArray().SelectMany(m => m.GetProperty("primitives").EnumerateArray()))
        {
            foreach (var a in prim.GetProperty("attributes").EnumerateObject()) Assert.InRange(a.Value.GetInt32(), 0, accessors.Count - 1);
            Assert.InRange(prim.GetProperty("indices").GetInt32(), 0, accessors.Count - 1);
            if (prim.TryGetProperty("material", out var mt)) Assert.InRange(mt.GetInt32(), 0, nMat - 1);
        }
        // skin: one joint per bone, joints are valid nodes; images exist on disk
        var skin = root.GetProperty("skins")[0]; Assert.Equal(r.Mesh.Bones.Length, skin.GetProperty("joints").GetArrayLength());
        int nNodes = root.GetProperty("nodes").GetArrayLength();
        Assert.All(skin.GetProperty("joints").EnumerateArray(), j => Assert.InRange(j.GetInt32(), 0, nNodes - 1));
        if (root.TryGetProperty("images", out var imgs)) foreach (var im in imgs.EnumerateArray()) Assert.True(File.Exists(Path.Combine(dir, im.GetProperty("uri").GetString()!.Replace('/', Path.DirectorySeparatorChar))), im.GetProperty("uri").GetString());
        Assert.True(root.GetProperty("animations").GetArrayLength() >= 1);
    }
}

public class AltNumberingTests
{
    [DataTheory]
    [InlineData("TMF")]
    [InlineData("MMK")]
    public void TmfAndMmk_Torso3xx_Legs4xx_Boots12xx_ShareSetKeys(string race)
    {
        var cat = CharacterBuilder.Catalog(TestData.Race(race));
        Assert.Equal("101", cat.Single(c => c.Slot == "upper" && c.Id == "301").Key);
        Assert.Equal("101", cat.Single(c => c.Slot == "legs" && c.Id == "401").Key);
        Assert.Equal("101", cat.Single(c => c.Slot == "boots" && c.Id == "1201").Key);
        Assert.Equal("101", cat.Single(c => c.Slot == "gloves" && c.Id == "1201").Key);
        Assert.Equal("1301", cat.Single(c => c.Slot == "upper" && c.Id == "3301").Key);
        Assert.Equal("1301", cat.Single(c => c.Slot == "legs" && c.Id == "4301").Key);
        Assert.Equal("1301", cat.Single(c => c.Slot == "boots" && c.Id == "12301").Key);
        Assert.Equal("1301", cat.Single(c => c.Slot == "head" && c.Id == "1301").Key);
        Assert.DoesNotContain(cat, c => c.Slot == "upper" && c.Id[0] == '4');
    }
}

public class AltRaceBuildTests
{
    [DataTheory]
    [InlineData("TMF", "101")]
    [InlineData("TMF", "1301")]
    [InlineData("MMK", "123")]
    public void AltRaceSet_BuildsTorsoLegsBootsAndGlovesOnOneSkeleton(string race, string set)
    {
        var pk = TestData.Race(race);
        var cat = CharacterBuilder.Catalog(pk);
        var parts = cat.Where(c => c.Key == set && c.Slot is "upper" or "legs" or "boots" or "gloves").ToList();
        Assert.Equal(4, parts.Select(p => p.Slot).Distinct().Count());
        var r = CharacterBuilder.Build(race, pk, parts.SelectMany(p => p.Exports), [], TestData.Resolver("alt_" + race + set));
        Assert.True(r.Mesh.Faces.Length / 4 > 500);
    }
}
