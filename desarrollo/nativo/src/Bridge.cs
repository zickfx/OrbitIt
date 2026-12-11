using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace OrbitIt
{
    /// Line-delimited JSON over TCP (127.0.0.1). The CEP bridge inside After Effects
    /// connects as a client; requests carry an id and get exactly one reply.
    ///
    /// Several After Effects can be open at once (2024 and 2025, or the Beta): each one keeps its
    /// own connection and the wheel talks to the one in front (its process is found from the
    /// bridge's pid). The port is the configured one (47321) or the next free one: another program,
    /// or OrbitIt of another Windows user on the same PC, may hold it. The port in use and a random
    /// token go to %APPDATA%\OrbitIt\bridge.json, which only this user can read; a client that
    /// doesn't send the token gets no answers (only this user's After Effects may run actions).
    class Bridge
    {
        class Conn
        {
            public TcpClient Client;
            public StreamWriter Writer;
            public readonly object Gate = new object();
            public bool Authed;
            public int AePid;
            public long Seq;
            public string AeVersion = "", Lang = "";
            public Dictionary<string, object> Catalog;
        }

        const int PortRange = 20;
        readonly int _basePort;
        int _port;
        readonly Dispatcher _ui;
        TcpListener _listener;
        readonly List<Conn> _conns = new List<Conn>();
        readonly object _connLock = new object();
        Conn _active;
        long _seq;
        int _deniedLogAt;
        int _nextId;
        readonly string _token = NewToken();
        readonly ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>> _pending =
            new ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>>();

        public static string InfoPath => Path.Combine(Log.Dir, "bridge.json");

        public bool Connected => Pick() != null;
        public string AeVersion => Pick()?.AeVersion ?? "";
        public string Lang => Pick()?.Lang ?? "";
        public int Port => _port;
        public int Count { get { lock (_connLock) return _conns.Count(c => c.Authed); } }
        /// True while no port in the range could be opened (shown in the tray).
        public bool PortBlocked { get; private set; }

        /// Raised on the UI thread.
        public event Action<bool> ConnectionChanged;
        public event Action<Dictionary<string, object>> Message;
        /// After Effects runs as administrator and this app doesn't: Windows keeps its keys from us.
        public event Action ElevationMismatch;

        public Bridge(int port, Dispatcher ui) { _basePort = _port = port; _ui = ui; }

        static string NewToken()
        {
            var b = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return string.Concat(b.Select(x => x.ToString("x2")));
        }

        public void Start()
        {
            // The port can be held by an OrbitIt that is closing, another program or another user's
            // OrbitIt: try the next ones, and keep trying in the background if all are taken.
            new Thread(() =>
            {
                for (int attempt = 0; ; attempt++)
                {
                    for (int i = 0; i < PortRange && _listener == null; i++)
                    {
                        int p = _basePort + i;
                        try
                        {
                            var l = new TcpListener(IPAddress.Loopback, p);
                            l.ExclusiveAddressUse = true;
                            l.Start();
                            _listener = l; _port = p;
                        }
                        catch (Exception ex) { if (attempt == 0 && i == 0) Log.Info("bridge: port " + p + " busy (" + ex.Message + "), trying the next ones"); }
                    }
                    if (_listener != null) break;
                    if (!PortBlocked) { PortBlocked = true; Log.Info("bridge: ports " + _basePort + "-" + (_basePort + PortRange - 1) + " all busy, retrying"); _ui.BeginInvoke(new Action(() => ConnectionChanged?.Invoke(false))); }
                    Thread.Sleep(attempt < 40 ? 250 : 2000);
                }
                PortBlocked = false;
                WriteInfo();
                Log.Info("bridge listening on 127.0.0.1:" + _port);
                AcceptLoop();
            }) { IsBackground = true, Name = "bridge-accept" }.Start();
        }

        void WriteInfo()
        {
            try
            {
                SafeFile.WriteAtomic(InfoPath, MiniJson.Serialize(new Dictionary<string, object>
                {
                    ["port"] = (double)_port, ["token"] = _token,
                    ["pid"] = (double)System.Diagnostics.Process.GetCurrentProcess().Id, ["app"] = Program.Version,
                }));
            }
            catch (Exception ex) { Log.Error("bridge: writing bridge.json", ex); }
        }

        /// On exit: remove bridge.json if it is still ours, so no one connects to a closed port.
        public void Stop()
        {
            try
            {
                if (File.Exists(InfoPath) && MiniJson.Parse(SafeFile.Read(InfoPath)) is Dictionary<string, object> d
                    && d.Str("token") == _token) File.Delete(InfoPath);
            }
            catch { }
            try { _listener?.Stop(); } catch { }
        }

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = _listener.AcceptTcpClient(); }
                catch (Exception ex) { Log.Error("accept", ex); return; }
                c.NoDelay = true;
                var stream = c.GetStream();
                var conn = new Conn { Client = c, Writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" } };
                lock (_connLock) _conns.Add(conn);
                new Thread(() => ReadLoop(conn, stream)) { IsBackground = true, Name = "bridge-read" }.Start();
            }
        }

        void ReadLoop(Conn conn, NetworkStream stream)
        {
            try
            {
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        Dictionary<string, object> msg;
                        try { msg = MiniJson.Parse(line) as Dictionary<string, object>; }
                        catch (Exception ex) { Log.Error("bad message: " + (line.Length > 200 ? line.Substring(0, 200) : line), ex); continue; }
                        if (msg == null) continue;
                        if (!Handle(conn, msg)) break;
                    }
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Error("read loop", ex); }
            bool wasAuthed;
            lock (_connLock) { _conns.Remove(conn); wasAuthed = conn.Authed; }
            lock (conn.Gate) conn.Writer = null;
            try { conn.Client.Close(); } catch { }
            if (wasAuthed)
            {
                Log.Info("bridge disconnected" + (conn.AePid > 0 ? " (AE pid " + conn.AePid + ")" : ""));
                _ui.BeginInvoke(new Action(() => { if (_active == conn) _active = null; SelectActive(); ConnectionChanged?.Invoke(Connected); }));
            }
        }

        /// False closes the connection.
        bool Handle(Conn conn, Dictionary<string, object> msg)
        {
            var t = msg.Str("t");
            if (t == "hello")
            {
                var helloBack = new Dictionary<string, object> { ["t"] = "hello", ["app"] = Program.Version,
                    ["pid"] = (double)System.Diagnostics.Process.GetCurrentProcess().Id };
                if (msg.Str("token", "") != _token)
                {
                    // Not this user's OrbitIt in After Effects (or an old one without the token): it still
                    // learns the version (so an outdated extension can replace this exe), and nothing else.
                    helloBack["denied"] = true;
                    SendTo(conn, helloBack);
                    // an old extension retries every half second: say it once a minute at most
                    if (Environment.TickCount - _deniedLogAt > 60000 || _deniedLogAt == 0) { _deniedLogAt = Environment.TickCount; Log.Info("bridge: client without the right token, closed"); }
                    return false;
                }
                conn.AeVersion = msg.Str("ae", "");
                conn.Lang = msg.Str("lang", "");
                conn.AePid = AeProcessOf((int)msg.Num("pid", 0));
                conn.Seq = Interlocked.Increment(ref _seq);
                lock (_connLock) conn.Authed = true;
                Log.Info($"bridge hello: AE {conn.AeVersion} {conn.Lang}" + (conn.AePid > 0 ? " pid " + conn.AePid : "") + " (" + Count + " connected)");
                // Tell the extension which build is answering, so it can replace a stale process.
                SendTo(conn, helloBack);
                if (conn.AePid > 0 && IsElevated(conn.AePid) && !IsElevated(System.Diagnostics.Process.GetCurrentProcess().Id))
                {
                    Log.Info("bridge: AE pid " + conn.AePid + " runs as administrator and OrbitIt doesn't");
                    _ui.BeginInvoke(new Action(() => ElevationMismatch?.Invoke()));
                }
                _ui.BeginInvoke(new Action(() => { _active = null; SelectActive(); ConnectionChanged?.Invoke(true); }));
                return true;
            }
            if (!conn.Authed) return true;   // nothing before a good hello
            if (t == "quit")
            {
                Log.Info("bridge asked to quit: " + msg.Str("why", ""));
                _ui.BeginInvoke(new Action(() => System.Windows.Application.Current?.Shutdown()));
                return true;
            }
            if (t == "progress")
            {
                // intermediate news about a running request: never resolves it
                _ui.BeginInvoke(new Action(() => Message?.Invoke(msg)));
                return true;
            }
            if (msg.TryGetValue("id", out var idObj) && idObj is double id && _pending.TryRemove((int)id, out var tcs))
            {
                tcs.TrySetResult(msg);
                return true;
            }
            if (t == "catalog")
            {
                // each After Effects has its own commands, presets and scripts: keep them per connection
                conn.Catalog = msg;
                _ui.BeginInvoke(new Action(() => { if (Pick() == conn) Message?.Invoke(msg); }));
                return true;
            }
            _ui.BeginInvoke(new Action(() => Message?.Invoke(msg)));
            return true;
        }

        /// The connection the wheel uses: the After Effects in front, else the newest one.
        Conn Pick()
        {
            lock (_connLock)
            {
                var live = _conns.Where(c => c.Authed && c.Writer != null).ToList();
                if (live.Count == 0) return null;
                int fg = AeFocus.LastAePid;
                return (fg > 0 ? live.FirstOrDefault(c => c.AePid == fg) : null) ?? live.OrderByDescending(c => c.Seq).First();
            }
        }

        /// Call on the UI thread before talking to After Effects (opening the wheel): when another
        /// After Effects came to the front, its catalog and language take over.
        public void SelectActive()
        {
            var c = Pick();
            if (c == _active) return;
            bool switched = _active != null && c != null;
            _active = c;
            if (c == null) return;
            if (switched)
            {
                Log.Info("bridge: now talking to AE " + c.AeVersion + (c.AePid > 0 ? " pid " + c.AePid : ""));
                ConnectionChanged?.Invoke(true);
            }
            if (c.Catalog != null) Message?.Invoke(c.Catalog);
        }

        bool SendTo(Conn c, Dictionary<string, object> msg)
        {
            lock (c.Gate)
            {
                if (c.Writer == null) return false;
                try { c.Writer.WriteLine(MiniJson.Serialize(msg)); return true; }
                catch (Exception ex) { Log.Error("send", ex); c.Writer = null; return false; }
            }
        }

        public bool Send(Dictionary<string, object> msg)
        {
            var c = Pick();
            return c != null && SendTo(c, msg);
        }

        /// Sends a request and waits for its reply; null on timeout or when disconnected.
        public async Task<Dictionary<string, object>> Request(Dictionary<string, object> msg, int timeoutMs)
        {
            var id = Interlocked.Increment(ref _nextId);
            msg["id"] = (double)id;
            var tcs = new TaskCompletionSource<Dictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            if (!Send(msg)) { _pending.TryRemove(id, out _); return null; }
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            if (done != tcs.Task) { _pending.TryRemove(id, out _); return null; }
            return tcs.Task.Result;
        }

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int retLen);

        /// Whether a process runs elevated. One this app may not even inspect is taken as elevated.
        public static bool IsElevated(int pid)
        {
            IntPtr h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
            if (h == IntPtr.Zero) return false;
            try
            {
                if (!OpenProcessToken(h, 0x8 /* TOKEN_QUERY */, out IntPtr tok)) return Marshal.GetLastWin32Error() == 5;
                try { return GetTokenInformation(tok, 20 /* TokenElevation */, out int elevated, 4, out _) && elevated != 0; }
                finally { CloseHandle(tok); }
            }
            finally { CloseHandle(h); }
        }

        // --- which After Effects a bridge lives in: CEP runs Node in a child of a child of AfterFX.exe
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        /// The AfterFX process that pid runs under (itself, its parent…), or 0.
        public static int AeProcessOf(int pid)
        {
            if (pid <= 0) return 0;
            var parent = new Dictionary<int, int>();
            var name = new Dictionary<int, string>();
            IntPtr snap = CreateToolhelp32Snapshot(0x2, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return 0;
            try
            {
                var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                {
                    parent[(int)e.th32ProcessID] = (int)e.th32ParentProcessID;
                    name[(int)e.th32ProcessID] = Path.GetFileNameWithoutExtension(e.szExeFile ?? "");
                }
            }
            finally { CloseHandle(snap); }
            for (int i = 0, p = pid; i < 6 && p > 0 && name.ContainsKey(p); i++)
            {
                if (AeFocus.IsAeName(name[p])) return p;
                if (!parent.TryGetValue(p, out p)) break;
            }
            return 0;
        }
    }
}
