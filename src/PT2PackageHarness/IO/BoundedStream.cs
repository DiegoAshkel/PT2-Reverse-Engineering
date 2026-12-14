namespace PT2PackageHarness.IO;

/// <summary>
/// Exposes a bounded [start, start+length) view over another seekable stream.
/// Reads and seeks are constrained to this view, similar to the archive slice
/// observed in Engine.dll. The underlying stream is repositioned before each
/// operation, so multiple wrappers should not be used concurrently over the
/// same underlying stream without external synchronization.
/// </summary>
public sealed class BoundedStream : Stream
{
    private readonly Stream _baseStream;
    private readonly long _start;
    private readonly long _length;
    private readonly bool _leaveOpen;
    private long _position;
    private bool _disposed;

    public BoundedStream(Stream baseStream, long start, long length, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(baseStream);
        if (!baseStream.CanRead || !baseStream.CanSeek)
            throw new ArgumentException("Base stream must be readable and seekable.", nameof(baseStream));
        if (start < 0 || length < 0 || start > baseStream.Length - length)
            throw new ArgumentOutOfRangeException(nameof(start), "Bounded region lies outside the base stream.");

        _baseStream = baseStream;
        _start = start;
        _length = length;
        _leaveOpen = leaveOpen;
    }

    public override bool CanRead => !_disposed && _baseStream.CanRead;
    public override bool CanSeek => !_disposed && _baseStream.CanSeek;
    public override bool CanWrite => false;
    public override long Length { get { ThrowIfDisposed(); return _length; } }

    public override long Position
    {
        get { ThrowIfDisposed(); return _position; }
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (offset > buffer.Length - count) throw new ArgumentException("Invalid buffer range.");
        if (_position >= _length || count == 0) return 0;

        int allowed = (int)Math.Min(count, _length - _position);
        _baseStream.Position = checked(_start + _position);
        int read = _baseStream.Read(buffer, offset, allowed);
        _position += read;
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        ThrowIfDisposed();
        if (_position >= _length || buffer.Length == 0) return 0;

        int allowed = (int)Math.Min(buffer.Length, _length - _position);
        _baseStream.Position = checked(_start + _position);
        int read = _baseStream.Read(buffer[..allowed]);
        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ThrowIfDisposed();
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(_position + offset),
            SeekOrigin.End => checked(_length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };

        if (target < 0 || target > _length)
            throw new IOException("Seek outside bounded archive.");

        _position = target;
        return _position;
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
        if (_disposed) throw new ObjectDisposedException(nameof(BoundedStream));
    }
}
