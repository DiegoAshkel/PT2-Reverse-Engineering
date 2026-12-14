namespace PT2PackageHarness.Crypto;

/// <summary>
/// Implements the observed three-argument FEncrypt::Decrypt family:
/// P[i] = (C[i] - ((O+i) mod 34)) XOR K[(O+i) mod 97].
///
/// IMPORTANT: this is the byte transform recovered from the routine.
/// It does not prove that every package is decrypted in one whole-file pass.
/// </summary>
public sealed class OffsetKeyedTransform : IByteTransform
{
    private readonly byte[] _key;

    public string Name => "OffsetKeyed-34/97";

    public OffsetKeyedTransform(ReadOnlySpan<byte> key)
    {
        if (key.Length != 97)
            throw new ArgumentException("The recovered offset-keyed table must contain 97 bytes.", nameof(key));

        _key = key.ToArray();
    }

    public void Transform(byte[] buffer, int offset, int count, long logicalOffset)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ValidateRange(buffer.Length, offset, count, logicalOffset);

        for (int i = 0; i < count; i++)
        {
            long position = checked(logicalOffset + i);
            int subtract = (int)(position % 34);
            int keyIndex = (int)(position % 97);

            byte value = unchecked((byte)(buffer[offset + i] - subtract));
            buffer[offset + i] = (byte)(value ^ _key[keyIndex]);
        }
    }

    internal static void ValidateRange(int bufferLength, int offset, int count, long logicalOffset)
    {
        if (offset < 0 || count < 0 || offset > bufferLength - count)
            throw new ArgumentOutOfRangeException(nameof(offset));
        if (logicalOffset < 0)
            throw new ArgumentOutOfRangeException(nameof(logicalOffset));
    }
}
