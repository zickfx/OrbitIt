using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace OrbitIt
{
    /// The wheel's side of the logbook (%APPDATA%\OrbitIt\bitacora.json): how many times it opened,
    /// what was run, how many searches, and the secrets found on the wheel. The panel reads it and
    /// shows it in App › Bitácora next to its own secrets (bitacora-panel.json, written by the panel).
    /// Secrets are ids only ("w1"…): their names and hints live sealed in the panel.
    class Bitacora
    {
        readonly string _path;
        public string First = "";
        public int Opens, Runs, Searches, Repeats, Streak;
        public string LastDay = "";
        public readonly Dictionary<string, string> Eggs = new Dictionary<string, string>();
        bool _dirty;

        public Bitacora(string path = null)
        {
            _path = path ?? Path.Combine(Log.Dir, "bitacora.json");
            Load();
        }

        static string Today => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        void Load()
        {
            try
            {
                if (File.Exists(_path) && MiniJson.Parse(SafeFile.Read(_path)) is Dictionary<string, object> d)
                {
                    First = d.Str("first", "") ?? "";
                    Opens = (int)d.Num("opens"); Runs = (int)d.Num("runs"); Searches = (int)d.Num("searches");
                    Repeats = (int)d.Num("repeats"); Streak = (int)d.Num("streak"); LastDay = d.Str("lastDay", "") ?? "";
                    if (d.Obj("eggs") is Dictionary<string, object> eggs)
                        foreach (var kv in eggs) if (kv.Value is string s) Eggs[kv.Key] = s;
                }
            }
            catch (Exception ex) { Log.Info("bitacora: " + ex.Message); }
            if (string.IsNullOrEmpty(First)) { First = Today; _dirty = true; }
        }

        public void Opened()
        {
            Opens++; _dirty = true;
            if (Opens >= 100) Egg("w4");
            if (Opens >= 1000) Egg("w5");
            // days in a row with the wheel (w6: a week)
            var now = DateTime.Now;
            string today = Today, yesterday = now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (LastDay != today) { Streak = LastDay == yesterday ? Streak + 1 : 1; LastDay = today; }
            if (Streak >= 7) Egg("w6");
            if (now.Hour >= 5 && now.Hour < 7) Egg("w7");                          // early bird
            if (now.DayOfWeek == DayOfWeek.Friday && now.Hour >= 18) Egg("w12");   // Friday night
        }
        public void Ran() { Runs++; _dirty = true; }
        public void Searched() { Searches++; _dirty = true; if (Searches >= 50) Egg("w9"); }
        public void Repeated() { Repeats++; _dirty = true; if (Repeats >= 10) Egg("w10"); }

        /// Marks a secret as found. True the first time.
        public bool Egg(string id)
        {
            if (Eggs.ContainsKey(id)) return false;
            Eggs[id] = Today; _dirty = true;
            Log.Info("bitacora: secret " + id);
            Save();
            if (id != Golden) CheckGolden();
            return true;
        }

        /// Every other secret, the panel's (bitacora-panel.json) and the wheel's. Finding them all gives the golden one.
        public static readonly string[] AllIds = { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "p10", "p11",
                                                   "w1", "w2", "w3", "w4", "w5", "w6", "w7", "w8", "w9", "w10", "w11", "w12" };
        public const string Golden = "g1";
        /// Called once, when the golden secret is unlocked here (the wheel shows it).
        public Action GoldenFound;

        /// The panel's secrets, read when needed (the panel writes that file; this side never does).
        HashSet<string> PanelEggs()
        {
            var set = new HashSet<string>();
            try
            {
                var p = Path.Combine(Path.GetDirectoryName(_path), "bitacora-panel.json");
                if (File.Exists(p) && MiniJson.Parse(SafeFile.Read(p)) is Dictionary<string, object> d && d.Obj("eggs") is Dictionary<string, object> eggs)
                    foreach (var k in eggs.Keys) set.Add(k);
            }
            catch { }
            return set;
        }

        /// All the others found (here or in the panel): the golden secret.
        public void CheckGolden()
        {
            if (Eggs.ContainsKey(Golden)) return;
            var panel = PanelEggs();
            if (panel.Contains(Golden)) { Eggs[Golden] = Today; _dirty = true; Save(); return; }   // the panel saw it first and celebrated
            if (!AllIds.All(id => Eggs.ContainsKey(id) || panel.Contains(id))) return;
            Egg(Golden);
            GoldenFound?.Invoke();
        }

        /// Writes only when something changed (called when the wheel closes, and on each new secret).
        public void Save()
        {
            if (!_dirty) return;
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\n  \"first\": \"").Append(First).Append("\",\n");
                sb.Append("  \"opens\": ").Append(Opens).Append(",\n");
                sb.Append("  \"runs\": ").Append(Runs).Append(",\n");
                sb.Append("  \"searches\": ").Append(Searches).Append(",\n");
                sb.Append("  \"repeats\": ").Append(Repeats).Append(",\n");
                sb.Append("  \"streak\": ").Append(Streak).Append(",\n");
                sb.Append("  \"lastDay\": \"").Append(LastDay).Append("\",\n");
                sb.Append("  \"eggs\": {");
                sb.Append(string.Join(",", Eggs.Select(kv => "\n    \"" + kv.Key + "\": \"" + kv.Value + "\"")));
                sb.Append(Eggs.Count > 0 ? "\n  }\n}\n" : "}\n}\n");
                SafeFile.WriteAtomic(_path, sb.ToString());
                _dirty = false;
            }
            catch (Exception ex) { Log.Info("bitacora: " + ex.Message); }
        }

        /// The panel wiped the logbook (it deletes the file): start again from zero.
        public void ReloadIfWiped()
        {
            try
            {
                if (File.Exists(_path)) return;
                First = Today; Opens = Runs = Searches = Repeats = Streak = 0; LastDay = ""; Eggs.Clear(); _dirty = true;
            }
            catch { }
        }
    }
}
