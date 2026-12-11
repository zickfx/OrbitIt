using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;

namespace OrbitIt
{
    /// Gesture state machine: hotkey → context → ring → selection → run in AE.
    class Controller
    {
        enum State { Idle, Pending, Holding, Sticky }

        class Level
        {
            public List<MenuEntry> Items;
            public string Title, Subtitle;
            public Color? Color;
            public int CX, CY;
            public List<MenuEntry> Outer;   // ambient outer ring (top level only; the alignment wheel's extras)
            public MenuEntry Center;        // the centre as a button (alignment wheel)
            public bool Align;              // the alignment wheel
        }

        Config _cfg;
        string _lang;
        readonly bool _anyApp;
        readonly InputHook _hook;
        readonly Bridge _bridge;
        readonly OverlayWindow _win;
        readonly RadialView _view;
        readonly ConfigWatcher _watcher;
        readonly DispatcherTimer _tick;
        public Tray Tray;

        State _state = State.Idle;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        double _downAt, _hoverSince;
        int _downX, _downY, _lastHover = -1;
        Zone _lastZone = Zone.None;
        bool _releasedEarly, _demo;
        Level _cur;
        readonly Stack<Level> _stack = new Stack<Level>();
        readonly SearchIndex _search = new SearchIndex();
        readonly RecentStore _recent = new RecentStore();
        // logbook + secrets (App › Bitácora in the panel): decorative only, never touch AE
        readonly Bitacora _book = new Bitacora();
        string _updVersion = ""; bool _updUrgent;   // from the bridge: a newer (or replacement) version waiting
        double _orbitAcc, _orbitPrev = double.NaN;   // pointer turns around the wheel this time
        bool _searchedNow;
        // EffectCraft (beta) keeps its own Recent: its commands mean nothing to After Effects
        readonly RecentStore _ecRecent = new RecentStore(System.IO.Path.Combine(Log.Dir, "recent-effectcraft.json"));
        string _query = "";
        int _caret, _anchor;   // search box: caret and selection anchor (the selection lies between them)

        // Pages the mouse wheel steps through: every preset (active first), then "Recent".
        class Page { public string Name; public PresetPage Preset; public bool Recent; }
        List<Page> _pages = new List<Page>();
        int _page;
        IEnumerable<string> _chain;
        string _ctxTitle;
        List<MenuEntry> _dock = new List<MenuEntry>();
        double _wheelAcc, _wheelAt;

        public Config Config => _cfg;
        public EffectCraftLink EffectCraft => _ec;

        // EffectCraft (beta): its own link, menus and watcher; _inEc while the open menu belongs to it
        EffectCraftLink _ec;
        Config _ecCfg;
        ConfigWatcher _ecWatcher;
        bool _inEc;
        bool HostConnected => _inEc ? _ec?.Connected == true : _bridge.Connected;
        public Bridge Bridge => _bridge;
        public string Lang => _lang;

        public Controller(bool anyApp, bool allowInjected = false, bool debug = false)
        {
            _anyApp = anyApp;
            _lang = EffectiveLang(); RadialView.SetTextLang(_lang);
            _cfg = LoadConfigSafe() ?? Config.Parse(Config.DefaultJson(), _lang);

            _win = new OverlayWindow();
            _view = _win.View;
            ApplyAppearance();
            _win.Show();

            _hook = new InputHook { AnyApp = anyApp, AllowInjected = allowInjected, Debug = debug, MenuOpen = () => _state == State.Holding || _state == State.Sticky };
            _argInjected = allowInjected; _argDebug = debug;
            ConfigureHook();
            _hook.HotkeyDown += OnHotkeyDown;
            _hook.HotkeyUp += OnHotkeyUp;
            _hook.MouseMove += OnMouseMove;
            _hook.Button += OnButton;
            _hook.KeyDown += OnKey;
            _hook.Wheel += OnWheel;
            _search.Recent = _recent;

            _search.SetOwn(_cfg);
            _bridge = new Bridge(_cfg.Port, Dispatcher.CurrentDispatcher);
            _bridge.Message += msg =>
            {
                if (msg.Str("t") == "progress") { OnProgress(msg); return; }
                if (msg.Str("t") == "updateState") { _updVersion = msg.Str("version") ?? ""; _updUrgent = msg.Bool("revoked"); return; }
                if (msg.Str("t") == "notice") { if (!IsOpen && msg.Str("msg") is string n && n.Length > 0) Toast(n, msg.Bool("error"), msg.Bool("busy")); return; }
                if (msg.Str("t") != "catalog") return;
                _search.SetCatalog(msg.Arr("items"), _lang, msg.Obj("ek"));
                EkLive = _search.EditkitAlt;
                EkNames = _search.EditkitNames;
                FillEditkitGroups();
                Log.Info("search catalog: " + _search.CatalogCount + " entries");
            };
            _bridge.ConnectionChanged += connected =>
            {
                if (connected && _bridge.Lang.Length >= 2)
                {
                    _aeLang = _bridge.Lang;
                    if (EffectiveLang() != _lang) Reload();
                }
                Tray?.Refresh();
            };
            _bridge.ElevationMismatch += OnElevationMismatch;
            try { _bridge.Start(); }
            catch (Exception ex) { Log.Error("bridge start", ex); }

            _watcher = new ConfigWatcher();
            _watcher.Changed += Reload;

            var ecSet = EffectCraftLink.Settings();
            _ec = new EffectCraftLink(ecSet.port);
            _ecCfg = EffectCraftLink.LoadConfig(_lang);
            AeFocus.EffectCraft = _ec;
            var ui = Dispatcher.CurrentDispatcher;
            _ec.ConnectionChanged += c => ui.BeginInvoke(new Action(() => Tray?.Refresh()));
            _hook.UserInput += _ec.NoteInput;
            _ec.NoPort += () => ui.BeginInvoke(new Action(() => Toast(EffectCraftLink.T("restartNeeded", _lang), true)));
            // EffectCraft can't start OrbitIt: its own panel and startup check say how (see EffectCraftPanel)
            if (EffectCraftLink.Wanted())
            {
                EffectCraftPanel.Start(this, _ec, ui);
                EffectCraftPanel.Install(_lang);
                EffectCraftLink.EnsureStartMenuShortcut();
            }
            Uninstall.Register();   // Settings › Apps › OrbitIt › Uninstall
            // like After Effects: EffectCraft is recognized however it is opened (see SyncControlEnv)
            EffectCraftLink.SyncControlEnv(ecSet.enabled, ecSet.port, ecSet.exe);
            if (ecSet.enabled) _ec.Start();
            _ecWatcher = new ConfigWatcher(Path.GetFileName(EffectCraftLink.ConfigPath));
            _ecWatcher.Changed += Reload;

            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _tick.Tick += OnTick;
        }

        bool _argInjected, _argDebug;
        void ConfigureHook()
        {
            _hook.Configure(_cfg);
            _hook.AllowInjected = _argInjected || _cfg.DevAllowInjected;
            _hook.Debug = _argDebug || _cfg.DevDebug;
        }

        Config LoadConfigSafe()
        {
            try { return Config.Load(_lang); }
            catch (Exception ex) { Log.Error("config load", ex); return null; }
        }

        /// The panel's choice (Ajustes › Idioma) when there is one; else After Effects' language; else Windows'.
        string EffectiveLang()
        {
            var manual = Config.PeekUiLang();
            if (manual.Length > 0) return Locale.Normalize(manual);
            if (!string.IsNullOrEmpty(_aeLang)) return Locale.Normalize(_aeLang);
            return Locale.Normalize(CultureInfo.CurrentUICulture.Name);
        }
        string _aeLang;

        public void Reload()
        {
            _lang = EffectiveLang(); RadialView.SetTextLang(_lang);
            var c = LoadConfigSafe();
            if (c == null) { Toast(S("app.configInvalid"), true); return; }
            _cfg = c;
            FillEditkitGroups();
            _search.SetOwn(_cfg);
            ConfigureHook();
            ApplyAppearance();
            _ecCfg = EffectCraftLink.LoadConfig(_lang) ?? _ecCfg;
            EffectCraftLink.RefreshActive();
            if (EffectCraftLink.Wanted()) EffectCraftPanel.Install(_lang);
            Log.Info("config reloaded (preset " + _cfg.ActivePreset + ")");
        }

        void ApplyAppearance()
        {
            _view.Accent = _cfg.Accent;
            _view.ShowLabels = _cfg.Labels;
            _view.ListSearch = _cfg.SearchList;
            _view.FlipDur = _cfg.FlipMs;
            _view.Theme = Theme.Build(_cfg.Theme, _cfg.ThemeSettings);
            _view.SetStrings(S("app.back"), S("app.aeNotConnected"));
        }

        public string S(string key) => Locale.T(key, _lang);
        double Now => _clock.Elapsed.TotalMilliseconds;
        bool IsOpen => _state == State.Holding || _state == State.Sticky;
        double DeadRadius => RadialView.RIn * _cfg.DeadZone;

        // --- hotkey -----------------------------------------------------------------------------
        /// After Effects was opened as administrator while this OrbitIt (started with Windows or by
        /// EffectCraft) wasn't: Windows doesn't let it see the keys there. Quitting lets that After
        /// Effects start a new OrbitIt, which inherits its rights. Only once in a while, in case it
        /// doesn't help; then the user is told what to do.
        void OnElevationMismatch()
        {
            string mark = System.IO.Path.Combine(Log.Dir, "elevated-restart");
            bool recent = false;
            try { recent = System.IO.File.Exists(mark) && (DateTime.UtcNow - System.IO.File.GetLastWriteTimeUtc(mark)).TotalMinutes < 10; } catch { }
            if (!recent)
            {
                try { System.IO.File.WriteAllText(mark, DateTime.UtcNow.ToString("o")); } catch { }
                Log.Info("elevation: quitting so After Effects starts an OrbitIt with its rights");
                System.Windows.Application.Current?.Shutdown();
                return;
            }
            Toast(S("app.aeElevated"), true);
        }

        /// One error while opening (a bad item, a view glitch) must not leave the state stuck in Pending:
        /// every later press would be ignored until OrbitIt restarts.
        async void OnHotkeyDown()
        {
            try { await OpenFromHotkey(); }
            catch (Exception ex)
            {
                Log.Error("open wheel", ex);
                try { _view.Close(Zone.None, -1); } catch { }
                try { _tick.Stop(); _stack.Clear(); } catch { }
                _state = State.Idle;
            }
        }

        async System.Threading.Tasks.Task OpenFromHotkey()
        {
            if (IsOpen) { Close(); return; }
            if (_state != State.Idle) return;
            _state = State.Pending;
            _releasedEarly = false;
            _demo = false;
            _downAt = Now;
            Native.GetCursorPos(out var p);
            _downX = p.X; _downY = p.Y;

            IEnumerable<string> chain = null;
            string title = null;
            bool ecFromCache = false;
            _inEc = AeFocus.Host == "effectcraft";
            if (_inEc)
            {
                // EffectCraft (beta): the focused panel and selection from its control port
                // the prefetched context (kept fresh while EffectCraft is in front) opens the wheel at once,
                // but only if it was asked for after the last click/key: right after a new selection the
                // wheel waits for the answer instead of showing the previous context for an instant
                var cached = _ec.FreshForTab(_ec.FreshMs);
                ecFromCache = cached != null && !cached.Typing && !cached.Dialog;
                EffectCraftLink.Context ctx = ecFromCache ? cached : null;
                if (ctx == null)
                {
                    int wait = Math.Min(1500, _ec.VerifyMs);
                    var pending = _ec.PendingForTab();
                    if (pending != null && await System.Threading.Tasks.Task.WhenAny(pending, System.Threading.Tasks.Task.Delay(wait)) == pending) ctx = pending.Result;
                    if (ctx == null) ctx = await _ec.GetContext(wait);
                    if (ctx != null) Log.Info($"effectcraft: context {string.Join(" > ", ctx.Chain)} (fresh after a click/key)");
                }
                if (ecFromCache) Log.Info($"effectcraft: context {string.Join(" > ", ctx.Chain)} (prefetched)");
                if (ctx == null) Log.Info("effectcraft: context request failed");
                else if (ctx.Typing || ctx.Dialog)
                {
                    // a text field has the keyboard (or a dialog is open): the key was EffectCraft's
                    if (_state == State.Pending)
                    {
                        _state = State.Idle;
                        if (ctx.Typing && !_cfg.HotCtrl && !_cfg.HotAlt && !_cfg.HotShift && _cfg.HotkeyMouse.Length == 0) _ec.ForwardKey(_cfg.HotkeyKey);
                        Log.Info("effectcraft: hotkey left to EffectCraft (" + (ctx.Typing ? "typing" : "dialog") + ")");
                    }
                    return;
                }
                chain = ctx?.Chain;
                _ctxLayers = ctx?.Layers ?? 1;
                _ctxMargin = -1;
            }
            else if (_bridge.Connected)
            {
                _bridge.SelectActive();   // with two After Effects open, the one in front
                var reply = await _bridge.Request(new Dictionary<string, object> { ["t"] = "ctx" }, 150);
                var data = reply?.Obj("data");
                chain = data?.Arr("chain")?.OfType<string>().ToList();
                title = data?.Str("title");
                _ctxLayers = data != null ? (int)data.Num("layers", 1) : 1;
                _ctxMargin = data != null ? data.Num("alignMargin", -1) : -1;
                if (reply == null) Log.Info("context request timed out");
            }
            if (_state != State.Pending) return;

            _chain = chain ?? new[] { "comp", "default" };
            _ctxTitle = title;
            _alignTarget = null;   // Comp / Selection follows the selection again each time
            BuildPages();
            ShowPage(0, _downX, _downY, false);
            _book.GoldenFound = () => { _view.Pulse(); Toast(S("app.goldenEgg"), false); };
            _book.ReloadIfWiped(); _book.Opened(); _book.CheckGolden();
            _orbitAcc = 0; _orbitPrev = double.NaN; _searchedNow = false;
            _win.CaptureBackdrop();
            _state = _releasedEarly ? State.Sticky : State.Holding;
            _tick.Start();
            if (ecFromCache) VerifyEffectCraftContext();
        }

        /// EffectCraft (beta): the wheel opened with the prefetched context; ask again and, if the
        /// selection had changed in the last instant, redraw it before the user picks anything.
        async void VerifyEffectCraftContext()
        {
            var opened = _chain?.ToList();
            var fresh = await _ec.GetContext(_ec.VerifyMs);
            if (fresh == null || !IsOpen || !_inEc || _stack.Count > 0 || _query.Length > 0 || _view.SubOpen || _view.Hovered != null) return;
            if (fresh.Typing)
            {
                // a text field had just taken the keyboard: the key was EffectCraft's after all
                Close();
                if (!_cfg.HotCtrl && !_cfg.HotAlt && !_cfg.HotShift && _cfg.HotkeyMouse.Length == 0) _ec.ForwardKey(_cfg.HotkeyKey);
                Log.Info("effectcraft: wheel closed, a text field has the keyboard");
                return;
            }
            if (opened != null && opened.SequenceEqual(fresh.Chain)) return;
            Log.Info("effectcraft: context corrected to " + string.Join(" > ", fresh.Chain));
            _chain = fresh.Chain;
            _ctxLayers = fresh.Layers;
            BuildPages();
            ShowPage(0, _downX, _downY, false);
        }

        void BuildPages()
        {
            var src = _inEc && _ecCfg != null ? _ecCfg : _cfg;
            _pages = src.Pages.Select(p => new Page { Name = p.Name, Preset = p }).ToList();
            if (_pages.Count == 0) _pages.Add(new Page { Name = src.ActivePreset, Preset = new PresetPage { Contexts = src.Contexts, Dock = src.Dock } });
            if (_cfg.RecentPage && RecentNow.Items.Count > 0) _pages.Add(new Page { Name = S("app.recent"), Recent = true });
            _page = 0;
        }

        void ShowPage(int index, int px, int py, bool turn)
        {
            _page = index;
            var page = _pages[index];
            _stack.Clear();
            if (page.Recent)
            {
                _dock = _pages[0].Preset.Dock;
                _cur = new Level { Items = RecentNow.Entries(8, _lang), Title = S("app.recent"), Subtitle = S("app.recentHint") };
            }
            else
            {
                _dock = page.Preset.Dock;
                var items = Config.Resolve(page.Preset.Contexts, _chain, out var ctxName);
                string title = string.IsNullOrEmpty(_ctxTitle) ? ContextTitle(ctxName) : _ctxTitle;
                // with several presets the subtitle names the page; otherwise the context
                string sub = _pages.Count(p => !p.Recent) > 1 ? page.Name : ContextTitle(ctxName);
                var outer = OuterRing(page.Preset.Contexts, ctxName, items, out var secondName);
                if (secondName != null && _pages.Count(p => !p.Recent) <= 1) sub = ContextTitle(ctxName) + " · " + ContextTitle(secondName);
                if (_inEc) sub = EffectCraftLink.T("beta", _lang);   // always says where it is, and that it's a beta
                _cur = new Level { Items = items, Title = title, Subtitle = sub == title ? "" : sub, Outer = outer };
            }
            ShowLevel(_cur, px, py);
            _view.SetPages(_pages.Count, index, _pages[_pages.Count - 1].Recent);
            if (turn) _view.TurnPage();
        }

        /// Wheel: pages while browsing, highlight while searching. High-resolution wheels send
        /// many small deltas — accumulate to one notch and rate-limit.
        void OnWheel(int delta)
        {
            if (!IsOpen) return;
            _wheelAcc += delta;
            if (Math.Abs(_wheelAcc) < 120 || Now - _wheelAt < 110) return;
            int dir = _wheelAcc > 0 ? -1 : 1;       // wheel down = next
            _wheelAcc = 0; _wheelAt = Now;
            if (_query.Length > 0) { _view.MoveHighlight(dir); return; }
            if (!_cfg.WheelPages || _pages.Count < 2) return;
            if (_state == State.Holding) _state = State.Sticky;
            ShowPage((_page + dir + _pages.Count) % _pages.Count, _cur.CX, _cur.CY, true);
        }

        void OnHotkeyUp()
        {
            if (_state == State.Pending) { _releasedEarly = true; return; }
            if (_state != State.Holding) return;
            // Default: releasing the hotkey never fires — the menu stays open and only a click runs.
            if (!_cfg.ReleaseRuns) { _state = State.Sticky; return; }
            var hovered = _view.Hovered;
            if (hovered != null) Activate(hovered, _view.HoverZone, _view.HoverIndex, true);
            else if (Now - _downAt < _cfg.TapMs || _stack.Count > 0 || _view.SubOpen) _state = State.Sticky;
            else Close();
        }

        public const string FavoritesKey = "favorites";

        /// The favourites of the page on screen (the first preset page on the Recent page).
        List<MenuEntry> Favorites()
        {
            var page = _pages.Count == 0 ? null : !_pages[_page].Recent ? _pages[_page] : _pages.FirstOrDefault(p => !p.Recent);
            if (page == null || !page.Preset.Contexts.TryGetValue(FavoritesKey, out var fav)) return new List<MenuEntry>();
            return fav.Where(e => e != null).ToList();
        }
        bool DigitsRunFavorites => _cfg.DigitsFavorites && _stack.Count == 0 && Favorites().Count > 0;

        /// Favourite number → the segment that shows it (outer ring, or the main ring when the
        /// same action is there).
        Dictionary<MenuEntry, int> FavoriteNumbers(Level lvl)
        {
            if (!_cfg.DigitsFavorites) return null;
            var favs = Favorites();
            if (favs.Count == 0) return null;
            var map = new Dictionary<MenuEntry, int>();
            for (int i = 0; i < favs.Count && i < 9; i++)
            {
                var shown = FindShown(lvl, favs[i], out _, out _);
                if (shown != null && !map.ContainsKey(shown)) map[shown] = i + 1;
            }
            return map;
        }

        MenuEntry FindShown(Level lvl, MenuEntry fav, out Zone zone, out int index)
        {
            zone = Zone.None; index = -1;
            if (lvl == null || fav == null) return null;
            if (lvl.Outer != null)
            {
                index = lvl.Outer.IndexOf(fav);
                if (index >= 0) { zone = Zone.Sub; return fav; }
            }
            string sig = Signature(fav);
            if (lvl.Items != null)
            {
                index = lvl.Items.FindIndex(x => x == fav || (x != null && Signature(x) == sig));
                if (index >= 0) { zone = Zone.Main; return lvl.Items[index]; }
            }
            index = -1;
            return null;
        }

        /// Digit n with the menu open: runs favourite n (or opens it, if it's a folder).
        void RunFavorite(int n)
        {
            var favs = Favorites();
            if (n < 0 || n >= favs.Count) return;
            var fav = favs[n];
            if (_state == State.Holding) _state = State.Sticky;   // releasing the hotkey must not fire as well
            var shown = FindShown(_cur, fav, out var zone, out int index);
            if (shown != null && !(zone == Zone.Sub && _view.SubOpen)) { Activate(shown, zone, index, false); return; }
            if (fav.IsFolder) EnterFolder(fav);
            else Run(fav, Zone.None, -1);
        }
        const int OuterMax = 14;

        /// Ambient outer ring: the next context of the chain that adds something (keyframes under a
        /// property, the layer under a text layer…), then a gap, then the user's favourites.
        /// Anything past OuterMax goes into a "More" folder.
        List<MenuEntry> OuterRing(Dictionary<string, List<MenuEntry>> contexts, string primary, List<MenuEntry> primaryItems, out string secondName)
        {
            secondName = null;
            var outer = new List<MenuEntry>();
            if (_chain == null) return outer;
            var seen = new HashSet<string>((primaryItems ?? new List<MenuEntry>()).Select(Signature));
            string Family(string k) => k.StartsWith("prop") ? "prop" : k.StartsWith("project") ? "project" : k;
            var chain = _chain.ToList();
            int start = chain.IndexOf(primary);
            if (start >= 0)
                for (int i = start + 1; i < chain.Count; i++)
                {
                    string k = chain[i];
                    if (k == "default" || k == FavoritesKey || Family(k) == Family(primary)) continue;
                    if (k == "comp" && primary != "viewer.comp") continue;     // the comp menu is always one step away
                    if (k == "project" && !primary.StartsWith("project.")) continue;
                    if (!contexts.TryGetValue(k, out var list) || list.Count == 0) continue;
                    var fresh = list.Where(e => !seen.Contains(Signature(e))).ToList();
                    if (fresh.Count == 0) continue;
                    outer.AddRange(fresh);
                    secondName = k;
                    break;
                }
            if (contexts.TryGetValue(FavoritesKey, out var fav) && fav.Count > 0 && primary != FavoritesKey)
            {
                var favs = fav.Where(e => !seen.Contains(Signature(e))).ToList();
                if (outer.Count > 0 && favs.Count > 0) outer.Add(null);
                outer.AddRange(favs);
            }
            if (outer.Count > OuterMax)
            {
                var more = new MenuEntry { Id = "outer-more", Type = "folder", Icon = "ellipsis", Label = S("app.more") };
                more.Items = outer.Skip(OuterMax - 1).Where(e => e != null).ToList();
                outer = outer.Take(OuterMax - 1).ToList();
                if (outer.Count > 0 && outer[outer.Count - 1] == null) outer.RemoveAt(outer.Count - 1);
                outer.Add(more);
            }
            return outer;
        }

        /// What an entry does, so the same action isn't offered twice on both rings.
        static string Signature(MenuEntry e)
        {
            if (e == null) return "";
            var r = e.Raw;
            if (r == null) return e.Type + ":" + e.Id;
            string args = r.TryGetValue("args", out var a) && a is Dictionary<string, object> ad
                ? string.Join(",", ad.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + Convert.ToString(kv.Value, CultureInfo.InvariantCulture))) : "";
            switch (e.Type)
            {
                case "action": return "a:" + r.Str("action") + "(" + args + ")";
                case "command": return "c:" + (r.Str("ref") ?? Convert.ToString(r.TryGetValue("cmd", out var c) ? c : "", CultureInfo.InvariantCulture));
                case "effect": return "e:" + r.Str("matchName");
                case "align": return "al:" + r.Str("dir") + ":" + r.Str("mode") + ":" + r.Str("target");
                case "editkit": return "k:" + MiniJson.Serialize(r.Obj("entry"));
                case "preset": case "script": return e.Type + ":" + r.Str("path");
                default: return e.Type + ":" + e.Id;
            }
        }

        string ContextTitle(string ctx)
        {
            switch (ctx)
            {
                case "project": return S("app.ctx.project");
                case "comp": return S("app.ctx.comp");
                case "keys": return "Keyframes";
                case "default": return "OrbitIt";
                case FavoritesKey: return S("app.ctx.favorites");
                case "layers.multi": return S("app.ctx.layersMulti");
                case "layer.3d": return S("app.ctx.layer3d");
                case "layer.text": return S("app.ctx.text");
                case "layer.audio": return S("app.ctx.audio");
                case "layer.camera": return S("app.ctx.camera");
                case "viewer.comp": return S("app.ctx.viewer");
                case "viewer.layer": return S("app.ctx.viewerLayer");
                case "prop.position": return S("app.ctx.position");
                case "prop.scale": return S("app.ctx.scale");
                case "prop.rotation": return S("app.ctx.rotation");
                case "prop.opacity": return S("app.ctx.opacity");
                case "prop.anchor": return S("app.ctx.anchor");
                case "prop.text": return S("app.ctx.sourceText");
                case "prop.path": return S("app.ctx.path");
                case "prop.effect": return S("app.ctx.effect");
                case "project.comp": return S("app.ctx.compInProject");
                case "project.footage": return S("app.ctx.footage");
                case "project.solid": return S("app.ctx.solid");
                case "project.folder": return S("app.ctx.folder");
                case "project.multi": return S("app.ctx.items");
            }
            if (ctx.StartsWith("layer")) return S("app.ctx.layer");
            if (ctx.StartsWith("prop")) return S("app.ctx.property");
            if (ctx.StartsWith("project")) return S("app.ctx.project");
            if (ctx.StartsWith("viewer")) return S("app.ctx.viewer");
            return ctx;
        }

        // --- ring navigation --------------------------------------------------------------------
        void ShowLevel(Level lvl, int px, int py)
        {
            _win.PlaceAt(px, py, _cfg.Scale);
            lvl.CX = _win.CenterX; lvl.CY = _win.CenterY;
            _query = ""; _caret = _anchor = 0;
            _view.SetMenu(lvl.Items, lvl.Title, lvl.Subtitle, _stack.Count > 0, lvl.Color, !HostConnected, _dock, lvl.Outer, lvl.Center);
            _alignMode = AlignModeNow();
            _view.Describe = lvl.Align ? (Func<MenuEntry, string[]>)(x => DescribeAlign(x, _alignMode, _lang)) : null;
            _view.IconFor = lvl.Align ? (Func<MenuEntry, string>)(x => AlignIcon(x, _alignMode)) : null;
            _view.Unavailable = _search.EditkitIds != null ? (Func<MenuEntry, bool>)EkMissing : null;
            _lvlAlt = LevelHas(lvl, HasAlt); _lvlShift = LevelHas(lvl, HasShift);
            _view.AltHasAny = _lvlAlt || _lvlShift;
            _view.AltLabelFor = _view.AltHasAny ? (Func<MenuEntry, string>)ModLabelOf : null;
            _view.AltIconFor = _view.AltHasAny ? (Func<MenuEntry, string>)ModIconOf : null;
            _modAlt = _modShift = false; _view.AltActive = false;
            UpdateMods();
            _view.Numbers = _stack.Count == 0 ? FavoriteNumbers(lvl) : null;
            _view.DockNumbers = _cfg.DigitsDock;
            _view.RepeatLabel = _inEc || !_cfg.DigitsDock ? null : _lastRun?.Label;   // the numbers switch also hides the "0 ↻" hint
            _view.SearchHint = _cfg.SearchEnabled ? S("app.typeToSearch") : null;
            _view.UpdateHint = _updVersion.Length > 0 ? S(_updUrgent ? "app.updateUrgent" : "app.updateHint").Replace("%s", _updVersion) : null;
            _view.UpdateUrgent = _updUrgent;
            _lastZone = Zone.None; _lastHover = -1;
            Native.GetCursorPos(out var p);
            UpdatePointer(p.X, p.Y);
        }

        // --- alignment wheel --------------------------------------------------------------------
        // A folder with "view": "align" opens as a level of its own: the eight segments align to the
        // edge or corner they point at (top segment = top), the centre centres, the folder's own items
        // (centre H/V, Comp ⇄ Selection, repeat, margin, commands) and "Back" go on the outer ring.
        // The centre is a button here, so going back is the "Back" entry, Backspace or a right click.
        string _alignTarget;          // null: comp for one layer, selection for several
        string _alignMode = "position";
        int _ctxLayers = 1;
        double _ctxMargin = -1;       // the saved alignment margin (px), -1 when AE didn't say
        static readonly string[] AlignRing = { "t", "tr", "r", "br", "b", "bl", "l", "tl" };
        const string GridDirs = " t tr r br b bl l tl c ";

        void EnterAlign(MenuEntry folder)
        {
            _stack.Push(_cur);
            var lvl = new Level
            {
                Items = AlignItems(_lang), Center = AlignCenter(_lang), Align = true,
                Title = folder.Label, Color = folder.Color ?? _cur.Color,
                Outer = (folder.Items ?? new List<MenuEntry>()).Select(e => WithMargin(e, _ctxMargin)).Concat(new[] { BackEntry(_lang) }).ToList(),
            };
            lvl.Subtitle = TargetLabel();
            _cur = lvl;
            ShowLevel(lvl, _stack.Peek().CX, _stack.Peek().CY);
        }

        /// "Margin" shows the value it has now: "Margin · 12 px".
        public static MenuEntry WithMargin(MenuEntry e, double margin)
        {
            if (margin < 0 || e.Type != "align" || e.Raw == null || e.Raw.Str("dir") != "margin") return e;
            var c = (MenuEntry)e.MemberwiseCopy();
            c.Label = e.Label + " · " + Math.Round(margin, 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " px";
            c.Short = null;
            return c;
        }

        string EffectiveTarget() => _alignTarget ?? (_ctxLayers > 1 ? "selection" : "comp");
        string TargetLabel() => S(EffectiveTarget() == "selection" ? "app.align.toSelection" : "app.align.toComp");

        void ToggleAlignTarget()
        {
            _alignTarget = EffectiveTarget() == "selection" ? "comp" : "selection";
            if (_cur != null && _cur.Align) { _cur.Subtitle = TargetLabel(); _view.SetTitle(_cur.Title, _cur.Subtitle); }
        }

        public static string AlignModeNow() => Native.IsDown(0x12) ? "both" : Native.IsDown(0x10) ? "anchor" : "position";

        // --- Modifier variants -----------------------------------------------------------------
        // Actions whose behaviour changes when Alt or Shift is held at the click. While the wheel is
        // open and that key is down, each of these shows the short label (app.alt.<id> / app.shift.<id>)
        // and the icon of its alternative, the rest dim and the ring glows, so the result is predictable
        // before releasing. The behaviours live in jsx/host.jsx. Alt wins when both are held.
        public static readonly Dictionary<string, string> AltIcon = new Dictionary<string, string>
        {
            ["parentToNull"] = "boxes", ["alignLayers"] = "square-dashed", ["moveToPlayhead"] = "align-end-vertical",
            ["addMarker"] = "flag", ["matteToAbove"] = "contrast", ["explodeShapes"] = "trash-2",
            ["bakeExpression"] = "braces", ["batchRename"] = "search", ["clearExpression"] = "circle-off",
            ["compFromItems"] = "layout-grid", ["copyEase"] = "history", ["keysToPlayhead"] = "skip-forward",
            ["propSlider"] = "diff",
        };
        public static readonly Dictionary<string, string> ShiftIcon = new Dictionary<string, string>
        {
            ["staggerLayers"] = "arrow-up-narrow-wide", ["cascadeKeys"] = "trending-down",
        };
        // EDITKIT's own two-faced actions (QuickIt's CTRL_PAIR): the same thing with another setting.
        // With Alt OrbitIt shows the pair (app.alt.ek.<pair id>) and runs it instead.
        public static readonly Dictionary<string, (string Id, string Icon)> EkAlt = new Dictionary<string, (string, string)>
        {
            ["layer.adjustment"] = ("layer.adjustmentComp", "layers-3"), ["layer.parentNull"] = ("layer.parentNullSpan", "box"),
            ["comp.precompose"] = ("comp.precomposeAll", "layers"), ["layer.solid"] = ("layer.solidSel", "square-dashed"),
            ["layer.shape"] = ("layer.shapeSel", "square-dashed"), ["layer.text"] = ("layer.textSel", "square-dashed"),
            ["layer.camera"] = ("layer.cameraOne", "camera"), ["time.freeze"] = ("time.freezeIn", "snowflake"),
        };
        // What the installed EDITKIT publishes (its catalog's variants): wins over EkAlt, which stays for EDITKITs that don't.
        static Dictionary<string, string> EkLive;
        static Dictionary<string, (string Label, string Icon)> EkNames = new Dictionary<string, (string, string)>();
        /// The catalog id an EDITKIT entry runs ({"id": …}), or null.
        static string EkIdOf(MenuEntry e) => e != null && e.Type == "editkit" ? e.Raw?.Obj("entry")?.Str("id") : null;
        /// The id an EDITKIT entry runs with Alt, or null.
        static string EkPairOf(MenuEntry e)
        {
            var id = EkIdOf(e);
            if (id == null) return null;
            if (EkLive != null) return EkLive.TryGetValue(id, out var p) ? p : null;
            return EkAlt.TryGetValue(id, out var t) ? t.Id : null;
        }
        static bool EkHasAlt(MenuEntry e) => EkPairOf(e) != null;
        string EkAltLabel(MenuEntry e)
        {
            var pair = EkPairOf(e);
            var key = "app.alt.ek." + pair;
            var t = S(key);
            if (t != key && t.Length > 0) return t;
            return EkNames.TryGetValue(pair, out var n) && n.Label.Length > 0 ? n.Label : t;
        }
        static string EkAltIcon(MenuEntry e)
        {
            var id = EkIdOf(e); var pair = EkPairOf(e);
            if (id != null && EkAlt.TryGetValue(id, out var t) && t.Id == pair) return t.Icon;
            return EkNames.TryGetValue(pair, out var n) && n.Icon.Length > 0 ? n.Icon : e.Icon;
        }
        bool _modAlt, _modShift;   // which variant set the wheel is showing now
        /// The built-in action an entry runs ("parentToNull"…): the maps are keyed by it, not by the item's own id.
        static string ActOf(MenuEntry e) => e != null && e.Type == "action" ? e.Raw?.Str("action") : null;
        static bool Has(Dictionary<string, string> map, MenuEntry e) { var a = ActOf(e); return a != null && map.ContainsKey(a); }
        static bool HasAlt(MenuEntry e) => Has(AltIcon, e) || EkHasAlt(e);
        static bool HasShift(MenuEntry e) => Has(ShiftIcon, e);
        /// "alt", "shift" or null: the variant an entry shows with the keys held now.
        string ModOf(MenuEntry e) => _modAlt && HasAlt(e) ? "alt" : _modShift && HasShift(e) ? "shift" : null;
        string ModLabelOf(MenuEntry e)
        {
            var m = ModOf(e);
            if (m == null) return null;
            if (m == "alt" && EkHasAlt(e)) return EkAltLabel(e);
            return S("app." + m + "." + ActOf(e));
        }
        string ModIconOf(MenuEntry e)
        {
            var m = ModOf(e);
            if (m == null) return null;
            if (m == "alt" && EkHasAlt(e)) return EkAltIcon(e);
            return (m == "alt" ? AltIcon : ShiftIcon)[ActOf(e)];
        }
        /// The level, or a folder it unfolds on the outer ring, has an entry with that variant.
        static bool LevelHas(Level lvl, Func<MenuEntry, bool> has) =>
            lvl != null && !lvl.Align && lvl.Items != null &&
            lvl.Items.Any(it => has(it) || (it != null && it.IsFolder && it.Items != null && it.Items.Any(has)));
        bool _lvlAlt, _lvlShift;
        /// Which variants the entries on screen have (a level and its folders, or the search results).
        void SetVariants(IEnumerable<MenuEntry> items)
        {
            var list = (items ?? Enumerable.Empty<MenuEntry>()).ToList();
            bool Any(Func<MenuEntry, bool> has) => list.Any(it => has(it) || (it != null && it.IsFolder && it.Items != null && it.Items.Any(has)));
            _lvlAlt = Any(HasAlt); _lvlShift = Any(HasShift);
            _view.AltHasAny = _lvlAlt || _lvlShift;
            _view.AltLabelFor = _view.AltHasAny ? (Func<MenuEntry, string>)ModLabelOf : null;
            _view.AltIconFor = _view.AltHasAny ? (Func<MenuEntry, string>)ModIconOf : null;
            _modAlt = _modShift = false; _view.AltActive = false;
            UpdateMods();
            _view.Refresh();
        }
        /// Reads Alt/Shift and updates the wheel; true when something changed.
        bool UpdateMods()
        {
            if (_cur != null && _cur.Align)
            {
                var m = AlignModeNow();
                bool glow = m != "position";
                if (m == _alignMode && glow == _view.AltActive) return false;
                _alignMode = m; _view.AltActive = glow;
                if (Native.IsDown(0x12)) InputHook.MaskAlt();
                return true;
            }
            bool searching = _query.Length > 0;   // Shift types capitals while searching
            bool alt = _lvlAlt && Native.IsDown(0x12), shift = !alt && !searching && _lvlShift && Native.IsDown(0x10);
            if (alt == _modAlt && shift == _modShift) return false;
            _modAlt = alt; _modShift = shift;
            _view.AltActive = alt || shift;
            if (alt) InputHook.MaskAlt();
            return true;
        }

        static MenuEntry AlignEntry(string d, string lang)
        {
            string key = "app.align." + d, label = Locale.T(key, lang);
            return new MenuEntry
            {
                Id = "align-" + d, Type = "align", Icon = "align-" + d, Label = label, LabelKey = key, Short = Locale.Short(key, lang, label),
                Raw = new Dictionary<string, object> { ["id"] = "align-" + d, ["type"] = "align", ["dir"] = d, ["icon"] = "align-" + d, ["label"] = label },
            };
        }
        /// The eight segments, clockwise from the top (the ring draws item 0 at the top).
        public static List<MenuEntry> AlignItems(string lang) => AlignRing.Select(d => AlignEntry(d, lang)).ToList();
        public static MenuEntry AlignCenter(string lang) => AlignEntry("c", lang);
        public static MenuEntry BackEntry(string lang) => new MenuEntry { Id = "align-back", Type = "back", Icon = "arrow-left", Label = Locale.T("app.back", lang) };

        /// Centre text while an alignment entry is hovered: mode, name, keys.
        public static string[] DescribeAlign(MenuEntry e, string mode, string lang)
        {
            if (e == null || e.Type != "align") return null;
            string d = e.Raw?.Str("dir");
            if (d == null || (GridDirs.IndexOf(" " + d + " ", StringComparison.Ordinal) < 0 && d != "h" && d != "v")) return null;
            return new[] { Locale.T("app.align.mode." + mode, lang), e.Label, Locale.T("app.align.hint", lang) };
        }
        /// With Shift (anchor) or Alt (both) the grid entries show what they will do.
        public static string AlignIcon(MenuEntry e, string mode)
        {
            if (e == null || e.Type != "align" || mode == "position") return null;
            string d = e.Raw?.Str("dir");
            if (d == null || GridDirs.IndexOf(" " + d + " ", StringComparison.Ordinal) < 0) return null;
            return (mode == "anchor" ? "anchor-" : "both-") + d;
        }

        /// Replaces the main ring with a folder's contents (used for nested folders and the dock),
        /// keeping the menu where it is.
        // --- EDITKIT live folders and missing actions -----------------------------------------
        /// Folders with "ekGroup" (an id prefix, e.g. "ease.preset.") take their items from EDITKIT's catalog,
        /// so they always match what the user has in EDITKIT (their own EaseIt presets). Without a catalog
        /// they keep the items saved in the config.
        void FillEditkitGroups()
        {
            if (_cfg == null) return;
            void Walk(List<MenuEntry> items)
            {
                if (items == null) return;
                foreach (var e in items)
                {
                    if (e == null || !e.IsFolder) continue;
                    if (e.Raw?.Str("ekGroup") is string g && g.Length > 0)
                    {
                        var live = _search.EditkitGroup(g);
                        foreach (var x in live) x.Icon = e.Icon;   // the catalog has no icon for them
                        if (live.Count > 0) e.Items = live.Count > 12 ? live.GetRange(0, 12) : live;
                    }
                    else Walk(e.Items);
                }
            }
            foreach (var page in _cfg.Pages) foreach (var kv in page.Contexts) Walk(kv.Value);
            foreach (var kv in _cfg.Contexts) Walk(kv.Value);
        }

        /// An EDITKIT action the installed EDITKIT doesn't list any more (renamed or removed): it's dimmed and
        /// says so instead of failing in EDITKIT. Unknown while EDITKIT never sent its catalog.
        bool EkMissing(MenuEntry e)
        {
            var ids = _search.EditkitIds;
            var id = EkIdOf(e);
            if (ids == null || id == null || ids.Contains(id)) return false;
            // renamed: EDITKIT runs the old id as the new one
            return !(_search.EditkitAliases.TryGetValue(id, out var now) && ids.Contains(now));
        }
        /// What to say about an EDITKIT action that isn't there any more: retired (and what to use instead) or just gone.
        string EkMissingText(MenuEntry e)
        {
            var id = EkIdOf(e);
            if (id != null && _search.EditkitRemoved.TryGetValue(id, out var rep))
            {
                if (rep.Length > 0 && _search.EditkitNames.TryGetValue(rep, out var n) && n.Label.Length > 0)
                    return S("app.ekRemovedUse").Replace("%s", e.Label ?? "").Replace("%r", n.Label);
                return S("app.ekRemoved").Replace("%s", e.Label ?? "");
            }
            return S("app.ekMissing").Replace("%s", e.Label ?? "");
        }

        void EnterFolder(MenuEntry folder)
        {
            _stack.Push(_cur);
            var lvl = new Level
            {
                Items = folder.Items,
                Title = folder.Label,
                Subtitle = _cur.Title,
                Color = folder.Color ?? _cur.Color,
            };
            _cur = lvl;
            ShowLevel(lvl, _stack.Peek().CX, _stack.Peek().CY);
        }

        void Back()
        {
            if (_query.Length > 0) { ClearSearch(); return; }
            if (!StepBack()) Close();
        }

        /// One level up (outer ring, then parent folder). False at the top: nothing to go back to.
        bool StepBack()
        {
            if (_view.SubOpen) { _view.CloseSub(); return true; }
            if (_stack.Count == 0) return false;
            _cur = _stack.Pop();
            ShowLevel(_cur, _cur.CX, _cur.CY);
            return true;
        }

        void Activate(MenuEntry e, Zone zone, int index, bool fromRelease)
        {
            if (e.Type == "back" || e.IsAlignWheel || (e.Type == "align" && e.Raw?.Str("dir") == "target"))
            {
                if (e.Type == "back") { if (!StepBack()) Close(); }
                else if (e.IsAlignWheel) EnterAlign(e);
                else ToggleAlignTarget();
                if (fromRelease) _state = State.Sticky;
                return;
            }
            if (e.IsFolder)
            {
                if (zone == Zone.Main)
                {
                    // A folder on the main ring unfolds as the outer ring; clicking it again folds it.
                    if (_view.SubParent == index && !fromRelease) _view.CloseSub();
                    else _view.OpenSub(index);
                }
                else if (zone == Zone.Sub && !_view.SubOpen) EnterFolder(e);   // folder on the ambient ring
                else if (zone == Zone.Sub)
                {
                    // Drill down: the open folder becomes the main ring, the nested one unfolds outside.
                    var parent = _view.ItemAt(_view.SubParent);
                    EnterFolder(parent);
                    _view.OpenSub(index);
                }
                else EnterFolder(e);
                if (fromRelease) _state = State.Sticky;
                return;
            }
            Run(e, zone, index);
        }

        public void Close()
        {
            if (IsOpen && !_demo) TrackAimless();
            _book.Save();
            _view.Close(Zone.None, -1);
            _state = State.Idle;
            _stack.Clear();
            _tick.Stop();
        }

        string _runningEditkit;   // label of the EDITKIT action in progress, for its progress notices

        /// True while Shift+digit runs a floating button: that Shift is not a modifier for the action.
        bool _shiftFromKey;

        /// The last entry run in After Effects: 0 with the wheel open runs it again.
        MenuEntry _lastRun;

        void RepeatLast()
        {
            if (_lastRun == null) { Close(); Toast(S("app.nothingToRepeat"), false); return; }
            _book.Repeated();
            Run(_lastRun, Zone.None, -1);
        }

        async void Run(MenuEntry e, Zone zone, int index)
        {
            bool noShift = _shiftFromKey;
            if (_inEc) { RunEffectCraft(e, zone, index); return; }
            _recent.Add(e);
            _view.Close(zone, index);
            _state = State.Idle;
            _stack.Clear();
            _tick.Stop();
            if (!_bridge.Connected)
            {
                Toast(S("app.aeNotConnectedLong"), true);
                return;
            }
            bool editkit = e.Type == "editkit";
            if (editkit && EkMissing(e)) { Toast(EkMissingText(e), true); return; }
            _lastRun = e;
            _book.Ran(); _book.Save(); _emptyCloses.Clear();
            // Anything that takes a moment gets a "working…" toast until it answers.
            bool answered = false;
            var busy = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(editkit ? 150 : 450) };
            busy.Tick += (s, a) =>
            {
                busy.Stop();
                if (answered || IsOpen) return;
                Toast(editkit ? S("app.editkitPrefix") + e.Label + "…" : S("app.working") + e.Label + "…", false, true);
            };
            busy.Start();
            if (editkit) _runningEditkit = e.Label;
            // EDITKIT now says when an action really ends (it gives up on its own after a while)
            var item = e.Raw;
            if (e.Type == "align" && item != null)
            {
                // alignment: the keys held at the click choose the mode (click = position, Shift = anchor, Alt = both),
                // the wheel says Comp or Selection, and the undo step is named after the entry
                item = new Dictionary<string, object>(item);
                if (!item.ContainsKey("mode")) item["mode"] = noShift ? (Native.IsDown(0x12) ? "both" : "position") : AlignModeNow();
                if (!item.ContainsKey("target")) item["target"] = EffectiveTarget();
                item["label"] = e.Label;
                if (Native.IsDown(0x12)) InputHook.MaskAlt();
            }
            // EDITKIT pair: Alt at the click runs the other face (what the wheel showed while Alt was held)
            if (editkit && item != null && EkHasAlt(e) && Native.IsDown(0x12))
            {
                item = new Dictionary<string, object>(item);
                var entry = new Dictionary<string, object>(item.Obj("entry")) { ["id"] = EkPairOf(e) };
                item["entry"] = entry;
                InputHook.MaskAlt();
            }
            if (noShift && item != null) { item = new Dictionary<string, object>(item); item["noShift"] = true; }
            var reply = await _bridge.Request(new Dictionary<string, object> { ["t"] = "run", ["item"] = item }, editkit ? 900000 : 30000);
            answered = true;
            if (editkit) _runningEditkit = null;
            busy.Stop();
            if (reply == null) { _view.EndBusyToast(); return; } // modal dialogs can legitimately block for a long time
            if (!reply.Bool("ok", true))
            {
                var msg = reply.Str("msg", S("app.failed"));
                Log.Info("run failed: " + e.Label + " → " + msg);
                Toast(msg, true);
            }
            else if (reply.Str("msg") is string info && info.Length > 0) Toast(info, false);
            else if (editkit) Toast(S("app.done") + e.Label, false);
            else _view.EndBusyToast();
        }

        /// EffectCraft (beta): entries {"type":"effectcraft","cmd":"…","params":{…}} run as menu commands.
        /// Recent of the app the wheel is open in.
        RecentStore RecentNow => _inEc ? _ecRecent : _recent;

        async void RunEffectCraft(MenuEntry e, Zone zone, int index)
        {
            if (e.Type == "effectcraft") _ecRecent.Add(e);
            _view.Close(zone, index);
            _state = State.Idle;
            _stack.Clear();
            _tick.Stop();
            if (!_ec.Connected) { Toast(EffectCraftLink.T("notConnected", _lang), true); return; }
            if (e.Type != "effectcraft") { Log.Info("effectcraft: unsupported entry type " + e.Type); Toast(S("app.failed"), true); return; }
            bool answered = false;
            var busy = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            busy.Tick += (s, a) => { busy.Stop(); if (!answered && !IsOpen) Toast(S("app.working") + e.Label + "…", false, true); };
            busy.Start();
            var (ok, msg) = await _ec.Run(e.Raw, _ec.Last);
            answered = true;
            busy.Stop();
            if (ok) { _view.EndBusyToast(); return; }
            Log.Info("effectcraft: run failed: " + e.Label + " → " + (msg ?? "no answer"));
            Toast(msg ?? EffectCraftLink.T("noAnswer", _lang), true);
        }

        /// EDITKIT reports what it is doing while an action runs: show it in the "working…" notice.
        void OnProgress(Dictionary<string, object> msg)
        {
            if (IsOpen || _runningEditkit == null) return;
            var text = msg.Str("msg", "");
            if (text.Length == 0) return;
            double f = msg.TryGetValue("fraction", out var fo) && fo is double d ? d : -1;
            if (f >= 0 && f <= 1) text += $" ({Math.Round(f * 100)} %)";
            if (msg.Bool("error", false)) { Toast(text, true); return; }
            Toast(_runningEditkit + ": " + text, false, true);
        }

        public void Toast(string text, bool error, bool busy = false)
        {
            if (!IsOpen)
            {
                Native.GetCursorPos(out var p);
                if (!_view.Busy) _win.PlaceAt(p.X, p.Y, _cfg.Scale);
            }
            _view.ShowToast(text, error, busy);
        }

        public void EndBusyToast() => _view.EndBusyToast();

        /// Opens the menu from the tray for testing, in sticky mode.
        public void Demo()
        {
            if (IsOpen) Close();
            _demo = true;
            _inEc = false;
            Native.GetCursorPos(out var p);
            _downX = p.X; _downY = p.Y;
            _chain = new[] { "comp", "default" };
            _ctxTitle = null;
            BuildPages();
            ShowPage(0, p.X, p.Y, false);
            _win.CaptureBackdrop();
            _state = State.Sticky;
            _tick.Start();
        }

        // --- pointer / buttons / keys -----------------------------------------------------------
        void OnMouseMove(int x, int y)
        {
            if (!IsOpen) return;
            UpdatePointer(x, y);
        }

        void UpdatePointer(int x, int y)
        {
            double dx = (x - _win.CenterX) / _win.Unit, dy = (y - _win.CenterY) / _win.Unit;
            _view.SetPointer(dx, dy, DeadRadius);
            TrackOrbit(dx, dy);
            if (_view.HoverZone != _lastZone || _view.HoverIndex != _lastHover)
            {
                _lastZone = _view.HoverZone; _lastHover = _view.HoverIndex; _hoverSince = Now;
            }
        }

        // Secret w8: opening and closing the wheel five times in a row without running anything (within 30 s).
        readonly List<double> _emptyCloses = new List<double>();
        void TrackAimless()
        {
            double t = Now;
            _emptyCloses.RemoveAll(x => t - x > 30000);
            _emptyCloses.Add(t);
            if (_emptyCloses.Count >= 5) { _emptyCloses.Clear(); _book.Egg("w8"); }
        }

        /// Secret: three full turns of the pointer around the wheel (outside the hub) without picking anything.
        void TrackOrbit(double dx, double dy)
        {
            double r = Math.Sqrt(dx * dx + dy * dy);
            if (r < RadialView.RIn || r > RadialView.SubOut || _query.Length > 0) { _orbitPrev = double.NaN; return; }
            double a = Math.Atan2(dy, dx);
            if (!double.IsNaN(_orbitPrev))
            {
                double d = a - _orbitPrev;
                if (d > Math.PI) d -= 2 * Math.PI; else if (d < -Math.PI) d += 2 * Math.PI;
                if (Math.Sign(d) != Math.Sign(_orbitAcc) && Math.Abs(d) > 0.02) _orbitAcc = 0;   // changed direction: start over
                _orbitAcc += d;
                if (Math.Abs(_orbitAcc) >= 6 * Math.PI) { _orbitAcc = 0; _view.Pulse(); _book.Egg("w3"); }
            }
            _orbitPrev = a;
        }

        void OnTick(object sender, EventArgs e)
        {
            if (!IsOpen) { _tick.Stop(); return; }
            // AE lost the foreground (alt-tab, another app): get out of the way.
            if (!_anyApp && !_demo && AeFocus.HostOf(Native.GetForegroundWindow()) != (_inEc ? "effectcraft" : "ae")) { Close(); return; }
            // Alt / Shift: the alignment wheel changes its icons and centre text, other wheels show the
            // alternative of each option that has one; either way the ring glows in the accent colour.
            if (UpdateMods()) _view.Refresh();

            // Optional: folders unfold after resting on them (off by default — clicks are explicit).
            if (_cfg.HoverOpen && _view.HoverZone == Zone.Main && Now - _hoverSince >= _cfg.FolderDwellMs)
            {
                var h = _view.Hovered;
                if (h != null && h.IsFolder) _view.OpenSub(_view.HoverIndex);
                else if (h != null && _view.SubOpen) _view.CloseSub();
            }
        }

        static bool IsAeForeground()
        {
            var hwnd = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(hwnd, out int pid);
            try { return AeFocus.IsAeName(Process.GetProcessById(pid).ProcessName); }
            catch { return false; }
        }

        void OnButton(Btn b, bool down, int x, int y)
        {
            if (!down) return;
            UpdatePointer(x, y);
            if (b == Btn.Left)
            {
                var h = _view.Hovered;
                // Only clicks on a segment/button act; a click outside the ring goes back or closes.
                if (h != null && _view.PointerOnItem) Activate(h, _view.HoverZone, _view.HoverIndex, false);
                else if (!_view.PointerOnPanel && !_view.PointerOnGap) Back();
            }
            else if (b == Btn.Right) Back();
        }

        void OnKey(int vk, int scan, bool repeat)
        {
            bool searching = _query.Length > 0;
            bool shift = Native.IsDown(0x10);
            bool ctrl = Native.IsDown(0x11) && !Native.IsDown(0x12);   // Ctrl+Alt is AltGr: it types
            int len = _query.Length;
            switch (vk)
            {
                case 0x1B: if (searching) ClearSearch(); else Close(); return;              // Esc
                case 0x08:                                                                   // Backspace
                    if (searching)
                    {
                        if (HasSel) Replace("");
                        else if (_caret > 0) { _anchor = ctrl ? WordLeft(_query, _caret) : _caret - 1; Replace(""); }
                    }
                    // Empty box: a fresh press steps back a level but never closes the menu, and
                    // holding the key after the text is gone does nothing.
                    else if (!repeat) StepBack();
                    return;
                case 0x2E:                                                                   // Delete
                    if (!searching) return;
                    if (HasSel) Replace("");
                    else if (_caret < len) { _anchor = ctrl ? WordRight(_query, _caret) : _caret + 1; Replace(""); }
                    return;
                case 0x0D:                                                                   // Enter
                {
                    if (repeat) return;
                    var e = _view.Searching ? _view.SearchSelected : _view.Hovered;
                    if (e != null) Activate(e, _view.Searching ? Zone.Main : _view.HoverZone, _view.Searching ? _view.SearchSelIndex : _view.HoverIndex, false);
                    return;
                }
                case 0x26: if (searching) _view.MoveHighlight(-1); return;                    // ↑ result
                case 0x28: if (searching) _view.MoveHighlight(1); return;                     // ↓ result
                case 0x25:                                                                   // ← caret
                    if (!searching) return;
                    if (HasSel && !shift) MoveCaret(SelStart, false);
                    else MoveCaret(ctrl ? WordLeft(_query, _caret) : _caret - 1, shift);
                    return;
                case 0x27:                                                                   // → caret
                    if (!searching) return;
                    if (HasSel && !shift) MoveCaret(SelEnd, false);
                    else MoveCaret(ctrl ? WordRight(_query, _caret) : _caret + 1, shift);
                    return;
                case 0x24: if (searching) MoveCaret(0, shift); return;                       // Home
                case 0x23: if (searching) MoveCaret(len, shift); return;                     // End
            }

            // Text-field shortcuts (Ctrl on Windows): select all, copy, cut, paste.
            if (ctrl)
            {
                switch (vk)
                {
                    case 0x41: if (searching) { _anchor = 0; MoveCaret(len, true); } return;  // Ctrl+A
                    case 0x43: if (HasSel) CopyText(Selected); return;                        // Ctrl+C
                    case 0x58: if (HasSel) { CopyText(Selected); Replace(""); } return;      // Ctrl+X
                    case 0x56: if (_cfg.SearchEnabled && !repeat) PasteText(); return;        // Ctrl+V
                }
                return; // other Ctrl combinations are not text
            }

            // Digits pick a segment until a search starts; afterwards they are just text.
            int digit = vk >= 0x31 && vk <= 0x39 ? vk - 0x31 : vk >= 0x61 && vk <= 0x69 ? vk - 0x61 : -1;
            // Shift+digit runs floating button n (the fixed actions under the ring), in any menu.
            if (digit >= 0 && !searching && Native.IsDown(0x10) && _cfg.DigitsDock && digit < _dock.Count)
            {
                if (repeat) return;
                if (_state == State.Holding) _state = State.Sticky;   // releasing the hotkey must not fire as well
                _shiftFromKey = true;      // Shift only picked the button: the action must not see it as a modifier
                try { Activate(_dock[digit], Zone.Dock, digit, false); } finally { _shiftFromKey = false; }
                return;
            }
            // 0 (top row or keypad) repeats the last action, from any menu.
            if ((vk == 0x30 || vk == 0x60) && !searching && !Native.IsDown(0x10) && !Native.IsDown(0x12) && !_inEc)   // Alt/AltGr+0 types
            {
                if (repeat) return;
                if (_state == State.Holding) _state = State.Sticky;   // releasing the hotkey must not fire as well
                RepeatLast();
                return;
            }
            if (digit >= 0 && !searching && !Native.IsDown(0x10))
            {
                if (_view.SubOpen)
                {
                    var e = _view.EntryAt(Zone.Sub, digit);
                    if (e != null) Activate(e, Zone.Sub, digit, false);
                }
                else if (DigitsRunFavorites) RunFavorite(digit);
                else if (digit < _view.Count) Activate(_view.ItemAt(digit), Zone.Main, digit, false);
                return;
            }

            if (!_cfg.SearchEnabled) return;
            var text = KeyText.ToText(vk, scan);
            if (string.IsNullOrEmpty(text) || (!searching && text.Trim().Length == 0)) return;
            if (_state == State.Holding) _state = State.Sticky; // releasing the hotkey must not fire
            Replace(text);
        }

        // --- search box editing -----------------------------------------------------------------
        bool HasSel => _caret != _anchor;
        int SelStart => Math.Min(_caret, _anchor);
        int SelEnd => Math.Max(_caret, _anchor);
        string Selected => _query.Substring(SelStart, SelEnd - SelStart);

        /// Types over the selection (or at the caret) and searches again.
        void Replace(string text)
        {
            int s = SelStart;
            _query = _query.Substring(0, s) + text + _query.Substring(SelEnd);
            _caret = _anchor = s + text.Length;
            UpdateSearch();
        }

        void MoveCaret(int to, bool extend)
        {
            _caret = Math.Max(0, Math.Min(to, _query.Length));
            if (!extend) _anchor = _caret;
            _view.SetCaret(_caret, _anchor);
        }

        static int WordLeft(string s, int i)
        {
            while (i > 0 && char.IsWhiteSpace(s[i - 1])) i--;
            while (i > 0 && !char.IsWhiteSpace(s[i - 1])) i--;
            return i;
        }

        static int WordRight(string s, int i)
        {
            while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        // The clipboard can be busy and WPF retries for a while: never inside the keyboard hook.
        void CopyText(string text)
        {
            _win.Dispatcher.BeginInvoke(new Action(() =>
            {
                try { System.Windows.Clipboard.SetText(text); } catch (Exception ex) { Log.Error("copy", ex); }
            }));
        }

        void PasteText()
        {
            _win.Dispatcher.BeginInvoke(new Action(() =>
            {
                string text = null;
                try { if (System.Windows.Clipboard.ContainsText()) text = System.Windows.Clipboard.GetText(); }
                catch (Exception ex) { Log.Error("paste", ex); }
                if (!IsOpen || string.IsNullOrEmpty(text)) return;
                // one line, no control characters, a sensible length
                text = new string(text.Split('\r', '\n')[0].Where(c => !char.IsControl(c)).ToArray());
                if (text.Length > 80) text = text.Substring(0, 80);
                if (_query.Length == 0) text = text.TrimStart();
                if (text.Length == 0) return;
                if (_state == State.Holding) _state = State.Sticky;
                Replace(text);
            }));
        }

        void UpdateSearch()
        {
            if (_query.Length == 0) { ClearSearch(); return; }
            var hits = _inEc ? EffectCraftSearch.Query(_query, 8, _ecCfg, _ecRecent)
                             : _search.Query(_query, 8, _cfg.SearchCommands, _cfg.SearchEffects, _cfg.SearchPresets, _cfg.SearchScripts);
            if (!_searchedNow) { _searchedNow = true; _book.Searched(); }
            string word = _query.Trim().ToLowerInvariant(), info = SearchInfo(hits.Count, _lang);
            if (Array.IndexOf(ThanksWords, word) >= 0) { info = "♥  " + info; _view.Pulse(); _book.Egg("w1"); }
            if (word == "orbit" || word == "orbitit") { _view.Spin(); _book.Egg("w2"); }
            if (Array.IndexOf(HelloWords, word) >= 0) { info = "✦  " + info; _view.Pulse(); _book.Egg("w11"); }
            _view.SetSearch(_query, hits.Select(h => h.Entry).ToList(), hits.Select(h => KindLabel(h.Kind, _lang)).ToList(), hits.Select(h => h.Sub ?? "").ToList(),
                            info);
            SetVariants(hits.Select(h => h.Entry));   // Alt relabels the results that have a variant, not the wheel behind them
            _view.SetCaret(_caret, _anchor);
        }

        static readonly string[] HelloWords = { "hola", "hello", "bonjour", "hallo", "ciao", "olá", "ola", "こんにちは", "안녕", "안녕하세요", "你好" };
        static readonly string[] ThanksWords = { "gracias", "thanks", "thank you", "zick", "merci", "danke", "grazie", "obrigado", "obrigada", "ありがとう", "감사합니다", "谢谢" };

        void ClearSearch()
        {
            _query = ""; _caret = _anchor = 0;
            _view.EndSearch(_cur?.Items);
            if (_cur != null && !_cur.Align) SetVariants(_cur.Items);
        }

        /// "3 results" under the search text (the test scenes use it too).
        public static string SearchInfo(int n, string lang) =>
            n == 0 ? Locale.T("app.noResults", lang) : n == 1 ? Locale.T("app.oneResult", lang) : n + Locale.T("app.results", lang);

        /// Heading of a kind of search result.
        public static string KindLabel(string kind, string lang)
        {
            switch (kind)
            {
                case "effect": return Locale.T("app.ctx.effect", lang);
                case "command": return Locale.T("app.kind.command", lang);
                case "preset": return Locale.T("app.kind.preset", lang);
                case "script": return Locale.T("app.kind.script", lang);
                case "jsx": return "JSX";
                case "editkit": return "EDITKIT";
                case "ecMenu": return EffectCraftLink.T("kindMenu", lang);
                case "ecMine": return EffectCraftLink.T("kindMine", lang);
                default: return Locale.T("app.kind.mine", lang);
            }
        }

        public void Shutdown()
        {
            _bridge.Stop();
            _hook.Dispose();
            _watcher.Dispose();
            _ecWatcher?.Dispose();
        }
    }
}
