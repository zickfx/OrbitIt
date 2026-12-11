// Hot fixes (js/boot.js + updates.applyPatches): signed entry, exact files, only for this version,
// checked again on every load, revert, and nothing outside the allowed folders.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os"),crypto=require("crypto");
const repo=path.resolve(__dirname,"../../..");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbpatch"));
const root=path.join(tmp,"extensions","com.orbitit");
fs.cpSync(path.join(repo,"desarrollo","cep"),root,{recursive:true});
// a test key instead of ZickFX's (only in this copy)
const {publicKey,privateKey}=crypto.generateKeyPairSync("ed25519");
const pubB64=publicKey.export({type:"spki",format:"der"}).toString("base64");
const bootFile=path.join(root,"js","boot.js");
fs.writeFileSync(bootFile,fs.readFileSync(bootFile,"utf8").replace(/const PUBLIC_KEY = "[^"]+"/,'const PUBLIC_KEY = "'+pubB64+'"'));
Object.defineProperty(process,"platform",{value:"win32"}); process.env.APPDATA=path.join(tmp,"appdata");
global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+root,evalScript:(c,cb)=>cb&&cb("ok"),dispatchEvent:()=>{},addEventListener:()=>{}};
const boot=()=>{ delete require.cache[bootFile]; require(bootFile); return global.OrbitBoot; };
let B=boot(); assert.strictEqual(B.active,null);
require(path.join(root,"js","common.js")); require(path.join(root,"js","updates.js"));
const O=global.Orbit,U=O.updates,V=O.version;
const served={}; U._test.setFetcher(async(u)=>{ if(!(u in served)){const e=new Error("404");e.code="notFound";throw e;} return served[u]; });
const PURL="https://raw.githubusercontent.com/zickfx/orbitit-updates/main/patches.json";
const entry=(seq,files,extra)=>JSON.stringify(Object.assign({product:"com.orbitit",version:V,seq,id:"t"+seq,notes:{es:"Arreglo de prueba"},files},extra||{}));
const signed=(e,k)=>({entry:e,sig:crypto.sign(null,Buffer.from(e),k||privateKey).toString("base64")});
const fileSpec=(rel,buf,seq)=>{const url="https://raw.githubusercontent.com/zickfx/orbitit-updates/main/patches/"+V+"/"+seq+"/"+rel;served[url]=buf;return {url,bytes:buf.length,sha256:crypto.createHash("sha256").update(buf).digest("hex")};};
(async()=>{
  // nothing published yet
  assert.strictEqual(await U.applyPatches(),null);
  // a fix signed with another key is ignored
  const other=crypto.generateKeyPairSync("ed25519").privateKey;
  const css=Buffer.from("/* arreglado */ body{}");
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(1,{"css/editor.css":fileSpec("css/editor.css",css,1)}),other)]}));
  assert.strictEqual(await U.applyPatches(),null,"firma de otra clave");
  // another version is ignored
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(1,{"css/editor.css":fileSpec("css/editor.css",css,1)},{version:"0.0.1"}))]}));
  assert.strictEqual(await U.applyPatches(),null,"otra versión");
  // a path outside the allowed folders is refused
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(1,{"CSXS/manifest.xml":fileSpec("CSXS/manifest.xml",css,1)}))]}));
  await assert.rejects(U.applyPatches(),e=>e.code==="badManifest");
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(1,{"js/../../x.js":fileSpec("js/x.js",css,1)}))]}));
  await assert.rejects(U.applyPatches(),e=>e.code==="badManifest");
  // wrong bytes are refused and nothing turns on
  const bad=fileSpec("css/editor.css",css,1); served[bad.url]=Buffer.from("x".repeat(css.length));
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(1,{"css/editor.css":bad}))]}));
  await assert.rejects(U.applyPatches(),e=>e.code==="checksum");
  assert.ok(!fs.existsSync(path.join(B.patchDir,"active.json")));
  // the good one: two files
  const defs=Buffer.from(fs.readFileSync(path.join(root,"js","defs.js"),"utf8")+"\n// arreglo 1\n");
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(1,{"css/editor.css":fileSpec("css/editor.css",css,1),"js/defs.js":fileSpec("js/defs.js",defs,1)}))]}));
  const r=await U.applyPatches(); assert.ok(r&&r.entry.seq===1&&!r.exe);
  assert.strictEqual(await U.applyPatches(),null,"ya aplicado");
  B=boot(); assert.ok(B.active&&B.active.seq===1);
  assert.ok(B.resolve("js/defs.js").startsWith(B.patchDir),"usa el archivo arreglado");
  assert.strictEqual(B.resolve("js/editor.js"),path.join(root,"js","editor.js"),"lo demás, el de la versión");
  assert.strictEqual(B.resolveAbs(path.join(root,"css","editor.css")),B.resolve("css/editor.css"));
  assert.ok(U.takeJustPatched().seq===1);
  // tampered on disk: back to the original files
  fs.appendFileSync(B.resolve("js/defs.js"),"// cambiado");
  B=boot(); assert.strictEqual(B.active,null,"si un archivo no coincide, no se usa el arreglo");
  // a fix for the exe says so
  const exe=Buffer.from("MZ exe "+V);
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(1,{})),signed(entry(2,{"bin/OrbitIt.exe":fileSpec("bin/OrbitIt.exe",exe,2)}))]}));
  const r2=await U.applyPatches(); assert.ok(r2.exe&&r2.entry.seq===2);
  B=boot(); assert.ok(B.resolve("bin/OrbitIt.exe").includes(path.join(V,"2")));
  assert.ok(!fs.existsSync(path.join(B.patchDir,V,"1")),"limpia el arreglo anterior");
  // revert: files {} → back to the version's own files
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(3,{}))]}));
  const r3=await U.applyPatches(); assert.ok(r3&&r3.exe,"el exe vuelve al original");
  B=boot(); assert.strictEqual(B.active,null);
  assert.ok(U.takeJustPatched().removed);
  // the user removes a fix: it doesn't come back until a newer one
  served[PURL]=Buffer.from(JSON.stringify({schema:1,patches:[signed(entry(4,{"css/editor.css":fileSpec("css/editor.css",css,4)}))]}));
  await U.applyPatches(); B=boot(); assert.ok(B.active);
  U.removePatch(); B=boot(); assert.strictEqual(B.active,null);
  assert.strictEqual(await U.applyPatches(),null,"no vuelve el que quitó");
  console.log("arreglos en caliente OK");
})().catch(e=>{console.error(e);process.exit(1);});
