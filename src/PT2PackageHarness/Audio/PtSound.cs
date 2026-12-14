using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2PackageHarness.Audio;

/// <summary>Sound export: property block, FileType (FName), one 4-byte field (observed 1.0f), then a lazy byte array with the original file.</summary>
public sealed record PtSound(string Name, string FileType, float Unknown, byte[] Data)
{
    public static PtSound Read(PtPackage pkg, PtExport e)
    {
        var r = new ByteReader(pkg.Data, e.Offset);
        int end = e.Offset + e.Size;
        PtTexture.ReadPropertyBlock(pkg, r, end, new Dictionary<string, string>(), out _);
        int ft = r.CompactIndex();
        if ((uint)ft >= (uint)pkg.Names.Length) throw new InvalidDataException("FileType name out of range.");
        float f = BitConverter.Int32BitsToSingle(r.I32());
        int skip = r.I32();
        int len = r.CompactIndex();
        if (len < 0 || r.Position + len != skip) throw new InvalidDataException($"Sound lazy-array end {skip} != {r.Position + len}.");
        if (skip != end) throw new InvalidDataException($"{end - skip} unparsed bytes after sound data.");
        return new PtSound(e.Name, pkg.Names[ft], f, pkg.Data.AsSpan(r.Position, len).ToArray());
    }
}
