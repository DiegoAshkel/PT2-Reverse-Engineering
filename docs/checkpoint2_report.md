# PT2 investigation — checkpoint 2

## Confirmed cipher exports in Core.dll

The export table maps the byte-buffer methods to these RVAs (image base 0x10100000):

| Export | RVA | Behavior visible in disassembly |
|---|---:|---|
| `FEncrypt::EncryptPTX(unsigned char*, int, int)` | `0x1400` | `cipher[i] = (plain[i] XOR table[(offset+i) % 97]) + ((offset+i) % 34)` |
| `FEncrypt::DecryptPTX(unsigned char*, int, int)` | `0x1460` | `plain[i] = (cipher[i] - ((offset+i) % 34)) XOR table[(offset+i) % 97]` |
| `FEncrypt::EncryptPTX(unsigned char*, int)` | `0x14C0` | XOR with `table[i % 35]` |
| `FEncrypt::DecryptPTX(unsigned char*, int)` | `0x1510` | XOR with `table[i % 35]` |

The `GPTXCipher` global is exported at RVA `0xB0198`. The 97 DWORD entries are stored in the `.data` section; the byte-buffer routines access the low byte of each DWORD. The C# and Python implementations in this checkpoint embed those 97 byte values.

The XOR overload is self-inverse. The three-argument overloads are inverse operations when the same non-negative offset is supplied. Round-trip tests pass on generated data for offsets 0, 1, 12, 52 and 0x1234. These tests validate the transcription of the cipher routines, not the package-level decoding procedure.

## Important limits

- This confirms the cipher primitive, not which overload the package reader calls for each extension.
- It does not establish whether a file's 12-byte common prefix is encrypted, a fixed signature, or metadata.
- The `eofq` marker at byte offset 52 is observed in the samples. Its semantic role is not yet proven.
- In `Enigma_Loading.ptt`, some `eofq` occurrences are separated by 26,384 bytes, but other intervals occur too; this is not sufficient to declare a fixed record size.
- Testing a few candidate offsets can produce incidental `BM`, zlib, or gzip byte sequences in high-entropy data. No successful decompression or structurally valid image has yet been produced.

## Next reverse-engineering target

Trace `FFileManager::CreatePristonFileReader` through its actual implementation and call sites, then determine:
1. whether it selects PTX or non-PTX cipher overloads;
2. what offset/key argument it supplies;
3. whether the reader decrypts the full stream or selected chunks;
4. how the `eofq` marker and file length are consumed.

Only after this call flow is established should the package parser be implemented.
