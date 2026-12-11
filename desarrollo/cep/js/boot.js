/* OrbitIt — boot loader and hot fixes ("arreglos en caliente").

   A hot fix replaces some files of one OrbitIt version without a new version: the bridge downloads
   it (js/updates.js › applyPatches) into %APPDATA%\OrbitIt\patches\<version>\<seq>\ and writes
   patches\active.json { entry, sig }. "entry" is the patch exactly as published (a JSON string)
   and "sig" its Ed25519 signature, made with ZickFX's private key (tools/make-patch.js); the public
   key is below. The extension folder is never touched, so Adobe's signature stays valid.

   Every page loads its CSS and scripts through this file. On each load the signature and the
   SHA-256 of every patched file are checked again: if anything doesn't match, or the patch is for
   another version, the files that shipped with this version are used. This file itself can't be
   patched (it is what decides), and it only uses Node's fs, path and crypto. */
(function (global) {
  "use strict";
  const PUBLIC_KEY = "MCowBQYDK2VwAyEAB4NLI5d+pZ/aEMm2nWB5kGyJaWasnCXZDitM8MbukQY=";   // Ed25519, SPKI DER, base64
  const req = global.cep_node ? global.cep_node.require : global.require;
  const fs = req("fs"), path = req("path"), os = req("os"), crypto = req("crypto");
  const cep = global.__adobe_cep__;

  function extensionPath() {
    let p = decodeURI(cep.getSystemPath("extension")).replace(/^file:\/{2,3}/, "");
    if (process.platform === "win32") p = p.replace(/^\/([A-Za-z]:)/, "$1");
    return path.normalize(p);
  }
  const root = extensionPath();
  const dataDir = process.platform === "win32"
    ? path.join(process.env.APPDATA || path.join(os.homedir(), "AppData", "Roaming"), "OrbitIt")
    : path.join(os.homedir(), "Library", "Application Support", "OrbitIt");
  const patchDir = path.join(dataDir, "patches");

  function bundledVersion() {
    try { return /version:\s*"([\d.]+)"/.exec(fs.readFileSync(path.join(root, "js", "common.js"), "utf8"))[1]; } catch (e) { return ""; }
  }
  /** The patch entry if its signature is good, else null. */
  function verifyEntry(entryText, sig) {
    try {
      const key = crypto.createPublicKey({ key: Buffer.from(PUBLIC_KEY, "base64"), format: "der", type: "spki" });
      if (!crypto.verify(null, Buffer.from(String(entryText), "utf8"), key, Buffer.from(String(sig), "base64"))) return null;
      const e = JSON.parse(entryText);
      return e && e.product === "com.orbitit" && typeof e.version === "string" && e.seq > 0 && e.files && typeof e.files === "object" ? e : null;
    } catch (e) { return null; }
  }
  const SAFE_REL = /^(js|css|jsx|shared|bin)\/[A-Za-z0-9._\-\/]+$/;
  function safeRel(rel) { return SAFE_REL.test(rel) && rel.split("/").every((p) => p && p !== "." && p !== "..") && rel !== "js/boot.js"; }

  /** {entry, files: {rel: absolutePath}} of the active hot fix for this version, or null. */
  function loadActive() {
    let a;
    try { a = JSON.parse(fs.readFileSync(path.join(patchDir, "active.json"), "utf8")); } catch (e) { return null; }
    const entry = a && verifyEntry(a.entry, a.sig);
    if (!entry || entry.version !== bundledVersion()) return null;
    const dir = path.join(patchDir, entry.version, String(entry.seq)), files = {};
    for (const rel of Object.keys(entry.files)) {
      const f = entry.files[rel];
      if (!safeRel(rel) || !f || !/^[0-9a-f]{64}$/.test(f.sha256 || "")) return null;
      const abs = path.join(dir, ...rel.split("/"));
      try { if (crypto.createHash("sha256").update(fs.readFileSync(abs)).digest("hex") !== f.sha256) return null; } catch (e) { return null; }
      files[rel] = abs;
    }
    return { entry, files };
  }
  // A fix that breaks a page while it loads would also stop the code that fetches the next fix. So each
  // page counts its loads with the fix and clears the count once its scripts ran (OrbitBoot.ok()):
  // after 2 loads that never got there, that page goes back to this version's own files until a newer
  // fix (another seq) arrives.
  const page = typeof document !== "undefined" && typeof location !== "undefined" ? String(location.pathname).split("/").pop() || "page" : "";
  const checkFile = path.join(patchDir, "boot-check.json");
  function readCheck() { try { const c = JSON.parse(fs.readFileSync(checkFile, "utf8")); return c && typeof c === "object" ? c : {}; } catch (e) { return {}; } }
  function writeCheck(c) { try { fs.writeFileSync(checkFile, JSON.stringify(c)); } catch (e) { } }
  let active = loadActive(), skipped = null;
  if (active && page) {
    const key = active.entry.version + "#" + active.entry.seq, c = readCheck();
    const pages = c.key === key && c.pages && typeof c.pages === "object" ? c.pages : {};
    if ((pages[page] || 0) >= 2) { skipped = { id: active.entry.id || "", seq: active.entry.seq }; active = null; }
    else { pages[page] = (pages[page] || 0) + 1; writeCheck({ key, pages }); }
  }
  /** This page's scripts loaded fine with the fix. */
  function ok() {
    if (!active || !page) return;
    const key = active.entry.version + "#" + active.entry.seq, c = readCheck();
    if (c.key !== key || !c.pages || !c.pages[page]) return;
    c.pages[page] = 0; writeCheck(c);
  }

  /** Path of an extension file ("js/editor.js"), the hot-fixed copy when there is one. */
  function resolve(rel) {
    rel = String(rel).replace(/\\/g, "/").replace(/^\/+/, "");
    return active && active.files[rel] ? active.files[rel] : path.join(root, ...rel.split("/"));
  }
  /** Same for an absolute path inside the extension folder (other paths are returned as they are). */
  function resolveAbs(abs) {
    const rel = path.relative(root, abs);
    return !rel || rel.startsWith("..") || path.isAbsolute(rel) ? abs : resolve(rel);
  }
  const url = (abs) => "file:///" + abs.replace(/\\/g, "/").split("/").map(encodeURIComponent).join("/").replace(/^([A-Za-z])%3A/, "$1:");
  /** Writes the <link> / <script> tags while the page is parsed (keeps their order). */
  function css(list) { for (const rel of list) document.write('<link rel="stylesheet" href="' + (active && active.files[rel] ? url(active.files[rel]) : rel) + '">'); }
  function js(list) { for (const rel of list) document.write('<script src="' + (active && active.files[rel] ? url(active.files[rel]) : rel) + '"><\/script>'); }

  global.OrbitBoot = {
    resolve, resolveAbs, css, js, verifyEntry, safeRel, root, patchDir, bundledVersion, ok,
    /** {id, seq} of a fix this page stopped using because it broke loading twice, or null. */
    skipped,
    /** {id, seq, version, notes} of the hot fix in use, or null. */
    active: active ? { id: active.entry.id || "", seq: active.entry.seq, version: active.entry.version, notes: active.entry.notes || {}, at: active.entry.at || "" } : null,
    PUBLIC_KEY,
  };
})(typeof window !== "undefined" ? window : global);
