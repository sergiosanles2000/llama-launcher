# Configuraciones óptimas de clientes locales (Hermes Agent, OpenCode y Chat Web)

Referencia de los parámetros aplicados en el PC para trabajar contra `http://127.0.0.1:8080/v1` con 1 solo slot (`-np 1`) y los dos perfiles óptimos **`128K`** (`muse-iq4-128k` por defecto y `qwen4-iq3-128k`).

> **Nota crítica de plantillas Jinja:** Muse Glimmer 1.5 admite `low`, `medium`, `high` y `xhigh` (`none` devuelve HTTP 500). Qwen4 en `b13554` admite `xhigh`, `high`, `low` y `off` (`none` devuelve HTTP 500 y `off` choca con `enable_thinking=true`).

---

## 1. Hermes Agent (`%LOCALAPPDATA%\hermes\config.yaml` y `context_length_cache.yaml`)
- `model.default: muse-glimmer-1.5-30b`
- `agent.reasoning_effort: low` (y en `ui-preferences.json` `"llama::muse-glimmer-1.5-30b": {"effort": "low"}`).
- `context_length_cache.yaml`: sincronizado automáticamente al arrancar con `-SyncOpenCode` (`131072`).
- `compression`: `threshold: 0.78`, `threshold_tokens: 102236`, `proactive_prune_tokens: 85196`, `prepare_ahead: false`, `idle_compact_after_seconds: 0`, `min_tail_user_messages: 3`.
- `auxiliary.compression.reasoning_effort: low`, `auxiliary.title_generation.enabled: false`, `auxiliary.approval.reasoning_effort: low`, `auxiliary.goal_judge.reasoning_effort: low`.
- `platform_toolsets.cli`: 11 toolsets activos (retirados `delegation`, `image_gen`, `tts`, `cronjob`, `connections`, `vision` para evitar que tareas en 2º plano expulsen el slot único `-np 1`).

---

## 2. OpenCode (`~/.config/opencode/opencode.json`)
- Registrados los perfiles locales en `providers.llama.models`:
  - **`muse-glimmer-1.5-30b`** (`limit.context: 131072`, `limit.output: 32768`, `input: ["text", "image"]`, variantes `low`/`medium`/`high`/`xhigh`).
  - **`qwen4-35b-a3b-heretic`** (`limit.context: 196608`, `limit.output: 32768`, `input: ["text", "image"]`, variantes `low`/`high`/`xhigh`).
- `compaction`: `auto: true`, `buffer: "27%"`, `keep.tokens: 20000`.
- Desde `LlamaLauncher.exe`, marcar **Sincronizar Hermes y OpenCode** actualiza `limit.context`, modelo activo y toolsets (`vision` / `delegation`) automáticamente al iniciar cualquier perfil.

---

## 3. Chat Web (`E:\IA\chat.html`)
- Servido en `http://127.0.0.1:8081/` por `LlamaLauncher.exe` (recargado desde disco en cada visita).
- Detecta dinámicamente el alias y `n_ctx` real consultando `/v1/models` y `/props`.
- Muestra `Gen t/s`, `Prefill t/s` y `% Spec` por turno y preserva `reasoning_content` en el historial.
