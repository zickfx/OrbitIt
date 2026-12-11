// Emergency brake (revoked versions), beta channel and the always-on update notice.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os"),crypto=require("crypto");
const ext=path.resolve(__dirname,"../../cep");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbbrake"));
Object.defineProperty(process,"platform",{value:"win32"}); process.env.APPDATA=tmp;
global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+ext,evalScript:(c,cb)=>cb&&cb("ok"),dispatchEvent:()=>{},addEventListener:()=>{}};
require(ext+"/js/common.js"); require(ext+"/js/updates.js");
const O=global.Orbit,U=O.updates,V=O.version;
// test signing key for the manifest (the real one isn't in the repo); the client verifies with it
const {publicKey,privateKey}=crypto.generateKeyPairSync("ed25519");
U._test.setUpdateKey(publicKey.export({type:"spki",format:"der"}).toString("base64"));
const [a,b,c]=V.split(".").map(Number);
const lower=a+"."+b+"."+Math.max(0,c-1)===V?(a+"."+Math.max(0,b-1)+".9"):a+"."+b+"."+(c-1), higher=a+"."+b+"."+(c+1), beta=a+"."+b+"."+(c+2);
const sv=U.services().updates;
const man=(v,extra)=>{
  const url="https://github.com/zickfx/orbitit-updates/releases/download/v"+v+"/OrbitIt-"+v+".zip", bytes=10, sha256="0".repeat(64);
  const m=Object.assign({schema:1,product:"com.orbitit",version:v,package:{url,bytes,sha256}},extra||{});
  m.sig=crypto.sign(null,Buffer.from(U._test.signedTuple(v,url,bytes,sha256)),privateKey).toString("base64");
  return Buffer.from(JSON.stringify(m));
};
const served={}; U._test.setFetcher(async(u)=>{ if(!(u in served)){const e=new Error("404");e.code="notFound";throw e;} return served[u]; });
(async()=>{
  assert.ok(U.due(),"comprueba al empezar");
  served[sv.manifest]=man(V); let r=await U.check(false); assert.ok(!r.available&&!r.revoked); assert.ok(!U.due());
  // this version withdrawn, channel points back to an older good one
  served[sv.manifest]=man(lower,{revoked:[{version:V,reason:{es:"Rompe los presets"}}]});
  r=await U.check(false); assert.ok(r.available,"ofrece volver a la buena"); assert.ok(r.revoked);
  assert.strictEqual(U.pending().version,lower); assert.strictEqual(U.revoked().reason.es,"Rompe los presets");
  // not withdrawn: an older version is never offered
  served[sv.manifest]=man(lower); r=await U.check(false); assert.ok(!r.available&&!U.pending()&&!U.revoked());
  // plain strings work too
  assert.deepStrictEqual(U._test.parseRevoked(["1.2.3","x",{version:"2.0.0",reason:"bad"}]).map(x=>x.version),["1.2.3","2.0.0"]);
  // beta: only when asked, and only if newer than stable
  served[sv.manifest]=man(higher); served[sv.beta]=man(beta);
  r=await U.check(false); assert.strictEqual(r.release.version,higher);
  U.setBeta(true); assert.ok(U.due());
  r=await U.check(false); assert.strictEqual(r.release.version,beta); assert.strictEqual(r.release.channel,"beta");
  delete served[sv.beta]; r=await U.check(false); assert.strictEqual(r.release.version,higher,"sin beta.json, la estable");
  console.log("freno y beta OK");
})().catch(e=>{console.error(e);process.exit(1);});
