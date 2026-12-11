/* Languages (shared/locales): es/en exactly as the definitions, and every other language checked
   against en.json. With file arguments (tools/probar.js passes the locales that changed) it only
   checks those languages, unless en.json is among them: it is the reference, so then all of them.

   node test-i18n.js                      everything
   node test-i18n.js .../locales/fr.json  only French (plus the es/en checks, which are quick) */
"use strict";
const assert = require("assert"), fs = require("fs"), path = require("path"), vm = require("vm"), cp = require("child_process");
const root = path.resolve(__dirname, "../../..");
const cep = path.join(root, "desarrollo", "cep");
const dir = path.join(cep, "shared", "locales");
const I = require(path.join(cep, "js", "i18n.js"));
const read = (f) => JSON.parse(fs.readFileSync(f, "utf8").replace(/^﻿/, ""));

let errors = 0, warnings = 0;
const fail = (m) => { errors++; console.log("ERROR  " + m); };
const warn = (m) => { warnings++; console.log("aviso  " + m); };

// 1) es.json and en.json are what tools/i18n-extraer.js generates from the definitions
{
  const r = cp.spawnSync(process.execPath, [path.join(root, "tools", "i18n-extraer.js"), "--check"], { encoding: "utf8" });
  if (r.status !== 0) fail((r.stderr || r.stdout).trim());
}

I.load(dir);
const all = Object.keys(I.locales);
const en = I.locales.en.strings;

// 2) Spanish and English read exactly as before: S(k) = STRINGS[k][0|1], L(o) = o[lang] || o.en
{
  const ctx = { window: {} };
  vm.createContext(ctx);
  vm.runInContext(fs.readFileSync(path.join(cep, "js", "defs.js"), "utf8"), ctx);
  const D = ctx.window.Defs;
  for (const [k, v] of Object.entries(D.STRINGS)) {
    assert.strictEqual(I.t("ui." + k, "es"), v[0], "ui." + k + " es");
    assert.strictEqual(I.t("ui." + k, "en"), v[1], "ui." + k + " en");
  }
  const objs = [];
  for (const a of D.ACTIONS) { objs.push(["action." + a.id, a]); if (a.hint) objs.push(["action." + a.id + ".hint", a.hint]); for (const g of a.args || []) objs.push(["action." + a.id + ".arg." + g.key, g]); }
  for (const [k, g] of Object.entries(D.ACTION_GROUPS)) objs.push(["group." + k, g]);
  for (const c of D.CONTEXTS) { objs.push(["context." + c.key, c]); if (c.hint) objs.push(["context." + c.key + ".hint", c.hint]); }
  for (const [k, t] of Object.entries(D.TYPES)) objs.push(["type." + k, t]);
  for (const [key, o] of objs) {
    for (const code of ["es", "en"]) {
      assert.strictEqual(I.label(o, code), o[code], key + " " + code);
      assert.strictEqual(I.label(Object.assign({ _k: key }, o), code), o[code], key + " " + code + " (con clave)");
      assert.strictEqual(I.t(key, code), o[code], key + " " + code + " en el locale");
    }
  }
  // every label of default-config.json, as the exe and the panel resolve it
  (function walk(o) {
    if (Array.isArray(o)) return o.forEach(walk);
    if (!o || typeof o !== "object") return;
    if (o.label && typeof o.label === "object") for (const code of ["es", "en"]) assert.strictEqual(I.label(o.label, code), o.label[code], "default-config " + o.id);
    for (const k of Object.keys(o)) if (k !== "label") walk(o[k]);
  })(read(path.join(cep, "shared", "default-config.json")));
}

// 3) language codes from After Effects and the fallback chain
assert.strictEqual(I.normalize("es_ES"), "es");
assert.strictEqual(I.normalize("en_US"), "en");
assert.strictEqual(I.normalize("xx_YY"), "en");
assert.strictEqual(I.normalize(""), "en");
for (const [ae, want] of [["pt_BR", "pt-BR"], ["fr_FR", "fr"], ["de_DE", "de"], ["it_IT", "it"], ["ja_JP", "ja"], ["ko_KR", "ko"], ["zh_CN", "zh-CN"], ["zh_TW", "zh-CN"]])
  if (all.includes(want)) assert.strictEqual(I.normalize(ae), want, ae);
assert.deepStrictEqual(I.chain("pt-BR").slice(-2), ["en", "es"]);

// 4) reverse lookup: a user's {es, en} label and host.jsx messages in another language (synthetic locale)
{
  const saved = I.locales;
  const dupKey = I.keyOfEn("Duplicate");   // the first key with that English text (wheel labels come first)
  assert.ok(dupKey, "Duplicate tiene clave");
  I.use({ en: saved.en, es: saved.es, xx: { meta: { name: "X", status: "beta" }, strings: { [dupKey]: "Dupl-X", [dupKey + "#short"]: "D-X", "host.open-a-composition-first": "Comp-X" } } });
  assert.strictEqual(I.label({ es: "Duplicar", en: "Duplicate" }, "xx"), "Dupl-X", "etiqueta guardada {es,en} se traduce por su inglés");
  assert.strictEqual(I.shortLabel({ es: "Duplicar", en: "Duplicate" }, "xx"), "D-X", "#short de la etiqueta");
  assert.strictEqual(I.shortLabel({ es: "Duplicar", en: "Duplicate", xx: "Mi copia" }, "xx"), null, "etiqueta propia: sin #short");
  assert.strictEqual(I.shortLabel({ es: "Duplicar", en: "Duplicate" }, "en"), null, "el #short de otro idioma no se usa");
  assert.strictEqual(I.label({ es: "Mío", en: "Mine" }, "xx"), "Mine", "sin traducción: inglés");
  assert.strictEqual(I.t("ui.tabMenus", "xx"), saved.en.strings["ui.tabMenus"], "clave sin traducir: inglés");
  const table = I.hostTable("xx");
  assert.strictEqual(table["Open a composition first"], "Comp-X");
  const { build } = require("./mock");
  const A = build(path.resolve(__dirname, "../../cep/jsx/host.jsx"));   // argv here are languages, not a host file
  A.OrbitIt.setLang("xx", table);
  const r = A.runJSON({ type: "action", action: "duplicate" });
  assert.ok(!r.ok && r.msg === "Comp-X", "host.jsx responde traducido: " + r.msg);
  A.OrbitIt.setLang("es", {});
  assert.strictEqual(A.runJSON({ type: "action", action: "duplicate" }).msg, "Abre una composición");
  I.use(saved);
}

// 5) each language against en.json
const args = process.argv.slice(2).map((a) => path.basename(a).replace(/\.json$/i, ""));
const only = args.length && !args.includes("en") ? args.filter((c) => all.includes(c)) : all;
const PH = /\{\d+\}|%[sn]/g, TAG = /<\/?[a-z][^>]*>/i;
const ph = (s) => (String(s).match(PH) || []).sort().join(" ");
for (const code of only) {
  const L = I.locales[code], s = L.strings;
  if (!L.meta.name) fail(code + ": _meta.name vacío");
  if (!["stable", "beta", "internal"].includes(L.meta.status)) fail(code + ": _meta.status debe ser stable, beta o internal");
  if (code === "es" || code === "en") continue;
  const missing = Object.keys(en).filter((k) => !k.includes("#") && !(k in s));
  if (missing.length) warn(`${code}: faltan ${missing.length} claves (se usa el inglés), p. ej. ${missing.slice(0, 4).join(", ")}`);
  for (const [k, v] of Object.entries(s)) {
    const base = k.split("#")[0];
    if (!(base in en)) { fail(`${code}: clave que no existe en en.json: ${k}`); continue; }
    if (typeof v !== "string" || !v.trim()) { fail(`${code}: ${k} vacío`); continue; }
    if (ph(v) !== ph(en[base])) fail(`${code}: ${k} cambia los marcadores (${ph(en[base]) || "ninguno"} → ${ph(v) || "ninguno"})`);
    if (TAG.test(v) && !TAG.test(en[base])) fail(`${code}: ${k} lleva HTML`);
    if (k.endsWith("#short") && v.length >= (s[base] || en[base]).length) fail(`${code}: ${k} no es más corto que el normal`);
  }
  // 6) panel texts much longer than the English ones (over ~140% and 4+ characters more, unless they have a
  //    "#short"): a list to review, not an error. A Chinese/Japanese/Korean character counts as ~1.8 Latin ones.
  const long = Object.keys(en).filter((k) => k.startsWith("ui.") && !k.includes("#") && typeof s[k] === "string" && !s[k + "#short"])
    .map((k) => ({ k, r: width(s[k]) / width(en[k]), d: width(s[k]) - width(en[k]) }))
    .filter((x) => x.r > 1.4 && x.d >= 4);
  if (long.length) warn(`${code}: ${long.length} textos del panel mucho más largos que en inglés (revisar): ` +
    long.map((x) => `${x.k.slice(3)} ${Math.round(x.r * 100)}%`).join(", "));
}
function width(t) { let w = 0; for (const ch of t) w += /[ᄀ-ᇿ　-鿿가-힯＀-｠]/.test(ch) ? 1.8 : 1; return w; }
console.log(`idiomas OK (${only.join(", ")}): ${errors} errores, ${warnings} avisos`);
if (errors) process.exit(1);
