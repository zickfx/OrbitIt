const assert = require("assert");
const { build } = require("./mock");
const HOST = process.env.HOST || require("path").resolve(__dirname, "../../cep/jsx/host.jsx");
let pass = 0;
function t(name, fn) { try { fn(build()); pass++; console.log("ok  ", name); } catch (e) { console.log("FAIL", name, "\n   ", e.message); process.exitCode = 1; } }

function setup(A, n = 3) {
  const c = new A.CompItem("Main");
  A.app.project.activeItem = c;
  for (let i = 0; i < n; i++) c.layersArr.push(new A.AVLayer(c, "L" + (i + 1)));
  return c;
}

// --- context -----------------------------------------------------------------------------
t("proyecto sin selección", (A) => {
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain, ["project", "default"]);
  assert.strictEqual(r.title, "Demo");
});
t("proyecto: un metraje", (A) => {
  A.app.project.selection = [new A.FootageItem("clip.mp4")];
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain, ["project.footage", "project.items", "project", "default"]);
  assert.strictEqual(r.title, "clip.mp4");
});
t("proyecto: sólido, carpeta, comp", (A) => {
  A.app.project.selection = [new A.FootageItem("s", { mainSource: new A.SolidSource() })];
  assert.strictEqual(A.ctxJSON().chain[0], "project.solid");
  A.app.project.selection = [new A.FolderItem("f")];
  assert.strictEqual(A.ctxJSON().chain[0], "project.folder");
});
t("proyecto: varios", (A) => {
  A.app.project.selection = [new A.FootageItem("a"), new A.FolderItem("b")];
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain, ["project.multi", "project.items", "project", "default"]);
  assert.strictEqual(r.title, "2 elementos");
});
t("comp sin capas (timeline)", (A) => {
  setup(A);
  assert.deepStrictEqual(A.ctxJSON().chain, ["comp", "default"]);
});
t("comp sin capas (preview enfocada)", (A) => {
  setup(A);
  A.app.activeViewer = { active: true, type: 1 };
  assert.deepStrictEqual(A.ctxJSON().chain, ["viewer.comp", "comp", "default"]);
});
t("preview no enfocada = timeline", (A) => {
  const c = setup(A); c.layersArr[0].selected = true;
  A.app.activeViewer = { active: false, type: 1 };
  assert.deepStrictEqual(A.ctxJSON().chain, ["layer.footage", "layer", "comp", "default"]);
});
t("una capa de texto 3D desde la preview", (A) => {
  const c = setup(A);
  const tl = new A.TextLayer(c, "Título"); tl.threeDLayer = true; tl.selected = true; c.layersArr.unshift(tl);
  A.app.activeViewer = { active: true, type: 1 };
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain, ["viewer.layer", "layer.text", "layer.3d", "layer", "comp", "default"]);
  assert.strictEqual(r.title, "Título");
});
t("varias capas", (A) => {
  const c = setup(A); c.layersArr[0].selected = c.layersArr[1].selected = true;
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain, ["layers.multi", "layer.footage", "layer", "comp", "default"]);
  assert.strictEqual(r.title, "2 capas");
});
t("propiedad Position seleccionada", (A) => {
  const c = setup(A); const l = c.layersArr[0]; l.selected = true;
  c.selectedProperties = [l.transform.position];
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain, ["prop.position", "prop", "layer.footage", "layer", "comp", "default"]);
  assert.strictEqual(r.title, "Position");
});
t("propiedades mezcladas y grupo de transformación ignorado", (A) => {
  const c = setup(A); const l = c.layersArr[0]; l.selected = true;
  c.selectedProperties = [new A.PropertyGroup("Transform", "ADBE Transform Group"), l.transform.position, l.transform.scale];
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain.slice(0, 2), ["prop", "layer.footage"]);
  assert.strictEqual(r.title, "2 propiedades");
});
t("parámetro de efecto y efecto completo", (A) => {
  const c = setup(A); const l = c.layersArr[0]; l.selected = true;
  const parade = new A.PropertyGroup("Effects", "ADBE Effect Parade");
  const fx = new A.PropertyGroup("Blur", "ADBE Gaussian Blur 2", parade);
  c.selectedProperties = [fx, new A.Property("Blurriness", "ADBE Gaussian Blur 2-0001", 10, fx)];
  assert.strictEqual(A.ctxJSON().chain[0], "prop.effect");
});
t("algunos keyframes: Keyframes primero, Propiedad después", (A) => {
  const c = setup(A); const l = c.layersArr[0]; l.selected = true;
  const p = l.transform.position; p.keys = [0, 1, 2]; p.selectedKeys = [1, 2];
  c.selectedProperties = [p];
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain.slice(0, 3), ["keys", "prop.position", "prop"]);
  assert.strictEqual(r.title, "2 keyframes");
});
t("clic en el nombre de la propiedad (todos sus keyframes): Propiedad primero", (A) => {
  const c = setup(A); const l = c.layersArr[0]; l.selected = true;
  const p = l.transform.position; p.keys = [0, 1]; p.selectedKeys = [1, 2];
  c.selectedProperties = [p];
  const r = A.ctxJSON();
  assert.deepStrictEqual(r.chain.slice(0, 4), ["prop.position", "prop", "keys", "layer.footage"]);
  assert.strictEqual(r.title, "Position");
});
t("cámara", (A) => {
  const c = setup(A); const cam = new A.CameraLayer(c, "Cam"); cam.selected = true; c.layersArr.push(cam);
  assert.deepStrictEqual(A.ctxJSON().chain, ["layer.camera", "layer", "comp", "default"]);
});

// --- actions -------------------------------------------------------------------------------
const act = (A, action, args) => A.runJSON({ type: "action", action, args });

t("alinear a la izquierda de la comp", (A) => {
  const c = setup(A); c.layersArr.forEach((l, i) => { l.selected = true; l.transform.position.value = [500 + i * 100, 300]; });
  const r = act(A, "alignLayers", { to: "left" });
  assert.ok(r.ok, r.msg);
  c.layersArr.forEach((l) => assert.deepStrictEqual(Array.from(l.transform.position.value), [50, 300]));
});
t("alinear al centro de la selección con Alt", (A) => {
  const c = setup(A, 2);
  c.layersArr[0].transform.position.value = [100, 100]; c.layersArr[1].transform.position.value = [300, 100];
  c.layersArr.forEach((l) => (l.selected = true));
  A.ScriptUI.environment.keyboardState.altKey = true;
  assert.ok(act(A, "alignLayers", { to: "hcenter" }).ok);
  c.layersArr.forEach((l) => assert.deepStrictEqual(Array.from(l.transform.position.value), [200, 100]));
});
t("alinear omite capas con padre", (A) => {
  const c = setup(A, 2); c.layersArr.forEach((l) => (l.selected = true)); c.layersArr[1].parent = c.layersArr[0];
  const r = act(A, "alignLayers", { to: "top" });
  assert.ok(r.ok); assert.ok(/1 capa/.test(r.msg), r.msg);
});
t("distribuir horizontal", (A) => {
  const c = setup(A, 3);
  [100, 150, 700].forEach((x, i) => { c.layersArr[i].transform.position.value = [x, 0]; c.layersArr[i].selected = true; });
  assert.ok(act(A, "distributeLayers", { axis: "h" }).ok);
  assert.deepStrictEqual(Array.from(c.layersArr[1].transform.position.value), [400, 0]);
});
t("distribuir pide 3 capas", (A) => {
  const c = setup(A, 2); c.layersArr.forEach((l) => (l.selected = true));
  const r = act(A, "distributeLayers", {}); assert.ok(!r.ok); assert.ok(/3\+/.test(r.msg));
});
t("escalonar 5 frames y al revés con Shift", (A) => {
  const c = setup(A, 3); c.layersArr.forEach((l) => (l.selected = true));
  assert.ok(act(A, "staggerLayers", { frames: 5 }).ok);
  // mock doesn't move inPoint with startTime: emulate by checking startTime offsets
  assert.deepStrictEqual(c.layersArr.map((l) => +l.startTime.toFixed(3)), [0, 0.2, 0.4]);
  const B = build(); const d = setup(B, 3); d.layersArr.forEach((l) => (l.selected = true));
  B.ScriptUI.environment.keyboardState.shiftKey = true;
  assert.ok(act(B, "staggerLayers", { frames: 5 }).ok);
  assert.deepStrictEqual(d.layersArr.map((l) => +l.startTime.toFixed(3)), [0.4, 0.2, 0]);
});
t("emparentar al de arriba", (A) => {
  const c = setup(A, 3); c.layersArr.forEach((l) => (l.selected = true));
  assert.ok(act(A, "parentToTop").ok);
  assert.strictEqual(c.layersArr[1].parent, c.layersArr[0]); assert.strictEqual(c.layersArr[0].parent, null);
});
t("null por capa con Alt", (A) => {
  const c = setup(A, 2); c.layersArr.forEach((l) => (l.selected = true));
  A.ScriptUI.environment.keyboardState.altKey = true;
  assert.ok(act(A, "parentToNull").ok);
  const nulls = c.layersArr.filter((l) => l.nullLayer);
  assert.strictEqual(nulls.length, 2);
  assert.ok(c.layersArr.filter((l) => !l.nullLayer).every((l) => l.parent && l.parent.nullLayer));
  assert.notStrictEqual(c.layersArr.find((l) => l.name === "L1").parent, c.layersArr.find((l) => l.name === "L2").parent);
});
t("null único sin Alt", (A) => {
  const c = setup(A, 2); c.layersArr.forEach((l) => (l.selected = true));
  assert.ok(act(A, "parentToNull").ok);
  assert.strictEqual(c.layersArr.filter((l) => l.nullLayer).length, 1);
});
t("recortar al área de trabajo", (A) => {
  const c = setup(A, 2); c.layersArr[0].selected = true;
  assert.ok(act(A, "trimToWorkArea").ok);
  assert.strictEqual(c.layersArr[0].inPoint, 2); assert.strictEqual(c.layersArr[0].outPoint, 6);
  assert.strictEqual(c.layersArr[1].outPoint, 10);
});
t("área de trabajo a las capas", (A) => {
  const c = setup(A, 2); c.layersArr[0].inPoint = 1; c.layersArr[1].outPoint = 8; c.layersArr[1].inPoint = 3;
  c.layersArr.forEach((l) => (l.selected = true)); c.layersArr[0].outPoint = 5;
  assert.ok(act(A, "workAreaToLayers").ok);
  assert.strictEqual(c.workAreaStart, 1); assert.strictEqual(c.workAreaDuration, 7);
});
t("añadir keyframe", (A) => {
  const c = setup(A); const l = c.layersArr[0]; l.selected = true; c.selectedProperties = [l.transform.scale];
  assert.ok(act(A, "addKeyframe").ok); assert.deepStrictEqual(l.transform.scale.keys, [1]);
});
t("quitar / desactivar expresión", (A) => {
  const c = setup(A); const p = c.layersArr[0].transform.rotation; p.expression = "time*10"; c.selectedProperties = [p];
  A.ScriptUI.environment.keyboardState.altKey = true;
  assert.ok(act(A, "clearExpression").ok); assert.strictEqual(p.expressionEnabled, false); assert.strictEqual(p.expression, "time*10");
  A.ScriptUI.environment.keyboardState.altKey = false;
  assert.ok(act(A, "clearExpression").ok); assert.strictEqual(p.expression, "");
});
t("profundidad de campo", (A) => {
  const c = setup(A, 0); const cam = new A.CameraLayer(c, "Cam"); cam.selected = true; c.layersArr.push(cam);
  assert.ok(act(A, "toggleDepthOfField").ok); assert.strictEqual(cam.cameraOption.depthOfField.value, 1);
  assert.ok(act(A, "toggleDepthOfField").ok); assert.strictEqual(cam.cameraOption.depthOfField.value, 0);
});
t("comp desde selección del proyecto", (A) => {
  const f = new A.FolderItem("Media");
  const a = new A.FootageItem("a.mp4", { width: 3840, height: 2160, frameRate: 24, duration: 8, parentFolder: f });
  const b = new A.FootageItem("b.wav", { hasVideo: false, hasAudio: true, width: 0, height: 0, frameRate: 0, duration: 12 });
  A.app.project.selection = [a, b];
  const r = act(A, "compFromItems"); assert.ok(r.ok, r.msg);
  const c = A.app.project.itemsArr[0];
  assert.deepStrictEqual([c.width, c.height, c.frameRate, c.duration, c.numLayers, c.opened, c.parentFolder], [3840, 2160, 24, 12, 2, true, f]);
  assert.strictEqual(c.layer(1).name, "a.mp4");
});
t("una comp por elemento con Alt", (A) => {
  A.app.project.selection = [new A.FootageItem("a.mp4"), new A.FootageItem("b.mov"), new A.FolderItem("x")];
  A.ScriptUI.environment.keyboardState.altKey = true;
  assert.ok(act(A, "compFromItems").ok);
  assert.deepStrictEqual(A.app.project.itemsArr.map((c) => c.name), ["a", "b"]);
});
t("agrupar en carpeta", (A) => {
  const a = new A.FootageItem("a"), b = new A.FootageItem("b"); A.app.project.selection = [a, b];
  assert.ok(act(A, "groupInFolder").ok);
  assert.ok(a.parentFolder instanceof A.FolderItem); assert.strictEqual(a.parentFolder, b.parentFolder);
});
t("mostrar en el explorador", (A) => {
  A.app.project.selection = [new A.FootageItem("a", { file: { exists: true, fsName: "C:\\x\\a.mp4" } })];
  assert.ok(act(A, "revealInExplorer").ok);
  assert.strictEqual(A.calls[0], 'explorer.exe /select,"C:\\x\\a.mp4"');
});
t("acciones de proyecto sin selección avisan", (A) => {
  const r = act(A, "groupInFolder"); assert.ok(!r.ok); assert.ok(/panel Proyecto/.test(r.msg));
});
t("acciones antiguas siguen funcionando (duplicate)", (A) => {
  const c = setup(A, 1); c.layersArr[0].selected = true;
  assert.ok(act(A, "duplicate").ok); assert.strictEqual(c.numLayers, 2);
});

// --- alignment wheel: OrbitIt.align ---------------------------------------------------------------
// Where a layer looks in the comp, worked out here on its own (point by point through each parent).
function toComp(l, x, y) {
  for (let L = l; L; L = L.parent) {
    const tr = L.transform, a = tr.anchorPoint.value, s = tr.scale.value, r = (tr.rotation.value || 0) * Math.PI / 180;
    const p = tr.position.dimensionsSeparated ? [tr.xPosition.value, tr.yPosition.value] : tr.position.value;
    const u = (x - a[0]) * s[0] / 100, v = (y - a[1]) * s[1] / 100;
    x = p[0] + u * Math.cos(r) - v * Math.sin(r); y = p[1] + u * Math.sin(r) + v * Math.cos(r);
  }
  return [x, y];
}
function visBox(l) {
  const r = l.rect, xs = [], ys = [];
  for (const [x, y] of [[r.left, r.top], [r.left + r.width, r.top], [r.left, r.top + r.height], [r.left + r.width, r.top + r.height]]) { const q = toComp(l, x, y); xs.push(q[0]); ys.push(q[1]); }
  return { l: Math.min(...xs), t: Math.min(...ys), r: Math.max(...xs), b: Math.max(...ys) };
}
const near = (a, b, msg) => assert.ok(Math.abs(a - b) < 1e-6, (msg || "") + ": " + a + " ≠ " + b);
const alignRun = (A, dir, mode, target, margin) => A.runJSON({ type: "align", dir, mode, target, margin, label: "Alinear" });
function settings(A) { const s = {}; A.app.settings = { haveSetting: (a, k) => (a + k) in s, getSetting: (a, k) => s[a + k], saveSetting: (a, k, v) => { s[a + k] = v; } }; }

t("alinear: capa simple a las esquinas de la comp, con margen", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true; l.transform.position.value = [500, 300];
  assert.ok(alignRun(A, "tl").ok);
  assert.deepStrictEqual(Array.from(l.transform.position.value), [50, 50]);
  assert.ok(alignRun(A, "br", "position", "comp", 20).ok);
  near(visBox(l).r, 1900, "derecha"); near(visBox(l).b, 1060, "abajo");
  assert.ok(alignRun(A, "c").ok);
  assert.deepStrictEqual(Array.from(l.transform.position.value), [960, 540]);
});
t("alinear: centrar H solo mueve X, centrar V solo Y", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true; l.transform.position.value = [100, 200];
  alignRun(A, "h"); assert.deepStrictEqual(Array.from(l.transform.position.value), [960, 200]);
  l.transform.position.value = [100, 200]; alignRun(A, "v"); assert.deepStrictEqual(Array.from(l.transform.position.value), [100, 540]);
});
t("alinear: capa escalada y girada", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true;
  l.transform.position.value = [700, 400]; l.transform.scale.value = [200, 150]; l.transform.rotation.value = 30; l.transform.anchorPoint.value = [10, 80];
  assert.ok(alignRun(A, "tl").ok);
  near(visBox(l).l, 0, "izquierda"); near(visBox(l).t, 0, "arriba");
  alignRun(A, "r"); near(visBox(l).r, 1920, "derecha"); near(visBox(l).t, 0, "arriba sigue");
});
t("alinear: con padre escalado y girado (el padre no se mueve)", (A) => {
  const c = setup(A, 2), kid = c.layersArr[0], dad = c.layersArr[1];
  dad.transform.position.value = [800, 500]; dad.transform.scale.value = [50, 80]; dad.transform.rotation.value = 45;
  kid.parent = dad; kid.transform.position.value = [120, -60]; kid.transform.rotation.value = -10; kid.selected = true;
  assert.ok(alignRun(A, "br").ok);
  near(visBox(kid).r, 1920, "derecha"); near(visBox(kid).b, 1080, "abajo");
  assert.deepStrictEqual(Array.from(dad.transform.position.value), [800, 500]);
  alignRun(A, "c"); const b = visBox(kid); near((b.l + b.r) / 2, 960, "centro x"); near((b.t + b.b) / 2, 540, "centro y");
});
t("alinear: dimensiones separadas", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true;
  const tg = l.transform.position.parentProperty;
  l.transform.position.dimensionsSeparated = true;
  l.transform.xPosition = new A.Property("X Position", "ADBE Position_0", 300, tg);
  l.transform.yPosition = new A.Property("Y Position", "ADBE Position_1", 900, tg);
  assert.ok(alignRun(A, "t").ok);
  assert.strictEqual(l.transform.xPosition.value, 300, "arriba no toca X"); assert.strictEqual(l.transform.yPosition.value, 50);
  alignRun(A, "c"); assert.strictEqual(l.transform.xPosition.value, 960); assert.strictEqual(l.transform.yPosition.value, 540);
  assert.deepStrictEqual(Array.from(l.transform.position.value), [0, 0], "la posición combinada no se toca");
});
t("alinear: con keyframes escribe en el tiempo actual", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true; c.time = 2.5;
  l.transform.position.keys = [0, 4]; l.transform.position.value = [300, 300];
  alignRun(A, "l");
  assert.deepStrictEqual(l.transform.position.keys, [0, 4, 2.5]);
  assert.deepStrictEqual(Array.from(l.transform.position.value), [50, 300]);
});
t("alinear: varias capas a la selección (por defecto con 2+)", (A) => {
  const c = setup(A, 3); c.layersArr.forEach((l, i) => { l.selected = true; l.transform.position.value = [300 + i * 250, 200 + i * 100]; });
  c.layersArr[2].transform.scale.value = [300, 300];
  const before = c.layersArr.map(visBox), left = Math.min(...before.map((b) => b.l)), bottom = Math.max(...before.map((b) => b.b));
  assert.ok(alignRun(A, "bl").ok);
  c.layersArr.forEach((l) => { near(visBox(l).l, left, "izquierda de la selección"); near(visBox(l).b, bottom, "abajo de la selección"); });
  // y a la comp si se pide
  alignRun(A, "l", "position", "comp"); c.layersArr.forEach((l) => near(visBox(l).l, 0, "izquierda de la comp"));
});
t("alinear: modo ancla mueve el punto de anclaje sin desplazar la capa", (A) => {
  const c = setup(A, 2), l = c.layersArr[0], dad = c.layersArr[1]; l.selected = true; l.parent = dad;
  dad.transform.rotation.value = 20; dad.transform.scale.value = [70, 70];
  l.transform.position.value = [400, 300]; l.transform.scale.value = [180, -90]; l.transform.rotation.value = 33; l.rect = { left: -40, top: 10, width: 260, height: 90 };
  const before = visBox(l);
  assert.ok(alignRun(A, "tr", "anchor").ok);
  assert.deepStrictEqual(Array.from(l.transform.anchorPoint.value), [220, 10]);
  const after = visBox(l);
  for (const k of ["l", "t", "r", "b"]) near(after[k], before[k], "sin desplazamiento " + k);
  const p = toComp(l, 220, 10), q = toComp(dad, ...l.transform.position.value);
  near(p[0], q[0], "el ancla está en la esquina"); near(p[1], q[1]);
});
t("alinear: ambos (ancla a la esquina y la capa alineada)", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true; l.transform.position.value = [900, 600];
  assert.ok(alignRun(A, "tl", "both").ok);
  assert.deepStrictEqual(Array.from(l.transform.anchorPoint.value), [0, 0]);
  assert.deepStrictEqual(Array.from(l.transform.position.value), [0, 0]);
});
t("alinear: Shift = ancla, Alt = ambos cuando no llega el modo", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true; l.transform.position.value = [900, 600];
  A.ScriptUI.environment.keyboardState.shiftKey = true;
  A.runJSON({ type: "align", dir: "tl" });
  assert.deepStrictEqual(Array.from(l.transform.anchorPoint.value), [0, 0]);
  assert.deepStrictEqual(Array.from(l.transform.position.value), [850, 550], "la capa no se mueve");
});
t("alinear: 3D con cámara alinea X/Y sin tocar Z y lo dice", (A) => {
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true; l.threeDLayer = true; l.transform.position.value = [400, 400, -300];
  c.layersArr.push(new A.CameraLayer(c, "Cámara"));
  const r = alignRun(A, "br");
  assert.ok(r.ok); assert.ok(/3D/.test(r.msg), r.msg);
  assert.deepStrictEqual(Array.from(l.transform.position.value), [1870, 1030, -300]);
});
t("alinear: hijo con su padre seleccionado se mueve con él; bloqueadas se omiten", (A) => {
  const c = setup(A, 3), kid = c.layersArr[0], dad = c.layersArr[1], lk = c.layersArr[2];
  kid.parent = dad; kid.transform.position.value = [10, 10]; dad.transform.position.value = [500, 500];
  c.layersArr.forEach((l) => (l.selected = true)); lk.locked = true;
  const r = alignRun(A, "l", "position", "comp");
  assert.ok(r.ok); assert.deepStrictEqual(Array.from(kid.transform.position.value), [10, 10]);
  near(visBox(dad).l, 0); assert.ok(/bloqueada/.test(r.msg) && /padre/.test(r.msg), r.msg);
});
t("alinear: repetir la última y el margen guardado", (A) => {
  settings(A);
  const c = setup(A, 1), l = c.layersArr[0]; l.selected = true; l.transform.position.value = [500, 500];
  assert.ok(!alignRun(A, "repeat").ok, "nada que repetir");
  A.prompt = () => "30";
  const m = A.runJSON({ type: "align", dir: "margin" });
  assert.ok(m.ok && /30/.test(m.msg), m.msg);
  alignRun(A, "tr"); near(visBox(l).r, 1890); near(visBox(l).t, 30);
  l.transform.position.value = [500, 500]; alignRun(A, "repeat"); near(visBox(l).r, 1890); near(visBox(l).t, 30);
  assert.ok(JSON.parse(A.OrbitIt.align("c")).ok); near(visBox(l).l, 910);
});

// --- 0.11.0: tools from the research (workflow-1 / workflow-2) ----------------------------
t("llevar al cabezal: empiezan en él; Alt: terminan en él; bloqueadas no", (A) => {
  const c = setup(A, 3); c.time = 4;
  c.layersArr.forEach((l, i) => { l.selected = true; l.inPoint = 1 + i; l.outPoint = 3 + i; l.startTime = 0; });
  c.layersArr[2].locked = true;
  assert.ok(act(A, "moveToPlayhead").ok);
  assert.strictEqual(c.layersArr[0].startTime, 3); assert.strictEqual(c.layersArr[1].startTime, 2); assert.strictEqual(c.layersArr[2].startTime, 0);
  A.ScriptUI.environment.keyboardState.altKey = true;
  c.layersArr[0].startTime = 0;
  assert.ok(act(A, "moveToPlayhead").ok);
  assert.strictEqual(c.layersArr[0].startTime, 1, "Alt: el final (3) en el cabezal (4)");
});
t("alargar hasta el final: avisa si el metraje no llega", (A) => {
  const c = setup(A, 2); c.duration = 20;
  c.layersArr.forEach((l) => (l.selected = true));
  Object.defineProperty(c.layersArr[1], "outPoint", { get() { return 8; }, set() {} });
  const r = act(A, "extendToComp");
  assert.ok(r.ok); assert.strictEqual(c.layersArr[0].outPoint, 20); assert.ok(/1 capa/.test(r.msg), r.msg);
});
t("marcador: en las capas, o en la comp sin selección / con Alt", (A) => {
  const c = setup(A, 1); c.time = 2; const got = [];
  const mk = (who) => ({ setValueAtTime: (t, v) => got.push([who, t, v.comment]) });
  c.layersArr[0].property = (n) => (n === "ADBE Marker" ? mk("capa") : null);
  c.markerProperty = mk("comp");
  assert.ok(act(A, "addMarker").ok);
  c.layersArr[0].selected = true;
  assert.ok(act(A, "addMarker").ok);
  A.ScriptUI.environment.keyboardState.altKey = true;
  assert.ok(act(A, "addMarker").ok);
  assert.deepStrictEqual(got.map((x) => x[0]), ["comp", "capa", "comp"]); assert.strictEqual(got[0][1], 2);
});
t("congelar fotograma: reasignación con un solo valor", (A) => {
  const c = setup(A, 1); c.time = 3; const l = c.layersArr[0]; l.selected = true; l.startTime = 1; l.stretch = 100;
  const tr = new A.Property("Time Remap", "ADBE Time Remapping", 0); tr.keys = [0, 5]; tr.removeKey = (i) => tr.keys.splice(i - 1, 1);
  tr.keyTime = (i) => tr.keys[i - 1]; l.inPoint = 1;
  l.canSetTimeRemapEnabled = true; l.timeRemapEnabled = false; l.property = (n) => (n === "ADBE Time Remapping" ? tr : null);
  assert.ok(act(A, "freezeFrame").ok);
  assert.ok(l.timeRemapEnabled); assert.deepStrictEqual(tr.keys, [1], "un solo keyframe, al inicio de la capa"); assert.strictEqual(tr.value, 2);
});
function keyed(A, l, times) {
  const p = new A.Property("Opacity", "ADBE Opacity", 100); p.keys = times.slice(); p.keyTime = (i) => p.keys[i - 1];
  const marker = new A.Property("Marker", "ADBE Marker", null); marker.keys = [0.1, 19]; marker.keyTime = (i) => marker.keys[i - 1];
  const g = new A.PropertyGroup("Transform", "ADBE Transform Group"); g.numProperties = 1; g.property = () => p;
  l.numProperties = 2; l.property = (i) => (i === 1 ? marker : g);
  return p;
}
t("recortar a sus keyframes (los marcadores no cuentan)", (A) => {
  const c = setup(A, 2); c.layersArr.forEach((l) => { l.selected = true; l.inPoint = 0; l.outPoint = 10; });
  keyed(A, c.layersArr[0], [2, 3, 6]); keyed(A, c.layersArr[1], []);
  assert.ok(act(A, "trimToKeys").ok);
  assert.strictEqual(c.layersArr[0].inPoint, 2); assert.ok(Math.abs(c.layersArr[0].outPoint - 6.04) < 1e-9);
  assert.strictEqual(c.layersArr[1].outPoint, 10, "sin keyframes: no se toca");
  c.layersArr[0].selected = false;
  assert.ok(!act(A, "trimToKeys").ok, "sin keys: avisa");
});
t("mate con la capa de arriba (Alt: luminancia); la primera capa no", (A) => {
  const c = setup(A, 3); const got = [];
  c.layersArr.forEach((l) => { l.selected = true; l.setTrackMatte = (m, ty) => got.push([l.name, m.name, ty]); });
  assert.ok(act(A, "matteToAbove").ok);
  assert.deepStrictEqual(got, [["L3", "L2", 5013], ["L2", "L1", 5013]]);
  A.ScriptUI.environment.keyboardState.altKey = true; got.length = 0; c.layersArr[0].selected = false; c.layersArr[1].selected = false;
  assert.ok(act(A, "matteToAbove").ok); assert.deepStrictEqual(got, [["L3", "L2", 5015]]);
});
t("seleccionar mismo color de etiqueta", (A) => {
  const c = setup(A, 4); [3, 5, 3, 0].forEach((lb, i) => (c.layersArr[i].label = lb));
  c.layersArr[0].selected = true;
  const r = act(A, "selectSameLabel");
  assert.ok(r.ok); assert.deepStrictEqual(c.layersArr.map((l) => l.selected), [true, false, true, false]); assert.ok(/^2 /.test(r.msg), r.msg);
});
t("duplicar comp con sus precomps (una vez cada una)", (A) => {
  let id = 0; const made = [];
  const mkComp = (name) => { const c = new A.CompItem(name); c.id = ++id;
    c.duplicate = () => { const d = new A.CompItem(name + " 2"); d.id = ++id; made.push(d.name);
      d.layersArr = c.layersArr.map((l) => { const n = new A.AVLayer(d, l.name); n.source = l.source; n.locked = l.locked;
        n.replaceSource = (src) => { if (n.locked) throw new Error("locked"); n.source = src; }; return n; }); return d; };
    return c; };
  const inner = mkComp("Inner"), mid = mkComp("Mid"), main = mkComp("Main");
  const add = (c, src, locked) => { const l = new A.AVLayer(c, src.name); l.source = src; l.locked = !!locked; c.layersArr.push(l); };
  add(mid, inner); add(main, mid); add(main, inner, true);
  A.app.project.activeItem = main;
  const r = act(A, "deepDuplicate");
  assert.ok(r.ok, r.msg); assert.deepStrictEqual(made.sort(), ["Inner 2", "Main 2", "Mid 2"]); assert.ok(/^3 /.test(r.msg));
});
t("copiar y pegar easing", (A) => {
  const c = setup(A, 1);
  const mk = (mn, dims) => { const p = new A.Property(mn, mn, 0); p.selectedKeys = [1, 2]; p.ease = {};
    p.keyInInterpolationType = () => 6613; p.keyOutInterpolationType = () => 6613;
    p.keyInTemporalEase = (k) => p.ease[k] ? p.ease[k][0] : Array.from({ length: dims }, () => new A.KeyframeEase(k * 10, 16.7));
    p.keyOutTemporalEase = (k) => p.ease[k] ? p.ease[k][1] : Array.from({ length: dims }, () => new A.KeyframeEase(k * 10, 16.7));
    p.setInterpolationTypeAtKey = () => {}; p.setTemporalEaseAtKey = (k, i, o) => (p.ease[k] = [i, o]); return p; };
  const src = mk("ADBE Opacity", 1), dst = mk("ADBE Scale", 3);
  src.ease[1] = [[new A.KeyframeEase(0, 80)], [new A.KeyframeEase(0, 90)]];
  assert.ok(!act(A, "pasteEase").ok, "sin copiar: avisa");
  c.selectedProperties = [src];
  assert.ok(act(A, "copyEase").ok);
  c.selectedProperties = [dst];
  assert.ok(act(A, "pasteEase").ok);
  assert.strictEqual(dst.ease[2][0].length, 3, "una por dimensión");
  assert.deepStrictEqual([dst.ease[2][0][0].influence, dst.ease[2][1][2].influence], [80, 90]);
  assert.strictEqual(dst.ease[2][0][0].speed, 20, "otra propiedad: conserva su velocidad");
});

t("Mayús+número: la Mayús que elige el botón no cuenta como modificador", (A) => {
  const c = setup(A, 3); c.layersArr.forEach((l, i) => { l.selected = true; l.inPoint = l.startTime = 0; l.outPoint = 2; });
  A.ScriptUI.environment.keyboardState.shiftKey = true;
  assert.ok(A.runJSON({ type: "action", action: "staggerLayers", args: { frames: 25 }, noShift: true }).ok);
  assert.deepStrictEqual(c.layersArr.map((l) => l.startTime), [0, 1, 2], "orden normal, no invertido");
});
t("alargar hasta el final no acorta capas que ya pasan del final", (A) => {
  const c = setup(A, 1); c.duration = 20; c.layersArr[0].selected = true; c.layersArr[0].outPoint = 30;
  assert.ok(act(A, "extendToComp").ok); assert.strictEqual(c.layersArr[0].outPoint, 30);
});
t("mate: no usa cámaras/luces como mate y apaga el vídeo del mate", (A) => {
  const c = setup(A, 2); const cam = new A.CameraLayer(c, "Cam"); c.layersArr.splice(1, 0, cam);
  c.layersArr.forEach((l) => { l.enabled = true; l.setTrackMatte = (m) => (l.matte = m.name); });
  c.layersArr[2].selected = true;
  assert.ok(!act(A, "matteToAbove").ok, "encima hay una cámara");
  c.layersArr[2].selected = false; c.layersArr[1].selected = false; c.layersArr.splice(1, 1); c.layersArr[1].selected = true;
  assert.ok(act(A, "matteToAbove").ok); assert.strictEqual(c.layersArr[1].matte, "L1"); assert.strictEqual(c.layersArr[0].enabled, false);
});
t("pegar easing: el tipo de interpolación va después del ease", (A) => {
  const c = setup(A, 1); const order = [];
  const p = new A.Property("Opacity", "ADBE Opacity", 0); p.selectedKeys = [1];
  p.keyInInterpolationType = () => 6612; p.keyOutInterpolationType = () => 6614;
  p.keyInTemporalEase = () => [new A.KeyframeEase(0, 20)]; p.keyOutTemporalEase = () => [new A.KeyframeEase(0, 30)];
  p.setTemporalEaseAtKey = () => order.push("ease"); p.setInterpolationTypeAtKey = (k, a, b) => order.push("tipo " + a + " " + b);
  c.selectedProperties = [p];
  assert.ok(act(A, "copyEase").ok); assert.ok(act(A, "pasteEase").ok);
  assert.deepStrictEqual(order, ["ease", "tipo 6612 6614"]);
});

// --- ronda 2 ------------------------------------------------------------------------------
t("capa guía: activa y desactiva, salta las bloqueadas", (A) => {
  const c = setup(A, 2); c.layersArr.forEach((l) => { l.selected = true; l.guideLayer = false; }); c.layersArr[1].locked = true;
  let r = act(A, "toggleGuide"); assert.ok(r.ok, r.msg);
  assert.deepStrictEqual(c.layersArr.map((l) => l.guideLayer), [true, false]);
  r = act(A, "toggleGuide"); assert.ok(r.ok); assert.strictEqual(c.layersArr[0].guideLayer, false);
  c.layersArr[0].locked = true; assert.ok(!act(A, "toggleGuide").ok, "todas bloqueadas: avisa");
});
t("wiggle con controles: dos deslizadores y la expresión los usa", (A) => {
  const c = setup(A, 1); const l = c.layersArr[0]; l.selected = true;
  // tiny property tree: layer › Transform(1) › Position(1), layer › Effects(2)
  const effects = { matchName: "ADBE Effect Parade", list: [], propertyDepth: 1,
    canAddProperty: () => true,
    property(n) { return typeof n === "number" ? this.list[n - 1] : this.list.find((e) => e.name === n); },
    addProperty(mn) { const v = { val: 0 }; const e = { matchName: mn, name: mn, property: () => ({ setValue: (x) => (v.val = x) }), v }; this.list.push(e); stale = true; return e; } };
  let stale = false;
  const tg = { propertyDepth: 1, propertyIndex: 1, parentProperty: l };
  const mkPos = () => ({ propertyDepth: 2, propertyIndex: 1, parentProperty: tg, canSetExpression: true, expression: "", propertyGroup: () => l });
  let pos = mkPos();
  tg.property = () => (stale ? (pos = mkPos()) : pos);
  l.property = (k) => (k === "ADBE Effect Parade" || k === 2 ? effects : k === "ADBE Transform Group" || k === 1 ? tg : null);
  const r = act(A, "wiggleSliders"); assert.ok(r.ok, r.msg);
  assert.deepStrictEqual(effects.list.map((e) => [e.name, e.v.val]), [["Wiggle Freq", 2], ["Wiggle Amp", 30]]);
  assert.ok(/effect\("Wiggle Freq"\)\(1\)/.test(pos.expression), "la expresión va en la propiedad vuelta a buscar");
  assert.ok(act(A, "wiggleSliders").ok); assert.strictEqual(effects.list.length, 2, "no duplica los controles");
});
t("expresión a keyframes: un key por fotograma y la borra (Alt: la conserva desactivada)", (A) => {
  const c = setup(A, 1); const l = c.layersArr[0]; l.inPoint = 0; l.outPoint = 0.2; c.frameRate = 25; c.frameDuration = 0.04;
  const p = new A.Property("Rotation", "ADBE Rotate Z", 0); p.expression = "time*100"; p.propertyDepth = 2; p.propertyGroup = () => l;
  p.keys = [0.5]; p.removeKey = (k) => p.keys.splice(k - 1, 1); p.valueAtTime = (t) => t * 100;
  p.setValuesAtTimes = (ts, vs) => { p.baked = ts.map((t, i) => [Math.round(t * 100) / 100, Math.round(vs[i])]); };
  c.selectedProperties = [p];
  let r = act(A, "bakeExpression"); assert.ok(r.ok, r.msg);
  assert.strictEqual(p.baked.length, 5); assert.deepStrictEqual(p.baked[4], [0.16, 16]);
  assert.strictEqual(p.expression, ""); assert.strictEqual(p.keys.length, 0);              // por defecto: borra la expresión
  assert.ok(!act(A, "bakeExpression").ok, "ya sin expresión: avisa");
  // Alt: la conserva, solo desactivada
  p.expression = "time*100"; p.expressionEnabled = true; p.keys = [0.5]; A.ScriptUI.environment.keyboardState.altKey = true;
  assert.ok(act(A, "bakeExpression").ok);
  assert.strictEqual(p.expressionEnabled, false); assert.strictEqual(p.expression, "time*100");
});
t("renombrar numerado: en orden de capa, y buscar/reemplazar con Alt", (A) => {
  const c = setup(A, 3); c.layersArr.forEach((l) => (l.selected = true)); c.layersArr[1].locked = true;
  let asked; A.prompt = (q, d) => { asked = d; return "Plano"; };
  let r = act(A, "batchRename"); assert.ok(r.ok, r.msg);
  assert.strictEqual(asked, "L", "propone el nombre sin número");
  assert.deepStrictEqual(c.layersArr.map((l) => l.name), ["Plano 01", "L2", "Plano 03"]);
  const answers = ["Plano", "Toma"]; A.prompt = () => answers.shift(); A.ScriptUI.environment.keyboardState.altKey = true;
  r = act(A, "batchRename"); assert.ok(r.ok); assert.deepStrictEqual(c.layersArr.map((l) => l.name), ["Toma 01", "L2", "Toma 03"]);
  A.prompt = () => null; assert.ok(act(A, "batchRename").ok, "cancelar no es un error");
});
t("comp a la duración de las capas: mueve todo al 0 y ajusta la duración", (A) => {
  const c = setup(A, 2); c.duration = 20;
  const P = new A.CompItem("Padre"); const nest = new A.AVLayer(P, "Main"); nest.source = c; nest.stretch = 100; P.layersArr.push(nest); c.usedIn = [P];
  const mk = { k: [[3, "a"], [1, "b"]], get numKeys() { return this.k.length; }, keyTime(i) { return this.k[i - 1][0]; }, keyValue(i) { return this.k[i - 1][1]; },
    removeKey(i) { this.k.splice(i - 1, 1); }, setValueAtTime(t, v) { this.k.push([t, v]); } };
  c.markerProperty = mk;
  c.layersArr[0].inPoint = c.layersArr[0].startTime = 2; c.layersArr[0].outPoint = 5;
  c.layersArr[1].inPoint = c.layersArr[1].startTime = 3; c.layersArr[1].outPoint = 9; c.layersArr[1].locked = true;
  const r = act(A, "compToLayers"); assert.ok(r.ok, r.msg);
  assert.deepStrictEqual(c.layersArr.map((l) => l.startTime), [0, 1]); assert.strictEqual(c.duration, 7);
  assert.strictEqual(c.layersArr[1].locked, true, "vuelve a bloquearla");
  assert.deepStrictEqual([c.workAreaStart, c.workAreaDuration], [0, 7]);
  assert.deepStrictEqual(mk.k, [[1, "a"]], "los marcadores de la comp se mueven con las capas (el de antes del inicio se va)");
  assert.strictEqual(nest.startTime, 2, "donde está anidada sigue viéndose igual");
  assert.strictEqual(nest.inPoint, 2, "y empieza donde empezaba su contenido");
});

t("capa guía: una selección mezclada pasa entera a guía; cámaras no cuentan", (A) => {
  const c = setup(A, 2); const cam = new A.CameraLayer(c, "Cam"); c.layersArr.push(cam);
  c.layersArr.forEach((l) => (l.selected = true)); c.layersArr[0].guideLayer = true; c.layersArr[1].guideLayer = false;
  const r = act(A, "toggleGuide"); assert.ok(r.ok, r.msg); assert.ok(/^2 /.test(r.msg));
  assert.deepStrictEqual([c.layersArr[0].guideLayer, c.layersArr[1].guideLayer, cam.guideLayer], [true, true, undefined]);
});
t("expresión a keyframes: no convierte una expresión con error", (A) => {
  const c = setup(A, 1); const l = c.layersArr[0];
  const p = new A.Property("Rotation", "ADBE Rotate Z", 0); p.expression = "x+"; p.expressionError = "x is not defined"; p.propertyDepth = 2; p.propertyGroup = () => l;
  c.selectedProperties = [p];
  const r = act(A, "bakeExpression"); assert.ok(!r.ok); assert.ok(/error/i.test(r.msg)); assert.strictEqual(p.expressionEnabled, true);
});

// --- controlador de propiedades -------------------------------------------------------------
/** Gives a mock layer a tiny property tree: Transform(1) › Opacity/Scale/Rotation, Effects(2). */
function wireProps(A, l) {
  const VT = A.PropertyValueType;
  const effects = { matchName: "ADBE Effect Parade", list: [], propertyDepth: 1, propertyIndex: 2,
    get numProperties() { return this.list.length; },
    canAddProperty: () => !(l instanceof A.CameraLayer),
    property(n) { return typeof n === "number" ? this.list[n - 1] : this.list.find((e) => e.name === n || e.matchName === n); },
    addProperty(mn) { const v = { val: null }; const e = { matchName: mn, name: mn, property: () => ({ setValue: (x) => (v.val = x) }), v }; this.list.push(e); return e; } };
  const tg = { propertyDepth: 1, propertyIndex: 1, parentProperty: l, name: "Transform" };
  const mk = (name, mn, idx, val, vt) => { const p = new A.Property(name, mn, val, tg); p.propertyDepth = 2; p.propertyIndex = idx; p.propertyValueType = vt;
    p.propertyGroup = (d) => (d === 1 ? tg : l); return p; };
  const props = { "ADBE Opacity": mk("Opacidad", "ADBE Opacity", 11, 100, VT.OneD), "ADBE Rotate Z": mk("Rotación", "ADBE Rotate Z", 10, 0, VT.OneD),
                  "ADBE Scale": mk("Escala", "ADBE Scale", 6, [100, 100], 6414) };
  tg.property = (k) => (typeof k === "number" ? Object.values(props).find((p) => p.propertyIndex === k) : props[k]);
  l.property = (k) => (k === "ADBE Effect Parade" || k === 2 ? effects : k === "ADBE Transform Group" || k === 1 ? tg : null);
  return { effects, props };
}
function ctrlComp(A, n) {
  const c = setup(A, n); const w = c.layersArr.map((l) => { l.selected = true; return wireProps(A, l); });
  const add = c.layers.addNull; let nw = null;
  c.layers.addNull = (d) => { const l = add(d); nw = wireProps(A, l); return l; };
  return { c, w, nullW: () => nw };
}
t("controlador de propiedades: varias capas → un Null con un deslizador que manda en todas", (A) => {
  const { c, w, nullW } = ctrlComp(A, 2);
  w[0].props["ADBE Opacity"].value = 80; w[1].props["ADBE Opacity"].value = 40;
  const r = act(A, "propSlider", { prop: "opacity" }); assert.ok(r.ok, r.msg);
  const nul = c.layersArr.find((l) => l.nullLayer); assert.ok(nul, "crea el Null"); assert.strictEqual(nul.index, 1, "encima de las capas");
  const fx = nullW().effects.list; assert.strictEqual(fx.length, 1);
  assert.strictEqual(fx[0].matchName, "ADBE Slider Control"); assert.strictEqual(fx[0].name, "Opacidad"); assert.strictEqual(fx[0].v.val, 80, "empieza en el valor de la primera");
  for (const x of w) assert.strictEqual(x.props["ADBE Opacity"].expression, 'thisComp.layer("' + nul.name + '").effect("Opacidad")(1)');
});
t("controlador de propiedades: Alt mantiene las diferencias; Escala es un solo deslizador", (A) => {
  const { w } = ctrlComp(A, 2);
  A.ScriptUI.environment.keyboardState.altKey = true;
  w[0].props["ADBE Opacity"].value = 80;
  let r = act(A, "propSlider", { prop: "opacity" }); assert.ok(r.ok, r.msg);
  assert.ok(/^value \+ \(thisComp\.layer\(".*"\)\.effect\("Opacidad"\)\(1\) - 80\)$/.test(w[1].props["ADBE Opacity"].expression), w[1].props["ADBE Opacity"].expression);
  A.ScriptUI.environment.keyboardState.altKey = false;
  r = act(A, "propSlider", { prop: "scale" }); assert.ok(r.ok, r.msg);
  assert.ok(/\[s, s, s\]\.slice\(0, value\.length\)/.test(w[0].props["ADBE Scale"].expression));
});
t("controlador de propiedades: una capa → el deslizador va en sus propios efectos", (A) => {
  const { c, w } = ctrlComp(A, 1);
  c.selectedProperties = [w[0].props["ADBE Rotate Z"]];
  w[0].effects.addProperty("ADBE Slider Control").name = "Rotación";   // ya hay uno con ese nombre
  const r = act(A, "propSlider", {}); assert.ok(r.ok, r.msg);
  assert.ok(!c.layersArr.some((l) => l.nullLayer), "sin Null");
  assert.strictEqual(w[0].props["ADBE Rotate Z"].expression, 'effect("Rotación 2")(1)');
  assert.ok(!act(A, "propSlider", { prop: "nope" }).ok);
  c.selectedProperties = []; assert.ok(!act(A, "propSlider", {}).ok, "sin propiedad seleccionada: avisa");
});

console.log(`\n${pass} pruebas OK`);
