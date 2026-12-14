using PT2PackageHarness.Package;

namespace PT2PackageHarness.Textures;

/// <summary>ETextureFormat values as observed (UE2 numbering). Only 8 (DXT5) has been verified against samples.</summary>
public enum TexFormat { P8 = 0, RGBA7 = 1, RGB16 = 2, DXT1 = 3, RGB8 = 4, RGBA8 = 5, NoData = 6, DXT3 = 7, DXT5 = 8, L8 = 9, G16 = 10, RRRR = 11 }

public sealed record Mip(int USize, int VSize, byte UBits, byte VBits, byte[] Data);

public sealed class PtTexture
{
    public string Name { get; init; } = "";
    public TexFormat Format { get; init; }
    public List<Mip> Mips { get; init; } = new();
    public Dictionary<string, string> Properties { get; init; } = new();
    /// <summary>256 BGRA entries (1024 bytes) for P8 textures; null otherwise.</summary>
    public byte[]? Palette { get; init; }

    public static PtTexture Read(PtPackage pkg, PtExport e)
    {
        var r = new ByteReader(pkg.Data, e.Offset);
        int end = e.Offset + e.Size;
        var props = new Dictionary<string, string>();
        byte format = 0;
        List<Mip>? mips = null;
        Exception? last = null;
        for (int block = 0; block < 4 && mips == null; block++)
        {
            ReadPropertyBlock(pkg, r, end, props, out var fmt); if (fmt != 0) format = fmt;
            int save = r.Position;
            try { mips = ReadMips(pkg, r, end); }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException) { last = ex; r.Position = save; }
        }
        if (mips == null) throw last ?? new InvalidDataException("No mip data found.");
        byte[]? palette = null;
        if ((TexFormat)format == TexFormat.P8 && props.TryGetValue("Palette", out var ph))
        {
            int ref_ = new ByteReader(Convert.FromHexString(ph)).CompactIndex();
            if (ref_ > 0 && ref_ <= pkg.Exports.Length) palette = ReadPalette(pkg, pkg.Exports[ref_ - 1]);
        }
        return new PtTexture { Name = e.Name, Format = (TexFormat)format, Mips = mips, Properties = props, Palette = palette };
    }

    private static byte[]? ReadPalette(PtPackage pkg, PtExport e)
    {
        if (e.ClassName != "Palette") return null;
        var r = new ByteReader(pkg.Data, e.Offset);
        ReadPropertyBlock(pkg, r, e.Offset + e.Size, new Dictionary<string, string>(), out _);
        int n = r.CompactIndex();
        if (n != 256 || r.Position + n * 4 > e.Offset + e.Size) return null;
        return pkg.Data.AsSpan(r.Position, n * 4).ToArray();
    }

    internal static void ReadPropertyBlock(PtPackage pkg, ByteReader r, int end, Dictionary<string, string> props, out byte format)
    {
        format = 0;
        while (true)
        {
            int ni = r.CompactIndex();
            if ((uint)ni >= (uint)pkg.Names.Length) throw new InvalidDataException($"Property name index {ni} out of range.");
            string n = pkg.Names[ni];
            if (n == "None") return;
            byte info = r.U8();
            int type = info & 15, sc = (info >> 4) & 7; bool arr = (info & 0x80) != 0;
            if (type == 10) r.CompactIndex();
            int size = 0;
            if (type != 3 || sc >= 5)
            {
                size = sc switch { 0 => 1, 1 => 2, 2 => 4, 3 => 12, 4 => 16, 5 => r.U8(), 6 => r.U16(), _ => r.I32() };
            }
            // For bool the 0x80 bit carries the value, not an array index.
            if (arr && type != 3)
            {
                byte c = r.U8();
                if (c >= 0x80) r.Position += (c & 0xC0) == 0x80 ? 1 : 3;
            }
            if (size < 0 || r.Position + size > end) throw new InvalidDataException($"Property {n} overruns export.");
            if (n == "Format" && size == 1) format = pkg.Data[r.Position];
            props[n] = Convert.ToHexString(pkg.Data, r.Position, size);
            r.Position += size;
        }
    }

    private static List<Mip> ReadMips(PtPackage pkg, ByteReader r, int end)
    {
        int count = r.CompactIndex();
        if (count < 0 || count > 32) throw new InvalidDataException($"Implausible mip count {count}.");
        var mips = new List<Mip>(count);
        for (int i = 0; i < count; i++)
        {
            int skip = r.I32();
            int len = r.CompactIndex();
            if (len < 0 || r.Position + len != skip) throw new InvalidDataException($"Mip {i}: lazy-array end {skip} != {r.Position + len}.");
            var data = pkg.Data.AsSpan(r.Position, len).ToArray(); r.Position += len;
            int us = r.I32(), vs = r.I32(); byte ub = r.U8(), vb = r.U8();
            mips.Add(new Mip(us, vs, ub, vb, data));
        }
        if (r.Position != end) throw new InvalidDataException($"{end - r.Position} unparsed bytes after mips.");
        return mips;
    }
}
