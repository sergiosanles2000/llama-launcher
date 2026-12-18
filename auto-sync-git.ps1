# auto-sync-git.ps1 - Sincroniza automaticamente cambios del proyecto Qwen4 Launcher con GitHub privado
param(
    [string]$Message = ''
)

$ErrorActionPreference = 'SilentlyContinue'
$RepoRoot = 'E:\IA'

if (-not (Test-Path (Join-Path $RepoRoot '.git'))) {
    exit 0
}

Set-Location $RepoRoot

# Comprobar si hay cambios en los archivos permitidos por la lista blanca de .gitignore
$status = git status --porcelain 2>$null
if (-not $status -or $status.Trim().Length -eq 0) {
    # Aun sin cambios locales, si quedaron commits pendientes sin subir (p. ej. sin internet antes), subirlos
    $ahead = git rev-list --count '@{u}..HEAD' 2>$null
    if ($ahead -and [int]$ahead -gt 0) {
        git push origin main 2>$null | Out-Null
    }
    exit 0
}

git add -A 2>$null | Out-Null
$staged = git diff --cached --name-only 2>$null
if (-not $staged) {
    exit 0
}

if (-not $Message -or $Message.Trim().Length -eq 0) {
    $files = ($staged -join ', ')
    $stamp = Get-Date -Format 'yyyy-MM-dd HH:mm'
    $Message = "Auto-sync ($stamp): $files"
}

git commit -m $Message 2>$null | Out-Null
git push origin main 2>$null | Out-Null
