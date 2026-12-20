<#
.SYNOPSIS
    Desvia apps secundarias, navegadores, WebView2, IDEs/frontends y utilidades de Windows a la iGPU
    AMD Radeon (GpuPreference=1) y fija IA/juegos en la RTX 5080 (GpuPreference=2) para liberar VRAM.
#>
param(
    [switch]$RestartBackgroundHogs
)

$ErrorActionPreference = 'Continue'
$RegPath = 'HKCU:\Software\Microsoft\DirectX\UserGpuPreferences'

function Get-VramUsedMiB {
    try {
        $out = & nvidia-smi --query-gpu=memory.used --format=csv,noheader,nounits 2>$null
        if ($out) {
            return [int](($out | Select-Object -First 1).Trim())
        }
    } catch {}
    return -1
}

function Set-GpuPref {
    param(
        [string]$ExePath,
        [int]$Pref
    )
    if ([string]::IsNullOrWhiteSpace($ExePath)) { return $false }
    if (-not (Test-Path -LiteralPath $ExePath)) { return $false }

    $current = ''
    try {
        $prop = Get-ItemProperty -LiteralPath $RegPath -Name $ExePath -ErrorAction SilentlyContinue
        if ($null -ne $prop) {
            $current = [string]$prop.$ExePath
        }
    } catch {}

    # Preservar flags existentes (AutoHDREnable, SwapEffectUpgradeEnable, AppStatus, etc.)
    $parts = @()
    if (-not [string]::IsNullOrWhiteSpace($current)) {
        foreach ($tok in ($current -split ';')) {
            $t = $tok.Trim()
            if ($t.Length -gt 0 -and $t -notmatch '^GpuPreference=') {
                $parts += $t
            }
        }
    }
    $parts += "GpuPreference=$Pref"
    $newVal = ($parts -join ';') + ';'

    if ($current -eq $newVal) { return $false }

    if (-not (Test-Path -LiteralPath $RegPath)) {
        New-Item -Path $RegPath -Force | Out-Null
    }
    Set-ItemProperty -LiteralPath $RegPath -Name $ExePath -Value $newVal -Type String -Force | Out-Null
    return $true
}

function Add-ExistingFiles {
    param(
        [System.Collections.Generic.HashSet[string]]$Set,
        [string[]]$Paths
    )
    foreach ($p in $Paths) {
        if ($p -and (Test-Path -LiteralPath $p)) {
            [void]$Set.Add($p)
        }
    }
}

function Add-FolderExes {
    param(
        [System.Collections.Generic.HashSet[string]]$Set,
        [string]$Folder,
        [string]$Filter = '*.exe',
        [switch]$Recurse
    )
    if (-not (Test-Path -LiteralPath $Folder)) { return }
    $items = if ($Recurse) {
        Get-ChildItem -LiteralPath $Folder -Filter $Filter -File -Recurse -ErrorAction SilentlyContinue
    } else {
        Get-ChildItem -LiteralPath $Folder -Filter $Filter -File -ErrorAction SilentlyContinue
    }
    foreach ($item in $items) {
        if ($item.Name -notmatch '(?i)unins|uninstall|setup|crashpad|updater|helper_installer') {
            [void]$Set.Add($item.FullName)
        }
    }
}

$vramBefore = Get-VramUsedMiB

# --- Listas de ejecutables ---
$igpuSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
$dgpuSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

# 1) ALTO RENDIMIENTO (RTX 5080, GpuPreference=2): IA local y juegos
Add-ExistingFiles $dgpuSet @(
    'E:\IA\bench\runner\llama-server.exe',
    'C:\Program Files\Comfy Desktop\Comfy Desktop.exe',
    'C:\Program Files\LM Studio\LM Studio.exe',
    'C:\Users\gamep\AppData\Local\Programs\Ollama\ollama.exe',
    'C:\Program Files\Upscayl\Upscayl.exe',
    'C:\Program Files\Krita (x64)\bin\krita.exe',
    'C:\Users\gamep\AppData\Local\ACE Music\acemusic.exe'
)

# Juegos en D:\Juegos\ (evitando instaladores/launchers de sistema si son ligeros, pero manteniendo ejecutables principales)
if (Test-Path -LiteralPath 'D:\Juegos') {
    $gameExes = Get-ChildItem -LiteralPath 'D:\Juegos' -Filter '*.exe' -File -Recurse -ErrorAction SilentlyContinue |
        Where-Object {
            $_.Name -notmatch '(?i)unins|redist|vcredist|dxsetup|crash|report|updater|helper|setup|easyanticheat|battleye|activation' -and
            $_.FullName -notmatch '(?i)\\_CommonRedist\\|\\DirectX\\|\\Support\\|\\Riot Client\\' -and
            $_.Length -gt 2MB
        }
    foreach ($g in $gameExes) {
        [void]$dgpuSet.Add($g.FullName)
    }
}

# Respetar y reforzar cualquier juego ya presente en el registro con AutoHDREnable o ruta D:\Juegos
if (Test-Path -LiteralPath $RegPath) {
    $existingProps = Get-ItemProperty -LiteralPath $RegPath -ErrorAction SilentlyContinue
    if ($existingProps) {
        foreach ($prop in $existingProps.PSObject.Properties) {
            if ($prop.Name -match '^PS|^DirectXUserGlobalSettings') { continue }
            $val = [string]$prop.Value
            if ($prop.Name -match '^D:\\Juegos\\' -and (Test-Path -LiteralPath $prop.Name)) {
                [void]$dgpuSet.Add($prop.Name)
            } elseif ($val -match 'AutoHDREnable=' -and (Test-Path -LiteralPath $prop.Name)) {
                [void]$dgpuSet.Add($prop.Name)
            }
        }
    }
}

# 2) AHORRO DE ENERGIA / iGPU AMD RADEON (GpuPreference=1): Apps secundarias
# Lanzador propio
Add-ExistingFiles $igpuSet @(
    'E:\IA\LlamaLauncher.exe',
    'E:\IA\Qwen4.exe'
)

# Navegadores y WebView2 (escaneo dinamico de versiones)
Add-ExistingFiles $igpuSet @(
    'C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe',
    'C:\Program Files\Google\Chrome\Application\chrome.exe',
    'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
    'C:\Program Files\Microsoft\Edge\Application\msedge.exe'
)
foreach ($wvRoot in @(
    'C:\Program Files (x86)\Microsoft\EdgeWebView\Application',
    'C:\Program Files\Microsoft\EdgeWebView\Application'
)) {
    if (Test-Path -LiteralPath $wvRoot) {
        $wvExes = Get-ChildItem -LiteralPath $wvRoot -Filter 'msedgewebview2.exe' -File -Recurse -ErrorAction SilentlyContinue
        foreach ($w in $wvExes) { [void]$igpuSet.Add($w.FullName) }
    }
}

# Monitores, RGB, perifericos y bandeja del sistema
Add-ExistingFiles $igpuSet @(
    'C:\Program Files\NZXT CAM\NZXT CAM.exe',
    'C:\Program Files\GIGABYTE\Control Center\GCC.exe',
    'C:\Program Files\GIGABYTE\Control Center\LaunchGCC.exe',
    'C:\Program Files\Turtle Beach Swarm II\Turtle Beach Swarm II.exe',
    'C:\Program Files (x86)\Reaper 820\uRage.exe',
    'C:\Program Files\Riot Vanguard\vgtray.exe',
    'C:\Program Files\CrystalDiskInfo\DiskInfo64.exe',
    'D:\LibreHardwareMonitor\LibreHardwareMonitor.exe',
    'D:\WizTree\WizTree64.exe',
    'D:\cpu-z_3.01-en\cpuz_x64.exe'
)
Add-FolderExes $igpuSet 'C:\Program Files\LGHUB' -Recurse

# Comunicacion, descargas, VPN y utilidades
Add-ExistingFiles $igpuSet @(
    "$env:LOCALAPPDATA\Discord\Discord.exe",
    "$env:LOCALAPPDATA\Microsoft\OneDrive\OneDrive.exe"
)
if (Test-Path -LiteralPath "$env:LOCALAPPDATA\Discord") {
    $discExes = Get-ChildItem -LiteralPath "$env:LOCALAPPDATA\Discord" -Filter 'Discord.exe' -File -Recurse -ErrorAction SilentlyContinue
    foreach ($d in $discExes) { [void]$igpuSet.Add($d.FullName) }
}
Add-FolderExes $igpuSet 'C:\Program Files\Proton\VPN' -Recurse
Add-FolderExes $igpuSet 'C:\Program Files\qBittorrent'
Add-FolderExes $igpuSet 'C:\Program Files\FileZilla FTP Client'

# Frontends / IDEs (Electron/Chromium/WebView2 consumen cientos de MiB VRAM; la inferencia IA va en llama-server.exe)
Add-ExistingFiles $igpuSet @(
    "$env:LOCALAPPDATA\Programs\ai.opencode.desktop\opencode-desktop.exe",
    "$env:LOCALAPPDATA\Programs\Microsoft VS Code\Code.exe",
    "$env:LOCALAPPDATA\Programs\antigravity\Antigravity.exe",
    "$env:LOCALAPPDATA\Programs\Antigravity IDE\Antigravity IDE.exe",
    "$env:LOCALAPPDATA\Google\Gemini\Gemini.exe",
    "$env:LOCALAPPDATA\Google\Gemini\GeminiAppLauncher.exe",
    'C:\Program Files\Qwen\Qwen.exe',
    "$env:LOCALAPPDATA\Programs\OpenBot\OpenBot.exe",
    "$env:LOCALAPPDATA\Programs\AceDeck\AceDeck.exe",
    "$env:LOCALAPPDATA\ACE Music\acemusic-desktop.exe",
    "$env:LOCALAPPDATA\Programs\Device Optical Aid\Device Optical Aid.exe"
)
Add-FolderExes $igpuSet "$env:LOCALAPPDATA\Programs\ArtCraft" -Recurse
Add-FolderExes $igpuSet "$env:USERPROFILE\eclipse" -Filter 'eclipse.exe' -Recurse

# PowerToys UI
Add-ExistingFiles $igpuSet @("$env:LOCALAPPDATA\PowerToys\PowerToys.exe")
Add-FolderExes $igpuSet "$env:LOCALAPPDATA\PowerToys\WinUI3Apps"

# Apps Windows / SystemApps
$sysAppPatterns = @(
    'C:\WINDOWS\SystemApps\*\SearchHost.exe',
    'C:\WINDOWS\SystemApps\*\CrossDeviceResume.exe',
    'C:\WINDOWS\SystemApps\*\TextInputHost.exe',
    'C:\WINDOWS\SystemApps\*\StartMenuExperienceHost.exe',
    'C:\WINDOWS\SystemApps\*\ShellExperienceHost.exe'
)
foreach ($pat in $sysAppPatterns) {
    $hits = Get-Item -Path $pat -ErrorAction SilentlyContinue
    foreach ($h in $hits) { [void]$igpuSet.Add($h.FullName) }
}

# Apps MSIX (resolver ruta real via Get-AppxPackage)
$appxNames = @(
    'NousResearchInc.HermesAgent',
    '28017CharlesMilette.TranslucentTB',
    'MicrosoftWindows.Client.WebExperience',
    'Microsoft.StartExperiencesApp',
    'Microsoft.WidgetsPlatformRuntime',
    'MSTeams',
    'Microsoft.YourPhone',
    'Microsoft.Windows.Photos',
    'Microsoft.OneDrive.Photos'
)
foreach ($pkgName in $appxNames) {
    $pkgs = Get-AppxPackage -Name $pkgName -ErrorAction SilentlyContinue
    foreach ($pkg in $pkgs) {
        if ($pkg.InstallLocation -and (Test-Path -LiteralPath $pkg.InstallLocation)) {
            $exes = Get-ChildItem -LiteralPath $pkg.InstallLocation -Filter '*.exe' -File -Recurse -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -notmatch '(?i)unins|crash|updater|setup|server|python|node' }
            foreach ($e in $exes) {
                [void]$igpuSet.Add($e.FullName)
            }
        }
    }
}

# Evitar conflictos: dGPU tiene prioridad si alguna ruta cayera en ambos conjuntos
foreach ($d in @($dgpuSet)) {
    [void]$igpuSet.Remove($d)
}

$changedIgpu = 0
$changedDgpu = 0

foreach ($p in $igpuSet) {
    if (Set-GpuPref -ExePath $p -Pref 1) { $changedIgpu++ }
}
foreach ($p in $dgpuSet) {
    if (Set-GpuPref -ExePath $p -Pref 2) { $changedDgpu++ }
}

Write-Host "Registradas en iGPU Radeon (GpuPreference=1): $($igpuSet.Count) apps ($changedIgpu actualizadas)."
Write-Host "Registradas en RTX 5080    (GpuPreference=2): $($dgpuSet.Count) apps ($changedDgpu actualizadas)."

if ($RestartBackgroundHogs) {
    Write-Host 'Reiniciando procesos secundarios seguros para moverlos a la iGPU...'
    $toRelaunch = @()
    $relaunchMap = @{
        'NZXT CAM'      = 'C:\Program Files\NZXT CAM\NZXT CAM.exe'
    }

    # Guardar si TranslucentTB estaba abierto (MSIX)
    $ttbRunning = $null -ne (Get-Process -Name 'TranslucentTB' -ErrorAction SilentlyContinue)
    foreach ($k in $relaunchMap.Keys) {
        if (Get-Process -Name $k -ErrorAction SilentlyContinue) {
            if (Test-Path -LiteralPath $relaunchMap[$k]) {
                $toRelaunch += $relaunchMap[$k]
            }
        }
    }

    # SOLO procesos de fondo seguros (NUNCA Antigravity, language_server, brave, chrome, Code, opencode-desktop, Hermes, explorer, dwm ni juegos)
    $safeTargets = @(
        'NZXT CAM',
        'TranslucentTB',
        'WidgetBoard',
        'WidgetService',
        'MicrosoftStartFeedProvider',
        'SearchHost',
        'CrossDeviceResume',
        'StartMenuExperienceHost',
        'TextInputHost'
    )
    foreach ($name in $safeTargets) {
        $procs = Get-Process -Name $name -ErrorAction SilentlyContinue
        foreach ($p in $procs) {
            try {
                Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            } catch {}
        }
    }

    Start-Sleep -Seconds 1

    # Relanzar NZXT CAM / TranslucentTB para que vuelvan a correr ya en iGPU
    foreach ($exe in $toRelaunch) {
        try {
            Start-Process -FilePath $exe -WindowStyle Minimized | Out-Null
        } catch {}
    }
    if ($ttbRunning) {
        try {
            Start-Process 'shell:AppsFolder\28017CharlesMilette.TranslucentTB_v826wp6bftszj!TranslucentTB' | Out-Null
        } catch {}
    }

    Start-Sleep -Seconds 3
}

$vramAfter = Get-VramUsedMiB
if ($vramBefore -ge 0 -and $vramAfter -ge 0) {
    $delta = $vramBefore - $vramAfter
    Write-Host "VRAM RTX 5080: antes=$vramBefore MiB | despues=$vramAfter MiB | liberado=$delta MiB"
}
