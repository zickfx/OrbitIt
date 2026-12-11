const flat=(l)=>(l||[]).flatMap(x=>x&&x.items&&x.type==="folder"?flat(x.items):[x]);   // menus since 0.15 group entries into folders
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const ext=require("path").resolve(__dirname,"../../cep");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orb"));
Object.defineProperty(process,"platform",{value:"win32"});
process.env.APPDATA=tmp;
global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+ext};
require(ext+"/js/common.js");
const O=global.Orbit;
// user config: original defaults + a custom comp menu + a second preset
const orig=JSON.parse(fs.readFileSync(require("path").join(__dirname,"fixtures","default-config-0.3.6.json"),"utf8"));
orig.presets.Default.contexts.comp=[{id:"mine",label:"Mío",type:"action",action:"save"}];
orig.presets.Default.contexts["layer.text"]=[{id:"t",label:"Mi texto",type:"action",action:"duplicate"}];
orig.presets.Otro={contexts:{comp:[]},dock:[]};
fs.mkdirSync(path.join(tmp,"OrbitIt"));
fs.writeFileSync(O.configPath,JSON.stringify(orig));
let c=O.readConfig();
assert.deepStrictEqual(c.migrations,["contexts-2","align-folder","keys-reverse-copy","dock-essentials","workflow-1","workflow-2","workflow-3","workflow-4","workflow-5","workflow-6","prop-controller","multi-groups","crowded-rings","layer-more-groups"]);
assert.strictEqual(c.presets.Default.contexts["viewer.layer"][0].view,"align","viewer.layer nuevo: con la carpeta Alinear");
{const flat=(l)=>l.flatMap(x=>x.items?flat(x.items):[x]);const k=flat(c.presets.Default.contexts.keys).map(x=>x.action);assert.strictEqual(k[k.indexOf("reverseKeys")+1],"reverseKeysCopy","añade duplicar invertido tras invertir");}
assert.strictEqual(c.presets.Default.contexts.comp[0].id,"mine","conserva lo del usuario");
assert.strictEqual(c.presets.Default.contexts["layer.text"][0].id,"t","no pisa un contexto existente");
assert.ok(c.presets.Default.contexts["layers.multi"].length===6);
// 0.12: every preset gets the steps, each with its own list (the active one inherits the old global list)
assert.ok(c.presets.Otro.contexts["layers.multi"],"también los demás presets");
assert.deepStrictEqual(c.presets.Otro.migrations,c.migrations,"cada preset con su lista");
delete c.presets.Otro.contexts["layers.multi"]; O.writeConfig(c);
assert.ok(!O.readConfig().presets.Otro.contexts["layers.multi"],"lo quitado en otro preset no vuelve");
// a legacy config (global list, no per-preset lists): the active preset keeps its steps, the others get them
{const leg=JSON.parse(JSON.stringify(orig));leg.migrations=["contexts-2"];delete leg.presets.Default.contexts["layers.multi"];
  O.writeConfig(leg);const r=O.readConfig();
  assert.ok(!r.presets.Default.contexts["layers.multi"],"el activo no repite contexts-2");
  assert.ok(r.presets.Otro.contexts["layers.multi"].length>0,"el otro preset sí lo recibe");}
// the old list may come from another preset: the folder steps (workflow-5/6) look again
{const leg=O.defaultConfig();leg.presets.Default.contexts.comp=leg.presets.Default.contexts.comp.filter(x=>x.id!=="c-comp").concat([{id:"c-settings",type:"command",cmd:2007}]);
  leg.migrations=["contexts-2","align-folder","keys-reverse-copy","dock-essentials","workflow-1","workflow-2","workflow-3","workflow-4","workflow-5","workflow-6"];
  O.writeConfig(leg);const r=O.readConfig().presets.Default.contexts.comp;
  assert.strictEqual(r.filter(x=>x.id==="c-comp").length,1,"carpeta Composición al separar las listas");assert.ok(!r.some(x=>x.id==="c-settings"));}
O.writeConfig(c);
// user deletes a new context → must not come back
delete c.presets.Default.contexts["viewer.comp"]; O.writeConfig(c);
c=O.readConfig();
assert.ok(!c.presets.Default.contexts["viewer.comp"],"no vuelve a aparecer");
// no config at all → defaults
fs.unlinkSync(O.configPath); c=O.readConfig(); assert.ok(c.presets.Default.contexts["prop"]);
// "Align" folder in "Layer in viewer"
{
  const def=O.defaultConfig(), others=def.migrations&&def.migrations.length?def.migrations:["contexts-2","keys-reverse-copy","editkit-favorites","editkit-captions","editkit-contexts"];
  const FACT=["vl-anchor","vl-fit","vl-ch","vl-cv","vl-reset","vl-3d","vl-null","vl-dup"];
  const factory=FACT.map(id=>({id,type:"action",action:id,label:{es:id}}));   // as 0.3.x shipped it (0.15 removed Centre H/V)
  assert.deepStrictEqual(factory.map(x=>x.id),FACT,"la lista de fábrica sigue igual");
  const run=(ring)=>{const cfg=JSON.parse(JSON.stringify(def));cfg.migrations=others.filter(n=>n!=="align-folder").concat("crowded-rings");
    if(ring===undefined)delete cfg.presets.Default.contexts["viewer.layer"];else cfg.presets.Default.contexts["viewer.layer"]=JSON.parse(JSON.stringify(ring));
    fs.writeFileSync(O.configPath,JSON.stringify(cfg));const r=O.readConfig();assert.ok(r.migrations.includes("align-folder"));return r.presets.Default.contexts["viewer.layer"];};
  let v=run(factory);
  assert.strictEqual(v.length,9);assert.strictEqual(v[0].view,"align","de fábrica: primera");assert.deepStrictEqual(v.slice(1).map(x=>x.id),FACT,"el resto intacto");
  assert.ok(v[0].items.some(x=>x.type==="align"&&x.dir==="target"));
  const mine=[{id:"x1",type:"action",action:"duplicate",label:"Mío"}].concat(factory.slice(2));
  v=run(mine);
  assert.strictEqual(v.length,mine.length+1);assert.strictEqual(v[v.length-1].view,"align","personalizada: al final");
  assert.deepStrictEqual(v.slice(0,-1),mine,"lo del usuario intacto");
  v=run([factory[0],{id:"own",type:"folder",view:"align",label:"Mi alineado",items:[]}]);
  assert.strictEqual(v.filter(x=>x.view==="align").length,1,"nunca duplica");assert.strictEqual(v[1].id,"own");
  v=run(undefined);
  assert.ok(v===undefined,"sin menú: no lo crea");
  // removed later → doesn't come back
  const cfg=O.readConfig();cfg.presets.Default.contexts["viewer.layer"]=factory;O.writeConfig(cfg);
  assert.strictEqual(O.readConfig().presets.Default.contexts["viewer.layer"].length,8,"si la quitas, no vuelve");
}
// fixed actions (dock): Comp Settings, Trim In and Trim Out first, only what's missing, max 7
{
  const def=O.defaultConfig();
  const run=(dock)=>{const cfg=JSON.parse(JSON.stringify(def));cfg.migrations=["contexts-2","align-folder","keys-reverse-copy","workflow-1","workflow-2"];
    cfg.presets.Default.dock=JSON.parse(JSON.stringify(dock));fs.writeFileSync(O.configPath,JSON.stringify(cfg));
    const r=O.readConfig();assert.ok(r.migrations.includes("dock-essentials"));return r.presets.Default.dock;};
  const own=[{id:"a",type:"effect",matchName:"ADBE Black&White",label:"BN"},{id:"b",type:"command",cmd:10200,label:"Caché"},{id:"c",type:"action",action:"newNull",label:"Null"}];
  let d=run(own);
  assert.deepStrictEqual(d.map(x=>x.id),["a","b","c","d-compsettings","d-trimin","d-trimout"],"añade las 3 detrás: los botones del usuario no cambian de sitio");
  d=run([{id:"x",type:"action",action:"trimIn",label:"Mi recorte"}].concat(own));
  assert.deepStrictEqual(d.map(x=>x.id),["x","a","b","c","d-compsettings","d-trimout"],"no duplica lo que ya está");
  d=run(own.concat([{id:"e",type:"action",action:"save"},{id:"f",type:"action",action:"duplicate"},{id:"g",type:"action",action:"split"}]));
  assert.strictEqual(d.length,7);assert.strictEqual(d[6].id,"d-compsettings","solo lo que cabe (máx. 7)");
  d=run([]);assert.strictEqual(d.length,3,"barra vacía: las 3");
  // removed later → doesn't come back
  const cfg=O.readConfig();cfg.presets.Default.dock=[];O.writeConfig(cfg);
  assert.strictEqual(O.readConfig().presets.Default.dock.length,0,"si las quitas, no vuelven");
  assert.deepStrictEqual(def.presets.Default.dock.slice(0,3).map(x=>x.id),["d-compsettings","d-trimin","d-trimout"],"config de fábrica");
}
// 0.11.0: tools that save the most clicks (workflow-1 / workflow-2), only into menus that exist, never twice
{
  const def=O.defaultConfig(), fx=JSON.parse(fs.readFileSync(path.join(__dirname,"fixtures","default-config-0.3.6.json"),"utf8"));
  const cfg=JSON.parse(JSON.stringify(fx));cfg.migrations=["contexts-2","align-folder","keys-reverse-copy","dock-essentials"];
  delete cfg.presets.Default.contexts["project.items"];
  fs.writeFileSync(O.configPath,JSON.stringify(cfg));
  let r=O.readConfig().presets.Default.contexts;
  const acts=(l)=>flat(l).map(x=>x.action);
  const k=acts(r.keys),at=k.indexOf("reverseKeysCopy");
  if(at>=0)assert.deepStrictEqual(k.slice(at+1,at+3),["copyEase","pasteEase"],"copiar/pegar easing tras duplicar invertido");
  else{assert.ok(k.includes("copyEase")&&k.includes("pasteEase"));}
  const more=flat(r.layer.find(x=>x.id==="l-more").items).map(x=>x.action);
  for(const a of ["moveToPlayhead","extendToComp","freezeFrame","addMarker","matteToAbove","trimToKeys","selectSameLabel"])assert.ok(more.includes(a),"Capa › Más: "+a);
  assert.ok(!r["project.items"],"no crea Elementos del proyecto si no existe");
  // second read: nothing doubles
  const again=O.readConfig().presets.Default.contexts;
  assert.strictEqual(acts(again.keys).filter(a=>a==="copyEase").length,1);
  // user removes them → they don't come back
  const c2=O.readConfig();const dropDeep=(l)=>l.filter(x=>x.action!=="pasteEase").map(x=>x.items?Object.assign(x,{items:dropDeep(x.items)}):x);c2.presets.Default.contexts.keys=dropDeep(c2.presets.Default.contexts.keys);O.writeConfig(c2);
  assert.ok(!acts(O.readConfig().presets.Default.contexts.keys).includes("pasteEase"),"si lo quitas, no vuelve");
  // project.items present → deep duplicate second
  const c3=JSON.parse(JSON.stringify(def));c3.migrations=["contexts-2","align-folder","keys-reverse-copy","dock-essentials","workflow-1"];
  c3.presets.Default.contexts["project.items"]=c3.presets.Default.contexts["project.items"].filter(x=>x.id!=="pi-deepdup");
  fs.writeFileSync(O.configPath,JSON.stringify(c3));
  assert.strictEqual(O.readConfig().presets.Default.contexts["project.items"][1].action,"deepDuplicate");
}
// 0.11.0 round 2 (workflow-3): wiggle/bake in Property menus, rename in several layers, fit comp, guide layer
{
  const def=O.defaultConfig(), fx=JSON.parse(fs.readFileSync(path.join(__dirname,"fixtures","default-config-0.3.6.json"),"utf8"));
  const cfg=JSON.parse(JSON.stringify(fx));cfg.migrations=["contexts-2","align-folder","keys-reverse-copy","dock-essentials","workflow-1","workflow-2"];
  fs.writeFileSync(O.configPath,JSON.stringify(cfg));
  const r=O.readConfig().presets.Default.contexts, acts=(l)=>flat(l).map(x=>x.action);
  if(r.prop){const p=flat(r.prop).map(x=>x.id);assert.ok(acts(r.prop).includes("wiggleSliders")&&acts(r.prop).includes("bakeExpression"));
    if(p.includes("pr-wiggle"))assert.strictEqual(p[p.indexOf("pr-wiggle")+1],"pr-wigglesl","junto al wiggle");}
  if(r["layers.multi"])assert.strictEqual(acts(r["layers.multi"]).filter(a=>a==="batchRename").length,1);
  if(r.comp){const ci=r.comp.map(x=>x.id),f=r.comp.find(x=>x.id==="c-comp");
    assert.ok(f&&f.type==="folder","comp: carpeta Composición");const fi=f.items.map(x=>x.id);
    assert.ok(fi.includes("c-fitlayers")&&!ci.includes("c-fitlayers")&&!ci.includes("c-trim"),"ajustar a capas y recortar dentro de la carpeta");
    if(fi.includes("c-trim"))assert.strictEqual(fi[fi.indexOf("c-trim")+1],"c-fitlayers");
    assert.ok(r.comp.length<=8,"rueda de comp sin saturar: "+r.comp.length);}
  {const more=r.layer.find(x=>x.id==="l-more").items, org=more.find(x=>x.id==="lm-org");
    assert.ok(org&&org.type==="folder","Capa › Más: carpeta Organizar");
    assert.deepStrictEqual(org.items.map(x=>x.action),["toggleGuide","selectSameType","explodeShapes"],"Organizar: guía (workflow-3 ya la encuentra dentro de la carpeta de fábrica), mismo tipo, separar");
    for(const a of ["toggleGuide","selectSameType","explodeShapes"])assert.ok(!more.some(x=>x.action===a),"no quedan sueltos: "+a);}
  const again=O.readConfig().presets.Default.contexts;
  assert.strictEqual(acts(again.prop).filter(a=>a==="bakeExpression").length,r.prop?1:0,"no duplica");
  for(const k of ["prop","prop.position","layers.multi","comp"])for(const it of def.presets.Default.contexts[k])assert.ok(it.id,"ids");
}
// workflow-5 on a config that already ran workflow-3/4 (0.11 previews): the loose items move into the folder, keeping the user's copies
{
  const cfg=O.readConfig();const more=cfg.presets.Default.contexts.layer.find(x=>x.id==="l-more");
  more.items=more.items.filter(x=>x.id!=="lm-org").concat([{id:"mine",type:"action",action:"toggleGuide",label:{es:"Mi guía"}},{id:"lm-type",type:"action",action:"selectSameType"}]);
  cfg.presets.Default.migrations=cfg.presets.Default.migrations.filter(m=>m!=="workflow-5");O.writeConfig(cfg);
  const m2=O.readConfig().presets.Default.contexts.layer.find(x=>x.id==="l-more").items;
  const org=m2.find(x=>x.id==="lm-org");assert.deepStrictEqual(org.items.map(x=>x.id),["mine","lm-type"],"conserva los tuyos");
  assert.strictEqual(m2.filter(x=>x.action==="toggleGuide").length,0);
  assert.strictEqual(O.readConfig().presets.Default.contexts.layer.find(x=>x.id==="l-more").items.filter(x=>x.id==="lm-org").length,1,"no duplica");
}
// workflow-6: a removed item stays removed; the user's own copy is kept
{
  const cfg=O.readConfig(),ctx=cfg.presets.Default.contexts;
  ctx.comp=[{id:"x",type:"command",cmd:2071},{id:"mine",type:"command",cmd:2007,label:{es:"Mis ajustes"}},{id:"c-render",type:"command",cmd:2161}];
  cfg.presets.Default.migrations=cfg.presets.Default.migrations.filter(m=>m!=="workflow-6");O.writeConfig(cfg);
  const c=O.readConfig().presets.Default.contexts.comp;
  assert.deepStrictEqual(c.map(x=>x.id),["x","c-comp"]);
  assert.deepStrictEqual(c[1].items.map(x=>x.id),["mine","c-fitlayers","c-render"],"sin recortar (quitado), con el tuyo");
}
// prop-controller: a folder in Several layers and an entry after Wiggle + sliders; never twice, not where the user has one
{
  const cfg=O.readConfig(),ctx=cfg.presets.Default.contexts;
  ctx["layers.multi"]=[{id:"m-null",type:"action",action:"parentToNull"}];
  ctx.prop=[{id:"pr-wigglesl",type:"action",action:"wiggleSliders"},{id:"pr-loop",type:"action",action:"expression"}];
  ctx["prop.position"]=[{id:"mine",type:"action",action:"propSlider"}];
  cfg.presets.Default.migrations=cfg.presets.Default.migrations.filter(m=>m!=="prop-controller");O.writeConfig(cfg);
  const c=O.readConfig().presets.Default.contexts;
  assert.deepStrictEqual(c["layers.multi"].map(x=>x.id),["m-null","mm-ctrl"]);
  assert.deepStrictEqual(c["layers.multi"][1].items.map(x=>x.args.prop),["selected","position","scale","rotation","opacity"]);
  assert.deepStrictEqual(c.prop.map(x=>x.id),["pr-wigglesl","pr-ctrl","pr-loop"]);
  assert.deepStrictEqual(c["prop.position"].map(x=>x.id),["mine"],"ya tenía uno");
}
// multi-groups: an old 13-entry Several layers ring folds into Align & Distribute / Timing / Parent
{
  const cfg=O.readConfig(),ctx=cfg.presets.Default.contexts;
  const A=(id,action,extra)=>Object.assign({id,type:"action",action},extra||{});
  ctx["layers.multi"]=[{id:"m-align",type:"folder",label:{es:"Alinear",en:"Align"},items:[A("m-left","alignLayers")]},A("m-disth","distributeLayers"),A("m-distv","distributeLayers"),
    A("m-stagger","staggerLayers"),A("m-seq","sequenceLayers"),A("m-null","parentToNull"),A("m-precomp","precompose"),A("mine","moveToPlayhead",{label:{es:"Mío"}}),A("ek","x")];
  cfg.presets.Default.migrations=cfg.presets.Default.migrations.filter(m=>m!=="multi-groups");O.writeConfig(cfg);
  const r=O.readConfig().presets.Default.contexts["layers.multi"];
  assert.deepStrictEqual(r.map(x=>x.id),["m-align","mm-time","m-null","m-precomp","ek"],"Emparentar con un solo elemento se queda suelto");
  assert.deepStrictEqual(r[0].items.map(x=>x.id),["m-left","m-disth","m-distv"]);assert.strictEqual(r[0].label.es,"Alinear y distribuir");
  assert.deepStrictEqual(r[1].items.map(x=>x.id),["m-stagger","m-seq","mine"],"sin cascada (quitada), con el tuyo");
}
// crowded-rings: Keyframes folds into Interpolation / Reverse / Copy easing; Centre H/V leave Layer in viewer
{
  const cfg=O.readConfig(),ctx=cfg.presets.Default.contexts;
  const E=(id,args)=>({id,type:"action",action:"ease",args});
  ctx.keys=[E("k-easy",{in:33.33,out:33.33}),E("k-in",{in:33.33}),E("mine",{out:33.33}),{id:"k-linear",type:"action",action:"linear"},
    {id:"k-reverse",type:"action",action:"reverseKeys"},{id:"k-copyease",type:"action",action:"copyEase"}];
  ctx["viewer.layer"]=[{id:"vl-align",type:"folder",view:"align",items:[]},{id:"vl-ch",type:"action",action:"alignLayers"},{id:"vl-dup",type:"action",action:"duplicate"}];
  cfg.presets.Default.migrations=cfg.presets.Default.migrations.filter(m=>m!=="crowded-rings");O.writeConfig(cfg);
  const c=O.readConfig().presets.Default.contexts;
  assert.deepStrictEqual(c.keys.map(x=>x.id),["k-easy","k-interp","k-reverse","k-copyease"],"un solo elemento no hace carpeta");
  assert.deepStrictEqual(c.keys[1].items.map(x=>x.id),["k-in","mine","k-linear"]);
  assert.deepStrictEqual(c["viewer.layer"].map(x=>x.id),["vl-align","vl-dup"]);
}
// layer-more-groups: Capa › Más folds Timing and Switches; your own copies go in, the rest keep their place
{
  const cfg=O.readConfig(),ctx=cfg.presets.Default.contexts;
  const A=(id,action)=>({id,type:"action",action});
  const more=ctx.layer.find(x=>x.id==="l-more");
  more.items=[A("lm-3d","toggle3D"),A("lm-seq","sequenceLayers"),A("mine","trimIn"),A("lm-reset","resetTransform"),A("lm-solo","toggleSolo"),A("lm-freeze","freezeFrame"),A("lm-label","selectSameLabel")];
  cfg.presets.Default.migrations=cfg.presets.Default.migrations.filter(m=>m!=="layer-more-groups");O.writeConfig(cfg);
  const m=O.readConfig().presets.Default.contexts.layer.find(x=>x.id==="l-more");
  assert.deepStrictEqual(m.items.map(x=>x.id),["lm-switch","lm-time","lm-reset","lm-label"]);
  assert.deepStrictEqual(m.items[1].items.map(x=>x.id),["lm-seq","mine","lm-freeze"],"tus copias, sin las quitadas");
  assert.deepStrictEqual(m.items[0].items.map(x=>x.id),["lm-3d","lm-solo"]);
  const fresh=O.defaultConfig().presets.Default.contexts.layer.find(x=>x.id==="l-more");
  assert.ok(fresh.items.length<=8,"Más de fábrica: "+fresh.items.length);
}
console.log("migración OK");
