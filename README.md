# Llama Launcher (`LlamaLauncher.exe`) — `llama.cpp` Optimizado en Windows 11

Lanzador nativo en tema oscuro (C# 5.0, dirigido por `configs.json`, **0 MiB de VRAM**) para ejecutar **Muse Glimmer 1.5 30B `IQ4_XS`** (100 % GPU) y **Qwen4-35B-A3B `UD-IQ3_XXS`** (MoE + visión) sobre **`llama.cpp b13554` (CUDA 13.5, Clang 22.1.8)** desde el SSD USB externo `E:\IA`.

Toda la memoria técnica detallada (hardware, benchmarks A/B y pruebas descartadas) está en la cabecera de [`src/LlamaLauncher.cs`](src/LlamaLauncher.cs) y en [`CHANGELOG_MEMORIA.md`](CHANGELOG_MEMORIA.md).

## Hardware y optimizaciones clave
- **CPU**: AMD Ryzen 7 9700X (Zen 5, 8C/16T AVX-512) con hilos asimétricos `-t 8 -tb 16 --prio 1` + escudo Win32 Anti-EcoQoS (`NativeBoost`).
- **iGPU Offload (`bench/optimize_igpu_vram.ps1`)**: 544 ejecutables secundarios desviados a la iGPU **AMD Radeon(TM) Graphics** (`GpuPreference=1`), reduciendo el uso base de la RTX 5080 de **1.137 MiB → 546 MiB (−591 MiB liberados)**.
- **GPU**: NVIDIA GeForce RTX 5080 (Blackwell `sm_120`, 16.303 MiB GDDR7, `CUDA_VISIBLE_DEVICES=0`).
- **RAM**: 32 GB DDR5-6000 (`--cache-ram 2560` para evitar paginación en `C:\pagefile.sys`).
- **SSD USB `E:\IA`**: regla inviolable, todos los modelos GGUF viven exclusivamente en `E:\IA\models`.
- **Perfiles activos en `configs.json` (solo `128K` óptimos, `b13554`)**:
  - **Muse Glimmer 1.5 30B `IQ4_XS` (`muse-iq4-128k`, por defecto)**: `0` CPU, `ub256`, `KV q4_0`, `ngram-mod 16/16/32` → **53.4 t/s** prosa ES · **74.2 t/s** código · **2.451 t/s** prefill · **~620 MiB libres**.
  - **Qwen4-35B-A3B `UD-IQ3_XXS` (`qwen4-iq3-128k`)**: `nc17`, `moe-cache 2048`, `ub1024`, `KV q4_0`, visión en RAM → **88.7 / 95.4 t/s** (**94.5 t/s** @ 15K) · **2.278 t/s** prefill · **~1.175 MiB libres**.

## Compilar y sincronizar con GitHub
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File E:\IA\build.ps1 -CommitMessage "descripcion"
```
