/*
 * ====================================================================================================
 *  QWEN4 LAUNCHER (Qwen4.exe) - MANUAL TECNICO, HARDWARE, MEMORIA Y DECISIONES DE ARQUITECTURA
 *  Ultima auditoria y optimizacion: 2026-12-19
 * ====================================================================================================
 *
 *  PROPÓSITO DE ESTE BLOQUE:
 *  Servir de memoria tecnica permanente del equipo, de la arquitectura del modelo y de todas las
 *  pruebas/ajustes realizados, para no repetir busquedas ni reintroducir parametros descartados
 *  cuando se actualice llama.cpp o se anadan nuevos modelos GGUF en el futuro.
 *
 * ----------------------------------------------------------------------------------------------------
 *  1. HARDWARE EXACTO DE ESTE EQUIPO Y TOPOLOGIA DE DISCOS
 * ----------------------------------------------------------------------------------------------------
 *  - CPU:  AMD Ryzen 7 9700X (Zen 5, 1 CCD, 8 nucleos fisicos / 16 hilos SMT, AVX-512 nativo 512-bit,
 *          VNNI, BF16). llama-server carga automaticamente `ggml-cpu-zen4.dll`.
 *  - GPU:  NVIDIA GeForce RTX 5080 (Blackwell, 16.303 MiB GDDR7, PCIe 5.0 x16, CUDA 13.5).
 *          NOTA WDDM: Windows 11 + ~20 procesos con aceleracion GPU (Brave, Hermes, Antigravity,
 *          EdgeWebView2, NZXT CAM, TranslucentTB, etc.) ocupan ~700-1.100 MiB de VRAM base.
 *          Por seguridad, cada perfil debe dejar >= 500-700 MiB de VRAM libre al cargar el modelo.
 *  - RAM:  32 GB DDR5 (31,1 GiB utilizables en Windows).
 *  - DISCOS:
 *      * C: y D: -> 2x Crucial P510 NVMe PCIe Gen 5 (1 TB). Reservados para SO/programas; SE EVITA
 *        almacenar modelos pesados alli por espacio y para NO generar desgaste (TBW / escrituras).
 *      * E:      -> SSD externo USB 3.2 Gen 2 (JMicron, ~735 MB/s secuenciales, 240 GB) dedicado
 *        exclusivamente a IA (`E:\IA`). Tarda ~40-45 s en cargar 30,5 GB al inicio, a cambio de
 *        0 GB ocupados y 0 desgaste en los SSD internos del PC.
 *
 * ----------------------------------------------------------------------------------------------------
 *  2. ARQUITECTURA INTERNA DE QWEN4-35B-A3B (`qwen4exp`) Y COSTE DE MEMORIA
 * ----------------------------------------------------------------------------------------------------
 *  - Modelo hibrido recurrente MoE (256 expertos, ~3B activos):
 *      * 40 capas recurrentes SSM / Gated DeltaNet (`qwen4exp.ssm.*`): estado fijo por capa, NO usan
 *        KV cache creciente con el contexto, pero NO permiten truncado token a token ni KV shifting.
 *      * 1 sola capa de atencion completa (`full_attention_interval`) con DSA Indexer.
 *      * Shard 2 (10.986,6 MB = 11,0 GB fijos, identico en IQ4_XS e IQ3_XXS): contiene la tabla PLE
 *        de n-gramas `per_layer_token_embd.weight` (`qwen4exp.ple.*`).
 *
 *  - FORMULAS PRACTICAS DE VRAM (RTX 5080 - 16.303 MiB) PARA CALIBRAR FUTUROS MODELOS/PERFILES:
 *      * KV cache + Indexer en `q4_0`: SOLO ~450 MiB por cada 64K de contexto (360 MiB KV + 90 MiB idx)
 *        -> 64K = 450 MiB | 128K = 900 MiB | 192K = 1.350 MiB | 256K = 1.800 MiB | 512K = 3.600 MiB.
 *      * Compute buffer CUDA (`sched_reserve`): depende de `-ub` (ubatch fisico) y `-c` (contexto).
 *        Subir `-ub` de 512 a 1024 cuesta ~280-440 MiB extra de VRAM, pero casi DUPLICA la velocidad
 *        de lectura de prompts largos (de ~1.100 tok/s a ~1.900-2.100 tok/s).
 *      * Cada capa MoE que pasa de CPU a GPU (bajar `--n-cpu-moe` en 1): cuesta ~430-480 MiB de VRAM
 *        y sube notablemente los tok/s de generacion.
 *      * Vision (`--mmproj ... --no-mmproj-offload`): deja el codificador visual bf16 en RAM (~861 MB)
 *        y gasta solo ~100 MiB de VRAM. Desmarcar Vision ahorra 861 MB de RAM y ~100 MiB de VRAM.
 *
 *  - FORMULA CRITICA DE RAM FISICA (31,1 GiB) PARA EVITAR PAGINACION EN `C:\pagefile.sys`:
 *      * Con `--load-mode none`, la tabla PLE (11,0 GB) + las capas MoE en CPU (~11,1 GB en IQ4_XS
 *        con ncmoe=24; ~8,5 GB en IQ3_XXS con ncmoe=21) + mmproj (0,86 GB) se cargan enteros en RAM.
 *      * PELIGRO EVITADO: `llama-server` trae por defecto `--cache-ram 8192` (8 GB) y
 *        `--ctx-checkpoints 32` (~2-2,5 GB). Con 8 GB de cache-ram, el proceso alcanzaba 38,2 GB
 *        comprometidos, desbordaba los 31,1 GiB de RAM, escribia >4 GB en `C:\pagefile.sys` (desgastando
 *        el SSD interno C:) y expulsaba capas MoE a disco (tirones).
 *      * SOLUCION: limitar `--cache-ram` a `1536` MiB en IQ4_XS (30,5 GB totales) y `2560` MiB en
 *        IQ3_XXS (27,4 GB totales), junto con `--ctx-checkpoints 16`. Asi sobra RAM DDR5 y hay
 *        0 escrituras de swap en el SSD C:.
 *
 * ----------------------------------------------------------------------------------------------------
 *  3. OPTIMIZACIONES ACTIVAS Y POR QUE FUNCIONAN
 * ----------------------------------------------------------------------------------------------------
 *  1) `--load-mode none` (imprescindible desde USB):
 *     Lee todo secuencialmente al arrancar, no vuelve a tocar el USB durante el chat y aloja los
 *     expertos de CPU en memoria compatible con DMA rapido por PCIe 5.0 hacia la GPU.
 *     (Con `--load-mode mmap`, CUDA en Windows no puede fijar paginas mmap para DMA de `moe_cache`
 *     y `--lazy-mode` haria lecturas aleatorias por USB en cada token).
 *  2) `--moe-cache-mib 2048` + `--n-cpu-moe N`:
 *     Cache LRU de 2 GB en VRAM para los expertos calientes que viven en CPU. Es la clave que sube
 *     el modelo de ~53 tok/s a ~85-112 tok/s.
 *  3) `--ctx-checkpoints 16 --checkpoint-min-step 2048`:
 *     Al tener 40 capas recurrentes SSM, ante cualquier cambio de historial, cancelacion o alternancia
 *     con un subagente, llama-server solo puede retroceder al ultimo checkpoint. El paso por defecto
 *     (`8192` tokens) obligaba a reevaluar hasta 8K-12K tokens (~8-12 s perdidos). Bajar el paso a
 *     `2048` reduce el peor caso a <1,8 s, y bajar el maximo de `32` a `16` ahorra >1 GB de RAM.
 *  4) `-t 8 -tb 16 --prio 1` + `NativeBoost` (Win32 `SetProcessInformation` Anti-EcoQoS):
 *     - `-t 8`: en generacion 1-token usa 1 hilo por nucleo fisico Zen 5 (evita contencion SMT en la
 *       unidad AVX-512 de 512 bits).
 *     - `-tb 16`: en prefill de prompts grandes desbloquea los 16 hilos SMT (antes heredaba 8).
 *     - `--prio 1` + `NativeBoost`: como `llama-server.exe` corre sin ventana detras del navegador o
 *       IDE, Windows 11 tiende a aplicarle *Efficiency Mode (EcoQoS)*. `NativeBoost` desactiva por API
 *       Win32 el *Power Throttling* y fija `AboveNormal` sin requerir permisos de administrador.
 *  5) `--samplers "top_k;top_p;min_p;temperature"` + `-bs`:
 *     Compatible con sampling en GPU (`-bs`) cuando no hay gramatica; cuando las herramientas activan
 *     gramatica PEG en CPU sobre los ~248.000 tokens de vocabulario, aplicar `top_k` (20) en primer
 *     lugar recorta de 248.320 a 20 candidatos al instante y evita 5 pasadas de samplers inactivos.
 *
 * ----------------------------------------------------------------------------------------------------
 *  4. PRUEBAS YA REALIZADAS Y DESCARTADAS (NO REPETIR EN EL FUTURO)
 * ----------------------------------------------------------------------------------------------------
 *  - [DESCARTADO] Ollama: no expone `--n-cpu-moe` + `--moe-cache-mib`; si se fuerza por variable de
 *    entorno `LLAMA_ARG_N_CPU_MOE`, desactiva su *fit step* y satura VRAM (6,6 tok/s). Su techo real
 *    en este PC fue ~26-57 tok/s frente a 85-112 tok/s en llama-server.
 *  - [DESCARTADO] Decodificacion especulativa / MTP (`--spec-type draft-mtp --spec-draft-n-max 2`):
 *    Aunque acepta ~0,71 tokens extra, verificar 2-3 tokens multiplica el trabajo de las capas MoE en
 *    CPU y BAJA la velocidad real a 51,8-67,1 tok/s. Solo compensa si el 100 % del modelo cabe en VRAM.
 *  - [DESCARTADO] `--moe-cache-cpu-share 0.8`: baja de ~96 a ~77-82 tok/s; en PCIe 5.0 x16 la RTX 5080
 *    sube expertos por DMA mas rapido de lo que la CPU los calcula en caso de fallo de cache.
 *  - [DESCARTADO] `--poll 100` y `--prio 2`: el spin-wait al 100 % compite con los hilos del driver
 *    CUDA. Mantener `--poll` por defecto (50) y `--prio 1`.
 *  - [DESCARTADO] `--no-reasoning-preserve`: en modelos hibridos SSM (`qwen4exp`), si la plantilla
 *    borra el `<think>` del turno anterior en el siguiente turno, rompe la coincidencia del prefijo
 *    (`f_keep < 1.0`) y fuerza un rollback SSM de miles de tokens en CADA mensaje. Dejar por defecto.
 *  - [DESCARTADO] `--cache-reuse N`: el *KV shifting* con RoPE no es aplicable a las 40 capas SSM.
 *  - [DESCARTADO] Separar `-b 2048 -ub 512` con `-np 1`: el tamano real de GEMM en CUDA y la velocidad
 *    de prefill dependen exclusivamente de `-ub`.
 *  - [DESCARTADO] KV cache en `q8_0`: obliga a subir `ncmoe` (+1 capa en CPU) y rinde ~9 tok/s menos
 *    que `q4_0` sin mejora perceptible.
 *
 * ----------------------------------------------------------------------------------------------------
 *  5. SINCRONIZACION CON CLIENTES LOCALES (HERMES AGENT, OPENCODE Y CHAT.HTML)
 * ----------------------------------------------------------------------------------------------------
 *  - Por que `128K` (`131072`, `ub 1024`) es el perfil por defecto:
 *      El primer turno de Hermes Agent ya envia ~30.800 tokens (system prompt + 17 toolsets + skills).
 *      `64K` y `32K` quedan cortos para Hermes (solo usarlos en `chat.html` o tareas sin tools).
 *      En `128K` con `ub 1024`, esos 31K iniciales se leen un ~70 % mas rapido (~16 s vs ~27 s),
 *      quedan ~67.500 tokens libres de conversacion antes de compactar a los 98.304 tokens (75 %),
 *      sobra mas VRAM que en 192K y nunca se cae a la zona lenta de >120K tokens.
 *  - Ajustes clave aplicados en `C:\Users\gamep\AppData\Local\hermes\config.yaml`:
 *      * `compression.prepare_ahead: false` -> evita que Hermes lance resumenes en segundo plano que
 *        roben el unico slot (`-np 1`) en mitad del chat.
 *      * `auxiliary.compression: { reasoning_effort: none, timeout: 300 }` -> evita que el resumidor
 *        gaste ~100 s generando miles de tokens `<think>` (compacta en ~12-15 s).
 *      * `auxiliary.title_generation.model_upgrade_enabled: false` -> usa titulos locales instantaneos
 *        sin llamadas extra al LLM que expulsen la conversacion principal de la cache del slot 0.
 *      * `compression.min_tail_user_messages: 3` -> conserva siempre literales los ultimos 3 mensajes
 *        del usuario al compactar para no perder nunca el hilo.
 *      * En `ui-preferences.json`: nunca usar `"effort": "minimal"` (la plantilla Jinja de Qwen4 solo
 *        admite `none`, `low`, `high`, `xhigh`; `minimal` devuelve HTTP 400).
 *  - Ajustes clave en `C:\Users\gamep\.config\opencode\opencode.json`:
 *      * OpenCode NO lee `/props` dinamicamente (Hermes si). Por eso `limit.context` en OpenCode esta
 *        fijado en `131072` con `compaction.buffer: "20%"` (compacta a ~104.800 tokens y es seguro
 *        tanto en 128K como en 192K/256K). Si algun dia se usa 64K en OpenCode, bajar `limit.context`.
 *  - Ajuste clave en `E:\IA\chat.html`:
 *      * Al guardar la respuesta del asistente en `history`, se incluye `reasoning_content` si hubo
 *        razonamiento, garantizando `f_keep = 1.000` (acierto 100 % de cache en el turno siguiente).
 *
 * ----------------------------------------------------------------------------------------------------
 *  6. RECETA PARA ANADIR UN MODELO NUEVO EN EL FUTURO Y COMO RECOMPILAR `Qwen4.exe`
 * ----------------------------------------------------------------------------------------------------
 *  - Para anadir otro modelo GGUF:
 *      1) Guardar el GGUF en `E:\IA\models\<CarpetaModelo>\archivo.gguf`.
 *      2) Anadir su ruta en `ModelPaths`, su nombre en `_cmbModel.Items`, y sus 5 filas
 *         `{ Ctx, Ncmoe, MoeCacheMiB, Ubatch, CacheRamMiB }` en `ProfilesByModel` + `ProfileLabelsByModel`.
 *      3) Si el modelo es denso (no MoE), `llama-server` usa `-ngl N` en vez de `--n-cpu-moe`.
 *         Si es MoE, ajustar `Ncmoe` dejando ~600-800 MiB de VRAM libre y calcular `CacheRamMiB`
 *         para que `RAM usada total` quede siempre >= 3-4 GB por debajo de los 31,1 GiB del sistema.
 *  - Comando de compilacion directa (C# 5 nativo de Windows, NO requiere Visual Studio ni SDK extra):
 *      C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /optimize+ /target:winexe ^
 *          /win32icon:"E:\IA\Qwen4.ico" /r:System.dll /r:System.Drawing.dll ^
 *          /r:System.Windows.Forms.dll /out:"E:\IA\Qwen4.exe" "E:\IA\src\Qwen4Launcher.cs"
 *    (Nota: respetar sintaxis C# 5.0 para `Framework64\v4.0.30319\csc.exe`: usar `string.Format`
 *    en lugar de `$"..."` y evitar el operador `?.`).
 * ====================================================================================================
 */

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Qwen4Launcher
{
    internal static class NativeBoost
    {
        private const int ProcessPowerThrottling = 4;
        private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
        private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_POWER_THROTTLING_STATE
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;

            public MEMORYSTATUSEX()
            {
                dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessInformation(
            IntPtr hProcess,
            int ProcessInformationClass,
            ref PROCESS_POWER_THROTTLING_STATE ProcessInformation,
            int ProcessInformationSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        private static int _lastBoostedPid;

        public static void BoostServerProcess()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("llama-server");
                for (int i = 0; i < procs.Length; i++)
                {
                    using (Process p = procs[i])
                    {
                        if (p.Id == _lastBoostedPid)
                        {
                            continue;
                        }
                        try
                        {
                            PROCESS_POWER_THROTTLING_STATE state = new PROCESS_POWER_THROTTLING_STATE();
                            state.Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION;
                            state.ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                            state.StateMask = 0; // Desactiva EcoQoS / Efficiency Mode en segundo plano
                            SetProcessInformation(p.Handle, ProcessPowerThrottling,
                                ref state, Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
                        }
                        catch
                        {
                        }
                        try
                        {
                            if (p.PriorityClass == ProcessPriorityClass.Normal ||
                                p.PriorityClass == ProcessPriorityClass.BelowNormal ||
                                p.PriorityClass == ProcessPriorityClass.Idle)
                            {
                                p.PriorityClass = ProcessPriorityClass.AboveNormal;
                            }
                        }
                        catch
                        {
                        }
                        _lastBoostedPid = p.Id;
                    }
                }
            }
            catch
            {
            }
        }

        public static bool TryGetSystemRamGb(out double usedGb, out double freeGb, out double totalGb)
        {
            usedGb = 0;
            freeGb = 0;
            totalGb = 0;
            try
            {
                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
                {
                    double div = 1024.0 * 1024.0 * 1024.0;
                    totalGb = mem.ullTotalPhys / div;
                    freeGb = mem.ullAvailPhys / div;
                    usedGb = totalGb - freeGb;
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }
    }
    internal enum SrvState
    {
        Stopped,
        Loading,
        Running
    }

    internal static class Probe
    {
        public static bool Health(int ms)
        {
            return Get("http://127.0.0.1:8080/health", ms) == 200;
        }

        public static bool WebUi(int ms)
        {
            return Get("http://127.0.0.1:8080/", ms) == 200;
        }

        public static int Status(string url, int ms)
        {
            return Get(url, ms);
        }

        private static int Get(string url, int ms)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = ms;
                req.ReadWriteTimeout = ms;
                req.Proxy = null;
                req.KeepAlive = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return (int)resp.StatusCode;
                }
            }
            catch (WebException we)
            {
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r != null)
                {
                    return (int)r.StatusCode;
                }
                return 0;
            }
            catch
            {
                return 0;
            }
        }
    }

    internal static class ChatServer
    {
        private static TcpListener _listener;
        private static string _html;
        private static readonly object _lock = new object();

        public static string Start(string htmlPath)
        {
            lock (_lock)
            {
                if (_listener != null)
                {
                    return "http://127.0.0.1:8081/";
                }
                try
                {
                    _html = File.ReadAllText(htmlPath, Encoding.UTF8);
                    TcpListener l = new TcpListener(IPAddress.Loopback, 8081);
                    l.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    l.Start();
                    _listener = l;
                    System.Threading.Thread t = new System.Threading.Thread(Loop);
                    t.IsBackground = true;
                    t.Start();
                    return "http://127.0.0.1:8081/";
                }
                catch
                {
                    _listener = null;
                    return null;
                }
            }
        }

        private static void Loop()
        {
            while (true)
            {
                TcpClient c = null;
                try
                {
                    c = _listener.AcceptTcpClient();
                }
                catch
                {
                    return;
                }
                System.Threading.ThreadPool.QueueUserWorkItem(delegate(object o) { Serve((TcpClient)o); }, c);
            }
        }

        private static void Serve(TcpClient c)
        {
            try
            {
                using (c)
                using (NetworkStream ns = c.GetStream())
                {
                    c.ReceiveTimeout = 3000;
                    byte[] buf = new byte[4096];
                    int n = ns.Read(buf, 0, buf.Length);
                    string req = Encoding.ASCII.GetString(buf, 0, n);
                    byte[] body;
                    string head;

                    if (req.StartsWith("GET /favicon"))
                    {
                        body = new byte[0];
                        head = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    }
                    else
                    {
                        body = Encoding.UTF8.GetBytes(_html);
                        head = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n" +
                            "Content-Length: " + body.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                    }

                    byte[] hb = Encoding.ASCII.GetBytes(head);
                    ns.Write(hb, 0, hb.Length);
                    if (body.Length > 0)
                    {
                        ns.Write(body, 0, body.Length);
                    }
                    ns.Flush();
                }
            }
            catch
            {
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                bool up = Probe.Health(1500);
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "qwen4-selftest.txt"), up ? "UP" : "DOWN");
                }
                catch
                {
                }
                return up ? 0 : 1;
            }

            if (args.Length > 0 && string.Equals(args[0], "--chat", StringComparison.OrdinalIgnoreCase))
            {
                string html = Path.Combine(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), "chat.html");
                string url = File.Exists(html) ? ChatServer.Start(html) : null;
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "qwen4-chat-url.txt"),
                        url == null ? "ERROR" : url);
                }
                catch
                {
                }
                if (url == null)
                {
                    return 1;
                }
                Application.Run(new ApplicationContext());
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly string _bench;
        private readonly string _script;
        private readonly string _runner;
        private readonly string _logs;
        private readonly Timer _timer;

        private Process _proc;
        private StreamWriter _logWriter;
        private SrvState _state = SrvState.Stopped;
        private bool _probing;
        private bool _vramBusy;
        private int _vramTick;
        private string _prefillStatus;

        private Label _lblTitle;
        private Label _lblSpeed;
        private Label _lblStatus;
        private Label _lblModel;
        private ComboBox _cmbModel;
        private Label _lblReparto;
        private Label _lblVram;
        private Label _lblHint;
        private Label _lblLog;
        private Button _btnStart;
        private Button _btnStop;
        private Button _btnChat;
        private Button _btnFolder;
        private ComboBox _cmbNcmoe;
        private CheckBox _chkVision;
        private CheckBox _chkKeep;
        private ProgressBar _bar;
        private TextBox _txtLog;

        public MainForm()
        {
            string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            _bench = Path.Combine(root, "bench");
            if (!Directory.Exists(_bench))
            {
                _bench = @"E:\IA\bench";
            }
            _script = Path.Combine(_bench, "start_qwen4.ps1");
            _runner = Path.Combine(_bench, "runner", "llama-server.exe");
            _logs = Path.Combine(_bench, "logs");
            try
            {
                Directory.CreateDirectory(_logs);
            }
            catch
            {
            }

            BuildUi();

            _timer = new Timer();
            _timer.Interval = 2000;
            _timer.Tick += delegate { RefreshState(); };
            _timer.Start();
            RefreshState();
            RefreshVram();
        }

        private void BuildUi()
        {
            Text = "Qwen4 35B-A3B - llama.cpp";
            ClientSize = new Size(640, 470);
            MinimumSize = new Size(580, 430);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            BackColor = Color.FromArgb(246, 247, 250);
            DoubleBuffered = true;
            try
            {
                if (File.Exists(_runner))
                {
                    Icon = Icon.ExtractAssociatedIcon(_runner);
                }
            }
            catch
            {
            }

            _lblTitle = new Label();
            _lblTitle.Text = "llama cpp launcher";
            _lblTitle.Font = new Font("Segoe UI Semibold", 18F);
            _lblTitle.ForeColor = Color.FromArgb(32, 34, 44);
            _lblTitle.SetBounds(16, 10, 360, 34);

            _lblSpeed = new Label();
            _lblSpeed.Text = "--.- tok/s";
            _lblSpeed.Font = new Font("Segoe UI Semibold", 16F);
            _lblSpeed.ForeColor = Color.FromArgb(24, 132, 64);
            _lblSpeed.TextAlign = ContentAlignment.MiddleRight;
            _lblSpeed.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblSpeed.SetBounds(384, 12, 240, 32);

            Label sub = new Label();
            sub.Text = "llama.cpp local - hasta 256K de contexto - vision y herramientas";
            sub.ForeColor = Color.FromArgb(110, 114, 128);
            sub.SetBounds(18, 42, 520, 18);

            _lblStatus = new Label();
            _lblStatus.Text = "Comprobando...";
            _lblStatus.Font = new Font("Segoe UI", 12F, FontStyle.Bold);
            _lblStatus.SetBounds(16, 66, 608, 26);

            _bar = new ProgressBar();
            _bar.SetBounds(16, 96, 608, 7);
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 30;
            _bar.Visible = false;

            _lblModel = new Label();
            _lblModel.Text = "Modelo:";
            _lblModel.SetBounds(16, 112, 150, 22);
            _lblModel.TextAlign = ContentAlignment.MiddleLeft;

            _cmbModel = new ComboBox();
            _cmbModel.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbModel.SetBounds(170, 110, 454, 24);
            _cmbModel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _cmbModel.Items.AddRange(new object[]
            {
                "Qwen4-35B-A3B Heretic-v3 UD-IQ4_XS (Sin censura)",
                "Qwen4-35B-A3B UD-IQ3_XXS (Original)",
                "Muse Glimmer 1.5 30B IQ3_S (Sin censura + DFlash-2)"
            });
            _cmbModel.SelectedIndex = 0;

            _lblReparto = new Label();
            _lblReparto.Text = "Perfil:";
            _lblReparto.SetBounds(16, 142, 150, 22);
            _lblReparto.TextAlign = ContentAlignment.MiddleLeft;

            _cmbNcmoe = new ComboBox();
            _cmbNcmoe.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbNcmoe.SetBounds(170, 140, 454, 24);
            _cmbNcmoe.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            PopulateProfileItems(0, 0);
            _cmbModel.SelectedIndexChanged += delegate
            {
                PopulateProfileItems(_cmbModel.SelectedIndex, _cmbNcmoe.SelectedIndex);
            };

            _chkVision = new CheckBox();
            _chkVision.Text = "Vision (-861 MB RAM si off)";
            _chkVision.SetBounds(170, 170, 175, 22);
            _chkVision.Checked = true;

            _chkKeep = new CheckBox();
            _chkKeep.Text = "Dejar el servidor en marcha al cerrar";
            _chkKeep.SetBounds(350, 170, 274, 22);
            _chkKeep.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _chkKeep.Checked = true;

            _btnStart = MakeButton("Iniciar servidor", 16, 202, 152, Color.FromArgb(28, 138, 70));
            _btnStop = MakeButton("Detener", 178, 202, 116, Color.FromArgb(178, 46, 46));
            _btnChat = MakeButton("Abrir chat", 304, 202, 116, Color.FromArgb(42, 92, 190));
            _btnFolder = MakeButton("Abrir carpeta", 430, 202, 194, Color.FromArgb(92, 97, 112));

            _lblVram = new Label();
            _lblVram.Text = "VRAM: consultando...";
            _lblVram.ForeColor = Color.FromArgb(100, 104, 118);
            _lblVram.SetBounds(16, 248, 608, 20);
            _lblVram.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _lblHint = new Label();
            _lblHint.Text = "OpenCode y Hermes ya apuntan a este servidor.";
            _lblHint.ForeColor = Color.FromArgb(100, 104, 118);
            _lblHint.SetBounds(16, 268, 608, 20);
            _lblHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _lblLog = new Label();
            _lblLog.Text = "Registro";
            _lblLog.ForeColor = Color.FromArgb(110, 114, 128);
            _lblLog.SetBounds(16, 294, 120, 18);

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.WordWrap = false;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.Font = new Font("Consolas", 8.25F);
            _txtLog.BackColor = Color.FromArgb(24, 26, 30);
            _txtLog.ForeColor = Color.FromArgb(198, 228, 198);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.SetBounds(16, 314, 608, 140);
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            Controls.Add(_lblTitle);
            Controls.Add(_lblSpeed);
            Controls.Add(sub);
            Controls.Add(_lblStatus);
            Controls.Add(_bar);
            Controls.Add(_lblModel);
            Controls.Add(_cmbModel);
            Controls.Add(_lblReparto);
            Controls.Add(_cmbNcmoe);
            Controls.Add(_chkVision);
            Controls.Add(_chkKeep);
            Controls.Add(_btnStart);
            Controls.Add(_btnStop);
            Controls.Add(_btnChat);
            Controls.Add(_btnFolder);
            Controls.Add(_lblVram);
            Controls.Add(_lblHint);
            Controls.Add(_lblLog);
            Controls.Add(_txtLog);

            _btnStart.Click += delegate { StartServer(); };
            _btnStop.Click += delegate { StopServer(true); };
            _btnChat.Click += delegate { OpenChat(); };
            _btnFolder.Click += delegate
            {
                try
                {
                    Process.Start("explorer.exe", _bench);
                }
                catch
                {
                }
            };
            FormClosing += OnClosing;
        }

        private static Button MakeButton(string text, int x, int y, int w, Color back)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 38);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI Semibold", 9.5F);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        private static readonly string[] ModelPaths = new string[]
        {
            @"E:\IA\models\Qwen4-35B-A3B-Uncensored-Heretic-v3-UD-IQ4_XS\Qwen4-35B-A3B-Uncensored-Heretic-v3-UD-IQ4_XS-00001-of-00002.gguf",
            @"E:\IA\models\Qwen4-35B-A3B-UD-IQ3_XXS\Qwen4-35B-A3B-UD-IQ3_XXS-00001-of-00002.gguf",
            @"E:\IA\models\Muse-Glimmer-1.5-30B-Uncensored-IQ3_S\Muse-Glimmer-1.5-30B-Uncensored-IQ3_S.gguf"
        };

        // Columnas: { Ctx, Ncmoe, MoeCacheMiB, Ubatch, CacheRamMiB }
        private static readonly int[][][] ProfilesByModel = new int[][][]
        {
            // UD-IQ4_XS (~19.6 GB shard 1 + 11.0 GB PLE): CacheRam 1536 MiB evita paginar en C:\pagefile.sys con 32 GB RAM
            new int[][]
            {
                new int[] { 131072, 24, 2048, 1024, 1536 },
                new int[] { 196608, 24, 2048, 512,  1536 },
                new int[] { 262144, 25, 2048, 512,  1536 },
                new int[] { 65536,  22, 2048, 1024, 1536 },
                new int[] { 32768,  20, 2048, 1024, 1536 }
            },
            // UD-IQ3_XXS (~16.4 GB shard 1 + 11.0 GB PLE): 3.1 GB mas ligero en RAM -> CacheRam 2560 MiB y menos capas en CPU
            new int[][]
            {
                new int[] { 131072, 21, 2048, 1024, 2560 },
                new int[] { 196608, 21, 2048, 512,  2560 },
                new int[] { 262144, 22, 2048, 512,  2560 },
                new int[] { 65536,  18, 2048, 1024, 2560 },
                new int[] { 32768,  16, 2048, 1024, 2560 }
            },
            // Muse Glimmer 1.5 30B Uncensored IQ3_S (~11.66 GB denso + ~1.75 GB DFlash-2): 100% VRAM con KV q4_0
            new int[][]
            {
                new int[] { 65536,  0, 0, 1024, 2560 },
                new int[] { 131072, 0, 0, 512,  2560 },
                new int[] { 32768,  0, 0, 1024, 2560 }
            }
        };

        private static readonly string[][] ProfileLabelsByModel = new string[][]
        {
            new string[]
            {
                "128K - recomendado Hermes/OpenCode (~85 tok/s, lectura ~1.900 tok/s, ub1024)",
                "192K - contexto amplio (~85 tok/s, lectura ~1.150 tok/s, ub512)",
                "256K - contexto largo (nc25, ub512)",
                "64K - turbo ~95 tok/s (chat ligero sin Hermes, nc22, ub1024)",
                "32K - maxima velocidad ~102+ tok/s (chat ligero sin Hermes, nc20, ub1024)"
            },
            new string[]
            {
                "128K - recomendado Hermes/OpenCode (~90 tok/s, lectura ~2.100 tok/s, ub1024)",
                "192K - contexto amplio (~88 tok/s, lectura ~1.300 tok/s, ub512)",
                "256K - contexto largo (nc22, ub512)",
                "64K - turbo ~100 tok/s (chat ligero sin Hermes, nc18, ub1024)",
                "32K - maxima velocidad ~112 tok/s (chat ligero sin Hermes, nc16, ub1024)"
            },
            new string[]
            {
                "64K - recomendado 16GB VRAM (denso IQ3_S + DFlash-2, ub1024)",
                "128K - contexto amplio (denso IQ3_S + DFlash-2, KV q4_0, ub512)",
                "32K - maxima holgura VRAM (denso IQ3_S + DFlash-2, ub1024)"
            }
        };

        private void PopulateProfileItems(int modelIdx, int keepIdx)
        {
            if (modelIdx < 0 || modelIdx >= ProfileLabelsByModel.Length)
            {
                modelIdx = 0;
            }
            string[] labels = ProfileLabelsByModel[modelIdx];
            if (keepIdx < 0 || keepIdx >= labels.Length)
            {
                keepIdx = 0;
            }
            _cmbNcmoe.Items.Clear();
            for (int i = 0; i < labels.Length; i++)
            {
                _cmbNcmoe.Items.Add(labels[i]);
            }
            _cmbNcmoe.SelectedIndex = keepIdx;
        }

        private string SelectedModelPath()
        {
            int idx = _cmbModel.SelectedIndex;
            if (idx < 0 || idx >= ModelPaths.Length)
            {
                idx = 0;
            }
            return ModelPaths[idx];
        }

        private int[] SelectedNcmoe()
        {
            int midx = _cmbModel.SelectedIndex;
            if (midx < 0 || midx >= ProfilesByModel.Length)
            {
                midx = 0;
            }
            int[][] profs = ProfilesByModel[midx];
            int idx = _cmbNcmoe.SelectedIndex;
            if (idx < 0 || idx >= profs.Length)
            {
                idx = 0;
            }
            return profs[idx];
        }

        private static string FindPwsh()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] cands = new string[]
            {
                Path.Combine(local, @"Microsoft\WindowsApps\pwsh.exe"),
                @"C:\Program Files\PowerShell\7\pwsh.exe",
                @"C:\Program Files\PowerShell\7-preview\pwsh.exe",
                @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"
            };
            foreach (string c in cands)
            {
                try
                {
                    if (File.Exists(c))
                    {
                        return c;
                    }
                }
                catch
                {
                }
            }
            string path = Environment.GetEnvironmentVariable("PATH");
            if (path != null)
            {
                foreach (string d in path.Split(';'))
                {
                    if (d.Trim().Length == 0)
                    {
                        continue;
                    }
                    try
                    {
                        string f = Path.Combine(d.Trim(), "pwsh.exe");
                        if (File.Exists(f))
                        {
                            return f;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            return "powershell.exe";
        }

        private void StartServer()
        {
            if (_state != SrvState.Stopped)
            {
                return;
            }
            if (!File.Exists(_script))
            {
                MessageBox.Show(this, "No encuentro el lanzador:\n" + _script, "Qwen4",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                int[] p = SelectedNcmoe();
                string modelPath = SelectedModelPath();
                string modelLabel = _cmbModel.SelectedItem != null ? _cmbModel.SelectedItem.ToString() : "Qwen4";
                string profileName = _cmbNcmoe.SelectedItem != null ? _cmbNcmoe.SelectedItem.ToString() : "192K";
                int ctx = p[0];
                int ncmoe = p[1];
                int cache = p[2];
                int ub = p[3];
                int cram = p.Length > 4 ? p[4] : 1536;
                _prefillStatus = null;
                OpenLog();
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = FindPwsh();
                psi.Arguments = string.Format(
                    "-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -ModelPath \"{1}\" -Ctx {2} -Ncmoe {3} -MoeCache {4} -Ubatch {5} -CacheRam {6}{7}",
                    _script, modelPath, ctx, ncmoe, cache, ub, cram, _chkVision.Checked ? "" : " -NoVision");
                psi.WorkingDirectory = _bench;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                _proc = new Process();
                _proc.StartInfo = psi;
                _proc.EnableRaisingEvents = true;
                _proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null)
                    {
                        AppendLog(e.Data);
                    }
                };
                _proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null)
                    {
                        AppendLog(e.Data);
                    }
                };
                _proc.Exited += delegate
                {
                    SafeUi(delegate { SetState(SrvState.Stopped); });
                };
                _proc.Start();
                _proc.BeginOutputReadLine();
                _proc.BeginErrorReadLine();

                string logProfile = modelLabel + " | " + profileName;
                AppendLog(string.Format("[{0}] iniciando servidor ({1}{2})",
                    DateTime.Now.ToString("HH:mm:ss"), logProfile,
                    _chkVision.Checked ? ", vision" : ", sin vision"));
                SetState(SrvState.Loading);
            }
            catch (Exception ex)
            {
                AppendLog("ERROR al iniciar: " + ex.Message);
                MessageBox.Show(this, "No se pudo iniciar:\n" + ex.Message, "Qwen4",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void StopServer(bool log)
        {
            try
            {
                if (_proc != null && !_proc.HasExited)
                {
                    KillTree(_proc.Id);
                }
            }
            catch
            {
            }

            bool any = false;
            try
            {
                foreach (Process p in Process.GetProcessesByName("llama-server"))
                {
                    try
                    {
                        p.Kill();
                        any = true;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            _proc = null;
            SetState(SrvState.Stopped);
            if (log)
            {
                AppendLog(string.Format("[{0}] servidor detenido{1}",
                    DateTime.Now.ToString("HH:mm:ss"), any ? "" : " (no habia proceso activo)"));
            }
        }

        private static void KillTree(int pid)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("taskkill", "/PID " + pid + " /T /F");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(5000);
                }
            }
            catch
            {
            }
        }

        private void OpenChat()
        {
            string chat = Path.Combine(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), "chat.html");
            string url = null;

            if (File.Exists(chat))
            {
                url = ChatServer.Start(chat);
            }
            if (url == null && Probe.Status("http://127.0.0.1:8081/", 800) == 200)
            {
                url = "http://127.0.0.1:8081/";
            }

            try
            {
                if (url != null)
                {
                    Process.Start(url);
                }
                else if (File.Exists(chat))
                {
                    Process.Start(chat);
                }
                else
                {
                    Process.Start("http://127.0.0.1:8080/");
                }
            }
            catch
            {
            }
        }

        private void RefreshState()
        {
            if (_probing)
            {
                return;
            }
            _probing = true;

            Task.Run(delegate
            {
                bool up = false;
                bool mine = false;
                try
                {
                    up = Probe.Health(1200);
                }
                catch
                {
                }
                try
                {
                    mine = _proc != null && !_proc.HasExited;
                }
                catch
                {
                }

                if (up)
                {
                    NativeBoost.BoostServerProcess();
                }

                SafeUi(delegate
                {
                    _probing = false;
                    if (up)
                    {
                        SetState(SrvState.Running);
                    }
                    else if (mine)
                    {
                        SetState(SrvState.Loading);
                    }
                    else
                    {
                        SetState(SrvState.Stopped);
                    }

                    _vramTick++;
                    if (_vramTick >= 2)
                    {
                        _vramTick = 0;
                        RefreshVram();
                    }
                });
            });
        }

        private void SetState(SrvState s)
        {
            _state = s;

            if (s == SrvState.Stopped)
            {
                _prefillStatus = null;
                _lblStatus.Text = "Detenido";
                _lblStatus.ForeColor = Color.FromArgb(176, 48, 48);
            }
            else if (s == SrvState.Loading)
            {
                _lblStatus.Text = "Cargando modelo desde USB... (~45 s)";
                _lblStatus.ForeColor = Color.FromArgb(190, 120, 0);
            }
            else if (_prefillStatus != null)
            {
                _lblStatus.Text = _prefillStatus;
                _lblStatus.ForeColor = Color.FromArgb(32, 102, 196);
            }
            else
            {
                _lblStatus.Text = "En marcha - listo para OpenCode y Hermes";
                _lblStatus.ForeColor = Color.FromArgb(24, 132, 64);
            }

            _bar.Visible = (s == SrvState.Loading);
            _btnStart.Enabled = (s == SrvState.Stopped);
            _btnStop.Enabled = (s != SrvState.Stopped);
            _btnChat.Enabled = (s == SrvState.Running);
            _cmbModel.Enabled = (s == SrvState.Stopped);
            _cmbNcmoe.Enabled = (s == SrvState.Stopped);
            _chkVision.Enabled = (s == SrvState.Stopped);
        }

        private void RefreshVram()
        {
            if (_vramBusy)
            {
                return;
            }
            _vramBusy = true;

            Task.Run(delegate
            {
                string txt = "VRAM: no disponible";
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("nvidia-smi",
                        "--query-gpu=memory.used,memory.free --format=csv,noheader,nounits");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;

                    using (Process p = Process.Start(psi))
                    {
                        string o = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(4000);
                        string[] parts = o.Trim().Split(',');
                        if (parts.Length >= 2)
                        {
                            double used = double.Parse(parts[0].Trim(),
                                System.Globalization.CultureInfo.InvariantCulture);
                            double free = double.Parse(parts[1].Trim(),
                                System.Globalization.CultureInfo.InvariantCulture);
                            txt = string.Format(
                                "VRAM: {0:0.0}/{1:0.0} GB ({2:0.0} libres)",
                                used / 1024.0, (used + free) / 1024.0, free / 1024.0);
                            double rUsed, rFree, rTot;
                            if (NativeBoost.TryGetSystemRamGb(out rUsed, out rFree, out rTot))
                            {
                                txt += string.Format("   |   RAM: {0:0.0}/{1:0.0} GB ({2:0.0} libres)",
                                    rUsed, rTot, rFree);
                            }
                        }
                    }
                }
                catch
                {
                }

                SafeUi(delegate
                {
                    _vramBusy = false;
                    _lblVram.Text = txt;
                });
            });
        }

        private void OpenLog()
        {
            try
            {
                if (_logWriter != null)
                {
                    _logWriter.Flush();
                    _logWriter.Close();
                }
                _logWriter = new StreamWriter(Path.Combine(_logs, "gui.log"), false, Encoding.UTF8);
                _logWriter.AutoFlush = true;
            }
            catch
            {
                _logWriter = null;
            }
        }

        private void AppendLog(string line)
        {
            if (line == null || IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<string>(AppendLog), line);
                }
                catch
                {
                }
                return;
            }

            if (_txtLog.TextLength > 140000)
            {
                _txtLog.Text = _txtLog.Text.Substring(_txtLog.TextLength - 60000);
                _txtLog.SelectionStart = _txtLog.TextLength;
            }
            _txtLog.AppendText(line + Environment.NewLine);

            UpdateSpeedFromLine(line);

            if (_logWriter != null)
            {
                try
                {
                    _logWriter.WriteLine(line);
                }
                catch
                {
                }
            }
        }

        private void UpdateSpeedFromLine(string line)
        {
            if (_lblSpeed == null)
            {
                return;
            }
            if (line.IndexOf("prompt processing, n_tokens =", StringComparison.Ordinal) >= 0)
            {
                int pIdx = line.IndexOf("progress =", StringComparison.Ordinal);
                int sIdx = line.LastIndexOf('/');
                int tpsIdx = line.IndexOf("tokens per second", StringComparison.Ordinal);
                string pctTxt = "";
                string ppTps = "";
                if (pIdx >= 0)
                {
                    int c = line.IndexOf(',', pIdx);
                    if (c > pIdx + 10)
                    {
                        double pr;
                        if (double.TryParse(line.Substring(pIdx + 10, c - pIdx - 10).Trim(),
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out pr))
                        {
                            pctTxt = string.Format(" {0:0}%", pr * 100.0);
                        }
                    }
                }
                if (sIdx >= 0 && tpsIdx > sIdx)
                {
                    ppTps = " (" + line.Substring(sIdx + 1, tpsIdx - sIdx - 1).Trim() + " tok/s)";
                }
                _prefillStatus = "Leyendo prompt" + pctTxt + ppTps + "...";
                if (_state == SrvState.Running)
                {
                    SetState(SrvState.Running);
                }
                return;
            }
            if (_prefillStatus != null &&
                (line.IndexOf("n_gen =", StringComparison.Ordinal) >= 0 ||
                 line.IndexOf("stop processing:", StringComparison.Ordinal) >= 0))
            {
                _prefillStatus = null;
                if (_state == SrvState.Running)
                {
                    SetState(SrvState.Running);
                }
            }
            string val = null;
            int idx = line.IndexOf("tg_3s =", StringComparison.Ordinal);
            if (idx >= 0)
            {
                int start = idx + 7;
                int end = line.IndexOf("t/s", start, StringComparison.Ordinal);
                if (end > start)
                {
                    val = line.Substring(start, end - start).Trim();
                }
            }
            else if (line.IndexOf("eval time =", StringComparison.Ordinal) >= 0 &&
                     line.IndexOf("prompt eval time", StringComparison.Ordinal) < 0)
            {
                int comma = line.LastIndexOf(',');
                int tps = line.LastIndexOf("tokens per second", StringComparison.Ordinal);
                if (comma >= 0 && tps > comma)
                {
                    val = line.Substring(comma + 1, tps - comma - 1).Trim();
                }
            }
            if (val != null && val.Length > 0)
            {
                _lblSpeed.Text = val + " tok/s";
            }
        }

        private void SafeUi(Action a)
        {
            try
            {
                if (IsDisposed)
                {
                    return;
                }
                if (InvokeRequired)
                {
                    BeginInvoke(a);
                }
                else
                {
                    a();
                }
            }
            catch
            {
            }
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            _timer.Stop();
            if (!_chkKeep.Checked && _state != SrvState.Stopped)
            {
                try
                {
                    StopServer(false);
                }
                catch
                {
                }
            }
            if (_logWriter != null)
            {
                try
                {
                    _logWriter.Flush();
                    _logWriter.Close();
                }
                catch
                {
                }
            }
        }
    }
}
