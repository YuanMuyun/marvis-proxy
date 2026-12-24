// Marvis Proxy — standalone OpenAI-compatible proxy for Tencent Marvis
// Bundles marvis-plugin (MIT) under vendor/marvis-plugin. Data dir: %APPDATA%\MarvisProxy
import http from "node:http"
import net from "node:net"
import { readFileSync, writeFileSync, existsSync, mkdirSync, renameSync, unlinkSync, appendFileSync, statSync, readdirSync } from "node:fs"
import { randomUUID, createHash, randomBytes, timingSafeEqual } from "node:crypto"
import { join, dirname } from "node:path"
import { fileURLToPath } from "node:url"
import { spawn } from "node:child_process"
import { homedir } from "node:os"
import { loaderHook } from "../vendor/marvis-plugin/src/hooks/loader.mjs"
import { refreshHook } from "../vendor/marvis-plugin/src/hooks/refresh.mjs"
import { authorizeUrl, parseCallback, deviceGuid } from "../vendor/marvis-plugin/src/marvis/login.mjs"
import { newDeviceGuid, stateOfUrl } from "../vendor/marvis-plugin/src/marvis/device.mjs"
import { startBrowserLogin } from "./browser-login.mjs"
import { fetchUserProfile, accountLabel } from "../vendor/marvis-plugin/src/marvis/profile.mjs"
import { rotateDevice } from "../vendor/marvis-plugin/src/marvis/fingerprint.mjs"
import https from "node:https"
import { Readable } from "node:stream"

const VERSION = "1.5.11"
const LOG_MAX_BYTES = 1024 * 1024
const MAX_BODY_BYTES = 64 * 1024 * 1024
const DATA_DIR = process.env.MARVIS_PROXY_DATA
  || (process.platform === "win32" && process.env.APPDATA ? join(process.env.APPDATA, "MarvisProxy") : join(homedir(), ".config", "marvis-proxy"))
const CONFIG_FILE = join(DATA_DIR, "config.json")
const AUTH_FILE = join(DATA_DIR, "accounts.json")
const LOG_FILE = join(DATA_DIR, "server.log")
const ADMIN_FILE = join(DATA_DIR, "admin.token")
const REFRESH_LEAD_MS = 30 * 60_000
const REFRESH_SCAN_MS = 60_000

if (!process.env.MAGPIE_CONFIG) process.env.MAGPIE_CONFIG = DATA_DIR
mkdirSync(DATA_DIR, { recursive: true })

// 默认模型槽位；config.json 里的 models 数组可覆盖（设置页可改）
const DEFAULT_MODELS = ["marvis/Deepseek-V4.1flash-261017", "marvis/DeepSeek-V4.1flash-1017"]
function modelsOf(cfg) {
  const list = cfg && Array.isArray(cfg.models) && cfg.models.length ? cfg.models : DEFAULT_MODELS
  return list.map((id) => ({ id: String(id), object: "model", owned_by: "tencent-marvis" }))
}

function log(...a) {
  const line = "[" + new Date().toISOString() + "] " + a.map((x) => (typeof x === "string" ? x : JSON.stringify(x))).join(" ")
  try {
    if (existsSync(LOG_FILE) && statSync(LOG_FILE).size > LOG_MAX_BYTES) renameSync(LOG_FILE, LOG_FILE + ".1")
  } catch {}
  try { appendFileSync(LOG_FILE, line + "\n") } catch {}
  try { console.log(line) } catch {}
}

process.on("uncaughtException", (e) => { log("[fatal] uncaughtException :: " + String(e && e.stack || e)) })
process.on("unhandledRejection", (e) => { log("[fatal] unhandledRejection :: " + String(e && e.stack || e)) })

let lastGoodApiKey = ""

// 原子写：先写临时文件再改名，避免任何进程读到半截 JSON
function atomicWriteJson(file, obj) {
  const tmp = file + ".tmp-" + process.pid
  try {
    writeFileSync(tmp, JSON.stringify(obj, null, 2))
    renameSync(tmp, file)
  } catch {
    try { unlinkSync(tmp) } catch {}
  }
}
function loadConfig() {
  let cfg = null
  let existed = false
  let broken = false
  if (existsSync(CONFIG_FILE)) {
    existed = true
    // GUI(.NET) 写的 UTF-8 文件可能带 BOM，JSON.parse 会直接抛错——先去掉
    try { cfg = JSON.parse(readFileSync(CONFIG_FILE, "utf8").replace(/^\uFEFF/, "")) } catch { cfg = null; broken = true }
  }
  if (broken) {
    // 配置文件正在被写入或已损坏：绝不覆盖用户的配置，本次用内存值继续运行
    log("[config] 配置读取失败（可能正在写入），本次不覆盖配置文件")
    return {
      apiKey: lastGoodApiKey || process.env.MARVIS_PROXY_API_KEY || "",
      port: Number(process.env.MARVIS_PROXY_PORT) || 3426,
      host: process.env.MARVIS_PROXY_HOST || "0.0.0.0"
    }
  }
  let changed = false
  if (!cfg || typeof cfg !== "object") { cfg = {}; changed = true }
  if (!cfg.apiKey || typeof cfg.apiKey !== "string") {
    cfg.apiKey = "sk-marvis-" + createHash("sha256").update(randomUUID()).digest("hex").slice(0, 40)
    changed = true
  }
  if (!Number.isInteger(cfg.port) || cfg.port < 1 || cfg.port > 65535) { cfg.port = 3426; changed = true }
  if (typeof cfg.host !== "string" || !cfg.host) {
    // 旧版配置没有 host 字段：沿用旧版的 0.0.0.0 监听行为；全新安装默认只监听本机
    cfg.host = existed ? "0.0.0.0" : "127.0.0.1"
    changed = true
  }
  if (!Array.isArray(cfg.models) || !cfg.models.map(String).filter(Boolean).length) {
    cfg.models = DEFAULT_MODELS.slice()
    changed = true
  } else {
    cfg.models = cfg.models.map((m) => String(m).trim()).filter(Boolean)
  }
  if (typeof cfg.publicBaseUrl !== "string") { cfg.publicBaseUrl = ""; changed = true }
  if (typeof cfg.autoStart !== "boolean") { cfg.autoStart = false; changed = true }
  // 上游代理池（多个 HTTP 代理轮换；兼容旧版单个 proxy 字段）
  if (!Array.isArray(cfg.proxies)) {
    cfg.proxies = (typeof cfg.proxy === "string" && cfg.proxy.trim()) ? [cfg.proxy.trim()] : []
    changed = true
  } else {
    const cleaned = cfg.proxies.map((s) => String(s).trim()).filter(Boolean)
    if (cleaned.length !== cfg.proxies.length) { cfg.proxies = cleaned; changed = true }
  }
  if (cfg.proxy !== undefined) { delete cfg.proxy; changed = true }
  if (typeof cfg.autoProxy !== "boolean") { cfg.autoProxy = true; changed = true }
  if (typeof cfg.clashProfile !== "string") { cfg.clashProfile = ""; changed = true }
  if (changed) atomicWriteJson(CONFIG_FILE, cfg)
  if (cfg.apiKey) lastGoodApiKey = cfg.apiKey
  // 环境变量只覆盖本次运行的监听参数，不回写 config.json（测试实例不会污染用户配置）
  if (process.env.MARVIS_PROXY_PORT) cfg.port = Number(process.env.MARVIS_PROXY_PORT)
  if (process.env.MARVIS_PROXY_HOST) cfg.host = process.env.MARVIS_PROXY_HOST
  if (process.env.MARVIS_PROXY_API_KEY) cfg.apiKey = process.env.MARVIS_PROXY_API_KEY
  return cfg
}
// ── 上游代理池：本地 CONNECT 切换器 ───────────────────────────
// Node 的 --use-env-proxy 只在启动时读 env，没法按请求换代理。
// 做法：GUI 启动服务时把 HTTPS_PROXY 指向本机一个固定端口（127.0.0.1:port），
// 这里在该端口起一个会按池轮换出口的 CONNECT 隧道；检测到风控就 rotate() 换下一个。
let proxySwitcher = null

function parseProxyUrl(s) {
  try {
    const u = new URL(s)
    if (u.protocol !== "http:") return null
    const port = Number(u.port) || 80
    const auth = (u.username || u.password)
      ? "Basic " + Buffer.from(decodeURIComponent(u.username) + ":" + decodeURIComponent(u.password)).toString("base64")
      : ""
    return { host: u.hostname, port, auth, raw: s }
  } catch { return null }
}

function splitHostPort(s) {
  const i = s.lastIndexOf(":")
  if (i < 0) return [s, 443]
  return [s.slice(0, i), Number(s.slice(i + 1)) || 443]
}

function startProxySwitcher(port, pool) {
  const targets = pool.map(parseProxyUrl).filter(Boolean)
  if (!targets.length) { log("[proxy] 代理池里没有可用的 http:// 代理，忽略"); return null }
  let idx = 0
  const srv = net.createServer((client) => {
    let buf = Buffer.alloc(0)
    const onData = (chunk) => {
      buf = Buffer.concat([buf, chunk])
      const end = buf.indexOf("\r\n\r\n")
      if (end < 0) { if (buf.length > 32768) client.destroy(); return }
      client.removeListener("data", onData)
      const head = buf.slice(0, end).toString("latin1")
      const rest = buf.slice(end + 4)
      const m = /^CONNECT\s+(\S+)\s+HTTP\/1\.[01]/i.exec(head)
      if (!m) { client.end("HTTP/1.1 405 Method Not Allowed\r\n\r\n"); return }
      const t = targets[idx % targets.length]
      const up = net.connect(t.port, t.host, () => {
        up.write("CONNECT " + m[1] + " HTTP/1.1\r\nHost: " + m[1] + "\r\n" + (t.auth ? "Proxy-Authorization: " + t.auth + "\r\n" : "") + "\r\n")
      })
      let ubuf = Buffer.alloc(0)
      const onUp = (chunk) => {
        ubuf = Buffer.concat([ubuf, chunk])
        const e2 = ubuf.indexOf("\r\n\r\n")
        if (e2 < 0) { if (ubuf.length > 32768) { up.destroy(); client.destroy() }; return }
        up.removeListener("data", onUp)
        const status = ubuf.slice(0, e2).toString("latin1")
        if (!/^HTTP\/1\.[01] 200/.test(status)) {
          log("[proxy] upstream proxy refused CONNECT " + m[1] + " :: " + status.split("\r\n")[0])
          client.end("HTTP/1.1 502 Bad Gateway\r\n\r\n"); up.destroy(); return
        }
        client.write("HTTP/1.1 200 Connection Established\r\n\r\n")
        const tail = ubuf.slice(e2 + 4)
        if (tail.length) client.write(tail)
        if (rest.length) up.write(rest)
        client.pipe(up); up.pipe(client)
      }
      up.on("data", onUp)
      up.on("error", () => { try { client.destroy() } catch {} })
      client.on("error", () => { try { up.destroy() } catch {} })
    }
    client.on("data", onData)
    client.on("error", () => {})
  })
  srv.on("error", (e) => log("[proxy] switcher 监听 127.0.0.1:" + port + " 失败 :: " + String(e && e.message || e)))
  srv.listen(port, "127.0.0.1", () => log("[proxy] switcher 127.0.0.1:" + port + " 代理池 " + targets.length + " 个，当前 #1 " + targets[0].host + ":" + targets[0].port))
  return {
    rotate() {
      idx = (idx + 1) % targets.length
      log("[proxy] 切换出口 -> #" + (idx + 1) + " " + targets[idx].host + ":" + targets[idx].port)
      return targets[idx]
    },
    current() { return targets[idx % targets.length] },
    count() { return targets.length },
    stop() { try { srv.close() } catch {} },
  }
}

// ── 自动出口：没有手填代理时，自动探测本机代理 / 拉起本机 Clash 订阅节点 ──
const __dirname = dirname(fileURLToPath(import.meta.url))
let mihomoProc = null
let mihomoCtl = null
let mihomoStarting = null

function connectTest(host, port, target, timeoutMs = 900) {
  return new Promise((resolve) => {
    let done = false
    const sock = net.connect(port, host)
    const finish = (ok) => { if (done) return; done = true; clearTimeout(timer); try { sock.destroy() } catch {}; resolve(ok) }
    const timer = setTimeout(() => finish(false), timeoutMs)
    sock.on("connect", () => sock.write("CONNECT " + target + " HTTP/1.1\r\nHost: " + target + "\r\n\r\n"))
    sock.on("data", (b) => finish(/^HTTP\/1\.[01] 200/.test(b.toString("latin1"))))
    sock.on("error", () => finish(false))
    sock.on("close", () => finish(false))
  })
}

async function discoverLocalProxies() {
  const ports = [7890, 7891, 7892, 7897, 7899, 10808, 10809, 1080, 2080, 8080]
  const found = []
  for (const p of ports) {
    if (await connectTest("127.0.0.1", p, "yybadaccess.3g.qq.com:443", 700)) found.push("http://127.0.0.1:" + p)
  }
  return found
}

function freePort() {
  return new Promise((resolve) => {
    const s = net.createServer()
    s.on("error", () => resolve(0))
    s.listen(0, "127.0.0.1", () => { const p = s.address().port; s.close(() => resolve(p)) })
  })
}

function findMihomo() {
  const cands = [
    process.env.MARVIS_MIHOMO,
    join(__dirname, "..", "vendor", "mihomo", "mihomo.exe"),
    join(__dirname, "..", "vendor", "mihomo", "mihomo-windows-amd64-compatible.exe"),
  ].filter(Boolean)
  for (const p of cands) { try { if (existsSync(p)) return p } catch {} }
  return null
}

function findClashProfile() {
  const cands = []
  if (cfg.clashProfile) cands.push(cfg.clashProfile)
  if (process.env.MARVIS_CLASH_PROFILE) cands.push(process.env.MARVIS_CLASH_PROFILE)
  const appdata = process.env.APPDATA || ""
  const dirs = [
    join(appdata, "com.follow", "clash", "profiles"),
    join(appdata, "io.github.clash-verge-rev.clash-verge-rev", "profiles"),
    join(appdata, "clash-verge", "profiles"),
    join(homedir(), ".config", "clash", "profiles"),
    join(homedir(), ".config", "mihomo", "profiles"),
  ]
  for (const d of dirs) {
    try {
      for (const f of readdirSync(d)) {
        if (/\.ya?ml$/i.test(f) && !/\.bak/i.test(f)) cands.push(join(d, f))
      }
    } catch {}
  }
  const ranked = []
  for (const p of cands) {
    try {
      const st = statSync(p)
      if (!st.isFile()) continue
      const txt = readFileSync(p, "utf8")
      if (!/^proxies:/m.test(txt)) continue
      ranked.push({ p, mtime: st.mtimeMs })
    } catch {}
  }
  ranked.sort((a, b) => b.mtime - a.mtime)
  return ranked.length ? ranked[0].p : null
}

function buildMihomoConfig(profilePath) {
  let txt = ""
  try { txt = readFileSync(profilePath, "utf8") } catch { return null }
  const lines = txt.split(/\r?\n/)
  const s = lines.findIndex((l) => /^proxies:/.test(l))
  if (s < 0) return null
  let e = lines.findIndex((l, i) => i > s && /^[a-zA-Z][a-zA-Z0-9-]*:/.test(l))
  if (e < 0) e = lines.length
  const block = lines.slice(s, e).join("\n").replace(/\s+$/, "")
  const names = []
  for (const l of lines.slice(s, e)) {
    const m = /^\s+-\s+name:\s*(.+?)\s*$/.exec(l)
    if (m) names.push(m[1].replace(/^['"]|['"]$/g, ""))
  }
  if (!names.length) return null
  return { names, block }
}

function stopMihomo() {
  try { if (mihomoProc && !mihomoProc.killed) mihomoProc.kill() } catch {}
  mihomoProc = null
  try { const pidFile = join(DATA_DIR, "mihomo.pid"); if (existsSync(pidFile)) unlinkSync(pidFile) } catch {}
}

function killStaleMihomo() {
  try {
    const pidFile = join(DATA_DIR, "mihomo.pid")
    if (!existsSync(pidFile)) return
    const pid = Number(readFileSync(pidFile, "utf8").trim())
    if (pid > 0) { try { process.kill(pid); log("[proxy] 结束上次残留的 mihomo pid=" + pid) } catch {} }
    unlinkSync(pidFile)
  } catch {}
}

async function startAutoMihomo() {
  if (mihomoCtl) return mihomoCtl
  if (mihomoStarting) return mihomoStarting
  killStaleMihomo()
  mihomoStarting = (async () => {
    const exe = findMihomo()
    if (!exe) { log("[proxy] 自动出口：未找到 mihomo 内核（vendor/mihomo/mihomo.exe）"); return null }
    const prof = findClashProfile()
    if (!prof) { log("[proxy] 自动出口：未找到可用的 Clash 订阅/配置文件"); return null }
    const built = buildMihomoConfig(prof)
    if (!built) { log("[proxy] 自动出口：" + prof + " 里没有解析到节点"); return null }
    const mixedPort = await freePort()
    const ctrlPort = await freePort()
    if (!mixedPort || !ctrlPort) { log("[proxy] 自动出口：找不到空闲端口"); return null }
    const dir = join(DATA_DIR, "mihomo")
    mkdirSync(dir, { recursive: true })
    const geoDir = dirname(exe)
    for (const gf of ["geoip.metadb", "geosite.dat", "ASN.mmdb", "Country.mmdb"]) {
      try { if (existsSync(join(geoDir, gf))) writeFileSync(join(dir, gf), readFileSync(join(geoDir, gf))) } catch {}
    }
    const cfgText = [
      "mixed-port: " + mixedPort,
      "allow-lan: false",
      "mode: rule",
      "log-level: warning",
      "ipv6: false",
      "external-controller: 127.0.0.1:" + ctrlPort,
      'secret: ""',
      built.block,
      "proxy-groups:",
      "  - name: MARVIS",
      "    type: select",
      "    proxies:",
      ...built.names.map((n) => "      - " + JSON.stringify(n)),
      "rules:",
      "  - MATCH,MARVIS",
      "",
    ].join("\n")
    writeFileSync(join(dir, "config.yaml"), cfgText)
    try {
      mihomoProc = spawn(exe, ["-d", dir, "-f", join(dir, "config.yaml")], { stdio: "ignore", windowsHide: true })
      mihomoProc.on("exit", (code) => { log("[proxy] mihomo 退出 code=" + code); mihomoCtl = null })
      mihomoProc.on("error", (e) => log("[proxy] mihomo 启动失败 :: " + (e && e.message || e)))
      try { writeFileSync(join(DATA_DIR, "mihomo.pid"), String(mihomoProc.pid || "")) } catch {}
    } catch (e) { log("[proxy] mihomo 启动异常 :: " + (e && e.message || e)); return null }
    let ready = false
    for (let i = 0; i < 20 && !ready; i++) {
      await new Promise((r) => setTimeout(r, 400))
      try {
        const r = await fetch("http://127.0.0.1:" + ctrlPort + "/version", { signal: AbortSignal.timeout(1500) })
        ready = r.ok
      } catch {}
    }
    if (!ready) { log("[proxy] mihomo API 未就绪，放弃自动出口"); try { mihomoProc && mihomoProc.kill() } catch {} ; mihomoProc = null; return null }
    let idx = 0
    // 节点健康表：延迟探测（mihomo 控制 API）结果；坏节点（503/超时）先摘掉，恢复后再放回。
    const health = new Map() // name -> { ok, at, fail }
    const PROBE_URL = "https://www.gstatic.com/generate_204"
    async function probeOne(name) {
      try {
        const u = "http://127.0.0.1:" + ctrlPort + "/proxies/" + encodeURIComponent(name) + "/delay?timeout=4000&url=" + encodeURIComponent(PROBE_URL)
        const r = await fetch(u, { signal: AbortSignal.timeout(6000) })
        if (!r.ok) throw new Error("HTTP " + r.status)
        const j = await r.json()
        const ms = Number(j && j.delay) || 0
        if (ms > 0) { health.set(name, { ok: true, at: Date.now(), fail: 0, delay: ms }); return true }
        throw new Error("no delay")
      } catch {
        const prev = health.get(name) || { fail: 0 }
        health.set(name, { ok: false, at: Date.now(), fail: (prev.fail || 0) + 1, delay: 0 })
        return false
      }
    }
    async function probeAll() {
      const results = await Promise.all(built.names.map((n) => probeOne(n)))
      const alive = built.names.filter((n) => health.get(n) && health.get(n).ok)
      log("[proxy] 节点探测：可用 " + alive.length + "/" + built.names.length + "（" + alive.map((n) => n + " " + health.get(n).delay + "ms").join(", ") + "）")
      return alive
    }
    const setNode = async (name) => {
      await fetch("http://127.0.0.1:" + ctrlPort + "/proxies/MARVIS", { method: "PUT", headers: { "content-type": "application/json" }, body: JSON.stringify({ name }), signal: AbortSignal.timeout(3000) })
    }
    mihomoCtl = {
      mixedPort, ctrlPort, nodes: built.names,
      deadline: 0, // 下次允许探测的时间（避免每次都跑全套探测）
      health,
      probeAll,
      curNode: built.names[0] || "",
      currentNode() { return mihomoCtl.curNode },
      async ensureFresh() {
        if (Date.now() < (mihomoCtl.deadline || 0)) return
        mihomoCtl.deadline = Date.now() + 60_000
        await probeAll().catch(() => {})
      },
      async pickHealthy() {
        await mihomoCtl.ensureFresh()
        const alive = built.names.filter((n) => !health.get(n) || health.get(n).ok)
        const pool = alive.length ? alive : built.names
        return pool
      },
      // 选延迟最低的健康节点（排除 exclude）。风控窗口只认「刚生成的 qimei36 约 5 秒」，
      // 出口延迟越高越容易把新指纹等过期 → 永远优先最快的节点，盲轮换会选到 3 秒的慢节点。
      async pickFastest(exclude) {
        await mihomoCtl.ensureFresh()
        const alive = built.names.filter((n) => health.get(n) && health.get(n).ok)
        const pool = (alive.length ? alive : built.names).filter((n) => n !== exclude)
        if (!pool.length) return null
        pool.sort((a, b) => (health.get(a) && health.get(a).delay || 99999) - (health.get(b) && health.get(b).delay || 99999))
        return pool[0]
      },
      async rotate() {
        const name = await mihomoCtl.pickFastest(mihomoCtl.curNode)
        if (!name) return
        try {
          await setNode(name)
          mihomoCtl.curNode = name
          log("[proxy] mihomo 切换节点 -> " + name)
        } catch (e) { log("[proxy] mihomo 切换节点失败 :: " + (e && e.message || e)) }
      },
      // 某节点刚失败：标记并立刻摘掉（若还有别的可用节点就切过去）
      async markFailed(name) {
        if (!name) return
        const prev = health.get(name) || { fail: 0 }
        health.set(name, { ok: false, at: Date.now(), fail: (prev.fail || 0) + 1, delay: 0 })
        const alive = built.names.filter((n) => n !== name && (!health.get(n) || health.get(n).ok))
        if (!alive.length) return
        alive.sort((a, b) => (health.get(a) && health.get(a).delay || 99999) - (health.get(b) && health.get(b).delay || 99999))
        const next = alive[0]
        try { await setNode(next); mihomoCtl.curNode = next; log("[proxy] 摘掉坏节点 " + name + "，切到 " + next) } catch (e) { log("[proxy] 切换节点失败 :: " + (e && e.message || e)) }
      },
    }
    log("[proxy] 自动出口已就绪：mihomo 127.0.0.1:" + mixedPort + "，节点 " + built.names.length + " 个（" + built.names.join(", ") + "），来源 " + prof)
    // 启动后做一次节点探测，并把第一个可用节点设为当前出口
    mihomoCtl.probeAll().then(async () => {
      const alive = built.names.filter((n) => health.get(n) && health.get(n).ok)
      if (!alive.length) return
      alive.sort((a, b) => (health.get(a) && health.get(a).delay || 99999) - (health.get(b) && health.get(b).delay || 99999))
      try { await setNode(alive[0]); idx = built.names.indexOf(alive[0]); mihomoCtl.curNode = alive[0]; log("[proxy] 初始节点 -> " + alive[0] + "（最快）") } catch {}
    }).catch(() => {})
    setInterval(() => { mihomoCtl && mihomoCtl.probeAll().catch(() => {}) }, 60_000).unref()
    return mihomoCtl
  })()
  try { return await mihomoStarting } finally { mihomoStarting = null }
}

async function startProxyPool() {
  let u = null
  try { u = new URL(process.env.HTTPS_PROXY || process.env.HTTP_PROXY || "") } catch {}
  const isLocal = u && (u.hostname === "127.0.0.1" || u.hostname === "localhost") && u.port
  if (!isLocal) {
    if (cfg.proxies && cfg.proxies.length) log("[proxy] 代理池已配置，但未通过 --use-env-proxy 指向本地切换器（env HTTPS_PROXY 不是 127.0.0.1:port）")
    return
  }
  const swPort = Number(u.port)
  let pool = cfg.proxies.slice()
  if (!pool.length && cfg.autoProxy !== false) {
    pool = await discoverLocalProxies()
    if (pool.length) log("[proxy] 自动发现本机代理 " + pool.length + " 个：" + pool.join(", "))
  }
  if (!pool.length && cfg.autoProxy !== false) {
    const mh = await startAutoMihomo()
    if (mh) pool = ["http://127.0.0.1:" + mh.mixedPort]
  }
  if (!pool.length) { log("[proxy] 没有可用的上游代理，直接连接"); return }
  proxySwitcher = startProxySwitcher(swPort, pool)
  if (mihomoCtl && proxySwitcher) {
    const origRotate = proxySwitcher.rotate.bind(proxySwitcher)
    const origCurrent = proxySwitcher.current.bind(proxySwitcher)
    proxySwitcher.rotate = () => { mihomoCtl.rotate(); return origRotate() }
    proxySwitcher.current = () => ({ host: "mihomo", port: mihomoCtl.mixedPort })
    proxySwitcher.markFailed = () => { try { return mihomoCtl.markFailed(mihomoCtl.currentNode ? mihomoCtl.currentNode() : "") } catch {} }
  }
}

function ensureAdminToken() {
  const envTok = process.env.MARVIS_ADMIN_TOKEN || ""
  if (envTok) return envTok
  try {
    if (existsSync(ADMIN_FILE)) {
      const t = readFileSync(ADMIN_FILE, "utf8").trim()
      if (/^[0-9a-fA-F]{16,}$/.test(t)) return t
    }
  } catch {}
  const t = randomBytes(16).toString("hex")
  try { writeFileSync(ADMIN_FILE, t) } catch {}
  return t
}

function normalizeAccount(v) {
  if (!v || !v.metadata || !v.metadata.openid || !String(v.access || "").startsWith("mv_")) return null
  const openid = String(v.metadata.openid)
  return {
    accountId: v.accountId || accountLabel(v.metadata.nickname, v.metadata.loginType) || openid,
    uid: openid,
    access: v.access,
    refresh: v.refresh || v.access,
    expires: Number(v.expires || 0),
    metadata: {
      openid,
      guid: v.metadata.guid || "",
      loginType: String(v.metadata.loginType || "1"),
      nickname: v.metadata.nickname || "",
    },
  }
}

function loadAccounts() {
  const out = {}
  if (existsSync(AUTH_FILE)) {
    try {
      const saved = JSON.parse(readFileSync(AUTH_FILE, "utf8"))
      for (const [, v] of Object.entries(saved || {})) {
        const a = normalizeAccount(v)
        if (a) out[a.metadata.openid] = a
      }
    } catch {}
  }
  return out
}

function saveAccounts() {
  try {
    const tmp = AUTH_FILE + ".tmp"
    writeFileSync(tmp, JSON.stringify(accounts, null, 2))
    renameSync(tmp, AUTH_FILE)
  } catch (e) { log("[accounts] save fail:", String(e && e.message || e)) }
}

const cfg = loadConfig()
const ADMIN_TOKEN = ensureAdminToken()
startProxyPool()
let accounts = loadAccounts()

function acctKeys() { return Object.keys(accounts) }

async function bundleFor(key) {
  const hook = loaderHook({ magpie: { option: () => false } }, {})
  return await hook(async () => accounts[key])
}

// ---- 对话上游直连 ----
// 进程带 --use-env-proxy 时，所有 fetch 都绕到 mihomo 海外节点，单次往返实测 1.5~4.3 秒；
// 而新 qimei36 只有约 5 秒有效期，代理延迟越大越容易等过期变 429，本身也慢。
// 上游风控真正看的是刚生成的设备指纹（直连实测 0.8 秒 200），所以对话请求走直连；直连失败再退回代理。
// 直连白名单：对话上游 + qimei 申请（两者都在国内腾讯域名，直连可达）
const DIRECT_HOSTS = new Set(["yybadaccess.3g.qq.com", "snowflake.qq.com"])
// --use-env-proxy 会让 https.request 也自动走环境变量里的代理；显式传一个专用 agent 才能真直连。
const directAgent = new https.Agent({ keepAlive: true, keepAliveMsecs: 30_000, maxSockets: 4 })
let originFetch = null
let usedDirect = false
function directFetch(target, init = {}) {
  const urlStr = typeof target === "string" ? target : (target instanceof URL ? target.href : String(target && target.url || target))
  let u = null
  try { u = new URL(urlStr) } catch {}
  if (!u || u.protocol !== "https:" || !DIRECT_HOSTS.has(u.hostname) || !originFetch) {
    return originFetch ? originFetch(target, init) : globalThis.fetch(target, init)
  }
  const method = (init.method || "GET").toUpperCase()
  const headers = {}
  const h = init.headers
  if (h && typeof h.forEach === "function") h.forEach((v, k) => { headers[k] = v })
  else if (Array.isArray(h)) { for (const [k, v] of h) headers[k] = v }
  else if (h) { for (const [k, v] of Object.entries(h)) headers[k] = v }
  const body = init.body
  const bodyOk = body == null || typeof body === "string" || body instanceof Uint8Array || body instanceof ArrayBuffer
  if (!bodyOk) return originFetch(target, init)
  usedDirect = true
  return new Promise((resolve, reject) => {
    const req = https.request({ hostname: u.hostname, port: u.port || 443, path: u.pathname + u.search, method, headers, agent: directAgent }, (res) => {
      const rh = new Headers()
      for (const [k, v] of Object.entries(res.headers)) {
        if (Array.isArray(v)) { for (const x of v) rh.append(k, x) } else if (v != null) rh.set(k, v)
      }
      resolve(new Response(Readable.toWeb(res), { status: res.statusCode || 502, headers: rh }))
    })
    const onAbort = () => { try { req.destroy(new Error("aborted")) } catch {} }
    if (init.signal) {
      if (init.signal.aborted) { onAbort(); return }
      init.signal.addEventListener("abort", onAbort, { once: true })
      req.on("close", () => { try { init.signal.removeEventListener("abort", onAbort) } catch {} })
    }
    req.on("error", reject)
    // TLS 握手期间被 abort 时，socket 的 error 可能没有人接，直接变成 uncaughtException 打死进程。
    req.on("socket", (sock) => { try { sock.on("error", () => {}) } catch {} })
    if (body != null) req.write(body)
    req.end()
  })
}

const refreshFn = refreshHook()
const refreshing = new Map()
const refreshBackoff = new Map()
const REFRESH_RETRY_MS = 10 * 60_000

async function ensureFresh(key, force = false) {
  const a = accounts[key]
  if (!a) return false
  const expires = Number(a.expires || 0)
  if (!force && expires && expires - Date.now() > REFRESH_LEAD_MS) return false
  if (!a.refresh) return false
  if (!force && Date.now() < (refreshBackoff.get(key) || 0)) return false
  if (refreshing.has(key)) return await refreshing.get(key)
  const p = (async () => {
    try {
      const next = await refreshFn(a, null)
      if (next && next.access) {
        accounts[key] = { ...a, ...next, metadata: { ...(a.metadata || {}), ...(next.metadata || {}) } }
        saveAccounts()
        refreshBackoff.delete(key)
        log("[refresh] ok openid=" + key.slice(0, 6) + "... expires=" + accounts[key].expires)
        return true
      }
      refreshBackoff.set(key, Date.now() + REFRESH_RETRY_MS)
      log("[refresh] empty")
      return false
    } catch (e) {
      refreshBackoff.set(key, Date.now() + REFRESH_RETRY_MS)
      log("[refresh] fail :: " + String(e && e.message || e))
      return false
    }
  })()
  refreshing.set(key, p)
  try { return await p } finally { refreshing.delete(key) }
}

// 后台定时续期：令牌快到期（或已过期）时主动刷新，不依赖下一次对话请求。
// 微信 access_token 上游只给 2 小时，但 refresh 可续期；提前 30 分钟续，失败 10 分钟后再试。
function startRefreshLoop() {
  const tick = async () => {
    for (const k of acctKeys()) {
      try { await ensureFresh(k, false) } catch {}
    }
  }
  tick().catch(() => {})
  setInterval(() => { tick().catch(() => {}) }, REFRESH_SCAN_MS).unref()
}

let rr = 0

// ---- 上游节流与风控冷却（防止高频请求被判定为第三方批量调用） ----
const UPSTREAM_MIN_GAP_MS = 1100      // 两次上游请求的最小间隔
const UPSTREAM_JITTER_MS = 400        // 在最小间隔上追加的随机抖动上限
const RISK_COOLDOWN_BASE_MS = 10_000  // 首次撞风控后的冷却
const RISK_COOLDOWN_MAX_MS = 90_000
const COOLING_WAIT_MAX_MS = 10_000      // 请求路径里最多等冷却这么久，再久就直接回 429
const UPSTREAM_TIMEOUT_MS = 40_000      // 上游等响应头/读正文的最长时间（防挂死）
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))
let upstreamChain = Promise.resolve()
let upstreamLastAt = 0

// 全局串行：同一时刻只有一个上游请求在飞，且相邻两次至少间隔 1.1~1.5 秒。
function scheduleUpstream(task) {
  const run = upstreamChain.then(async () => {
    const gap = UPSTREAM_MIN_GAP_MS + Math.floor(Math.random() * UPSTREAM_JITTER_MS)
    const wait = upstreamLastAt + gap - Date.now()
    if (wait > 0) await sleep(wait)
    upstreamLastAt = Date.now()
    return await task()
  })
  upstreamChain = run.then(() => {}, () => {})
  return run
}

// 账号冷却：连续撞风控时冷却时间翻倍，成功一次即清零。
const cooldownUntil = new Map()
const riskStrikes = new Map()
const accountError = new Map()
function cooldownLeft(key) { return Math.max(0, (cooldownUntil.get(key) || 0) - Date.now()) }
function markRiskBlocked(key) {
  const n = (riskStrikes.get(key) || 0) + 1
  riskStrikes.set(key, n)
  const ms = Math.min(RISK_COOLDOWN_MAX_MS, RISK_COOLDOWN_BASE_MS * Math.pow(2, n - 1))
  cooldownUntil.set(key, Date.now() + ms)
  return ms
}
function clearRisk(key) { riskStrikes.delete(key); cooldownUntil.delete(key); accountError.delete(key) }
// 账号级不可用（登录态失效 / 额度用尽）：写冷却并记录原因，自动切到下一个账号。
function markUnavailable(key, ms, reason) {
  cooldownUntil.set(key, Date.now() + ms)
  accountError.set(key, reason || "unavailable")
  return ms
}

function pickOrder() {
  const keys = acctKeys()
  if (!keys.length) return []
  const start = rr++ % keys.length
  const rotated = []
  for (let i = 0; i < keys.length; i++) rotated.push(keys[(start + i) % keys.length])
  // 冷却中的账号排到最后（都冷却时由 handleChat 直接回 429 + Retry-After）
  const ready = rotated.filter((k) => cooldownLeft(k) === 0)
  const cooling = rotated.filter((k) => cooldownLeft(k) > 0)
  return ready.concat(cooling)
}

function jsonRes(res, status, obj) {
  if (!res || res.writableEnded || res.destroyed) return
  try {
    const body = JSON.stringify(obj)
    res.writeHead(status, { "content-type": "application/json; charset=utf-8", "content-length": Buffer.byteLength(body) })
    res.end(body)
  } catch {}
}

function readBody(req, limit = MAX_BODY_BYTES) {
  return new Promise((resolve, reject) => {
    const chunks = []
    let n = 0
    req.on("data", (c) => {
      n += c.length
      if (n > limit) { reject(Object.assign(new Error("request body too large"), { code: "TOO_LARGE" })); req.destroy(); return }
      chunks.push(c)
    })
    req.on("end", () => resolve(Buffer.concat(chunks).toString("utf8")))
    req.on("error", reject)
  })
}

function tokenEquals(a, b) {
  const x = Buffer.from(String(a || ""))
  const y = Buffer.from(String(b || ""))
  if (x.length === 0 || x.length !== y.length) return false
  try { return timingSafeEqual(x, y) } catch { return false }
}

function accountList() {
  return acctKeys().map((k) => {
    const a = accounts[k]
    return {
      key: k,
      label: a.accountId || k,
      nickname: a.metadata.nickname || "",
      loginType: a.metadata.loginType || "1",
      expires: a.expires || 0,
      cooldownMs: cooldownLeft(k),
      status: cooldownLeft(k) > 0 ? "cooling" : "ready",
      lastError: accountError.get(k) || "",
    }
  })
}

// ---- login flow state ----
let loginJob = null
let loginCancel = null

async function withProfile(acct, loginType) {
  try {
    const profile = await fetchUserProfile(acct, { loginType })
    if (!profile) return acct
    return { ...acct, nickname: profile.nickname || acct.nickname, avatar: profile.avatar || acct.avatar }
  } catch { return acct }
}

function toAccount(acct) {
  const label = accountLabel(acct.nickname, acct.loginType)
  return {
    accountId: label || acct.openid,
    uid: acct.openid,
    access: acct.accessToken,
    refresh: acct.refreshToken || acct.accessToken,
    expires: Number(acct.expiresAt || 0),
    metadata: {
      openid: acct.openid,
      guid: acct.guid || deviceGuid(),
      loginType: String(acct.loginType || "1"),
      nickname: acct.nickname || "",
    },
  }
}

function isLoopback(req) {
  const a = req.socket.remoteAddress || ""
  return a === "127.0.0.1" || a === "::1" || a === "::ffff:127.0.0.1"
}

async function handleAdmin(req, res, url) {
  if (!isLoopback(req)) return jsonRes(res, 403, { error: { message: "admin endpoints are local-only" } })
  if (!ADMIN_TOKEN) return jsonRes(res, 404, { error: { message: "admin disabled" } })
  const tok = String(req.headers["x-admin-token"] || "")
  if (!tokenEquals(tok, ADMIN_TOKEN)) return jsonRes(res, 403, { error: { message: "forbidden" } })
  const p = url.pathname
  if (req.method === "GET" && p === "/admin/status") {
    return jsonRes(res, 200, { ok: true, version: VERSION, port: cfg.port, host: cfg.host, accounts: accountList() })
  }
  if (req.method === "POST" && p === "/admin/login/start") {
    let body = {}
    try { body = JSON.parse(await readBody(req, 1024 * 1024)) } catch {}
    const type = body.loginType === "WX" ? "WX" : "QC"
    if (loginJob && loginJob.phase === "waiting") return jsonRes(res, 409, { error: { message: "login already in progress" } })
    const guid = newDeviceGuid()
    const authUrl = authorizeUrl(type, guid)
    const state = stateOfUrl(authUrl) || guid
    const job = { phase: "waiting", message: "已打开专用浏览器窗口，请完成扫码/授权…", loginType: type, state, startedAt: Date.now() }
    loginJob = job
    log("[login] start type=" + type + " mode=browser")
    const r = startBrowserLogin({ authUrl, dataDir: DATA_DIR, onLog: log })
    if (r.error) {
      job.phase = "fail"; job.message = r.error
      log("[login] fail :: " + r.error)
      return jsonRes(res, 200, { ok: false, error: { message: r.error } })
    }
    loginCancel = r.cancel
    r.promise.then(async (result) => {
      try {
        if (!result.ok) {
          job.phase = result.error === "cancelled" ? "cancelled" : "fail"
          job.message = result.error === "cancelled" ? "已取消登录" : (result.error === "timeout" ? "等待超时，请重新点登录" : result.error)
          log("[login] " + result.error)
          return
        }
        let acct = await parseCallback(result.url, "", { loginType: type, guid })
        acct = await withProfile({ ...acct, guid, loginType: acct.loginType || (type === "WX" ? "2" : "1") }, type)
        const acc = toAccount(acct)
        accounts[acc.metadata.openid] = acc
        saveAccounts()
        job.phase = "ok"
        job.message = "登录成功：" + acc.accountId
        log("[login] ok label=" + acc.accountId)
      } catch (e) {
        job.phase = "fail"
        job.message = String(e && e.message || e)
        log("[login] fail :: " + job.message)
      }
    })
    return jsonRes(res, 200, { ok: true, state, loginType: type, mode: "browser" })
  }
  if (req.method === "GET" && p === "/admin/login/status") {
    const job = loginJob
    return jsonRes(res, 200, { ok: true, phase: job ? job.phase : "idle", message: job ? job.message : "", loginType: job ? job.loginType : "", startedAt: job ? job.startedAt : 0 })
  }
  if (req.method === "POST" && p === "/admin/login/cancel") {
    if (loginJob && loginJob.phase === "waiting") { try { loginCancel && loginCancel() } catch {} }
    return jsonRes(res, 200, { ok: true })
  }
  if (req.method === "POST" && p === "/admin/accounts/remove") {
    let body = {}
    try { body = JSON.parse(await readBody(req, 1024 * 1024)) } catch {}
    const key = String(body.key || "")
    if (accounts[key]) { delete accounts[key]; saveAccounts(); log("[account] removed") }
    return jsonRes(res, 200, { ok: true })
  }
  return jsonRes(res, 404, { error: { message: "not found" } })
}

async function handleChat(req, res, bodyText) {
  let reqJson = null
  try { reqJson = JSON.parse(bodyText) } catch {}
  if (!reqJson || typeof reqJson !== "object" || Array.isArray(reqJson)) {
    return jsonRes(res, 400, { error: { message: "invalid JSON body", type: "invalid_request_error" } })
  }
  const isStream = !!reqJson.stream
  if (typeof reqJson.model === "string" && reqJson.model.startsWith("marvis/")) {
    reqJson.model = reqJson.model.slice(7)
    bodyText = JSON.stringify(reqJson)
  }

  let lastStatus = 502, lastText = ""
  // 429/4100404 风控按「设备指纹 qimei36 + 出口 IP」判：实测一个新 qimei 只在生成后约 5 秒内有效，
  // 之后同一 qimei 再请求就立刻 429。所以每次上游请求前都换一台新设备（rotateDevice），并立刻发请求；
  // 不再因为 429 去换出口节点（实测换不换节点都 429，换节点反而可能换到坏节点导致 503）。
  const RETRY_DELAYS = [150]

  let order = pickOrder()
  let ready = order.filter((k) => cooldownLeft(k) === 0)
  if (order.length && !ready.length) {
    // 所有账号都在风控冷却里：等它们恢复，而不是快速回 429。
    // 上限按最长的冷却（最多 5 分钟）算，客户端断开的就放弃。
    const waitMs = Math.min(...order.map((k) => cooldownLeft(k)))
    const maxWait = Math.min(COOLING_WAIT_MAX_MS, waitMs) + 1000
    const deadline = Date.now() + maxWait
    log("[chat] all accounts cooling, wait " + Math.round(waitMs) + "ms (最多等 " + maxWait + "ms)")
    while (Date.now() < deadline && !res.writableEnded && !res.destroyed) {
      await sleep(Math.min(waitMs + 60, 1000))
      order = pickOrder()
      ready = order.filter((k) => cooldownLeft(k) === 0)
      if (ready.length) break
      if (Date.now() >= deadline) break
    }
  }
  if (order.length && !ready.length) {
    const waitMs = Math.min(...order.map((k) => cooldownLeft(k)))
    res.setHeader("retry-after", String(Math.max(1, Math.ceil(waitMs / 1000))))
    return jsonRes(res, 429, { error: { message: "所有账号处于风控冷却中（约 " + Math.ceil(waitMs / 1000) + " 秒后自动恢复）", type: "rate_limit_error" } })
  }

  for (const key of ready) {
    await ensureFresh(key)
    let riskHit = false
    let transHit = false // 出口/网络层面失败（5xx/超时/503）：只换节点换 IP，不吃风控冷却
    for (let attempt = 0; attempt <= RETRY_DELAYS.length; attempt++) {
      if (attempt > 0) await sleep(RETRY_DELAYS[attempt - 1] + Math.floor(Math.random() * 500))
      let upstream
      let tTry = 0
      // 上游挂死时不能永久占住全局队列：每次尝试都带一个到点就 abort 的信号。
      const ac = new AbortController()
      const killTimer = setTimeout(() => { try { ac.abort(new Error("upstream timeout")) } catch {} }, UPSTREAM_TIMEOUT_MS)
      try {
        tTry = Date.now()
        upstream = await scheduleUpstream(async () => {
          // 整段（换 qimei + 对话请求）都走直连：经 mihomo 海外节点时 rotateDevice 要 2~4.6 秒、
          // 对话请求 1.5~4.3 秒，会把新 qimei36 的约 5 秒窗口耗掉变 429，也让回答很慢。
          originFetch = globalThis.fetch
          globalThis.fetch = directFetch
          try {
            // 换新 qimei36 必须紧贴 fetch：新指纹生成后约 5 秒窗口内有效，排队/等待会把它等凉。
            try {
              const nq = await rotateDevice(key)
              log("[device] rotated qimei36=" + String(nq || "").slice(0, 10) + "... openid=" + key.slice(0, 6) + "...")
            } catch (e) {
              log("[device] rotate fail :: " + String(e && e.message || e))
            }
            const b = await bundleFor(key)
            const call = () => b.fetch("https://yybadaccess.3g.qq.com/v1/chat/completions", {
              method: "POST",
              headers: { "content-type": "application/json" },
              body: bodyText,
              signal: ac.signal,
            })
            try {
              return await call()
            } catch (e) {
              log("[chat] direct fetch failed :: " + String(e && e.message || e) + "，改用代理重试")
              globalThis.fetch = originFetch
              return await call()
            }
          } finally {
            globalThis.fetch = originFetch
            originFetch = null
          }
        })
      } catch (e) {
        clearTimeout(killTimer)
        lastStatus = 502; lastText = String(e && e.message || e)
        transHit = true
        if (proxySwitcher) { if (proxySwitcher.markFailed) proxySwitcher.markFailed(); proxySwitcher.rotate() }
        log("[chat] network error :: " + lastText.slice(0, 200))
        continue
      }
      clearTimeout(killTimer)
      log("[chat] headers " + (Date.now() - tTry) + "ms status=" + upstream.status + " direct=" + usedDirect)

      if (upstream.status === 401) {
        lastStatus = 401; lastText = "sign_in_expired"
        const ok = await ensureFresh(key, true)
        if (!ok) {
          markUnavailable(key, 60000, "登录态失效，请在窗口里重新登录")
          log("[switch] account " + key.slice(0, 6) + "... 登录态失效，暂停 60 秒并切换到下一个账号")
          break
        }
        continue
      }

      if (upstream.ok) {
        clearRisk(key)
        if (res.writableEnded || res.destroyed) return
        res.writeHead(upstream.status, { "content-type": upstream.headers.get("content-type") || (isStream ? "text/event-stream; charset=utf-8" : "application/json; charset=utf-8") })
        if (upstream.body) {
          let idle = setTimeout(() => { try { ac.abort(new Error("stream idle timeout")) } catch {} }, UPSTREAM_TIMEOUT_MS)
          try {
            for await (const chunk of upstream.body) {
              clearTimeout(idle)
              idle = setTimeout(() => { try { ac.abort(new Error("stream idle timeout")) } catch {} }, UPSTREAM_TIMEOUT_MS)
              if (res.writableEnded || res.destroyed) { try { ac.abort(new Error("client gone")) } catch {} ; break }
              res.write(chunk)
            }
          } catch (e) { log("[stream] err :: " + String(e && e.message || e)) }
          finally { clearTimeout(idle) }
        }
        if (!res.writableEnded) res.end()
        return
      }

      const textTimer = setTimeout(() => { try { ac.abort(new Error("upstream body timeout")) } catch {} }, UPSTREAM_TIMEOUT_MS)
      const txt = await upstream.text().catch(() => "")
      clearTimeout(textTimer)
      lastStatus = upstream.status; lastText = txt
      log("[chat] upstream status=" + upstream.status + " openid=" + key.slice(0, 6) + "... attempt=" + (attempt + 1))

      // 4100404 / risk_blocked：上游风控。退避重试；全部失败后该账号进入冷却。
      if (upstream.status === 429 || /risk_blocked|4100404/.test(txt)) {
        riskHit = true
        // 下一次尝试前会再 rotateDevice 换新指纹（见 scheduleUpstream 回调），这里不再换出口节点。
        continue
      }
      // 额度用尽 / 登录态过期：这个账号不可用，换下一个账号。
      if (/quota_exhausted|sign_in_expired|4100403|3000001/.test(txt)) {
        markUnavailable(key, 120000, "额度用尽或登录态失效")
        log("[switch] account " + key.slice(0, 6) + "... 不可用，暂停 120 秒并切换到下一个账号")
        break
      }
      // 上游 5xx：也值得退避重试一两次。
      if (upstream.status >= 500) {
        transHit = true
        if (proxySwitcher) { if (proxySwitcher.markFailed) proxySwitcher.markFailed(); proxySwitcher.rotate() }
        continue
      }
      // 其余 4xx 原样透出。
      res.writeHead(upstream.status, { "content-type": upstream.headers.get("content-type") || "application/json; charset=utf-8" })
      res.end(txt)
      return
    }
    if (riskHit) {
      const ms = markRiskBlocked(key)
      log("[risk] cooldown " + key.slice(0, 6) + "... " + Math.round(ms / 1000) + "s")
    } else if (transHit && !accountError.get(key)) {
      // 纯出口失败：不写 15s+ 风控冷却，只短暂停 2 秒后放开（下一个请求立刻可试）
      cooldownUntil.set(key, Date.now() + 2000)
      log("[chat] 出口异常，账号不做风控冷却（2s 后恢复）")
    }
  }
  jsonRes(res, lastStatus, { error: { message: lastText.slice(0, 500), type: "upstream_error" } })
}

// 对话请求排队（全局）：同时只处理 MAX_CONCURRENT 个（默认 1），其余排队等待
const MAX_CONCURRENT = Math.max(1, Number(process.env.MARVIS_MAX_CONCURRENT || 1))
const QUEUE_MAX_WAIT_MS = Math.max(10_000, Number(process.env.MARVIS_QUEUE_MAX_WAIT_MS || 150_000))
let activeChats = 0
const chatQueue = []

const CORS_HEADERS = {
  "access-control-allow-origin": "*",
  "access-control-allow-methods": "GET, POST, OPTIONS",
  "access-control-allow-headers": "Authorization, Content-Type",
  "access-control-max-age": "86400",
}

const server = http.createServer(async (req, res) => {
  try {
    const url = new URL(req.url, "http://x")
    if (!url.pathname.startsWith("/admin/")) {
      for (const [k, v] of Object.entries(CORS_HEADERS)) res.setHeader(k, v)
      if (req.method === "OPTIONS") { res.writeHead(204); res.end(); return }
    }
    if (url.pathname.startsWith("/admin/")) return await handleAdmin(req, res, url)
    if (req.method === "GET" && url.pathname === "/health") return jsonRes(res, 200, { ok: true, version: VERSION })

    const authz = req.headers["authorization"] || ""
    const token = authz.replace(/^Bearer\s+/i, "")
    if (!tokenEquals(token, cfg.apiKey)) return jsonRes(res, 401, { error: { message: "invalid api key", type: "auth_error" } })

    if (req.method === "GET" && url.pathname === "/v1/models") {
      return jsonRes(res, 200, { object: "list", data: modelsOf(cfg) })
    }
    if (req.method !== "POST" || url.pathname !== "/v1/chat/completions") {
      return jsonRes(res, 404, { error: { message: "not found", type: "not_found" } })
    }
    if (!acctKeys().length) return jsonRes(res, 503, { error: { message: "no marvis accounts; open the Marvis Proxy window and log in first", type: "no_accounts" } })

    // 排队限流：同一时刻只处理一个对话请求，其余按到达顺序排队，避免多个请求并发撞上游风控。
    // 队列里的请求若客户端已断开要立刻挪掉，否则会堵住整条队列；排队最多等 QUEUE_MAX_WAIT_MS。
    if (activeChats >= MAX_CONCURRENT) {
      const started = Date.now()
      let timedOut = false
      await new Promise((resolve) => {
        const waiter = { res, resolve, done: false }
        chatQueue.push(waiter)
        const onClose = () => {
          if (waiter.done) return
          waiter.done = true
          const i = chatQueue.indexOf(waiter)
          if (i >= 0) chatQueue.splice(i, 1)
          resolve()
        }
        res.once("close", onClose)
        const timer = setTimeout(() => {
          if (waiter.done) return
          timedOut = true
          waiter.done = true
          const i = chatQueue.indexOf(waiter)
          if (i >= 0) chatQueue.splice(i, 1)
          resolve()
        }, QUEUE_MAX_WAIT_MS)
        timer.unref && timer.unref()
      })
      if (timedOut) return jsonRes(res, 503, { error: { message: "排队超时，请稍后重试", type: "queue_timeout" } })
      if (res.writableEnded || res.destroyed) return
      log("[queue] 等待 " + (Date.now() - started) + "ms 后开始处理")
    }
    activeChats++
    try {
      const bodyText = await readBody(req)
      return await handleChat(req, res, bodyText)
    } finally {
      activeChats--
      while (chatQueue.length) {
        const w = chatQueue.shift()
        if (!w || w.done) continue
        if (w.res.writableEnded || w.res.destroyed) { w.done = true; try { w.resolve() } catch {} ; continue }
        w.done = true
        try { w.resolve() } catch {}
        break
      }
    }
  } catch (e) {
    if (e && e.code === "TOO_LARGE") { try { jsonRes(res, 413, { error: { message: "request body too large" } }) } catch {} return }
    try { jsonRes(res, 500, { error: { message: String(e && e.stack || e), type: "server_error" } }) } catch {}
  }
})

server.on("error", (e) => {
  if (e && e.code === "EADDRINUSE") log("[fatal] port " + cfg.port + " is already in use")
  else log("[fatal] server error :: " + String(e && e.stack || e))
  process.exit(1)
})

server.on("clientError", (e, socket) => { try { socket.destroy() } catch {} })

for (const sig of ["SIGINT", "SIGTERM"]) {
  process.on(sig, () => { log("[exit] " + sig); stopMihomo(); server.close(() => process.exit(0)); setTimeout(() => process.exit(0), 800).unref() })
}
process.on("exit", () => { stopMihomo() })

// GUI 退出后（哪怕被强杀）服务也要跟着停：监控父进程存活
const PARENT_PID = Number(process.env.MARVIS_PARENT_PID || 0)
if (PARENT_PID > 0) {
  setInterval(() => {
    try { process.kill(PARENT_PID, 0) } catch {
      log("[watchdog] GUI 已退出，自动关闭服务")
      stopMihomo()
      process.exit(0)
    }
  }, 3000).unref()
}

server.listen(cfg.port, cfg.host, () => {
  log("marvis-proxy " + VERSION + " listening on " + cfg.host + ":" + cfg.port + " accounts=" + acctKeys().length + " data=" + DATA_DIR)
  startRefreshLoop()
})
