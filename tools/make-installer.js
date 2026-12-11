#!/usr/bin/env node
/* Builds OrbitIt-Setup-X.Y.Z.exe: the Windows installer with the signed package inside.

   node tools/make-installer.js --zip <OrbitIt-X.Y.Z.zip> --out <folder>

   The zip is the one make-update.js writes (signed, the same the in-panel updater downloads). The
   installer copies it to %APPDATA%\Adobe\CEP\extensions\com.orbitit for the current user, keeps the
   settings, stops a running OrbitIt from that folder and adds the Settings › Apps entry.
   "OrbitIt-Setup.exe --silent" installs without a window (exit 0 ok, 3 ok + restart AE, 1 failed). */
const fs = require("fs"), path = require("path"), cp = require("child_process");

const args = {};
for (let i = 2; i < process.argv.length; i++) { const a = process.argv[i]; if (a.startsWith("--")) args[a.slice(2)] = process.argv[i + 1] && !process.argv[i + 1].startsWith("--") ? process.argv[++i] : true; }
if (!args.zip || !args.out) { console.error("uso: node tools/make-installer.js --zip <OrbitIt-X.Y.Z.zip> --out <carpeta>"); process.exit(2); }

const zip = path.resolve(args.zip), out = path.resolve(args.out);
const m = /OrbitIt-(\d+\.\d+\.\d+(?:[-.][\w.]+)?)\.zip$/i.exec(path.basename(zip));
if (!fs.existsSync(zip) || !m) { console.error("No encuentro el zip (OrbitIt-X.Y.Z.zip): " + zip); process.exit(2); }
const version = m[1];
const proj = path.resolve(__dirname, "../desarrollo/instalador");
fs.mkdirSync(path.join(proj, "payload"), { recursive: true });
fs.copyFileSync(zip, path.join(proj, "payload", "OrbitIt.zip"));

const v4 = version.split(/[-.]/).slice(0, 3).map((x) => parseInt(x, 10) || 0).join(".") + ".0";
const r = cp.spawnSync("dotnet", ["build", "-c", "Release", "-v", "q", "-nologo", `-p:Version=${v4}`, `-p:InformationalVersion=${version}`], { cwd: proj, stdio: "inherit", shell: false });
if (r.status !== 0) { console.error("La compilación del instalador falló"); process.exit(1); }

const built = path.join(proj, "bin", "Release", "net48", "OrbitIt-Setup.exe");
fs.mkdirSync(out, { recursive: true });
const dest = path.join(out, `OrbitIt-Setup-${version}.exe`);
fs.copyFileSync(built, dest);
// same file with a fixed name: the permanent link …/releases/latest/download/OrbitIt-Setup.exe always serves the newest
fs.copyFileSync(built, path.join(out, "OrbitIt-Setup.exe"));
const sha = require("crypto").createHash("sha256").update(fs.readFileSync(dest)).digest("hex");
console.log(`${path.basename(dest)}: ${fs.statSync(dest).size} bytes\nsha256 ${sha}\n${dest}`);
