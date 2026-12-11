using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static OrbitIt.Native;

namespace OrbitIt
{
    public enum Btn { Left, Right, Middle, X1, X2 }

    /// Global low-level keyboard/mouse hooks. The hotkey is only honoured while After Effects
    /// is the foreground app; while the menu is open every click and key (except modifiers)
    /// is consumed so nothing leaks into AE.
    ///
    /// The hooks live on a thread of their own with its own message loop, and the events go to the
    /// UI thread: Windows silently removes a low-level hook that keeps answering late, and the UI
    /// thread can be busy (drawing, searching, loading the catalog). A watchdog also compares the
    /// last input Windows saw with the last one the hooks saw, and installs them again if they
    /// stopped receiving it.
    class InputHook : IDisposable
    {
        readonly LowLevelProc _kbProc, _msProc; // keep delegates alive
        IntPtr _kbHook, _msHook;
        readonly System.Windows.Threading.Dispatcher _ui;
        readonly System.Threading.Thread _thread;
        uint _threadId;
        volatile int _lastHookTick = Environment.TickCount;
        System.Threading.Timer _watchdog;
        const uint WM_APP_CHECK = 0x8001, WM_APP_QUIT = 0x8002;

        [StructLayout(LayoutKind.Sequential)] struct POINTS { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct WINMSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINTS pt; }
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern int GetMessageW(out WINMSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        public int HotVk;            // 0 when the hotkey is a mouse button
        public Btn? HotButton;
        public bool HotCtrl, HotShift, HotAlt;
        public bool AnyApp;          // --any: allow any foreground app (testing)
        public bool AllowInjected;   // --allow-injected: accept synthetic keys (testing)
        public bool Debug;           // --debug: log hotkey decisions

        public Func<bool> MenuOpen = () => false;
        public event Action HotkeyDown, HotkeyUp;
        public event Action<int, int> MouseMove;        // physical pixels
        public event Action<Btn, bool, int, int> Button; // only while open (consumed)
        public event Action<int> Wheel;                  // only while open (consumed)
        public event Action<int, int, bool> KeyDown;     // vk, scan, auto-repeat — only while open (consumed)
        public event Action UserInput;                   // a click or key released while the menu is closed (EffectCraft: the selection may have changed)

        bool _hotDown;
        // Keys pressed while the menu was open. They stay ours until released, so holding
        // Backspace or Enter past the moment the menu closes never reaches AE (where it would
        // delete the selected layer).
        readonly HashSet<int> _held = new HashSet<int>();

        public InputHook()
        {
            _kbProc = KbProc;
            _msProc = MsProc;
            _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var ready = new System.Threading.ManualResetEventSlim();
            _thread = new System.Threading.Thread(() =>
            {
                _threadId = GetCurrentThreadId();
                Install();
                ready.Set();
                while (GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0)
                {
                    if (m.message == WM_APP_QUIT) break;
                    if (m.message == WM_APP_CHECK) Check();
                }
                Uninstall();
            }) { IsBackground = true, Name = "input-hook" };
            _thread.Start();
            ready.Wait(3000);
            _watchdog = new System.Threading.Timer(_ => { if (_threadId != 0) PostThreadMessageW(_threadId, WM_APP_CHECK, IntPtr.Zero, IntPtr.Zero); }, null, 5000, 5000);
        }

        void Install()
        {
            var mod = GetModuleHandle(null);
            _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, mod, 0);
            _msHook = SetWindowsHookEx(WH_MOUSE_LL, _msProc, mod, 0);
            _lastHookTick = Environment.TickCount;
            if (_kbHook == IntPtr.Zero || _msHook == IntPtr.Zero)
                Log.Error("SetWindowsHookEx failed: " + Marshal.GetLastWin32Error());
        }

        void Uninstall()
        {
            if (_kbHook != IntPtr.Zero) UnhookWindowsHookEx(_kbHook);
            if (_msHook != IntPtr.Zero) UnhookWindowsHookEx(_msHook);
            _kbHook = _msHook = IntPtr.Zero;
        }

        /// Windows saw input a while after the hooks last did: they were removed. Put them back.
        void Check()
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref li)) return;
            int gap = unchecked((int)li.dwTime - _lastHookTick);
            if (gap < 3000) return;
            Log.Info("input hooks stopped receiving input (" + gap + " ms behind): installing them again");
            Uninstall();
            Install();
        }

        volatile int _mx, _my;
        int _movePending;

        /// Runs a handler on the UI thread, in order, without making the hook wait for it.
        void Post(Action a) => _ui.BeginInvoke(a);

        public void Configure(Config c)
        {
            HotCtrl = c.HotCtrl; HotShift = c.HotShift; HotAlt = c.HotAlt;
            HotButton = null; HotVk = 0;
            switch ((c.HotkeyMouse ?? "").ToLowerInvariant())
            {
                case "middle": HotButton = Btn.Middle; return;
                case "xbutton1": case "mouse4": HotButton = Btn.X1; return;
                case "xbutton2": case "mouse5": HotButton = Btn.X2; return;
            }
            HotVk = KeyNames.ToVk(c.HotkeyKey);
            if (HotVk == 0) { HotVk = 0x09; Log.Error("unknown hotkey '" + c.HotkeyKey + "', using Tab"); }
        }

        static bool IsModifier(int vk) =>
            vk == 0x10 || vk == 0x11 || vk == 0x12 || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C;

        bool ModifiersMatch() =>
            IsDown(0x11) == HotCtrl && IsDown(0x10) == HotShift && IsDown(0x12) == HotAlt;

        IntPtr KbProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    _lastHookTick = Environment.TickCount;
                    var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    if (Debug && k.vkCode == 9) Log.Info($"kb vk=9 flags={k.flags} msg={wParam.ToInt32():X}");
                    int msg = wParam.ToInt32();
                    bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                    if (!down && k.vkCode != HotVk && !MenuOpen() && UserInput != null) Post(() => UserInput?.Invoke());
                    int vk = (int)k.vkCode;
                    if ((AnyApp || AllowInjected || (k.flags & LLKHF_INJECTED) == 0) && HandleKey(vk, down, (int)k.scanCode)) return (IntPtr)1;
                }
                catch (Exception ex) { Log.Error("kb hook", ex); }
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        bool HandleKey(int vk, bool down, int scan)
        {
            bool open = MenuOpen();
            if (HotVk != 0 && vk == HotVk)
            {
                if (Debug) Log.Info($"hotkey {(down ? "down" : "up")} open={open} hotDown={_hotDown} mods={ModifiersMatch()} active={AeFocus.IsActive(AnyApp)} reason={AeFocus.LastReason} fg={AeFocus.ClassOf(GetForegroundWindow())}");
                if (down)
                {
                    if (_hotDown) return true; // auto-repeat
                    if (open || (ModifiersMatch() && AeFocus.IsActive(AnyApp)))
                    {
                        _hotDown = true;
                        if (HotAlt) MaskAlt();
                        Post(() => HotkeyDown?.Invoke());
                        return true;
                    }
                    if (ModifiersMatch() && AeFocus.LastReason != null) Log.Info("hotkey ignored: " + AeFocus.LastReason);
                    return false;
                }
                if (_hotDown)
                {
                    _hotDown = false;
                    Post(() => HotkeyUp?.Invoke());
                    return true;
                }
                return false;
            }
            if (IsModifier(vk)) return false;
            if (open)
            {
                if (!down) { _held.Remove(vk); return true; }
                bool repeat = !_held.Add(vk);
                Post(() => KeyDown?.Invoke(vk, scan, repeat));
                return true;
            }
            if (_held.Contains(vk))
            {
                if (!down) { _held.Remove(vk); return true; }
                if (IsDown(vk)) return true;   // auto-repeat of a press that began in the menu
                _held.Remove(vk);              // its key-up got lost: this is a new press
            }
            return false;
        }

        IntPtr MsProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    _lastHookTick = Environment.TickCount;
                    var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (HandleMouse(wParam.ToInt32(), m)) return (IntPtr)1;
                }
                catch (Exception ex) { Log.Error("mouse hook", ex); }
            }
            return CallNextHookEx(_msHook, nCode, wParam, lParam);
        }

        bool HandleMouse(int msg, MSLLHOOKSTRUCT m)
        {
            if (msg == WM_MOUSEMOVE)
            {
                if (MenuOpen() || _hotDown)
                {
                    // only the latest position matters: one pending update at a time, so a busy UI
                    // thread never builds up a queue of old moves
                    _mx = m.pt.X; _my = m.pt.Y;
                    if (System.Threading.Interlocked.Exchange(ref _movePending, 1) == 0)
                        Post(() => { System.Threading.Volatile.Write(ref _movePending, 0); MouseMove?.Invoke(_mx, _my); });
                }
                return false;
            }
            Btn b; bool down;
            switch (msg)
            {
                case WM_LBUTTONDOWN: b = Btn.Left; down = true; break;
                case WM_LBUTTONUP: b = Btn.Left; down = false; break;
                case WM_RBUTTONDOWN: b = Btn.Right; down = true; break;
                case WM_RBUTTONUP: b = Btn.Right; down = false; break;
                case WM_MBUTTONDOWN: b = Btn.Middle; down = true; break;
                case WM_MBUTTONUP: b = Btn.Middle; down = false; break;
                case WM_XBUTTONDOWN: case WM_XBUTTONUP:
                    b = (m.mouseData >> 16) == 1 ? Btn.X1 : Btn.X2;
                    down = msg == WM_XBUTTONDOWN;
                    break;
                case WM_MOUSEWHEEL:
                    if (!MenuOpen()) return false;
                    int delta = (short)(m.mouseData >> 16);
                    Post(() => Wheel?.Invoke(delta));
                    return true;
                default: return false;
            }

            if (!down && HotButton != b && !MenuOpen() && UserInput != null) Post(() => UserInput?.Invoke());
            if (HotButton == b)
            {
                if (down && (MenuOpen() || (ModifiersMatch() && AeFocus.IsActive(AnyApp))))
                {
                    _hotDown = true;
                    Post(() => HotkeyDown?.Invoke());
                    return true;
                }
                if (!down && _hotDown)
                {
                    _hotDown = false;
                    Post(() => HotkeyUp?.Invoke());
                    return true;
                }
            }
            if (!MenuOpen()) return false;
            int bx = m.pt.X, by = m.pt.Y;
            Post(() => Button?.Invoke(b, down, bx, by));
            return true;
        }

        /// A lone Alt press/release would focus the Windows menu bar in AE; tapping an
        /// unassigned virtual key in between prevents that.
        /// A harmless key between Alt's press and release, so After Effects doesn't open its menu bar.
        public static void MaskAlt()
        {
            var inputs = new INPUT[2];
            inputs[0].type = 1; inputs[0].ki.wVk = 0xE8;
            inputs[1].type = 1; inputs[1].ki.wVk = 0xE8; inputs[1].ki.dwFlags = 2;
            SendInput(2, inputs, Marshal.SizeOf<INPUT>());
        }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; [FieldOffset(8)] MOUSEPAD pad; }
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEPAD { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

        public void Dispose()
        {
            _watchdog?.Dispose(); _watchdog = null;
            if (_threadId != 0) PostThreadMessageW(_threadId, WM_APP_QUIT, IntPtr.Zero, IntPtr.Zero);
            _thread?.Join(1000);
        }
    }

    static class AeFocus
    {
        // pid → (name, when it was looked up). Windows reuses PIDs: after After Effects closes another
        // app may get its number, so a name is only trusted for a few seconds.
        static readonly Dictionary<int, KeyValuePair<string, long>> PidName = new Dictionary<int, KeyValuePair<string, long>>();

        /// After Effects' process, also the Beta and other variants ("AfterFX (Beta)").
        public static bool IsAeName(string name) =>
            name != null && (name.Equals("AfterFX", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AfterFX ", StringComparison.OrdinalIgnoreCase));
        public static bool AeRunning()
        {
            if (Process.GetProcessesByName("AfterFX").Length > 0) return true;
            foreach (var p in Process.GetProcesses()) { try { if (IsAeName(p.ProcessName)) return true; } catch { } }
            return false;
        }

        /// Why the last IsActive() call said no (null when AE simply isn't in front).
        public static string LastReason;

        /// EffectCraft (beta): its window counts too, but only while OrbitIt is connected to it, so that
        /// Tab stays EffectCraft's own when it was opened without the control port.
        public static EffectCraftLink EffectCraft;

        /// "ae" or "effectcraft": whose window was in front at the last IsActive() that said yes.
        public static string Host = "ae";
        /// The After Effects process whose window was last in front (several can be open).
        public static int LastAePid;

        public static string HostOf(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            GetWindowThreadProcessId(hwnd, out int pid);
            long now = Environment.TickCount;
            string name;
            bool cached;
            KeyValuePair<string, long> hit;
            lock (PidName) cached = PidName.TryGetValue(pid, out hit) && unchecked((uint)((int)now - (int)hit.Value)) < 5000;
            if (cached) name = hit.Key;
            else
            {
                try { name = Process.GetProcessById(pid).ProcessName; }
                catch { name = ""; }
                lock (PidName)
                {
                    if (PidName.Count > 64) PidName.Clear();
                    PidName[pid] = new KeyValuePair<string, long>(name, now);
                }
            }
            if (IsAeName(name)) { LastAePid = pid; return "ae"; }
            if (name.Equals(EffectCraftLink.ProcessName, StringComparison.OrdinalIgnoreCase)) return "effectcraft";
            return null;
        }

        public static bool IsActive(bool anyApp = false)
        {
            LastReason = null;
            if (anyApp)   // test mode
            {
                Host = EffectCraft?.Connected == true && HostOf(GetForegroundWindow()) == "effectcraft" ? "effectcraft" : "ae";
                return true;
            }
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            uint tid = GetWindowThreadProcessId(hwnd, out int pid);
            var host = HostOf(hwnd);
            if (host == null) return false;
            if (host == "effectcraft" && EffectCraft?.Connected != true) { LastReason = "EffectCraft without the control port"; return false; }
            if (host == "effectcraft" && !EffectCraftLink.Active) { LastReason = "turned off in EffectCraft's OrbitIt panel"; return false; }
            if (ClassOf(hwnd) == "#32770") { LastReason = "modal dialog"; return false; }
            var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            if (GetGUIThreadInfo(tid, ref gti))
            {
                // A blinking caret means the user is typing (layer rename, text field…).
                // Focus merely sitting in a CEP panel after a button click must not block the menu.
                if (gti.hwndCaret != IntPtr.Zero) { LastReason = "text caret in " + ClassOf(gti.hwndCaret); return false; }
            }
            Host = host;
            return true;
        }

        public static string ClassOf(IntPtr h)
        {
            // a buffer per call: the hook thread and the UI thread both ask
            var sb = new StringBuilder(256);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    static class KeyNames
    {
        public static int ToVk(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            if (name.StartsWith("VK_", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(name.Substring(3), System.Globalization.NumberStyles.HexNumber, null, out int hex))
                return hex;
            if (name.Length == 1 && char.IsLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
            if (Enum.TryParse(name, true, out System.Windows.Forms.Keys k)) return (int)(k & System.Windows.Forms.Keys.KeyCode);
            return 0;
        }
    }
}
