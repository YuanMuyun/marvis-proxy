# Marvis Proxy

把腾讯 Marvis（手机/PC 客户端里用的那个模型）变成本机的 **OpenAI 兼容 API**，给任何支持自定义 OpenAI 接口的软件用（Cherry Studio、ChatBox、OpenWebUI、LobeChat、DSH、DSH Go……）。

- 一个 Windows 桌面小窗口：启动/停止服务、显示 Base URL 与 API Key、登录账号、看日志
- 支持 **QQ 登录 / 微信登录**（浏览器授权后粘贴回调地址）
- 流式输出（SSE）+ 非流式，自动账号轮换，token 过期自动刷新
- 不依赖 magpie、不依赖 Marvis 客户端

## 安装

1. 下载 Releases 里的 `MarvisProxy-Setup-x.y.z.exe` 安装（可选安装目录）
2. 启动 **Marvis Proxy**
3. 点 **QQ 登录** 或 **微信登录**：浏览器打开授权页 → 登录授权 → 浏览器停在 `yybadaccess.3g.qq.com/...marvis_oauth?login_type=...&code=...` 这个地址（页面可能显示无法访问，正常）→ 把地址栏整条复制，粘贴到窗口输入框 → 点「完成登录」
4. 窗口顶部会显示 `Base URL`（形如 `http://192.168.1.5:3426/v1`）和 `API Key`，复制给其他软件即可

## 接口

- `GET /v1/models` — 模型列表
- `POST /v1/chat/completions` — OpenAI Chat Completions（支持 `stream: true`）
- `GET /health` — 无鉴权健康检查

模型 ID（带不带 `marvis/` 前缀都可以，转发时会去掉前缀）：

- `marvis/Deepseek-V4.1flash-261017`
- `marvis/DeepSeek-V4.1flash-1017`

请求头：`Authorization: Bearer <API Key>`（API Key 在窗口里，首次启动自动生成，存在 `%APPDATA%\MarvisProxy\config.json`）

## 注意事项

- 默认监听 `0.0.0.0:3426`，局域网内其他设备（手机等）也能访问；只想本机用可改 `config.json` 的 `port`，或在防火墙阻止
- 账号凭据存在 `%APPDATA%\MarvisProxy\accounts.json`，不要分享这个文件
- token 会过期，窗口里显示每个账号的过期时间；管理员可在数据目录手工编辑 accounts.json
- 上游会按设备指纹 + 出口 IP 风控（429 / 4100404）。多账号能降低单账号频率；风控时等一段时间或换网络出口
- 本工具不提供任何账号，需自己的 QQ / 微信登录

## 数据目录

`%APPDATA%\MarvisProxy\`

- `config.json` — `apiKey`、`port`
- `accounts.json` — 登录账号（含 refresh token）
- `server.log` — 运行日志

## 从源码构建

需要：Windows、.NET Framework 4.x 的 `csc.exe`（系统自带）、`node.exe`（≥ 20，构建脚本从 PATH 找）、[Inno Setup 6](https://jrsoftware.org/isdl.php)（可选，仅打包安装程序用）。

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

`build.ps1` 会编译 `gui\MarvisProxy.cs` → `dist\MarvisProxy.exe`，并（如果装了 Inno Setup）生成 `dist\MarvisProxy-Setup-<version>.exe`。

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

仅供个人学习与自用，请遵守腾讯的服务条款。