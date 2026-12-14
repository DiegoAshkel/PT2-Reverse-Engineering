using System.Globalization;
using System.Text;
using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// TerrainInfo -> OBJ. Layout (verified on map 2115): state-frame header (like actors) then tags TerrainMap, TerrainScale, Location, Layers[] (struct tag streams: Texture, AlphaMap, UScale, VScale...).
/// Heightmap is G16 (u16 LE). World: x=(i-N/2)*Sx+Loc.x, y=(j-N/2)*Sy+Loc.y, z=Loc.z+(h-32768)*Sz/256.
/// Layers are blended in order, out = lerp(out, tile, alpha) using the ALPHA channel of each AlphaMap; a tile covers UScale quads.
/// </summary>
public static class TerrainExporter
{
    public static string Export(PtPackage map, PtExport info, MaterialResolver res, string outDir, string name, int bake = 2048)
    {
        var r = new ByteReader(map.Data, info.Offset);
        r.CompactIndex(); r.CompactIndex(); r.Position += 13;
        var tags = TagStream.Read(map, r, info.Offset + info.Size);

        int mapRef = TagStream.Ref(tags.First(t => t.Name == "TerrainMap").Data);
        float[] scale = tags.Where(t => t.Name == "TerrainScale").Select(t => TagStream.Floats(t.Data)).FirstOrDefault() ?? [64, 64, 64];
        float[] loc = tags.Where(t => t.Name == "Location").Select(t => TagStream.Floats(t.Data)).FirstOrDefault() ?? [0, 0, 0];

        var hmTex = res.LoadTexture(map, mapRef) ?? throw new InvalidDataException("TerrainMap texture not found.");
        if (hmTex.Format != TexFormat.G16) throw new InvalidDataException($"Heightmap format {hmTex.Format}, expected G16.");
        var hm = hmTex.Mips[0]; int N = hm.USize, M = hm.VSize;
        var h = new ushort[N * M]; Buffer.BlockCopy(hm.Data, 0, h, 0, N * M * 2);

        // Layers
        var layers = new List<(PtTexture tile, PtTexture alpha, float us, float vs)>();
        foreach (var lt in tags.Where(t => t.Name == "Layers").OrderBy(t => t.ArrayIndex))
        {
            var sub = TagStream.Read(map, new ByteReader(lt.Data), lt.Data.Length);   // struct payload is itself a tag stream
            var tex = sub.FirstOrDefault(t => t.Name == "Texture"); var al = sub.FirstOrDefault(t => t.Name == "AlphaMap");
            if (tex == null) continue;
            var tile = res.LoadTexture(map, TagStream.Ref(tex.Data));
            var alpha = al == null ? null : res.LoadTexture(map, TagStream.Ref(al.Data));
            float us = sub.Where(t => t.Name == "UScale").Select(t => TagStream.Floats(t.Data)[0]).FirstOrDefault(1f);
            float vs = sub.Where(t => t.Name == "VScale").Select(t => TagStream.Floats(t.Data)[0]).FirstOrDefault(1f);
            if (tile != null) layers.Add((tile, alpha!, us, vs));
        }

        // Bake blended color texture over the whole terrain.
        var px = new byte[bake * bake * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i + 3] = 255; px[i] = px[i + 1] = px[i + 2] = 90; }
        foreach (var (tile, alpha, us, vs) in layers)
        {
            double ratio = tile.Mips[0].USize / Math.Max(us, 0.01f) * (N - 1) / bake;      // tile pixels per bake pixel
            int lvl = Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(ratio, 1))), 0, tile.Mips.Count - 1);
            var tm = tile.Mips[lvl];
            var trgba = TexDecoder.ToRgba(tile.Format, tm.USize, tm.VSize, tm.Data, tile.Palette);
            if (trgba == null) continue;
            byte[]? arg = null; int aw = 0, ah = 0;
            if (alpha != null) { var am = alpha.Mips[0]; arg = TexDecoder.ToRgba(alpha.Format, am.USize, am.VSize, am.Data, alpha.Palette); aw = am.USize; ah = am.VSize; }
            for (int y = 0; y < bake; y++)
            {
                double qy = (y + 0.5) / bake * (M - 1);
                double tv = qy / vs; tv -= Math.Floor(tv);
                int ty = Math.Min((int)(tv * tm.VSize), tm.VSize - 1);
                int ay = arg == null ? 0 : Math.Min((int)((y + 0.5) / bake * ah), ah - 1);
                for (int x = 0; x < bake; x++)
                {
                    double qx = (x + 0.5) / bake * (N - 1);
                    double tu = qx / us; tu -= Math.Floor(tu);
                    int tx = Math.Min((int)(tu * tm.USize), tm.USize - 1);
                    int a = 255;
                    if (arg != null) { int ax = Math.Min((int)((x + 0.5) / bake * aw), aw - 1); a = arg[(ay * aw + ax) * 4 + 3]; }
                    if (a == 0) continue;
                    int si = (ty * tm.USize + tx) * 4, di = (y * bake + x) * 4;
                    for (int c = 0; c < 3; c++) px[di + c] = (byte)((px[di + c] * (255 - a) + trgba[si + c] * a + 127) / 255);
                }
            }
        }
        string texFile = name + "_terrain.png";
        ImageWriters.WritePng(Path.Combine(outDir, texFile), bake, bake, px);

        var ci = CultureInfo.InvariantCulture;
        using var w = new StreamWriter(Path.Combine(outDir, name + "_terrain.obj"), false, new UTF8Encoding(false));
        w.WriteLine($"mtllib {name}_terrain.mtl"); w.WriteLine("o terrain"); w.WriteLine("usemtl terrain");
        for (int j = 0; j < M; j++)
            for (int i = 0; i < N; i++)
            {
                double x = (i - N / 2.0) * scale[0] + loc[0], y = (j - M / 2.0) * scale[1] + loc[1];
                double z = loc[2] + (h[j * N + i] - 32768.0) * scale[2] / 256.0;
                w.WriteLine(string.Create(ci, $"v {x:0.###} {-y:0.###} {z:0.###}"));
            }
        for (int j = 0; j < M; j++)
            for (int i = 0; i < N; i++)
                w.WriteLine(string.Create(ci, $"vt {i / (double)(N - 1):0.#####} {1 - j / (double)(M - 1):0.#####}"));
        int V(int i, int j) => j * N + i + 1;
        for (int j = 0; j < M - 1; j++)
            for (int i = 0; i < N - 1; i++)
            {
                int a = V(i, j), b = V(i + 1, j), c = V(i, j + 1), d = V(i + 1, j + 1);
                w.WriteLine($"f {a}/{a} {c}/{c} {b}/{b}");
                w.WriteLine($"f {b}/{b} {c}/{c} {d}/{d}");
            }
        File.WriteAllText(Path.Combine(outDir, name + "_terrain.mtl"), $"newmtl terrain\nKd 1 1 1\nmap_Kd {texFile}\n");
        return $"terrain {N}x{M}, scale=({scale[0]},{scale[1]},{scale[2]}), loc=({loc[0]},{loc[1]},{loc[2]}), layers={layers.Count}, bake={bake}, h=[{h.Min()},{h.Max()}]";
    }
}
