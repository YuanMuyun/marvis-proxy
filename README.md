# Marvis Proxy

[![Latest release](https://img.shields.io/github/v/release/YuanMuyun/marvis-proxy?label=release&color=2ea44f)](https://github.com/YuanMuyun/marvis-proxy/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/YuanMuyun/marvis-proxy/total?label=downloads&color=blue)](https://github.com/YuanMuyun/marvis-proxy/releases)
[![Platform](https://img.shields.io/badge/platform-Windows-0078d4)](https://github.com/YuanMuyun/marvis-proxy/releases/latest)
[![Stars](https://img.shields.io/github/stars/YuanMuyun/marvis-proxy?style=flat)](https://github.com/YuanMuyun/marvis-proxy)

> 一行特性：**在自己的电脑上，把腾讯 Marvis 变成任何软件都能连的 OpenAI 兼容 API。**

把腾讯 Marvis（手机/PC 客户端里用的那个模型）变成本机的 **OpenAI 兼容 API**，给任何支持自定义 OpenAI 接口的软件用（Cherry Studio、ChatBox、OpenWebUI、LobeChat、DSH、DSH Go……）。

![Marvis Proxy 界面](docs/screenshot.png)

- 一个 Windows 桌面小窗口：启动/停止服务、显示 Base URL 与 API Key、登录账号、看日志
- 支持 **QQ 登录 / 微信登录**（点按钮弹出专用浏览器窗口，扫码授权完成后自动完成登录并关闭窗口）
- 流式输出（SSE）+ 非流式，自动账号轮换（多账号时某个账号 429/失效自动切下一个），token 过期自动刷新
- **不退软件就不停服**：点 X 是最小化到托盘；彻底退出（右键托盘 → 退出）会连同服务一起停掉，不留后台孤儿进程
- **自动出口**（默认开）：没有手动代理也能用内置 mihomo + 本机 Clash 订阅节点做上游出口，撞风控（429 / 4100404 / 5xx）自动换节点换 IP
- **默认只监听本机 127.0.0.1**；需要给手机等其他设备用时，点窗口里的「局域网访问」开关（同一网络，手机开热点让电脑连上即可）
- 不依赖 magpie、不依赖 Marvis 客户端

## 安装

1. 下载 Releases 里的 `MarvisProxy-Setup-x.y.z.exe` 安装（可选安装目录）
2. 启动 **Marvis Proxy**
3. 点 **QQ 登录** 或 **微信登录**：自动弹出一个专用浏览器窗口 → 在窗口里扫码/授权 → 授权完成后程序自动抓取回调地址、换取登录态、关闭窗口，窗口里显示「登录成功」
4. 窗口顶部会显示 `Base URL`（形如 `http://127.0.0.1:3426/v1`）和 `API Key`，复制给其他软件即可
5. 其他设备（手机、局域网内另一台电脑）要用：点窗口里的 **「局域网访问」** 开关打开，Base URL 会变成 `http://<本机局域网 IP>:3426/v1`，在手机浏览器/客户端里填这个地址和同一个 API Key；Windows 防火墙首次会弹窗，允许即可。手机走流量时：手机开热点 → 电脑连这个热点 → 用窗口里「手机用 <IP>（WLAN）」这个地址（窗口有「复制接入信息」按钮）

## 安卓版（APK）

Releases 里另有安卓安装包 `MarvisProxy-Android-1.5.13.apk`（arm64-v8a，Android 7.0+）：手机本地运行同一套 OpenAI 兼容代理（内置 Node 运行时与 mihomo 内核），无需电脑。

1. 安装 APK（首次需允许「安装未知来源应用」；1.5.13 与 1.5.12 同签名，可覆盖安装 1.5.12）
2. 打开 App，首次启动会释放运行环境并启动本地服务（约 1 分钟）
3. 在 App 内的管理页点「微信登录 / QQ 登录」扫码授权，完成后账号自动加入
4. 管理页会显示 Base URL（`http://127.0.0.1:3426/v1`）和 API Key，填进手机上的客户端即可
5. 想让电脑等其他设备用：管理页勾选 **「允许局域网访问」** 并保存（重启 App 生效），重启 App 后 Base URL 会变成 `http://<手机 IP>:3426/v1`；电脑和手机连同一个 Wi-Fi（或电脑连手机热点），在电脑客户端里填这个地址和同一个 API Key 即可

## 接口

- `GET /v1/models` — 模型列表
- `POST /v1/chat/completions` — OpenAI Chat Completions（支持 `stream: true`）
- `GET /health` — 无鉴权健康检查（返回版本号）

所有 `/v1/*` 端点都带 CORS 头，浏览器里的网页客户端也能直接连。`/admin/*` 管理接口只接受本机回环访问，需要窗口内生成的 `x-admin-token`。

模型 ID（带不带 `marvis/` 前缀都可以，转发时会去掉前缀）：

- `marvis/Deepseek-V4.1flash-261017`
- `marvis/DeepSeek-V4.1flash-1017`

请求头：`Authorization: Bearer <API Key>`（API Key 在窗口里，首次启动自动生成，存在 `%APPDATA%\MarvisProxy\config.json`）

## 安全说明

- **默认监听 `127.0.0.1:3426`**，只有本机能访问；旧版本升级后若 `config.json` 里没有 `host` 字段，会沿用旧行为监听 `0.0.0.0`，在窗口里把「局域网访问」开关关掉即可收回到本机
- `API Key` 是本机访问密钥，不是腾讯账号密码；泄露后可在 `%APPDATA%\MarvisProxy\config.json` 里改 `apiKey` 后重启
- 管理接口 `/admin/*` 仅本机回环可用，并用 `x-admin-token`（`%APPDATA%\MarvisProxy\admin.token`，首次启动自动生成）做恒定时间比较；窗口每次启动读同一个 token，不会出现「GUI 换了 token 与旧服务不匹配」的 403
- 账号凭据存在 `%APPDATA%\MarvisProxy\accounts.json`，不要分享这个文件
- 请求体上限 64 MB，超限返回 413；日志超过 1 MB 自动轮转 `server.log.1`

## 注意事项

- 账号登录态会自动刷新（过期前 5 分钟）；窗口里显示每个账号的过期时间
- 上游会按设备指纹 + 出口 IP 风控（429 / 4100404）。多账号能降低单账号频率；风控时等一段时间或换网络出口
- 本工具不提供任何账号，需自己的 QQ / 微信登录

## 数据目录

`%APPDATA%\MarvisProxy\`

- `config.json` — `apiKey`、`port`、`host`
- `admin.token` — 管理接口令牌（仅本机可访问 `/admin/*`）
- `accounts.json` — 登录账号（含 refresh token）
- `server.log` — 运行日志（>1MB 轮转 `server.log.1`）

## 从源码构建

需要：Windows、.NET Framework 4.x 的 `csc.exe`（系统自带）、`node.exe`（≥ 20，构建脚本从 PATH 找）、[Inno Setup 6](https://jrsoftware.org/isdl.php)（可选，仅打包安装程序用）。

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.1.3
```

`build.ps1` 会编译 `gui\MarvisProxy.cs` → `dist\MarvisProxy.exe`，并（如果装了 Inno Setup）生成 `dist\MarvisProxy-Setup-<version>.exe`。

## 更新日志

### v1.5.11

- 真·直连：Node 的 `--use-env-proxy` 会让 `https.request` 也自动走环境变量代理，所以 1.5.10 的直连其实还是被导去了代理。现在直连请求显式传 `new https.Agent()` 专属 agent，实测单次 1.0~1.1 秒稳定 200
- 修一个偶发崩溃：TLS 握手期间连接被断时，socket 的 error 没人接会变成 uncaughtException 打死服务（`Client network socket disconnected before secure TLS connection was established`）。给直连 socket 挂了 error 监听
- 新增全局 `uncaughtException` / `unhandledRejection` 日志（`[fatal] ...`），以后出问题先看日志

### v1.5.10

- 修慢的真正瓶颈：`rotateDevice` 申请 qimei36 之前走的是代理（2~4.6 秒），把 5 秒窗口耗掉了。现在整个「换 qimei36 → 对话请求」都在直连窗口内完成（实测单次 1.0~1.2 秒、稳定 200）
- 直连域名白名单：`yybadaccess.3g.qq.com`（对话）、`snowflake.qq.com`（qimei）；其它请求（节点探测等）仍走代理
- 去掉每条请求的 `[chat] direct https.request` 噪声日志，保留 `[chat] headers Nms status=... direct=true/false`

### v1.5.9

- 对话上游改为**直连**并打印每次请求的耗时日志（`[chat] headers Nms status=... direct=true/false`），另加全局 uncaughtException / unhandledRejection 日志便于定位偶发崩溃

### v1.5.8

- 修回答慢：对话上游请求改为直连（实测直连 0.8 秒，经 mihomo 海外节点 1.5~4.3 秒）；代理延迟既让回答慢，也容易把刚换的 qimei36 5 秒窗口耗掉变 429。直连失败会自动退回代理重试
- 其它非对话请求（节点探测等）仍按原样走代理

### v1.5.7

- 出口节点改为始终选延迟最低的健康节点（原先是盲轮换，会轮到 3 秒延迟的慢节点；新 qimei36 只有约 5 秒有效期，慢节点会让指纹过期后到达上游 → 429）
- 初始节点也按延迟排序取最快；坏节点被摘掉后切到剩余最快节点

### v1.5.6

- 根治反复 429 风控：实测一个新 qimei36 设备指纹只在生成后约 5 秒的窗口内有效（t+3s 通过、t+8s 再请求即 429），且与出口 IP / 节点无关（直连、五个节点换着来都是同样结果）
- 因此每次上游请求前都现换一台新设备（rotateDevice 生成新 qimei36），并且紧贴 fetch 立刻发出（放在排队回调内部，避免排队把新指纹等凉）
- 撞 429 后不再换出口节点（实测换节点无效，还可能换到坏节点白撞 503），只换新指纹重试；重试间隔 0.9s → 0.15s

- 修上游挂死把整条服务堵死：每次上游请求带 40 秒超时（等响应头 + 读正文都算，流式按块空闲计时），到点自动 abort 换下一个候选，不再出现「请求卡住不动、后面的请求全在排队、界面一直显示冷却」的假死
- 排队改进：排队中的请求如果客户端已断开会被立刻移出队列；排队最多等 150 秒，超时回 503 而不是无限等
- 风控冷却缩短：首次 10 秒、封顶 90 秒（原 15 秒 → 5 分钟），请求路径里最多等 10 秒冷却，再久直接回 429 + Retry-After，不再让请求一等就是几分钟
- 重试次数 3 → 2（失败一次退避 0.9 秒再试），减少在风控期的无谓重试

### v1.5.4

- 节点健康探测：内置 mihomo 启动后与每 60 秒对订阅节点做延迟探测（gstatic generate_204），只把可用节点设为当前出口；返回 5xx/超时的坏节点会被立即摘掉并切到可用节点，不再「盲转」到坏节点上白撞 503
- 429 与 503 分开处理：只有真正的风控（429 / 4100404 / risk_blocked）才换设备（qimei36）并进入风控冷却；5xx/网络超时只换节点换 IP，不消耗风控冷却
- 对话请求全局排队：同一时刻只处理一个对话请求（`MARVIS_MAX_CONCURRENT` 可调），其余按顺序等待；冷却等待改成有效等待（最长等到 5 分钟上限），不再出现两个请求在冷却结束后同时打上游再次撞风控

### v1.5.3

- 换设备（申请新 qimei36）失败更稳：qimei 申请改成 8 秒短超时 + 最多 3 次重试（间隔 0.6s / 1.2s），不再因为代理切换节点那一瞬间连不上而放弃换设备、白等一轮冷却
- 实测：节点切换瞬间偶发 `fetch failed` 导致换设备失败、账号被冷却 15s；加短超时重试后即可恢复换设备并正常出结果

### v1.5.2

- 撞 4100404 风控时自动「换一台设备」：向上游 qimei 服务申请新的 qimei36（随机本地管理 MAC），用本地签名现签 uskey 后重试；换过的设备记录在数据目录的 `device-override.json`，重启后仍然有效
- 解决：本机设备指纹（qimei36）被上游拉黑后，所有账号一起 403「请求被风控拦截（4100404）」，换出口 IP / 换账号都无效的问题
- 换机失败（如网络不通）时自动回退到原有冷却逻辑，不影响正常请求

### v1.5.1

- 服务端增加父进程看门狗：GUI 退出（哪怕被任务管理器强杀）后 3 秒内自动关闭服务与 mihomo，不再出现「退出软件后模型还能用」
- GUI 退出时同步结束自己目录下的 mihomo 进程
- 说明：点窗口右上角 X 是「最小化到托盘」（服务继续跑），彻底退出请右键托盘图标 → 退出

### v1.5.0

- 新增「自动出口（推荐）」开关（默认开）：代理池留空时，自动探测本机已运行的 HTTP 代理（7890/7891/7897/10809 等常见端口，CONNECT 实测可用才采用）
- 探不到本机代理时，自动用内置 mihomo 内核 + 本机 Clash 订阅/配置文件（FlClash、Clash Verge、~/.config/clash 等目录，或 config.json 的 clashProfile）拉起本地出口，节点全部进池
- 撞风控（429 / 4100404 / 5xx / 网络错误）时自动通过 mihomo API 切换下一个节点换出口 IP
- 内置 mihomo 内核与 geoip/geosite 数据（vendor\mihomo），安装后即可用，无需另装代理软件

### v1.4.3

- 「上游代理」改为「上游代理池」：一行一个 HTTP 代理，留空 = 直连
- 服务端内置本地 CONNECT 切换器（127.0.0.1:端口+1）：所有上游请求经它转发，按代理池轮换出口
- 检测到 429 / 4100404 风控、上游 5xx 或网络错误时，自动切换到下一个代理重试
- 兼容旧版单个 `proxy` 字段（读取时自动迁移到 `proxies` 数组）

### v1.4.2

- 新增「上游代理」设置：可填 HTTP 代理（如 http://127.0.0.1:7890）让访问腾讯 Marvis 的出口流量走代理换 IP，留空 / 点「直连」恢复直连
- 服务端以 Node 24 的 --use-env-proxy 启动，配合 HTTPS_PROXY / HTTP_PROXY（NO_PROXY 保护本机回环）
- 用于降低「同一出口 IP 多账号被一起风控」的风险

### v1.4.1

- 账号令牌后台自动续期：每 60 秒检查一次，剩余不足 30 分钟就主动刷新；失败后 10 分钟再试。微信 access_token 上游只有 2 小时，但会自动续期，不再需要重新登录
- 界面账号行改为「令牌至 HH:mm（自动续期）」，右侧增加「自动续期：开」
- 状态行模型数量按当前配置动态统计

### v1.4.0

- 整个界面去个人化、做成通用软件：去掉「通用设置」独立分组，把 Base URL 改为可直接编辑（支持隧道 / 域名地址），并加「复制」「自动获取」按钮
- 端口、开机自启移到局域网访问同一行；「重新生成 API Key」放在 API Key 旁
- 局域网文案通用化（不再写死「手机开热点」），跨网络请直接在 Base URL 填隧道地址
- 自启路径自动纠正、autoStart 状态落盘

### v1.3.1

- 修复通用设置保存：端口 / 对外地址 / 模型列表 / API Key 改写后真正写入 config.json（v1.3.0 只改了内存）

### v1.3.0

- 通用设置区：端口可改、对外地址可自定义（隧道/域名/反代）、模型列表可编辑、API Key 可重新生成、开机自启开关
- 关窗改为最小化到托盘，服务继续运行；托盘菜单「显示窗口 / 退出」
- 配置新增 publicBaseUrl / models / autoStart 字段，服务端 /v1/models 从配置读取

### v1.2.9

- 日志框换行修复：服务端写 \n，Windows 文本框需要 \r\n，之前日志挤成一整段

### v1.2.8

- Base URL 标签改为「ds-go软件专用」
- 局域网按钮文案明确「需手机开热点，让电脑连接」与「Base URL已更新，输入ds-go中可用」
- 新增「清除日志」按钮（清空界面与日志文件）

### v1.2.7

- 真正根因修复：GUI 写的 config.json 带 UTF-8 BOM，服务端 JSON.parse 每次启动都失败，回退默认逻辑把 host 改回 0.0.0.0（表现为「局域网关掉又自动打开」）。服务端读取时去 BOM，GUI 写配置/令牌/日志一律不带 BOM

### v1.2.6

- 局域网地址改为优先显示无线网卡（手机热点/同一 WiFi 场景），同时连着宽带和热点时不会再把有线地址当作手机可用地址
- 鼠标停在监听状态行上可看到本机所有可用地址，方便多网卡时手动挑

### v1.2.5

- 修复：局域网开关关掉后会自动变回开启（服务端启动时若正好读到正在写入的 config.json，会按「旧配置无 host」逻辑把 host 写回 0.0.0.0）——服务端读取失败时不再覆盖配置文件，改为使用内存值继续运行
- 配置读写改为原子写（临时文件 + 原子替换），GUI 与 server 都不会再读到半截 JSON
- GUI 启动服务时把当前监听地址与 API Key 通过环境变量传给服务端，界面显示与实际监听永远一致

### v1.2.4

- 修复：局域网开关的勾选状态点不掉（CheckBox 状态与配置不同步，点一次只是重启服务）——改为明确的「局域网访问：已开启/已关闭」按钮，状态直接由配置驱动，点击必然切换
- 局域网状态行的地址选择更可靠（优先默认网关网卡），并会在 IP 变化时自动刷新

### v1.2.3

- 局域网：开关下方新增实时状态行，明确显示「监听 127.0.0.1 / 0.0.0.0」与当前局域网 IP，一眼确认手机该填哪个地址
- 选网卡逻辑：优先选有默认网关的网卡（不再被虚拟网卡/链路本地地址抢走），IP 变化时界面自动跟着更新
- 新增「复制接入信息」：一次复制 Base URL + API Key + 模型 ID，直接粘给手机端

### v1.2.2

- 修复：登录成功后「已登录账号」列表始终空白（JavaScriptSerializer 把数组反序列化成 ArrayList，旧代码强转 object[] 抛异常被静默吞掉）
- 多账号：账号列表改为可选中列表，显示登录方式、可用/冷却状态、有效期与异常原因；新增「移除选中账号」（只删本机登录态）
- 自动切换：某账号登录态失效或额度用尽时暂停该账号（60/120 秒）并立即换下一个账号；全部账号冷却时先等最短冷却（≤20 秒）自动重试，而不是立刻报 429
- /admin/status 的账号条目新增 status（ready/cooling）与 lastError

### v1.2.1

- 图标：程序与安装包改用 Marvis 官方图标（gui\\marvis.ico），窗口、任务栏、桌面快捷方式统一


### v1.2.0

- 防封号：上游请求统一节流（相邻请求至少间隔 1.1–1.5 秒随机抖动），避免多路并发把账号打成高频
- 防封号：命中 429/4100404 风控后，该账号进入指数退避冷却（15s 起，每次翻倍，最长 5 分钟），冷却期间优先用其它账号；全部账号冷却时返回 429 并带 retry-after
- 修复：风控重试改用更稳的退避（1200ms、3500ms），每次重新现签 uskey 并换新 nonce
- 管理接口 /admin/status 与 /admin/accounts 返回每个账号的 cooldownMs

### v1.1.4

- 重写登录方式：`/admin/login/start` 由服务端自动拉起专用 Edge/Chrome 窗口（独立临时 profile + 随机 CDP 端口），轮询 `/json/list` 抓取回调地址（`marvis_oauth?...code=...`），自动换取登录态并关闭窗口；不再需要复制地址栏、剪贴板监听或粘贴回调地址（旧的 `/admin/login/callback` 端点已移除）
- GUI：移除粘贴框与「完成登录」按钮，新增「取消登录」与登录状态提示；登录期间轮询 `/admin/login/status` 显示等待/成功/失败
- 新增 `/admin/login/status` 与 `/admin/login/cancel` 管理端点

### v1.1.3

- 修复：上游偶发 429 / 4100404 风控时，单账号不再直接把 429 抛给宿主——同一账号内退避重试（800ms、2000ms 各一次），每次重试重新现签 uskey 再发
- 日志里上游状态会带 attempt 序号，便于区分首次失败与重试成功

### v1.1.2

- 修复：剪贴板自动登录只在本次点击「微信登录/QQ 登录」后生效，启动时基线当前剪贴板，登录提交后即失效——不会再重放旧地址导致 `-107 RC_NO_AUTH_ERR` 刷屏
- 登录结束后清空 pending state，重复提交同一回调地址不再触发

### v1.1.1

- 登录体验：授权后浏览器停在 `yybadaccess.3g.qq.com/...code=...` 那个页面（显示 `-109 RC_PARAMS_INVALID` 是正常落地页，不是失败）—— 此时复制地址栏整条地址（Ctrl+C），Marvis Proxy 窗口会**自动检测剪贴板并完成登录**，不用再手动粘贴点按钮
- 自动识别粘贴地址里的 `login_type`（WX/QC），避免登录类型错配

### v1.1.0

- 修复：GUI 与残留旧服务 token 不一致导致 `登录启动失败: forbidden`；窗口启动时会接管/清理旧版 server 进程（不区分路径大小写）
- 安全：默认只监听本机 `127.0.0.1`，新增「允许局域网访问」开关；`/admin/*` 仅本机回环 + 恒定时间 token 校验
- 健壮性：请求体上限、日志轮转、EADDRINUSE 明确提示、SIGINT/SIGTERM 优雅退出、流式错误捕获
- 兼容：`/v1/*` 增加 CORS 支持，浏览器客户端可直接使用
- 数据：`/admin/status` 返回版本与监听信息；`/health` 返回版本号

### v1.0.0

- 首个版本

## 目录结构

```
server\server.mjs            OpenAI 兼容 HTTP 服务（Node，无第三方依赖）
gui\MarvisProxy.cs           Windows 桌面窗口（.NET Framework WinForms）
installer\installer.iss      Inno Setup 安装脚本
runtime\node.exe             随安装包分发的 Node.js
vendor\marvis-plugin\        腾讯 Marvis 协议实现（源自 magpie-marvis-2api，MIT）
```

## 致谢与许可

协议实现来自 `magpie-marvis-2api`（MIT License），见 `vendor/marvis-plugin/LICENSE` 与 `THIRD-PARTY.md`。
本仓库代码同为 MIT，见 [LICENSE](LICENSE)。
