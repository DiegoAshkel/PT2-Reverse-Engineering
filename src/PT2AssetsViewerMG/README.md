# PT2AssetsViewerMG (MonoGame DesktopGL spike)

Step 1: character viewer using the same logic as the WPF viewer (`CharacterBuilder`, `SkinPose`, `Exporter` are linked from `..\PT2AssetsViewer`, not copied).
Draws with a real depth buffer: opaque, alpha-tested (MASK, real AlphaRef) and blended passes. CPU skinning, per-frame normals.

    dotnet run -- --race MFD --set 90 [--root <game folder or Data>] [--seq stand01] [--nohair] [--noface] [--lang pt-BR]
    dotnet run -- --race MFD --set 90 --shot out.png --look 0,152,0,90 [--yaw 30]     # headless-ish capture (1024x1024)

Mouse: left-drag orbit, wheel zoom, right-drag raise/lower target. N/P: next/previous sequence. Space: pause.
Texture cache: %TEMP%\PT2AssetsViewerMG\cache (delete after resolver changes).
Next: sorted blend for hair/cloth, additive aging particles, envmap/specular shader, weapons + aging UI.

## Step 3 – aging (FxMG.cs, Content/Fx.fx)
Key `A` (Shift = backwards) cycles aging +4..+19; `--aging N` from the command line, `--conealpha`/`--conescale` tune the cone.
Real blend modes per emitter DrawStyle: 0/3 additive, 6 brighten (src + dst*(1-src)), 5 darken (dst*(1-src): the black veins of +19 = fire_burn02), else alpha.
Mesh emitter (drop_item cone): textured (sh_resurrect01a), per-axis size from StartSizeRange, flipped when its pitch points against +X travel, alpha x0.2, size x0.6.

## Step 4 – surface layer + real envmap
- Envmap: Shader.Specular = TexEnvMap -> Cubemap (RFCube.ptt: Metal_A_0..5) is built as a TextureCube and sampled with the reflection vector (viewer x,y,z -> UE x,z,y), masked by SpecularityMask. `MaterialResolver.LastEnvMap` returns `cube:RFCube/Metal_A`. Face order/orientation is assumed (+X,-X,+Y,-Y,+Z,-Z).
- Aging surface (+4..+10: A/B/C): the two scrolling TexPanner textures of agingweapon_X_combiner are sampled on the GPU (Char.fx HasOv/OvPan/OvTime) and added over the weapon materials (`AgingSurfaceInfo` in AgingFxData.cs).

## Fixes (step 4b)
- Textures are decoded with StbImageSharp: `Texture2D.FromStream` zeroes the colour of alpha=0 texels (skin textures keep gloss in alpha) -> black patches.
- MASK/BLEND textures get colour bleed (BleedColor) against dark fringes at cut-out edges.
- Head pieces with 5-digit ids (MFDGeDhe12301) belong to set 1301 (CharacterBuilder.Catalog: key = id[0]+id[2..]); Shot00062 = MFD set 1301.
- Hair mode (H): auto = hidden when a head piece (Dhe*) is worn, then forced on, then off. `--hair` / `--nohair`, `--listsets`.
- Cut-out edges: Char.fx sharpens the alpha around AlphaRef over ~1 pixel (ddx/ddy) and draws MASK materials with alpha blending + depth write; screenshots use a 4x MSAA target (the window already requests multisampling).

## Step 5 – UI (Ui.cs, Myra 1.5.9)
Left panel: race, set (fills the armor slots), per-slot item (upper/legs/boots/gloves/head/face/hair), weapon type + model, aging level, animation, pause. The 3D viewport is offset to the right of the panel. Keyboard shortcuts still work. `--ui` shows the panel in `--shot` captures.
Catalog fix: boots/gloves ids that equal an armor key (1301) are that set; otherwise the leading digit is stripped (1123 -> 123). This also fixes the WPF viewer's set lists.
