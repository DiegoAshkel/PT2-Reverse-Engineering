using PT2PackageHarness.Package;

namespace PT2PackageHarness.Meshes;

public sealed record Tag(string Name, int Type, int ArrayIndex, byte[] Data);

/// <summary>Full property-tag reader that keeps repeated/array entries (unlike the dictionary-based block reader).</summary>
public static class TagStream
{
    public static List<Tag> Read(PtPackage pkg, ByteReader r, int end)
    {
        var list = new List<Tag>();
        while (true)
        {
            int ni = r.CompactIndex();
            if ((uint)ni >= (uint)pkg.Names.Length) throw new InvalidDataException($"Tag name index {ni} out of range.");
            string n = pkg.Names[ni];
            if (n == "None") return list;
            byte info = r.U8();
            int type = info & 15, sc = (info >> 4) & 7; bool arr = (info & 0x80) != 0;
            if (type == 10) r.CompactIndex();
            int size = (type != 3 || sc >= 5) ? sc switch { 0 => 1, 1 => 2, 2 => 4, 3 => 12, 4 => 16, 5 => r.U8(), 6 => r.U16(), _ => r.I32() } : 0;
            int idx = 0;
            if (type == 3 && arr) idx = 1;   // BoolProperty: the value lives in the array bit; exposed as ArrayIndex 1 (true) / 0 (false)
            if (arr && type != 3)
            {
                byte c = r.U8();
                if (c < 0x80) idx = c;
                else if ((c & 0xC0) == 0x80) idx = ((c & 0x3F) << 8) | r.U8();
                else { idx = ((c & 0x3F) << 24) | (r.U8() << 16) | (r.U8() << 8) | r.U8(); }
            }
            if (size < 0 || r.Position + size > end) throw new InvalidDataException($"Tag {n} overruns object.");
            list.Add(new Tag(n, type, idx, r.Buffer.AsSpan(r.Position, size).ToArray()));
            r.Position += size;
        }
    }

    public static float[] Floats(byte[] d) { var f = new float[d.Length / 4]; for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToSingle(d, i * 4); return f; }
    public static int Ref(byte[] d) => new ByteReader(d).CompactIndex();
}
