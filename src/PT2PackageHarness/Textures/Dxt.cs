namespace PT2PackageHarness.Textures;

/// <summary>Software DXT1/3/5 and simple-format decoders to RGBA8.</summary>
public static class TexDecoder
{
    public static byte[]? ToRgba(TexFormat f, int w, int h, byte[] src, byte[]? palette = null)
    {
        var o = new byte[w * h * 4];
        switch (f)
        {
            case TexFormat.DXT1: case TexFormat.DXT3: case TexFormat.DXT5: return Dxt(f, w, h, src, o);
            case TexFormat.RGBA8: // BGRA in memory
                if (src.Length < o.Length) return null;
                for (int i = 0; i < w * h; i++) { o[i*4] = src[i*4+2]; o[i*4+1] = src[i*4+1]; o[i*4+2] = src[i*4]; o[i*4+3] = src[i*4+3]; }
                return o;
            case TexFormat.RGB8:
                if (src.Length < w * h * 3) return null;
                for (int i = 0; i < w * h; i++) { o[i*4] = src[i*3+2]; o[i*4+1] = src[i*3+1]; o[i*4+2] = src[i*3]; o[i*4+3] = 255; }
                return o;
            case TexFormat.L8:
                if (src.Length < w * h) return null;
                for (int i = 0; i < w * h; i++) { o[i*4] = o[i*4+1] = o[i*4+2] = src[i]; o[i*4+3] = 255; }
                return o;
            case TexFormat.G16: // 16-bit grayscale (little-endian); keep the high byte
                if (src.Length < w * h * 2) return null;
                for (int i = 0; i < w * h; i++) { o[i*4] = o[i*4+1] = o[i*4+2] = src[i*2+1]; o[i*4+3] = 255; }
                return o;
            case TexFormat.P8: // palette entries are BGRA
                if (palette == null || palette.Length < 1024 || src.Length < w * h) return null;
                for (int i = 0; i < w * h; i++) { int k = src[i] * 4; o[i*4] = palette[k+2]; o[i*4+1] = palette[k+1]; o[i*4+2] = palette[k]; o[i*4+3] = palette[k+3]; }
                return o;
            default: return null;
        }
    }

    private static byte[]? Dxt(TexFormat f, int w, int h, byte[] s, byte[] o)
    {
        int bw = (w + 3) / 4, bh = (h + 3) / 4, bs = f == TexFormat.DXT1 ? 8 : 16;
        if (s.Length < bw * bh * bs) return null;
        Span<byte> pal = stackalloc byte[16];
        Span<byte> alpha = stackalloc byte[16];
        Span<int> a = stackalloc int[8];
        Span<int> r = stackalloc int[4], g = stackalloc int[4], b = stackalloc int[4];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int p = (by * bw + bx) * bs, cp = p + (bs - 8);
                alpha.Fill(255);
                if (f == TexFormat.DXT3)
                    for (int i = 0; i < 16; i++) { int nib = (s[p + i / 2] >> ((i & 1) * 4)) & 15; alpha[i] = (byte)(nib * 17); }
                else if (f == TexFormat.DXT5)
                {
                    int a0 = s[p], a1 = s[p + 1];
                    a[0] = a0; a[1] = a1;
                    if (a0 > a1) for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a0 + i * a1) / 7;
                    else { for (int i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a0 + i * a1) / 5; a[6] = 0; a[7] = 255; }
                    ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)s[p + 2 + i] << (8 * i);
                    for (int i = 0; i < 16; i++) alpha[i] = (byte)a[(int)((bits >> (3 * i)) & 7)];
                }
                int c0 = s[cp] | s[cp + 1] << 8, c1 = s[cp + 2] | s[cp + 3] << 8;
                Rgb565(c0, out r[0], out g[0], out b[0]); Rgb565(c1, out r[1], out g[1], out b[1]);
                bool four = f != TexFormat.DXT1 || c0 > c1;
                if (four) Lerp(1, r, g, b);
                else { r[2] = (r[0] + r[1]) / 2; g[2] = (g[0] + g[1]) / 2; b[2] = (b[0] + b[1]) / 2; r[3] = g[3] = b[3] = 0; }
                uint idx = (uint)(s[cp + 4] | s[cp + 5] << 8 | s[cp + 6] << 16 | s[cp + 7] << 24);
                for (int i = 0; i < 16; i++)
                {
                    int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                    if (x >= w || y >= h) continue;
                    int c = (int)((idx >> (2 * i)) & 3), d = (y * w + x) * 4;
                    o[d] = (byte)r[c]; o[d + 1] = (byte)g[c]; o[d + 2] = (byte)b[c];
                    o[d + 3] = (!four && c == 3) ? (byte)0 : alpha[i];
                }
            }
        return o;
    }
    private static void Lerp(int k, Span<int> r, Span<int> g, Span<int> b)
    {
        if (k == 1) { r[2] = (2 * r[0] + r[1]) / 3; g[2] = (2 * g[0] + g[1]) / 3; b[2] = (2 * b[0] + b[1]) / 3;
                      r[3] = (r[0] + 2 * r[1]) / 3; g[3] = (g[0] + 2 * g[1]) / 3; b[3] = (b[0] + 2 * b[1]) / 3; }
    }
    private static void Rgb565(int c, out int r, out int g, out int b)
    { r = ((c >> 11) & 31) * 255 / 31; g = ((c >> 5) & 63) * 255 / 63; b = (c & 31) * 255 / 31; }
}
