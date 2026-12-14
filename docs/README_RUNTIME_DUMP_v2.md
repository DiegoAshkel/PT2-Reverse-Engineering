# Captura de memória do PT2.exe

O script `pt2_runtime_dump.ps1` é a próxima etapa para analisar o código pós-proteção do cliente. Ele não injeta código nem altera a memória do jogo: abre o processo com permissões de consulta/leitura e salva regiões já mapeadas.

## Execução

1. Extraia `pt2_runtime_dump.ps1` para uma pasta local.
2. Abra o jogo normalmente pelo `PT2Start.exe`.
3. Abra o PowerShell como Administrador.
4. Execute:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\pt2_runtime_dump.ps1
```

Se houver mais de um `PT2.exe`, informe o PID:

```powershell
.\pt2_runtime_dump.ps1 -ProcessId 1234
```

O script aguarda o processo, observa `PT2.exe+0xECD90` e salva:

- `headers.bin` — cabeçalho PE mapeado;
- `PRISTONI.bin` — região virtual-only, RVA `0x6D000`, tamanho `0x2EE000`;
- `boot.bin` — região `.boot`, RVA `0x35B000`, tamanho `0x1B0000`;
- `init.bin` — página da seção `.init`;
- `metadata.txt` — base do módulo, bytes no bootstrap target, linha de comando e lista de módulos carregados.

Também gera um ZIP com esses arquivos. O resultado será criado ao lado do script, dentro de `PT2_RuntimeDump_<PID>_<timestamp>.zip`.

## Antes de compartilhar

Confira `metadata.txt`: a linha de comando contém os parâmetros de inicialização `-CONNECT` e `-SEED`. Se o valor de conexão identificar servidor privado ou informação que prefira não compartilhar, remova/mascare essa linha antes de enviar o ZIP. Não altere os arquivos `.bin`.

Se `OpenProcess` falhar, execute o PowerShell como Administrador. Se o DWORD em `PT2.exe+0xECD90` continuar zerado, o script ainda salva a captura; isso também é um resultado útil para entender o estágio do bootstrap.

**Limitação:** o script foi revisado estaticamente nesta sessão, mas não foi executado em Windows aqui. O endereço e os tamanhos usados vêm dos cabeçalhos PE e do disassembly da cópia distribuída de `PT2.exe`.
