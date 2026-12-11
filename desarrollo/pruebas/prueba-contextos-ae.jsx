/*  OrbitIt — prueba en After Effects real de los contextos y acciones nuevas.
    Uso: con AE CERRADO,  "AfterFX.exe" -r "<ruta>\prueba-contextos-ae.jsx"
    Crea un proyecto nuevo sin guardar, prueba, escribe el resultado en
    %APPDATA%\OrbitIt\prueba-contextos.txt y cierra AE sin guardar nada.            */
(function () {
    var here = File($.fileName).parent;
    var host = File(here.fsName + "/../cep/jsx/host.jsx");
    var out = [], fails = 0;
    function log(s) { out.push(s); }
    function check(name, cond, extra) {
        if (cond) log("ok    " + name); else { fails++; log("FALLO " + name + (extra ? "  → " + extra : "")); }
    }
    function parse(s) { return eval("(" + s + ")"); }
    function ctx() { return parse(OrbitIt.context()); }
    function act(action, args) { return parse(OrbitIt.run({ type: "action", action: action, args: args || {} })); }
    function chain() { return ctx().chain.join(" > "); }
    function deselect(c) { for (var i = 1; i <= c.numLayers; i++) c.layer(i).selected = false; }

    try {
        app.beginSuppressDialogs();
        if (app.project) app.project.close(CloseOptions.DO_NOT_SAVE_CHANGES);
        app.newProject();
        $.evalFile(host);
        log("AE " + app.version + " · " + app.isoLanguage);

        // proyecto
        log(" proyecto sin selección: " + chain());
        var c = app.project.items.addComp("Prueba", 1920, 1080, 1, 10, 25);
        var s1 = c.layers.addSolid([1, 0, 0], "A", 200, 200, 1, 10);
        var s2 = c.layers.addSolid([0, 1, 0], "B", 200, 200, 1, 10);
        var s3 = c.layers.addSolid([0, 0, 1], "C", 200, 200, 1, 10);
        var txt = c.layers.addText("Hola");
        var cam = c.layers.addCamera("Cam", [960, 540]);
        c.openInViewer();
        log(" activeItem tras openInViewer: " + (app.project.activeItem ? app.project.activeItem.name : "null"));
        log(" activeViewer: " + (app.activeViewer ? ("type " + app.activeViewer.type + ", active " + app.activeViewer.active) : "null"));

        if (app.project.activeItem === c) {
            deselect(c);
            check("comp sin capas", /comp > default$/.test(chain()), chain());
            s1.selected = true;
            check("capa sólido", chain().indexOf("layer.solid > layer") >= 0, chain());
            s2.selected = true;
            check("varias capas", chain().indexOf("layers.multi") >= 0, chain());
            deselect(c); txt.selected = true; txt.threeDLayer = true;
            check("texto 3D", chain().indexOf("layer.text > layer.3d > layer") >= 0, chain());
            txt.threeDLayer = false;
            deselect(c); s1.selected = true; s1.transform.position.selected = true;
            check("propiedad posición", chain().indexOf("prop.position > prop") === 0, chain());
            deselect(c); cam.selected = true;
            check("cámara", chain().indexOf("layer.camera") >= 0, chain());

            // acciones
            deselect(c);
            s1.transform.position.setValue([300, 300]); s2.transform.position.setValue([900, 500]); s3.transform.position.setValue([1500, 700]);
            s1.selected = s2.selected = s3.selected = true;
            var r = act("alignLayers", { to: "left" });
            check("alinear izquierda", r.ok && Math.abs(s2.transform.position.value[0] - 100) < 0.01, r.msg + " x=" + s2.transform.position.value[0]);
            s1.transform.position.setValue([100, 300]); s2.transform.position.setValue([200, 500]); s3.transform.position.setValue([900, 700]);
            r = act("distributeLayers", { axis: "h" });
            check("distribuir", r.ok && Math.abs(s2.transform.position.value[0] - 500) < 0.01, r.msg + " x=" + s2.transform.position.value[0]);
            r = act("staggerLayers", { frames: 5 });
            check("escalonar", r.ok, r.msg);
            log("   in points: " + [s1.inPoint, s2.inPoint, s3.inPoint].join(", ") + " (índices " + [s1.index, s2.index, s3.index].join(",") + ")");
            r = act("workAreaToLayers");
            check("área de trabajo a capas", r.ok, r.msg + " wa=" + c.workAreaStart + "+" + c.workAreaDuration);
            c.workAreaStart = 1; c.workAreaDuration = 3;
            r = act("trimToWorkArea");
            check("recortar al área", r.ok && Math.abs(s1.outPoint - 4) < 0.05, r.msg + " A " + s1.inPoint + "-" + s1.outPoint);
            r = act("parentToTop");
            check("emparentar arriba", r.ok, r.msg);
            deselect(c); s1.selected = true; s1.transform.scale.selected = true; c.time = 2;
            r = act("addKeyframe");
            check("keyframe en el cursor", r.ok && s1.transform.scale.numKeys === 1, r.msg);
            s1.transform.rotation.expression = "time*10";
            deselect(c); s1.selected = true; s1.transform.rotation.selected = true;
            r = act("clearExpression");
            check("quitar expresión", r.ok && s1.transform.rotation.expression === "", r.msg);
            deselect(c); cam.selected = true;
            r = act("toggleDepthOfField");
            check("profundidad de campo", r.ok && cam.cameraOption.depthOfField.value === 1, r.msg);
            deselect(c); s2.selected = s3.selected = true;
            var n0 = c.numLayers;
            r = act("parentToNull");
            check("null padre", r.ok && c.numLayers === n0 + 1, r.msg);
        } else log("AVISO: activeItem no es la comp; se omiten pruebas de comp");

        // panel de proyecto
        for (var i = 1; i <= app.project.numItems; i++) app.project.item(i).selected = false;
        var solidsFolder = null;
        for (i = 1; i <= app.project.numItems; i++) if (app.project.item(i) instanceof FolderItem) solidsFolder = app.project.item(i);
        var solidItem = s1.source;
        solidItem.selected = true;
        log(" con un sólido seleccionado en Proyecto, activeItem = " + (app.project.activeItem ? app.project.activeItem.name : "null"));
        log(" cadena: " + chain());
        var before = app.project.numItems;
        r = act("compFromItems");
        check("comp desde selección (si activeItem no es comp)", r.ok, r.msg);
        r = act("groupInFolder");
        check("agrupar en carpeta", r.ok && app.project.numItems > before, r.msg);
        r = act("revealInExplorer");
        log(" mostrar en el explorador (sólido sin archivo, debe avisar): " + r.msg);
    } catch (e) {
        fails++;
        log("ERROR " + e + " (línea " + e.line + ")");
    }
    log(fails ? fails + " fallo(s)" : "todo OK");
    var f = File(Folder.userData.fsName + "/OrbitIt/prueba-contextos.txt");
    f.encoding = "UTF-8"; f.open("w"); f.write(out.join("\n")); f.close();
    try { app.project.close(CloseOptions.DO_NOT_SAVE_CHANGES); } catch (e2) { }
    app.endSuppressDialogs(false);
    app.quit();
})();
