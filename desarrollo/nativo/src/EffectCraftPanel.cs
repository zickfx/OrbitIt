using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace OrbitIt
{
    /// EffectCraft (beta) cannot start other programs from its scripts ("scripts can't run system
    /// commands"), so OrbitIt cannot be launched by EffectCraft the way the AE extension launches it.
    /// Instead OrbitIt puts two scripts into EffectCraft's own Scripts folder:
    ///  - ScriptUI Panels\OrbitIt BETA.jsx: a small panel (Window menu) that shows whether OrbitIt is
    ///    running and connected, turns the wheel on/off in EffectCraft and reloads the menus;
    ///  - Startup\OrbitIt BETA.jsx: when EffectCraft opens and OrbitIt is not running, says how to open it.
    /// Both talk to OrbitIt over 127.0.0.1:PanelPort, one JSON line each way.
    static class EffectCraftPanel
    {
        public const int PanelPort = 47329;
        const string FileName = "OrbitIt BETA.jsx";
        static TcpListener _listener;

        public static string ScriptsDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EffectCraft", "Scripts");

        // --- server ---------------------------------------------------------------------------------

        public static void Start(Controller ctl, EffectCraftLink ec, Dispatcher ui)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, PanelPort);
                _listener.Start();
            }
            catch (Exception ex) { Log.Error("effectcraft panel: listen " + PanelPort, ex); return; }
            new Thread(() =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = _listener.AcceptTcpClient(); }
                    catch { return; }
                    ThreadPool.QueueUserWorkItem(_ => Serve(c, ctl, ec, ui));
                }
            }) { IsBackground = true, Name = "effectcraft-panel" }.Start();
            Log.Info("effectcraft panel: listening on 127.0.0.1:" + PanelPort);
        }

        static void Serve(TcpClient c, Controller ctl, EffectCraftLink ec, Dispatcher ui)
        {
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 3000;
                    var stream = c.GetStream();
                    var reader = new StreamReader(stream, new UTF8Encoding(false));
                    var line = reader.ReadLine();
                    var req = line != null ? MiniJson.Parse(line) as Dictionary<string, object> : null;
                    var t = req?.Str("t", "status") ?? "status";
                    if (t == "active") ui.Invoke(new Action(() => EffectCraftLink.SetActive(req.Bool("on", true))));
                    else if (t == "reload") ui.Invoke(new Action(ctl.Reload));
                    else if (t == "folder") System.Diagnostics.Process.Start("explorer.exe", Log.Dir);
                    var reply = new Dictionary<string, object>
                    {
                        ["ok"] = true,
                        ["app"] = Program.Version,
                        ["ec"] = ec.Connected,
                        ["ecVersion"] = ec.Version ?? "",
                        ["active"] = EffectCraftLink.Active,
                    };
                    var bytes = new UTF8Encoding(false).GetBytes(MiniJson.Serialize(reply) + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }
            }
            catch (Exception ex) { Log.Error("effectcraft panel: request", ex); }
        }

        public static void Stop() { try { _listener?.Stop(); } catch { } }

        // --- the scripts inside EffectCraft --------------------------------------------------------

        /// Writes (or refreshes) the panel and the startup check, with the texts in OrbitIt's language.
        /// Only when EffectCraft is installed; harmless to call on every start.
        public static void Install(string lang)
        {
            try
            {
                var texts = new Dictionary<string, object>();
                foreach (var k in new[] { "panelTitle", "panelOn", "panelNoLink", "panelOff", "panelActive", "panelRefresh",
                                          "panelReload", "panelFolder", "panelEditHint", "startupNotice" })
                    texts[k] = EffectCraftLink.T(k, lang);
                var json = MiniJson.Serialize(texts);
                Write(Path.Combine(ScriptsDir, "ScriptUI Panels", FileName), PanelScript.Replace("/*TEXTS*/{}", json));
                Write(Path.Combine(ScriptsDir, "Startup", FileName), StartupScript.Replace("/*TEXTS*/{}", json));
            }
            catch (Exception ex) { Log.Error("effectcraft panel: install", ex); }
        }

        static void Write(string path, string content)
        {
            content = content.Replace("/*PORT*/0", PanelPort.ToString()).Replace("/*VERSION*/", Program.Version);
            if (File.Exists(path) && File.ReadAllText(path) == content) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content, new UTF8Encoding(false));
            Log.Info("effectcraft panel: wrote " + path);
        }

        const string Common = @"
var T = /*TEXTS*/{};
var PORT = /*PORT*/0;
function orbitAsk(msg) {
    try {
        var s = new Socket();
        s.timeout = 2;
        if (!s.open('127.0.0.1:' + PORT, 'UTF-8')) return null;
        s.write(msg + '\n');
        var line = s.readln();
        s.close();
        if (!line) return null;
        return (typeof JSON !== 'undefined') ? JSON.parse(line) : eval('(' + line + ')');
    } catch (e) { return null; }
}
";

        const string PanelScript = @"// OrbitIt (BETA) for EffectCraft, written by OrbitIt /*VERSION*/. It is rewritten when OrbitIt updates.
(function (thisObj) {
" + Common + @"
    var w = (thisObj instanceof Panel) ? thisObj : new Window('palette', T.panelTitle, undefined, { resizeable: true });
    w.orientation = 'column';
    w.alignChildren = ['fill', 'top'];
    w.spacing = 8;
    w.margins = 12;
    var title = w.add('statictext', undefined, T.panelTitle);
    var status = w.add('statictext', undefined, '', { multiline: true });
    status.preferredSize = [260, 48];
    var active = w.add('checkbox', undefined, T.panelActive);
    var row = w.add('group');
    row.orientation = 'row';
    var refresh = row.add('button', undefined, T.panelRefresh);
    var reload = row.add('button', undefined, T.panelReload);
    var folder = w.add('button', undefined, T.panelFolder);
    var hint = w.add('statictext', undefined, T.panelEditHint, { multiline: true });
    hint.preferredSize = [260, 34];

    function show(r) {
        if (!r) {
            status.text = T.panelOff;
            active.enabled = reload.enabled = folder.enabled = false;
            return;
        }
        status.text = (r.ec ? T.panelOn : T.panelNoLink) + '  (OrbitIt ' + r.app + ')';
        active.enabled = reload.enabled = folder.enabled = true;
        active.value = !!r.active;
    }
    refresh.onClick = function () { show(orbitAsk('{""t"":""status""}')); };
    reload.onClick = function () { show(orbitAsk('{""t"":""reload""}')); };
    folder.onClick = function () { show(orbitAsk('{""t"":""folder""}')); };
    active.onClick = function () { show(orbitAsk('{""t"":""active"",""on"":' + (active.value ? 'true' : 'false') + '}')); };
    show(orbitAsk('{""t"":""status""}'));

    if (w instanceof Window) { w.center(); w.show(); } else { w.layout.layout(true); }
})(this);
";

        const string StartupScript = @"// OrbitIt (BETA) for EffectCraft, written by OrbitIt /*VERSION*/: says how to open OrbitIt when it is not running.
(function () {
" + Common + @"
    if (!orbitAsk('{""t"":""status""}')) alert(T.startupNotice, T.panelTitle);
})();
";
    }
}
