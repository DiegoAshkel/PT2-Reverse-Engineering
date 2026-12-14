# Suggestions for RuniaTale's effects system (derived from the PT2 aging effects)

*English edition of [../SUGESTOES_RUNIATALE_EFFECTS.md](../SUGESTOES_RUNIATALE_EFFECTS.md).*

Basis: the `.effect` v2 export produced by `PT2AssetsViewer/FxExport.cs` from `Priston2Effect.p`
(e.g. `ClawAging19a`, `BowAging13a`, `SwordAging4a`), compared with `libs/render/particles`
(`EffectLoader.cpp`, `Emitter.h`, `Particle.h`) and `content/effects/fireball_trail.effect`.

Note: the RuniaTale repository was **not changed**; this document is only a proposal.
Assets derived from Priston remain a third-party risk; what is worth taking are the **capabilities of the system**, not the exported files.

## 1. What the exporter approximates today (losses)

| Unreal 2 (PT2) feature | Use in aging | Approximation in the current `.effect` | Loss |
|---|---|---|---|
| DrawStyle 5 *Darken* (`ZERO, INVSRCCOLOR`) | black veins of +19 (`fire_burn02`) | Alpha with colour ×0.08 | Darkens only through alpha; does not "subtract" light from the background flame |
| DrawStyle 6 *Brighten* (`ONE, INVSRCCOLOR`) | `drop_item` cone | Additive | Saturates faster than the original |
| **Mesh** emitter (`drop_item`, 171 vertices) | flame cone | invisible parent + `trail` child with growing blobs | The cone becomes a sequence of circles, with no mesh shape/UV |
| `ColorMultiplierRange` > 1 | brightness of several layers | colour clamped to 1 (the validator requires 0..1) | No HDR; alpha must be reduced to compensate |
| `BlendBetweenSubdivisions` | 3×3 sheets (`fire_burn02`) | frame by frame | Jagged animation |
| `StartLocationPolarRange` / `StartVelocityRadialRange` | radial bursts | `shape: sphere/ring` + `radialSpeed` | Partial (no angle/pitch range) |
| `StartSpinRange` on 3 axes (mesh) | tilted cone | ignored | Fixed orientation |
| Per-emitter draw order | veins (Darken) over flame (Additive) | array order | Works only if the author orders manually |
| Weapon surface texture (2 panners in `EffectTextureA/B`) | golden veins at +9 | outside the `.effect` | It is a **material** effect, not a particle effect |

## 2. Suggested improvements (by priority)

### P1 — New `blendMode` values: `Darken` and `Brighten` (and `Multiply`)
- `ParseBlend` (`EffectLoader.cpp`, ~line 116) only accepts `"Additive"`; any other string becomes Alpha.
- Add: `Brighten` = `(ONE, INV_SRC_COLOR)`, `Darken` = `(ZERO, INV_SRC_COLOR)`, `Multiply` = `(DEST_COLOR, ZERO)`.
- In DX11 this is three more `D3D11_BLEND_DESC`; no shader change (premultiplied sprite `rgb*a`, a = coverage).
- Caution: non-additive blended particles depend on order; see P5.
- Gain: reproduces the black veins of +19 and removes the false "dark alpha" the exporter uses.

### P2 — HDR colour/intensity
- Allow `colorCurve` components > 1 (or an `intensity` field per emitter, an rgb multiplier).
- Today the only way to "shine more" is stacking emitters. PT2 uses `ColorMultiplierRange` 0.5–1 and a per-particle `ColorScale`.
- If the render target is LDR, clamp only at the end of the pixel shader (not in the loader).

### P3 — Billboard aligned/stretched by velocity
- Suggested field: `"billboard": "camera" | "velocity" | "stretch"` (+ `stretch: {factor, min, max}`).
- The `drop_item` cone is a mesh pointing along +X (flow). A `velocity` billboard with a tail sprite gives the same
  result, without camera dependence, and also serves rays/sparks.
- Today the alternative is the `trail`/child pair (as exported now), which works but costs many particles.

### P4 — Mesh emitter (optional, higher cost)
- `"shape": {"type":"mesh","file":"...","scale":[x,y,z],"spin":[...]}`; instances the mesh per particle with the same
  sizeCurve/colorCurve, additive blend, read-only depth.
- Only worth it if there are other mesh effects (cones, rings, blades). Otherwise P3 covers the case.

### P5 — Per-emitter ordering
- Field `"sortLayer": int` (or an explicit order) to guarantee Additive → Darken → Alpha regardless of the order in the JSON.
- In PT2 the Darken layers must come **after** the additive ones to darken the flame.

### P6 — Sprite sheets with blending between frames
- `sequence.blend: true` (interpolates current/next frame by the remainder of `fps`).
- Smooths `fire_burn02` (3×3) and similar without raising `fps`.

### P7 — Polar/radial launch
- `shape.polar: {pitchMin,pitchMax,yawMin,yawMax}` and `velocity.radial: {min,max}` (today only a fixed `radialSpeed` exists).
- Covers the `StartLocationPolarRange`/`StartVelocityRadialRange` of the red sparks at +19.

### P8 — Global per-instance scale
- Runtime API: `Effect::SetScale(float)`, `SetColorScale(rgba)`, `SetAlphaScale(float)`.
- The PT2 viewer tunes the cone's alpha/size (`ConeAlpha=0.2`, `ConeScale=0.6`) by eye; that should be a parameter, not a file.

### P9 — Surface (material) effect separate from particles
- PT2 levels +4..+10 are texture layers with panners (UV scroll) over the weapon, additive and masked by coverage.
- Suggestion: a block `"surface": {"layers":[{"texture","scroll":[u,v],"blend":"Additive","gain"}]}` that the equipment renderer
  applies to the weapon material. Today there is nowhere to express this in an `.effect`.

## 3. What the exporter already does (needs no RuniaTale change)

`drop_item` (the cone) is now exported as a **parent + `trail` child pair**, using only existing features:
- Parent `Mesh1_drop_item_cone`: invisible (alpha 0), flies towards +X (emitter velocity ÷ 50), life 0.5 s, ≤24 particles.
- Child `Mesh1_drop_item_cone_trail` (`child: true`, Additive, texture `particles_soft.png`): grows from ~15% to 100% of the width
  and fades in ~0.4–0.7 s → a cone with its tip in the flow direction and the opening behind.
- User tuning applied: alpha ×0.2 (peak 0.35 by overlap) and size ×0.6 (`FxExport.ConeAlpha/ConeScale`).
- With P3 (`velocity` billboard) the child could be a single stretched particle per cone.

Veins (Darken) stay as dark Alpha (colour ×0.08) until P1 exists.

## 4. How to validate after implementing

1. Re-export: `PT2AssetsViewer.exe --shot x Fx ClawAging19a out.png --export out_dir` (with `PT2_DATA` set, or let the game folder be auto-detected).
2. `python src/PT2Tests/validate_effect.py out_dir` (checks blend, curves, textures, and `trail` → an existing child).
3. Compare with the game's in-game captures of +19 and with the MonoGame viewer (`--aging 19`).
4. Once P1 exists, change the DrawStyle mapping in `FxExport.cs` (5 → `"Darken"`, 6 → `"Brighten"`) and extend the validator.

## 5. Known limits

- The exported `.effect` files have **not yet been loaded in the real RuniaTale**; they only passed the structural validator.
- The cone values (0.2 / 0.6) were tuned visually, not measured in the original game.
- The cubemap (envmap) face order and the surface-layer intensity are also estimates.
