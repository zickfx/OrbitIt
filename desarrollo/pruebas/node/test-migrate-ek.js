// EDITKIT detected → favourites get an EDITKIT folder once; reverse-copy not duplicated
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const src=require("path").resolve(__dirname,"../../cep");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbek"));
const exts=path.join(tmp,"ext"); fs.mkdirSync(exts);
fs.symlinkSync(src,path.join(exts,"com.orbitit"),"junction");
fs.mkdirSync(path.join(exts,"EDITKIT","CSXS"),{recursive:true});
fs.writeFileSync(path.join(exts,"EDITKIT","CSXS","manifest.xml"),'<ExtensionManifest ExtensionBundleId="zickfx.com.editkit">');
Object.defineProperty(process,"platform",{value:"win32"});
process.env.APPDATA=tmp;
global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+path.join(exts,"com.orbitit")};
require(src+"/js/common.js");
const O=global.Orbit;
assert.ok(O.editkit.installed(),"detecta EDITKIT");
const cfg=JSON.parse(fs.readFileSync(src+"/shared/default-config.json","utf8"));
cfg.migrations=["contexts-2"];
fs.mkdirSync(path.join(tmp,"OrbitIt"));fs.writeFileSync(O.configPath,JSON.stringify(cfg));
let c=O.readConfig();
assert.deepStrictEqual(c.migrations,["contexts-2","align-folder","keys-reverse-copy","editkit-favorites","editkit-captions","editkit-contexts","editkit-contexts-2","dock-essentials","workflow-1","workflow-2","workflow-3","workflow-4","workflow-5","workflow-6","prop-controller","multi-groups","crowded-rings","layer-more-groups"]);
const flatK=(l)=>l.flatMap(x=>x.items?flatK(x.items):[x]);const keys=flatK(c.presets.Default.contexts.keys).filter(x=>x.action==="reverseKeysCopy");
assert.strictEqual(keys.length,1,"no duplica");
const fav=c.presets.Default.contexts.favorites.filter(x=>x.id==="fav-editkit");
assert.deepStrictEqual(c.presets.Default.contexts.favorites.map(x=>x.id),["fav-solid","fav-adjust","fav-null","fav-editkit"],"tras los favoritos de inicio"); assert.strictEqual(fav[0].type,"folder");
assert.deepStrictEqual(fav[0].items.map(i=>i.type==="folder"?"tools":i.entry.kind||i.entry.tool||"open"),["vocalSplit","vocalSplit","vocalSplit","captionit","open","tools"]);
assert.ok(fav[0].items.filter(i=>i.type!=="folder").every(i=>i.type==="editkit"&&i.label.es&&i.label.en));
assert.deepStrictEqual(fav[0].items[5].items.map(i=>i.entry.tool),["easeit","quickit","alignit","beatit","bounceit","captionit"],"herramientas de EDITKIT");
c.presets.Default.contexts.favorites=c.presets.Default.contexts.favorites.filter(x=>x.id!=="fav-editkit");O.writeConfig(c);c=O.readConfig();
assert.ok(!c.presets.Default.contexts.favorites.some(x=>x.id==="fav-editkit"),"si lo quita no vuelve");
console.log(JSON.stringify(fav[0].items[0]));
console.log("migración EDITKIT OK");
// 0.5.0: EDITKIT folder per context, audio ring, project entries — once
{
  const cx=c.presets.Default.contexts;
  for (const k of ["keys","layers.multi","layer","layer.text","comp"]) {
    const f=cx[k].filter(x=>x.id==="ek-folder-"+k); assert.strictEqual(f.length,1,k);
    assert.ok(f[0].items.length>=5 && f[0].items.length<=8,k+": de 5 a 8 en el primer nivel");
    const leaves=[]; (function w(l){ for (const i of l) { if (i.type==="folder") { assert.ok(i.items.length>=2&&i.items.length<=8&&i.label.es&&i.label.en&&i.icon,k+" subcarpeta "+i.id); w(i.items); } else leaves.push(i); } })(f[0].items);
    assert.ok(leaves.every(i=>i.type==="editkit"&&i.entry&&i.label.es&&i.label.en&&i.icon),k);
  }
  assert.deepStrictEqual(cx["layer.audio"].map(i=>i.entry.kind||i.entry.tool||i.entry.id),["vocalSplit","vocalSplit","vocalSplit","audio.consolidate","audio.import","captionit"]);
  assert.ok(cx.project.some(i=>i.id==="ek-comp-organizeProject"));
  // icons exist
  const icons=JSON.parse(fs.readFileSync(src+"/shared/icons.json","utf8")); const I=icons.icons||icons;
  const all=[]; (function w(l){ for (const i of l) { all.push(i); if (i.type==="folder") w(i.items); } })([].concat(...["keys","layers.multi","layer","layer.text","comp"].map(k=>cx[k].find(x=>x.id==="ek-folder-"+k).items),cx["layer.audio"],fav[0].items));
  for (const it of all) assert.ok(I[it.icon],"icon "+it.icon+" ("+it.id+")");
  // 0.15.0: subfolders; the presets one fills live from EDITKIT; Alt pairs are there
  const keysF=cx.keys.find(x=>x.id==="ek-folder-keys");
  assert.strictEqual(keysF.items[0].ekGroup,"ease.preset.","presets en vivo");
  const ids=all.filter(i=>i.entry&&i.entry.id).map(i=>i.entry.id);
  for (const id of ["layer.adjustment","layer.parentNull","comp.precompose","layer.solid","layer.camera","time.freeze","dist.h","order.name","expr.seed","text.stroke","comp.queue"]) assert.ok(ids.includes(id),"falta "+id);
  assert.strictEqual(new Set(cx.layer.find(x=>x.id==="ek-folder-layer").items.map(i=>i.id)).size,cx.layer.find(x=>x.id==="ek-folder-layer").items.length,"ids únicos");
  // user removes the keys folder: it doesn't come back
  cx.keys=cx.keys.filter(x=>x.id!=="ek-folder-keys"); O.writeConfig(c); c=O.readConfig();
  assert.ok(!c.presets.Default.contexts.keys.some(x=>x.id==="ek-folder-keys"));
  console.log("contextos EDITKIT OK");
}
// 0.15.0: a folder the user changed stays as it is
{
  const cfg2=JSON.parse(fs.readFileSync(src+"/shared/default-config.json","utf8"));
  cfg2.migrations=["contexts-2","align-folder","keys-reverse-copy","editkit-favorites","editkit-captions","editkit-contexts"];
  const ek=(id,es,en,icon)=>({id:"ek-"+id.replace(/\W/g,"-"),type:"editkit",label:{es,en},icon,entry:{id}});
  const comp=cfg2.presets.Default.contexts.comp, layer=cfg2.presets.Default.contexts.layer;
  comp.push({id:"ek-folder-comp",type:"folder",label:{es:"EDITKIT",en:"EDITKIT"},icon:"package",items:[ek("comp.fit","Mío","Mine","shrink")]});
  layer.push({id:"ek-folder-layer",type:"folder",label:{es:"EDITKIT",en:"EDITKIT"},icon:"package",items:[["expr.wiggle","Vibración","Wiggle","activity"],["expr.loop","Bucle","Loop","repeat"],["expr.inertia","Inercia","Inertia","waves"],["expr.autofade","Auto Fade","Auto fade","blend"],["time.freeze","Congelar fotograma","Freeze frame","snowflake"],["layer.adjustment","Capa de ajuste encima","Adjustment layer above","layers-2"],["layer.unparent","Desemparentar","Unparent","unlink"],["layer.stabilizeMotion","Estabilizar","Stabilize","crosshair"]].map(r=>ek(...r))});
  fs.writeFileSync(O.configPath,JSON.stringify(cfg2));
  const c2=O.readConfig(), cx2=c2.presets.Default.contexts;
  assert.deepStrictEqual(cx2.comp.find(x=>x.id==="ek-folder-comp").items.map(i=>i.label.es),["Mío"],"la carpeta cambiada por el usuario no se toca");
  assert.ok(cx2.layer.find(x=>x.id==="ek-folder-layer").items.some(i=>i.type==="folder"),"la de fábrica gana subcarpetas");
  assert.ok(c2.migrations.includes("editkit-contexts-2"));
  console.log("carpetas EDITKIT 0.15.0 OK");
}
