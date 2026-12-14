# PT2 Package Harness

*English · [Português (pt-BR)](README.pt-BR.md)*

.NET 8 library and console tool to read Priston Tale II packages without the original `FFileManager`: decryption, package parsing, and export of textures, meshes, skeletons, animations, sounds, maps and effects.

## Build and run

Requires the .NET 8 SDK.

```powershell
dotnet build
dotnet run -- selftest
```

Expected:

```text
SELFTEST PASS
- Offset-keyed transform round-trip
- BoundedStream window
- DecryptingStream chunked reads
- DecryptingStream seek and logical offset
```

Commands take explicit paths. Where a command needs the game's `Data` folder it accepts `--data <dir>` and otherwise uses the parent folder of the package. The game folder is located automatically by `GameLocation` for the viewers, tests and tools (see the root README).

## Library overview

| Type | Purpose |
|---|---|
| `GameLocation` | Finds the game folder (argument → env → saved setting → registry → common locations) |
| `Loc` | Localization (US English source, `Resources/Strings.<culture>.resx`) |
| `BoundedStream` | Bounded view over a seekable stream (archive slice) |
| `OffsetKeyedTransform` | The three-argument `FEncrypt::Decrypt` byte transform |
| `Xor35Transform` | The XOR-only family used by `.eng` files (separate key) |
| `DecryptingStream` | Decrypts on read, preserving the logical cipher offset across chunked reads and seeks |
| `PtPackage` | Full parser: names, imports, exports (embedded key in `Package/PtKey.cs`) |

Whole-file decryption at offset 0 works for all 452 sample packages. The `GPTXCipher` key at `Core.dll` `0x101B0198` belongs to the distinct `DecryptPTX` family and must not be substituted.

## Commands

### Packages and textures

```powershell
dotnet run -- list   <file.ptt>            # exports with class/offset/size
dotnet run -- export <file.ptt> <outdir>   # every Texture -> PNG (+ DDS for DXT1/3/5/RGBA8, all mips)
dotnet run -- scan   <Data dir>            # parse every .ptt and report texture format counts
dotnet run -- inspect <file> <key-hex> [--offset n] [--window-offset n] [--window-length n]
```

`inspect` decrypts with an explicit key (97 bytes = 194 hex characters for the offset-keyed transform, 35 bytes = 70 hex characters for XOR35; the key length selects the transform). `--window-offset` is the physical start in the file, `--offset` the logical cipher offset.

Texture layout (verified): property tags, then the mip count, then per mip `{lazy-array end u32, byte count (compact index), data, USize i32, VSize i32, UBits u8, VBits u8}`. A scan of `Data/` gives 224 `.ptt`, 15,084 textures, 0 failures (DXT5 12009, RGBA8 2593, DXT1 263, DXT3 184, G16 34, P8 1). Visually verified: DXT1, DXT5, RGBA8; G16 and P8 are decoded but not visually verified.

### Sounds

`export-sounds <file.pta|Data dir> <outdir>` extracts `Sound` exports as WAV.

### Static meshes

- `scan-meshes <file.pts|dir>` validates every StaticMesh.
- `export-meshes <file.pts> <outdir> [max]` writes OBJ + MTL, with material textures as PNG in `textures/` (`map_Kd` in the MTL).
- Preview: `python scripts/pt2_render_obj.py in.obj out.png`, textured: `python scripts/pt2_render_textured.py in.obj out.png [yaw pitch]`.

### Maps

`export-map <file.ptm> <outdir> [--max-actors n] [--include-collision] [--no-terrain] [--no-brushes] [--bake 2048] [--data dir]` exports StaticMesh actors (one OBJ + a CSV of positions), the terrain (OBJ + baked texture), CSG brushes, the BSP skybox (`<map>_bsp.obj`), SpeedTree actors (`<map>_trees.obj`) and anti-portal volumes (`<map>_antiportals.obj`).

Trees need a build of `PT2TreeGen` (x86) and the x86 .NET runtime (`C:\Program Files (x86)\dotnet`). See the findings document, sections 12–13.

### Skeletal meshes and animations

- `export-skel <ptk> <out> [filter] [max]`: SkeletalMesh LOD0 in bind pose (no skeleton/animation).
- `export-anim <ptk> <out> [filter] [max] [--no-textures] [--discard]`: **glTF 2.0** with skeleton, skin weights, animations (the same package's `psa_<MeshName>` or the animation with the best bone coverage), material textures, and `alphaMode`/`alphaCutoff` per material (FinalBlend/AlphaRef and texture flags). `--discard` deletes the files after validating (batch use). A full batch over 93 `.ptk` files covers 4,162 meshes with 0 failures.
- `anim-csv <dataRoot> <out.csv> [PT2Anim.p]`: catalog of every animation (`;`-separated, UTF-8 BOM): class, frames, duration, notifies, and the models that use it (`models_match`: exact / prefix / skeleton / skeleton_xpkg / name_fuzzy / package / skeleton_partial / unknown).
- `aging-csv <pkg> <out.csv> [regex]`: aging effect parameters.
- Test render of a dressed, animated character: `python scripts/render_character_set.py <mesh.gltf> <out.png> <parts,...> <weapon.gltf> anim:t ...` (env `ATTACH` picks the weapon bone; bows use `SwordL`).

### Inspection helpers

`tags <pkg> <Class> [max]` dumps actor properties; `hex`, `names <pkg> <idx...>`, `imports`, `findref`, `findname <dir> <text>`, `animref`, `boneoverlap <data> <pkg> <set>`, `unreadable <data>`, `meshbones <pkg> <filter>`, `boneverts`, `multimat`, `infcheck`, `effect <pkg> <Class>`.

## Caveats

1. The transform is implemented as a stateless per-byte operation, so arbitrary chunk reads and seeks are reproducible.
2. The 36-byte summary layout is a working interpretation: tag (`uint32`), version (`uint16`), licensee version (`uint16`), package flags (`uint32`), then name/export/import count and offset pairs.
3. Table offsets are sanity-checked only.
4. This is an investigation tool, not a polished extractor.

Details: [docs/en/FINDINGS_2026-12-12.md](../../docs/en/FINDINGS_2026-12-12.md), sections 18–18.16d for the skeletal/animation work.
