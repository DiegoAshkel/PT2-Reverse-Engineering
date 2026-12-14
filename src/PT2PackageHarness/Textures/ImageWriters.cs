using System.IO.Compression;
using System.Text;

namespace PT2PackageHarness.Textures;

public static class ImageWriters
{
    public static void WritePng(string path, int w, int h, byte[] rgba)
    {
        using var fs = File.Create(path);
        fs.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = 6;
        Chunk(fs, "IHDR", ihdr);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgba, y * w * 4, w * 4); }
        Chunk(fs, "IDAT", raw.ToArray());
        Chunk(fs, "IEND", []);
    }

    /// <summary>Writes DDS for DXT1/3/5 (all mips) or RGBA8 (BGRA, all mips).</summary>
    public static bool WriteDds(string path, PtTexture t)
    {
        if (t.Mips.Count == 0) return false;
        bool dxt = t.Format is TexFormat.DXT1 or TexFormat.DXT3 or TexFormat.DXT5;
        if (!dxt && t.Format != TexFormat.RGBA8) return false;
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        var m0 = t.Mips[0];
        w.Write(Encoding.ASCII.GetBytes("DDS "));
        w.Write(124); w.Write(0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | (dxt ? 0x80000 : 0x8));
        w.Write(m0.VSize); w.Write(m0.USize); w.Write(dxt ? m0.Data.Length : m0.USize * 4); w.Write(0); w.Write(t.Mips.Count);
        for (int i = 0; i < 11; i++) w.Write(0);
        w.Write(32);
        if (dxt) { w.Write(4); w.Write(Encoding.ASCII.GetBytes(t.Format == TexFormat.DXT1 ? "DXT1" : t.Format == TexFormat.DXT3 ? "DXT3" : "DXT5")); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); }
        else { w.Write(0x41); w.Write(0); w.Write(32); w.Write(0xFF0000); w.Write(0xFF00); w.Write(0xFF); w.Write(unchecked((int)0xFF000000)); }
        w.Write(0x1000 | 0x400000 | 0x8); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        foreach (var m in t.Mips) w.Write(m.Data);
        return true;
    }

    private static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, 0, 4, td, 0); data.CopyTo(td, 4);
        s.Write(td);
        uint crc = Crc(td); var c = new byte[4]; BE(c, 0, (int)crc); s.Write(c);
    }

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
    private static uint Crc(byte[] d) { uint c = 0xFFFFFFFF; foreach (var b in d) c = Table[(c ^ b) & 0xFF] ^ (c >> 8); return c ^ 0xFFFFFFFF; }
}
