using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Brisa
{
    // Un archivo o carpeta del árbol de restos. Los hijos se leen al desplegar.
    public class LeftoverNode : Notify
    {
        static readonly LeftoverNode Loading = new LeftoverNode { Name = "Leyendo…" };

        public string Path { get; private set; }
        public string Name { get; set; }
        public string Reason { get; set; }
        public bool IsFolder { get; private set; }
        public long Size;
        public LeftoverNode Parent;
        public ObservableCollection<LeftoverNode> Children { get; private set; }
        public Action Changed;
        bool loaded, expanded;
        bool? check = false;

        LeftoverNode() { Children = new ObservableCollection<LeftoverNode>(); }

        // Solo hace trabajo de disco: se puede llamar fuera del hilo de la interfaz.
        public static LeftoverNode Create(string path, LeftoverNode parent)
        {
            var n = new LeftoverNode { Path = path, Name = System.IO.Path.GetFileName(path), Parent = parent };
            var attr = File.GetAttributes(path);
            bool link = (attr & FileAttributes.ReparsePoint) != 0;
            n.IsFolder = (attr & FileAttributes.Directory) != 0;
            n.Size = link ? 0 : n.IsFolder ? Measure(new DirectoryInfo(path)) : new FileInfo(path).Length;
            // Un enlace no se despliega: lo que hay detrás no pertenece al programa.
            if (n.IsFolder && !link && Directory.EnumerateFileSystemEntries(path).Any()) n.Children.Add(Loading);
            return n;
        }

        static long Measure(DirectoryInfo d)
        {
            long total = 0;
            try
            {
                foreach (var i in d.GetFileSystemInfos())
                {
                    if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var f = i as FileInfo;
                    total += f != null ? f.Length : Measure((DirectoryInfo)i);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return total;
        }

        public string Glyph { get { return IsFolder ? "\uE8B7" : "\uE8A5"; } }
        public string SizeText { get { return Path == null ? "" : Fmt.Size(Size); } }
        public bool Real { get { return Path != null; } }

        public bool IsExpanded
        {
            get { return expanded; }
            set { expanded = value; Raise("IsExpanded"); if (value) { var t = Load(); } }
        }

        public async Task Load()
        {
            if (loaded || !Children.Contains(Loading)) return;
            loaded = true;
            var items = await Task.Run(() =>
            {
                var list = new List<LeftoverNode>();
                try
                {
                    foreach (var p in Directory.GetFileSystemEntries(Path))
                        try { list.Add(Create(p, this)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return list.OrderByDescending(n => n.IsFolder).ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            });
            Children.Clear();
            foreach (var n in items) { n.check = check == true; Children.Add(n); }
        }

        public bool? Checked
        {
            get { return check; }
            set
            {
                SetDown(value == true);
                for (var p = Parent; p != null; p = p.Parent)
                {
                    bool all = p.Children.All(c => c.check == true), none = p.Children.All(c => c.check == false);
                    p.check = all ? true : none ? (bool?)false : null;
                    p.Raise("Checked");
                }
                var root = this; while (root.Parent != null) root = root.Parent;
                if (root.Changed != null) root.Changed();
            }
        }
        void SetDown(bool on)
        {
            check = on; Raise("Checked");
            foreach (var c in Children) if (c != Loading) c.SetDown(on);
        }

        // Lo marcado, usando la carpeta completa solo si todo su contenido está marcado.
        public IEnumerable<LeftoverNode> Chosen()
        {
            if (check == true) return new[] { this };
            if (check == false) return new LeftoverNode[0];
            return Children.Where(c => c != Loading).SelectMany(c => c.Chosen());
        }
    }

    public class LeftoverScanner
    {
        public List<string> ProgramBases = new List<string>();  // aquí solo hay programas
        public List<string> DataBases = new List<string>();     // aquí puede haber datos del usuario
        public List<string> ShortcutBases = new List<string>();
        public List<InstalledProgram> Others = new List<InstalledProgram>();
        public List<string> Running = new List<string>();

        public static LeftoverScanner ForThisPc(InstalledProgram removed)
        {
            string profile = Sys.Dir(Environment.SpecialFolder.UserProfile);
            var s = new LeftoverScanner();
            s.ProgramBases.AddRange(new[] { Sys.Dir(Environment.SpecialFolder.ProgramFiles), Sys.Dir(Environment.SpecialFolder.ProgramFilesX86), Sys.Local + @"\Programs" });
            s.DataBases.AddRange(new[] { Sys.Roaming, Sys.Local, profile + @"\AppData\LocalLow", Sys.ProgramData });
            s.ShortcutBases.AddRange(new[] {
                Sys.Dir(Environment.SpecialFolder.StartMenu), Sys.Dir(Environment.SpecialFolder.CommonStartMenu),
                Sys.Dir(Environment.SpecialFolder.DesktopDirectory), Sys.Dir(Environment.SpecialFolder.CommonDesktopDirectory),
                Sys.Roaming + @"\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar" });
            s.Others = ProgramCatalog.ReadAll(true).Where(o => o.RegistryId != removed.RegistryId).ToList();
            foreach (var p in Process.GetProcesses())
                using (p) try { s.Running.Add(p.MainModule.FileName); } catch { }
            return s;
        }

        // ---------- Nombres ----------
        static readonly HashSet<string> Generic = new HashSet<string> {
            "microsoft", "windows", "program", "programs", "programfiles", "commonfiles", "packages", "packagecache", "temp", "cache", "data",
            "setup", "install", "installer", "uninstall", "uninstaller", "unins000", "update", "updater", "launcher", "client", "server", "service",
            "application", "applications", "main", "start", "helper", "tools", "driver", "drivers", "game", "games", "common", "system", "users",
            "public", "default", "local", "roaming", "desktop", "documents", "downloads", "msiexec", "rundll32", "steam", "steamapps", "icon", "logo",
            "library", "resources", "config", "settings", "startmenu", "history", "crashdumps", "comms", "publishers", "connecteddevicesplatform" };

        public static string Norm(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            string t = Regex.Replace(sb.ToString(), @"\([^)]*\)", " ");
            t = Regex.Replace(t, @"\bv?\d+(\.\d+)+\S*|\b(x64|x86|64-?bits?|32-?bits?|version)\b", " ");
            return Regex.Replace(t, @"[^\p{L}\p{Nd}]", "");
        }
        static string Company(string s)
        {
            return Norm(Regex.Replace(s ?? "", @"(?i)\b(inc|llc|ltd|limited|corp|corporation|company|co|gmbh|s\.?a|s\.?l|b\.?v|pbc|technologies|software|foundation|team|staff|the)\b\.?", " "));
        }

        static HashSet<string> Names(InstalledProgram p)
        {
            var set = new HashSet<string>();
            string name = Norm(p.Name), pub = Company(p.Publisher);
            set.Add(name);
            if (pub.Length >= 3 && name.StartsWith(pub)) set.Add(name.Substring(pub.Length));
            foreach (var d in InstallFolders(p)) set.Add(Norm(Path.GetFileName(d)));
            string icon = ProgramCatalog.IconPath(p.IconSource);
            if (icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) set.Add(Norm(SafeName(icon)));
            set.RemoveWhere(n => n.Length < 4 || Generic.Contains(n) || Regex.IsMatch(n, @"^(unins|setup|uninst)"));
            return set;
        }
        static string SafeName(string p) { try { return Path.GetFileNameWithoutExtension(p); } catch (ArgumentException) { return ""; } }

        // ---------- Rutas ----------
        static string Full(string p)
        {
            try { p = Environment.ExpandEnvironmentVariables(p ?? "").Trim('"', ' '); return p == "" || !Path.IsPathRooted(p) ? "" : Path.GetFullPath(p).TrimEnd('\\'); }
            catch (Exception) { return ""; }
        }
        static bool Inside(string path, string folder)
        {
            return (path + "\\").StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // Carpetas que el propio programa declaró en Windows.
        static IEnumerable<string> InstallFolders(InstalledProgram p)
        {
            string declared = Full(p.InstallDir);
            if (declared != "") return new[] { declared };
            var found = new List<string>();
            string exe, args;
            var files = new List<string> { ProgramCatalog.IconPath(p.IconSource) };
            // "steam.exe steam://uninstall/…" señala a Steam, no al juego.
            if (!p.IsMsi && !p.IsStore && !(p.Command ?? "").Contains("://") && ProgramCatalog.Split(p.Command ?? "", File.Exists, out exe, out args)) files.Add(exe);
            foreach (var f in files)
            {
                string full = Full(f);
                if (full != "" && Path.GetExtension(full) != "") found.Add(Path.GetDirectoryName(full));
            }
            return found.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsSafe(string path)
        {
            if (!FileSweeper.IsSafeRoot(path) || Inside(path, Sys.Windows)) return false;
            string profile = Sys.Dir(Environment.SpecialFolder.UserProfile);
            foreach (var d in new[] { "Downloads", "OneDrive", "Documents", "Desktop", "Pictures", "Videos", "Music", "Contacts", "Favorites", "Links", "Searches", "Saved Games", "AppData" })
                if (string.Equals(path, profile + "\\" + d, StringComparison.OrdinalIgnoreCase)) return false;
            // Carpetas compartidas por muchos programas.
            var parts = path.Split('\\');
            string leaf = Norm(parts[parts.Length - 1]);
            if (leaf == "" || new[] { "microsoft", "windows", "packages", "programs", "commonfiles", "packagecache", "temp", "steamapps", "common" }.Contains(leaf)) return false;
            return !parts.Any(x => x.Equals("Common Files", StringComparison.OrdinalIgnoreCase) || x.Equals("Package Cache", StringComparison.OrdinalIgnoreCase)
                || x.Equals("InstallShield Installation Information", StringComparison.OrdinalIgnoreCase));
        }

        // ---------- Búsqueda ----------
        class Hit { public string Path, Reason; public bool Sure; }

        public List<LeftoverNode> Scan(InstalledProgram p)
        {
            var hits = new List<Hit>();
            if (p.IsStore)
            {
                var id = p.PackageFullName.Split('_');
                foreach (var b in DataBases) Add(hits, Path.Combine(b, "Packages", id[0] + "_" + id[id.Length - 1]), "Datos de la aplicación", false);
            }
            else
            {
                var names = Names(p);
                var taken = new HashSet<string>(Others.SelectMany(Names));
                string pub = Company(p.Publisher);
                bool onlyOne = !Others.Any(o => Company(o.Publisher) == pub);

                foreach (var d in InstallFolders(p))
                {
                    // Solo se marca sola si su nombre confirma que es de este programa.
                    var path = d.Split('\\'); string leaf = Norm(path[path.Length - 1]), up = path.Length > 3 ? Norm(path[path.Length - 2]) : "";
                    string full = Norm(p.Name);
                    bool sure = new[] { leaf, up }.Any(x => x.Length >= 4 && !Generic.Contains(x) && x != pub && (full.Contains(x) || x.Contains(full) && full.Length >= 4))
                        || (leaf == pub && onlyOne && full.Contains(leaf));
                    Add(hits, d, "Carpeta del programa", sure);
                }
                names.RemoveWhere(n => taken.Contains(n) || (n == pub && !onlyOne));
                foreach (var b in ProgramBases) Match(hits, b, names, pub, "Carpeta del programa", true);
                foreach (var b in DataBases) Match(hits, b, names, pub, "Datos y configuración", false);
                Shortcuts(hits, InstallFolders(p).Where(IsSafe).ToList());
            }

            // Si una carpeta ya está dentro de otra, basta con la de fuera.
            var final = hits.Where(h => !hits.Any(o => o != h && !o.Path.Equals(h.Path, StringComparison.OrdinalIgnoreCase) && Inside(h.Path, o.Path)))
                .GroupBy(h => h.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderByDescending(h => h.Sure).First());
            var nodes = new List<LeftoverNode>();
            foreach (var h in final)
            {
                try
                {
                    var n = LeftoverNode.Create(h.Path, null);
                    bool open = Running.Any(r => Inside(r, h.Path));
                    n.Name = h.Path; n.Reason = open ? h.Reason + ", en uso ahora" : h.Reason;
                    n.Checked = h.Sure && !open;
                    nodes.Add(n);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return nodes.OrderByDescending(n => n.Checked == true).ThenByDescending(n => n.Size).ToList();
        }

        void Add(List<Hit> hits, string path, string reason, bool sure)
        {
            path = Full(path);
            if (path == "" || !IsSafe(path) || !Directory.Exists(path)) return;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;
            if (ProgramBases.Concat(DataBases).Any(b => Inside(b, path))) return;
            // Otro programa instalado vive aquí dentro.
            if (Others.Any(o => Evidence(o).Any(e => Inside(e, path)))) return;
            hits.Add(new Hit { Path = path, Reason = reason, Sure = sure });
        }

        readonly Dictionary<InstalledProgram, List<string>> evidence = new Dictionary<InstalledProgram, List<string>>();
        List<string> Evidence(InstalledProgram o)
        {
            List<string> e;
            if (evidence.TryGetValue(o, out e)) return e;
            string exe, args;
            e = new List<string> { Full(o.InstallDir), Full(ProgramCatalog.IconPath(o.IconSource)) };
            if (!o.IsMsi && ProgramCatalog.Split(o.Command ?? "", File.Exists, out exe, out args)) e.Add(Full(exe));
            e.RemoveAll(x => x == "");
            return evidence[o] = e;
        }

        static string[] Folders(string d)
        {
            try { return Directory.Exists(d) ? Directory.GetDirectories(d) : new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
            catch (IOException) { return new string[0]; }
        }

        // Coincidencia exacta del nombre, nunca parcial: "Code" no debe arrastrar "CodeBlocks".
        void Match(List<Hit> hits, string root, HashSet<string> names, string pub, string reason, bool sure)
        {
            foreach (var d in Folders(root))
            {
                string n = Norm(Path.GetFileName(d));
                if (names.Contains(n)) Add(hits, d, reason, sure);
                else if (pub.Length >= 3 && n == pub)
                    foreach (var s in Folders(d)) if (names.Contains(Norm(Path.GetFileName(s)))) Add(hits, s, reason, sure);
            }
        }

        // Accesos directos que apuntan a la carpeta del programa y ya no llevan a ningún sitio.
        void Shortcuts(List<Hit> hits, List<string> folders)
        {
            if (folders.Count == 0) return;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            foreach (var f in ShortcutBases.SelectMany(b => Links(b)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string target = Full((string)shell.CreateShortcut(f).TargetPath);
                    if (target != "" && !File.Exists(target) && !Directory.Exists(target) && folders.Any(d => Inside(target, d)))
                        hits.Add(new Hit { Path = f, Reason = "Acceso directo roto", Sure = true });
                }
                catch (COMException) { }
            }
        }
        static IEnumerable<string> Links(string dir)
        {
            string[] files;
            try { files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.lnk") : new string[0]; } catch (Exception) { yield break; }
            foreach (var f in files) yield return f;
            foreach (var d in Folders(dir))
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0)
                    foreach (var f in Links(d)) yield return f;
        }
    }

    // Todo va a la papelera de reciclaje, para poder recuperarlo.
    public static class Recycler
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Operation
        {
            public IntPtr Hwnd; public uint Func; public string From; public string To; public ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] public bool Aborted; public IntPtr Map; public string Title;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref Operation op);

        // Deshacer + sin preguntas + silencioso + sin errores en pantalla, pero avisa si algo no cabe en la papelera.
        const ushort Flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000;

        public static bool Exists(string p) { return File.Exists(p) || Directory.Exists(p); }
        static bool Allowed(string p)
        {
            return (p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(p)) || LeftoverScanner.IsSafe(p);
        }

        static void Send(IEnumerable<string> paths)
        {
            var op = new Operation { Func = 3, From = string.Join("\0", paths) + "\0\0", Flags = Flags };
            SHFileOperation(ref op);
        }

        // Devuelve lo que no se pudo quitar.
        public static List<string> Recycle(IEnumerable<string> paths)
        {
            var all = paths.ToList();
            var todo = all.Where(p => Exists(p) && Allowed(p)).ToList();
            var t = new Thread(() =>
            {
                for (int i = 0; i < todo.Count; i += 100) Send(todo.Skip(i).Take(100));
                // Un archivo bloqueado puede detener el lote: el resto se intenta de uno en uno.
                foreach (var p in todo.Where(Exists)) Send(new[] { p });
            });
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            return all.Where(Exists).ToList();
        }

        public static bool NeedsAdmin(string p)
        {
            return !Sys.IsAdmin && new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.CommonDesktopDirectory }.Any(f => p.StartsWith(Sys.Dir(f) + "\\", StringComparison.OrdinalIgnoreCase));
        }

        static string Hash(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", ""); }

        // Pide permiso una sola vez y repite el trabajo en un proceso elevado que solo hace esto.
        public static void RecycleElevated(List<string> paths)
        {
            string list = Path.GetTempFileName();
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(string.Join("\n", paths));
                File.WriteAllBytes(list, data);
                var si = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--papelera \"" + list + "\" " + Hash(data)) { UseShellExecute = true, Verb = "runas" };
                using (var p = Process.Start(si)) p.WaitForExit();
            }
            finally { File.Delete(list); }
        }

        // La huella impide que otro programa cambie la lista entre el permiso y el borrado.
        public static int Helper(string list, string hash)
        {
            byte[] data = File.ReadAllBytes(list);
            if (!string.Equals(Hash(data), hash, StringComparison.OrdinalIgnoreCase)) return 2;
            return Recycle(Encoding.UTF8.GetString(data).Split('\n')).Count == 0 ? 0 : 1;
        }
    }
}
