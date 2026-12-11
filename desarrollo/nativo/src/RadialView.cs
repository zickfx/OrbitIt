using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace OrbitIt
{
    public enum Zone { None, Center, Main, Sub, Dock }

    /// Immediate-mode renderer for the radial menu: main ring, an optional outer ring that
    /// shows an open folder's contents, and a row of floating quick buttons (the dock).
    /// All geometry is in design units (1 unit = 1 DIP at scale 1) around the ring centre.
    class RadialView : FrameworkElement
    {
        public const double RIn = 60, ROut = 150, RCenter = 46, Gap = 3;
        public const double SubIn = ROut + 12, SubOut = SubIn + 72;          // outer ring
        public const double DockY = ROut + 46, DockR = 17, DockSpacing = 44;  // floating buttons
        const double HitMargin = 10;                                          // grace beyond a ring's edge
        const double SubMaxStep = 0.5;                                       // ~29° per outer item
        const double AmbMaxStep = 0.42;                                      // ~24° per ambient item
        public static double HalfExtent => SubOut + 26;
        /// Radius kept on-screen when placing near monitor edges (ring + dock).
        public static double ClampRadius => DockY + DockR + 60;   // room for the ⇧N figures, the "type to search" line and the update line

        // --- placement / style (set by the window) -----------------------------------------
        public double RenderScale = 1;
        public Point CenterDip;
        public Color Accent = Color.FromRgb(0x8B, 0x7C, 0xFF);
        public bool ShowLabels = true;
        public Theme Theme = Theme.MinimalTheme;
        /// Blurred snapshot of the screen behind the window (glass theme); covers the whole window.
        public ImageSource Backdrop;
        Color Acc => Theme.FixedAccent ?? Accent;

        // --- menu state ----------------------------------------------------------------------
        List<MenuEntry> _items = new List<MenuEntry>();
        List<MenuEntry> _dock = new List<MenuEntry>();
        Color? _inherit;
        string _title = "", _subtitle = "";
        bool _canGoBack, _disconnected;
        double _pAngle, _pDist, _px, _py;
        double[] _h = new double[0], _hd = new double[0], _hs = new double[0];

        // outer ring
        int _subParent = -1;               // index in _items of the open folder, -1 = none
        List<MenuEntry> _sub = new List<MenuEntry>();
        double _subA0, _subStep, _subVis, _subOpenedAt;
        bool _dockBlocked;
        // ambient outer ring: second context + favourites, shown whenever no folder is unfolded.
        // A null entry is a gap that separates the two groups.
        List<MenuEntry> _amb = new List<MenuEntry>();
        // the centre as a button (alignment wheel: "centre"); null = the centre shows the title and goes back
        MenuEntry _center;
        /// Icon to draw for an entry instead of its own (alignment: anchor icons while Shift is held).
        public Func<MenuEntry, string> IconFor;
        /// Centre text for a hovered entry: { small line, name, hint } — or null for the plain label.
        public Func<MenuEntry, string[]> Describe;
        /// While Alt/Shift is held: the short label of an entry's alternative behaviour, or null if it has none.
        public Func<MenuEntry, string> AltLabelFor;
        /// While Alt/Shift is held: the icon of that alternative (null: keep the entry's own).
        public Func<MenuEntry, string> AltIconFor;
        /// A modifier that changes what the wheel does is held: the ring glows in the accent colour.
        public bool AltActive;
        /// This wheel has at least one entry whose behaviour changes with Alt/Shift (so others can be dimmed).
        public bool AltHasAny;
        double _altVis;   // 0..1: the modifier glow fades in and out instead of snapping
        /// Entries that can't run now (an EDITKIT action the installed EDITKIT no longer has): drawn dimmed.
        public Func<MenuEntry, bool> Unavailable;
        double _ambA0, _ambStep;
        bool AmbShown => _subParent < 0 && _amb.Count > 0 && !Searching;
        /// Something is drawn on the outer ring: an unfolded folder or the ambient ring.
        bool OuterShown => (SubOpen && _sub.Count > 0) || AmbShown;
        List<MenuEntry> Outer => SubOpen ? _sub : AmbShown ? _amb : _sub;
        double OuterA0 => SubOpen ? _subA0 : _ambA0;
        double OuterStep => SubOpen ? _subStep : _ambStep;

        Zone _zone = Zone.None;           // raw pointer zone
        int _index = -1;

        // --- type-to-search ------------------------------------------------------------------
        string _query;                    // null when not searching
        int _caret, _anchor;              // search box caret and selection anchor
        double _scroll;                   // horizontal scroll of a query wider than the centre
        List<string> _details = new List<string>();
        string _searchInfo = "";
        int _kbIndex;
        bool _kbActive;                   // keyboard owns the highlight until the pointer moves
        double _kbPx, _kbPy, _dead = 40;
        public bool Searching => _query != null;
        int SearchSel => !Searching || _items.Count == 0 ? -1 : (_kbActive || _zone != Zone.Main ? Math.Min(_kbIndex, _items.Count - 1) : _index);
        public MenuEntry SearchSelected => Searching ? ItemAt(SearchSel) : null;
        public int SearchSelIndex => SearchSel;

        public Zone HoverZone => !Searching ? _zone : _zone == Zone.Center ? Zone.Center : SearchSel >= 0 ? Zone.Main : Zone.None;
        public int HoverIndex => !Searching ? _index : HoverZone == Zone.Main ? SearchSel : -1;
        public bool CenterHovered => HoverZone == Zone.Center;
        /// The pointer is physically over a segment or button (search keeps a keyboard highlight
        /// even when it isn't — clicks must not act on that).
        public bool PointerOnItem => _zone == Zone.Main || _zone == Zone.Sub || _zone == Zone.Dock || (_zone == Zone.Center && _center != null && !Searching);
        /// List search: the pointer is over the panel but not on a result (clicks there do nothing).
        public bool PointerOnPanel => ListMode && _onPanel;
        /// On the gap between the two groups of the ambient ring: a click there does nothing.
        public bool PointerOnGap => _onGap;
        bool _onGap;
        public int SubParent => _subParent;
        public bool SubOpen => _subParent >= 0;
        public MenuEntry Hovered => EntryAt(HoverZone, HoverIndex);
        public int Count => _items.Count;
        public MenuEntry ItemAt(int i) => i >= 0 && i < _items.Count ? _items[i] : null;

        public MenuEntry EntryAt(Zone z, int i)
        {
            if (z == Zone.Center) return Searching ? null : _center;
            var list = z == Zone.Main ? _items : z == Zone.Sub ? Outer : z == Zone.Dock ? _dock : null;
            return list != null && i >= 0 && i < list.Count ? list[i] : null;
        }

        // --- animation -----------------------------------------------------------------------
        readonly Stopwatch _clock = Stopwatch.StartNew();
        double _lastT;
        double _open;
        double _phaseStart, _phaseFrom, _phaseTo, _phaseDur;
        Zone _flashZone = Zone.None; int _flash = -1;
        string _toast; bool _toastError, _toastBusy; double _toastStart = -1, _toastUntil;
        /// Favourite numbers shown on segments (1–9), when digits run favourites.
        public Dictionary<MenuEntry, int> Numbers;
        /// Shift+1–7 run the floating buttons: show each one's figure under it.
        public bool DockNumbers;
        /// Name of the last action run: shown faintly at the top of the hub as "0 ↻ name" (0 repeats it).
        public string RepeatLabel;
        /// Faint reminder under the title that typing searches (null: hidden).
        public string SearchHint;
        /// "OrbitIt 0.13.0 available" under the wheel until the user updates (Urgent: this version was withdrawn).
        public string UpdateHint;
        public bool UpdateUrgent;
        // --- secrets: purely decorative, short, they never touch AE ---------------------------
        double _spinStart = -1e9, _pulseStart = -1e9;
        const double SpinMs = 900, PulseMs = 1300;
        static bool CalmMotion => !SystemParameters.ClientAreaAnimation;   // Windows "show animations" off
        /// One full turn of the wheel.
        public void Spin() { if (CalmMotion) { Pulse(); return; } _spinStart = Now; Kick(); }
        /// A soft accent ring that widens and fades around the wheel.
        public void Pulse() { _pulseStart = Now; Kick(); }
        bool _animating;
        public bool RingVisible => _phaseTo > 0 || _open > 0.001;
        public bool Busy => RingVisible || _toast != null;
        public event Action Idle;

        static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        static readonly Typeface Regular = new Typeface(UiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Typeface Semibold = new Typeface(UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        static readonly Typeface Heavy = new Typeface(UiFont, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        static Color A(Color c, double a) => Color.FromArgb((byte)Math.Max(0, Math.Min(255, a * 255)), c.R, c.G, c.B);
        static readonly Color White = Colors.White;

        double Now => _clock.Elapsed.TotalMilliseconds;

        public void SetMenu(List<MenuEntry> items, string title, string subtitle, bool canGoBack, Color? inherit,
                            bool disconnected, List<MenuEntry> dock, List<MenuEntry> outer = null, MenuEntry center = null)
        {
            _center = center;
            _items = items ?? new List<MenuEntry>();
            _dock = dock ?? new List<MenuEntry>();
            _amb = outer ?? new List<MenuEntry>();
            _title = title ?? ""; _subtitle = subtitle ?? "";
            _canGoBack = canGoBack; _inherit = inherit; _disconnected = disconnected;
            _h = new double[_items.Count];
            _hd = new double[_dock.Count];
            _subParent = -1; _sub = new List<MenuEntry>(); _hs = new double[_amb.Count]; _subVis = 0;
            _dockBlocked = false;   // a ring left open over the dock on the last level must not hide it here
            LayoutAmbient();
            _zone = Zone.Center; _index = -1;
            _query = null;
            _flash = -1; _flashZone = Zone.None;
            _toast = null;
            Numbers = null;
            _flipFrom = null;
            Phase(0, 1, 170);
        }

        /// New centre title/subtitle without rebuilding the menu (e.g. Comp ⇄ Selection).
        public void SetTitle(string title, string subtitle) { _title = title ?? ""; _subtitle = subtitle ?? ""; Kick(); }
        /// Redraw (something the drawing depends on changed, such as the modifier keys).
        public void Refresh() => Kick();

        /// Shows the folder at main index `i` as the outer ring (or closes it with -1).
        public void OpenSub(int i)
        {
            if (i == _subParent) return;
            var parent = ItemAt(i);
            if (parent == null || !parent.IsFolder) { CloseSub(); return; }
            _subParent = i;
            _sub = parent.Items ?? new List<MenuEntry>();
            _hs = new double[_sub.Count];
            int m = Math.Max(1, _sub.Count);
            double mainStep = 2 * Math.PI / Math.Max(1, _items.Count);
            double mid = -Math.PI / 2 + i * mainStep;
            _subStep = Math.Min(2 * Math.PI / m, SubMaxStep);
            _subA0 = mid - _subStep * m / 2;
            _subVis = 0;
            _subOpenedAt = Now;
            UpdateDockBlocked();
            Kick();
        }

        public void CloseSub()
        {
            if (_subParent < 0) return;
            _subParent = -1;
            _sub = new List<MenuEntry>();
            _hs = new double[_amb.Count];
            UpdateDockBlocked();
            Kick();
        }

        /// Angle at the middle of ambient slot `i` (tests and renders).
        public double AmbientAngle(int i) => _ambA0 + (i + 0.5) * _ambStep;

        /// The ambient ring sits centred at the top and stops short of the dock at the bottom.
        void LayoutAmbient()
        {
            int n = _amb.Count;
            if (n == 0) { _ambStep = 0; _ambA0 = 0; return; }
            double span = 2 * Math.PI;
            if (_dock.Count > 0)
            {
                double halfW = (_dock.Count - 1) * DockSpacing / 2 + DockR + 6;
                span -= 2 * (Math.Atan2(halfW, DockY) + 0.1);
            }
            _ambStep = Math.Min(AmbMaxStep, span / n);
            _ambA0 = -Math.PI / 2 - _ambStep * n / 2;
        }

        /// The dock hides while an outer ring sweeps over the bottom of the menu.
        void UpdateDockBlocked()
        {
            _dockBlocked = false;
            if (_subParent < 0 || _dock.Count == 0) return;
            double halfW = ((_dock.Count - 1) * DockSpacing / 2 + DockR + 6);
            double halfSpan = Math.Atan2(halfW, DockY);
            double down = Math.PI / 2;
            double total = _subStep * _sub.Count;
            double rel = Norm(down - _subA0);
            // overlap if the arc [a0, a0+total] intersects [down-halfSpan, down+halfSpan]
            _dockBlocked = total >= 2 * Math.PI - 1e-6 || rel <= total + halfSpan || rel >= 2 * Math.PI - halfSpan;
        }

        /// Replaces the ring with search results (keeps the menu open and in place). `kinds` is
        /// each result's kind label, `subs` its category; the list layout groups by kind.
        public void SetSearch(string query, List<MenuEntry> results, List<string> kinds, List<string> subs, string info)
        {
            if (_query == null)
            {
                _listOpenedAt = Now;
                _listFlipped = false;
                if (ListSearch && RingVisible && FlipDur > 0)
                {
                    StartFlip();                                           // the ring as it is now turns away
                    _listFlipped = true;
                    _listOpenedAt = _flipStart + FlipDur / 2 - 40;         // rows fill in once the list faces front
                }
                else if (ListSearch && FlipDur <= 0) _listOpenedAt = Now - 10000;   // 0 ms: the list is just there
            }
            _query = query;
            results = results ?? new List<MenuEntry>();
            kinds = kinds ?? new List<string>();
            subs = subs ?? new List<string>();
            string K(int i) => i < kinds.Count ? kinds[i] ?? "" : "";
            string Sb(int i) => i < subs.Count ? subs[i] ?? "" : "";
            var order = Enumerable.Range(0, results.Count).ToList();
            if (ListSearch) order = order.GroupBy(K).SelectMany(g => g).ToList();   // best kind first, rank kept inside
            _items = order.Select(i => results[i]).ToList();
            _kinds = order.Select(K).ToList();
            _subs = order.Select(Sb).ToList();
            _details = order.Select(i => K(i) + (Sb(i).Length > 0 ? " · " + Sb(i) : "")).ToList();
            _searchInfo = info ?? "";
            _h = new double[_items.Count];
            _subParent = -1; _sub = new List<MenuEntry>(); _hs = new double[0];
            UpdateDockBlocked();
            _kbIndex = 0; _kbActive = true; _kbPx = _px; _kbPy = _py;
            SetPointer(_px, _py, _dead);
            _kbActive = true;
        }

        /// Leaves search mode and shows `items` again.
        public void SetCaret(int caret, int anchor)
        {
            _caret = caret; _anchor = anchor;
            Kick();
        }

        public void EndSearch(List<MenuEntry> items)
        {
            if (ListMode && RingVisible && FlipDur > 0) StartFlip();                      // the list turns away, the ring comes back
            _query = null; _scroll = 0;
            _items = items ?? new List<MenuEntry>();
            _h = new double[_items.Count];
            _hs = new double[_amb.Count];
            SetPointer(_px, _py, _dead);
        }

        public void MoveHighlight(int delta)
        {
            if (!Searching || _items.Count == 0) return;
            int n = _items.Count;
            _kbIndex = ((SearchSel < 0 ? 0 : SearchSel) + delta + n) % n;
            _kbActive = true; _kbPx = _px; _kbPy = _py;
            Kick();
        }

        int _pageCount = 1, _pageIndex;
        bool _lastIsRecent;
        public void SetPages(int count, int index, bool lastIsRecent) { _pageCount = count; _pageIndex = index; _lastIsRecent = lastIsRecent; Kick(); }

        /// Lighter entrance than a full open, for switching pages with the wheel.
        public void TurnPage() => Phase(0.55, 1, 150);

        public void Close(Zone z, int index)
        {
            _flashZone = z; _flash = index;
            Phase(_open, 0, index >= 0 ? 150 : 110);
        }

        /// Jumps every animation to its end state (offline rendering).
        public void Settle()
        {
            _phaseStart -= 10000; _subOpenedAt -= 10000; _listOpenedAt -= 10000;
            if (_toast != null) _toastStart -= 10000;
            if (FreezeFlip < 0) _flipFrom = null;
            _open = _phaseTo; _subVis = SubOpen ? 1 : 0;
            for (int i = 0; i < _h.Length; i++) _h[i] = (HoverZone == Zone.Main && i == HoverIndex) || i == _subParent ? 1 : 0;
            if (Searching && SearchSel >= 0 && SearchSel < _h.Length) _h[SearchSel] = 1;
            for (int i = 0; i < _hs.Length; i++) _hs[i] = HoverZone == Zone.Sub && i == HoverIndex ? 1 : 0;
            for (int i = 0; i < _hd.Length; i++) _hd[i] = HoverZone == Zone.Dock && i == HoverIndex ? 1 : 0;
        }

        public void HideNow()
        {
            _phaseTo = 0; _open = 0; _toast = null; _flash = -1;
            InvalidateVisual();
        }

        public void ShowToast(string text, bool error, bool busy = false)
        {
            bool keep = _toast != null && ToastOnScreen();
            _toast = text; _toastError = error; _toastBusy = busy;
            if (!keep) _toastStart = Now;     // replacing a toast on screen doesn't slide it in again
            _toastUntil = busy ? double.MaxValue / 4 : Now + 1700 + text.Length * 18;
            Kick();
        }
        bool ToastOnScreen() => Now - _toastStart > 140 && Now < _toastUntil;

        /// Ends a "working…" toast (the result toast replaces it, or it fades out).
        public void EndBusyToast()
        {
            if (_toast == null || !_toastBusy) return;
            _toastBusy = false;
            _toastUntil = Now;
            Kick();
        }
        public bool BusyToast => _toast != null && _toastBusy;

        void Phase(double from, double to, double dur)
        {
            _phaseFrom = from; _phaseTo = to; _phaseDur = dur; _phaseStart = Now;
            Kick();
        }

        static double Norm(double a) { a %= 2 * Math.PI; return a < 0 ? a + 2 * Math.PI : a; }
        bool DockVisible => _dock.Count > 0 && !_dockBlocked && !Searching;
        static double DockX(int i, int n) => (i - (n - 1) / 2.0) * DockSpacing;

        /// Pointer offset from the ring centre in design units → hovered zone/index.
        public void SetPointer(double dx, double dy, double deadRadius)
        {
            _dead = deadRadius;
            if (Searching && _kbActive && Math.Abs(dx - _kbPx) + Math.Abs(dy - _kbPy) > 8) _kbActive = false;
            _px = dx; _py = dy;
            _pDist = Math.Sqrt(dx * dx + dy * dy);
            _pAngle = Math.Atan2(dy, dx);
            _onGap = false;
            Zone zone = Zone.None; int idx = -1;

            if (ListMode)
            {
                var rows = new List<ListRow>();
                _onPanel = ListLayout(rows).Contains(dx, dy);
                foreach (var r in rows)
                    if (r.Index >= 0 && r.R.Contains(dx, dy)) { zone = Zone.Main; idx = r.Index; break; }
                _zone = zone; _index = idx;
                Kick();
                return;
            }

            if (DockVisible)
            {
                for (int i = 0; i < _dock.Count; i++)
                {
                    double bx = DockX(i, _dock.Count), by = DockY;
                    if ((dx - bx) * (dx - bx) + (dy - by) * (dy - by) <= (DockR + 5) * (DockR + 5)) { zone = Zone.Dock; idx = i; break; }
                }
            }
            if (zone == Zone.None)
            {
                if (_pDist < deadRadius) zone = _pDist < RCenter ? Zone.Center : Zone.None;
                else
                {
                    // Hits are bounded to the drawn rings (plus a small margin): pointing past
                    // them selects nothing, so a click out there never runs a segment.
                    if (OuterShown && _pDist >= ROut + 4 && _pDist <= SubOut + HitMargin)
                    {
                        var outer = Outer; double a0 = OuterA0, stp = OuterStep;
                        double rel = Norm(_pAngle - a0), total = stp * outer.Count;
                        if (rel < total) { zone = Zone.Sub; idx = Math.Min(outer.Count - 1, (int)(rel / stp)); }
                        else if (rel < total + stp * 0.35) { zone = Zone.Sub; idx = outer.Count - 1; }
                        else if (rel > 2 * Math.PI - stp * 0.35) { zone = Zone.Sub; idx = 0; }
                        if (zone == Zone.Sub && outer[idx] == null) { zone = Zone.None; idx = -1; _onGap = true; }   // the gap between groups
                    }
                    if (zone == Zone.None && _items.Count > 0 && _pDist <= ROut + HitMargin)
                    {
                        double step = 360.0 / _items.Count;
                        double deg = _pAngle * 180 / Math.PI + 90 + step / 2;
                        deg = ((deg % 360) + 360) % 360;
                        zone = Zone.Main; idx = Math.Min(_items.Count - 1, (int)(deg / step));
                    }
                }
            }
            _zone = zone; _index = idx;
            Kick();
        }

        void Kick()
        {
            if (!_animating)
            {
                _animating = true;
                _lastT = Now;
                CompositionTarget.Rendering += OnFrame;
            }
            InvalidateVisual();
        }

        static bool Approach(double[] arr, Func<int, bool> on, double k)
        {
            bool settled = true;
            for (int i = 0; i < arr.Length; i++)
            {
                double target = on(i) ? 1 : 0;
                arr[i] += (target - arr[i]) * k;
                if (Math.Abs(target - arr[i]) > 0.002) settled = false; else arr[i] = target;
            }
            return settled;
        }

        void OnFrame(object sender, EventArgs e)
        {
            double t = Now, dt = Math.Min(50, t - _lastT) / 1000.0;
            _lastT = t;
            bool settled = true;

            double p = _phaseDur <= 0 ? 1 : Math.Min(1, (t - _phaseStart) / _phaseDur);
            double eased = _phaseTo > _phaseFrom ? 1 - Math.Pow(1 - p, 3) : p * p;
            _open = _phaseFrom + (_phaseTo - _phaseFrom) * eased;
            if (p < 1) settled = false;
            // keep drawing until the staggered segments and the dock have faded in
            if (_phaseTo > 0 && t - _phaseStart < Math.Max(Math.Max(250, 150 + 14 * _items.Count), AmbShown ? 250 + 12 * _amb.Count : 0)) settled = false;
            if (ListMode && t - _listOpenedAt < 200 + 12 * _items.Count) settled = false;
            if (_flipFrom != null)
            {
                if (t - _flipStart < FlipDur) settled = false;
                else if (FreezeFlip < 0) _flipFrom = null;
            }

            double k = 1 - Math.Exp(-dt * 22);
            settled &= Approach(_h, i => (HoverZone == Zone.Main && i == HoverIndex) || i == _subParent || (_flashZone == Zone.Main && i == _flash), k * (Searching ? 1.6 : 1));
            settled &= Approach(_hs, i => (HoverZone == Zone.Sub && i == HoverIndex) || (_flashZone == Zone.Sub && i == _flash), k);
            settled &= Approach(_hd, i => (HoverZone == Zone.Dock && i == HoverIndex) || (_flashZone == Zone.Dock && i == _flash), k);

            if (SubOpen)
            {
                double target = Clamp01((t - _subOpenedAt) / 190);
                _subVis = 1 - Math.Pow(1 - target, 3);
                if (target < 1) settled = false;
                // the outer segments stagger in (12 ms apart, 170 ms each): keep drawing until the last one lands
                if (t - _subOpenedAt < 170 + 12 * _sub.Count) settled = false;
            }

            double altTarget = AltActive ? 1 : 0;
            _altVis += (altTarget - _altVis) * (1 - Math.Exp(-dt * (AltActive ? 18 : 26)));
            if (Math.Abs(altTarget - _altVis) > 0.004) settled = false; else _altVis = altTarget;
            if (Still) _altVis = altTarget;

            if (t - _spinStart < SpinMs || t - _pulseStart < PulseMs) settled = false;
            if (_toast != null)
            {
                if (t > _toastUntil + 220) _toast = null;
                else settled = false;
            }

            InvalidateVisual();
            if (settled)
            {
                CompositionTarget.Rendering -= OnFrame;
                _animating = false;
                if (!Busy) Idle?.Invoke();
            }
        }

        // ----------------------------------------------------------------------------------
        protected override void OnRender(DrawingContext dc)
        {
            double t = Now;
            if (_open > 0.001 && _items != null)
            {
                _ringScale = 0.9 + 0.1 * _open;
                dc.PushTransform(new TranslateTransform(CenterDip.X, CenterDip.Y));
                dc.PushTransform(new ScaleTransform(RenderScale * _ringScale, RenderScale * _ringScale));
                dc.PushOpacity(_open);
                double sp = (t - _spinStart) / SpinMs;
                bool spinning = sp >= 0 && sp < 1;
                if (spinning) dc.PushTransform(new RotateTransform(360 * (sp < 0.5 ? 4 * sp * sp * sp : 1 - Math.Pow(-2 * sp + 2, 3) / 2)));
                if (_flipFrom != null && (FreezeFlip >= 0 || t - _flipStart < FlipDur)) DrawFlip(dc, t);
                else DrawMenu(dc, t);
                if (spinning) dc.Pop();
                DrawPulse(dc, t);
                dc.Pop(); dc.Pop(); dc.Pop();
            }
            if (_toast != null) DrawToast(dc, t);
        }

        /// A search row that changes with the held modifier: the same accent wash and outline as on the ring.
        void DrawAltLitRow(DrawingContext dc, Rect r, double v)
        {
            var col = Acc;
            var lit = Theme.Glass ? Theme.Lerp(col, White, 0.3) : col;
            double rad = Theme.SquareDock ? 2 : Math.Min(Theme.Corner + 2, 9);
            var g = new RectangleGeometry(r, rad, rad);
            dc.DrawGeometry(new LinearGradientBrush(A(lit, 0.26 * v), A(col, 0.08 * v), 0), null, g);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(A(lit, 0.85 * v)), 1.2), g);
        }

        /// An option that changes with the held modifier: accent wash, outline and a soft outer bloom.
        void DrawAltLit(DrawingContext dc, Geometry sector, double r0, double r1, double mid, double v)
        {
            var col = Acc;
            var lit = Theme.Glass ? Theme.Lerp(col, White, 0.3) : col;
            var c0 = Polar(r0, mid); var c1 = Polar(r1, mid);
            var wash = new LinearGradientBrush(A(col, 0.10 * v), A(lit, 0.32 * v), c0, c1) { MappingMode = BrushMappingMode.Absolute };
            dc.DrawGeometry(wash, null, sector);
            for (int i = 2; i >= 1; i--)
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(A(col, 0.12 * v)), 2 + i * 3) { LineJoin = PenLineJoin.Round }, sector);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(A(lit, 0.9 * v)), 1.4) { LineJoin = PenLineJoin.Round }, sector);
        }

        void DrawPulse(DrawingContext dc, double t)
        {
            double p = (t - _pulseStart) / PulseMs;
            if (p < 0 || p >= 1) return;
            double e = 1 - Math.Pow(1 - p, 3), r = ROut + 4 + 28 * e;
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(A(Acc, 0.55 * (1 - p))), 3 - 2 * p), new Point(0, 0), r, r);
        }

        Color ColorOf(MenuEntry e, Zone z)
        {
            if (Theme.FixedAccent is Color fixedAcc) return fixedAcc;   // AE-like: selection is always AE blue
            if (e?.Color is Color c) return c;
            if (z == Zone.Sub && ItemAt(_subParent)?.Color is Color pc) return pc;
            return _inherit ?? Acc;
        }

        // --- theme painting --------------------------------------------------------------------
        double _ringScale = 1;
        Brush _bd, _rim, _sheen, _shade;
        Color _g1, _g2;

        /// Per-frame brushes shared by every surface (they depend on accent, scale and backdrop).
        void PrepareBrushes()
        {
            var T = Theme;
            _bd = _rim = _sheen = _shade = null;
            if (T.Glass)
            {
                if (Backdrop != null)
                {
                    // The snapshot covers the window; map it so it stays still while the ring scales.
                    double s = RenderScale * _ringScale;
                    _bd = new ImageBrush(Backdrop)
                    {
                        Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = new Rect(-CenterDip.X / s, -CenterDip.Y / s, 2 * CenterDip.X / s, 2 * CenterDip.Y / s),
                    };
                }
                // light falls from the top-left: bright rim there, faint in the middle, a glint opposite
                var rim = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(-SubOut, -SubOut), EndPoint = new Point(SubOut, SubOut) };
                rim.GradientStops.Add(new GradientStop(A(White, 0.62 * T.Rim), 0.2));
                rim.GradientStops.Add(new GradientStop(A(White, 0.10 * T.Rim), 0.5));
                rim.GradientStops.Add(new GradientStop(A(White, 0.30 * T.Rim), 0.8));
                _rim = rim;
                var sheen = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, -SubOut), EndPoint = new Point(0, ROut * 0.3) };
                sheen.GradientStops.Add(new GradientStop(A(White, T.Sheen), 0));
                sheen.GradientStops.Add(new GradientStop(A(White, 0), 1));
                _sheen = sheen;
            }
            if (T.Gradient)
            {
                _g1 = Acc; _g2 = Theme.HueShift(Acc, T.GradHue);
                var shade = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = new Point(0, 0), GradientOrigin = new Point(0, 0), RadiusX = SubOut, RadiusY = SubOut };
                shade.GradientStops.Add(new GradientStop(A(Colors.Black, T.Depth), RIn / SubOut));
                shade.GradientStops.Add(new GradientStop(A(Colors.Black, 0), ROut / SubOut));
                _shade = shade;
            }
        }

        /// Gradient theme: the accent sweeps into a second hue from the top of the ring to the bottom.
        Color GradAt(double angle) => Theme.Lerp(_g1, _g2, (1 - Math.Cos(angle + Math.PI / 2)) / 2);

        static LinearGradientBrush Linear(Color a, Color b, Point p0, Point p1) =>
            new LinearGradientBrush(a, b, 0) { MappingMode = BrushMappingMode.Absolute, StartPoint = p0, EndPoint = p1 };

        /// Paints one surface (segment, centre, floating button) in the current theme.
        /// `col` tints highlights, `h` is the hover amount, `grad` the gradient theme's fill.
        void Surface(DrawingContext dc, Geometry g, Color col, double h, bool active, Brush grad, double smoke = 1)
        {
            var T = Theme;
            if (T.Glass)
            {
                if (_bd != null) dc.DrawGeometry(_bd, null, g);
                else dc.DrawGeometry(new SolidColorBrush(A(T.Seg, 0.9)), null, g);
                dc.DrawGeometry(new SolidColorBrush(A(Colors.Black, Math.Min(0.9, T.Tint * smoke))), null, g);   // keeps labels legible
                dc.DrawGeometry(new SolidColorBrush(A(White, T.Frost + 0.12 * h)), null, g);
                dc.DrawGeometry(_sheen, null, g);
                if (h > 0.01) dc.DrawGeometry(new SolidColorBrush(A(col, (active ? 0.3 : 0.22) * h)), null, g);
                dc.DrawGeometry(null, new Pen(_rim, 1 + 0.5 * h), g);
                return;
            }
            dc.DrawGeometry(new SolidColorBrush(A(T.Seg, T.SegAlpha)), T.SegLine.A > 0 ? new Pen(new SolidColorBrush(T.SegLine), 1) : null, g);
            if (T.Gradient && grad != null)
            {
                dc.PushOpacity(T.GradIntensity + (Math.Max(0.92, T.GradIntensity) - T.GradIntensity) * h);
                dc.DrawGeometry(grad, null, g);
                dc.Pop();
                dc.DrawGeometry(_shade, null, g);
                if (h > 0.01) dc.DrawGeometry(new SolidColorBrush(A(White, 0.1 * h)), null, g);
                return;
            }
            if (h > 0.01)
                dc.DrawGeometry(new SolidColorBrush(A(col, T.SolidHighlight ? T.Highlight * h : Math.Min(1, T.Highlight * (active ? 1.4 : 1)) * h)), null, g);
        }

        // glass sits on arbitrary footage, so its resting text/icons are brighter
        Color IconColor(double h) => Theme.SolidHighlight ? Theme.Lerp(Theme.Icon, White, h) : A(Theme.Icon, (Theme.Glass ? 0.9 : 0.66) + (Theme.Glass ? 0.1 : 0.34) * h);
        Color LabelColor(double h) => Theme.SolidHighlight ? Theme.Lerp(Theme.Text, White, h) : A(Theme.Text, (Theme.Glass ? 0.85 : 0.55) + (Theme.Glass ? 0.15 : 0.45) * h);

        /// Small marker for folders / coloured items: a dot, or an AE-style label square.
        void Marker(DrawingContext dc, Point p, double r, Color c)
        {
            if (Theme.SquareDock) dc.DrawRoundedRectangle(new SolidColorBrush(c), null, new Rect(p.X - r * 1.15, p.Y - r * 1.15, r * 2.3, r * 2.3), 1, 1);
            else dc.DrawEllipse(new SolidColorBrush(c), null, p, r, r);
        }

        void DrawMenu(DrawingContext dc, double t)
        {
            var T = Theme;
            PrepareBrushes();
            if (ListMode) { DrawList(dc, t); return; }
            DrawShadow(dc, ROut, T.ShadowAlpha);
            if (SubOpen) DrawShadow(dc, SubOut - 10, T.ShadowAlpha * 0.7 * _subVis);
            else if (AmbShown) DrawShadow(dc, SubOut - 10, T.ShadowAlpha * 0.5 * _open);

            int n = _items.Count;
            double step = n > 0 ? 2 * Math.PI / n : 0;
            double sinceOpen = t - _phaseStart;
            if (T.SquareDock)
            {
                // AE-like: one solid panel behind the ring, so gaps read as panel dividers
                dc.DrawEllipse(new SolidColorBrush(T.Center), new Pen(new SolidColorBrush(T.CenterLine), 1), new Point(0, 0), ROut + 1, ROut + 1);
                if (OuterShown)
                {
                    double a0 = OuterA0, a1 = OuterA0 + OuterStep * Outer.Count;
                    if (a1 - a0 >= 2 * Math.PI - 1e-6) a1 = a0 + 2 * Math.PI - 1e-4;
                    dc.PushOpacity(SubOpen ? _subVis : _open);
                    dc.DrawGeometry(new SolidColorBrush(T.Center), new Pen(new SolidColorBrush(T.CenterLine), 1), Sector(SubIn - 1, SubOut + 1, a0, a1, 0, 0));
                    dc.Pop();
                }
            }
            if (Searching && n == 0)
            {
                // no results: keep the ring's silhouette so the menu doesn't jump around
                Surface(dc, Sector(RIn, ROut, -Math.PI / 2, 1.5 * Math.PI - 1e-4, 0, 0), Acc, 0, false, null);
            }
            for (int i = 0; i < n; i++)
            {
                double h = _h.Length > i ? _h[i] : 0;
                double st = _phaseTo > 0 && !Searching ? Ease(Clamp01((sinceOpen - i * 14) / 150)) : 1;
                double mid = -Math.PI / 2 + i * step;
                double r0 = RIn + 2 * h - (1 - st) * 8, r1 = ROut + 8 * h - (1 - st) * 14;
                DrawSegment(dc, _items[i], Zone.Main, r0, r1, mid - step / 2, mid + step / 2, step, h, st, i == _subParent);
            }

            if (SubOpen && _sub.Count > 0)
            {
                for (int i = 0; i < _sub.Count; i++)
                {
                    double h = _hs.Length > i ? _hs[i] : 0;
                    double st = Ease(Clamp01((t - _subOpenedAt - i * 12) / 170));
                    double a0 = _subA0 + i * _subStep, a1 = a0 + _subStep;
                    double r0 = SubIn, r1 = SubIn + (SubOut - SubIn) * (0.55 + 0.45 * st) + 6 * h;
                    DrawSegment(dc, _sub[i], Zone.Sub, r0, r1, a0, a1, _subStep, h, st, false);
                }
            }
            else if (AmbShown)
            {
                for (int i = 0; i < _amb.Count; i++)
                {
                    if (_amb[i] == null) continue;
                    double h = _hs.Length > i ? _hs[i] : 0;
                    double st = _phaseTo > 0 ? Ease(Clamp01((sinceOpen - 70 - i * 12) / 170)) : 1;
                    double a0 = _ambA0 + i * _ambStep, a1 = a0 + _ambStep;
                    double r0 = SubIn, r1 = SubIn + (SubOut - SubIn) * (0.55 + 0.45 * st) + 6 * h;
                    dc.PushOpacity(0.35 + 0.65 * st);
                    DrawSegment(dc, _amb[i], Zone.Sub, r0, r1, a0, a1, _ambStep, h, st, false);
                    dc.Pop();
                }
            }
            else if (SubOpen)
            {
                // empty folder: a hairline arc hints that it is open
                var mid = -Math.PI / 2 + _subParent * step;
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(A(T.Text, 0.2 * _subVis)), 1.5), Arc(SubIn + 4, mid - 0.3, mid + 0.3));
            }

            DrawCenter(dc);
            if (_pageCount > 1 && !Searching) DrawPageDots(dc);
            DrawDirection(dc);
            if (Searching) DrawDetail(dc);
            else if (_dock.Count > 0) DrawDock(dc, t);
            if (!Searching && !SubOpen && !_disconnected && !string.IsNullOrEmpty(SearchHint)) DrawSearchHint(dc, t);
            if (!Searching && !SubOpen && !string.IsNullOrEmpty(UpdateHint)) DrawUpdateHint(dc, t);
        }

        /// Soft drop shadow under a ring whose outer radius is `r`.
        void DrawShadow(DrawingContext dc, double r, double alpha)
        {
            if (alpha <= 0.005) return;
            double spread = Theme.ShadowSpread, rs = r + spread * 0.85;
            var shadow = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.52), RadiusX = 0.5, RadiusY = 0.5 };
            shadow.GradientStops.Add(new GradientStop(A(Colors.Black, alpha), 0));
            shadow.GradientStops.Add(new GradientStop(A(Colors.Black, alpha * 0.72), (rs - spread) / rs));
            shadow.GradientStops.Add(new GradientStop(A(Colors.Black, 0), 1));
            dc.DrawEllipse(shadow, null, new Point(0, Theme.SquareDock ? 2 : 4), rs, rs);
        }

        void DrawSegment(DrawingContext dc, MenuEntry e, Zone zone, double r0, double r1, double a0, double a1,
                         double step, double h, double st, bool active)
        {
            var T = Theme;
            var col = ColorOf(e, zone);
            double mid = (a0 + a1) / 2;
            var sector = Sector(r0, r1, a0, a1, T.Gap, T.Corner);
            dc.PushOpacity(st);
            Brush grad = null;
            if (T.Gradient)
            {
                // one continuous sweep; an item's own colour only shows in its marker
                double rm = (r0 + r1) / 2;
                grad = Linear(GradAt(a0), GradAt(a1), Polar(rm, a0), Polar(rm, a1));
            }
            Surface(dc, sector, col, h, active, grad);
            string altLabel = AltActive ? AltLabelFor?.Invoke(e) : null;
            if (altLabel != null) DrawAltLit(dc, sector, r0, r1, mid, Still ? 1 : _altVis);
            if (h > 0.01 && !T.SolidHighlight && (T.Glass || T.Gradient || T.Edge > 0))
            {
                // highlight edge along the outer arc
                double inset = (T.Gap / 2 + 1.5 + T.Corner * 0.9) / r1;
                var edgeCol = T.Gradient || T.Glass ? A(White, (T.Glass ? 0.75 : 0.9) * h) : A(col, 0.95 * h);
                var cap = T.Corner > 3 ? PenLineCap.Round : PenLineCap.Flat;
                var edge = new Pen(new SolidColorBrush(edgeCol), T.Glass ? 2 : T.Gradient ? 2.5 : T.Edge) { StartLineCap = cap, EndLineCap = cap };
                dc.DrawGeometry(null, edge, Arc(r1 - (T.Glass ? 2.5 : 1.5), a0 + inset, a1 - inset));
            }

            bool onSolid = T.SolidHighlight && h > 0.5;
            if (Numbers != null && !Searching && Numbers.TryGetValue(e, out int num))
            {
                // favourite number (press it while the menu is open): a big figure behind the icon,
                // in the segment's first corner and cut by its outer edge
                double size = Math.Max(22, Math.Min((r1 - r0) * 0.92, 44));
                var nt = Text(num.ToString(CultureInfo.InvariantCulture), size, Heavy,
                              onSolid ? A(White, 0.4) : A(T.Text, 0.2 + 0.2 * h), size, 1);
                double ang = a0 + (T.Gap / 2 + size * 0.30) / r1;
                // how far the figure reaches toward the edge depends on the angle (a digit is taller than wide): keep the cut about a third all around the ring
                double reach = Math.Abs(Math.Cos(ang)) * size * 0.29 + Math.Abs(Math.Sin(ang)) * size * 0.36;
                // the figure stands above its baseline, so in the upper half it reaches the edge sooner: pull it in a little there
                double up = Math.Max(0, -Math.Sin(ang)) * size * 0.13;
                var at = Polar(r1 - reach * 0.34 - up, ang);
                dc.PushClip(sector);
                dc.DrawText(nt, new Point(at.X - nt.MaxTextWidth / 2, at.Y - (nt.Baseline - size * 0.31)));
                dc.Pop();
            }

            double rMid = (r0 + r1) / 2;
            var c = Polar(rMid, mid);
            // While Alt is held: entries with an alternative behaviour show its short label; the rest dim.
            bool altDim = (AltActive && AltHasAny && altLabel == null && !e.IsFolder) || (Unavailable?.Invoke(e) ?? false);
            string lblText = altLabel ?? e.Label;
            bool label = (ShowLabels || Searching) && !string.IsNullOrEmpty(lblText);
            bool twoLines = Searching && zone == Zone.Main;
            double iconY = label ? c.Y - (twoLines ? 12 : 7) : c.Y;
            double below = twoLines ? 11 : zone == Zone.Sub ? 13 : 14;
            FormattedText ft = null;
            if (label)
            {
                var fit = FitLabel(r0, r1, a0, a1, T.Gap / 2 + 2, lblText, zone == Zone.Sub || twoLines ? 10 : 10.5, altLabel != null || h > 0.5 ? Semibold : Regular, LabelColor(h),
                                   c.X, iconY, below, twoLines ? 2 : 1, altLabel != null ? null : e.Short);
                ft = fit.Text; iconY = fit.IconY;
            }
            if (altDim) dc.PushOpacity(0.38);
            DrawIcon(dc, (altLabel != null ? AltIconFor?.Invoke(e) : null) ?? IconFor?.Invoke(e) ?? e.Icon, new Point(c.X, iconY), twoLines ? 18 : zone == Zone.Sub ? 20 : 22, IconColor(h));
            if (ft != null)
            {
                dc.PushClip(sector);   // whatever happens, a label never leaves its segment
                dc.DrawText(ft, new Point(c.X - ft.MaxTextWidth / 2, iconY + below));
                dc.Pop();
            }
            if (altDim) dc.Pop();
            var mark = Polar(r1 - 9, mid);
            var markCol = e.Color ?? col;
            if (e.IsFolder)
                Marker(dc, mark, active ? 2.6 : 2.1, onSolid ? White : e.Color.HasValue || active ? A(markCol, 0.8 + 0.2 * h) : A(T.Text, 0.3 + 0.5 * h));
            else if (e.Color.HasValue && h < 0.99)
                Marker(dc, mark, 1.5, A(markCol, (T.SquareDock ? 0.9 : 0.5) * (1 - h)));
            dc.Pop();
        }

        void DrawCenter(DrawingContext dc)
        {
            var T = Theme;
            if (T.Glass) Surface(dc, new EllipseGeometry(new Point(0, 0), RCenter, RCenter), Acc, 0, false, null, 1.8);
            else
            {
                dc.DrawEllipse(new SolidColorBrush(A(T.Center, 0.975)), T.CenterLine.A > 0 ? new Pen(new SolidColorBrush(T.CenterLine), 1) : null, new Point(0, 0), RCenter, RCenter);
                if (T.Gradient)
                    dc.DrawEllipse(null, new Pen(Linear(A(_g1, 0.9), A(_g2, 0.9), new Point(-RCenter, -RCenter), new Point(RCenter, RCenter)), 1.6), new Point(0, 0), RCenter - 0.8, RCenter - 0.8);
            }
            if (Searching)
            {
                DrawIcon(dc, "search", new Point(0, -21), 12, A(Acc, 0.95));
                DrawQuery(dc, -RCenter * 0.85, -9, RCenter * 1.7, 13, true);
                var info = Text(_searchInfo, 9.5, Regular, A(T.Text, 0.45), RCenter * 1.6, 1);
                dc.DrawText(info, new Point(-info.MaxTextWidth / 2, 10));
                return;
            }
            var hovered = Hovered;
            var described = hovered != null ? Describe?.Invoke(hovered) : null;
            if (described != null) DrawDescribed(dc, described, hovered == _center);
            else if (hovered != null)
            {
                var col = ColorOf(hovered, HoverZone);
                var ft = CenterText(hovered.Label, 12.5, Semibold, T.Text, 2, hovered.IsFolder ? 14 : 0);
                bool hint = hovered.IsFolder;
                double y = -ft.Height / 2 - (hint ? 5 : 0);
                dc.DrawText(ft, new Point(-ft.MaxTextWidth / 2, y));
                if (hint) DrawIcon(dc, HoverZone == Zone.Main && HoverIndex == _subParent ? "chevron-left" : "chevron-right", new Point(0, y + ft.Height + 7), 11, A(col, 0.95));
            }
            else if (CenterHovered && (_canGoBack || SubOpen))
            {
                DrawIcon(dc, "arrow-left", new Point(0, -6), 18, A(T.Text, 0.9));
                var ft = Text(_backLabel, 10, Regular, A(T.Text, 0.5), RCenter * 1.7, 1);
                dc.DrawText(ft, new Point(-ft.MaxTextWidth / 2, 8));
            }
            else
            {
                string title = SubOpen ? ItemAt(_subParent)?.Label ?? _title : _title;
                string subtitle = SubOpen ? _title : _subtitle;
                var ft = CenterText(title, 12, Semibold, A(T.Text, 0.88), 2, 13);
                var sub = Text(_disconnected ? _offlineLabel : subtitle, 9.5, Regular,
                               _disconnected ? Color.FromRgb(0xFF, 0x8A, 0x7A) : A(T.Text, 0.42), RCenter * 1.6, 1);
                double total = ft.Height + (sub.Text.Length > 0 ? sub.Height + 1 : 0);
                double y0 = -total / 2;
                dc.DrawText(ft, new Point(-ft.MaxTextWidth / 2, y0));
                if (sub.Text.Length > 0) dc.DrawText(sub, new Point(-sub.MaxTextWidth / 2, y0 + ft.Height + 1));
                if (!string.IsNullOrEmpty(RepeatLabel) && !SubOpen)
                {
                    // as wide as the hub is at that height, so it never spills onto the ring
                    var probe = Text("0 ↻", 8.5, Regular, A(T.Text, 0.34), 4000, 1);
                    double top = y0 - probe.Height - 2, edge = Math.Abs(top) + 1;
                    double room = edge < RCenter ? 2 * Math.Sqrt(RCenter * RCenter - edge * edge) - 10 : 0;
                    if (room >= 44 && top >= -RCenter + 4)
                    {
                        var rp = Text("0 ↻ " + RepeatLabel, 8.5, Regular, A(T.Text, 0.34), room, 1);
                        dc.DrawText(rp, new Point(-rp.MaxTextWidth / 2, top));
                    }
                }
            }
        }

        /// Centre text of an entry that explains itself: a small coloured line (the mode), the name, and a
        /// faint hint (the modifier keys). The centre button gets a ring when it is the one hovered.
        void DrawDescribed(DrawingContext dc, string[] d, bool centre)
        {
            var T = Theme;
            if (centre) dc.DrawEllipse(null, new Pen(new SolidColorBrush(A(Acc, 0.9)), 2), new Point(0, 0), RCenter - 1.5, RCenter - 1.5);
            var top = TextShrink(d.Length > 0 ? d[0] : "", 8.5, 6.5, Semibold, A(Acc, 0.98), RCenter * 1.5);
            var hint = TextShrink(d.Length > 2 ? d[2].Replace(" · ", "\n") : "", 7.5, 6, Regular, A(T.Text, 0.5), RCenter * 1.55);   // one modifier per line
            double extra = (top.Text.Length > 0 ? top.Height : 0) + (hint.Text.Length > 0 ? hint.Height + 2 : 0);
            var name = CenterText(d.Length > 1 ? d[1] : "", 11.5, Semibold, T.Text, 2, extra);
            double total = extra + name.Height, y = -total / 2;
            if (top.Text.Length > 0) { dc.DrawText(top, new Point(-top.MaxTextWidth / 2, y)); y += top.Height; }
            dc.DrawText(name, new Point(-name.MaxTextWidth / 2, y)); y += name.Height + 2;
            if (hint.Text.Length > 0) dc.DrawText(hint, new Point(-hint.MaxTextWidth / 2, y));
        }

        /// Text for the centre circle: as wide as the circle allows at the block's top and bottom
        /// (`extra` = height of what goes with it, such as the subtitle or the folder arrow).
        /// Chinese, Japanese and Korean never leave one or two characters alone on the second line:
        /// first one line a point smaller, else two even lines.
        FormattedText CenterText(string s, double size, Typeface tf, Color c, int lines, double extra)
        {
            var ft = CenterFit(s, size, tf, c, lines, extra);
            if (lines < 2 || string.IsNullOrEmpty(s) || !s.Any(ch => IsCjk(ch) || IsHangul(ch))) return ft;
            if (ft.Height < Text(s, size, tf, c, 4000, 1).Height * 1.5) return ft;   // it is on one line
            string rest = GreedyRest(s, size, tf, c, ft.MaxTextWidth);
            if (rest == null || rest.Count(ch => !char.IsWhiteSpace(ch)) > 2) return ft;
            var small = CenterFit(s, size - 1, tf, c, 1, extra);
            if (Text(s, size - 1, tf, c, 4000, 1).WidthIncludingTrailingWhitespace <= small.MaxTextWidth) return small;
            var two = EvenSplit(s, size, tf, c);
            return two == null ? ft : CenterFit(two, size, tf, c, 2, extra);
        }

        FormattedText CenterFit(string s, double size, Typeface tf, Color c, int lines, double extra)
        {
            var ft = Text(s, size, tf, c, RCenter * 1.7, lines);
            for (int i = 0; i < 2; i++)
            {
                double half = (ft.Height + extra) / 2 - 3;   // the letters, not the space around them
                double w = 2 * Math.Sqrt(Math.Max(0, RCenter * RCenter - half * half)) - 8;
                ft = Text(s, size, tf, c, Math.Max(30, Math.Min(RCenter * 1.7, w)), lines);
            }
            return ft;
        }

        static bool IsHangul(char ch) => ch >= '\uAC00' && ch <= '\uD7AF';

        /// Places where the line may break: after a space, or between two Chinese/Japanese/Korean characters
        /// (not before "ー", small kana or closing punctuation). Korean with spaces breaks only at them.
        static List<int> BreakPoints(string s)
        {
            var at = new List<int>();
            for (int i = 1; i < s.Length; i++) if (s[i - 1] == ' ' && s[i] != ' ') at.Add(i);
            if (at.Count > 0) return at;
            for (int i = 1; i < s.Length; i++)
                if ((IsCjk(s[i - 1]) || IsHangul(s[i - 1])) && (IsCjk(s[i]) || IsHangul(s[i])) && NoStart.IndexOf(s[i]) < 0) at.Add(i);
            return at;
        }

        /// What a greedy wrap at width w leaves for the second line (null when it all fits on one).
        string GreedyRest(string s, double size, Typeface tf, Color c, double w)
        {
            int cut = -1;
            foreach (int i in BreakPoints(s))
                if (Text(s.Substring(0, i).TrimEnd(), size, tf, c, 4000, 1).Width <= w) cut = i; else break;
            return cut < 0 ? null : s.Substring(cut);
        }

        /// "first\nsecond" broken at the break point that makes both lines most even, or null.
        string EvenSplit(string s, double size, Typeface tf, Color c)
        {
            string best = null; double bestW = double.MaxValue;
            foreach (int i in BreakPoints(s))
            {
                string a = s.Substring(0, i).TrimEnd(), b = s.Substring(i).TrimStart();
                double w = Math.Max(Text(a, size, tf, c, 4000, 1).Width, Text(b, size, tf, c, 4000, 1).Width);
                if (w < bestW) { bestW = w; best = a + "\n" + b; }
            }
            return best;
        }

        /// The search text as a one-line field: selection, caret, and scrolling to keep the caret in view.
        void DrawQuery(DrawingContext dc, double left, double y, double W, double size, bool center)
        {
            var T = Theme;
            string q = _query;
            int caret = Math.Max(0, Math.Min(_caret, q.Length)), anchor = Math.Max(0, Math.Min(_anchor, q.Length));
            FormattedText Run(string s) => Text(s, size, Semibold, T.Text, 4000, 1, false);
            double Upto(int n) => n <= 0 ? 0 : Run(q.Substring(0, n)).WidthIncludingTrailingWhitespace;
            var full = Run(q);
            double w = full.WidthIncludingTrailingWhitespace, cx = Upto(caret), h = full.Height;
            if (w <= W) _scroll = 0;
            else
            {
                if (cx - _scroll > W) _scroll = cx - W;
                if (cx - _scroll < 0) _scroll = cx;
                _scroll = Math.Max(0, Math.Min(_scroll, w - W));
            }
            double x0 = w <= W ? (center ? left + (W - w) / 2 : left) : left - _scroll;
            dc.PushClip(new RectangleGeometry(new Rect(left - 2, y - 2, W + 4, h + 4)));
            if (anchor != caret)
            {
                double a = Upto(Math.Min(anchor, caret)), b = Upto(Math.Max(anchor, caret));
                dc.DrawRoundedRectangle(new SolidColorBrush(A(Acc, 0.42)), null, new Rect(x0 + a - 1, y + 1, b - a + 2, h - 1), 2, 2);
            }
            dc.DrawText(full, new Point(x0, y));
            if (anchor == caret) dc.DrawRectangle(new SolidColorBrush(A(Acc, 0.95)), null, new Rect(x0 + cx - 0.4, y + 2, 1.6, h - 3));
            dc.Pop();
        }

        void DrawDirection(DrawingContext dc)
        {
            if (HoverZone == Zone.Dock) return;
            double dirA = Clamp01((_pDist - 8) / 30);
            if (dirA <= 0.01) return;
            var hovered = Hovered;
            var col = hovered != null ? ColorOf(hovered, HoverZone) : A(Theme.Text, 0.5);
            var pen = new Pen(new SolidColorBrush(A(col, dirA * (hovered != null ? 1 : 0.5))), 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, Arc(RCenter + 6.5, _pAngle - 0.26, _pAngle + 0.26));
        }

        /// "Type to search" reminder: a faint line under the dock (or where the dock would be), out of the
        /// hub so long titles, the "0 ↻" line and the page dots never squeeze it.
        void DrawSearchHint(DrawingContext dc, double t)
        {
            double vis = Ease(Clamp01((t - _phaseStart - 140) / 200));
            if (_phaseTo <= 0) vis = 1;
            if (vis <= 0.01) return;
            bool dock = _dock.Count > 0 && !_dockBlocked;
            double top = dock ? DockY + DockR + (DockNumbers ? 18 : 7) : DockY - 6;
            var col = A(Theme.Text, 0.42 * vis);
            var sh = TextShrink(SearchHint, 9.5, 7.5, Regular, col, 2 * ROut - 20);
            double w = Math.Min(sh.WidthIncludingTrailingWhitespace, 2 * ROut - 20), x0 = -(w + 13) / 2;
            DrawIcon(dc, "search", new Point(x0 + 5, top + sh.Height / 2 + 0.5), 9.5, col);
            dc.DrawText(sh, new Point(x0 + 13 + w / 2 - sh.MaxTextWidth / 2, top));
        }

        void DrawUpdateHint(DrawingContext dc, double t)
        {
            double vis = Ease(Clamp01((t - _phaseStart - 220) / 260));
            if (_phaseTo <= 0) vis = 1;
            if (vis <= 0.01) return;
            bool dock = _dock.Count > 0 && !_dockBlocked;
            double top = dock ? DockY + DockR + (DockNumbers ? 18 : 7) : DockY - 6;
            if (!string.IsNullOrEmpty(SearchHint) && !_disconnected) top += 14;
            var col = UpdateUrgent ? A(Color.FromRgb(0xFF, 0x6B, 0x6B), 0.85 * vis) : A(Acc, 0.62 * vis);
            var sh = TextShrink(UpdateHint, 9, 7.5, Regular, col, 2 * ROut - 20);
            double w = Math.Min(sh.WidthIncludingTrailingWhitespace, 2 * ROut - 20), x0 = -(w + 13) / 2;
            DrawIcon(dc, "download", new Point(x0 + 5, top + sh.Height / 2 + 0.5), 9, col);
            dc.DrawText(sh, new Point(x0 + 13 + w / 2 - sh.MaxTextWidth / 2, top));
        }

        void DrawDock(DrawingContext dc, double t)
        {
            var T = Theme;
            double vis = Ease(Clamp01((t - _phaseStart - 90) / 160));
            if (_phaseTo <= 0) vis = 1;
            double alpha = _dockBlocked ? 0 : vis;
            if (alpha <= 0.01) return;
            dc.PushOpacity(alpha);
            int n = _dock.Count;
            for (int i = 0; i < n; i++)
            {
                var e = _dock[i];
                double h = _hd.Length > i ? _hd[i] : 0;
                var col = e.Color ?? Acc;
                var c = new Point(DockX(i, n), DockY + (1 - vis) * 8);
                double r = DockR + 2 * h;
                Geometry geo = T.SquareDock ? new RectangleGeometry(new Rect(c.X - r, c.Y - r, 2 * r, 2 * r), 4, 4) : (Geometry)new EllipseGeometry(c, r, r);
                Brush grad = T.Gradient ? Linear(_g1, _g2, new Point(c.X - r, c.Y - r), new Point(c.X + r, c.Y + r)) : null;
                Surface(dc, geo, col, h, false, grad);
                if (h > 0.01 && !T.SolidHighlight && !T.Glass)
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(T.Gradient ? A(White, 0.85 * h) : A(col, 0.95 * h)), 2), geo);
                DrawIcon(dc, e.Icon, c, 16, A(IconColor(h), 0.95));
                if (DockNumbers && i < 9)
                {
                    // Shift + this figure runs the button from the keyboard
                    var nt = Text("⇧" + (i + 1).ToString(CultureInfo.InvariantCulture), 10, Semibold, A(T.Text, 0.45 + 0.4 * h), 30, 1);
                    dc.DrawText(nt, new Point(c.X - nt.MaxTextWidth / 2, c.Y + r + 3));
                }
            }
            dc.Pop();
        }

        void DrawPageDots(DrawingContext dc)
        {
            double spacing = 8, y = RCenter - 9, x0 = -(_pageCount - 1) * spacing / 2;
            for (int i = 0; i < _pageCount; i++)
            {
                bool on = i == _pageIndex;
                var c = on ? A(Acc, 1) : A(Theme.Text, 0.3);
                var pt = new Point(x0 + i * spacing, y);
                if (_lastIsRecent && i == _pageCount - 1) DrawIcon(dc, "history", pt, on ? 9 : 8, c);
                else dc.DrawEllipse(new SolidColorBrush(c), null, pt, on ? 2.4 : 1.8, on ? 2.4 : 1.8);
            }
        }

        Brush PanelBrush => new SolidColorBrush(Theme.Panel.A < 255 ? Theme.Panel : A(Theme.Panel, 0.97));
        Pen PanelPen => new Pen(new SolidColorBrush(Theme.PanelLine), 1);
        double PanelRadius(double hgt) => Theme.SquareDock ? 4 : hgt / 2;

        /// Pill under the ring with the highlighted result's full name, kind and category.
        void DrawDetail(DrawingContext dc)
        {
            int i = SearchSel;
            if (i < 0 || i >= _items.Count) return;
            var e = _items[i];
            var name = Text(e.Label, 12, Semibold, Theme.Text, 360, 1, false);
            string meta = i < _details.Count ? _details[i] : "";
            var sub = Text(meta, 11, Regular, A(Theme.Text, 0.5), 300, 1, false);
            double w = name.Width + (meta.Length > 0 ? sub.Width + 10 : 0) + 66, hgt = 30;
            var rect = new Rect(-w / 2, ROut + 22, w, hgt);
            dc.DrawRoundedRectangle(PanelBrush, PanelPen, rect, PanelRadius(hgt), PanelRadius(hgt));
            var col = ColorOf(e, Zone.Main);
            DrawIcon(dc, e.Icon, new Point(rect.Left + 18, rect.Top + hgt / 2), 14, A(col, 1));
            dc.DrawText(name, new Point(rect.Left + 32, rect.Top + (hgt - name.Height) / 2));
            if (meta.Length > 0) dc.DrawText(sub, new Point(rect.Left + 32 + name.Width + 10, rect.Top + (hgt - sub.Height) / 2));
            DrawIcon(dc, "corner-down-left", new Point(rect.Right - 14, rect.Top + hgt / 2), 12, A(Theme.Text, 0.35));
        }

        // --- horizontal flip between the ring and the list ---------------------------------------
        /// List search only: the menu turns over like a board around its vertical axis — the old
        /// face (a frozen snapshot) shrinks to an edge, then the new one opens out from it.
        /// Length of the whole turn in ms (Buscar › Velocidad del giro); 0 = instant switch.
        public double FlipDur = 260;
        Drawing _flipFrom;
        double _flipStart;
        bool _listFlipped;
        /// Offline renders: pins the flip at this progress (0..1); -1 = live.
        public double FreezeFlip = -1;

        void StartFlip()
        {
            var g = new DrawingGroup();
            using (var c = g.Open()) DrawMenu(c, Now);
            g.Freeze();
            _flipFrom = g;
            _flipStart = Now;
            Kick();
        }

        void DrawFlip(DrawingContext dc, double t)
        {
            double p = FreezeFlip >= 0 ? FreezeFlip : Clamp01((t - _flipStart) / FlipDur);
            double e = p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2;   // ease in-out
            double ang = Math.PI * e, c = Math.Cos(ang), s = Math.Sin(ang);
            double depth = 1 - 0.08 * s;                                         // recedes a little mid-turn
            // the edge turning towards the viewer grows: a slight shear sells the perspective
            double shear = 0.06 * s * Math.Sign(c);
            dc.PushTransform(new MatrixTransform(Math.Max(0.002, Math.Abs(c)) * depth, shear, 0, depth, 0, 0));
            dc.PushOpacity(0.5 + 0.5 * Math.Abs(c));
            if (c >= 0) dc.DrawDrawing(_flipFrom);
            else DrawMenu(dc, t);
            dc.Pop(); dc.Pop();
        }

        // --- search as a list ------------------------------------------------------------------
        /// Search results as a panel (header with the query, results grouped by kind) instead of
        /// the ring. Painted in the active theme; same window, centred on the menu.
        public bool ListSearch = true;
        bool ListMode => Searching && ListSearch;
        List<string> _kinds = new List<string>(), _subs = new List<string>();
        double _listOpenedAt;
        bool _onPanel;

        const double LW = 400, LPad = 10, LHead = 64, LRow = 32, LSec = 30, LEmpty = 44, LTop = -44, LBottom = 250;

        struct ListRow { public Rect R; public int Index; public string Section; }

        /// Panel rectangle and its rows (section headings have Index -1), in design units.
        Rect ListLayout(List<ListRow> rows)
        {
            int sections = 0;
            for (int i = 0; i < _items.Count; i++) if (i == 0 || _kinds[i] != _kinds[i - 1]) sections++;
            double hgt = LHead + sections * LSec + _items.Count * LRow + (_items.Count == 0 ? LEmpty : 0) + LPad;
            var panel = new Rect(-LW / 2, Math.Min(LTop, LBottom - hgt), LW, hgt);
            double x = panel.Left + LPad, w = LW - 2 * LPad, y = panel.Top + LHead;
            for (int i = 0; i < _items.Count; i++)
            {
                if (i == 0 || _kinds[i] != _kinds[i - 1]) { rows.Add(new ListRow { R = new Rect(x, y, w, LSec), Index = -1, Section = _kinds[i] }); y += LSec; }
                rows.Add(new ListRow { R = new Rect(x, y, w, LRow), Index = i });
                y += LRow;
            }
            return panel;
        }

        void DrawList(DrawingContext dc, double t)
        {
            var T = Theme;
            var rows = new List<ListRow>();
            var panel = ListLayout(rows);
            double enter = _listFlipped ? 1 : Ease(Clamp01((t - _listOpenedAt) / 170));   // the flip is its entrance
            dc.PushTransform(new TranslateTransform(0, (1 - enter) * 10));
            dc.PushOpacity(enter);

            double rad = T.SquareDock ? 4 : Math.Max(12, T.Corner + 6);
            DrawPanelShadow(dc, panel, rad, T.ShadowAlpha);
            var geo = new RectangleGeometry(panel, rad, rad);
            if (T.Glass) Surface(dc, geo, Acc, 0, false, null, 1.4);
            else
            {
                dc.DrawGeometry(PanelBrush, PanelPen, geo);
                if (T.Gradient)
                {
                    dc.PushOpacity(0.1 + 0.1 * T.GradIntensity);
                    dc.DrawGeometry(Linear(_g1, _g2, panel.TopLeft, panel.BottomRight), null, geo);
                    dc.Pop();
                    dc.DrawGeometry(null, new Pen(Linear(A(_g1, 0.85), A(_g2, 0.85), panel.TopLeft, panel.BottomRight), 1.4), geo);
                }
            }
            var line = new SolidColorBrush(T.SquareDock ? T.CenterLine : A(T.Text, 0.08));

            // header: the query as a text field, the count under it, Esc on the right
            double hx = panel.Left + LPad + 8;
            DrawIcon(dc, "search", new Point(hx + 8, panel.Top + 25), 16, A(Acc, 0.95));
            double escLeft = Chip(dc, "Esc", null, panel.Right - LPad - 6, panel.Top + 25, 1, false);
            double qx = hx + 26;
            DrawQuery(dc, qx, panel.Top + 14, escLeft - 12 - qx, 15, false);
            if (_items.Count > 0)   // with no results the body says so
            {
                var info = Text(_searchInfo, 10.5, Regular, A(T.Text, 0.48), escLeft - 12 - qx, 1, false);
                dc.DrawText(info, new Point(qx, panel.Top + 37));
            }
            dc.DrawRectangle(line, null, new Rect(panel.Left + 1, panel.Top + LHead - 6, LW - 2, 1));

            if (_items.Count == 0)
            {
                var none = Text(_searchInfo, 11.5, Regular, A(T.Text, 0.42), LW - 40, 1);
                dc.DrawText(none, new Point(-none.MaxTextWidth / 2, panel.Top + LHead + (LEmpty - none.Height) / 2 - 2));
            }

            int sel = SearchSel;
            for (int k = 0; k < rows.Count; k++)
            {
                var row = rows[k];
                var r = row.R;
                if (row.Index < 0)
                {
                    var head = Text(row.Section, 11.5, Semibold, A(T.Text, 0.92), r.Width - 12, 1, false);
                    dc.DrawText(head, new Point(r.Left + 6, r.Bottom - head.Height - 7));
                    dc.DrawRectangle(line, null, new Rect(r.Left + 6, r.Bottom - 1, r.Width - 12, 1));
                    continue;
                }
                int i = row.Index;
                var e = _items[i];
                double h = _h.Length > i ? _h[i] : 0;
                double st = Ease(Clamp01((t - _listOpenedAt - 40 - i * 12) / 140));
                dc.PushOpacity(st);
                var col = ColorOf(e, Zone.Main);
                var hr = new Rect(r.Left, r.Top + 2, r.Width, r.Height - 4);
                RowHighlight(dc, hr, col, h);
                bool last = k == rows.Count - 1 || rows[k + 1].Index < 0;
                if (!last && h < 0.5 && (_h.Length <= i + 1 || _h[i + 1] < 0.5))
                    dc.DrawRectangle(new SolidColorBrush(A(T.Text, T.SquareDock ? 0.05 : 0.045)), null, new Rect(r.Left + 6, r.Bottom - 0.5, r.Width - 12, 1));

                double cy = r.Top + r.Height / 2;
                if (e.Color.HasValue) Marker(dc, new Point(r.Left + 5, cy), 1.6, A(e.Color.Value, 0.9));
                // Alt/Shift held: rows with a variant light up and show it, the rest dim (as on the ring)
                string altLabel = AltActive ? AltLabelFor?.Invoke(e) : null;
                bool altDim = AltActive && AltHasAny && altLabel == null;
                if (altLabel != null) DrawAltLitRow(dc, hr, Still ? 1 : _altVis);
                if (altDim) dc.PushOpacity(0.38);
                DrawIcon(dc, (altLabel != null ? AltIconFor?.Invoke(e) : null) ?? e.Icon, new Point(r.Left + 18, cy), 15, IconColor(h));
                // chips right to left: Enter on the selected row, then the category
                double right = r.Right - 8;
                bool onSolid = T.SolidHighlight && h > 0.5;
                if (i == sel) right = Chip(dc, null, "corner-down-left", right, cy, 0.4 + 0.6 * h, onSolid) - 5;
                string sub = i < _subs.Count ? _subs[i] : "";
                if (sub.Length > 0) right = Chip(dc, sub, null, right, cy, 1, onSolid, 150) - 6;
                double lx = r.Left + 34;
                var ft = Text(altLabel ?? e.Label, 12, altLabel != null || h > 0.5 ? Semibold : Regular, LabelColor(h), Math.Max(40, right - 4 - lx), 1, false);
                dc.DrawText(ft, new Point(lx, cy - ft.Height / 2));
                if (altDim) dc.Pop();
                dc.Pop();
            }
            dc.Pop(); dc.Pop();
        }

        /// The highlighted result's background, in the theme's hover style.
        void RowHighlight(DrawingContext dc, Rect r, Color col, double h)
        {
            if (h <= 0.01) return;
            var T = Theme;
            double rad = T.SquareDock ? 2 : Math.Min(T.Corner + 2, 9);
            var g = new RectangleGeometry(r, rad, rad);
            if (T.SolidHighlight) dc.DrawGeometry(new SolidColorBrush(A(col, T.Highlight * h)), null, g);
            else if (T.Glass)
            {
                dc.DrawGeometry(new SolidColorBrush(A(White, 0.07 * h)), null, g);
                dc.DrawGeometry(new SolidColorBrush(A(col, 0.24 * h)), null, g);
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(A(White, 0.3 * h)), 1), g);
            }
            else if (T.Gradient)
            {
                dc.PushOpacity(Math.Min(1, T.GradIntensity + 0.25) * h);
                dc.DrawGeometry(Linear(_g1, _g2, r.TopLeft, r.TopRight), null, g);
                dc.Pop();
                dc.DrawGeometry(new SolidColorBrush(A(Colors.Black, 0.3 * T.Depth * h)), null, g);   // keeps white text legible
            }
            else
            {
                dc.DrawGeometry(new SolidColorBrush(A(col, Math.Min(1, T.Highlight * 1.2) * h)), null, g);
                if (T.Edge > 0)
                    dc.DrawRoundedRectangle(new SolidColorBrush(A(col, 0.95 * h)), null, new Rect(r.Left, r.Top + 6, T.Edge, r.Height - 12), T.Edge / 2, T.Edge / 2);
            }
        }

        /// Keycap-like chip ending at `right` (text, or an icon when text is null); returns its left edge.
        double Chip(DrawingContext dc, string text, string icon, double right, double cy, double alpha, bool onSolid, double maxW = 120)
        {
            var T = Theme;
            var fg = onSolid ? White : T.Text;
            FormattedText ft = text != null ? Text(text, 10, Regular, A(fg, 0.62 * alpha), maxW, 1, false) : null;
            double w = ft != null ? Math.Max(20, ft.Width + 12) : 22, hgt = 19;
            var r = new Rect(right - w, cy - hgt / 2, w, hgt);
            double rad = T.SquareDock ? 2.5 : 6;
            dc.DrawRoundedRectangle(new SolidColorBrush(A(fg, (onSolid ? 0.14 : 0.06) * alpha)), new Pen(new SolidColorBrush(A(fg, 0.12 * alpha)), 1), r, rad, rad);
            if (ft != null) dc.DrawText(ft, new Point(r.Left + (w - ft.Width) / 2, cy - ft.Height / 2));
            else DrawIcon(dc, icon, new Point(r.Left + w / 2, cy), 11, A(fg, 0.75 * alpha));
            return r.Left;
        }

        /// Soft shadow under a rounded panel (stacked translucent rounded rects).
        void DrawPanelShadow(DrawingContext dc, Rect r, double rad, double alpha)
        {
            if (alpha <= 0.005) return;
            double spread = Math.Min(Theme.ShadowSpread, 30);
            const int n = 8;
            for (int i = n; i >= 1; i--)
            {
                double k = i / (double)n, inf = spread * k;
                var rr = new Rect(r.X - inf * 0.6, r.Y - inf * 0.4 + 6, r.Width + inf * 1.2, r.Height + inf * 1.0);
                dc.DrawRoundedRectangle(new SolidColorBrush(A(Colors.Black, alpha * 0.17 * (1 - k * 0.85))), null, rr, rad + inf * 0.6, rad + inf * 0.6);
            }
        }


        string _backLabel = "Back", _offlineLabel = "AE not connected";
        public void SetStrings(string back, string offline) { _backLabel = back; _offlineLabel = offline; }

        void DrawToast(DrawingContext dc, double t)
        {
            double inA = Clamp01((t - _toastStart) / 140), outA = Clamp01((_toastUntil + 220 - t) / 220);
            double a = Math.Min(inA, outA);
            var ft = Text(_toast, 12, Regular, Theme.Text, 360, 2, false);
            double w = ft.Width + 40, hgt = ft.Height + 16;
            dc.PushTransform(new TranslateTransform(CenterDip.X, CenterDip.Y + (1 - inA) * 6));
            dc.PushTransform(new ScaleTransform(RenderScale, RenderScale));
            dc.PushOpacity(a);
            var rect = new Rect(-w / 2, -hgt / 2, w, hgt);
            dc.DrawRoundedRectangle(PanelBrush, PanelPen, rect, PanelRadius(hgt), PanelRadius(hgt));
            if (_toastBusy)
            {
                // small spinner: eight dots, the brightest one going round
                double phase = Still ? 2 : (t / 90.0) % 8;   // still images (--render) always show the same frame
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4 - Math.PI / 2;
                    double age = ((phase - i) % 8 + 8) % 8;            // 0 = head
                    var dc2 = A(Acc, Math.Max(0.18, 1 - age / 7));
                    dc.DrawEllipse(new SolidColorBrush(dc2), null, new Point(rect.Left + 15 + 5 * Math.Cos(ang), 5 * Math.Sin(ang)), 1.4, 1.4);
                }
            }
            else
            {
                var dot = _toastError ? Color.FromRgb(0xFF, 0x6B, 0x6B) : Color.FromRgb(0x3D, 0xD6, 0xA0);
                dc.DrawEllipse(new SolidColorBrush(dot), null, new Point(rect.Left + 15, 0), 3.5, 3.5);
            }
            dc.DrawText(ft, new Point(rect.Left + 26, -ft.Height / 2));
            dc.Pop(); dc.Pop(); dc.Pop();
        }

        // --- helpers -------------------------------------------------------------------------
        /// The label as large as it fits inside its segment: one line, then two (the icon moves up); then its
        /// shorter version ("key#short") if it has one, the same way; then both a little smaller each time;
        /// "…" only when nothing else fits. Results are cached per label and shape.
        (FormattedText Text, double IconY) FitLabel(double r0, double r1, double a0, double a1, double margin, string s, double size,
                                                    Typeface tf, Color col, double cx, double iconY, double below, int minLines, string alt = null)
        {
            string key = string.Join("|", s, alt, size, tf.Weight, minLines, Math.Round(cx), Math.Round(iconY), Math.Round(r0), Math.Round(r1),
                                     Math.Round(a0, 3), Math.Round(a1, 3), Math.Round(margin));
            if (!_fitCache.TryGetValue(key, out var fit))
            {
                bool found = false;
                fit = (size - 1.5, 30, 1, iconY, s);
                var texts = string.IsNullOrEmpty(alt) || alt == s ? new[] { s } : new[] { s, alt };
                foreach (double sz in new[] { size, size - 0.75, size - 1.5, size - 2.25 })
                {
                    foreach (var text in texts)   // when nothing fits, the last try stays: the short one, cut, loses less
                    {
                        found = TryFit(r0, r1, a0, a1, margin, text, sz, sz == size, tf, col, iconY, below, minLines, cx, out var f, out var shown);
                        if (f.W > 0) fit = (f.Size, f.W, f.Lines, f.IconY, shown);
                        if (found) break;
                    }
                    if (found) break;
                }
                if (!found) LabelOverflow?.Add(OverflowScene + ": " + fit.Str);
                if (_fitCache.Count > 600) _fitCache.Clear();
                _fitCache[key] = fit;
            }
            return (Text(fit.Str, fit.Size, tf, col, fit.W, fit.Lines), fit.IconY);
        }

        /// The label at one size, on one line or two; atFullSize: the size labels always had (it may come closer to the edge).
        bool TryFit(double r0, double r1, double a0, double a1, double margin, string s, double sz, bool atFullSize, Typeface tf, Color col,
                    double iconY, double below, int minLines, double cx, out (double Size, double W, int Lines, double IconY) fit, out string shown)
        {
            fit = (0, 0, 1, iconY);
            shown = s;
            // Chinese and Japanese have no spaces and may break anywhere: on two lines, break where the
            // script changes (between a katakana word and the rest), as evenly as possible
            bool cjk = s.IndexOf(' ') < 0 && s.Any(IsCjk);
            bool found = false;
            for (int lines = minLines; lines <= 2 && !found; lines++)
            {
                double lineH = Text(s, sz, tf, col, 4000, 1).Height;
                double iy = iconY - (lines - minLines) * lineH / 2, top = iy + below;
                // only the rows the letters cover (a line's height includes space above and below them);
                // a short label as it always was may come 2 px closer to the edge than the alternatives
                bool asBefore = atFullSize && lines == minLines;
                double w = RoomAt(r0, r1, a0, a1, asBefore ? margin - 2 : margin, cx, top + lineH * 0.22, top + lineH * lines - lineH * 0.22);
                if (w < 24) continue;
                fit = (sz, w, lines, iy);
                if (lines == 1) found = Text(s, sz, tf, col, 4000, 1).WidthIncludingTrailingWhitespace <= w;
                else if (cjk)
                {
                    var two = SplitCjk(s, sz, tf, col);
                    found = two != null && Text(two, sz, tf, col, 4000, 2).Width <= w;
                    if (found) shown = two;
                }
                else found = Text(s, sz, tf, col, w, lines + 1).Height <= lineH * lines + 0.5 && LongestWord(s, sz, tf, col) <= w;
            }
            return found;
        }
        public static List<string> LabelOverflow; public static string OverflowScene = "";
        public static bool Still;
        /// Culture of the wheel's texts (OrbitIt's language), so WPF falls back to that language's font.
        public static CultureInfo TextCulture = CultureInfo.CurrentUICulture;
        public static void SetTextLang(string code)
        {
            try { TextCulture = CultureInfo.GetCultureInfo(code); } catch (CultureNotFoundException) { TextCulture = CultureInfo.CurrentUICulture; }
        }   // rendering test images: nothing that depends on the clock
        readonly Dictionary<string, (double Size, double W, int Lines, double IconY, string Str)> _fitCache = new Dictionary<string, (double, double, int, double, string)>();

        double LongestWord(string s, double size, Typeface tf, Color col)
        {
            double m = 0;
            foreach (var w in s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                foreach (var part in BreakableParts(w)) m = Math.Max(m, Text(part, size, tf, col, 4000, 1).WidthIncludingTrailingWhitespace);
            return m;
        }

        /// "first\nsecond": the Chinese/Japanese label on two lines, broken where the script changes (katakana,
        /// hiragana, kanji, Latin) or, when it doesn't, between any two characters; the most even of them. Null if too short.
        string SplitCjk(string s, double size, Typeface tf, Color col)
        {
            int Cls(char ch) => ch == '\u30FC' || (ch >= '\u30A0' && ch <= '\u30FF') ? 1 : ch >= '\u3040' && ch <= '\u309F' ? 2 : IsCjk(ch) ? 3 : 4;
            var cuts = new List<int>();
            for (int i = 1; i < s.Length; i++) if (Cls(s[i - 1]) != Cls(s[i]) && NoStart.IndexOf(s[i]) < 0) cuts.Add(i);
            if (cuts.Count == 0)
                for (int i = 1; i < s.Length; i++) if (IsCjk(s[i - 1]) && IsCjk(s[i]) && NoStart.IndexOf(s[i]) < 0) cuts.Add(i);
            string best = null; double bestW = double.MaxValue;
            foreach (int i in cuts)
            {
                double w = Math.Max(Text(s.Substring(0, i), size, tf, col, 4000, 1).Width, Text(s.Substring(i), size, tf, col, 4000, 1).Width);
                if (w < bestW) { bestW = w; best = s.Substring(0, i) + "\n" + s.Substring(i); }
            }
            return best;
        }
        const string NoStart = "ー々ゃゅょっぁぃぅぇぉャュョッァィゥェォ、。）」』・：";

        /// A word split where a line may break inside it: between Chinese/Japanese characters (Han, kana),
        /// keeping a following "ー", small kana or closing punctuation with the character before it.
        static IEnumerable<string> BreakableParts(string w)
        {
            int start = 0;
            for (int i = 1; i < w.Length; i++)
                if (IsCjk(w[i - 1]) && IsCjk(w[i]) && NoStart.IndexOf(w[i]) < 0)
                { yield return w.Substring(start, i - start); start = i; }
            yield return w.Substring(start);
        }
        static bool IsCjk(char ch) => (ch >= '\u3040' && ch <= '\u30FF') || (ch >= '\u3400' && ch <= '\u9FFF') || (ch >= '\uFF00' && ch <= '\uFF60');

        /// Width a centred text block can use between rows y0 and y1 at x = cx inside the ring segment
        /// r0..r1, a0..a1, keeping `margin` px from its edges (checked on the block's top, middle and bottom rows).
        static double RoomAt(double r0, double r1, double a0, double a1, double margin, double cx, double y0, double y1)
        {
            double mid = (a0 + a1) / 2, span = (a1 - a0) / 2;
            bool Inside(double x, double y)
            {
                double r = Math.Sqrt(x * x + y * y);
                if (r < r0 + margin || r > r1 - margin) return false;
                double d = Math.Atan2(y, x) - mid;
                while (d > Math.PI) d -= 2 * Math.PI;
                while (d < -Math.PI) d += 2 * Math.PI;
                return Math.Abs(d) * r <= span * r - margin;
            }
            double half = double.MaxValue;
            for (int i = 0; i <= 2; i++)
            {
                double y = y0 + (y1 - y0) * i / 2.0;
                if (!Inside(cx, y)) return 0;
                foreach (int dir in new[] { -1, 1 })
                {
                    double d = 0;
                    while (d < 400 && Inside(cx + dir * (d + 2), y)) d += 2;
                    while (d < 400 && Inside(cx + dir * (d + 0.5), y)) d += 0.5;
                    half = Math.Min(half, d);
                }
            }
            return Math.Max(0, 2 * half);
        }

        /// Short centred text, one line per "\n": a smaller size before an ellipsis (reported as cut).
        FormattedText TextShrink(string s, double size, double min, Typeface tf, Color c, double maxW)
        {
            s = s ?? "";
            int lines = s.Split('\n').Length;
            double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip * RenderScale;
            Func<double, double> width = sz => s.Split('\n').Max(l => new FormattedText(l, TextCulture, FlowDirection.LeftToRight, tf, sz, Brushes.White, ppd).WidthIncludingTrailingWhitespace);
            while (size > min && width(size) > maxW) size -= 0.25;
            if (s.Length > 0 && width(size) > maxW) LabelOverflow?.Add(OverflowScene + ": " + s.Replace('\n', ' '));
            return Text(s, size, tf, c, maxW, lines);
        }

        FormattedText Text(string s, double size, Typeface tf, Color c, double maxW, int lines, bool center = true)
        {
            double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip * RenderScale;
            return new FormattedText(s ?? "", TextCulture, FlowDirection.LeftToRight, tf, size,
                                     new SolidColorBrush(c), ppd)
            {
                MaxTextWidth = maxW,
                MaxLineCount = lines,
                Trimming = TextTrimming.CharacterEllipsis,
                TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
            };
        }

        static void DrawIcon(DrawingContext dc, string name, Point center, double size, Color c)
        {
            var g = Icons.Get(name) ?? Icons.Get("circle-dot");
            if (g == null) return;
            double s = size / 24.0;
            dc.PushTransform(new MatrixTransform(s, 0, 0, s, center.X - size / 2, center.Y - size / 2));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(c), 1.75)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
            }, g);
            dc.Pop();
        }

        static Point Polar(double r, double a) => new Point(r * Math.Cos(a), r * Math.Sin(a));
        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        static double Ease(double v) => 1 - Math.Pow(1 - v, 3);

        /// Ring sector between radii r0..r1 and angles a0..a1, with a constant-width gap to its
        /// neighbours and corners rounded by `corner` (quadratic fillets).
        static Geometry Sector(double r0, double r1, double a0, double a1, double gap, double corner)
        {
            double gi = gap / 2 / r0, go = gap / 2 / r1;
            double ai0 = a0 + gi, ai1 = a1 - gi, ao0 = a0 + go, ao1 = a1 - go;
            double c = Math.Min(corner, Math.Min((r1 - r0) / 2.2, Math.Min((ao1 - ao0) * r1 / 2.2, (ai1 - ai0) * r0 / 2.2)));
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                Point A = Polar(r0, ai0), B = Polar(r1, ao0), C = Polar(r1, ao1), D = Polar(r0, ai1);
                if (c < 0.5)
                {
                    s.BeginFigure(A, true, true);
                    s.LineTo(B, true, true);
                    s.ArcTo(C, new Size(r1, r1), 0, ao1 - ao0 > Math.PI, SweepDirection.Clockwise, true, true);
                    s.LineTo(D, true, true);
                    s.ArcTo(A, new Size(r0, r0), 0, ai1 - ai0 > Math.PI, SweepDirection.Counterclockwise, true, true);
                }
                else
                {
                    Vector ab = B - A, dc = C - D;
                    ab.Normalize(); dc.Normalize();
                    double co = c / r1, ci = c / r0;
                    s.BeginFigure(A + ab * c, true, true);
                    s.LineTo(B - ab * c, true, true);
                    s.QuadraticBezierTo(B, Polar(r1, ao0 + co), true, true);
                    s.ArcTo(Polar(r1, ao1 - co), new Size(r1, r1), 0, ao1 - ao0 - 2 * co > Math.PI, SweepDirection.Clockwise, true, true);
                    s.QuadraticBezierTo(C, C - dc * c, true, true);
                    s.LineTo(D + dc * c, true, true);
                    s.QuadraticBezierTo(D, Polar(r0, ai1 - ci), true, true);
                    s.ArcTo(Polar(r0, ai0 + ci), new Size(r0, r0), 0, ai1 - ai0 - 2 * ci > Math.PI, SweepDirection.Counterclockwise, true, true);
                    s.QuadraticBezierTo(A, A + ab * c, true, true);
                }
            }
            g.Freeze();
            return g;
        }

        static Geometry Arc(double r, double a0, double a1)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(Polar(r, a0), false, false);
                c.ArcTo(Polar(r, a1), new Size(r, r), 0, (a1 - a0) > Math.PI, SweepDirection.Clockwise, true, true);
            }
            g.Freeze();
            return g;
        }
    }
}
