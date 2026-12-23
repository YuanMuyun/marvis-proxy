# Marvis Proxy

把腾讯 Marvis（手机/PC 客户端里用的那个模型）变成本机的 **OpenAI 兼容 API**，给任何支持自定义 OpenAI 接口的软件用（Cherry Studio、ChatBox、OpenWebUI、LobeChat、DSH、DSH Go……）。

- 一个 Windows 桌面小窗口：启动/停止服务、显示 Base URL 与 API Key、登录账号、看日志
- 支持 **QQ 登录 / 微信登录**（点按钮弹出专用浏览器窗口，扫码授权完成后自动完成登录并关闭窗口）
- 流式输出（SSE）+ 非流式，自动账号轮换，token 过期自动刷新
- **默认只监听本机 127.0.0.1**；需要给手机等其他设备用时，在窗口里勾选「允许局域网访问」
- 不依赖 magpie、不依赖 Marvis 客户端

## 安装

1. 下载 Releases 里的 `MarvisProxy-Setup-x.y.z.exe` 安装（可选安装目录）
2. 启动 **Marvis Proxy**
3. 点 **QQ 登录** 或 **微信登录**：自动弹出一个专用浏览器窗口 → 在窗口里扫码/授权 → 授权完成后程序自动抓取回调地址、换取登录态、关闭窗口，窗口里显示「登录成功」
4. 窗口顶部会显示 `Base URL`（形如 `http://127.0.0.1:3426/v1`）和 `API Key`，复制给其他软件即可
5. 其他设备（手机、局域网内另一台电脑）要用：先勾选窗口里的 **「允许局域网访问」**，Base URL 会变成 `http://<本机局域网 IP>:3426/v1`，在手机浏览器/客户端里填这个地址和同一个 API Key；Windows 防火墙首次会弹窗，允许即可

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

- **默认监听 `127.0.0.1:3426`**，只有本机能访问；旧版本升级后若 `config.json` 里没有 `host` 字段，会沿用旧行为监听 `0.0.0.0`，在窗口里取消勾选「允许局域网访问」即可收回到本机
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
