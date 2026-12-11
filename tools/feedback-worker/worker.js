/* OrbitIt — suggestion box (Cloudflare Worker).

   POST /v1/feedback  { product:"orbitit", type (idea|bug|comment|crash: automatic error report), message, contact?, website?, pluginVersion, host, language, diagnostics? }
   → 202 { ok:true, id }   The message is posted to Discord through the DISCORD_WEBHOOK_URL secret,
   which never ships inside the extension. "website" is a honeypot: bots fill it, people don't.

   POST /v1/ping  { product:"orbitit", id (20 hex, random per install), version, channel, ae, os, language,
                    opens, runs, errors (since the last count) }  → 202. Anonymous usage count, at most once a
                    day per install, only with the user's permission. Stored in D1 (binding STATS, schema.sql).
   Every Monday (cron) a summary goes to Discord: active installs per OrbitIt and After Effects version
   and errors per 1000 openings of the wheel on each After Effects version. */

const TYPES = { idea: "💡 Idea", bug: "🐞 Error", comment: "💬 Comentario", crash: "💥 Error automático" };
const COLORS = { idea: 0x9a7cff, bug: 0xff5c6c, comment: 0x5ab0ff, crash: 0xff9f43 };
const LIMIT_PER_HOUR = 6;
const LIMIT_NEW_INSTALLS_PER_HOUR = 20;   // ping is anonymous (no key that could be kept secret in an open, distributed plugin); cap how many NEW install ids one IP can create, to bound D1 row flooding and stat forgery
const recent = new Map();        // per-isolate rate limit (best effort; add a KV/RateLimit binding for more)
const recentPings = new Map();   // same, for new install ids seen from one IP

function ipLimited(map, ip, limit) {
  const now = Date.now(), times = (map.get(ip) || []).filter((t) => now - t < 3600e3);
  if (times.length >= limit) return true;
  times.push(now); map.set(ip, times);
  return false;
}

const json = (status, body) => new Response(JSON.stringify(body), {
  status,
  headers: { "Content-Type": "application/json", "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Headers": "Content-Type" },
});
const clip = (v, n) => String(v == null ? "" : v).replace(/[\u0000-\u0008\u000b-\u001f]/g, "").trim().slice(0, n);
const noPing = (s) => s.replace(/@(everyone|here)/gi, "@​$1").replace(/<@[!&]?\d+>/g, "@…");

const num = (v) => Math.max(0, Math.min(100000, Math.floor(Number(v) || 0)));
const tag = (v, n) => clip(v, n).replace(/[^\w .+\-]/g, "") || "?";
async function ping(request, env) {
  if (!env.STATS) return json(503, { ok: false, error: "unconfigured" });
  if (Number(request.headers.get("content-length") || 0) > 2000) return json(413, { ok: false, error: "tooBig" });
  let p;
  try { p = await request.json(); } catch (e) { return json(400, { ok: false, error: "badJson" }); }
  if (!p || p.product !== "orbitit" || !/^[0-9a-f]{20}$/.test(p.id || "")) return json(400, { ok: false, error: "badRequest" });
  const now = Date.now(), day = new Date(now).toISOString().slice(0, 10);
  const v = tag(p.version, 20), ae = tag(String(p.ae || "").split(".").slice(0, 2).join("."), 12);   // 25.0.1x23 → 25.0
  const opens = num(p.opens), runs = num(p.runs), errors = num(p.errors);
  const prev = await env.STATS.prepare("SELECT last FROM installs WHERE id = ?").bind(p.id).first();
  if (prev && now - prev.last < 12 * 3600e3) return json(202, { ok: true });          // already counted today
  // A known install updates its own row (self-limited above); a NEW id is what an attacker would cycle
  // to flood the table or forge counts, so bound new ids per source IP.
  if (!prev && ipLimited(recentPings, request.headers.get("cf-connecting-ip") || "?", LIMIT_NEW_INSTALLS_PER_HOUR)) return json(429, { ok: false, error: "rateLimited" });
  await env.STATS.batch([
    env.STATS.prepare("INSERT INTO installs (id, first, last, version, channel, ae, os, language, opens, runs, errors) VALUES (?1, ?2, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10) " +
      "ON CONFLICT(id) DO UPDATE SET last = ?2, version = ?3, channel = ?4, ae = ?5, os = ?6, language = ?7, opens = opens + ?8, runs = runs + ?9, errors = errors + ?10")
      .bind(p.id, now, v, tag(p.channel, 10), ae, tag(p.os, 40), tag(p.language, 10), opens, runs, errors),
    env.STATS.prepare("INSERT INTO daily (day, version, ae, pings, opens, runs, errors) VALUES (?1, ?2, ?3, 1, ?4, ?5, ?6) " +
      "ON CONFLICT(day, version, ae) DO UPDATE SET pings = pings + 1, opens = opens + ?4, runs = runs + ?5, errors = errors + ?6")
      .bind(day, v, ae, opens, runs, errors),
  ]);
  return json(202, { ok: true });
}

/** Text of the weekly summary (last 7 days). */
async function summary(env) {
  const since = Date.now() - 7 * 86400e3, sinceDay = new Date(since).toISOString().slice(0, 10);
  const total = await env.STATS.prepare("SELECT COUNT(*) AS n FROM installs WHERE last >= ?").bind(since).first();
  const fresh = await env.STATS.prepare("SELECT COUNT(*) AS n FROM installs WHERE first >= ?").bind(since).first();
  const byV = (await env.STATS.prepare("SELECT version, COUNT(*) AS n FROM installs WHERE last >= ? GROUP BY version ORDER BY n DESC LIMIT 10").bind(since).all()).results || [];
  const byAe = (await env.STATS.prepare("SELECT i.ae AS ae, COUNT(*) AS n FROM installs i WHERE i.last >= ? GROUP BY i.ae ORDER BY n DESC LIMIT 10").bind(since).all()).results || [];
  const health = (await env.STATS.prepare("SELECT ae, SUM(opens) AS opens, SUM(errors) AS errors FROM daily WHERE day >= ? GROUP BY ae").bind(sinceDay).all()).results || [];
  const h = Object.fromEntries(health.map((r) => [r.ae, r]));
  const lines = ["**Activos (7 días):** " + (total ? total.n : 0) + " · **nuevos:** " + (fresh ? fresh.n : 0), "", "**Por versión de OrbitIt**"];
  for (const r of byV) lines.push("• " + r.version + ": " + r.n);
  lines.push("", "**Por After Effects** (instalaciones · aperturas · errores por 1000 aperturas)");
  for (const r of byAe) {
    const x = h[r.ae] || { opens: 0, errors: 0 };
    const rate = x.opens ? (1000 * x.errors / x.opens).toFixed(1) : (x.errors ? "∞" : "0");
    lines.push("• AE " + r.ae + ": " + r.n + " · " + x.opens + " · " + rate + (x.opens && x.errors * 1000 / x.opens > 5 ? " ⚠️" : ""));
  }
  return lines.join("\n").slice(0, 3900);
}
async function postSummary(env) {
  if (!env.STATS || !env.DISCORD_WEBHOOK_URL) return;
  await fetch(env.DISCORD_WEBHOOK_URL, {
    method: "POST", headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ username: "OrbitIt · Estadísticas", allowed_mentions: { parse: [] }, embeds: [{ title: "📊 Resumen semanal", description: await summary(env), color: 0x50c878, timestamp: new Date().toISOString() }] }),
  });
}

export default {
  async scheduled(event, env, ctx) { ctx.waitUntil(postSummary(env)); },
  async fetch(request, env) {
    const url = new URL(request.url);
    if (request.method === "OPTIONS") return json(204, {});
    if (url.pathname === "/v1/ping") return request.method === "POST" ? ping(request, env) : json(405, { ok: false, error: "method" });
    if (url.pathname !== "/v1/feedback") return json(404, { ok: false, error: "notFound" });
    if (request.method !== "POST") return json(405, { ok: false, error: "method" });
    if (!env.DISCORD_WEBHOOK_URL) return json(503, { ok: false, error: "unconfigured" });
    if (Number(request.headers.get("content-length") || 0) > 16000) return json(413, { ok: false, error: "tooBig" });

    let p;
    try { p = await request.json(); } catch (e) { return json(400, { ok: false, error: "badJson" }); }
    if (!p || p.product !== "orbitit" || !TYPES[p.type]) return json(400, { ok: false, error: "badRequest" });
    if (p.website) return json(202, { ok: true, id: "ok" });                   // honeypot: pretend it worked
    const message = clip(p.message, 1200);
    if (message.length < 10) return json(400, { ok: false, error: "tooShort" });

    const ip = request.headers.get("cf-connecting-ip") || "?";
    if (ipLimited(recent, ip, LIMIT_PER_HOUR)) return json(429, { ok: false, error: "rateLimited" });

    const now = Date.now();
    const id = "OI-" + now.toString(36).toUpperCase().slice(-6);
    const fields = [
      { name: "Versión", value: clip(p.pluginVersion, 20) || "?", inline: true },
      { name: "Programa", value: clip(p.host, 60) || "?", inline: true },
      { name: "Idioma", value: clip(p.language, 10) || "?", inline: true },
    ];
    const contact = clip(p.contact, 120);
    if (contact) fields.push({ name: "Contacto", value: noPing(contact) });
    const diag = p.type === "bug" || p.type === "crash" ? clip(p.diagnostics, 3500) : "";
    if (diag) fields.push({ name: "Registro", value: "```\n" + diag.replace(/```/g, "ˋˋˋ").slice(-1000) + "\n```" });

    const res = await fetch(env.DISCORD_WEBHOOK_URL, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        username: "OrbitIt · Sugerencias",
        allowed_mentions: { parse: [] },
        embeds: [{ title: TYPES[p.type] + " · " + id, description: noPing(message), color: COLORS[p.type], fields, timestamp: new Date(now).toISOString() }],
      }),
    });
    if (!res.ok) return json(502, { ok: false, error: "discord" });
    return json(202, { ok: true, id });
  },
};
