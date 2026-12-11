#!/usr/bin/env node
/* Builds an OrbitIt update package and its version.json (it does not publish anything).

   node tools/make-update.js --exe <OrbitIt.exe> [--out dist] [--notes-es "..."] [--notes-en "..."]
                             [--repo zickfx/orbitit-updates] [--sign] [--beta]

   - --beta: writes beta.json (channel "beta") instead of version.json, for the pre-release channel
     (services.json › updates.beta). The signature covers product|version|url|bytes|sha256, not the
     channel, so promoting to stable is just re-running without --beta on the same build: the zip and
     signature come out identical and only channel/filename differ (version.json, channel "stable").

   - Zips desarrollo/cep (without old exes) plus the given OrbitIt.exe as bin/OrbitIt.exe.
   - Reads the version from desarrollo/cep/js/common.js and checks the exe's version string.
   - Writes dist/OrbitIt-<version>.zip and dist/version.json, whose package.url points to the
     GitHub release v<version> of the updates repo. Upload both there to publish.
   - --sign (Windows): signs with the ZickFX certificate, the same one as EDITKIT, settings in
     tools/signing.json. A clean staging copy is signed with ZXPSignCmd through the
     adobe-cep-release skill's invoke-zxp-sign.ps1, which checks the certificate and signer
     hashes and reads the password from Windows Credential Manager (it never passes through
     here). The ZXP is verified, then dist/OrbitIt-<version>.zxp is written and the .zip is
     rebuilt from the ZXP's own files, META-INF/signatures.xml included, so the updater and
     a manual install both get exactly the signed files. */
"use strict";
const fs = require("fs"), path = require("path"), zlib = require("zlib"), crypto = require("crypto");

const args = {};
for (let i = 2; i < process.argv.length; i++) {
  const a = process.argv[i];
  if (a.startsWith("--")) args[a.slice(2)] = process.argv[i + 1] && !process.argv[i + 1].startsWith("--") ? process.argv[++i] : true;
}
const root = path.resolve(__dirname, "..");
const cep = path.join(root, "desarrollo", "cep");
const out = path.resolve(args.out || path.join(root, "dist"));
const repo = args.repo || "zickfx/orbitit-updates";
if (!args.exe || !fs.existsSync(args.exe)) { console.error("Falta --exe <ruta a OrbitIt.exe compilado>"); process.exit(1); }

const version = (/version:\s*"([\d.]+)"/.exec(fs.readFileSync(path.join(cep, "js", "common.js"), "utf8")) || [])[1];
if (!version) { console.error("No se encontró la versión en common.js"); process.exit(1); }
const manifestXml = fs.readFileSync(path.join(cep, "CSXS", "manifest.xml"), "utf8");
const bundleVersion = (/ExtensionBundleVersion="([^"]+)"/.exec(manifestXml) || [])[1];
if (bundleVersion !== version) { console.error(`CSXS/manifest.xml dice ${bundleVersion} y common.js ${version}: deben coincidir`); process.exit(1); }
const exe = fs.readFileSync(args.exe);
// FileVersion is stored as UTF-16 in the exe's resources: "0.6.0.0"
if (!exe.includes(Buffer.from(version + ".0", "utf16le")) && !exe.includes(Buffer.from(version, "utf16le"))) {
  console.error(`El exe no parece ser la versión ${version}`); process.exit(1);
}

// --- files ---------------------------------------------------------------------------------
const files = [];
(function walk(dir, rel) {
  for (const name of fs.readdirSync(dir).sort()) {
    const full = path.join(dir, name), r = rel ? rel + "/" + name : name;
    const st = fs.statSync(full);
    if (st.isDirectory()) { if (r === "bin") continue; walk(full, r); }
    else files.push([r, fs.readFileSync(full)]);
  }
})(cep, "");
files.push(["bin/OrbitIt.exe", exe]);
for (const [name] of files) if (/(^|\/)META-INF\//i.test(name) || /\.(p12|pfx|key|pem)$/i.test(name)) { console.error(`No se empaqueta ${name}`); process.exit(1); }

// --- zip writer (deflate) ------------------------------------------------------------------
const CRC = new Int32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xEDB88320 ^ (c >>> 1) : c >>> 1; return c; });
const crc32 = (b) => { let c = -1; for (let i = 0; i < b.length; i++) c = CRC[(c ^ b[i]) & 255] ^ (c >>> 8); return (c ^ -1) >>> 0; };
function makeZip(files) {
const local = [], central = []; let offset = 0;
const dosTime = 0, dosDate = (2026 - 1980) << 9 | 1 << 5 | 1;   // fixed date: same input, same zip
for (const [name, data] of files) {
  const nameBuf = Buffer.from(name, "utf8"), comp = zlib.deflateRawSync(data, { level: 9 }), crc = crc32(data);
  const h = Buffer.alloc(30);
  h.writeUInt32LE(0x04034b50, 0); h.writeUInt16LE(20, 4); h.writeUInt16LE(0x800, 6); h.writeUInt16LE(8, 8);
  h.writeUInt16LE(dosTime, 10); h.writeUInt16LE(dosDate, 12); h.writeUInt32LE(crc, 14);
  h.writeUInt32LE(comp.length, 18); h.writeUInt32LE(data.length, 22); h.writeUInt16LE(nameBuf.length, 26); h.writeUInt16LE(0, 28);
  local.push(h, nameBuf, comp);
  const c = Buffer.alloc(46);
  c.writeUInt32LE(0x02014b50, 0); c.writeUInt16LE(20, 4); c.writeUInt16LE(20, 6); c.writeUInt16LE(0x800, 8); c.writeUInt16LE(8, 10);
  c.writeUInt16LE(dosTime, 12); c.writeUInt16LE(dosDate, 14); c.writeUInt32LE(crc, 16); c.writeUInt32LE(comp.length, 20);
  c.writeUInt32LE(data.length, 24); c.writeUInt16LE(nameBuf.length, 28); c.writeUInt32LE(offset, 42);
  central.push(c, nameBuf);
  offset += 30 + nameBuf.length + comp.length;
}
const cd = Buffer.concat(central), end = Buffer.alloc(22);
end.writeUInt32LE(0x06054b50, 0); end.writeUInt16LE(files.length, 8); end.writeUInt16LE(files.length, 10);
end.writeUInt32LE(cd.length, 12); end.writeUInt32LE(offset, 16);
return Buffer.concat([...local, cd, end]);
}

/** Reads a zip (a ZXP is one) into [[name, data]]; folders are left out. */
function readZip(buf) {
  let eocd = -1;
  for (let i = buf.length - 22; i >= 0; i--) if (buf.readUInt32LE(i) === 0x06054b50) { eocd = i; break; }
  if (eocd < 0) throw new Error("zip sin registro final");
  const list = []; let p = buf.readUInt32LE(eocd + 16);
  for (let k = buf.readUInt16LE(eocd + 10); k > 0; k--) {
    if (buf.readUInt32LE(p) !== 0x02014b50) throw new Error("zip: directorio central");
    const flags = buf.readUInt16LE(p + 8), method = buf.readUInt16LE(p + 10), csize = buf.readUInt32LE(p + 20), usize = buf.readUInt32LE(p + 24);
    const nlen = buf.readUInt16LE(p + 28), off = buf.readUInt32LE(p + 42);
    const name = buf.slice(p + 46, p + 46 + nlen).toString(flags & 0x800 ? "utf8" : "latin1").replace(/\\/g, "/");
    p += 46 + nlen + buf.readUInt16LE(p + 30) + buf.readUInt16LE(p + 32);
    if (name.endsWith("/")) continue;
    const start = off + 30 + buf.readUInt16LE(off + 26) + buf.readUInt16LE(off + 28), raw = buf.slice(start, start + csize);
    const data = method === 0 ? Buffer.from(raw) : method === 8 ? zlib.inflateRawSync(raw) : null;
    if (!data || data.length !== usize) throw new Error("zip: no se pudo leer " + name);
    list.push([name, data]);
  }
  return list.sort((a, b) => (a[0] < b[0] ? -1 : 1));
}

function sign(files) {
  const cp = require("child_process"), os = require("os");
  if (process.platform !== "win32") { console.error("--sign solo funciona en Windows"); process.exit(1); }
  const cfg = JSON.parse(fs.readFileSync(path.join(__dirname, "signing.json"), "utf8"));
  const stage = fs.mkdtempSync(path.join(os.tmpdir(), "orbitit-sign-"));
  const dir = path.join(stage, "com.orbitit"), zxp = path.join(stage, `OrbitIt-${version}.zxp`);
  try {
    for (const [name, data] of files) {
      const f = path.join(dir, ...name.split("/"));
      fs.mkdirSync(path.dirname(f), { recursive: true }); fs.writeFileSync(f, data);
    }
    const ps = ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", cfg.signScript,
      "-InputDirectory", dir, "-OutputZxp", zxp,
      "-CertificatePath", cfg.certificate, "-ExpectedCertificateSha256", cfg.certificateSha256,
      "-ZxpSignCmd", cfg.zxpSignCmd, "-ExpectedZxpSignCmdSha256", cfg.zxpSignCmdSha256,
      "-CredentialTarget", cfg.credentialTarget];
    if (cfg.timestampUrl) ps.push("-TimestampUrl", cfg.timestampUrl);
    const r = cp.spawnSync("powershell.exe", ps, { encoding: "utf8" });
    process.stdout.write(r.stdout || ""); process.stderr.write(r.stderr || "");
    if (r.status !== 0 || !fs.existsSync(zxp)) { console.error("La firma falló"); process.exit(1); }
    const v = cp.spawnSync(cfg.zxpSignCmd, ["-verify", zxp, "-certinfo"], { encoding: "utf8" });
    const report = (v.stdout || "") + (v.stderr || "");
    if (v.status !== 0 || !/verified successfully/i.test(report)) { console.error("La verificación del ZXP falló:\n" + report); process.exit(1); }
    const signed = fs.readFileSync(zxp), all = readZip(signed), sigEntry = all.find(([n]) => n === "META-INF/signatures.xml");
    if (!sigEntry) { console.error("El ZXP no trae META-INF/signatures.xml"); process.exit(1); }
    const sigXml = sigEntry[1].toString("utf8");
    // -certinfo does not print the fingerprint: it is the SHA-1 of the certificate inside signatures.xml
    const certs = [...sigXml.matchAll(/X509Certificate>([^<]+)</g)].map((m) => crypto.createHash("sha1").update(Buffer.from(m[1].replace(/\s+/g, ""), "base64")).digest("hex").toUpperCase());
    if (certs[0] !== cfg.fingerprint.toUpperCase()) { console.error("El ZXP no está firmado con el certificado esperado: " + (certs[0] || "ninguno")); process.exit(1); }
    console.log("Firma verificada (" + cfg.fingerprint + ")");
    // the ZXP's "mimetype" stays when the signature covers it, or the installed folder would not verify
    const keepMime = sigXml.includes('URI="mimetype"');
    const got = all.filter(([n]) => n !== "mimetype" || keepMime);
    const want = new Map(files), own = (n) => !n.startsWith("META-INF/") && n !== "mimetype";
    for (const [n, d] of got) if (own(n) && !(want.has(n) && want.get(n).equals(d))) { console.error("El ZXP trae un archivo inesperado: " + n); process.exit(1); }
    if (got.filter(([n]) => own(n)).length !== files.length) { console.error("El ZXP no coincide con los archivos de origen"); process.exit(1); }
    return { zxp: signed, files: got };
  } finally { try { fs.rmSync(stage, { recursive: true, force: true }); } catch (e) { } }
}

let packFiles = files, signed = null;
if (args.sign) { signed = sign(files); packFiles = signed.files; }
const zip = makeZip(packFiles);

fs.mkdirSync(out, { recursive: true });
const zipName = `OrbitIt-${version}.zip`;
fs.writeFileSync(path.join(out, zipName), zip);
if (signed) fs.writeFileSync(path.join(out, `OrbitIt-${version}.zxp`), signed.zxp);
const manifest = {
  schema: 1,
  product: "com.orbitit",
  channel: args.beta ? "beta" : "stable",
  version,
  draft: false,
  package: {
    url: `https://github.com/${repo}/releases/download/v${version}/${zipName}`,
    bytes: zip.length,
    sha256: crypto.createHash("sha256").update(zip).digest("hex"),
  },
  releaseNotes: { es: args["notes-es"] || "", en: args["notes-en"] || args["notes-es"] || "" },
  releasePage: `https://github.com/${repo}/releases/tag/v${version}`,
};
// Ed25519 signature over the install tuple (the same offline key as the hot fixes, signing.json › patchKey).
// The updater (desarrollo/cep/js/updates.js › verifyManifestSig) refuses any manifest without it, so a
// compromise of the updates repo or its publishing token can't push a package as a real update.
const signing = JSON.parse(fs.readFileSync(path.join(__dirname, "signing.json"), "utf8"));
if (!signing.patchKey || !fs.existsSync(signing.patchKey)) { console.error("Falta la clave de firma (signing.json › patchKey): sin ella el updater rechazará el version.json"); process.exit(1); }
const signKey = crypto.createPrivateKey(fs.readFileSync(signing.patchKey));
const tuple = ["orbitit-update", "com.orbitit", version, manifest.package.url, String(manifest.package.bytes), manifest.package.sha256].join("\n");
manifest.sig = crypto.sign(null, Buffer.from(tuple), signKey).toString("base64");
const manifestName = args.beta ? "beta.json" : "version.json";
fs.writeFileSync(path.join(out, manifestName), JSON.stringify(manifest, null, 2) + "\n");
console.log(`${zipName}${signed ? " (firmado, + .zxp)" : ""}: ${packFiles.length} archivos, ${zip.length} bytes\nsha256 ${manifest.package.sha256}\n${path.join(out, manifestName)}${args.beta ? "  (canal beta)" : ""}`);
