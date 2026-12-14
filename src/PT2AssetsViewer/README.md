# PT2 Assets Viewer

*English · [Português (pt-BR)](README.pt-BR.md)*

WPF viewer/exporter (.NET 8, no external dependencies) built on the `PT2PackageHarness` classes.

```powershell
dotnet run --project PT2AssetsViewer            # opens the game's Data folder if it can be found; "Data folder…" changes it
dotnet run --project PT2AssetsViewer -- --root <folder> --lang pt-BR
```

The game folder is located as described in the root README; the folder you pick with **Data folder…** is remembered for the next run (and by the other projects). The UI is in US English with a pt-BR translation (`--lang`, `PT2_LANG`, or the OS language).

## Features

- **Asset tree**: folder → package (`.ptt .pts .ptk .ptm .pta`) → class → asset. Packages load on demand (asynchronously, 12-entry cache). The *Filter* box filters packages by name and the assets of already loaded packages.
- **Textures**: mips, zoom, alpha on/off over a checkerboard.
- **StaticMesh**: 3D view with resolved materials and textures; orbit (left button), pan (right/middle), zoom (wheel), double-click to frame.
- **SkeletalMesh**: CPU skinning with the package's animation (`psa_<mesh>` or best bone coverage), animation set / sequence selection, play/pause, time slider, 0.25–2× speed, bone overlay.
- **MeshAnimation**: sequence table (frames, rate, duration, notifies, groups); selecting a row previews it on a compatible mesh of the same package.
- **Maps (`.ptm`)**: select the map package → "Load 3D scene" panel with layers: Terrain (heightmap + baked layers), StaticMesh actors (configurable limit, collision option), `.spt` trees (via the x86 PT2TreeGen), CSG brushes, Skybox (BSP), Anti-portals; texture toggle; fly navigation (WASD/QE, Shift = fast) in addition to orbit; *Export scene…* copies OBJ/MTL/textures from the cache. Framing ignores distant actors (1%–99%). Verified on 2115 (~475k triangles, 220 materials) and 1913 (~307k, 159 materials).
- **Build character** (top button): pick the race (MFD MMD MMK SFP SFR SMP SMR TFH TMF) and the *Set* (applies torso/legs/boots/gloves/helmet with the same number), tweak each slot, face and hair; up to two weapons/shields from any package (Bow, Javelin, Spear, Sword, Greatsword, Hammer/axe, Dagger, Claws, Staff, Wand, Shield) with an attachment bone (SwordR/SwordL/RHand/LHand). The pieces are merged into one mesh with the race skeleton; weapons are rigidly attached to the bone (vertices × bone bind pose, weight 100%) so they follow the animations. Empty material slots receive the body skin (`utx_<race>/<race>body_colorA`). The suggested sequence follows the weapon class (Bow → readyH, Javelin → readyK, Spear → readyJ — the last two inferred, see findings §18.16); any sequence of the race can be picked in *Anim*. *Export character (glTF)* writes the set with skeleton, textures and all animations.
- **Aging**: the "Aging" selector (+4…+19) on the character shows particles from the `Priston2Effect.p` emitters on the weapons' `Aging` bone; for +4…+10 it also applies the animated glowing-vein surface layer. Claws are a pair (SwordR + SwordL) with animation class E.
- **Particle effects**: the "Particle effects…" button lists `Priston2Effect.p` classes, previews them without a character and exports `particles_<effect>.effect` + `particles_tex/` in RuniaTale format. Aging levels 16–19 include the fire-jet MeshEmitter. See findings §20.6.
- **Sound**: WAV playback and info.
- **Other classes**: hex dump of the first bytes.
- **Export asset**: Texture → PNG+DDS; StaticMesh → OBJ/MTL+PNG; SkeletalMesh → glTF 2.0 (skeleton, weights, animations, textures, alpha; uses the selected animation); Sound → WAV.
- **Export package**: every Texture/StaticMesh/SkeletalMesh/Sound into per-class subfolders, with progress, cancellation and `export_log.txt`.

## Headless verification

`PT2AssetsViewer.exe --shot <package> <Class> <Asset> <out.png> [sequence seconds] [--out <folder>]` renders the view to a PNG (+ a `.txt` with info) and optionally exports the asset; used to validate the app visually.

## Conventions

Viewer space = glTF (x, z, y of UE; flipped winding). Pose: set of non-root bone quaternions, world = parent·local, key times in frames/rate, root translation ignored (identical to `GltfSkinExporter`). Preview textures are cached in `%TEMP%\PT2AssetsViewer\cache`.

## Limitations / next steps

- Maps: trees depend on the x86 .NET runtime and a built PT2TreeGen; CSG brushes also show the subtractive volumes (the level cube), so they are off by default; generation takes ~10–25 s and WPF rendering of ~500k triangles is slow.
- Materials: diffuse + alpha (BLEND is approximate; WPF does not sort transparency); no specular/normal/combiners. The alpha mask (AlphaRef/bMasked) is applied on the bitmap because WPF has no alpha test.
- No LOD, no equipment × race/class compatibility validation (any combination is allowed), the item → weapon/class table is still inferred, no synchronized notifies/sounds.
- No wireframe (WPF does not support it); bones are drawn as ribbons.
- An animation whose compatible skeleton is not in the same package (e.g. `npc_2315 psa_SMP`) cannot be previewed.
