# PT2-Reverse-Engineering

*[English](README.md) · Português (pt-BR)*

Engenharia reversa do cliente de **PristonTale II** (Unreal Engine 2, pacotes v128 / licensee 29): leitura dos pacotes do jogo, exportação de malhas, texturas, animações e efeitos, e visualizadores 3D.

Os dados do jogo **não** fazem parte do repositório. A pasta de instalação do jogo (a que contém `Data` e `Bin`) é localizada automaticamente, nesta ordem:

1. argumento explícito: botão **Pasta Data…** no `PT2AssetsViewer`, `--root <pasta>` no `PT2AssetsViewerMG`, `--game <pasta>` nos scripts Python, `[dll]` no `PT2TreeGen`;
2. variável de ambiente `PT2_DATA` (pasta Data) ou `PT2_GAME_DIR` (pasta do jogo);
3. configuração salva em `%APPDATA%\PT2ReverseEngineering\settings.json` (gravada ao escolher a pasta no viewer WPF ou com `--root` no MG, valendo para todos os projetos);
4. registro do Windows do instalador (`HKLM\SOFTWARE\WOW6432Node\Yedang Online\PristonTale2\Directory`);
5. locais comuns (`<unidade>:\Games\PT2`, `<unidade>:\PT2`, `Program Files (x86)\PristonTale2`).

Aceita-se tanto a pasta do jogo quanto a pasta `Data`. A lógica C# está em `src/PT2PackageHarness/GameLocation.cs`; a versão Python, em `scripts/pt2_game.py`.

## Idioma / localização

As ferramentas usam inglês (en-US) como idioma-base e trazem tradução pt-BR. O idioma é escolhido por: `--lang <cultura>` → variável `PT2_LANG` → `"Language"` em `%APPDATA%\PT2ReverseEngineering\settings.json` → idioma do Windows (português → pt-BR, outros → en-US). As traduções ficam em `src/PT2PackageHarness/Resources/Strings.<cultura>.resx`, com o texto em inglês como chave; chave ausente cai para o inglês. A documentação em inglês está em `docs/en/`.

## Estrutura

```
PT2-Reverse-Engineering/
├── src/        código-fonte dos projetos
├── docs/       relatórios, achados e análises
├── scripts/    ferramentas Python/PowerShell e chaves
└── exported/   saídas geradas (malhas, tabelas, dumps)
```

### `src/`

| Projeto | O que é |
|---|---|
| `PT2PackageHarness` | Biblioteca e CLI (net8.0): decifra e lê pacotes, exporta OBJ/glTF/PNG/DDS/áudio, mapas, árvores, catálogo de animações. Comandos em `src/PT2PackageHarness/README.md`. |
| `PT2AssetsViewer` | Visualizador/exportador WPF (net8.0-windows), inclui a exportação de efeitos para `.effect` do RuniaTale (`FxExport.cs`). |
| `PT2AssetsViewerMG` | Visualizador MonoGame DesktopGL (net9.0), com skinning, envmap, efeitos e UI própria. Compartilha código com o WPF. |
| `PT2TreeGen` | Gerador de árvores usado pelo `export-map` do harness. |
| `PT2Tests` | Testes xUnit e `validate_effect.py` (valida os `.effect` exportados). |

Os projetos são pastas irmãs e se referenciam por caminhos relativos (`..\PT2PackageHarness`), então devem continuar juntas dentro de `src/`.

### `docs/`

- `FINDINGS_2026-12-12.md`: documento técnico principal (cifra, formato dos pacotes, texturas, meshes, mapas, animações, efeitos).
- `FINDINGS_2026-12-13.md`: conferência dos `Bin\*.p` e `Bin\Eng\*.eng`.
- `SUGESTOES_RUNIATALE_EFFECTS.md`: propostas de melhoria do formato `.effect` do RuniaTale.
- `RELATORIO_INVESTIGACAO_PT2.md`, `STATIC_ANALYSIS_*`, `STARTUP_TRACE_*`, `DECRYPT_SERIALIZER_ANALYSIS_*`, `FILEMANAGER_VTABLE_*`, `README_RUNTIME_DUMP*.md`: análise estática e dinâmica do cliente.
- `evidence/`: trechos de evidência (disassembly, traces, `reg.reg`).

### `scripts/`

- `pt2_probe.py`, `pt2_parse.py`, `pt2_props.py`, `pt2_tables.py`, `pt2_tex.py`, `pt2_verify_*.py`: protótipos Python do leitor de pacotes (a versão de referência é o C#).
- `decode_eng.py`: decifra e resume `Bin\Eng\*.eng` (XOR de 35 bytes sobre TSV UTF-16).
- `pt2_render_*.py`, `render_*.py`: renders de teste (numpy + PIL).
- `pt2_runtime_dump*.ps1`: dump de memória em tempo de execução.
- `key_101afd98.hex`, `key_101b0198.hex`: chaves extraídas de `Core.dll`.
- `run_viewer.bat`: abre o visualizador WPF.

Os scripts Python que leem `Data/...` (`pt2_probe.py`, `pt2_verify_*.py`) usam `pt2_game.py` para entrar na pasta do jogo: `--game <pasta>`, `PT2_GAME_DIR`, configuração salva, registro, ou o diretório atual se tiver `Data/`.

### `exported/`

- `export_*`: resultados de exportação (mapas 1913/2115, SM2115, Enigma loading, testes de mesh/esqueleto/árvores).
- `data_tables/`: `animations_catalog.csv` e `aging_effects.csv`.
- `runtime_dumps/`: dumps de execução (pastas e `.zip`).

## Uso rápido

```powershell
# Visualizador WPF
scripts\run_viewer.bat

# Visualizador MonoGame
dotnet run --project src\PT2AssetsViewerMG -c Release

# CLI do harness (lista um pacote)
dotnet run --project src\PT2PackageHarness -- list <pasta_do_jogo>\Bin\Priston2Effect.p

# Testes
dotnet test src\PT2Tests
python src\PT2Tests\validate_effect.py <pasta_com_effects>

# .eng
python scripts\decode_eng.py <pasta_do_jogo>\Bin\Eng [pasta_saida]
```

## Formatos em resumo

- **Pacotes** (`.ptt .pts .ptk .ptm .pta .p`): UE2 v128/29, cifra `P[i] = (C[i] - (i mod 34)) XOR K[i mod 97]` com a chave de `Core.dll` VA `0x101AFD98`.
- **`Bin\Eng\*.eng`**: TSV UTF-16LE com XOR de 35 bytes periódico pela posição absoluta (`decode_eng.py`).
- **`Bin\*.p`**: pacotes de script/classes (ex.: `Priston2Effect.p` com os emissores de partículas).
- **Efeitos**: exportados como `.effect` v2 do RuniaTale (`particles_<classe>.effect` + texturas).

## Observações

- Os assets do Priston são de terceiros; o uso dos exportados é de responsabilidade de quem os usa.
- Depois de mudar o resolvedor de materiais, apague `%TEMP%\PT2AssetsViewerMG\cache` e `%TEMP%\PT2AssetsViewer\cache`.
- O arquivo `C:Usersdiego.claudeclaude-notify-signalsstop` na raiz não pertence ao projeto e pode ser apagado manualmente.
