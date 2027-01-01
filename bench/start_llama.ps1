<#
.SYNOPSIS
    Lanzador CLI generico dirigido por datos (configs.json) para llama-server (RTX 5080 + Zen 5).
#>
param(
    [string]$ConfigId = 'muse-iq4-128k',
    [string]$ModelPath = '',
    [string]$ConfigsPath = 'E:\IA\configs.json',
    [int]$Port = 8080,
    [ValidateSet('auto', 'code', 'off')]
    [string]$SpecMode = 'auto',
    [switch]$NoVision,
    [switch]$SyncOpenCode
)

$ErrorActionPreference = 'Stop'
$Runner = 'E:\IA\bench\runner\llama-server.exe'

# Aislar ejecucion CUDA estrictamente en la RTX 5080 (device 0)
$env:CUDA_VISIBLE_DEVICES = '0'

if (-not (Test-Path -LiteralPath $ConfigsPath)) {
    throw "No existe el archivo de configs: $ConfigsPath"
}

$configs = Get-Content -LiteralPath $ConfigsPath -Raw -Encoding UTF8 | ConvertFrom-Json
$cfg = $configs | Where-Object { $_.id -eq $ConfigId } | Select-Object -First 1
if (-not $cfg) {
    throw "No se encontro ConfigId '$ConfigId' en $ConfigsPath"
}

$effModelPath = if ($ModelPath -and $ModelPath.Trim().Length -gt 0) { $ModelPath } else { [string]$cfg.model_path }
if (-not (Test-Path -LiteralPath $effModelPath)) {
    throw "No existe el modelo: $effModelPath"
}

$nSlots = if ($cfg.n_slots -and [int]$cfg.n_slots -gt 1) { [int]$cfg.n_slots } else { 1 }
$useVision = ((-not $NoVision) -and ($cfg.use_mmproj -eq $true))

# Sincronizar contexto y ajustes de OpenCode y Hermes Agent si se solicita
if ($SyncOpenCode) {
    $alias = [string]$cfg.alias
    $ctxInt = [int]$cfg.ctx

    # 1) OpenCode: limit.context
    $ocPath = Join-Path $env:USERPROFILE '.config\opencode\opencode.json'
    if (Test-Path -LiteralPath $ocPath) {
        try {
            $ocJson = Get-Content -LiteralPath $ocPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($ocJson.providers -and $ocJson.providers.llama -and $ocJson.providers.llama.models -and $ocJson.providers.llama.models.$alias) {
                $ocJson.providers.llama.models.$alias.limit.context = $ctxInt
                $ocJson | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $ocPath -Encoding UTF8
                Write-Host "[Sync] OpenCode $alias -> limit.context = $ctxInt"
            }
        } catch {
            Write-Host "[Sync] AVISO OpenCode: $($_.Exception.Message)"
        }
    }

    # 2) Hermes Agent: context_length_cache.yaml
    $hCache = Join-Path $env:LOCALAPPDATA 'hermes\context_length_cache.yaml'
    if (Test-Path -LiteralPath $hCache) {
        try {
            $cacheTxt = Get-Content -LiteralPath $hCache -Raw -Encoding UTF8
            $key = "$alias@http://127.0.0.1:$Port/v1"
            $pat = "(?m)^(\s*" + [regex]::Escape($key) + ":\s*)\d+\s*$"
            if ($cacheTxt -match $pat) {
                $cacheTxt = [regex]::Replace($cacheTxt, $pat, "`${1}$ctxInt")
            } else {
                $cacheTxt = $cacheTxt.TrimEnd() + "`r`n  ${key}: $ctxInt`r`n"
            }
            Set-Content -LiteralPath $hCache -Value $cacheTxt -Encoding UTF8 -NoNewline
            Write-Host "[Sync] Hermes cache $key -> $ctxInt"
        } catch {
            Write-Host "[Sync] AVISO Hermes cache: $($_.Exception.Message)"
        }
    }

    # 3) Hermes Agent: config.yaml (modelo activo, threshold 78%, prune 65%, idle_compact=0, delegation/vision)
    $hCfg = Join-Path $env:LOCALAPPDATA 'hermes\config.yaml'
    if (Test-Path -LiteralPath $hCfg) {
        try {
            $threshTok = [int]([Math]::Floor($ctxInt * 0.78))
            $pruneTok  = [int]([Math]::Floor($ctxInt * 0.65))
            $cfgTxt = Get-Content -LiteralPath $hCfg -Raw -Encoding UTF8
            $nl = if ($cfgTxt.Contains("`r`n")) { "`r`n" } else { "`n" }
            $cfgLines = $cfgTxt -split "\r?\n"
            $section = ''
            $subSection = ''
            $inCliTools = $false
            $outLines = New-Object System.Collections.Generic.List[string]
            $cliTools = New-Object System.Collections.Generic.List[string]

            foreach ($ln in $cfgLines) {
                if ($inCliTools) {
                    if ($ln -match '^\s{4}-\s+(\S+)\s*$') {
                        $tName = $matches[1]
                        if ($tName -ne 'delegation' -and $tName -ne 'vision') {
                            [void]$cliTools.Add($tName)
                        }
                        continue
                    } else {
                        if ($nSlots -gt 1) { [void]$cliTools.Add('delegation') }
                        if ($useVision)    { [void]$cliTools.Add('vision') }
                        $sortedTools = $cliTools | Sort-Object -Unique
                        foreach ($st in $sortedTools) {
                            [void]$outLines.Add("    - $st")
                        }
                        $cliTools.Clear()
                        $inCliTools = $false
                    }
                }

                if ($ln -match '^([A-Za-z_][A-Za-z0-9_]*):\s*$') {
                    $section = $matches[1]
                    $subSection = ''
                    [void]$outLines.Add($ln)
                    continue
                }
                if ($ln -match '^\s{2}([A-Za-z_][A-Za-z0-9_]*):\s*$') {
                    $subSection = $matches[1]
                    if ($section -eq 'platform_toolsets' -and $subSection -eq 'cli') {
                        $inCliTools = $true
                    }
                    [void]$outLines.Add($ln)
                    continue
                }

                if ($section -eq 'model' -and $ln -match '^(\s{2}default:\s*)\S+\s*$') {
                    [void]$outLines.Add($matches[1] + $alias)
                } elseif ($section -eq 'providers' -and $subSection -eq 'llama' -and $ln -match '^(\s{4}model:\s*)\S+\s*$') {
                    [void]$outLines.Add($matches[1] + $alias)
                } elseif ($ln -match '^(\s*threshold:\s*)[0-9.]+\s*$') {
                    [void]$outLines.Add($matches[1] + '0.78')
                } elseif ($ln -match '^(\s*threshold_tokens:\s*)\d+\s*$') {
                    [void]$outLines.Add($matches[1] + $threshTok)
                } elseif ($ln -match '^(\s*proactive_prune_tokens:\s*)\d+\s*$') {
                    [void]$outLines.Add($matches[1] + $pruneTok)
                } elseif ($ln -match '^(\s*idle_compact_after_seconds:\s*)\d+\s*$') {
                    [void]$outLines.Add($matches[1] + '0')
                } else {
                    [void]$outLines.Add($ln)
                }
            }
            if ($inCliTools) {
                if ($nSlots -gt 1) { [void]$cliTools.Add('delegation') }
                if ($useVision)    { [void]$cliTools.Add('vision') }
                $sortedTools = $cliTools | Sort-Object -Unique
                foreach ($st in $sortedTools) {
                    [void]$outLines.Add("    - $st")
                }
                $cliTools.Clear()
                $inCliTools = $false
            }

            $cfgTxt = $outLines -join $nl
            Set-Content -LiteralPath $hCfg -Value $cfgTxt -Encoding UTF8 -NoNewline
            Write-Host "[Sync] Hermes config -> model=$alias, threshold=0.78 ($threshTok tok), prune=$pruneTok tok, idle_compact=0, delegation=$($nSlots -gt 1), vision=$useVision"
        } catch {
            Write-Host "[Sync] AVISO Hermes config: $($_.Exception.Message)"
        }
    }
}

# Hilos asimetricos Zen 5: 8 fisicos en decode 1-token, 16 SMT en prefill por lotes
$logThreads  = [Math]::Max(8, [Environment]::ProcessorCount)
$physThreads = [Math]::Max(4, [int]($logThreads / 2))

$loadMode = if ($cfg.load_mode) { [string]$cfg.load_mode } else { 'none' }
$batchSize = if ($cfg.batch -and [int]$cfg.batch -gt 0) { [int]$cfg.batch } else { [Math]::Max([int]$cfg.ubatch, 1024) }

$srvArgs = @(
    '--model', $effModelPath,
    '--port', "$Port",
    '--host', '127.0.0.1',
    '--ui',
    '--alias', [string]$cfg.alias,
    '-c', "$($cfg.ctx)",
    '-np', "$nSlots",
    '-ngl', '99'
)
if ($cfg.kv_unified -eq $true) {
    $srvArgs += '--kv-unified'
    if ($cfg.kv_unified_per_slot -and [int]$cfg.kv_unified_per_slot -gt 0) {
        $srvArgs += @('--kv-unified-per-slot', "$($cfg.kv_unified_per_slot)")
    }
    if ($cfg.kv_unified_preempt -eq $true) {
        $srvArgs += '--kv-unified-preempt'
    }
}

if ($cfg.type -eq 'moe') {
    if ([int]$cfg.ncmoe -ge 41) {
        $srvArgs += '--cpu-moe'
    } elseif ([int]$cfg.ncmoe -gt 0) {
        $srvArgs += @('--n-cpu-moe', "$($cfg.ncmoe)")
    }
    if ([int]$cfg.moe_cache_mib -gt 0) {
        $srvArgs += @('--moe-cache-mib', "$($cfg.moe_cache_mib)")
    }
    if ($null -ne $cfg.moe_cache_cpu_share -and [double]$cfg.moe_cache_cpu_share -gt 0) {
        $shareStr = ([double]$cfg.moe_cache_cpu_share).ToString([System.Globalization.CultureInfo]::InvariantCulture)
        $srvArgs += @('--moe-cache-cpu-share', $shareStr)
    }
} elseif ($cfg.n_cpu_ffn -and [int]$cfg.n_cpu_ffn -gt 0) {
    $srvArgs += @('--n-cpu-ffn', "$($cfg.n_cpu_ffn)")
}

$srvArgs += @(
    '--fit', 'off',
    '--load-mode', $loadMode,
    '--cache-type-k', [string]$cfg.kv_type_k,
    '--cache-type-v', [string]$cfg.kv_type_v,
    '--flash-attn', 'on',
    '-b', "$batchSize",
    '-ub', "$($cfg.ubatch)",
    '-t', "$physThreads",
    '-tb', "$logThreads",
    '--prio', '1',
    '--cache-ram', "$($cfg.cache_ram_mib)",
    '--jinja'
)

if ($cfg.backend_sampling -eq $true) {
    $srvArgs += '-bs'
}

if ($cfg.cache_disk_mib -and [int]$cfg.cache_disk_mib -gt 0) {
    $diskCacheDir = 'E:\IA\bench\prompt_cache'
    if (-not (Test-Path -LiteralPath $diskCacheDir)) {
        New-Item -ItemType Directory -Path $diskCacheDir -Force | Out-Null
    }
    $srvArgs += @('-cdisk', $diskCacheDir, '--cache-disk-max-size', "$($cfg.cache_disk_mib)", '--cache-disk-min-tokens', '2048')
}

if ($cfg.reasoning_budget -and [int]$cfg.reasoning_budget -gt 0) {
    $srvArgs += @('--reasoning-budget', "$($cfg.reasoning_budget)")
}

if ($cfg.ctx_checkpoints -and [int]$cfg.ctx_checkpoints -gt 0) {
    $srvArgs += @('--ctx-checkpoints', "$($cfg.ctx_checkpoints)", '--checkpoint-min-step', "$($cfg.checkpoint_min_step)")
}

if ($cfg.samplers -and ([string]$cfg.samplers).Trim().Length -gt 0) {
    $srvArgs += @('--samplers', [string]$cfg.samplers)
    if ($null -ne $cfg.temp -and [double]$cfg.temp -gt 0) {
        $srvArgs += @('--temp', "$($cfg.temp)")
    }
    if ($null -ne $cfg.top_p) {
        $srvArgs += @('--top-p', "$($cfg.top_p)")
    }
    if ($null -ne $cfg.top_k) {
        $srvArgs += @('--top-k', "$($cfg.top_k)")
    }
    if ($null -ne $cfg.min_p -and ([string]$cfg.samplers) -match 'min_p') {
        $srvArgs += @('--min-p', "$($cfg.min_p)")
    }
}

$modelDir = Split-Path -Parent $effModelPath
$specLabel = 'none'

# Resolucion del modo especulativo (override al vuelo desde GUI o valor del preset)
$effSpec = if ($SpecMode -eq 'off') {
    'none'
} elseif ($SpecMode -eq 'code') {
    if ($cfg.type -eq 'moe') {
        if ($cfg.spec_type -eq 'draft-mtp') { 'draft-mtp' } else { 'none' }
    } else {
        'ngram-mod'
    }
} else {
    if ($cfg.spec_type) { [string]$cfg.spec_type } else { 'none' }
}

if ($SpecMode -eq 'auto' -and $cfg.use_draft) {
    $draft = $null
    if ($cfg.draft_file -and ([string]$cfg.draft_file).Trim().Length -gt 0) {
        $cand = Join-Path $modelDir ([string]$cfg.draft_file)
        if (Test-Path -LiteralPath $cand) { $draft = Get-Item -LiteralPath $cand }
    }
    if (-not $draft) {
        $draft = Get-ChildItem -LiteralPath $modelDir -Filter '*dflash*.gguf' -ErrorAction SilentlyContinue | Select-Object -First 1
    }
    if ($draft) {
        $srvArgs += @('-md', $draft.FullName)
        $dNgl = if ($null -ne $cfg.draft_ngl -and [int]$cfg.draft_ngl -ge 0) { [int]$cfg.draft_ngl } else { 99 }
        $srvArgs += @('-ngld', "$dNgl")
        if ($cfg.draft_kv_type_k) { $srvArgs += @('-ctkd', [string]$cfg.draft_kv_type_k) }
        if ($cfg.draft_kv_type_v) { $srvArgs += @('-ctvd', [string]$cfg.draft_kv_type_v) }
        if ($cfg.draft_ubatch -gt 0) { $srvArgs += @('--spec-draft-n-ubatch', "$($cfg.draft_ubatch)") }
        if ($cfg.draft_n_max -gt 0) { $srvArgs += @('--spec-draft-n-max', "$($cfg.draft_n_max)") }
        if ($effSpec -match 'draft-dflash2,ngram-mod') {
            $nMatch = if ($cfg.spec_ngram_match -and [int]$cfg.spec_ngram_match -gt 0) { [int]$cfg.spec_ngram_match } else { 16 }
            $nMin   = if ($cfg.spec_ngram_min -and [int]$cfg.spec_ngram_min -gt 0)   { [int]$cfg.spec_ngram_min }   else { 16 }
            $nMax   = if ($cfg.spec_ngram_max -and [int]$cfg.spec_ngram_max -gt 0)   { [int]$cfg.spec_ngram_max }   else { 32 }
            $srvArgs += @('--spec-type', 'draft-dflash2,ngram-mod', '--spec-ngram-mod-n-match', "$nMatch", '--spec-ngram-mod-n-min', "$nMin", '--spec-ngram-mod-n-max', "$nMax")
            $specLabel = "dflash2($($draft.Name),n=$($cfg.draft_n_max))+ngram-mod($nMatch/$nMin/$nMax)"
        } else {
            $specLabel = "dflash2($($draft.Name),n=$($cfg.draft_n_max))"
        }
    }
} elseif ($effSpec -eq 'draft-mtp') {
    $srvArgs += @('--spec-type', 'draft-mtp')
    $specLabel = 'draft-mtp'
} elseif ($effSpec -eq 'ngram-mod') {
    $nMatch = if ($cfg.spec_ngram_match -and [int]$cfg.spec_ngram_match -gt 0) { [int]$cfg.spec_ngram_match } else { 16 }
    $nMin   = if ($cfg.spec_ngram_min -and [int]$cfg.spec_ngram_min -gt 0)   { [int]$cfg.spec_ngram_min }   else { 16 }
    $nMax   = if ($cfg.spec_ngram_max -and [int]$cfg.spec_ngram_max -gt 0)   { [int]$cfg.spec_ngram_max }   else { 32 }
    $srvArgs += @('--spec-type', 'ngram-mod', '--spec-ngram-mod-n-match', "$nMatch", '--spec-ngram-mod-n-min', "$nMin", '--spec-ngram-mod-n-max', "$nMax")
    $specLabel = "ngram-mod($nMatch/$nMin/$nMax)"
} elseif ($effSpec -eq 'ngram-map-k4v') {
    $n = if ($cfg.spec_ngram_n -and [int]$cfg.spec_ngram_n -gt 0) { [int]$cfg.spec_ngram_n } else { 8 }
    $m = if ($cfg.spec_ngram_m -and [int]$cfg.spec_ngram_m -gt 0) { [int]$cfg.spec_ngram_m } else { 24 }
    $h = if ($cfg.spec_ngram_min_hits -and [int]$cfg.spec_ngram_min_hits -gt 0) { [int]$cfg.spec_ngram_min_hits } else { 2 }
    $srvArgs += @('--spec-type', 'ngram-map-k4v', '--spec-ngram-map-k4v-size-n', "$n", '--spec-ngram-map-k4v-size-m', "$m", '--spec-ngram-map-k4v-min-hits', "$h")
    $specLabel = "ngram-map-k4v($n/$m/h$h)"
} elseif ($effSpec -eq 'ngram-simple') {
    $n = if ($cfg.spec_ngram_n -and [int]$cfg.spec_ngram_n -gt 0) { [int]$cfg.spec_ngram_n } else { 8 }
    $m = if ($cfg.spec_ngram_m -and [int]$cfg.spec_ngram_m -gt 0) { [int]$cfg.spec_ngram_m } else { 12 }
    $h = if ($cfg.spec_ngram_min_hits -and [int]$cfg.spec_ngram_min_hits -gt 0) { [int]$cfg.spec_ngram_min_hits } else { 2 }
    $srvArgs += @('--spec-type', 'ngram-simple', '--spec-ngram-simple-size-n', "$n", '--spec-ngram-simple-size-m', "$m", '--spec-ngram-simple-min-hits', "$h")
    $specLabel = "ngram-simple($n/$m/h$h)"
}

if ($useVision) {
    $mmproj = $null
    if ($cfg.mmproj_file -and ([string]$cfg.mmproj_file).Trim().Length -gt 0) {
        $candMm = Join-Path $modelDir ([string]$cfg.mmproj_file)
        if (Test-Path -LiteralPath $candMm) { $mmproj = Get-Item -LiteralPath $candMm }
    }
    if (-not $mmproj) {
        $mmproj = Get-ChildItem -LiteralPath $modelDir -Filter '*mmproj*.gguf' -ErrorAction SilentlyContinue | Select-Object -First 1
    }
    if ($mmproj) {
        $srvArgs += @('--mmproj', $mmproj.FullName, '--no-mmproj-offload')
    } else {
        Write-Host "[AVISO] No se encontro archivo *mmproj*.gguf en $modelDir; iniciando sin vision."
    }
}

Write-Host "[$($cfg.id)] alias=$($cfg.alias) type=$($cfg.type) ctx=$($cfg.ctx) b=$batchSize ub=$($cfg.ubatch) kv=$($cfg.kv_type_k)/$($cfg.kv_type_v) lm=$loadMode spec=$specLabel t=$physThreads/$logThreads | http://127.0.0.1:$Port/v1"
& $Runner @srvArgs