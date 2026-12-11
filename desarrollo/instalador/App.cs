using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace OrbitItSetup
{
    /// OrbitIt-Setup.exe. No arguments: the window. "--silent [--dest <folder>]": installs and exits
    /// (exit code 0 ok, 3 ok but After Effects must restart, 1 failed). --dest is for tests.
    static class App
    {
        [STAThread]
        static int Main(string[] args)
        {
            string Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            string dest = Arg("--dest") ?? Installer.DefaultDest;
            if (args.Contains("--silent"))
            {
                try { return Installer.Run(dest) ? 3 : 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }
            if (Arg("--shot") is string shotDir) { SetupWindow.Shots(dest, shotDir); return 0; }   // screenshots of every screen, for the guide and reviews
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            return app.Run(new SetupWindow(dest));
        }
    }

    /// ZickFX look: near-black window, one white primary pill, lavender only for progress and the done mark.
    class SetupWindow : Window
    {
        static readonly bool Es = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";
        static string L(string es, string en) => Es ? es : en;

        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static SolidColorBrush B(string hex) { var b = new SolidColorBrush(C(hex)); b.Freeze(); return b; }
        static readonly Brush Bg = B("#020202"), Surface = B("#121212"), Surface3 = B("#272727"), Line = B("#14FFFFFF"), Line2 = B("#29FFFFFF"),
                              Text = B("#FFFFFF"), Muted = B("#D1D1D1"), Faint = B("#8A8A8A"), Accent = B("#B9ACFF"), Warn = B("#F5C04A"), Danger = B("#FF6B6B"), Ok = B("#3DD6A0");
        static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");

        readonly string _dest;
        readonly Grid _body = new Grid();
        readonly StackPanel _buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        readonly Border _bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Surface3, Visibility = Visibility.Collapsed };
        readonly Border _fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        readonly TextBlock _status = new TextBlock { Foreground = Faint, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        bool _busy;

        public SetupWindow(string dest)
        {
            _dest = dest;
            Title = L("Instalar OrbitIt", "Install OrbitIt");
            Width = 560; SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = Font; Foreground = Text;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // header: logo, name, close
            var head = new DockPanel { Margin = new Thickness(18, 14, 12, 0), LastChildFill = false };
            var logo = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(6), Background = B("#FFFFF4"), Child = LogoMark() };
            head.Children.Add(logo);
            head.Children.Add(new TextBlock { Text = "OrbitIt", FontFamily = Display, FontWeight = FontWeights.SemiBold, FontSize = 13.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var close = IconButton("✕", () => { if (!_busy) Close(); });
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            Grid.SetRow(head, 0); root.Children.Add(head);

            _body.Margin = new Thickness(28, 18, 28, 0);
            Grid.SetRow(_body, 1); root.Children.Add(_body);

            var foot = new Grid { Margin = new Thickness(28, 22, 22, 22) };
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var track = new Grid(); track.Children.Add(_bar); track.Children.Add(_fill);
            left.Children.Add(track); left.Children.Add(_status);
            _status.Margin = new Thickness(0, 6, 0, 0);
            foot.Children.Add(left);
            Grid.SetColumn(_buttons, 1); foot.Children.Add(_buttons);
            Grid.SetRow(foot, 2); root.Children.Add(foot);

            Content = new Border { Background = Bg, BorderBrush = Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = root };
            KeyDown += (s, e) => { if (e.Key == Key.Escape && !_busy) Close(); };
            ShowWelcome();
        }

        /// Renders each screen to a PNG (2x) without showing the window.
        public static void Shots(string dest, string dir)
        {
            Directory.CreateDirectory(dir);
            var w = new SetupWindow(dest);
            void Save(string name)
            {
                var el = (FrameworkElement)w.Content;
                el.Measure(new Size(w.Width, double.PositiveInfinity));
                el.Arrange(new Rect(new Point(0, 0), new Size(w.Width, el.DesiredSize.Height)));
                el.UpdateLayout();
                var bmp = new RenderTargetBitmap((int)(w.Width * 2), (int)Math.Ceiling(el.DesiredSize.Height * 2), 192, 192, PixelFormats.Pbgra32);
                bmp.Render(el);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var f = File.Create(System.IO.Path.Combine(dir, name + ".png"))) enc.Save(f);
            }
            Save("1-bienvenida");
            w.ShowDone(false); Save("2-listo");
            w.ShowDone(true); Save("2b-listo-reiniciar");
            w.ShowError(new IOException("The process cannot access the file because it is being used by another process.")); Save("3-error");
        }

        /// The OrbitIt mark, black on cream (same drawing as the panel).
        static UIElement LogoMark()
        {
            // the panel logo (index.html .logo): four arcs of a ring and a centre dot, 32-unit box
            var arcs = new System.Windows.Shapes.Path { Stroke = Brushes.Black, StrokeThickness = 4, Data = Geometry.Parse("M18.39 4.75A11.5 11.5 0 0 1 27.25 13.61M27.25 18.39A11.5 11.5 0 0 1 18.39 27.25M13.61 27.25A11.5 11.5 0 0 1 4.75 18.39M4.75 13.61A11.5 11.5 0 0 1 13.61 4.75") };
            var dot = new Ellipse { Width = 6.8, Height = 6.8, Fill = Brushes.Black };
            var c = new Canvas { Width = 32, Height = 32 };
            c.Children.Add(arcs);
            Canvas.SetLeft(dot, 16 - 3.4); Canvas.SetTop(dot, 16 - 3.4); c.Children.Add(dot);
            return new Viewbox { Width = 18, Height = 18, Child = c };
        }

        // --- screens ---------------------------------------------------------------------------------
        void ShowWelcome()
        {
            string ver = Installer.PackageVersion(), have = Installer.InstalledVersion(_dest);
            var ae = Installer.AfterEffects();
            var s = Page(have == null ? L("Instalar OrbitIt", "Install OrbitIt") : L("Actualizar OrbitIt", "Update OrbitIt"),
                         L("Una rueda con tus acciones de After Effects, justo donde está el cursor.", "A wheel with your After Effects actions, right where your cursor is."));
            var list = List();
            list.Child = Rows(
                Row(L("Versión", "Version"), have == null ? ver : (have == ver ? ver + L(" · ya instalada, se reinstala", " · already installed, reinstalls") : have + "  →  " + ver), null),
                AeRow(ae),
                Row(L("Tus ajustes", "Your settings"), have == null ? L("Empiezas con las ruedas de fábrica", "You start with the factory wheels") : L("Se conservan tal cual", "Kept as they are"), null),
                Row(L("Dónde", "Where"), L("Solo para tu usuario de Windows, sin permisos de administrador", "Only for your Windows user, no admin rights needed"), null));
            s.Children.Add(list);
            if (Installer.AeRunning())
                s.Children.Add(Note(L("After Effects está abierto. Puedes instalar igual: OrbitIt aparecerá al reiniciarlo.",
                                      "After Effects is open. You can install anyway: OrbitIt shows up after restarting it."), Warn));
            SetButtons(Button(L("Cancelar", "Cancel"), false, Close), Button(have == null ? L("Instalar", "Install") : L("Actualizar", "Update"), true, StartInstall));
        }

        UIElement AeRow(System.Collections.Generic.List<Installer.AeInstall> ae)
        {
            if (ae.Count == 0)
                return Row("After Effects", L("No lo encontramos. Puedes instalar OrbitIt igual: aparecerá cuando lo instales.", "Not found. You can install OrbitIt anyway: it shows up once you install it."), Warn);
            var ok = ae.Where(a => a.Supported).Select(a => a.Name.Replace("After Effects ", "")).ToList();
            if (ok.Count == 0)
                return Row("After Effects", L("Necesita After Effects 2021 o posterior", "Needs After Effects 2021 or later"), Danger);
            return Row("After Effects", string.Join(", ", ok), Ok);
        }

        async void StartInstall()
        {
            _busy = true;
            SetButtons();
            _bar.Visibility = Visibility.Visible;
            _status.Text = L("Instalando…", "Installing…");
            var prog = new Progress<double>(v => _fill.Width = Math.Max(4, _bar.ActualWidth * v));
            try
            {
                IProgress<double> p = prog;
                bool restart = await Task.Run(() => Installer.Run(_dest, v => p.Report(v)));
                await Task.Delay(250);
                ShowDone(restart);
            }
            catch (Exception ex) { ShowError(ex); }
            finally { _busy = false; }
        }

        void ShowDone(bool restart)
        {
            _bar.Visibility = Visibility.Collapsed; _fill.Width = 0; _status.Text = "";
            var s = Page(L("OrbitIt está listo", "OrbitIt is ready"), null, true);
            var list = List();
            list.Child = Rows(
                Step("1", restart ? L("Reinicia After Effects para cargarlo.", "Restart After Effects to load it.") : L("Abre After Effects.", "Open After Effects.")),
                Step("2", L("Pon el cursor sobre el visor o la línea de tiempo y mantén Tab. Ve hacia una acción y suelta.",
                            "Hover the viewer or the timeline and hold Tab. Move toward an action and release.")),
                Step("3", L("Para personalizarlo: Ventana › Extensiones › OrbitIt. La primera vez te enseña lo básico.",
                            "To customize it: Window › Extensions › OrbitIt. The first time it shows you the basics.")));
            s.Children.Add(list);
            s.Children.Add(Note(L("Para desinstalarlo: Configuración de Windows › Aplicaciones › OrbitIt.", "To uninstall: Windows Settings › Apps › OrbitIt."), Faint));
            SetButtons(Button(L("Cerrar", "Close"), true, Close));
        }

        void ShowError(Exception ex)
        {
            _bar.Visibility = Visibility.Collapsed; _fill.Width = 0; _status.Text = "";
            var s = Page(L("No se pudo instalar", "Couldn't install"), null);
            string why = ex is UnauthorizedAccessException || ex is IOException
                ? L("Algún archivo de OrbitIt está en uso. Cierra After Effects y vuelve a intentarlo.", "An OrbitIt file is in use. Close After Effects and try again.")
                : L("Vuelve a intentarlo. Si sigue fallando, escríbenos con este mensaje:", "Try again. If it keeps failing, write to us with this message:");
            s.Children.Add(Note(why, Muted));
            s.Children.Add(new TextBox { Text = ex.Message, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Surface, Foreground = Faint, BorderBrush = Line,
                                         FontFamily = new FontFamily("Cascadia Code, Consolas"), FontSize = 11, Padding = new Thickness(8), Margin = new Thickness(0, 10, 0, 0) });
            SetButtons(Button(L("Cerrar", "Close"), false, Close), Button(L("Reintentar", "Try again"), true, StartInstall));
        }

        // --- building blocks -----------------------------------------------------------------------------
        StackPanel Page(string title, string sub, bool done = false)
        {
            _body.Children.Clear();
            var s = new StackPanel();
            var t = new StackPanel { Orientation = Orientation.Horizontal };
            if (done)
            {
                var mark = new Grid { Width = 26, Height = 26, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                mark.Children.Add(new Ellipse { Fill = Accent });
                mark.Children.Add(new TextBlock { Text = "✓", Foreground = B("#121212"), FontWeight = FontWeights.Bold, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                t.Children.Add(mark);
            }
            t.Children.Add(new TextBlock { Text = title, FontFamily = Display, FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            s.Children.Add(t);
            if (sub != null) s.Children.Add(new TextBlock { Text = sub, Foreground = Muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            _body.Children.Add(s);
            return s;
        }

        static Border List() => new Border { Background = Surface, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 18, 0, 0) };

        static UIElement Rows(params UIElement[] rows)
        {
            var s = new StackPanel();
            for (int i = 0; i < rows.Length; i++)
                s.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0), Child = rows[i] });
            return s;
        }

        static UIElement Row(string label, string value, Brush dot)
        {
            var g = new Grid { Margin = new Thickness(14, 11, 14, 11) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top });
            var v = new StackPanel { Orientation = Orientation.Horizontal };
            if (dot != null) v.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = dot, Margin = new Thickness(0, 5, 8, 0), VerticalAlignment = VerticalAlignment.Top });
            v.Children.Add(new TextBlock { Text = value, FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = dot != null ? 336 : 350 });
            Grid.SetColumn(v, 1); g.Children.Add(v);
            return g;
        }

        static UIElement Step(string n, string text)
        {
            var g = new Grid { Margin = new Thickness(14, 11, 14, 11) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var num = new Grid { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            num.Children.Add(new Ellipse { Fill = Surface3 });
            num.Children.Add(new TextBlock { Text = n, FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            g.Children.Add(num);
            var t = new TextBlock { Text = text, FontSize = 12.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(t, 1); g.Children.Add(t);
            return g;
        }

        static UIElement Note(string text, Brush color) =>
            new TextBlock { Text = text, Foreground = color, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 12, 0, 0) };

        void SetButtons(params UIElement[] b)
        {
            _buttons.Children.Clear();
            foreach (var x in b) _buttons.Children.Add(x);
            if (b.Length > 0 && b[b.Length - 1] is Border last) last.Loaded += (s, e) => last.Focus();
        }

        /// A pill: primary = white with black text (one per screen), otherwise surface with a fine border.
        static Border Button(string text, bool primary, Action click)
        {
            var normal = primary ? B("#FFFFFF") : Surface;
            var hover = primary ? B("#E6E6E6") : Surface3;
            var b = new Border
            {
                Height = 32, MinWidth = 96, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(8, 0, 0, 0), CornerRadius = new CornerRadius(16),
                Background = normal, BorderBrush = primary ? Brushes.Transparent : Line2, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Focusable = true,
                Child = new TextBlock { Text = text, FontWeight = FontWeights.Bold, FontSize = 12, Foreground = primary ? Brushes.Black : Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            b.MouseEnter += (s, e) => b.Background = hover;
            b.MouseLeave += (s, e) => b.Background = normal;
            b.MouseLeftButtonUp += (s, e) => click();
            b.KeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { click(); e.Handled = true; } };
            return b;
        }

        static Border IconButton(string glyph, Action click)
        {
            var b = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                                 Child = new TextBlock { Text = glyph, Foreground = Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                                 ToolTip = L("Cerrar", "Close") };
            b.MouseEnter += (s, e) => b.Background = B("#1C1C1C");
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }
    }
}
