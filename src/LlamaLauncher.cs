/*
 * ====================================================================================================
 *  LLAMA LAUNCHER (LlamaLauncher.exe) - MANUAL TECNICO, HARDWARE Y DECISIONES DE ARQUITECTURA
 *  Ultima auditoria y optimizacion: 2026-12-20
 * ====================================================================================================
 *
 *  1. HARDWARE EXACTO DE ESTE EQUIPO
 *  ----------------------------------------------------------------------------------------------------
 *  - CPU:  AMD Ryzen 7 9700X (Zen 5, 1 CCD, 8 nucleos fisicos / 16 hilos SMT, AVX-512 nativo 512-bit).
 *  - iGPU: AMD Radeon(TM) Graphics integrada (activa en Windows). Utilizada mediante UserGpuPreferences
 *          (GpuPreference=1) para alojar navegadores, WebView2, NZXT CAM, LGHUB, Discord, IDEs y apps
 *          de sistema, liberando cientos de MiB de VRAM en la RTX 5080 (bajo de ~1.137 MiB a ~546 MiB).
 *  - GPU:  NVIDIA GeForce RTX 5080 (Blackwell sm_120, 16.303 MiB GDDR7, PCIe 5.0 x16, CUDA 13.5).
 *  - RAM:  32 GB DDR5-6000 (31,1 GiB utilizables en Windows).
 *  - SSD:  E:\IA en SSD USB 3.2 Gen 2 UASP (JMicron, ~735 MB/s). REGLA INVIOLABLE: los modelos GGUF
 *          viven EXCLUSIVAMENTE en E:\IA\models para no ocupar ni desgastar los NVMe internos C: y D:.
 *
 *  2. MOTOR Y MODELOS ACTIVOS (llama.cpp b13554, CUDA 13.5, Clang 22.1.8)
 *  ----------------------------------------------------------------------------------------------------
 *  - Modelo 1 (por defecto): Muse Glimmer 1.5 30B Uncensored IQ4_XS (14,17 GiB, 100% GPU, 53/53 capas).
 *      * 128K OPTIMO (muse-iq4-128k, 0 CPU, ub256, q4_0/q4_0, ngram-mod 16/16/32, --load-mode none):
 *        ~53,4 t/s prosa ES | ~74,2 t/s codigo | ~2.451 t/s prefill | ~620 MiB libres | recarga ~2,3 s.
 *      * IMPORTANTE Jinja: Muse Glimmer 1.5 NO soporta reasoning_effort="none" (solo low/medium/high/xhigh).
 *  - Modelo 2: Qwen4-35B-A3B UD-IQ3_XXS (MoE hibrido recurrente + Vision mmproj en RAM).
 *      * 128K OPTIMO (qwen4-iq3-128k, b13554, nc17, moe-cache 2048, ub1024, --ctx-checkpoints 16):
 *        ~88,7 t/s prosa ES | ~95,4 t/s codigo | ~94,5 t/s @ 15K | ~2.278 t/s prefill | ~1.175 MiB libres.
 *      * IMPORTANTE Jinja: Qwen4 soporta xhigh/high/low/off (off choca con enable_thinking=true).
 *
 *  3. PRUEBAS DESCARTADAS (NO REPETIR)
 *  ----------------------------------------------------------------------------------------------------
 *  - Ollama: no permite fijar --n-cpu-moe + --moe-cache-mib sin romper su fit step (6,6-26 tok/s).
 *  - MTP en Qwen4 MoE sobre CPU: verificar 2 tokens multiplica el coste en CPU y baja la velocidad.
 *  - ngram-simple(4,16) en Muse Glimmer: ~90% de fallos en prosa espanola real (42-43 tok/s vs 53,4 con ngram-mod).
 *  - ngram-map-k4v(8,24,min-hits=2) en Muse Glimmer: demasiado conservador (solo 7,7% aceptacion en codigo).
 *  - KV K=f8_e4m3 en Muse Glimmer 128K: baja de 52,1 a 43,3 tok/s respecto a q4_0/q4_0 en esta build.
 *  - --load-mode mmap en Muse Glimmer: recarga 2x mas lenta (4,9 s vs 2,3 s con --load-mode none).
 *  - --cache-ram por defecto (8192 MiB): desborda 31,1 GiB de RAM y pagina en C:\pagefile.sys (mantener 2560).
 *  - --poll 100 / --prio 2: compite con hilos del driver CUDA; mantener --poll por defecto y --prio 1.
 *  - DFlash-2 Q2_0 puro (757 MiB): recuantizar fc.weight/selector a q2_0 hunde aceptacion a <1,3% (34-40 t/s).
 *    Solucion ganadora: dflash-ffnQ2 (951 MiB: fc/selector/attn en Q4_0, solo ffn en Q2_0) -> 128,5 t/s!
 *  - DFlash-2 Q4_0 en CPU (-devd none): 24,8 t/s prosa / 51,1 t/s codigo (mas lento que ngram-mod).
 *  - DFlash-2 ffnQ2 cuantizado desde Q8_0: dio peor aceptacion (106,5 t/s) que desde Q4_0 (128,5 t/s).
 *
 *  4. COMPILACION (C# 5.0 nativo de Windows - sin Visual Studio)
 *  ----------------------------------------------------------------------------------------------------
 *  C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /optimize+ /target:winexe ^
 *      /win32icon:"E:\IA\LlamaLauncher.ico" /r:System.dll /r:System.Drawing.dll ^
 *      /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
 *      /out:"E:\IA\LlamaLauncher.exe" "E:\IA\src\LlamaLauncher.cs"
 * ====================================================================================================
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LlamaLauncherApp
{
    internal enum SrvState
    {
        Stopped,
        Loading,
        Running
    }

    internal sealed class ProfileConfig
    {
        public string Id { get; set; }
        public string ModelName { get; set; }
        public string ModelPath { get; set; }
        public string Label { get; set; }
        public string Type { get; set; }
        public string Alias { get; set; }
        public int Ctx { get; set; }
        public int Ubatch { get; set; }
        public bool UseMmproj { get; set; }
        public string SpecType { get; set; }
    }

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
                            state.StateMask = 0;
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

    internal static class ConfigLoader
    {
        public static List<ProfileConfig> Load(string path, out string error)
        {
            error = null;
            List<ProfileConfig> list = new List<ProfileConfig>();
            try
            {
                if (!File.Exists(path))
                {
                    error = "No existe " + path;
                    return list;
                }
                string raw = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer js = new JavaScriptSerializer();
                object parsed = js.DeserializeObject(raw);
                object[] items = parsed as object[];
                if (items == null)
                {
                    error = "Formato JSON invalido en configs.json";
                    return list;
                }
                for (int i = 0; i < items.Length; i++)
                {
                    Dictionary<string, object> d = items[i] as Dictionary<string, object>;
                    if (d == null)
                    {
                        continue;
                    }
                    ProfileConfig c = new ProfileConfig();
                    c.Id = GetStr(d, "id", "");
                    c.ModelName = GetStr(d, "model_name", GetStr(d, "alias", "Modelo"));
                    c.ModelPath = GetStr(d, "model_path", "");
                    c.Label = GetStr(d, "label", c.Id);
                    c.Type = GetStr(d, "type", "dense");
                    c.Alias = GetStr(d, "alias", "local-model");
                    c.Ctx = GetInt(d, "ctx", 131072);
                    c.Ubatch = GetInt(d, "ubatch", 256);
                    c.UseMmproj = GetBool(d, "use_mmproj", false);
                    c.SpecType = GetStr(d, "spec_type", "none");
                    if (c.Id.Length > 0)
                    {
                        list.Add(c);
                    }
                }
                if (list.Count == 0)
                {
                    error = "configs.json no contiene perfiles validos.";
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            return list;
        }

        private static string GetStr(Dictionary<string, object> d, string k, string def)
        {
            object v;
            if (d.TryGetValue(k, out v) && v != null)
            {
                return Convert.ToString(v);
            }
            return def;
        }

        private static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            object v;
            if (d.TryGetValue(k, out v) && v != null)
            {
                int r;
                if (int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out r))
                {
                    return r;
                }
            }
            return def;
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool def)
        {
            object v;
            if (d.TryGetValue(k, out v) && v != null)
            {
                if (v is bool)
                {
                    return (bool)v;
                }
                bool r;
                if (bool.TryParse(Convert.ToString(v), out r))
                {
                    return r;
                }
            }
            return def;
        }
    }

    internal static class Probe
    {
        public static bool Health(int ms)
        {
            string body;
            return Get("http://127.0.0.1:8080/health", ms, out body) == 200;
        }

        public static int Status(string url, int ms)
        {
            string body;
            return Get(url, ms, out body);
        }

        public static string GetText(string url, int ms)
        {
            string body;
            int code = Get(url, ms, out body);
            return code == 200 ? body : null;
        }

        private static int Get(string url, int ms, out string body)
        {
            body = null;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = ms;
                req.ReadWriteTimeout = ms;
                req.Proxy = null;
                req.KeepAlive = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    using (Stream s = resp.GetResponseStream())
                    {
                        if (s != null)
                        {
                            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                            {
                                body = sr.ReadToEnd();
                            }
                        }
                    }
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
        private static string _htmlPath;
        private static readonly object _lock = new object();

        public static string Start(string htmlPath)
        {
            lock (_lock)
            {
                _htmlPath = htmlPath;
                if (_listener != null)
                {
                    return "http://127.0.0.1:8081/";
                }
                try
                {
                    TcpListener l = new TcpListener(IPAddress.Loopback, 8081);
                    l.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    l.Start();
                    _listener = l;
                    Thread t = new Thread(Loop);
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
                ThreadPool.QueueUserWorkItem(delegate(object o) { Serve((TcpClient)o); }, c);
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
                    string req = n > 0 ? Encoding.ASCII.GetString(buf, 0, n) : "";
                    byte[] body;
                    string head;

                    if (req.StartsWith("GET /favicon"))
                    {
                        body = new byte[0];
                        head = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    }
                    else
                    {
                        string html = File.Exists(_htmlPath) ? File.ReadAllText(_htmlPath, Encoding.UTF8) : "<h3>chat.html no encontrado</h3>";
                        body = Encoding.UTF8.GetBytes(html);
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

    internal sealed class MetricCard : Panel
    {
        private readonly Label _title;
        private readonly Label _value;
        private readonly Label _sub;
        private Color _accent;

        public MetricCard(string title, string value, string sub, Color accent)
        {
            _accent = accent;
            BackColor = Color.FromArgb(23, 27, 38);
            Padding = new Padding(10, 8, 10, 6);
            DoubleBuffered = true;

            _title = new Label();
            _title.Text = title.ToUpperInvariant();
            _title.Font = new Font("Segoe UI Semibold", 7.25F);
            _title.ForeColor = Color.FromArgb(140, 150, 175);
            _title.SetBounds(12, 8, 140, 14);

            _value = new Label();
            _value.Text = value;
            _value.Font = new Font("Segoe UI Semibold", 14.5F);
            _value.ForeColor = accent;
            _value.SetBounds(11, 22, 160, 28);

            _sub = new Label();
            _sub.Text = sub;
            _sub.Font = new Font("Segoe UI", 7.75F);
            _sub.ForeColor = Color.FromArgb(158, 168, 192);
            _sub.SetBounds(12, 50, 160, 16);

            Controls.Add(_title);
            Controls.Add(_value);
            Controls.Add(_sub);

            Resize += delegate
            {
                int w = Math.Max(40, Width - 22);
                _title.Width = w;
                _value.Width = w;
                _sub.Width = w;
            };
        }

        public void SetData(string value, string sub, Color accent)
        {
            _value.Text = value;
            _sub.Text = sub;
            _accent = accent;
            _value.ForeColor = accent;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen border = new Pen(Color.FromArgb(38, 44, 61)))
            {
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }
            using (SolidBrush bar = new SolidBrush(_accent))
            {
                e.Graphics.FillRectangle(bar, 0, 0, Width, 2);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (!File.Exists(Path.Combine(root, "configs.json")))
            {
                root = @"E:\IA";
            }

            if (args.Length > 0 && string.Equals(args[0], "--validate", StringComparison.OrdinalIgnoreCase))
            {
                string err;
                List<ProfileConfig> cfgs = ConfigLoader.Load(Path.Combine(root, "configs.json"), out err);
                bool okScript = File.Exists(Path.Combine(root, "bench", "start_llama.ps1"));
                bool okRunner = File.Exists(Path.Combine(root, "bench", "runner", "llama-server.exe"));
                if (err != null || cfgs.Count == 0 || !okScript || !okRunner)
                {
                    return 1;
                }
                return 0;
            }

            if (args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                string err;
                List<ProfileConfig> cfgs = ConfigLoader.Load(Path.Combine(root, "configs.json"), out err);
                bool up = Probe.Health(1500);
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "llama-launcher-selftest.txt"),
                        string.Format("CFG={0};UP={1}", cfgs.Count, up ? "1" : "0"));
                }
                catch
                {
                }
                return (err == null && cfgs.Count > 0 && up) ? 0 : 1;
            }

            if (args.Length > 0 && string.Equals(args[0], "--chat", StringComparison.OrdinalIgnoreCase))
            {
                string html = Path.Combine(root, "chat.html");
                string url = File.Exists(html) ? ChatServer.Start(html) : null;
                if (url == null)
                {
                    return 1;
                }
                Application.Run(new ApplicationContext());
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(root));
            return 0;
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly string _root;
        private readonly string _bench;
        private readonly string _script;
        private readonly string _igpuScript;
        private readonly string _runner;
        private readonly string _configsPath;
        private readonly string _logs;
        private readonly System.Windows.Forms.Timer _timer;

        private readonly List<ProfileConfig> _allProfiles = new List<ProfileConfig>();
        private readonly List<string> _modelNames = new List<string>();
        private readonly List<ProfileConfig> _currentModelProfiles = new List<ProfileConfig>();

        private Process _proc;
        private StreamWriter _logWriter;
        private SrvState _state = SrvState.Stopped;
        private bool _probing;
        private bool _vramBusy;
        private bool _slotBusy;
        private bool _igpuBusy;
        private int _tickCount;
        private string _prefillStatus;
        private string _lastSpecText = "Spec: --";
        private string _activeAlias = "--";
        private int _activeCtx;
        private bool _restartAfterStop;

        private static readonly Color BgDark = Color.FromArgb(15, 17, 23);
        private static readonly Color PanelDark = Color.FromArgb(23, 27, 38);
        private static readonly Color BorderDark = Color.FromArgb(38, 44, 61);
        private static readonly Color TextPrimary = Color.FromArgb(234, 238, 247);
        private static readonly Color TextMuted = Color.FromArgb(148, 158, 182);
        private static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);
        private static readonly Color AccentBlue = Color.FromArgb(96, 165, 250);
        private static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);
        private static readonly Color AccentRed = Color.FromArgb(248, 113, 113);

        private Panel _dotStatus;
        private Label _lblTitle;
        private Label _lblSub;
        private Label _lblState;
        private Label _lblActiveInfo;
        private ProgressBar _bar;

        private MetricCard _cardGen;
        private MetricCard _cardPrefill;
        private MetricCard _cardVram;
        private MetricCard _cardCtxRam;

        private ComboBox _cmbModel;
        private ComboBox _cmbProfile;
        private ComboBox _cmbSpec;
        private CheckBox _chkVision;
        private CheckBox _chkSyncOc;
        private CheckBox _chkKeep;

        private Button _btnStart;
        private Button _btnStop;
        private Button _btnChat;
        private Button _btnFreeVram;
        private Button _btnFolder;
        private TextBox _txtLog;
        private NotifyIcon _trayIcon;
        private bool _allowExit;

        public MainForm(string root)
        {
            _root = root;
            _bench = Path.Combine(_root, "bench");
            _script = Path.Combine(_bench, "start_llama.ps1");
            _igpuScript = Path.Combine(_bench, "optimize_igpu_vram.ps1");
            _runner = Path.Combine(_bench, "runner", "llama-server.exe");
            _configsPath = Path.Combine(_root, "configs.json");
            _logs = Path.Combine(_bench, "logs");

            try
            {
                Directory.CreateDirectory(_logs);
            }
            catch
            {
            }

            LoadConfigs();
            BuildUi();
            InitTrayIcon();

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 2000;
            _timer.Tick += delegate { OnTick(); };
            _timer.Start();

            RefreshState();
            RefreshVram();
        }

        private void LoadConfigs()
        {
            string err;
            List<ProfileConfig> loaded = ConfigLoader.Load(_configsPath, out err);
            _allProfiles.Clear();
            _modelNames.Clear();
            for (int i = 0; i < loaded.Count; i++)
            {
                ProfileConfig c = loaded[i];
                _allProfiles.Add(c);
                if (!_modelNames.Contains(c.ModelName))
                {
                    _modelNames.Add(c.ModelName);
                }
            }
            if (err != null)
            {
                MessageBox.Show("Error cargando configs.json:\n" + err, "Llama Launcher",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void BuildUi()
        {
            Text = "Llama Launcher — RTX 5080";
            ClientSize = new Size(760, 565);
            MinimumSize = new Size(700, 520);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            BackColor = BgDark;
            ForeColor = TextPrimary;
            DoubleBuffered = true;

            try
            {
                string ico = Path.Combine(_root, "LlamaLauncher.ico");
                if (File.Exists(ico))
                {
                    Icon = new Icon(ico);
                }
            }
            catch
            {
            }

            // Cabecera
            Panel header = new Panel();
            header.BackColor = PanelDark;
            header.SetBounds(0, 0, 760, 72);
            header.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            header.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderDark))
                {
                    e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
                }
            };

            _lblTitle = new Label();
            _lblTitle.Text = "Llama Launcher";
            _lblTitle.Font = new Font("Segoe UI Semibold", 17F);
            _lblTitle.ForeColor = TextPrimary;
            _lblTitle.SetBounds(18, 10, 260, 32);

            _lblSub = new Label();
            _lblSub.Text = "llama.cpp b13554 · CUDA 13.5 · SSD USB E:\\IA · iGPU Offload";
            _lblSub.Font = new Font("Segoe UI", 8.25F);
            _lblSub.ForeColor = TextMuted;
            _lblSub.SetBounds(20, 42, 420, 18);

            _dotStatus = new Panel();
            _dotStatus.SetBounds(505, 19, 12, 12);
            _dotStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _dotStatus.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color c = AccentRed;
                if (_state == SrvState.Running) c = AccentGreen;
                else if (_state == SrvState.Loading) c = AccentAmber;
                using (SolidBrush b = new SolidBrush(c))
                {
                    e.Graphics.FillEllipse(b, 1, 1, 9, 9);
                }
            };

            _lblState = new Label();
            _lblState.Text = "COMPROBANDO...";
            _lblState.Font = new Font("Segoe UI Semibold", 10.5F);
            _lblState.ForeColor = TextMuted;
            _lblState.TextAlign = ContentAlignment.MiddleRight;
            _lblState.SetBounds(520, 12, 222, 24);
            _lblState.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            _lblActiveInfo = new Label();
            _lblActiveInfo.Text = "Puerto 127.0.0.1:8080/v1";
            _lblActiveInfo.Font = new Font("Segoe UI", 8F);
            _lblActiveInfo.ForeColor = TextMuted;
            _lblActiveInfo.TextAlign = ContentAlignment.MiddleRight;
            _lblActiveInfo.SetBounds(420, 40, 322, 18);
            _lblActiveInfo.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            header.Controls.Add(_lblTitle);
            header.Controls.Add(_lblSub);
            header.Controls.Add(_dotStatus);
            header.Controls.Add(_lblState);
            header.Controls.Add(_lblActiveInfo);

            // Barra de progreso
            _bar = new ProgressBar();
            _bar.SetBounds(18, 82, 724, 5);
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 28;
            _bar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _bar.Visible = false;

            // 4 Tarjetas de telemetria
            TableLayoutPanel cards = new TableLayoutPanel();
            cards.ColumnCount = 4;
            cards.RowCount = 1;
            cards.SetBounds(18, 94, 724, 74);
            cards.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            for (int i = 0; i < 4; i++)
            {
                cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            }
            cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _cardGen = new MetricCard("Generacion", "--.- tok/s", "Spec: --", AccentGreen);
            _cardPrefill = new MetricCard("Prefill", "-- tok/s", "Lectura prompt", AccentBlue);
            _cardVram = new MetricCard("VRAM RTX 5080", "-- / 16.0 GB", "-- MiB libres", AccentGreen);
            _cardCtxRam = new MetricCard("Contexto / RAM", "Slot: --", "RAM: -- / -- GB", AccentAmber);

            _cardGen.Dock = DockStyle.Fill;
            _cardPrefill.Dock = DockStyle.Fill;
            _cardVram.Dock = DockStyle.Fill;
            _cardCtxRam.Dock = DockStyle.Fill;

            _cardGen.Margin = new Padding(0, 0, 6, 0);
            _cardPrefill.Margin = new Padding(3, 0, 3, 0);
            _cardVram.Margin = new Padding(3, 0, 3, 0);
            _cardCtxRam.Margin = new Padding(6, 0, 0, 0);

            cards.Controls.Add(_cardGen, 0, 0);
            cards.Controls.Add(_cardPrefill, 1, 0);
            cards.Controls.Add(_cardVram, 2, 0);
            cards.Controls.Add(_cardCtxRam, 3, 0);

            // Panel de configuracion
            Panel cfgPanel = new Panel();
            cfgPanel.BackColor = PanelDark;
            cfgPanel.SetBounds(18, 178, 724, 128);
            cfgPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cfgPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderDark))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, cfgPanel.Width - 1, cfgPanel.Height - 1);
                }
            };

            Label lMod = MakeFieldLabel("Modelo:", 14, 14);
            _cmbModel = MakeCombo(110, 11, 598);
            _cmbModel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            for (int i = 0; i < _modelNames.Count; i++)
            {
                string name = _modelNames[i];
                bool exists = ModelExistsForName(name);
                _cmbModel.Items.Add(exists ? name : (name + " [NO ENCONTRADO]"));
            }

            Label lProf = MakeFieldLabel("Perfil:", 14, 45);
            _cmbProfile = MakeCombo(110, 42, 598);
            _cmbProfile.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            Label lSpec = MakeFieldLabel("Speculative:", 14, 76);
            _cmbSpec = MakeCombo(110, 73, 250);
            _cmbSpec.Items.AddRange(new object[]
            {
                "Auto (del perfil)",
                "Turbo Codigo (ngram-mod)",
                "Desactivado (prosa pura)"
            });
            _cmbSpec.SelectedIndex = 0;

            _chkVision = new CheckBox();
            _chkVision.Text = "Vision (mmproj)";
            _chkVision.ForeColor = TextPrimary;
            _chkVision.SetBounds(376, 75, 130, 22);
            _chkVision.Checked = false;

            _chkSyncOc = new CheckBox();
            _chkSyncOc.Text = "Sincronizar Hermes y OpenCode";
            _chkSyncOc.ForeColor = TextPrimary;
            _chkSyncOc.SetBounds(504, 75, 208, 22);
            _chkSyncOc.Checked = true;

            _chkKeep = new CheckBox();
            _chkKeep.Text = "Mantener servidor en marcha al cerrar esta ventana";
            _chkKeep.ForeColor = TextMuted;
            _chkKeep.SetBounds(110, 100, 420, 20);
            _chkKeep.Checked = true;

            cfgPanel.Controls.Add(lMod);
            cfgPanel.Controls.Add(_cmbModel);
            cfgPanel.Controls.Add(lProf);
            cfgPanel.Controls.Add(_cmbProfile);
            cfgPanel.Controls.Add(lSpec);
            cfgPanel.Controls.Add(_cmbSpec);
            cfgPanel.Controls.Add(_chkVision);
            cfgPanel.Controls.Add(_chkSyncOc);
            cfgPanel.Controls.Add(_chkKeep);

            if (_cmbModel.Items.Count > 0)
            {
                _cmbModel.SelectedIndex = 0;
                PopulateProfilesForModel(0);
            }
            _cmbModel.SelectedIndexChanged += delegate
            {
                PopulateProfilesForModel(_cmbModel.SelectedIndex);
            };
            _cmbProfile.SelectedIndexChanged += delegate
            {
                UpdateVisionToggle();
            };

            // Barra de botones
            _btnStart = MakeButton("Iniciar servidor", 18, 318, 152, Color.FromArgb(16, 138, 92));
            _btnStop = MakeButton("Detener", 178, 318, 108, Color.FromArgb(182, 46, 56));
            _btnChat = MakeButton("Abrir Chat Web", 294, 318, 136, Color.FromArgb(37, 99, 235));
            _btnFreeVram = MakeButton("Liberar VRAM (iGPU)", 438, 318, 174, Color.FromArgb(109, 40, 217));
            _btnFolder = MakeButton("Carpeta E:\\IA", 620, 318, 122, Color.FromArgb(55, 65, 81));
            _btnFolder.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            // Registro
            Label lblLog = new Label();
            lblLog.Text = "REGISTRO EN VIVO";
            lblLog.Font = new Font("Segoe UI Semibold", 7.5F);
            lblLog.ForeColor = TextMuted;
            lblLog.SetBounds(18, 364, 180, 16);

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.WordWrap = false;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.Font = new Font("Consolas", 8.25F);
            _txtLog.BackColor = Color.FromArgb(11, 13, 18);
            _txtLog.ForeColor = Color.FromArgb(188, 224, 198);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.SetBounds(18, 382, 724, 168);
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            Controls.Add(header);
            Controls.Add(_bar);
            Controls.Add(cards);
            Controls.Add(cfgPanel);
            Controls.Add(_btnStart);
            Controls.Add(_btnStop);
            Controls.Add(_btnChat);
            Controls.Add(_btnFreeVram);
            Controls.Add(_btnFolder);
            Controls.Add(lblLog);
            Controls.Add(_txtLog);

            _btnStart.Click += delegate { StartOrRestartServer(); };
            _btnStop.Click += delegate { StopServer(true); };
            _btnChat.Click += delegate { OpenChat(); };
            _btnFreeVram.Click += delegate { RunFreeVramScript(); };
            _btnFolder.Click += delegate
            {
                try
                {
                    Process.Start("explorer.exe", _root);
                }
                catch
                {
                }
            };
            FormClosing += OnClosing;
        }

        private static Label MakeFieldLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = TextMuted;
            l.SetBounds(x, y, 92, 22);
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        private static ComboBox MakeCombo(int x, int y, int w)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Color.FromArgb(30, 35, 49);
            c.ForeColor = TextPrimary;
            c.SetBounds(x, y, w, 24);
            return c;
        }

        private static Button MakeButton(string text, int x, int y, int w, Color back)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 36);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI Semibold", 9F);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        private bool ModelExistsForName(string modelName)
        {
            for (int i = 0; i < _allProfiles.Count; i++)
            {
                if (_allProfiles[i].ModelName == modelName && File.Exists(_allProfiles[i].ModelPath))
                {
                    return true;
                }
            }
            return false;
        }

        private void PopulateProfilesForModel(int modelIdx)
        {
            _currentModelProfiles.Clear();
            _cmbProfile.Items.Clear();
            if (modelIdx < 0 || modelIdx >= _modelNames.Count)
            {
                return;
            }
            string modelName = _modelNames[modelIdx];
            for (int i = 0; i < _allProfiles.Count; i++)
            {
                if (_allProfiles[i].ModelName == modelName)
                {
                    _currentModelProfiles.Add(_allProfiles[i]);
                    _cmbProfile.Items.Add(_allProfiles[i].Label);
                }
            }
            if (_cmbProfile.Items.Count > 0)
            {
                _cmbProfile.SelectedIndex = 0;
            }
            UpdateVisionToggle();
        }

        private ProfileConfig SelectedProfile()
        {
            int idx = _cmbProfile.SelectedIndex;
            if (idx < 0 || idx >= _currentModelProfiles.Count)
            {
                return _currentModelProfiles.Count > 0 ? _currentModelProfiles[0] : null;
            }
            return _currentModelProfiles[idx];
        }

        private void UpdateVisionToggle()
        {
            ProfileConfig cfg = SelectedProfile();
            bool supports = cfg != null && cfg.UseMmproj;
            _chkVision.Enabled = supports;
            _chkVision.Checked = supports;
        }

        private string SelectedSpecArg()
        {
            if (_cmbSpec.SelectedIndex == 1) return "code";
            if (_cmbSpec.SelectedIndex == 2) return "off";
            return "auto";
        }

        private static string FindPwsh()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] cands = new string[]
            {
                Path.Combine(local, @"Microsoft\WindowsApps\pwsh.exe"),
                @"C:\Program Files\PowerShell\7\pwsh.exe",
                @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"
            };
            for (int i = 0; i < cands.Length; i++)
            {
                try
                {
                    if (File.Exists(cands[i]))
                    {
                        return cands[i];
                    }
                }
                catch
                {
                }
            }
            return "powershell.exe";
        }

        private void StartOrRestartServer()
        {
            if (_state != SrvState.Stopped)
            {
                _restartAfterStop = true;
                StopServer(false);
                AppendLog(string.Format("[{0}] reiniciando servidor con nuevo perfil...", DateTime.Now.ToString("HH:mm:ss")));
                return;
            }
            StartServer();
        }

        private void StartServer()
        {
            ProfileConfig cfg = SelectedProfile();
            if (cfg == null)
            {
                MessageBox.Show(this, "No hay perfiles validos en configs.json.", "Llama Launcher",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (!File.Exists(_script))
            {
                MessageBox.Show(this, "No encuentro el script de arranque:\n" + _script, "Llama Launcher",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (!File.Exists(cfg.ModelPath))
            {
                MessageBox.Show(this, "No encuentro el archivo GGUF:\n" + cfg.ModelPath, "Llama Launcher",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                _prefillStatus = null;
                _activeAlias = cfg.Alias;
                _activeCtx = cfg.Ctx;
                string specMode = SelectedSpecArg();
                string initSpec = cfg.SpecType != null && cfg.SpecType.Length > 0 ? cfg.SpecType : "none";
                if (specMode == "off")
                {
                    initSpec = "off";
                }
                else if (specMode == "code")
                {
                    if (cfg.Type == "moe")
                    {
                        initSpec = (cfg.SpecType == "draft-mtp") ? "draft-mtp" : "none";
                    }
                    else
                    {
                        initSpec = "ngram-mod";
                    }
                }
                _lastSpecText = "Spec: " + initSpec;
                OpenLog();

                string extraFlags = "";
                if (!cfg.UseMmproj || !_chkVision.Checked)
                {
                    extraFlags += " -NoVision";
                }
                if (_chkSyncOc.Checked)
                {
                    extraFlags += " -SyncOpenCode";
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = FindPwsh();
                psi.Arguments = string.Format(
                    "-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -ConfigId \"{1}\" -ConfigsPath \"{2}\" -SpecMode {3}{4}",
                    _script, cfg.Id, _configsPath, specMode, extraFlags);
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
                    SafeUi(delegate
                    {
                        SetState(SrvState.Stopped);
                    });
                };
                _proc.Start();
                _proc.BeginOutputReadLine();
                _proc.BeginErrorReadLine();

                AppendLog(string.Format("[{0}] iniciando {1} | {2} | spec={3}",
                    DateTime.Now.ToString("HH:mm:ss"), cfg.Id, cfg.Alias, specMode));
                SetState(SrvState.Loading);
            }
            catch (Exception ex)
            {
                AppendLog("ERROR al iniciar: " + ex.Message);
                MessageBox.Show(this, "No se pudo iniciar:\n" + ex.Message, "Llama Launcher",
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
            _prefillStatus = null;
            SetState(SrvState.Stopped);
            if (log)
            {
                AppendLog(string.Format("[{0}] servidor detenido{1}",
                    DateTime.Now.ToString("HH:mm:ss"), any ? "" : " (no habia proceso activo)"));
            }

            if (_restartAfterStop)
            {
                _restartAfterStop = false;
                Task.Run(delegate
                {
                    Thread.Sleep(1200);
                    SafeUi(delegate { StartServer(); });
                });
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

        private void RunFreeVramScript()
        {
            if (_igpuBusy)
            {
                return;
            }
            if (!File.Exists(_igpuScript))
            {
                AppendLog("No se encuentra " + _igpuScript);
                return;
            }
            _igpuBusy = true;
            _btnFreeVram.Enabled = false;
            AppendLog(string.Format("[{0}] moviendo apps secundarias a iGPU Radeon...", DateTime.Now.ToString("HH:mm:ss")));

            Task.Run(delegate
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(FindPwsh(),
                        string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -RestartBackgroundHogs", _igpuScript));
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    psi.StandardOutputEncoding = Encoding.UTF8;
                    using (Process p = Process.Start(psi))
                    {
                        string o = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(30000);
                        string[] lines = o.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            AppendLog("[iGPU] " + lines[i]);
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppendLog("[iGPU] Error: " + ex.Message);
                }
                SafeUi(delegate
                {
                    _igpuBusy = false;
                    _btnFreeVram.Enabled = true;
                    RefreshVram();
                });
            });
        }

        private void OpenChat()
        {
            string chat = Path.Combine(_root, "chat.html");
            string url = File.Exists(chat) ? ChatServer.Start(chat) : null;
            if (url == null && Probe.Status("http://127.0.0.1:8081/", 800) == 200)
            {
                url = "http://127.0.0.1:8081/";
            }
            try
            {
                if (url != null) Process.Start(url);
                else if (File.Exists(chat)) Process.Start(chat);
                else Process.Start("http://127.0.0.1:8080/");
            }
            catch
            {
            }
        }

        private void OnTick()
        {
            RefreshState();
            _tickCount++;
            if (_tickCount % 2 == 0)
            {
                RefreshVram();
            }
            if (_state == SrvState.Running)
            {
                RefreshSlotInfo();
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
                try { up = Probe.Health(1000); } catch { }
                try { mine = _proc != null && !_proc.HasExited; } catch { }
                if (up)
                {
                    NativeBoost.BoostServerProcess();
                }
                SafeUi(delegate
                {
                    _probing = false;
                    if (up) SetState(SrvState.Running);
                    else if (mine) SetState(SrvState.Loading);
                    else SetState(SrvState.Stopped);
                });
            });
        }

        private void RefreshSlotInfo()
        {
            if (_slotBusy)
            {
                return;
            }
            _slotBusy = true;
            Task.Run(delegate
            {
                string slotTxt = null;
                string ramTxt = null;
                string aliasTxt = null;
                try
                {
                    string propsJson = Probe.GetText("http://127.0.0.1:8080/props", 900);
                    if (propsJson != null)
                    {
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> p = js.DeserializeObject(propsJson) as Dictionary<string, object>;
                        if (p != null)
                        {
                            object al;
                            if (p.TryGetValue("model_alias", out al) && al != null)
                            {
                                _activeAlias = Convert.ToString(al);
                            }
                            object ds;
                            if (p.TryGetValue("default_generation_settings", out ds) && ds is Dictionary<string, object>)
                            {
                                object nc;
                                if (((Dictionary<string, object>)ds).TryGetValue("n_ctx", out nc) && nc != null)
                                {
                                    _activeCtx = Convert.ToInt32(nc);
                                }
                            }
                            aliasTxt = _activeCtx > 0
                                ? string.Format("{0} · {1}K ctx · :8080/v1", _activeAlias, _activeCtx / 1024)
                                : (_activeAlias + " · :8080/v1");
                        }
                    }

                    string slotsJson = Probe.GetText("http://127.0.0.1:8080/slots", 900);
                    if (slotsJson != null)
                    {
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        object[] arr = js.DeserializeObject(slotsJson) as object[];
                        if (arr != null && arr.Length > 0)
                        {
                            int totalSlots = arr.Length;
                            int activeSlots = 0;
                            int sumUsed = 0;
                            int maxUsed = 0;
                            int totalCtx = _activeCtx;

                            for (int i = 0; i < arr.Length; i++)
                            {
                                Dictionary<string, object> s = arr[i] as Dictionary<string, object>;
                                if (s == null)
                                {
                                    continue;
                                }
                                object oCtx;
                                if (s.TryGetValue("n_ctx", out oCtx) && oCtx != null)
                                {
                                    int sCtx = Convert.ToInt32(oCtx);
                                    if (sCtx > totalCtx)
                                    {
                                        totalCtx = sCtx;
                                    }
                                }
                                bool isProc = false;
                                object oProc;
                                if (s.TryGetValue("is_processing", out oProc) && oProc != null)
                                {
                                    isProc = Convert.ToBoolean(oProc);
                                }
                                int stVal = 0;
                                object oSt;
                                if (s.TryGetValue("state", out oSt) && oSt != null)
                                {
                                    int.TryParse(Convert.ToString(oSt, CultureInfo.InvariantCulture), out stVal);
                                }
                                if (isProc || stVal != 0)
                                {
                                    activeSlots++;
                                }

                                int used = 0;
                                object oNt;
                                if (s.TryGetValue("n_decoded", out oNt) && oNt != null)
                                {
                                    used = Convert.ToInt32(oNt);
                                }
                                object oP;
                                if (s.TryGetValue("next_token", out oP) && oP is object[])
                                {
                                    object[] ntArr = (object[])oP;
                                    if (ntArr.Length > 0 && ntArr[0] is Dictionary<string, object>)
                                    {
                                        object oPos;
                                        if (((Dictionary<string, object>)ntArr[0]).TryGetValue("n_past", out oPos) && oPos != null)
                                        {
                                            used = Convert.ToInt32(oPos);
                                        }
                                    }
                                }
                                if (used > 0)
                                {
                                    sumUsed += used;
                                    if (used > maxUsed)
                                    {
                                        maxUsed = used;
                                    }
                                }
                            }

                            if (totalCtx > 0)
                            {
                                int dispUsed = totalSlots > 1 ? Math.Min(sumUsed, totalCtx) : maxUsed;
                                if (totalSlots > 1)
                                {
                                    slotTxt = string.Format("{0}/{1} slots · {2:0.0}K / {3}K",
                                        activeSlots, totalSlots, dispUsed / 1024.0, totalCtx / 1024);
                                }
                                else
                                {
                                    slotTxt = string.Format("{0:0.0}K / {1}K", dispUsed / 1024.0, totalCtx / 1024);
                                }
                            }
                        }
                    }

                    double rUsed, rFree, rTot;
                    if (NativeBoost.TryGetSystemRamGb(out rUsed, out rFree, out rTot))
                    {
                        ramTxt = string.Format("RAM: {0:0.0} / {1:0.0} GB", rUsed, rTot);
                    }
                }
                catch
                {
                }

                SafeUi(delegate
                {
                    _slotBusy = false;
                    if (aliasTxt != null)
                    {
                        _lblActiveInfo.Text = aliasTxt;
                    }
                    if (slotTxt != null || ramTxt != null)
                    {
                        _cardCtxRam.SetData(
                            slotTxt != null ? slotTxt : "Slot 0 OK",
                            ramTxt != null ? ramTxt : "RAM: --",
                            AccentAmber);
                    }
                });
            });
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
                string val = "-- / 16.0 GB";
                string sub = "-- MiB libres";
                Color col = AccentGreen;
                string ramLine = null;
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
                            double used = double.Parse(parts[0].Trim(), CultureInfo.InvariantCulture);
                            double free = double.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
                            double tot = used + free;
                            val = string.Format("{0:0.0} / {1:0.0} GB", used / 1024.0, tot / 1024.0);
                            sub = string.Format("{0:0} MiB libres", free);
                            if (free < 300) col = AccentRed;
                            else if (free < 500) col = AccentAmber;
                            else col = AccentGreen;
                        }
                    }
                    double rUsed, rFree, rTot;
                    if (NativeBoost.TryGetSystemRamGb(out rUsed, out rFree, out rTot))
                    {
                        ramLine = string.Format("RAM: {0:0.0} / {1:0.0} GB", rUsed, rTot);
                    }
                }
                catch
                {
                }
                SafeUi(delegate
                {
                    _vramBusy = false;
                    _cardVram.SetData(val, sub, col);
                    if (_state != SrvState.Running && ramLine != null)
                    {
                        _cardCtxRam.SetData("Detenido", ramLine, TextMuted);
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
                _lblState.Text = "DETENIDO";
                _lblState.ForeColor = AccentRed;
                _btnStart.Text = "Iniciar servidor";
            }
            else if (s == SrvState.Loading)
            {
                _lblState.Text = "CARGANDO DESDE USB...";
                _lblState.ForeColor = AccentAmber;
                _btnStart.Text = "Reiniciar servidor";
            }
            else if (_prefillStatus != null)
            {
                _lblState.Text = _prefillStatus;
                _lblState.ForeColor = AccentBlue;
                _btnStart.Text = "Reiniciar servidor";
            }
            else
            {
                _lblState.Text = "EN MARCHA";
                _lblState.ForeColor = AccentGreen;
                _btnStart.Text = "Reiniciar servidor";
            }

            _dotStatus.Invalidate();
            _bar.Visible = (s == SrvState.Loading);
            _btnStop.Enabled = (s != SrvState.Stopped);
            _btnChat.Enabled = (s == SrvState.Running);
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

            UpdateMetricsFromLine(line);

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

        private void UpdateMetricsFromLine(string line)
        {
            // Linea de arranque: [id] alias=... spec=...
            if (line.IndexOf("alias=", StringComparison.Ordinal) >= 0 &&
                line.IndexOf("spec=", StringComparison.Ordinal) >= 0)
            {
                int spIdx = line.IndexOf("spec=", StringComparison.Ordinal);
                if (spIdx >= 0)
                {
                    int end = line.IndexOf(' ', spIdx + 5);
                    string spName = (end > spIdx ? line.Substring(spIdx + 5, end - spIdx - 5) : line.Substring(spIdx + 5)).Trim();
                    if (spName.Length > 0)
                    {
                        _lastSpecText = "Spec: " + spName;
                        _cardGen.SetData("--.- tok/s", _lastSpecText, AccentGreen);
                    }
                }
                return;
            }

            // Prefill en progreso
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
                            NumberStyles.Float, CultureInfo.InvariantCulture, out pr))
                        {
                            pctTxt = string.Format(" {0:0}%", pr * 100.0);
                        }
                    }
                }
                if (sIdx >= 0 && tpsIdx > sIdx)
                {
                    ppTps = line.Substring(sIdx + 1, tpsIdx - sIdx - 1).Trim();
                    _cardPrefill.SetData(ppTps + " t/s", "Leyendo" + pctTxt, AccentBlue);
                }
                _prefillStatus = "LEYENDO PROMPT" + pctTxt;
                if (_state == SrvState.Running)
                {
                    SetState(SrvState.Running);
                }
                return;
            }

            // Prompt eval final
            if (line.IndexOf("prompt eval time =", StringComparison.Ordinal) >= 0)
            {
                int comma = line.LastIndexOf(',');
                int tps = line.LastIndexOf("tokens per second", StringComparison.Ordinal);
                if (comma >= 0 && tps > comma)
                {
                    string val = line.Substring(comma + 1, tps - comma - 1).Trim();
                    _cardPrefill.SetData(val + " t/s", "Ultimo prefill", AccentBlue);
                }
                return;
            }

            // Draft acceptance
            if (line.IndexOf("draft acceptance =", StringComparison.Ordinal) >= 0)
            {
                int eq = line.IndexOf("draft acceptance =", StringComparison.Ordinal);
                int sp = line.IndexOf('(', eq);
                if (eq >= 0 && sp > eq)
                {
                    double rate;
                    if (double.TryParse(line.Substring(eq + 18, sp - eq - 18).Trim(),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out rate))
                    {
                        _lastSpecText = string.Format("Spec: {0:0.0}%", rate * 100.0);
                    }
                }
                return;
            }

            // Contexto final del turno
            if (line.IndexOf("stop processing: n_tokens =", StringComparison.Ordinal) >= 0)
            {
                _prefillStatus = null;
                if (_state == SrvState.Running)
                {
                    SetState(SrvState.Running);
                }
                int idxN = line.IndexOf("n_tokens =", StringComparison.Ordinal);
                if (idxN >= 0)
                {
                    int comma = line.IndexOf(',', idxN);
                    string sNum = (comma > idxN ? line.Substring(idxN + 10, comma - idxN - 10) : line.Substring(idxN + 10)).Trim();
                    int nTok;
                    if (int.TryParse(sNum, out nTok) && _activeCtx > 0)
                    {
                        double rU, rF, rT;
                        string rSub = NativeBoost.TryGetSystemRamGb(out rU, out rF, out rT)
                            ? string.Format("RAM: {0:0.0} / {1:0.0} GB", rU, rT)
                            : "Slot 0 activo";
                        _cardCtxRam.SetData(string.Format("{0:0.0}K / {1}K", nTok / 1024.0, _activeCtx / 1024), rSub, AccentAmber);
                    }
                }
                return;
            }

            // Velocidad de generacion
            if (_prefillStatus != null && line.IndexOf("n_gen =", StringComparison.Ordinal) >= 0)
            {
                _prefillStatus = null;
                if (_state == SrvState.Running)
                {
                    SetState(SrvState.Running);
                }
            }

            string genVal = null;
            int tIdx = line.IndexOf("tg_3s =", StringComparison.Ordinal);
            if (tIdx >= 0)
            {
                int start = tIdx + 7;
                int end = line.IndexOf("t/s", start, StringComparison.Ordinal);
                if (end > start)
                {
                    genVal = line.Substring(start, end - start).Trim();
                }
            }
            else if (line.IndexOf("eval time =", StringComparison.Ordinal) >= 0 &&
                     line.IndexOf("prompt eval time", StringComparison.Ordinal) < 0)
            {
                int comma = line.LastIndexOf(',');
                int tps = line.LastIndexOf("tokens per second", StringComparison.Ordinal);
                if (comma >= 0 && tps > comma)
                {
                    genVal = line.Substring(comma + 1, tps - comma - 1).Trim();
                }
            }
            if (genVal != null && genVal.Length > 0)
            {
                _cardGen.SetData(genVal + " tok/s", _lastSpecText, AccentGreen);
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

        private void InitTrayIcon()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miOpen = new ToolStripMenuItem("Abrir");
            miOpen.Click += delegate { RestoreFromTray(); };
            ToolStripMenuItem miExit = new ToolStripMenuItem("Salir");
            miExit.Click += delegate
            {
                _allowExit = true;
                Close();
            };
            menu.Items.Add(miOpen);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = this.Icon != null ? this.Icon : SystemIcons.Application;
            _trayIcon.Text = "Llama Launcher";
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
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
