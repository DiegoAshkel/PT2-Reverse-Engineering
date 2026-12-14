using System.Buffers.Binary;
using System.Text;

namespace PT2PackageHarness.Package;

/// <summary>Little-endian cursor over an in-memory (already decrypted) buffer, with UE2 compact indices.</summary>
public sealed class ByteReader
{
    private readonly byte[] _b;
    public int Position { get; set; }
    public ByteReader(byte[] buffer, int position = 0) { _b = buffer; Position = position; }
    public byte[] Buffer => _b;

    private void Need(int n)
    {
        if (n < 0 || Position < 0 || Position > _b.Length - n)
            throw new InvalidDataException($"Read of {n} bytes at {Position} exceeds buffer ({_b.Length}).");
    }
    public byte U8() { Need(1); return _b[Position++]; }
    public uint U32() { Need(4); var v = BinaryPrimitives.ReadUInt32LittleEndian(_b.AsSpan(Position)); Position += 4; return v; }
    public int I32() { Need(4); var v = BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(Position)); Position += 4; return v; }
    public ushort U16() { Need(2); var v = BinaryPrimitives.ReadUInt16LittleEndian(_b.AsSpan(Position)); Position += 2; return v; }

    public int CompactIndex()
    {
        byte b = U8();
        bool neg = (b & 0x80) != 0;
        int v = b & 0x3F;
        if ((b & 0x40) != 0)
        {
            int shift = 6;
            while (true)
            {
                b = U8();
                v |= (b & 0x7F) << shift;
                shift += 7;
                if ((b & 0x80) == 0) break;
                if (shift > 34) throw new InvalidDataException("Compact index too long.");
            }
        }
        return neg ? -v : v;
    }

    public string FString()
    {
        int n = CompactIndex();
        if (n == 0) return "";
        if (n > 0) { Need(n); var s = Encoding.Latin1.GetString(_b, Position, n - 1); Position += n; return s; }
        n = -n; Need(n * 2); var u = Encoding.Unicode.GetString(_b, Position, (n - 1) * 2); Position += n * 2; return u;
    }
}
