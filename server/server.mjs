// Marvis Proxy — standalone OpenAI-compatible proxy for Tencent Marvis
// Bundles marvis-plugin (MIT) under vendor/marvis-plugin. Data dir: %APPDATA%\MarvisProxy
import http from "node:http"
import { readFileSync, writeFileSync, existsSync, mkdirSync, renameSync } from "node:fs"
import { randomUUID, createHash, randomBytes } from "node:crypto"
import { join } from "node:path"
import { homedir } from "node:os"
import { loaderHook } from "../vendor/marvis-plugin/src/hooks/loader.mjs"
import { refreshHook } from "../vendor/marvis-plugin/src/hooks/refresh.mjs"
import { authorizeUrl, parseCallback, pastedInputOf, stateOf, extractCode, deviceGuid } from "../vendor/marvis-plugin/src/marvis/login.mjs"
import { createDeviceRegistry, newDeviceGuid, stateOfUrl } from "../vendor/marvis-plugin/src/marvis/device.mjs"
import { fetchUserProfile, accountLabel } from "../vendor/marvis-plugin/src/marvis/profile.mjs"

const DATA_DIR = process.env.MARVIS_PROXY_DATA
  || (process.platform === "win32" && process.env.APPDATA ? join(process.env.APPDATA, "MarvisProxy") : join(homedir(), ".config", "marvis-proxy"))
const CONFIG_FILE = join(DATA_DIR, "config.json")
const AUTH_FILE = join(DATA_DIR, "accounts.json")
const LOG_FILE = join(DATA_DIR, "server.log")
const ADMIN_TOKEN = process.env.MARVIS_ADMIN_TOKEN || ""
const PORT = Number(process.env.MARVIS_PROXY_PORT || 0) || 3426
const HOST = process.env.MARVIS_PROXY_HOST || "0.0.0.0"
const REFRESH_LEAD_MS = 5 * 60_000

if (!process.env.MAGPIE_CONFIG) process.env.MAGPIE_CONFIG = DATA_DIR
mkdirSync(DATA_DIR, { recursive: true })

const MODELS = [
  { id: "marvis/Deepseek-V4.1flash-261017", object: "model", owned_by: "tencent-marvis" },
  { id: "marvis/DeepSeek-V4.1flash-1017", object: "model", owned_by: "tencent-marvis" },
]

function log(...a) {
  const line = "[" + new Date().toISOString() + "] " + a.map((x) => (typeof x === "string" ? x : JSON.stringify(x))).join(" ")
  console.log(line)
  try { writeFileSync(LOG_FILE, line + "\n", { flag: "a" }) } catch {}
}

function loadConfig() {
  let cfg = null
  if (existsSync(CONFIG_FILE)) {
    try { cfg = JSON.parse(readFileSync(CONFIG_FILE, "utf8")) } catch {}
  }
  if (!cfg || !cfg.apiKey) {
    const key = "sk-marvis-" + createHash("sha256").update(randomUUID()).digest("hex").slice(0, 40)
    cfg = { apiKey: key, port: cfg && cfg.port ? cfg.port : PORT }
    writeFileSync(CONFIG_FILE, JSON.stringify(cfg, null, 2))
  }
  if (process.env.MARVIS_PROXY_PORT) cfg.port = Number(process.env.MARVIS_PROXY_PORT)
  return cfg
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
      for (const [k, v] of Object.entries(saved || {})) {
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
let accounts = loadAccounts()

function acctKeys() { return Object.keys(accounts) }

async function bundleFor(key) {
  const hook = loaderHook({ magpie: { option: () => false } }, {})
  return await hook(async () => accounts[key])
}

const refreshFn = refreshHook()
const refreshing = new Map()

async function ensureFresh(key, force = false) {
  const a = accounts[key]
  if (!a) return false
  const expires = Number(a.expires || 0)
  if (!force && expires && expires - Date.now() > REFRESH_LEAD_MS) return false
  if (!a.refresh) return false
  if (refreshing.has(key)) return await refreshing.get(key)
  const p = (async () => {
    try {
      const next = await refreshFn(a, null)
      if (next && next.access) {
        accounts[key] = { ...a, ...next, metadata: { ...(a.metadata || {}), ...(next.metadata || {}) } }
        saveAccounts()
        log("[refresh] ok openid=" + key.slice(0, 6) + "... expires=" + accounts[key].expires)
        return true
      }
      log("[refresh] empty")
      return false
    } catch (e) {
      log("[refresh] fail :: " + String(e && e.message || e))
      return false
    }
  })()
  refreshing.set(key, p)
  try { return await p } finally { refreshing.delete(key) }
}

let rr = 0
function pickOrder() {
  const keys = acctKeys()
  const start = rr++
  const order = []
  for (let i = 0; i < keys.length; i++) order.push(keys[(start + i + keys.length) % keys.length])
  return order
}

function jsonRes(res, status, obj) {
  const body = JSON.stringify(obj)
  res.writeHead(status, { "content-type": "application/json; charset=utf-8", "content-length": Buffer.byteLength(body) })
  res.end(body)
}

function readBody(req) {
  return new Promise((resolve, reject) => {
    const chunks = []
    req.on("data", (c) => chunks.push(c))
    req.on("end", () => resolve(Buffer.concat(chunks).toString("utf8")))
    req.on("error", reject)
  })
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
    }
  })
}

// ---- login flow state (state -> guid) ----
const pendingLogins = createDeviceRegistry({ ttlMs: 30 * 60_000 })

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

async function handleAdmin(req, res, url) {
  if (!ADMIN_TOKEN) return jsonRes(res, 404, { error: { message: "admin disabled" } })
  const tok = req.headers["x-admin-token"] || ""
  if (tok !== ADMIN_TOKEN) return jsonRes(res, 403, { error: { message: "forbidden" } })
  const p = url.pathname
  if (req.method === "GET" && p === "/admin/status") {
    return jsonRes(res, 200, { ok: true, port: cfg.port, accounts: accountList() })
  }
  if (req.method === "POST" && p === "/admin/login/start") {
    let body = {}
    try { body = JSON.parse(await readBody(req)) } catch {}
    const type = body.loginType === "WX" ? "WX" : "QC"
    const guid = newDeviceGuid()
    const authUrl = authorizeUrl(type, guid)
    const state = stateOfUrl(authUrl) || guid
    pendingLogins.remember(state, guid)
    log("[login] start type=" + type)
    return jsonRes(res, 200, { ok: true, state, url: authUrl, loginType: type })
  }
  if (req.method === "POST" && p === "/admin/login/callback") {
    let body = {}
    try { body = JSON.parse(await readBody(req)) } catch {}
    const type = body.loginType === "WX" ? "WX" : "QC"
    const pasted = String(body.pasted || "").trim()
    if (!pasted) return jsonRes(res, 400, { error: { message: "empty pasted text" } })
    if (!extractCode(pasted)) return jsonRes(res, 400, { error: { message: "no code in pasted text" } })
    const state = stateOf(pasted) || String(body.state || "")
    const guid = pendingLogins.take(state) || (type === "WX" && /^[0-9a-f]{32}$/i.test(state) ? state : "")
    if (!guid) return jsonRes(res, 400, { error: { message: "login session expired, start login again" } })
    try {
      let acct = await parseCallback(pasted, "", { loginType: type, guid })
      acct = await withProfile({ ...acct, guid, loginType: acct.loginType || (type === "WX" ? "2" : "1") }, type)
      const acc = toAccount(acct)
      accounts[acc.metadata.openid] = acc
      saveAccounts()
      log("[login] ok label=" + acc.accountId)
      return jsonRes(res, 200, { ok: true, account: { key: acc.metadata.openid, label: acc.accountId, expires: acc.expires } })
    } catch (e) {
      pendingLogins.remember(state, guid)
      log("[login] fail :: " + String(e && e.message || e))
      return jsonRes(res, 400, { error: { message: String(e && e.message || e) } })
    }
  }
  if (req.method === "POST" && p === "/admin/accounts/remove") {
    let body = {}
    try { body = JSON.parse(await readBody(req)) } catch {}
    const key = String(body.key || "")
    if (accounts[key]) { delete accounts[key]; saveAccounts(); log("[account] removed") }
    return jsonRes(res, 200, { ok: true })
  }
  return jsonRes(res, 404, { error: { message: "not found" } })
}

const server = http.createServer(async (req, res) => {
  try {
    const url = new URL(req.url, "http://x")
    if (url.pathname.startsWith("/admin/")) return await handleAdmin(req, res, url)
    if (req.method === "GET" && url.pathname === "/health") return jsonRes(res, 200, { ok: true, accounts: acctKeys().length, port: cfg.port })

    const authz = req.headers["authorization"] || ""
    const token = authz.replace(/^Bearer\s+/i, "")
    if (token !== cfg.apiKey) return jsonRes(res, 401, { error: { message: "invalid api key", type: "auth_error" } })

    if (req.method === "GET" && url.pathname === "/v1/models") {
      return jsonRes(res, 200, { object: "list", data: MODELS })
    }
    if (req.method !== "POST" || url.pathname !== "/v1/chat/completions") {
      return jsonRes(res, 404, { error: { message: "not found", type: "not_found" } })
    }
    if (!acctKeys().length) return jsonRes(res, 503, { error: { message: "no marvis accounts; open the Marvis Proxy window and log in first", type: "no_accounts" } })

    let bodyText = await readBody(req)
    let reqJson = null
    try { reqJson = JSON.parse(bodyText) } catch {}
    const isStream = !!(reqJson && reqJson.stream)
    if (reqJson && typeof reqJson.model === "string" && reqJson.model.startsWith("marvis/")) {
      reqJson.model = reqJson.model.slice(7)
      bodyText = JSON.stringify(reqJson)
    }

    let lastStatus = 502, lastText = ""
    for (const key of pickOrder()) {
      await ensureFresh(key)
      let upstream
      try {
        const b = await bundleFor(key)
        upstream = await b.fetch("https://yybadaccess.3g.qq.com/v1/chat/completions", {
          method: "POST",
          headers: { "content-type": "application/json" },
          body: bodyText,
        })
      } catch (e) { lastStatus = 502; lastText = String(e && e.message || e); continue }

      if (upstream.status === 401) {
        const ok = await ensureFresh(key, true)
        if (ok) {
          try {
            const b2 = await bundleFor(key)
            upstream = await b2.fetch("https://yybadaccess.3g.qq.com/v1/chat/completions", {
              method: "POST",
              headers: { "content-type": "application/json" },
              body: bodyText,
            })
          } catch (e) { lastStatus = 502; lastText = String(e && e.message || e); continue }
        }
      }

      if (upstream.ok) {
        res.writeHead(upstream.status, { "content-type": upstream.headers.get("content-type") || (isStream ? "text/event-stream; charset=utf-8" : "application/json; charset=utf-8") })
        if (upstream.body) { for await (const chunk of upstream.body) res.write(chunk) }
        res.end()
        return
      }

      const txt = await upstream.text().catch(() => "")
      lastStatus = upstream.status; lastText = txt
      const retryable = upstream.status === 429 || upstream.status === 401 || /risk_blocked|quota_exhausted|sign_in_expired|4100404|4100403|3000001/.test(txt)
      if (!retryable) {
        res.writeHead(upstream.status, { "content-type": upstream.headers.get("content-type") || "application/json; charset=utf-8" })
        res.end(txt)
        return
      }
    }
    jsonRes(res, lastStatus, { error: { message: lastText.slice(0, 500), type: "upstream_error" } })
  } catch (e) {
    jsonRes(res, 500, { error: { message: String(e && e.stack || e), type: "server_error" } })
  }
})

server.listen(cfg.port, HOST, () => {
  log("marvis-proxy listening on " + HOST + ":" + cfg.port + " accounts=" + acctKeys().length + " data=" + DATA_DIR)
})