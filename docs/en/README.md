# Documentation (English edition)

*[Back to the project README](../../README.md)*

The research notes were originally written in Portuguese (pt-BR) and live in the parent folder. This folder has the English edition of the documents that matter most for people who want to build on the work.

| Document | What it covers |
|---|---|
| [FINDINGS_2026-12-12.md](FINDINGS_2026-12-12.md) | **Main technical document.** Package cipher and format, textures, StaticMesh, maps/terrain/brushes/BSP/trees, SkeletalMesh + skinning + animations, equipment variants, alpha rules, animation catalog, the viewers, claws and the weapon aging effects. |
| [FINDINGS_2026-12-13.md](FINDINGS_2026-12-13.md) | `Bin\*.p` script packages and the `Bin\Eng\*.eng` string-table cipher. |
| [SUGGESTIONS_RUNIATALE_EFFECTS.md](SUGGESTIONS_RUNIATALE_EFFECTS.md) | Proposed improvements to RuniaTale's particle `.effect` system, based on the PT2 aging effects. |

## Documents available only in Portuguese

These are the early static/dynamic analysis notes of the client binaries (2026-12-11). They remain in the parent folder:

- `RELATORIO_INVESTIGACAO_PT2.md`: investigation report (startup chain, `FFileManager`/`FArchive`, package readers, asset decryption).
- `STATIC_ANALYSIS_2026-12-11.md`, `DECRYPT_SERIALIZER_ANALYSIS_2026-12-11.md`, `STARTUP_TRACE_2026-12-11_v2.md`, `README_RUNTIME_DUMP*.md`.
- `FILEMANAGER_VTABLE_2026-12-11.md` and `checkpoint2_report.md` are already in English.

Where the English documents differ from those early reports, the English `FINDINGS_2026-12-12.md` is authoritative (it supersedes conflicting statements, e.g. the "package decryption" and "runtime dump" conclusions).

## Conventions

- `ci` = Unreal compact index; `vec3` = three little-endian floats; UU = Unreal units; `lazy array` = `u32` absolute end offset + `ci` count + elements.
- Paths such as `Data/…` and `Bin/…` are relative to the game installation folder.
- Files named `render_*.png` and the `exported/` folders mentioned in the notes are local outputs and are not part of the repository.
