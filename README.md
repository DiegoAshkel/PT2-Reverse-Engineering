# PT2-Reverse-Engineering

*English · [Português (pt-BR)](README.pt-BR.md)*

Reverse engineering of the **Priston Tale II** client (Unreal Engine 2, package version 128 / licensee 29): tools to read the game's packages and export meshes, textures, animations, maps and particle effects, plus two 3D viewers.

> The game data is **not** part of this repository. You need your own installation of the game. The assets belong to their respective owners; whoever uses the exported files is responsible for that use.

## Contents

- [Requirements](#requirements)
- [Locating the game folder](#locating-the-game-folder)
- [Quick start](#quick-start)
- [Language / localization](#language--localization)
- [Repository layout](#repository-layout)
- [File formats at a glance](#file-formats-at-a-glance)
- [Notes](#notes)

## Requirements

| Component | Needs |
|---|---|
| `PT2PackageHarness`, `PT2Tests`, `PT2TreeGen` | .NET 8 SDK (`PT2TreeGen` runs as x86 and needs the x86 .NET 8 runtime) |
| `PT2AssetsViewer` (WPF) | .NET 8 SDK, Windows |
| `PT2AssetsViewerMG` (MonoGame) | .NET 9 SDK, a GPU supported by the MonoGame HiDef profile |
| `scripts/*.py` | Python 3, `numpy`, `Pillow` (some scripts only) |
| Game data | A PT2 installation (the folder that contains `Data` and `Bin`) |

## Locating the game folder

The game folder (the one containing `Data` and `Bin`) is found automatically, in this order:

1. an explicit argument: the **Data folder…** button in `PT2AssetsViewer`, `--root <folder>` in `PT2AssetsViewerMG`, `--game <folder>` in the Python scripts, the `[dll]` argument of `PT2TreeGen`;
2. the `PT2_DATA` (Data folder) or `PT2_GAME_DIR` (game folder) environment variable;
3. the saved setting in `%APPDATA%\PT2ReverseEngineering\settings.json` (written when you pick a folder in the WPF viewer or pass `--root` to the MonoGame viewer; shared by every project);
4. the Windows registry value written by the installer (`HKLM\SOFTWARE\WOW6432Node\Yedang Online\PristonTale2\Directory`);
5. common locations (`<drive>:\Games\PT2`, `<drive>:\PT2`, `Program Files (x86)\PristonTale2`).

Both the game folder and its `Data` folder are accepted. The C# logic lives in `src/PT2PackageHarness/GameLocation.cs`; the Python equivalent is `scripts/pt2_game.py`.

## Quick start

```powershell
# WPF viewer
scripts\run_viewer.bat

# MonoGame viewer
dotnet run --project src\PT2AssetsViewerMG -c Release

# Package harness CLI (list the exports of a package)
dotnet run --project src\PT2PackageHarness -- list <game folder>\Bin\Priston2Effect.p

# Tests (data-dependent tests are skipped when the game is not found)
dotnet test src\PT2Tests
python src\PT2Tests\validate_effect.py <folder with .effect files>

# Decode the .eng string tables
python scripts\decode_eng.py <game folder>\Bin\Eng [output folder]
```

## Language / localization

The tools are written in US English (en-US) and ship a Brazilian Portuguese (pt-BR) translation. The language is chosen, in this order, from:

1. `--lang <culture>` on the command line (e.g. `--lang pt-BR`);
2. the `PT2_LANG` environment variable;
3. `"Language"` in `%APPDATA%\PT2ReverseEngineering\settings.json`;
4. the operating-system UI language (Portuguese → pt-BR, anything else → en-US).

Translations live in `src/PT2PackageHarness/Resources/Strings.<culture>.resx`, keyed by the English text; a missing key falls back to English. To add a language, copy `Strings.resx` to `Strings.<culture>.resx` and translate the values. Developer diagnostics (self-test output, export reports, exception messages) are English only.

## Repository layout

```
PT2-Reverse-Engineering/
├── src/        source code of the projects
├── docs/       reports, findings and analyses (docs/en = English edition)
└── scripts/    Python/PowerShell tools and extracted keys
```

### `src/`

| Project | What it is |
|---|---|
| `PT2PackageHarness` | Library and CLI (net8.0): decrypts and reads packages; exports OBJ/glTF/PNG/DDS/audio, maps, trees and the animation catalog. Commands: [src/PT2PackageHarness/README.md](src/PT2PackageHarness/README.md). |
| `PT2AssetsViewer` | WPF viewer/exporter (net8.0-windows). Also exports effects to RuniaTale `.effect` files (`FxExport.cs`). [README](src/PT2AssetsViewer/README.md) |
| `PT2AssetsViewerMG` | MonoGame DesktopGL viewer (net9.0) with skinning, environment maps, effects and its own UI. Shares code with the WPF viewer. [README](src/PT2AssetsViewerMG/README.md) |
| `PT2TreeGen` | SpeedTree generator driven by the original `SpeedTreeRT.dll`; used by the harness `export-map` command. |
| `PT2Tests` | xUnit tests and `validate_effect.py` (validates exported `.effect` files). [README](src/PT2Tests/README.md) |

The projects are sibling folders and reference each other by relative path (`..\PT2PackageHarness`), so keep them together inside `src/`.

### `docs/`

English edition in [`docs/en/`](docs/en/README.md); the original Portuguese documents are in `docs/` itself.

### `scripts/`

- `pt2_probe.py`, `pt2_parse.py`, `pt2_props.py`, `pt2_tables.py`, `pt2_tex.py`, `pt2_verify_*.py`: Python prototypes of the package reader (the C# code is the reference implementation).
- `decode_eng.py`: decrypts and summarizes `Bin\Eng\*.eng` (35-byte XOR over UTF-16 TSV).
- `pt2_render_*.py`, `render_*.py`: test renders (numpy + PIL).
- `pt2_runtime_dump*.ps1`: runtime memory dump of the client.
- `key_101afd98.hex`, `key_101b0198.hex`: keys extracted from `Core.dll`.
- `pt2_game.py`: game-folder lookup shared by the scripts.
- `run_viewer.bat`: starts the WPF viewer.

Python scripts that read `Data/...` change into the game folder first (`--game <folder>`, `PT2_GAME_DIR`, saved setting, registry, or the current directory if it contains `Data/`).

## File formats at a glance

- **Packages** (`.ptt .pts .ptk .ptm .pta .p`): UE2 v128/29, cipher `P[i] = (C[i] - (i mod 34)) XOR K[i mod 97]` with the key at `Core.dll` VA `0x101AFD98`.
- **`Bin\Eng\*.eng`**: UTF-16LE TSV with a 35-byte XOR repeating on the absolute file position (`decode_eng.py`).
- **`Bin\*.p`**: script/class packages (e.g. `Priston2Effect.p` holds the particle emitters).
- **Effects**: exported as RuniaTale `.effect` v2 (`particles_<class>.effect` + textures).

The full technical write-up is [docs/en/FINDINGS_2026-12-12.md](docs/en/FINDINGS_2026-12-12.md).

## Notes

- After changing the material resolver, delete `%TEMP%\PT2AssetsViewerMG\cache` and `%TEMP%\PT2AssetsViewer\cache`.
- Brand and game names belong to their owners. This project is not affiliated with or endorsed by them.
