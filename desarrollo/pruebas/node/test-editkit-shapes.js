// The fake EDITKIT only hears one event shape; OrbitIt must find it and then stick to it.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const src=require("path").resolve(__dirname,"../../cep");
async function scenario(onlyWithAppId, quickReadyAfter){
  for (const k of Object.keys(require.cache)) if (k.replace(/\\/g,"/").includes("/cep/js/")) delete require.cache[k];
  const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbsh"));const exts=path.join(tmp,"ext");fs.mkdirSync(exts);
  fs.symlinkSync(src,path.join(exts,"com.orbitit"),"junction");
  fs.mkdirSync(path.join(exts,"EK","CSXS"),{recursive:true});fs.writeFileSync(path.join(exts,"EK","CSXS","manifest.xml"),'ExtensionBundleId="zickfx.com.editkit"');
  Object.defineProperty(process,"platform",{value:"win32",configurable:true});process.env.APPDATA=tmp;
  global.require=require;global.window=global;
  const listeners=[];const runs=[];let opened=0;const t0=Date.now();
  global.__adobe_cep__={getSystemPath:()=>"file:///"+path.join(exts,"com.orbitit"),getExtensionId:()=>"com.orbitit.bridge",
   getHostEnvironment:()=>JSON.stringify({appId:"AEFT"}),
   addEventListener:(t,f)=>listeners.push(f),requestOpenExtension:()=>opened++,
   dispatchEvent:(ev)=>{ if(onlyWithAppId ? !ev.appId : ev.appId!==undefined) return;
     const m=JSON.parse(ev.data); if(m.k!=="req")return;
     let p=null; if(m.op==="ping")p=Date.now()-t0>quickReadyAfter;
     if(m.op==="catalog")p=[{id:"time.reverse",label:"Invertir",group:"time"}];
     if(m.op==="run"){runs.push(m.p.entry);p={msg:"ok "+m.p.entry.id,error:false};}
     setTimeout(()=>listeners.forEach(f=>f({data:JSON.stringify({k:"res",op:m.op,to:m.from,id:m.id,p})})),5);}};
  require(src+"/js/common.js");const O=global.Orbit;
  const r=await O.editkit.run({id:"time.reverse"});
  assert.deepStrictEqual(r,{ok:true,msg:"ok time.reverse"},JSON.stringify(r));
  assert.strictEqual(runs.length,1,"run sent exactly once");
  const log=fs.readFileSync(path.join(tmp,"OrbitIt","editkit.log"),"utf8");
  return {log, opened};
}
(async()=>{
  let a=await scenario(false,0); assert.ok(/shape 0/.test(a.log)); 
  let b=await scenario(true,0); assert.ok(/shape 1/.test(b.log));
  let c=await scenario(false,1500); assert.ok(c.log.includes("run"));   // QuickIt still loading at first
  console.log("formas de evento EDITKIT OK");
  process.exit(0);
})().catch(e=>{console.error(e);process.exit(1)});
