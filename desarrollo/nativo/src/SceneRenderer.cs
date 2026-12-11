using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OrbitIt
{
    /// `OrbitIt.exe --render <dir>`: draws representative menu states to PNG files without any
    /// window or input — used to review visuals and catch layout regressions.
    static class SceneRenderer
    {
        public static SearchIndex LoadIndex(string lang, string catalogPath)
        {
            var cfg = Config.Parse(File.Exists(Config.FilePath) ? File.ReadAllText(Config.FilePath) : Config.DefaultJson(), lang);
            var idx = new SearchIndex();
            idx.SetOwn(cfg);
            if (catalogPath != null && File.Exists(catalogPath))
                idx.SetCatalog(((Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(catalogPath))).Arr("items"), lang);
            return idx;
        }

        /// `OrbitIt.exe --alt-preview <dir>`: the same wheel with Alt released and held, to review the
        /// live re-labelling and the lavender glow (the options that change show their alternative).
        public static void AltPreview(string dir, string lang, string catalogPath = null)
        {
            Directory.CreateDirectory(dir);
            RadialView.LabelOverflow = new List<string>();
            RadialView.Still = true;
            RadialView.SetTextLang(lang);
            var cfg = Config.Parse(File.Exists(Config.FilePath) ? File.ReadAllText(Config.FilePath) : Config.DefaultJson(), lang);
            string mod = null;   // "alt" / "shift" for the scene being drawn
            Func<MenuEntry, bool> has = e => e != null && e.Id != null && (mod == "alt" ? Controller.AltIcon : Controller.ShiftIcon).ContainsKey(e.Id);
            Func<MenuEntry, string> altOf = e => has(e) ? Locale.T("app." + mod + "." + e.Id, lang) : null;
            Func<MenuEntry, string> iconOf = e => has(e) ? (mod == "alt" ? Controller.AltIcon : Controller.ShiftIcon)[e.Id] : null;
            // A wheel made of actions that change with Alt, so the live re-labelling is easy to review.
            var demo = new[]
            {
                ("parentToNull", "link"), ("moveToPlayhead", "arrow-right"), ("addMarker", "bookmark"),
                ("matteToAbove", "blend"), ("bakeExpression", "flame"), ("clearExpression", "eraser"),
                ("batchRename", "text-cursor-input"), ("staggerLayers", "list-ordered"), ("cascadeKeys", "trending-up"),
            };
            var items = demo.Select(x => new MenuEntry
            {
                Id = x.Item1, Type = "action", Icon = x.Item2, Raw = new Dictionary<string, object> { ["action"] = x.Item1 },
                Label = Locale.T("action." + x.Item1, lang) ?? x.Item1,
            }).ToList();
            foreach (var th in new[] { "", "glass" })
            foreach (var m in new[] { "off", "alt", "shift" })
                Scene(dir, "alt-" + m + (th == "" ? "" : "-" + th), cfg, items, m == "shift" ? "Shift" : "Alt", v =>
                {
                    mod = m == "off" ? null : m;
                    v.SetPointer(0, -110, 40);
                    v.AltHasAny = true;
                    v.AltLabelFor = altOf;
                    v.AltIconFor = iconOf;
                    v.AltActive = mod != null;
                }, th == "" ? null : Theme.Get(th));
            // the search list with Alt held: rows with a variant light up and show it
            mod = "alt";
            Scene(dir, "alt-search-list", cfg, items, "Alt", v =>
            {
                v.ListSearch = true;
                v.SetPointer(0, 0, 40);
                v.SetSearch("ex", items.Take(6).ToList(), items.Take(6).Select(_ => "Acción").ToList(), items.Take(6).Select(_ => "").ToList(), "6 resultados");
                v.AltHasAny = true; v.AltLabelFor = altOf; v.AltIconFor = iconOf; v.AltActive = true;
            });
        }

        public static void Run(string dir, string lang, string catalogPath = null)
        {
            Directory.CreateDirectory(dir);
            RadialView.LabelOverflow = new List<string>();
            RadialView.Still = true;
            RadialView.SetTextLang(lang);
            var cfg = Config.Parse(File.Exists(Config.FilePath) ? File.ReadAllText(Config.FilePath) : Config.DefaultJson(), lang);
            List<MenuEntry> ctx(string k) => cfg.Contexts.TryGetValue(k, out var l) ? l : new List<MenuEntry>();
            int Folder(List<MenuEntry> items, int nth = 0) => items.Select((e, i) => (e, i)).Where(x => x.e.IsFolder).Skip(nth).Select(x => x.i).DefaultIfEmpty(-1).First();

            var comp = ctx("comp");
            var layer = ctx("layer");
            Scene(dir, "1-comp", cfg, comp, "Composición", v => v.SetPointer(0, -110, 40));
            Scene(dir, "2-comp-effects-open", cfg, comp, "Composición", v => { v.OpenSub(Folder(comp, 1)); v.SetPointer(150, -80, 40); });
            Scene(dir, "3-dock-hover", cfg, layer, "Capa", v => v.SetPointer(RadialView.DockSpacing * -0.5, RadialView.DockY, 40));
            // regression: a folder ring that covered the dock, then a new level (folder, page, reopen) — the dock must come back
            // Shift+1–7 figures under the floating buttons (fixed actions), plain and on a square-dock theme
            Scene(dir, "3c-dock-numbers", cfg, layer, "Capa", v => { v.DockNumbers = true; v.SetPointer(RadialView.DockSpacing * -1, RadialView.DockY, 40); });
            Scene(dir, "3d-dock-numbers-ae", cfg, layer, "Capa", v => { v.DockNumbers = true; v.SetPointer(0, -110, 40); }, Theme.Get("ae"), true);
            Scene(dir, "3e-repeat-hint", cfg, layer, "Capa", v => { v.DockNumbers = true; v.RepeatLabel = "Wiggle + controles"; v.SetPointer(0, 0, 40); });
            Scene(dir, "3f-search-hint", cfg, layer, "Capa", v => { v.DockNumbers = true; v.RepeatLabel = "Wiggle + controles"; v.SearchHint = Locale.T("app.typeToSearch", lang); v.SetPointer(0, 0, 40); });
            Scene(dir, "3g-search-hint-long", cfg, layer, "Capa", v => { v.SearchHint = Locale.T("app.typeToSearch", lang); v.RepeatLabel = Locale.T("label.mm-cascade", lang); v.DockNumbers = true; v.SetPointer(0, 0, 40); });
            Scene(dir, "3h-update-hint", cfg, layer, "Capa", v => { v.SearchHint = Locale.T("app.typeToSearch", lang); v.UpdateHint = Locale.T("app.updateHint", lang).Replace("%s", "0.13.0"); v.DockNumbers = true; v.SetPointer(0, 0, 40); });
            Scene(dir, "3i-update-urgent", cfg, layer, "Capa", v => { v.UpdateHint = Locale.T("app.updateUrgent", lang).Replace("%s", "0.12.0"); v.UpdateUrgent = true; v.SetPointer(0, 0, 40); });
            Scene(dir, "3b-dock-after-folder", cfg, layer, "Capa", v => { v.OpenSub(Folder(layer, 0)); v.SetMenu(layer, "Capa", "OrbitIt", false, null, false, cfg.Dock); v.SetPointer(0, -110, 40); });
            Scene(dir, "4-layer-more-open", cfg, layer, "Capa", v => { v.OpenSub(Folder(layer, 1)); v.SetPointer(-170, -120, 40); });
            Scene(dir, "5-bottom-folder", cfg, layer, "Capa", v => { v.OpenSub(Folder(layer, 0)); v.SetPointer(120, 150, 40); });

            var idx = LoadIndex(lang, catalogPath);
            void SearchScene(string name, string q, Action<RadialView> after = null, bool list = false, Theme th = null) => Scene(dir, name, cfg, comp, "Composición", v =>
            {
                v.ListSearch = list;
                v.SetPointer(0, 0, 40);
                var hits = idx.Query(q, 8, true, true, true);
                v.SetSearch(q, hits.Select(h => h.Entry).ToList(), hits.Select(h => Controller.KindLabel(h.Kind, lang)).ToList(), hits.Select(h => h.Sub).ToList(),
                            Controller.SearchInfo(hits.Count, lang));
                after?.Invoke(v);
            }, th, th != null);
            SearchScene("6-search-desenf", "desenf");
            SearchScene("7-search-arrow", "glow", v => v.MoveHighlight(1));
            SearchScene("8-search-none", "zzzq");
            SearchScene("8b-search-caret", "desenf", v => v.SetCaret(3, 3));
            SearchScene("8c-search-selection", "desenfoque gaussiano rapido", v => v.SetCaret(27, 21));
            SearchScene("8d-search-select-all", "glow", v => v.SetCaret(4, 0));
            // search as a list panel, in every theme
            SearchScene("12-list-desenf", "desenf", null, true);
            SearchScene("12b-list-none", "zzzq", null, true);
            SearchScene("12c-list-hover", "capa", v => v.SetPointer(0, 60, 40), true);
            foreach (var id in new[] { "minimal", "glass", "gradient", "ae" })
                SearchScene("12-list-theme-" + id, "desenf", v => v.MoveHighlight(1), true, Theme.Get(id));
            // the ring turning over into the list, pinned at a few points of the animation
            foreach (var f in new[] { 0.2, 0.4, 0.6, 0.8 })
                Scene(dir, "13-flip-" + (int)(f * 100), cfg, comp, "Composición", v =>
                {
                    v.ListSearch = true; v.Settle(); v.SetPointer(0, -110, 40);
                    var hits = idx.Query("desenf", 8, true, true, true);
                    v.SetSearch("desenf", hits.Select(h => h.Entry).ToList(), hits.Select(h => Controller.KindLabel(h.Kind, lang)).ToList(), hits.Select(h => h.Sub).ToList(), Controller.SearchInfo(hits.Count, lang));
                    v.FreezeFlip = f;
                });

            // pages: dots under the centre, last one is the Recent page (clock icon)
            Scene(dir, "9-pages", cfg, comp, "Composición", v => { v.SetPages(3, 0, true); v.SetPointer(0, 0, 40); });
            var rec = new RecentStore(Path.Combine(dir, "recent-demo.json"));
            foreach (var q in new[] { "rebote", "limpiar", "desenf", "nulo", "duplicar" })
            {
                var h = idx.Query(q, 1, true, true, true).FirstOrDefault();
                if (h != null) rec.Add(h.Entry);
            }
            Scene(dir, "10-recent-page", cfg, rec.Entries(8, lang), "Recientes", v => { v.SetPages(3, 2, true); v.SetPointer(-60, -90, 40); });
            // pointer beyond the ring: nothing may be highlighted (a click there must not run anything)
            Scene(dir, "11-outside", cfg, comp, "Composición", v => v.SetPointer(150, -170, 40));

            // ambient outer ring: second context (keyframes under a property) + gap + favourites
            var keys = ctx("keys");
            var prop = ctx("prop.position").Count > 0 ? ctx("prop.position") : ctx("prop");
            var favs = ctx(Controller.FavoritesKey).Count > 0 ? ctx(Controller.FavoritesKey) : comp.Where(e => !e.IsFolder).Take(3).ToList();
            var outer = keys.Concat(new MenuEntry[] { null }).Concat(favs).ToList();
            Scene(dir, "14-outer", cfg, prop, "Position", v => { v.SetMenu(prop, "Position", "Posición · Keyframes", false, null, false, cfg.Dock, outer); v.SetPointer(0, -110, 40); });
            Scene(dir, "14b-outer-hover", cfg, prop, "Position", v => { v.SetMenu(prop, "Position", "Posición · Keyframes", false, null, false, cfg.Dock, outer); v.SetPointer(60, -190, 40); });
            // pointer on the gap between the two groups: nothing is highlighted
            Scene(dir, "14c-outer-gap", cfg, prop, "Position", v => { v.SetMenu(prop, "Position", "Posición · Keyframes", false, null, false, cfg.Dock, outer); double a = v.AmbientAngle(keys.Count); v.SetPointer(Math.Cos(a) * 200, Math.Sin(a) * 200, 40); });
            var many = keys.Concat(new MenuEntry[] { null }).Concat(layer).Concat(comp).ToList();
            Scene(dir, "14d-outer-many-dock", cfg, layer, "Capa", v => { v.SetMenu(layer, "Capa", "Capa · Comp", false, null, false, cfg.Dock, many); v.SetPointer(0, 200, 40); });
            Scene(dir, "14e-outer-folder-open", cfg, layer, "Capa", v => { v.SetMenu(layer, "Capa", "Capa", false, null, false, cfg.Dock, outer); v.OpenSub(Folder(layer, 0)); v.SetPointer(150, -80, 40); });
            Scene(dir, "14f-outer-folder-closed", cfg, layer, "Capa", v => { v.SetMenu(layer, "Capa", "Capa", false, null, false, cfg.Dock, outer); v.OpenSub(Folder(layer, 0)); v.CloseSub(); v.SetPointer(0, -110, 40); });
            foreach (var id in new[] { "glass", "ae" })
                Scene(dir, "14-outer-theme-" + id, cfg, prop, "Position", v => { v.SetMenu(prop, "Position", "Posición · Keyframes", false, null, false, cfg.Dock, outer); v.SetPointer(60, -190, 40); }, Theme.Get(id), true);
            // favourite numbers (digits run favourites) and the "working…" toast
            Dictionary<MenuEntry, int> nums() { var m = new Dictionary<MenuEntry, int>(); for (int i = 0; i < favs.Count && i < 9; i++) m[favs[i]] = i + 1; return m; }
            Scene(dir, "15-favorite-numbers", cfg, prop, "Position", v => { v.SetMenu(prop, "Position", "Posición · Keyframes", false, null, false, cfg.Dock, outer); v.Numbers = nums(); v.SetPointer(0, -110, 40); });
            foreach (var id in new[] { "glass", "ae" })
                Scene(dir, "15-favorite-numbers-theme-" + id, cfg, prop, "Position", v => { v.SetMenu(prop, "Position", "Posición · Keyframes", false, null, false, cfg.Dock, outer); v.Numbers = nums(); v.SetPointer(60, -190, 40); }, Theme.Get(id), true);
            // every segment numbered, to compare how much the figure is cut at the top, sides and bottom
            Dictionary<MenuEntry, int> numsAll() { var m = new Dictionary<MenuEntry, int>(); int i = 0; foreach (var e in outer.Concat(prop)) if (e != null && !m.ContainsKey(e)) m[e] = i++ % 9 + 1; return m; }
            foreach (var id in new[] { "minimal", "glass", "ae" })
                Scene(dir, "15d-favorite-numbers-all-" + id, cfg, prop, "Position", v => { v.SetMenu(prop, "Position", "Posición · Keyframes", false, null, false, cfg.Dock, outer); v.Numbers = numsAll(); v.SetPointer(0, 0, 40); }, Theme.Get(id), true);
            Scene(dir, "15b-busy-toast", cfg, comp, "Composición", v => { v.Close(Zone.None, -1); v.ShowToast("EDITKIT: Aislar voz…", false, true); });
            Scene(dir, "15c-error-toast", cfg, comp, "Composición", v => { v.Close(Zone.None, -1); v.ShowToast("EDITKIT no contesta. Abre su panel (Ventana › Extensiones › EDITKIT) y vuelve a intentarlo", true); });
            // long labels (other languages, long effect names): each must stay inside its segment, in the main ring,
            // the outer ring and the centre
            List<MenuEntry> Long(params string[] labels) => labels.Select((l, n) => new MenuEntry { Id = "long" + n, Type = n == 2 ? "folder" : "action", Icon = "zap", Label = l }).ToList();
            var longMain = Long("Separar dimensiones", "Recortar a área de interés", "Ebenen-Übergangsmodi", "Désactiver le flou de mouvement",
                                "Desfoque gaussiano rápido", "Bewegungsunschärfe aktivieren", "Duplicar", "Restablecer transformación");
            var longOuter = Long("Separar dimensiones", "Recortar a área", "Keyframe-Interpolation umkehren", "Convertir en calque de forme",
                                 "Easy Ease", "Sequenciar camadas", "Emparentar a Null nuevo", "Auswahl umkehren", "Rendre éditable", "Solo");
            Scene(dir, "16-long-labels", cfg, longMain, "Composición", v => { v.SetMenu(longMain, "Composición", "OrbitIt", false, null, false, cfg.Dock, longOuter); v.SetPointer(0, -110, 40); });
            // alignment: the "Align" folder of "Layer in viewer", and the wheel it opens (rest, top right, Shift, centre)
            // the user's config gets the folder when the panel migrates it; until then, the factory menu
            var vl = ctx("viewer.layer");
            if (!vl.Any(e => e.IsAlignWheel) && Config.Parse(Config.DefaultJson(), lang).Contexts.TryGetValue("viewer.layer", out var vlDef)) vl = vlDef;
            var alignFolder = vl.FirstOrDefault(e => e.IsAlignWheel);
            if (alignFolder != null)
            {
                Scene(dir, "17-viewer-layer", cfg, vl, Locale.T("app.ctx.viewerLayer", lang), v => v.SetPointer(0, -110, 40));
                var ai = Controller.AlignItems(lang);
                var ac = Controller.AlignCenter(lang);
                var aOuter = alignFolder.Items.Select(e => Controller.WithMargin(e, 0)).Concat(new[] { Controller.BackEntry(lang) }).ToList();
                void AlignScene(string name, string mode, double px, double py, Theme th = null) => Scene(dir, name, cfg, ai, alignFolder.Label, v =>
                {
                    v.SetMenu(ai, alignFolder.Label, Locale.T("app.align.toComp", lang), true, null, false, cfg.Dock, aOuter, ac);
                    v.Describe = e => Controller.DescribeAlign(e, mode, lang);
                    v.IconFor = e => Controller.AlignIcon(e, mode);
                    v.SetPointer(px, py, 40);
                }, th, th != null);
                double d45 = 110 / Math.Sqrt(2);
                AlignScene("17b-align", "position", 400, 400);
                AlignScene("17c-align-hover-tr", "position", d45, -d45);
                AlignScene("17d-align-shift", "anchor", d45, -d45);
                AlignScene("17e-align-center", "position", 0, 0);
                AlignScene("17f-align-alt-bl", "both", -d45, d45);
                AlignScene("17g-align-outer", "position", 0, -205);
                foreach (var id in new[] { "glass", "ae" }) AlignScene("17-align-theme-" + id, "position", d45, -d45, Theme.Get(id));
            }
            Scene(dir, "16b-long-center", cfg, longMain, "Keyframe-Interpolation umkehren", v => { v.SetMenu(longMain, "Einstellungsebene für ausgewählte Ebenen", "Komposition · Ebene", false, null, false, cfg.Dock, longOuter); v.SetPointer(0, 0, 40); });

            // every theme over an AE-like viewer with footage, so translucency reads correctly
            foreach (var id in new[] { "minimal", "glass", "gradient", "ae" })
            {
                var th = Theme.Get(id);
                Scene(dir, "theme-" + id, cfg, comp, "Composición", v => { v.OpenSub(Folder(comp, 1)); v.SetPointer(150, -80, 40); }, th, true);
                Scene(dir, "theme-" + id + "-dock", cfg, layer, "Capa", v => v.SetPointer(RadialView.DockSpacing * -0.5, RadialView.DockY, 40), th, true);
            }
            // advanced settings reach the painter (Estilo › Modo avanzado)
            var tuned = Theme.Build("glass", new Dictionary<string, object> { ["blur"] = 100.0, ["saturation"] = 180.0, ["brightness"] = 120.0, ["tint"] = 12.0, ["rim"] = 150.0, ["corner"] = 16.0 });
            Scene(dir, "theme-glass-tuned", cfg, comp, "Composición", v => { v.OpenSub(Folder(comp, 1)); v.SetPointer(150, -80, 40); }, tuned, true);
            var ae = Theme.Build("ae", new Dictionary<string, object> { ["useAccent"] = true, ["highlight"] = 60.0, ["separators"] = 0.0 });
            Scene(dir, "theme-ae-tuned", cfg, comp, "Composición", v => { v.OpenSub(Folder(comp, 1)); v.SetPointer(150, -80, 40); }, ae, true);
            File.WriteAllLines(Path.Combine(dir, "labels.txt"), RadialView.LabelOverflow.Distinct());
        }

        /// A comp viewer with colourful footage: shows what glass blurs and what the others cover.
        static Visual Footage(int px)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x23, 0x23, 0x23)), null, new Rect(0, 0, px, px));
                var sky = new LinearGradientBrush(Color.FromRgb(0xFF, 0x8A, 0x4C), Color.FromRgb(0x5B, 0x3C, 0xC4), 90);
                var frame = new Rect(px * 0.12, px * 0.1, px * 0.76, px * 0.62);
                dc.DrawRectangle(sky, null, frame);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x7A)), null, new Point(px * 0.62, px * 0.32), px * 0.09, px * 0.09);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x6E, 0x8C)), null, new Rect(frame.Left, px * 0.52, frame.Width, frame.Bottom - px * 0.52));
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x2E, 0xC4, 0x8A)), null, new Point(px * 0.3, px * 0.55), px * 0.16, px * 0.07);
                // timeline-ish rows below the viewer
                for (int i = 0; i < 5; i++)
                    dc.DrawRectangle(new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(0x5A, 0x8F, 0xD8) : Color.FromRgb(0xC8, 0x6B, 0xD0)), null,
                                     new Rect(px * (0.2 + i * 0.07), px * (0.78 + i * 0.035), px * 0.38, px * 0.022));
            }
            return dv;
        }

        /// Press kit (--press-scale N, --transparent): bigger images, optionally without the AE-like backdrop.
        public static int PressScale = 1;
        public static bool Transparent;

        static void Scene(string dir, string name, Config cfg, List<MenuEntry> items, string title, Action<RadialView> setup,
                          Theme theme = null, bool footage = false)
        {
            RadialView.OverflowScene = name;
            const double scale = 1.25;
            double half = RadialView.HalfExtent * scale;
            var v = new RadialView { Accent = cfg.Accent, ShowLabels = cfg.Labels, RenderScale = scale, CenterDip = new Point(half, half) };
            v.Theme = theme ?? Theme.Build(cfg.Theme, cfg.ThemeSettings);
            int bgPx = (int)(half * 2);
            Visual bg = footage ? Footage(bgPx) : null;
            if (bg != null && v.Theme.Glass) v.Backdrop = Backdrop.FromVisual(bg, bgPx, bgPx, v.Theme);
            v.SetStrings("Atrás", "AE no conectado");
            v.SetMenu(items, title, "OrbitIt", false, null, false, cfg.Dock);
            setup(v);
            v.Settle();
            int px = (int)(half * 2);
            v.Measure(new Size(px, px));
            v.Arrange(new Rect(0, 0, px, px));

            // Dark backdrop resembling AE so the translucency reads correctly.
            var host = new DrawingVisual();
            using (var dc = host.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x23, 0x23, 0x23)), null, new Rect(0, 0, px, px));
            int k = Math.Max(1, PressScale);
            var bmp = new RenderTargetBitmap(px * k, px * k, 96 * k, 96 * k, PixelFormats.Pbgra32);
            if (!Transparent) bmp.Render(bg ?? host);
            bmp.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(Path.Combine(dir, name + ".png"))) enc.Save(f);
        }
    }
}
