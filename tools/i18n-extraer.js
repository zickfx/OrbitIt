#!/usr/bin/env node
/* Generates desarrollo/cep/shared/locales/es.json and en.json from the definitions, so Spanish and
   English stay exactly what they were and nothing is typed twice:

     label.<id>                 labels of shared/default-config.json
     eclabel.<id>               labels of shared/effectcraft-config.json not already above (EffectCraft beta)
     editkit.<id>               EDITKIT entries OrbitIt adds itself (js/common.js)
     menu.cmd.<id> / menu.<x>   names and sections of shared/ae-menus.json
     action.<id>[.hint|.arg.<key>], group.<id>, context.<key>[.hint], type.<id>, ui.<key>   js/defs.js
     param.<key>                shared/theme-params.json
     host.<slug>                messages of jsx/host.jsx: T("es", "en")

   Keys with any other prefix (app.* for the exe, bridge.*) are written by hand in es.json/en.json
   and kept as they are. The other languages translate en.json and are never touched here.

   node tools/i18n-extraer.js            writes es.json and en.json
   node tools/i18n-extraer.js --check    exits with 1 if they are not up to date (test-i18n.js uses it) */
"use strict";
const fs = require("fs"), path = require("path"), vm = require("vm");

const root = path.resolve(__dirname, "..");
const cep = path.join(root, "desarrollo", "cep");
const dir = path.join(cep, "shared", "locales");
const GENERATED = ["label.", "eclabel.", "editkit.", "menu.", "action.", "group.", "context.", "type.", "param.", "host.", "ui."];
const META = { es: { name: "Español", status: "stable" }, en: { name: "English", status: "stable" } };

const slug = (s) => String(s).toLowerCase().normalize("NFD").replace(/[̀-ͯ]/g, "")
  .replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "").slice(0, 48) || "x";
const readJson = (f) => JSON.parse(fs.readFileSync(f, "utf8").replace(/^﻿/, ""));

function extract() {
  const pairs = [];                    // [key, es, en] in order
  const seen = new Map();              // key → "es\u0000en"
  function add(key, es, en) {
    if (typeof es !== "string" || typeof en !== "string") return;
    let k = key, n = 1;
    while (seen.has(k) && seen.get(k) !== es + "\u0000" + en) k = key + "~" + (++n);
    if (seen.has(k)) return;
    seen.set(k, es + "\u0000" + en);
    pairs.push([k, es, en]);
  }

  // default-config.json labels, by item id
  const def = readJson(path.join(cep, "shared", "default-config.json"));
  (function walk(o) {
    if (Array.isArray(o)) return o.forEach(walk);
    if (!o || typeof o !== "object") return;
    if (o.id && o.label && typeof o.label === "object") add("label." + o.id, o.label.es, o.label.en);
    for (const k of Object.keys(o)) if (k !== "label") walk(o[k]);
  })(def);

  // effectcraft-config.json labels (EffectCraft beta), by item id; a text the other labels already
  // have keeps their key (the exe and the panel find translations by the English text)
  const enTexts = new Set(pairs.map((p) => p[2]));
  const ecDef = readJson(path.join(cep, "shared", "effectcraft-config.json"));
  (function walk(o) {
    if (Array.isArray(o)) return o.forEach(walk);
    if (!o || typeof o !== "object") return;
    if (o.id && o.label && typeof o.label === "object" && !enTexts.has(o.label.en)) { add("eclabel." + o.id, o.label.es, o.label.en); enTexts.add(o.label.en); }
    for (const k of Object.keys(o)) if (k !== "label") walk(o[k]);
  })(ecDef);

  // EDITKIT entries of common.js (loaded as the tests do, outside CEP)
  {
    const g = { console, setTimeout, clearTimeout, setInterval, clearInterval, Buffer, process, URL };
    g.window = g; g.global = g; g.require = require;
    g.__adobe_cep__ = { getSystemPath: () => "file:///" + cep };
    vm.createContext(g);
    vm.runInContext(fs.readFileSync(path.join(cep, "js", "common.js"), "utf8"), g, { filename: "common.js" });
    const O = g.Orbit;
    for (const spec of Object.values(O.i18nSources.ekContexts)) for (const [id, es, en] of spec.items) add("editkit." + id, es, en);
    for (const [id, es, en] of O.i18nSources.ekRows2()) add("editkit." + id, es, en);
    const es = O.editkit.extras(true), en = O.editkit.extras(false);
    es.forEach((x, i) => { add("editkit." + x.id, x.label, en[i].label); add("editkit.group." + slug(en[i].group), x.group, en[i].group); });
  }

  // ae-menus.json
  const menus = readJson(path.join(cep, "shared", "ae-menus.json"));
  (function walk(o, parentKey) {
    if (Array.isArray(o)) return o.forEach((x) => walk(x, parentKey));
    if (!o || typeof o !== "object") return;
    if (typeof o.es === "string" && typeof o.en === "string") {
      add(typeof o.id === "number" ? "menu.cmd." + o.id : parentKey === "section" ? "menu.section." + slug(o.en) : "menu." + slug(o.en), o.es, o.en);
    }
    for (const k of Object.keys(o)) walk(o[k], k);
  })(menus.menus, "");

  // defs.js
  const ctx = { window: {} };
  vm.createContext(ctx);
  vm.runInContext(fs.readFileSync(path.join(cep, "js", "defs.js"), "utf8"), ctx, { filename: "defs.js" });
  const D = ctx.window.Defs;
  for (const a of D.ACTIONS) {
    add("action." + a.id, a.es, a.en);
    if (a.hint) add("action." + a.id + ".hint", a.hint.es, a.hint.en);
    for (const arg of a.args || []) add("action." + a.id + ".arg." + arg.key, arg.es, arg.en);
  }
  for (const [k, g] of Object.entries(D.ACTION_GROUPS)) add("group." + k, g.es, g.en);
  for (const c of D.CONTEXTS) { add("context." + c.key, c.es, c.en); if (c.hint) add("context." + c.key + ".hint", c.hint.es, c.hint.en); }
  for (const [k, t] of Object.entries(D.TYPES)) add("type." + k, t.es, t.en);

  // theme-params.json
  const tp = readJson(path.join(cep, "shared", "theme-params.json"));
  for (const [k, p] of Object.entries(tp.params || {})) add("param." + k, p.es, p.en);

  // host.jsx messages
  const host = fs.readFileSync(path.join(cep, "jsx", "host.jsx"), "utf8");
  const re = /\bT\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\)/g;
  let m;
  while ((m = re.exec(host))) add("host." + slug(JSON.parse('"' + m[2] + '"')), JSON.parse('"' + m[1] + '"'), JSON.parse('"' + m[2] + '"'));

  // panel strings
  for (const [k, v] of Object.entries(D.STRINGS)) add("ui." + k, v[0], v[1]);
  return pairs;
}

function build(code, pairs, current) {
  const strings = {};
  for (const [k, es, en] of pairs) strings[k] = code === "es" ? es : en;
  const kept = (current && current.strings) || {};
  for (const k of Object.keys(kept)) if (!GENERATED.some((p) => k.startsWith(p)) || k.includes("#")) strings[k] = kept[k];
  return { _meta: Object.assign({}, META[code], current && current._meta), strings };
}

const pairs = extract();
const check = process.argv.includes("--check");
let stale = [];
fs.mkdirSync(dir, { recursive: true });
for (const code of ["es", "en"]) {
  const file = path.join(dir, code + ".json");
  const current = fs.existsSync(file) ? readJson(file) : null;
  const text = JSON.stringify(build(code, pairs, current), null, 2) + "\n";
  if (check) { if (!fs.existsSync(file) || fs.readFileSync(file, "utf8") !== text) stale.push(code + ".json"); }
  else fs.writeFileSync(file, text);
}
if (check && stale.length) { console.error("Sin actualizar: " + stale.join(", ") + " → node tools/i18n-extraer.js"); process.exit(1); }
console.log(`${check ? "Al día" : "Escritos"}: es.json y en.json (${pairs.length} claves generadas)`);
