*[English](README.md) · Português (pt-BR)*

# PT2 Package Harness

Small .NET 8 console harness to investigate PT2 package reading without the original `FFileManager`.

## Current scope

- `BoundedStream`: a bounded view over any seekable stream. It models the archive-slice behavior identified in `Engine.dll`.
- `OffsetKeyedTransform`: recovered three-argument `FEncrypt::Decrypt` byte transform.
- `Xor35Transform`: recovered XOR-only transform family. Its key is separate.
- `DecryptingStream`: decrypts on read and preserves the logical cipher offset across chunked reads and seeks.
- `PackageSummaryReader`: reads a conservative 36-byte summary prefix and sanity-checks the table counts/offsets.

## Build and run

Requires .NET 8 SDK.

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

Inspect a package after extracting the correct 97-byte key from `Core.dll`:

```powershell
dotnet run -- inspect "D:\Games\PT2\Data\Textures\TX2215_W.ptt" "<194 hex chars>"
```

The key is not embedded in this project. This is intentional: the analysis notes establish its location (`Core.dll` VA `0x101AFD98`) but the exact bytes must be extracted from the matching binary image. Do not substitute the `GPTXCipher` key at `0x101B0198`; that belongs to the distinct `DecryptPTX` family.

For a 35-byte XOR table, supply 70 hex characters. The CLI selects the transform by key length.

Optional offsets:
```powershell
dotnet run -- inspect file.ptt "<key>" --offset 0 --window-offset 0 --window-length 69837
```

- `--window-offset`: physical offset in the original file used by `BoundedStream`.
- `--offset`: logical cipher offset passed to the transform. This is independent of the physical window offset.

## Important caveats

1. The observed transform is implemented as a stateless per-byte operation. This makes arbitrary chunk reads and seeks reproducible.
2. The actual reader call path has not yet proven whether the game decrypts the whole file, a prefix, or independent blocks. The harness lets us test those alternatives.
3. The 36-byte summary layout is a working interpretation of the bytes already observed:
   - tag: `uint32`
   - version: `uint16`
   - licensee version: `uint16`
   - package flags: `uint32`
   - name count/offset
   - export count/offset
   - import count/offset
4. Table offsets are sanity-checked only. We have not yet established entry serialization, table extents, compression chunks, or payload layout.
5. This is an investigation harness, not yet a complete PT2 extractor.

## Next implementation increment

- Add golden-vector tests using the actual key and the first bytes of `TX2215_W.ptt`.
- Compare one-shot transform and stream transform against the game's observed output.
- Implement `FString` / `FName` only after tracing the corresponding Core serialization routines.
- Add name/import/export table readers after their exact entry layouts and version-dependent fields are confirmed.

## Update 2026-12-12: package + texture export

Embedded key (`Package/PtKey.cs`) and a full parser (`PtPackage`: names/imports/exports) now exist; whole-file decrypt at offset 0 works for all 452 samples.

```powershell
dotnet run -- list   <file.ptt>                  # exports with class/offset/size
dotnet run -- export <file.ptt> <outdir>         # every Texture export -> PNG (+ DDS for DXT1/3/5/RGBA8, all mips)
dotnet run -- scan   <Data dir>                  # parse every .ptt, report texture format counts
```

Texture layout (verified): property tags (name ci, info byte: type|size-code<<4|0x80, bool value in 0x80 with a size byte still present, `None` is not always name index 0) then mip count (ci), per mip `{lazy-array end u32 (absolute file offset), byte count (ci), data, USize i32, VSize i32, UBits u8, VBits u8}`, nothing after.

`scan` over `Data/`: 224 .ptt, 15,084 textures, 0 failures. Formats: DXT5 12009, RGBA8 2593, DXT1 263, DXT3 184, G16 34, P8 1.
Visually verified: DXT1, DXT5, RGBA8. NOT verified/decoded: G16 (PNG not produced), P8 (needs palette; 1 sample), DXT3 (decoder written, not visually checked).

`export-sounds <file.pta|Data dir> <outdir>` extrai os `Sound` (WAV) por pacote. `export` e `scan` agora também decodificam G16 e P8 (com paleta).

`scan-meshes <file.pts|dir>` valida todos os StaticMesh; `export-meshes <file.pts> <outdir> [max]` grava OBJ+MTL. Preview: `python ../../scripts/pt2_render_obj.py in.obj out.png` (PIL).

`export-meshes` agora também exporta as texturas dos materiais (PNG em `textures/`, `map_Kd` no MTL). Preview texturizado: `python ../../scripts/pt2_render_textured.py in.obj out.png [yaw pitch]`.

`export-map <file.ptm> <outdir> [--max-actors n] [--include-collision] [--no-terrain] [--bake 2048] [--data dir]` exporta atores StaticMesh (OBJ único + CSV de posições) e o terreno (OBJ + textura combinada). Preview combinado: `python ../../scripts/pt2_render_textured.py terreno.obj,cena.obj out.png yaw pitch`.

`export-map` também exporta brushes (`NOME_brushes.obj/.csv`; `--no-brushes` desliga).


## BSP e árvores
- `export-map` também grava `<mapa>_bsp.obj` (skybox) e `<mapa>_trees.obj` (SpeedTreeActor). As árvores exigem build de `PT2TreeGen` (x86) e o runtime x86 em `C:\Program Files (x86)\dotnet`; veja FINDINGS seções 12–13.
- `tags <pkg> <Classe> [max]` despeja as propriedades de atores.

## Volumes e SkeletalMesh
- `export-map` grava também `<mapa>_antiportals.obj`.
- `export-skel <ptk> <out> [filtro] [max]` exporta SkeletalMesh (LOD0, pose de bind, sem esqueleto/animação). `hex` e `tags` ajudam a inspecionar. Ver FINDINGS seções 14–15.
- `export-anim <ptk> <out> [filtro] [max]` exporta SkeletalMesh como **glTF 2.0** com esqueleto, pesos de skinning e animações (MeshAnimation do mesmo pacote: `psa_<NomeDoMesh>` ou a de melhor cobertura de ossos). Sem texturas ainda. `names <pkg> <idx...>` resolve nomes.
- Texturas: `export-anim` e `export-skel` resolvem as texturas dos meshes (glTF com materiais; OBJ com .mtl). `--no-textures` desliga. Ver FINDINGS seção 17.


## Update 2026-12-12 (§18): variantes, materiais, animações, catálogo
- `export-anim <ptk> <out> [filtro] [max] [--no-textures] [--discard]`: glTF com esqueleto/pesos/animações; `alphaMode`/`alphaCutoff` por material (FinalBlend/AlphaRef, flags de textura). `--discard` apaga os arquivos após validar (uso em batch). Batch completo: 93 .ptk, 4162 meshes, 0 falhas.
- `anim-csv <dataRoot> <out.csv> [PT2Anim.p]`: catálogo de todas as animações (`exported/data_tables/animations_catalog.csv`, `;`, UTF-8 BOM): classe, frames, duração, notifies, modelos que usam (`models_match`: exact/prefix/skeleton/skeleton_xpkg/name_fuzzy/package/skeleton_partial/unknown).
- Debug: `animref`, `boneoverlap <data> <pkg> <set>`, `unreadable <data>`, `meshbones <pkg> <filtro>`, `findname <dir> <texto>`, `multimat`, `infcheck`.
- `../../scripts/render_character_set.py <mesh.gltf> <out.png> <partes,...> <arma.gltf> anim:t ...`: render de teste (numpy+PIL) de personagem com equipamento/arma animados; env `ATTACH` escolhe o osso da arma (arco: `SwordL`).
- Detalhes: `FINDINGS_2026-12-12.md` §18–18.16d.
