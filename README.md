<div align="center">

<img src="docs/portada.png" alt="OrbitIt: mantén Tab, elige, suelta. Una rueda con tus acciones de After Effects, justo donde está el cursor." width="100%">

**[Descargar OrbitIt gratis para Windows](https://github.com/zickfx/orbitit-updates/releases/latest/download/OrbitIt-Setup.exe)** &nbsp;·&nbsp; [Ver el vídeo](https://youtu.be/XogK1Jpbg20) &nbsp;·&nbsp; [Página de OrbitIt](https://zickhub.com/es/tools/orbitit/) &nbsp;·&nbsp; [Historial de versiones](https://github.com/zickfx/orbitit-updates/releases) &nbsp;·&nbsp; [English](#english)

</div>

# OrbitIt

**Una rueda con tus acciones de After Effects, justo donde está el cursor.** Mantén Tab, ve hacia una acción y suelta.

![La rueda de OrbitIt en una composición y con el tema Liquid Glass](docs/rueda.png)

## Descargar

**[Descargar OrbitIt para Windows](https://github.com/zickfx/orbitit-updates/releases/latest/download/OrbitIt-Setup.exe)** (gratis, siempre la última versión)

- Windows 10 u 11 y After Effects 2021 o posterior.
- Se instala solo para tu usuario, sin permisos de administrador. El paquete va firmado, así que no hace falta activar el modo de depuración de Adobe.
- Como el instalador no lleva firma de Windows, SmartScreen puede avisar: pulsa *Más información › Ejecutar de todos modos*. Puedes comprobar el archivo con la huella SHA-256 y el análisis de VirusTotal que hay en las [notas de cada versión](https://github.com/zickfx/orbitit-updates/releases/latest).
- OrbitIt se actualiza solo desde su panel. Para desinstalarlo: *Configuración de Windows › Aplicaciones › OrbitIt*.

> **¿Qué descargo?** Solo `OrbitIt-Setup.exe`, el enlace de arriba. El botón verde **Code › Download ZIP** descarga el código fuente, no el plugin. El `.zip` y el `.zxp` de cada versión son para instalar a mano o con un gestor de extensiones.

**¿Ya lo usas?** OrbitIt busca actualizaciones solo y te avisa en su panel; se instalan cuando tú lo eliges.

## Qué hace

- **Cambia según el contexto:** una rueda distinta en el visor, la línea de tiempo, el panel Proyecto, con capas, keyframes o propiedades seleccionadas.
- **Escribe para buscar** cualquier comando de los menús, efecto, preset o script sin añadirlo antes.
- **Personalízala** desde *Ventana › Extensiones › OrbitIt*: acciones propias, comandos, efectos, presets, scripts y carpetas. La primera vez te enseña lo básico.
- **Alt y Mayús** muestran variantes de las acciones (por ejemplo, mantener las diferencias al crear un controlador).
- Temas, como Liquid Glass, y 9 idiomas.
- Se integra con EDITKIT si lo tienes instalado.

## Privacidad

OrbitIt funciona en tu equipo y no necesita cuenta. No lee ni envía tus proyectos ni tus archivos. Los informes de error y el recuento anónimo de uso se pueden apagar en *App › Sugerencias*. Todo el detalle está en [PRIVACY.md](PRIVACY.md).

## Ayuda y sugerencias

Envía ideas o fallos desde el panel (*App › Sugerencias*) o abre un [issue](https://github.com/zickfx/OrbitIt/issues/new/choose). Si reportas un fallo, incluye la versión de OrbitIt y de After Effects y los pasos para repetirlo, y quita de las capturas y registros tus rutas, nombres de proyecto y cualquier dato privado. Comunidad: [Discord](https://discord.com/invite/9at5ZfsySH) · [Telegram](https://t.me/zickhub/7077).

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

[Watch the video](https://youtu.be/XogK1Jpbg20) · [OrbitIt page](https://zickhub.com/en/tools/orbitit/)

## Download

**[Download OrbitIt for Windows](https://github.com/zickfx/orbitit-updates/releases/latest/download/OrbitIt-Setup.exe)** (free, always the latest version)

- Windows 10 or 11 and After Effects 2021 or later.
- Installs for your user only, no admin rights. The package is signed, so Adobe's debug mode is not needed.
- The installer has no Windows signature, so SmartScreen may warn you: click *More info › Run anyway*. You can check the file against the SHA-256 and the VirusTotal scan in each [release's notes](https://github.com/zickfx/orbitit-updates/releases/latest).
- OrbitIt updates itself from its panel. To uninstall: *Windows Settings › Apps › OrbitIt*.

> **Which file do I download?** Only `OrbitIt-Setup.exe`, the link above. The green **Code › Download ZIP** button downloads the source code, not the plugin. Each release's `.zip` and `.zxp` are for manual installs or extension managers.

## What it does

- **Changes with the context:** a different wheel in the viewer, the timeline, the Project panel, and with layers, keyframes or properties selected.
- **Type to search** any menu command, effect, preset or script without adding it first.
- **Make it yours** from *Window › Extensions › OrbitIt*: built-in actions, commands, effects, presets, scripts and folders. The first time it shows you the basics.
- **Alt and Shift** show variants of the actions (for example, keeping offsets when creating a controller).
- Themes, such as Liquid Glass, and 9 languages.
- Works with EDITKIT if you have it.

## Privacy

OrbitIt runs on your computer and needs no account. It never reads or sends your projects or files. Error reports and the anonymous usage count can be turned off in *App › Suggestions*. Details in [PRIVACY.md](PRIVACY.md).

## Help and ideas

Send ideas or bugs from the panel (*App › Suggestions*) or open an [issue](https://github.com/zickfx/OrbitIt/issues/new/choose). When reporting a bug, include your OrbitIt and After Effects versions and the steps to reproduce it, and remove your paths, project names and any private details from screenshots and logs. Community: [Discord](https://discord.com/invite/9at5ZfsySH) · [Telegram](https://t.me/zickhub/7077).

## For developers

See the folder list in Spanish above: `desarrollo/cep` (CEP extension), `desarrollo/nativo/src` (the Windows app, WPF on .NET Framework 4.8), `desarrollo/instalador` (the installer) and `desarrollo/pruebas/node` (tests without After Effects; `node tools/probar.js --todo` runs everything). Build with `dotnet build -c Release` in `desarrollo/nativo/src`. Contributions: [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE). The names "OrbitIt" and "ZickFX" and their logos are not covered by the license.

OrbitIt is an independent project by [ZickFX](https://zickfx.com). It is not affiliated with or endorsed by Adobe. Adobe and After Effects are registered trademarks of Adobe Inc. in the United States and other countries.

---

<div align="center">

**Hecho por Zick · Made by Zick** &nbsp;·&nbsp; [zickfx.com](https://zickfx.com)

</div>
