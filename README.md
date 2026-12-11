# OrbitIt

**Una rueda con tus acciones de After Effects, justo donde está el cursor.** Mantén Tab, ve hacia una acción y suelta.

*[English below](#english)*

![La rueda de OrbitIt en una composición y con el tema Liquid Glass](docs/rueda.png)

## Descargar

**[Descargar OrbitIt para Windows](https://github.com/zickfx/orbitit-updates/releases/latest/download/OrbitIt-Setup.exe)** (gratis, siempre la última versión)

- Windows 10 u 11 y After Effects 2021 o posterior.
- Se instala solo para tu usuario, sin permisos de administrador. El paquete va firmado, así que no hace falta activar el modo de depuración de Adobe.
- Como el instalador no lleva firma de Windows, SmartScreen puede avisar: pulsa *Más información › Ejecutar de todos modos*. Puedes comprobar el archivo con la huella SHA-256 y el análisis de VirusTotal que hay en las [notas de cada versión](https://github.com/zickfx/orbitit-updates/releases/latest).
- OrbitIt se actualiza solo desde su panel. Para desinstalarlo: *Configuración de Windows › Aplicaciones › OrbitIt*.

## Qué hace

- **Cambia según el contexto:** una rueda distinta en el visor, la línea de tiempo, el panel Proyecto, con capas, keyframes o propiedades seleccionadas.
- **Escribe para buscar** cualquier comando de los menús, efecto, preset o script sin añadirlo antes.
- **Personalízala** desde *Ventana › Extensiones › OrbitIt*: acciones propias, comandos, efectos, presets, scripts y carpetas. La primera vez te enseña lo básico.
- **Alt y Mayús** muestran variantes de las acciones (por ejemplo, mantener las diferencias al crear un controlador).
- Temas, como Liquid Glass, y 9 idiomas.
- Se integra con EDITKIT si lo tienes instalado.

## Privacidad

OrbitIt funciona en tu equipo y no necesita cuenta. No lee ni envía tus proyectos ni tus archivos. Los informes de error y el recuento anónimo de uso se pueden apagar en *App › Sugerencias*. Todo el detalle está en [PRIVACY.md](PRIVACY.md).

## Para desarrolladores

- `desarrollo/cep`: extensión CEP `com.orbitit` (panel editor y puente invisible). `jsx/host.jsx` trabaja dentro de After Effects y `js/common.js` lleva la configuración y sus migraciones.
- `desarrollo/nativo/src`: app de Windows `OrbitIt.exe` (WPF, .NET Framework 4.8) que dibuja la rueda y escucha el teclado. Habla con el puente por TCP en 127.0.0.1.
- `desarrollo/instalador`: el instalador `OrbitIt-Setup.exe`.
- `desarrollo/pruebas/node`: pruebas que no necesitan After Effects. `node tools/probar.js --todo` lo ejecuta todo (también compila la app y compara sus escenas).

Compilar: `dotnet build -c Release` en `desarrollo/nativo/src`. Para probar sin el instalador, copia `desarrollo/cep` a `%APPDATA%\Adobe\CEP\extensions\com.orbitit`, pon el `OrbitIt.exe` compilado en su carpeta `bin` y activa el modo de depuración de CEP (`PlayerDebugMode` = `1` en `HKCU\Software\Adobe\CSXS.<versión>`), porque esa copia no va firmada.

¿Quieres colaborar? Lee [CONTRIBUTING.md](CONTRIBUTING.md).

## Licencia

[MIT](LICENSE). Los nombres «OrbitIt» y «ZickFX» y sus logos no están incluidos en la licencia.

OrbitIt es un proyecto independiente de [ZickFX](https://zickfx.com). No está afiliado a Adobe ni respaldado por Adobe. Adobe y After Effects son marcas registradas de Adobe Inc. en Estados Unidos y otros países.

---

<a id="english"></a>

# OrbitIt (English)

**A wheel with your After Effects actions, right where your cursor is.** Hold Tab, move toward an action and release.

## Download

**[Download OrbitIt for Windows](https://github.com/zickfx/orbitit-updates/releases/latest/download/OrbitIt-Setup.exe)** (free, always the latest version)

- Windows 10 or 11 and After Effects 2021 or later.
- Installs for your user only, no admin rights. The package is signed, so Adobe's debug mode is not needed.
- The installer has no Windows signature, so SmartScreen may warn you: click *More info › Run anyway*. You can check the file against the SHA-256 and the VirusTotal scan in each [release's notes](https://github.com/zickfx/orbitit-updates/releases/latest).
- OrbitIt updates itself from its panel. To uninstall: *Windows Settings › Apps › OrbitIt*.

## What it does

- **Changes with the context:** a different wheel in the viewer, the timeline, the Project panel, and with layers, keyframes or properties selected.
- **Type to search** any menu command, effect, preset or script without adding it first.
- **Make it yours** from *Window › Extensions › OrbitIt*: built-in actions, commands, effects, presets, scripts and folders. The first time it shows you the basics.
- **Alt and Shift** show variants of the actions (for example, keeping offsets when creating a controller).
- Themes, such as Liquid Glass, and 9 languages.
- Works with EDITKIT if you have it.

## Privacy

OrbitIt runs on your computer and needs no account. It never reads or sends your projects or files. Error reports and the anonymous usage count can be turned off in *App › Suggestions*. Details in [PRIVACY.md](PRIVACY.md).

## For developers

See the folder list in Spanish above: `desarrollo/cep` (CEP extension), `desarrollo/nativo/src` (the Windows app, WPF on .NET Framework 4.8), `desarrollo/instalador` (the installer) and `desarrollo/pruebas/node` (tests without After Effects; `node tools/probar.js --todo` runs everything). Build with `dotnet build -c Release` in `desarrollo/nativo/src`. Contributions: [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE). The names "OrbitIt" and "ZickFX" and their logos are not covered by the license.

OrbitIt is an independent project by [ZickFX](https://zickfx.com). It is not affiliated with or endorsed by Adobe. Adobe and After Effects are registered trademarks of Adobe Inc. in the United States and other countries.
