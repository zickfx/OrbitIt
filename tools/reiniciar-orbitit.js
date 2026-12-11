#!/usr/bin/env node
/* OrbitIt — restarts the running OrbitIt.exe for testing, without killing it.
   Asks it to quit through its own bridge (port and token from %APPDATA%\OrbitIt\bridge.json, else 47321;
   the message the panel's updater sends),
   waits for it to exit, then starts a build with the given flags.
   Usage: node tools/reiniciar-orbitit.js [--exe path\OrbitIt.exe] [flags for OrbitIt...]
   Default exe: desarrollo/nativo/src/bin/Release/net48/OrbitIt.exe. Example:
     node tools/reiniciar-orbitit.js --allow-injected --debug
   Started through WMI so it is not a child of this console (and uses the real %APPDATA%). */
"use strict";
const net = require("net"), cp = require("child_process"), path = require("path"), fs = require("fs");
const root = path.resolve(__dirname, "..");
const args = process.argv.slice(2);
let exe = path.join(root, "desarrollo", "nativo", "src", "bin", "Release", "net48", "OrbitIt.exe");
const i = args.indexOf("--exe");
if (i >= 0) { exe = path.resolve(args[i + 1]); args.splice(i, 2); }
if (!fs.existsSync(exe)) { console.error("No existe: " + exe); process.exit(1); }

const running = () => {
  try { return /OrbitIt\.exe/i.test(cp.execFileSync("tasklist", ["/FI", "IMAGENAME eq OrbitIt.exe", "/NH"], { encoding: "utf8" })); }
  catch (e) { return false; }
};
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function bridgeInfo() {
  try { const b = JSON.parse(fs.readFileSync(path.join(process.env.APPDATA, "OrbitIt", "bridge.json"), "utf8")); return { port: b.port || 47321, token: b.token || "" }; }
  catch (e) { return { port: 47321, token: "" }; }
}
const target = bridgeInfo();

function askQuit() {
  return new Promise((resolve) => {
    const s = net.connect({ host: "127.0.0.1", port: target.port }, () => {
      s.write(JSON.stringify({ t: "hello", token: target.token, pid: process.pid }) + "\n");
      s.write(JSON.stringify({ t: "quit", why: "reiniciar-orbitit.js" }) + "\n");
      setTimeout(() => { s.destroy(); resolve(true); }, 300);
    });
    s.on("error", () => resolve(false));
  });
}

(async () => {
  if (running()) {
    const sent = await askQuit();
    console.log(sent ? "Pedido de cierre enviado por el puerto " + target.port : "No responde en " + target.port);
    for (let n = 0; n < 50 && running(); n++) await sleep(100);
    if (running()) { console.error("OrbitIt sigue abierto: no se reinicia"); process.exit(2); }
    console.log("OrbitIt cerrado");
  }
  const dir = path.dirname(exe), q = (s) => s.replace(/'/g, "''");
  const cmd = `"${exe}"` + (args.length ? " " + args.join(" ") : "");
  const ps = `$r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{CommandLine='${q(cmd)}'; CurrentDirectory='${q(dir)}'}; $r.ProcessId`;
  const pid = cp.execFileSync("powershell", ["-NoProfile", "-Command", ps], { encoding: "utf8" }).trim();
  console.log("Iniciado: " + cmd + " (pid " + pid + ")");
})();
