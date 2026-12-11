#!/usr/bin/env node
/* Hot fix ("arreglo en caliente") for one published OrbitIt version — see desarrollo/cep/js/boot.js.

     node tools/make-patch.js --version 0.12.1 --files js/editor.js,css/editor.css [--exe OrbitIt.exe]
                              [--notes-es "..."] [--notes-en "..."] [--id nombre] [--publish]
     node tools/make-patch.js --version 0.12.1 --revert [--publish]       (back to no fix)

   - Takes the files from desarrollo/cep (and --exe for bin/OrbitIt.exe). js/common.js, if included,
     must still say the same version: a fix never changes the version.
   - seq = the highest seq already published for that version + 1 (read from the channel's patches.json).
   - Signs the entry with the Ed25519 key of tools/signing.json › patchKey (never in the repo).
   - Writes dist-patch/<version>-<seq>/ with the files and the new patches.json. With --publish it uploads
     them to zickfx/orbitit-updates (patches/<version>/<seq>/… and patches.json) with `gh api`.
   Everyone on that version gets it within about 2 hours (when After Effects is open), without updating. */
"use strict";
const fs = require("fs"), path = require("path"), crypto = require("crypto"), cp = require("child_process");

const args = process.argv.slice(2);
const arg = (f) => { const i = args.indexOf(f); return i >= 0 ? args[i + 1] : null; };
const has = (f) => args.includes(f);
const repo = path.resolve(__dirname, "..");
const CEP = path.join(repo, "desarrollo", "cep");
const UPDATES = "zickfx/orbitit-updates";
const RAW = "https://raw.githubusercontent.com/" + UPDATES + "/main/";
const SAFE_REL = /^(js|css|jsx|shared|bin)\/[A-Za-z0-9._\-\/]+$/;

function fail(msg) { console.error("ERROR: " + msg); process.exit(1); }
const version = arg("--version");
if (!/^\d+\.\d+\.\d+$/.test(version || "")) fail("--version x.y.z");
const signing = JSON.parse(fs.readFileSync(path.join(__dirname, "signing.json"), "utf8"));
if (!signing.patchKey || !fs.existsSync(signing.patchKey)) fail("no está la clave de arreglos (signing.json › patchKey)");
const key = crypto.createPrivateKey(fs.readFileSync(signing.patchKey));

// commits in the public repo carry GitHub's private address, never the account's real email
const NOREPLY = { name: "Zick", email: "zickfx@users.noreply.github.com" };

function gh(argv, input) {
  const r = cp.spawnSync("gh", argv, { input, encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
  if (r.status !== 0) throw new Error((r.stderr || r.stdout || "gh failed").trim());
  return r.stdout;
}
function currentList() {
  try { return JSON.parse(Buffer.from(gh(["api", "repos/" + UPDATES + "/contents/patches.json", "--jq", ".content"]).replace(/\s/g, ""), "base64").toString("utf8")); }
  catch (e) { if (/404|Not Found/i.test(e.message)) return { schema: 1, patches: [] }; throw e; }
}

const list = currentList();
const pub = crypto.createPublicKey(key);
let maxSeq = 0;
for (const p of list.patches || []) {
  try {
    if (!crypto.verify(null, Buffer.from(p.entry), pub, Buffer.from(p.sig, "base64"))) continue;
    const e = JSON.parse(p.entry);
    if (e.version === version) maxSeq = Math.max(maxSeq, e.seq);
  } catch (e) { }
}
const seq = maxSeq + 1;

const files = {}, sources = {};
if (!has("--revert")) {
  const rels = (arg("--files") || "").split(",").map((x) => x.trim().replace(/\\/g, "/")).filter(Boolean);
  if (arg("--exe")) rels.push("bin/OrbitIt.exe");
  if (!rels.length) fail("--files js/editor.js,… (o --exe, o --revert)");
  for (const rel of rels) {
    if (!SAFE_REL.test(rel) || rel === "js/boot.js" || rel.split("/").some((p) => p === ".." || p === ".")) fail("no se puede arreglar en caliente: " + rel);
    const src = rel === "bin/OrbitIt.exe" ? path.resolve(arg("--exe") || "") : path.join(CEP, ...rel.split("/"));
    if (!fs.existsSync(src)) fail("no existe " + src);
    const buf = fs.readFileSync(src);
    if (rel === "js/common.js") {
      const m = /version:\s*"([\d.]+)"/.exec(buf.toString("utf8"));
      if (!m || m[1] !== version) fail("js/common.js dice " + (m ? m[1] : "?") + ", no " + version);
    }
    if (rel === "bin/OrbitIt.exe" && buf.indexOf(Buffer.from(version + ".0", "utf16le")) < 0) fail("OrbitIt.exe no es la versión " + version);
    sources[rel] = buf;
    files[rel] = { url: RAW + "patches/" + version + "/" + seq + "/" + rel, bytes: buf.length, sha256: crypto.createHash("sha256").update(buf).digest("hex") };
  }
}
const notes = {};
if (arg("--notes-es")) notes.es = arg("--notes-es");
if (arg("--notes-en")) notes.en = arg("--notes-en");
const entry = JSON.stringify({ product: "com.orbitit", version, seq, id: arg("--id") || version + "-" + seq, at: new Date().toISOString(), notes, files });
const sig = crypto.sign(null, Buffer.from(entry), key).toString("base64");
list.schema = 1;
list.patches = (list.patches || []).filter((p) => { try { return JSON.parse(p.entry).version !== version || JSON.parse(p.entry).seq < seq; } catch (e) { return false; } });
list.patches.push({ entry, sig });

const out = path.resolve(arg("--out") || path.join(repo, "dist-patch", version + "-" + seq));
fs.mkdirSync(out, { recursive: true });
for (const [rel, buf] of Object.entries(sources)) {
  const dest = path.join(out, "patches", version, String(seq), ...rel.split("/"));
  fs.mkdirSync(path.dirname(dest), { recursive: true });
  fs.writeFileSync(dest, buf);
}
fs.writeFileSync(path.join(out, "patches.json"), JSON.stringify(list, null, 2) + "\n");
console.log((has("--revert") ? "Retirada" : "Arreglo") + " " + version + " #" + seq + ": " + (Object.keys(files).join(", ") || "sin archivos") + "\n" + out);

if (has("--publish")) {
  const put = (repoPath, buf, message) => {
    let sha = "";
    try { sha = gh(["api", "repos/" + UPDATES + "/contents/" + repoPath, "--jq", ".sha"]).trim(); } catch (e) { }
    const body = JSON.stringify(Object.assign({ message, content: buf.toString("base64"), branch: "main", author: NOREPLY, committer: NOREPLY }, sha ? { sha } : {}));
    gh(["api", "-X", "PUT", "repos/" + UPDATES + "/contents/" + repoPath, "--input", "-"], body);
  };
  for (const [rel, buf] of Object.entries(sources)) put("patches/" + version + "/" + seq + "/" + rel, buf, "Arreglo " + version + " #" + seq + ": " + rel);
  put("patches.json", Buffer.from(JSON.stringify(list, null, 2) + "\n"), "Arreglo " + version + " #" + seq);
  console.log("Publicado. Llega a todos los que tengan " + version + " en unas 2 horas (con After Effects abierto).");
}
