using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OrbitIt
{
    class Tray : IDisposable
    {
        readonly NotifyIcon _icon;
        readonly Controller _ctl;
        readonly ToolStripMenuItem _status, _startup;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public Tray(Controller ctl, Action exit)
        {
            _ctl = ctl;
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            var header = new ToolStripMenuItem("OrbitIt " + Program.Version) { Enabled = false };
            _status = new ToolStripMenuItem("") { Enabled = false };
            _startup = new ToolStripMenuItem(ctl.S("app.tray.startup")) { CheckOnClick = true, Checked = IsStartup() };
            _startup.Click += (s, e) => SetStartup(_startup.Checked);
            menu.Items.Add(header);
            menu.Items.Add(_status);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(ctl.S("app.tray.try"), null, (s, e) => ctl.Demo());
            menu.Items.Add(EffectCraftLink.T("trayOpen", ctl.Lang), null, (s, e) => OpenEffectCraft());
            menu.Items.Add(ctl.S("app.tray.reload"), null, (s, e) => ctl.Reload());
            menu.Items.Add(ctl.S("app.tray.update"), null, (s, e) => CheckUpdate());
            menu.Items.Add(ctl.S("app.tray.data"), null, (s, e) => Process.Start("explorer.exe", Log.Dir));
            menu.Items.Add(_startup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(ctl.S("app.tray.quit"), null, (s, e) =>
            {
                // EffectCraft (beta) can't start OrbitIt again by itself: say so before quitting
                if (EffectCraftLink.Wanted() &&
                    MessageBox.Show(EffectCraftLink.T("quitConfirm", ctl.Lang), "OrbitIt", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                exit();
            });
            menu.Opening += (s, e) => Refresh();

            _icon = new NotifyIcon { Icon = MakeIcon(), ContextMenuStrip = menu, Visible = true };
            _icon.DoubleClick += (s, e) => ctl.Demo();
            // a single left click opens the same menu as the right click (people look for "Check for updates" there)
            _icon.MouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                try { typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(_icon, null); }
                catch (Exception ex) { Log.Error("tray menu", ex); }
            };
            Refresh();
        }

        public void Refresh()
        {
            var b = _ctl.Bridge;
            string text = b.Connected
                ? _ctl.S("app.tray.connected") + b.AeVersion
                : _ctl.S("app.tray.waiting");
            var ec = _ctl.EffectCraft;
            if (ec != null && ec.Connected) text += "  ·  " + EffectCraftLink.T("trayConnected", _ctl.Lang) + ec.Version;
            _status.Text = text;
            var tip = "OrbitIt — " + text.Substring(2);
            _icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;   // NotifyIcon.Text throws past 63 characters
        }

        /// EffectCraft (beta) only talks to OrbitIt when it was started with its control port.
        void OpenEffectCraft()
        {
            var ec = _ctl.EffectCraft;
            if (ec.Connected) { _ctl.Toast(EffectCraftLink.T("trayConnected", _ctl.Lang) + ec.Version, false); return; }
            if (EffectCraftLink.IsRunning()) { MessageBox.Show(EffectCraftLink.T("trayAlready", _ctl.Lang), "OrbitIt — EffectCraft (beta)"); return; }
            var exe = EffectCraftLink.FindExe(EffectCraftLink.Settings().exe);
            if (exe == null || !ec.Launch(exe)) MessageBox.Show(EffectCraftLink.T("trayNotFound", _ctl.Lang), "OrbitIt — EffectCraft (beta)");
        }

        /// The updater lives in the extension (js/updates.js, loaded by the invisible bridge page):
        /// the exe only asks it to check and, if the user agrees, to install.
        bool _checking;
        async void CheckUpdate()
        {
            if (_checking) return;
            var b = _ctl.Bridge;
            if (!b.Connected) { MessageBox.Show(_ctl.S("app.tray.updateNeedsAe"), "OrbitIt", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            _checking = true;
            try
            {
                _ctl.Toast(_ctl.S("ui.updChecking"), false, true);
                var r = await b.Request(new Dictionary<string, object> { ["t"] = "update?" }, 30000);
                if (r == null) { _ctl.EndBusyToast(); MessageBox.Show(_ctl.S("app.tray.updateNoAnswer"), "OrbitIt", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (r.Str("error") is string err && err.Length > 0) { _ctl.EndBusyToast(); MessageBox.Show(err, "OrbitIt", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                var version = r.Str("version", "");
                if (!r.Bool("available") || version.Length == 0)
                {
                    _ctl.Toast(_ctl.S("ui.updUpToDate") + "  (OrbitIt " + r.Str("current", Program.Version) + ")", false);
                    return;
                }
                _ctl.EndBusyToast();
                var text = _ctl.S("app.tray.updateAsk").Replace("%s", version);
                var notes = (r.Str("notes", "") ?? "").Trim();
                if (notes.Length > 600) notes = notes.Substring(0, 600).TrimEnd() + "…";
                if (notes.Length > 0) text += "\n\n" + _ctl.S("ui.updNotes") + ":\n" + notes;
                if (MessageBox.Show(text, "OrbitIt " + version, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes
                    && !b.Send(new Dictionary<string, object> { ["t"] = "update!", ["version"] = version }))
                    MessageBox.Show(_ctl.S("app.tray.updateNeedsAe"), "OrbitIt", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { Log.Error("tray update", ex); }
            finally { _checking = false; }
        }

        /// Turns "Start with Windows" on (EffectCraft beta: OrbitIt must be there before EffectCraft opens).
        public bool EnableStartup()
        {
            if (IsStartup()) return false;
            try { SetStartup(true); _startup.Checked = true; return true; }
            catch (Exception ex) { Log.Error("startup", ex); return false; }
        }

        /// An entry written by an exe that ran from a hot fix folder (deleted later) points back to the extension.
        public void FixStartupPath()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k?.GetValue("OrbitIt") is string v && v.IndexOf(@"\OrbitIt\patches\",StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        k.SetValue("OrbitIt", "\"" + Program.ExtensionExe + "\"");
                        Log.Info("startup entry pointed to a hot fix folder: fixed");
                    }
            }
            catch (Exception ex) { Log.Error("startup entry", ex); }
        }

        static bool IsStartup()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("OrbitIt") != null;
        }

        static void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("OrbitIt", "\"" + Program.ExtensionExe + "\"");
                else k.DeleteValue("OrbitIt", false);
            }
        }

        /// Draws the OrbitIt glyph: a segmented ring around a dot.
        public static Icon MakeIcon(int size = 32)
        {
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float s = size / 32f;
                    var accent = Color.FromArgb(0x8B, 0x7C, 0xFF);
                    using (var pen = new Pen(accent, 4.2f * s))
                    {
                        var r = new RectangleF(4.5f * s, 4.5f * s, 23f * s, 23f * s);
                        for (int i = 0; i < 4; i++) g.DrawArc(pen, r, -90 + 12 + i * 90, 66);
                    }
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, 12.5f * s, 12.5f * s, 7f * s, 7f * s);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
        }
    }
}
