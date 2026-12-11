// Fake EDITKIT with public API 1: version/catalog/run with progress + done, focus; panel closed at first.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const src=require("path").resolve(__dirname,"../../cep");
async function setup(opts){
  for (const k of Object.keys(require.cache)) if (k.replace(/\\/g,"/").includes("/cep/js/")) delete require.cache[k];
  const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbapi"));const exts=path.join(tmp,"ext");fs.mkdirSync(exts);
  fs.symlinkSync(src,path.join(exts,"com.orbitit"),"junction");
  fs.mkdirSync(path.join(exts,"EK","CSXS"),{recursive:true});fs.writeFileSync(path.join(exts,"EK","CSXS","manifest.xml"),'ExtensionBundleId="zickfx.com.editkit"');
  Object.defineProperty(process,"platform",{value:"win32",configurable:true});process.env.APPDATA=tmp;
  global.require=require;global.window=global;
  const L={};const st={open:!opts.closed,opened:0,runs:[],focus:0,dock:0};
  const emit=(type,m)=>setTimeout(()=>(L[type]||[]).forEach(f=>f({data:JSON.stringify(m)})),5);
  global.__adobe_cep__={getSystemPath:()=>"file:///"+path.join(exts,"com.orbitit"),getExtensionId:()=>"com.orbitit.bridge",
   getHostEnvironment:()=>JSON.stringify({appId:"AEFT"}),
   addEventListener:(t,f)=>(L[t]=L[t]||[]).push(f),
   requestOpenExtension:()=>{st.opened++; setTimeout(()=>{st.open=true; emit("com.zick.editkit.api",{k:"hello",api:1,editkit:"2.0.4",ready:{quickit:true}});},300);},
   dispatchEvent:(ev)=>{ if(ev.appId===undefined) return; if(!st.open) return;
     const m=JSON.parse(ev.data); if(m.k!=="req")return;
     if(ev.type==="com.zick.editkit.dock"){st.dock++;return;}
     const res=(p,extra)=>emit(ev.type,Object.assign({k:"res",api:1,op:m.op,id:m.id,to:m.from,ok:true,p},extra||{}));
     if(m.op==="version") res({api:1,editkit:"2.0.4",ready:{quickit:true},visible:!!st.visible});
     else if(m.op==="catalog") res({items:[{id:"time.reverse",label:"Invertir",group:"time",entry:{id:"time.reverse"}},{id:"captionit.run",label:"Crear subtítulos",group:"CaptionIt",entry:{tool:"captionit",run:true}}],partial:false});
     else if(m.op==="focus"){st.focus++;res({method:st.visible?"visible":"menu"});}
     else if(m.op==="run"){ st.runs.push(m.p.entry);
       if(m.p.entry.id==="bad") return res(null,{ok:false,err:"unknown"});
       res({job:"j1"});
       const ev2=(o)=>emit(ev.type,Object.assign({k:"evt",api:1,id:m.id,to:m.from,job:"j1"},o));
       setTimeout(()=>ev2({type:"progress",stage:"run",fraction:0.5,msg:"Separando"}),30);
       setTimeout(()=>ev2({type:"done",ok:true,msg:"Hecho"}),80);
     }}};
  require(src+"/js/common.js");return {O:global.Orbit,st,tmp};
}
(async()=>{
  // panel closed: opens it, waits for hello, runs via API with progress and done
  let {O,st}=await setup({closed:true});
  const evs=[];
  let r=await O.editkit.run({kind:"vocalSplit",value:"voice"},{},(e)=>evs.push(e));
  assert.deepStrictEqual(r,{ok:true,msg:"Hecho"},JSON.stringify(r));
  assert.strictEqual(st.opened,1); assert.strictEqual(st.runs.length,1); assert.strictEqual(st.dock,0,"no dock traffic");
  assert.ok(evs.some(e=>e.msg==="Separando"&&e.fraction===0.5),JSON.stringify(evs));
  // errors are mapped
  r=await O.editkit.run({id:"bad"}); assert.strictEqual(r.ok,false); assert.ok(/no reconoce/.test(r.msg));
  // catalog from API, keeps only "open" extra
  const cat=await O.editkit.catalog("es");
  assert.deepStrictEqual(cat.map(x=>x.id),["open","time.reverse","captionit.run"]);
  assert.deepStrictEqual(cat[2].entry,{tool:"captionit",run:true});
  // focus via open entry: no reopen while panel answers
  r=await O.editkit.run({open:true}); assert.ok(r.ok); assert.strictEqual(st.focus,1); assert.strictEqual(st.opened,1);
  // focus closing the panel -> reopened
  ({O,st}=await setup({}));
  const orig=global.__adobe_cep__.dispatchEvent;
  global.__adobe_cep__.dispatchEvent=(ev)=>{ const m=JSON.parse(ev.data); orig(ev); if(m.op==="focus") setTimeout(()=>{st.open=false;},20); };
  r=await O.editkit.run({open:true}); assert.strictEqual(st.opened,1,"reopened after focus lost the panel");
  // visible panel: no focus request, no reopen
  ({O,st}=await setup({}));
  const d2=global.__adobe_cep__.dispatchEvent;
  global.__adobe_cep__.dispatchEvent=(ev)=>{ const m=JSON.parse(ev.data); if(m.op==="version"&&ev.appId!==undefined&&st.open){ setTimeout(()=>(global.__L||[]).forEach(f=>f()),0);} d2(ev); };
  st.visible=true;
  r=await O.editkit.run({open:true}); assert.strictEqual(st.opened,0); 
  console.log("API pública de EDITKIT OK");
  process.exit(0);
})().catch(e=>{console.error(e);process.exit(1)});
