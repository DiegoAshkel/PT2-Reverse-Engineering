using System.Buffers.Binary;

namespace PT2PackageHarness.Package;

public static class PackageSummaryReader
{
    public const uint ExpectedTag = 0x9E2A83C1;

    public static PackageSummary Read(Stream stream, long sourceLength)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("Package stream must be readable and seekable.", nameof(stream));

        stream.Position = 0;
        Span<byte> header = stackalloc byte[36];
        ReadExactly(stream, header);

        uint tag = BinaryPrimitives.ReadUInt32LittleEndian(header[0..4]);
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(header[4..6]);
        ushort licensee = BinaryPrimitives.ReadUInt16LittleEndian(header[6..8]);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(header[8..12]);

        int nameCount = BinaryPrimitives.ReadInt32LittleEndian(header[12..16]);
        int nameOffset = BinaryPrimitives.ReadInt32LittleEndian(header[16..20]);
        int exportCount = BinaryPrimitives.ReadInt32LittleEndian(header[20..24]);
        int exportOffset = BinaryPrimitives.ReadInt32LittleEndian(header[24..28]);
        int importCount = BinaryPrimitives.ReadInt32LittleEndian(header[28..32]);
        int importOffset = BinaryPrimitives.ReadInt32LittleEndian(header[32..36]);

        if (tag != ExpectedTag)
            throw new InvalidDataException($"Invalid package tag 0x{tag:X8}; expected 0x{ExpectedTag:X8}.");

        ValidateTable("Name", nameCount, nameOffset, sourceLength);
        ValidateTable("Export", exportCount, exportOffset, sourceLength);
        ValidateTable("Import", importCount, importOffset, sourceLength);

        return new PackageSummary(
            tag, version, licensee, flags,
            nameCount, nameOffset,
            exportCount, exportOffset,
            importCount, importOffset,
            sourceLength);
    }

    private static void ValidateTable(string name, int count, int offset, long sourceLength)
    {
        // Counts/offsets are only sanity-checked here. Entry sizes and table
        // extents are not known yet, so this is not full structural validation.
        if (count < 0 || count > 10_000_000)
            throw new InvalidDataException($"{name} count is implausible: {count}.");

        if (offset < 0 || offset > sourceLength)
            throw new InvalidDataException($"{name} offset lies outside package: {offset}.");

        if (count > 0 && offset == sourceLength)
            throw new InvalidDataException($"{name} table starts at EOF.");
    }

    private static void ReadExactly(Stream stream, Span<byte> destination)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int read = stream.Read(destination[total..]);
            if (read == 0)
                throw new EndOfStreamException("Package summary is truncated.");
            total += read;
        }
    }
}
