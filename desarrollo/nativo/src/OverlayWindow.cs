using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static OrbitIt.Native;

namespace OrbitIt
{
    /// Borderless, per-pixel transparent, topmost window that never takes focus or clicks.
    /// All input reaches us through the low-level hooks instead.
    class OverlayWindow : Window
    {
        public readonly RadialView View = new RadialView();
        IntPtr _hwnd;

        public int CenterX { get; private set; }
        public int CenterY { get; private set; }
        /// Physical pixels per design unit at the current placement.
        public double Unit { get; private set; } = 1;

        public OverlayWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Focusable = false;
            Left = -2000; Top = -2000; Width = 10; Height = 10;
            Content = View;
            SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                SetExStyle(_hwnd, GetExStyle(_hwnd) | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED);
            };
        }

        /// Places the window so the ring centre lands on (px, py) — clamped to the monitor's
        /// work area so the ring is never cut off.
        public void PlaceAt(int px, int py, double cfgScale)
        {
            var mon = MonitorFromPoint(new POINT { X = px, Y = py }, 2);
            var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(mon, ref mi);
            double unit = cfgScale * MonitorScale(mon);
            int half = (int)Math.Ceiling(RadialView.HalfExtent * unit);
            int ringR = (int)Math.Ceiling(RadialView.ClampRadius * unit);
            var wa = mi.rcWork;
            int cx = Clamp(px, wa.Left + ringR, wa.Right - ringR);
            int cy = Clamp(py, wa.Top + ringR, wa.Bottom - ringR);

            const uint flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER;
            SetWindowPos(_hwnd, HWND_TOPMOST, cx - half, cy - half, 2 * half, 2 * half, flags);
            // A DPI change while moving lets WPF resize the window; enforce our rect again.
            SetWindowPos(_hwnd, HWND_TOPMOST, cx - half, cy - half, 2 * half, 2 * half, flags);

            double wpfScale = VisualTreeHelper.GetDpi(View).DpiScaleX;
            View.RenderScale = unit / wpfScale;
            View.CenterDip = new Point(half / wpfScale, half / wpfScale);
            CenterX = cx; CenterY = cy; Unit = unit;
            _rect = new Int32Rect(cx - half, cy - half, 2 * half, 2 * half);
        }

        Int32Rect _rect;

        /// Glass theme: snapshot (blurred) what is behind the window. Called once per opening,
        /// before the ring is drawn; folders and pages reuse it since the menu stays in place.
        public void CaptureBackdrop()
        {
            View.Backdrop = null;
            if (!View.Theme.Glass || _rect.Width <= 0) return;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                View.Backdrop = Backdrop.Capture(_rect.X, _rect.Y, _rect.Width, _rect.Height, View.Theme);
                if (sw.ElapsedMilliseconds > 40) Log.Info($"backdrop capture took {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) { Log.Error("backdrop", ex); }
        }

        static int Clamp(int v, int lo, int hi) => lo > hi ? (lo + hi) / 2 : Math.Max(lo, Math.Min(hi, v));
    }
}
