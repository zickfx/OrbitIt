// Installing EDITKIT from OrbitIt: EDITKIT's channel → download → checks → %APPDATA%\Adobe\CEP\extensions\EditKit,
// then the EDITKIT steps of migrate reach every preset.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os"),crypto=require("crypto");
const repo=path.resolve(__dirname,"../../..");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbek"));
const exts=path.join(tmp,"extensions"), root=path.join(exts,"com.orbitit");
fs.cpSync(path.join(repo,"desarrollo","cep"),root,{recursive:true});
Object.defineProperty(process,"platform",{value:"win32"}); process.env.APPDATA=path.join(tmp,"appdata");
process.env["ProgramFiles(x86)"]=path.join(tmp,"pf");
global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+root,evalScript:(c,cb)=>cb&&cb("ok"),dispatchEvent:()=>{},addEventListener:()=>{}};
require(path.join(root,"js","common.js")); require(path.join(root,"js","updates.js"));
const O=global.Orbit,U=O.updates;
// a minimal zip (stored entries)
function zip(files){
  const parts=[],cd=[];let off=0;
  for(const [name,data0] of Object.entries(files)){
    const data=Buffer.from(data0),n=Buffer.from(name);
    const h=Buffer.alloc(30);h.writeUInt32LE(0x04034b50,0);h.writeUInt16LE(20,4);h.writeUInt16LE(0x800,6);h.writeUInt32LE(data.length,18);h.writeUInt32LE(data.length,22);h.writeUInt16LE(n.length,26);
    parts.push(h,n,data);
    const c=Buffer.alloc(46);c.writeUInt32LE(0x02014b50,0);c.writeUInt16LE(20,4);c.writeUInt16LE(20,6);c.writeUInt16LE(0x800,8);c.writeUInt32LE(data.length,20);c.writeUInt32LE(data.length,24);c.writeUInt16LE(n.length,28);c.writeUInt32LE(off,42);
    cd.push(c,n);off+=30+n.length+data.length;
  }
  const cdb=Buffer.concat(cd),e=Buffer.alloc(22);e.writeUInt32LE(0x06054b50,0);e.writeUInt16LE(Object.keys(files).length,8);e.writeUInt16LE(Object.keys(files).length,10);e.writeUInt32LE(cdb.length,12);e.writeUInt32LE(off,16);
  return Buffer.concat([...parts,cdb,e]);
}
const EK_MAN='<ExtensionManifest ExtensionBundleId="zickfx.com.editkit" ExtensionBundleVersion="2.0.3"></ExtensionManifest>';
const good=zip({"mimetype":"application/vnd.adobe.air-ucf-package+zip","CSXS/manifest.xml":EK_MAN,"META-INF/signatures.xml":'<signatures URI="CSXS/manifest.xml"/>',"client/index.html":"<html></html>"});
const url="https://github.com/zickfx/editkit-updates/releases/download/v2.0.3/EDITKIT-2.0.3.zip";
const manifest=(buf,extra)=>Buffer.from(JSON.stringify(Object.assign({schema:1,product:"com.zick.editkit.panel",version:"2.0.3",package:{url,bytes:buf.length,sha256:crypto.createHash("sha256").update(buf).digest("hex")}},extra||{})));
const MAN="https://raw.githubusercontent.com/zickfx/editkit-updates/main/version.json";
let served={};
U._test.setFetcher(async(u)=>{ if(!(u in served)){const e=new Error("404");e.code="notFound";throw e;} return served[u]; });
const dest=path.join(exts,"EditKit");
// a user config with two presets, made before EDITKIT
fs.mkdirSync(O.dataDir,{recursive:true});
const cfg=O.defaultConfig();cfg.presets.Otro=JSON.parse(JSON.stringify(cfg.presets.Default));O.writeConfig(cfg);
let c=O.readConfig();
assert.ok(!c.presets.Default.contexts["layer.audio"],"sin EDITKIT no hay menú de audio");
assert.ok(!O.editkit.installed());
(async()=>{
  // the offer can be closed for a while
  assert.ok(!U.editkitOfferHidden()); U.closeEditkitOffer(); assert.ok(U.editkitOfferHidden()); U.writeState({editkitOfferClosed:Date.now()-31*24*3600*1000}); assert.ok(!U.editkitOfferHidden());
  // tampered, wrong product, unsigned: refused, nothing written
  served[MAN]=manifest(good); served[url]=Buffer.concat([good.slice(0,-1),Buffer.from([good[good.length-1]^1])]);
  await assert.rejects(U.installEditkit(),e=>e.code==="checksum");
  const other=zip({"CSXS/manifest.xml":'<ExtensionManifest ExtensionBundleId="com.someone.else"/>',"META-INF/signatures.xml":"x"});
  served[MAN]=manifest(other); served[url]=other;
  await assert.rejects(U.installEditkit(),e=>e.code==="badArchive");
  const unsigned=zip({"CSXS/manifest.xml":EK_MAN});
  served[MAN]=manifest(unsigned); served[url]=unsigned;
  await assert.rejects(U.installEditkit(),e=>e.code==="badArchive");
  served[MAN]=manifest(good,{product:"com.orbitit"});
  await assert.rejects(U.installEditkit(),e=>e.code==="badManifest");
  served[MAN]=manifest(good,{package:{url:"https://evil.example.com/x.zip",bytes:good.length,sha256:"0".repeat(64)}});
  await assert.rejects(U.installEditkit(),e=>e.code==="badUrl"||e.code==="badManifest");
  assert.ok(!fs.existsSync(dest),"nada instalado");
  // a leftover EditKit folder that isn't EDITKIT is kept aside, not deleted
  fs.mkdirSync(dest,{recursive:true}); fs.writeFileSync(path.join(dest,"mine.txt"),"keep");
  // the good one
  served[MAN]=manifest(good); served[url]=good;
  const steps=[]; const r=await U.installEditkit((k)=>steps.push(k));
  assert.deepStrictEqual(steps,["checking","downloading","verifying","extracting","applying"]);
  assert.strictEqual(r.version,"2.0.3"); assert.ok(!r.already);
  assert.strictEqual(fs.readFileSync(path.join(dest,"CSXS","manifest.xml"),"utf8"),EK_MAN);
  assert.ok(fs.existsSync(path.join(dest,"META-INF","signatures.xml")));
  assert.ok(!fs.existsSync(path.join(dest,"mimetype")),"mimetype fuera (no firmado)");
  assert.ok(!fs.existsSync(path.join(dest,"mine.txt")));
  const aside=fs.readdirSync(path.join(exts,".orbitit-updater")).find(n=>n.startsWith("editkit-previous-"));
  assert.ok(aside&&fs.existsSync(path.join(exts,".orbitit-updater",aside,"mine.txt")),"la carpeta vieja se guarda aparte");
  assert.ok(!fs.existsSync(path.join(exts,".orbitit-updater","editkit-staging")));
  assert.strictEqual(O.editkit.installed(),dest);
  // its actions reach every preset now
  c=O.readConfig();
  for(const p of ["Default","Otro"]){
    assert.ok(c.presets[p].contexts["layer.audio"]&&c.presets[p].contexts["layer.audio"].length,"audio en "+p);
    assert.ok(c.presets[p].contexts.favorites.some(x=>x.id==="fav-editkit"),"carpeta EDITKIT en favoritos de "+p);
    assert.ok(c.presets[p].migrations.includes("editkit-contexts"));
  }
  // already installed: nothing to do
  const again=await U.installEditkit(); assert.ok(again.already);
  console.log("instalar EDITKIT OK");
})().catch(e=>{console.error(e);process.exit(1);});
