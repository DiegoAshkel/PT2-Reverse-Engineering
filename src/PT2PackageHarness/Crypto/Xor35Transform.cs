namespace PT2PackageHarness.Crypto;

/// <summary>
/// Implements the observed two-argument XOR-only family with period 35.
/// Keep its key separate from the 97-byte offset-keyed table.
/// </summary>
public sealed class Xor35Transform : IByteTransform
{
    private readonly byte[] _key;

    public string Name => "Xor35";

    public Xor35Transform(ReadOnlySpan<byte> key)
    {
        if (key.Length != 35)
            throw new ArgumentException("The XOR table must contain 35 bytes.", nameof(key));

        _key = key.ToArray();
    }

    public void Transform(byte[] buffer, int offset, int count, long logicalOffset)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        OffsetKeyedTransform.ValidateRange(buffer.Length, offset, count, logicalOffset);

        for (int i = 0; i < count; i++)
        {
            int keyIndex = (int)((logicalOffset + i) % 35);
            buffer[offset + i] ^= _key[keyIndex];
        }
    }
}
