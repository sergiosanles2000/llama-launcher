# Llama Launcher (`LlamaLauncher.exe`) — `llama.cpp` Optimizado en Windows 11

Lanzador nativo en tema oscuro (C# 5.0, dirigido por `configs.json`, **0 MiB de VRAM**) para ejecutar **Muse Glimmer 1.5 30B `IQ4_XS`** (100 % GPU) y **Qwen4-35B-A3B `UD-IQ3_XXS`** (MoE + visión) sobre **`llama.cpp b13554` (CUDA 13.5, Clang 22.1.8)** desde el SSD USB externo `E:\IA`.

Toda la memoria técnica detallada (hardware, benchmarks A/B y pruebas descartadas) está en la cabecera de [`src/LlamaLauncher.cs`](src/LlamaLauncher.cs) y en [`CHANGELOG_MEMORIA.md`](CHANGELOG_MEMORIA.md).

## Hardware y optimizaciones clave
- **CPU**: AMD Ryzen 7 9700X (Zen 5, 8C/16T AVX-512) con hilos asimétricos `-t 8 -tb 16 --prio 1` + escudo Win32 Anti-EcoQoS (`NativeBoost`).
- **iGPU Offload (`bench/optimize_igpu_vram.ps1`)**: 544 ejecutables secundarios desviados a la iGPU **AMD Radeon(TM) Graphics** (`GpuPreference=1`), reduciendo el uso base de la RTX 5080 de **1.137 MiB → 546 MiB (−591 MiB liberados)**.
- **GPU**: NVIDIA GeForce RTX 5080 (Blackwell `sm_120`, 16.303 MiB GDDR7, `CUDA_VISIBLE_DEVICES=0`).
- **RAM**: 32 GB DDR5-6000 (`--cache-ram 2560` para evitar paginación en `C:\pagefile.sys`).
- **SSD USB `E:\IA`**: regla inviolable, todos los modelos GGUF viven exclusivamente en `E:\IA\models`.
- **Muse Glimmer 1.5 30B `IQ4_XS` (`b13554`, `100 % GPU`, KV `q4_0` = solo `234 MiB / 64K`)**:
  - **`192K` Recomendado Hermes (`0` CPU, `ub256`, `ngram-mod 16/16/32`)**: **48.1 t/s** prosa ES · **73.6 t/s** código · **91K tok @ 2.066 t/s prefill / 41.1 t/s gen** · **~350 MiB libres**.
  - **`256K` Masivo (`ffn2` CPU) / `384K` Extremo (`ffn4` CPU)**: para sesiones y repositorios enormes.
  - **`128K` TURBO DFlash-2 (`0` CPU, `dflash-ffnQ2` 951 MiB + `ngram-mod`)**: **56.1 t/s** prosa ES · **115.8 t/s** código (sin pérdida de calidad).

## Compilar y sincronizar con GitHub
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File E:\IA\build.ps1 -CommitMessage "descripcion"
```
