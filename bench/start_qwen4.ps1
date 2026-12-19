<#
.SYNOPSIS
    Lanzador CLI optimizado de Qwen4-35B-A3B (arquitectura hibrida recurrente `qwen4exp`) sobre llama-server.
.DESCRIPTION
    Documentacion completa del hardware, formulas de VRAM/RAM, pruebas descartadas (Ollama, MTP, mmap en USB,
    cache-reuse, no-reasoning-preserve) y sincronizacion con Hermes/OpenCode se encuentra detallada en la
    cabecera de `E:\IA\src\Qwen4Launcher.cs` y en `E:\IA\bench\CONCLUSION_llama-server.md`.

    Resumen rapido del equipo y decisiones clave:
      - Hardware: Ryzen 7 9700X (8C/16T Zen 5 AVX-512) + RTX 5080 (16 GB) + 32 GB DDR5 + USB 3.2 `E:\IA`.
      - `--load-mode none`: carga secuencial unica desde USB (~42 s), 0 lecturas USB al chatear y DMA PCIe 5.0.
      - `--cache-ram` dinamico (1536 MiB en IQ4_XS / 2560 MiB en IQ3_XXS): impide superar los 31,1 GiB de RAM
        y corta las escrituras de paginacion en `C:\pagefile.sys` (protege el SSD NVMe interno C:).
      - `--ctx-checkpoints 16 --checkpoint-min-step 2048`: checkpoints 4x mas finos para las 40 capas SSM
        recurrentes (<1,8 s de rollback maximo) usando la mitad de RAM que los 32 por defecto.
      - `-t 8 -tb 16 --prio 1`: 8 nucleos fisicos en generacion 1-token, 16 hilos SMT en prefill por lotes.
      - `--samplers "top_k;top_p;min_p;temperature"`: compatible con `-bs` en GPU y recorta 248K -> 20 logits
        en el primer paso cuando la gramatica de herramientas fuerza sampling en CPU.
#>
# 128K - recomendado (Hermes/OpenCode): .\start_qwen4.ps1
# 192K - contexto amplio:               .\start_qwen4.ps1 -Ctx 196608 -Ncmoe 24 -Ubatch 512
# 256K - contexto largo:                .\start_qwen4.ps1 -Ctx 262144 -Ncmoe 25 -Ubatch 512
# 64K  - turbo (chat ligero):           .\start_qwen4.ps1 -Ctx 65536  -Ncmoe 22 -Ubatch 1024
# 32K  - max velocidad (chat ligero):   .\start_qwen4.ps1 -Ctx 32768  -Ncmoe 20 -Ubatch 1024
# Sin vision (-861 MB RAM / -100 MiB VRAM): .\start_qwen4.ps1 -NoVision
param(
    [int]$Ncmoe = 24,
    [int]$Ctx = 131072,
    [int]$MoeCache = 2048,
    [int]$Ubatch = 1024,
    [int]$CacheRam = 0,
    [int]$Port = 8080,
    [string]$ModelPath = '',
    [switch]$Mtp,
    [switch]$NoVision
)

$Runner = 'E:\IA\bench\runner\llama-server.exe'
$Model  = if ($ModelPath -and $ModelPath.Trim().Length -gt 0) { $ModelPath } else { 'E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ4_XS\Muse-Glimmer-1.5-30B-Uncensored-IQ4_XS.gguf' }
$Mmproj = 'E:\IA\models\mmproj-qwen4-35b-a3b-bf16.gguf'

# Ajuste dinamico de --cache-ram segun peso del modelo en 32 GB de RAM (evita paginar en C:\pagefile.sys)
$effCacheRam = if ($CacheRam -gt 0) {
    $CacheRam
} elseif ($Model -match 'IQ3_XXS|Muse-Glimmer') {
    2560
} else {
    1536
}

# Hilos asimetricos Zen 5: nucleos fisicos (8) en generacion 1-token, todos los hilos SMT (16) en prefill por lotes
$logThreads  = [Math]::Max(8, [Environment]::ProcessorCount)
$physThreads = [Math]::Max(4, [int]($logThreads / 2))

$isMuse = ($Model -match 'Muse-Glimmer')
$alias  = if ($isMuse) { 'muse-glimmer-1.5-30b' } else { 'qwen4-35b-a3b' }

$srvArgs = @(
    '--model', $Model, '--port', "$Port", '--host', '127.0.0.1', '--ui',
    '--alias', $alias,
    '-c', "$Ctx", '-np', '1',
    '-ngl', '99'
)

if ($isMuse) {
    $draftPath = Join-Path (Split-Path -Parent $Model) 'dflash-Muse-Glimmer-1.5-30B-Q4_K_M.gguf'
    if (Test-Path $draftPath) {
        $srvArgs += @(
            '-md', $draftPath,
            '-ctkd', 'q4_0', '-ctvd', 'q4_0',
            '--spec-draft-n-ubatch', '32',
            '--spec-draft-n-max', '4'
        )
        $specLabel = 'dflash(dub=32,n4)'
    } else {
        # IQ4_XS 100% GPU (53/53 capas): speculative decoding 0-VRAM ngram-simple (+15-20% vel sin tocar VRAM)
        $srvArgs += @(
            '--spec-type', 'ngram-simple',
            '--spec-ngram-simple-size-n', '4',
            '--spec-ngram-simple-size-m', '16'
        )
        $specLabel = 'ngram-simple(n4,m16)'
    }
    $batchSize = [Math]::Max($Ubatch, 1024)
    $srvArgs += @(
        '--fit', 'off', '--load-mode', 'none',
        '--cache-type-k', 'q4_0', '--cache-type-v', 'q4_0',
        '--flash-attn', 'on', '-b', "$batchSize", '-ub', "$Ubatch", '-bs',
        '-t', "$physThreads", '-tb', "$logThreads", '--prio', '1',
        '--cache-ram', "$effCacheRam",
        '--samplers', 'top_k;top_p;min_p;temperature',
        '--temp', '0.7',
        '--jinja'
    )
    Write-Host "Muse-Glimmer-1.5-30B | ctx=$Ctx kv=q4_0/q4_0 b=$batchSize ub=$Ubatch spec=$specLabel temp=0.7 cram=$effCacheRam t=$physThreads/$logThreads | endpoint http://127.0.0.1:$Port/v1"
} else {
    if ($Ncmoe -ge 41) {
        $srvArgs += '--cpu-moe'
    } else {
        $srvArgs += @('--n-cpu-moe', "$Ncmoe")
    }
    $srvArgs += @(
        '--fit', 'off', '--load-mode', 'none',
        '--moe-cache-mib', "$MoeCache",
        '--cache-type-k', 'q4_0', '--cache-type-v', 'q4_0',
        '--flash-attn', 'on', '-b', "$Ubatch", '-ub', "$Ubatch", '-bs',
        '-t', "$physThreads", '-tb', "$logThreads", '--prio', '1',
        '--cache-ram', "$effCacheRam",
        '--ctx-checkpoints', '16', '--checkpoint-min-step', '2048',
        '--samplers', 'top_k;top_p;min_p;temperature',
        '--jinja', '--temp', '1.0', '--top-p', '0.95', '--top-k', '20', '--min-p', '0'
    )
    if (-not $NoVision) { $srvArgs += @('--mmproj', $Mmproj, '--no-mmproj-offload') }
    if ($Mtp) { $srvArgs += @('--spec-type', 'draft-mtp', '--spec-draft-n-max', '2') }
    Write-Host "Qwen4-35B-A3B | ctx=$Ctx ncmoe=$Ncmoe cache=$MoeCache ub=$Ubatch cram=$effCacheRam t=$physThreads/$logThreads | endpoint http://127.0.0.1:$Port/v1"
}

& $Runner @srvArgs
