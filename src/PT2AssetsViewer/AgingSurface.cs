using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PT2PackageHarness.Meshes;
using PT2PackageHarness.Package;

namespace PT2AssetsViewer;

/// <summary>Animated "vein" layer drawn on weapon surfaces by aging level (EffectTextureA: Combiner agingweapon_X_combiner = Multiply of two
/// TexPanner copies of aging_weapon_X, each scrolling in its own direction/rate). MaterialDecoTable.AgingMaterials (PlayGame.p defaults) maps
/// level 4-6 -> A, 7-8 -> B, 9-10 -> C; other levels have no surface layer. The layer is a 256x256 overlay (recomputed on the CPU) drawn emissive over the weapon material.</summary>
public sealed class AgingSurface
{
    sealed class Layer { public byte[] Px = []; public int W, H; public double Dx, Dy; }
    readonly Layer[] _l = new Layer[2];
    readonly int _w = 256, _h = 256;
    public readonly WriteableBitmap Bitmap;
    public string Info = "";

    public static char? LetterFor(int level) => level is >= 4 and <= 6 ? 'A' : level is 7 or 8 ? 'B' : level is 9 or 10 ? 'C' : null;

    public AgingSurface(PtPackage fxTex, char letter, Func<string, BitmapSource?> texLoader)
    {
        var comb = fxTex.Exports.FirstOrDefault(x => x.ClassName == "Combiner" && x.Name.Equals($"agingweapon_{letter}_combiner", StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidDataException("combiner agingweapon_" + letter + " not found");
        var refs = new List<int>();
        foreach (var t in TagStream.Read(fxTex, new ByteReader(fxTex.Data, comb.Offset), comb.Offset + comb.Size)) if ((t.Name == "Material1" || t.Name == "Material2") && t.Type == 5) refs.Add(TagStream.Ref(t.Data));
        if (refs.Count < 2) throw new InvalidDataException("combiner sem dois materiais");
        for (int k = 0; k < 2; k++)
        {
            var pan = fxTex.Exports[refs[k] - 1]; double yaw = 0, rate = 0; string? texName = null;
            foreach (var t in TagStream.Read(fxTex, new ByteReader(fxTex.Data, pan.Offset), pan.Offset + pan.Size))
            {
                if (t.Name == "PanDirection" && t.Data.Length >= 12) yaw = BitConverter.ToInt32(t.Data, 4) / 65536.0 * Math.PI * 2;
                else if (t.Name == "PanRate" && t.Data.Length >= 4) rate = BitConverter.ToSingle(t.Data, 0);
                else if (t.Name == "Material" && t.Type == 5) { int r = TagStream.Ref(t.Data); if (r > 0) texName = fxTex.Exports[r - 1].Name; }
            }
            var bmp = texName == null ? null : texLoader(texName) ?? throw new InvalidDataException("textura " + texName);
            var fc = new FormatConvertedBitmap(bmp!, PixelFormats.Bgra32, null, 0); var px = new byte[fc.PixelWidth * fc.PixelHeight * 4]; fc.CopyPixels(px, fc.PixelWidth * 4, 0);
            _l[k] = new Layer { Px = px, W = fc.PixelWidth, H = fc.PixelHeight, Dx = Math.Cos(yaw) * rate, Dy = Math.Sin(yaw) * rate };
            Info += $"{texName} pan=({_l[k].Dx:0.###},{_l[k].Dy:0.###})/s ";
        }
        Bitmap = new WriteableBitmap(_w, _h, 96, 96, PixelFormats.Bgra32, null); Update(0);
    }

    static void Sample(Layer l, double u, double v, out float b, out float g, out float r, out float a)
    {
        u -= Math.Floor(u); v -= Math.Floor(v); int x = (int)(u * l.W) % l.W, y = (int)(v * l.H) % l.H, i = (y * l.W + x) * 4;
        b = l.Px[i] / 255f; g = l.Px[i + 1] / 255f; r = l.Px[i + 2] / 255f; a = l.Px[i + 3] / 255f;
    }

    public const float Gain = 3.5f;

    /// <summary>Recomputes the vein overlay (colour + coverage alpha) scrolled to time t (seconds).</summary>
    public void Update(double t)
    {
        var o = new byte[_w * _h * 4];
        for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                int i = (y * _w + x) * 4; double u = (x + 0.5) / _w, v = (y + 0.5) / _h;
                Sample(_l[0], u + _l[0].Dx * t, v + _l[0].Dy * t, out float b1, out float g1, out float r1, out float a1);
                Sample(_l[1], u + _l[1].Dx * t, v + _l[1].Dy * t, out float b2, out float g2, out float r2, out float a2);
                // Multiply of the two scrolling copies, softened with a square root (plain colour x colour x alpha x alpha is far too dark next to the game)
                float a = Math.Min(1f, MathF.Sqrt(a1 * a2) * Gain), cb = MathF.Sqrt(b1 * b2), cg = MathF.Sqrt(g1 * g2), cr = MathF.Sqrt(r1 * r2);
                o[i] = (byte)Math.Clamp(cb * 255f * 1.4f, 0, 255); o[i + 1] = (byte)Math.Clamp(cg * 255f * 1.4f, 0, 255); o[i + 2] = (byte)Math.Clamp(cr * 255f * 1.4f, 0, 255); o[i + 3] = (byte)(a * 255f);   // vein colour with alpha = coverage (drawn emissive on top of the weapon)
            }
        Bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, _w, _h), o, _w * 4, 0);
    }
}
