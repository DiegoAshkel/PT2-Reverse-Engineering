# PT2 — análise estática adicional e preparação para dump de runtime

**Data:** 2026-12-11  
**Base:** arquivos originais preservados em `/PT2-Reverse-Engineering/`; binários extraídos de `pt2-bin.zip`.  
**Objetivo:** avançar na localização da implementação concreta de `FFileManager` sem depender de novo upload do usuário.

## 1. Configuração do engine confirmada

`PT2.ini` configura uma arquitetura Unreal/Priston2 com:

- `GameEngine=Engine.GameEngine`
- `EngineHook=PlayGame.PristonHook`
- `LoadingClass=Priston2.PT2Loading`
- `Input=PlayGame.PristonInput`
- `RenderDevice=D3D9Drv.D3D9RenderDevice`
- `AudioDevice=ALAudio.ALAudioSubsystem`

Em `[Core.System]`, define os caminhos de pacotes:

```ini
Paths=../System/*.u
Paths=../Maps/*.ptm
Paths=../Textures/*.utx
Paths=../Sounds/*.uax
Paths=../Music/*.umx
Paths=../StaticMeshes/*.usx
Paths=../Animations/*.ukx
```

`PT2.ini` também define `Map=Entry.ptm`. `Default.ini` tem caminhos semelhantes, mas usa `*.ut2` para mapas e `*.utx` para texturas. A configuração de execução distribuída relevante é `PT2.ini`.

**Implicação:** o `FFileManager` concreto precisa suportar a infraestrutura geral de arquivos/pacotes do engine e os tipos específicos usados pelo cliente. A existência de `.ptt`/`.ptk` não implica que o gerenciador seja exclusivamente um leitor de texturas.

## 2. Endereço correto do global GFileManager

A tabela de exports de `Core.dll` foi parseada diretamente:

- ImageBase: `0x10100000`
- `?GFileManager@@3PAVFFileManager@@A`: RVA `0x0AD6C4`, VA `0x101AD6C4`
- `appInit`: RVA `0x03E840`, VA `0x1013E840`
- vtable-base `FFileManager`: RVA `0x070260`, VA `0x10170260`

Correção do relatório anterior: o global **não** está em RVA `0x327C84`. Esse endereço (`0x10627C84`) é o IAT slot de `GFileManager` em `Engine.dll`, não o global dentro de `Core.dll`.

## 3. appInit usa slots virtuais além de registrar o ponteiro

No início de `Core.dll::appInit`:

```asm
1013E85E: mov eax, [ebp+0x20]  ; argumento FFileManager*
1013E86C: mov [0x101AD6C4], eax ; GFileManager = argumento
```

Em seguida, a função executa chamadas virtuais no objeto:

```asm
1013E965: mov ecx, [0x101AD6C4]
1013E96B: mov edx, [ecx]
1013E96D: push ebx
1013E96E: call [edx]           ; vtable slot 0

1013E975: mov ecx, [0x101AD6C4]
1013E97B: mov edx, [ecx]
1013E97D: push eax
1013E97E: call [edx+0x3C]      ; vtable slot 15

1013EA30: mov ecx, [0x101AD6C4]
1013EA36: mov edx, [ecx]
1013EA3B: push 0
1013EA3C: push 0
1013EA3D: push buffer
1013EA44: call [edx+0x18]      ; vtable slot 6
```

Na vtable-base de Core, slot 0 aponta para `FFileManager::Init`; slots 6 e 15 apontam para `purecall`. Portanto, a classe concreta precisa fornecer implementações válidas para esses slots também. Isso é um fingerprint muito mais específico para procurar na imagem pós-proteção do que apenas procurar o endereço da vtable-base.

## 4. Vtable-base completa (24 DWORDs)

`Core.dll` VA `0x10170260`:

| Slot | Offset | Alvo base | Observação |
|---:|---:|---:|---|
| 0 | `+0x00` | `0x10101BA0` | `FFileManager::Init` |
| 1 | `+0x04` | `0x10162166` | purecall |
| 2 | `+0x08` | `0x10162166` | purecall |
| 3 | `+0x0C` | `0x10101BB0` | thunk `CreatePristonFileReader` |
| 4 | `+0x10` | `0x10101BC0` | thunk `CreatePristonFileWriter` |
| 5 | `+0x14` | `0x10162166` | purecall |
| 6 | `+0x18` | `0x10162166` | purecall; chamado por appInit |
| 7–14 | `+0x1C`–`+0x38` | `0x10162166` | purecall |
| 15 | `+0x3C` | `0x10162166` | purecall; chamado por appInit |
| 16 | `+0x40` | `0x10162166` | purecall |
| 17 | `+0x44` | `0x101016C0` | `ExpandPath` |
| 18 | `+0x48` | `0x10162166` | purecall |
| 19 | `+0x4C` | `0x10101BD0` | `CalcHomeDir` |
| 20 | `+0x50` | `0x10101BE0` | `GetDriveLetters` |
| 21 | `+0x54` | `0x10101BF0` | `IsCaseSensitive` |
| 22 | `+0x58` | `0x10101C00` | `GetFileLastModTime` |

A tabela mostra que os wrappers públicos de reader/writer fazem dispatch para slots 1 e 2 do objeto, respectivamente. O número do slot de interface e o nome da função exportada não devem ser confundidos.

## 5. Referências estáticas à vtable-base e construtores

Foi feita busca binária por DWORDs little-endian correspondentes a:

- vtable-base `0x10170260`
- construtor `0x10101C10`
- copy-constructor `0x10101C20`
- wrapper `CreatePristonFileReader` `0x10101BB0`
- `appInit` `0x1013E840`

Nos arquivos examinados, referências à vtable-base e aos construtores apareceram apenas dentro de `Core.dll` (incluindo as próprias definições). Não foram encontradas referências diretas nos outros módulos distribuídos examinados.

**Limite:** a ausência de referências absolutas não exclui construção manual de vtable, resolução dinâmica, relocação, código protegido, ou classe criada em memória. A hipótese principal continua sendo código pós-proteção de `PT2.exe` ou módulo carregado dinamicamente.

## 6. Engine.dll e o adaptador de arquivo

`Engine.dll` importa o global `GFileManager` por seu IAT em VA `0x10627C84` e contém numerosas referências a esse IAT. As funções importadas `CreatePristonFileReader`/`Writer` aparecem também como thunks de exportação do Engine, não como implementação concreta local.

A referência `..\\..\\Core\\Inc\\FFileManagerArc.h` existe em strings de `Engine.dll`.

Foi revalidado o objeto construído em `Engine.dll!0x10413060`:

- tamanho alocado no caller: `0x38` bytes;
- vtable gravada: `0x1065D800`;
- segundo ponteiro armazenado em `[this+4]` vem do global `GFileManager`;
- valor armazenado em `[this+8]` vem de uma string/caminho;
- terceiro argumento (`1`) é armazenado em `[this+0x34]`;
- métodos de `0x104130C0` em diante encaminham operações para o objeto apontado por `[this+4]`.

O caller `0x10414181` aloca `0x38` bytes e chama esse construtor passando o ponteiro do gerenciador global, um caminho e a flag `1`.

A vtable `0x1065D800` foi mapeada e coincide com a interface virtual de `FFileManager`:

- slot 1 (`+0x04`) → `0x10413190`, implementação local do reader;
- slot 2 (`+0x08`) → `0x104130C0`, implementação local do writer;
- slot 6 (`+0x18`) → `0x104130D0`, encaminha para o slot 6 do gerenciador encapsulado;
- slot 15 (`+0x3C`) → `0x10413150`, encaminha para o slot 15 do gerenciador encapsulado;
- vários slots seguintes também encaminham operações para o objeto em `[this+4]`.

Isso identifica com alta confiança uma **classe derivada/adaptadora de `FFileManager`**, muito provavelmente a classe associada ao header `FFileManagerArc.h`. O nome exato do tipo ainda não foi recuperado por RTTI, mas a função, o layout e o header-fonte apontam para essa associação.

A rotina `0x10413190` implementa o reader: normaliza/resolve o caminho via `0x10413380`, consulta a estrutura de caminhos do adaptador e cria um segundo objeto com vtable `0x1065D8A8` (archive wrapper de `0x54` bytes). No caminho alternativo, encaminha a abertura ao `GFileManager` encapsulado por meio do slot 1 da vtable do objeto `[this+4]`. A rotina `0x104130C0` encaminha a criação do writer para o slot 2 do gerenciador encapsulado.

**Limite:** essa classe não é o `GFileManager` global recebido por `appInit`: o construtor recebe o próprio ponteiro de `GFileManager` como argumento e o guarda em `[this+4]`. Portanto, ela é uma camada acima do gerenciador global, não a origem dele. A descoberta revela como o Engine cria gerenciadores com escopo de caminho/pacote e wrappers de archive, mas a classe concreta global ainda está pendente.

## 7. Bootstrap de PT2.exe e revisão do endereço monitorado

O entrypoint PE está em RVA `0x50B000` (VA preferida `0x90B000`). O bootstrap em `.boot` começa em VA preferida `0x75B058`.

A rotina em `0x75B1A8` calcula:

```text
return_address = 0x75B05D
EBX = return_address - 5 - 0x2EE058 = 0x468000
candidate = 0x7F890 + EBX = 0x4E7890
```

Isso corresponde a RVA candidata `0xE7890` em relação à base preferida `0x400000`, dentro da faixa virtual reservada `PRISTONI` (`RVA 0x6D000` até antes de `0x35B000`). A rotina consulta o DWORD em `base+0xE7890`, chama o endereço em uma condição e depois transfere o controle para ele. É um **alvo importante do bootstrap**, mas ainda não deve ser chamado de OEP confirmado sem observar o estado de memória e o fluxo real.

O script antigo observava apenas `PT2.exe+0xECD90`. Esse RVA veio de uma hipótese anterior e não foi demonstrado como OEP. O script v2 observa os dois candidatos (`0xE7890` e `0xECD90`) e sempre captura a faixa virtual `PRISTONI`, sem abortar caso uma leitura de candidato falhe.

## 8. Módulos e pontos de inicialização adicionais

`PT2.ini` declara `EngineHook=PlayGame.PristonHook` e `LoadingClass=Priston2.PT2Loading`. Isso torna `Playgame.DLL` e o pacote `Priston2.p` alvos importantes para a fase de inicialização depois de `appInit`. `Playgame.DLL` possui proteção Themida, portanto o disassembly estático de regiões protegidas deve ser tratado com cautela.

`Playgame.DLL` exporta `AEnigmaGame::execStartPristonTale2` na RVA `0xF5EA0` (VA preferida `0x100F5EA0`), mas ainda não há prova de que esse método instancie o `FFileManager`.

## 9. Estado e próximos passos sem novo upload

### Confirmado

1. O cliente usa configuração Unreal/Priston2 com classes e paths nomeados.
2. `GFileManager` é o global em `Core.dll` VA `0x101AD6C4`.
3. `appInit` recebe o ponteiro e chama virtualmente os slots 0, 15 e 6.
4. Slots 6 e 15 são purecall na vtable-base e precisam ser implementados pela classe concreta.
5. `Engine.dll` consome o global, mas as evidências atuais não provam que instancie a classe concreta.
6. `Engine.dll` contém uma classe derivada/adaptadora de `FFileManager` (provavelmente `FFileManagerArc`) que encapsula o `GFileManager` global e um caminho.
7. O bootstrap de PT2 calcula `base+0xE7890` como endereço de transferência candidato; ainda falta runtime para classificar definitivamente.

### Próximas análises estáticas

1. Mapear os nomes exportados de `FFileManager` e os slots virtuais-base com seus offsets, para identificar as funções que slots 6 e 15 deveriam substituir.
2. Completar a análise do adaptador provavelmente `FFileManagerArc` (`0x10413060`) e do archive wrapper (`vtable 0x1065D8A8`), documentando a resolução de caminho e o comportamento de leitura.
3. Analisar o bloco de inicialização de `PT2.exe` no intervalo de RVA virtual `0x6D000–0x35B000` por padrões de código/dados e por possíveis estruturas de imports dinâmicos.
4. Mapear os pontos de entrada e inicialização de `Core.dll`, `Engine.dll`, `Window.dll`, `Playgame.DLL` e os pacotes `.p` configurados.
5. Preparar o rastreamento do argumento `FFileManager*` na chamada de `appInit` quando o código de runtime puder ser capturado.
6. Depois de identificar a classe concreta, seguir os slots 1/2 (reader/writer) até o `FArchive` retornado e a implementação real de `Serialize`.

### Quando houver dump

O dado mínimo mais valioso é `PRISTONI.bin` capturado depois que o jogo inicia, acompanhado de `metadata.txt` e da lista de módulos carregados. Não é necessário reenviar os ZIPs originais.
