*[English](README.md) · Português (pt-BR)*

# PT2 Assets Viewer

Visualizador/exportador WPF (.NET 8, sem dependências externas) sobre as classes do `PT2PackageHarness`.

```powershell
dotnet run --project PT2AssetsViewer            # abre com D:\Games\PT2\Data se existir; "Pasta Data…" troca
```

## Funções (v0.2)
- **Árvore de assets**: pasta → pacote (`.ptt .pts .ptk .ptm .pta`) → classe → asset. Pacotes são carregados sob demanda (assíncrono, cache de 12). O campo *Filtro* filtra pacotes por nome e assets dos pacotes já carregados.
- **Texturas**: mips, zoom, alpha on/off sobre xadrez.
- **StaticMesh**: 3D com materiais/texturas resolvidos (MaterialResolver); órbita (esq.), pan (dir./meio), zoom (roda), duplo clique enquadra.
- **SkeletalMesh**: skinning por CPU com a animação do pacote (`psa_<mesh>` ou melhor cobertura de ossos), escolha de conjunto/sequência, play/pause, slider de tempo, velocidade 0.25–2x, overlay de ossos.
- **MeshAnimation**: tabela de sequências (frames, taxa, duração, notifies, grupos); ao selecionar uma linha, pré-visualiza em um mesh compatível do mesmo pacote.
- **Mapas (`.ptm`)**: selecione o pacote do mapa → painel "Carregar cena 3D" com camadas: Terreno (heightmap + camadas baked), Atores StaticMesh (limite configurável, opção de colisão), Árvores `.spt` (via PT2TreeGen x86), Brushes CSG, Skybox (BSP), AntiPortais; alternância de texturas; navegação por voo (WASD/QE, Shift = rápido) além da órbita; botão *Exportar cena…* copia OBJ/MTL/texturas do cache. Usa `SceneExporter/BrushExporter/AntiPortalExporter` em cache (`%TEMP%\PT2AssetsViewer\cache\maps\<mapa>`) e um leitor OBJ (`ObjLoader`). Enquadramento ignora atores distantes (1%–99%). Verificado: 2115 (~475 mil triângulos, 220 materiais) e 1913 (~307 mil, 159 materiais).
- **Montar personagem** (botão no topo): escolha a raça (MFD MMD MMK SFP SFR SMP SMR TFH TMF), o *Set* (aplica tronco/pernas/botas/luvas/elmo do mesmo número) e ajuste cada slot, rosto e cabelo; até duas armas/escudos de qualquer pacote (Arco, Dardo, Lança, Espada, Espada 2 mãos, Martelo, Adaga, Garras, Cajado, Varinha, Escudo) com osso de encaixe (SwordR/SwordL/RHand/LHand). As peças são fundidas em um único mesh com o esqueleto da raça; armas são coladas rigidamente ao osso (vértices × pose de bind do osso, peso 100%), então acompanham as animações. Slots de material vazios recebem a skin do corpo (`utx_<raça>/<raça>body_colorA`). A sequência sugerida segue a classe da arma (Arco→readyH, Dardo→readyK, Lança→readyJ — as duas últimas inferidas, ver FINDINGS §18.16); qualquer sequência da raça pode ser escolhida em *Anim*. *Exportar personagem (glTF)* grava o conjunto com esqueleto, texturas e todas as animações.
- **Sound**: reprodução (WAV) e info.
- **Outras classes**: hexdump dos primeiros bytes.
- **Exportar asset**: Texture → PNG+DDS; StaticMesh → OBJ/MTL+PNG; SkeletalMesh → glTF 2.0 (esqueleto, pesos, animações, texturas, alpha; usa a animação selecionada); Sound → WAV.
- **Exportar pacote**: todos os Texture/StaticMesh/SkeletalMesh/Sound em subpastas por classe, com progresso, cancelamento e `export_log.txt`.

## Verificação sem interface
`PT2AssetsViewer.exe --shot <pacote> <Classe> <Asset> <out.png> [sequência segundos] [--out <pasta>]` renderiza a visualização em PNG (+ `.txt` com info) e opcionalmente exporta o asset; usado para validar o app visualmente.

## Convenções
Espaço do viewer = glTF (x, z, y de UE; winding invertido). Pose: conj. dos quaternions de ossos não-raiz, mundo = pai·local, tempo das chaves em frames/taxa, translação do root ignorada (idênticos a `GltfSkinExporter`). Texturas de preview ficam em `%TEMP%\PT2AssetsViewer\cache`.

## Limitações / próximos passos
- Mapas: árvores dependem do runtime x86 do .NET e do PT2TreeGen compilado; brushes CSG mostram também os volumes subtrativos (cubo do nível), por isso vêm desligados; geração leva ~10–25 s e a renderização WPF de ~500 mil triângulos é lenta.
- Materiais: diffuse + alpha (BLEND é aproximado; WPF não ordena transparência); sem specular/normal/combiners.
- Sem LOD, sem validação de compatibilidade equipamento×raça/classe (qualquer combinação é permitida), tabela item→arma/classe ainda inferida, sem notifies/sons sincronizados.
- Sem wireframe (WPF não suporta); ossos são desenhados como fitas.
- Animação de mesh sem esqueleto compatível no mesmo pacote (ex.: `npc_2315 psa_SMP`) não é pré-visualizada.

Máscara de alpha (AlphaRef/bMasked) é aplicada no bitmap (WPF não tem alpha test); BLEND usa o alpha da textura.

- **Aging (v0.3):** seletor "Aging" (+4…+19) no personagem; partículas dos emissores de `Priston2Effect.p` no osso `Aging` das armas (sprites; MeshEmitter ainda não). Garras: par (SwordR+SwordL), animação classe E.
- **Efeitos de partículas (v0.4):** botão "Efeitos de partículas…" (lista de `Priston2Effect.p`, prévia sem personagem, exportação `particles_<efeito>.effect` + `particles_tex/` no formato do RuniaTale). Níveis 16–19 do aging incluem o MeshEmitter do jato de fogo. Veja FINDINGS §20.6.

- **Superfície animada (v0.5):** aging +4…+10 aplica as veias brilhantes (EffectTextureA, 2 TexPanner multiplicados) sobre os materiais das armas, junto com as partículas.
