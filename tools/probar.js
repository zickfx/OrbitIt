#!/usr/bin/env node
/* Runs only the tests affected by what changed since the last run that passed.

   node tools/probar.js            changes since the last pass (commits + uncommitted files)
   node tools/probar.js --desde X  changes since git ref X
   node tools/probar.js --todo     everything (before publishing an improvement)
   node tools/probar.js --lista    only says what it would run

   - Node tests: each one declares below the files it depends on. A changed file that no rule
     covers runs everything, so a missing rule costs time, never a missed test.
   - App (C#): if desarrollo/nativo (or the shared data the exe embeds) changed, builds Release and
     renders the scenes (OrbitIt.exe --render) and lists the images that differ from the last pass, so
     only those need a look, and the labels that only fit with "…". Code or data that draws the wheel
     renders every language (the change shows in all of them); C# that doesn't draw (NO_DRAW) only es and en.
   - Languages: a changed shared/locales/<code>.json runs test-i18n.js for that language only (all of
     them when en.json changes, it is the reference) and renders the scenes in that language only.
   - The last pass is kept in desarrollo/pruebas/.ultimo-ok (not in git). */
"use strict";
const fs = require("fs"), path = require("path"), cp = require("child_process"), crypto = require("crypto");

const root = path.resolve(__dirname, "..");
const okFile = path.join(root, "desarrollo", "pruebas", ".ultimo-ok");
const nodeDir = path.join(root, "desarrollo", "pruebas", "node");
const args = process.argv.slice(2), has = (f) => args.includes(f);
const arg = (f) => { const i = args.indexOf(f); return i >= 0 ? args[i + 1] : null; };

const CEP = "desarrollo/cep/", NODE = "desarrollo/pruebas/node/", NAT = "desarrollo/nativo/";
// test → files (prefixes) it depends on. Keep in step with what each test loads.
const TESTS = {
  "test-host.js": [CEP + "jsx/", NODE + "mock.js"],
  "test-reverse.js": [CEP + "jsx/", NODE + "mock.js"],
  "test-keys-move.js": [CEP + "jsx/", NODE + "mock.js"],
  "test-es3.js": [CEP + "jsx/"],
  "test-migrate.js": [CEP + "js/common.js", NODE + "fixtures/"],
  "test-migrate-ek.js": [CEP + "js/common.js", CEP + "shared/default-config.json", CEP + "shared/icons.json"],
  "test-editkit-bus.js": [CEP + "js/common.js"],
  "test-editkit-shapes.js": [CEP + "js/common.js"],
  "test-editkit-api.js": [CEP + "js/common.js"],
  "test-editkit-install.js": [CEP + "js/updates.js", CEP + "js/common.js", CEP + "shared/default-config.json"],
  "test-backups.js": [CEP + "js/common.js"],
  "test-patches.js": [CEP + "js/boot.js", CEP + "js/updates.js", CEP + "js/common.js", CEP + "shared/services.json"],
  "test-update-brake.js": [CEP + "js/updates.js", CEP + "js/common.js", CEP + "shared/services.json"],
  "test-error-reports.js": [CEP + "js/updates.js", CEP + "js/common.js"],
  "test-fragile.js": [CEP + "js/boot.js", CEP + "js/updates.js", CEP + "js/common.js", CEP + "shared/services.json"],
  "test-updates.js": [CEP + "js/updates.js", CEP + "js/common.js", CEP + "CSXS/", CEP + "shared/services.json", "tools/make-update.js", "tools/signing.json"],
  // es/en are generated from the definitions, so those count too
  "test-i18n.js": [CEP + "shared/locales/", CEP + "js/i18n.js", "tools/i18n-extraer.js", CEP + "js/defs.js", CEP + "js/common.js", CEP + "jsx/",
    CEP + "shared/default-config.json", CEP + "shared/ae-menus.json", CEP + "shared/theme-params.json", NODE + "mock.js"],
};
const LOCALES = CEP + "shared/locales/";
// shared data inside the exe (embedded resources) or read by it: the wheel must be checked again
const NATIVE_DATA = [CEP + "shared/default-config.json", CEP + "shared/theme-params.json", CEP + "shared/icons.json", CEP + "shared/synonyms.json", LOCALES];
// files no test reads: changing them runs nothing (docs, the panel UI, tools with their own checks)
const NO_TESTS = [/\.md$/i, /^\.gitignore$/, /^desarrollo\/pruebas\/\.ultimo-ok$/, /^tools\/(feedback-worker|updates-repo)\//, /^tools\/probar\.js$/,
  new RegExp("^" + CEP + "(index\\.html|bridge\\.html|css/|img/|js/editor\\.js|js/defs\\.js|js/bridge\\.js|shared/(ae-menus|synonyms|theme-params|effectcraft-menus)\\.json)"), /^tools\/(effectcraft-menus\.py|reiniciar-orbitit\.js)$/,
  new RegExp("^" + CEP + "bin/"), /^desarrollo\/pruebas\/[^/]+\.jsx$/];

// C# that doesn't draw the wheel: building it and the es/en scenes are enough. Program.cs too, unless
// the change touches the test render (--render, --lang, SceneRenderer).
const NO_DRAW = ["Bridge.cs", "InputHook.cs", "Tray.cs", "Log.cs", "Native.cs", "Program.cs", "EffectCraft.cs"];
// EffectCraft (beta) menus: embedded in the exe, but they never reach the AE wheel or its scenes
const EC_DATA = CEP + "shared/effectcraft-config.json";
function drawsWheel(f, base) {
  const name = path.basename(f);
  if (!NO_DRAW.includes(name)) return true;
  if (name !== "Program.cs") return false;
  try { return /render|--lang|SceneRenderer/i.test(git(["diff", base, "--", f])); } catch (e) { return true; }
}

const git = (a) => cp.execFileSync("git", a, { cwd: root, encoding: "utf8" }).trim();
function changed() {
  const base = arg("--desde") || (fs.existsSync(okFile) ? fs.readFileSync(okFile, "utf8").trim() : "");
  if (!base) return null;
  try { git(["cat-file", "-e", base + "^{commit}"]); } catch (e) { return null; }
  const files = new Set(git(["diff", "--name-only", base]).split("\n").filter(Boolean));
  const st = cp.execFileSync("git", ["status", "--porcelain", "-uall", "-z"], { cwd: root, encoding: "utf8" }).split("\0");
  for (let i = 0; i < st.length; i++) {
    if (!st[i]) continue;
    if (/^R|^C/.test(st[i])) i++;          // a rename is followed by its old name
    files.add(st[i].slice(3));
  }
  return { base, files: [...files].map((f) => f.replace(/\\/g, "/")) };
}

const ch = has("--todo") ? null : changed();
let nodeTests, native, langs = ["es", "en"], i18nArgs = [];
const allLangs = () => fs.readdirSync(path.join(root, LOCALES)).filter((n) => n.endsWith(".json")).map((n) => n.replace(/\.json$/, ""));
if (!ch) {
  nodeTests = Object.keys(TESTS); native = true; langs = allLangs();
  console.log(has("--todo") ? "Todo (--todo)" : "Sin una pasada anterior registrada: se prueba todo");
} else {
  const set = new Set(); native = false; const unknown = [];
  let code = false, draws = false; const locs = new Set();
  for (const f of ch.files) {
    if (f.startsWith(NAT)) { native = code = true; if (drawsWheel(f, ch.base)) draws = true; continue; }
    if (f === EC_DATA) { native = code = true; continue; }
    if (f.startsWith(LOCALES)) { if (f.endsWith(".json")) locs.add(path.basename(f, ".json")); }
    else if (NATIVE_DATA.some((p) => f.startsWith(p))) native = code = draws = true;
    if (f.startsWith(LOCALES)) { native = true; set.add("test-i18n.js"); continue; }
    if (f.startsWith(NODE)) { const t = path.basename(f); if (TESTS[t]) { set.add(t); continue; } }
    const hit = Object.keys(TESTS).filter((t) => TESTS[t].some((p) => f.startsWith(p)));
    if (hit.length) { hit.forEach((t) => set.add(t)); continue; }
    if (NO_TESTS.some((r) => r.test(f))) continue;
    unknown.push(f);
  }
  if (unknown.length) { console.log("Sin regla para: " + unknown.join(", ") + " → se prueba todo"); Object.keys(TESTS).forEach((t) => set.add(t)); }
  nodeTests = Object.keys(TESTS).filter((t) => set.has(t));
  // test-i18n only for the languages that changed, unless something else asked for it (then all)
  const i18nOnlyLocales = set.has("test-i18n.js") && ch.files.every((f) => f.startsWith(LOCALES) || !TESTS["test-i18n.js"].some((p) => f.startsWith(p)));
  if (i18nOnlyLocales && !locs.has("en") && !unknown.length) i18nArgs = [...locs].map((c) => path.join(root, LOCALES, c + ".json"));
  // scenes: every language when what draws the wheel (or en.json, the reference) changed; else es + en
  // when the app changed, plus the languages whose texts changed
  langs = code ? ["es", "en"] : [];
  if (draws || locs.has("en")) langs = allLangs();
  else for (const c of locs) if (!langs.includes(c) && fs.existsSync(path.join(root, LOCALES, c + ".json"))) langs.push(c);
  if (native && !langs.length) langs = ["es", "en"];
  console.log(`Cambios desde ${ch.base.slice(0, 8)}: ${ch.files.length} archivo(s)`);
}
console.log("Pruebas node: " + (nodeTests.join(", ") || "ninguna") + (i18nArgs.length ? " (idiomas: " + i18nArgs.map((f) => path.basename(f, ".json")).join(", ") + ")" : "") +
  "\nApp (compilar + escenas): " + (native ? "sí (" + langs.join(", ") + ")" : "no"));
if (has("--lista")) process.exit(0);

const t0 = Date.now(); let failed = [];
for (const t of nodeTests) {
  const s = Date.now();
  const r = cp.spawnSync(process.execPath, [t].concat(t === "test-i18n.js" ? i18nArgs : []), { cwd: nodeDir, encoding: "utf8" });
  const ok = r.status === 0;
  console.log(`${ok ? "OK " : "FALLA"} ${t} (${Date.now() - s} ms)`);
  if (!ok) { failed.push(t); process.stdout.write((r.stdout || "") + (r.stderr || "")); }
}

if (native && process.platform === "win32" && !failed.length) {
  const src = path.join(root, "desarrollo", "nativo", "src");
  const b = cp.spawnSync("dotnet", ["build", "-c", "Release", "--nologo", "-v", "q"], { cwd: src, encoding: "utf8" });
  if (b.status !== 0) { failed.push("compilar"); process.stdout.write(b.stdout + b.stderr); }
  else {
    const exe = path.join(src, "bin", "Release", "net48", "OrbitIt.exe");
    const out = path.join(root, "desarrollo", "pruebas", "render-ultimo"), ok = path.join(root, "desarrollo", "pruebas", "render-ok");
    fs.rmSync(out, { recursive: true, force: true });
    for (const lang of langs) {
      const r = cp.spawnSync(exe, ["--render", path.join(out, lang), "--lang", lang], { encoding: "utf8" });
      if (r.status !== 0) { failed.push("escenas " + lang); process.stdout.write((r.stdout || "") + (r.stderr || "")); }
      const report = path.join(out, lang, "labels.txt");   // written by the renderer: labels cut with "…"
      if (fs.existsSync(report) && fs.readFileSync(report, "utf8").trim()) { console.log(`Textos que no caben (${lang}):\n` + fs.readFileSync(report, "utf8")); }
    }
    const hash = (f) => crypto.createHash("sha1").update(fs.readFileSync(f)).digest("hex");
    const diff = [];
    (function walk(d, rel) {
      if (!fs.existsSync(d)) return;
      for (const n of fs.readdirSync(d)) {
        const f = path.join(d, n), r = rel ? rel + "/" + n : n;
        if (fs.statSync(f).isDirectory()) walk(f, r);
        else if (n.endsWith(".png")) { const o = path.join(ok, r); if (!fs.existsSync(o) || hash(o) !== hash(f)) diff.push(r); }
      }
    })(out, "");
    // a language seen for the first time has nothing to compare with: one line, not every image
    const fresh = langs.filter((l) => !fs.existsSync(path.join(ok, l)));
    const shown = diff.filter((d) => !fresh.includes(d.split("/")[0]));
    for (const l of fresh) console.log(`Escenas de ${l}: primera vez (${diff.filter((d) => d.startsWith(l + "/")).length}), quedan como referencia`);
    console.log(shown.length ? `Escenas que cambiaron (${shown.length}), revisar en ${ok}:\n  ` + shown.join("\n  ") : "Escenas: sin cambios visuales" + (fresh.length ? " en el resto" : ""));
    // the rendered languages replace theirs in render-ok; the others stay as they were
    if (!failed.length) {
      fs.mkdirSync(ok, { recursive: true });
      for (const lang of langs) { fs.rmSync(path.join(ok, lang), { recursive: true, force: true }); if (fs.existsSync(path.join(out, lang))) fs.renameSync(path.join(out, lang), path.join(ok, lang)); }
      fs.rmSync(out, { recursive: true, force: true });
    }
  }
} else if (native && process.platform !== "win32") console.log("App: solo se compila en Windows (omitida)");

console.log(`\n${failed.length ? "FALLÓ: " + failed.join(", ") : "Todo bien"} en ${((Date.now() - t0) / 1000).toFixed(1)} s`);
if (failed.length) process.exit(1);
try { fs.writeFileSync(okFile, git(["rev-parse", "HEAD"]) + "\n"); } catch (e) { }
