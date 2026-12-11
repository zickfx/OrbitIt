using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Threading;

namespace OrbitIt
{
    public class MenuEntry
    {
        public string Id, Type, Icon, Label;
        public string LabelKey;            // locale key of the label, when it has one (for its "#short" text)
        public string Short;               // shorter label the wheel uses when Label doesn't fit, or null
        public Color? Color;
        public List<MenuEntry> Items = new List<MenuEntry>();
        public Dictionary<string, object> Raw;
        public string View;                // "align": a folder that opens as the alignment wheel
        public bool IsFolder => Type == "folder";
        public bool IsAlignWheel => IsFolder && View == "align";
        public object MemberwiseCopy() => MemberwiseClone();
    }

    /// One preset of the configuration: what the mouse wheel pages through.
    public class PresetPage
    {
        public string Name;
        public Dictionary<string, List<MenuEntry>> Contexts = new Dictionary<string, List<MenuEntry>>();
        public List<MenuEntry> Dock = new List<MenuEntry>();
    }

    public class Config
    {
        public string HotkeyKey = "Tab", HotkeyMouse = "";
        public bool HotCtrl, HotShift, HotAlt;
        public int TapMs = 250, FolderDwellMs = 250;
        public bool HoverOpen;           // open folders by hovering (off: click)
        public bool ReleaseRuns;         // releasing the hotkey runs the hovered item (off: menu stays open)
        public bool SearchList = true;    // search results as a list panel (off: on the ring)
        public int FlipMs = 260;          // ring <-> list turn length (list layout only)
        public bool SearchEnabled = true, SearchCommands = true, SearchEffects = true, SearchPresets = true, SearchScripts = true;
        public bool WheelPages = true, RecentPage = true;
        public bool DigitsFavorites = true;   // 1–9 run favourites (off: they pick ring segments)
        public bool DigitsDock = true;        // Shift+1–7 run the floating buttons (fixed actions)
        public double DeadZone = 0.55, Scale = 1.0;
        public Color Accent = Color.FromRgb(0xB9, 0xAC, 0xFF);   // ZickFX lavender
        public bool Labels = true;
        public string Theme = "minimal";   // minimal | glass | gradient | ae
        public Dictionary<string, object> ThemeSettings;   // user overrides for the active theme
        public int Port = 47321;
        public bool DevDebug, DevAllowInjected;
        public string ActivePreset = "Default";
        public Dictionary<string, List<MenuEntry>> Contexts = new Dictionary<string, List<MenuEntry>>();
        /// Floating quick buttons under the ring (folders are not allowed there).
        public List<MenuEntry> Dock = new List<MenuEntry>();
        /// All presets, the active one first.
        public List<PresetPage> Pages = new List<PresetPage>();

        public static string FilePath => Path.Combine(Log.Dir, "config.json");

        /// The extension's shared/default-config.json (the one the panel uses); the copy inside the exe
        /// only when that file is not there.
        public static string DefaultJson()
        {
            try
            {
                var dir = Locale.Dir != null ? Path.GetDirectoryName(Locale.Dir) : null;   // …/shared
                var f = dir != null ? Path.Combine(dir, "default-config.json") : null;
                if (f != null && File.Exists(f)) return SafeFile.Read(f);
            }
            catch (Exception ex) { Log.Error("default config", ex); }
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("default-config.json"))
            using (var r = new StreamReader(s))
                return r.ReadToEnd();
        }

        public static Config Load(string lang)
        {
            if (!File.Exists(FilePath))
            {
                Directory.CreateDirectory(Log.Dir);
                File.WriteAllText(FilePath, DefaultJson());
            }
            return Parse(SafeFile.Read(FilePath), lang);
        }

        public static Config Parse(string json, string lang)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            var c = new Config();
            var hk = root.Obj("hotkey");
            c.HotkeyKey = hk.Str("key", "Tab");
            c.HotkeyMouse = hk.Str("mouse", "");
            c.HotCtrl = hk.Bool("ctrl"); c.HotShift = hk.Bool("shift"); c.HotAlt = hk.Bool("alt");
            var b = root.Obj("behavior");
            c.TapMs = (int)b.Num("tapMs", 250);
            c.FolderDwellMs = (int)b.Num("folderDwellMs", 250);
            c.HoverOpen = b.Bool("hoverOpen", false);
            c.ReleaseRuns = b.Bool("releaseRuns", false);
            var sr = root.Obj("search");
            c.SearchEnabled = sr.Bool("enabled", true);
            c.SearchList = sr.Str("layout", "list") != "radial";
            c.FlipMs = (int)Math.Max(0, Math.Min(3000, sr.Num("flipMs", 260)));
            c.SearchCommands = sr.Bool("commands", true);
            c.SearchEffects = sr.Bool("effects", true);
            c.SearchPresets = sr.Bool("presets", true);
            c.SearchScripts = sr.Bool("scripts", true);
            c.WheelPages = b.Bool("wheelPages", true);
            c.RecentPage = b.Bool("recentPage", true);
            c.DigitsFavorites = b.Bool("digitsFavorites", true);
            c.DigitsDock = b.Bool("digitsDock", true);
            c.DeadZone = b.Num("deadZone", 0.55);
            var ap = root.Obj("appearance");
            c.Scale = Math.Max(0.6, Math.Min(2.0, ap.Num("scale", 1.0)));
            c.Accent = ParseColor(ap.Str("accent")) ?? c.Accent;
            c.Labels = ap.Bool("labels", true);
            c.Theme = ap.Str("theme", "minimal");
            c.ThemeSettings = ap.Obj("themeSettings")?.Obj(c.Theme);
            c.Port = (int)root.Obj("bridge").Num("port", 47321);
            c.ActivePreset = root.Str("activePreset", "Default");
            var dev = root.Obj("dev");
            c.DevDebug = dev.Bool("debug");
            c.DevAllowInjected = dev.Bool("allowInjected");

            var presets = root.Obj("presets");
            var preset = presets.Obj(c.ActivePreset);
            if (preset == null && presets != null)
                foreach (var kv in presets) { preset = kv.Value as Dictionary<string, object>; c.ActivePreset = kv.Key; break; }
            if (presets != null)
                foreach (var kv in presets)
                {
                    if (!(kv.Value is Dictionary<string, object> pd)) continue;
                    var page = ParsePage(kv.Key, pd, lang);
                    if (kv.Key == c.ActivePreset) c.Pages.Insert(0, page); else c.Pages.Add(page);
                }
            var active = c.Pages.FirstOrDefault() ?? new PresetPage { Name = c.ActivePreset };
            c.Contexts = active.Contexts;
            c.Dock = active.Dock;
            return c;
        }

        static PresetPage ParsePage(string name, Dictionary<string, object> preset, string lang)
        {
            var page = new PresetPage { Name = name };
            page.Dock = ParseItems(preset.Arr("dock"), lang).FindAll(e => !e.IsFolder);
            if (page.Dock.Count > 7) page.Dock.RemoveRange(7, page.Dock.Count - 7);
            var contexts = preset.Obj("contexts");
            if (contexts != null)
                foreach (var kv in contexts)
                    page.Contexts[kv.Key] = ParseItems(kv.Value as List<object>, lang);
            return page;
        }

        static List<MenuEntry> ParseItems(List<object> list, string lang)
        {
            var result = new List<MenuEntry>();
            if (list == null) return result;
            foreach (var o in list)
            {
                if (!(o is Dictionary<string, object> d)) continue;
                if (d.Bool("hidden")) continue;
                var label = Locale.Label(d.TryGetValue("label", out var l) ? l : null, lang, out var labelKey);
                var e = new MenuEntry
                {
                    Raw = d,
                    Id = d.Str("id", Guid.NewGuid().ToString("N")),
                    Type = d.Str("type", "action"),
                    Icon = d.Str("icon", ""),
                    Label = label,
                    LabelKey = labelKey,
                    Short = Locale.Short(labelKey, lang, label),
                    Color = ParseColor(d.Str("color")),
                    View = d.Str("view", ""),
                };
                if (e.IsFolder) e.Items = ParseItems(d.Arr("items"), lang);
                result.Add(e);
            }
            return result;
        }

        public static string ResolveLabel(object label, string lang) => Locale.Label(label, lang);

        /// The panel's language choice (config.json › ui.lang): a code, or "auto"/"" to follow After Effects.
        public static string PeekUiLang()
        {
            try
            {
                if (!File.Exists(FilePath)) return "";
                var root = MiniJson.Parse(SafeFile.Read(FilePath)) as Dictionary<string, object>;
                var v = root?.Obj("ui")?.Str("lang", "") ?? "";
                return v == "auto" ? "" : v;
            }
            catch { return ""; }
        }

        /// Context chain from the host, most specific first; returns the first menu defined.
        public List<MenuEntry> Resolve(IEnumerable<string> chain, out string contextName) => Resolve(Contexts, chain, out contextName);

        public static List<MenuEntry> Resolve(Dictionary<string, List<MenuEntry>> Contexts, IEnumerable<string> chain, out string contextName)
        {
            if (chain != null)
                foreach (var k in chain)
                    if (Contexts.TryGetValue(k, out var items) && items.Count > 0) { contextName = k; return items; }
            foreach (var k in new[] { "default", "comp", "project" })
                if (Contexts.TryGetValue(k, out var items) && items.Count > 0) { contextName = k; return items; }
            contextName = "";
            return new List<MenuEntry>();
        }

        public static Color? ParseColor(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;
            hex = hex.TrimStart('#');
            if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, null, out var v))
                return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return null;
        }
    }

    /// Watches config.json and raises Changed (debounced, on the UI thread).
    class ConfigWatcher : IDisposable
    {
        readonly FileSystemWatcher _w;
        readonly DispatcherTimer _debounce;
        public event Action Changed;

        public ConfigWatcher(string file = "config.json")
        {
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); Changed?.Invoke(); };
            Directory.CreateDirectory(Log.Dir);
            _w = new FileSystemWatcher(Log.Dir, file)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            FileSystemEventHandler h = (s, e) => _debounce.Dispatcher.BeginInvoke(new Action(() => { _debounce.Stop(); _debounce.Start(); }));
            _w.Changed += h; _w.Created += h;
            _w.Renamed += (s, e) => h(s, null);
        }

        public void Dispose() => _w.Dispose();
    }
}
