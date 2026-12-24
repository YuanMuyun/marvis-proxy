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

[assembly: AssemblyVersion("1.5.11.0")]
[assembly: AssemblyFileVersion("1.5.11.0")]
[assembly: AssemblyTitle("Marvis Proxy")]
[assembly: AssemblyProduct("Marvis Proxy")]

namespace MarvisProxy
{
    public class MainForm : Form
    {
    const string AppVersion = "1.5.11";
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

        Label lblStatus;
        TextBox txtBase, txtKey, txtModels, txtLog, txtPort, txtProxy;
        CheckBox chkAutoStart, chkAutoProxy;
        NotifyIcon tray;
        bool exiting = false;
        bool suppressAutoStart = false;
        bool suppressAutoProxy = false;
        bool autoProxy = true;
        string publicBaseUrl = "";
        List<string> proxies = new List<string>();
        List<string> models = new List<string>();
        ListBox lstAccounts;
        Button btnLan, btnClearLog, btnSaveModels, btnApplyPort, btnAutoBase, btnRegenKey, btnApplyProxy, btnClearProxy;
        Label lblLanInfo;
        ToolTip lanTip;
        Button btnStart, btnStop, btnCopyBase, btnCopyKey, btnCopyAll, btnOpenLog, btnRefresh, btnQq, btnWx, btnCancelLogin, btnOpenData, btnRemoveAccount;
        Label lblLogin;
        Label lblAccountInfo;
        readonly List<string> accountKeys = new List<string>();
        string lastAccountsText = "";
        readonly object logLock = new object();
        string lastLogText = "";
        bool loginPolling = false;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public MainForm()
        {
            Text = "Marvis Proxy " + AppVersion + " — 腾讯 Marvis 本地 OpenAI 兼容反代";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            ClientSize = new Size(640, 852);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9F);
            adminToken = EnsureAdminToken();

            string[] cmdArgs = Environment.GetCommandLineArgs();
            bool startHidden = false;
            for (int i = 1; i < cmdArgs.Length; i++) if (cmdArgs[i] == "--tray") startHidden = true;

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

            Label l1 = new Label(); l1.Text = "Base URL（OpenAI 兼容；可改成隧道 / 域名地址，客户端填这个）"; l1.Location = new Point(16, 68); l1.Size = new Size(600, 20); Controls.Add(l1);
            txtBase = new TextBox(); txtBase.Location = new Point(16, 90); txtBase.Size = new Size(420, 25); Controls.Add(txtBase);
            txtBase.Leave += (s, e) => ApplyBaseUrl();
            btnCopyBase = new Button(); btnCopyBase.Text = "复制"; btnCopyBase.Location = new Point(440, 90); btnCopyBase.Size = new Size(80, 25); btnCopyBase.Click += (s, e) => { try { Clipboard.SetText(txtBase.Text); lblStatus.Text = "状态：已复制 Base URL"; } catch { } }; Controls.Add(btnCopyBase);
            btnAutoBase = new Button(); btnAutoBase.Text = "自动获取"; btnAutoBase.Location = new Point(524, 90); btnAutoBase.Size = new Size(100, 25); btnAutoBase.Click += (s, e) => ResetBaseUrl(); Controls.Add(btnAutoBase);

            Label l2 = new Label(); l2.Text = "API Key（本机访问密钥，客户端填这个；不是腾讯账号密码）"; l2.Location = new Point(16, 120); l2.Size = new Size(600, 20); Controls.Add(l2);
            txtKey = new TextBox(); txtKey.Location = new Point(16, 142); txtKey.Size = new Size(420, 25); txtKey.ReadOnly = true; Controls.Add(txtKey);
            btnCopyKey = new Button(); btnCopyKey.Text = "复制"; btnCopyKey.Location = new Point(440, 142); btnCopyKey.Size = new Size(80, 25); btnCopyKey.Click += (s, e) => { try { Clipboard.SetText(txtKey.Text); lblStatus.Text = "状态：已复制 API Key"; } catch { } }; Controls.Add(btnCopyKey);
            btnRegenKey = new Button(); btnRegenKey.Text = "重新生成"; btnRegenKey.Location = new Point(524, 142); btnRegenKey.Size = new Size(100, 25); btnRegenKey.Click += (s, e) => RegenKey(); Controls.Add(btnRegenKey);

            btnLan = new Button();
            btnLan.Location = new Point(16, 176);
            btnLan.Size = new Size(300, 26);
            btnLan.Font = new Font("Microsoft YaHei", 8.5F);
            btnLan.TextAlign = ContentAlignment.MiddleLeft;
            btnLan.Click += (s, e) =>
            {
                SaveHostSetting(LanEnabled ? "127.0.0.1" : "0.0.0.0");
                StopServer();
                Thread.Sleep(300);
                StartServer();
                UpdateStatus();
            };
            Controls.Add(btnLan);

            lblLanInfo = new Label();
            lblLanInfo.Location = new Point(16, 206);
            lblLanInfo.Size = new Size(500, 20);
            lblLanInfo.ForeColor = Color.DimGray;
            lblLanInfo.Text = "";
            Controls.Add(lblLanInfo);

            Label lport = new Label(); lport.Text = "端口"; lport.Location = new Point(440, 180); lport.Size = new Size(40, 20); Controls.Add(lport);
            txtPort = new TextBox(); txtPort.Location = new Point(484, 178); txtPort.Size = new Size(56, 22); Controls.Add(txtPort);
            btnApplyPort = new Button(); btnApplyPort.Text = "应用"; btnApplyPort.Location = new Point(546, 178); btnApplyPort.Size = new Size(54, 22); btnApplyPort.Click += (s, e) => ApplyPort(); Controls.Add(btnApplyPort);
            chkAutoStart = new CheckBox(); chkAutoStart.Text = "开机自启"; chkAutoStart.Location = new Point(326, 180); chkAutoStart.Size = new Size(104, 20); chkAutoStart.CheckedChanged += (s, e) => { if (!suppressAutoStart) SetAutoStart(chkAutoStart.Checked); }; Controls.Add(chkAutoStart);

            btnCopyAll = new Button();
            btnCopyAll.Text = "复制接入信息";
            btnCopyAll.Location = new Point(524, 204);
            btnCopyAll.Size = new Size(100, 24);
            btnCopyAll.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(txtBase.Text + "\r\nAPI Key: " + txtKey.Text + "\r\n模型：" + txtModels.Text.Replace("\r\n", " / "));
                    lblStatus.Text = "状态：已复制 Base URL / API Key / 模型 ID";
                }
                catch { }
            };
            Controls.Add(btnCopyAll);

            Label l3 = new Label(); l3.Text = "模型 ID（每行一个，可带或不带 marvis/ 前缀，可编辑）"; l3.Location = new Point(16, 232); l3.Size = new Size(600, 20); Controls.Add(l3);
            txtModels = new TextBox(); txtModels.Location = new Point(16, 254); txtModels.Size = new Size(480, 42); txtModels.Multiline = true; txtModels.ScrollBars = ScrollBars.Vertical;
            txtModels.Text = "marvis/Deepseek-V4.1flash-261017\r\nmarvis/DeepSeek-V4.1flash-1017";
            Controls.Add(txtModels);
            btnSaveModels = new Button(); btnSaveModels.Text = "保存模型"; btnSaveModels.Location = new Point(504, 254); btnSaveModels.Size = new Size(120, 26); btnSaveModels.Click += (s, e) => SaveModels(); Controls.Add(btnSaveModels);

            Label lproxy = new Label(); lproxy.Text = "上游代理池（每行一个 HTTP 代理，如 http://127.0.0.1:7890；留空 = 直连；撞风控自动换下一个）"; lproxy.Location = new Point(16, 304); lproxy.Size = new Size(600, 20); Controls.Add(lproxy);
            txtProxy = new TextBox(); txtProxy.Location = new Point(16, 326); txtProxy.Size = new Size(420, 54); txtProxy.Multiline = true; txtProxy.ScrollBars = ScrollBars.Vertical; Controls.Add(txtProxy);
            btnApplyProxy = new Button(); btnApplyProxy.Text = "保存代理"; btnApplyProxy.Location = new Point(440, 326); btnApplyProxy.Size = new Size(80, 25); btnApplyProxy.Click += (s, e) => ApplyProxy(); Controls.Add(btnApplyProxy);
            btnClearProxy = new Button(); btnClearProxy.Text = "直连"; btnClearProxy.Location = new Point(524, 326); btnClearProxy.Size = new Size(100, 25); btnClearProxy.Click += (s, e) => { txtProxy.Text = ""; ApplyProxy(); }; Controls.Add(btnClearProxy);
            chkAutoProxy = new CheckBox(); chkAutoProxy.Text = "自动出口（推荐）"; chkAutoProxy.Location = new Point(440, 356); chkAutoProxy.Size = new Size(184, 22); chkAutoProxy.CheckedChanged += (s, e) => { if (suppressAutoProxy) return; autoProxy = chkAutoProxy.Checked; try { SaveConfigPartial(new Dictionary<string, object> { { "autoProxy", autoProxy } }); } catch { } RestartServer(); UpdateStatus(); }; Controls.Add(chkAutoProxy);

            btnStart = new Button(); btnStart.Text = "启动服务"; btnStart.Location = new Point(16, 400); btnStart.Size = new Size(100, 30); btnStart.Click += (s, e) => { StartServer(); UpdateStatus(); }; Controls.Add(btnStart);
            btnStop = new Button(); btnStop.Text = "停止服务"; btnStop.Location = new Point(124, 400); btnStop.Size = new Size(100, 30); btnStop.Click += (s, e) => { StopServer(); UpdateStatus(); }; Controls.Add(btnStop);
            btnRefresh = new Button(); btnRefresh.Text = "刷新状态"; btnRefresh.Location = new Point(232, 400); btnRefresh.Size = new Size(100, 30); btnRefresh.Click += (s, e) => { LoadConfig(); UpdateStatus(); }; Controls.Add(btnRefresh);
            btnOpenLog = new Button(); btnOpenLog.Text = "打开日志"; btnOpenLog.Location = new Point(340, 400); btnOpenLog.Size = new Size(100, 30); btnOpenLog.Click += (s, e) => { try { Directory.CreateDirectory(DataDir); Process.Start("notepad.exe", "\"" + LogFile + "\""); } catch { } }; Controls.Add(btnOpenLog);
            btnOpenData = new Button(); btnOpenData.Text = "数据目录"; btnOpenData.Location = new Point(448, 400); btnOpenData.Size = new Size(100, 30); btnOpenData.Click += (s, e) => { try { Directory.CreateDirectory(DataDir); Process.Start("explorer.exe", DataDir); } catch { } }; Controls.Add(btnOpenData);

            Label l5 = new Label(); l5.Text = "账号登录（QQ / 微信，点按钮会弹出专用浏览器窗口，扫码授权完成后自动登录并关闭窗口）"; l5.Location = new Point(16, 442); l5.Size = new Size(608, 20); Controls.Add(l5);
            btnQq = new Button(); btnQq.Text = "QQ 登录"; btnQq.Location = new Point(16, 466); btnQq.Size = new Size(100, 30); btnQq.Click += (s, e) => BeginLogin("QC"); Controls.Add(btnQq);
            btnWx = new Button(); btnWx.Text = "微信登录"; btnWx.Location = new Point(124, 466); btnWx.Size = new Size(100, 30); btnWx.Click += (s, e) => BeginLogin("WX"); Controls.Add(btnWx);
            btnCancelLogin = new Button(); btnCancelLogin.Text = "取消登录"; btnCancelLogin.Location = new Point(232, 466); btnCancelLogin.Size = new Size(100, 30); btnCancelLogin.Click += (s, e) => CancelLogin(); Controls.Add(btnCancelLogin);
            lblLogin = new Label(); lblLogin.Location = new Point(340, 470); lblLogin.Size = new Size(284, 30); lblLogin.ForeColor = Color.DimGray; lblLogin.Text = ""; Controls.Add(lblLogin);

            Label l6 = new Label(); l6.Text = "已登录账号（多个账号自动轮换；某个账号异常会自动切换到下一个）"; l6.Location = new Point(16, 508); l6.Size = new Size(608, 20); Controls.Add(l6);
            lstAccounts = new ListBox(); lstAccounts.Location = new Point(16, 530); lstAccounts.Size = new Size(500, 120); lstAccounts.SelectionMode = SelectionMode.One; lstAccounts.HorizontalScrollbar = true; Controls.Add(lstAccounts);
            btnRemoveAccount = new Button(); btnRemoveAccount.Text = "移除选中账号"; btnRemoveAccount.Location = new Point(524, 530); btnRemoveAccount.Size = new Size(100, 30); btnRemoveAccount.Click += (s, e) => RemoveSelectedAccount(); Controls.Add(btnRemoveAccount);
            lblAccountInfo = new Label(); lblAccountInfo.Location = new Point(524, 566); lblAccountInfo.Size = new Size(100, 84); lblAccountInfo.ForeColor = Color.DimGray; lblAccountInfo.Text = "账号 0 个"; Controls.Add(lblAccountInfo);

            Label l4 = new Label(); l4.Text = "日志"; l4.Location = new Point(16, 658); l4.Size = new Size(100, 20); Controls.Add(l4);
            btnClearLog = new Button(); btnClearLog.Text = "清除日志"; btnClearLog.Location = new Point(524, 654); btnClearLog.Size = new Size(100, 24); btnClearLog.Click += (s, e) => ClearLog(); Controls.Add(btnClearLog);
            txtLog = new TextBox(); txtLog.Location = new Point(16, 680); txtLog.Size = new Size(608, 150); txtLog.Multiline = true; txtLog.ReadOnly = true; txtLog.ScrollBars = ScrollBars.Vertical; txtLog.Font = new Font("Consolas", 8.5F); Controls.Add(txtLog);

            LoadConfig();

            tray = new NotifyIcon();
            try { tray.Icon = Icon != null ? Icon : SystemIcons.Application; } catch { tray.Icon = SystemIcons.Application; }
            tray.Text = "Marvis Proxy " + AppVersion;
            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("显示窗口", null, (s, e) => { ShowInTaskbar = true; Show(); WindowState = FormWindowState.Normal; Activate(); });
            trayMenu.Items.Add("退出", null, (s, e) => { exiting = true; Close(); });
            tray.ContextMenuStrip = trayMenu;
            tray.DoubleClick += (s, e) => { ShowInTaskbar = true; Show(); WindowState = FormWindowState.Normal; Activate(); };
            tray.Visible = true;
            Shown += (s, e) => { if (startHidden) { ShowInTaskbar = false; Hide(); } };

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1500;
            timer.Tick += (s, e) => { UpdateStatus(); RefreshLog(); PollLoginStatus(); };
            timer.Start();

            FormClosing += (s, e) =>
            {
                if (!exiting && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    ShowInTaskbar = false;
                    Hide();
                    try { tray.ShowBalloonTip(1500, "Marvis Proxy", "已最小化到托盘，服务继续运行；双击托盘图标恢复窗口。", ToolTipIcon.Info); } catch { }
                    return;
                }
                StopServer();
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            };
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
            try { Directory.CreateDirectory(DataDir); File.WriteAllText(AdminTokenFile, tok, new UTF8Encoding(false)); } catch { }
            return tok;
        }

        void LoadConfig()
        {
            apiKey = ""; host = "127.0.0.1"; port = 3426;
            publicBaseUrl = "";
            proxies = new List<string>();
            models = new List<string>();
            try
            {
                if (File.Exists(ConfigFile))
                {
                    string raw = File.ReadAllText(ConfigFile, Encoding.UTF8);
                    Dictionary<string, object> d = json.Deserialize<Dictionary<string, object>>(raw);
                    if (d != null)
                    {
                        if (d.ContainsKey("apiKey") && d["apiKey"] != null) apiKey = Convert.ToString(d["apiKey"]);
                        if (d.ContainsKey("port") && d["port"] != null)
                        {
                            int p;
                            if (int.TryParse(Convert.ToString(d["port"]), out p) && p > 0 && p < 65536) port = p;
                        }
                        if (d.ContainsKey("host") && d["host"] != null) host = Convert.ToString(d["host"]);
                        if (d.ContainsKey("publicBaseUrl") && d["publicBaseUrl"] != null) publicBaseUrl = Convert.ToString(d["publicBaseUrl"]);
                        if (d.ContainsKey("proxies") && d["proxies"] != null)
                        {
                            System.Collections.IEnumerable parr = d["proxies"] as System.Collections.IEnumerable;
                            if (parr != null)
                            {
                                foreach (object o in parr)
                                {
                                    string pv = Convert.ToString(o);
                                    if (!string.IsNullOrEmpty(pv)) proxies.Add(pv.Trim());
                                }
                            }
                        }
                        if (proxies.Count == 0 && d.ContainsKey("proxy") && d["proxy"] != null)
                        {
                            string pv = Convert.ToString(d["proxy"]);
                            if (!string.IsNullOrEmpty(pv)) proxies.Add(pv.Trim());
                        }
                        if (d.ContainsKey("autoProxy") && d["autoProxy"] != null)
                        {
                            try { autoProxy = Convert.ToBoolean(d["autoProxy"]); } catch { }
                        }
                        if (d.ContainsKey("models") && d["models"] != null)
                        {
                            System.Collections.IEnumerable arr = d["models"] as System.Collections.IEnumerable;
                            if (arr != null)
                            {
                                foreach (object o in arr)
                                {
                                    string m = Convert.ToString(o);
                                    if (!string.IsNullOrEmpty(m)) models.Add(m.Trim());
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            if (models.Count == 0)
            {
                models.Add("marvis/Deepseek-V4.1flash-261017");
                models.Add("marvis/DeepSeek-V4.1flash-1017");
            }
            txtKey.Text = apiKey;
            if (txtPort != null) txtPort.Text = Convert.ToString(port);
            if (txtProxy != null) txtProxy.Text = string.Join("\r\n", proxies.ToArray());
            if (txtModels != null) txtModels.Text = string.Join("\r\n", models.ToArray());
            EnsureAutoStartPath();
            if (chkAutoStart != null) { suppressAutoStart = true; chkAutoStart.Checked = AutoStartEnabled(); suppressAutoStart = false; }
            if (chkAutoProxy != null) { suppressAutoProxy = true; chkAutoProxy.Checked = autoProxy; suppressAutoProxy = false; }
            UpdateBaseUrl();
        }

        void UpdateBaseUrl()
        {
            bool lan = LanEnabled;
            List<LanCandidate> cands = GetLanCandidates();
            // 同一网络内的设备通常接在无线网卡/热点侧，优先用无线地址；没开无线时才退到有线地址
            string h = (lan && cands.Count > 0) ? cands[0].Ip : "127.0.0.1";
            string auto = "http://" + h + ":" + port + "/v1";
            if (txtBase != null && !txtBase.Focused) txtBase.Text = string.IsNullOrEmpty(publicBaseUrl) ? auto : publicBaseUrl;
            if (btnLan != null)
            {
                btnLan.Text = lan ? "局域网访问：已开启（同一网络内的设备可连）" : "局域网访问：已关闭（仅本机可连）";
                btnLan.BackColor = lan ? Color.FromArgb(225, 245, 225) : SystemColors.Control;
            }
            if (lblLanInfo != null)
            {
                if (!lan)
                {
                    lblLanInfo.Text = "监听 127.0.0.1:" + port + " · 仅本机可连";
                    lblLanInfo.ForeColor = Color.DimGray;
                }
                else if (cands.Count == 0)
                {
                    lblLanInfo.Text = "监听 0.0.0.0:" + port + " · 未检测到局域网 IP（同一网络内暂无可用地址）";
                    lblLanInfo.ForeColor = Color.Firebrick;
                }
                else
                {
                    lblLanInfo.Text = "监听 0.0.0.0:" + port + " · 本机地址 " + cands[0].Ip + "（" + cands[0].Alias + "）";
                    lblLanInfo.ForeColor = Color.FromArgb(0, 128, 0);
                }
                if (lanTip == null) lanTip = new ToolTip();
                string tip = "同一网络内的设备才能直接访问；跨网络请在 Base URL 里填隧道 / 域名地址。Windows 当前可用地址：\n";
                for (int i = 0; i < cands.Count && i < 6; i++)
                {
                    tip += "  " + cands[i].Ip + "（" + cands[i].Alias + (cands[i].HasGateway ? "，有网关" : "") + "）\n";
                }
                lanTip.SetToolTip(lblLanInfo, tip);
            }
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
                // 原子写：先写临时文件再替换，避免服务端读到半截 JSON 后把 host 改回默认值
                string tmpFile = ConfigFile + ".tmp";
                File.WriteAllText(tmpFile, json.Serialize(d), new UTF8Encoding(false));
                if (File.Exists(ConfigFile)) File.Replace(tmpFile, ConfigFile, null);
                else File.Move(tmpFile, ConfigFile);
                host = newHost;
                UpdateBaseUrl();
            }
            catch (Exception ex) { lblStatus.Text = "保存配置失败：" + ex.Message; }
        }

        void SaveConfigPartial(Dictionary<string, object> patch)
        {
            Directory.CreateDirectory(DataDir);
            Dictionary<string, object> d = null;
            if (File.Exists(ConfigFile))
            {
                try { d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(ConfigFile, Encoding.UTF8)); } catch { d = null; }
            }
            if (d == null) d = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> kv in patch) d[kv.Key] = kv.Value;
            if (!d.ContainsKey("apiKey")) d["apiKey"] = apiKey;
            if (!d.ContainsKey("port")) d["port"] = port;
            if (!d.ContainsKey("host")) d["host"] = host;
            if (!d.ContainsKey("publicBaseUrl")) d["publicBaseUrl"] = publicBaseUrl;
            if (!d.ContainsKey("models")) d["models"] = models;
            if (!d.ContainsKey("proxies")) d["proxies"] = proxies.ToArray();
            if (!d.ContainsKey("autoProxy")) d["autoProxy"] = autoProxy;
            if (d.ContainsKey("proxy")) d.Remove("proxy");
            string tmpFile = ConfigFile + ".tmp";
            File.WriteAllText(tmpFile, json.Serialize(d), new UTF8Encoding(false));
            if (File.Exists(ConfigFile)) File.Replace(tmpFile, ConfigFile, null);
            else File.Move(tmpFile, ConfigFile);
        }

        void RestartServer()
        {
            StopServer();
            Thread.Sleep(300);
            StartServer();
            UpdateStatus();
        }

        void ApplyProxy()
        {
            List<string> list = new List<string>();
            foreach (string raw in txtProxy.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string v = raw.Trim();
                if (v.Length == 0) continue;
                if (!Regex.IsMatch(v, @"^http://", RegexOptions.IgnoreCase))
                {
                    MessageBox.Show("代理地址要以 http:// 开头，例如 http://127.0.0.1:7890（https / socks5 代理暂不支持）。", "上游代理池", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtProxy.Text = string.Join("\r\n", proxies.ToArray());
                    return;
                }
                list.Add(v);
            }
            proxies = list;
            try { SaveConfigPartial(new Dictionary<string, object> { { "proxies", proxies.ToArray() } }); }
            catch (Exception ex) { lblStatus.Text = "状态：保存代理失败 " + ex.Message; return; }
            RestartServer();
            UpdateStatus();
            lblStatus.Text = proxies.Count > 0 ? "状态：上游代理池已保存并重启服务（" + proxies.Count + " 个，风控时自动切换）" : "状态：已切换为直连并重启服务";
        }

        void ApplyPort()
        {
            int p;
            if (!int.TryParse(txtPort.Text.Trim(), out p) || p < 1 || p > 65535)
            {
                MessageBox.Show("端口要在 1-65535 之间。", "端口", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtPort.Text = Convert.ToString(port);
                return;
            }
            if (p == port) { lblStatus.Text = "状态：端口未变化"; return; }
            port = p;
            try { SaveConfigPartial(new Dictionary<string, object> { { "port", port } }); }
            catch (Exception ex) { lblStatus.Text = "状态：保存端口失败 " + ex.Message; return; }
            RestartServer();
            UpdateBaseUrl();
            lblStatus.Text = "状态：端口已改为 " + port + "，Base URL 已更新";
        }

        string BuildAutoBaseUrl()
        {
            List<LanCandidate> cands = GetLanCandidates();
            string h = (LanEnabled && cands.Count > 0) ? cands[0].Ip : "127.0.0.1";
            return "http://" + h + ":" + port + "/v1";
        }

        // Base URL 输入框离焦时保存：填的是自动地址就视为“自动”，否则记为自定义地址
        void ApplyBaseUrl()
        {
            if (txtBase == null) return;
            string v = txtBase.Text.Trim();
            if (v.Length == 0 || string.Equals(v, BuildAutoBaseUrl(), StringComparison.OrdinalIgnoreCase))
            {
                if (publicBaseUrl.Length != 0)
                {
                    publicBaseUrl = "";
                    try { SaveConfigPartial(new Dictionary<string, object> { { "publicBaseUrl", "" } }); } catch { }
                }
                UpdateBaseUrl();
                return;
            }
            if (!Regex.IsMatch(v, @"^https?://", RegexOptions.IgnoreCase))
            {
                MessageBox.Show("Base URL 要以 http:// 或 https:// 开头。", "Base URL", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UpdateBaseUrl();
                return;
            }
            publicBaseUrl = v;
            try { SaveConfigPartial(new Dictionary<string, object> { { "publicBaseUrl", v } }); }
            catch (Exception ex) { lblStatus.Text = "状态：保存 Base URL 失败 " + ex.Message; return; }
            UpdateBaseUrl();
            lblStatus.Text = "状态：Base URL 已保存，客户端用这个地址";
        }

        void ResetBaseUrl()
        {
            publicBaseUrl = "";
            try { SaveConfigPartial(new Dictionary<string, object> { { "publicBaseUrl", "" } }); } catch { }
            UpdateBaseUrl();
            lblStatus.Text = "状态：Base URL 已恢复自动获取";
        }

        void SaveModels()
        {
            List<string> list = new List<string>();
            string[] lines = txtModels.Text.Replace("\r", "").Split('\n');
            foreach (string s0 in lines)
            {
                string s = s0.Trim();
                if (s.Length > 0) list.Add(s);
            }
            if (list.Count == 0)
            {
                MessageBox.Show("至少要保留一个模型 ID。", "模型", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            models = list;
            try { SaveConfigPartial(new Dictionary<string, object> { { "models", models } }); }
            catch (Exception ex) { lblStatus.Text = "状态：保存模型失败 " + ex.Message; return; }
            RestartServer();
            lblStatus.Text = "状态：模型列表已保存，服务已重启";
        }

        void RegenKey()
        {
            if (MessageBox.Show("重新生成后旧 API Key 立刻失效，客户端里填的也要一起改。继续？", "重新生成 API Key", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            byte[] buf = new byte[20];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) { rng.GetBytes(buf); }
            StringBuilder sb = new StringBuilder();
            sb.Append("sk-marvis-");
            for (int i = 0; i < buf.Length; i++) sb.Append(buf[i].ToString("x2"));
            apiKey = sb.ToString();
            txtKey.Text = apiKey;
            try { SaveConfigPartial(new Dictionary<string, object> { { "apiKey", apiKey } }); }
            catch (Exception ex) { lblStatus.Text = "状态：保存密钥失败 " + ex.Message; return; }
            try { Clipboard.SetText(apiKey); } catch { }
            RestartServer();
            lblStatus.Text = "状态：API Key 已重新生成（已复制到剪贴板）";
        }

        // 程序被移动或重装后，注册表里的自启路径会失效：启动时按当前路径纠正一次
        static void EnsureAutoStartPath()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SoftwareMicrosoftWindowsCurrentVersionRun", true))
                {
                    if (k == null) return;
                    string cur = k.GetValue("MarvisProxy") as string;
                    if (cur == null) return;
                    string want = "\"" + Application.ExecutablePath + "\" --tray";
                    if (cur != want) k.SetValue("MarvisProxy", want);
                }
            }
            catch { }
        }

        static bool AutoStartEnabled()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (k == null) return false;
                    return k.GetValue("MarvisProxy") != null;
                }
            }
            catch { return false; }
        }

        void SetAutoStart(bool on)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) { lblStatus.Text = "状态：写入开机自启失败（注册表不可写）"; return; }
                    if (on) k.SetValue("MarvisProxy", "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue("MarvisProxy", false);
                }
                try { SaveConfigPartial(new Dictionary<string, object> { { "autoStart", on } }); } catch { }
                lblStatus.Text = on ? "状态：已开启开机自启（开机自动运行到托盘）" : "状态：已关闭开机自启";
            }
            catch (Exception ex) { lblStatus.Text = "状态：开机自启设置失败 " + ex.Message; }
        }

        bool LanEnabled
        {
            get { return host == "0.0.0.0" || host == "::" || host == "*"; }
        }

        class LanCandidate
        {
            public string Ip;
            public string Alias;
            public bool Wireless;
            public bool HasGateway;
        }

        static List<LanCandidate> GetLanCandidates()
        {
            List<LanCandidate> list = new List<LanCandidate>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    bool hasGateway = false;
                    try
                    {
                        foreach (GatewayIPAddressInformation gw in ni.GetIPProperties().GatewayAddresses)
                        {
                            if (gw.Address != null && !gw.Address.ToString().StartsWith("0.")) { hasGateway = true; break; }
                        }
                    }
                    catch { }
                    // 同一网络内的设备通常接在无线网卡或热点侧：无线优先，其次是有默认网关的网卡
                    bool wireless = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                        || ni.Name.IndexOf("Wi-Fi", StringComparison.OrdinalIgnoreCase) >= 0
                        || ni.Name.IndexOf("WLAN", StringComparison.OrdinalIgnoreCase) >= 0;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip == "127.0.0.1" || ip.StartsWith("169.254.")) continue;
                        LanCandidate c = new LanCandidate();
                        c.Ip = ip;
                        c.Alias = ni.Name;
                        c.Wireless = wireless;
                        c.HasGateway = hasGateway;
                        list.Add(c);
                    }
                }
            }
            catch { }
            list.Sort(delegate(LanCandidate a, LanCandidate b)
            {
                int ka = (a.Wireless ? 0 : 4) + (a.HasGateway ? 0 : 2);
                int kb = (b.Wireless ? 0 : 4) + (b.HasGateway ? 0 : 2);
                return ka.CompareTo(kb);
            });
            return list;
        }

        static string GetLanIp()
        {
            List<LanCandidate> list = GetLanCandidates();
            return list.Count == 0 ? "127.0.0.1" : list[0].Ip;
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
            lock (logLock) { try { File.AppendAllText(LogFile, line + Environment.NewLine, new UTF8Encoding(false)); } catch { } }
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
                string srvArgs = "\"" + ServerJs + "\"";
                bool autoOn = chkAutoProxy == null || chkAutoProxy.Checked;
                if (proxies.Count > 0 || autoOn) srvArgs = "--use-env-proxy " + srvArgs;
                ProcessStartInfo psi = new ProcessStartInfo(NodeExe, srvArgs);
                psi.WorkingDirectory = ExeDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.EnvironmentVariables["MARVIS_ADMIN_TOKEN"] = adminToken;
                psi.EnvironmentVariables["MARVIS_PROXY_DATA"] = DataDir;
                psi.EnvironmentVariables["MARVIS_PARENT_PID"] = Process.GetCurrentProcess().Id.ToString();
                // 监听地址与密钥以窗口内状态为准，不依赖服务端读文件的时序
                psi.EnvironmentVariables["MARVIS_PROXY_HOST"] = host;
                psi.EnvironmentVariables["MARVIS_PROXY_API_KEY"] = apiKey;
                if (proxies.Count > 0 || autoOn)
                {
                    // 指向服务端自带的本地 CONNECT 切换器（它按代理池轮换出口，撞风控时自动换下一个）
                    int swPort = port < 65535 ? port + 1 : port - 1;
                    string local = "http://127.0.0.1:" + swPort;
                    psi.EnvironmentVariables["HTTPS_PROXY"] = local;
                    psi.EnvironmentVariables["HTTP_PROXY"] = local;
                    psi.EnvironmentVariables["NO_PROXY"] = "127.0.0.1,localhost,::1";
                }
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
            KillMihomo();
        }

        void KillMihomo()
        {
            try
            {
                using (System.Management.ManagementObjectSearcher searcher = new System.Management.ManagementObjectSearcher("SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name = 'mihomo.exe'"))
                {
                    foreach (System.Management.ManagementObject mo in searcher.Get())
                    {
                        string exe = Convert.ToString(mo["ExecutablePath"]);
                        if (exe == null) continue;
                        if (exe.StartsWith(ExeDir, StringComparison.OrdinalIgnoreCase))
                        {
                            try { Process.GetProcessById(Convert.ToInt32(mo["ProcessId"])).Kill(); } catch { }
                        }
                    }
                }
            }
            catch { }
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
                if (d == null || !d.ContainsKey("accounts"))
                {
                    RenderAccounts(new List<string>(), new List<string>(), 0);
                    return;
                }
                // 注意：JavaScriptSerializer 把数组反序列化成 ArrayList，不是 object[]，必须按 IEnumerable 遍历。
                System.Collections.IEnumerable arr = d["accounts"] as System.Collections.IEnumerable;
                List<string> lines = new List<string>();
                List<string> keys = new List<string>();
                int readyCount = 0;
                if (arr != null)
                {
                    foreach (object o in arr)
                    {
                        try
                        {
                            Dictionary<string, object> a = o as Dictionary<string, object>;
                            if (a == null) continue;
                            string key = a.ContainsKey("key") ? Convert.ToString(a["key"]) : "";
                            string label = a.ContainsKey("label") ? Convert.ToString(a["label"]) : "账号";
                            string ltype = a.ContainsKey("loginType") ? Convert.ToString(a["loginType"]) : "1";
                            string typeName = ltype == "2" ? "微信" : (ltype == "1" ? "QQ" : "登录");
                            long exp = a.ContainsKey("expires") ? Convert.ToInt64(a["expires"]) : 0;
                            long cd = a.ContainsKey("cooldownMs") ? Convert.ToInt64(a["cooldownMs"]) : 0;
                            string lastError = a.ContainsKey("lastError") ? Convert.ToString(a["lastError"]) : "";
                            string when = exp > 0 ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(exp).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "未知";
                            string state = cd > 0 ? ("冷却 " + Math.Ceiling(cd / 1000.0) + " 秒") : "可用";
                            if (cd <= 0) readyCount++;
                            lines.Add(label + "  ｜" + typeName + "｜" + state + "｜令牌至 " + when + "（自动续期）" + (String.IsNullOrEmpty(lastError) ? "" : "｜" + lastError));
                            keys.Add(key);
                        }
                        catch { }
                    }
                }
                RenderAccounts(lines, keys, readyCount);
            }
            catch { }
        }

        void RenderAccounts(List<string> lines, List<string> keys, int readyCount)
        {
            string joined = String.Join("\n", lines.ToArray());
            if (joined != lastAccountsText) // 内容变化才重建，避免选中项闪掉
            {
                int sel = lstAccounts.SelectedIndex;
                lastAccountsText = joined;
                accountKeys.Clear();
                accountKeys.AddRange(keys);
                lstAccounts.BeginUpdate();
                lstAccounts.Items.Clear();
                foreach (string s in lines) lstAccounts.Items.Add(s);
                lstAccounts.EndUpdate();
                if (sel >= 0 && sel < lstAccounts.Items.Count) lstAccounts.SelectedIndex = sel;
            }
            int total = keys.Count;
            lblAccountInfo.Text = total == 0
                ? "账号 0 个"
                : ("账号 " + total + " 个\r\n可用 " + readyCount + " 个\r\n自动轮换：开\r\n自动续期：开");
        }

        void RemoveSelectedAccount()
        {
            int i = lstAccounts.SelectedIndex;
            if (i < 0 || i >= accountKeys.Count) { lblAccountInfo.Text = "先选中一个账号"; return; }
            string key = accountKeys[i];
            string shown = Convert.ToString(lstAccounts.Items[i]);
            if (MessageBox.Show("确定移除这个账号？\r\n" + shown + "\r\n\r\n只删除本机保存的登录态，不影响腾讯账号本身。", "Marvis Proxy", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Http("POST", "http://127.0.0.1:" + port + "/admin/accounts/remove", "{\"key\":" + json.Serialize(key) + "}", true, 3000);
            lastAccountsText = "";
            LoadAccounts();
        }

        void UpdateStatus()
        {
            bool alive = PortOpen(port);
            if (alive)
            {
                int modelCount = 0;
                foreach (string ln in txtModels.Text.Replace("\r\n", "\n").Split('\n')) if (ln.Trim().Length > 0) modelCount++;
                lblStatus.Text = "状态：运行中  |  " + txtBase.Text + "  |  模型 " + modelCount + " 个";
                lblStatus.ForeColor = Color.FromArgb(0, 128, 0);
                if (tickCount % 2 == 0) LoadAccounts();
                if (tickCount % 5 == 0) UpdateBaseUrl();
            }
            else
            {
                lblStatus.Text = "状态：未启动";
                lblStatus.ForeColor = Color.DimGray;
            }
            tickCount++;
            btnStart.Enabled = !alive;
            btnStop.Enabled = alive;
            btnRemoveAccount.Enabled = alive && accountKeys.Count > 0;
        }

        void ClearLog()
        {
            if (MessageBox.Show("确定清空日志？界面和日志文件都会清空。", "清除日志", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try { Directory.CreateDirectory(DataDir); File.WriteAllText(LogFile, "", new UTF8Encoding(false)); } catch { }
            lastLogText = "";
            txtLog.Text = "";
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
                // 服务端写的是 \n，Windows TextBox 需要 \r\n 才会换行
                all = all.Replace("\r\n", "\n").Replace("\n", "\r\n");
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
