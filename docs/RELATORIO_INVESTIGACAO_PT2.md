# PristonTale II — relatório de engenharia reversa

**Checkpoint:** 2026-12-11  
**Escopo:** cadeia de inicialização, `FFileManager`/`FArchive`, leitores de pacotes e descriptografia de assets.  
**Objetivo:** identificar a rotina real usada pelo cliente para abrir e carregar os arquivos distribuídos (`.ptt`, `.ptk`, `.ptm`, `.pta`, `.pts`, `.spt` e demais recursos), para então implementar um leitor/extrator independente.

## 1. Premissas e evidência operacional

O usuário confirmou que os arquivos fornecidos correspondem ao conjunto distribuído aos jogadores e que a instalação inicia normalmente pelo launcher, carrega os módulos e apresenta o jogo. A captura incluída em `data.zip` mostra a janela **PristonTale II Enigma**, a tela de carregamento **Garden of Freedom** e a barra de progresso.

A captura comprova a execução da tela de loading; isoladamente, não demonstra quais arquivos individuais já foram lidos nem que todos os assets foram carregados. A informação de que o jogo inicia e carrega os assets normalmente é também uma observação operacional do usuário e deve ser usada como premissa de trabalho.

O usuário também informou que a sequência normal é abrir `PT2Start.exe`, que então inicia `PT2.exe`, e que `PT2.exe` não inicia normalmente quando executado diretamente.

## 2. Arquivos de entrada preservados

Todos os seis ZIPs recebidos nesta investigação foram copiados sem alteração para a Biblioteca do ChatGPT, em `/PT2-Reverse-Engineering/`:

| Arquivo | Tamanho | Conteúdo/uso |
|---|---:|---|
| `pt2-bin.zip` | 29,447,285 bytes | Distribuição Bin principal; 79 entradas ZIP, incluindo executáveis, DLLs, módulos `.p`, configurações e bibliotecas de runtime. |
| `data.zip` | 24,630,011 bytes | Pacote com `Enigma_Loading.ptt`, `EffectAnim.ptt` e captura da tela de loading. |
| `Data(1).zip` | 4,187,136 bytes | Amostras: `EffectAnim.ptk`, `2215.ptm`, `Ric2.pta`, `myLevel.pts`, `TX2215_W.ptt`, `Tree04_RT.spt`. |
| `additional files.zip` | 15,960,617 bytes | 170 entradas; tabelas de idioma, arquivos auxiliares, componentes XTrap e outros recursos de distribuição. |
| `pt2-analysis-checkpoint.zip` | 12,014 bytes | Primeiro checkpoint de análise e scripts/disassemblies. |
| `pt2-analysis-checkpoint-2.zip` | 13,578 bytes | Segundo checkpoint, incluindo transcrição da cifra PTX em Python/C#. |

Os ZIPs de dados e binários foram testados com `zipfile.testzip()` e não apresentaram erro de CRC. Hashes SHA-256 calculados nos arquivos disponíveis localmente:

| Arquivo | SHA-256 |
|---|---|
| `pt2-bin.zip` | `9976adb7cf6f7ca3a7bf5e47cb0255a1d85f378717d032d7ff9206dae183c19d` |
| `data.zip` | `3a8393cd4f867d895b153f4beab269a97d47878c8111c1af31a8a4c40ce20ce6` |
| `Data(1).zip` | `93e8b33f52ee0ad85e32d98cfb01bb80f274fd5a28649b4b96878f6485b98432` |
| `additional files.zip` | `b6b0ec37fd446167a3bf1cdb313868bf87138110681db30c66dea2e957bce86d` |

Os ZIPs de checkpoint foram preservados a partir dos uploads originais; seus hashes ainda não foram calculados nesta sessão.

## 3. Amostras de formatos

| Arquivo | Tamanho aproximado | Formato |
|---|---:|---|
| `Enigma_Loading.ptt` | 45,864,291 bytes | `.ptt` |
| `EffectAnim.ptt` | 365,759 bytes | `.ptt` |
| `TX2215_W.ptt` | 69,837 bytes | `.ptt` |
| `EffectAnim.ptk` | 333,610 bytes | `.ptk` |
| `2215.ptm` | 3,937,003 bytes | `.ptm` |
| `Ric2.pta` | 214,077 bytes | `.pta` |
| `myLevel.pts` | 1,942 bytes | `.pts` |
| `Tree04_RT.spt` | 5,156 bytes | `.spt` |

Os arquivos `.ptt`, `.ptk`, `.ptm`, `.pta` e `.pts` examinados compartilham o prefixo de 12 bytes:

```text
A3 E2 8A 80 33 60 7B E9 2E 81 24 2A
```

Também foi observada a sequência ASCII `eofq` no offset 52. A função semântica desses bytes ainda não foi demonstrada. `Tree04_RT.spt` é estruturalmente diferente: contém o identificador `__IdvSpt_02_` e referências a texturas como DDS, sendo uma trilha de parser separada.

## 4. Cifras identificadas em Core.dll

`Core.dll` exporta overloads de `FEncrypt::EncryptPTX` e `FEncrypt::DecryptPTX`.

Com base no disassembly das rotinas exportadas:

- `DecryptPTX(BYTE*, int)` aplica XOR com tabela de período 35.
- `DecryptPTX(BYTE*, int, int)` transforma cada byte por subtração de `(offset+i) mod 34`, seguida de XOR com `key[(offset+i) mod 97]`.
- A tabela de 97 entradas está associada ao global `GPTXCipher`, no RVA `0xB0198` de `Core.dll` (ImageBase `0x10100000`).
- As implementações Python e C# do checkpoint reproduzem a primitiva e passam testes de ida/volta em dados sintéticos.

**Limite importante:** isso confirma as primitivas criptográficas PTX, não que o leitor de pacotes use essas overloads. A tentativa anterior de localizar BMPs válidos testando offsets na família PTX não produziu nenhum BMP estruturalmente válido em `TX2215_W.ptt` ou no trecho testado de `EffectAnim.ptk`.

### Segunda família `FEncrypt::Decrypt`

Em análise posterior foi encontrada uma família distinta `FEncrypt::Decrypt` (sem o sufixo `PTX`), com tabela/chave em `0x101AFD98`. A aplicação da variante de três argumentos ao início de `TX2215_W.ptt` produziu o cabeçalho little-endian `C1 83 2A 9E 80 00 1D 00 01 00 00 00`, cujo primeiro DWORD é `0x9E2A83C1`.

O mesmo magic foi observado em outras seis amostras depois da transformação. Isso é evidência forte de que essa segunda família participa da decodificação do contêiner, mas ainda não identifica a chamada real no caminho do leitor, o offset utilizado, nem se a transformação é aplicada ao arquivo inteiro ou por blocos.

Os campos iniciais interpretados como versão 128, licensee 29 e contagens de nomes/exports são coerentes entre as amostras. As contagens vêm do cabeçalho e ainda não equivalem à validação integral das tabelas e dos objetos exportados.

## 5. Arquitetura de leitura de pacotes já localizada

### Core.dll

- ImageBase: `0x10100000`.
- `appInit` exportado em VA `0x1013E840` recebe, entre outros parâmetros, `FFileManager*`.
- `appInit` registra o ponteiro recebido no global `GFileManager`; não instancia o objeto.
- `GFileManager` foi localizado no global de Core em RVA `0x327C84` (VA `0x101327C84`).
- `FFileManager::CreatePristonFileReader` exportado em VA `0x10101BB0` é um thunk virtual que carrega o endereço da vtable e despacha pelo slot `+0x04`.
- A implementação-base de `FArchive::Serialize` é um stub; a leitura real deve ocorrer na implementação concreta de `FArchive` retornada pelo reader.
- `LoadPackage` exportado em VA `0x10151E00` segue a cadeia de abertura do arquivo e chega ao parse do summary em `0x10134380`.
- O código em `0x10134380` lê quatro bytes pelo `FArchive` e compara com `0x9E2A83C1`.
- A chamada em `0x1011B920` despacha `Serialize` virtualmente pela vtable do archive.

A cadeia de abertura observada em Core passa por rotinas em `0x10151520`, `0x1013DFE0`, `0x1013D9B0` e `0x1013DA73`, sendo esta última o despacho virtual para `GFileManager->CreatePristonFileReader`. Os nomes intermediários são rótulos de trabalho, não símbolos confirmados.

**Conclusão confirmada:** Core recebe o `FFileManager` de fora e usa sua interface virtual. A classe derivada e o local de instanciação ainda não foram identificados.

### Engine.dll

- ImageBase: `0x10300000`.
- Importa de Core `CreatePristonFileReader`, `CreatePristonFileWriter` e outras APIs de `FFileManager`.
- Os endereços `0x10627050`, `0x10627054` e `0x10627058` identificados em uma análise anterior são slots de IAT/dados, não endereços de implementação do reader.
- Importa `IFC23.dll` e `SpeedTreeRT.dll`.
- Contém referência de caminho-fonte `Core\\Inc\\FFileManagerArc.h`.
- Exporta `UCacheManager::CreateFileManager`, associado a `FCacheFileManager`. Não há evidência suficiente de que `FCacheFileManager` seja o `GFileManager` global.

Uma análise anterior atribuiu ao Engine um construtor em `0x10413060`, vtables em `0x1065D800` e `0x1065D8A8`, e uma chamada em `0x10414181` para um wrapper de archive. Esses endereços ainda precisam ser revalidados diretamente contra o disassembly completo e os bytes da versão exata do binário antes de serem usados como evidência conclusiva. Não os confundir com a instanciação do `FFileManager` global.

### PT2.exe e PT2Start.exe

- `PT2.exe` tem ImageBase `0x00400000` e entrypoint RVA `0x50B000` (VA `0x90B000`). O entrypoint é um stub de proteção/relocação, não o início direto do código normal do engine.
- O stub usa `VirtualProtect` e termina transferindo o controle para uma região calculada a partir de `0x35B058` e do delta de relocação. É necessário reconstruir a região pós-proteção para rastrear a inicialização.
- A tabela de imports visível de `PT2.exe` é pequena e não contém `appInit`; o executável pode resolver símbolos dinamicamente ou transferir a inicialização para outro módulo.
- `PT2Start.exe` e `PT2Start.dll` tinham SHA-256 idêntico (`bcfe565220f8c38c9e1f4b0e59b615985a84bc686e440a5ddf34c38c5bd8ee5c`) e tamanho de 5,551,704 bytes na análise anterior.
- `PT2Start.exe` importa `CreateProcessA`, `ShellExecuteA/W`, `LoadLibraryA/W`, `GetProcAddress` e APIs relacionadas.
- O launcher contém a string `Bin\\PT2.exe`, mas a referência encontrada em `0x413B7E` está associada à configuração da camada `~ RUNASADMIN` na chave `AppCompatFlags\\Layers`; não prova criação do processo.
- Uma chamada a `CreateProcessA` em `0x401B60` usa `bin\\Settings.p` como `lpApplicationName`, não `PT2.exe`. A função também é referenciada por um callback de UI. Outro call site aparece em `0x412E7B` e requer análise de contexto.
- `ShellExecuteA` em `0x401A92` abre uma URL; outras chamadas de `ShellExecuteA/W` ainda precisam ser classificadas.

### settings.p e registro

O launcher executa `bin\\Settings.p` em pelo menos um fluxo de `CreateProcessA`. A análise de imports/strings do `settings.p` encontrou APIs de registro (`RegOpenKeyExA`, `RegQueryValueExA`, `RegCreateKeyExA`, `RegSetValueExA`, `RegCloseKey`) e referências a `Directory`, `Resolution` e `PickUpPetSound`.

O `.reg` fornecido pelo usuário define:

```reg
[HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432Node\\Yedang Online\\PristonTale2]
"Resolution"="1600x900"
"Version"="4.1.7"
"PrepatchVersion"="4.1.4"
"PrepatchSrcVer"="4.1.4"
"PrepatchDir"="D:\\Games\\PT2\\PrepatchDir"
"Directory"="D:\\Games\\PT2"
"Download"="Direct"
"PickUpPetSound"="Inactive"
```

Como o executável é de 32 bits, o caminho lógico `SOFTWARE\\Yedang Online\\PristonTale2` pode ser redirecionado pelo Windows para `WOW6432Node`. A presença desses valores ajuda a localizar o código de configuração/launcher, mas não demonstra por si só a criação do `FFileManager`.

### Playgame.DLL

- Importa `RegOpenKeyW` e contém a string `Resolution`.
- Exporta `AEnigmaGame::execStartPristonTale2` na RVA `0xF5EA0`.
- O módulo está protegido pelo Themida; disassembly estático convencional dessa região não é confiável até reconstruir/desproteger o código em memória.
- Ainda não há evidência de que esse método seja responsável por instanciar o `FFileManager`.

## 6. Estado atual: fatos, hipóteses e lacunas

### Fatos confirmados

1. O cliente distribuído contém `PT2Start.exe`, `PT2.exe`, `Core.dll`, `Engine.dll`, `Playgame.DLL`, `Playdata.dll`, `Window.dll`, `settings.p`, bibliotecas gráficas/áudio, arquivos `.p` e arquivos de configuração.
2. O usuário executa o jogo pelo launcher; o jogo chega à tela de carregamento e funciona normalmente no ambiente de origem.
3. `Core.dll::appInit` recebe `FFileManager*` já criado e o registra como `GFileManager`.
4. `FFileManager::CreatePristonFileReader` é despacho virtual; o `FArchive` concreto executa a leitura real.
5. `LoadPackage` valida o magic `0x9E2A83C1` do package summary.
6. Há primitivas de cifra PTX e uma segunda família `FEncrypt::Decrypt`; o vínculo entre cada primitiva e o leitor real ainda não está fechado.

### Hipóteses que não devem ser tratadas como fatos

- Que `Engine.dll` cria a instância global de `FFileManager`.
- Que `FFileManagerArc.h` corresponde diretamente à classe concreta usada pelo cliente.
- Que o wrapper de archive identificado preliminarmente em Engine é o `GFileManager`.
- Que a descriptografia observada do header é feita em uma única passada sobre o arquivo inteiro.
- Que o launcher chama `PT2.exe` por um dos call sites `CreateProcessA` já identificados.

### Lacunas prioritárias

1. Localizar o fluxo de criação do processo `PT2.exe` no launcher.
2. Reconstruir o entrypoint pós-proteção de `PT2.exe`.
3. Localizar quem chama `Core.dll::appInit` e qual argumento concreto fornece como `FFileManager*`.
4. Identificar a classe derivada por RTTI/vtable ou captura dinâmica e seus slots virtuais.
5. Seguir `CreatePristonFileReader` até a implementação concreta de `FArchive::Serialize`.
6. Encontrar a chamada real a `FEncrypt::Decrypt` e registrar overload, tamanho, offset/seed e granularidade.
7. Validar a leitura completa do package summary, name table, import table, export table e payload antes de implementar o extrator.

## 7. Próxima sequência de análise

### A. Cadeia de inicialização

1. Inspecionar os call sites `ShellExecuteW` do launcher (`0x412EC9`, `0x4254D0`, `0x425573`) e `ShellExecuteA` (`0x401B4F`, `0x415D24`, `0x44B6A8`, `0x4CB342`) com seus argumentos e strings.
2. Inspecionar `CreateProcessA` em `0x412E7B` e identificar se é auxiliar ou jogo principal.
3. Procurar construção dinâmica do caminho/comando `PT2.exe`, incluindo `GetProcAddress`, `LoadLibrary`, buffers de caminho e argumentos de `ShellExecute`.
4. Desempacotar/reconstruir o entrypoint real de `PT2.exe`, identificar imports dinâmicos e chamadas de inicialização.
5. Encontrar a chamada a `appInit` e registrar a origem de cada argumento, principalmente `FFileManager*`.

### B. Implementação do leitor

1. A partir de `GFileManager`, localizar a vtable concreta e comparar slots com a vtable-base.
2. Seguir o slot de `CreatePristonFileReader` e os construtores de `FArchive`.
3. Instrumentar ou emular o caminho do leitor para capturar buffer, tamanho, offset e transformação de bytes.
4. Validar o summary e todas as tabelas com limites e invariantes antes de extrair payloads.

### C. Resultado esperado

Uma especificação independente e testável dos formatos, com:

- cabeçalho e campos tipados;
- transformações criptográficas exatas e parâmetros;
- organização de tabelas e exports;
- compressão e limites de payload;
- identificação de tipos de objetos e recursos;
- parser separado para `.spt`;
- testes de regressão usando as amostras preservadas.

## 8. Regra de qualidade

Não declarar extração bem-sucedida por encontrar magic, `BM`, `DDS`, zlib ou strings isoladas. Cada resultado precisa passar validação estrutural do formato e, quando for recurso gráfico, ser aberto/decodificado com dimensões, formato de pixel e transparência coerentes. Distinguir sempre observação, inferência e hipótese.


## 9. Atualização 2026-12-12 — estado após o §18 do FINDINGS

As lacunas das seções 6–7 (decifragem, leitor de pacotes) estão **resolvidas**: ver `FINDINGS_2026-12-12.md` (detalhe técnico, seções 1–18.16d) e `src/PT2PackageHarness/README.md` (comandos). Resumo do que existe hoje:

| Formato | Estado |
|---|---|
| `.ptt` texturas | 15.084 texturas, 0 falhas (DXT1/3/5, RGBA8, G16, P8) |
| `.pts` StaticMesh | geometria + materiais/texturas → OBJ/MTL |
| `.ptm` mapas | atores, terreno, brushes, BSP (skybox), AntiPortal, árvores (`.spt` via PT2TreeGen x86) |
| `.pta` sons | WAV por pacote |
| `.ptk` SkeletalMesh | **93 pacotes, 4162 meshes, 0 falhas**; esqueleto, pesos, animações, texturas, alpha → glTF 2.0 |

Principais achados do §18 (resumo):
- Meshes "de variante" (sem lazies de geometria) têm layout inline: wedges de tamanho variável com pesos nos flags e tabela de seções 9×u16 (material por face).
- `ReadMaterials`: o array real está no offset fixo `s+0x33`; a regra anterior pegava candidatos falsos.
- Alpha: `FinalBlend` (AlphaTest/AlphaRef/TwoSided) tem prioridade; depois flags da textura (`bAlphaTexture` → BLEND, `bMasked` → MASK); alpha de Shader é máscara de specular, não opacidade.
- Personagens: partes `Dro1xx` (tronco), `Dro2xx`/`Dar` (pernas), `Dbo` (botas), `Dgl` (luvas), `Dhe` (cabeça/elmo) compartilham o esqueleto da raça (MFD 78 ossos, TFH 75). Armas têm raiz `SwordR`; o arco se prende ao osso `SwordL`.
- Classes de animação (letra na arma): H = arco, I = arqueiro/arco, **J = melee (postura baixa), K = dardo**, A/B/L melee, C/E/N garras/feras, F/G mago/sacerdote (MFD/MMD/SFP/SMP).
- `exported/data_tables/animations_catalog.csv`: 16.409 sequências com classe, frames, duração, notifies, modelos que as usam. 22 linhas sem modelo (`Mon_Sabrilla_ASK_Anims`: o mesh não existe neste cliente).

Limitações conhecidas: 58 meshes com slot de material realmente vazio (84 slots); não há tabela externa arma→classe de animação; a ligação mesh↔MeshAnimation é inferida por nome/esqueleto (a referência direta no mesh não foi decodificada).

### Passos restantes para um exportador completo
1. **Referência mesh→MeshAnimation**: decodificar o campo real no SkeletalMesh (hoje inferido por nome/esqueleto).
2. **Notifies**: resolver os `X_Notify` do `PT2Anim.p` (som/efeito por frame) e exportá-los junto da animação (extras do glTF ou JSON).
3. **LODs e múltiplas UV/vertex color** dos SkeletalMesh (hoje só LOD0).
4. **Efeitos**: ParticleEmitters/`.p` de efeitos, `EffectAnim.ptk`, sprites.
5. **Mapas**: iluminação/lightmaps, água, colisão, atores restantes (Emitter, Zone, Fog), exportar o mapa em glTF único com instâncias.
6. **Texturas**: validar visualmente DXT3 e G16; mipmaps/cubemaps; materiais Combiner/Shader complexos como grafo completo (hoje resolvido para diffuse+alpha).
7. **Áudio**: mapear Sound → eventos (notifies) e formatos além de WAV, se existirem; músicas.
8. **Equipamento**: tabela item→meshes/armas (provavelmente em `.p`/ini ou `PT2.int`), montagem automática de personagem por raça/set e classes de animação por arma.
9. **58 slots vazios** e materiais engine-injected (skin do corpo no slot 0 de MFDGeDro115_A).
10. **Testes de regressão** automatizados (golden files) e documentação de formatos consolidada em um único spec.
11. **Ferramenta de visualização** (PT2 Assets Viewer): ver `PT2AssetsViewer/`.
