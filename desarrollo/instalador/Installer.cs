using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace OrbitItSetup
{
    /// What the installer does, without any window (the window and --silent both call Run).
    ///  - The signed extension (payload OrbitIt.zip, the same zip the in-panel updater downloads) goes to
    ///    %APPDATA%\Adobe\CEP\extensions\com.orbitit. Per user: no admin, no debug mode (the package is signed).
    ///  - An older copy is swapped out whole; the settings in %APPDATA%\OrbitIt are never touched.
    ///  - A running OrbitIt.exe from that folder is stopped first (After Effects starts the new one).
    ///  - Settings › Apps gets its entry right away (OrbitIt.exe --uninstall removes everything).
    static class Installer
    {
        public const string ExtensionId = "com.orbitit";
        const string AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OrbitIt";

        public static string DefaultDest => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Adobe", "CEP", "extensions", ExtensionId);

        static Stream Payload() => Assembly.GetExecutingAssembly().GetManifestResourceStream("OrbitIt.zip")
                                   ?? throw new InvalidOperationException("payload missing");

        static string BundleVersion(string manifestXml)
        {
            var m = Regex.Match(manifestXml ?? "", "ExtensionBundleVersion=\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// Version inside this installer.
        public static string PackageVersion()
        {
            using (var z = new ZipArchive(Payload(), ZipArchiveMode.Read))
            {
                var e = z.GetEntry("CSXS/manifest.xml");
                if (e == null) return "?";
                using (var r = new StreamReader(e.Open())) return BundleVersion(r.ReadToEnd()) ?? "?";
            }
        }

        /// Version already installed in `dest`, or null.
        public static string InstalledVersion(string dest)
        {
            try { return BundleVersion(File.ReadAllText(Path.Combine(dest, "CSXS", "manifest.xml"))); }
            catch { return null; }
        }

        public class AeInstall { public string Name; public int Major; public bool Supported => Major >= 18; }

        /// After Effects copies in Program Files (AE 2021 = 18.0 is the oldest the extension loads in).
        public static List<AeInstall> AfterEffects()
        {
            var list = new List<AeInstall>();
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"C:\Program Files" }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string adobe = Path.Combine(root, "Adobe");
                if (!Directory.Exists(adobe)) continue;
                foreach (var dir in Directory.GetDirectories(adobe, "Adobe After Effects*"))
                {
                    string exe = Path.Combine(dir, "Support Files", "AfterFX.exe");
                    if (!File.Exists(exe)) continue;
                    int major = 0;
                    try { major = FileVersionInfo.GetVersionInfo(exe).FileMajorPart; } catch { }
                    if (list.Any(a => a.Name == Path.GetFileName(dir))) continue;
                    list.Add(new AeInstall { Name = Path.GetFileName(dir).Replace("Adobe ", ""), Major = major });
                }
            }
            return list.OrderByDescending(a => a.Major).ToList();
        }

        public static bool AeRunning() { try { return Process.GetProcessesByName("AfterFX").Length > 0; } catch { return false; } }

        /// Installs (or updates). `progress` gets 0..1. Returns true when After Effects must be restarted
        /// to load it (it was open).
        public static bool Run(string dest, Action<double> progress = null)
        {
            progress = progress ?? (_ => { });
            dest = Path.GetFullPath(dest);
            string parent = Path.GetDirectoryName(dest);
            Directory.CreateDirectory(parent);
            string stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
            string staging = dest + ".installing";
            DeleteTree(staging);

            foreach (var left in Directory.GetDirectories(parent, Path.GetFileName(dest) + ".old-*")) DeleteTree(left);

            // 1. unpack next to the destination (same volume, so the swap is a rename)
            using (var z = new ZipArchive(Payload(), ZipArchiveMode.Read))
            {
                var files = z.Entries.Where(e => e.Name.Length > 0).ToList();
                string root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                for (int i = 0; i < files.Count; i++)
                {
                    var e = files[i];
                    string target = Path.GetFullPath(Path.Combine(staging, e.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("bad path in package: " + e.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    e.ExtractToFile(target, true);
                    progress(0.7 * (i + 1) / files.Count);
                }
            }
            if (!File.Exists(Path.Combine(staging, "CSXS", "manifest.xml")) || !File.Exists(Path.Combine(staging, "bin", "OrbitIt.exe")))
                throw new InvalidDataException("incomplete package");

            // 2. the running OrbitIt from that folder (the tray app) lets go of its files
            // the tray app runs from the real location only (a test install with --dest leaves it alone)
            if (string.Equals(dest, Path.GetFullPath(DefaultDest), StringComparison.OrdinalIgnoreCase)) StopOrbit();
            progress(0.8);

            // 3. swap: rename the old folder away; if Windows won't (a file is open), copy over it
            if (Directory.Exists(dest))
            {
                string old = dest + ".old-" + stamp;
                if (Retry(() => Directory.Move(dest, old)))
                {
                    Directory.Move(staging, dest);
                    DeleteTree(old);
                }
                else
                {
                    CopyOver(staging, dest, stamp);
                    DeleteTree(staging);
                }
            }
            else Directory.Move(staging, dest);
            progress(0.95);

            // only the real location goes in Settings › Apps (a test install with --dest must not take it over)
            if (string.Equals(dest, Path.GetFullPath(DefaultDest), StringComparison.OrdinalIgnoreCase)) RegisterApps(dest, InstalledVersion(dest) ?? PackageVersion());
            progress(1);
            return AeRunning();
        }

        static bool Retry(Action a)
        {
            for (int i = 0; i < 12; i++)
            {
                try { a(); return true; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(250);
            }
            return false;
        }

        /// Same files as `from`, in place: a locked file is renamed aside (Windows allows renaming a running
        /// exe) and the new one copied in; files the new version doesn't have are removed when possible.
        static void CopyOver(string from, string to, string stamp)
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string rel = src.Substring(from.Length).TrimStart('\\', '/');
                string dst = Path.Combine(to, rel);
                keep.Add(Path.GetFullPath(dst));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                if (File.Exists(dst) && !Retry(() => File.Delete(dst)))
                    File.Move(dst, dst + ".old-" + stamp);
                File.Copy(src, dst, true);
            }
            foreach (var f in Directory.GetFiles(to, "*", SearchOption.AllDirectories))
                if (!keep.Contains(Path.GetFullPath(f))) { try { File.Delete(f); } catch { } }
        }

        /// Asks the running OrbitIt (the tray app) to close, the same way the in-panel updater does: a "quit"
        /// over its local connection, with this user's token from %APPDATA%\OrbitIt\bridge.json. Nothing is
        /// forced: if it doesn't close, its files are swapped in place (CopyOver renames a locked exe aside)
        /// and After Effects starts the new one next time.
        static void StopOrbit()
        {
            try
            {
                string info = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrbitIt", "bridge.json");
                if (!File.Exists(info)) return;
                string json = File.ReadAllText(info);
                var port = Regex.Match(json, "\"port\"\\s*:\\s*(\\d+)");
                var token = Regex.Match(json, "\"token\"\\s*:\\s*\"([^\"]*)\"");
                if (!port.Success) return;
                using (var c = new System.Net.Sockets.TcpClient())
                {
                    var conn = c.BeginConnect("127.0.0.1", int.Parse(port.Groups[1].Value), null, null);
                    if (!conn.AsyncWaitHandle.WaitOne(800) || !c.Connected) return;
                    c.EndConnect(conn);
                    var w = new StreamWriter(c.GetStream()) { NewLine = "\n", AutoFlush = true };
                    w.WriteLine("{\"t\":\"hello\",\"token\":\"" + (token.Success ? token.Groups[1].Value : "") + "\",\"pid\":" + Process.GetCurrentProcess().Id + "}");
                    w.WriteLine("{\"t\":\"quit\",\"why\":\"install\"}");
                    Thread.Sleep(200);
                }
                for (int i = 0; i < 15 && Process.GetProcessesByName("OrbitIt").Length > 0; i++) Thread.Sleep(200);
            }
            catch { }
        }

        static void DeleteTree(string dir)
        {
            if (!Directory.Exists(dir)) return;
            try { Directory.Delete(dir, true); return; } catch { }
            // something in it is still open: it stays, named .old-…, without its manifest so After Effects
            // never loads it as a second OrbitIt; the next install removes it
            try { File.Delete(Path.Combine(dir, "CSXS", "manifest.xml")); } catch { }
        }

        /// Settings › Apps › OrbitIt (the same entry OrbitIt.exe writes on its first run).
        static void RegisterApps(string dest, string version)
        {
            try
            {
                string exe = Path.Combine(dest, "bin", "OrbitIt.exe");
                using (var k = Registry.CurrentUser.CreateSubKey(AppsKey))
                {
                    k.SetValue("DisplayName", "OrbitIt");
                    k.SetValue("DisplayVersion", version);
                    k.SetValue("Publisher", "ZickFX");
                    k.SetValue("DisplayIcon", exe);
                    k.SetValue("InstallLocation", dest);
                    k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                    k.SetValue("URLInfoAbout", "https://zickfx.com/");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    long kb = 0;
                    try { kb = new DirectoryInfo(dest).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024; } catch { }
                    if (kb > 0) k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
                }
            }
            catch { }
        }
    }
}
