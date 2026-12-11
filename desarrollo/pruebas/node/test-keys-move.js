// keysToPlayhead, cascadeKeys, selectSameType and explodeShapes (host.jsx) on mocks.
const assert = require("assert");
const { build } = require("./mock");
let pass = 0;
function t(name, fn) { try { fn(build()); pass++; console.log("ok  ", name); } catch (e) { console.log("FAIL", name, "\n   ", e.stack); process.exitCode = 1; } }
class KProp {
  constructor(name, keys) { this.name = name; this.matchName = name; this.canVaryOverTime = true; this.propertyType = 1; this.isSpatial = false;
    this.k = keys.map((k) => Object.assign({ inI: 6613, outI: 6613, inE: [{ speed: 0, influence: 33 }], outE: [{ speed: 0, influence: 33 }], sel: true }, k)); }
  get numKeys() { return this.k.length; }
  get selectedKeys() { const r = []; this.k.forEach((k, i) => k.sel && r.push(i + 1)); return r; }
  keyTime(i) { return this.k[i - 1].t; } keyValue(i) { return this.k[i - 1].v; }
  keyInInterpolationType(i) { return this.k[i - 1].inI; } keyOutInterpolationType(i) { return this.k[i - 1].outI; }
  keyInTemporalEase(i) { return this.k[i - 1].inE; } keyOutTemporalEase(i) { return this.k[i - 1].outE; }
  keyTemporalAutoBezier() { return false; } keyTemporalContinuous() { return false; }
  removeKey(i) { this.k.splice(i - 1, 1); }
  setValueAtTime(t, v) { const e = this.k.find((k) => Math.abs(k.t - t) < 1e-9); if (e) e.v = v; else { this.k.push({ t, v, inI: 6613, outI: 6613, inE: null, outE: null, sel: false }); this.k.sort((a, b) => a.t - b.t); } }
  setInterpolationTypeAtKey(i, a, b) { this.k[i - 1].inI = a; this.k[i - 1].outI = b; }
  setTemporalAutoBezierAtKey() {} setTemporalContinuousAtKey() {}
  setTemporalEaseAtKey(i, a, b) { this.k[i - 1].inE = a.map((x) => ({ speed: x.speed, influence: x.influence })); this.k[i - 1].outE = b.map((x) => ({ speed: x.speed, influence: x.influence })); }
  setSelectedAtKey(i, s) { this.k[i - 1].sel = s; }
}
function setup(A, n) {
  A.PropertyType = { PROPERTY: 1, NAMED_GROUP: 2 };
  Object.setPrototypeOf(KProp.prototype, A.Property.prototype);   // keyedProps() checks instanceof Property
  const c = new A.CompItem("C"); A.app.project.activeItem = c;
  for (let i = 0; i < n; i++) { const l = new A.AVLayer(c, "L" + (i + 1)); c.layersArr.push(l); }
  return c;
}
function attach(l, p) { l.numProperties = 1; l.property = () => p; p.propertyDepth = 1; p.propertyGroup = () => l; }
const run = (A, action, args) => A.runJSON({ type: "action", action, args: args || {} });

t("keyframes al cabezal: el primero cae en el cabezal y conservan el easing", (A) => {
  const c = setup(A, 1); c.time = 5;
  const p = new KProp("Opacity", [{ t: 1, v: 0, outE: [{ speed: 3, influence: 70 }], outI: 6612 }, { t: 2, v: 50 }, { t: 8, v: 9, sel: false }]);
  attach(c.layersArr[0], p); c.selectedProperties = [p];
  const r = run(A, "keysToPlayhead"); assert.ok(r.ok, r.msg);
  assert.deepStrictEqual(p.k.map((k) => [k.t, k.v]), [[5, 0], [6, 50], [8, 9]]);
  assert.strictEqual(p.k[0].outE[0].influence, 70); assert.strictEqual(p.k[0].outI, 6612);
  assert.deepStrictEqual(p.k.map((k) => k.sel), [true, true, false], "solo quedan seleccionados los movidos");
});
t("keyframes al cabezal: Alt alinea el último, y no deja nada antes del 0", (A) => {
  const c = setup(A, 1); c.time = 3;
  const p = new KProp("Opacity", [{ t: 1, v: 0 }, { t: 2, v: 1 }]); attach(c.layersArr[0], p); c.selectedProperties = [p];
  A.ScriptUI.environment.keyboardState.altKey = true;
  assert.ok(run(A, "keysToPlayhead").ok); assert.deepStrictEqual(p.k.map((k) => k.t), [2, 3]);
  c.time = 0.5; assert.ok(!run(A, "keysToPlayhead").ok, "quedaría en -1"); assert.deepStrictEqual(p.k.map((k) => k.t), [2, 3], "sin cambios");
  c.selectedProperties = []; assert.ok(!run(A, "keysToPlayhead").ok, "sin keyframes: avisa");
});
t("keyframes en cascada: cada capa N frames después, las capas no se mueven", (A) => {
  const c = setup(A, 3); c.frameRate = 25; c.frameDuration = 0.04;
  const ps = c.layersArr.map((l, i) => { const p = new KProp("Opacity", [{ t: 1, v: 0, sel: false }, { t: 2, v: 100, sel: false }]); attach(l, p); l.selected = true; return p; });
  const r = run(A, "cascadeKeys", { frames: 5 }); assert.ok(r.ok, r.msg);
  assert.deepStrictEqual(ps.map((p) => Math.round(p.k[0].t * 100) / 100), [1, 1.2, 1.4]);
  assert.deepStrictEqual(c.layersArr.map((l) => l.startTime), [0, 0, 0]);
  A.ScriptUI.environment.keyboardState.shiftKey = true;
  ps.forEach((p) => p.k.forEach((k, i) => (k.t = i + 1)));
  assert.ok(run(A, "cascadeKeys", { frames: 5 }).ok);
  assert.deepStrictEqual(ps.map((p) => Math.round(p.k[0].t * 100) / 100), [1.4, 1.2, 1], "Shift: al revés");
});
t("seleccionar mismo tipo", (A) => {
  const c = setup(A, 0);
  c.layersArr.push(new A.TextLayer(c, "T1"), new A.ShapeLayer(c, "S"), new A.TextLayer(c, "T2"), new A.AVLayer(c, "V"));
  c.layersArr[0].selected = true;
  assert.ok(run(A, "selectSameType").ok);
  assert.deepStrictEqual(c.layersArr.map((l) => l.selected), [true, false, true, false]);
});
t("separar grupos de forma: una capa por grupo, en orden, y la original oculta", (A) => {
  const c = setup(A, 0); const S = new A.ShapeLayer(c, "Logo"); c.layersArr.push(S); S.selected = true; S.enabled = true;
  const mkRoot = (items) => ({ items, get numProperties() { return this.items.length; }, property(j) { if (typeof j === "string") return this.items.find((x) => x.matchName === j); const it = this.items[j - 1], self = this; return Object.assign(it, { remove() { self.items.splice(self.items.indexOf(it), 1); } }); } });
  S.root = mkRoot([{ matchName: "ADBE Vector Group", name: "A" }, { matchName: "ADBE Vector Graphic - Fill", name: "Fill" }, { matchName: "ADBE Vector Shape - Rect", name: "Suelto" }, { matchName: "ADBE Vector Group", name: "B" }, { matchName: "ADBE Vector Group", name: "C" }]);
  A.ShapeLayer.prototype.property = function (n) { return n === "ADBE Root Vectors Group" ? this.root : null; };
  A.ShapeLayer.prototype.moveBefore = A.Layer.prototype.moveBefore;
  A.ShapeLayer.prototype.duplicate = function () { const d = new A.ShapeLayer(this.containingComp, this.name); d.root = mkRoot(this.root.items.map((x) => ({ matchName: x.matchName, name: x.name }))); const a = this.containingComp.layersArr; a.splice(a.indexOf(this), 0, d); return d; };
  const r = run(A, "explodeShapes"); assert.ok(r.ok, r.msg);
  assert.deepStrictEqual(c.layersArr.map((l) => l.name), ["Logo · A", "Logo · B", "Logo · C", "Logo"]);
  assert.deepStrictEqual(c.layersArr[1].root.items.map((x) => x.name), ["Fill", "B"], "conserva el relleno suelto");
  assert.deepStrictEqual(c.layersArr[0].root.items.map((x) => x.name), ["A", "Fill", "Suelto"], "la forma suelta solo va en la primera copia");
  assert.strictEqual(S.enabled, false); assert.ok(c.layersArr.slice(0, 3).every((l) => l.selected));
});
t("cascada: no mueve marcadores ni reasignación de tiempo, y 0 frames avisa", (A) => {
  const c = setup(A, 2);
  const ps = c.layersArr.map((l) => { const p = new KProp("Opacity", [{ t: 1, v: 0, sel: false }]); const m = new KProp("ADBE Marker", [{ t: 3, v: "m", sel: false }]);
    l.numProperties = 2; l.property = (i) => (i === 1 ? p : m); p.propertyDepth = m.propertyDepth = 1; l.selected = true; return [p, m]; });
  assert.ok(!run(A, "cascadeKeys", { frames: 0 }).ok, "0 frames");
  assert.ok(run(A, "cascadeKeys", { frames: 25 }).ok);
  assert.deepStrictEqual(ps.map(([p, m]) => [p.k[0].t, m.k[0].t]), [[1, 3], [2, 3]]);
});
console.log(`\n${pass} pruebas OK`);
