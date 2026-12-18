# Configuraciones óptimas de clientes locales (Hermes Agent y OpenCode)

Referencia de los parámetros aplicados en el PC para trabajar contra `http://127.0.0.1:8080/v1` con 1 solo slot (`-np 1`) y el perfil predeterminado **`128K` (`-c 131072 -ub 1024`)**.

---

## 1. Hermes Agent (`%LOCALAPPDATA%\hermes\config.yaml`)

El primer turno de Hermes consume `~30.800` tokens (*system prompt* + 17 toolsets + catálogo de *skills*). Con `128K` (`131.072`), Hermes detecta `n_ctx` automáticamente vía `/props`, deja `~67.500` tokens libres de conversación y compacta al **75 % (`98.304` tokens)** bajando a `~46K–50K` sin perder el hilo.

Bloque clave en `config.yaml`:

```yaml
compression:
  enabled: true
  in_place: true
  tail_mode: lean
  prepare_ahead: false          # Evita llamadas en 2o plano que roben el unico slot (-np 1)
  progress_notices: true
  min_tail_user_messages: 3     # Mantiene literales los ultimos 3 mensajes del usuario
  protect_last_n: 20
  max_attempts: 5

auxiliary:
  compression:
    reasoning_effort: none      # Compacta en ~12-15 s sin gastar miles de tokens en <think>
    timeout: 300
  title_generation:
    enabled: true
    model_upgrade_enabled: false # Titulos instantaneos sin expulsar la conversacion del slot 0
  approval:
    reasoning_effort: none
  goal_judge:
    reasoning_effort: none
```

> **Nota importante**: En `ui-preferences.json` / selector de Hermes, no usar nunca `effort: "minimal"` (la plantilla Jinja de Qwen4 solo soporta `none`, `low`, `high`, `xhigh`).

---

## 2. OpenCode (`~/.config/opencode/opencode.json`)

A diferencia de Hermes, OpenCode **no** consulta `/props` dinámicamente, por lo que `limit.context` debe coincidir con `131072` (`128K`) para autocompactar a `~104.800` tokens (compatible tanto con el perfil `128K` como con `192K` y `256K`):

```json
{
  "model": "llama/qwen4-35b-a3b",
  "compaction": {
    "auto": true,
    "buffer": "20%",
    "keep": {
      "tokens": 20000
    }
  },
  "providers": {
    "llama": {
      "settings": {
        "baseURL": "http://127.0.0.1:8080/v1",
        "chunkTimeout": false
      },
      "models": {
        "qwen4-35b-a3b": {
          "modelID": "qwen4-35b-a3b",
          "limit": {
            "context": 131072,
            "output": 16384
          }
        }
      }
    }
  }
}
```
