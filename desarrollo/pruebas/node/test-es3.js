// host.jsx runs in After Effects' ExtendScript (ECMAScript 3): Node accepts things AE refuses to load,
// like a variable named "short" (0.11.0 shipped one in a branch and the whole file failed in AE).
const acorn = require("acorn"), fs = require("fs"), path = require("path");
const file = path.resolve(__dirname, "../../cep/jsx/host.jsx");
try {
  acorn.parse(fs.readFileSync(file, "utf8"), { ecmaVersion: 3, allowReserved: false, locations: true });
  console.log("host.jsx es ECMAScript 3 válido");
} catch (e) {
  console.log("FALLA host.jsx no carga en ExtendScript: " + e.message);
  process.exitCode = 1;
}
