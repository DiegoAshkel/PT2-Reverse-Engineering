namespace PT2PackageHarness.Crypto;

/// <summary>
/// Stateless byte transform. Implementations must derive each output byte
/// only from the input byte and its absolute logical position.
/// </summary>
public interface IByteTransform
{
    string Name { get; }
    void Transform(byte[] buffer, int offset, int count, long logicalOffset);
}
