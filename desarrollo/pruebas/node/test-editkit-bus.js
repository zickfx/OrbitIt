const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const src=require("path").resolve(__dirname,"../../cep");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbbus"));const exts=path.join(tmp,"ext");fs.mkdirSync(exts);
fs.symlinkSync(src,path.join(exts,"com.orbitit"),"junction");
fs.mkdirSync(path.join(exts,"EK","CSXS"),{recursive:true});fs.writeFileSync(path.join(exts,"EK","CSXS","manifest.xml"),'ExtensionBundleId="zickfx.com.editkit"');
Object.defineProperty(process,"platform",{value:"win32"});process.env.APPDATA=tmp;
global.require=require;global.window=global;
const listeners=[];const seen=[];let opened=0;
global.__adobe_cep__={getSystemPath:()=>"file:///"+path.join(exts,"com.orbitit"),getExtensionId:()=>"com.orbitit.bridge",
 addEventListener:(t,f)=>listeners.push(f),requestOpenExtension:()=>opened++,
 dispatchEvent:(ev)=>{const m=JSON.parse(ev.data);seen.push(m);if(m.k!=="req")return;
   let p=null;if(m.op==="ping")p={v:"2.0.4"};if(m.op==="catalog")p=[{id:"time.dupReverse",label:"Duplicar e invertir",group:"time"}];
   if(m.op==="run")p=m.p.entry.kind==="vocalSplit"?null:{msg:"hecho "+m.p.entry.id};
   if(m.op==="run"&&m.p.entry.kind==="vocalSplit")return; // long task: no reply
   setTimeout(()=>listeners.forEach(f=>f({data:JSON.stringify({k:"res",op:m.op,to:m.from,id:m.id,p})})),5);}};
require(src+"/js/common.js");const O=global.Orbit;
(async()=>{
 const cat=await O.editkit.catalog("es_ES",true);
 assert.strictEqual(cat.length,5);assert.strictEqual(cat[4].icon,"spline");
 assert.ok(fs.existsSync(path.join(tmp,"OrbitIt","editkit-catalog.json")));
 let r=await O.editkit.run({id:"time.dupReverse"});assert.deepStrictEqual(r,{ok:true,msg:"hecho time.dupReverse"});
 r=await O.editkit.run({open:true});assert.ok(r.ok&&opened===1);
 console.log("bus EDITKIT OK", seen.map(s=>s.op).join(","));
 process.exit(0);
})().catch(e=>{console.error(e);process.exit(1)});
