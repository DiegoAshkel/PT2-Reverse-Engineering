# Sugestões para o sistema de efeitos do RuniaTale (a partir dos efeitos de aging do PT2)

Base: exportação `.effect` v2 gerada por `PT2AssetsViewer/FxExport.cs` a partir de `Priston2Effect.p`
(ex.: `ClawAging19a`, `BowAging13a`, `SwordAging4a`), comparada com `libs/render/particles`
(`EffectLoader.cpp`, `Emitter.h`, `Particle.h`) e `content/effects/fireball_trail.effect`.

Nota: o repositório do RuniaTale **não foi alterado**; este documento é apenas uma proposta.
Os assets derivados do Priston continuam sendo risco de terceiros (ver `docs/MATERIAL_DE_TERCEIROS.md`);
o que vale aproveitar são as **capacidades do sistema**, não os arquivos exportados.

## 1. O que o exportador aproxima hoje (perdas)

| Recurso do Unreal 2 (PT2) | Uso nos aging | Aproximação no `.effect` atual | Perda |
|---|---|---|---|
| DrawStyle 5 *Darken* (`ZERO, INVSRCCOLOR`) | veios negros do +19 (`fire_burn02`) | Alpha com cor ×0.08 | Escurece só pelo alfa; não "subtrai" luz da chama de fundo |
| DrawStyle 6 *Brighten* (`ONE, INVSRCCOLOR`) | cone `drop_item` | Additive | Satura mais rápido que o original |
| Emissor de **malha** (`drop_item`, 171 vértices) | cone da chama | pai invisível + filho `trail` com blobs que crescem | Cone vira sequência de círculos, sem forma/UV da malha |
| `ColorMultiplierRange` > 1 | brilho de várias camadas | cor limitada a 1 (validador exige 0..1) | Sem HDR; precisa reduzir alfa para compensar |
| `BlendBetweenSubdivisions` | folhas 3×3 (`fire_burn02`) | frame a frame | Animação serrilhada |
| `StartLocationPolarRange` / `StartVelocityRadialRange` | rajadas radiais | `shape: sphere/ring` + `radialSpeed` | Parcial (sem faixa de ângulo/pitch) |
| `StartSpinRange` em 3 eixos (malha) | cone inclinado | ignorado | Orientação fixa |
| Ordem de desenho por emissor | veios (Darken) sobre chama (Additive) | ordem do array | Funciona só se o autor ordenar manualmente |
| Textura de superfície da arma (2 painners em `EffectTextureA/B`) | veios dourados no +9 | fora do `.effect` | É um efeito de **material**, não de partícula |

## 2. Melhorias sugeridas (por prioridade)

### P1 — Novos `blendMode`: `Darken` e `Brighten` (e `Multiply`)
- `ParseBlend` (`EffectLoader.cpp`, ~linha 116) só aceita `"Additive"`; qualquer outra string vira Alpha.
- Adicionar: `Brighten` = `(ONE, INV_SRC_COLOR)`, `Darken` = `(ZERO, INV_SRC_COLOR)`, `Multiply` = `(DEST_COLOR, ZERO)`.
- Em DX11 são três `D3D11_BLEND_DESC` a mais; sem mudança nos shaders (sprite pré-multiplicado `rgb*a`, a = cobertura).
- Cuidado: partículas com blend não aditivo dependem de ordem; ver P5.
- Ganho: reproduz os veios negros do +19 e remove o "alfa escuro" falso que o exportador usa.

### P2 — Cor/intensidade HDR
- Permitir `colorCurve` com componentes > 1 (ou um campo `intensity` por emissor, multiplicador do rgb).
- Hoje a única forma de "brilhar mais" é empilhar emissores. O PT2 usa `ColorMultiplierRange` 0.5–1 e `ColorScale` por partícula.
- Se o alvo de render for LDR, clampar só ao final do pixel shader (não no loader).

### P3 — Billboard alinhado/esticado pela velocidade
- Campo sugerido: `"billboard": "camera" | "velocity" | "stretch"` (+ `stretch: {factor, min, max}`).
- O cone do `drop_item` é uma malha apontada para +X (fluxo). Um billboard `velocity` com sprite de cauda dá o mesmo
  resultado, sem câmera dependente, e serve também para raios/faíscas.
- Hoje a alternativa é o par `trail`/filho (como exportado agora), que funciona mas custa muitas partículas.

### P4 — Emissor de malha (opcional, maior custo)
- `"shape": {"type":"mesh","file":"...","scale":[x,y,z],"spin":[...]}`; instancia a malha por partícula com o mesmo
  sizeCurve/colorCurve, blend aditivo, depth read-only.
- Só vale se houver outros efeitos com malha (cones, anéis, lâminas). Se não, P3 cobre o caso.

### P5 — Ordenação por emissor
- Campo `"sortLayer": int` (ou ordem explícita) para garantir Additive → Darken → Alpha independente da ordem no JSON.
- No PT2 as camadas Darken precisam vir **depois** das aditivas para escurecer a chama.

### P6 — Sprite sheets com mistura entre quadros
- `sequence.blend: true` (interpola quadro atual/próximo pelo resto do `fps`).
- Suaviza `fire_burn02` (3×3) e similares sem aumentar `fps`.

### P7 — Lançamento polar/radial
- `shape.polar: {pitchMin,pitchMax,yawMin,yawMax}` e `velocity.radial: {min,max}` (hoje só existe `radialSpeed` fixo).
- Cobre os `StartLocationPolarRange`/`StartVelocityRadialRange` das faíscas vermelhas do +19.

### P8 — Escala global por instância
- API em tempo de execução: `Effect::SetScale(float)`, `SetColorScale(rgba)`, `SetAlphaScale(float)`.
- O viewer do PT2 ajusta alfa/tamanho do cone (`ConeAlpha=0.2`, `ConeScale=0.6`) por ajuste visual; isso deveria ser parâmetro, não arquivo.

### P9 — Efeito de superfície (material) separado de partículas
- Os níveis +4..+10 do PT2 são camadas de textura com painners (UV scroll) sobre a arma, aditivas e mascaradas por cobertura.
- Sugestão: bloco `"surface": {"layers":[{"texture","scroll":[u,v],"blend":"Additive","gain"}]}` que o renderer de equipamentos
  aplica ao material da arma. Hoje não há onde expressar isso num `.effect`.

## 3. O que já foi feito no exportador (não exige mudança no RuniaTale)

O `drop_item` (cone) agora é exportado como **par pai + `trail` filho**, usando só recursos existentes:
- Pai `Mesh1_drop_item_cone`: invisível (alfa 0), voa para +X (velocidade do emissor ÷ 50), vida 0.5 s, ≤24 partículas.
- Filho `Mesh1_drop_item_cone_trail` (`child: true`, Additive, textura `particles_soft.png`): cresce de ~15% a 100% da largura
  e some em ~0,4–0,7 s → cone com a ponta no sentido do fluxo e abertura para trás.
- Ajuste do usuário aplicado: alfa ×0.2 (pico 0.35 por sobreposição) e tamanho ×0.6 (`FxExport.ConeAlpha/ConeScale`).
- Com P3 (billboard `velocity`) o filho poderia ser uma única partícula esticada por cone.

Veios (Darken) continuam como Alpha escuro (cor ×0.08) até P1 existir.

## 4. Como validar após implementar

1. Reexportar: `PT2AssetsViewer.exe --shot x Fx ClawAging19a out.png --export out_dir` (com `PT2_DATA` definido).
2. `python src/PT2Tests/validate_effect.py out_dir` (checa blend, curvas, texturas, e `trail` → filho existente).
3. Comparar com as capturas `D:\Games\PT2\ScreenShots\Shot00060/66` (+19) e com o viewer MonoGame (`--aging 19`).
4. Quando P1 existir, trocar em `FxExport.cs` o mapeamento DrawStyle 5 → `"Darken"` e 6 → `"Brighten"` e ampliar o validador.

## 5. Limites conhecidos

- Os `.effect` exportados **ainda não foram carregados no RuniaTale real**; só passaram no validador estrutural.
- Valores do cone (0.2 / 0.6) foram ajustados visualmente, não medidos no jogo original.
- A ordem das faces do cubemap (envmap) e a intensidade da camada de superfície também são estimativas.
