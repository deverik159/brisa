// Pruebas con carpetas y claves falsas. No limpian ni cambian nada del equipo real.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Brisa
{
    public static class Tests
    {
        static int failed;
        static void Check(bool ok, string name) { Console.WriteLine((ok ? "OK    " : "FALLA ") + name); if (!ok) failed++; }
        static string box, shots;

        static string Make(string rel, int bytes, bool old)
        {
            string p = Path.Combine(box, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllBytes(p, new byte[bytes]);
            if (old) Age(p);
            return p;
        }
        static void Age(string p)
        {
            var t = DateTime.Now.AddDays(-5);
            if (Directory.Exists(p)) { Directory.SetCreationTime(p, t); Directory.SetLastWriteTime(p, t); }
            else { File.SetCreationTime(p, t); File.SetLastWriteTime(p, t); }
        }

        [STAThread]
        public static int Main(string[] a)
        {
            if (a[0] == "hub") return Hub(a[1]);
            if (a[0] == "auditoria") return Audit();
            if (a[0] == "muneco") return Dummy(a[1]);
            if (a[0] == "hoja") return Sheet(a[1], a[2]);
            shots = a[0];
            box = Path.Combine(Path.GetTempPath(), "BrisaTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(box);
            if (a.Length > 1 && a[1] == "look")
            {
                try { if (a.Length > 2 && a[2] == "tienda") { Shop(); Run(DriveStore); } else if (a.Length > 2 && a[2] == "lanzador") { Restarting(); Launching(); Run(DriveLauncher); } else if (a.Length > 2) { Updates(); Run(DriveUpdates); } else { Look(); Run(DriveLook); } }
                finally { Directory.Delete(box, true); Registry.CurrentUser.DeleteSubKeyTree(@"Software\BrisaTestLook", false); }
                Console.WriteLine(failed == 0 ? "TODO OK" : failed + " FALLAS"); return failed;
            }
            bool left = a.Length > 1 && a[1] == "restos";
            try { if (left) { Leftovers(); Run(DriveLeftovers); } else { Cleaner(); Registry_(); Commands(); ReadOnlyReal(); Run(Drive); } }
            finally
            {
                string j = Path.Combine(box, @"cache\enlace"); if (Directory.Exists(j)) Directory.Delete(j);
                Directory.Delete(box, true);
                if (left) CleanUpLeftovers(); else Registry.CurrentUser.DeleteSubKeyTree(@"Software\BrisaTest", false);
            }
            Console.WriteLine(failed == 0 ? "TODO OK" : failed + " FALLAS");
            return failed;
        }

        // Abre AULA HUB con un perfil de prueba, espera a que cargue y cierra solo esa ventana.
        static int Hub(string profile)
        {
            using (var p = AulaKeyboard.OpenHub(profile))
            {
                string title = "";
                for (int i = 0; i < 50 && title.IndexOf("AULA") < 0; i++) { System.Threading.Thread.Sleep(500); p.Refresh(); if (p.HasExited) break; title = p.MainWindowTitle; }
                Check(title.IndexOf("AULA") >= 0, "ventana de AULA HUB cargada: '" + title + "'");
                System.Threading.Thread.Sleep(3000);
                if (!p.HasExited) { p.CloseMainWindow(); if (!p.WaitForExit(8000)) p.Kill(); }
            }
            return failed;
        }

        static void Cleaner()
        {
            string user = Sys.Dir(Environment.SpecialFolder.UserProfile);
            foreach (var bad in new[] { "", @"C:\", @"C:\Users", user, Sys.Local, Sys.Roaming, Sys.Windows, Sys.System32, Sys.ProgramData,
                Sys.Dir(Environment.SpecialFolder.MyDocuments), Sys.Dir(Environment.SpecialFolder.MyDocuments) + @"\x", @"Temp\x", Sys.Local + @"\Temp\.." })
                Check(!FileSweeper.IsSafeRoot(bad), "raíz rechazada: '" + bad + "'");
            foreach (var c in CleanCatalog.Build()) foreach (var t in c.Targets)
                if (!FileSweeper.IsSafeRoot(t.Root)) Check(false, "raíz del catálogo rechazada: " + t.Root);

            string outside = Make(@"fuera\importante.txt", 10, true);
            Make(@"cache\a.bin", 1000, true); Make(@"cache\sub\b.bin", 500, true);
            string ro = Make(@"cache\ro.bin", 7, true); File.SetAttributes(ro, FileAttributes.ReadOnly);
            string locked = Make(@"cache\uso.bin", 20, true);
            string o; Sys.Run(Sys.System32 + @"\cmd.exe", "/c mklink /J \"" + box + "\\cache\\enlace\" \"" + box + "\\fuera\"", out o);
            Check(Directory.Exists(box + @"\cache\enlace"), "enlace de prueba creado");
            var target = new CleanTarget { Root = box + @"\cache" };
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var scan = FileSweeper.Sweep(target, false);
                Check(scan.Freed == 1527 && scan.Deleted == 4, "el análisis suma bien y no sigue enlaces: " + scan.Freed);
                Check(File.Exists(box + @"\cache\a.bin"), "el análisis no borra");
                var r = FileSweeper.Sweep(target, true);
                Check(r.Freed == 1507 && r.Skipped == 1, "borra lo libre y salta lo que está en uso: " + r.Freed + "/" + r.Skipped);
            }
            Check(File.Exists(outside), "lo que está detrás del enlace sigue intacto");
            Check(File.Exists(locked) && !Directory.Exists(box + @"\cache\sub") && Directory.Exists(box + @"\cache"), "quita carpetas vacías y conserva la raíz");

            // Temporales: todo o nada por carpeta.
            string temp = box + @"\temp";
            Make(@"temp\vieja\x.tmp", 100, true); Make(@"temp\reciente\viejo.tmp", 100, true); Make(@"temp\reciente\nuevo.tmp", 100, false);
            Make(@"temp\abierta\datos.tmp", 100, true); string dll = Make(@"temp\abierta\lib.dll", 100, true);
            foreach (var d in Directory.GetDirectories(temp)) Age(d);
            var tt = new CleanTarget { Root = temp, MinAge = TimeSpan.FromDays(1), WholeEntries = true };
            using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) FileSweeper.Sweep(tt, true);
            Check(!Directory.Exists(temp + @"\vieja"), "temporal viejo borrado");
            Check(File.Exists(temp + @"\reciente\viejo.tmp"), "carpeta con algo reciente queda entera");
            Check(File.Exists(temp + @"\abierta\datos.tmp"), "carpeta de un programa abierto queda entera");
        }

        // ---------- Personalizar: escritorio falso y rama falsa del registro ----------
        class FakeDesktop : IDesktop
        {
            public string Wall = "4\nM1|C:\\a.jpg\nM2|C:\\b.jpg"; public int Cursors, Icons, Themes, Restarts; public string RestartError;
            public void RestartExplorer() { System.Threading.Thread.Sleep(300); Restarts++; if (RestartError != null) throw new InvalidOperationException(RestartError); }
            public string CaptureWallpaper() { return Wall; }
            public void SetWallpaper(string p) { if (!File.Exists(p)) throw new FileNotFoundException(p); Wall = "4\nM1|" + p; }
            public void SetPosition(int p) { Wall = p + Wall.Substring(1); }
            public void RestoreWallpaper(string s) { Wall = s; }
            public void ReloadCursors() { Cursors++; } public void RefreshIcons() { Icons++; } public void ThemeChanged() { Themes++; }
        }
        const string LookRoot = @"Software\BrisaTestLook\";
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr LoadCursorFromFile(string f);
        static string Dump()
        {
            var sb = new System.Text.StringBuilder(); Action<RegistryKey, string> walk = null;
            walk = (k, p) =>
            {
                foreach (var n in k.GetValueNames().OrderBy(x => x)) sb.AppendLine(p + "|" + n + "|" + k.GetValueKind(n) + "|" + k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                foreach (var n in k.GetSubKeyNames()) using (var c = k.OpenSubKey(n)) walk(c, p + "\\" + n);
            };
            using (var k = Registry.CurrentUser.CreateSubKey(LookRoot)) walk(k, "");
            return sb.ToString();
        }
        static void Look()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(LookRoot + @"Control Panel\Cursors"))
            { k.SetValue("", "Mi esquema"); k.SetValue("Arrow", @"%SystemRoot%\cursors\mio.cur", RegistryValueKind.ExpandString); k.SetValue("IBeam", ""); k.SetValue("Scheme Source", 2); k.SetValue("CursorBaseSize", 32); }
            using (var k = Registry.CurrentUser.CreateSubKey(LookRoot + @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) k.SetValue("AppsUseLightTheme", 1);
            string before = Dump(); var d = new FakeDesktop(); string file = box + @"\casa\orig.txt", wall = d.Wall;
            var p = new Personalizer(box + @"\casa", new BackupStore(file), d, LookRoot);

            var c = p.DrawnCursors("Menta", Colors.Green, Colors.White); var ic = p.DrawnIcons("Menta", Colors.Green, Colors.Black);
            Check(Art.Cursors.All(s => LoadCursorFromFile(c.Values[s.Role]) != IntPtr.Zero), "Windows abre todos los cursores dibujados");
            Check(c.Values.Values.Where(v => v != "").All(File.Exists) && c.Previews.Count == 3, "pack de cursores completo");
            Check(ic.Values.Values.All(f => { using (var x = new System.Drawing.Icon(f, 48, 48)) return x.Width == 48; }), "Windows abre todos los iconos dibujados");
            Check(Personalizer.WindowsCursors().Count == 6 && Personalizer.WindowsCursors().All(x => x.Previews.Count > 0), "packs de Windows con vista previa");

            p.ApplyCursors(c); p.ApplyCursors(Personalizer.WindowsCursors()[2]); p.ApplyIcons(ic, false, false, false); p.SetDark(true); p.SetTransparency(false);
            p.ApplyWallpaper(p.SaveArt(Art.Scenes[0])); p.ApplyPosition(3);
            Check(Dump() != before && d.Wall != wall && d.Cursors == 2 && d.Icons == 1 && d.Themes == 2, "los cambios se aplican");
            p = new Personalizer(box + @"\casa", new BackupStore(file), d, LookRoot);   // como si se reabriera la app
            foreach (var x in new[] { "fondo", "cursor", "iconos", "color" }) Check(p.Changed(x), "recuerda el original de: " + x);
            p.RestoreCursors(); p.RestoreIcons(); p.RestoreColors(); p.RestoreWallpaper();
            Check(Dump() == before && d.Wall == wall, "volver al original deja todo exactamente igual");

            FileIcons(p, d, ic, file, before);

            string pack = box + @"\Pack Neón"; Directory.CreateDirectory(pack); string src = c.Values["Arrow"];
            foreach (var f in new[] { "a1.cur", "Link.cur", "Busy.cur", "escribir.cur", "raro.cur" }) File.Copy(src, pack + "\\" + f);
            File.WriteAllText(pack + @"\install.inf", "[Strings]\r\nSCHEME_NAME = \"Neon\"\r\npointer = \"a1.cur\"\r\nhand = \"escribir.cur\"\r\nhelp = \"noexiste.cur\"\r\n");
            var im = p.ImportCursors(pack);
            Check(im.Values["Arrow"].EndsWith("Arrow.cur") && im.Values["NWPen"].Contains("Importado") && im.Values["Hand"].Contains("Importado") && im.Values["Wait"].Contains("Importado")
                && im.Values["Help"].EndsWith("aero_helpsel.cur"), "importa un pack de cursores y completa lo que falta");
            foreach (var t in new[] { "Normal Select:Arrow", "Diagonal Resize 1:SizeNWSE", "diagonal 2:SizeNESW", "Working in Background:AppStarting", "Text Select:IBeam", "Handwriting:NWPen", "Unavailable:No",
                "Vertical Resize:SizeNS", "Horizontal Resize:SizeWE", "Move:SizeAll", "Alternate Select:UpArrow", "Link Select:Hand", "Precision Select:Crosshair", "Help Select:Help", "Busy:Wait", "Person Select:Person", "Location Select:Pin" })
                Check(Personalizer.CursorRole(t.Split(':')[0]) == t.Split(':')[1], "reconoce «" + t + "»");
            bool threw = false; try { p.ImportCursors(Path.GetDirectoryName(ic.Values["Red"])); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "una carpeta sin cursores da un aviso claro");
            string ip = box + @"\iconos"; Directory.CreateDirectory(ip); foreach (var f in new[] { "Recycle Bin Full", "recycle-empty", "My Computer" }) File.Copy(ic.Values["Red"], ip + "\\" + f + ".ico");
            Check(p.ImportIcons(ip).Values.Keys.OrderBy(x => x).SequenceEqual(new[] { "Equipo", "Llena", "Vacia" }), "importa un pack de iconos");
            Check(new WindowsDesktop().CaptureWallpaper().Contains("|"), "lee tu fondo real sin cambiarlo");
            Console.WriteLine("      abierta dentro de otra app: " + Launch.InsideStoreApp());
        }

        static string Print(string root)
        {
            return string.Join("\n", new DirectoryInfo(root).GetFileSystemInfos("*", SearchOption.AllDirectories).OrderBy(f => f.FullName).Select(f =>
                f.FullName + "|" + f.Attributes + "|" + (f is FileInfo ? Convert.ToBase64String(File.ReadAllBytes(f.FullName)) : "")));
        }
        static Personalizer FakePlaces(Personalizer p, string at)
        {
            p.ShortcutDirs = new List<string> { at + @"\Escritorio" };
            p.Folders = new Dictionary<string, string> { { "Descargas", at + @"\Descargas" }, { "Musica", at + @"\Música" }, { "Videos", at + @"\no existe" } };
            return p;
        }
        static void MakePlaces(string at)
        {
            foreach (var n in new[] { "Escritorio", "Descargas", "Música" }) Directory.CreateDirectory(at + "\\" + n);
            string ini = at + @"\Descargas\desktop.ini";
            File.WriteAllText(ini, "\r\n[.ShellClassInfo]\r\nLocalizedResourceName=@shell32.dll,-21798\r\nIconResource=%SystemRoot%\\system32\\imageres.dll,-184\r\nIconFile=viejo\r\n[Otra]\r\nIconFile=queda\r\n", System.Text.Encoding.Unicode);
            File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System); new DirectoryInfo(at + @"\Descargas").Attributes |= FileAttributes.ReadOnly;
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            foreach (var n in new[] { "notepad", "cmd" }) { var k = sh.CreateShortcut(at + @"\Escritorio\" + n + ".lnk"); k.TargetPath = Sys.System32 + "\\" + n + ".exe"; k.Arguments = "/x 1"; k.Save(); }
            File.WriteAllText(at + @"\Escritorio\Juego.url", "[InternetShortcut]\r\nURL=steam://rungameid/1\r\nIconIndex=0\r\nIconFile=" + Sys.System32 + "\\mspaint.exe\r\n");
            File.WriteAllText(at + @"\Escritorio\nota.txt", "no tocar");
        }
        static void Unlock(string at) { foreach (var d in Directory.GetDirectories(at)) new DirectoryInfo(d).Attributes = FileAttributes.Directory; foreach (var f in Directory.GetFiles(at, "desktop.ini", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); }

        // Carpetas y accesos directos falsos: tu escritorio no se toca.
        static void FileIcons(Personalizer p, FakeDesktop d, LookItem ic, string file, string before)
        {
            string at = box + @"\sitio"; MakePlaces(at); FakePlaces(p, at);
            string was = Print(at); var ic2 = p.DrawnIcons("Coral", Colors.Orange, Colors.Red);
            p.ApplyIcons(ic, true, true, true); p.ApplyIcons(ic2, true, true, true);
            string ini = File.ReadAllText(at + @"\Descargas\desktop.ini");
            Check(ini.Contains(@"Pack Coral\Descargas.ico,0") && ini.Contains("LocalizedResourceName=@shell32.dll,-21798") && ini.Contains("[Otra]\r\nIconFile=queda") && !ini.Contains("viejo") && !ini.Contains("imageres"), "cambia el icono de la carpeta y conserva lo demás");
            Check((File.GetAttributes(at + @"\Descargas\desktop.ini") & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System) && File.ReadAllText(at + @"\Música\desktop.ini").Contains("Musica.ico"), "también en carpetas sin configuración previa");
            foreach (var f in new[] { "notepad.lnk", "cmd.lnk", "Juego.url" })
            {
                string icon = ShellFiles.GetIcon(at + @"\Escritorio\" + f);
                Check(icon.Contains("Accesos Coral") && File.Exists(icon), "acceso directo con icono nuevo: " + f);
                File.Copy(icon, Path.Combine(shots, "app-" + Path.GetFileNameWithoutExtension(f) + ".ico"), true);
            }
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); var lk = sh.CreateShortcut(at + @"\Escritorio\notepad.lnk");
            Check(((string)lk.TargetPath).ToLower().EndsWith("notepad.exe") && (string)lk.Arguments == "/x 1" && File.ReadAllText(at + @"\Escritorio\Juego.url").Contains("URL=steam://rungameid/1"), "los accesos directos siguen abriendo lo mismo");
            Check(Dump().Contains("Shell Icons|3|String|") && Dump().Contains(@"DriveIcons\C\DefaultIcon"), "carpetas y discos de todo el equipo (rama falsa)");
            p = FakePlaces(new Personalizer(box + @"\casa", new BackupStore(file), d, LookRoot), at);   // como si se reabriera la app
            Check(p.IconsChanged, "recuerda los iconos originales"); p.RestoreIcons();
            Check(Print(at) == was && Dump() == before && !p.IconsChanged, "volver al original deja archivos y carpetas idénticos");
            p.ApplyIcons(ic, true, true, false); File.WriteAllText(at + @"\Escritorio\Juego.url", "[InternetShortcut]\r\nURL=https://ejemplo.test\r\n"); p.RestoreIcons();
            Check(File.ReadAllText(at + @"\Escritorio\Juego.url").Contains("ejemplo.test"), "respeta un acceso directo que cambiaste después");
            Unlock(at);
            var all = Art.Icons.Keys.Select(k => Art.RenderIcon(Art.Icons[k], Art.C("#58A9F5"), Art.C("#1B57A8"), 96)).ToList();
            all.AddRange(new[] { "notepad", "cmd" }.Select(n => Art.RenderApp(ShellFiles.Image(Sys.System32 + "\\" + n + ".exe"), Art.C("#A58BFA"), Art.C("#5B3CC4"), 96)));
            foreach (var f in Personalizer_RealDesktop()) { var im = ShellFiles.Image(f); if (im != null) all.Add(Art.RenderApp(im, Art.C("#3CCB9A"), Art.C("#0B7F5C"), 96)); }
            var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(Brushes.DimGray, null, new Rect(0, 0, 840, 520)); for (int n = 0; n < all.Count; n++) dc.DrawImage(all[n], new Rect(8 + n % 8 * 104, 8 + n / 8 * 104, 96, 96)); }
            var sheet = new RenderTargetBitmap(840, 520, 96, 96, PixelFormats.Pbgra32); sheet.Render(v); Art.SavePng(sheet, Path.Combine(shots, "iconos.png"));
        }
        // Solo lee los iconos de tu escritorio para comprobar cómo quedarían.
        static IEnumerable<string> Personalizer_RealDesktop()
        {
            return new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }.SelectMany(f => Directory.GetFiles(Sys.Dir(f))).Where(ShellFiles.IsShortcut);
        }

        static async Task DriveLook()
        {
            string home = box + @"\casa2"; var d = new FakeDesktop();
            var ui = new Ui(home + @"\o.txt", d, LookRoot); var w = ui.Window;
            string at = box + @"\sitio2"; MakePlaces(at);
            FakePlaces((Personalizer)typeof(Ui).GetField("look", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui), at);
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false; w.Height = 1500;
            w.Show(); ui.SetTheme(true); ui.Go("Look"); await Task.Delay(2500);
            Func<string, int, Button> tile = (list, i) =>
            {
                var it = (ItemsControl)w.FindName(list); var cp = (ContentPresenter)it.ItemContainerGenerator.ContainerFromIndex(i); cp.ApplyTemplate();
                return (Button)cp.ContentTemplate.FindName("B", cp);
            };
            Action<string, int> press = (l, i) => tile(l, i).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            press("WallList", 1); press("CursorList", 1); press("IconList", 2); press("ThemeList", 1); await Task.Delay(400);
            Check(d.Wall.Contains("Océano.png") && d.Cursors == 1 && d.Icons == 1, "elegir en la interfaz aplica fondo, cursor e iconos");
            Check(((Button)w.FindName("CursorRestore")).Visibility == Visibility.Visible, "aparece «Volver al original»");
            Check(ShellFiles.GetIcon(at + @"\Escritorio\cmd.lnk").Contains("Accesos Violeta"), "la interfaz cambia los accesos directos");
            Click(ui, "ExplorerButton"); await Task.Delay(200); Shot(ui, "13-explorador"); Check(d.Restarts == 0, "no reinicia el Explorador antes de confirmar");
            Click(ui, "DialogCancel"); await Task.Delay(400); Check(d.Restarts == 0, "cancelar no reinicia el Explorador");
            Click(ui, "ExplorerButton"); Click(ui, "DialogOk"); await Task.Delay(100); Check(!((Button)w.FindName("ExplorerButton")).IsEnabled, "el botón se bloquea mientras reinicia");
            await Task.Delay(700); Check(d.Restarts == 1 && ((Button)w.FindName("ExplorerButton")).IsEnabled, "reinicia el Explorador una sola vez");
            d.RestartError = "ocupado"; Click(ui, "ExplorerButton"); Click(ui, "DialogOk"); await Task.Delay(800);
            Check(((TextBlock)w.FindName("DialogTitle")).Text == "No se pudo reiniciar" && ((TextBlock)w.FindName("DialogText")).Text == "ocupado", "explica si el Explorador no se cierra"); Click(ui, "DialogOk");
            Shot(ui, "10-look"); ui.SetTheme(false, 3); await Task.Delay(200); Shot(ui, "10-look-claro");
            foreach (var b in new[] { "WallRestore", "CursorRestore", "IconRestore" }) Click(ui, b); await Task.Delay(200);
            Check(!ShellFiles.GetIcon(at + @"\Escritorio\cmd.lnk").Contains("Accesos"), "la interfaz devuelve los accesos directos"); Unlock(at);
            Check(d.Wall.Contains("a.jpg") && ((Button)w.FindName("CursorRestore")).Visibility == Visibility.Collapsed, "volver al original desde la interfaz");
            Check(File.ReadAllText(home + @"\apariencia.txt") == "oscuro Océano", "recuerda el tema de Brisa");
            w.Width = 900; w.Height = 600; ui.SetTheme(true, 2); await Task.Delay(300); Shot(ui, "10-look-minimo");
            for (int i = 0; i < Art.Scenes.Length; i += 1) Art.SavePng(Art.Render(Art.Scenes[i], 640, 360), Path.Combine(shots, "fondo-" + i + ".png"));
            w.Close();
        }

        // ---------- Reinicio ordenado, con un programa de prueba en lugar del Explorador ----------
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int RegisterApplicationRestart(string args, int flags);
        static int Dummy(string log)
        {
            RegisterApplicationRestart("muneco \"" + log + "\"", 0);
            var app = new Application(); var w = new Window { Left = -6000, Top = 0, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            w.Loaded += delegate { File.AppendAllText(log, "abierto " + Process.GetCurrentProcess().Id + "\n"); };
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(40) }; t.Tick += delegate { app.Shutdown(); }; t.Start();
            app.Run(w); File.AppendAllText(log, "cerrado\n"); return 0;
        }
        static string[] Log(string f, int lines)
        {
            for (int i = 0; i < 60; i++) { try { if (File.Exists(f) && File.ReadAllLines(f).Length >= lines) break; } catch (IOException) { } System.Threading.Thread.Sleep(250); }
            return File.Exists(f) ? File.ReadAllLines(f) : new string[0];
        }
        static void Restarting()
        {
            string log = box + @"\muneco.txt"; int before = Process.GetProcessesByName("explorer").Length;
            var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "muneco \"" + log + "\"") { UseShellExecute = false, CreateNoWindow = true });
            Log(log, 1); bool gone = false;
            bool closed = ExplorerRestart.Restart(new[] { p }, () => gone = p.HasExited);
            var l = Log(log, 3); Console.WriteLine("      " + string.Join(", ", l));
            Check(closed && gone, "cierra el programa y espera a que termine");
            Check(l.Length == 3 && l[1] == "cerrado" && l[2].StartsWith("abierto ") && l[2] != l[0], "lo vuelve a abrir");
            int id; if (l.Length == 3 && int.TryParse(l[2].Substring(8), out id)) try { using (var q = Process.GetProcessById(id)) { q.CloseMainWindow(); if (!q.WaitForExit(4000)) q.Kill(); } } catch (ArgumentException) { }
            Check(Process.GetProcessesByName("explorer").Length == before, "no toca el Explorador real");
        }

        // ---------- Tienda ----------
        // Baja todos los packs del catálogo, comprueba sus huellas y dibuja las vistas previas (src/tienda.png).
        static int Sheet(string home, string png)
        {
            var packs = Store.Packs(home); var errors = new List<string>(); var sw = Stopwatch.StartNew();
            Parallel.ForEach(packs, new ParallelOptions { MaxDegreeOfParallelism = 5 }, p => { try { Store.InstallPack(home, p); } catch (Exception ex) { lock (errors) errors.Add(p.Id + ": " + ex.Message); } });
            var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (var d = v.RenderOpen())
                for (int i = 0; i < packs.Count; i++)
                {
                    if (!Directory.Exists(Store.PackDir(home, packs[i]))) continue;
                    var item = Personalizer.StorePack(packs[i].Name, Store.PackDir(home, packs[i]), packs[i].Kind == "cursor"); double y = i * Store.RowH;
                    Console.WriteLine(packs[i].Id + ": " + item.Values.Count(x => x.Value.StartsWith(home, StringComparison.OrdinalIgnoreCase)) + " archivos, " + item.Previews.Count + " vistas");
                    for (int k = 0; k < item.Previews.Count; k++)
                    {
                        var r = new Rect(k * 72, y, 60, 60); var s = (BitmapSource)item.Previews[k];
                        if (packs[i].Kind == "cursor") { d.DrawRoundedRectangle(new SolidColorBrush(Art.C("#7D868C")), null, r, 10, 10); r.Inflate(-8, -8); }
                        d.DrawImage(s, r);
                    }
                }
            var b = new RenderTargetBitmap(Store.RowW, packs.Count * Store.RowH, 96, 96, PixelFormats.Pbgra32); b.Render(v); Art.SavePng(b, png);
            foreach (var e in errors) Console.WriteLine("FALLA " + e); Console.WriteLine((packs.Count - errors.Count) + " de " + packs.Count + " packs en " + sw.ElapsedMilliseconds + " ms"); return errors.Count;
        }

        static string Fails(Action a) { try { a(); return null; } catch (InvalidOperationException ex) { return ex.Message; } }
        static byte[] Zip(params string[] files)
        {
            using (var m = new MemoryStream())
            {
                using (var z = new System.IO.Compression.ZipArchive(m, System.IO.Compression.ZipArchiveMode.Create, true))
                    foreach (var f in files) using (var s = z.CreateEntry(f.Split('|')[0]).Open()) { var b = f.EndsWith("|cur") ? new byte[] { 0, 0, 2, 0, 1, 0 } : System.Text.Encoding.ASCII.GetBytes("MZ programa"); s.Write(b, 0, b.Length); }
                return m.ToArray();
            }
        }
        static string Hash(byte[] b) { using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
        static void Shop()
        {
            foreach (var u in new[] { "http://github.com/a", "https://github.com.malo.com/a", "https://malo.com/github.com", "https://yo@github.com/a", "https://github.com:8080/a", "file:///c:/a", "calc.exe" }) Check(!Store.Allowed(u), "no descarga de " + u);
            string home = box + @"\tienda1"; var real = Store.Fetch; var packs = Store.Packs(home);
            Check(packs.Count >= 15 && packs.All(p => p.Files.Count > 0 && p.License != "" && p.Preview != null && Store.Allowed(p.Page) && p.Files.All(f => Store.Allowed(f.Url) && f.Sha.Length == 64)), "catálogo completo: " + packs.Count + " packs con licencia, huella y vista previa");
            Func<byte[], StoreItem> pack = z => { Store.Fetch = (u, m) => z; return new StoreItem { Id = "prueba", Kind = "cursor", Name = "Prueba", Files = { new StoreFile { Role = "zip", Url = "https://github.com/x", Size = z.Length, Sha = Hash(z) } } }; };
            var bad = pack(Zip("A-Regular-Windows/Pointer.cur|cur")); bad.Files[0].Sha = new string('0', 64);
            Check((Fails(() => Store.InstallPack(home, bad)) ?? "").Contains("no coincide") && Directory.GetDirectories(home + @"\tienda").Length == 0, "rechaza un archivo cambiado y no deja restos");
            string dir = Store.InstallPack(home, pack(Zip("A-Regular-Windows/Pointer.cur|cur", "A-Regular-Windows/Link.cur|cur", "A-Regular-Windows/install.inf", "A-Regular-Windows/uninstall.bat", "../../../fuera-Regular-Windows/Help.cur|cur", "A-Large-Windows/Text.cur|cur")));
            Check(string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x)) == "Arrow.cur,creditos.txt,Hand.cur,Help.cur" && !Directory.GetFiles(box, "Help.cur", SearchOption.AllDirectories).Any(f => !f.StartsWith(dir)), "solo extrae cursores, siempre dentro de su carpeta");
            Directory.Delete(dir, true); Check((Fails(() => Store.InstallPack(home, pack(Zip("A-Regular-Windows/Pointer.cur")))) ?? "").Contains("no es un cursor") && !Directory.Exists(dir), "rechaza un programa disfrazado de cursor");
            int n = 0; Store.Fetch = (u, m) => { n++; return System.Text.Encoding.UTF8.GetBytes("{\"error\":{\"code\":\"x\"}}"); }; int off = 0;
            Check((Fails(() => Store.Photos(home, "x", ref off)) ?? "").Contains("ocupada") && n == 3, "si Wikimedia está ocupada reintenta y lo explica");
            Store.Fetch = real;
            var once = Store.Once; var sleep = Store.Sleep; var waits = new List<int>(); Store.Sleep = ms => waits.Add(ms); int calls429 = 0;
            Store.Once = (u, m) => { if (++calls429 < 3) throw new BusyException(7); return new byte[] { 1 }; };
            Check(Store.Fetch("https://github.com/x", 9).Length == 1 && calls429 == 3 && waits.All(x => x >= 7000), "si piden esperar 7 s, espera y sigue solo");
            waits.Clear(); Store.Once = (u, m) => { throw new BusyException(600); };
            Check((Fails(() => Store.Fetch("https://github.com/x", 9)) ?? "").Contains("en 10 minutos") && waits.Count == 0, "si la espera es larga, avisa enseguida de cuánto es");
            Store.Once = (u, m) => { throw new BusyException(2); }; Check(Fails(() => Store.Fetch("https://github.com/x", 9)) != null && waits.Count == 3, "no reintenta para siempre");
            Store.Once = once; Store.Sleep = sleep;
        }

        static async Task DriveStore()
        {
            string home = box + @"\casa5"; var d = new FakeDesktop(); var ui = new Ui(home + @"\o.txt", d, LookRoot); var w = ui.Window; string at = box + @"\sitio5"; MakePlaces(at);
            FakePlaces((Personalizer)typeof(Ui).GetField("look", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui), at);
            int asked = 0; var real = Store.Fetch; Store.Fetch = (u, m) => { System.Threading.Interlocked.Increment(ref asked); return real(u, m); };
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false; w.Show(); ui.SetTheme(true); ui.Go("Store"); await Task.Delay(300);
            Func<List<StoreItem>> items = () => (List<StoreItem>)((ItemsControl)w.FindName("StoreList")).ItemsSource; Func<string> status = () => ((TextBlock)w.FindName("StoreStatus")).Text;
            Func<int, string, Button> tile = (i, b) => { var cp = (ContentPresenter)((ItemsControl)w.FindName("StoreList")).ItemContainerGenerator.ContainerFromIndex(i); cp.ApplyTemplate(); return (Button)cp.ContentTemplate.FindName(b, cp); };
            Func<int, Task> get = async i => { tile(i, "Get").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); for (int k = 0; k < 200 && (items()[i].Working || k < 2); k++) await Task.Delay(150); await Task.Delay(100); };
            Shot(ui, "15-cursores"); Check(asked == 0, "ver los packs no usa internet");
            int dot = items().FindIndex(p => p.Id == "punto-azul"); await get(dot); Console.WriteLine("      " + status());
            Check(d.Cursors == 1 && items()[dot].ActionText == "Usar" && Registry.GetValue(@"HKEY_CURRENT_USER\" + LookRoot + @"Control Panel\Cursors", "Arrow", "").ToString().EndsWith(@"punto-azul\Arrow.cur"), "descarga e instala un cursor de verdad"); Shot(ui, "15-instalado");
            int before = asked; await get(dot); Check(asked == before && d.Cursors == 2, "volver a usarlo no descarga otra vez");
            ((RadioButton)w.FindName("StoreIcons")).IsChecked = true; await Task.Delay(300); Shot(ui, "15-iconos"); int fl = items().FindIndex(p => p.Id == "fluent-3d"); await get(fl); Console.WriteLine("      " + status());
            Check(d.Icons == 1 && File.ReadAllText(at + @"\Descargas\desktop.ini").Contains(@"fluent-3d\Descargas.ico"), "descarga e instala un pack de iconos");
            var sw = Stopwatch.StartNew(); ((RadioButton)w.FindName("StorePhotos")).IsChecked = true;
            while (sw.ElapsedMilliseconds < 45000 && !status().StartsWith("No se") && (items() == null || items().Count(p => p.Preview != null) < Math.Min(6, items().Count) || items().Count == 0)) await Task.Delay(100);
            Console.WriteLine("      fotos: " + (items() == null ? 0 : items().Count) + " en " + sw.ElapsedMilliseconds + " ms. " + status()); await Task.Delay(1500); Shot(ui, "15-fondos");
            if (items() != null && items().Count > 0)
            {
                before = asked; await get(0); Console.WriteLine("      " + status()); Check(asked == before + 1, "bajar una foto hace una sola petición"); Check(d.Wall.Contains(@"tienda\fondos\") && File.Exists(d.Wall.Split('|')[1]) && File.ReadAllText(home + @"\tienda\fondos\creditos.txt").Contains("Licencia: "), "descarga una foto, la pone de fondo y guarda su crédito");
                using (var s = File.OpenRead(d.Wall.Split('|')[1])) { var f = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None); Console.WriteLine("      " + f.PixelWidth + "x" + f.PixelHeight + ", " + s.Length / 1024 + " KB"); Check(f.PixelWidth == 3840, "la foto llega en alta resolución"); }
            }
            else Check(false, "no llegaron fotos");
            Func<int, RadioButton> tema = k => (RadioButton)((StackPanel)w.FindName("TopicList")).Children[k];
            var first = items(); tema(3).IsChecked = true; sw.Restart(); while (sw.ElapsedMilliseconds < 45000 && (items() == null || items() == first || items().Any(p => p.Preview == null)) && !status().StartsWith("No se")) await Task.Delay(100);
            Shot(ui, "15-espacio"); if (items() != null && items().Count > 0) { await get(0); Console.WriteLine("      Espacio: " + status()); Check(d.Wall.Contains(@"tienda\fondos\") && status().StartsWith("Ya usas"), "baja un fondo de Espacio"); } else Check(false, "Espacio sin fotos: " + status());
            before = asked; tema(0).IsChecked = true; await Task.Delay(500); Check(asked == before && items() != null && items().Count == first.Count, "volver a un tema no repite la búsqueda");
            Store.Fetch = (u, m) => { throw new InvalidOperationException("sin conexión"); }; tema(4).IsChecked = true; await Task.Delay(400);
            Check(status().Contains("sin conexión") && ((Button)w.FindName("StoreMore")).Content.ToString() == "Reintentar", "sin internet lo explica y deja reintentar");
            ui.Go("Look"); for (int k = 0; k < 40 && ((ItemsControl)w.FindName("WallList")).Items.Count < 7; k++) await Task.Delay(150);
            Func<string, IEnumerable<LookItem>> shown = n => ((ItemsControl)w.FindName(n)).ItemsSource.Cast<LookItem>();
            Check(shown("CursorList").Any(i => i.Name == "GoogleDot azul") && shown("IconList").Any(i => i.Name == "Fluent 3D") && shown("WallList").Any(i => (i.File ?? "").Contains(@"tienda\fondos")), "lo instalado aparece en Personalizar"); await Task.Delay(300); Shot(ui, "15-personalizar");
            foreach (var b in new[] { "WallRestore", "CursorRestore", "IconRestore" }) Click(ui, b); await Task.Delay(300);
            Check(d.Wall.Contains("a.jpg") && !File.ReadAllText(at + @"\Descargas\desktop.ini").Contains("fluent-3d"), "«Volver al original» también deshace lo de la tienda"); Unlock(at);
            w.Width = 980; w.Height = 600; ui.SetTheme(false, 1); ui.Go("Store"); ((RadioButton)w.FindName("StoreCursors")).IsChecked = true; await Task.Delay(300); Shot(ui, "15-minimo"); w.Close(); Store.Fetch = real;
        }

        // ---------- Lanzador ----------
        static void Launching()
        {
            foreach (var bad in new[] { "Uninstall Node.js|Microsoft.AutoGenerated.{56}", "Desinstalar Juego|Juego.App", "Web|https://a.b", "Ayuda|{6D}\\WinRAR\\WinRAR.chm", "Samples|{7C}\\SDK\\Samples", "Quitar|{7C}\\x\\unins002.exe", "X|a\" b" })
                Check(!Launcher.IsProgram(bad.Split('|')[0], bad.Split('|')[1]), "no muestra «" + bad.Split('|')[0] + "»");
            foreach (var ok in new[] { "Chrome|Chrome.WU2", "Juego|steam://rungameid/1", "Servicios|{1A}\\services.msc", "Fotos|Microsoft.Photos_8w!App", "Universo|{7C}\\universe.exe" })
                Check(Launcher.IsProgram(ok.Split('|')[0], ok.Split('|')[1]), "muestra «" + ok.Split('|')[0] + "»");
            string sys = Sys.Windows + @"\system32\", pf = @"C:\Program Files\", ms = "_8wekyb3d8bbwe!App";
            foreach (var c in new[] {
                "0|ARC|steam://rungameid/1808500|", "2|Wallpaper Engine|steam://rungameid/431960|", "0|Alan|com.epicgames.launcher://apps/x|", "0|El retorno|C:\\x|C:\\Games\\Retorno\\rotk.exe", "0|Steam|{7C}\\steam.exe|" + pf + "Steam\\steam.exe",
                "0|Epic|{7C}|" + pf + "Epic Games\\Launcher\\E.exe", "0|Xbox|Microsoft.GamingApp" + ms + "|", "3|Servicios|{1A}\\services.msc|" + sys + "services.msc", "3|Panel de control|Microsoft.Windows.ControlPanel|::{5399}", "3|Símbolo del sistema|{1A}\\cmd.exe|" + sys + "cmd.exe",
                "2|Node.js command prompt|Microsoft.AutoGenerated.{49}|" + sys + "cmd.exe", "3|Calculadora|Microsoft.WindowsCalculator" + ms + "|", "1|Power BI|Microsoft.MicrosoftPowerBIDesktop" + ms + "|", "1|Google Chrome|Chrome.WU|" + pf + "Google\\chrome.exe",
                "2|15 Bands Graphic EQ|{7C}|" + pf + "VB\\Voicemeeter\\x.exe", "2|WinRAR|{6D}|" + pf + "WinRAR\\WinRAR.exe", "1|Digital Studio|x|" + pf + "Digital\\d.exe", "1|GamesMaker|x|" + pf + "GamesMaker\\d.exe" })
            {
                var p = c.Split('|'); int k = Launcher.Classify(p[1], p[2], p[3], null, false); Check(k == int.Parse(p[0]), p[1] + " → " + Launcher.Kinds[k]);
            }
            Check(Launcher.Classify("X", "X!App", null, @"C:\p", true) == 0, "respeta los juegos que Windows reconoce");
        }
        static async Task DriveLauncher()
        {
            var opened = new List<string>(); Launcher.Open = i => { if (i.Name == "Calculadora") throw new InvalidOperationException("fallo"); opened.Add(i.Id); };
            var ui = new Ui(box + @"\casa4\o.txt", new FakeDesktop(), LookRoot); var w = ui.Window;
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false; w.Show(); ui.SetTheme(true);
            var sw = Stopwatch.StartNew(); ui.Go("Launch"); Func<string, List<LaunchItem>> items = n => { var src = ((ItemsControl)w.FindName(n)).ItemsSource; var sec = src as List<LaunchSection>; return sec == null ? (List<LaunchItem>)src : sec.SelectMany(x => x.Items).ToList(); };
            while (items("LaunchList") == null && sw.ElapsedMilliseconds < 20000) await Task.Delay(20); long list = sw.ElapsedMilliseconds;
            var loading = typeof(Ui).GetField("loadingLauncher", BindingFlags.NonPublic | BindingFlags.Instance); while ((bool)loading.GetValue(ui) && sw.ElapsedMilliseconds < 40000) await Task.Delay(50);
            var all = items("LaunchList"); Console.WriteLine("      " + all.Count + " programas en " + list + " ms, iconos en " + sw.ElapsedMilliseconds + " ms; sin icono: " + string.Join(", ", all.Where(i => i.Icon == null).Select(i => i.Name)));
            Check(all.Count > 20 && all.Count(i => i.Icon != null) > all.Count * 0.9, "lee programas e iconos reales"); await Task.Delay(300); Shot(ui, "14-lanzador");
            foreach (var g in all.GroupBy(i => i.Kind).OrderBy(g => g.Key)) Console.WriteLine("      " + Launcher.Kinds[g.Key] + ": " + string.Join(", ", g.Select(i => i.Name)));
            Func<int, RadioButton> seg = i => (RadioButton)((StackPanel)w.FindName("KindList")).Children[i + 1]; Func<string> said = () => ((TextBlock)w.FindName("LaunchStatus")).Text;
            Func<string, int, string, Button> tile = (l, i, b) =>
            {
                var list2 = (ItemsControl)w.FindName(l); w.UpdateLayout();
                if (l == "LaunchList") { int at = 0; foreach (LaunchSection x in list2.ItemsSource) { if (i < x.Items.Count) break; i -= x.Items.Count; at++; } var outer = (ContentPresenter)list2.ItemContainerGenerator.ContainerFromIndex(at); outer.ApplyTemplate(); list2 = (ItemsControl)outer.ContentTemplate.FindName("Tiles", outer); w.UpdateLayout(); }
                var cp = (ContentPresenter)list2.ItemContainerGenerator.ContainerFromIndex(i); cp.ApplyTemplate(); return (Button)cp.ContentTemplate.FindName(b, cp); };
            Action<Button> press = b => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            string id = all[2].Id; press(tile("LaunchList", 2, "Launch")); Check(opened.Count == 1 && opened[0] == id, "un clic abre ese programa");
            foreach (int n in new[] { 5, 9, 12 }) { press(tile("LaunchList", n, "Pin")); await Task.Delay(50); }
            Check(items("FavList").Count == 3 && opened.Count == 1 && File.ReadAllLines(box + @"\casa4\favoritos.txt").Length == 3, "la estrella fija sin abrir"); await Task.Delay(200); Shot(ui, "14-favoritos");
            for (int k = 0; k < 4; k++) { seg(k).IsChecked = true; await Task.Delay(150); Shot(ui, "14-" + Launcher.Kinds[k].ToLower()); Check(items("LaunchList").Concat(items("FavList")).All(i => i.Kind == k) && seg(k).Content.ToString().EndsWith("  " + all.Count(i => i.Kind == k)), "filtra " + Launcher.Kinds[k]); }
            var menu = ((ItemsControl)w.FindName("LaunchList")).ContextMenu; var moved = items("LaunchList")[0]; int auto = moved.Kind;
            Func<FrameworkElement, bool> rightClick = el => { var e = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { el, true, 0.0, 0.0 }, null); el.RaiseEvent(e); return !e.Handled; };
            Check(!rightClick((ItemsControl)w.FindName("LaunchList")), "clic derecho en un hueco no abre el menú"); Check(rightClick(tile("LaunchList", 0, "Launch")), "clic derecho en un programa abre el menú");
            Check(menu.Items.Cast<MenuItem>().Single(m => m.IsChecked).Header.ToString() == "Mover a " + Launcher.Kinds[auto], "el menú marca la categoría actual");
            menu.PlacementTarget = tile("LaunchList", 0, "Launch"); menu.Placement = PlacementMode.Absolute; menu.HorizontalOffset = -5000; menu.VerticalOffset = 100; menu.IsOpen = true; await Task.Delay(300);
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)menu.ActualWidth * 2, (int)menu.ActualHeight * 2, 192, 192, System.Windows.Media.PixelFormats.Pbgra32); bmp.Render(menu);
            using (var fs = File.Create(shots + @"\14-menu.png")) { var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp)); enc.Save(fs); }
            menu.IsOpen = false; ((MenuItem)menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(moved.Kind == 0 && !items("LaunchList").Contains(moved) && said().EndsWith("está ahora en Juegos."), "clic derecho lo mueve a Juegos");
            seg(0).IsChecked = true; Check(items("LaunchList").Contains(moved), "aparece en su categoría nueva");
            var box2 = (TextBox)w.FindName("LaunchSearch"); box2.Text = "calculadora"; Check(said().StartsWith("No está en Juegos") && items("LaunchList").Count > 0, "si no está en la categoría, lo busca en las demás"); box2.Text = ""; seg(-1).IsChecked = true; box2.Text = "configuracion"; await Task.Delay(200); Shot(ui, "14-buscar");
            Action enter = () => box2.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
            enter(); Check(opened.Count == 2 && opened[1].Contains("immersivecontrolpanel"), "buscar sin acentos y pulsar Intro abre el primero");
            box2.Text = "calculadora"; enter(); Check(((TextBlock)w.FindName("LaunchStatus")).Text.StartsWith("No se pudo abrir Calculadora"), "explica si no se pudo abrir");
            box2.Text = "zzzz"; enter(); Check(opened.Count == 2, "sin resultados no abre nada"); box2.Text = "";
            w.Width = 980; w.Height = 600; ui.SetTheme(false, 1); await Task.Delay(300); Shot(ui, "14-minimo"); w.Close();
            var again = new Ui(box + @"\casa4\o.txt", new FakeDesktop(), LookRoot); await again.LoadLauncher();
            Check(((List<LaunchItem>)((ItemsControl)again.Window.FindName("FavList")).ItemsSource).Count == 3, "recuerda los favoritos");
            Check(((List<LaunchItem>)typeof(Ui).GetField("launchItems", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(again)).Single(i => i.Id == moved.Id).Kind == 0, "recuerda la categoría elegida"); again.Window.Close();
        }

        // ---------- Actualizaciones: winget falso ----------
        static string Table(string[][] rows)
        {
            Func<string[], string> row = c => c[0].PadRight(34) + c[1].PadRight(24) + c[2].PadRight(11) + c[3].PadRight(11) + c[4];
            return "\r   - \r" + row(new[] { "Nombre", "Id", "Versión", "Disponible", "Origen" }) + "\r\n" + new string('-', 86) + "\r\n" + string.Join("\r\n", rows.Select(row)) + "\r\n3 actualizaciones disponibles.\r\n";
        }
        static readonly List<string> calls = new List<string>(); static HashSet<string> updated = new HashSet<string>();
        static readonly string[][] Rows = { new[] { "Editor (64-bit) versión 1.2", "Acme.Editor++", "1.2", "1.3", "winget" }, new[] { "Música Ñandú", "Acme.Musica", "< 2.0", "2.1", "winget" }, new[] { "Juego", "Acme.Juego", "5", "6", "winget" } };
        static Tuple<int, string> FakeWinget(string args)
        {
            lock (calls) calls.Add(args);
            if (args.StartsWith("error")) return Tuple.Create(0, "0x8a150101 : IN_USE\r\nLa aplicación se está ejecutando.\r\n");
            if (args.StartsWith("upgrade --source")) { var r = Rows.Where(x => !updated.Contains(x[1])).ToArray(); return Tuple.Create(0, r.Length == 0 ? "Nada\r\n" : Table(r)); }
            System.Threading.Thread.Sleep(500);
            string id = args.Split(' ')[2]; if (id == "Acme.Juego") return Tuple.Create(unchecked((int)0x8A150101), "");
            updated.Add(id); return Tuple.Create(id == "Acme.Musica" ? unchecked((int)0x8A150109) : 0, "");
        }
        static void Updates()
        {
            var real = Winget.Check();
            Console.WriteLine("      winget real (solo consulta): " + string.Join(", ", real.Select(p => p.UpdateId + " " + p.Version + ">" + p.NewVersion)));
            Check(real.All(p => p.Name != "" && p.Version != "" && Regex_(p.NewVersion)), "lee la tabla real de winget");
            var l = Winget.Parse(Table(Rows) + "\r\nRequieren selección explícita:\r\n" + Table(new[] { new[] { "Otro", "Acme.Otro", "1", "2", "winget" }, new[] { "Largo", "Acme.Recortad…", "1", "2", "winget" } }));
            Check(l.Count == 4 && l[0].UpdateId == "Acme.Editor++" && l[1].Name == "Música Ñandú" && l[1].Version == "< 2.0" && l[3].NewVersion == "2", "lee varias tablas, acentos y descarta identificadores recortados");
            Check(Winget.Parse("No hay nada.\r\n").Count == 0, "sin actualizaciones");
            Console.WriteLine("      GitHub real: " + (Release.Latest() == null ? "sin versiones publicadas" : Release.Latest().ToString()));
            foreach (var j in new[] { "{\"tag_name\": \"v0.10.0\"}|0.10.0", "{\"tag_name\":\"1.2.3\",\"x\":1}|1.2.3", "{}|" })
            { Release.Fetch = () => j.Split('|')[0]; Check((Release.Latest() == null ? "" : Release.Latest().ToString()) == j.Split('|')[1], "lee la versión publicada «" + j.Split('|')[1] + "»"); }
            Check(new Version("0.10.0") > new Version("0.9.0"), "0.10 es más nueva que 0.9");
            Winget.Run = FakeWinget; bool rb; calls.Clear();
            Check(Winget.Update(new InstalledProgram { UpdateId = "x & calc" }, out rb) != null && calls.Count == 0, "nunca ejecuta un identificador sospechoso");
        }
        static bool Regex_(string v) { return System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d[\w.+\-]*$"); }

        static async Task DriveUpdates()
        {
            var ui = new Ui(box + @"\casa3\o.txt", new FakeDesktop(), LookRoot); var w = ui.Window;
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false;
            calls.Clear(); w.Show(); ui.SetTheme(true); await ui.Load(); ui.Go("Apps");
            Check(calls.Count == 0, "no consulta internet sin que lo pidas");
            Release.Fetch = () => "{\"tag_name\":\"v9.0.0\"}"; Click(ui, "VersionButton"); await Task.Delay(500); Shot(ui, "12-version");
            Check(((TextBlock)w.FindName("DialogTitle")).Text == "Hay una versión nueva: 9.0.0", "avisa de una versión nueva"); Click(ui, "DialogCancel");
            Release.Fetch = () => "{\"tag_name\":\"v0.11.0\"}"; Click(ui, "VersionButton"); await Task.Delay(500);
            Check(((TextBlock)w.FindName("DialogTitle")).Text == "Tienes la última versión", "y también si está al día"); Click(ui, "DialogOk");
            ((RadioButton)w.FindName("SegUpdates")).IsChecked = true; await Task.Delay(500); Shot(ui, "11-actualizaciones");
            Check(((ListBox)w.FindName("AppsList")).Items.Count == 3 && ((Button)w.FindName("UpdateAll")).Visibility == Visibility.Visible, "muestra las versiones nuevas");
            Click(ui, "UpdateAll"); await Task.Delay(200); Shot(ui, "11-confirmar"); Check(calls.Count == 1, "no actualiza antes de confirmar");
            Click(ui, "DialogOk"); await Task.Delay(700); Shot(ui, "11-progreso");
            for (int i = 0; i < 80 && !((TextBlock)w.FindName("DialogTitle")).Text.Contains("actualizados"); i++) await Task.Delay(250);
            Shot(ui, "11-resultado"); string t = ((TextBlock)w.FindName("DialogTitle")).Text + " " + ((TextBlock)w.FindName("DialogText")).Text;
            Check(t.StartsWith("2 programas actualizados") && t.Contains("Juego: La aplicación se está ejecutando") && t.Contains("Reinicia"), "informa de lo que salió bien, lo que falló y el reinicio");
            Click(ui, "DialogOk"); Check(((ListBox)w.FindName("AppsList")).Items.Count == 1, "la lista se renueva al terminar");
            updated.Clear(); calls.Clear(); await ui.CheckUpdates(); Click(ui, "UpdateAll"); await Task.Delay(100); Click(ui, "DialogOk"); await Task.Delay(200); Click(ui, "DialogOk");
            for (int i = 0; i < 80 && !((TextBlock)w.FindName("DialogTitle")).Text.Contains("actualizado"); i++) await Task.Delay(250);
            Check(calls.Count(c => c.Contains("--id")) == 1, "«Detener después de este» se respeta"); Click(ui, "DialogOk"); w.Close();
            w = null; var auto = new Ui(box + @"\casa3\o.txt", new FakeDesktop(), LookRoot); Directory.CreateDirectory(box + @"\casa3"); File.WriteAllText(box + @"\casa3\buscar-al-abrir.txt", "sí"); calls.Clear(); await auto.Load();
            Check(calls.Count == 1 && calls[0].StartsWith("upgrade --source"), "con la casilla activada busca al abrir, sin instalar"); auto.Window.Close();
        }

        // ---------- Restos ----------
        static string Tag { get { return box.Substring(box.Length - 32); } }
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

        // Quita de la papelera solo lo que creó esta prueba, reconocido por su identificador único.
        static int CleanUpLeftovers()
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey + "BrisaTest" + Tag, false);
            string mine = Sys.Local + @"\BrisaTest" + Tag; if (Directory.Exists(mine)) Directory.Delete(mine, true);
            int n = 0;
            string bin = Path.GetPathRoot(box) + @"$Recycle.Bin\" + System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            foreach (var i in Directory.GetFiles(bin, "$I*"))
            {
                try { if (System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(i)).IndexOf(Tag) < 0) continue; } catch (IOException) { continue; }
                string data = Path.Combine(bin, "$R" + Path.GetFileName(i).Substring(2));
                if (Directory.Exists(data)) Directory.Delete(data, true); else if (File.Exists(data)) File.Delete(data);
                File.Delete(i); n++;
            }
            return n;
        }

        static InstalledProgram Prog(string name, string pub, string dir) { return new InstalledProgram { Name = name, Publisher = pub, InstallDir = dir, IconSource = "", Command = "", RegistryId = name }; }

        static void Leftovers()
        {
            Check(LeftoverScanner.Norm("7-Zip 24.08 (x64)") == "7zip" && LeftoverScanner.Norm("Edición Música versión 2.1") .StartsWith("edicionmusica"), "nombres normalizados");
            foreach (var bad in new[] { Sys.Local + @"\Packages", Sys.Local + @"\Programs", Sys.Roaming + @"\Microsoft", Sys.Dir(Environment.SpecialFolder.UserProfile) + @"\Downloads",
                Sys.Dir(Environment.SpecialFolder.ProgramFiles) + @"\Common Files", Sys.Windows + @"\Temp\x", @"D:\Juegos", Sys.Dir(Environment.SpecialFolder.MyDocuments) + @"\Partidas" })
                Check(!LeftoverScanner.IsSafe(bad), "nunca propone " + bad);

            Make(@"pf\Acme\Foto Lab\app.exe", 100, true); Make(@"pf\Acme\Otro Acme\o.exe", 100, true);
            Make(@"data\Foto Lab\ajustes.ini", 10, true); Make(@"data\Foto Lab\sub\foto.dat", 20, true); Make(@"data\Foto Laboratorio\x", 10, true);
            Make(@"data\Acme\FotoLab\y", 10, true); Make(@"data\Acme\Otro\z", 10, true);
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            Directory.CreateDirectory(box + @"\menu");
            foreach (var l in new[] { new[] { "roto", box + @"\pf\Acme\Foto Lab\borrado.exe" }, new[] { "vivo", box + @"\pf\Acme\Foto Lab\app.exe" }, new[] { "ajeno", box + @"\pf\Nada\n.exe" } })
            { var k = sh.CreateShortcut(box + @"\menu\" + l[0] + ".lnk"); k.TargetPath = l[1]; k.Save(); }
            var sc = new LeftoverScanner();
            sc.ProgramBases.Add(box + @"\pf"); sc.DataBases.Add(box + @"\data"); sc.ShortcutBases.Add(box + @"\menu");
            sc.Others.Add(Prog("Otro Acme", "Acme Inc.", box + @"\pf\Acme\Otro Acme"));
            var p = Prog("Acme Foto Lab 3.2 (x64)", "Acme Inc.", box + @"\pf\Acme\Foto Lab");
            var got = sc.Scan(p);
            Func<string, LeftoverNode> at = rel => got.FirstOrDefault(n => n.Path == box + "\\" + rel);
            Check(got.Count == 4, "encuentra justo 4 restos: " + string.Join(", ", got.Select(n => n.Path.Substring(box.Length))));
            Check(at(@"pf\Acme\Foto Lab") != null && at(@"pf\Acme\Foto Lab").Checked == true, "carpeta del programa marcada");
            Check(at(@"data\Foto Lab") != null && at(@"data\Foto Lab").Checked == false && at(@"data\Acme\FotoLab") != null, "datos encontrados y sin marcar");
            Check(at(@"menu\roto.lnk") != null, "acceso directo roto encontrado; los vivos y ajenos no");
            Check(!new LeftoverScanner { Others = sc.Others }.Scan(Prog("Suite", "Acme Inc.", box + @"\pf\Acme")).Any(), "no propone una carpeta donde vive otro programa");

            var d = at(@"data\Foto Lab"); d.Load().Wait();
            Check(d.Children.Count == 2 && d.Children[0].IsFolder, "despliega carpeta por carpeta");
            d.Children[1].Checked = true;
            Check(d.Checked == null && d.Chosen().Single().Path.EndsWith("ajustes.ini"), "marcar un archivo deja la carpeta a medias");
            d.Checked = true; Check(d.Chosen().Single() == d, "marcar la carpeta incluye todo");
            d.Children[0].Checked = false;
            var fail = Recycler.Recycle(d.Chosen().Select(n => n.Path));
            Check(fail.Count == 0 && !File.Exists(box + @"\data\Foto Lab\ajustes.ini") && File.Exists(box + @"\data\Foto Lab\sub\foto.dat"), "quita solo el archivo marcado");

            string list = box + @"\lista.txt", victim = Make(@"data\victima\v.txt", 5, true);
            File.WriteAllText(list, victim);
            Check(Recycler.Helper(list, "00") == 2 && File.Exists(victim), "modo elevado rechaza una lista alterada");
            Check(CleanUpLeftovers() == 1, "lo quitado estaba en la papelera");
        }

        // Desinstalador falso que se cierra al instante y termina después, como hacen muchos de verdad.
        static async Task DriveLeftovers()
        {
            string name = "BrisaTest" + Tag, dir = box + @"\" + name;
            Make(name + @"\resto\log.txt", 2048, true); Make(name + @"\config.ini", 300, true);
            Directory.CreateDirectory(Sys.Local + "\\" + name); File.WriteAllText(Sys.Local + "\\" + name + @"\partida.sav", "x");
            string bat = box + @"\quitar.cmd";
            File.WriteAllText(box + @"\fin.cmd", "@ping -n 4 127.0.0.1 >nul\r\n@reg delete \"HKCU\\" + UninstallKey + name + "\" /f >nul\r\n");
            File.WriteAllText(bat, "@start \"\" /min cmd /c \"" + box + "\\fin.cmd\"\r\n");
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey + name))
            { k.SetValue("DisplayName", name); k.SetValue("UninstallString", "\"" + bat + "\""); k.SetValue("InstallLocation", dir); }

            var ui = new Ui(box + @"\copia\ui.txt"); var w = ui.Window;
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false;
            w.Show(); ui.SetTheme(true); await ui.Load();
            var p = ProgramCatalog.Desktop().Single(x => x.Name == name);
            var job = (Task)typeof(Ui).GetMethod("Uninstall", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(ui, new object[] { p });
            await Task.Delay(200); Click(ui, "DialogOk"); await Task.Delay(1800);
            Shot(ui, "9-esperando");
            Check(!job.IsCompleted && ProgramCatalog.StillInstalled(p), "sigue esperando aunque el desinstalador ya se cerró");
            Check(await Task.WhenAny(job, Task.Delay(30000)) == job, "detecta el final real");
            var nodes = (List<LeftoverNode>)typeof(Ui).GetField("leftovers", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui);
            Check(nodes.Count == 2, "muestra los restos: " + nodes.Count);
            var main = nodes.First(n => n.Path == dir); main.IsExpanded = true; await Task.Delay(400);
            main.Children[0].IsExpanded = true; await Task.Delay(400); main.Children[1].Checked = false; await Task.Delay(200);
            Shot(ui, "9-restos"); ui.SetTheme(false); w.Width = 900; w.Height = 600; await Task.Delay(300); Shot(ui, "9-restos-claro");
            Click(ui, "LeftDelete");
            for (int i = 0; i < 40 && Directory.Exists(dir + @"\resto"); i++) await Task.Delay(250);
            await Task.Delay(500);
            Check(!Directory.Exists(dir + @"\resto") && File.Exists(dir + @"\config.ini") && File.Exists(Sys.Local + "\\" + name + @"\partida.sav"), "borra lo marcado y respeta lo demás");
            Click(ui, "DialogOk"); w.Close();
        }

        // Simula, sin tocar nada, qué se propondría para cada programa instalado de verdad.
        static int Audit()
        {
            foreach (var p in ProgramCatalog.Desktop().OrderBy(x => x.Name))
            {
                var sc = LeftoverScanner.ForThisPc(p); var r = sc.Scan(p);
                Console.WriteLine("# " + p.Name + " | " + p.Publisher);
                foreach (var n in r) Console.WriteLine("   " + (n.Checked == true ? "[x] " : "[ ] ") + n.Path + "  (" + n.Reason + ", " + n.SizeText + ")");
            }
            return 0;
        }

        static object Val(string n) { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\BrisaTest", n, null); }

        class Broken : TweakAction
        {
            public override string Key { get { return "roto"; } }
            public override bool? IsApplied() { return false; }
            public override string Capture() { return "x"; }
            public override void Apply() { throw new InvalidOperationException("fallo de prueba"); }
            public override void Restore(string s) { }
        }
        static Tweak Fake()
        {
            var t = new Tweak { Id = "t", Group = "Tu cuenta", Title = "Prueba", Description = "Ajuste falso" };
            foreach (var n in new[] { "ausente", "uno", "texto" }) t.Actions.Add(new RegAction(RegistryHive.CurrentUser, @"Software\BrisaTest", n, 0));
            return t;
        }
        static void Registry_()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\BrisaTest")) { k.SetValue("uno", 1); k.SetValue("texto", "a\tñ"); }
            string file = box + @"\copia\orig.txt";
            var t = Fake(); t.Refresh();
            Check(!t.Active, "ajuste empieza inactivo");
            t.Apply(new BackupStore(file));
            Check(t.Active && (int)Val("ausente") == 0 && (int)Val("uno") == 0, "ajuste aplicado");
            t = Fake(); t.Undo(new BackupStore(file));   // como si se hubiera reiniciado la app
            Check(!t.Active && Val("ausente") == null && (int)Val("uno") == 1 && (string)Val("texto") == "a\tñ", "deshacer devuelve los valores originales tras reiniciar");
            t = Fake(); t.Actions.Add(new Broken());
            bool threw = false; try { t.Apply(new BackupStore(file)); } catch (InvalidOperationException) { threw = true; }
            Check(threw && Val("ausente") == null && (int)Val("uno") == 1, "si un paso falla se revierte todo");
        }

        static void Commands()
        {
            string e, r; Func<string, bool> yes = p => p == @"C:\Program Files\Mi App\unins.exe";
            Check(ProgramCatalog.Split("\"C:\\a b\\u.exe\" /S", yes, out e, out r) && e == @"C:\a b\u.exe" && r == "/S", "comando con comillas");
            Check(ProgramCatalog.Split(@"C:\Program Files\Mi App\unins.exe /x=1", yes, out e, out r) && e == @"C:\Program Files\Mi App\unins.exe" && r == "/x=1", "ruta con espacios sin comillas");
            Check(ProgramCatalog.Split("MsiExec.exe /X{1}", yes, out e, out r) && e == "MsiExec.exe", "msiexec");
            Check(!ProgramCatalog.Split(@"C:\Program Files\Otra\u.exe", yes, out e, out r), "nunca ejecuta C:\\Program");
        }

        static void ReadOnlyReal()
        {
            var d = ProgramCatalog.Desktop(); var s = ProgramCatalog.Store();
            Console.WriteLine("      escritorio " + d.Count + " (icono " + d.Count(p => p.Icon != null) + "), store " + s.Count + " (icono " + s.Count(p => p.Icon != null) + ")");
            Check(d.Count > 0, "lista de escritorio"); Check(s.Count > 0, "lista de la Store");
            string e, r;
            foreach (var p in d.Where(p => !p.IsMsi && !ProgramCatalog.Split(p.Command, File.Exists, out e, out r))) Console.WriteLine("      sin desinstalador: " + p.Name);
            foreach (var t in PrivacyCatalog.Build()) Console.WriteLine("      " + t.Id + " activo=" + t.Active + " desconocido=" + t.Unknown + " pasos=" + t.Actions.Count);
        }

        static void Shot(Ui ui, string name)
        {
            ui.Window.UpdateLayout();
            var c = (FrameworkElement)ui.Window.Content;
            var b = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(c);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(Path.Combine(shots, name + ".png"))) enc.Save(f);
        }
        static void Click(Ui ui, string n) { ((Button)ui.Window.FindName(n)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        static void Set(Ui ui, string f, object v) { typeof(Ui).GetField(f, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ui, v); }

        static void Run(Func<Task> drive)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await drive(); } catch (Exception ex) { Check(false, "interfaz: " + ex); }
                app.Shutdown();
            }));
            app.Run();
        }

        static async Task Drive()
        {
            var ui = new Ui(box + @"\copia\ui.txt");
            var w = ui.Window;
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false;
            w.Show(); ui.SetTheme(true);
            await ui.Load(); await Task.Delay(900); Shot(ui, "1-inicio");
            var sw = Stopwatch.StartNew(); await ui.Scan(); Console.WriteLine("      análisis real (solo lectura): " + sw.ElapsedMilliseconds + " ms");
            await Task.Delay(900); Shot(ui, "2-inicio-analizado");
            foreach (var p in new[] { "Clean", "Privacy", "Apps" }) { ui.Go(p); await Task.Delay(300); Shot(ui, "3-" + p); }
            ui.Go("Keys"); await Task.Delay(500); Shot(ui, "3-Keys");
            Console.WriteLine("      teclado: " + (AulaKeyboard.Find() ?? "no conectado"));
            ui.Go("Apps"); ((RadioButton)w.FindName("SegStore")).IsChecked = true; await Task.Delay(300); Shot(ui, "4-store");
            ui.SetTheme(false); ui.Go("Clean"); await Task.Delay(200); Shot(ui, "5-claro-limpieza");
            ui.Go("Home"); await Task.Delay(200); Shot(ui, "5-claro-inicio");
            w.Width = 900; w.Height = 600; await Task.Delay(300); Shot(ui, "6-minimo-inicio");
            ui.Go("Apps"); await Task.Delay(200); Shot(ui, "6-minimo-apps");

            // Recorrido completo de limpieza sobre una categoría falsa.
            Make(@"ui\cache\x.bin", 3000000, true);
            var fake = new CleanCategory { Id = "f", Group = "Windows", Title = "Prueba", Description = "Carpeta falsa", Selected = true };
            fake.Targets.Add(new CleanTarget { Root = box + @"\ui\cache" });
            Set(ui, "cleaning", new List<CleanCategory> { fake });
            await ui.Scan(); ui.Go("Clean");
            Click(ui, "CleanButton"); await Task.Delay(200); Shot(ui, "7-confirmar");
            Check(File.Exists(box + @"\ui\cache\x.bin"), "no borra antes de confirmar");
            Click(ui, "DialogCancel"); await Task.Delay(300);
            Check(File.Exists(box + @"\ui\cache\x.bin"), "cancelar no borra");
            Click(ui, "CleanButton"); await Task.Delay(200); Click(ui, "DialogOk"); await Task.Delay(800); Shot(ui, "8-resultado");
            Check(!File.Exists(box + @"\ui\cache\x.bin"), "confirmar borra"); Click(ui, "DialogOk");

            // Interruptor de privacidad sobre un ajuste falso.
            var t = Fake(); t.Refresh(); Set(ui, "tweaks", new List<Tweak> { t });
            Click(ui, "ProtectAll"); await Task.Delay(200); Click(ui, "DialogOk"); await Task.Delay(500);
            Check(t.Active, "activar todo desde la interfaz"); Click(ui, "DialogOk");
            w.Close();
        }
    }
}
