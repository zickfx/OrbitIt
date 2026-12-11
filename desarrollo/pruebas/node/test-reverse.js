const assert = require("assert");
const { build } = require("./mock");
const A = build();
global.PT = 1;
class KProp {
  constructor(name, keys, spatial) { this.name = name; this.matchName = name; this.k = keys.map(k => Object.assign({ inI: 1, outI: 2, inE: [{ speed: 0, influence: 33 }], outE: [{ speed: 0, influence: 33 }], sel: true }, k)); this.isSpatial = !!spatial; this.canVaryOverTime = true; this.propertyType = 1; }
  get numKeys() { return this.k.length; }
  get selectedKeys() { const r = []; this.k.forEach((k, i) => k.sel && r.push(i + 1)); return r; }
  keyTime(i) { return this.k[i - 1].t; } keyValue(i) { return this.k[i - 1].v; }
  keyInInterpolationType(i) { return this.k[i - 1].inI; } keyOutInterpolationType(i) { return this.k[i - 1].outI; }
  keyInTemporalEase(i) { return this.k[i - 1].inE; } keyOutTemporalEase(i) { return this.k[i - 1].outE; }
  keyTemporalAutoBezier() { return false; } keyTemporalContinuous() { return false; }
  setValueAtTime(t, v) { const e = this.k.find(k => Math.abs(k.t - t) < 1e-9); if (e) e.v = v; else { this.k.push({ t, v, inI: 0, outI: 0, inE: null, outE: null, sel: false }); this.k.sort((a, b) => a.t - b.t); this.k.forEach(k => k.sel = false); } }
  setInterpolationTypeAtKey(i, a, b) { this.k[i - 1].inI = a; this.k[i - 1].outI = b; }
  setTemporalAutoBezierAtKey() {} setTemporalContinuousAtKey() {}
  setTemporalEaseAtKey(i, a, b) { this.k[i - 1].inE = a.map(x => ({ speed: x.speed, influence: x.influence })); this.k[i - 1].outE = b.map(x => ({ speed: x.speed, influence: x.influence })); }
  setSelectedAtKey(i, s) { this.k[i - 1].sel = s; }
}
A.PropertyType = { PROPERTY: 1, NAMED_GROUP: 2 };
A.KeyframeEase = function (s, inf) { if (inf < 0.1 || inf > 100) throw new Error("bad influence"); this.speed = s; this.influence = inf; };
const c = new A.CompItem("C"); A.app.project.activeItem = c; c.time = 10;
const l = new A.AVLayer(c, "L"); l.selected = true; c.layersArr.push(l);
const op = new KProp("Opacity", [{ t: 1, v: 0, outE: [{ speed: 5, influence: 0 }] }, { t: 2, v: 10 }, { t: 4, v: 30, inE: [{ speed: 7, influence: 80 }] }]);
l.numProperties = 1; l.property = () => op;
// keys were "selected" but AE drops selection when a key is written: snapshot must handle that
const r = JSON.parse(A.OrbitIt.run({ type: "action", action: "reverseKeysCopy", args: {} }));
assert.ok(r.ok, r.msg); console.log("msg:", r.msg);
const nk = op.k.filter(k => k.t >= 10);
assert.deepStrictEqual(nk.map(k => [k.t, k.v]), [[10, 30], [12, 10], [13, 0]]);
assert.deepStrictEqual(nk.map(k => k.sel), [true, true, true]); assert.ok(op.k.filter(k => k.t < 10).every(k => !k.sel));
// interpolation swapped, ease flipped: original key t=4 inE speed 7 → new key at 10 has outE speed -7
assert.strictEqual(nk[0].outE[0].speed, -7); assert.strictEqual(nk[0].outI, 1); assert.strictEqual(nk[0].inI, 2);
// influence 0 clamped (EDITKIT bug guard) on the key copied from t=1 → its outE becomes inE at 13
assert.strictEqual(nk[2].inE[0].speed, -5); assert.strictEqual(nk[2].inE[0].influence, 0.1);
// negative time is refused
c.time = 0; op.k.forEach(k => k.sel = k.t < 5); 
const r2 = JSON.parse(A.OrbitIt.run({ type: "action", action: "reverseKeysCopy", args: {} }));
assert.ok(r2.ok, r2.msg);
console.log("reverseKeysCopy OK");
