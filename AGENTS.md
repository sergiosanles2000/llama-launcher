# Reglas del proyecto Qwen4 Launcher (`E:\IA`)

Cada vez que modifiques cualquier archivo de este proyecto (`src/Qwen4Launcher.cs`, `bench/start_qwen4.ps1`, `bench/CONCLUSION_llama-server.md`, `chat.html`, `README.md`, `docs/*.md`):

1. Lee antes la cabecera técnica de `E:\IA\src\Qwen4Launcher.cs` para respetar el presupuesto de VRAM (16 GB RTX 5080) y RAM (32 GB DDR5) y no reintroducir opciones descartadas.
2. Si modificaste `src/Qwen4Launcher.cs`, recompila ejecutando `powershell -ExecutionPolicy Bypass -File E:\IA\build.ps1` (usa sintaxis compatible con C# 5.0 para `Framework64\v4.0.30319\csc.exe`).
3. **Sincronización automática obligatoria con Git**: tras cualquier cambio o mejora en el proyecto, ejecuta siempre `powershell -ExecutionPolicy Bypass -File E:\IA\auto-sync-git.ps1` (o `git add -A`, `git commit` descriptivo y `git push`) para que quede respaldado automáticamente en el repositorio privado de GitHub.
