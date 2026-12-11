// Automatic error reports: only real bugs are queued (no network noise, no duplicates).
const assert=require("assert"),fs=require("fs"),path=require("path"),os=require("os");
const ext=path.resolve(__dirname,"../../cep");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"orbrep"));
Object.defineProperty(process,"platform",{value:"win32"}); process.env.APPDATA=tmp;
global.require=require; global.window=global;
global.__adobe_cep__={getSystemPath:()=>"file:///"+ext,evalScript:(c,cb)=>cb&&cb("ok"),dispatchEvent:()=>{},addEventListener:()=>{}};
require(ext+"/js/common.js"); require(ext+"/js/updates.js");
const U=global.Orbit.updates;
U.setReportConsent(true);
for (const m of ["Failed to fetch","connect ECONNREFUSED 127.0.0.1:47321","getaddrinfo ENOTFOUND raw.githubusercontent.com","Script error.","request timed out","EBUSY: resource busy or locked"])
  assert.strictEqual(U.recordError("panel",m,""),false,"ruido: "+m);
assert.strictEqual(U.pendingReports(),0);
assert.strictEqual(U.recordError("panel","TypeError: Cannot read properties of undefined (reading 'id')","at renderWheel (editor.js:120)"),true);
assert.strictEqual(U.recordError("panel","TypeError: Cannot read properties of undefined (reading 'id')","at renderWheel (editor.js:120)"),false,"sin duplicados");
assert.strictEqual(U.pendingReports(),1);
// anonymous usage count: nothing without permission, only these fields, errors counted (not noise)
(async()=>{
  assert.strictEqual(U.usageConsent(),true,"activado por defecto"); assert.strictEqual(U.reportConsent(),true,"activado por defecto");
  U.setUsageConsent(false); assert.strictEqual(await U.usagePing("25.0","es"),false,"apagado no se envía"); U.setUsageConsent(true);
  fs.writeFileSync(path.join(tmp,"OrbitIt","bitacora.json"),JSON.stringify({opens:12,runs:4}));
  const p=U.usagePayload("25.0.1x23","es");
  assert.deepStrictEqual(Object.keys(p).sort(),["ae","channel","errors","id","language","opens","os","runs","version"]);
  assert.ok(/^[0-9a-f]{20}$/.test(p.id)); assert.strictEqual(U.installId(),p.id,"el id se mantiene");
  assert.strictEqual(p.opens,12); assert.strictEqual(p.errors,2,"cuenta cada vez que pasa un error real, no el ruido");
  console.log("test-error-reports OK");
})().catch((e)=>{ console.error(e); process.exit(1); });
