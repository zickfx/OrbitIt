# Cómo publicar una versión de OrbitIt

1. Sube la versión en `desarrollo/cep/js/common.js`, `desarrollo/cep/CSXS/manifest.xml` (3 sitios), `desarrollo/nativo/src/Program.cs` y `OrbitIt.csproj`.
2. Compila `OrbitIt.exe` y ejecuta `npm test` en `desarrollo/pruebas/node`.
3. `node tools/make-update.js --exe <OrbitIt.exe> --out %TEMP%\orbitit-dist --notes-es "..." --notes-en "..."`
3b. Instalador de Windows: `node tools/make-installer.js --zip %TEMP%orbitit-distOrbitIt-X.Y.Z.zip --out %TEMP%orbitit-dist` → `OrbitIt-Setup-X.Y.Z.exe` (el zip firmado va dentro; instala por usuario, conserva los ajustes). Súbelo al release junto al zip y el zxp. Capturas de sus pantallas: `OrbitIt-Setup-X.Y.Z.exe --shot <carpeta>`.
4. En el repo público `zickfx/orbitit-updates`: crea el release `vX.Y.Z` con el zip, el zxp y el instalador (`gh release create vX.Y.Z OrbitIt-X.Y.Z.zip OrbitIt-X.Y.Z.zxp OrbitIt-Setup-X.Y.Z.exe OrbitIt-Setup.exe`). `OrbitIt-Setup.exe` (sin versión) es el que sirve el enlace permanente de descarga https://github.com/zickfx/orbitit-updates/releases/latest/download/OrbitIt-Setup.exe: no lo olvides y no marques la versión como prerelease, o el enlace seguirá dando la anterior y **después** sube `version.json` a `main`. Al subirlo con `gh api -X PUT …/contents/version.json` pon siempre `author` y `committer` = `{"name":"Zick","email":"zickfx@users.noreply.github.com"}`: sin ellos GitHub firma el commit con el correo real de la cuenta y queda público.
5. Noticias: añade mensajes a `messages.json` (`id`, `revision`, `expiresAt` obligatorios; `title`/`body` por idioma sin `<` ni `>`; `action` solo a zickfx.com, github.com, discord.com o t.me).

Si una versión cambia `CSXS/manifest.xml` en algo más que los números de versión, OrbitIt pedirá reiniciar After Effects; si no, se recarga sola.

## Canal beta (versiones de prueba)

El toggle «Versiones beta» de los ajustes hace que OrbitIt, además del `version.json` estable, consulte `beta.json` en el mismo repo y ofrezca **la más nueva de las dos** (la beta solo gana si su número es mayor que el estable). Un `beta.json` ausente se ignora. Útil cuando ya hay usuarios y vas a soltar un cambio grande o arriesgado que quieras que un subgrupo pruebe antes de darlo a todos; para arreglos pequeños publica directo a estable.

Publicar una beta:

1. Sube la versión a la de la beta (mayor que la estable, p. ej. `0.15.0`) en los mismos 5 sitios, compila y `npm test`.
2. `node tools/make-update.js --exe <OrbitIt.exe> --out %TEMP%\orbitit-dist --sign --beta --notes-es "..." --notes-en "..."` → escribe `beta.json` (canal `beta`) en vez de `version.json`.
3. Crea el release (puede ser **prerelease**: `gh release create vX.Y.Z --prerelease OrbitIt-X.Y.Z.zip`) y **después** sube `beta.json` a `main` (no toques `version.json`).
4. **Promover a estable**: vuelve a ejecutar `make-update.js` **sin** `--beta` sobre el mismo build (el zip y la firma salen idénticos; solo cambian el canal y el nombre) y sube ese `version.json` a `main`. Quita la marca de prerelease del release.

La firma Ed25519 cubre `producto|versión|url|bytes|sha256`, no el canal, así que la beta y su versión estable comparten firma. `beta.json` también debe ir firmado: el cliente rechaza cualquier manifiesto sin firma válida.
