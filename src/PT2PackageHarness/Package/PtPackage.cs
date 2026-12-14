namespace PT2PackageHarness.Package;

public sealed record PtImport(string ClassName, int Package, string ObjectName);
public sealed record PtExport(int Index, int Class, string ClassName, int Package, string Name, uint Flags, int Size, int Offset);

/// <summary>Fully decrypted package with parsed name/import/export tables (UE2-style, version 128).</summary>
public sealed class PtPackage
{
    public const uint Magic = 0x9E2A83C1;
    public byte[] Data { get; }
    public string[] Names { get; }
    public PtImport[] Imports { get; }
    public PtExport[] Exports { get; }
    public int Version { get; }
    public int Licensee { get; }
    public int NamesEnd { get; }

    private PtPackage(byte[] data, string[] names, PtImport[] imports, PtExport[] exports, int ver, int lic, int namesEnd)
    { Data = data; Names = names; Imports = imports; Exports = exports; Version = ver; Licensee = lic; NamesEnd = namesEnd; }

    public static PtPackage Load(string path) => Parse(Decrypt(File.ReadAllBytes(path)));

    public static byte[] Decrypt(byte[] raw, byte[]? key = null)
    {
        key ??= PtKey.Decrypt97;
        var o = new byte[raw.Length];
        for (int i = 0; i < raw.Length; i++)
            o[i] = (byte)((byte)(raw[i] - (i % 34)) ^ key[i % 97]);
        return o;
    }

    public static PtPackage Parse(byte[] d)
    {
        var r = new ByteReader(d);
        if (r.U32() != Magic) throw new InvalidDataException("Bad package tag (wrong key or not a package).");
        uint vl = r.U32(); r.U32();
        int nc = r.I32(), no = r.I32(), ec = r.I32(), eo = r.I32(), ic = r.I32(), io = r.I32();
        if (nc < 0 || ec < 0 || ic < 0 || no < 0 || eo < 0 || io < 0 || no > d.Length || eo > d.Length || io > d.Length)
            throw new InvalidDataException("Table counts/offsets out of range.");

        r.Position = no;
        var names = new string[nc];
        for (int i = 0; i < nc; i++) { names[i] = r.FString(); r.U32(); }
        int namesEnd = r.Position;

        string Name(int i) => (uint)i < (uint)nc ? names[i] : throw new InvalidDataException($"Name index {i} out of range.");

        r.Position = io;
        var imps = new PtImport[ic];
        for (int i = 0; i < ic; i++)
        {
            r.CompactIndex(); int cn = r.CompactIndex(); int pk = r.I32(); int on = r.CompactIndex();
            imps[i] = new PtImport(Name(cn), pk, Name(on));
        }

        r.Position = eo;
        var exps = new PtExport[ec];
        for (int i = 0; i < ec; i++)
        {
            int cls = r.CompactIndex(); r.CompactIndex(); int pk = r.I32(); int on = r.CompactIndex();
            uint fl = r.U32(); int sz = r.CompactIndex(); int off = sz > 0 ? r.CompactIndex() : 0;
            if (sz < 0 || off < 0 || (long)off + sz > d.Length) throw new InvalidDataException($"Export {i} out of range.");
            exps[i] = new PtExport(i, cls, "", pk, Name(on), fl, sz, off);
        }
        for (int i = 0; i < ec; i++)
        {
            int c = exps[i].Class;
            string cn = c < 0 ? (-c - 1 < ic ? imps[-c - 1].ObjectName : "?")
                      : c > 0 ? (c - 1 < ec ? exps[c - 1].Name : "?") : "Class";
            exps[i] = exps[i] with { ClassName = cn };
        }
        return new PtPackage(d, names, imps, exps, (int)(vl & 0xFFFF), (int)(vl >> 16), namesEnd);
    }
}
