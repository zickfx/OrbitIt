using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace OrbitIt
{
    static class Program
    {
        public const string Version = "0.15.1";

        /// The extension folder this OrbitIt belongs to. A hot fix that replaces the exe runs it from
        /// %APPDATA%\OrbitIt\patches\(version)\(n)\bin, which is deleted when the next fix arrives: the
        /// bridge passes --ext so the Start menu, startup with Windows, the uninstaller and the
        /// languages keep using the extension's own folder.
        public static string ExtensionRoot { get; private set; } = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
        /// OrbitIt.exe inside the extension folder (what shortcuts and the startup entry point to).
        public static string ExtensionExe { get; private set; } = System.Windows.Forms.Application.ExecutablePath;

        [STAThread]
        static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            string Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            if (Arg("--ext") is string extRoot && System.IO.File.Exists(System.IO.Path.Combine(extRoot, "bin", "OrbitIt.exe")))
            {
                ExtensionRoot = System.IO.Path.GetFullPath(extRoot);
                ExtensionExe = System.IO.Path.Combine(ExtensionRoot, "bin", "OrbitIt.exe");
            }
            if (Arg("--render") is string renderDir)
            {
                if (int.TryParse(Arg("--press-scale"), out int ps)) SceneRenderer.PressScale = ps;
                SceneRenderer.Transparent = args.Contains("--transparent");
                SceneRenderer.Run(renderDir, Arg("--lang") is string lang ? Locale.Normalize(lang) : args.Contains("--en") ? "en" : "es", Arg("--catalog"));
                return 0;
            }
            if (Arg("--alt-preview") is string altDir)
            {
                SceneRenderer.AltPreview(altDir, Arg("--lang") is string lang ? Locale.Normalize(lang) : args.Contains("--en") ? "en" : "es", Arg("--catalog"));
                return 0;
            }
            if (args.Contains("--keytext"))
            {
                // Diagnostics: what the search would type for a few keys with the current layout.
                var sb = new System.Text.StringBuilder();
                foreach (var (vk, scan, label) in new[] { (0x41, 0x1E, "A"), (0x31, 0x02, "1"), (0x20, 0x39, "Space"), (0xC0, 0x27, "OEM_3 (ñ en ES)"),
                                                          (0xBD, 0x0C, "OEM_MINUS"), (0x0D, 0x1C, "Enter"), (0x1B, 0x01, "Esc") })
                    sb.AppendLine($"{label,-18} -> [{KeyText.ToText(vk, scan) ?? "null"}]");
                System.IO.File.WriteAllText(Arg("--out") ?? "keytext.txt", sb.ToString(), new System.Text.UTF8Encoding(false));
                return 0;
            }
            if (Arg("--backdrop") is string bdOut)
            {
                // Diagnostics: capture + blur a 600 px square at the cursor, as the glass theme does.
                Native.GetCursorPos(out var cp);
                var sw = Stopwatch.StartNew();
                var img = Backdrop.Capture(cp.X - 300, cp.Y - 300, 600, 600, Theme.Get("glass"));
                long ms = sw.ElapsedMilliseconds;
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
                using (var f = System.IO.File.Create(bdOut)) enc.Save(f);
                System.IO.File.WriteAllText(bdOut + ".txt", $"{img.PixelWidth}x{img.PixelHeight} in {ms} ms");
                return 0;
            }
            if (Arg("--search") is string q)
            {
                // Diagnostics: print the ranking for a query (UTF-8, one hit per line).
                var idx = SceneRenderer.LoadIndex("es", Arg("--catalog"));
                if (Arg("--recent") is string rf) idx.Recent = new RecentStore(rf);
                var sb = new System.Text.StringBuilder();
                void Print() { foreach (var h in idx.Query(q, 8, true, true, true)) sb.AppendLine($"{h.Score,4}  {h.Kind,-8} {h.Entry.Label}  ·  {h.Sub}"); }
                Print();
                // --use N: pretend the N-th result was run, then rank again (recency boost check)
                if (Arg("--use") is string un && int.TryParse(un, out int n) && idx.Recent != null)
                {
                    var hits = idx.Query(q, 8, true, true, true);
                    if (n < hits.Count) { idx.Recent.Add(hits[n].Entry); sb.AppendLine("-- after running: " + hits[n].Entry.Label); Print(); }
                }
                System.IO.File.WriteAllText(Arg("--out") ?? "search.txt", sb.ToString(), new System.Text.UTF8Encoding(false));
                return 0;
            }
            if (Arg("--ec-search") is string ecq)
            {
                // Diagnostics (EffectCraft beta): the search ranking for a query with the bundled menus,
                // as the wheel shows it; --recent file and --use N work as with --search.
                var ecCfg = Config.Parse(EffectCraftLink.DefaultJson(), "es");
                var rec = Arg("--recent") is string erf ? new RecentStore(erf) : null;
                var sb = new System.Text.StringBuilder();
                void Print() { foreach (var h in EffectCraftSearch.Query(ecq, 8, ecCfg, rec)) sb.AppendLine($"{h.Score,4}  {h.Kind,-7} {h.Entry.Label}  ·  {h.Sub}  [{h.Entry.Raw.Str("cmd", "")}]"); }
                Print();
                if (Arg("--use") is string un && int.TryParse(un, out int n) && rec != null)
                {
                    var hits = EffectCraftSearch.Query(ecq, 8, ecCfg, rec);
                    if (n < hits.Count) { rec.Add(hits[n].Entry); sb.AppendLine("-- after running: " + hits[n].Entry.Label); Print(); }
                }
                System.IO.File.WriteAllText(Arg("--out") ?? "ec-search.txt", sb.ToString(), new System.Text.UTF8Encoding(false));
                return 0;
            }
            if (Arg("--ec-probe") is string probeOut)
            {
                // Diagnostics (EffectCraft beta): connect to its control port, print the context chain,
                // check that every command of the bundled menus exists, and optionally run one (--ec-run id).
                System.IO.File.WriteAllText(probeOut, EffectCraftProbe.Run(Arg("--ec-port"), Arg("--ec-run")), new System.Text.UTF8Encoding(false));
                return 0;
            }
            if (args.Contains("--uninstall"))
            {
                System.Windows.Forms.Application.EnableVisualStyles();
                return Uninstall.Run(args);
            }
            using (var mutex = new Mutex(true, @"Local\OrbitIt.Singleton", out bool first))
            {
                if (!first) return 0;
                bool anyApp = args.Contains("--any");
                bool fromAe = args.Contains("--from-ae");
                Log.Info($"OrbitIt {Version} starting ({string.Join(" ", args)})");

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Error("unhandled", e.Exception); e.Handled = true; };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Error("fatal", e.ExceptionObject as Exception);

                Controller ctl = null;
                Tray tray = null;
                app.Startup += (s, e) =>
                {
                    ctl = new Controller(anyApp, args.Contains("--allow-injected"), args.Contains("--debug"));
                    tray = new Tray(ctl, () => app.Shutdown());
                    ctl.Tray = tray;
                    if (EffectCraftLink.Wanted() && EffectCraftLink.InstalledCopy() && EffectCraftLink.ClaimAutoStart() && tray.EnableStartup())
                        Log.Info("effectcraft: Start with Windows turned on, so OrbitIt is there when EffectCraft opens");
                    if (fromAe) WatchAfterEffects(app);
                    tray.FixStartupPath();
                    if (args.Contains("--demo"))
                    {
                        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                        t.Tick += (_, __) => { t.Stop(); ctl.Demo(); };
                        t.Start();
                    }
                };
                app.Exit += (s, e) =>
                {
                    ctl?.Shutdown();
                    tray?.Dispose();
                    Log.Info("OrbitIt exiting");
                };
                app.Run();
            }
            return 0;
        }

        /// When launched by the AE extension, quit a little after the last AE instance closes.
        static void WatchAfterEffects(Application app)
        {
            int misses = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            t.Tick += (s, e) =>
            {
                // EffectCraft (beta) uses the same OrbitIt: stay while it is open, and stay in the tray
                // if it is installed, so it is recognized whenever it opens (like After Effects)
                misses = !AeFocus.AeRunning() && !EffectCraftLink.IsRunning() && !EffectCraftLink.Wanted() ? misses + 1 : 0;
                if (misses >= 2) app.Shutdown();
            };
            t.Start();
        }
    }
}
