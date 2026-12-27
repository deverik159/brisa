using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly: AssemblyTitle("Brisa")]
[assembly: AssemblyProduct("Brisa")]
[assembly: AssemblyDescription("Limpieza y privacidad para Windows, sin telemetría")]
[assembly: AssemblyVersion("0.11.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace Brisa
{
    public class Ring : FrameworkElement
    {
        static readonly FrameworkPropertyMetadataOptions R = FrameworkPropertyMetadataOptions.AffectsRender;
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, R));
        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register("Track", typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(null, R));
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(null, R));
        public double Value { get { return (double)GetValue(ValueProperty); } set { SetValue(ValueProperty, value); } }

        public void Animate(double to)
        {
            BeginAnimation(ValueProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(700)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        protected override void OnRender(DrawingContext dc)
        {
            const double w = 14;
            double r = Math.Min(ActualWidth, ActualHeight) / 2 - w / 2;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            dc.DrawEllipse(null, new Pen((Brush)GetValue(TrackProperty), w), c, r, r);
            double v = Math.Max(0, Math.Min(0.9999, Value));
            if (v < 0.002) return;
            double a = v * 2 * Math.PI;
            var end = new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
            var fig = new PathFigure(new Point(c.X, c.Y - r), new[] { new ArcSegment(end, new Size(r, r), 0, v > 0.5, SweepDirection.Clockwise, true) }, false);
            var pen = new Pen((Brush)GetValue(FillProperty), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, new PathGeometry(new[] { fig }));
        }
    }

    public class Ui
    {
        public readonly Window Window;
        readonly Ring ring = new Ring();
        readonly BackupStore store;
        readonly string home;
        readonly Personalizer look;
        readonly List<LookItem> brisaThemes;
        List<CleanCategory> cleaning = new List<CleanCategory>();
        List<Tweak> tweaks = new List<Tweak>();
        List<InstalledProgram> desktop, storeApps, updates;
        bool checkingUpdates;
        string updatesError;
        bool dark, busy, scanned;
        string storeError;
        TaskCompletionSource<bool> dialog;

        T Get<T>(string name) where T : class { return (T)Window.FindName(name); }
        TextBlock Text(string name) { return Get<TextBlock>(name); }
        Button Btn(string name) { return Get<Button>(name); }

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        public Ui(string backupFile) : this(backupFile, new WindowsDesktop(), "") { }

        public Ui(string backupFile, IDesktop desktop, string registryRoot)
        {
            home = Path.GetDirectoryName(backupFile);
            store = new BackupStore(backupFile);
            look = new Personalizer(home, store, desktop, registryRoot); desktopApi = desktop;
            brisaThemes = Themes.Select(t => new LookItem { Name = t[0], Swatch = new SolidColorBrush((Color)ColorConverter.ConvertFromString(t[1])) }).ToList();
            using (var s = Resource("MainWindow.xaml")) Window = (Window)XamlReader.Load(s);
            using (var s = Resource("icon.ico"))
            {
                var frames = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
                Window.Icon = frames[0];
                Get<Image>("Logo").Source = frames.OrderByDescending(f => f.PixelWidth).First();
            }
            ring.SetResourceReference(Ring.TrackProperty, "Card");
            ring.SetResourceReference(Ring.FillProperty, "Accent");
            Get<Border>("RingHost").Child = ring;
            LoadTheme();
            Wire();
            ShowDisk();
        }

        // ---------- Apariencia ----------
        static bool SystemUsesDark()
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return v is int && (int)v == 0;
        }

        // Nombre, color en oscuro, color en claro y tono de los grises.
        static readonly string[][] Themes = {
            new[] { "Menta", "#5FE0B0", "#0B7F5C" }, new[] { "Océano", "#6CB8FF", "#1261AB" }, new[] { "Violeta", "#BBA5FF", "#6344BE" },
            new[] { "Coral", "#FF9F8A", "#B33B20" }, new[] { "Ámbar", "#F2C14E", "#855600" }, new[] { "Grafito", "#CFD6DB", "#414B53" } };
        int accent;

        // Mantiene la claridad de cada gris y solo cambia su tono, así el contraste no varía.
        static Color Tint(string hex, Color hue, bool gray)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            double l = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B), h = (0.2126 * hue.R + 0.7152 * hue.G + 0.0722 * hue.B);
            double chroma = Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
            double hc = Math.Max(1, Math.Max(hue.R, Math.Max(hue.G, hue.B)) - Math.Min(hue.R, Math.Min(hue.G, hue.B)));
            double k = chroma / hc * (gray ? 0.4 : 1);
            Func<byte, byte> f = v => (byte)Math.Max(0, Math.Min(255, l + (v - h) * k));
            return Color.FromRgb(f(hue.R), f(hue.G), f(hue.B));
        }

        public void SetTheme(bool useDark) { SetTheme(useDark, accent); }

        public void SetTheme(bool useDark, int theme)
        {
            dark = useDark; accent = theme;
            string[] keys = { "Side", "Bg", "Card", "Line", "Text", "Muted", "Accent", "OnAccent", "Warn" };
            string[] d = { "#0E1513", "#131B19", "#1B2523", "#2A3834", "#EAF2EF", "#93A69F", "", "#08130F", "#F2B866" };
            string[] l = { "#E9F0ED", "#F6F9F8", "#FFFFFF", "#D7E1DD", "#13201C", "#566962", "", "#FFFFFF", "#955C00" };
            var hue = (Color)ColorConverter.ConvertFromString(Themes[accent][dark ? 1 : 2]);
            for (int i = 0; i < keys.Length; i++)
            {
                string hex = dark ? d[i] : l[i];
                var c = keys[i] == "Accent" ? hue : keys[i] == "Warn" ? (Color)ColorConverter.ConvertFromString(hex) : Tint(hex, hue, Themes[accent][0] == "Grafito");
                var b = new SolidColorBrush(c);
                b.Freeze(); Window.Resources[keys[i]] = b;
            }
            Btn("ThemeButton").Content = dark ? "Tema claro" : "Tema oscuro";
            foreach (var t in brisaThemes) t.Current = t.Name == Themes[accent][0];
        }

        // Recuerda la apariencia elegida; hasta entonces sigue a Windows.
        void SaveTheme()
        {
            try { Directory.CreateDirectory(home); File.WriteAllText(Path.Combine(home, "apariencia.txt"), (dark ? "oscuro " : "claro ") + Themes[accent][0]); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        void LoadTheme()
        {
            string f = Path.Combine(home, "apariencia.txt"); bool useDark = SystemUsesDark(); int theme = 0;
            try
            {
                if (File.Exists(f))
                {
                    var p = File.ReadAllText(f).Trim().Split(' '); useDark = p[0] == "oscuro";
                    theme = Math.Max(0, Array.FindIndex(Themes, t => p.Length > 1 && t[0] == p[1]));
                }
            }
            catch (IOException) { }
            SetTheme(useDark, theme);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        // ---------- Eventos ----------
        void Wire()
        {
            Window.SourceInitialized += delegate
            {
                int round = 2;
                try { DwmSetWindowAttribute(new WindowInteropHelper(Window).Handle, 33, ref round, 4); } catch { }
            };
            // Al maximizar, Windows deja el borde de la ventana fuera de la pantalla.
            Window.StateChanged += delegate { Get<Grid>("Root").Margin = new Thickness(Window.WindowState == WindowState.Maximized ? 7 : 0); };
            Window.Closing += (s, e) => { if (busy) { e.Cancel = true; } };
            Btn("MinButton").Click += delegate { Window.WindowState = WindowState.Minimized; };
            Btn("MaxButton").Click += delegate { Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            Btn("CloseButton").Click += delegate { Window.Close(); };
            Btn("ThemeButton").Click += delegate { SetTheme(!dark); SaveTheme(); };
            Btn("VersionButton").Content = "Versión " + Release.Current + "  ·  Buscar nueva";
            Btn("VersionButton").Click += async delegate { await CheckRelease(); };
            Btn("ElevateButton").Click += delegate { Elevate(); };
            if (Sys.IsAdmin) { Btn("ElevateButton").Visibility = Visibility.Collapsed; Text("AdminLabel").Visibility = Visibility.Visible; }

            WireLauncher(); WireStore();
            foreach (var n in new[] { "Home", "Launch", "Clean", "Privacy", "Apps", "Look", "Store", "Keys" })
            {
                string page = n;
                Get<RadioButton>("Nav" + n).Checked += delegate { Show(page); };
            }
            Btn("TileClean").Click += delegate { Go("Clean"); };
            Btn("TilePrivacy").Click += delegate { Go("Privacy"); };
            Btn("TileApps").Click += delegate { Go("Apps"); };

            Btn("HomeAction").Click += async delegate { if (scanned) Go("Clean"); else await Scan(); };
            Btn("ScanButton").Click += async delegate { await Scan(); };
            Btn("CleanButton").Click += async delegate { await Clean(); };
            Get<ItemsControl>("CleanList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate { UpdateCleaning(); }));

            Btn("ProtectAll").Click += async delegate { await ProtectAll(); };
            Get<ItemsControl>("PrivacyList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) =>
            {
                var box = e.OriginalSource as CheckBox;
                if (box != null) await Toggle((Tweak)box.DataContext);
            }));

            foreach (var n in new[] { "SegDesktop", "SegStore", "SortName", "SortSize" }) Get<RadioButton>(n).Checked += delegate { FilterApps(); };
            Get<RadioButton>("SegUpdates").Checked += async delegate { FilterApps(); if (updates == null && !busy) await CheckUpdates(); };
            Btn("UpdateAll").Click += async delegate { if (updates != null) await Update(updates.ToList()); };
            Get<CheckBox>("AutoCheck").IsChecked = File.Exists(AutoFile);
            Get<CheckBox>("AutoCheck").Click += delegate
            {
                try
                {
                    if (Get<CheckBox>("AutoCheck").IsChecked == true) { Directory.CreateDirectory(home); File.WriteAllText(AutoFile, "sí"); }
                    else File.Delete(AutoFile);
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            };
            Get<TextBox>("Search").TextChanged += delegate { FilterApps(); };
            Btn("AppsRefresh").Click += async delegate { if (Get<RadioButton>("SegUpdates").IsChecked == true) await CheckUpdates(); else await LoadApps(); };
            Get<ListBox>("AppsList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) =>
            {
                var b = e.OriginalSource as Button;
                var p = b == null ? null : (InstalledProgram)b.DataContext;
                if (p != null) await (p.UpdateId != null ? Update(new List<InstalledProgram> { p }) : Uninstall(p));
            }));

            WireLook();
            Btn("LeftSkip").Click += delegate { Show("Apps"); };
            Btn("LeftDelete").Click += async delegate { await DeleteLeftovers(); };
            Get<TreeView>("LeftTree").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                if (b != null) Reveal((LeftoverNode)b.DataContext);
            }));

            Btn("KeysRefresh").Click += delegate { FindKeyboard(); };
            Btn("KeysOpen").Click += async delegate { await OpenHub(); };

            Btn("DialogOk").Click += delegate { CloseDialog(true); };
            Btn("DialogCancel").Click += delegate { CloseDialog(false); };
        }

        public void Go(string page) { Get<RadioButton>("Nav" + page).IsChecked = true; }

        void Show(string page)
        {
            foreach (var n in new[] { "Home", "Launch", "Clean", "Privacy", "Apps", "Look", "Store", "Keys", "Left" })
                Get<FrameworkElement>("Page" + n).Visibility = n == page ? Visibility.Visible : Visibility.Collapsed;
            if (page == "Launch")
            {
                Window.Dispatcher.BeginInvoke(new Action(() => Get<TextBox>("LaunchSearch").Focus()), System.Windows.Threading.DispatcherPriority.Input);
                if (launchItems == null) { var l = LoadLauncher(); }
            }
            if (page == "Keys") FindKeyboard();
            if (page == "Look") { var t = LoadLook(); }
            if (page == "Store") { var t = ShowStore(); }
        }

        // ---------- Lanzador ----------
        List<LaunchItem> launchItems;
        bool loadingLauncher;
        int kind = -1;                                   // -1: todas las categorías
        LaunchItem menuItem;
        string PinFile { get { return Path.Combine(home, "favoritos.txt"); } }
        string KindFile { get { return Path.Combine(home, "categorias.txt"); } }

        void WireLauncher()
        {
            for (int i = -1; i < Launcher.Kinds.Length; i++)
            {
                int n = i; var r = new RadioButton { Content = n < 0 ? "Todos" : Launcher.Kinds[n], GroupName = "kind", Style = (Style)Window.FindResource("Seg"), IsChecked = n < 0 };
                r.Checked += delegate { kind = n; FilterLauncher(); Get<ScrollViewer>("LaunchScroll").ScrollToTop(); };
                Get<StackPanel>("KindList").Children.Add(r);
            }
            var menu = LauncherMenu();
            foreach (var n in new[] { "FavList", "LaunchList" })
            {
                var list = Get<ItemsControl>(n); list.ContextMenu = menu;
                list.ContextMenuOpening += (s, e) =>
                {
                    var over = e.OriginalSource as FrameworkElement; menuItem = over == null ? null : over.DataContext as LaunchItem;
                    if (menuItem == null) e.Handled = true; else MarkMenu(menu);
                };
                list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
                {
                    var b = e.OriginalSource as Button; if (b == null) return;
                    if (b.Name == "Pin") TogglePin((LaunchItem)b.DataContext); else OpenProgram((LaunchItem)b.DataContext);
                }));
            }
            var box = Get<TextBox>("LaunchSearch");
            box.TextChanged += delegate { FilterLauncher(); };
            box.KeyDown += (s, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter || box.Text.Trim() == "") return;
                var first = Found().FirstOrDefault(); if (first != null) OpenProgram(first);
            };
            Btn("LaunchRefresh").Click += async delegate { await LoadLauncher(); };
        }

        // Clic derecho (o la tecla Menú) sobre un programa: elegir su categoría.
        ContextMenu LauncherMenu()
        {
            var menu = new ContextMenu();
            for (int i = -1; i < Launcher.Kinds.Length; i++)
            {
                int n = i; var m = new MenuItem { Header = n < 0 ? "Categoría automática" : "Mover a " + Launcher.Kinds[n], Tag = n };
                m.Click += delegate { SetKind(menuItem, n); }; menu.Items.Add(m);
            }
            return menu;
        }

        void MarkMenu(ContextMenu menu)
        {
            foreach (MenuItem m in menu.Items) { m.IsChecked = (int)m.Tag == menuItem.Kind; m.IsEnabled = (int)m.Tag >= 0 || menuItem.Chosen >= 0; }
        }

        void SetKind(LaunchItem i, int n)
        {
            if (i == null) return;
            i.Chosen = n == i.Auto ? -1 : n; FilterLauncher();
            Text("LaunchStatus").Text = i.Name + " está ahora en " + Launcher.Kinds[i.Kind] + ".";
            try { Directory.CreateDirectory(home); File.WriteAllLines(KindFile, launchItems.Where(x => x.Chosen >= 0).Select(x => Launcher.Kinds[x.Chosen] + "\t" + x.Id)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public async Task LoadLauncher()
        {
            if (loadingLauncher) return;
            loadingLauncher = true; Text("LaunchStatus").Text = "Leyendo los programas del menú Inicio…";
            string error = null;
            try
            {
                var items = await Task.Run(() => Launcher.Read());
                var pins = new HashSet<string>(File.Exists(PinFile) ? File.ReadAllLines(PinFile) : new string[0]);
                foreach (var i in items) i.Pinned = pins.Contains(i.Id);
                if (File.Exists(KindFile)) foreach (var line in File.ReadAllLines(KindFile))
                {
                    var p = line.Split(new[] { '\t' }, 2); var it = p.Length < 2 ? null : items.FirstOrDefault(x => x.Id == p[1]);
                    if (it != null) it.Chosen = Array.IndexOf(Launcher.Kinds, p[0]);
                }
                launchItems = items; FilterLauncher();
                await Task.Run(() => Launcher.LoadIcons(items));
            }
            catch (Exception ex) { error = ex.Message; }
            loadingLauncher = false;
            if (error != null) Text("LaunchStatus").Text = "No se pudieron leer los programas. " + error;
        }

        // Primero los que empiezan por lo que se escribió; se ignoran los acentos.
        IEnumerable<LaunchItem> Found()
        {
            var all = Matching().ToList(); var inKind = all.Where(i => kind < 0 || i.Kind == kind).ToList();
            return inKind.Count > 0 || Get<TextBox>("LaunchSearch").Text.Trim() == "" ? inKind : all;   // si no está en la categoría, se busca en todas
        }

        IEnumerable<LaunchItem> Matching()
        {
            string q = Get<TextBox>("LaunchSearch").Text.Trim(); var c = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
            var opt = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
            return (launchItems ?? new List<LaunchItem>()).Where(i => q == "" || c.IndexOf(i.Name, q, opt) >= 0)
                .OrderByDescending(i => i.Pinned).ThenByDescending(i => q != "" && c.IsPrefix(i.Name, q, opt));
        }

        void FilterLauncher()
        {
            Text("LaunchHint").Visibility = Get<TextBox>("LaunchSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed;
            if (launchItems == null) return;
            var found = Found().ToList(); var pins = found.Where(i => i.Pinned).ToList();
            Get<ItemsControl>("FavList").ItemsSource = pins;
            bool searching = Get<TextBox>("LaunchSearch").Text.Trim() != "", elsewhere = kind >= 0 && found.Any(i => i.Kind != kind);
            var rest = found.Where(i => !i.Pinned).ToList(); var sections = new List<LaunchSection>();
            if (kind < 0 && !searching)
                for (int k = 0; k < Launcher.Kinds.Length; k++) sections.Add(new LaunchSection { Title = Launcher.Kinds[k], Items = rest.Where(i => i.Kind == k).ToList() });
            else sections.Add(new LaunchSection { Title = pins.Count > 0 ? "Los demás" : "", Items = rest });
            Get<ItemsControl>("LaunchList").ItemsSource = sections.Where(s => s.Items.Count > 0).ToList();
            foreach (RadioButton r in Get<StackPanel>("KindList").Children)
            {
                int n = Get<StackPanel>("KindList").Children.IndexOf(r) - 1;
                r.Content = n < 0 ? "Todos" : Launcher.Kinds[n] + "  " + launchItems.Count(i => i.Kind == n);
            }
            Get<StackPanel>("FavBox").Visibility = pins.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Text("LaunchStatus").Text = found.Count == 0 ? (searching ? "No hay ningún programa con ese nombre." : "No hay nada en esta categoría. Con clic derecho sobre un programa puedes moverlo aquí.")
                : elsewhere ? "No está en " + Launcher.Kinds[kind] + "; esto es lo que hay en las demás categorías."
                : Fmt.Count(found.Count, "programa", "programas") + ". Haz clic para abrir; con clic derecho cambias su categoría.";
        }

        void TogglePin(LaunchItem i)
        {
            i.Pinned = !i.Pinned; FilterLauncher();
            try { Directory.CreateDirectory(home); File.WriteAllLines(PinFile, launchItems.Where(x => x.Pinned).Select(x => x.Id)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        void OpenProgram(LaunchItem i)
        {
            try { Launcher.Open(i); Text("LaunchStatus").Text = "Abriendo " + i.Name + "…"; }
            catch (Exception ex) { Text("LaunchStatus").Text = "No se pudo abrir " + i.Name + ". " + ex.Message; }
        }

        // ---------- Tienda ----------
        List<StoreItem> packs, photos;
        List<StoreItem> Packs { get { return packs ?? (packs = Store.Packs(home)); } }
        int topic, photoOffset, photoRequest;
        // Volver a un tema ya visto no repite la búsqueda.
        readonly Dictionary<int, Tuple<List<StoreItem>, int>> seen = new Dictionary<int, Tuple<List<StoreItem>, int>>();

        List<LookItem> StorePhotos()
        {
            var list = new List<LookItem>(); string dir = Store.PhotoDir(home);
            if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*.jpg")) try { list.Add(Personalizer.StorePhoto(f)); } catch (Exception) { }
            return list;
        }

        void WireStore()
        {
            for (int i = 0; i < Store.Topics.Length; i++)
            {
                int n = i; var r = new RadioButton { Content = Store.Topics[i][0], GroupName = "topic", Style = (Style)Window.FindResource("Seg"), IsChecked = i == 0 };
                r.Checked += async delegate { topic = n; await LoadPhotos(false); };
                Get<StackPanel>("TopicList").Children.Add(r);
            }
            foreach (var n in new[] { "StoreCursors", "StoreIcons", "StorePhotos" }) Get<RadioButton>(n).Checked += async delegate { await ShowStore(); };
            Btn("StoreMore").Click += async delegate { await LoadPhotos(photos != null); };
            Get<ItemsControl>("StoreList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) =>
            {
                var b = e.OriginalSource as Button; if (b == null) return; var i = (StoreItem)b.DataContext;
                if (b.Name == "Source") { if (Store.Allowed(i.Page)) Process.Start(new ProcessStartInfo(i.Page) { UseShellExecute = true }); }
                else await UseStore(i);
            }));
        }

        async Task ShowStore()
        {
            bool isPhotos = Get<RadioButton>("StorePhotos").IsChecked == true; string kind = Get<RadioButton>("StoreIcons").IsChecked == true ? "icono" : "cursor";
            Get<Border>("TopicBox").Visibility = isPhotos ? Visibility.Visible : Visibility.Collapsed;
            if (isPhotos) { if (photos == null) await LoadPhotos(false); else ShowPhotos(); return; }
            photoRequest++; Btn("StoreMore").Visibility = Visibility.Collapsed;
            var list = Packs.Where(p => p.Kind == kind).ToList();
            Get<ItemsControl>("StoreList").ItemsSource = list; Get<ScrollViewer>("StoreScroll").ScrollToTop();
            Text("StoreStatus").Text = Fmt.Count(list.Count, "pack gratuito", "packs gratuitos") + " con licencia abierta. Se descargan de la página de cada autor.";
        }

        void ShowPhotos()
        {
            if (Get<RadioButton>("StorePhotos").IsChecked != true) return;
            Get<ItemsControl>("StoreList").ItemsSource = photos.ToList();
            Btn("StoreMore").Content = "Ver más"; Btn("StoreMore").Visibility = photoOffset >= 0 ? Visibility.Visible : Visibility.Collapsed;
            Text("StoreStatus").Text = "Fotos destacadas de Wikimedia Commons, gratuitas y con licencia abierta.";
        }

        async Task LoadPhotos(bool more)
        {
            int request = ++photoRequest, offset = more ? photoOffset : 0, chosen = topic;
            if (!more && seen.ContainsKey(chosen))
            {
                photos = seen[chosen].Item1; photoOffset = seen[chosen].Item2; ShowPhotos(); Get<ScrollViewer>("StoreScroll").ScrollToTop();
                var missing = photos; await Task.Run(() => Store.LoadThumbs(missing)); return;
            }
            if (!more) { photos = null; Get<ItemsControl>("StoreList").ItemsSource = null; Get<ScrollViewer>("StoreScroll").ScrollToTop(); }
            Btn("StoreMore").Visibility = Visibility.Collapsed; Text("StoreStatus").Text = "Buscando fotos en Wikimedia Commons…";
            List<StoreItem> found = null; string error = null; string words = Store.Topics[topic][1];
            try { found = await Task.Run(() => Store.Photos(home, words, ref offset)); } catch (Exception ex) { error = ex.Message; }
            if (request != photoRequest) return;   // mientras tanto se eligió otra cosa
            if (error != null) { Text("StoreStatus").Text = "No se pudieron cargar las fotos. " + error; Btn("StoreMore").Content = "Reintentar"; Btn("StoreMore").Visibility = Visibility.Visible; return; }
            photos = (more && photos != null ? photos : new List<StoreItem>()).Concat(found).GroupBy(p => p.Id).Select(g => g.First()).ToList(); photoOffset = offset; seen[chosen] = Tuple.Create(photos, offset);
            ShowPhotos();
            await Task.Run(() => Store.LoadThumbs(found));
        }

        async Task UseStore(StoreItem i)
        {
            if (i.Working) return;
            i.Working = true; string error = null, path = null; LookItem item = null; bool cursor = i.Kind == "cursor", photo = i.Kind == "fondo";
            Text("StoreStatus").Text = (i.Installed ? "Aplicando " : "Descargando ") + i.Name + "…";
            try
            {
                path = await Task.Run(() => photo ? Store.InstallPhoto(home, i) : Store.InstallPack(home, i));
                item = photo ? Personalizer.StorePhoto(path) : Personalizer.StorePack(i.Name, path, cursor);
            }
            catch (Exception ex) { error = ex.Message; }
            i.Working = false;
            if (error != null) { Text("StoreStatus").Text = "No se instaló " + i.Name + "."; await Ask("No se pudo instalar " + i.Name, error, "Entendido", false); return; }
            i.Installed = true;
            // También queda en Personalizar, junto a los demás.
            var list = photo ? walls : cursor ? cursors : icons; string control = photo ? "WallList" : cursor ? "CursorList" : "IconList";
            if (list != null)
            {
                var old = list.FirstOrDefault(x => photo ? x.File == path : x.Name == i.Name);
                if (old != null) item = old; else { list = list.Concat(new[] { item }).ToList(); Get<ItemsControl>(control).ItemsSource = list; }
                if (photo) walls = list; else if (cursor) cursors = list; else icons = list;
            }
            bool done = false;
            await Change(photo ? "el fondo" : cursor ? "el cursor" : "los iconos", () =>
            {
                if (photo) look.ApplyWallpaper(path); else if (cursor) look.ApplyCursors(item); else UseIcons(item);
                Mark(list, item); done = true;
            });
            Text("StoreStatus").Text = done ? "Ya usas " + i.Name + ". Puedes volver al original en Personalizar." : "No se aplicó " + i.Name + ".";
        }

        // ---------- Personalizar ----------
        bool lookLoaded;
        List<LookItem> walls, cursors, icons;

        public async Task LoadLook()
        {
            UpdateLook();
            if (lookLoaded) return;
            lookLoaded = true;
            Get<ItemsControl>("ThemeList").ItemsSource = brisaThemes;
            walls = Art.Scenes.Select(s => new LookItem { Name = s.Name, Previews = new List<ImageSource> { Art.Render(s, 340, 192) } }).ToList();
            Get<ItemsControl>("WallList").ItemsSource = walls;
            string error = null;
            try
            {
                cursors = new List<LookItem> {
                    look.DrawnCursors("Menta", Art.C("#2FBF8F"), Colors.White), look.DrawnCursors("Océano", Art.C("#2F86E0"), Colors.White),
                    look.DrawnCursors("Violeta", Art.C("#7F5AF0"), Colors.White), look.DrawnCursors("Coral", Art.C("#F0644B"), Colors.White),
                    look.DrawnCursors("Noche", Art.C("#16191C"), Colors.White) };
                cursors.AddRange(Personalizer.WindowsCursors());
                icons = new List<LookItem> {
                    look.DrawnIcons("Menta", Art.C("#3CCB9A"), Art.C("#0B7F5C")), look.DrawnIcons("Océano", Art.C("#58A9F5"), Art.C("#1B57A8")),
                    look.DrawnIcons("Violeta", Art.C("#A58BFA"), Art.C("#5B3CC4")), look.DrawnIcons("Coral", Art.C("#FF9478"), Art.C("#C8452B")),
                    look.DrawnIcons("Grafito", Art.C("#8A959E"), Art.C("#4A545C")) };
                foreach (var p in Packs.Where(p => p.Installed))
                    try { (p.Kind == "cursor" ? cursors : icons).Add(Personalizer.StorePack(p.Name, Store.PackDir(home, p), p.Kind == "cursor")); } catch (Exception) { }   // un pack dañado no impide ver los demás
            }
            catch (Exception ex) { error = ex.Message; }
            Get<ItemsControl>("CursorList").ItemsSource = cursors; Get<ItemsControl>("IconList").ItemsSource = icons;
            if (error != null) { await Ask("No se pudieron preparar los packs", error, "Entendido", false); return; }
            walls = walls.Concat(await Task.Run(() => StorePhotos().Concat(Personalizer.WindowsWallpapers()).ToList())).ToList();
            Get<ItemsControl>("WallList").ItemsSource = walls;
        }

        void UpdateLook()
        {
            foreach (var p in new[] { new[] { "WallRestore", "fondo" }, new[] { "CursorRestore", "cursor" }, new[] { "ColorRestore", "color" } })
                Btn(p[0]).Visibility = look.Changed(p[1]) ? Visibility.Visible : Visibility.Collapsed;
            Btn("IconRestore").Visibility = look.IconsChanged ? Visibility.Visible : Visibility.Collapsed;
            Get<CheckBox>("DarkSwitch").IsChecked = !look.Get("AppsUseLightTheme");
            Get<CheckBox>("GlassSwitch").IsChecked = look.Get("EnableTransparency");
            Text("WallNote").Visibility = Sys.IsRunning("wallpaper64") || Sys.IsRunning("wallpaper32") ? Visibility.Visible : Visibility.Collapsed;
        }

        async Task Change(string what, Action action)
        {
            string error = null;
            try { action(); } catch (Exception ex) { error = ex.Message; }
            UpdateLook();
            if (error != null) await Ask("No se pudo cambiar " + what, error, "Entendido", false);
        }

        static void Mark(List<LookItem> list, LookItem chosen) { if (list != null) foreach (var i in list) i.Current = i == chosen; }

        void WireList(string name, Func<LookItem, Task> pick)
        {
            Get<ItemsControl>(name).AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) =>
            {
                var b = e.OriginalSource as Button;
                if (b != null) await pick((LookItem)b.DataContext);
            }));
        }

        static string PickFile(string title, string filter)
        {
            var d = new OpenFileDialog { Title = title, Filter = filter };
            return d.ShowDialog() == true ? d.FileName : null;
        }

        void UseIcons(LookItem i)
        {
            Func<string, bool> on = n => Get<CheckBox>(n).IsChecked == true;
            Text("IconNote").Text = look.ApplyIcons(i, on("ScopeFolders"), on("ScopeShortcuts"), on("ScopePc"));
        }

        readonly IDesktop desktopApi;

        async Task RestartExplorer()
        {
            if (busy) return;
            if (!await Ask("¿Reiniciar el Explorador?", "La barra de tareas y el escritorio desaparecerán unos segundos y se cerrarán las carpetas que tengas abiertas. Tus programas siguen abiertos.\n\nSi estás copiando o moviendo archivos, espera a que termine.", "Reiniciar", true)) return;
            SetBusy(true); Btn("ExplorerButton").IsEnabled = false; Btn("ExplorerButton").Content = "Reiniciando…";
            string error = null;
            try { await Task.Run(() => desktopApi.RestartExplorer()); } catch (Exception ex) { error = ex.Message; }
            Btn("ExplorerButton").Content = "Reiniciar Explorador"; Btn("ExplorerButton").IsEnabled = true; SetBusy(false);
            if (error != null) await Ask("No se pudo reiniciar", error, "Entendido", false);
        }

        void WireLook()
        {
            Btn("ExplorerButton").Click += async delegate { await RestartExplorer(); };
            // Al llegar al final de la galería, la rueda sigue moviendo la página.
            var gallery = Get<ScrollViewer>("WallScroll");
            gallery.PreviewMouseWheel += (s, e) =>
            {
                if (e.Delta < 0 ? gallery.VerticalOffset < gallery.ScrollableHeight : gallery.VerticalOffset > 0) return;
                e.Handled = true;
                ((UIElement)gallery.Parent).RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
            };
            WireList("ThemeList", i => { SetTheme(dark, brisaThemes.IndexOf(i)); SaveTheme(); return Task.FromResult(0); });
            WireList("WallList", i => Change("el fondo", () =>
            {
                look.ApplyWallpaper(i.File ?? look.SaveArt(Art.Scenes.First(s => s.Name == i.Name)));
                Mark(walls, i);
            }));
            WireList("CursorList", i => Change("el cursor", () => { look.ApplyCursors(i); Mark(cursors, i); }));
            if (!Sys.IsAdmin) { Get<CheckBox>("ScopePc").IsEnabled = false; Get<CheckBox>("ScopePc").IsChecked = false; }
            WireList("IconList", i => Change("los iconos", () => { UseIcons(i); Mark(icons, i); }));

            Btn("WallPick").Click += async delegate
            {
                string f = PickFile("Elige una imagen", "Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff");
                if (f != null) await Change("el fondo", () => { look.ApplyWallpaper(f); Mark(walls, null); });
            };
            Btn("CursorPick").Click += async delegate
            {
                string f = PickFile("Abre cualquier archivo del pack de cursores", "Pack de cursores|*.inf;*.cur;*.ani");
                if (f != null) await Change("el cursor", () =>
                {
                    var i = look.ImportCursors(Path.GetDirectoryName(f)); look.ApplyCursors(i);
                    cursors = cursors.Concat(new[] { i }).ToList(); Get<ItemsControl>("CursorList").ItemsSource = cursors; Mark(cursors, i);
                });
            };
            Btn("IconPick").Click += async delegate
            {
                string f = PickFile("Abre cualquier archivo del pack de iconos", "Iconos|*.ico");
                if (f != null) await Change("los iconos", () =>
                {
                    var i = look.ImportIcons(Path.GetDirectoryName(f)); UseIcons(i);
                    icons = icons.Concat(new[] { i }).ToList(); Get<ItemsControl>("IconList").ItemsSource = icons; Mark(icons, i);
                });
            };
            foreach (var p in new[] { "Fill:4", "Fit:3", "Center:0", "Span:5" })
            {
                var q = p.Split(':'); int pos = int.Parse(q[1]);
                Btn("Pos" + q[0]).Click += async delegate { await Change("el ajuste", () => look.ApplyPosition(pos)); };
            }
            Btn("WallRestore").Click += async delegate { await Change("el fondo", () => { look.RestoreWallpaper(); Mark(walls, null); }); };
            Btn("CursorRestore").Click += async delegate { await Change("el cursor", () => { look.RestoreCursors(); Mark(cursors, null); }); };
            Btn("IconRestore").Click += async delegate { await Change("los iconos", () => { Text("IconNote").Text = ""; Mark(icons, null); look.RestoreIcons(); }); };
            Btn("ColorRestore").Click += async delegate { await Change("los colores", () => look.RestoreColors()); };
            Get<CheckBox>("DarkSwitch").Click += async delegate { bool on = Get<CheckBox>("DarkSwitch").IsChecked == true; await Change("el modo oscuro", () => look.SetDark(on)); };
            Get<CheckBox>("GlassSwitch").Click += async delegate { bool on = Get<CheckBox>("GlassSwitch").IsChecked == true; await Change("la transparencia", () => look.SetTransparency(on)); };
            Btn("MoreColors").Click += delegate { Process.Start(new ProcessStartInfo("ms-settings:colors") { UseShellExecute = true }); };
        }

        // Abierta dentro de otra aplicación, los cambios podrían no llegar a Windows.
        public async Task CheckLaunch()
        {
            if (Sys.IsAdmin || !Launch.InsideStoreApp()) return;
            if (!await Ask("Ábrela desde Windows", "Brisa se abrió desde otra aplicación y Windows puede aislar los cambios que hagas. Ábrela de nuevo para que se apliquen de verdad.", "Abrir de nuevo", true)) return;
            Process.Start(Sys.Windows + @"\explorer.exe", "\"" + Assembly.GetExecutingAssembly().Location + "\"").Dispose();
            Window.Close();
        }

        // ---------- Teclado ----------
        async void FindKeyboard()
        {
            string name = null;
            try { name = await Task.Run(() => AulaKeyboard.Find()); } catch (Exception) { }
            Text("KeysName").Text = name == null ? "No encuentro tu teclado" : "AULA " + name;
            Text("KeysStatus").Text = name == null ? "Conéctalo con el cable USB y vuelve a buscar." : "Conectado por USB";
        }

        async Task OpenHub()
        {
            string error = null;
            try { AulaKeyboard.OpenHub(Path.Combine(Sys.Local, @"Brisa\aula-hub")).Dispose(); }
            catch (Exception ex) { error = ex.Message; }
            if (error != null) await Ask("No se pudo abrir AULA HUB", error, "Entendido", false);
        }

        static void Bind(ItemsControl list, System.Collections.IEnumerable items, Window w)
        {
            var view = new ListCollectionView(((System.Collections.IEnumerable)items).Cast<object>().ToList());
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            if (list.GroupStyle.Count == 0) list.GroupStyle.Add((GroupStyle)w.Resources["Group"]);
            list.ItemsSource = view;
        }

        public async Task Load()
        {
            cleaning = await Task.Run(() => CleanCatalog.Build());
            Bind(Get<ItemsControl>("CleanList"), cleaning, Window);
            UpdateCleaning();
            tweaks = await Task.Run(() => PrivacyCatalog.Build());
            Bind(Get<ItemsControl>("PrivacyList"), tweaks, Window);
            UpdatePrivacy();
            await LoadApps();
            if (File.Exists(AutoFile)) await CheckUpdates();
        }

        // ---------- Avisos ----------
        public Task<bool> Ask(string title, string text, string ok, bool cancel)
        {
            Text("DialogTitle").Text = title; Text("DialogText").Text = text;
            Btn("DialogOk").Content = ok;
            Btn("DialogCancel").Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Overlay").Visibility = Visibility.Visible;
            // El foco va a la opción que no cambia nada.
            Btn(cancel ? "DialogCancel" : "DialogOk").Focus();
            if (dialog != null) dialog.TrySetResult(false);
            dialog = new TaskCompletionSource<bool>();
            return dialog.Task;
        }
        void CloseDialog(bool result)
        {
            Get<Grid>("Overlay").Visibility = Visibility.Collapsed;
            var d = dialog; dialog = null;
            if (d != null) d.TrySetResult(result);
        }

        void SetBusy(bool on)
        {
            busy = on;
            foreach (var n in new[] { "HomeAction", "ScanButton", "CleanButton", "ProtectAll", "AppsRefresh", "UpdateAll", "ElevateButton" }) Btn(n).IsEnabled = !on;
            foreach (var n in new[] { "CleanList", "PrivacyList", "AppsList" }) Get<ItemsControl>(n).IsEnabled = !on;
            if (!on) { UpdateCleaning(); UpdatePrivacy(); }
        }

        void Elevate()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) { UseShellExecute = true, Verb = "runas" });
                Window.Close();
            }
            catch (Win32Exception) { }   // se canceló el permiso
        }

        async Task CheckRelease()
        {
            Btn("VersionButton").IsEnabled = false;
            Version latest = null; string error = null;
            try { latest = await Task.Run(() => Release.Latest()); } catch (Exception ex) { error = ex.Message; }
            Btn("VersionButton").IsEnabled = true;
            if (busy) return;
            if (error != null) await Ask("No se pudo buscar", error, "Entendido", false);
            else if (latest == null || latest <= Release.Current)
                await Ask("Tienes la última versión", "Brisa " + Release.Current + (latest == null ? ". Todavía no hay versiones publicadas." : " está al día."), "Listo", false);
            else if (await Ask("Hay una versión nueva: " + latest, "Tienes la " + Release.Current + ". Se abrirá la página de descarga. Cierra Brisa y sustituye el archivo; tus ajustes y copias se conservan.", "Ver descarga", true))
                Process.Start(new ProcessStartInfo(Release.Page) { UseShellExecute = true });
        }

        // ---------- Limpieza ----------
        void ShowDisk()
        {
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Sys.Windows));
                ring.Animate(1 - (double)d.AvailableFreeSpace / d.TotalSize);
                Text("RingValue").Text = Fmt.Size(d.AvailableFreeSpace);
                Text("RingLabel").Text = "libres de " + Fmt.Size(d.TotalSize);
            }
            catch (IOException) { }
        }

        public async Task Scan()
        {
            if (busy) return;
            SetBusy(true);
            string failed = null;
            try
            {
                Text("RingLabel").Text = "encontrados";
                long total = 0; int i = 0;
                ring.Animate(0);
                foreach (var c in cleaning)
                {
                    Text("RingValue").Text = Fmt.Size(total);
                    Text("HomeStatus").Text = Text("CleanStatus").Text = "Analizando " + c.Title + "…";
                    var cat = c;
                    await Task.Run(() => cat.Scan());
                    c.Raise("");
                    total += c.Size;
                    ring.Animate((double)++i / cleaning.Count);
                }
                scanned = true;
            }
            catch (Exception ex) { failed = ex.Message; }
            SetBusy(false);
            if (failed != null) await Ask("No se pudo completar el análisis", failed, "Entendido", false);
        }

        List<CleanCategory> Chosen() { return cleaning.Where(c => c.Selected && c.Scanned && c.Files > 0 && !c.Blocked).ToList(); }

        void UpdateCleaning()
        {
            if (!scanned || busy) { Btn("CleanButton").IsEnabled = false; return; }
            var chosen = Chosen();
            long sel = chosen.Sum(c => c.Size), all = cleaning.Sum(c => c.Size);
            Btn("CleanButton").IsEnabled = chosen.Count > 0;
            Btn("CleanButton").Content = chosen.Count > 0 ? "Limpiar " + Fmt.Size(sel) : "Limpiar";
            Text("CleanStatus").Text = Fmt.Size(all) + " encontrados, " + Fmt.Size(sel) + " seleccionados";
            Text("TileCleanText").Text = Fmt.Size(all) + " encontrados";
            Text("RingValue").Text = Fmt.Size(all);
            Text("RingLabel").Text = "se pueden liberar";
            Text("HomeStatus").Text = "Revisa la lista antes de borrar.";
            Btn("HomeAction").Content = "Revisar y limpiar";
        }

        async Task Clean()
        {
            var chosen = Chosen();
            if (busy || chosen.Count == 0) return;
            string list = string.Join("\n", chosen.Select(c => "•  " + c.Title + "  (" + Fmt.Size(c.Size) + ")"));
            if (!await Ask("¿Borrar " + Fmt.Size(chosen.Sum(c => c.Size)) + "?", list + "\n\nSe borra de forma permanente, sin pasar por la papelera.", "Borrar", true)) return;

            SetBusy(true);
            long freed = 0; int skipped = 0; var notes = new List<string>();
            foreach (var c in chosen)
            {
                Text("CleanStatus").Text = "Limpiando " + c.Title + "…";
                var cat = c;
                try
                {
                    var r = await Task.Run(() => { var x = cat.Clean(); cat.Scan(); return x; });
                    freed += r.Freed; skipped += r.Skipped;
                    if (r.Note != null) notes.Add(r.Note + ".");
                }
                catch (Exception ex) { notes.Add(c.Title + ": " + ex.Message); }
                c.Raise("");
            }
            SetBusy(false);
            if (skipped > 0) notes.Add(Fmt.Count(skipped, "archivo estaba", "archivos estaban") + " en uso o protegidos y se dejaron intactos.");
            var disk = new DriveInfo(Path.GetPathRoot(Sys.Windows));
            notes.Add("Ahora tienes " + Fmt.Size(disk.AvailableFreeSpace) + " libres.");
            await Ask("Liberaste " + Fmt.Size(freed), string.Join("\n", notes), "Listo", false);
        }

        // ---------- Privacidad ----------
        void UpdatePrivacy()
        {
            int on = tweaks.Count(t => t.Active);
            string s = on + " de " + tweaks.Count + " protecciones activas";
            Text("PrivacyStatus").Text = s + ".";
            Text("TilePrivacyText").Text = s;
            var pending = tweaks.Where(t => t.Allowed && !t.Active).ToList();
            Btn("ProtectAll").IsEnabled = pending.Count > 0 && !busy;
        }

        async Task Toggle(Tweak t)
        {
            if (busy) return;
            SetBusy(true);
            string error = null;
            bool undo = t.Active;
            try { await Task.Run(() => { if (undo) t.Undo(store); else t.Apply(store); }); }
            catch (Exception ex) { error = ex.Message; }
            t.Raise("");
            SetBusy(false); UpdatePrivacy();
            if (error != null) await Ask("No se pudo cambiar «" + t.Title + "»", error, "Entendido", false);
        }

        async Task ProtectAll()
        {
            var pending = tweaks.Where(t => t.Allowed && !t.Active).ToList();
            if (busy || pending.Count == 0) return;
            string text = string.Join("\n", pending.Select(t => "•  " + t.Title)) +
                "\n\nEl dictado por voz deja de funcionar si activas «Voz en línea». Puedes deshacer cada cambio con su interruptor.";
            if (!await Ask("¿Activar " + Fmt.Count(pending.Count, "protección", "protecciones") + "?", text, "Activar", true)) return;
            SetBusy(true);
            var errors = new List<string>();
            foreach (var p in pending)
            {
                var t = p;
                try { await Task.Run(() => t.Apply(store)); }
                catch (Exception ex) { errors.Add(t.Title + ": " + ex.Message); }
                t.Raise("");
            }
            SetBusy(false); UpdatePrivacy();
            if (errors.Count > 0) await Ask("Algunas protecciones no se activaron", string.Join("\n", errors), "Entendido", false);
            else await Ask("Protecciones activadas", "Algunos cambios se notan al reiniciar Windows.", "Listo", false);
        }

        // ---------- Programas ----------
        async Task LoadApps()
        {
            Btn("AppsRefresh").IsEnabled = false;
            Text("AppsStatus").Text = "Leyendo programas instalados…";
            desktop = await Task.Run(() => ProgramCatalog.Desktop());
            FilterApps();
            storeError = null;
            try { storeApps = await Task.Run(() => ProgramCatalog.Store()); }
            catch (Exception ex) { storeApps = new List<InstalledProgram>(); storeError = ex.Message; }
            Btn("AppsRefresh").IsEnabled = !busy;
            FilterApps();
        }

        void FilterApps()
        {
            bool isStore = Get<RadioButton>("SegStore").IsChecked == true, isUpdates = Get<RadioButton>("SegUpdates").IsChecked == true;
            string q = Get<TextBox>("Search").Text.Trim();
            Text("SearchHint").Visibility = Get<TextBox>("Search").Text == "" ? Visibility.Visible : Visibility.Collapsed;
            // Windows no publica el tamaño de las aplicaciones de la Store.
            Get<Border>("SortBox").Visibility = isStore || isUpdates ? Visibility.Collapsed : Visibility.Visible;
            Get<CheckBox>("AutoCheck").Visibility = isUpdates ? Visibility.Visible : Visibility.Collapsed;
            Btn("UpdateAll").Visibility = isUpdates && updates != null && updates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (desktop != null)
                Text("TileAppsText").Text = storeApps == null ? desktop.Count + " de escritorio"
                    : updates != null && updates.Count > 0 ? Fmt.Count(updates.Count, "actualización disponible", "actualizaciones disponibles")
                    : desktop.Count + " de escritorio, " + storeApps.Count + " de la Store";
            var source = isUpdates ? updates : isStore ? storeApps : desktop;
            if (source == null)
            {
                Get<ListBox>("AppsList").ItemsSource = null;
                Text("AppsStatus").Text = !isUpdates ? "Leyendo programas instalados…" : updatesError ?? "Buscando versiones nuevas con winget. Esto usa internet.";
                return;
            }
            var items = source.Where(p => q == "" || Has(p.Name, q) || Has(p.Publisher, q));
            items = !isStore && !isUpdates && Get<RadioButton>("SortSize").IsChecked == true
                ? items.OrderByDescending(p => p.Size) : items.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
            var list = items.ToList();
            Get<ListBox>("AppsList").ItemsSource = list;
            Text("AppsStatus").Text = isStore && storeError != null ? storeError
                : list.Count == 0 && q != "" ? "Ningún programa coincide con «" + q + "»."
                : isUpdates ? (updates.Count == 0 ? "Todo lo que winget reconoce está al día." : Fmt.Count(list.Count, "programa tiene", "programas tienen") + " una versión nueva.")
                : Fmt.Count(list.Count, "programa", "programas") + (isStore ? ". Se quitan solo para tu cuenta." : ". Se abrirá el desinstalador de cada uno.");
        }
        static bool Has(string s, string q)
        {
            return System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(s, q,
                System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
        }

        // ---------- Actualizaciones ----------
        string AutoFile { get { return Path.Combine(home, "buscar-al-abrir.txt"); } }

        public async Task CheckUpdates()
        {
            if (checkingUpdates) return;
            checkingUpdates = true;
            updates = null; updatesError = null; FilterApps();
            try
            {
                var found = await Task.Run(() => Winget.Check());
                foreach (var u in found)
                {
                    var same = (desktop ?? new List<InstalledProgram>()).Concat(storeApps ?? new List<InstalledProgram>()).FirstOrDefault(d => d.Name == u.Name);
                    if (same != null) u.Icon = same.Icon;
                }
                updates = found;
            }
            catch (Exception ex) { updatesError = "No se pudo buscar. " + ex.Message; }
            checkingUpdates = false;
            FilterApps();
        }

        async Task Update(List<InstalledProgram> list)
        {
            if (busy || checkingUpdates || list.Count == 0) return;
            string text = (list.Count == 1 ? list[0].Subtitle : string.Join("\n", list.Select(p => "•  " + p.Name + "   " + p.Subtitle))) +
                "\n\nCierra antes estos programas. Se instalan sin preguntar, winget acepta sus licencias en tu nombre y Windows puede pedirte permiso.";
            if (!await Ask(list.Count == 1 ? "¿Actualizar " + list[0].Name + "?" : "¿Actualizar " + list.Count + " programas?", text, "Actualizar", true)) return;
            SetBusy(true);
            int done = 0; bool reboot = false; var failed = new List<string>();
            var stop = Ask("Actualizando", "", list.Count == 1 ? "Seguir en segundo plano" : "Detener después de este", false);
            for (int i = 0; i < list.Count && (i == 0 || !stop.IsCompleted); i++)
            {
                var p = list[i];
                Text("DialogTitle").Text = list.Count == 1 ? "Actualizando" : "Actualizando " + (i + 1) + " de " + list.Count;
                Text("DialogText").Text = p.Name + "   " + p.Subtitle + "\n\nPuede tardar unos minutos.";
                Text("AppsStatus").Text = "Actualizando " + p.Name + "…";
                string error = null; bool again = false;
                try { error = await Task.Run(() => Winget.Update(p, out again)); } catch (Exception ex) { error = ex.Message; }
                reboot |= again;
                if (error == null) done++; else failed.Add("•  " + p.Name + ": " + error);
            }
            if (!stop.IsCompleted) CloseDialog(true);
            SetBusy(false);
            await LoadApps();
            await CheckUpdates();
            await Ask(done == 0 ? "No se actualizó ningún programa" : Fmt.Count(done, "programa actualizado", "programas actualizados"),
                (failed.Count > 0 ? "No se pudo con:\n" + string.Join("\n", failed) : done < list.Count ? "Se detuvo antes de terminar la lista." : "Todo salió bien.") +
                (reboot ? "\n\nReinicia el equipo para terminar." : ""), "Listo", false);
        }

        async Task Uninstall(InstalledProgram p)
        {
            if (busy) return;
            bool orphan = !ProgramCatalog.HasUninstaller(p);
            string text = p.IsStore ? "Se quitará de tu cuenta junto con sus datos. Puedes volver a instalarla desde Microsoft Store."
                : orphan ? "Su desinstalador ya no existe, así que Windows no puede quitarlo. Brisa puede buscar los archivos que quedaron."
                : "Se abrirá su desinstalador. Cuando termine, Brisa buscará lo que haya dejado.";
            if (!await Ask(orphan ? "Falta el desinstalador de " + p.Name : "¿Desinstalar " + p.Name + "?", text, orphan ? "Buscar restos" : "Desinstalar", true)) return;
            SetBusy(true);
            Text("AppsStatus").Text = "Desinstalando " + p.Name + "…";
            string error = null; bool removed = orphan;
            try
            {
                if (p.IsStore) { await Task.Run(() => ProgramCatalog.RemoveStoreApp(p)); removed = true; }
                else if (!orphan) removed = await WaitForUninstaller(p);
            }
            catch (Win32Exception ex) { if (ex.NativeErrorCode != 1223) error = ex.Message; }  // 1223: se canceló el permiso
            catch (Exception ex) { error = ex.Message; }
            List<LeftoverNode> found = null;
            if (removed)
            {
                Text("AppsStatus").Text = "Buscando restos de " + p.Name + "…";
                try { found = await Task.Run(() => LeftoverScanner.ForThisPc(p).Scan(p)); }
                catch (Exception ex) { error = "No se pudieron buscar los restos. " + ex.Message; }
            }
            SetBusy(false);
            await LoadApps();
            if (error != null) await Ask("Algo no salió bien", error, "Entendido", false);
            else if (found != null && found.Count > 0) ShowLeftovers(p.Name, found);
            else if (found != null) await Ask(orphan ? "No encontré restos" : p.Name + " se desinstaló", "No encontré archivos ni carpetas suyos.", "Listo", false);
        }

        // Muchos desinstaladores se copian a otra carpeta y se cierran enseguida, así que mirar solo
        // su proceso engaña. El programa se da por quitado cuando desaparece de la lista de Windows.
        async Task<bool> WaitForUninstaller(InstalledProgram p)
        {
            var proc = await Task.Run(() => ProgramCatalog.StartUninstaller(p));
            var stop = Ask("Desinstalando " + p.Name, "Sigue los pasos de su desinstalador. Brisa continuará sola cuando termine.", "Dejar de esperar", false);
            var closed = new Stopwatch();
            try
            {
                while (!stop.IsCompleted)
                {
                    if (!await Task.Run(() => ProgramCatalog.StillInstalled(p)))
                    {
                        await Task.Delay(2500);   // suele borrar los últimos archivos después
                        CloseDialog(true);
                        return true;
                    }
                    bool exited = true;
                    try { exited = proc == null || proc.HasExited; } catch (Win32Exception) { }
                    if (exited && !closed.IsRunning) closed.Start();
                    if (closed.ElapsedMilliseconds > 8000)
                        Text("DialogText").Text = "El programa sigue instalado. Si su desinstalador aún está abierto, termínalo. Si lo cancelaste, pulsa «Dejar de esperar».";
                    await Task.WhenAny(stop, Task.Delay(1000));
                }
                return !ProgramCatalog.StillInstalled(p);
            }
            finally { if (proc != null) proc.Dispose(); }
        }

        // ---------- Restos ----------
        List<LeftoverNode> leftovers = new List<LeftoverNode>();

        public void ShowLeftovers(string program, List<LeftoverNode> nodes)
        {
            leftovers = nodes;
            foreach (var n in nodes) n.Changed = UpdateLeftovers;
            Text("LeftTitle").Text = "Restos de " + program;
            Get<TreeView>("LeftTree").ItemsSource = nodes;
            Go("Apps"); Show("Left");
            UpdateLeftovers();
        }

        void UpdateLeftovers()
        {
            var chosen = leftovers.SelectMany(n => n.Chosen()).ToList();
            Text("LeftStatus").Text = Fmt.Size(leftovers.Sum(n => n.Size)) + " encontrados, " + Fmt.Size(chosen.Sum(n => n.Size)) + " marcados";
            Btn("LeftDelete").IsEnabled = chosen.Count > 0 && !busy;
        }

        async Task DeleteLeftovers()
        {
            var paths = leftovers.SelectMany(n => n.Chosen()).Select(n => n.Path).ToList();
            if (busy || paths.Count == 0) return;
            SetBusy(true);
            Get<TreeView>("LeftTree").IsEnabled = Btn("LeftDelete").IsEnabled = Btn("LeftSkip").IsEnabled = false;
            Text("LeftStatus").Text = "Enviando a la papelera…";
            string note = "";
            var left = new List<string>();
            try
            {
                left = await Task.Run(() =>
                {
                    var admin = paths.Where(Recycler.NeedsAdmin).ToList();
                    admin.AddRange(Recycler.Recycle(paths.Except(admin)));
                    if (admin.Count > 0 && !Sys.IsAdmin) Recycler.RecycleElevated(admin);
                    return paths.Where(Recycler.Exists).ToList();
                });
            }
            catch (Win32Exception ex)
            {
                left = paths.Where(Recycler.Exists).ToList();
                note = ex.NativeErrorCode == 1223 ? "No diste permiso de administrador.\n\n" : ex.Message + "\n\n";
            }
            catch (Exception ex) { left = paths.Where(Recycler.Exists).ToList(); note = ex.Message + "\n\n"; }
            SetBusy(false);
            Get<TreeView>("LeftTree").IsEnabled = Btn("LeftSkip").IsEnabled = true;
            UpdateLeftovers();
            if (left.Count == 0)
            {
                Show("Apps");
                await Ask("Restos eliminados", "Están en la papelera de reciclaje. El espacio se libera al vaciarla.", "Listo", false);
            }
            else await Ask("Quedaron " + Fmt.Count(left.Count, "elemento", "elementos") + " sin quitar",
                note + "Puede que otro programa los esté usando. Reinicia el equipo o cierra ese programa e inténtalo de nuevo.\n\n" + string.Join("\n", left.Take(8)) + (left.Count > 8 ? "\n…" : ""), "Entendido", false);
        }

        void Reveal(LeftoverNode n)
        {
            if (Recycler.Exists(n.Path)) Process.Start(Sys.Windows + @"\explorer.exe", "/select,\"" + n.Path + "\"").Dispose();
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "--papelera") return Recycler.Helper(args[1], args[2]);
            var app = new Application();
            var ui = new Ui(Path.Combine(Sys.Local, @"Brisa\valores-originales.txt"));
            ui.Window.Loaded += async delegate { await ui.Load(); await ui.CheckLaunch(); };
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show(e.Exception.Message, "Brisa", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Handled = true;
            };
            return app.Run(ui.Window);
        }
    }
}
