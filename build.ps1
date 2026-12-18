# build.ps1 - Compila Qwen4.exe de forma segura (incluso si esta abierto) y sincroniza con GitHub
param(
    [string]$CommitMessage = ''
)

$ErrorActionPreference = 'Stop'
$Root = 'E:\IA'
$Csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$Src  = Join-Path $Root 'src\Qwen4Launcher.cs'
$Ico  = Join-Path $Root 'Qwen4.ico'
$Out  = Join-Path $Root 'Qwen4.exe'
$Tmp  = Join-Path $Root 'Qwen4.new.exe'
$Prev = Join-Path $Root 'Qwen4.prev.exe'

Write-Host 'Compilando Qwen4.exe...'
& $Csc /nologo /optimize+ /target:winexe /win32icon:"$Ico" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"$Tmp" "$Src"
if ($LASTEXITCODE -ne 0) {
    throw "Error al compilar Qwen4Launcher.cs (codigo $LASTEXITCODE)"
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
