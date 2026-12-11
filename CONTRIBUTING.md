# Colaborar con OrbitIt

*English below.*

Gracias por querer mejorar OrbitIt. Cualquier ayuda cuenta: reportar un fallo, proponer una idea, mejorar una traducción o enviar código.

## Reportar un fallo o pedir una función

Abre un [issue](../../issues/new/choose) con la plantilla que corresponda. Antes, busca si ya existe uno parecido y, si es así, añade tu caso allí.

Para un fallo, ayuda mucho incluir:

- La versión de OrbitIt (está en el panel, en *App*) y la de After Effects.
- Qué hiciste, qué esperabas y qué pasó.
- El archivo `%APPDATA%\OrbitIt\orbitit.log` si el fallo tiene que ver con la rueda.

## Enviar cambios (pull request)

1. Haz un *fork* del repositorio y crea una rama para tu cambio.
2. Haz el cambio. Mejor varios pull requests pequeños que uno grande.
3. Pruébalo (ver abajo) y explica en el pull request qué cambia y cómo lo probaste.
4. Lo revisaré y, si hace falta, te pediré ajustes. Que un cambio sea bueno no garantiza que entre: OrbitIt intenta mantenerse sencillo, así que para funciones grandes abre antes un issue y lo hablamos.

### Estructura

- `desarrollo/cep`: extensión CEP (panel editor y puente invisible). `jsx/host.jsx` trabaja dentro de After Effects.
- `desarrollo/cep/shared`: menús por defecto, iconos, sinónimos de búsqueda y textos en `locales/`.
- `desarrollo/nativo/src`: la app de Windows (`OrbitIt.exe`, WPF con .NET Framework 4.8) que dibuja la rueda.
- `desarrollo/pruebas/node`: pruebas que no necesitan After Effects.

### Compilar e instalar para probar

1. `dotnet build -c Release` en `desarrollo/nativo/src`.
2. Activa las extensiones sin firmar: en el registro, `HKEY_CURRENT_USER\Software\Adobe\CSXS.<versión>` → `PlayerDebugMode` = `1` (la versión depende de tu After Effects, por ejemplo 11 o 12).
3. Copia `desarrollo/cep` a `%APPDATA%\Adobe\CEP\extensions\com.orbitit` y el `OrbitIt.exe` compilado a su carpeta `bin`.
4. Reinicia After Effects y abre *Ventana › Extensiones › OrbitIt*.

### Pruebas

```
cd desarrollo/pruebas/node && npm install
node tools/probar.js --todo
```

`probar.js` corre las pruebas de Node y, si tocaste la app, la compila y renderiza las escenas de la rueda para que compares las imágenes.

### Textos e idiomas

OrbitIt está en 9 idiomas. Si añades un texto, ponlo en `desarrollo/cep/shared/locales/en.json` (la referencia) y, si puedes, en los demás. Si no sabes un idioma, déjalo en inglés y dilo en el pull request.

### Normas del código

- Mantén el estilo del archivo que tocas (sangría, nombres, finales de línea CRLF en `.js`, `.cs` y `.json`).
- Nada de dependencias nuevas sin hablarlo antes.
- No subas claves, certificados ni datos personales.

## Licencia

OrbitIt tiene licencia [MIT](LICENSE). Al enviar un pull request aceptas que tu aporte se publique con esa misma licencia. Los nombres OrbitIt y ZickFX y sus logos no forman parte de la licencia.

---

# Contributing to OrbitIt

Thanks for wanting to improve OrbitIt. Bug reports, ideas, translation fixes and code are all welcome.

## Reporting a bug or requesting a feature

Open an [issue](../../issues/new/choose) with the matching template. Search first for a similar one and add your case there if it exists. For bugs, include your OrbitIt version (panel › *App*), your After Effects version, the steps, what you expected and what happened, and `%APPDATA%\OrbitIt\orbitit.log` if the wheel is involved.

## Sending changes (pull requests)

1. Fork the repository and create a branch.
2. Make your change. Several small pull requests are better than one big one.
3. Test it (see above: build, install and `node tools/probar.js --todo`) and explain what changes and how you tested it.
4. I'll review it and may ask for changes. For big features, please open an issue first so we can discuss it: OrbitIt tries to stay simple.

New UI text goes in `desarrollo/cep/shared/locales/en.json` (the reference) and, if you can, the other languages. Keep the style of the file you edit, don't add dependencies without discussing them first, and never commit keys, certificates or personal data.

## License

OrbitIt is [MIT](LICENSE) licensed. By sending a pull request you agree that your contribution is published under the same license. The OrbitIt and ZickFX names and logos are not covered by the license.
