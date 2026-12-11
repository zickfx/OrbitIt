using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OrbitIt
{
    /// Visual style of the ring. Geometry (and therefore hit-testing) is shared by every theme;
    /// a theme only changes how surfaces, highlights and text are painted.
    class Theme
    {
        public string Id;
        public double Gap = 3, Corner = 3;            // space between segments, corner rounding
        public Color Seg, SegLine, Center, CenterLine, Panel, PanelLine;
        public double SegAlpha = 0.955;
        public Color Text = Colors.White, Icon = Colors.White;
        public double ShadowAlpha = 0.42, ShadowSpread = 52;
        public bool Glass;                            // blurred snapshot of the screen behind
        public bool Gradient;                         // hue sweep around the ring
        public bool SolidHighlight;                   // AE-like: hovered item is filled, text turns white
        public bool SquareDock;                       // AE-like toolbar buttons
        public Color? FixedAccent;                    // AE-like: always the AE selection blue

        // --- tunable properties (shared/theme-params.json; editable in Estilo › Modo avanzado) ---
        public double Highlight = 0.20;               // hover fill alpha (minimal) / solid fill alpha (AE)
        public double Edge = 3;                       // minimal: highlight edge thickness
        public double BlurRadius = 3;                 // glass: box radius at 1/6 scale
        public double Saturation = 1, Brightness = 1; // glass: applied to the captured backdrop
        public double Tint = 0.32, Frost = 0.06;      // glass: dark smoke and white frost over it
        public double Rim = 1, Sheen = 0.14;          // glass: specular rim strength, top sheen alpha
        public double GradHue = 70, GradIntensity = 0.5, Depth = 0.5;   // gradient

        /// Base look of a theme (colours and flags), with the shared defaults applied.
        public static Theme Get(string id) => Build(id, null);

        /// Theme `id` with its defaults from theme-params.json, then the user's overrides.
        public static Theme Build(string id, Dictionary<string, object> overrides)
        {
            Theme b;
            switch ((id ?? "").ToLowerInvariant())
            {
                case "glass": b = GlassTheme; break;
                case "gradient": b = GradientTheme; break;
                case "ae": b = AeTheme; break;
                default: b = MinimalTheme; break;      // "minimal", legacy "dark", unknown
            }
            var t = (Theme)b.MemberwiseClone();
            if (Defaults.TryGetValue(t.Id, out var defs)) foreach (var kv in defs) t.Set(kv.Key, kv.Value);
            if (overrides != null)
                foreach (var kv in overrides)
                    if (defs == null || defs.ContainsKey(kv.Key)) t.Set(kv.Key, kv.Value);   // only keys this theme exposes
            return t;
        }

        /// Maps one slider value (in its UI unit: %, px, °) onto the painting fields.
        void Set(string key, object raw)
        {
            if (key == "useAccent") { FixedAccent = raw is bool on && on ? (Color?)null : AeBlue; return; }
            if (!(raw is double v)) return;
            switch (key)
            {
                case "corner": Corner = v; break;
                case "gap": Gap = v; break;
                case "shadow": ShadowAlpha = v / 100; break;
                case "opacity": SegAlpha = v / 100; break;
                case "highlight": Highlight = v / 100; break;
                case "edge": Edge = v; break;
                case "separators": SegLine = Ba(v / 100); break;
                case "blur": BlurRadius = v / 100 * 6; break;
                case "saturation": Saturation = v / 100; break;
                case "brightness": Brightness = v / 100; break;
                case "tint": Tint = v / 100; break;
                case "frost": Frost = v / 100; break;
                case "rim": Rim = v / 100; break;
                case "sheen": Sheen = v / 100; break;
                case "hue": GradHue = v; break;
                case "intensity": GradIntensity = v / 100; break;
                case "depth": Depth = v / 100; break;
            }
        }

        static Dictionary<string, Dictionary<string, object>> _defaults;
        static Dictionary<string, Dictionary<string, object>> Defaults
        {
            get
            {
                if (_defaults != null) return _defaults;
                _defaults = new Dictionary<string, Dictionary<string, object>>();
                try
                {
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("theme-params.json"))
                    using (var r = new System.IO.StreamReader(s))
                    {
                        var themes = ((Dictionary<string, object>)MiniJson.Parse(r.ReadToEnd())).Obj("themes");
                        foreach (var kv in themes) if (kv.Value is Dictionary<string, object> d) _defaults[kv.Key] = d;
                    }
                }
                catch (Exception ex) { Log.Error("theme-params", ex); }
                return _defaults;
            }
        }

        static readonly Color AeBlue = Color.FromRgb(0x26, 0x80, 0xEB);

        static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        static Color Wa(double a) => Color.FromArgb((byte)(a * 255), 255, 255, 255);
        static Color Ba(double a) => Color.FromArgb((byte)(a * 255), 0, 0, 0);

        public static readonly Theme MinimalTheme = new Theme
        {
            Id = "minimal", Gap = 3, Corner = 4,
            Seg = Rgb(0x121212), SegLine = Wa(0.05), Center = Rgb(0x020202), CenterLine = Wa(0.08),   // ZickFX
            Panel = Rgb(0x121212), PanelLine = Wa(0.08),
        };

        public static readonly Theme GlassTheme = new Theme
        {
            Id = "glass", Gap = 5, Corner = 11, Glass = true,
            Seg = Rgb(0x2A2C33), SegLine = Wa(0.0), Center = Rgb(0x1C1D22), CenterLine = Wa(0.0),
            Panel = Color.FromArgb(0xE6, 0x26, 0x27, 0x2D), PanelLine = Wa(0.16),
            SegAlpha = 0.5, ShadowAlpha = 0.26, ShadowSpread = 60,
        };

        public static readonly Theme GradientTheme = new Theme
        {
            Id = "gradient", Gap = 3, Corner = 7, Gradient = true,
            Seg = Rgb(0x141419), SegLine = Wa(0.0), Center = Rgb(0x101014), CenterLine = Wa(0.0),
            Panel = Rgb(0x17171C), PanelLine = Wa(0.1),
            SegAlpha = 0.97, ShadowAlpha = 0.46,
        };

        public static readonly Theme AeTheme = new Theme
        {
            Id = "ae", Gap = 1.5, Corner = 2, SolidHighlight = true, SquareDock = true,
            Seg = Rgb(0x2B2B2B), SegLine = Ba(0.55), Center = Rgb(0x1E1E1E), CenterLine = Rgb(0x3E3E3E),
            Panel = Rgb(0x2B2B2B), PanelLine = Rgb(0x3E3E3E),
            SegAlpha = 1, Text = Rgb(0xD0D0D0), Icon = Rgb(0xC6C6C6),
            ShadowAlpha = 0.5, ShadowSpread = 26, FixedAccent = Rgb(0x2680EB),
        };

        /// Second gradient colour: the accent rotated around the hue wheel.
        public static Color HueShift(Color c, double degrees)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            double h = 0, l = (max + min) / 2, s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
            if (d > 0)
            {
                if (max == r) h = 60 * (((g - b) / d) % 6);
                else if (max == g) h = 60 * ((b - r) / d + 2);
                else h = 60 * ((r - g) / d + 4);
            }
            h = ((h + degrees) % 360 + 360) % 360;
            double cc = (1 - Math.Abs(2 * l - 1)) * s, x = cc * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - cc / 2;
            double[] rgb = h < 60 ? new[] { cc, x, 0 } : h < 120 ? new[] { x, cc, 0 } : h < 180 ? new[] { 0, cc, x }
                         : h < 240 ? new[] { 0, x, cc } : h < 300 ? new[] { x, 0, cc } : new[] { cc, 0, x };
            byte B(double v) => (byte)Math.Round(Math.Max(0, Math.Min(1, v + m)) * 255);
            return Color.FromRgb(B(rgb[0]), B(rgb[1]), B(rgb[2]));
        }

        public static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    /// Frosted-glass backdrop: a downscaled, blurred copy of what is on screen behind the menu.
    static class Backdrop
    {
        const int Factor = 6;   // downscale (also the first, cheapest stage of the blur)

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr prev);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        /// Screen rect (physical pixels) → blurred bitmap. Called before the ring is drawn, so the
        /// menu never ends up in its own backdrop.
        public static BitmapSource Capture(int x, int y, int w, int h, Theme t)
        {
            int sw = Math.Max(1, w / Factor), sh = Math.Max(1, h / Factor);
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, sw, sh);
            try
            {
                var old = SelectObject(mem, bmp);
                SetStretchBltMode(mem, 4);               // HALFTONE: averages, i.e. a box filter
                SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
                StretchBlt(mem, 0, 0, sw, sh, screen, x, y, w, h, 0x00CC0020);
                SelectObject(mem, old);
                var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = sw, biHeight = -sh, biPlanes = 1, biBitCount = 32 };
                var px = new byte[sw * sh * 4];
                GetDIBits(mem, bmp, 0, (uint)sh, px, ref bi, 0);
                return Blur(px, sw, sh, t);
            }
            finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
        }

        /// Any image (offline renders) → the same blurred, downscaled backdrop.
        public static BitmapSource FromVisual(Visual v, int w, int h, Theme t)
        {
            int sw = Math.Max(1, w / Factor), sh = Math.Max(1, h / Factor);
            var rtb = new RenderTargetBitmap(sw, sh, 96.0 / Factor, 96.0 / Factor, PixelFormats.Pbgra32);
            rtb.Render(v);
            var px = new byte[sw * sh * 4];
            rtb.CopyPixels(px, sw * 4, 0);
            return Blur(px, sw, sh, t);
        }

        /// Three box passes ≈ gaussian (cheap: the image is already 1/6 of the size), then the
        /// theme's saturation and brightness.
        static BitmapSource Blur(byte[] px, int w, int h, Theme t)
        {
            var tmp = new byte[px.Length];
            int r = (int)Math.Round(t?.BlurRadius ?? 3);
            if (r > 0)
                for (int pass = 0; pass < 3; pass++) { BoxH(px, tmp, w, h, r); BoxH(Transpose(tmp, w, h), px, h, w, r); px = Transpose(px, h, w); }
            double sat = t?.Saturation ?? 1, bri = t?.Brightness ?? 1;
            bool adjust = Math.Abs(sat - 1) > 0.005 || Math.Abs(bri - 1) > 0.005;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (adjust)
                {
                    double b = px[i], g = px[i + 1], rr = px[i + 2];
                    double l = 0.0722 * b + 0.7152 * g + 0.2126 * rr;
                    px[i] = Clamp255((l + (b - l) * sat) * bri);
                    px[i + 1] = Clamp255((l + (g - l) * sat) * bri);
                    px[i + 2] = Clamp255((l + (rr - l) * sat) * bri);
                }
                px[i + 3] = 255;
            }
            var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            src.Freeze();
            return src;
        }

        static byte Clamp255(double v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

        static void BoxH(byte[] src, byte[] dst, int w, int h, int r)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * w * 4;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int k = -r; k <= r; k++) sum += src[row + Math.Max(0, Math.Min(w - 1, k)) * 4 + c];
                    for (int x = 0; x < w; x++)
                    {
                        dst[row + x * 4 + c] = (byte)(sum / (2 * r + 1));
                        int add = Math.Min(w - 1, x + r + 1), sub = Math.Max(0, x - r);
                        sum += src[row + add * 4 + c] - src[row + sub * 4 + c];
                    }
                }
            }
        }

        static byte[] Transpose(byte[] src, int w, int h)
        {
            var dst = new byte[src.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    Buffer.BlockCopy(src, (y * w + x) * 4, dst, (x * h + y) * 4, 4);
            return dst;
        }
    }
}
