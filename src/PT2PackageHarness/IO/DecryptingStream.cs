using PT2PackageHarness.Crypto;

namespace PT2PackageHarness.IO;

/// <summary>
/// Read-only random-access stream that transforms bytes as they are read.
/// The transform receives an absolute logical offset, preserving cipher state
/// across arbitrary chunk sizes and seeks.
/// </summary>
public sealed class DecryptingStream : Stream
{
    private readonly Stream _baseStream;
    private readonly IByteTransform _transform;
    private readonly long _cipherOffset;
    private readonly bool _leaveOpen;
    private bool _disposed;

    public DecryptingStream(
        Stream baseStream,
        IByteTransform transform,
        long cipherOffset = 0,
        bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(baseStream);
        ArgumentNullException.ThrowIfNull(transform);

        if (!baseStream.CanRead || !baseStream.CanSeek)
            throw new ArgumentException("Base stream must be readable and seekable.", nameof(baseStream));
        if (cipherOffset < 0)
            throw new ArgumentOutOfRangeException(nameof(cipherOffset));

        _baseStream = baseStream;
        _transform = transform;
        _cipherOffset = cipherOffset;
        _leaveOpen = leaveOpen;
    }

    public override bool CanRead => !_disposed && _baseStream.CanRead;
    public override bool CanSeek => !_disposed && _baseStream.CanSeek;
    public override bool CanWrite => false;
    public override long Length { get { ThrowIfDisposed(); return _baseStream.Length; } }

    public override long Position
    {
        get { ThrowIfDisposed(); return _baseStream.Position; }
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ThrowIfDisposed();
        long start = _baseStream.Position;
        int read = _baseStream.Read(buffer, offset, count);
        if (read > 0)
            _transform.Transform(buffer, offset, read, checked(_cipherOffset + start));
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        ThrowIfDisposed();
        long start = _baseStream.Position;
        int read = _baseStream.Read(buffer);
        if (read > 0)
        {
            byte[] temp = buffer[..read].ToArray();
            _transform.Transform(temp, 0, temp.Length, checked(_cipherOffset + start));
            temp.CopyTo(buffer);
        }
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ThrowIfDisposed();
        return _baseStream.Seek(offset, origin);
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing && !_leaveOpen)
            _baseStream.Dispose();
        _disposed = true;
        base.Dispose(disposing);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DecryptingStream));
    }
}
