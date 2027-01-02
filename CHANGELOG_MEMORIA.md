# CHANGELOG / MEMORIA — Llama Launcher (`E:\IA`)

> **Instrucción para futuros chats/agentes:** lee este archivo al inicio de cualquier tarea sobre `E:\IA`, **añade una entrada nueva arriba del historial** cada vez que se descargue un modelo, se ajusten flags, se optimice Hermes/OpenCode o se modifique el launcher, y **siempre que se renombre, mueva, cambie icono o recompile el lanzador (`E:\IA\LlamaLauncher.exe`), verifica y actualiza el acceso directo del escritorio `C:\Users\gamep\Desktop\Llama Launcher.lnk`** (y sincroniza los cambios con Git).

---

## 2027-01-02 — A/B Muse Glimmer 1.5 30B `IQ3_S + DFlash-2` vs `IQ4_XS` (nuevo perfil por defecto `muse-iq3-dflash-128k`)

- **Objetivo:** comprobar con datos reales si bajar de `IQ4_XS` (14,5 GB) a `IQ3_S` (11,9 GB) y añadir **`DFlash-2 Q4_0`** (1,5 GB) en GPU permite acelerar Muse Glimmer 1.5 30B manteniendo calidad y margen VRAM (`>= 520 MiB`).
- **Archivos descargados en `E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ3_S\` (sin borrar `IQ4_XS` ni `Qwen4`):**
  - `Muse-Glimmer-1.5-30B-Uncensored-IQ3_S.gguf` (`12.524.102.336` bytes / `11.943,91 MiB`).
  - `dflash-Muse-Glimmer-1.5-30B-Q4_0.gguf` (`1.573.620.736` bytes / `1.500,72 MiB`).
  - Copiado `mmproj-Muse-Glimmer-1.5-30B-Q8_0.gguf` (`1.960,08 MiB`, en RAM con `--no-mmproj-offload`).
- **Benchmark de velocidad y VRAM (`E:\IA\bench\tune_muse_dflash.py`, `128K`, `temp=1.0`, `enable_thinking=false`):**

| Caso | Draft | `n_max` | `np` | Prosa ES (t/s) | Código C# (t/s) | Prefill 12K (t/s) | 18,6K PP (t/s) | 18,6K Gen (t/s) | VRAM idle (MiB) | VRAM min (MiB) | Estado |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| `iq4-ngram` | `ngram-mod` | 0 | 1 | 50,79 | 55,05 | 2.274,0 | 2.178,3 | 52,73 | 210 | 194 | VRAM baja (`<520 MiB`) |
| `iq3-ngram` | `ngram-mod` | 0 | 1 | 57,34 | 60,25 | 1.994,3 | 1.860,7 | 86,50 | 2.648 | 2.632 | OK |
| **`iq3-dflash-n8`** | `dflash2+ngram` | 8 | 1 | **81,74** | 73,88 | 1.828,7 | 1.784,1 | 100,41 | 1.012 | **920** | **GANADOR** |
| `iq3-dflash-n4` | `dflash2+ngram` | 4 | 1 | 72,66 | 67,32 | 1.922,3 | 1.856,2 | 101,35 | 1.011 | 921 | OK |
| `iq3-dflash-n12` | `dflash2+ngram` | 12 | 1 | 76,94 | 77,07 | 1.895,8 | 1.824,8 | 185,28 | 1.011 | 919 | OK |

  - Nota: no se probó `-np 2` (`C5`) porque ningún caso DFlash superó los `1.200 MiB` libres (máx. `921 MiB`).
  - **Aviso VRAM de `muse-iq4-128k`:** con el entorno actual dejó solo **`194–210 MiB` libres** (por debajo del umbral de `520 MiB`, riesgo de *WDDM eviction*); actualizado su `label` en `configs.json`.
- **Batería automatizada de calidad (`E:\IA\bench\quality_muse.py`, 6 pruebas × 3 = 18, `reasoning_effort="low"`, `temp=1.0`, `max_tokens=6000`):**

| Prueba | `IQ4_XS` | `IQ3_S-dflash-n8` |
|---|---:|---:|
| `T1_div3o5` (`400`) | 3/3 | 3/3 |
| `T2_domino_2x12` (`233`) | 3/3 | 3/3 |
| `T3_dia_1000` (`martes`) | 3/3 | 3/3 |
| `T4_mod13` (`3`) | 3/3 | 2/3 (`r2` HTTP 500) |
| `T5_csharp5_primes` (compila `csc.exe` C# 5.0) | 3/3 | 3/3 |
| `T6_lipograma_mar` (≥50 palabras sin `e`) | 0/3 (6–11 `e`) | 0/3 (1–4 `e`) |
| **TOTAL** | **15/18** | **14/18** |

  - Con `reasoning_effort="low"` (uso real), `IQ3_S + DFlash-2 (n=8)` duplicó la velocidad de `IQ4_XS` (`T5` C#: `129,2–136,5 t/s` vs `52,9–69,0 t/s`; `T1–T4`: `85,5–156,2 t/s` vs `46,8–72,9 t/s`).
  - `T6` (lipograma sin `e`) lo suspenden ambos modelos (no discrimina; `IQ3_S` incluso cometió menos fallos: 1–4 letras `e` vs 6–11 en `IQ4_XS`).
  - El único fallo de `IQ3_S` frente a `IQ4_XS` en `T1–T5` fue un HTTP 500 puntual en `T4 r2`, sin ninguna respuesta errónea.
- **Reproducción del HTTP 500 y comparativa `n8` vs `n12` con `reasoning_effort="low"` (`E:\IA\bench\repro_dflash500.py`, 4 rondas × T1–T5 = 20 peticiones/config):**
  - **`n8`:** **0** HTTP 500 · **20/20 (100,0 %)** aciertos · media OK **`128,78 t/s`** · media `T5` C# **`144,73 t/s`** (picos `164,1 t/s`).
  - **`n12`:** **1** HTTP 500 (`"The model produced output that does not match the expected peg-native format"`, del parser de salida, **no** de DFlash) · **18/20 (90,0 %)** aciertos · media OK **`132,81 t/s`** (+3,1 %, `<5 %` sobre `n8`) · media `T5` C# **`164,61 t/s`** (pico `231,3 t/s`).
- **Decisión aplicada en `E:\IA\configs.json`:**
  - Añadido **`muse-iq3-dflash-128k`** como **primer perfil (por defecto)** con `draft_n_max: 8`, `spec_type: "draft-dflash2,ngram-mod"`, `alias: "muse-glimmer-1.5-30b"` (mismo alias: Hermes y OpenCode no requieren cambios).
  - Conservados intactos `muse-iq4-128k` (actualizado `label` con aviso `~51-55 t/s, ~200 MiB libres (riesgo eviction)`) y `qwen4-heretic-q4-128k` (3 slots para subagentes en paralelo).
  - Scripts de benchmark (`bench\tune_muse_dflash.py`, `bench\quality_muse.py`, `bench\repro_dflash500.py`) quedan sin versionar en git por la lista blanca estricta de `.gitignore`.
- **Prueba real en `HIGH` y `XHIGH` (`muse-iq3-dflash-128k`, `max_tokens=32768`, `temp=1.0` de fábrica):**
  - `[high] T4_mod13`: **OK (`3`)** | `finish=stop` | `607` tok | **`106,1 t/s`** | **`6,0 s`**.
  - `[high] T5_csharp5_primes`: **OK** (compila C# 5.0) | `finish=stop` | `1.196` tok | **`107,9 t/s`** | **`11,2 s`**.
  - `[high] T6_lipograma_mar`: `FAIL` (`4` letras `e`, `15` palabras) | `finish=stop` | `16.421` tok | **`240,7 t/s`** | **`68,4 s`** (`0` cortes, `0` bucles).
  - `[xhigh] T6_lipograma_mar`: **OK (`0` `e`, `54` palabras)** | `finish=stop` | **`31.025` tok** (`82.803` chars de *thinking*) | **`290,3 t/s`** | **`107,2 s`** (muy cerca del techo `limit.output: 32768` de OpenCode; en Hermes/chat.html no hay tope).
- **Prueba multi-slot `--kv-unified` (`E:\IA\bench\test_muse_multislot.py`, `IQ3_S + DFlash-2 n=8`, `reasoning_effort="low"`):**

| Caso | `ctx` | `np` | 1 req (t/s) | 2 req A/B (t/s) | 2 req comb (t/s) | VRAM idle (MiB) | VRAM min (MiB) | Estado |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| `128k-np2` | 131.072 | 2 | 102,9 | 74,2 / 53,5 | 104,5 | 739 | 655 | OK |
| **`128k-np3`** | **131.072** | **3** | **128,3** | **123,9 / 59,6** | **116,1** | **703** | **619** | **APLICADO** |
| `196k-np3` | 196.608 | 3 | 99,7 | 101,3 / 61,3 | 118,8 | 473 | 387 | Descartado (`<520`) |

  - Activados `"n_slots": 3`, `"kv_unified": true`, `"kv_unified_per_slot": 131072` y `"kv_unified_preempt": true` en `muse-iq3-dflash-128k` (`E:\IA\configs.json`). `start_llama.ps1 -SyncOpenCode` activa automáticamente `delegation` en Hermes al arrancar con `n_slots > 1`.

---

## 2026-12-31 (noche) - Reparado `config.yaml` corrupto de Hermes Agent (error "Chat no disponible" con el modelo local)

- **Síntoma:** Hermes Agent mostraba `Chat no disponible: JsonRpcGatewayError: internal error` al usar el modelo local `muse-glimmer-1.5-30b`.
- **Diagnóstico (logs `C:\Users\gamep\AppData\Local\hermes\logs\`):**
  - `errors.log`, `agent.log` y `gateway.log` repetían `Failed to process config.yaml - falling back to .env / gateway.json` y `TerminalPolicyUnavailable: cannot parse C:\Users\gamep\AppData\Local\hermes\config.yaml`, con error YAML en la línea 83 (`expected <block end>, but found '<block mapping start>'` en `cli:`).
  - Causa: `config.yaml` (modificado a las 20:31:05, al arrancar el runtime local) tenía cientos de líneas `- vision` inyectadas entre medias con indentación rota.
  - **El modelo local NO fallaba:** `llama-server` (PID 17260, arrancado a las 20:31:05) escuchaba en `127.0.0.1:8080` y `/v1/models` devolvía correctamente `muse-glimmer-1.5-30b` (Glimmer 1.5 30B IQ4_XS, contexto 131072, multimodal texto/imagen/vídeo).
  - Los `unauthorized: Invalid API Key` de `logs\llama-server.log` eran del 17/12 (arranque antiguo), no del fallo actual.
- **Reparación aplicada en `C:\Users\gamep\AppData\Local\hermes\config.yaml`:**
  - Backup del archivo corrupto en `C:\Users\gamep\AppData\Local\hermes\config.yaml.corrupt-20261231`.
  - Eliminadas las líneas `- vision` inyectadas (incluidas las anomalías de `known_plugin_toolsets` / `known_builtin_toolsets`) conservando los ajustes nuevos: `browser.real_profile_autoclose: true`, `browser.cdp_url: http://127.0.0.1:9222`, thresholds de `compression` (`threshold_tokens: 102236`, `proactive_prune_tokens: 85196`), `_config_version: 61`, etc.
  - Validado con Python `yaml.safe_load`: **YAML OK** (146 líneas). Configuración de modelo intacta: `default: muse-glimmer-1.5-30b`, `provider: llama`, `base_url: http://127.0.0.1:8080/v1`, `api_mode: chat_completions`.
- **Pendiente del usuario:** reiniciar Hermes Agent para que recargue el `config.yaml` reparado. No es necesario tocar `llama-server` (está sano).
- **Nota de memoria:** a partir de ahora, todo lo que se haga en este entorno debe quedar documentado en este archivo (`E:\IA\CHANGELOG_MEMORIA.md`).

---

## 2026-12-31 (tarde) - Activada Visión (`mmproj Q8_0` en RAM, `0 MiB` VRAM) + `reasoning_budget: 24576` en Muse Glimmer 1.5 30B

- **Visión multimodal activada en `muse-iq4-128k` (`0 MiB` de VRAM extra):**
  - Descargado `unsloth/Muse-Glimmer-1.5-30B-GGUF` → `mmproj-Muse-Glimmer-1.5-30B-Q8_0.gguf` (`1.960,08 MB` / `1,91 GiB`) directamente en `E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ4_XS\`.
  - Movido `mmproj-qwen4-35b-a3b-bf16.gguf` dentro de `E:\IA\models\Qwen4-35B-A3B-Uncensored-Heretic-v3-UD-Q4_K_XL\` y eliminado en `E:\IA\bench\start_llama.ps1` el fallback genérico a la raíz `E:\IA\models` para evitar cruces de `mmproj` entre arquitecturas distintas.
  - Activado `"use_mmproj": true` en `muse-iq4-128k` (`E:\IA\configs.json`, cargado con `--no-mmproj-offload` en RAM DDR5) y añadido `"image"` en `capabilities.input` de `muse-glimmer-1.5-30b` en `C:\Users\gamep\.config\opencode\opencode.json`.
  - **Prueba real multimodal verificada (`:8098/v1/chat/completions`):** imagen PNG reconocida al 100 % (*"Aparece un círculo rojo sobre el fondo blanco."*), **`48,14 tok/s`** en frase corta, consumo en GPU idéntico (`839 MiB` idle → `15.577 MiB` cargado / `15.585 MiB` tras imagen, **`401 / 393 MiB` VRAM libres**, `0` *eviction* WDDM).
- **Restauración de parámetros 100 % originales de fábrica de Meta (`general.sampling.*` del GGUF) y verificación `100 / 100` en `HIGH`:**
  - Extraídos del header del GGUF los valores nativos exactos de Meta: **`temp: 1.0`**, **`top_p: 0.95`**, **`top_k: 64`** y **`samplers: "top_k;top_p;temperature"`** (eliminados los overrides antiguos `temp: 0.7`, `min_p: 0.05` y `reasoning_budget` en `muse-iq4-128k` de `E:\IA\configs.json`, y actualizado `DEFAULT_TEMP = 1.0` en `E:\IA\chat.html`). Modelo y plantilla Jinja 100 % originales sin modificar.
  - Ampliado `limit.output` de `16384` a **`32768`** en `C:\Users\gamep\.config\opencode\opencode.json` (Hermes y `chat.html` ya usan `-n -1` sin tope), corrigiendo la causa real de los cortes en `HIGH` (que requiere ~`6.000–9.000` tokens entre pensamiento y respuesta en problemas extremos).
  - **Verificación real Examen Nivel Frontera con ajustes originales de fábrica:**
    - **`LOW` (`43,4 s` media):** **`98 / 100`** (`100` Tree DP 25 grafos, `100` 5 bugs Staff CLR, `90` Lipograma 10 reglas sin `'E'`, `100` Combinatoria AIME `3x4=546`, `100` Compilador 14 trampas C# 5.0).
    - **`HIGH` (`temp=1.0`, margen `32K`):** **`100 / 100` pleno absoluto**, subiendo el Lipograma extremo sin `'E'` de `9/10` a **`10/10 reglas OK`** (`8.755` tok, `0` bucles y `0` cortes).

---

## 2026-12-31 — Corrección crítica `draft-mtp`, `-cdisk`, sincronización completa, telemetría multi-slot y mejoras en `chat.html`

- **Encargo 1 (`E:\IA\bench\start_llama.ps1`, `E:\IA\configs.json`, OpenCode y Hermes):**
  - Añadida rama `elseif ($effSpec -eq 'draft-mtp')` (`--spec-type draft-mtp`) en `start_llama.ps1`; se mantiene activo también en `-SpecMode code` para modelos MoE con `draft-mtp` (antes caía silenciosamente a `spec=none` y se ignoraban 30 tensores `blk.40.nextn.*`).
  - Añadido soporte opcional para `kv_unified_per_slot` (`--kv-unified-per-slot`), `kv_unified_preempt` (`--kv-unified-preempt`), `cache_disk_mib` (`-cdisk E:\IA\bench\prompt_cache --cache-disk-max-size N --cache-disk-min-tokens 2048`), `reasoning_budget` (`--reasoning-budget N`), `moe_cache_cpu_share` (`--moe-cache-cpu-share F`) y `backend_sampling` (desactivado por defecto para eliminar el warning `backend sampling is not compatible with grammar`).
  - `-SyncOpenCode` ahora sincroniza también `model.default` y `providers.llama.model` en `hermes\config.yaml` al alias activo, fuerza `idle_compact_after_seconds: 0`, y activa/desactiva `delegation` (`$nSlots -gt 1`) y `vision` (`$useVision`).
  - Actualizado `configs.json`: `qwen4-heretic-q4-128k` (`samplers: "top_k;top_p;temperature"`, sin `min_p`, `kv_unified_per_slot: 131072`, `kv_unified_preempt: true`, `reasoning_budget: 8192`, `cache_disk_mib: 12288`) y `muse-iq4-128k` (`reasoning_budget: 8192`, `cache_disk_mib: 12288`).
  - Registrado `qwen4-35b-a3b-heretic` en `C:\Users\gamep\.config\opencode\opencode.json` sin variante `"none"` (solo `low`/`high`/`xhigh`, evitando HTTP 500 en Jinja).
  - Corregidas regresiones en Hermes: `idle_compact_after_seconds: 0` en `config.yaml`, `muse-glimmer-1.5-30b: 131072` en `context_length_cache.yaml`, `llama::qwen4-35b-a3b-heretic` → `low` y `custom:llama::muse-glimmer-1.5-30b` → `low` en `ui-preferences.json`.
- **Encargo 2 (`E:\IA\src\LlamaLauncher.cs`, C# 5.0):**
  - `RefreshSlotInfo()` ahora recorre todos los slots de `/slots` y muestra formato multi-slot (`"1/3 slots · 67.8K / 196K"`) cuando hay >1 slot.
  - `StartServer()` inicializa `_lastSpecText` con el `SpecType` real del perfil en modo `Auto`.
  - `UpdateMetricsFromLine()` captura la línea de arranque `[id] alias=... spec=...` para mostrar el motor especulativo real desde el inicio.
- **Encargo 3 (`E:\IA\chat.html`, 100 % vanilla offline):**
  - Opción «Sin razonamiento» corregida a `chat_template_kwargs: { enable_thinking: false }` (evita HTTP 500 en `b13554`).
  - Temperatura por defecto leída desde `/props` (`default_generation_settings.params.temp`).
  - Soporte multimodal de visión (botón de clip, `Ctrl+V` y arrastrar/soltar con miniatura y envío `image_url`).
  - Renderizador Markdown seguro (HTML escapado) para bloques ```` ``` ```` con botón **Copiar**, código inline, negritas y listas.
  - Botón para omitir `reasoning_content` antiguo del historial y ahorrar contexto.
- **Encargo 4 (`E:\IA\bench\tune_qwen4_heretic.py`) — Resultados A/B reales (`196K`, `-np 3`, `--kv-unified`, `draft-mtp`, `1.227 MiB` VRAM base en reposo):**
  - **Fase 1 (`nc29` vs `nc30` con `draft-mtp`):**
    - **`mtp-nc29` (GANADOR):** Prosa **`85,65 t/s`** | Código **`107,27 t/s`** | Prefill 12K `2.091,8 t/s` | **`510 MiB` libres**.
    - `mtp-nc30`: Prosa `77,54 t/s` | Código `106,69 t/s` | Prefill 12K `2.319,3 t/s` | `1.061 MiB` libres (opción ultra-segura si se abren muchas apps gráficas).
  - **Fase 2 (`--moe-cache-cpu-share` con `nc29` + `draft-mtp`):**
    - **`nc29-cs0.00` (GANADOR — ya aplicado en `configs.json`):** Prosa **`81,77 t/s`** | Código **`125,81 t/s`** | Prefill 12K **`2.417,8 t/s`** | **`509 MiB` libres**.
    - `nc29-cs0.20` (descartado): Prosa `81,37 t/s` | Código `104,51 t/s` | Prefill 12K `2.383,3 t/s` | `503 MiB` libres.
    - `nc29-cs0.35` (descartado): Prosa `66,67 t/s` | Código `107,60 t/s` | Prefill 12K `2.405,5 t/s` | `503 MiB` libres.
  - **Conclusión:** mantener `ncmoe: 29`, `spec_type: "draft-mtp"` y sin `--moe-cache-cpu-share` (`0.0`).
- **Optimización `muse-iq4-128k` (`ctx_checkpoints=16`, `checkpoint_min_step=4096`) + A/B `-np 1` vs `-np 2 --kv-unified` (`1.063 MiB` VRAM base en reposo):**
  - `np1` (`-np 1`): Prosa **`50,00 t/s`** | Código **`50,61 t/s`** | Prefill ~8K `2.220,3 t/s` | VRAM reposo `355 MiB` / mín **`343 MiB`**.
  - `np2-kvu` (`-np 2 --kv-unified --kv-unified-per-slot 131072 --kv-unified-preempt`): Prosa `49,53 t/s` | Código `50,13 t/s` | Prefill ~8K `2.259,8 t/s` | VRAM reposo `331 MiB` / mín **`319 MiB`** (`-24 MiB`, por debajo del umbral de `520 MiB`).
  - **Decisión aplicada:** mantener `-np 1` en `muse-iq4-128k` y activar solo `"ctx_checkpoints": 16` y `"checkpoint_min_step": 4096`.
- **Hotfix crítico en `E:\IA\bench\start_llama.ps1` (`-SyncOpenCode`):**
  - El regex multilínea `(?ms)(^providers:.*(?:\s+.*\r?\n)*?...)` provocaba *catastrophic backtracking* en .NET Regex y dejaba colgado el arranque antes de lanzar `llama-server.exe`.
  - Sustituido por parser lineal línea a línea (O(n), `< 10 ms`) para sincronizar `model.default`, `providers.llama.model`, `threshold`, `threshold_tokens`, `proactive_prune_tokens`, `idle_compact_after_seconds: 0`, `delegation` y `vision`.
  - **2027-01-01 Hotfix:** el bloque `& $flushCliTools` corría en un ámbito hijo de PowerShell, por lo que `$inCliTools = $false` no se propagaba fuera e insertaba `- vision` en el resto de `hermes\config.yaml` (rompiendo el YAML). Se ha integrado el volcado en línea dentro del bucle principal y se ha reparado `hermes\config.yaml` (validado con `yaml.safe_load`).

---

## 2026-12-21 (noche) — Añadido `Qwen4-35B-A3B Heretic v3 UD-Q4_K_XL` (uncensored 4-bit + `draft-mtp` `nc28`)

- **Descargado en `E:\IA\models\Qwen4-35B-A3B-Uncensored-Heretic-v3-UD-Q4_K_XL\`:** `23,02 GB` (pesos) + `10,73 GB` (`n-gram`) = `33,75 GB`.
- **Resultados A/B reales (`128K`, `moe-cache 2048`, `draft-mtp`, apps abiertas):**
  - `nc24`: `29,59 / 30,12 t/s` (`89 / 79 MiB` VRAM — *eviction*).
  - `nc26`: `94,88 / 85,75 t/s` (`148 / 96 MiB` VRAM — muy justo).
  - **`nc28` (APLICADO):** **`110,87 t/s` prosa / `98,46 t/s` código**, **`987 / 873 MiB` VRAM libres**, **`7,01 GiB` RAM libres**.
- **Ajuste para subagentes en paralelo (`-np 3`, `--kv-unified`, `196K`):**
  - `nc28`, `-np 3`, `-c 196608 --kv-unified`: `96,09 t/s` (`312 / 225 MiB` VRAM libres, `9,34 GiB` RAM libres).
  - `nc28`, `-np 4`, `-c 262144 --kv-unified`: `70,68 t/s` (`149 / 107 MiB` VRAM libres — descartado por presión VRAM).
  - **`nc29`, `-np 3`, `-c 196608 --kv-unified` (APLICADO):** **`92,27 t/s`**, **`1.182 / 1.068 MiB` VRAM libres**, **`8,23 GiB` RAM libres** (principal + 2 subagentes sin borrar caché KV).
  - Añadido soporte opcional `n_slots` y `kv_unified` en `E:\IA\bench\start_llama.ps1`.
- **Cambios:** añadido perfil `qwen4-heretic-q4-128k` en `E:\IA\configs.json` y eliminado `qwen4-iq3-128k` + carpeta `E:\IA\models\Qwen4-35B-A3B-UD-IQ3_XXS\` (`26,76 GB` liberados en `E:`). Quedan `muse-iq4-128k` y `qwen4-heretic-q4-128k`.

---

## 2026-12-21 (tarde) — Qwen4-35B-A3B `MTP` (`draft-mtp`) + `nc21` (`125–149 t/s` con `~1 GiB` VRAM libre)

- **Hallazgo:** al re-testear `--spec-type draft-mtp` en `llama.cpp b13554` con la GPU despejada, la capa MTP integrada (`blk.40.nextn.*`) **sí acelera +30 % a +57 %** frente a `nc17` sin MTP (con apps reales abiertas: `1.138 MiB` VRAM base en reposo).
- **Resultados A/B reales (`128K`, `moe-cache 2048`, `KV q4_0`, apps abiertas):**
  - `nc17` (sin MTP): `94,76 / 94,96 t/s`, `478 / 418 MiB` libres.
  - `nc19` (sin MTP): `94,74 / 92,03 t/s`, `1.070 / 1.010 MiB` libres.
  - `nc19` + `draft-mtp`: `122,09 / 124,30 t/s`, `268 / 158 MiB` libres.
  - `nc20` + `draft-mtp`: `133,58 t/s` prosa / `140,42 t/s` código, `552 / 442 MiB` libres.
  - **`nc21` + `draft-mtp` (APLICADO):** **`149,16 t/s` prosa / `125,14 t/s` código**, **`1.107 / 997 MiB` libres** (priorizando velocidad de prosa/thinking + máximo margen VRAM).
- **Cambios:**
  - Actualizado `qwen4-iq3-128k` en `E:\IA\configs.json` (`ncmoe: 21`, `spec_type: "draft-mtp"`).
  - Añadido minimizado a la bandeja del sistema (`NotifyIcon`) en `E:\IA\src\LlamaLauncher.cs`: al cerrar con `X` se oculta en la bandeja manteniendo servidor/estado/log (doble clic o clic derecho → *Abrir* para restaurar; *Salir* para cerrar definitivamente). Recompilado y sincronizado en GitHub.

---

## 2026-12-21 — Limpieza final a solo perfiles óptimos `128K` + optimización de Qwen4-35B-A3B (`nc17` en `b13554`)

- **Motivo:** el usuario confirmó que solo quiere **`128K`** (contexto suficiente y máxima estabilidad/velocidad). El perfil `128K DFlash-2` dejaba demasiada poca VRAM y llegó a caer a `~2 t/s` por *WDDM VRAM eviction*, y en la prueba de estrés de `50K` tokens hizo *timeout* (`84 MiB` libres en reposo).
- **Limpieza en `E:\IA\configs.json` y disco:**
  - Eliminados `muse-iq4-128k-dflash`, `muse-iq4-192k`, `muse-iq4-256k`, `muse-iq4-384k`, `qwen4-iq3-192k`, `qwen4-iq3-256k`.
  - Eliminado `dflash-Muse-Glimmer-1.5-30B-ffnQ2.gguf` (`951,1 MiB` liberados en `E:`) y todos los scripts/logs temporales de benchmark (`bench_final_tune.py`, `ft_*.log`, `ft_results_*.json`).
  - Quedan **exactamente 2 perfiles óptimos `128K`** (1 por modelo):
    1. **`muse-iq4-128k`** (por defecto): `0` CPU, `ub256`, `KV q4_0`, `ngram-mod(16/16/32)`, `~53,4 / 74,2 t/s`, `~2.451 t/s` prefill, **`~620 MiB` libres**.
    2. **`qwen4-iq3-128k`**: `b13554`, **`nc17`**, `moe-cache 2048`, `ub1024`, `KV q4_0`, visión en RAM, `~88,7 / 95,4 t/s` (`94,5 t/s` @ 15K), `~2.278 t/s` prefill, **`~1.175 MiB` libres**.
- **Resultados del barrido A/B de `Qwen4-35B-A3B UD-IQ3_XXS` (`b13554`, `128K`, `405 MiB` VRAM base en reposo):**
  - `nc19`, `cache 2048`: `88,15 / 92,59 t/s` (`87,54` @ 15K, `2.180` PP, `1.861 / 1.791 MiB` libres).
  - **`nc17`, `cache 2048` (GANADOR):** `88,73 /` **`95,43 t/s`** (**`94,47` @ 15K**, `2.278` PP, **`1.249 / 1.175 MiB` libres**).
  - `nc16`, `cache 2048`: `96,52 / 88,34 t/s` (`82,85` @ 15K, `2.404` PP, `943 / 869 MiB` libres).
  - `nc15`, `cache 2048`: `92,48 / 88,76 t/s` (`88,34` @ 15K, `2.427` PP, `639 / 569 MiB` libres).
  - `nc15`, `cache 2560`: `93,10 / 92,92 t/s` (prefill colapsó a `141 t/s` por presión VRAM: `195 / 184 MiB`).
  - `nc16`, `cache 2560`: `94,95 / 92,60 t/s` (`87,86` @ 15K, `2.293` PP, `430 / 356 MiB` libres).
  - `nc17`, `cache 3072`: `80,02 / 82,10 t/s` (`288 / 218 MiB` libres — peor).
  - `nc18`, `cache 3072`: `87,31 / 90,82 t/s` (`530 / 460 MiB` libres — peor que `nc17/2048`).
  - `nc15`, `cache 2048`, `ngram-mod(16/16/32)`: `87,88 / 88,31 t/s` (`81,49` @ 15K — descartado, empeora).
  - Plantilla Jinja de Qwen4 en `b13554`: admite `xhigh`, `high`, `low` y `off` (`off` choca con `enable_thinking=true`; `none` da HTTP 500).
- **Clientes sincronizados a `128K` (`131072`):** `hermes\context_length_cache.yaml`, `hermes\config.yaml` (`threshold: 0.78` → `102236` / `85196`) y `opencode.json`.

---

## 2026-12-20 (noche 2) — Reenfoque a contexto amplio real para Hermes Agent (`192K` / `256K` / `384K`)

- **Motivo:** Hermes Agent consume ~13K–32K tokens al arrancar, por lo que `64K` quedaba corto con prompts largos. Eliminados todos los perfiles `64K` en Muse Glimmer y Qwen4.
- **Desglose real de VRAM (`-lv 4`, `b13554`, `IQ4_XS`):**
  - 39 capas SWA fijas = `24,7 MiB` totales; 13 capas globales (`n_head_kv=2`) = **solo `234 MiB` por cada `64K` de contexto** (`128K = 493 MiB`, `192K = 727 MiB`, `256K = 961 MiB`, `384K = 1.429 MiB`).
- **Benchmarks reales de contexto largo (`tools` activas, prueba de estrés de `91.457` tokens llenos):**
  - **`muse-iq4-192k` (NUEVO POR DEFECTO — `0` CPU, `ub256`, `ngram-mod 16/16/32`):** **`48,05 t/s`** prosa | **`73,61 t/s`** código | **91.457 tok @ `2.066 t/s` prefill / `41,06 t/s` gen** | **`358 / 347 MiB` libres**.
  - `192K --n-cpu-ffn 1`: descartado (`39,10 / 58,86 t/s`, mover 1 sola capa FFN a CPU penaliza ~20 %).
  - **`muse-iq4-256k` (`--n-cpu-ffn 2`, `ub256`, `ngram-mod`):** `33,93 / 59,38 t/s`, 91.457 tok @ `1.795 t/s` prefill / `26,96 t/s` gen | `360 / 89 MiB` libres.
  - **`muse-iq4-384k` (`--n-cpu-ffn 4`, `ub256`, `ngram-mod`):** `24,07 / 32,06 t/s` | `155 / 129 MiB` libres (repos enormes).
  - **`muse-iq4-128k-dflash` (`0` CPU, `ffnQ2 + ngram-mod`, `n=8`):** **`56,12 / 115,78 t/s`** (único DFlash-2 de contexto amplio que merece la pena; `192K+DFlash+ffn5` cayó a `24,79/58,73` y `160K+DFlash+ffn4` a `29,28/45,93` — descartados).
- **Corrección y auto-sincronización de Hermes Agent + OpenCode:**
  - Corregido `C:\Users\gamep\AppData\Local\hermes\ui-preferences.json` (`"llama::muse-glimmer-1.5-30b"` `"effort":"none"` → `"low"`, evitando HTTP 500).
  - `E:\IA\bench\start_llama.ps1` (`-SyncOpenCode`, checkbox **"Sincronizar Hermes y OpenCode"** en `LlamaLauncher.exe`) ahora sincroniza automáticamente al arrancar cualquier perfil: `opencode.json` (`limit.context`), `hermes\context_length_cache.yaml` y `hermes\config.yaml` (`threshold: 0.78`, `threshold_tokens` y `proactive_prune_tokens`).

---

## 2026-12-20 (noche) — `DFlash-2` híbrido `ffnQ2` (951 MiB) funcionando 100 % GPU con Muse Glimmer 1.5 `IQ4_XS` (`128,5 tok/s`)

- **Archivo ganador conservado en `E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ4_XS\`:**
  - `dflash-Muse-Glimmer-1.5-30B-ffnQ2.gguf` (**`951,1 MiB`**, generado desde `ggml-org` `dflash-Q4_0.gguf` manteniendo `fc`, `selector` y `attn` en **`Q4_0`** y bajando solo `ffn` a **`Q2_0`**).
  - Como `IQ4_XS` verifica matemáticamente todos los tokens, **la calidad del modelo principal es 100 % idéntica (0 % pérdida)**.
- **Benchmarks A/B reales (`b13554`, `tools` activas, `temp=0.7`):**
  - `DFlash-2 Q2_0` puro (`757 MiB`): descartado (`<1,3 %` acc, `34–40 t/s` por dañar `fc`/`selector`).
  - `DFlash-2 Q4_0` en CPU (`-devd none`): descartado (`24,77 / 51,09 t/s`).
  - `DFlash-2 Q4_0` repartido (`-ngld 2`): descartado (`26,53 / 41,65 t/s`).
  - `DFlash-2 Q4_0` + `--n-cpu-ffn 4` (`128K`, combo `n=12`): `38,73 t/s` prosa / **`123,12 t/s` código** (`966 t/s` prefill).
  - `DFlash-2 ffnQ2-v2` (desde `Q8_0`): descartado (`59,08 / 106,51 t/s` en `64K`, `55,70 / 97,61 t/s` en `128K`).
  - **GANADOR `muse-iq4-64k-dflash` (`64K`, `ub128`, 100 % GPU `53/53` + `dflash-ffnQ2` + `ngram-mod 16/16/32`, `n_max=8`):** Prosa **`60,96–66,11 t/s`** | Código **`128,49 t/s`** (`370/1012`) | Prefill **`1.213 t/s`** | VRAM libre `164–237 / 139–180 MiB`.
  - **GANADOR `muse-iq4-128k-dflash` (`128K`, `ub128`, 100 % GPU `53/53` + `dflash-ffnQ2` + `ngram-mod 16/16/32`, `n_max=8`):** Prosa **`56,12 t/s`** | Código **`115,78 t/s`** (`370/1012`) | Prefill **`1.213 t/s`** | VRAM libre `155 / 110 MiB`.
- **Integración:** añadidos `muse-iq4-64k-dflash` y `muse-iq4-128k-dflash` en `E:\IA\configs.json` (manteniendo `muse-iq4-128k` `ngram-mod` como perfil recomendado seguro por sus `620 MiB` libres y `2.451 t/s` prefill). Actualizado `E:\IA\bench\start_llama.ps1` para soportar `draft_file`, `draft_ngl`, `n_cpu_ffn` y combo `draft-dflash2,ngram-mod`. Eliminados todos los `dflash` temporales (`Q4_0`, `Q2_0`, `Q8_0`, `ffnQ2-v2`).

---

## 2026-12-20 — Nuevo `LlamaLauncher.exe`, `llama.cpp b13554` (CUDA 13.5), offload masivo a iGPU Radeon y optimización total de Muse Glimmer 1.5

### 1. Offload masivo a iGPU AMD Radeon (`E:\IA\bench\optimize_igpu_vram.ps1`)
- Backup previo exportado: `E:\IA\bench\logs\UserGpuPreferences.bak-20261220.reg`.
- **544 ejecutables secundarios** registrados en `GpuPreference=1` (AMD Radeon Graphics): navegadores, WebView2, NZXT CAM, LGHUB, GCC, Turtle Beach, uRage, vgtray, Discord, OneDrive, Proton VPN, qBittorrent, FileZilla, PowerToys, IDEs/frontends (VS Code, Antigravity, OpenCode Desktop, Gemini, Qwen, OpenBot, AceDeck, Eclipse) y apps Windows/MSIX (Hermes UI, TranslucentTB, Widgets, SearchHost, StartMenu, TextInputHost, Photos, Teams, YourPhone).
- **25 ejecutables de IA y juegos** fijados en `GpuPreference=2` (RTX 5080): `llama-server.exe`, Comfy, LM Studio, Ollama, Upscayl, Krita, ACE Music y juegos en `D:\Juegos\`.
- **Impacto medido en VRAM en reposo (RTX 5080):** **`1.137 MiB` → `546 MiB` (−591 MiB liberados, 15.432 MiB libres)**.

### 2. Actualización del motor `llama.cpp` (`E:\IA\bench\runner`)
- Actualizado de `b12973` (`59b716523`, 04/12/2026) a **`b13554` (`765f2807b`, 20/12/2026, Clang 22.1.8, CUDA 13.5)**.
- Backup conservado en `E:\IA\bench\runner.bak-20261220` durante la validación.

### 3. Benchmarks A/B reales — Muse Glimmer 1.5 30B `IQ4_XS` (`b13554`, `tools` activas, `temp=0.7`)
- **Speculative decoding (`128K`, `ub256`, `KV q4_0`):**
  - `none`: Prosa `51.92 t/s` | Código `48.84 t/s` | Prefill 10.8K `2.446 t/s`.
  - `ngram-simple(4,16)` (antiguo): Prosa `53.67 t/s` | Código `62.52 t/s` (27 % acc; en logs reales de chat largo caía a `41.9–43.9 t/s` por 90 % de fallos).
  - `ngram-map-k4v(8,24,min-hits=2)`: Prosa `48.85 t/s` | Código `50.70 t/s` (7.7 % acc — demasiado conservador).
  - **`ngram-mod(16,16,32)` (GANADOR):** Prosa **`53.42 t/s`** | Código **`74.22 t/s` (+50.1 %, 155/155 = 100 % acc)** | Prefill **`2.451 t/s`** | VRAM libre **`629 / 619 MiB`**.
- **Contextos / KV / `ubatch` / `--load-mode`:**
  - `128K ub512 ngram-mod`: `51.93 / 59.92 t/s`, prefill `2.660 t/s`, `541 / 521 MiB` libres.
  - `192K ub256 ngram-mod`: **`50.01 / 72.19 t/s`**, prefill **`2.425 t/s`**, `305 / 289 MiB` libres (**nuevo perfil máximo 100 % GPU**).
  - `256K ub256 ngram-mod`: `49.83 / 70.68 t/s`, prefill `2.272 t/s`, `171 / 159 MiB` libres (demasiado justo para GUI).
  - `K=f8_e4m3` (descartado): baja a `43.32 / 45.57 t/s` frente a `52.07 / 51.57 t/s` con `q4_0/q4_0`.
  - `--load-mode mmap` (descartado): recarga `4.97 / 4.93 s` vs **`2.34 / 2.36 s`** con **`--load-mode none`**.

### 4. Nuevo `LlamaLauncher.exe` (elimina el antiguo `Qwen4.exe`)
- Eliminados `Qwen4.exe`, `Qwen4.exe.bak-*`, `src/Qwen4Launcher.cs`, `bench/start_qwen4.ps1*`, `chat.html.bak-*` y migrado `Qwen4.ico` → `LlamaLauncher.ico`.
- Creado `E:\IA\src\LlamaLauncher.cs` (tema oscuro moderno, 4 tarjetas de telemetría en vivo, lectura dinámica de `E:\IA\configs.json`, selector `Speculative` al vuelo, checkbox `Visión` automático, `Sincronizar OpenCode`, botón `Liberar VRAM (iGPU)`, `Reiniciar servidor`, `NativeBoost` anti-EcoQoS, `--validate` y `--selftest`).
- Actualizado `E:\IA\bench\start_llama.ps1` (`CUDA_VISIBLE_DEVICES=0`, `-SpecMode`, `-SyncOpenCode`, `samplers` completos de Muse Glimmer `--top-k 64 --top-p 0.95 --min-p 0.05`).
- Actualizado el acceso directo del escritorio: eliminado el antiguo `llama cpp launcher.lnk` y creado limpio **`C:\Users\gamep\Desktop\Llama Launcher.lnk`** → `E:\IA\LlamaLauncher.exe` (icono `E:\IA\LlamaLauncher.ico,0`, carpeta `E:\IA`). Además, `E:\IA\build.ps1` ahora actualiza y limpia automáticamente el acceso directo del escritorio en cada compilación.
- Limpieza de backups innecesarios: eliminados **25 archivos `.bak*`** antiguos (`169.287` B) en `E:\IA` (raíz/`src`/`bench`), OpenCode (`~/.config/opencode/`) y Hermes (`%LOCALAPPDATA%\hermes/`), más `E:\IA\bench\runner.bak-20261220` y temporales de benchmark.
- Actualizado `E:\IA\chat.html` (detección automática vía `/v1/models` y `/props`, badge `tok/s`, métricas por turno y protección contra `reasoning_effort: "none"` en Muse Glimmer).

### 5. Hallazgo crítico en plantilla Jinja de Muse Glimmer 1.5
- Muse Glimmer **NO** acepta `reasoning_effort: "none"` (`HTTP 500`, solo `low`, `medium`, `high`, `xhigh`).
- Corregido en `hermes/config.yaml` (backup `.bak-20261220`: `none` → `low`, `threshold_tokens: 95000`, `proactive_prune_tokens: 75000`) y en `opencode.json` (backup `.bak-20261220`: añadido `muse-glimmer-1.5-30b` con variantes `low/medium/high/xhigh` y `compaction.buffer: "20%"`, `keep.tokens: 20000`).

---

## 2026-12-19 (noche 3) — Optimización adicional de Hermes Agent (`config.yaml`) para `-np 1` local

- **Backup creado:** `C:\Users\gamep\AppData\Local\hermes\config.yaml.bak-20261219`.
- **Cambios aplicados en `C:\Users\gamep\AppData\Local\hermes\config.yaml`:**
  - `platform_toolsets.cli`: reducidos de 17 a **11 toolsets** (retirados `delegation`, `image_gen`, `tts`, `cronjob`, `connections`, `vision`) para bajar el prefill del turno 1 y evitar que subagentes (`delegation`) expulsen la caché KV del único slot (`-np 1`).
  - `auxiliary.title_generation.enabled: false`: evita peticiones de título contra el slot 0 al iniciar chat.
  - `plugins`: desactivados `google` y `hermes-mobile-app-connector` (se mantienen `antigravity-oauth`, `hermes-context-overview`, `hermes-token-speed`).
  - `telemetry.shared_metrics`: `enabled: false`, `send: false`.

---

## 2026-12-19 (noche 2) — Salto a Muse Glimmer 1.5 30B `IQ4_XS` (100 % GPU + `ngram-simple`) y limpieza de modelos

- **Nuevo modelo principal descargado en `E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ4_XS\`:**
  - `Muse-Glimmer-1.5-30B-Uncensored-IQ4_XS.gguf` (`14,17 GiB`, build actualizado `19/12/2026` de AtomicChat).
  - Calidad oficial: `Top-1 = 94,911 %`, **`Mean KL = 0.02357`** (**2,43× menos error que `IQ3_S`** `0.05725` y **mejor incluso que `Q4_K_M`** `0.02527`).
- **Memoria exacta (`-lv 4`, sin `DFlash-2`):**
  - `53/53` capas 100 % en GPU (`CUDA0 model = 13.819,6 MiB`, `CUDA_Host = 681,3 MiB`, `128K KV q4_0 = 495,5 MiB`, `compute ub512 = 318,5 MiB`).
- **Ajuste óptimo verificado con Hermes abierto (`37K` prompt español + `tools`, `temp 0.7`):**
  - **`-b 1024 -ub 256`** libera `+135 MiB` extra de VRAM (`507–566 MiB` libres en `128K`), evita cualquier *eviction* WDDM y mantiene **`2.348–2.355 tok/s`** de prefill (más rápido que `IQ3_S`).
  - **`--spec-type ngram-simple --spec-ngram-simple-size-n 4 --spec-ngram-simple-size-m 16`** (`0 MiB` VRAM, verificación exacta sin pérdida): sube la generación en prosa española + código de `44,4` a **`50,3–54,2 tok/s`** (y más en ediciones/tools repetitivos).
  - **Prueba de estrés real a `97.305` tokens llenos (`128K`):** `ok=True`, **`1.978,9 tok/s` prefill**, `39,5 t/s` base sin ngram, **`463 MiB` VRAM libres**, 0 OOM y 0 spill WDDM.
- **Limpieza de disco en `E:\IA\models` (~44 GB liberados):**
  - Eliminados `Muse-Glimmer-1.5-30B-Uncensored-IQ3_S` (+ DFlash) y `Qwen4-35B-A3B-Uncensored-Heretic-v3-UD-IQ4_XS`.
  - Quedan los 2 modelos óptimos en `Qwen4.exe`: **1) `Muse Glimmer 1.5 30B IQ4_XS (Sin censura - 4 bits)`** (por defecto, `128K`/`160K`/`64K`) y **2) `Qwen4-35B-A3B UD-IQ3_XXS (Original)`** (`128K`/`192K`/`64K` + visión).

---

## 2026-12-19 (noche) — Optimización extrema Muse Glimmer 1.5 30B + DFlash-2 (Hermes real con tools)

- **Hallazgos clave de VRAM (`-lv 4`, RTX 5080 16 GB con Hermes Agent abierto):**
  - Muse Glimmer 1.5 30B tiene **39 capas SWA** (`2560 cells` fijas, `27,4 MiB`) + **13 capas de atención completa** (`~234 MiB` KV `q4_0` por cada `64K` de contexto).
  - El modelo draft `DFlash-2` desperdiciaba **`478 MiB`** de buffer de cómputo por heredar `-ub 512` (más `50 MiB` de KV `f16`). Fijar **`--spec-draft-n-ubatch 32 -ctkd q4_0 -ctvd q4_0`** libera **`~560 MiB` de VRAM** sin ninguna pérdida de velocidad.
  - `DFlash-2` tiene `block_size=16`, pero `llama-server` lo capaba por defecto a `n_max=3`. Subir **`--spec-draft-n-max 12`** (junto con `--samplers "top_k;top_p;min_p;temperature"` para gramática PEG de tools en CPU) dispara la generación de **`85–110 tok/s` → `147–187 tok/s`** en contexto real de `42K` con herramientas activas.
  - `-ub 1024` solo mejora `+3 %` el prefill frente a `-ub 512` (`2.193` vs `2.128 tok/s`) a costa de `~300 MiB` de VRAM; se mantiene **`-b 1024 -ub 512`** en `128K` y `192K`.
- **Benchmarks verificados (Hermes abierto + 42K prompt + tools/gramática):**
  - **`128K` (`-c 131072 -b 1024 -ub 512 --spec-draft-n-ubatch 32 --spec-draft-n-max 12`):** prefill **`2.128 t/s`**, gen **`147,5–179,6 t/s`**, VRAM libre **`660 MiB` idle / `532 MiB` en uso** (**nuevo perfil recomendado**).
  - **`192K` (`-c 196608`):** prefill **`2.119 t/s`** (42K) / **`1.840 t/s`** (128K llenos), gen **`137,4–179,2 t/s`** (42K) / **`70,2–78,6 t/s`** (128.305 tokens reales), VRAM libre **`433 MiB` idle / `243 MiB` a 128K llenos**.
  - **`256K` (`-c 262144`):** arranca y corre a `148,9–178,7 t/s` en 42K, pero deja solo `175–216 MiB` libres (margen justo frente a WDDM; se deja `192K` como techo seguro en GUI).
- **Verificación real vía `hermes.exe` (`192K`, todos los plugins/skills/17 toolsets activos):**
  - Prefill **`2.164 t/s`**, generación **`119,7 t/s`** (`mean len = 4,23`, vs `69,4–81,0 t/s` antes), VRAM libre `247 MiB`.
- **Regla crítica WDDM descubierta en vivo (NO repetir `K=q8_0` en 128K con Hermes+apps GPU):**
  - En `128K`, `K=q8_0` dejó solo `~238 MiB` libres al abrir un chat nuevo en Hermes Desktop, disparando *WDDM VRAM eviction* (prefill cayó de `2.275` a `109 tok/s`, tardando `62,8 s` en 15K tokens).
  - **Solución definitiva:** **`128K` + `KV q4_0/q4_0` + draft `q4_0/q4_0` + `--spec-draft-n-ubatch 32` + `--spec-draft-n-max 4` + `--temp 0.7`** → evita *eviction* WDDM y elimina la penalización de `n_max=8..12` en chat libre en español (donde la aceptación con `temp=1.0` bajaba al `10–15 %`).
- **Cambios aplicados:** actualizados `E:\IA\bench\start_qwen4.ps1`, `E:\IA\src\Qwen4Launcher.cs` (Muse Glimmer `128K` `q4_0` + `n_max=4` + `temp 0.7` por defecto), `E:\IA\configs.json` y `config.yaml` de Hermes (`model.default: muse-glimmer-1.5-30b`, `threshold_tokens: 90000`, `proactive_prune_tokens: 70000`).

---

## 2026-12-19 (tarde) — Lecciones aprendidas (NO repetir errores del pasado)

- **Hermes Agent (`C:\Users\gamep\AppData\Local\hermes\config.yaml`):**
  - **NO poner `threshold_tokens: 40000` ni `prepare_ahead: true` en local (1 solo slot):** provoca bucles de compresión de ~45 s que solo recuperan ~600 tokens y rompen la caché de prefijo (baja al 37 %). Usar **`threshold_tokens: 75000`**, `proactive_prune_tokens: 55000`, `prepare_ahead: false`.
  - **NO dejar `idle_compact_after_seconds: 1800` en local:** dispara compactaciones en segundo plano sobre chats viejos que secuestran el único slot de `llama-server` durante ~100 s y borran la caché del chat activo. Mejor `0`.
  - **Hermes exige mínimo `64.000` tokens de contexto:** no usar perfiles de `32K` con Hermes (da `ValueError`).
  - **Reiniciar Hermes** siempre tras editar `config.yaml` para que recargue el nuevo `effective_threshold`.
- **OpenCode (`C:\Users\gamep\.config\opencode\opencode.json`):**
  - **NO poner `compaction.buffer: "50%"` ni `keep.tokens: 10000` con modelos gratis:** compacta cada ~2 preguntas, gastando peticiones extra del cupo diario y haciendo releer archivos.
  - **Ajuste correcto aplicado:** `auto: true`, `prune: true`, **`buffer: "20%"`**, **`keep.tokens: 20000`**.
- **Comparativa real `state.db` (Muse Glimmer 1.5 30B vs Qwen4 35B-A3B):**
  - `muse-glimmer-1.5-30b`: **−32 % tokens de salida** (`533` vs `783`) y **−23 % *tool calls*/req** (`0,59` vs `0,77`), mejor depuración en proyectos reales (`FlipperPhone`).

---

## 2026-12-19 — Limpieza de perfiles y benchmark real Muse Glimmer 1.5 30B

- **Benchmark real verificado (`gui.log`, RTX 5080 16 GB, `128K`, `KV q4_0`, `DFlash-2`):**
  - Generación sostenida: **`78,16 t/s`** (picos **`84,30 t/s`**).
  - Prefill: **`1.764,73 t/s`**.
  - `DFlash-2`: **`51,8 %`** aceptación (`mean len = 2,55`).
  - Caché de prefijo: **`92,6 %`**.
  - VRAM: **`15.849 / 16.303 MiB`** (`94 %` GPU).
- **Perfiles limpiados en `Qwen4Launcher.cs`:** eliminados `32K` (Hermes exige mínimo `64K`) y `256K`.
  - Qwen4 (`IQ4_XS` / `IQ3_XXS`): `128K` (recomendado), `192K`, `64K`.
  - Muse Glimmer 1.5 (`IQ3_S` + `DFlash-2`): **`128K` (recomendado)**, `64K`.

---

## 2026-12-19 — Arquitectura genérica (`configs.json` + `start_llama.ps1`) + renombre `llama cpp launcher`

- **Nuevo `E:\IA\configs.json`:** 7 presets desacoplados (`qwen4-iq4-128k`, `qwen4-iq4-192k`, `qwen4-iq4-64k`, `qwen4-iq3-128k`, `muse-dense-64k`, `muse-dense-128k`, `muse-dense-32k`), validado en JSON.
- **Nuevo `E:\IA\bench\start_llama.ps1`:** script genérico dirigido por `-ConfigId` + `-ModelPath` que lee `configs.json` y construye los flags de `llama-server.exe` sin lógica fija (`if muse` / `if qwen`). Detecta `*dflash*.gguf` y `*mmproj*.gguf` automáticamente según `use_draft` / `use_mmproj`.
- **Launcher recompilado y sincronizado en GitHub:** título actualizado a **`llama cpp launcher`** en `E:\IA\Qwen4.exe`.

---

## 2026-12-19 — Renombre a `llama cpp launcher` + Muse Glimmer 1.5 30B Uncensored + Optimización Hermes/OpenCode

### Modelos y launcher (`E:\IA`)
- **Nuevo modelo añadido (sin cargar en VRAM aún):**
  - `E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ3_S\Muse-Glimmer-1.5-30B-Uncensored-IQ3_S.gguf` (`11,66 GB`, `AtomicChat/Muse-Glimmer-1.5-30B-Uncensored-GGUF`).
  - Acelerador `DFlash-2`: `E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ3_S\dflash-Muse-Glimmer-1.5-30B-Q4_K_M.gguf` (`1,75 GB`, `unsloth/Muse-Glimmer-1.5-30B-GGUF`).
  - Elegido `IQ3_S` + `DFlash-2` (`13,41 GB`) para caber 100 % en la RTX 5080 (`16 GB` VRAM) con margen para KV cache `q4_0`.
- **Perfiles añadidos en `Qwen4Launcher.cs`:** `64K` (recomendado, `ub1024`), `128K` (`KV q4_0`, `ub512`), `32K` (`ub1024`).
- **Aislamiento de flags en `bench\start_qwen4.ps1`:** rama `if ($isMuse)` con `-ngl 99`, `-md dflash-...`, `--alias muse-glimmer-1.5-30b` (sin flags de MoE ni `mmproj` de Qwen4). Los perfiles y flags de Qwen4 quedan 100 % intactos.
- **Título de la interfaz:** cambiado de `"Qwen4 35B-A3B"` a `"llama cpp launcher"`.
- **Backups locales creados:** `E:\IA\src\Qwen4Launcher.cs.bak-20261219` y `E:\IA\bench\start_qwen4.ps1.bak-20261219`.
- **Git:** commit `2088878` (soporte Muse Glimmer 1.5).

### Optimización de clientes
- **Hermes Agent (`C:\Users\gamep\AppData\Local\hermes\config.yaml`, backup `config.yaml.bak`):**
  - Añadido `tool_output`: `max_bytes: 16384`, `max_lines: 250`, `max_line_length: 400`.
  - Ajustado `compression`: `enabled: true`, `in_place: true`, `tail_mode: lean`, `threshold: 0.65`, **`threshold_tokens: 75000`**, **`proactive_prune_tokens: 55000`**, **`prepare_ahead: false`** (subido desde `40000`/`true` tras detectar bucle de compresión inútil de `45 s` por solo `599` tokens).
  - Desactivados plugins `qqbot` y `weixin`. Todas las skills y toolsets siguen activos.
  - **Pendiente de usuario:** reiniciar Hermes para recargar `75000` en memoria y hacer primer arranque de prueba de Muse Glimmer para anotar t/s reales aquí.
- **OpenCode (`C:\Users\gamep\.config\opencode\opencode.json` y `AGENTS.md`, backups `*.bak-audit`):**
  - `compaction`: `auto: true`, `prune: true`, `buffer: "50%"`, `keep.tokens: 10000`.
  - `browse` MCP mantenido activo (`enabled: true`).
  - Añadida sección "Eficiencia de peticiones (ahorro de cupo)" en `AGENTS.md`.
