[CmdletBinding()]
param(
    [string]$ProcessName = 'PT2',
    [uint32]$ProcessId = 0,
    [int]$WaitSeconds = 120,
    [int]$TargetWaitSeconds = 15,
    [string]$OutputDirectory = ''
)

$ErrorActionPreference = 'Stop'

if (-not ('PT2Dump.NativeMethods' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace PT2Dump {
    public static class NativeMethods {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ReadProcessMemory(
            IntPtr process,
            IntPtr baseAddress,
            [Out] byte[] buffer,
            UIntPtr size,
            out UIntPtr bytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);
    }
}
'@
}

function Get-TargetProcess {
    if ($ProcessId -ne 0) {
        try { return [System.Diagnostics.Process]::GetProcessById([int]$ProcessId) }
        catch { return $null }
    }

    $candidates = @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue)
    foreach ($candidate in $candidates) {
        try {
            $path = $candidate.MainModule.FileName
            if ($path -match '\\Bin\\PT2\.exe$') { return $candidate }
        }
        catch { }
    }
    if ($candidates.Count -eq 1) { return $candidates[0] }
    return $null
}

function Read-RemoteBytes {
    param(
        [IntPtr]$Handle,
        [Int64]$Address,
        [int]$Length
    )

    $result = New-Object byte[] $Length
    $offset = 0
    $chunkLimit = 65536

    while ($offset -lt $Length) {
        $chunkLength = [Math]::Min($chunkLimit, $Length - $offset)
        $chunk = New-Object byte[] $chunkLength
        [UIntPtr]$bytesRead = [UIntPtr]::Zero
        $remoteAddress = [IntPtr]($Address + $offset)
        $ok = [PT2Dump.NativeMethods]::ReadProcessMemory(
            $Handle,
            $remoteAddress,
            $chunk,
            [UIntPtr]([uint64]$chunkLength),
            [ref]$bytesRead
        )

        if (-not $ok -or $bytesRead.ToUInt64() -ne [uint64]$chunkLength) {
            $win32 = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
            throw "ReadProcessMemory falhou em 0x$('{0:X}' -f ($Address + $offset)); Win32=$win32; bytes=$($bytesRead.ToUInt64())/$chunkLength"
        }

        [Array]::Copy($chunk, 0, $result, $offset, $chunkLength)
        $offset += $chunkLength
    }

    return ,$result
}

Write-Host 'Aguardando PT2.exe iniciado pelo launcher...' -ForegroundColor Cyan
$deadline = (Get-Date).AddSeconds($WaitSeconds)
$process = $null
while ((Get-Date) -lt $deadline) {
    $process = Get-TargetProcess
    if ($null -ne $process) { break }
    Start-Sleep -Milliseconds 250
}

if ($null -eq $process) {
    throw "PT2.exe não foi encontrado em $WaitSeconds segundos. Inicie o jogo pelo PT2Start.exe e execute novamente."
}

$processIdFound = [uint32]$process.Id
$process.Refresh()
$module = $process.MainModule
$moduleBase = [Int64]$module.BaseAddress.ToInt64()
$modulePath = $module.FileName

# Acesso somente de consulta e leitura: PROCESS_QUERY_INFORMATION | PROCESS_VM_READ.
$handle = [PT2Dump.NativeMethods]::OpenProcess(0x0410, $false, $processIdFound)
if ($handle -eq [IntPtr]::Zero) {
    $win32 = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
    throw "OpenProcess falhou para PID $processIdFound; Win32=$win32. Execute o PowerShell como Administrador."
}

try {
    # Candidate derived from the .boot bootstrap arithmetic; not yet a proven OEP.
    $candidateRvas = @(0xE7890, 0xECD90)
    $candidateBytes = @{}
    $candidateNonZero = @{}
    foreach ($rva in $candidateRvas) {
        $candidateBytes[$rva] = $null
        $candidateNonZero[$rva] = $false
    }
    $targetDeadline = (Get-Date).AddSeconds($TargetWaitSeconds)

    Write-Host ("Processo: PID {0} | Base: 0x{1:X} | {2}" -f $processIdFound, $moduleBase, $modulePath)
    Write-Host ("Capturando PRISTONI em RVA 0x6D000..0x35AFFF; observando candidatos {0}" -f (($candidateRvas | ForEach-Object { '0x{0:X}' -f $_ }) -join ', '))

    while ((Get-Date) -lt $targetDeadline) {
        $anyNonZero = $false
        foreach ($rva in $candidateRvas) {
            try {
                $bytes = Read-RemoteBytes -Handle $handle -Address ($moduleBase + [int64]$rva) -Length 64
                $candidateBytes[$rva] = $bytes
                $candidateNonZero[$rva] = ([BitConverter]::ToUInt32($bytes, 0) -ne 0)
                if ($candidateNonZero[$rva]) { $anyNonZero = $true }
            }
            catch {
                # A candidate may be uncommitted or inaccessible at this startup stage.
                $candidateBytes[$rva] = $null
                $candidateNonZero[$rva] = $false
            }
        }
        if ($anyNonZero) { break }
        Start-Sleep -Milliseconds 250
    }

    $stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
        $OutputDirectory = Join-Path $PSScriptRoot ("PT2_RuntimeDump_{0}_{1}" -f $processIdFound, $stamp)
    }
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

    $regions = @(
        @{ Name = 'headers.bin'; Rva = 0x000000; Size = 0x001000 },
        @{ Name = 'PRISTONI.bin'; Rva = 0x006D000; Size = 0x2EE000 },
        @{ Name = 'boot.bin'; Rva = 0x35B000; Size = 0x1B0000 },
        @{ Name = 'init.bin'; Rva = 0x50B000; Size = 0x001000 }
    )

    foreach ($region in $regions) {
        $address = $moduleBase + [int64]$region.Rva
        Write-Host ("Lendo {0} em 0x{1:X} ({2} bytes)..." -f $region.Name, $address, $region.Size)
        $bytes = Read-RemoteBytes -Handle $handle -Address $address -Length ([int]$region.Size)
        [System.IO.File]::WriteAllBytes((Join-Path $OutputDirectory $region.Name), $bytes)
    }

    $commandLine = ''
    try {
        $wmi = Get-CimInstance Win32_Process -Filter "ProcessId = $processIdFound"
        if ($null -ne $wmi) { $commandLine = [string]$wmi.CommandLine }
    }
    catch { $commandLine = '[não foi possível consultar a linha de comando via CIM]' }

    $moduleLines = @()
    try {
        $process.Refresh()
        foreach ($loadedModule in $process.Modules) {
            $moduleLines += ('{0} | Base=0x{1:X} | Size=0x{2:X} | {3}' -f
                $loadedModule.ModuleName,
                $loadedModule.BaseAddress.ToInt64(),
                $loadedModule.ModuleMemorySize,
                $loadedModule.FileName)
        }
    }
    catch { $moduleLines += '[lista de módulos indisponível; pode exigir execução elevada]' }

    $candidateMetadata = @()
    foreach ($rva in $candidateRvas) {
        $hex = if ($null -ne $candidateBytes[$rva]) { [BitConverter]::ToString($candidateBytes[$rva]) } else { '[not captured]' }
        $candidateMetadata += ('Candidate RVA 0x{0:X}: VA 0x{1:X}; first DWORD non-zero: {2}; first 64 bytes: {3}' -f $rva, ($moduleBase + [int64]$rva), $candidateNonZero[$rva], $hex)
    }
    $metadata = @(
        'PT2 runtime memory snapshot',
        ('Timestamp: {0:o}' -f (Get-Date)),
        ('PID: {0}' -f $processIdFound),
        ('Image: {0}' -f $modulePath),
        ('ModuleBase: 0x{0:X}' -f $moduleBase),
        ('SizeOfImage esperado: 0x50C000'),
        ('PRISTONI: RVA 0x6D000, Size 0x2EE000'),
        'Bootstrap candidates are observational only; neither RVA is asserted to be the final OEP.',
        ($candidateMetadata -join [Environment]::NewLine),
        ('CommandLine: {0}' -f $commandLine),
        '',
        'Loaded modules:',
        ($moduleLines -join [Environment]::NewLine)
    ) -join [Environment]::NewLine

    [System.IO.File]::WriteAllText((Join-Path $OutputDirectory 'metadata.txt'), $metadata, [System.Text.Encoding]::UTF8)

    $zipPath = "$OutputDirectory.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $OutputDirectory '*') -DestinationPath $zipPath -CompressionLevel Optimal

    Write-Host ''
    Write-Host 'Captura concluída:' -ForegroundColor Green
    Write-Host $OutputDirectory
    Write-Host $zipPath -ForegroundColor Green
    if (-not ($candidateNonZero.Values -contains $true)) {
        Write-Warning 'Nenhum dos DWORDs candidatos ficou não-zero durante a espera. O dump de PRISTONI ainda é útil; a inicialização pode ocorrer em outro estágio ou endereço.'
    }
}
finally {
    [void][PT2Dump.NativeMethods]::CloseHandle($handle)
}
