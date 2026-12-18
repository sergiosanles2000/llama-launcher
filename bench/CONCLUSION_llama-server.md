# A/B llama-server vs Ollama — Qwen4 35B-A3B (Q4_K_M, sin cambiar quant)

## Veredicto
La config del foro **sí funciona**, pero no por los flags que parecían (KV q8_0,
`--no-mmproj-offload`), sino por la **caché de expertos MoE** (`--moe-cache-mib`)
con un reparto manual de capas (`--n-cpu-moe`). Resultado: **92–97 tok/s** frente
a 46–53 de Ollama. No llega a 100+, pero se queda cerca.

## Qué estaba mal en el primer intento
`-ngl 999 --fit on --moe-cache-mib 2048` provocó oversubscription:
`CUDA0 model buffer = 20695 MiB` en una GPU de 16 GB → 1,5 tok/s (thrashing PCIe).

## Ollama no puede replicar esta velocidad (investigado dic 2026)
Fuentes: PR ollama#16688 (cerrado), issue #11772, docs llama.cpp `moe-cache.md`,
benchmark RTX 3060 de InsiderLLM.

- Ollama **no expone** `n-cpu-moe` en API, Modelfile ni entorno. El PR que lo
  añadía fue rechazado: "debe ser automático, no configurable".
- Vía `LLAMA_ARG_N_CPU_MOE` (el entorno se hereda): funciona, pero al fijarlo
  el *fit step* de llama.cpp se desactiva y el resto del modelo va entero a
  GPU → oversubscription. Medido: 31–52 tok/s, peor que su automático.
- `LLAMA_ARG_MOE_CACHE_MIB=2048` + `LLAMA_ARG_FIT_TARGET=2600` (dejar hueco a
  la caché) sí entra y mejora: **57,4 tok/s** a 27k (frente a ~50). Es el techo
  real de Ollama, porque su reparto deja pocos expertos en GPU.
- `--moe-cache-cpu-share 0.8` en llama-server **empeora** aquí (77–82 vs 96):
  la GPU sube expertos más rápido de lo que la CPU los calcula.

Conclusión: la velocidad no depende del quant ni del modelo, sino de poder
fijar el reparto `--n-cpu-moe` + caché, y solo llama-server lo permite.

## Uso real (192k de contexto): profundidades largas
| Prompt real | Ollama 192k | llama-server (foro) | Ganancia |
|------------:|------------:|--------------------:|---------:|
| ~54k   | 55–59 tok/s | **81,1** | +40 % |
| ~102k  | 57 tok/s    | **65,8** | +15 % |
| ~180k  | ~50 tok/s   | **50,9** (a 149k) | ~0 % |

Prefill a 54k: 1 550 tok/s; a 108k: 1 380 tok/s. El contexto configurado
sigue siendo 196 608 en ambos motores; "27k/54k/108k" son tamaños de prompt.

## Ollama con flags MoE por variable de entorno (probado y descartado)
```
LLAMA_ARG_N_CPU_MOE=26
LLAMA_ARG_MOE_CACHE_MIB=2048
```
Ollama lanza el runner heredando el entorno (confirmado: los flags existen como
`LLAMA_ARG_*`), pero suma su propio reparto automático y se pisa:
prefill 349 tok/s, 31,4 tok/s, GPU al 89 % y VRAM al límite. Peor que su
configuración por defecto. No es una vía viable sin controlar el reparto.

## Configuración óptima medida (192k, KV q8_0, mmproj, Q4_K_M)
```
-ngl 99 --n-cpu-moe 26 --fit off --load-mode none
--moe-cache-mib 2048
-c 196608 -np 1 --cache-type-k q8_0 --cache-type-v q8_0
--flash-attn on -b 512 -ub 512 --jinja
--mmproj <blob> --no-mmproj-offload
```
- VRAM: ~15,3 GB usados, ~0,7 GB libres
- Carga: ~79 s
- Prefill 27k: ~1 550 tok/s
- Generación 27k: **91,8 tok/s (frío) / 96,6 tok/s (caliente)**

## Barrido completo (gen a 27k, tok/s)
| ncmoe | moe-cache | frío | caliente | VRAM usada |
|------:|----------:|-----:|---------:|-----------:|
| 26 | 0     | 51,1 | —    | 13 436 MiB |
| 24 | 0     | 55,3 | —    | 14 780 MiB |
| 23 | 0     | 52,8 | —    | 14 800 MiB (capa partida) |
| 24 | 1024  | 75,2 | 81,9 | 15 173 MiB |
| **26** | **2048** | **91,8** | **96,6** | **15 267 MiB** |
| 27 | 3072  | 62,3 | 83,2 | 15 786 MiB (presión) |
| 30 | 4096  | 78,2 | 89,0 | 15 305 MiB |

Lectura: con pocos expertos residentes manda el ancho de banda de RAM; a partir
de ~1 GB de caché el hit rate de expertos calientes domina. Hay un punto dulce
en 26 capas CPU + 2 GB de caché; pasarse deja la VRAM al límite y baja.

## Notas
- El modelo es híbrido (`recurrent_layers[41]`): solo 1 capa con KV completo.
  Por eso 192k de KV ocupa ~1 GB y el cuello es el peso de los expertos.
- En uso real con prompts variados el hit rate será menor que en este bench
  (que repite el mismo texto base); espera entre 75 y 96 tok/s.
- Ollama y llama-server no conviven: ambos quieren la VRAM.
- Arranque: `E:\IA\bench\start_llama_server.ps1` (endpoint OpenAI en /v1).

## Ollama (referencia, sigue válido y más integrado)
192k, keep-alive 24 h, 72 % CPU / 28 % GPU, ~46–53 tok/s, sin flags manuales.

---

# Sesión 2026-12-08: MTP y KV q4_0 (4 reps, mismo rig)

El cuello real es la **CPU** (25–26 capas de expertos), no la GPU. Eso cambia
qué palancas sirven.

## MTP / decodificación especulativa: DESCARTADO
`--spec-type draft-mtp --spec-draft-n-max 2` a 40k, ncmoe 26, caché 2048:
aceptación 0,71 en posición 1 (media 1,71 tokens), pero **51,8–67,1 tok/s**
frente a 69,4–85,8 sin MTP. Verificar 2 tokens triplica el trabajo de los
expertos en CPU: se ganan 0,7 pasos y se pagan 2. Solo compensa con el modelo
entero en VRAM (5090/B200). No volver a probarlo en este equipo.

## Ganancia real: KV q4_0 → libera VRAM para ubatch 2048
| Config (192k, 27k de prompt) | Prefill tok/s | Generación tok/s |
|---|---:|---:|
| q8_0 KV, ub 512, caché 2048, ncmoe 26 (anterior) | 1 536–1 571 | 91,8 / 96,6 |
| q8_0 KV, ub 2048, caché 2048, ncmoe 26 | 321–738 | 45–55 (sin VRAM) |
| q4_0 KV, caché 3072, ub 2048, ncmoe 26 | 1 609–2 490 | 71,5 / 73,6 |
| q4_0 KV, caché 2048, ub 2048, ncmoe 26 | 2 988–3 919 | 85,9 / 101,3 / 96,7 / 98,4 |
| **q4_0 KV, caché 2048, ub 2048, ncmoe 25 + visión** | **2 886–3 637** | **59,9 / 112,4 / 102,7** |

Lectura: el KV q4_0 ahorra ~1,3 GB a 192k y eso permite `-ub 2048`, que
**más que duplica el prefill**. `--n-cpu-moe 25` (una capa menos en CPU) sube
la generación en caliente a 103–112 tok/s; el primer turno tras cargar es más
frío (~60) porque la caché de expertos aún no está templada.

## Config final (verificada)
```
-ngl 99 --n-cpu-moe 26 --fit off --load-mode none --moe-cache-mib 2048
-c 196608 -np 1 --cache-type-k q4_0 --cache-type-v q4_0
--flash-attn on -b 2048 -ub 2048 -bs --jinja --alias qwen4-35b-a3b
--mmproj <blob> --no-mmproj-offload
```
- `ncmoe 26` (por defecto en el lanzador): 15 435→15 267 MiB, ~1 GB libre,
  85,9 / 101,3 / 96,7 / 98,4 tok/s, prefill 2 988–3 919.
- `ncmoe 25` (más rápido, solo con el navegador cerrado): 15 435 MiB, 543 MiB
  libres, 59,9 / 112,4 / 102,7 tok/s. Con Brave + OpenCode + Hermes abiertos
  llegó a OOM de CUDA, por eso no es el valor por defecto.

Arranque: `E:\IA\bench\start_qwen4.ps1 [-Ncmoe 25] [-NoVision]`.
Banco: `E:\IA\bench\bench_mtp.py`.

## Ollama: no se puede replicar (medido el 2026-12-08)
| Config Ollama (192k, prompt 22-27k) | Prefill | Generación |
|---|---:|---:|
| `qwen4:35b-a3b` tal cual (KV q4_0) | 470 | **18,6** |
| + `PARAMETER num_batch 2048` | 1 114 | 25,9 |
| + `LLAMA_ARG_N_CPU_MOE=25` + `LLAMA_ARG_MOE_CACHE_MIB=2048` | 185 | **6,6** (100 % GPU, oversubscription) |
| + `LLAMA_ARG_N_CPU_MOE=25` + `num_batch 2048` | — | HTTP 500 (sin VRAM) |

Confirmado el diagnóstico anterior: al fijar `n-cpu-moe` por entorno, el *fit
step* de Ollama se desactiva y manda todo a GPU → 6,6 tok/s. Ollama no expone
`--moe-cache-cpu-share` ni control del reparto, así que su techo aquí es ~26.
La vía buena es llama-server como endpoint OpenAI en 8080 y registrarlo como
provider en OpenCode (`llama/qwen4-35b-a3b`) y en Hermes (`providers.llama`).

## Pendiente / no probado
- Actualizar a master ≥ 2026-12-08: fusiones #33707 y #33868 (+3–4 %) y `-bs`
  estable.
- 32 GB de RAM obligan a que la tabla n-gram (13,4 GB) viva en SSD y a que el
  sistema pague presión de página. 2×32 GB DDR5-6000 quitaría esos accesos.
- `--moe-cache-mib 2816` con q4_0: probado, 82,0 / 95,2 → no mejora al 25/2048.
- `--moe-cache-cpu-share` ya se descartó en la sesión anterior (0,8 empeora).


---

# Sesión 2026-12-09: contexto y hilos

## Hilos y prioridad (192K, ncmoe 26, prompt ~19,5k tokens)
| Config | Prefill med (tok/s) | Gen med (tok/s) | Gen máx (tok/s) | VRAM libre |
|---|---:|---:|---:|---:|
| Base (por defecto: `-t -1 -tb -1`) | 2 676,0 | 78,66 | 80,81 | 1 010 MiB |
| `-t 8 -tb 16` | 2 668,0 | 80,22 (+2,0 %) | 81,06 | 1 005 MiB |
| `-t 8 -tb 8` | 2 663,6 | 79,80 (+1,4 %) | 81,09 | 1 005 MiB |
| `-t 7 -tb 16` | 2 662,1 | 79,25 (+0,7 %) | 81,70 | 1 005 MiB |
| `-t 8 -tb 16 --prio 2 --poll 100` | 2 646,1 | 78,58 (-0,1 %) | 80,90 | 988 MiB |

Ninguna combinación supera el +3 % en generación respecto al valor por defecto, así que se mantienen los hilos por defecto.

## Coste de memoria KV y buffer de cómputo
- **KV cache + KV indexer (q4_0)**: **450 MiB por cada 64K** (`360 MiB` de atención q4_0 + `90 MiB` de KV indexer).
  - 192K: 1 350 MiB | 256K: 1 800 MiB | 384K: 2 700 MiB | 512K: 3 600 MiB | 1M: 7 200 MiB.
- **Buffer de cómputo CUDA0 (`sched_reserve`)**: con `-b 2048 -ub 2048` crece **+577,25 MiB por cada 64K** (`2 145 MiB` a 192K → `2 722 MiB` a 256K → `3 877 MiB` a 384K → `5 031 MiB` a 512K → `7 697 MiB` a 1M). Reduciendo a `-b 512 -ub 512`, el buffer de cómputo baja drásticamente (`~1 565 MiB` en 512K y `4 131 MiB` en 1M), lo que permite desbloquear 512K y el contexto nativo completo de **1M (1 048 576)** en 16 GB de VRAM.

## Barrido completo de contextos (prompt 25 852 tokens, KV q4_0, visión activa)
| Etiqueta | ctx | ncmoe | moe-cache | b/ub | Prefill med | Gen med | Gen máx | VRAM libre | Estado |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| `ctx_196k_nc26` (base) | 196 608 | 26 | 2048 | 2048 | 2 685,6 | 78,65 | 79,67 | 983 MiB | OK |
| `ctx_262k_nc26` | 262 144 | 26 | 2048 | 2048 | 2 575,5 | 74,48 | 75,44 | 179 MiB | Justo (<500 MiB) |
| **`ctx_262k_nc27`** | **262 144** | **27** | **2048** | **2048** | **2 644,9** | **75,59** | **76,66** | **948 MiB** | **Recomendado** |
| `ctx_262k_nc28` | 262 144 | 28 | 2048 | 2048 | 2 612,4 | 74,54 | 74,62 | 1 380 MiB | OK |
| `ctx_393k_nc26` | 393 216 | 26 | 2048 | 2048 | 243,2 | 19,97 | 20,04 | 166 MiB | Spill a RAM |
| `ctx_393k_nc27` | 393 216 | 27 | 2048 | 2048 | 263,6 | 74,49 | 74,83 | 147 MiB | Spill prefill |
| `ctx_393k_nc28` | 393 216 | 28 | 2048 | 2048 | 711,8 | 71,51 | 73,15 | 196 MiB | Justo |
| `ctx_393k_nc29` | 393 216 | 29 | 2048 | 2048 | 1 132,9 | 71,96 | 72,36 | 106 MiB | Justo |
| `ctx_524k_nc26..28` | 524 288 | 26–28 | 2048 | 2048 | — | — | — | — | OOM (5 031 MiB compute) |
| `ctx_524k_nc30_c1024` | 524 288 | 30 | 1024 | 2048 | 532,5 | 61,45 | 61,58 | 204 MiB | Justo |
| **`ctx_524k_nc29_ub512`** | **524 288** | **29** | **2048** | **512** | **1 072,3** | **72,10** | **73,67** | **615 MiB** | **Equilibrado** |
| `ctx_1m_nc26` / `nc30_c1024` | 1 048 576 | 26 / 30 | 2048 / 1024 | 2048 | — | — | — | — | OOM (7 697 MiB compute) |
| `ctx_1m_nc30_c1024_ub512` | 1 048 576 | 30 | 1024 | 512 | — | — | — | — | OOM (4 131 MiB compute) |
| `ctx_1m_cmoe_c1024_ub512` | 1 048 576 | `--cpu-moe` | 1024 | 512 | 862,0 | 46,65 | 48,45 | 1 292 MiB | OK |
| `ctx_1m_nc39_c1024_ub512` | 1 048 576 | 39 | 1024 | 512 | 876,1 | 49,39 | 49,86 | 789 MiB | OK |
| **`ctx_1m_cmoe_c1536_ub512`** | **1 048 576** | **`--cpu-moe`** | **1536** | **512** | **825,6** | **51,54** | **51,75** | **777 MiB** | **Contexto máximo** |

## Validación a contexto largo (formato chat)
- **256K recomendado (`ncmoe 27`, prompt 149 705 tokens)**: prefill **2 134,5 tok/s**, gen **47,18 tok/s**, 927 MiB libres, resumen coherente en español.
- **1M máximo (`--cpu-moe --moe-cache-mib 1536 -b 512 -ub 512`, prompt 409 471 tokens)**: prefill **750,6 tok/s**, gen **24,11 tok/s**, 777 MiB libres, resumen coherente en español (identificó los 42 bloques).

## Perfiles finales en `Qwen4.exe` y `start_qwen4.ps1`
1. `256K - rapido (~76 tok/s) - recomendado`: `-Ctx 262144 -Ncmoe 27 -MoeCache 2048 -Ubatch 2048`
2. `512K - equilibrado (~72 tok/s, cierra el navegador)`: `-Ctx 524288 -Ncmoe 29 -MoeCache 2048 -Ubatch 512`
3. `1M - contexto maximo (~51 tok/s)`: `-Ctx 1048576 -Ncmoe 99 -MoeCache 1536 -Ubatch 512` (`--cpu-moe`)
4. `192K - anterior (~79 tok/s)`: `-Ctx 196608 -Ncmoe 26 -MoeCache 2048 -Ubatch 2048`


---

# Sesión 2026-12-09 (2): codo velocidad/contexto

Objetivo: localizar el mayor contexto antes de la caída fuerte de velocidad reduciendo `-b`/`-ub` y/o contexto para liberar VRAM y bajar `--n-cpu-moe` (cada capa extra en GPU cuesta ~432 MiB y acelera notablemente la generación).

## Barrido completo (prompt ~26k tokens, KV `q4_0`, `moe-cache 2048`, visión activa)
| Contexto | b/ub | ncmoe | Gen med (tok/s) | Gen máx (tok/s) | Prefill med (tok/s) | VRAM libre | Nota |
|---:|---:|---:|---:|---:|---:|---:|---|
| 65 536 (64K) | 2048 | 20 | 95,20 | 99,18 | 3 050,4 | 438 MiB | <600 MiB |
| **65 536 (64K)** | **2048** | **21** | **98,27** | **100,93** | **3 212,0** | **912 MiB** | **Techo F (máx vel)** |
| 131 072 (128K) | 2048 | 22 | 95,45 | 97,42 | 3 120,5 | 431 MiB | <600 MiB |
| 131 072 (128K) | 2048 | 23 | 86,03 | 90,96 | 2 801,6 | 613 MiB | OK |
| 131 072 (128K) | 1024 | 21 | 97,19 | 97,21 | 2 178,8 | 678 MiB | Muy rápido |
| 131 072 (128K) | 512 | 20 | 82,93 | 98,01 | 1 159,2 | 532 MiB | <600 MiB |
| 131 072 (128K) | 512 | 21 | 93,82 | 96,05 | 1 319,0 | 519 MiB | <600 MiB |
| 196 608 (192K) | 1024 | 23 | 95,20 | 95,21 | 2 022,7 | 592 MiB | Justo (<600 MiB) |
| 196 608 (192K) | 1024 | 24 | 84,55 | 90,95 | 1 897,2 | 732 MiB | OK |
| **196 608 (192K)** | **512** | **23** | **95,75** | **95,82** | **1 322,9** | **1 031 MiB** | **CODO ÓPTIMO (elegido)** |
| 196 608 (192K) | 2048 | 26 | 78,65 | 79,67 | 2 685,6 | 983 MiB | Anterior |
| 262 144 (256K) | 1024 | 26 | 81,35 | 83,13 | 1 866,4 | 957 MiB | Caída fuerte (-17 %) |
| 262 144 (256K) | 2048 | 27 | 75,59 | 76,66 | 2 644,9 | 948 MiB | Sesión 1 |
| 393 216 (384K) | 1024 | 29 | 75,47 | 78,05 | 1 679,1 | 740 MiB | OK |
| 393 216 (384K) | 1024 | 30 | 77,63 | 78,27 | 1 870,4 | 1 301 MiB | Holgado |
| 524 288 (512K) | 1024 | 32 | 74,94 | 76,01 | 1 795,2 | 617 MiB | OK |
| 524 288 (512K) | 512 | 29 | 72,10 | 73,67 | 1 072,3 | 615 MiB | Sesión 1 |
| 1 048 576 (1M) | 512 | `--cpu-moe` | 51,54 | 51,75 | 825,6 | 777 MiB | `moe-cache 1536` |

## Regla de decisión aplicada
- `F = 98,27 tok/s` (`64K ub2048 nc21`).
- Umbral `0,88 · F = 86,48 tok/s` y prefill `≥ 1 000 tok/s` (con VRAM libre `≥ 600 MiB`).
- **Ganador (mayor contexto que cumple):** **`192K` (`196 608`), `ncmoe 23`, `b/ub 512`** → **95,75 tok/s** (97,4 % de `F`), prefill **1 322,9 tok/s**, **1 031 MiB** libres. Pasar a 256K provoca el corte fuerte (baja a 81,35 tok/s, por debajo del umbral).

## Cuantización de caché KV (`q8_0` vs `q4_0`)
- Ya se usaba `q4_0` en K y V.
- Prueba en 64K (`ub 2048`): `q8_0` obligó a subir a `ncmoe 22` y dio **89,10 tok/s** (prefill 2 940,6, 529 MiB libres), frente a **98,27 tok/s** (prefill 3 212,0, 912 MiB libres) con `q4_0` (`ncmoe 21`). Se mantiene `q4_0`.


## Ajuste final: 3 perfiles (añadido 32K máxima velocidad)
- `32K` (`32 768`, `ncmoe 20`, `b/ub 1024`): **111,69 tok/s** med (**115,69 máx**), prefill **2 264,5 tok/s**, `530 MiB` libres.
- `32K` (`32 768`, `ncmoe 19`, `b/ub 512`): 83,71 tok/s med (93,55 máx), `345 MiB` libres (descartado por presión VRAM).
- Perfiles definitivos en `Qwen4.exe` (eliminado el perfil `192K - anterior`):
  1. `192K - optimo (~96 tok/s) - recomendado`
  2. `32K - maxima velocidad (~112 tok/s)`
  3. `1M - contexto maximo (~51 tok/s)`
