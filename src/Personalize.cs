using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Brisa
{
    // Lo que afecta al escritorio en vivo. Separado para poder probar el resto sin tocarlo.
    public interface IDesktop
    {
        string CaptureWallpaper();
        void SetWallpaper(string path);
        void SetPosition(int position);
        void RestoreWallpaper(string saved);
        void ReloadCursors();
        void RefreshIcons();
        void RestartExplorer();
        void ThemeChanged();
    }

    public class WindowsDesktop : IDesktop
    {
        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
            uint GetMonitorDevicePathCount();
            void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Int32Rect rect);
            void SetBackgroundColor(uint color);
            uint GetBackgroundColor();
            void SetPosition(int position);
            int GetPosition();
        }
        [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaper { }

        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint p, IntPtr v, uint flags);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int ev, uint flags, IntPtr a, IntPtr b);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint ms, out IntPtr result);

        static IDesktopWallpaper Open() { return (IDesktopWallpaper)new DesktopWallpaper(); }

        // Cada pantalla puede tener un fondo distinto, así que se guardan todos.
        public string CaptureWallpaper()
        {
            var d = Open(); var lines = new List<string> { d.GetPosition().ToString() };
            for (uint i = 0; i < d.GetMonitorDevicePathCount(); i++)
            {
                string m = d.GetMonitorDevicePathAt(i);
                try { if (!string.IsNullOrEmpty(m)) lines.Add(m + "|" + d.GetWallpaper(m)); } catch (COMException) { } catch (ArgumentException) { }
            }
            return string.Join("\n", lines);
        }
        public void SetWallpaper(string path) { Open().SetWallpaper(null, path); }
        public void SetPosition(int position) { Open().SetPosition(position); }
        public void RestoreWallpaper(string saved)
        {
            var d = Open(); var lines = saved.Split('\n');
            foreach (var l in lines.Skip(1))
            {
                int i = l.LastIndexOf('|'); string path = l.Substring(i + 1);
                if (path != "" && !File.Exists(path)) throw new InvalidOperationException("La imagen que tenías ya no existe: " + path);
                // Un monitor que ya no está conectado no impide restaurar los demás.
                try { d.SetWallpaper(l.Substring(0, i), path); } catch (COMException) { } catch (ArgumentException) { }
            }
            d.SetPosition(int.Parse(lines[0]));
        }
        public void ReloadCursors() { SystemParametersInfo(0x57, 0, IntPtr.Zero, 0x02); }
        public void RefreshIcons()
        {
            string o;
            try { Sys.Run(Sys.System32 + @"\ie4uinit.exe", "-show", out o); } catch (System.ComponentModel.Win32Exception) { }   // renueva la caché de iconos
            SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero);
        }
        public void RestartExplorer() { ExplorerRestart.Run(); }
        public void ThemeChanged()
        {
            IntPtr r; SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 300, out r);
        }
    }

    public class LookItem : Notify
    {
        public string Name { get; set; }
        public List<ImageSource> Previews { get; set; }
        public ImageSource Preview { get { return Previews.FirstOrDefault(); } }
        public string File;                             // fondo
        public Dictionary<string, string> Values;       // cursores o iconos
        public Color[] Tint;                            // degradado del pack, para los accesos directos
        public Brush Swatch { get; set; }               // tema de Brisa
        bool current;
        public bool Current { get { return current; } set { current = value; Raise("Current"); } }
    }

    public class Personalizer
    {
        const string CursorKey = @"Control Panel\Cursors";
        const string ThemeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        const string IconKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\";

        readonly string home, root; readonly BackupStore store; readonly IDesktop desktop;

        // "root" permite que las pruebas escriban en una rama falsa del registro.
        public Personalizer(string home, BackupStore store, IDesktop desktop, string root)
        { this.home = home; this.store = store; this.desktop = desktop; this.root = root; }

        // ---------- Registro con copia del original ----------
        static string Capture(RegistryKey k, string name)
        {
            object v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return v == null ? "absent" : k.GetValueKind(name) + ":" + Convert.ToString(v, CultureInfo.InvariantCulture);
        }
        // Solo "equipo" vive en la rama de todo el equipo; en las pruebas, también en una rama falsa.
        RegistryKey Open(string area, string path)
        {
            if (area != "equipo") return Registry.CurrentUser.CreateSubKey(root + path);
            if (root != "") return Registry.CurrentUser.CreateSubKey(root + @"Equipo\" + path);
            using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) return b.CreateSubKey(path);
        }
        void Write(string area, string path, string name, object value, RegistryValueKind kind)
        {
            using (var k = Open(area, path))
            {
                string id = "look|" + area + "|" + path + "|" + name;
                if (!store.Has(id)) store.Set(id, Capture(k, name));
                k.SetValue(name, value, kind);
            }
        }
        void RestoreArea(string area)
        {
            foreach (var id in store.Keys("look|" + area + "|"))
            {
                var p = id.Split('|'); string saved = store.Get(id);
                using (var k = Open(area, p[2]))
                {
                    if (saved == "absent") k.DeleteValue(p[3], false);
                    else
                    {
                        int i = saved.IndexOf(':');
                        var kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), saved.Substring(0, i));
                        string v = saved.Substring(i + 1);
                        k.SetValue(p[3], kind == RegistryValueKind.DWord ? (object)int.Parse(v, CultureInfo.InvariantCulture) : v, kind);
                    }
                }
                store.Remove(id);
            }
        }
        public bool Changed(string area) { return store.Keys("look|" + area + "|").Any(); }

        // ---------- Fondo ----------
        const string WallId = "look|fondo|escritorio";
        void KeepWallpaper() { if (!store.Has(WallId)) store.Set(WallId, desktop.CaptureWallpaper()); }

        public void ApplyWallpaper(string path) { KeepWallpaper(); desktop.SetWallpaper(path); }
        public void ApplyPosition(int position) { KeepWallpaper(); desktop.SetPosition(position); }
        public void RestoreWallpaper() { desktop.RestoreWallpaper(store.Get(WallId)); store.Remove(WallId); }

        public string SaveArt(Art.Scene scene)
        {
            string dir = Path.Combine(home, "fondos"), file = Path.Combine(dir, scene.Name + ".png");
            Directory.CreateDirectory(dir);
            if (!File.Exists(file)) Art.SavePng(Art.Render(scene, 3840, 2160), file);
            return file;
        }

        public static List<LookItem> WindowsWallpapers()
        {
            var list = new List<LookItem>();
            string dir = Sys.Windows + @"\Web\Wallpaper";
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.GetFiles(dir, "*.jpg", SearchOption.AllDirectories).Take(20))
                try { list.Add(new LookItem { Name = "Windows", File = f, Previews = new List<ImageSource> { Thumb(f, 340) } }); } catch (Exception) { }
            return list;
        }
        public static ImageSource Thumb(string file, int width)
        {
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreImageCache; b.DecodePixelWidth = width; b.UriSource = new Uri(file); b.EndInit(); b.Freeze();
            return b;
        }

        // ---------- Cursores ----------
        public static readonly string[] Roles = { "Arrow", "Help", "AppStarting", "Wait", "Crosshair", "IBeam", "NWPen", "No", "SizeNS", "SizeWE",
            "SizeNWSE", "SizeNESW", "SizeAll", "UpArrow", "Hand", "Pin", "Person" };

        static readonly string[,] CursorWords = {
            { "nwse|dgn1|diagonal\\w*1", "SizeNWSE" }, { "nesw|dgn2|diagonal\\w*2", "SizeNESW" }, { "help|ayuda", "Help" },
            { "appstart|work|background|segundoplano", "AppStarting" }, { "busy|wait|ocupado|espera", "Wait" }, { "cross|precision|cruz", "Crosshair" },
            { "beam|text", "IBeam" }, { "handwrit|nwpen|^pen$|lapiz|escritura", "NWPen" }, { "unavail|nodisponible|forbid|notallowed|prohib|^no$", "No" },
            { "vert|sizens|^ns$", "SizeNS" }, { "horiz|horz|sizewe|^ew$|^we$", "SizeWE" }, { "move|sizeall|mover", "SizeAll" }, { "alter|uparrow|^up$", "UpArrow" },
            { "link|hand|vinculo|enlace|mano", "Hand" }, { "^pin$|location|ubicacion", "Pin" }, { "person", "Person" }, { "arrow|normal|pointer|flecha|default|select", "Arrow" } };

        public static string CursorRole(string word)
        {
            string n = LeftoverScanner.Norm(word);
            for (int i = 0; i < CursorWords.GetLength(0); i++) if (Regex.IsMatch(n, CursorWords[i, 0])) return CursorWords[i, 1];
            return null;
        }

        public static List<LookItem> WindowsCursors()
        {
            var list = new List<LookItem>();
            using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Control Panel\Cursors\Schemes"))
            {
                if (k == null) return list;
                foreach (var n in new[] { "Windows Aero", "Windows Aero L", "Windows Black", "Windows Black (large)", "Windows Inverted", "Windows Inverted (large)" })
                {
                    var v = k.GetValue(n) as string; if (v == null) continue;
                    var parts = v.Split(','); var map = new Dictionary<string, string>();
                    for (int i = 0; i < Roles.Length; i++) map[Roles[i]] = i < parts.Length ? parts[i].Trim() : "";
                    string name = n.Replace("Windows Aero L", "Windows grande").Replace("Windows Aero", "Windows clásico").Replace("Windows Black", "Negro")
                        .Replace("Windows Inverted", "Invertido").Replace(" (large)", " grande");
                    list.Add(CursorItem(name, map));
                }
            }
            return list;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr inst, string name, uint type, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr h);

        public static ImageSource CursorPreview(string file)
        {
            IntPtr h = LoadImage(IntPtr.Zero, Environment.ExpandEnvironmentVariables(file), 2, 48, 48, 0x10);
            if (h == IntPtr.Zero) return null;
            try { var b = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; }
            catch (Exception) { return null; }
            finally { DestroyCursor(h); }
        }
        static LookItem CursorItem(string name, Dictionary<string, string> map)
        {
            var shown = new[] { "Arrow", "Hand", "SizeAll" }.Where(r => map.ContainsKey(r) && map[r] != "").Select(r => CursorPreview(map[r])).Where(i => i != null).ToList();
            return new LookItem { Name = name, Values = map, Previews = shown };
        }

        // Lo que un pack no incluye se completa con los cursores normales de Windows.
        static Dictionary<string, string> Complete(Dictionary<string, string> map)
        {
            string c = Sys.Windows + @"\Cursors\aero_";
            var d = new Dictionary<string, string> { { "Arrow", "arrow.cur" }, { "Help", "helpsel.cur" }, { "AppStarting", "working.ani" }, { "Wait", "busy.ani" }, { "NWPen", "pen.cur" },
                { "No", "unavail.cur" }, { "SizeNS", "ns.cur" }, { "SizeWE", "ew.cur" }, { "SizeNWSE", "nwse.cur" }, { "SizeNESW", "nesw.cur" }, { "SizeAll", "move.cur" },
                { "UpArrow", "up.cur" }, { "Hand", "link.cur" }, { "Pin", "pin.cur" }, { "Person", "person.cur" } };
            return Roles.ToDictionary(r => r, r => map.ContainsKey(r) ? map[r] : d.ContainsKey(r) && File.Exists(c + d[r]) ? c + d[r] : "");
        }

        public LookItem DrawnCursors(string name, Color fill, Color line)
        {
            string dir = Path.Combine(home, "cursores", "Brisa " + name);
            Directory.CreateDirectory(dir);
            var map = new Dictionary<string, string>();
            foreach (var s in Art.Cursors)
            {
                string f = Path.Combine(dir, s.Role + ".cur");
                if (!File.Exists(f)) Art.SaveCursor(s, fill, line, f);
                map[s.Role] = f;
            }
            return CursorItem(name, Complete(map));
        }

        // Lee un pack descargado: usa su .inf si lo trae y, si no, los nombres de los archivos.
        // El .inf solo se lee como texto; nunca se ejecuta.
        public LookItem ImportCursors(string folder)
        {
            var map = new Dictionary<string, string>();
            foreach (var inf in Directory.GetFiles(folder, "*.inf"))
                foreach (Match m in Regex.Matches(File.ReadAllText(inf), @"(?im)^\s*([\w ]+?)\s*=\s*""?([^""\r\n]+?\.(?:cur|ani))""?\s*$"))
                {
                    string role = m.Groups[1].Value.Trim().ToLowerInvariant() == "hand" ? "NWPen" : CursorRole(m.Groups[1].Value);
                    string file = Path.Combine(folder, Path.GetFileName(m.Groups[2].Value));
                    if (role != null && !map.ContainsKey(role) && File.Exists(file)) map[role] = file;
                }
            foreach (var f in Directory.GetFiles(folder).Where(f => Regex.IsMatch(f, @"(?i)\.(cur|ani)$")).OrderBy(f => f.Length))
            {
                string role = map.ContainsValue(f) ? null : CursorRole(Path.GetFileNameWithoutExtension(f));
                if (role != null && !map.ContainsKey(role)) map[role] = f;
            }
            if (!map.ContainsKey("Arrow")) throw new InvalidOperationException("No encontré el puntero principal en esa carpeta. Busco nombres como «arrow», «normal» o «flecha».");
            return CursorItem(Path.GetFileName(folder), Complete(Import("cursores", folder, map)));
        }

        // Packs de la tienda: cada archivo se llama como la función que cumple.
        public static LookItem StorePack(string name, string dir, bool cursors)
        {
            var map = Directory.GetFiles(dir).Where(f => Regex.IsMatch(f, cursors ? @"(?i)\.(cur|ani)$" : @"(?i)\.ico$")).ToDictionary(f => Path.GetFileNameWithoutExtension(f), f => f);
            if (cursors) return CursorItem(name, Complete(map));
            return new LookItem { Name = name, Values = map, Previews = new[] { "Equipo", "Carpeta", "Vacia", "Descargas", "Musica", "Documentos" }.Where(map.ContainsKey).Take(3).Select(k => Thumb(map[k], 64)).ToList() };
        }
        public static LookItem StorePhoto(string file)
        {
            return new LookItem { Name = Regex.Replace(Path.GetFileNameWithoutExtension(file), " [0-9a-f]{8}$", ""), File = file, Previews = new List<ImageSource> { Thumb(file, 340) } };
        }

        // Copia el pack para que siga funcionando aunque se borre la descarga.
        Dictionary<string, string> Import(string kind, string folder, Dictionary<string, string> map)
        {
            string dir = Path.Combine(home, kind, "Importado " + Path.GetFileName(folder.TrimEnd('\\')));
            Directory.CreateDirectory(dir);
            return map.ToDictionary(p => p.Key, p =>
            {
                string to = Path.Combine(dir, p.Key + Path.GetExtension(p.Value)); File.Copy(p.Value, to, true); return to;
            });
        }

        public void ApplyCursors(LookItem i)
        {
            foreach (var r in Roles) Write("cursor", CursorKey, r, i.Values.ContainsKey(r) ? i.Values[r] : "", RegistryValueKind.ExpandString);
            Write("cursor", CursorKey, "", "Brisa: " + i.Name, RegistryValueKind.String);
            Write("cursor", CursorKey, "Scheme Source", 1, RegistryValueKind.DWord);
            desktop.ReloadCursors();
        }
        public void RestoreCursors() { RestoreArea("cursor"); desktop.ReloadCursors(); }

        // ---------- Iconos del escritorio ----------
        const string Bin = "{645FF040-5081-101B-9F08-00AA002F954E}";
        static readonly Dictionary<string, string> IconIds = new Dictionary<string, string> {
            { "Equipo", "{20D04FE0-3AEA-1069-A2D8-08002B30309D}" }, { "Usuario", "{59031a47-3f72-44a7-89c5-5595fe6b30ee}" }, { "Red", "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}" } };

        static readonly string[,] IconWords = {
            { "network|^red$|globe", "Red" }, { "user|usuario|personal", "Usuario" }, { "computer|thispc|^pc$|equipo|mypc", "Equipo" }, { "download|descarga", "Descargas" },
            { "document", "Documentos" }, { "picture|image|imagen|photo|foto", "Imagenes" }, { "music", "Musica" }, { "video|movie", "Videos" }, { "desktop|escritorio", "Escritorio" },
            { "drive|disk|disco|hdd|ssd", "Disco" }, { "folder|carpeta|directory", "Carpeta" } };

        public static string IconRole(string word)
        {
            string n = LeftoverScanner.Norm(word);
            if (Regex.IsMatch(n, "recycle|papelera|trash|^bin")) return Regex.IsMatch(n, "full|llena") ? "Llena" : "Vacia";
            for (int i = 0; i < IconWords.GetLength(0); i++) if (Regex.IsMatch(n, IconWords[i, 0])) return IconWords[i, 1];
            return null;
        }

        public LookItem DrawnIcons(string name, Color a, Color b)
        {
            string dir = Path.Combine(home, "iconos", "Pack " + name);
            Directory.CreateDirectory(dir);
            var map = new Dictionary<string, string>();
            foreach (var i in Art.Icons)
            {
                string f = Path.Combine(dir, i.Key + ".ico");
                if (!File.Exists(f)) Art.SaveIcon(i.Value, a, b, f);
                map[i.Key] = f;
            }
            return new LookItem { Name = name, Values = map, Tint = new[] { a, b }, Previews = new[] { "Equipo", "Carpeta", "Llena" }.Select(k => Art.RenderIcon(Art.Icons[k], a, b, 64)).ToList<ImageSource>() };
        }

        public LookItem ImportIcons(string folder)
        {
            var map = new Dictionary<string, string>();
            foreach (var f in Directory.GetFiles(folder, "*.ico").OrderBy(f => f.Length))
            {
                string r = IconRole(Path.GetFileNameWithoutExtension(f));
                if (r != null && !map.ContainsKey(r)) map[r] = f;
            }
            if (map.Count == 0) throw new InvalidOperationException("No encontré iconos conocidos en esa carpeta. Busco archivos .ico con nombres como «computer», «folder», «downloads» o «recycle full».");
            map = Import("iconos", folder, map);
            return new LookItem { Name = Path.GetFileName(folder), Values = map, Previews = map.Values.Take(3).Select(f => Thumb(f, 64)).ToList() };
        }

        // Qué se puede cambiar además de los iconos del sistema. Las pruebas ponen aquí rutas falsas.
        public Dictionary<string, string> Folders = new Dictionary<string, string> {
            { "Escritorio", Sys.Dir(Environment.SpecialFolder.DesktopDirectory) }, { "Descargas", ShellFiles.Downloads() }, { "Documentos", Sys.Dir(Environment.SpecialFolder.MyDocuments) },
            { "Imagenes", Sys.Dir(Environment.SpecialFolder.MyPictures) }, { "Musica", Sys.Dir(Environment.SpecialFolder.MyMusic) }, { "Videos", Sys.Dir(Environment.SpecialFolder.MyVideos) } };
        public List<string> ShortcutDirs = new List<string> { Sys.Dir(Environment.SpecialFolder.DesktopDirectory), Sys.Dir(Environment.SpecialFolder.CommonDesktopDirectory) };
        const string Explorer = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\";

        // Devuelve lo que conviene contarle a la persona, o "" si no hay nada especial.
        public string ApplyIcons(LookItem i, bool folders, bool shortcuts, bool pc)
        {
            var e = RegistryValueKind.ExpandString; var notes = new List<string>();
            foreach (var p in IconIds) if (i.Values.ContainsKey(p.Key)) Write("iconos", IconKey + p.Value + @"\DefaultIcon", "", i.Values[p.Key] + ",0", e);
            string empty, full, icon;
            i.Values.TryGetValue("Vacia", out empty); i.Values.TryGetValue("Llena", out full);
            if ((empty ?? full) != null)
            {
                long bytes; int items; RecycleBin.Query(out bytes, out items);
                string path = IconKey + Bin + @"\DefaultIcon";
                Write("iconos", path, "empty", (empty ?? full) + ",0", e);
                Write("iconos", path, "full", (full ?? empty) + ",0", e);
                Write("iconos", path, "", (items > 0 ? full ?? empty : empty ?? full) + ",0", e);
            }
            if (folders)
                foreach (var f in Folders)
                    if (i.Values.TryGetValue(f.Key, out icon) || i.Values.TryGetValue("Carpeta", out icon)) SetFolderIcon(f.Value, icon);
            if (shortcuts && i.Tint != null)
            {
                int denied = SetShortcutIcons(i);
                if (denied > 0) notes.Add(Fmt.Count(denied, "acceso directo es", "accesos directos son") + " de todos los usuarios: abre Brisa como administrador para cambiarlos.");
            }
            else if (shortcuts) notes.Add("Este pack no cambia los accesos directos.");
            if (pc)
            {
                if (i.Values.TryGetValue("Carpeta", out icon))
                    foreach (var n in new[] { "3", "4" }) Write("equipo", Explorer + "Shell Icons", n, icon + ",0", RegistryValueKind.String);
                if (i.Values.TryGetValue("Disco", out icon))
                    foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
                        Write("equipo", Explorer + @"DriveIcons\" + d.Name[0] + @"\DefaultIcon", "", icon, RegistryValueKind.String);
                notes.Add("Las carpetas pueden tardar en cambiar. Si no lo ves, reinicia el Explorador.");
            }
            desktop.RefreshIcons();
            return string.Join(" ", notes);
        }

        void SetFolderIcon(string dir, string icon)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            string ini = Path.Combine(dir, "desktop.ini"), id = "look|carpetas|" + dir;
            byte[] old = File.Exists(ini) ? File.ReadAllBytes(ini) : null;
            var info = new DirectoryInfo(dir); bool ro = (info.Attributes & FileAttributes.ReadOnly) != 0;
            if (!store.Has(id)) store.Set(id, (ro ? "1" : "0") + (old == null ? "-" : Convert.ToBase64String(old)));
            ShellFiles.WriteKeepingAttributes(ini, ShellFiles.EditIni(old, ".ShellClassInfo", new[] { "IconResource=" + icon + ",0" }), FileAttributes.Hidden | FileAttributes.System);
            // Windows solo lee desktop.ini en carpetas con este atributo; no impide escribir en ellas.
            if (!ro) info.Attributes |= FileAttributes.ReadOnly;
        }

        static string Id(string path)
        {
            using (var h = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(path.ToLowerInvariant()))).Replace("-", "").Substring(0, 12);
        }

        int SetShortcutIcons(LookItem pack)
        {
            int denied = 0;
            string dir = Path.Combine(home, "iconos", "Accesos " + pack.Name), originals = Path.Combine(home, "iconos", "originales");
            Directory.CreateDirectory(dir); Directory.CreateDirectory(originals);
            foreach (var f in ShortcutDirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d)).Where(ShellFiles.IsShortcut))
            {
                string id = "look|atajos|" + f, png = Path.Combine(originals, Id(f) + ".png"), ico = Path.Combine(dir, Id(f) + ".ico");
                try
                {
                    bool ours = ShellFiles.GetIcon(f).StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase);
                    if (!ours || !File.Exists(png))
                    {
                        // Es la primera vez, o el programa se reinstaló y el acceso directo es nuevo.
                        if (ours) continue;
                        using (File.Open(f, FileMode.Open, FileAccess.ReadWrite)) { }
                        var img = ShellFiles.Image(f);
                        if (img == null) continue;
                        Art.SavePng(img, png);
                        store.Set(id, Convert.ToBase64String(File.ReadAllBytes(f)));
                    }
                    Art.SaveApp((BitmapSource)Thumb(png, 0), pack.Tint[0], pack.Tint[1], ico);
                    ShellFiles.SetIcon(f, ico);
                }
                catch (UnauthorizedAccessException) { denied++; }
                catch (IOException) { }
                catch (COMException) { }
            }
            return denied;
        }

        public bool IconsChanged { get { return new[] { "iconos", "equipo", "carpetas", "atajos" }.Any(Changed); } }

        public void RestoreIcons()
        {
            var failed = new List<string>();
            RestoreArea("iconos");
            foreach (var id in store.Keys("look|carpetas|"))
            {
                string dir = id.Substring("look|carpetas|".Length), ini = Path.Combine(dir, "desktop.ini"), saved = store.Get(id);
                try
                {
                    if (Directory.Exists(dir))
                    {
                        if (saved.Substring(1) != "-") ShellFiles.WriteKeepingAttributes(ini, Convert.FromBase64String(saved.Substring(1)), FileAttributes.Hidden | FileAttributes.System);
                        else if (File.Exists(ini)) { File.SetAttributes(ini, FileAttributes.Normal); File.Delete(ini); }
                        if (saved[0] == '0') new DirectoryInfo(dir).Attributes &= ~FileAttributes.ReadOnly;
                    }
                    store.Remove(id);
                }
                catch (UnauthorizedAccessException) { failed.Add(dir); }
                catch (IOException) { failed.Add(dir); }
            }
            foreach (var id in store.Keys("look|atajos|"))
            {
                string f = id.Substring("look|atajos|".Length);
                try
                {
                    // Si el acceso directo ya no lleva nuestro icono, alguien lo cambió después: se respeta.
                    if (File.Exists(f) && ShellFiles.GetIcon(f).StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase)) File.WriteAllBytes(f, Convert.FromBase64String(store.Get(id)));
                    store.Remove(id);
                }
                catch (UnauthorizedAccessException) { failed.Add(f); }
                catch (IOException) { failed.Add(f); }
                catch (COMException) { failed.Add(f); }
            }
            if (Changed("equipo"))
            {
                if (Sys.IsAdmin || root != "") RestoreArea("equipo"); else failed.Add("Carpetas y discos de todo el equipo");
            }
            desktop.RefreshIcons();
            if (failed.Count > 0) throw new InvalidOperationException("Para recuperar esto, abre Brisa como administrador:\n" + string.Join("\n", failed));
        }

        // ---------- Colores de Windows ----------
        public bool Get(string name)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(root + ThemeKey)) { object v = k == null ? null : k.GetValue(name); return !(v is int) || (int)v != 0; }
        }
        public void SetDark(bool dark)
        {
            foreach (var n in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }) Write("color", ThemeKey, n, dark ? 0 : 1, RegistryValueKind.DWord);
            desktop.ThemeChanged();
        }
        public void SetTransparency(bool on) { Write("color", ThemeKey, "EnableTransparency", on ? 1 : 0, RegistryValueKind.DWord); desktop.ThemeChanged(); }
        public void RestoreColors() { RestoreArea("color"); desktop.ThemeChanged(); }
    }

    // Abierta desde una aplicación de la Store, Windows puede guardar los cambios en una copia aislada de esa aplicación.
    public static class Launch
    {
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr[] info, int size, out int got);
        public static bool InsideStoreApp()
        {
            try
            {
                var info = new IntPtr[6]; int got;
                using (var me = Process.GetCurrentProcess())
                {
                    if (NtQueryInformationProcess(me.Handle, 0, info, IntPtr.Size * 6, out got) != 0) return false;
                    using (var parent = Process.GetProcessById(info[5].ToInt32()))
                        return parent.StartTime <= me.StartTime && parent.MainModule.FileName.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (Exception) { return false; }   // el proceso padre ya se cerró o no se puede leer
        }
    }
}
