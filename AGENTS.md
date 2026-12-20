# Reglas del proyecto Llama Launcher (`E:\IA`)

Cada vez que modifiques cualquier archivo de este proyecto (`src/LlamaLauncher.cs`, `configs.json`, `bench/start_llama.ps1`, `bench/optimize_igpu_vram.ps1`, `chat.html`, `README.md`, `docs/*.md`, `CHANGELOG_MEMORIA.md`):

1. Lee antes la cabecera técnica de `E:\IA\src\LlamaLauncher.cs` y `E:\IA\CHANGELOG_MEMORIA.md` para respetar el presupuesto de VRAM (16 GB RTX 5080) y RAM (32 GB DDR5), la regla inviolable de mantener los modelos en `E:\IA\models`, y no reintroducir opciones descartadas.
2. Si modificaste `src/LlamaLauncher.cs`, recompila ejecutando `powershell -NoProfile -ExecutionPolicy Bypass -File E:\IA\build.ps1` (sintaxis estricta C# 5.0 para `Framework64\v4.0.30319\csc.exe`).
3. **Acceso directo del escritorio**: mantén siempre sincronizado `C:\Users\gamep\Desktop\Llama Launcher.lnk` (`TargetPath = E:\IA\LlamaLauncher.exe`, `WorkingDirectory = E:\IA`, `IconLocation = E:\IA\LlamaLauncher.ico,0`); `build.ps1` lo actualiza y limpia nombres antiguos (`llama cpp launcher.lnk`, `Qwen4*.lnk`) automáticamente.
4. **Sincronización automática obligatoria con Git**: tras cualquier cambio, ejecuta siempre `powershell -NoProfile -ExecutionPolicy Bypass -File E:\IA\auto-sync-git.ps1` para respaldar en el repositorio privado de GitHub.
