# PT2 — Decrypt e Serializer: análise estática

Data: 2026-12-11  
Escopo: `Core.dll` e `Engine.dll` distribuídos no pacote `pt2-bin.zip`.

## 1. Estado e limites da análise

Esta etapa foi feita por disassembly estático dos binários. Ela não depende de conhecer a classe concreta instalada em `GFileManager` para descrever os algoritmos de transformação e o comportamento do wrapper de `FArchive` encontrado em `Engine.dll`.

Ainda não está demonstrado o ponto exato do fluxo de carregamento em que `FEncrypt::Decrypt` é chamado, nem se o buffer inteiro ou apenas regiões específicas são transformados antes da leitura do package summary. Também não se deve confundir o wrapper de subarquivo de `Engine.dll` com o serializer genérico de todos os tipos do sistema.

## 2. Rotinas de transformação em Core.dll

ImageBase: `0x10100000`.

| Rotina | VA | Comportamento observado |
|---|---:|---|
| `Decrypt(byte*, int, int)` | `0x10101300` | Transformação reversível com chave em `0x101AFD98`, período de chave 97 e sequência aditiva módulo 34 |
| `Decrypt(byte*, int)` | `0x101013B0` | XOR simples com a chave em `0x101AFD98`, período 35 |
| `DecryptPTX(byte*, int, int)` | `0x10101460` | Mesma estrutura da variante de três argumentos, mas usa chave em `0x101B0198` |
| `DecryptPTX(byte*, int)` | `0x10101510` | XOR simples com a chave em `0x101B0198`, período 35 |

### 2.1 Fórmula das variantes de três argumentos

O terceiro argumento funciona como posição/offset lógico inicial. Para cada byte `i`, a rotina usa `p = offset + i`:

```text
plain[i] = (cipher[i] - (p mod 34)) XOR key[p mod 97]
```

A operação ocorre in-place. O loop termina após `length` bytes. O código usa divisão inteira para obter os restos 34 e 97.

A diferença entre `Decrypt` e `DecryptPTX` nessa sobrecarga é a tabela de chave:

- `Decrypt`: endereço `0x101AFD98`;
- `DecryptPTX`: endereço `0x101B0198`.

### 2.2 Variantes de dois argumentos

As variantes de dois argumentos aplicam XOR byte a byte, sem o termo módulo 34:

```text
output[i] = input[i] XOR key[i mod 35]
```

`Decrypt` usa a tabela `0x101AFD98`; `DecryptPTX` usa `0x101B0198`.

### 2.3 Rotina inversa observada

Em `0x10101400` há uma rotina com a chave `0x101B0198` que executa a operação inversa da transformação de três argumentos:

```text
cipher[i] = (plain[i] XOR key[p mod 97]) + (p mod 34)
```

Isso confirma que a combinação XOR + soma/subtração módulo 34 é reversível. A associação nominal/exportada dessa rotina deve ser conferida pelos exports completos antes de lhe atribuir um nome público.

### 2.4 Estado de validação

A transformação genérica de três argumentos foi aplicada anteriormente aos exemplos `TX2215_W.ptt`, `EffectAnim.ptk`, `EffectAnim.ptt`, `2215.ptm`, `Ric2.pta`, `myLevel.pts` e `Enigma_Loading.ptt`. O resultado de prefixo apresentou o magic de package `0x9E2A83C1`, versão 128 e licensee 29. Isso é evidência forte de que essa família de rotina é usada nesses arquivos, mas não prova ainda o chamador nem o offset inicial usado em cada leitura.

A variante `DecryptPTX` não deve ser escolhida apenas pela extensão `.ptt`/`.ptk`: os testes anteriores com a chave PTX não produziram o header estrutural esperado nos exemplos em que a rotina genérica produziu.

## 3. Package summary em Core.dll

Parser observado em `0x10134380`.

O parser lê o primeiro DWORD por meio de `FArchive::Serialize` e compara com:

```text
0x9E2A83C1
```

O código então lê campos sucessivos do summary através do arquivo. A organização inicial corresponde ao layout clássico de package summary Unreal:

| Offset | Campo provável | Evidência estática |
|---:|---|---|
| `0x00` | Tag/Magic | DWORD comparado com `0x9E2A83C1` |
| `0x04` | Version + LicenseeVersion | DWORD lido; o parser usa o WORD inferior para comparar com `0x44` (68) |
| `0x08` | PackageFlags | próximo DWORD |
| `0x0C` | NameCount | próximo DWORD |
| `0x10` | NameOffset | próximo DWORD |
| `0x14` | ExportCount | próximo DWORD |
| `0x18` | ExportOffset | próximo DWORD |
| `0x1C` | ImportCount | próximo DWORD |
| `0x20` | ImportOffset | próximo DWORD |

A interpretação dos nomes dos campos segue a estrutura do package summary; os offsets e leituras de DWORD são observáveis diretamente no parser. O fluxo de versão `>= 0x44` lê campos adicionais e inicializa uma tabela de registros de 8 bytes. A variante antiga (`< 0x44`) segue outro caminho de leitura e validação.

Os números de contagem extraídos anteriormente dos arquivos são valores do summary, não validação integral de todos os índices e offsets do pacote.

## 4. Wrapper de FArchive em Engine.dll

ImageBase: `0x10300000`.  
Vtable do wrapper: `0x1065D8A8`.  
Tamanho alocado observado: `0x54` bytes.

O objeto contém estes campos relevantes:

| Offset | Interpretação | Evidência |
|---:|---|---|
| `+0x44` | ponteiro para o archive pai | métodos `Serialize` e `Seek` desreferenciam esse campo |
| `+0x48` | offset inicial da região no archive pai | somado à posição local antes do seek do pai |
| `+0x4C` | tamanho/limite da região | usado para validar Seek e Serialize |
| `+0x50` | posição local atual | lida e atualizada durante Seek/Serialize |

### 4.1 Serialize — `0x10413310` (vtable slot 1)

Assinatura comportamental aproximada:

```cpp
void Serialize(void* destination, int length);
```

Fluxo observado:

1. Lê `position` de `this+0x50` e `size` de `this+0x4C`.
2. Calcula `position + length` e valida que não ultrapasse `size`.
3. Obtém o archive pai em `this+0x44`.
4. Se o pai não estiver atualmente associado a este wrapper (campo do pai em `+0x30`), registra este wrapper como ativo e posiciona o pai em `baseOffset + localPosition` (`this+0x48 + this+0x50`) usando o slot `+0x40` do pai.
5. Encaminha `destination` e `length` para o `Serialize` virtual do pai (slot `+0x04`).
6. Avança a posição local em `length`.

O método não contém operação de decrypt, XOR ou descompressão. Ele implementa uma janela limitada sobre outro archive e delega a transferência de bytes ao pai.

### 4.2 Seek — `0x104132C0` (vtable slot 16)

- Valida que a nova posição esteja entre zero e `size` (`this+0x4C`).
- Atualiza `this+0x50`.
- Se o archive pai estiver apontando para este wrapper como janela ativa, encaminha também o seek absoluto `baseOffset + newPosition` para o pai pelo slot `+0x40`.
- Se outro wrapper estiver ativo no pai, apenas atualiza a posição local; o próximo `Serialize` reposicionará o pai quando necessário.

Isso confirma a semântica de subarchive limitado, com cursor local e reposicionamento lazy do archive pai.

### 4.3 Consequência para o extractor

Esse wrapper não é, por si só, o parser de tipos Unreal nem o decryptor. Para reproduzi-lo em C#, basta modelar uma view sobre um stream pai:

- `BaseOffset`;
- `Length`;
- `Position`;
- validação de limites em `Seek` e `Read/Serialize`;
- encaminhamento das leituras para `BaseOffset + Position`.

A implementação do archive pai ainda depende da classe concreta de `FFileManager`, mas a semântica da janela já está documentada.

## 5. O que falta fechar

1. Encontrar xrefs/chamadores de `Decrypt` e `DecryptPTX` e estabelecer qual variante é aplicada a cada família de arquivo.
2. Confirmar o valor do argumento `offset` em cada chamada e se a transformação ocorre no arquivo inteiro, em blocos ou apenas no payload.
3. Seguir o parser após o package summary para `FName`, `FString`, `TArray`, import/export tables e serialização de objetos.
4. Distinguir o `Serialize` de bytes (`FArchive`) dos operadores/helpers de serialização de tipos (`BYTE`, `INT`, `FString`, arrays etc.).
5. Com runtime, comparar posição do archive pai, posição local do wrapper e buffers antes/depois do decrypt.

## 6. Conclusão provisória

Já é possível implementar em C# o núcleo das duas transformações XOR e da transformação com offset módulo 34/97, além de uma abstração de subarchive limitado. Ainda não é seguro declarar concluído um leitor de package: faltam os chamadores reais do decrypt, a identificação do archive pai e a reconstrução dos serializers de tipos e das tabelas de objetos.
