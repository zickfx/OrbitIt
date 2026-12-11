using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace OrbitIt
{
    /// EffectCraft (ArtCraft) support — BETA. EffectCraft has no panels like CEP, but started with
    /// `--control <port>` it answers JSON lines on 127.0.0.1 (docs/control-protocol.md in its repo):
    /// `ui.inspect` gives the focused panel, active comp and selection; `ui.menu.invoke` runs a menu
    /// command like a click. OrbitIt.exe talks to it directly, no extension in between.
    /// Its menus live in their own file (%APPDATA%\OrbitIt\effectcraft-config.json), same format as config.json.
    class EffectCraftLink
    {
        public const string ProcessName = "effectcraft";
        public const int DefaultPort = 9877;
        public static readonly string ConfigPath = Path.Combine(Log.Dir, "effectcraft-config.json");

        readonly int _port;
        readonly object _gate = new object();
        TcpClient _client;
        StreamWriter _writer;
        int _nextId;
        readonly ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>> _pending =
            new ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>>();
        volatile bool _connected;
        Timer _timer;

        /// Read by the keyboard hook: keep it a plain field read.
        public bool Connected => _connected;
        public string Version { get; private set; } = "";
        public int Port => _port;
        public event Action<bool> ConnectionChanged;   // raised on a worker thread

        public EffectCraftLink(int port) { _port = port; }

        /// Keeps trying to connect while an EffectCraft process exists (every 2 s; cheap when none).
        public void Start()
        {
            _timer = new Timer(_ => TryConnect(), null, 500, 2000);
            StartPolling();
        }

        /// Installed and not turned off in effectcraft-config.json: OrbitIt then stays in the tray
        /// after After Effects closes, ready for EffectCraft.
        public static bool Wanted()
        {
            var s = Settings();
            return s.enabled && FindExe(s.exe) != null;
        }

        /// effectcraft-config.json › effectcraft.active (default on): the wheel answers Tab in EffectCraft.
        /// Switched from the OrbitIt panel inside EffectCraft.
        public static volatile bool Active = ReadActive();

        static bool ReadActive()
        {
            try
            {
                if (File.Exists(ConfigPath) && MiniJson.Parse(SafeFile.Read(ConfigPath)) is Dictionary<string, object> root && root.Obj("effectcraft") is Dictionary<string, object> ec)
                    return ec.Bool("active", true);
            }
            catch { }
            return true;
        }

        public static void RefreshActive() => Active = ReadActive();

        public static void SetActive(bool on)
        {
            Active = on;
            try
            {
                var root = (File.Exists(ConfigPath) ? MiniJson.Parse(SafeFile.Read(ConfigPath)) : null) as Dictionary<string, object>;
                if (root == null) return;   // nothing to keep it in yet; the flag still holds until OrbitIt closes
                if (!(root.Obj("effectcraft") is Dictionary<string, object> ec)) root["effectcraft"] = ec = new Dictionary<string, object>();
                ec["active"] = on;
                SafeFile.WriteAtomic(ConfigPath, MiniJson.Serialize(root));
                Log.Info("effectcraft: wheel " + (on ? "on" : "off") + " in EffectCraft (from its OrbitIt panel)");
            }
            catch (Exception ex) { Log.Error("effectcraft: save active", ex); }
        }

        /// Running from the installed extension (not a development build): only then is it put in
        /// Windows' startup list and the Start menu.
        public static bool InstalledCopy() =>
            Program.ExtensionExe.IndexOf(@"\Adobe\CEP\extensions\", StringComparison.OrdinalIgnoreCase) >= 0;

        /// Start menu › OrbitIt, so it is one click away after quitting it (EffectCraft cannot start it).
        public static void EnsureStartMenuShortcut()
        {
            if (!InstalledCopy()) return;
            // Start menu: always (Windows search finds it); desktop: once, so deleting it is respected
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OrbitIt.lnk"));
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(OwnKey))
                    if (k.GetValue("DesktopShortcut") == null)
                    {
                        Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OrbitIt.lnk"));
                        k.SetValue("DesktopShortcut", 1, RegistryValueKind.DWord);
                    }
            }
            catch (Exception ex) { Log.Error("desktop shortcut", ex); }
        }

        static void Shortcut(string lnk)
        {
            try
            {
                var exe = Program.ExtensionExe;
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                try
                {
                    object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                    var t = sc.GetType();
                    if (File.Exists(lnk) && string.Equals(t.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string, exe, StringComparison.OrdinalIgnoreCase)) return;
                    t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exe });
                    t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exe) });
                    t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "OrbitIt" });
                    t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                    Log.Info("shortcut: " + lnk);
                }
                finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
            }
            catch (Exception ex) { Log.Error("shortcut " + lnk, ex); }
        }

        public static bool IsRunning()
        {
            try { return Process.GetProcessesByName(ProcessName).Length > 0; } catch { return false; }
        }

        void TryConnect()
        {
            if (_connected || !IsRunning()) return;
            var c = new TcpClient { NoDelay = true };
            try
            {
                var ar = c.BeginConnect("127.0.0.1", _port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(400) || !c.Connected) { c.Close(); CheckNoPort(); return; }
                c.EndConnect(ar);
            }
            catch { try { c.Close(); } catch { } CheckNoPort(); return; }
            var stream = c.GetStream();
            lock (_gate)
            {
                _client = c;
                _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            }
            _connected = true;
            new Thread(() => ReadLoop(c, stream)) { IsBackground = true, Name = "effectcraft-read" }.Start();
            Log.Info("effectcraft: connected on 127.0.0.1:" + _port);
            Task.Run(async () =>
            {
                var caps = await Call("engine.execute", new Dictionary<string, object> { ["command"] = "app.capabilities" }, 3000);
                Version = (caps?.Obj("result")?.Str("version")) ?? "";
                if (Version.Length > 0) Log.Info("effectcraft: version " + Version);
                // opened normally with the port from the user variable: EffectCraft then skips its
                // Home screen (as with --control); show it, as it would without OrbitIt
                if (JustOpenedPlain())
                {
                    var h = await Call("ui.set", new Dictionary<string, object> { ["home"] = true }, 3000);
                    Log.Info("effectcraft: Home screen " + (h != null && h.Bool("ok", false) ? "shown" : "request failed"));
                }
                ConnectionChanged?.Invoke(true);
            });
        }

        void ReadLoop(TcpClient c, NetworkStream stream)
        {
            try
            {
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        Dictionary<string, object> msg;
                        try { msg = MiniJson.Parse(line) as Dictionary<string, object>; }
                        catch (Exception ex) { Log.Error("effectcraft: bad reply " + Cut(line), ex); continue; }
                        if (msg != null && msg.TryGetValue("id", out var idObj) && idObj is double id && _pending.TryRemove((int)id, out var tcs))
                            tcs.TrySetResult(msg);
                    }
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Error("effectcraft: read loop", ex); }
            lock (_gate) { if (_client == c) { _writer = null; _client = null; } }
            _connected = false;
            foreach (var kv in _pending) if (_pending.TryRemove(kv.Key, out var t)) t.TrySetResult(null);
            Log.Info("effectcraft: disconnected");
            ConnectionChanged?.Invoke(false);
        }

        /// One request; null on timeout or when not connected.
        public async Task<Dictionary<string, object>> Call(string method, Dictionary<string, object> prms, int timeoutMs)
        {
            var id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<Dictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            var line = MiniJson.Serialize(new Dictionary<string, object> { ["id"] = (double)id, ["method"] = method, ["params"] = prms ?? new Dictionary<string, object>() });
            lock (_gate)
            {
                if (_writer == null) { _pending.TryRemove(id, out _); return null; }
                try { _writer.WriteLine(line); }
                catch (Exception ex) { Log.Error("effectcraft: send", ex); _pending.TryRemove(id, out _); return null; }
            }
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            if (done != tcs.Task) { _pending.TryRemove(id, out _); Log.Info($"effectcraft: {method} timed out"); return null; }
            return tcs.Task.Result;
        }

        // --- context ---------------------------------------------------------------------------

        public class Context
        {
            public List<string> Chain;
            public bool Typing;        // a text field has the keyboard: Tab belongs to it
            public bool Dialog;        // a dialog is open: no menu
            public int Layers;
            public string Why = "";    // for the log: what the chain was built from
            public long Ms;            // how long EffectCraft took to answer
            public List<long> SelectedComps = new List<long>();   // comps selected in the Project panel
        }

        Context _last;                 // the last good context: used when EffectCraft is slow to answer

        /// The focused panel and the selection → a chain of OrbitIt context names (most specific first).
        /// Same names as in After Effects, so the wheel's titles and the outer ring work unchanged.
        /// Three requests go out together (they are answered in order, in the same frame): ui.inspect
        /// (panel, keyboard, dialog), editor.state (selected properties, keys, project items) and
        /// comp.info (layer types). A selected property or project item needs one more round.
        public async Task<Context> GetContext(int timeoutMs, bool log = true)
        {
            var sw = Stopwatch.StartNew();
            var tInspect = Call("ui.inspect", null, timeoutMs);
            var tState = Call("engine.execute", new Dictionary<string, object> { ["command"] = "editor.state" }, timeoutMs);
            await Task.WhenAll(tInspect, tState);
            var inspect = Result(tInspect.Result) as Dictionary<string, object>;
            if (inspect == null)
            {
                if (log) Log.Info($"effectcraft: no context after {sw.ElapsedMilliseconds} ms" + (_last != null ? ", using the last one" : ""));
                return _last;
            }
            var state = Result(tState.Result) as Dictionary<string, object>;

            // Second round only when the selection changed since the last time: the layers' kinds
            // (comp.info), the selected property's kind (layer.tree), the project items' kinds (project.summary).
            // They are kept, so a Tab with the same selection needs one round only.
            var props = state?.Arr("selected_props");
            var items = state?.Arr("project_selection");
            string panel = PanelName(Field(inspect.Obj("ui"), "focused"));
            object activeComp = Field(inspect, "activeComp");
            string compKey = MiniJson.Serialize(activeComp) + "|" + MiniJson.Serialize(state?.Arr("selected_layers"));
            string treeKey = props != null && props.Count > 0 ? MiniJson.Serialize(props[0]) : null;
            string itemsKey = items != null && items.Count > 0 ? MiniJson.Serialize(items) : null;
            Task<Dictionary<string, object>> tComp = null, tTree = null, tSummary = null;
            bool layersSelected = (state?.Arr("selected_layers")?.Count ?? 0) > 0;
            if (activeComp != null && layersSelected && compKey != _compKey)
                tComp = Call("engine.execute", new Dictionary<string, object> { ["command"] = "comp.info" }, timeoutMs);
            if (panel != "Project" && treeKey != null && treeKey != _treeKey && props[0] is List<object> pr && pr.Count == 2)
                tTree = Call("engine.execute", new Dictionary<string, object> { ["command"] = "layer.tree", ["params"] = new Dictionary<string, object> { ["layer"] = pr[0], ["depth"] = 8.0 } }, timeoutMs);
            if (panel == "Project" && itemsKey != null && itemsKey != _itemsKey)
                tSummary = Call("engine.execute", new Dictionary<string, object> { ["command"] = "project.summary" }, timeoutMs);
            if (tComp != null) { _comp = Result(await tComp) as Dictionary<string, object>; _compKey = _comp != null ? compKey : null; }
            if (tTree != null) { _tree = Result(await tTree) as Dictionary<string, object>; _treeKey = _tree != null ? treeKey : null; }
            if (tSummary != null) { _summary = Result(await tSummary) as Dictionary<string, object>; _itemsKey = _summary != null ? itemsKey : null; }
            bool rounds2 = tComp != null || tTree != null || tSummary != null;

            var ctx = Build(inspect, state, layersSelected ? _comp : null, treeKey != null ? _tree : null, itemsKey != null ? _summary : null);
            ctx.Ms = sw.ElapsedMilliseconds;
            if (log || ctx.Ms > 1000) Log.Info($"effectcraft: context {string.Join(" > ", ctx.Chain)} in {ctx.Ms} ms{(rounds2 ? " (2 rounds)" : "")}{(log ? "" : " [prefetch]")} ({ctx.Why})");
            if (!ctx.Typing && !ctx.Dialog) _last = ctx;
            return ctx;
        }

        // what the second round answered, by the selection it answered for
        Dictionary<string, object> _comp, _tree, _summary;
        string _compKey, _treeKey, _itemsKey;

        // --- prefetch: the context is kept fresh while EffectCraft is in front, so Tab opens at once ---
        readonly Stopwatch _clock = Stopwatch.StartNew();
        Context _cached;
        long _cachedAt = -1;
        int _polling;          // 1 while a poll is in flight
        Timer _poll;
        public int PollMs = 200;
        int _pollMs = 300;     // how long the last poll took: EffectCraft draws slower with some panels focused (~1 s)

        /// How old a prefetched context may be and still open the wheel: a little more than two polls,
        /// so a slow EffectCraft still opens at once from the cache instead of waiting for a fresh answer.
        public int FreshMs => Math.Max(700, Math.Min(3000, _pollMs * 2 + 300));
        /// How long to wait for the check that follows: one slow answer plus a margin.
        public int VerifyMs => Math.Max(800, Math.Min(3000, _pollMs + 500));

        /// The prefetched context when it is recent enough, else null.
        public Context Last => _last;

        public Context Fresh(int maxAgeMs)
        {
            var c = _cached;
            return c != null && _cachedAt >= 0 && _clock.ElapsedMilliseconds - _cachedAt <= maxAgeMs ? c : null;
        }

        // A click or key in EffectCraft may change the selection: a context asked for before it is
        // stale even if it is only a few ms old. Such input starts a poll right away, and Tab only
        // trusts a context that was asked for after the last input (EffectCraft handles the input in
        // the frame that follows, hence the margin).
        const int InputSettleMs = 40;
        long _inputAt = -1;            // last click / key released (any window: cheap, and errs on the safe side)
        long _cachedReqAt = -1;        // when the cached context was asked for
        Task<Context> _inflight;       // the poll on its way, and when it was asked for
        long _inflightAt = -1;
        volatile bool _kick;

        /// From the input hook (UI thread): keep it cheap.
        public void NoteInput()
        {
            _inputAt = _clock.ElapsedMilliseconds;
            if (!_connected) return;
            _kick = true;
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(InputSettleMs); Poll(); });
        }

        bool AskedAfterInput(long reqAt) => _inputAt < 0 || reqAt >= _inputAt + InputSettleMs;

        /// The prefetched context, only if recent and asked for after the last click/key.
        public Context FreshForTab(int maxAgeMs)
        {
            var c = Fresh(maxAgeMs);
            return c != null && AskedAfterInput(_cachedReqAt) ? c : null;
        }

        /// The poll on its way, if it was asked for after the last click/key (so it is worth waiting for).
        public Task<Context> PendingForTab()
        {
            var t = _inflight;
            return t != null && !t.IsCompleted && AskedAfterInput(_inflightAt) ? t : null;
        }

        void StartPolling() => _poll = new Timer(_ => Poll(), null, 300, PollMs);

        async void Poll()
        {
            if (!_connected || !InFront()) return;
            if (Interlocked.Exchange(ref _polling, 1) == 1) return;   // the running poll sees _kick when it ends
            bool again = false;
            try
            {
                _kick = false;
                long reqAt = _clock.ElapsedMilliseconds;
                var t = GetContext(3000, false);
                _inflightAt = reqAt; _inflight = t;
                var c = await t;
                if (c != null) { _cached = c; _cachedAt = _clock.ElapsedMilliseconds; _cachedReqAt = reqAt; _pollMs = (int)c.Ms; }
                again = _kick;   // input arrived while this one was on its way: ask again
            }
            catch (Exception ex) { Log.Error("effectcraft: poll", ex); }
            finally { Interlocked.Exchange(ref _polling, 0); }
            if (again) Poll();
        }

        /// Is an EffectCraft window in front? (the poll costs EffectCraft a frame: only then)
        static bool InFront()
        {
            var h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            Native.GetWindowThreadProcessId(h, out int pid);
            if (pid == _ecPid) return true;
            try
            {
                if (Process.GetProcessById(pid).ProcessName.Equals(ProcessName, StringComparison.OrdinalIgnoreCase)) { _ecPid = pid; return true; }
            }
            catch { }
            return false;
        }
        static int _ecPid = -1;

        static object Result(Dictionary<string, object> reply) => reply != null && reply.Bool("ok", false) && reply.TryGetValue("result", out var r) ? r : null;
        static object Field(Dictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out var v) ? v : null;
        static long Id(object o) => o is double d ? (long)d : -1;

        public static Context ContextFrom(Dictionary<string, object> inspect) => Build(inspect, null, null, null, null);

        public static Context Build(Dictionary<string, object> inspect, Dictionary<string, object> state, Dictionary<string, object> comp,
                                    Dictionary<string, object> tree, Dictionary<string, object> summary)
        {
            string panel = PanelName(Field(inspect.Obj("ui"), "focused"));
            var selLayers = (state?.Arr("selected_layers") ?? inspect.Arr("selectedLayers") ?? new List<object>()).Select(Id).ToList();
            int keys = state?.Arr("selected_keys")?.Count ?? (int)inspect.Num("selectedKeys", 0);
            var props = state?.Arr("selected_props") ?? new List<object>();
            var items = state?.Arr("project_selection") ?? new List<object>();
            bool hasComp = Field(inspect, "activeComp") != null;
            var chain = new List<string>();
            void Add(string c) { if (c != null && !chain.Contains(c)) chain.Add(c); }

            if (panel == "Project")
            {
                // Project panel: the kind of the selected items (like project.comp / project.multi in AE)
                if (items.Count > 1) Add("project.multi");
                else if (items.Count == 1) Add(ItemContext(summary, Id(items[0])));
                if (items.Count > 0) Add("project.items");
                Add("project");
            }
            else
            {
                if (keys > 0) Add("keys");
                if (props.Count > 0) { Add(PropContext(tree, props[0])); Add("prop"); }
                if (hasComp && (panel == "Composition" || panel == "Viewer"))
                    Add(selLayers.Count > 0 ? "viewer.layer" : "viewer.comp");
                if (hasComp && selLayers.Count > 1) Add("layers.multi");
                if (hasComp && selLayers.Count > 0)
                {
                    // the first selected layer decides the kind (text, camera, shape, audio…)
                    var l = comp?.Arr("layers")?.OfType<Dictionary<string, object>>().FirstOrDefault(x => Id(Field(x, "id")) == selLayers[0]);
                    foreach (var c in LayerContexts(l)) Add(c);
                    Add("layer");
                }
                if (hasComp) Add("comp");
                Add("project");
            }
            Add("default");
            var kf = Field(inspect, "keyboardFocus") as Dictionary<string, object>;
            var comps = new List<long>();
            if (panel == "Project" && summary != null)
                foreach (var it in items)
                    if (summary.Arr("items")?.OfType<Dictionary<string, object>>().Any(x => Id(Field(x, "id")) == Id(it) && x.Str("type") == "Composition") == true)
                        comps.Add(Id(it));
            return new Context
            {
                SelectedComps = comps,
                Chain = chain,
                Layers = selLayers.Count,
                Typing = IsTyping(kf),
                Dialog = Field(inspect, "dialog") != null,
                Why = $"panel {panel}, layers {selLayers.Count}, keys {keys}, props {props.Count}, items {items.Count}"
                      + (kf != null ? ", keyboard " + (WidgetName(kf) is string wn && wn.Length > 0 ? wn : "?") : ""),
            };
        }

        /// A widget with the keyboard is only "typing" when it takes text. Clicking a timeline row or a
        /// button can leave the keyboard on it too (Enter renames a row): Tab must still open the wheel then.
        public static bool IsTyping(Dictionary<string, object> kf)
        {
            if (kf == null) return false;
            var id = WidgetName(kf);
            if (id.Length == 0) return true;    // unnamed: text fields in forms and dialogs
            foreach (var part in new[] { ".row", ".bar", ".twirl", ".stopwatch", "panel.", "tools.", "header.", "viewer.", "timeline.cti", "project.item." })
                if (id.Contains(part)) return false;
            var low = id.ToLowerInvariant();
            foreach (var part in new[] { "edit", "field", "search", "input", "expression", ".value", "text" })
                if (low.Contains(part)) return true;   // nameEdit, search boxes, value fields…
            return false;   // any other named widget (buttons, rows, tabs): the wheel may open
        }

        /// automationId, else the registry's guess (the rename field has no automationId, only
        /// registryCandidates ["timeline.layer.N.nameEdit"]).
        static string WidgetName(Dictionary<string, object> kf)
        {
            var id = kf.Str("automationId") ?? "";
            if (id.Length == 0 && kf.Arr("registryCandidates") is List<object> rc && rc.Count > 0 && rc[0] is string c) id = c;
            return id;
        }

        static IEnumerable<string> LayerContexts(Dictionary<string, object> l)
        {
            if (l == null) yield break;
            var sw = l.Obj("switches");
            switch (l.Str("type", ""))
            {
                case "Text": yield return "layer.text"; break;
                case "Camera": yield return "layer.camera"; break;
                case "Light": yield return "layer.light"; break;
                case "Shape": yield return "layer.shape"; break;
                case "Null": yield return "layer.null"; break;
                case "Solid": yield return "layer.solid"; break;
                case "Composition": yield return "layer.precomp"; break;
                case "3D Model": case "3D Primitive": yield return "layer.3d"; break;
                case "Footage":
                    if (sw != null && sw.Bool("audio") && !sw.Bool("video")) yield return "layer.audio";
                    else yield return "layer.footage";
                    break;
            }
            if (sw != null && sw.Bool("three_d")) yield return "layer.3d";
        }

        /// The selected property's node in layer.tree (found by uid) → prop.position, prop.effect…
        static string PropContext(Dictionary<string, object> tree, object sel)
        {
            if (!(sel is List<object> pr) || pr.Count < 2 || tree == null) return null;
            long uid = Id(pr[1]);
            string path = null, type = null;
            void Find(object o)
            {
                if (path != null) return;
                if (o is Dictionary<string, object> d)
                {
                    if (Id(Field(d, "uid")) == uid && d.Str("path") is string p) { path = p; type = d.Str("type"); return; }
                    foreach (var kv in d) Find(kv.Value);
                }
                else if (o is List<object> l) foreach (var x in l) Find(x);
            }
            Find(tree.Obj("properties"));
            if (path == null) return null;
            var low = path.ToLowerInvariant();
            if (low.StartsWith("effects")) return "prop.effect";
            if (low.StartsWith("masks") && low.EndsWith("/path")) return "prop.path";
            var last = low.Substring(low.LastIndexOf('/') + 1);
            switch (last)
            {
                case "position": return "prop.position";
                case "scale": return "prop.scale";
                case "rotation": case "zrotation": return "prop.rotation";
                case "opacity": return "prop.opacity";
                case "anchor": case "anchorpoint": return "prop.anchor";
            }
            if (type != null && type.IndexOf("text", StringComparison.OrdinalIgnoreCase) >= 0) return "prop.text";
            if (type != null && type.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0) return "prop.path";
            return null;
        }

        static string ItemContext(Dictionary<string, object> summary, long id)
        {
            var it = summary?.Arr("items")?.OfType<Dictionary<string, object>>().FirstOrDefault(x => Id(Field(x, "id")) == id);
            switch (it?.Str("type"))
            {
                case "Composition": return "project.comp";
                case "Folder": return "project.folder";
                case "Solid": return "project.solid";
                case null: return null;
                default: return "project.footage";
            }
        }

        /// serde writes a unit variant as "Project" and a tuple variant as {"Viewer": 2}.
        static string PanelName(object v)
        {
            if (v is string str) return str;
            if (v is Dictionary<string, object> d && d.Count > 0) return d.Keys.First();
            return "";
        }

        // --- running ---------------------------------------------------------------------------

        /// Runs a wheel entry: {"type":"effectcraft","cmd":"keys.easyEase","params":{…}}. By default like a
        /// menu click (uses the selection, may open the command's dialog); "direct": true runs the
        /// engine command headless, without dialogs.
        public async Task<(bool ok, string msg)> Run(Dictionary<string, object> item, Context ctx = null)
        {
            var cmd = item?.Str("cmd", "") ?? "";
            if (cmd.Length == 0) return (false, "?");
            var p = new Dictionary<string, object> { ["id"] = cmd, ["command"] = cmd };
            if (item.Obj("params") is Dictionary<string, object> prm) p["params"] = prm;
            // "selectedComps": true → the comps selected in the Project panel go as comp / comps
            // (Add to Render Queue would otherwise take the active comp)
            if (item.Bool("selectedComps") && ctx != null && ctx.SelectedComps.Count > 0)
            {
                var prm2 = item.Obj("params") is Dictionary<string, object> pp ? new Dictionary<string, object>(pp) : new Dictionary<string, object>();
                if (ctx.SelectedComps.Count == 1) prm2["comp"] = (double)ctx.SelectedComps[0];
                else prm2["comps"] = ctx.SelectedComps.Select(x => (object)(double)x).ToList();
                p["params"] = prm2;
            }
            bool direct = item.Bool("direct", false);
            if (direct) p.Remove("id"); else p.Remove("command");
            var r = await Call(direct ? "engine.execute" : "ui.menu.invoke", p, 60000);
            if (r == null) return (false, null);
            if (!r.Bool("ok", false)) return (false, r.Str("error", "?"));
            return (true, null);
        }

        /// Gives a Tab press back to EffectCraft (when its text field had the keyboard).
        public void ForwardKey(string key) => _ = Call("ui.key", new Dictionary<string, object> { ["key"] = key }, 2000);

        // --- automatic activation, like After Effects -------------------------------------------

        public const string EnvName = "EFFECTCRAFT_CONTROL_PORT";
        const string OwnKey = @"Software\ZickFX\OrbitIt";

        /// EffectCraft opens its control port when this user variable is set (docs/control-protocol.md),
        /// so it works with OrbitIt however it is started (Start menu, desktop, a project file), not only
        /// from OrbitIt's tray. Set only when EffectCraft is installed; removed again when the beta is off.
        public static void SyncControlEnv(bool enabled, int port, string configuredExe)
        {
            try
            {
                string want = enabled && FindExe(configuredExe) != null ? port.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                using (var k = Registry.CurrentUser.CreateSubKey("Environment"))
                {
                    var have = k.GetValue(EnvName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    if (have == want) return;
                    if (want == null)
                    {
                        // only undo our own value: someone may use the variable for something else
                        if (!OwnedVar()) return;
                        k.DeleteValue(EnvName, false);
                        SetOwned(false);
                        Log.Info("effectcraft: removed " + EnvName);
                    }
                    else
                    {
                        if (have != null && !OwnedVar()) { Log.Info($"effectcraft: {EnvName}={have} set by someone else, left alone"); return; }
                        k.SetValue(EnvName, want, RegistryValueKind.String);
                        SetOwned(true);
                        Log.Info($"effectcraft: {EnvName}={want} (EffectCraft opens OrbitIt's port however it is started)");
                    }
                }
                // tell Explorer, so programs started from now on get the change
                Native.SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "Environment", 0x0002, 3000, out _);
            }
            catch (Exception ex) { Log.Error("effectcraft: control variable", ex); }
        }

        /// EffectCraft started in the last minute with no arguments (not a project file, not OrbitIt's
        /// own --home launch). Its crash reporter is a second effectcraft.exe: skip it.
        static bool JustOpenedPlain()
        {
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT CommandLine, CreationDate FROM Win32_Process WHERE Name='effectcraft.exe'"))
                    foreach (System.Management.ManagementObject p in q.Get())
                    {
                        var cmd = (p["CommandLine"] as string ?? "").Trim();
                        if (cmd.IndexOf("--internal-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        string args = cmd.StartsWith("\"") ? cmd.Substring(cmd.IndexOf('"', 1) + 1) : (cmd.IndexOf(' ') is int sp && sp > 0 ? cmd.Substring(sp) : "");
                        var age = DateTime.Now - System.Management.ManagementDateTimeConverter.ToDateTime(p["CreationDate"] as string);
                        return args.Trim().Length == 0 && age.TotalSeconds < 60;
                    }
            }
            catch (Exception ex) { Log.Error("effectcraft: process check", ex); }
            return false;
        }

        static bool OwnedVar()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(OwnKey)) return k?.GetValue("EffectCraftEnv") is int v && v == 1; }
            catch { return false; }
        }

        static void SetOwned(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(OwnKey))
                if (on) k.SetValue("EffectCraftEnv", 1, RegistryValueKind.DWord); else k.DeleteValue("EffectCraftEnv", false);
        }

        /// True once: OrbitIt turned "Start with Windows" on by itself for EffectCraft (so it is there
        /// when EffectCraft opens without After Effects). If the user turns it off later, it stays off.
        public static bool ClaimAutoStart()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(OwnKey))
                {
                    if (k.GetValue("EffectCraftAutoStart") != null) return false;
                    k.SetValue("EffectCraftAutoStart", 1, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch { return false; }
        }

        /// Set by the connect timer: an EffectCraft process exists but its port does not answer
        /// (it was opened before the variable existed). Raised once per EffectCraft process.
        public event Action NoPort;
        int _noPortPid, _noPortMisses;

        void CheckNoPort()
        {
            try
            {
                var p = Process.GetProcessesByName(ProcessName);
                if (p.Length == 0) { _noPortMisses = 0; return; }
                int pid = p[0].Id;
                if (pid == _noPortPid) return;
                // a fresh EffectCraft needs a few seconds before it listens
                if ((DateTime.Now - p[0].StartTime).TotalSeconds < 20) return;
                if (++_noPortMisses < 3) return;
                _noPortPid = pid;
                _noPortMisses = 0;
                Log.Info("effectcraft: running without the control port (pid " + pid + ")");
                NoPort?.Invoke();
            }
            catch { }
        }

        // --- launching -------------------------------------------------------------------------

        /// effectcraft.exe: config path, App Paths (what the installer registers), the default folders.
        public static string FindExe(string configured)
        {
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
                try
                {
                    using (var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\effectcraft.exe"))
                        if (k?.GetValue("") is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
                }
                catch { }
            foreach (var d in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\Programs" })
            {
                var p = Path.Combine(d, "ArtCraft", "EffectCraft", "effectcraft.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        /// Opens EffectCraft with the control port (and its Home screen, which --control would skip).
        public bool Launch(string exe)
        {
            if (exe == null) return false;
            try
            {
                Process.Start(new ProcessStartInfo(exe, $"--control {_port} --home") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
                Log.Info("effectcraft: launched " + exe);
                return true;
            }
            catch (Exception ex) { Log.Error("effectcraft: launch", ex); return false; }
        }

        // --- menus -----------------------------------------------------------------------------

        /// The bundled menus: the extension's shared/effectcraft-config.json, else the copy inside the exe.
        public static string DefaultJson()
        {
            try
            {
                var dir = Locale.Dir != null ? Path.GetDirectoryName(Locale.Dir) : null;
                var f = dir != null ? Path.Combine(dir, "effectcraft-config.json") : null;
                if (f != null && File.Exists(f)) return SafeFile.Read(f);
            }
            catch (Exception ex) { Log.Error("effectcraft default config", ex); }
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("effectcraft-config.json"))
            using (var r = new StreamReader(s))
                return r.ReadToEnd();
        }

        public static Config LoadConfig(string lang)
        {
            try
            {
                if (!File.Exists(ConfigPath))
                {
                    Directory.CreateDirectory(Log.Dir);
                    File.WriteAllText(ConfigPath, DefaultJson());
                }
                var json = Migrate(SafeFile.Read(ConfigPath));
                return Config.Parse(json, lang);
            }
            catch (Exception ex)
            {
                Log.Error("effectcraft config", ex);
                try { return Config.Parse(DefaultJson(), lang); } catch { return null; }
            }
        }

        /// A newer bundled file (higher "version") brings menus for new contexts: the user's file gets
        /// only the contexts it doesn't have yet, so nothing the user changed is touched.
        static string Migrate(string userJson)
        {
            try
            {
                var user = MiniJson.Parse(userJson) as Dictionary<string, object>;
                var def = MiniJson.Parse(DefaultJson()) as Dictionary<string, object>;
                if (user == null || def == null || user.Num("version", 1) >= def.Num("version", 1)) return userJson;
                var dc = def.Obj("presets")?.Obj("EffectCraft")?.Obj("contexts");
                var added = new List<string>();
                foreach (var kv in user.Obj("presets") ?? new Dictionary<string, object>())
                {
                    var uc = (kv.Value as Dictionary<string, object>)?.Obj("contexts");
                    if (uc == null || dc == null) continue;
                    foreach (var d in dc) if (!uc.ContainsKey(d.Key)) { uc[d.Key] = d.Value; added.Add(d.Key); }
                }
                // version 3: Add to Render Queue in project.items queues the selected comps
                if (user.Num("version", 1) < 3) MarkSelectedComps(user);
                user["version"] = def.Num("version", 1);
                var outJson = MiniJson.Serialize(user, true);
                SafeFile.WriteAtomic(ConfigPath, outJson);
                Log.Info("effectcraft: menus updated to version " + user["version"] + (added.Count > 0 ? ", new: " + string.Join(", ", added.Distinct()) : ""));
                return outJson;
            }
            catch (Exception ex) { Log.Error("effectcraft: migrate", ex); return userJson; }
        }

        static void MarkSelectedComps(object o)
        {
            if (o is Dictionary<string, object> d)
            {
                if (d.Str("id") == "ec-pi-rq") d["selectedComps"] = true;
                foreach (var v in d.Values.ToList()) MarkSelectedComps(v);
            }
            else if (o is List<object> l) foreach (var x in l) MarkSelectedComps(x);
        }

        /// effectcraft-config.json › effectcraft { enabled, port, exe }.
        public static (bool enabled, int port, string exe) Settings()
        {
            try
            {
                if (File.Exists(ConfigPath) && MiniJson.Parse(SafeFile.Read(ConfigPath)) is Dictionary<string, object> root && root.Obj("effectcraft") is Dictionary<string, object> ec)
                    return (ec.Bool("enabled", true), (int)ec.Num("port", DefaultPort), ec.Str("exe", ""));
            }
            catch (Exception ex) { Log.Error("effectcraft settings", ex); }
            return (true, DefaultPort, "");
        }

        // --- texts (beta: only here, es/en) -----------------------------------------------------

        static readonly Dictionary<string, (string es, string en)> Texts = new Dictionary<string, (string, string)>
        {
            ["beta"] = ("EffectCraft · BETA", "EffectCraft · BETA"),
            ["notConnected"] = ("EffectCraft (beta) no está conectado: ciérralo y vuelve a abrirlo, o ábrelo desde el icono de OrbitIt › Abrir EffectCraft (beta)",
                                "EffectCraft (beta) is not connected: close it and open it again, or open it from the OrbitIt icon › Open EffectCraft (beta)"),
            ["noAnswer"] = ("EffectCraft (beta) no respondió", "EffectCraft (beta) did not answer"),
            ["trayOpen"] = ("Abrir EffectCraft (beta)", "Open EffectCraft (beta)"),
            ["trayConnected"] = ("EffectCraft (beta) conectado ", "EffectCraft (beta) connected "),
            ["trayNotFound"] = ("No encontré effectcraft.exe. Indica su ruta en effectcraft-config.json › effectcraft.exe",
                                "effectcraft.exe was not found. Set its path in effectcraft-config.json › effectcraft.exe"),
            ["trayAlready"] = ("EffectCraft ya está abierto sin conexión para OrbitIt. Ciérralo y vuelve a abrirlo desde aquí.",
                               "EffectCraft is already open without the OrbitIt connection. Close it and open it again from here."),
            ["kindMenu"] = ("EffectCraft", "EffectCraft"),
            ["kindMine"] = ("Tu rueda", "Your wheel"),
            ["panelTitle"] = ("OrbitIt · BETA", "OrbitIt · BETA"),
            ["panelOn"] = ("Conectado a EffectCraft. Pulsa Tab sobre EffectCraft para abrir la rueda.",
                           "Connected to EffectCraft. Press Tab over EffectCraft to open the wheel."),
            ["panelNoLink"] = ("OrbitIt está abierto pero no ve este EffectCraft. Ciérralo y vuelve a abrirlo una vez.",
                               "OrbitIt is open but can't see this EffectCraft. Close it and open it again once."),
            ["panelOff"] = ("OrbitIt no está abierto. Ábrelo desde el menú Inicio › OrbitIt y se conectará solo.",
                            "OrbitIt is not open. Open it from Start › OrbitIt and it connects by itself."),
            ["panelActive"] = ("Usar la rueda de OrbitIt en EffectCraft (Tab)", "Use the OrbitIt wheel in EffectCraft (Tab)"),
            ["panelRefresh"] = ("Actualizar", "Refresh"),
            ["panelReload"] = ("Recargar menús", "Reload menus"),
            ["panelFolder"] = ("Carpeta de OrbitIt", "OrbitIt folder"),
            ["panelEditHint"] = ("Los menús se editan en After Effects: panel OrbitIt › Menús › EffectCraft BETA.",
                                 "Menus are edited in After Effects: OrbitIt panel › Menus › EffectCraft BETA."),
            ["startupNotice"] = ("OrbitIt (BETA) no está abierto, así que la rueda no funcionará en EffectCraft. Ábrelo desde el menú Inicio › OrbitIt y se conectará solo.",
                                 "OrbitIt (BETA) is not open, so the wheel won't work in EffectCraft. Open it from Start › OrbitIt and it connects by itself."),
            ["quitConfirm"] = ("EffectCraft no puede abrir OrbitIt por sí mismo. Si lo cierras, volverá al iniciar Windows, al abrir After Effects o desde el menú Inicio › OrbitIt.\n\n¿Cerrar OrbitIt?",
                               "EffectCraft can't open OrbitIt by itself. If you quit it, it comes back when Windows starts, when After Effects opens, or from Start › OrbitIt.\n\nQuit OrbitIt?"),
            ["restartNeeded"] = ("EffectCraft (beta) se abrió antes de activar OrbitIt. Ciérralo y vuelve a abrirlo una vez; desde ahora se conectará solo.",
                                 "EffectCraft (beta) was opened before OrbitIt was set up. Close it and open it again once; from now on it connects by itself."),
        };

        /// Texts of the EffectCraft link: "app.ec.<key>" in shared/locales (all languages), else the built-in es/en.
        public static string T(string key, string lang)
        {
            if (Locale.Find("app.ec." + key, lang ?? "en") is string loc) return loc;
            if (!Texts.TryGetValue(key, out var t)) return key;
            return lang != null && lang.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? t.es : t.en;
        }

        static string Cut(string s) => s.Length > 200 ? s.Substring(0, 200) + "…" : s;
    }
    /// Search while the wheel is open in EffectCraft (beta): the wheel's own EffectCraft entries first,
    /// then EffectCraft's menu bar (shared/effectcraft-menus.json, English like its menus). Entries used
    /// lately rank higher, as in After Effects (recent-effectcraft.json).
    static class EffectCraftSearch
    {
        class Item { public MenuEntry Entry; public string Norm, NormSub, Sub, Key; }
        static List<Item> _menu;

        /// Same identity for an entry wherever it comes from (wheel, menu bar, Recent): command + params.
        public static string KeyOf(Dictionary<string, object> raw) =>
            "x:" + raw.Str("cmd", "") + (raw.Obj("params") is Dictionary<string, object> p ? MiniJson.Serialize(p) : "");

        public static string Norm(string s)
        {
            var d = (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (var c in d)
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString();
        }

        static string MenusJson()
        {
            try
            {
                var dir = Locale.Dir != null ? Path.GetDirectoryName(Locale.Dir) : null;
                var f = dir != null ? Path.Combine(dir, "effectcraft-menus.json") : null;
                if (f != null && File.Exists(f)) return SafeFile.Read(f);
            }
            catch (Exception ex) { Log.Error("effectcraft menus file", ex); }
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("effectcraft-menus.json"))
            {
                if (s == null) return "{}";
                using (var r = new StreamReader(s)) return r.ReadToEnd();
            }
        }

        /// The icon an EffectCraft command gets when it comes from the menu bar (the editor guesses the same way).
        public static string IconFor(string cmd)
        {
            var c = (cmd ?? "").ToLowerInvariant();
            if (c.StartsWith("key") || c.Contains("keyframe") || c.Contains("easy")) return "spline";
            if (c.StartsWith("layer.new") || c.StartsWith("layer.add") || c.EndsWith(".new")) return "plus";
            if (c.Contains("text")) return "type";
            if (c.Contains("camera")) return "camera";
            if (c.Contains("light")) return "lightbulb";
            if (c.Contains("mask") || c.Contains("shape")) return "pen-tool";
            if (c.StartsWith("effect")) return "sparkles";
            if (c.StartsWith("edit.copy") || c.StartsWith("edit.dup")) return "copy";
            if (c.StartsWith("edit.")) return "pencil";
            if (c.Contains("render")) return "clapperboard";
            if (c.StartsWith("comp")) return "film";
            if (c.StartsWith("file") || c.Contains("import") || c.Contains("export") || c.Contains("save")) return "file";
            if (c.StartsWith("view") || c.Contains("zoom")) return "eye";
            if (c.StartsWith("window") || c.Contains("panel")) return "app-window";
            if (c.StartsWith("layer.")) return "layers";
            return "command";
        }

        static List<Item> Menu()
        {
            if (_menu != null) return _menu;
            var list = new List<Item>();
            try
            {
                var root = MiniJson.Parse(MenusJson()) as Dictionary<string, object>;
                void Walk(List<object> nodes, string where)
                {
                    if (nodes == null) return;
                    foreach (var o in nodes)
                    {
                        if (!(o is Dictionary<string, object> n)) continue;
                        var label = n.Str("label", "");
                        if (n.Arr("items") is List<object> kids) { Walk(kids, where.Length == 0 ? label : where + " › " + label); continue; }
                        var cmd = n.Str("cmd", "");
                        if (cmd.Length == 0) continue;
                        var name = label.EndsWith("...") ? label.Substring(0, label.Length - 3) : label.TrimEnd('…');
                        var raw = new Dictionary<string, object> { ["type"] = "effectcraft", ["cmd"] = cmd, ["label"] = name, ["icon"] = IconFor(cmd) };
                        if (n.Obj("params") is Dictionary<string, object> p) raw["params"] = p;
                        var key = KeyOf(raw);
                        list.Add(new Item
                        {
                            Entry = new MenuEntry { Id = key, Type = "effectcraft", Icon = (string)raw["icon"], Label = name, Raw = raw },
                            Norm = Norm(name), Sub = where, NormSub = Norm(where + " " + cmd), Key = key,
                        });
                    }
                }
                Walk(root?.Arr("menus"), "");
            }
            catch (Exception ex) { Log.Error("effectcraft menus", ex); }
            return _menu = list;
        }

        /// The EffectCraft entries of every page and context of the wheel, once each.
        static List<Item> Own(Config cfg)
        {
            var list = new List<Item>();
            var seen = new HashSet<string>();
            // the folders an entry sits in are its "where" (e.g. Nueva capa › Texto), so they count in the search
            void Walk(IEnumerable<MenuEntry> items, string trail)
            {
                foreach (var e in items ?? Enumerable.Empty<MenuEntry>())
                {
                    if (e.IsFolder) { Walk(e.Items, trail.Length == 0 ? e.Label ?? "" : trail + " › " + e.Label); continue; }
                    if (e.Type != "effectcraft" || e.Raw == null || string.IsNullOrEmpty(e.Label)) continue;
                    var key = KeyOf(e.Raw);
                    if (!seen.Add(key)) continue;
                    list.Add(new Item { Entry = e, Norm = Norm(e.Label), Sub = trail, NormSub = Norm(trail + " " + e.Raw.Str("cmd", "")), Key = key });
                }
            }
            if (cfg != null)
            {
                foreach (var p in cfg.Pages) { foreach (var kv in p.Contexts) Walk(kv.Value, ""); Walk(p.Dock, ""); }
                foreach (var kv in cfg.Contexts) Walk(kv.Value, "");
                Walk(cfg.Dock, "");
            }
            return list;
        }

        static int Score(string q, string[] tokens, Item it)
        {
            if (it.Norm == q) return 100;
            if (it.Norm.StartsWith(q, StringComparison.Ordinal)) return 70;
            if (it.Norm.Contains(" " + q)) return 50;
            if (it.Norm.Contains(q)) return 35;
            if (tokens.Length > 1 && tokens.All(t => it.Norm.Contains(t) || it.NormSub.Contains(t))) return 20;
            if (tokens.All(t => it.NormSub.Contains(t))) return 8;
            return 0;
        }

        public static List<SearchIndex.Hit> Query(string query, int max, Config cfg, RecentStore recent)
        {
            var q = Norm(query).Trim();
            var hits = new List<SearchIndex.Hit>();
            if (q.Length == 0) return hits;
            var tokens = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var own = Own(cfg);
            var ownKeys = new HashSet<string>(own.Select(i => i.Key));
            void Consider(Item it, string kind, int bonus)
            {
                int s = Score(q, tokens, it);
                if (s <= 0) return;
                s += bonus + (recent?.Boost(it.Key) ?? 0);
                hits.Add(new SearchIndex.Hit { Entry = it.Entry, Kind = kind, Sub = it.Sub, Score = s });
            }
            foreach (var it in own) Consider(it, "ecMine", 18);
            foreach (var it in Menu()) if (!ownKeys.Contains(it.Key)) Consider(it, "ecMenu", 0);
            var shown = new HashSet<string>();
            return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Entry.Label.Length)
                       .ThenBy(h => h.Entry.Label, StringComparer.CurrentCultureIgnoreCase)
                       .Where(h => shown.Add(Norm(h.Entry.Label) + "|" + h.Sub))
                       .Take(max).ToList();
        }
    }

    /// `OrbitIt.exe --ec-probe out.txt [--ec-port 9877] [--ec-run cmd]`: checks the EffectCraft link without the wheel.
    static class EffectCraftProbe
    {
        public static string Run(string port, string runCmd)
        {
            var sb = new StringBuilder();
            // loads (and migrates, when the bundled menus are newer) the user's effectcraft-config.json, like the app does
            var userCfg = EffectCraftLink.LoadConfig("es");
            sb.AppendLine("user menus: " + (userCfg != null ? "ok" : "FAILED") + "  (" + EffectCraftLink.ConfigPath + ")");
            var link = new EffectCraftLink(int.TryParse(port, out int pn) ? pn : EffectCraftLink.DefaultPort);
            link.Start();
            for (int i = 0; i < 40 && !link.Connected; i++) Thread.Sleep(100);
            sb.AppendLine("running: " + EffectCraftLink.IsRunning() + "  connected: " + link.Connected);
            if (!link.Connected) return sb.ToString();
            for (int i = 0; i < 30 && link.Version.Length == 0; i++) Thread.Sleep(100);   // app.capabilities answers after the connect
            sb.AppendLine("version: " + link.Version);
            var raw = link.Call("ui.inspect", null, 3000).Result;
            var res = raw?.Obj("result");
            if (res != null)
            {
                var ctx = link.GetContext(3000).Result ?? EffectCraftLink.ContextFrom(res);
                object f = null;
                res.Obj("ui")?.TryGetValue("focused", out f);
                sb.AppendLine("focused: " + MiniJson.Serialize(f)
                    + "  activeComp: " + MiniJson.Serialize(res.TryGetValue("activeComp", out var a) ? a : null)
                    + "  selectedLayers: " + MiniJson.Serialize(res.Arr("selectedLayers")) + "  selectedKeys: " + res.Num("selectedKeys")
                    + "  keyboardFocus: " + MiniJson.Serialize(res.TryGetValue("keyboardFocus", out var kf) ? kf : null)
                    + "  dialog: " + MiniJson.Serialize(res.TryGetValue("dialog", out var dl) ? dl : null));
                sb.AppendLine("chain: " + string.Join(" > ", ctx.Chain) + (ctx.Typing ? "  (typing)" : "") + (ctx.Dialog ? "  (dialog)" : "") + "  [" + ctx.Why + "]");
            }
            else sb.AppendLine("ui.inspect failed: " + MiniJson.Serialize(raw));

            // timing: ten contexts in a row with the same selection (the second round is cached after the first)
            var times = new List<long>();
            for (int i = 0; i < 10; i++) { var c = link.GetContext(3000, false).Result; times.Add(c?.Ms ?? -1); }
            sb.AppendLine("context ms x10: " + string.Join(", ", times));

            // every command id EffectCraft knows: the command registry plus the menu tree
            var known = new HashSet<string>();
            void Collect(object o)
            {
                if (o is Dictionary<string, object> d)
                    foreach (var kv in d)
                    {
                        if ((kv.Key == "id" || kv.Key == "command") && kv.Value is string sid) known.Add(sid);
                        else Collect(kv.Value);
                    }
                else if (o is List<object> l) foreach (var x in l) Collect(x);
            }
            Collect(link.Call("engine.commands", null, 10000).Result);
            Collect(link.Call("ui.menu.list", null, 10000).Result);
            sb.AppendLine("known command ids: " + known.Count);

            var cfg = MiniJson.Parse(EffectCraftLink.DefaultJson()) as Dictionary<string, object>;
            var used = new List<string>();
            void Walk(object o)
            {
                if (o is Dictionary<string, object> d)
                {
                    if (d.Str("type") == "effectcraft" && d.Str("cmd") is string c) used.Add(c);
                    foreach (var kv in d) Walk(kv.Value);
                }
                else if (o is List<object> l) foreach (var x in l) Walk(x);
            }
            Walk(cfg);
            var missing = used.Distinct().Where(c => !known.Contains(c)).ToList();
            sb.AppendLine("menu commands: " + used.Distinct().Count() + "  missing: " + (missing.Count == 0 ? "none" : string.Join(", ", missing)));

            if (!string.IsNullOrEmpty(runCmd))
            {
                var (ok, msg) = link.Run(new Dictionary<string, object> { ["cmd"] = runCmd, ["direct"] = true }).Result;
                sb.AppendLine("run " + runCmd + ": " + (ok ? "ok" : "FAILED " + msg));
            }
            return sb.ToString();
        }
    }
}
