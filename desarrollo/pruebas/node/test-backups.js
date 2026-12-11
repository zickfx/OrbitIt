// Automatic copies of config.json: daily / before migrating, at most 5, restore, broken file recovery.
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const ext=path.resolve(__dirname,"../../cep");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbbk"));
Object.defineProperty(process,"platform",{value:"win32"});
process.env.APPDATA=tmp; global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+ext};
require(ext+"/js/common.js");
const O=global.Orbit;
// first run: defaults written, no copy of nothing
let c=O.readConfig(); assert.strictEqual(O.listBackups().length,0);
// a legacy config: a copy is taken before migrating
const old=O.defaultConfig(); old.migrations=["contexts-2"]; old.presets.Default.contexts.comp=[{id:"mine",type:"action",action:"save"}];
O.writeConfig(old); c=O.readConfig();
let list=O.listBackups(); assert.ok(list.length>=1); assert.ok(list.some(b=>b.reason==="migrate"||b.reason==="daily"));
const before=JSON.parse(fs.readFileSync(list[list.length-1].file,"utf8")); assert.deepStrictEqual(before.migrations,["contexts-2"],"la copia es de antes de migrar");
// same content twice: no new copy
const n=O.listBackups().length; O.backupConfig("manual"); O.backupConfig("manual"); assert.strictEqual(O.listBackups().length,n+1);
// never more than 5
for(let i=0;i<8;i++){ c.presets.Default.contexts.comp.push({id:"x"+i,type:"action",action:"save"}); O.writeConfig(c); O.backupConfig("manual"); }
assert.strictEqual(O.listBackups().length,5,"solo 5");
// restore: the current one is kept, the chosen one comes back
const pick=O.listBackups()[2]; const want=JSON.parse(fs.readFileSync(pick.file,"utf8")).presets.Default.contexts.comp.length;
const cur=require("fs").readFileSync(O.configPath,"utf8"); const r=O.restoreBackup(pick.file); assert.strictEqual(r.presets.Default.contexts.comp.length,want);
assert.ok(O.listBackups().some(b=>require("fs").readFileSync(b.file,"utf8")===cur),"la de antes de restaurar queda guardada");
assert.throws(()=>O.restoreBackup(path.join(tmp,"elsewhere.json")));
// a broken config.json: kept aside, the newest good copy is used
fs.writeFileSync(O.configPath,"{ \"presets\": { cortado");
c=O.readConfig(); assert.ok(c.presets.Default,"se recupera de la copia");
assert.ok(fs.readdirSync(O.backupDir).some(f=>f.startsWith("broken-")),"guarda el roto aparte");
assert.ok(JSON.parse(fs.readFileSync(O.configPath,"utf8")).presets,"config.json vuelve a ser válido");
console.log("copias OK");
