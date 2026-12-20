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

# Mantener sincronizado el acceso directo del escritorio (C:\Users\gamep\Desktop\Llama Launcher.lnk)
try {
    $desktop = [Environment]::GetFolderPath('Desktop')
    if ($desktop -and (Test-Path -LiteralPath $desktop)) {
        $oldLnks = @('llama cpp launcher.lnk')
        foreach ($oldName in $oldLnks) {
            $oldPath = Join-Path $desktop $oldName
            if (Test-Path -LiteralPath $oldPath) {
                Remove-Item -LiteralPath $oldPath -Force -ErrorAction SilentlyContinue
            }
        }
        $qwenLnks = Get-ChildItem -LiteralPath $desktop -Filter 'Qwen4*.lnk' -ErrorAction SilentlyContinue
        foreach ($ql in $qwenLnks) {
            Remove-Item -LiteralPath $ql.FullName -Force -ErrorAction SilentlyContinue
        }

        $lnkPath = Join-Path $desktop 'Llama Launcher.lnk'
        $sh = New-Object -ComObject WScript.Shell
        $sc = $sh.CreateShortcut($lnkPath)
        $sc.TargetPath = $Out
        $sc.WorkingDirectory = $Root
        $sc.IconLocation = "$Ico,0"
        $sc.Description = 'Llama Launcher — RTX 5080 (llama.cpp b13554)'
        $sc.Save()
        Write-Host "Acceso directo actualizado -> $lnkPath"
        Start-Process -FilePath 'ie4uinit.exe' -ArgumentList '-show' -WindowStyle Hidden -ErrorAction SilentlyContinue | Out-Null
    }
} catch {
    Write-Host "AVISO: no se pudo actualizar el acceso directo del escritorio: $($_.Exception.Message)"
}

$syncScript = Join-Path $Root 'auto-sync-git.ps1'
if (Test-Path $syncScript) {
    Write-Host 'Sincronizando cambios con GitHub...'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $syncScript -Message $CommitMessage
    Write-Host 'Sincronizacion completada.'
}
