# PT2Start → PT2.exe — confirmação do lançamento principal

**Checkpoint:** 2026-12-11  
**Base:** `PT2Start.exe` do arquivo distribuído `pt2-bin.zip`, ImageBase `0x00400000`.

## 1. O launcher realmente inicia `Bin\\PT2.exe`

Foi localizado o caminho de execução principal que ainda não estava identificado:

- Rotina de controle: `PT2Start.exe!0x412BE0`.
- Construção do caminho relativo: a rotina decodifica a string ofuscada em `0x59082C`, cujo conteúdo é `Bin\\PT2.exe`.
- A rotina também decodifica `0x590858` como `Bin\\PT2.ini`.
- O caminho absoluto do executável é montado a partir do diretório base armazenado no estado do launcher e do caminho relativo `Bin\\PT2.exe`, sendo guardado no local `[ebp-0x7CC]`.
- O caminho é verificado pela rotina `0x42BA20`, que consulta atributos do arquivo (`GetFileAttributesA`) e outros metadados.
- A mesma variável `[ebp-0x7CC]` é passada como caminho do executável ao wrapper `0x415D00`.

A chamada efetiva ocorre em `PT2Start.exe!0x4132AB`, dentro da rotina `0x412BE0`:

```asm
413298: mov ecx, [ebp-0x7CC]   ; caminho completo de Bin\\PT2.exe
41329E: push ebx               ; terceiro argumento = 0
41329F: lea eax, [ebp-0x49C]   ; buffer de parâmetros
4132A5: push eax
4132A6: push ecx
4132AB: call 0x415D00
```

O wrapper `0x415D00` chama `ShellExecuteA` com operação `open`, caminho recebido, parâmetros recebidos, diretório padrão e `SW_SHOWNORMAL` (1). Portanto, **o launcher inicia o jogo por `ShellExecuteA`, não pelos dois call sites `CreateProcessA` encontrados anteriormente**.

Os `CreateProcessA` em `0x401BAD` e `0x412E7B` usam `bin\\Settings.p`; são fluxos auxiliares e não o lançamento principal de `PT2.exe`.

## 2. Parâmetros de inicialização

A rotina `0x412BE0` constrói a linha de comando antes de chamar `ShellExecuteA`.

Três prefixos são armazenados como DWORDs ofuscados e decodificados pela função `0x403BA0`, que aplica XOR `0x5D` ao byte baixo de cada DWORD:

| Endereço de dados | Comprimento | Texto decodificado |
|---:|---:|---|
| `0x59082C` | 11 | `Bin\\PT2.exe` |
| `0x590858` | 11 | `Bin\\PT2.ini` |
| `0x590884` | 9 | `-CONNECT=` |
| `0x5908A8` | 3 | `-LE` |
| `0x5908B4` | 5 | `-SEED` |

O formato usado por `wsprintfA` é:

```text
%s"%s" %s %s=%s
```

A ordem dos argumentos produz a estrutura:

```text
-CONNECT="<valor de conexão>" -LE -SEED=<GUID>
```

O valor de conexão vem de um campo de string do estado do launcher (`esi+0xF8`). O valor do seed é formatado a partir de uma estrutura GUID local. Essa estrutura é inicializada por uma chamada à API `CoCreateGuid` (`PT2Start.exe` IAT VA `0x5479DC`) em `0x413161`.

Assim, o launcher gera um GUID novo para o parâmetro `-SEED` e passa os parâmetros no `lpParameters` de `ShellExecuteA`. O valor concreto de conexão depende do estado/configuração do launcher e ainda precisa ser capturado para a execução do usuário.

**Consequência:** a observação de que `PT2.exe` só inicia normalmente pelo launcher é coerente com esse fluxo: a execução normal não é um simples `ShellExecute` sem argumentos; ela recebe `-CONNECT`, `-LE` e `-SEED`. Ainda falta localizar, no código pós-proteção de `PT2.exe`, o parser desses argumentos e a validação do seed.

## 3. Verificação de XPva03.dll

Na mesma rotina de inicialização, o launcher:

1. Constrói a string `XPva03` em buffer local.
2. Chama `LoadLibraryA` (`0x413051`), o que procura `XPva03.dll`.
3. Obtém um símbolo chamado `XP1` com `GetProcAddress` (`0x41307C`).
4. Se a DLL ou o símbolo falhar, usa mensagens que incluem `XPva03.dll not found`, `XPva03.dll not Working` e `ALERT!`.
5. Se o símbolo for encontrado, chama a função retornada com dados de configuração e buffers relacionados ao diretório do jogo.

O pacote `additional files.zip` contém `Bin/XTrap/XTrapVa.dll`, `XTrapExt.dll`, `XTrap.xt`, `XDataFI0.Xtp` e `psapi.dll`, mas não contém um arquivo chamado `XPva03.dll`. `XTrapVa.dll` exporta `XProc1` a `XProc9`; `XTrapExt.dll` exporta `XProc_FreeFall`. Não há correspondência nominal direta entre esses exports e o símbolo `XP1` esperado pelo launcher.

Isso deixa uma questão em aberto: `XPva03.dll` pode ser uma dependência instalada/gerada fora dos ZIPs recebidos, um componente de outra versão, ou uma ramificação condicional. Não concluir que `XTrapVa.dll` seja a mesma DLL sem evidência.

## 4. Relação com o `FFileManager`

O fluxo do launcher está agora suficientemente identificado para separar responsabilidades:

- `PT2Start.exe` prepara o ambiente, verifica os arquivos, resolve o componente `XPva03.dll` e inicia `Bin\\PT2.exe` com argumentos.
- `PT2.exe` contém um stub de proteção no entrypoint, uma seção virtual-only `PRISTONI` e um bloco `.boot` com código de bootstrap/decodificação.
- `Core.dll::appInit` recebe `FFileManager*` já instanciado; não o cria.

O próximo passo é recuperar o código executado em `PT2.exe` depois da preparação da seção `PRISTONI` e rastrear o parser dos parâmetros `-CONNECT`, `-LE` e `-SEED`. A partir do ponto em que os módulos do engine são inicializados, devemos localizar a chamada a `appInit` e a origem do ponteiro `FFileManager*`.

## 5. Fatos confirmados vs. pontos ainda abertos

**Confirmado pelo disassembly:**

- O launcher monta o caminho `Bin\\PT2.exe` a partir do diretório base.
- O caminho é verificado antes da execução.
- A execução principal ocorre via `ShellExecuteA` no call site `0x4132AB`, por meio do wrapper `0x415D00`.
- A linha de comando contém os prefixos `-CONNECT=`, `-LE` e `-SEED`.
- `CoCreateGuid` fornece o GUID usado para o seed.
- Os `CreateProcessA` localizados anteriormente iniciam `bin\\Settings.p`, não `PT2.exe`.
- O launcher tenta carregar `XPva03.dll` e obter o símbolo `XP1` nesta rotina.

**Ainda não confirmado:**

- O valor exato de conexão passado em `-CONNECT`.
- Se `-LE` tem semântica de locale, launcher environment ou outro modo.
- Como `PT2.exe` interpreta e valida os parâmetros.
- Se `XPva03.dll` é obrigatório na instalação usada pelo usuário ou se o caminho é condicional/legado.
- O endereço do OEP original após o bootstrap do executável.
- A classe concreta de `FFileManager` e quem a instancia.

## 6. Próximos alvos

1. Identificar a estrutura de string em `esi+0xF8` e o valor concreto de `-CONNECT`.
2. Mapear a função externa exportada como `XP1` e determinar sua relação com os arquivos XTrap distribuídos.
3. Reconstituir o conteúdo da seção virtual-only `PRISTONI` ou obter a imagem do processo depois do bootstrap.
4. Encontrar o parser dos parâmetros `-CONNECT`, `-LE`, `-SEED` no código reconstruído.
5. Localizar a inicialização de `Core.dll`, a chamada de `appInit` e o argumento `FFileManager*`.
