# Qwen4 Launcher (`Qwen4.exe`) — `llama.cpp` Optimizado en Windows 11

Lanzador ultraligero en C# nativo (`~70 KB`, **0 MiB de VRAM**) y script de arranque (`bench/start_qwen4.ps1`) para ejecutar **Qwen4-35B-A3B** (`UD-IQ4_XS` y `UD-IQ3_XXS`, arquitectura híbrida recurrente `qwen4exp`) sobre `llama-server.exe` desde un SSD externo USB (`E:\IA`) a **85–112 tok/s**.

Toda la memoria técnica detallada (fórmulas de VRAM/RAM, pruebas descartadas y decisiones de arquitectura) está integrada directamente en la cabecera de [`src/Qwen4Launcher.cs`](src/Qwen4Launcher.cs) y los benchmarks históricos en [`bench/CONCLUSION_llama-server.md`](bench/CONCLUSION_llama-server.md).

## Hardware calibrado
- **CPU**: AMD Ryzen 7 9700X (Zen 5, 8 núcleos físicos / 16 hilos SMT, AVX-512 nativo, `ggml-cpu-zen4.dll`)
- **GPU**: NVIDIA GeForce RTX 5080 (`16.303 MiB` GDDR7, PCIe 5.0 x16, CUDA 13.5)
- **RAM**: 32 GB DDR5 (`31,1 GiB` utilizables)
- **Almacenamiento**: SSD USB 3.2 Gen 2 dedicado a IA (`E:\IA`) para ahorrar espacio y evitar escrituras/desgaste (TBW) en los SSD NVMe internos (`C:` y `D:`)

## Optimizaciones clave activas
1. **`--load-mode none` + `--moe-cache-mib 2048` + `--n-cpu-moe`**: carga secuencial única desde el USB al iniciar, 0 lecturas USB al chatear y caché LRU de 2 GB en VRAM con subida DMA por PCIe 5.0.
2. **Techo dinámico de `--cache-ram` (`1536 MiB` en `IQ4_XS` / `2560 MiB` en `IQ3_XXS`)**: evita superar los 31,1 GiB de RAM física y elimina las escrituras de paginación en `C:\pagefile.sys`.
3. **Checkpoints SSM recurrentes finos (`--ctx-checkpoints 16 --checkpoint-min-step 2048`)**: reduce los reprocesados tras ediciones o subagentes a `<1,8 s` usando la mitad de RAM que los 32 checkpoints por defecto.
4. **Hilos asimétricos Zen 5 (`-t 8 -tb 16 --prio 1`) + Escudo Win32 Anti-EcoQoS**: 8 núcleos físicos en generación 1-token, 16 hilos SMT en lectura de prompts largos y desactivación automática de *Efficiency Mode (Power Throttling)* de Windows 11 sobre `llama-server.exe`.
5. **Cadena rápida de *samplers* (`--samplers "top_k;top_p;min_p;temperature"` + `-bs`)**: recorta `~248.000` logits a `20` en el primer paso cuando la gramática de herramientas fuerza *sampling* en CPU.
6. **Sincronización de compactación con Hermes Agent y OpenCode**: ver [`docs/CLIENT_CONFIGS.md`](docs/CLIENT_CONFIGS.md).

## Compilar y sincronizar con GitHub
Ejecutar [`build.ps1`](build.ps1) recompila `Qwen4.exe` con el compilador nativo de Windows (`csc.exe`, sin necesitar Visual Studio) y sube automáticamente cualquier cambio al repositorio privado de GitHub:

```powershell
powershell -ExecutionPolicy Bypass -File E:\IA\build.ps1
```
