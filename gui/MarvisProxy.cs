using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

[assembly: AssemblyVersion("1.2.1.0")]
[assembly: AssemblyFileVersion("1.2.1.0")]
[assembly: AssemblyTitle("Marvis Proxy")]
[assembly: AssemblyProduct("Marvis Proxy")]

namespace MarvisProxy
{
    public class MainForm : Form
    {
    const string AppVersion = "1.2.1";
        static readonly string ExeDir = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string NodeExe = Path.Combine(ExeDir, @"runtime\node.exe");
        static readonly string ServerJs = Path.Combine(ExeDir, @"server\server.mjs");
        static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MarvisProxy");
        static readonly string ConfigFile = Path.Combine(DataDir, "config.json");
        static readonly string LogFile = Path.Combine(DataDir, "server.log");
        static readonly string AdminTokenFile = Path.Combine(DataDir, "admin.token");

        Process proc;
        string apiKey = "";
        string adminToken = "";
        string host = "127.0.0.1";
        int port = 3426;
        System.Windows.Forms.Timer timer;
        int tickCount = 0;
        bool suppressLanEvent = false;

        Label lblStatus;
        TextBox txtBase, txtKey, txtModels, txtLog, txtAccounts;
        CheckBox chkLan;
        Button btnStart, btnStop, btnCopyBase, btnCopyKey, btnOpenLog, btnRefresh, btnQq, btnWx, btnCancelLogin, btnOpenData;
        Label lblLogin;
        readonly object logLock = new object();
        string lastLogText = "";
        bool loginPolling = false;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public MainForm()
        {
            Text = "Marvis Proxy " + AppVersion + " — 腾讯 Marvis 本地 OpenAI 兼容反代";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            ClientSize = new Size(640, 660);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9F);
            adminToken = EnsureAdminToken();

            Label lblTitle = new Label();
            lblTitle.Text = "Marvis Proxy " + AppVersion + " — 腾讯 Marvis 本地 OpenAI 兼容反代";
            lblTitle.Location = new Point(16, 12);
            lblTitle.Size = new Size(600, 24);
            lblTitle.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            Controls.Add(lblTitle);

            lblStatus = new Label();
            lblStatus.Location = new Point(16, 40);
            lblStatus.Size = new Size(608, 22);
            lblStatus.ForeColor = Color.DimGray;
            lblStatus.Text = "状态：未启动";
            Controls.Add(lblStatus);

            Label l1 = new Label(); l1.Text = "Base URL（其他软件填这个）"; l1.Location = new Point(16, 68); l1.Size = new Size(240, 20); Controls.Add(l1);
            txtBase = new TextBox(); txtBase.Location = new Point(16, 90); txtBase.Size = new Size(500, 24); txtBase.ReadOnly = true; Controls.Add(txtBase);
            btnCopyBase = new Button(); btnCopyBase.Text = "复制"; btnCopyBase.Location = new Point(524, 88); btnCopyBase.Size = new Size(100, 26); btnCopyBase.Click += (s, e) => { try { Clipboard.SetText(txtBase.Text); lblStatus.Text = "状态：已复制 Base URL"; } catch { } }; Controls.Add(btnCopyBase);

            Label l2 = new Label(); l2.Text = "API Key（本机访问密钥，不是腾讯账号密码）"; l2.Location = new Point(16, 120); l2.Size = new Size(400, 20); Controls.Add(l2);
            txtKey = new TextBox(); txtKey.Location = new Point(16, 142); txtKey.Size = new Size(500, 24); txtKey.ReadOnly = true; Controls.Add(txtKey);
            btnCopyKey = new Button(); btnCopyKey.Text = "复制"; btnCopyKey.Location = new Point(524, 140); btnCopyKey.Size = new Size(100, 26); btnCopyKey.Click += (s, e) => { try { Clipboard.SetText(txtKey.Text); lblStatus.Text = "状态：已复制 API Key"; } catch { } }; Controls.Add(btnCopyKey);

            chkLan = new CheckBox();
            chkLan.Text = "允许局域网访问（手机等其他设备可连；默认仅本机 127.0.0.1）";
            chkLan.Location = new Point(16, 172);
            chkLan.Size = new Size(608, 22);
            chkLan.CheckedChanged += (s, e) =>
            {
                if (suppressLanEvent) return;
                string nh = chkLan.Checked ? "0.0.0.0" : "127.0.0.1";
                SaveHostSetting(nh);
                StopServer();
                Thread.Sleep(300);
                StartServer();
                UpdateStatus();
            };
            Controls.Add(chkLan);

            Label l3 = new Label(); l3.Text = "模型 ID（可带或不带 marvis/ 前缀）"; l3.Location = new Point(16, 198); l3.Size = new Size(320, 20); Controls.Add(l3);
            txtModels = new TextBox(); txtModels.Location = new Point(16, 220); txtModels.Size = new Size(608, 42); txtModels.Multiline = true; txtModels.ReadOnly = true; txtModels.ScrollBars = ScrollBars.None;
            txtModels.Text = "marvis/Deepseek-V4.1flash-261017\r\nmarvis/DeepSeek-V4.1flash-1017";
            Controls.Add(txtModels);

            btnStart = new Button(); btnStart.Text = "启动服务"; btnStart.Location = new Point(16, 274); btnStart.Size = new Size(100, 30); btnStart.Click += (s, e) => { StartServer(); UpdateStatus(); }; Controls.Add(btnStart);
            btnStop = new Button(); btnStop.Text = "停止服务"; btnStop.Location = new Point(124, 274); btnStop.Size = new Size(100, 30); btnStop.Click += (s, e) => { StopServer(); UpdateStatus(); }; Controls.Add(btnStop);
            btnRefresh = new Button(); btnRefresh.Text = "刷新状态"; btnRefresh.Location = new Point(232, 274); btnRefresh.Size = new Size(100, 30); btnRefresh.Click += (s, e) => { LoadConfig(); UpdateStatus(); }; Controls.Add(btnRefresh);
            btnOpenLog = new Button(); btnOpenLog.Text = "打开日志"; btnOpenLog.Location = new Point(340, 274); btnOpenLog.Size = new Size(100, 30); btnOpenLog.Click += (s, e) => { try { Directory.CreateDirectory(DataDir); Process.Start("notepad.exe", "\"" + LogFile + "\""); } catch { } }; Controls.Add(btnOpenLog);
            btnOpenData = new Button(); btnOpenData.Text = "数据目录"; btnOpenData.Location = new Point(448, 274); btnOpenData.Size = new Size(100, 30); btnOpenData.Click += (s, e) => { try { Directory.CreateDirectory(DataDir); Process.Start("explorer.exe", DataDir); } catch { } }; Controls.Add(btnOpenData);

            Label l5 = new Label(); l5.Text = "账号登录（QQ / 微信，点按钮会弹出专用浏览器窗口，扫码授权完成后自动登录并关闭窗口）"; l5.Location = new Point(16, 316); l5.Size = new Size(608, 20); Controls.Add(l5);
            btnQq = new Button(); btnQq.Text = "QQ 登录"; btnQq.Location = new Point(16, 340); btnQq.Size = new Size(100, 30); btnQq.Click += (s, e) => BeginLogin("QC"); Controls.Add(btnQq);
            btnWx = new Button(); btnWx.Text = "微信登录"; btnWx.Location = new Point(124, 340); btnWx.Size = new Size(100, 30); btnWx.Click += (s, e) => BeginLogin("WX"); Controls.Add(btnWx);
            btnCancelLogin = new Button(); btnCancelLogin.Text = "取消登录"; btnCancelLogin.Location = new Point(232, 340); btnCancelLogin.Size = new Size(100, 30); btnCancelLogin.Click += (s, e) => CancelLogin(); Controls.Add(btnCancelLogin);
            lblLogin = new Label(); lblLogin.Location = new Point(340, 344); lblLogin.Size = new Size(284, 30); lblLogin.ForeColor = Color.DimGray; lblLogin.Text = ""; Controls.Add(lblLogin);

            Label l6 = new Label(); l6.Text = "已登录账号"; l6.Location = new Point(16, 382); l6.Size = new Size(200, 20); Controls.Add(l6);
            txtAccounts = new TextBox(); txtAccounts.Location = new Point(16, 404); txtAccounts.Size = new Size(608, 60); txtAccounts.Multiline = true; txtAccounts.ReadOnly = true; txtAccounts.ScrollBars = ScrollBars.Vertical; Controls.Add(txtAccounts);

            Label l4 = new Label(); l4.Text = "日志"; l4.Location = new Point(16, 472); l4.Size = new Size(100, 20); Controls.Add(l4);
            txtLog = new TextBox(); txtLog.Location = new Point(16, 494); txtLog.Size = new Size(608, 150); txtLog.Multiline = true; txtLog.ReadOnly = true; txtLog.ScrollBars = ScrollBars.Vertical; txtLog.Font = new Font("Consolas", 8.5F); Controls.Add(txtLog);

            LoadConfig();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1500;
            timer.Tick += (s, e) => { UpdateStatus(); RefreshLog(); PollLoginStatus(); };
            timer.Start();

            FormClosing += (s, e) => { StopServer(); };
            Shown += (s, e) => { StartServer(); UpdateStatus(); };
        }

        static string EnsureAdminToken()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                if (File.Exists(AdminTokenFile))
                {
                    string t = File.ReadAllText(AdminTokenFile, Encoding.UTF8).Trim();
                    if (Regex.IsMatch(t, "^[0-9a-fA-F]{16,}$")) return t;
                }
            }
            catch { }
            byte[] rnd = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(rnd);
            StringBuilder hex = new StringBuilder();
            foreach (byte b in rnd) hex.Append(b.ToString("x2"));
            string tok = hex.ToString();
            try { Directory.CreateDirectory(DataDir); File.WriteAllText(AdminTokenFile, tok, Encoding.UTF8); } catch { }
            return tok;
        }

        void LoadConfig()
        {
            apiKey = ""; host = "127.0.0.1"; port = 3426;
            try
            {
                if (File.Exists(ConfigFile))
                {
                    string raw = File.ReadAllText(ConfigFile, Encoding.UTF8);
                    Dictionary<string, object> d = json.Deserialize<Dictionary<string, object>>(raw);
                    if (d != null && d.ContainsKey("apiKey") && d["apiKey"] != null) apiKey = Convert.ToString(d["apiKey"]);
                    if (d != null && d.ContainsKey("port") && d["port"] != null)
                    {
                        int p;
                        if (int.TryParse(Convert.ToString(d["port"]), out p) && p > 0 && p < 65536) port = p;
                    }
                    if (d != null && d.ContainsKey("host") && d["host"] != null) host = Convert.ToString(d["host"]);
                }
            }
            catch { }
            suppressLanEvent = true;
            chkLan.Checked = (host == "0.0.0.0" || host == "::" || host == "*");
            suppressLanEvent = false;
            txtKey.Text = apiKey;
            UpdateBaseUrl();
        }

        void UpdateBaseUrl()
        {
            string h = (host == "0.0.0.0" || host == "::" || host == "*") ? GetLanIp() : "127.0.0.1";
            txtBase.Text = "http://" + h + ":" + port + "/v1";
        }

        void SaveHostSetting(string newHost)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                Dictionary<string, object> d = null;
                if (File.Exists(ConfigFile))
                {
                    try { d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(ConfigFile, Encoding.UTF8)); } catch { d = null; }
                }
                if (d == null) d = new Dictionary<string, object>();
                d["host"] = newHost;
                if (!d.ContainsKey("port")) d["port"] = port;
                File.WriteAllText(ConfigFile, json.Serialize(d), Encoding.UTF8);
                host = newHost;
                UpdateBaseUrl();
            }
            catch (Exception ex) { lblStatus.Text = "保存配置失败：" + ex.Message; }
        }

        static string GetLanIp()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string ip = ua.Address.ToString();
                            if (ip.StartsWith("169.254.")) continue;
                            return ip;
                        }
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        static bool PortOpen(int p)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect("127.0.0.1", p, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(400);
                    if (ok) c.EndConnect(ar);
                    return ok && c.Connected;
                }
            }
            catch { return false; }
        }

        string Http(string method, string url, string body, bool admin)
        {
            return Http(method, url, body, admin, 5000);
        }

        string Http(string method, string url, string body, bool admin, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                if (admin) req.Headers["x-admin-token"] = adminToken;
                if (body != null)
                {
                    req.ContentType = "application/json";
                    byte[] data = Encoding.UTF8.GetBytes(body);
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException we)
            {
                try
                {
                    if (we.Response != null)
                        using (StreamReader sr = new StreamReader(we.Response.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
                }
                catch { }
                return "{\"error\":{\"message\":\"" + we.Message.Replace("\"", "'") + "\"}}";
            }
            catch (Exception ex) { return "{\"error\":{\"message\":\"" + ex.Message.Replace("\"", "'") + "\"}}"; }
        }

        bool AdminAlive()
        {
            string resp = Http("GET", "http://127.0.0.1:" + port + "/admin/status", null, true, 1500);
            return resp.IndexOf("\"accounts\"", StringComparison.Ordinal) >= 0;
        }

        void AppendLog(string line)
        {
            lock (logLock) { try { File.AppendAllText(LogFile, line + Environment.NewLine, Encoding.UTF8); } catch { } }
        }

        void StartServer()
        {
            if (proc != null && !proc.HasExited) return;
            if (PortOpen(port))
            {
                if (AdminAlive()) { LoadConfig(); return; }
                KillServerProcesses();
                Thread.Sleep(400);
            }
            if (!File.Exists(NodeExe)) { lblStatus.Text = "状态：缺少 runtime\\node.exe"; return; }
            if (!File.Exists(ServerJs)) { lblStatus.Text = "状态：缺少 server\\server.mjs"; return; }
            try
            {
                Directory.CreateDirectory(DataDir);
                ProcessStartInfo psi = new ProcessStartInfo(NodeExe, "\"" + ServerJs + "\"");
                psi.WorkingDirectory = ExeDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.EnvironmentVariables["MARVIS_ADMIN_TOKEN"] = adminToken;
                psi.EnvironmentVariables["MARVIS_PROXY_DATA"] = DataDir;
                proc = new Process();
                proc.StartInfo = psi;
                proc.OutputDataReceived += (s, e) => { };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) AppendLog("[err] " + e.Data); };
                proc.EnableRaisingEvents = true;
                proc.Exited += (s, e) => { try { BeginInvoke((Action)(() => UpdateStatus())); } catch { } };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                for (int i = 0; i < 20 && !PortOpen(port); i++) Thread.Sleep(150);
                LoadConfig();
            }
            catch (Exception ex) { lblStatus.Text = "启动失败：" + ex.Message; }
        }

        void StopServer()
        {
            try { if (proc != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(2000); } } catch { }
            proc = null;
            KillServerProcesses();
        }

        void KillServerProcesses()
        {
            try
            {
                using (System.Management.ManagementObjectSearcher searcher = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'node.exe'"))
                {
                    foreach (System.Management.ManagementObject mo in searcher.Get())
                    {
                        string cmd = Convert.ToString(mo["CommandLine"]);
                        if (cmd == null) continue;
                        bool isServer = cmd.IndexOf("server\\server.mjs", StringComparison.OrdinalIgnoreCase) >= 0 || cmd.IndexOf(ServerJs, StringComparison.OrdinalIgnoreCase) >= 0;
                        bool isMarvis = cmd.IndexOf("marvisproxy", StringComparison.OrdinalIgnoreCase) >= 0 || cmd.IndexOf("marvis-proxy", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isServer && isMarvis)
                        {
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            if (proc != null && proc.Id == pid) continue;
                            try { Process.GetProcessById(pid).Kill(); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        void BeginLogin(string type)
        {
            string resp = Http("POST", "http://127.0.0.1:" + port + "/admin/login/start", "{\"loginType\":\"" + type + "\"}", true);
            try
            {
                Dictionary<string, object> d = json.Deserialize<Dictionary<string, object>>(resp);
                if (d != null && d.ContainsKey("ok") && Convert.ToBoolean(d["ok"]))
                {
                    loginPolling = true;
                    btnQq.Enabled = false;
                    btnWx.Enabled = false;
                    lblLogin.ForeColor = Color.DimGray;
                    lblLogin.Text = "正在打开专用浏览器窗口…";
                }
                else
                {
                    string msg = "";
                    try { Dictionary<string, object> e = (Dictionary<string, object>)d["error"]; msg = Convert.ToString(e["message"]); } catch { }
                    lblLogin.ForeColor = Color.Firebrick;
                    lblLogin.Text = "登录启动失败：" + (msg.Length > 0 ? msg : resp);
                }
            }
            catch { lblLogin.ForeColor = Color.Firebrick; lblLogin.Text = "登录启动失败：" + resp; }
        }

        void CancelLogin()
        {
            if (!loginPolling) return;
            Http("POST", "http://127.0.0.1:" + port + "/admin/login/cancel", "{}", true);
            lblLogin.ForeColor = Color.DimGray;
            lblLogin.Text = "正在取消登录…";
        }

        void PollLoginStatus()
        {
            if (!loginPolling) return;
            string resp = Http("GET", "http://127.0.0.1:" + port + "/admin/login/status", null, true, 1500);
            try
            {
                Dictionary<string, object> d = json.Deserialize<Dictionary<string, object>>(resp);
                if (d == null || !d.ContainsKey("phase")) return;
                string phase = Convert.ToString(d["phase"]);
                string msg = d.ContainsKey("message") ? Convert.ToString(d["message"]) : "";
                if (phase == "waiting")
                {
                    lblLogin.ForeColor = Color.DimGray;
                    lblLogin.Text = "登录中：请在弹出的浏览器窗口里完成扫码/授权…";
                    return;
                }
                loginPolling = false;
                btnQq.Enabled = true;
                btnWx.Enabled = true;
                if (phase == "ok")
                {
                    lblLogin.ForeColor = Color.FromArgb(0, 128, 0);
                    lblLogin.Text = msg.Length > 0 ? msg : "登录成功";
                    LoadAccounts();
                }
                else if (phase == "fail" || phase == "cancelled")
                {
                    lblLogin.ForeColor = Color.Firebrick;
                    lblLogin.Text = msg.Length > 0 ? msg : "登录失败";
                }
            }
            catch { }
        }

        void LoadAccounts()
        {
            string resp = Http("GET", "http://127.0.0.1:" + port + "/admin/status", null, true, 1500);
            try
            {
                Dictionary<string, object> d = json.Deserialize<Dictionary<string, object>>(resp);
                if (d == null || !d.ContainsKey("accounts")) return;
                object[] arr = (object[])d["accounts"];
                StringBuilder sb = new StringBuilder();
                foreach (object o in arr)
                {
                    Dictionary<string, object> a = (Dictionary<string, object>)o;
                    string label = Convert.ToString(a["label"]);
                    long exp = Convert.ToInt64(a["expires"]);
                    string when = exp > 0 ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(exp).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "未知";
                    sb.AppendLine(label + "    过期：" + when);
                }
                txtAccounts.Text = sb.ToString();
            }
            catch { }
        }

        void UpdateStatus()
        {
            bool alive = PortOpen(port);
            if (alive)
            {
                lblStatus.Text = "状态：运行中  |  " + txtBase.Text + "  |  模型 2 个";
                lblStatus.ForeColor = Color.FromArgb(0, 128, 0);
                if (tickCount % 5 == 0) LoadAccounts();
            }
            else
            {
                lblStatus.Text = "状态：未启动";
                lblStatus.ForeColor = Color.DimGray;
            }
            tickCount++;
            btnStart.Enabled = !alive;
            btnStop.Enabled = alive;
        }

        void RefreshLog()
        {
            try
            {
                if (!File.Exists(LogFile)) return;
                string all;
                using (FileStream fs = new FileStream(LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8)) { all = sr.ReadToEnd(); }
                if (all.Length > 4000) all = all.Substring(all.Length - 4000);
                if (all != lastLogText) { lastLogText = all; txtLog.Text = all; txtLog.SelectionStart = txtLog.Text.Length; txtLog.ScrollToCaret(); }
            }
            catch { }
        }

        [STAThread]
        static void Main()
        {
            bool createdNew = true;
            using (Mutex mtx = new Mutex(true, "MarvisProxy_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("Marvis Proxy 已经在运行了。", "Marvis Proxy", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }
}
