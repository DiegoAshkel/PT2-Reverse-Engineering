namespace PT2AssetsViewerMG;

/// <summary>Pure (GPU-free) texture helpers, unit-tested in PT2Tests.</summary>
public static class TexUtil
{
    /// <summary>Spreads the colour of texels with alpha >= thr into neighbouring low-alpha texels (alpha untouched) so that bilinear filtering at cut-out edges does not pull in the black/garbage colour of invisible texels.</summary>
    public static void BleedColor(byte[] px, int w, int h, byte thr)
    {
        var src = (byte[])px.Clone(); var ok = new bool[w * h]; for (int i = 0; i < w * h; i++) ok[i] = src[i * 4 + 3] >= thr;
        for (int pass = 0; pass < 6; pass++)
        {
            var nok = (bool[])ok.Clone(); var np = (byte[])src.Clone();
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x; if (ok[i]) continue; int r = 0, g = 0, b = 0, n = 0;
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, yy = y + dy; if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue; int j = yy * w + xx; if (!ok[j]) continue;
                    r += src[j * 4]; g += src[j * 4 + 1]; b += src[j * 4 + 2]; n++;
                }
                if (n > 0) { np[i * 4] = (byte)(r / n); np[i * 4 + 1] = (byte)(g / n); np[i * 4 + 2] = (byte)(b / n); nok[i] = true; }
            }
            src = np; ok = nok;
        }
        Array.Copy(src, px, px.Length);
    }
}
