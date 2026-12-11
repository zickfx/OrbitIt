using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace OrbitIt
{
    /// Texts of the app in every language: the extension's shared/locales/<code>.json, the same files
    /// the panel uses (js/i18n.js has the same rules). A key missing in a language falls back to its base
    /// language, then English, then Spanish, then the key. "key#short" is a shorter text for the wheel.
    static class Locale
    {
        static Dictionary<string, Dictionary<string, string>> _loc = new Dictionary<string, Dictionary<string, string>>();
        static Dictionary<string, string> _reverse;
        static readonly Dictionary<string, string> Alias = new Dictionary<string, string> { ["pt"] = "pt-BR", ["zh"] = "zh-CN" };
        public const string Ref = "en";
        public static string Dir { get; private set; }

        static Locale() { Load(); }

        /// The extension's shared/locales next to bin\OrbitIt.exe; while developing, the one in
        /// desarrollo\cep. Spanish and English are also inside the exe in case the folder is missing.
        public static void Load(string dir = null)
        {
            _loc = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            _reverse = null;
            Dir = dir ?? FindDir();
            if (Dir != null)
                foreach (var f in Directory.GetFiles(Dir, "*.json"))
                    try { Add(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f)); }
                    catch (Exception ex) { Log.Error("locale " + f, ex); }
            foreach (var code in new[] { "es", "en" })
                if (!_loc.ContainsKey(code))
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("locale-" + code + ".json"))
                        if (s != null) using (var r = new StreamReader(s)) Add(code, r.ReadToEnd());
        }

        static void Add(string code, string json)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(json.TrimStart('﻿'));
            var map = new Dictionary<string, string>();
            foreach (var kv in root.Obj("strings")) if (kv.Value is string s) map[kv.Key] = s;
            _loc[code] = map;
        }

        static string FindDir()
        {
            // from the exe up (a development build, or a hot fix that also brought locales), then the extension
            foreach (var start in new[] { AppDomain.CurrentDomain.BaseDirectory, Path.Combine(Program.ExtensionRoot, "bin") })
            {
                var d = new DirectoryInfo(start);
                for (int i = 0; d != null && i < 7; i++, d = d.Parent)
                    foreach (var c in new[] { Path.Combine(d.FullName, "shared", "locales"), Path.Combine(d.FullName, "cep", "shared", "locales") })
                        if (Directory.Exists(c)) return c;
            }
            return null;
        }

        public static IEnumerable<string> Codes => _loc.Keys;

        /// "es_ES", "pt_BR", "zh-TW", "fr"… → a loaded language (English when nothing matches).
        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Ref;
            var parts = raw.Trim().Replace('_', '-').Split('-');
            string b = parts[0].ToLowerInvariant(), full = parts.Length > 1 && parts[1].Length > 0 ? b + "-" + parts[1].ToUpperInvariant() : b;
            if (_loc.ContainsKey(full)) return Key(full);
            if (Alias.TryGetValue(b, out var a) && _loc.ContainsKey(a)) return a;
            if (_loc.ContainsKey(b)) return Key(b);
            return Ref;
        }
        static string Key(string code) => _loc.Keys.First(k => string.Equals(k, code, StringComparison.OrdinalIgnoreCase));

        public static List<string> Chain(string code)
        {
            var list = new List<string> { code };
            var b = code.Split('-')[0];
            if (b != code && _loc.ContainsKey(b)) list.Add(b);
            if (Alias.TryGetValue(b, out var a) && a != code && _loc.ContainsKey(a)) list.Add(a);
            foreach (var c in new[] { Ref, "es" }) if (!list.Contains(c)) list.Add(c);
            return list;
        }

        /// Text of key in code, or null when no language has it.
        public static string Find(string key, string code)
        {
            foreach (var c in Chain(code))
                if (_loc.TryGetValue(c, out var m) && m.TryGetValue(key, out var s)) return s;
            return null;
        }
        public static string T(string key, string code) => Find(key, code) ?? key;
        /// The shorter wheel text ("key#short") of `text`, from the same language `text` came from; null when
        /// there is none or the label is the user's own (it no longer matches the locale's text).
        public static string Short(string key, string code, string text)
        {
            if (key == null || text == null) return null;
            foreach (var c in Chain(code))
                if (_loc.TryGetValue(c, out var m) && m.TryGetValue(key, out var s) && s == text)
                    return m.TryGetValue(key + "#short", out var sh) && sh.Length > 0 && sh != text ? sh : null;
            return null;
        }

        /// Key whose English text is `text`, or null.
        public static string KeyOfEn(string text)
        {
            if (text == null) return null;
            if (_reverse == null)
            {
                _reverse = new Dictionary<string, string>();
                if (_loc.TryGetValue(Ref, out var en))
                    foreach (var kv in en) if (kv.Key.IndexOf('#') < 0 && !_reverse.ContainsKey(kv.Value)) _reverse[kv.Value] = kv.Key;
            }
            return _reverse.TryGetValue(text, out var k) ? k : null;
        }

        /// A label from the config: a string, or {es, en, …}. Spanish and English come straight from it;
        /// other languages use the key of its English text (configs saved with {es, en} translate as they are).
        public static string Label(object label, string code) => Label(label, code, out _);
        public static string Label(object label, string code, out string key)
        {
            key = null;
            if (label is string s) return s;
            if (!(label is Dictionary<string, object> map)) return "";
            var en = map.Str("en");
            if (en != null) key = KeyOfEn(en);
            if (map.Str(code) is string t && t.Length > 0) return t;
            if (code != "es" && code != Ref && key != null && Find(key, code) is string tr) return tr;
            if (en != null) return en;
            foreach (var kv in map) if (kv.Value is string any) return any;
            return "";
        }
    }
}
