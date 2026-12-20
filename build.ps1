# build.ps1 - Compila LlamaLauncher.exe de forma segura (incluso si esta abierto) y sincroniza con GitHub
param(
    [string]$CommitMessage = ''
)

$ErrorActionPreference = 'Stop'
$Root = 'E:\IA'
$Csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$Src  = Join-Path $Root 'src\LlamaLauncher.cs'
$Ico  = Join-Path $Root 'LlamaLauncher.ico'
$Out  = Join-Path $Root 'LlamaLauncher.exe'
$Tmp  = Join-Path $Root 'LlamaLauncher.new.exe'
$Prev = Join-Path $Root 'LlamaLauncher.prev.exe'

Write-Host 'Compilando LlamaLauncher.exe...'
& $Csc /nologo /optimize+ /target:winexe /win32icon:"$Ico" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /out:"$Tmp" "$Src"
if ($LASTEXITCODE -ne 0) {
    throw "Error al compilar LlamaLauncher.cs (codigo $LASTEXITCODE)"
}

if (Test-Path $Prev) {
    Remove-Item $Prev -Force -ErrorAction SilentlyContinue
}
if (Test-Path $Out) {
    Move-Item $Out $Prev -Force
}
Move-Item $Tmp $Out -Force
Remove-Item $Prev -Force -ErrorAction SilentlyContinue
Write-Host "OK -> $Out actualizado."

$syncScript = Join-Path $Root 'auto-sync-git.ps1'
if (Test-Path $syncScript) {
    Write-Host 'Sincronizando cambios con GitHub...'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $syncScript -Message $CommitMessage
    Write-Host 'Sincronizacion completada.'
}
