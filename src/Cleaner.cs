using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;

namespace Brisa
{
    public class CleanTarget
    {
        public string Root;
        public string Pattern = "*";
        public bool Recursive = true;
        public TimeSpan MinAge = TimeSpan.Zero;
        // Cada carpeta de primer nivel se borra completa o no se toca: si algo de
        // dentro es reciente o está en uso, puede pertenecer a un programa abierto.
        public bool WholeEntries;
    }

    public class CleanResult { public long Freed; public int Deleted; public int Skipped; public string Note; }

    public static class FileSweeper
    {
        // Última barrera: ninguna definición equivocada puede apuntar a una carpeta importante.
        public static bool IsSafeRoot(string path)
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return false;
            string full = Path.GetFullPath(path).TrimEnd('\\');
            if (full.Split('\\').Length < 3) return false;
            var f = new[] {
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.Windows, Environment.SpecialFolder.System };
            foreach (var x in f)
            {
                string p = Environment.GetFolderPath(x);
                // Ni la carpeta protegida ni ninguna que la contenga.
                if (p.Length > 0 && (p + "\\").StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            }
            var personal = new[] {
                Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic };
            foreach (var x in personal)
            {
                string p = Environment.GetFolderPath(x);
                if (p.Length == 0) continue;
                if ((p + "\\").StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase)) return false;
                if ((full + "\\").StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        static bool IsLink(FileSystemInfo i) { return (i.Attributes & FileAttributes.ReparsePoint) != 0; }

        static bool Recent(FileSystemInfo i, TimeSpan age)
        {
            if (age == TimeSpan.Zero) return false;
            DateTime t = i.LastWriteTimeUtc > i.CreationTimeUtc ? i.LastWriteTimeUtc : i.CreationTimeUtc;
            return DateTime.UtcNow - t < age;
        }

        static bool InUse(FileInfo f)
        {
            try
            {
                var access = f.IsReadOnly ? FileAccess.Read : FileAccess.ReadWrite;
                using (new FileStream(f.FullName, FileMode.Open, access, FileShare.None)) return false;
            }
            catch { return true; }
        }

        static FileSystemInfo[] List(DirectoryInfo d)
        {
            try { return d.GetFileSystemInfos(); } catch { return null; }
        }

        // Reúne los archivos de una carpeta sin seguir nunca enlaces. Devuelve false si algo no se pudo leer
        // o si aparece un enlace: en modo "todo o nada" eso basta para dejar la carpeta intacta.
        static bool Collect(DirectoryInfo dir, List<FileInfo> files, List<DirectoryInfo> dirs)
        {
            var items = List(dir);
            if (items == null) return false;
            bool ok = true;
            foreach (var i in items)
            {
                if (IsLink(i)) { ok = false; continue; }
                var sub = i as DirectoryInfo;
                if (sub != null) { if (!Collect(sub, files, dirs)) ok = false; dirs.Add(sub); }
                else files.Add((FileInfo)i);
            }
            return ok;
        }

        public static CleanResult Sweep(CleanTarget t, bool delete)
        {
            var r = new CleanResult();
            if (!IsSafeRoot(t.Root)) return r;
            var root = new DirectoryInfo(t.Root);
            if (!root.Exists || IsLink(root)) return r;

            if (t.WholeEntries)
            {
                var items = List(root);
                if (items == null) return r;
                foreach (var i in items)
                {
                    if (IsLink(i)) continue;
                    var files = new List<FileInfo>(); var dirs = new List<DirectoryInfo>();
                    var d = i as DirectoryInfo;
                    if (d == null) files.Add((FileInfo)i);
                    else { if (!Collect(d, files, dirs)) continue; dirs.Add(d); }
                    if (files.Any(f => Recent(f, t.MinAge)) || dirs.Any(x => Recent(x, t.MinAge))) continue;
                    if (delete && files.Any(InUse)) { r.Skipped += files.Count; continue; }
                    foreach (var f in files) Take(f, delete, r);
                    if (delete) foreach (var x in dirs) RemoveEmpty(x);
                }
                return r;
            }

            var all = new List<FileInfo>(); var folders = new List<DirectoryInfo>();
            if (t.Recursive) Collect(root, all, folders);
            else
            {
                try { all.AddRange(root.GetFiles(t.Pattern).Where(f => !IsLink(f))); } catch { }
            }
            foreach (var f in all) if (!Recent(f, t.MinAge)) Take(f, delete, r);
            if (delete) foreach (var x in folders) RemoveEmpty(x);
            return r;
        }

        static void Take(FileInfo f, bool delete, CleanResult r)
        {
            long len = 0;
            try
            {
                len = f.Length;
                if (delete)
                {
                    if (f.IsReadOnly) f.IsReadOnly = false;
                    f.Delete();
                }
                r.Freed += len; r.Deleted++;
            }
            catch { r.Skipped++; }
        }

        static void RemoveEmpty(DirectoryInfo d)
        {
            // Delete(false) falla si queda algo dentro, que es justo lo que queremos.
            try { d.Delete(false); } catch { }
        }
    }

    public class CleanCategory : Notify
    {
        public string Id { get; set; }
        public string Group { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public bool NeedsAdmin { get; set; }
        public string App;            // nombre visible del programa que debe estar cerrado
        public string[] Processes = new string[0];
        public string StopService;    // servicio que se pausa mientras se limpia
        public bool IsRecycleBin;
        public List<CleanTarget> Targets = new List<CleanTarget>();

        bool selected;
        public bool Selected
        {
            get { return selected && Allowed; }
            set { selected = value; Raise("Selected"); }
        }
        public bool Allowed { get { return !NeedsAdmin || Sys.IsAdmin; } }
        public bool Scanned;
        public long Size;
        public int Files;

        public string Status
        {
            get
            {
                if (!Allowed) return "Requiere administrador";
                if (!Scanned) return "Sin analizar";
                return Files == 0 ? "Vacío" : Fmt.Size(Size);
            }
        }
        public string Detail
        {
            get
            {
                if (!Allowed || !Scanned || Files == 0) return "";
                return Blocked ? "Cierra " + App + " primero" : Fmt.Count(Files, "archivo", "archivos");
            }
        }
        public bool Blocked { get; set; }

        public bool Exists { get { return IsRecycleBin || Targets.Any(t => Directory.Exists(t.Root)) || (NeedsAdmin && !Sys.IsAdmin); } }

        public void Scan()
        {
            if (!Allowed) return;
            long size = 0; int files = 0;
            if (IsRecycleBin) RecycleBin.Query(out size, out files);
            else foreach (var t in Targets) { var r = FileSweeper.Sweep(t, false); size += r.Freed; files += r.Deleted; }
            Size = size; Files = files;
            Blocked = Processes.Any(Sys.IsRunning);
            Scanned = true;
        }

        public CleanResult Clean()
        {
            var total = new CleanResult();
            if (!Allowed) return total;
            if (IsRecycleBin)
            {
                long b; int n; RecycleBin.Query(out b, out n);
                if (n > 0 && RecycleBin.Empty()) { total.Freed = b; total.Deleted = n; }
                return total;
            }
            if (Processes.Any(Sys.IsRunning)) { total.Note = App + " está abierto y no se limpió"; return total; }

            ServiceController svc = null; bool restart = false;
            try
            {
                if (StopService != null)
                {
                    try
                    {
                        svc = new ServiceController(StopService);
                        if (svc.Status != ServiceControllerStatus.Stopped)
                        {
                            restart = true;
                            svc.Stop();
                            svc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                        }
                    }
                    catch { total.Note = Title + ": Windows lo está usando, inténtalo más tarde"; return total; }
                }
                foreach (var t in Targets)
                {
                    var r = FileSweeper.Sweep(t, true);
                    total.Freed += r.Freed; total.Deleted += r.Deleted; total.Skipped += r.Skipped;
                }
            }
            finally
            {
                if (svc != null)
                {
                    if (restart) try { svc.Refresh(); if (svc.Status == ServiceControllerStatus.Stopped) svc.Start(); } catch { }
                    svc.Dispose();
                }
            }
            return total;
        }
    }

    public static class CleanCatalog
    {
        const string Win = "Windows", Web = "Navegadores", Apps = "Aplicaciones", Dev = "Desarrollo";

        static CleanTarget T(string root) { return new CleanTarget { Root = root }; }
        static CleanTarget F(string root, string pattern) { return new CleanTarget { Root = root, Pattern = pattern, Recursive = false }; }

        static CleanCategory C(string id, string group, string title, string desc, bool on, params CleanTarget[] targets)
        {
            return new CleanCategory { Id = id, Group = group, Title = title, Description = desc, Selected = on, Targets = targets.ToList() };
        }
        static CleanCategory Admin(CleanCategory c, bool on) { c.NeedsAdmin = true; c.Selected = on; return c; }

        static readonly string[] ChromiumProfile = { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache" };
        static readonly string[] ChromiumShared = { "ShaderCache", "GrShaderCache", "GraphiteDawnCache" };

        static CleanCategory Chromium(string name, string process, string userData)
        {
            var c = C("web-" + process, Web, name, "Copias temporales de páginas. Conserva contraseñas, historial y sesiones.", true);
            c.App = name; c.Processes = new[] { process };
            if (!Directory.Exists(userData)) return c;
            var profiles = new List<string> { userData };
            try { profiles.AddRange(Directory.GetDirectories(userData).Where(d => File.Exists(Path.Combine(d, "Preferences")))); } catch { }
            foreach (var p in profiles) foreach (var s in ChromiumProfile) c.Targets.Add(T(Path.Combine(p, s)));
            foreach (var s in ChromiumShared) c.Targets.Add(T(Path.Combine(userData, s)));
            return c;
        }

        static CleanCategory Firefox()
        {
            var c = C("web-firefox", Web, "Firefox", "Copias temporales de páginas. Conserva contraseñas, historial y sesiones.", true);
            c.App = "Firefox"; c.Processes = new[] { "firefox" };
            string root = Path.Combine(Sys.Local, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(root))
                foreach (var p in Directory.GetDirectories(root))
                    foreach (var s in new[] { "cache2", "startupCache" }) c.Targets.Add(T(Path.Combine(p, s)));
            return c;
        }

        static CleanCategory Electron(string name, string process, string root, params string[] extra)
        {
            var c = C("app-" + process, Apps, name, "Caché interna. Se vuelve a crear al abrir la aplicación.", true);
            c.App = name; c.Processes = new[] { process };
            foreach (var s in new[] { "Cache", "Code Cache", "GPUCache" }.Concat(extra)) c.Targets.Add(T(Path.Combine(root, s)));
            return c;
        }

        public static List<CleanCategory> Build()
        {
            string L = Sys.Local, R = Sys.Roaming, W = Sys.Windows, P = Sys.ProgramData;
            var day = TimeSpan.FromDays(1);
            var list = new List<CleanCategory>();

            list.Add(C("temp", Win, "Archivos temporales", "Restos de instaladores y programas con más de un día. Lo que está en uso no se toca.", true,
                new CleanTarget { Root = L + @"\Temp", MinAge = day, WholeEntries = true }));
            list.Add(C("shader", Win, "Caché de gráficos", "Sombreadores de DirectX y de tu tarjeta gráfica. Los juegos pueden tardar más la primera vez.", true,
                T(L + @"\D3DSCache"), T(L + @"\NVIDIA\DXCache"), T(L + @"\NVIDIA\GLCache"), T(L + @"\AMD\DxCache"), T(L + @"\AMD\GLCache")));
            list.Add(C("dumps", Win, "Informes de error", "Volcados de memoria de programas que se cerraron de golpe.", true,
                T(L + @"\CrashDumps"), T(L + @"\Microsoft\Windows\WER\ReportArchive"), T(L + @"\Microsoft\Windows\WER\ReportQueue")));
            list.Add(C("thumbs", Win, "Miniaturas", "Vistas previas de fotos y videos. Windows las genera de nuevo al abrir carpetas.", false,
                F(L + @"\Microsoft\Windows\Explorer", "thumbcache_*.db")));
            var bin = C("bin", Win, "Papelera de reciclaje", "Vacía la papelera de todas las unidades. Revísala antes: no se puede recuperar.", false);
            bin.IsRecycleBin = true; list.Add(bin);

            list.Add(Admin(C("wintemp", Win, "Temporales del sistema", "Archivos que dejaron los servicios de Windows hace más de un día.", true,
                new CleanTarget { Root = W + @"\Temp", MinAge = day, WholeEntries = true }), true));
            var wu = Admin(C("wupdate", Win, "Descargas de Windows Update", "Instaladores ya descargados. Las actualizaciones siguen funcionando.", true,
                T(W + @"\SoftwareDistribution\Download")), true);
            wu.StopService = "wuauserv"; list.Add(wu);
            list.Add(Admin(C("delivery", Win, "Optimización de entrega", "Copias de actualizaciones que tu equipo guarda para compartir con otros.", true,
                T(W + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")), true));
            list.Add(Admin(C("sysdumps", Win, "Errores del sistema", "Informes y volcados de pantallazos azules. Consérvalos si investigas una falla.", false,
                T(P + @"\Microsoft\Windows\WER\ReportArchive"), T(P + @"\Microsoft\Windows\WER\ReportQueue"), T(W + @"\Minidump"), T(W + @"\LiveKernelReports")), false));

            list.Add(Chromium("Google Chrome", "chrome", L + @"\Google\Chrome\User Data"));
            list.Add(Chromium("Microsoft Edge", "msedge", L + @"\Microsoft\Edge\User Data"));
            list.Add(Chromium("Brave", "brave", L + @"\BraveSoftware\Brave-Browser\User Data"));
            list.Add(Chromium("Vivaldi", "vivaldi", L + @"\Vivaldi\User Data"));
            list.Add(Chromium("Opera", "opera", L + @"\Opera Software\Opera Stable"));
            list.Add(Firefox());

            list.Add(Electron("Discord", "Discord", R + @"\discord"));
            list.Add(Electron("Slack", "slack", R + @"\Slack"));
            list.Add(Electron("Visual Studio Code", "Code", R + @"\Code", "CachedData", "CachedExtensionVSIXs"));
            list.Add(Electron("Microsoft Teams", "ms-teams", L + @"\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\WV2Profile_tfw"));

            list.Add(C("npm", Dev, "npm", "Paquetes descargados. npm los baja otra vez cuando hagan falta.", false, T(L + @"\npm-cache\_cacache")));
            list.Add(C("pip", Dev, "pip", "Paquetes de Python descargados.", false, T(L + @"\pip\cache")));
            list.Add(C("yarn", Dev, "Yarn", "Paquetes descargados.", false, T(L + @"\Yarn\Cache")));
            list.Add(C("nuget", Dev, "NuGet", "Respuestas del catálogo. No borra los paquetes instalados.", false, T(L + @"\NuGet\v3-cache")));

            return list.Where(c => c.Exists).ToList();
        }
    }
}
