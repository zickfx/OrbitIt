using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OrbitIt
{
    /// Remembers what was run (persisted in %APPDATA%\OrbitIt\recent.json): feeds the
    /// "Recent" page of the menu and boosts search ranking.
    class RecentStore
    {
        public class Item
        {
            public string Key;
            public Dictionary<string, object> Raw;   // runnable item, label already resolved
            public double Time;                      // unix ms
            public int Count;
        }

        const int Max = 40;
        readonly string _path;
        List<Item> _items = new List<Item>();
        public IReadOnlyList<Item> Items => _items;

        public RecentStore(string path = null)
        {
            _path = path ?? Path.Combine(Log.Dir, "recent.json");
            Load();
        }

        void Load()
        {
            try
            {
                if (!File.Exists(_path)) return;
                var root = MiniJson.Parse(SafeFile.Read(_path)) as Dictionary<string, object>;
                _items = (root.Arr("items") ?? new List<object>()).OfType<Dictionary<string, object>>()
                    .Where(d => d.Obj("raw") != null)
                    .Select(d => new Item { Key = d.Str("key", ""), Raw = d.Obj("raw"), Time = d.Num("t"), Count = (int)d.Num("n", 1) })
                    .ToList();
            }
            catch (Exception ex) { Log.Error("recent load", ex); _items = new List<Item>(); }
        }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                var data = new Dictionary<string, object>
                {
                    ["items"] = _items.Select(i => (object)new Dictionary<string, object>
                    {
                        ["key"] = i.Key, ["t"] = i.Time, ["n"] = (double)i.Count, ["raw"] = i.Raw,
                    }).ToList(),
                };
                SafeFile.WriteAtomic(_path, MiniJson.Serialize(data));
            }
            catch (Exception ex) { Log.Error("recent save", ex); }
        }

        public void Add(MenuEntry e)
        {
            if (e?.Raw == null || e.IsFolder) return;
            var key = SearchIndex.KeyOf(e.Type, e.Raw, e.Label);
            var raw = new Dictionary<string, object>(e.Raw);
            raw.Remove("items");
            // keep the label in every language it has, so the page follows a later language change
            if (!(raw.TryGetValue("label", out var lbl) && lbl is Dictionary<string, object>)) raw["label"] = e.Label;
            if (!raw.ContainsKey("icon")) raw["icon"] = e.Icon ?? "";
            var existing = _items.FirstOrDefault(i => i.Key == key);
            _items.Remove(existing);
            _items.Insert(0, new Item
            {
                Key = key, Raw = raw, Count = (existing?.Count ?? 0) + 1,
                Time = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds,
            });
            if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
            Save();
        }

        /// Most recent first, as menu entries for the "Recent" page.
        public List<MenuEntry> Entries(int max, string lang) => _items.Take(max).Select(i =>
        {
            var label = Locale.Label(i.Raw.TryGetValue("label", out var l) ? l : "", lang, out var key);
            return new MenuEntry
            {
                Id = i.Key, Raw = i.Raw, Type = i.Raw.Str("type", "action"), Icon = i.Raw.Str("icon", ""),
                Label = label, LabelKey = key, Short = Locale.Short(key, lang, label),
                Color = Config.ParseColor(i.Raw.Str("color")),
            };
        }).ToList();

        /// 0 when never used; grows with recency and frequency (search ranking boost).
        public int Boost(string key)
        {
            int idx = _items.FindIndex(i => i.Key == key);
            if (idx < 0) return 0;
            return 12 + Math.Max(0, 14 - idx) + Math.Min(_items[idx].Count * 2, 10);
        }
    }
}
