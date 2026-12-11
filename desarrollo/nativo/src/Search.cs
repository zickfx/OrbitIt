using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace OrbitIt
{
    /// Type-to-search index: the user's own menu items plus the catalog the AE bridge sends
    /// (menu commands, installed effects and animation presets).
    class SearchIndex
    {
        public class Hit
        {
            public MenuEntry Entry;
            public string Kind, Sub;
            public int Score;
        }

        class Item
        {
            public string Name, Sub, Kind, Icon, NormName, NormSub, NormAlias, Key;
            public Dictionary<string, object> Raw;
            public MenuEntry Own;       // set for items coming from the user's menus
        }

        List<Item> _catalog = new List<Item>();
        List<Item> _own = new List<Item>();
        public RecentStore Recent;
        public int CatalogCount => _catalog.Count;

        // --- synonyms (shared/synonyms.json, embedded) -------------------------------------------
        static Dictionary<string, List<string>> _syn;
        static Dictionary<string, List<string>> Synonyms
        {
            get
            {
                if (_syn != null) return _syn;
                _syn = new Dictionary<string, List<string>>();
                try
                {
                    using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("synonyms.json"))
                    using (var r = new System.IO.StreamReader(s))
                    {
                        var root = (Dictionary<string, object>)MiniJson.Parse(r.ReadToEnd());
                        foreach (var g in root.Arr("groups").OfType<List<object>>())
                        {
                            var words = g.OfType<string>().Select(Norm).Where(w => w.Length > 0).Distinct().ToList();
                            foreach (var w in words)
                            {
                                if (!_syn.TryGetValue(w, out var l)) _syn[w] = l = new List<string>();
                                l.AddRange(words.Where(x => x != w && !l.Contains(x)));
                            }
                        }
                    }
                }
                catch (Exception ex) { Log.Error("synonyms", ex); }
                return _syn;
            }
        }

        /// Alternative spellings of a token: exact synonym groups, plus groups of dictionary
        /// words the token is a prefix of ("desenf" → desenfoque → blur).
        static List<string> Equivalents(string token)
        {
            var res = new List<string>();
            if (Synonyms.TryGetValue(token, out var exact)) res.AddRange(exact);
            if (token.Length >= 3)
                foreach (var kv in Synonyms)
                    if (kv.Key.Length > token.Length && kv.Key.StartsWith(token, StringComparison.Ordinal))
                        foreach (var w in kv.Value) if (!res.Contains(w)) res.Add(w);
            res.Remove(token);
            return res;
        }

        /// Query variants with one token swapped for a synonym (bounded).
        static List<string> Variants(string q, string[] tokens)
        {
            var list = new List<string>();
            var whole = Equivalents(q);                       // multi-word groups ("fotograma clave")
            list.AddRange(whole);
            for (int i = 0; i < tokens.Length && list.Count < 12; i++)
                foreach (var alt in Equivalents(tokens[i]))
                {
                    var t = (string[])tokens.Clone();
                    t[i] = alt;
                    var v = string.Join(" ", t);
                    if (v != q && !list.Contains(v)) list.Add(v);
                    if (list.Count >= 12) break;
                }
            return list;
        }

        /// Bridge payload: [{k, n, s, i, ...payload}]
        public void SetCatalog(List<object> items, string lang, Dictionary<string, object> ek = null)
        {
            var list = new List<Item>(items?.Count ?? 0);
            if (items != null)
                foreach (var o in items)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    var kind = d.Str("k", "");
                    var raw = new Dictionary<string, object> { ["type"] = kind, ["label"] = d.Str("n", ""), ["icon"] = d.Str("i", "") };
                    if (kind == "command")
                    {
                        raw["cmd"] = d.Num("cmd"); raw["ref"] = d.Str("ref", "");
                        if (d.Obj("find") is Dictionary<string, object> find) raw["find"] = find;   // panels: found by menu name
                    }
                    else if (kind == "effect") raw["matchName"] = d.Str("matchName", "");
                    else if (kind == "preset" || kind == "script") raw["path"] = d.Str("path", "");
                    else if (kind == "editkit") raw["entry"] = d.Obj("entry") ?? new Dictionary<string, object>();   // run by EDITKIT's panel
                    else continue;
                    list.Add(Make(d.Str("n", ""), d.Str("s", ""), kind, d.Str("i", ""), raw, null, d.Str("a", "")));
                }
            _catalog = list;
            var ids = new HashSet<string>();
            var alt = new Dictionary<string, string>();
            var names = new Dictionary<string, (string Label, string Icon)>();
            if (items != null)
                foreach (var o in items)
                    if (o is Dictionary<string, object> d && d.Str("k", "") == "editkit" && d.Obj("entry")?.Str("id") is string id)
                    {
                        ids.Add(id);
                        names[id] = (d.Str("n", ""), d.Str("i", ""));
                        if (d.Str("alt", "") is string pair && pair.Length > 0) alt[id] = pair;
                    }
            // EDITKIT still loading (partial list): a missing id proves nothing, keep what the last full list said
            bool partial = ek != null && ek.Bool("partial");
            if (!partial) EditkitIds = ids.Count > 0 ? ids : null;
            if (!partial || EditkitAlt == null) EditkitAlt = alt.Count > 0 ? alt : null;
            if (!partial || EditkitNames.Count == 0) EditkitNames = names;
            EditkitAliases = ToStrings(ek?.Obj("aliases"));
            var removed = new Dictionary<string, string>();
            if (ek?.Obj("removed") is Dictionary<string, object> rm)
                foreach (var kv in rm) removed[kv.Key] = (kv.Value as Dictionary<string, object>)?.Str("replacement") ?? "";
            EditkitRemoved = removed;
        }
        static Dictionary<string, string> ToStrings(Dictionary<string, object> d)
        {
            var r = new Dictionary<string, string>();
            if (d != null) foreach (var kv in d) if (kv.Value is string v && v.Length > 0) r[kv.Key] = v;
            return r;
        }

        /// EDITKIT's own pairs from its catalog (id → the same action with another setting, QuickIt's Ctrl), or
        /// null when this EDITKIT doesn't publish them (then OrbitIt's own table stands in).
        public Dictionary<string, string> EditkitAlt { get; private set; }
        /// Label and icon of each EDITKIT catalog id.
        public Dictionary<string, (string Label, string Icon)> EditkitNames { get; private set; } = new Dictionary<string, (string, string)>();
        /// Renamed ids (old → new): EDITKIT still runs the old one.
        public Dictionary<string, string> EditkitAliases { get; private set; } = new Dictionary<string, string>();
        /// Retired ids → a similar action's id ("" when none). Never run in its place: it may do something else.
        public Dictionary<string, string> EditkitRemoved { get; private set; } = new Dictionary<string, string>();

        /// Catalog ids of every EDITKIT action the installed EDITKIT offers, or null when the catalog has none
        /// (EDITKIT not installed or never listed): then nothing can be judged missing.
        public HashSet<string> EditkitIds { get; private set; }

        /// EDITKIT catalog actions whose id starts with a prefix ("ease.preset." → the user's EaseIt presets),
        /// in catalog order. By id, not by group name: EDITKIT translates its group names.
        public List<MenuEntry> EditkitGroup(string prefix)
        {
            var res = new List<MenuEntry>();
            if (string.IsNullOrEmpty(prefix)) return res;
            foreach (var it in _catalog)
            {
                if (it.Kind != "editkit") continue;
                var id = it.Raw.Obj("entry")?.Str("id");
                if (id == null || !id.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var raw = new Dictionary<string, object>(it.Raw) { ["id"] = "ekg-" + it.Key };
                res.Add(new MenuEntry { Id = "ekg-" + it.Key, Type = "editkit", Label = it.Name, Icon = it.Icon, Raw = raw });
            }
            return res;
        }

        /// Every runnable entry of the active preset (all contexts, nested folders, dock).
        public void SetOwn(Config cfg)
        {
            var list = new List<Item>();
            var seen = new HashSet<string>();
            void Walk(IEnumerable<MenuEntry> entries, string where)
            {
                foreach (var e in entries)
                {
                    if (e.IsFolder) { Walk(e.Items, e.Label); continue; }
                    // both languages of a bilingual label are searchable
                    string alias = e.Raw.TryGetValue("label", out var l) && l is Dictionary<string, object> m
                        ? string.Join(" ", m.Values.OfType<string>()) : "";
                    var it = Make(e.Label, where, e.Type, e.Icon, e.Raw, e, alias);
                    if (seen.Add(it.Key)) list.Add(it);
                }
            }
            foreach (var kv in cfg.Contexts) Walk(kv.Value, "");
            Walk(cfg.Dock, "");
            _own = list;
        }

        static Item Make(string name, string sub, string kind, string icon, Dictionary<string, object> raw, MenuEntry own, string alias) => new Item
        {
            Name = name, Sub = sub ?? "", Kind = kind, Icon = string.IsNullOrEmpty(icon) ? "command" : icon,
            NormName = Norm(name), NormSub = Norm(sub), NormAlias = Norm(alias), Raw = raw, Own = own, Key = KeyOf(kind, raw, name),
        };

        /// Identity used to merge duplicates (a menu item that is also a catalog command, etc.).
        public static string KeyOf(string kind, Dictionary<string, object> raw, string name)
        {
            switch (kind)
            {
                case "command": return "c:" + (raw.Str("ref") ?? raw.Num("cmd").ToString(CultureInfo.InvariantCulture));
                case "effect": return "e:" + raw.Str("matchName");
                case "preset": return "p:" + (raw.Str("path") ?? "").ToLowerInvariant();
                case "script": return "s:" + (raw.Str("path") ?? "").ToLowerInvariant();
                case "action": return "a:" + raw.Str("action") + MiniJson.Serialize(raw.Obj("args"));
                case "editkit": return "k:" + MiniJson.Serialize(raw.Obj("entry"));
                case "effectcraft": return EffectCraftSearch.KeyOf(raw);
                default: return kind + ":" + name;
            }
        }

        public List<Hit> Query(string query, int max, bool commands, bool effects, bool presets, bool scripts = true)
        {
            var q = Norm(query).Trim();
            var hits = new List<Hit>();
            // Optional scope prefixes: "fx …" effects, "cmd …" commands, "pre …" presets.
            string only = null;
            foreach (var (prefix, kind) in new[] { ("fx ", "effect"), ("cmd ", "command"), ("pre ", "preset"), ("scr ", "script"), ("ek ", "editkit") })
                if (q.StartsWith(prefix, StringComparison.Ordinal)) { only = kind; q = q.Substring(prefix.Length).Trim(); break; }
            if (q.Length == 0) return hits;
            var tokens = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var ownKeys = new HashSet<string>(_own.Select(i => i.Key));
            var variants = Variants(q, tokens).Select(v => (v, v.Split(' '))).ToList();

            void Consider(Item it, int bonus)
            {
                int s = Score(q, tokens, it);
                foreach (var (v, vt) in variants)
                {
                    int sv = Score(v, vt, it) - 6;     // synonym matches rank just below literal ones
                    if (sv > s) s = sv;
                }
                if (s <= 0) return;
                s += bonus;
                if (Recent != null) s += Recent.Boost(it.Key);
                hits.Add(new Hit { Entry = ToEntry(it), Kind = it.Kind, Sub = it.Sub, Score = s });
            }
            foreach (var it in _own) if (only == null || it.Kind == only) Consider(it, 18);
            foreach (var it in _catalog)
            {
                if (ownKeys.Contains(it.Key) || (only != null && it.Kind != only)) continue;
                if ((it.Kind == "command" && !commands) || (it.Kind == "effect" && !effects) || (it.Kind == "preset" && !presets) || (it.Kind == "script" && !scripts)) continue;
                Consider(it, it.Kind == "effect" ? 4 : 0);
            }
            // AE has several commands with the same visible name (one per menu): show each name once.
            var shown = new HashSet<string>();
            return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Entry.Label.Length)
                       .ThenBy(h => h.Entry.Label, StringComparer.CurrentCultureIgnoreCase)
                       .Where(h => shown.Add(h.Kind + "|" + Norm(h.Entry.Label)))
                       .Take(max).ToList();
        }

        static int Score(string q, string[] tokens, Item it)
        {
            int s = Match(q, tokens, it.NormName);
            if (it.NormAlias.Length > 0) s = Math.Max(s, Match(q, tokens, it.NormAlias) - 8);
            if (s == 0 && q.Length >= 3 && tokens.All(t => it.NormName.Contains(t) || it.NormSub.Contains(t) || it.NormAlias.Contains(t))) s = 14;
            return s;
        }

        static int Match(string q, string[] tokens, string n)
        {
            if (n.Length == 0) return 0;
            if (n == q) return 100;
            if (n.StartsWith(q, StringComparison.Ordinal)) return 80;
            if (n.Contains(" " + q) || n.Contains("(" + q) || n.Contains("/" + q)) return 62;
            if (q.Length >= 2 && Initials(n).StartsWith(q, StringComparison.Ordinal)) return 50; // "dg" → Deep Glow
            if (q.Length >= 3 && n.Contains(q)) return 40;                                   // mid-word, only when specific
            if (tokens.Length > 1 && tokens.All(t => t.Length >= 2 && n.Contains(t))) return 34;
            return 0;
        }

        static string Initials(string n)
        {
            var sb = new StringBuilder();
            foreach (var w in n.Split(new[] { ' ', '-', '/', '(', '_' }, StringSplitOptions.RemoveEmptyEntries)) sb.Append(w[0]);
            return sb.ToString();
        }

        static MenuEntry ToEntry(Item it)
        {
            if (it.Own != null) return it.Own;
            return new MenuEntry { Id = it.Key, Type = it.Kind, Icon = it.Icon, Label = it.Name, Raw = it.Raw };
        }

        public static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (var c in d)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString().Replace("...", "").Replace("…", "");
        }
    }

    /// Converts a virtual key into the character it types with the foreground keyboard layout.
    static class KeyText
    {
        [DllImport("user32.dll")] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buf, int size, uint flags, IntPtr hkl);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);

        public static string ToText(int vk, int scan)
        {
            var state = new byte[256];
            if (Native.IsDown(0x10)) state[0x10] = state[0xA0] = 0x80;          // shift
            if (Native.IsDown(0x11)) state[0x11] = state[0xA2] = 0x80;          // ctrl (AltGr = ctrl+alt)
            if (Native.IsDown(0x12)) state[0x12] = state[0xA4] = 0x80;          // alt
            if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 0x01;              // caps lock
            uint tid = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
            var sb = new StringBuilder(8);
            // flag 0x4: don't alter the kernel keyboard state (keeps dead keys intact for AE).
            int n = ToUnicodeEx((uint)vk, (uint)scan, state, sb, sb.Capacity, 0x4, GetKeyboardLayout(tid));
            if (n <= 0) return null;
            var text = sb.ToString(0, n);
            foreach (var c in text) if (char.IsControl(c)) return null;
            return text;
        }
    }
}
