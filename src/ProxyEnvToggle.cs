// ---------------------------------------------------------------------------
//  ProxyEnvToggle  --  代理环境变量一键开关 (HKCU\Environment)
//
//  Ported from ProxyToggle.ps1 (functional spec) to C# 5 / .NET Framework.
//  行为与 ProxyToggle.ps1 保持一致：
//    On     写入注册表（优先恢复 state.json 中保存的原始取值，否则用默认值）
//    Off    先把当前取值存入 state.json，再从注册表删除四个变量
//    Toggle 在两者之间切换
//    Status 只显示状态
//  任何变更后广播 WM_SETTINGCHANGE，使新启动的进程继承新的环境变量。
//
//  Build from the project root:
//    C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe
//      /platform:anycpu /optimize+ /out:ProxyEnvToggle.exe /win32icon:src\ProxyEnvToggle.ico
//      /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll
//      /r:System.Drawing.dll src\ProxyEnvToggle.cs
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ProxyEnvToggle
{
    // =====================================================================
    //  Tiny JSON reader / writer (avoids System.Runtime.Serialization so the
    //  exe only needs the four core framework assemblies).
    // =====================================================================
    internal static class TinyJson
    {
        public static object Parse(string text)
        {
            int i = 0;
            return ParseValue(text, ref i);
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') i++;
                else break;
            }
        }

        static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON: unexpected end of input");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (Match(s, i, "true")) { i += 4; return true; }
            if (Match(s, i, "false")) { i += 5; return false; }
            if (Match(s, i, "null")) { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        static bool Match(string s, int i, string lit)
        {
            if (i + lit.Length > s.Length) return false;
            for (int k = 0; k < lit.Length; k++)
                if (s[i + k] != lit[k]) return false;
            return true;
        }

        static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // '{'
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("JSON: expected object key");
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("JSON: expected ':'");
                i++;
                object val = ParseValue(s, ref i);
                d[key] = val;
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON: unexpected end of input");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; break; }
                throw new FormatException("JSON: unexpected character '" + s[i] + "'");
            }
            return d;
        }

        static List<object> ParseArray(string s, ref int i)
        {
            List<object> list = new List<object>();
            i++; // '['
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON: unexpected end of input");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; break; }
                throw new FormatException("JSON: unexpected character '" + s[i] + "'");
            }
            return list;
        }

        static string ParseString(string s, ref int i)
        {
            StringBuilder sb = new StringBuilder();
            i++; // opening quote
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (i >= s.Length) break;
                    char e = s[i++];
                    if (e == '"') sb.Append('"');
                    else if (e == '\\') sb.Append('\\');
                    else if (e == '/') sb.Append('/');
                    else if (e == 'b') sb.Append('\b');
                    else if (e == 'f') sb.Append('\f');
                    else if (e == 'n') sb.Append('\n');
                    else if (e == 'r') sb.Append('\r');
                    else if (e == 't') sb.Append('\t');
                    else if (e == 'u')
                    {
                        if (i + 4 > s.Length) break;
                        int code = int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        i += 4;
                        sb.Append((char)code);
                    }
                    else sb.Append(e);
                }
                else sb.Append(c);
            }
            throw new FormatException("JSON: unterminated string");
        }

        static object ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length)
            {
                char c = s[i];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') i++;
                else break;
            }
            string txt = s.Substring(start, i - start);
            double d;
            if (!double.TryParse(txt, NumberStyles.Any, CultureInfo.InvariantCulture, out d))
                throw new FormatException("JSON: bad number '" + txt + "'");
            return d;
        }

        public static string Escape(string v)
        {
            if (v == null) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }

    // =====================================================================
    //  ProxyCore -- 行为与 ProxyToggle.ps1 完全一致
    // =====================================================================
    internal static class ProxyCore
    {
        public static readonly string[] ProxyVars = new string[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY" };

        private static readonly Dictionary<string, string> Defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "HTTP_PROXY",  "http://127.0.0.1:7890" },
            { "HTTPS_PROXY", "http://127.0.0.1:7890" },
            { "ALL_PROXY",   "socks5://127.0.0.1:7890" },
            { "NO_PROXY",    "localhost,127.0.0.1,::1,10.*,172.16.*,172.17.*,172.18.*,172.19.*,172.2*,172.30.*,172.31.*,192.168.*" }
        };

        public const int ProxyPort = 7890;
        private const string RegKeyPath = "Environment";

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam,
                                                       uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        public static string StateDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProxyToggle"); }
        }

        public static string StateFile
        {
            get { return Path.Combine(StateDir, "state.json"); }
        }

        // ---------------- registry ----------------

        public static Dictionary<string, string> GetRegValues()
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            RegistryKey key = Registry.CurrentUser.OpenSubKey(RegKeyPath, false);
            if (key == null) return result;
            try
            {
                for (int i = 0; i < ProxyVars.Length; i++)
                {
                    object raw = key.GetValue(ProxyVars[i], null);
                    if (raw == null) continue;
                    string s = Convert.ToString(raw, CultureInfo.InvariantCulture);
                    if (s != null && s.Length > 0) result[ProxyVars[i]] = s;
                }
            }
            finally { key.Close(); }
            return result;
        }

        private static void SetRegValue(string name, string value)
        {
            RegistryKey key = Registry.CurrentUser.OpenSubKey(RegKeyPath, true);
            if (key == null)
                throw new InvalidOperationException("无法打开注册表项 HKCU\\" + RegKeyPath);
            try { key.SetValue(name, value, RegistryValueKind.String); }
            finally { key.Close(); }
        }

        private static void RemoveRegValue(string name)
        {
            RegistryKey key = Registry.CurrentUser.OpenSubKey(RegKeyPath, true);
            if (key == null) return;
            try { key.DeleteValue(name, false); }
            finally { key.Close(); }
        }

        public static bool IsOn()
        {
            return GetRegValues().Count > 0;
        }

        // ---------------- state file (与 .ps1 的 state.json 格式兼容) ----------------

        public static void WriteStateFile(Dictionary<string, string> saved)
        {
            if (!Directory.Exists(StateDir)) Directory.CreateDirectory(StateDir);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("    \"saved\":  {");
            bool first = true;
            if (saved != null)
            {
                for (int i = 0; i < ProxyVars.Length; i++)
                {
                    string v = ProxyVars[i];
                    string val;
                    if (!saved.TryGetValue(v, out val)) continue;
                    if (!first) sb.AppendLine(",");
                    sb.Append("                  \"").Append(TinyJson.Escape(v)).Append("\":  \"")
                      .Append(TinyJson.Escape(val)).Append("\"");
                    first = false;
                }
            }
            sb.AppendLine();
            sb.AppendLine("              },");
            sb.Append("    \"updated\":  \"").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).AppendLine("\"");
            sb.AppendLine("}");
            File.WriteAllText(StateFile, sb.ToString(), new UTF8Encoding(false));
        }

        public static void SaveState(Dictionary<string, string> values)
        {
            WriteStateFile(values);
        }

        public static Dictionary<string, string> LoadState()
        {
            try
            {
                if (!File.Exists(StateFile)) return null;
                string text = File.ReadAllText(StateFile, Encoding.UTF8);
                if (text == null || text.Trim().Length == 0) return null;
                Dictionary<string, object> d = TinyJson.Parse(text) as Dictionary<string, object>;
                if (d == null) return null;
                object savedObj;
                if (!d.TryGetValue("saved", out savedObj)) return null;
                Dictionary<string, object> sd = savedObj as Dictionary<string, object>;
                if (sd == null) return null;
                Dictionary<string, string> res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, object> kv in sd)
                {
                    string s = kv.Value as string;
                    if (s != null && s.Length > 0) res[kv.Key] = s;
                }
                return res;
            }
            catch
            {
                return null;
            }
        }

        // ---------------- actions ----------------

        /// <summary>
        /// 切换到 ON：优先写回 state.json 中保存的原始取值；没有保存过则使用默认值。
        /// 已保存的原始取值不会被默认值覆盖。
        /// </summary>
        public static void SetProxyOn()
        {
            Dictionary<string, string> saved = LoadState();
            Dictionary<string, string> vals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < ProxyVars.Length; i++)
            {
                string v = ProxyVars[i];
                string val = null;
                if (saved != null) saved.TryGetValue(v, out val);
                if (string.IsNullOrEmpty(val)) Defaults.TryGetValue(v, out val);
                if (val == null) continue;
                vals[v] = val;
            }

            foreach (KeyValuePair<string, string> kv in vals)
                SetRegValue(kv.Key, kv.Value);
            BroadcastEnvChange();

            // 保留用户原始配置：只有在从未保存过取值时才把默认值落盘
            Dictionary<string, string> toSave = saved;
            if (toSave == null || toSave.Count == 0) toSave = vals;
            SaveState(toSave);
        }

        /// <summary>切换到 OFF：先把当前取值存入 state.json，再删除四个变量</summary>
        public static void SetProxyOff()
        {
            Dictionary<string, string> cur = GetRegValues();
            if (cur.Count > 0) SaveState(cur);
            for (int i = 0; i < ProxyVars.Length; i++)
                RemoveRegValue(ProxyVars[i]);
            BroadcastEnvChange();
        }

        public static void BroadcastEnvChange()
        {
            UIntPtr result;
            SendMessageTimeout(new IntPtr(0xffff), 0x1A, UIntPtr.Zero, "Environment", 2, 5000, out result);
        }

        // ---------------- port check ----------------

        public static bool IsPortListening(out string procName)
        {
            procName = null;
            bool up = false;
            try
            {
                IPGlobalProperties props = IPGlobalProperties.GetIPGlobalProperties();
                foreach (IPEndPoint ep in props.GetActiveTcpListeners())
                {
                    if (ep.Port == ProxyPort) { up = true; break; }
                }
            }
            catch { }
            if (up)
            {
                procName = FindOwningProcess(ProxyPort);
                if (string.IsNullOrEmpty(procName)) procName = "unknown";
            }
            return up;
        }

        private static string FindOwningProcess(int port)
        {
            // 注意：必须先 ReadToEnd 再 WaitForExit。
            // 反过来写时，一旦子进程输出超过管道缓冲区(约 4KB)，子进程会阻塞在写、
            // 无法退出，WaitForExit 只能等满超时——实测会让窗口延迟约 6 秒才出现。
            // stderr 不做重定向，避免同样的死锁。
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("netstat", "-ano -p tcp");
                psi.RedirectStandardOutput = true;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    string[] lines = output.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                    string suffix = ":" + port.ToString(CultureInfo.InvariantCulture);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string[] cols = lines[i].Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (cols.Length < 5) continue;
                        if (!cols[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!cols[1].EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                        int pid;
                        if (!int.TryParse(cols[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid)) continue;
                        try
                        {
                            using (Process owner = Process.GetProcessById(pid))
                                return owner.ProcessName;
                        }
                        catch { return "PID " + pid.ToString(CultureInfo.InvariantCulture); }
                    }
                }
            }
            catch { }
            return null;
        }

        // ---------------- text output ----------------

        public static string ActionMessage(bool on)
        {
            StringBuilder sb = new StringBuilder();
            if (on)
            {
                sb.AppendLine("  [ON ] 代理环境变量已写入注册表 —— 新进程将走本地代理");
                string procName;
                if (!IsPortListening(out procName))
                    sb.AppendLine("  注意: 本地代理端口 " + ProxyPort + " 当前没有监听，请先启动本地代理，否则走代理的程序会失败！");
            }
            else
            {
                sb.AppendLine("  [OFF] 代理环境变量已从注册表移除 —— 新进程将直连");
            }
            return sb.ToString();
        }

        public static string StatusText()
        {
            Dictionary<string, string> cur = GetRegValues();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine("  代理环境变量状态 (HKCU:\\Environment)");
            sb.AppendLine("  ---------------------------------------------");
            if (cur.Count == 0)
            {
                sb.AppendLine("  状态: OFF  -- 已从注册表移除，新进程将直连");
            }
            else
            {
                sb.AppendLine("  状态: ON   -- 新进程将走本机代理");
                for (int i = 0; i < ProxyVars.Length; i++)
                {
                    string val;
                    if (cur.TryGetValue(ProxyVars[i], out val))
                        sb.AppendLine("    " + ProxyVars[i].PadRight(12) + "= " + val);
                }
            }
            string procName;
            if (IsPortListening(out procName))
                sb.AppendLine("  本地代理端口 " + ProxyPort + ": 正在监听 (" + procName + ")");
            else
                sb.AppendLine("  本地代理端口 " + ProxyPort + ": 未监听  <-- ON 状态下使用该端口的请求可能失败");

            Dictionary<string, string> saved = LoadState();
            if (saved != null && saved.Count > 0)
            {
                sb.AppendLine("  已保存的原始取值（下次 ON 时原样恢复）:");
                for (int i = 0; i < ProxyVars.Length; i++)
                {
                    string val;
                    if (saved.TryGetValue(ProxyVars[i], out val))
                        sb.AppendLine("    " + ProxyVars[i].PadRight(12) + "= " + val);
                }
            }
            sb.AppendLine();
            return sb.ToString();
        }
    }

    // =====================================================================
    //  Console helpers (the exe is /target:winexe, so stdout must be bound
    //  explicitly when it is started from a console).
    // =====================================================================
    internal static class ConsoleSupport
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetConsoleWindow();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        public static bool Ensure()
        {
            if (GetConsoleWindow() != IntPtr.Zero) return true;
            if (AttachConsole(-1)) return true;
            return false;
        }

        public static void Write(string text)
        {
            try
            {
                Console.Out.Write(text);
                Console.Out.Flush();
            }
            catch { }
        }
    }

    // =====================================================================
    //  A tiny border-less auto-closing toast (used when no console exists).
    // =====================================================================
    internal class ToastForm : Form
    {
        private System.Windows.Forms.Timer timer;

        public ToastForm(string message, bool error)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            float s = 1f; try { using (Graphics g0 = CreateGraphics()) s = Math.Max(1f, g0.DpiX / 96f); } catch { }
            ClientSize = new Size((int)(380 * s), (int)(104 * s));
            BackColor = error ? Color.FromArgb(0xB9, 0x1C, 0x1C) : Color.FromArgb(0x0F, 0x17, 0x2A);
            Padding = new Padding(18, 14, 18, 14);

            Label lbl = new Label();
            lbl.Dock = DockStyle.Fill;
            lbl.Text = message;
            lbl.ForeColor = Color.White;
            lbl.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            lbl.TextAlign = ContentAlignment.MiddleCenter;
            lbl.AutoEllipsis = true;
            Controls.Add(lbl);

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 2800;
            timer.Tick += delegate { timer.Stop(); Close(); };
            Shown += delegate { timer.Start(); };
        }
    }

    // =====================================================================
    //  Rounded panel (modern look).
    // =====================================================================
    internal class RoundedPanel : Panel
    {
        public int Radius = 12;
        public Color BorderColor = Color.Transparent;

        public RoundedPanel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? SystemColors.Control : Parent.BackColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = MakeRounded(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(BackColor))
                    g.FillPath(b, path);
                if (BorderColor != Color.Transparent)
                {
                    using (Pen p = new Pen(BorderColor))
                        g.DrawPath(p, path);
                }
            }
        }

        public static GraphicsPath MakeRounded(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // =====================================================================
    //  Main form.
    // =====================================================================
    internal class MainForm : Form
    {
        private static readonly Color Canvas = Color.FromArgb(245, 246, 248);
        private static readonly Color Ink = Color.FromArgb(27, 35, 43);
        private static readonly Color Muted = Color.FromArgb(75, 86, 98);
        private static readonly Color Line = Color.FromArgb(213, 220, 226);
        private static readonly Color Accent = Color.FromArgb(12, 107, 93);
        private static readonly Color ActiveSurface = Color.FromArgb(232, 246, 241);
        private static readonly Color ActiveLine = Color.FromArgb(179, 219, 207);
        private static readonly Color WarningInk = Color.FromArgb(123, 68, 15);
        private static readonly Color WarningSurface = Color.FromArgb(255, 244, 225);
        private static readonly Color WarningLine = Color.FromArgb(235, 207, 164);
        private static readonly Color ErrorInk = Color.FromArgb(156, 40, 40);
        private const string RestartHint = "已运行的程序需要重新打开才会读取新设置。";

        private readonly System.ComponentModel.Container components = new System.ComponentModel.Container();
        private readonly float scale;
        private readonly ToolTip tips;
        private readonly System.Windows.Forms.Timer feedbackTimer;
        private readonly Label[] currentValues = new Label[ProxyCore.ProxyVars.Length];
        private readonly Label[] savedValues = new Label[ProxyCore.ProxyVars.Length];
        private RoundedPanel statusCard;
        private RoundedPanel portCard;
        private RoundedPanel detailsCard;
        private Label state;
        private Label stateDescription;
        private Label portAddress;
        private Label portStatus;
        private Label footer;
        private Button toggle;
        private Button details;
        private bool detailsExpanded;

        public MainForm()
        {
            Text = "代理环境变量";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Canvas;
            ForeColor = Ink;
            Font = new Font("Microsoft YaHei UI", 10f);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            using (Graphics graphics = CreateGraphics())
                scale = Math.Max(1f, graphics.DpiX / 96f);

            tips = new ToolTip(components);
            feedbackTimer = new System.Windows.Forms.Timer(components);
            feedbackTimer.Interval = 4000;
            feedbackTimer.Tick += delegate
            {
                feedbackTimer.Stop();
                footer.Text = RestartHint;
                footer.ForeColor = Muted;
            };

            BuildUi();
            LayoutWindow();
            RefreshStatus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) components.Dispose();
            base.Dispose(disposing);
        }

        private int P(int value)
        {
            return (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        }

        private void BuildUi()
        {
            // Measure in logical pixels, then scale all bounds with P().
            Label title = AddLabel(this, "代理环境变量", 20f, FontStyle.Bold, Ink);
            Place(title, 24, 18, 376, 40);
            Label scope = AddLabel(this, "Windows 当前用户", 9.5f, FontStyle.Regular, Muted);
            Place(scope, 24, 59, 376, 24);

            Button refresh = AddButton(this, "刷新状态", 1);
            Place(refresh, 436, 34, 100, 34);
            refresh.Click += delegate
            {
                RefreshStatus();
                ShowFeedback("状态已刷新。", Accent);
            };

            statusCard = AddCard(this);
            Place(statusCard, 24, 104, 512, 104);
            state = AddLabel(statusCard, "", 20f, FontStyle.Bold, Ink);
            Place(state, 16, 16, 312, 40);
            stateDescription = AddLabel(statusCard, "", 9.5f, FontStyle.Regular, Muted);
            Place(stateDescription, 16, 59, 312, 24);
            toggle = AddButton(statusCard, "", 0);
            Place(toggle, 344, 30, 152, 44);
            toggle.Click += delegate { ToggleProxy(); };
            statusCard.TabIndex = 0;

            portCard = AddCard(this);
            Place(portCard, 24, 220, 512, 58);
            portAddress = AddLabel(portCard, "本地端口  " + ProxyCore.ProxyPort, 9.5f, FontStyle.Bold, Ink);
            Place(portAddress, 16, 12, 154, 34);
            portStatus = AddLabel(portCard, "", 9.5f, FontStyle.Regular, Muted);
            Place(portStatus, 174, 8, 322, 42);
            portStatus.TextAlign = ContentAlignment.MiddleRight;

            details = AddButton(this, "显示变量详情", 2);
            Place(details, 24, 294, 126, 34);
            details.Click += delegate
            {
                detailsExpanded = !detailsExpanded;
                details.Text = detailsExpanded ? "收起变量详情" : "显示变量详情";
                LayoutWindow();
            };

            detailsCard = AddCard(this);
            Place(detailsCard, 24, 340, 512, 282);
            BuildValueRows(detailsCard, "当前变量  ·  HKCU\\Environment", currentValues, 12);
            BuildValueRows(detailsCard, "已保存的值  ·  下次开启时恢复", savedValues, 146);

            footer = AddLabel(this, RestartHint, 9.5f, FontStyle.Regular, Muted);
        }

        private void LayoutWindow()
        {
            AutoScrollPosition = Point.Empty;
            detailsCard.Visible = detailsExpanded;
            int footerTop = detailsExpanded ? 634 : 340;
            Place(footer, 24, footerTop, 512, 28);

            Size workArea = Screen.FromControl(this).WorkingArea.Size;
            Size frame = SizeFromClientSize(Size.Empty);
            int fullHeight = P(footerTop + 44);
            int height = Math.Min(fullHeight, Math.Max(1, workArea.Height - frame.Height));
            int width = P(560) + (height < fullHeight ? SystemInformation.VerticalScrollBarWidth : 0);
            ClientSize = new Size(Math.Min(width, Math.Max(1, workArea.Width - frame.Width)), height);
            AutoScrollMinSize = new Size(P(560), fullHeight);
            AutoScroll = true;

            if (Visible)
            {
                Rectangle work = Screen.FromControl(this).WorkingArea;
                Location = new Point(
                    Math.Max(work.Left, Math.Min(Left, work.Right - Width)),
                    Math.Max(work.Top, Math.Min(Top, work.Bottom - Height)));
            }
        }

        private RoundedPanel AddCard(Control parent)
        {
            RoundedPanel card = new RoundedPanel();
            card.Radius = P(10);
            card.BackColor = Color.White;
            card.BorderColor = Line;
            parent.Controls.Add(card);
            return card;
        }

        private static Label AddLabel(Control parent, string text, float size, FontStyle style, Color color)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = new Font("Microsoft YaHei UI", size, style);
            label.ForeColor = color;
            label.BackColor = Color.Transparent;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
            parent.Controls.Add(label);
            return label;
        }

        private Button AddButton(Control parent, string text, int tabIndex)
        {
            Button button = new Button();
            button.Text = text;
            button.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.Cursor = Cursors.Hand;
            button.TabIndex = tabIndex;
            StyleButton(button, Color.White, Ink, Line);
            parent.Controls.Add(button);
            return button;
        }

        private static void StyleButton(Button button, Color background, Color foreground, Color border)
        {
            button.BackColor = background;
            button.ForeColor = foreground;
            button.FlatAppearance.BorderColor = border;
            button.FlatAppearance.MouseOverBackColor = ControlPaint.Dark(background, 0.08f);
            button.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(background, 0.16f);
        }

        private void Place(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(P(x), P(y), P(width), P(height));
        }

        private void BuildValueRows(Control parent, string title, Label[] values, int top)
        {
            Label heading = AddLabel(parent, title, 9.5f, FontStyle.Bold, Ink);
            Place(heading, 16, top, 480, 26);
            for (int i = 0; i < values.Length; i++)
            {
                string name = ProxyCore.ProxyVars[i];
                int row = top + 32 + i * 22;
                Label key = AddLabel(parent, name, 9f, FontStyle.Regular, Muted);
                Place(key, 16, row, 132, 22);
                Label value = AddLabel(parent, "", 9.5f, FontStyle.Regular, Ink);
                value.AccessibleName = title + " " + name;
                Place(value, 152, row, 344, 22);
                values[i] = value;
            }
        }

        private void FillValueRows(Label[] rows, Dictionary<string, string> values, string emptyText)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                string value = null;
                bool hasValue = values != null && values.TryGetValue(ProxyCore.ProxyVars[i], out value);
                rows[i].Text = hasValue ? value : emptyText;
                rows[i].ForeColor = hasValue ? Ink : Muted;
                tips.SetToolTip(rows[i], hasValue ? value : null);
            }
        }

        private void RefreshStatus()
        {
            Dictionary<string, string> current = ProxyCore.GetRegValues();
            string process;
            bool listening = ProxyCore.IsPortListening(out process);
            RenderStatus(current, ProxyCore.LoadState(), listening, process);
        }

        private void RenderStatus(Dictionary<string, string> current, Dictionary<string, string> saved,
                                  bool listening, string process)
        {
            bool on = current.Count > 0;
            state.Text = on ? "已开启" : "已关闭";
            state.ForeColor = on ? Accent : Ink;
            stateDescription.Text = on ? "当前用户的代理变量已设置" : "当前用户未设置代理变量";
            statusCard.BackColor = on ? ActiveSurface : Color.White;
            statusCard.BorderColor = on ? ActiveLine : Line;

            toggle.Text = on ? "关闭代理" : "开启代理";
            StyleButton(toggle, on ? Color.White : Accent, on ? Accent : Color.White,
                        on ? Accent : Color.FromArgb(8, 94, 82));

            bool warning = on && !listening;
            portCard.BackColor = warning ? WarningSurface : Color.White;
            portCard.BorderColor = warning ? WarningLine : Line;
            portAddress.ForeColor = warning ? WarningInk : Ink;
            portStatus.ForeColor = warning ? WarningInk : listening ? Accent : Muted;
            portStatus.Text = listening ? "正在监听  ·  " + process
                : warning ? "未监听 · 使用此端口的请求可能失败" : "未监听";
            tips.SetToolTip(portStatus, portStatus.Text);

            FillValueRows(currentValues, current, "未设置");
            FillValueRows(savedValues, saved, "尚未保存");
            statusCard.Invalidate(true);
            portCard.Invalidate(true);
        }

        private void ToggleProxy()
        {
            try
            {
                bool enable = !ProxyCore.IsOn();
                if (enable) ProxyCore.SetProxyOn();
                else ProxyCore.SetProxyOff();

                RefreshStatus();
                ShowFeedback(enable ? "已开启代理环境变量。" : "已关闭代理环境变量。", Accent);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "无法切换代理", MessageBoxButtons.OK, MessageBoxIcon.Error);
                ShowFeedback("切换失败。刷新状态可查看当前设置。", ErrorInk);
            }
        }

        private void ShowFeedback(string message, Color color)
        {
            footer.Text = message;
            footer.ForeColor = color;
            feedbackTimer.Stop();
            feedbackTimer.Start();
        }
    }

    // =====================================================================
    //  Entry point.
    // =====================================================================
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            foreach (string arg in args)
            {
                if (arg == null) continue;
                string action = arg.Trim().Trim('"').ToLowerInvariant();
                if (action == "on" || action == "off" || action == "toggle" || action == "status")
                    return RunCli(action);
            }

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static int RunCli(string action)
        {
            bool hasConsole = ConsoleSupport.Ensure();
            try
            {
                StringBuilder sb = new StringBuilder();

                if (action == "status")
                {
                    sb.Append(ProxyCore.StatusText());
                }
                else
                {
                    bool target;
                    if (action == "on") target = true;
                    else if (action == "off") target = false;
                    else target = !ProxyCore.IsOn();

                    if (target) ProxyCore.SetProxyOn();
                    else ProxyCore.SetProxyOff();

                    sb.AppendLine();
                    sb.Append(ProxyCore.ActionMessage(target));

                    sb.AppendLine("  提示: 已运行的程序需要重新打开才会读取新设置");
                    sb.Append(ProxyCore.StatusText());
                }

                if (hasConsole)
                {
                    ConsoleSupport.Write(sb.ToString());
                }
                else
                {
                    if (action == "status")
                    {
                        MessageBox.Show(sb.ToString(), "代理环境变量", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        ToastForm t = new ToastForm(Compact(sb.ToString()), false);
                        Application.Run(t);
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                string msg = "操作失败:\r\n" + ex.Message;
                if (hasConsole) ConsoleSupport.Write(msg + Environment.NewLine);
                else MessageBox.Show(msg, "代理环境变量", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static string Compact(string s)
        {
            string[] lines = s.Replace("\r", "").Split('\n');
            List<string> keep = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("[ON ]") || t.StartsWith("[OFF]")) { keep.Add(t); continue; }
                if (t.StartsWith("注意:")) { keep.Add(t); continue; }
            }
            if (keep.Count == 0) return "操作完成";
            string r = string.Join("　|　", keep.ToArray());
            if (r.Length > 150) r = r.Substring(0, 149) + "…";
            return r;
        }
    }
}

