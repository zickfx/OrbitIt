using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Media;

namespace OrbitIt
{
    /// Lucide icon paths (24×24 stroke icons) parsed once into frozen geometries.
    static class Icons
    {
        static Dictionary<string, object> _paths;
        static readonly Dictionary<string, Geometry> Cache = new Dictionary<string, Geometry>();

        public static Geometry Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Cache.TryGetValue(name, out var g)) return g;
            if (_paths == null)
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icons.json"))
                using (var r = new StreamReader(s))
                    _paths = ((Dictionary<string, object>)MiniJson.Parse(r.ReadToEnd())).Obj("icons");
            }
            g = null;
            if (_paths.Str(name) is string data)
            {
                try { g = Geometry.Parse(data); g.Freeze(); }
                catch (System.Exception ex) { Log.Error("icon " + name, ex); g = null; }
            }
            Cache[name] = g;
            return g;
        }
    }
}
