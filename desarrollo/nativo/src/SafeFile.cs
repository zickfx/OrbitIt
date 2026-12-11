using System;
using System.IO;
using System.Text;
using System.Threading;

namespace OrbitIt
{
    /// Files that the panel, the bridge and this app share (config.json, bitacora.json, recent.json).
    /// Reads let others rename over the file meanwhile (the panel saves with temp + rename, which fails
    /// with EPERM while a plain File.ReadAllText holds it). Writes go to a temp file that then replaces
    /// the old one in one step, so the file is never missing or half written, even if the PC dies.
    /// Both retry briefly when antivirus, backup or sync tools hold the file.
    static class SafeFile
    {
        public static string Read(string path)
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                        return sr.ReadToEnd();
                }
                catch (FileNotFoundException) { throw; }
                catch (DirectoryNotFoundException) { throw; }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && i < 6) { Thread.Sleep(30 * (i + 1)); }
            }
        }

        public static void WriteAtomic(string path, string text, Encoding enc = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp-" + System.Diagnostics.Process.GetCurrentProcess().Id + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            File.WriteAllText(tmp, text, enc ?? new UTF8Encoding(false));
            try
            {
                for (int i = 0; ; i++)
                {
                    try
                    {
                        if (File.Exists(path)) File.Replace(tmp, path, null, true);
                        else File.Move(tmp, path);
                        return;
                    }
                    catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && i < 6) { Thread.Sleep(30 * (i + 1)); }
                }
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }
    }
}
