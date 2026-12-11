using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OrbitIt
{
    /// Uninstalling OrbitIt, from Windows (Settings › Apps, which runs "OrbitIt.exe --uninstall") or from
    /// the panel (App › Desinstalar, "--uninstall --yes [--keep-data]").
    ///  - right away: quits the running OrbitIt and removes what it put in Windows: Start with Windows,
    ///    the EffectCraft variable (only if it is ours), HKCU\Software\ZickFX\OrbitIt, the Start menu and
    ///    desktop shortcuts, the EffectCraft scripts and the Apps entry;
    ///  - once After Effects is closed (it has the extension loaded): the extension folder and, unless the
    ///    person keeps them, the settings in %APPDATA%\OrbitIt. A small hidden PowerShell waits for that.
    static class Uninstall
    {
        const string AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OrbitIt";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string OwnKey = @"Software\ZickFX\OrbitIt";

        static string ExtensionDir => Program.ExtensionRoot;
        public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrbitIt");

        static string Lang()
        {
            try
            {
                var cfg = File.ReadAllText(Path.Combine(DataDir, "config.json"));
                var m = System.Text.RegularExpressions.Regex.Match(cfg, "\"lang\"\\s*:\\s*\"([A-Za-z_-]+)\"");
                if (m.Success && m.Groups[1].Value != "auto") return Locale.Normalize(m.Groups[1].Value);
            }
            catch { }
            return Locale.Normalize(System.Globalization.CultureInfo.CurrentUICulture.Name);
        }

        /// Settings › Apps › OrbitIt › Uninstall. Only for the installed copy (in CEP\extensions).
        public static void Register()
        {
            if (!EffectCraftLink.InstalledCopy()) return;
            try
            {
                string exe = Program.ExtensionExe;
                using (var k = Registry.CurrentUser.CreateSubKey(AppsKey))
                {
                    k.SetValue("DisplayName", "OrbitIt");
                    k.SetValue("DisplayVersion", Program.Version);
                    k.SetValue("Publisher", "ZickFX");
                    k.SetValue("DisplayIcon", exe);
                    k.SetValue("InstallLocation", ExtensionDir);
                    k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                    k.SetValue("URLInfoAbout", "https://zickfx.com/");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    long kb = 0;
                    try { kb = new DirectoryInfo(ExtensionDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024; } catch { }
                    if (kb > 0) k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { Log.Error("uninstall: register", ex); }
        }

        public static int Run(string[] args)
        {
            string lang = Lang();
            string S(string key) => Locale.T(key, lang);
            bool keepData = args.Contains("--keep-data");
            if (!args.Contains("--yes"))
            {
                var r = MessageBox.Show(S("app.uninstallAsk"), "OrbitIt", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
                if (r == DialogResult.Cancel) return 1;
                keepData = r == DialogResult.No;
            }
            Log.Info("uninstall (keep data: " + keepData + ")");

            // the bridge must not start it again while After Effects stays open (js/bridge.js › spawnApp)
            try { Directory.CreateDirectory(DataDir); File.WriteAllText(Path.Combine(DataDir, "uninstalled"), DateTime.Now.ToString("o")); } catch { }
            // the running OrbitIt (tray), not this process
            foreach (var p in Process.GetProcessesByName("OrbitIt"))
                try { if (p.Id != Process.GetCurrentProcess().Id) { p.Kill(); p.WaitForExit(3000); } } catch { }

            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) k?.DeleteValue("OrbitIt", false); } catch { }
            try { EffectCraftLink.SyncControlEnv(false, 0, null); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(OwnKey, false); } catch { }
            foreach (var lnk in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
                try { File.Delete(Path.Combine(Environment.GetFolderPath(lnk), "OrbitIt.lnk")); } catch { }
            foreach (var sub in new[] { "ScriptUI Panels", "Startup" })
                try { File.Delete(Path.Combine(EffectCraftPanel.ScriptsDir, sub, "OrbitIt BETA.jsx")); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false); } catch { }

            // files: after After Effects closes (and this exe has quit)
            string ext = ExtensionDir;
            bool isInstalled = EffectCraftLink.InstalledCopy() && Path.GetFileName(ext).Equals("com.orbitit", StringComparison.OrdinalIgnoreCase);
            string q(string s) => "'" + s.Replace("'", "''") + "'";
            string removeData = keepData ? "Remove-Item -LiteralPath " + q(Path.Combine(DataDir, "uninstalled")) + " -Force;" : "Remove-Item -LiteralPath " + q(DataDir) + " -Recurse -Force;";
            // If OrbitIt is installed again before After Effects closes, the folder is a new one (another
            // creation time): leave it and the user's data alone, and only drop the "uninstalled" marker.
            long created = 0;
            try { created = Directory.GetCreationTimeUtc(ext).Ticks; } catch { }
            string ps =
                "$ErrorActionPreference='SilentlyContinue';" +
                "Start-Sleep -Seconds 2;" +
                "while (Get-Process AfterFX* -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 5 };" +
                "Get-Process OrbitIt -ErrorAction SilentlyContinue | Stop-Process -Force;" +
                (isInstalled
                    ? "$c=(Get-Item -LiteralPath " + q(ext) + ").CreationTimeUtc.Ticks;" +
                      "if ($c -eq " + created + ") { Remove-Item -LiteralPath " + q(ext) + " -Recurse -Force;" + removeData + "}" +
                      " else { Remove-Item -LiteralPath " + q(Path.Combine(DataDir, "uninstalled")) + " -Force }"
                    : removeData);
            try
            {
                Process.Start(new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand " +
                    Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ps)))
                { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Exception ex) { Log.Error("uninstall: cleanup", ex); }

            if (!args.Contains("--yes"))
                MessageBox.Show(S(AeFocus.AeRunning() ? "app.uninstallDoneAe" : "app.uninstallDone"), "OrbitIt", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
    }
}
