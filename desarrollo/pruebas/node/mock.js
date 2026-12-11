// Minimal After Effects object model for testing host.jsx in Node.
const vm = require("vm");
const fs = require("fs");

function build(hostFile) {   // hostFile: host.jsx to load (default: argv[2], $HOST or the real one)
  class Item { constructor(name) { this.name = name; this.parentFolder = null; } }
  class FolderItem extends Item {}
  class SolidSource {}
  class FileSource {}
  class FootageItem extends Item {
    constructor(name, o = {}) {
      super(name);
      Object.assign(this, { hasVideo: true, hasAudio: false, width: 1280, height: 720, pixelAspect: 1, frameRate: 25, duration: 5, file: null, mainSource: new FileSource() }, o);
    }
  }
  class Property {
    constructor(name, matchName, value, parent) {
      this.name = name; this.matchName = matchName; this.value = value; this.parentProperty = parent || null;
      this.keys = []; this.selectedKeys = []; this.expression = ""; this.expressionEnabled = true;
      this.canSetExpression = true; this.canVaryOverTime = true; this.dimensionsSeparated = false;
    }
    get numKeys() { return this.keys.length; }
    valueAtTime() { return this.value; }
    setValue(v) { this.value = v; }
    setValueAtTime(t, v) { this.keys.push(t); this.value = v; }
  }
  class PropertyGroup { constructor(name, matchName, parent) { this.name = name; this.matchName = matchName; this.parentProperty = parent || null; } }

  class Layer {
    constructor(comp, name, o = {}) {
      this.containingComp = comp; this.name = name; this.selected = false; this.locked = false; this.parent = null;
      this.inPoint = 0; this.outPoint = 10; this.startTime = 0; this.threeDLayer = false; this.nullLayer = false; this.adjustmentLayer = false;
      this.label = 0; this.rect = { left: 0, top: 0, width: 100, height: 100 };
      const tg = new PropertyGroup("Transform", "ADBE Transform Group");
      this.transform = {
        position: new Property("Position", "ADBE Position", [0, 0], tg),
        anchorPoint: new Property("Anchor Point", "ADBE Anchor Point", [50, 50], tg),
        scale: new Property("Scale", "ADBE Scale", [100, 100], tg),
        rotation: new Property("Rotation", "ADBE Rotate Z", 0, tg),
        opacity: new Property("Opacity", "ADBE Opacity", 100, tg),
      };
      Object.assign(this, o);
    }
    get index() { return this.containingComp.layersArr.indexOf(this) + 1; }
    sourceRectAtTime() { return this.rect; }
    moveBefore(other) { const a = this.containingComp.layersArr; a.splice(a.indexOf(this), 1); a.splice(a.indexOf(other), 0, this); }
    duplicate() { const d = Object.create(Object.getPrototypeOf(this)); Object.assign(d, this); this.containingComp.layersArr.splice(this.index - 1, 0, d); return d; }
  }
  // AE moves outPoint when inPoint changes; mimic the simple case
  class AVLayer extends Layer {}
  class TextLayer extends AVLayer {}
  class ShapeLayer extends AVLayer {}
  class CameraLayer extends Layer {
    constructor(c, n) { super(c, n); this.cameraOption = { depthOfField: new Property("DOF", "ADBE Camera Depth of Field", 0) }; }
  }
  class LightLayer extends Layer {}

  class CompItem extends Item {
    constructor(name, o = {}) {
      super(name);
      Object.assign(this, { width: 1920, height: 1080, pixelAspect: 1, duration: 20, frameRate: 25, time: 1, workAreaStart: 2, workAreaDuration: 4, hasVideo: true }, o);
      this.frameDuration = 1 / this.frameRate;
      this.layersArr = []; this.selectedProperties = [];
      const self = this;
      this.layers = {
        addNull() { const l = new AVLayer(self, "Null"); l.nullLayer = true; self.layersArr.unshift(l); return l; },
        add(item) { const l = new AVLayer(self, item.name); l.source = item; self.layersArr.unshift(l); return l; },
      };
      this.opened = false;
    }
    get numLayers() { return this.layersArr.length; }
    layer(i) { return this.layersArr[i - 1]; }
    get selectedLayers() { return this.layersArr.filter((l) => l.selected); }
    openInViewer() { this.opened = true; }
  }

  const project = {
    activeItem: null, selection: [], file: { displayName: "Demo.aep" }, itemsArr: [],
    get numItems() { return this.itemsArr.length; },
    items: {
      addComp(name, w, h, par, dur, fps) { const c = new CompItem(name, { width: w, height: h, pixelAspect: par, duration: dur, frameRate: fps }); project.itemsArr.push(c); return c; },
      addFolder(name) { const f = new FolderItem(name); project.itemsArr.push(f); return f; },
    },
  };
  const calls = [];
  const ctx = {
    app: { isoLanguage: "es_ES", project, activeViewer: null, beginUndoGroup() {}, endUndoGroup() {}, version: "25.0" },
    ScriptUI: { environment: { keyboardState: { altKey: false, shiftKey: false, ctrlKey: false } } },
    ViewerType: { VIEWER_COMPOSITION: 1, VIEWER_LAYER: 2, VIEWER_FOOTAGE: 3 },
    system: { callSystem(cmd) { calls.push(cmd); return ""; } },
    $: { os: "Windows/64 10.0" },
    Item, FolderItem, FootageItem, SolidSource, Property, PropertyGroup, Layer, AVLayer, TextLayer, ShapeLayer, CameraLayer, LightLayer, CompItem,
    KeyframeInterpolationType: { LINEAR: 6612, BEZIER: 6613, HOLD: 6614 }, LightType: {}, ToolType: {}, ParagraphJustification: {},
    KeyframeEase: function (speed, influence) { this.speed = speed; this.influence = influence; },
    TrackMatteType: { ALPHA: 5013, ALPHA_INVERTED: 5014, LUMA: 5015, LUMA_INVERTED: 5016, NO_TRACK_MATTE: 5012 },
    MarkerValue: function (comment) { this.comment = comment; },
    PropertyValueType: { NO_VALUE: 6412, ThreeD_SPATIAL: 6413, OneD: 6417, CUSTOM_VALUE: 6419, SHAPE: 6420 },
    calls,
  };
  vm.createContext(ctx);
  vm.runInContext(fs.readFileSync(hostFile || process.argv[2] || process.env.HOST || require("path").resolve(__dirname, "../../cep/jsx/host.jsx"), "utf8"), ctx);
  ctx.ctxJSON = () => JSON.parse(vm.runInContext("OrbitIt.context()", ctx));
  ctx.runJSON = (item) => JSON.parse(ctx.OrbitIt.run(item));
  return ctx;
}
module.exports = { build };
