namespace PT2PackageHarness.Package;

/// <summary>
/// Conservative interpretation of the common Unreal-style package summary
/// prefix observed in PT2 samples. Later fields are deliberately not guessed.
/// </summary>
public sealed record PackageSummary(
    uint Tag,
    ushort Version,
    ushort LicenseeVersion,
    uint PackageFlags,
    int NameCount,
    int NameOffset,
    int ExportCount,
    int ExportOffset,
    int ImportCount,
    int ImportOffset,
    long SourceLength)
{
    public override string ToString() => $"""
Package summary
  Tag:              0x{Tag:X8}
  Version:          {Version}
  Licensee version: {LicenseeVersion}
  Package flags:    0x{PackageFlags:X8}
  Name count:       {NameCount}
  Name offset:      0x{NameOffset:X8} ({NameOffset})
  Export count:     {ExportCount}
  Export offset:    0x{ExportOffset:X8} ({ExportOffset})
  Import count:     {ImportCount}
  Import offset:    0x{ImportOffset:X8} ({ImportOffset})
  Source length:    {SourceLength}
""";
}
