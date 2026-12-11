// EDITKIT with the stable API: variants, aliases and retired ids reach OrbitIt; partial lists are never saved
// and an identical list (same hash) isn't rewritten.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const src=path.resolve(__dirname,"../../cep");
function setup(cat){
  for (const k of Object.keys(require.cache)) if (k.replace(/\\/g,"/").includes("/cep/js/")) delete require.cache[k];
  const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbek"));const exts=path.join(tmp,"ext");fs.mkdirSync(exts);
  fs.symlinkSync(src,path.join(exts,"com.orbitit"),"junction");
  fs.mkdirSync(path.join(exts,"EK","CSXS"),{recursive:true});fs.writeFileSync(path.join(exts,"EK","CSXS","manifest.xml"),'ExtensionBundleId="zickfx.com.editkit"');
  Object.defineProperty(process,"platform",{value:"win32",configurable:true});process.env.APPDATA=tmp;
  global.require=require;global.window=global;
  const L={};
  const emit=(type,m)=>setTimeout(()=>(L[type]||[]).forEach(f=>f({data:JSON.stringify(m)})),5);
  global.__adobe_cep__={getSystemPath:()=>"file:///"+path.join(exts,"com.orbitit"),getExtensionId:()=>"com.orbitit.bridge",
   getHostEnvironment:()=>JSON.stringify({appId:"AEFT"}),addEventListener:(t,f)=>(L[t]=L[t]||[]).push(f),requestOpenExtension:()=>{},
   dispatchEvent:(ev)=>{ if(ev.appId===undefined) return; const m=JSON.parse(ev.data); if(m.k!=="req"||ev.type!=="com.zick.editkit.api")return;
     const res=(p)=>emit(ev.type,{k:"res",api:1,op:m.op,id:m.id,to:m.from,ok:true,p});
     if(m.op==="version") res({api:1,editkit:"2.0.4",ready:{quickit:true},features:["variants"]});
     else if(m.op==="catalog") res(cat.p); }};
  require(src+"/js/common.js");return {O:global.Orbit,tmp,cache:path.join(tmp,"OrbitIt","editkit-catalog.json")};
}
const item=(id,extra)=>Object.assign({id,label:id,group:"G",groupKey:id.split(".")[0],entry:{id}},extra||{});
(async()=>{
  const cat={p:{items:[item("layer.adjustment",{variants:{ctrl:"layer.adjustmentComp"}}),item("layer.adjustmentComp")],partial:false,hash:"h1",
    aliases:{"layer.adjust":"layer.adjustment"},removed:{"time.old":{replacement:"layer.adjustment"}}}};
  let {O,cache}=setup(cat);
  let list=await O.editkit.catalog("es");
  assert.deepStrictEqual(list.find(x=>x.id==="layer.adjustment").variants,{ctrl:"layer.adjustmentComp"});
  assert.deepStrictEqual(O.editkit.meta(),{partial:false,aliases:{"layer.adjust":"layer.adjustment"},removed:{"time.old":{replacement:"layer.adjustment"}}});
  const saved=JSON.parse(fs.readFileSync(cache,"utf8"));
  assert.ok(saved.hash==="h1"&&saved.aliases["layer.adjust"]&&saved.removed["time.old"]);
  // same hash: not rewritten
  const t1=fs.statSync(cache).mtimeMs; fs.utimesSync(cache,new Date(1e12),new Date(1e12));
  await O.editkit.catalog("es"); assert.strictEqual(fs.statSync(cache).mtimeMs,1e12,"identical list rewritten");
  // partial list (EDITKIT still loading): reported as partial, never saved over the full copy
  cat.p={items:[item("layer.adjustment")],partial:true,hash:"h2",aliases:{},removed:{}};
  await O.editkit.catalog("es");
  assert.strictEqual(O.editkit.meta().partial,true);
  assert.strictEqual(JSON.parse(fs.readFileSync(cache,"utf8")).hash,"h1","partial list saved");
  // offline (panel not answering): the saved full copy, with its aliases and retired ids
  const full=fs.readFileSync(cache);
  ({O}=setup({p:null}));
  const c2=path.join(process.env.APPDATA,"OrbitIt","editkit-catalog.json"); fs.mkdirSync(path.dirname(c2),{recursive:true}); fs.writeFileSync(c2,full);
  list=await O.editkit.catalog("es",false);
  assert.ok(list.some(x=>x.id==="layer.adjustment"));
  assert.deepStrictEqual(O.editkit.meta().aliases,{"layer.adjust":"layer.adjustment"});
  assert.strictEqual(O.editkit.meta().partial,false);
  console.log("EDITKIT estable en OrbitIt OK");
  process.exit(0);
})().catch(e=>{console.error(e);process.exit(1);});
