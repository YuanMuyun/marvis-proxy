// Marvis Proxy — CDP 自动登录：起一个专用浏览器窗口，轮询 DevTools /json/list 抓回调 URL。
// 浏览器里用户扫码/授权后，授权页会跳到固定 redirect_uri（yybadaccess.3g.qq.com/marvis_client_login/marvis_oauth?...code=...），
// 这个地址就出现在 page target 的 url 里 —— 不用剪贴板、不用用户粘贴。
import { spawn } from "node:child_process"
import { existsSync, readdirSync, rmSync } from "node:fs"
import { join } from "node:path"
import http from "node:http"
import net from "node:net"

const BROWSERS = [
  process.env.MARVIS_BROWSER,
  "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
  "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
  "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
  "C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe",
].filter(Boolean)

export function findBrowser() {
  for (const p of BROWSERS) { try { if (existsSync(p)) return p } catch {} }
  return ""
}

function sleep(ms) { return new Promise((r) => setTimeout(r, ms)) }

function getFreePort() {
  return new Promise((resolve, reject) => {
    const s = net.createServer()
    s.once("error", reject)
    s.listen(0, "127.0.0.1", () => {
      const p = s.address().port
      s.close(() => resolve(p))
    })
  })
}

function getJson(url) {
  return new Promise((resolve) => {
    const req = http.get(url, { timeout: 1500 }, (res) => {
      let b = ""
      res.setEncoding("utf8")
      res.on("data", (c) => (b += c))
      res.on("end", () => { try { resolve(JSON.parse(b)) } catch { resolve(null) } })
    })
    req.on("error", () => resolve(null))
    req.on("timeout", () => { req.destroy(); resolve(null) })
  })
}

async function closeBrowser(port, childPid) {
  // 优先走 CDP Browser.close
  try {
    const v = await getJson("http://127.0.0.1:" + port + "/json/version")
    const wsUrl = v && v.webSocketDebuggerUrl
    if (wsUrl && typeof WebSocket === "function") {
      await new Promise((resolve) => {
        let done = false
        const fin = (val) => { if (done) return; done = true; try { ws.close() } catch {}; resolve(val) }
        let ws
        try { ws = new WebSocket(wsUrl) } catch { resolve(false); return }
        ws.onopen = () => { try { ws.send(JSON.stringify({ id: 1, method: "Browser.close" })) } catch { fin(false) } }
        ws.onmessage = () => fin(true)
        ws.onerror = () => fin(false)
        setTimeout(() => fin(false), 1500)
      })
    }
  } catch {}
  await sleep(400)
  if (childPid) {
    try {
      const k = spawn("taskkill", ["/PID", String(childPid), "/T", "/F"], { windowsHide: true, stdio: "ignore" })
      await new Promise((r) => { k.on("exit", r); k.on("error", r); setTimeout(r, 2000) })
    } catch {}
  }
}

function killByProfileDir(profileDir) {
  try {
    const safe = String(profileDir).replace(/'/g, "''")
    const ps = spawn("powershell.exe", [
      "-NoProfile", "-WindowStyle", "Hidden", "-Command",
      "Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -like '*" + safe + "*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }",
    ], { windowsHide: true, stdio: "ignore" })
    ps.on("error", () => {})
    setTimeout(() => { try { ps.kill() } catch {} }, 8000)
  } catch {}
}

function rmProfile(profileDir) {
  for (let i = 0; i < 5; i++) {
    try { rmSync(profileDir, { recursive: true, force: true }); return true } catch {}
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 200)
  }
  return false
}

function sweepOldProfiles(dataDir) {
  try {
    for (const n of readdirSync(dataDir)) {
      if (!n.startsWith("login-browser-")) continue
      const full = join(dataDir, n)
      try { rmSync(full, { recursive: true, force: true }) } catch {}
    }
  } catch {}
}

/**
 * 打开专用浏览器窗口等用户完成授权，抓到回调 URL 后关掉窗口。
 * 返回 { promise: Promise<{ok:true,url}|{ok:false,error}>, cancel() }
 */
export function startBrowserLogin({ authUrl, dataDir, timeoutMs = 5 * 60_000, onLog }) {
  const log = typeof onLog === "function" ? onLog : () => {}
  const exe = findBrowser()
  if (!exe) return { error: "未找到可用浏览器（需要 Edge 或 Chrome）" }
  sweepOldProfiles(dataDir)
  const profileDir = join(dataDir, "login-browser-" + Date.now().toString(36))
  let child = null
  let cancelled = false
  let port = 0

  const promise = (async () => {
    try {
      port = await getFreePort()
      log("[login] browser=" + exe)
      child = spawn(exe, [
        "--remote-debugging-port=" + port,
        "--user-data-dir=" + profileDir,
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-sync",
        "--disable-extensions",
        "--disable-background-networking",
        "--window-size=520,760",
        authUrl,
      ], { windowsHide: false, stdio: "ignore" })
      child.on("error", (e) => log("[login] spawn error :: " + String(e && e.message || e)))

      const deadline = Date.now() + timeoutMs
      while (!cancelled && Date.now() < deadline) {
        await sleep(400)
        const list = await getJson("http://127.0.0.1:" + port + "/json/list")
        if (!Array.isArray(list)) continue
        for (const t of list) {
          if (!t || t.type !== "page") continue
          const u = String(t.url || "")
          if (u.includes("marvis_oauth") && u.includes("code=")) return { ok: true, url: u }
        }
      }
      return { ok: false, error: cancelled ? "cancelled" : "timeout" }
    } catch (e) {
      return { ok: false, error: String(e && e.message || e) }
    } finally {
      try { await closeBrowser(port, child && child.pid) } catch {}
      try { killByProfileDir(profileDir) } catch {}
      rmProfile(profileDir)
    }
  })()

  return {
    promise,
    cancel() { cancelled = true },
  }
}
