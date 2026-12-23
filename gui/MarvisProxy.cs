using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace MarvisProxy
{
    public class MainForm : Form
    {
        static readonly string ExeDir = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string NodeExe = Path.Combine(ExeDir, @"runtime\node.exe");
        static readonly string ServerJs = Path.Combine(ExeDir, @"server\server.mjs");
        static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MarvisProxy");
        static readonly string ConfigFile = Path.Combine(DataDir, "config.json");
        static readonly string LogFile = Path.Combine(DataDir, "server.log");

        Process proc;
        string apiKey = "";
        string adminToken = "";
        int port = 3426;
        string pendingState = "";
        string pendingType = "QC";
        System.Windows.Forms.Timer timer;
        Label lblStatus;
        TextBox txtBase, txtKey, txtModels, txtLog, txtPaste, txtAccounts;
        Button btnStart, btnStop, btnCopyBase, btnCopyKey, btnOpenLog, btnRefresh, btnQq, btnWx, btnFinish, btnOpenData;
        readonly object logLock = new object();
        string lastLogText = "";
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public MainForm()
        {
            Text = "Marvis Proxy";
            ClientSize = new Size(640, 620);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9F);
            byte[] rnd = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(rnd);
            StringBuilder hex = new StringBuilder();
            foreach (byte b in rnd) hex.Append(b.ToString("x2"));
            adminToken = hex.ToString();

            Label lblTitle = new Label();
            lblTitle.Text = "Marvis Proxy — 腾讯 Marvis 本地 OpenAI 兼容反代";
            lblTitle.Location = new Point(16, 12);
            lblTitle.Size = new Size(600, 24);
            lblTitle.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            Controls.Add(lblTitle);

            lblStatus = new Label();
            lblStatus.Location = new Point(16, 40);
            lblStatus.Size = new Size(600, 22);
            lblStatus.ForeColor = Color.DimGray;
            lblStatus.Text = "状态：未启动";
            Controls.Add(lblStatus);

            Label l1 = new Label(); l1.Text = "Base URL（其他软件填这个）"; l1.Location = new Point(16, 68); l1.Size = new Size(240, 20); Controls.Add(l1);
            txtBase = new TextBox(); txtBase.Location = new Point(16, 90); txtBase.Size = new Size(500, 24); txtBase.ReadOnly = true; Controls.Add(txtBase);
            btnCopyBase = new Button(); btnCopyBase.Text = "复制"; btnCopyBase.Location = new Point(524, 88); btnCopyBase.Size = new Size(100, 26); btnCopyBase.Click += (s, e) => { try { Clipboard.SetText(txtBase.Text); lblStatus.Text = "状态：已复制 Base URL"; } catch { } }; Controls.Add(btnCopyBase);

            Label l2 = new Label(); l2.Text = "API Key"; l2.Location = new Point(16, 120); l2.Size = new Size(240, 20); Controls.Add(l2);
            txtKey = new TextBox(); txtKey.Location = new Point(16, 142); txtKey.Size = new Size(500, 24); txtKey.ReadOnly = true; Controls.Add(txtKey);
            btnCopyKey = new Button(); btnCopyKey.Text = "复制"; btnCopyKey.Location = new Point(524, 140); btnCopyKey.Size = new Size(100, 26); btnCopyKey.Click += (s, e) => { try { Clipboard.SetText(txtKey.Text); lblStatus.Text = "状态：已复制 API Key"; } catch { } }; Controls.Add(btnCopyKey);

            Label l3 = new Label(); l3.Text = "模型 ID（可带或不带 marvis/ 前缀）"; l3.Location = new Point(16, 172); l3.Size = new Size(320, 20); Controls.Add(l3);
            txtModels = new TextBox(); txtModels.Location = new Point(16, 194); txtModels.Size = new Size(608, 42); txtModels.Multiline = true; txtModels.ReadOnly = true; txtModels.ScrollBars = ScrollBars.None;
            txtModels.Text = "marvis/Deepseek-V4.1flash-261017\r\nmarvis/DeepSeek-V4.1flash-1017";
            Controls.Add(txtModels);

            btnStart = new Button(); btnStart.Text = "启动服务"; btnStart.Location = new Point(16, 246); btnStart.Size = new Size(100, 30); btnStart.Click += (s, e) => { StartServer(); UpdateStatus(); }; Controls.Add(btnStart);
            btnStop = new Button(); btnStop.Text = "停止服务"; btnStop.Location = new Point(124, 246); btnStop.Size = new Size(100, 30); btnStop.Click += (s, e) => { StopServer(); UpdateStatus(); }; Controls.Add(btnStop);
            btnRefresh = new Button(); btnRefresh.Text = "刷新状态"; btnRefresh.Location = new Point(232, 246); btnRefresh.Size = new Size(100, 30); btnRefresh.Click += (s, e) => { LoadConfig(); UpdateStatus(); }; Controls.Add(btnRefresh);
            btnOpenLog = new Button(); btnOpenLog.Text = "打开日志"; btnOpenLog.Location = new Point(340, 246); btnOpenLog.Size = new Size(100, 30); btnOpenLog.Click += (s, e) => { try { Directory.CreateDirectory(DataDir); Process.Start("notepad.exe", "\"" + LogFile + "\""); } catch { } }; Controls.Add(btnOpenLog);
            btnOpenData = new Button(); btnOpenData.Text = "数据目录"; btnOpenData.Location = new Point(448, 246); btnOpenData.Size = new Size(100, 30); btnOpenData.Click += (s, e) => { try { Directory.CreateDirectory(DataDir); Process.Start("explorer.exe", DataDir); } catch { } }; Controls.Add(btnOpenData);

            Label l5 = new Label(); l5.Text = "账号登录（QQ / 微信，需在浏览器里完成授权后把回调地址整条粘贴回来）"; l5.Location = new Point(16, 286); l5.Size = new Size(608, 20); Controls.Add(l5);
            btnQq = new Button(); btnQq.Text = "QQ 登录"; btnQq.Location = new Point(16, 310); btnQq.Size = new Size(100, 30); btnQq.Click += (s, e) => BeginLogin("QC"); Controls.Add(btnQq);
            btnWx = new Button(); btnWx.Text = "微信登录"; btnWx.Location = new Point(124, 310); btnWx.Size = new Size(100, 30); btnWx.Click += (s, e) => BeginLogin("WX"); Controls.Add(btnWx);
            txtPaste = new TextBox(); txtPaste.Location = new Point(232, 312); txtPaste.Size = new Size(290, 24); txtPaste.ScrollBars = ScrollBars.Horizontal; Controls.Add(txtPaste);
            btnFinish = new Button(); btnFinish.Text = "完成登录"; btnFinish.Location = new Point(528, 310); btnFinish.Size = new Size(96, 30); btnFinish.Click += (s, e) => FinishLogin(); Controls.Add(btnFinish);

            Label l6 = new Label(); l6.Text = "已登录账号"; l6.Location = new Point(16, 350); l6.Size = new Size(200, 20); Controls.Add(l6);
            txtAccounts = new TextBox(); txtAccounts.Location = new Point(16, 372); txtAccounts.Size = new Size(608, 60); txtAccounts.Multiline = true; txtAccounts.ReadOnly = true; txtAccounts.ScrollBars = ScrollBars.Vertical; Controls.Add(txtAccounts);

            Label l4 = new Label(); l4.Text = "日志"; l4.Location = new Point(16, 440); l4.Size = new Size(100, 20); Controls.Add(l4);
            txtLog = new TextBox(); txtLog.Location = new Point(16, 462); txtLog.Size = new Size(608, 144); txtLog.Multiline = true; txtLog.ReadOnly = true; txtLog.ScrollBars = ScrollBars.Vertical; txtLog.Font = new Font("Consolas", 8.5F); Controls.Add(txtLog);

            LoadConfig();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1500;
            timer.Tick += (s, e) => { UpdateStatus(); RefreshLog(); };
            timer.Start();

            FormClosing += (s, e) => { StopServer(); };
            Shown += (s, e) => { StartServer(); UpdateStatus(); };
        }

        void LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigFile))
                {
                    string raw = File.ReadAllText(ConfigFile, Encoding.UTF8);
                    Match m = Regex.Match(raw, "\"apiKey\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) apiKey = m.Groups[1].Value;
                    Match mp = Regex.Match(raw, "\"port\"\\s*:\\s*(\\d+)");
                    if (mp.Success) { int p; if (int.TryParse(mp.Groups[1].Value, out p)) port = p; }
                }
            }
            catch { }
            txtKey.Text = apiKey;
            txtBase.Text = "http://" + GetLanIp() + ":" + port + "/v1";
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
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = 5000;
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

        void AppendLog(string line)
        {
            lock (logLock) { try { File.AppendAllText(LogFile, line + Environment.NewLine, Encoding.UTF8); } catch { } }
        }

        void StartServer()
        {
            if (proc != null && !proc.HasExited) return;
            if (PortOpen(port)) { LoadConfig(); return; }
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
                // server.mjs writes its own log file; just drain the pipes here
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
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch { }
            proc = null;
            try
            {
                using (System.Management.ManagementObjectSearcher searcher = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'node.exe'"))
                {
                    foreach (System.Management.ManagementObject mo in searcher.Get())
                    {
                        string cmd = Convert.ToString(mo["CommandLine"]);
                        if (cmd != null && cmd.Contains("marvis-proxy"))
                        {
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            try { Process.GetProcessById(pid).Kill(); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        void BeginLogin(string type)
        {
            pendingType = type;
            string resp = Http("POST", "http://127.0.0.1:" + port + "/admin/login/start", "{\"loginType\":\"" + type + "\"}", true);
            try
            {
                Dictionary<string, object> d = json.Deserialize<Dictionary<string, object>>(resp);
                if (d.ContainsKey("url"))
                {
                    pendingState = Convert.ToString(d["state"]);
                    string url = Convert.ToString(d["url"]);
                    Process.Start(url);
                    lblStatus.Text = "状态：已打开授权页，完成授权后把地址栏整条复制到右侧输入框再点「完成登录」";
                }
                else lblStatus.Text = "登录启动失败：" + resp;
            }
            catch { lblStatus.Text = "登录启动失败：" + resp; }
        }

        void FinishLogin()
        {
            string pasted = txtPaste.Text.Trim();
            if (pasted.Length == 0) { lblStatus.Text = "请先把授权后浏览器地址栏的完整地址粘贴进来"; return; }
            string body = json.Serialize(new Dictionary<string, object> { { "loginType", pendingType }, { "pasted", pasted }, { "state", pendingState } });
            string resp = Http("POST", "http://127.0.0.1:" + port + "/admin/login/callback", body, true);
            lblStatus.Text = resp.IndexOf("\"ok\":true") >= 0 ? "状态：登录成功" : "登录失败：" + resp;
            txtPaste.Text = "";
            LoadAccounts();
        }

        void LoadAccounts()
        {
            string resp = Http("GET", "http://127.0.0.1:" + port + "/admin/status", null, true);
            try
            {
                Dictionary<string, object> d = json.Deserialize<Dictionary<string, object>>(resp);
                if (!d.ContainsKey("accounts")) return;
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
                LoadAccounts();
            }
            else
            {
                lblStatus.Text = "状态：未启动";
                lblStatus.ForeColor = Color.DimGray;
            }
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
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}