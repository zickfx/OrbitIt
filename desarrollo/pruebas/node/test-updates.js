// Updater: package built by tools/make-update.js → check → install (swap + backup) → restore.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os"),cp=require("child_process"),crypto=require("crypto");
const repo=path.resolve(__dirname,"../../..");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbupd"));
// a copy of the extension as installed (version 0.5.9 so 0.6.x is "newer")
const exts=path.join(tmp,"extensions"), root=path.join(exts,"com.orbitit");
fs.cpSync(path.join(repo,"desarrollo","cep"),root,{recursive:true});
const cur=fs.readFileSync(path.join(root,"js","common.js"),"utf8");
const newVer=/version:\s*"([\d.]+)"/.exec(cur)[1];
fs.writeFileSync(path.join(root,"js","common.js"),cur.replace(/version:\s*"[\d.]+"/,'version: "0.5.9"'));
fs.mkdirSync(path.join(root,"bin"),{recursive:true}); fs.writeFileSync(path.join(root,"bin","OrbitIt.exe"),"old exe");
// package from the repo sources with a fake exe that carries the version string
const fakeExe=path.join(tmp,"OrbitIt.exe"); fs.writeFileSync(fakeExe,Buffer.concat([Buffer.from("MZ fake "),Buffer.from(newVer+".0","utf16le")]));
const dist=path.join(tmp,"dist");
cp.execFileSync(process.execPath,[path.join(repo,"tools","make-update.js"),"--exe",fakeExe,"--out",dist,"--notes-es","Novedades de prueba"]);
const zip=fs.readFileSync(path.join(dist,"OrbitIt-"+newVer+".zip")), man=JSON.parse(fs.readFileSync(path.join(dist,"version.json")));
assert.strictEqual(man.package.bytes,zip.length); assert.strictEqual(man.version,newVer);
// load common.js + updates.js from the installed copy
Object.defineProperty(process,"platform",{value:"win32"}); process.env.APPDATA=path.join(tmp,"appdata");
global.require=require; global.window=global;
const cepLog=[];
global.__adobe_cep__={getSystemPath:()=>"file:///"+root,
  evalScript:(code,cb)=>{cepLog.push(["eval",code]);cb&&cb("ok");},
  dispatchEvent:(ev)=>cepLog.push(["event",ev.type]),addEventListener:(type,fn)=>cepLog.push(["listen",type])};
require(path.join(root,"js","common.js")); require(path.join(root,"js","updates.js"));
const U=global.Orbit.updates; assert.strictEqual(global.Orbit.version,"0.5.9");
let served={};
U._test.setFetcher(async(url,purpose)=>{ if(!(url in served)) {const e=new Error("404");e.code="notFound";throw e;} return served[url]; });
(async()=>{
  // no channel yet
  await assert.rejects(U.check(true),e=>e.code==="noChannel");
  served[U.services().updates.manifest]=Buffer.from(JSON.stringify(man));
  const r=await U.check(true); assert.ok(r.available); assert.strictEqual(r.release.version,newVer);
  assert.strictEqual(U.readState().latest.version,newVer); assert.ok(!U.due());
  // tampered package is refused and nothing changes
  served[man.package.url]=Buffer.concat([zip.slice(0,-1),Buffer.from([zip[zip.length-1]^1])]);
  await assert.rejects(U.install(r.release),e=>e.code==="checksum");
  assert.strictEqual(fs.readFileSync(path.join(root,"bin","OrbitIt.exe"),"utf8"),"old exe");
  // wrong product inside a correctly hashed zip
  // good package installs
  served[man.package.url]=zip; const steps=[];
  const res=await U.install(r.release,(s)=>steps.push(s));
  assert.deepStrictEqual(steps,["downloading","verifying","extracting","closing","applying"]);
  assert.strictEqual(res.version,newVer);
  assert.strictEqual(res.needsRestart,false,"same manifest apart from versions: no AE restart");
  assert.strictEqual(U.readState().justUpdated.version,newVer);
  assert.ok(!U.pending());
  // hot reload: every OrbitIt page gets the reload event and host.jsx is evaluated again
  await U.reloadAll("update");
  assert.ok(cepLog.some(([k,v])=>k==="event"&&v==="com.orbitit.reload"));
  assert.ok(cepLog.some(([k,v])=>k==="eval"&&/\$\.evalFile\(new File\(".*\/jsx\/host\.jsx"\)\)/.test(v)),JSON.stringify(cepLog));
  assert.ok(fs.readFileSync(path.join(root,"js","common.js"),"utf8").includes('version: "'+newVer+'"'));
  assert.ok(fs.readFileSync(path.join(root,"bin","OrbitIt.exe")).includes(Buffer.from(newVer,"utf16le")));
  assert.strictEqual(U.backupVersion(),"0.5.9");
  assert.ok(!U.locked());
  // restore brings 0.5.9 back and keeps the new one as backup
  await U.restore();
  assert.ok(fs.readFileSync(path.join(root,"js","common.js"),"utf8").includes('version: "0.5.9"'));
  assert.strictEqual(fs.readFileSync(path.join(root,"bin","OrbitIt.exe"),"utf8"),"old exe");
  assert.strictEqual(U.readState().justUpdated.version,"0.5.9"); assert.ok(U.readState().justUpdated.restored);
  assert.ok(!fs.existsSync(path.join(root,".orbitit-version")),"nothing extra inside the (possibly signed) extension folder");
  assert.strictEqual(U.backupVersion(),newVer);
  // signed packages: the ZXP's unsigned "mimetype" entry never reaches the extension folder
  { const sig=Buffer.from('<Signature><Reference URI="index.html"/></Signature>');
    const f=U._test.signedLayout({"mimetype":Buffer.from("application/vnd.adobe.air-ucf-package+zip"),"META-INF/signatures.xml":sig,"index.html":Buffer.from("x")});
    assert.deepStrictEqual(Object.keys(f).sort(),["META-INF/signatures.xml","index.html"]);
    const g=U._test.signedLayout({"mimetype":Buffer.from("x"),"index.html":Buffer.from("x")});
    assert.ok(g.mimetype,"unsigned packages are left as they are"); }
  // Windows won't rename the folder (a file is open): install falls back to copying in place
  const realRename=fs.renameSync; let blocked=0;
  fs.renameSync=(a,b)=>{ if(path.resolve(a)===path.resolve(root)){blocked++; const e=new Error("busy"); e.code="EBUSY"; throw e;} return realRename(a,b); };
  fs.writeFileSync(path.join(root,"js","extra-old.js"),"// file only in the old version");
  try { const r2=await U.install(r.release); assert.strictEqual(r2.version,newVer); } finally { fs.renameSync=realRename; }
  assert.ok(blocked>0);
  assert.ok(fs.readFileSync(path.join(root,"js","common.js"),"utf8").includes('version: "'+newVer+'"'));
  assert.ok(!fs.existsSync(path.join(root,"js","extra-old.js")),"files gone from the new version are removed");
  assert.strictEqual(U.backupVersion(),"0.5.9");
  assert.ok(fs.existsSync(path.join(path.dirname(root),".orbitit-updater","backup","js","extra-old.js")),"the backup is complete");
  // a manifest change beyond version numbers needs an AE restart
  const mx=fs.readFileSync(path.join(repo,"desarrollo","cep","CSXS","manifest.xml"),"utf8");
  assert.ok(!U._test.needsRestart(mx,mx.replace(/Version="0\.\d+\.\d+"/g,'Version="9.9.9"').replace(/ExtensionBundleVersion="[^"]+"/,'ExtensionBundleVersion="9.9.9"')));
  assert.ok(U._test.needsRestart(mx,mx.replace("<AutoVisible>false</AutoVisible>","<AutoVisible>true</AutoVisible>")));
  // Windows-reserved names are refused
  for (const bad of ["con/x.js","js/aux.txt","js/a.","js/b ","a/../b"]) assert.throws(()=>U._test.safeName(bad),e=>e.code==="badArchive",bad);
  assert.strictEqual(U._test.safeName("js/common.js"),"js/common.js");
  // release notes fall back to the user's language, then English, then Spanish
  assert.strictEqual(U.notesFor({es:"hola",en:"hi"},"pt-BR"),"hi");
  assert.strictEqual(U.notesFor({es:"hola"},"en"),"hola");
  assert.strictEqual(U.notesFor({"pt_BR":"olá",en:"hi"},"pt-br"),"olá");
  // support codes
  assert.strictEqual(U.failure({code:"checksum"}).code,"OI-UPD-CHECKSUM");
  assert.strictEqual(U.failure({code:"filesLocked"}).code,"OI-UPD-LOCKED");
  assert.strictEqual(U.failure({code:"weird"}).code,"OI-UPD-UNKNOWN");
  // news: invalid messages are skipped, expired and dismissed ones hidden, important first
  const soon=new Date(Date.now()+86400000).toISOString(), past=new Date(Date.now()-1000).toISOString();
  const feed={schema:1,product:"com.orbitit",messages:[
    {id:"old",expiresAt:past,title:{es:"Vieja"}},
    {id:"bad-url",expiresAt:soon,title:{es:"Mala"},action:{label:{es:"Ir"},url:"https://evil.example"}},
    {id:"html",expiresAt:soon,title:{es:"<b>x</b>"}},
    {id:"normal",expiresAt:soon,publishedAt:new Date().toISOString(),title:{es:"Normal",en:"Normal"},body:{es:"Texto"}},
    {id:"vip",priority:"important",expiresAt:soon,title:{es:"Importante"},action:{label:{es:"Discord"},url:"https://discord.com/invite/9at5ZfsySH"}},
    {id:"future-version",minVersion:"99.0.0",expiresAt:soon,title:{es:"Solo 99"}}]};
  const list=U._test.parseNews(Buffer.from(JSON.stringify(feed)));
  assert.deepStrictEqual(list.map(m=>m.id),["old","normal","vip","future-version"]);
  assert.strictEqual(U._test.pickNews(list).id,"vip");
  U.dismissNews(U._test.pickNews(list).key);
  assert.strictEqual(U._test.pickNews(list).id,"normal");
  assert.deepStrictEqual(U._test.parseNews(Buffer.from(JSON.stringify(Object.assign({},feed,{product:"x"})))),[]);
  served[U.services().updates.messages]=Buffer.from(JSON.stringify(feed));
  await U.fetchNews(); assert.strictEqual(U.currentNews().id,"normal");
  // suggestions: https.request gets the endpoint as text and always answers within the limit
  {
    const svcFile=path.join(root,"shared","services.json"), svc=JSON.parse(fs.readFileSync(svcFile,"utf8"));
    svc.feedback=Object.assign({},svc.feedback,{timeoutMs:300}); fs.writeFileSync(svcFile,JSON.stringify(svc,null,2));
    const {EventEmitter}=require("events"); let sent=null;
    U._test.setHttps({request(target,opts,cb){
      assert.strictEqual(typeof target,"string"); assert.strictEqual(typeof cb,"function");
      const r=new EventEmitter(); r.setTimeout=()=>{}; r.destroy=()=>{};
      r.end=(body)=>{ sent=JSON.parse(String(body)); setImmediate(()=>{ const res=new EventEmitter(); res.statusCode=202; res.setEncoding=()=>{};
        cb(res); res.emit("data",JSON.stringify({ok:true,id:"OI-TEST"})); res.emit("end"); }); };
      return r; }});
    assert.deepStrictEqual(await U.sendFeedback({kind:"idea",message:"hola"}),{ok:true,id:"OI-TEST"});
    assert.strictEqual(sent.product,"orbitit");
    U._test.setHttps({request(target,opts,cb){ const r=new EventEmitter(); r.setTimeout=()=>{}; r.destroy=()=>{}; r.end=()=>{}; return r; }});
    const t0=Date.now(); assert.deepStrictEqual(await U.sendFeedback({kind:"idea",message:"hola"}),{ok:false,code:"network"});
    assert.ok(Date.now()-t0<5000);
    U._test.setHttps(null);
  }
  // unsafe zip paths are refused
  const evil=Buffer.from(zip); const i=evil.lastIndexOf(Buffer.from("CSXS/manifest.xml")); evil.write("../S/manifest.xml",i);
  assert.throws(()=>U._test.unzip(evil),e=>e.code==="badArchive");
  // manifest validation
  assert.throws(()=>U._test.parseManifest(Buffer.from(JSON.stringify(Object.assign({},man,{package:Object.assign({},man.package,{url:"https://evil.example/x.zip"})})))),e=>e.code==="badUrl");
  assert.throws(()=>U._test.parseManifest(Buffer.from(JSON.stringify(Object.assign({},man,{product:"com.zick.editkit.panel"})))),e=>e.code==="badManifest");
  // the Ed25519 signature is required and must match the install tuple
  assert.ok(man.sig,"make-update signs the manifest");
  assert.throws(()=>U._test.parseManifest(Buffer.from(JSON.stringify(Object.assign({},man,{sig:undefined})))),e=>e.code==="badSignature","no sig is refused");
  assert.throws(()=>U._test.parseManifest(Buffer.from(JSON.stringify(Object.assign({},man,{package:Object.assign({},man.package,{bytes:man.package.bytes+1})})))),e=>e.code==="badSignature","a changed package is refused");
  { const other=crypto.generateKeyPairSync("ed25519");
    const forged=Object.assign({},man,{sig:crypto.sign(null,Buffer.from(U._test.signedTuple(man.version,man.package.url,man.package.bytes,man.package.sha256)),other.privateKey).toString("base64")});
    assert.throws(()=>U._test.parseManifest(Buffer.from(JSON.stringify(forged))),e=>e.code==="badSignature","another key is refused"); }
  // diagnostics hide personal paths
  fs.mkdirSync(global.Orbit.dataDir,{recursive:true});
  fs.writeFileSync(path.join(global.Orbit.dataDir,"orbitit.log"),"open C:\\Users\\Ana\\AppData\\x mail a@b.com\nok\n");
  const d=U.diagnostics(); assert.ok(!/Ana|a@b\.com/.test(d),d);
  // log cleaning: names, paths, e-mails, URLs and tokens never leave the machine
  const who={user:"Ana",host:"ANA-PC"};
  const dirty=[
    "open C:\\Users\\Ana\\Desktop\\mi proyecto final\\escena 01.aep done",
    "save c:/users/ana/AppData/Roaming/OrbitIt/config.json",
    "net \\\\NAS-CASA\\trabajos\\cliente\\video.mp4 ok",
    "mac /Users/ana/Documents/Proyecto/comp.aep and /Volumes/Disco/render.mov",
    "user Ana on ANA-PC mail ana.lopez+ae@gmail.com",
    "hook https://discord.com/api/webhooks/123456789012345678/AbCdEfGhIjKlMnOpQrStUvWxYz0123456789_-abc?x=1",
    "token ghp_ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef0123 end",
  ].join("\n");
  const c=U.cleanLog(dirty,who);
  for(const bad of [/\bana\b/i,/ANA-PC/i,/escena 01/,/mi proyecto/,/cliente/,/NAS-CASA/,/Proyecto\/comp/,/Disco/,/gmail/,/discord\.com\/api/,/AbCdEf/,/ghp_/,/config\.json/])
    assert.ok(!bad.test(c),"queda "+bad+" en:\n"+c);
  for(const keep of ["….aep done","….json","….mp4 ok","….mov","…@…","[url]","token … end"]) assert.ok(c.includes(keep),"falta "+keep+" en:\n"+c);
  // bounded: the newest lines only, each cut, 3000 characters in all
  fs.writeFileSync(path.join(global.Orbit.dataDir,"orbitit.log"),Array.from({length:500},(_,i)=>"line "+i+" "+"x".repeat(400)).join("\n")+"\n");
  const big=U.diagnostics(); assert.ok(big.length<=3000,big.length); assert.ok(big.includes("line 499")&&!big.includes("line 400 "),"solo lo reciente");
  assert.ok(big.split("\n").every((l)=>l.length<=241),"líneas acotadas");
  console.log("actualizador OK ("+newVer+", "+zip.length+" bytes)");
  process.exit(0);
})().catch(e=>{console.error(e);process.exit(1);});
