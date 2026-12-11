// Fragile spots found in the 0.14.0 review: each case broke before its fix.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os"),crypto=require("crypto");
const src=path.resolve(__dirname,"../../cep");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbfrag"));
// a copy of the extension with a test key, so the test can sign its own hot fixes
const root=path.join(tmp,"extensions","com.orbitit");
fs.cpSync(src,root,{recursive:true,filter:(s)=>!/[\/]bin([\/]|$)/.test(s)});
const {publicKey,privateKey}=crypto.generateKeyPairSync("ed25519");
const bootFile=path.join(root,"js","boot.js");
fs.writeFileSync(bootFile,fs.readFileSync(bootFile,"utf8").replace(/const PUBLIC_KEY = "[^"]+"/,'const PUBLIC_KEY = "'+publicKey.export({type:"spki",format:"der"}).toString("base64")+'"'));
Object.defineProperty(process,"platform",{value:"win32"}); process.env.APPDATA=path.join(tmp,"appdata");
global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+root,evalScript:(c,cb)=>cb&&cb("ok"),dispatchEvent:()=>{},addEventListener:()=>{},getHostEnvironment:()=>"{}",getExtensionId:()=>"com.orbitit"};
require(bootFile); require(path.join(root,"js","common.js")); require(path.join(root,"js","updates.js"));
const O=global.Orbit,U=O.updates,B=String.fromCharCode(92);
const stateFile=path.join(O.dataDir,"update-state.json");

(async()=>{
  // 1. hot fixes are numbered per version: #3 of the previous version doesn't hide #1 of this one
  const served={}; U._test.setFetcher(async(u)=>{ if(!(u in served)){const e=new Error("404");e.code="notFound";throw e;} return served[u]; });
  const css=Buffer.from("body{}"),url="https://raw.githubusercontent.com/zickfx/orbitit-updates/main/x.css"; served[url]=css;
  const entry=JSON.stringify({product:"com.orbitit",version:O.version,seq:1,id:"t1",files:{"css/editor.css":{url,bytes:css.length,sha256:crypto.createHash("sha256").update(css).digest("hex")}}});
  served[U.services().updates.patches]=Buffer.from(JSON.stringify({schema:1,patches:[{entry,sig:crypto.sign(null,Buffer.from(entry),privateKey).toString("base64")}]}));
  U.writeState({patchSeq:3,patchVersion:"0.0.1"});
  const r=await U.applyPatches();
  assert.ok(r&&r.entry.seq===1,"el arreglo #1 de esta versión se aplica");
  assert.strictEqual(U.readState().patchVersion,O.version);
  assert.strictEqual(await U.applyPatches(),null,"y no se aplica dos veces");

  // 2. a torn update-state.json doesn't reset the user's choices (privacy switches, beta)
  U.writeState({reports:false,usage:false,beta:true});
  const full=fs.readFileSync(stateFile,"utf8"); fs.writeFileSync(stateFile,full.slice(0,Math.floor(full.length/2)));
  U.recordError("panel","TypeError: x is undefined","at f (editor.js:1)");
  const st=U.readState();
  assert.strictEqual(st.reports,false); assert.strictEqual(st.usage,false); assert.strictEqual(st.beta,true);
  assert.ok(JSON.parse(fs.readFileSync(stateFile,"utf8")).beta===true,"el archivo queda entero otra vez");

  // 3. a config.json that can't be read for a moment (locked) is never swapped for the defaults
  let c=O.readConfig(); c.marker="MINE"; O.writeConfig(c);
  const realRead=fs.readFileSync; let locks=99;
  fs.readFileSync=function(p){ if(String(p)===O.configPath&&locks-->0){const e=new Error("EBUSY");e.code="EBUSY";throw e;} return realRead.apply(fs,arguments); };
  try { assert.strictEqual(O.readConfig().marker,"MINE","usa la última que leyó"); } finally { fs.readFileSync=realRead; }
  locks=2; fs.readFileSync=function(p){ if(String(p)===O.configPath&&locks-->0){const e=new Error("EBUSY");e.code="EBUSY";throw e;} return realRead.apply(fs,arguments); };
  try { assert.strictEqual(O.readConfig().marker,"MINE","y reintenta"); } finally { fs.readFileSync=realRead; }
  assert.strictEqual(JSON.parse(realRead(O.configPath,"utf8")).marker,"MINE");
  assert.deepStrictEqual(fs.readdirSync(O.dataDir).filter((n)=>/\.tmp/.test(n)),[],"sin temporales sueltos");

  // 4. an in-place update that fails puts back exactly the old files (a signed folder can't have extras)
  const ext=path.join(tmp,"swap","com.orbitit"),inc=path.join(tmp,"swap",".u","staging"),keep=path.join(tmp,"swap",".u","next");
  for(const [d,f,t] of [[ext,"js/a.js","old"],[ext,"z.txt","old"],[inc,"js/a.js","new"],[inc,"js/added.js","new"],[inc,"z.txt","new"]]){fs.mkdirSync(path.dirname(path.join(d,f)),{recursive:true});fs.writeFileSync(path.join(d,f),t);}
  const realCopy=fs.copyFileSync;
  fs.copyFileSync=function(a,b){ if(String(b).endsWith("z.txt")&&String(a).includes("staging")){const e=new Error("EBUSY");e.code="EBUSY";throw e;} return realCopy.apply(fs,arguments); };
  const realRename=fs.renameSync;
  fs.renameSync=function(a,b){ if(String(a).endsWith("z.txt")){const e=new Error("EBUSY");e.code="EBUSY";throw e;} return realRename.apply(fs,arguments); };
  try { assert.throws(()=>U._test.swapInPlace(ext,inc,keep),(e)=>e.code==="filesLocked"); } finally { fs.copyFileSync=realCopy; fs.renameSync=realRename; }
  const list=(d,r="")=>fs.readdirSync(d).flatMap((n)=>fs.statSync(path.join(d,n)).isDirectory()?list(path.join(d,n),r+n+"/"):[r+n+"="+fs.readFileSync(path.join(d,n),"utf8")]);
  assert.deepStrictEqual(list(ext).sort(),["js/a.js=old","z.txt=old"]);

  // 5. a clock that was ahead doesn't freeze update checks
  U.writeState({lastCheck:Date.now()+30*24*3600*1000});
  assert.strictEqual(U.due(),true);

  // 6. paths in error reports: apostrophes, spaces, network shares, folders without extension
  const who={user:"Ana",host:"PC"};
  for (const [s,want] of [
    ["open 'C:"+B+"Users"+B+"Ana"+B+"Client's Projects"+B+"Spot final v2.aep'","open '….aep'"],
    ["D:"+B+"Work"+B+"O'Neil Agency"+B+"job.aep failed","….aep failed"],
    ["open "+B+B+"NAS"+B+"share"+B+"Nike Air"+B+"x.aep now","open ….aep now"],
    ["dir C:"+B+"Users"+B+"Ana"+B+"Mi proyecto final","dir …"],
    ["at C:"+B+"x"+B+"host.jsx:12 line","at ….jsx:12 line"]])
    assert.strictEqual(U.cleanLog(s,who),want);

  // 7. a page whose hot fix breaks loading goes back to its own files after two tries
  const BootDir=path.join(O.dataDir,"patches");
  global.document={}; global.location={pathname:"/x/index.html"};
  const loadBoot=()=>{ delete require.cache[require.resolve(bootFile)]; require(bootFile); return global.OrbitBoot; };
  assert.ok(loadBoot().active,"con arreglo"); assert.ok(loadBoot().active,"segunda carga");
  const third=loadBoot(); assert.strictEqual(third.active,null,"tercera sin ok(): sin arreglo"); assert.ok(third.skipped);
  fs.unlinkSync(path.join(BootDir,"boot-check.json"));
  const b=loadBoot(); b.ok(); loadBoot().ok(); assert.ok(loadBoot().active,"con ok() sigue usándolo");
  delete global.document; delete global.location;

  // 8. the bridge finds the exe through bridge.json (its port may not be 47321) only while that exe lives
  fs.writeFileSync(path.join(O.dataDir,"bridge.json"),JSON.stringify({port:47333,token:"abc",pid:process.pid}));
  assert.deepStrictEqual([O.bridgeTarget().port,O.bridgeTarget().token],[47333,"abc"]);
  fs.writeFileSync(path.join(O.dataDir,"bridge.json"),JSON.stringify({port:47333,token:"abc",pid:999999}));
  assert.deepStrictEqual([O.bridgeTarget().port,O.bridgeTarget().token],[47321,""],"exe muerto: puerto configurado");
  fs.unlinkSync(path.join(O.dataDir,"bridge.json"));

  console.log("test-fragile OK");
})().catch((e)=>{ console.error(e); process.exit(1); });
