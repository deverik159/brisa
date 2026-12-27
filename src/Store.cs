using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Brisa
{
    public class StoreFile { public string Role, Url, Sha; public int Size; }

    // El sitio pide esperar antes de seguir (códigos 429 y 503).
    public class BusyException : InvalidOperationException
    {
        public readonly int Seconds;
        public BusyException(int seconds) : base("Ese sitio limita cuántas descargas se hacen seguidas. Inténtalo de nuevo en " + (seconds > 60 ? (seconds + 59) / 60 + " minutos." : "un momento.")) { Seconds = seconds; }
    }

    public class StoreItem : Notify
    {
        public string Id, Kind, Page;                   // Kind: fondo, cursor o icono
        public string Name { get; set; }
        public string Author { get; set; }
        public string License { get; set; }
        public List<StoreFile> Files = new List<StoreFile>();
        public string Thumb, Full;                      // solo en las fotos: miniatura y alta resolución
        ImageSource preview; bool working, installed;
        public ImageSource Preview { get { return preview; } set { preview = value; Raise("Preview"); } }
        public bool Working { get { return working; } set { working = value; Raise(""); } }
        public bool Installed { get { return installed; } set { installed = value; Raise(""); } }
        public bool Ready { get { return !working; } }
        public Stretch Fit { get { return Kind == "fondo" ? Stretch.UniformToFill : Stretch.None; } }
        public string Credit { get { return Author + "  ·  " + License; } }
        public string ActionText { get { return working ? "Descargando…" : installed ? "Usar" : "Instalar"; } }
        public string SizeText { get { return installed || Files.Count == 0 ? "" : Fmt.Size(Files.Sum(f => (long)f.Size)); } }
    }

    // Packs gratuitos con licencia abierta. Cada archivo se baja de la página de su autor y Brisa solo guarda
    // imágenes y cursores: nunca extrae ni ejecuta programas, scripts o archivos .inf.
    public static class Store
    {
        const int MB = 1024 * 1024;
        static readonly string[] Hosts = { "github.com", "raw.githubusercontent.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
            "commons.wikimedia.org", "upload.wikimedia.org", "thumb.wikimedia.org" };

        public static readonly string[][] Topics = { new[] { "Paisajes", "mountain landscape" }, new[] { "Bosques", "forest" }, new[] { "Mar", "beach OR coast" },
            new[] { "Espacio", "nebula OR galaxy" }, new[] { "Ciudades", "skyline OR cityscape" }, new[] { "Aves", "bird" } };

        // ---------- Descarga ----------
        // Sustituibles en las pruebas.
        public static Func<string, int, byte[]> Fetch = Patient, Once = Download;
        public static Action<int> Sleep = Thread.Sleep;

        // Respeta la espera que pide el sitio, como máximo tres veces. Si es larga, avisa en vez de esperar.
        static byte[] Patient(string url, int max)
        {
            for (int attempt = 0; ; attempt++)
                try { return Once(url, max); }
                catch (BusyException b) { if (attempt == 3 || b.Seconds > 15) throw; Sleep((Math.Max(1, b.Seconds) + attempt) * 1000); }
        }

        public static bool Allowed(string url)
        {
            Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == "" && Hosts.Contains(u.Host.ToLowerInvariant());
        }

        static byte[] Download(string url, int max)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            if (ServicePointManager.DefaultConnectionLimit < 6) ServicePointManager.DefaultConnectionLimit = 6;
            try
            {
                for (int hop = 0; hop < 5; hop++)
                {
                    // Cada redirección se comprueba también.
                    if (!Allowed(url)) throw new InvalidOperationException("La descarga apunta a un sitio que Brisa no reconoce.");
                    var r = (HttpWebRequest)WebRequest.Create(url);
                    r.UserAgent = "Brisa/" + Release.Current + " (Windows desktop app)"; r.AllowAutoRedirect = false; r.Timeout = 20000; r.ReadWriteTimeout = 20000;
                    using (var a = (HttpWebResponse)r.GetResponse())
                    {
                        if ((int)a.StatusCode >= 300 && (int)a.StatusCode < 400) { url = new Uri(new Uri(url), a.Headers["Location"]).AbsoluteUri; continue; }
                        if (a.ContentLength > max) throw new InvalidOperationException("El archivo es más grande de lo esperado.");
                        using (var s = a.GetResponseStream()) return ReadAll(s, max);
                    }
                }
            }
            catch (WebException ex)
            {
                using (var r = ex.Response as HttpWebResponse)
                {
                    int code = r == null ? 0 : (int)r.StatusCode, wait;
                    if (code == 429 || code == 503) throw new BusyException(int.TryParse(r.Headers["Retry-After"], out wait) ? wait : 5);
                    if (code == 404 || code == 410) throw new InvalidOperationException("Ese archivo ya no está en la página de su autor.");
                    throw new InvalidOperationException(code > 0 ? "El sitio respondió con el error " + code + ". Inténtalo más tarde." : "No se pudo descargar. Revisa tu conexión e inténtalo más tarde.");
                }
            }
            throw new InvalidOperationException("La descarga da demasiadas vueltas.");
        }

        static byte[] ReadAll(Stream s, int max)
        {
            using (var m = new MemoryStream())
            {
                var b = new byte[81920]; int n;
                while ((n = s.Read(b, 0, b.Length)) > 0) { if (m.Length + n > max) throw new InvalidOperationException("El archivo es más grande de lo esperado."); m.Write(b, 0, n); }
                return m.ToArray();
            }
        }

        static byte[] Verified(StoreFile f)
        {
            var data = Fetch(f.Url, f.Size);
            string sha; using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
            if (sha != f.Sha) throw new InvalidOperationException("El archivo no coincide con el que se revisó para la tienda. No se instaló nada.");
            return data;
        }

        // Mira el contenido, no el nombre.
        public static string TypeOf(byte[] b)
        {
            Func<int, string, bool> at = (i, s) => b.Length >= i + s.Length && Enumerable.Range(0, s.Length).All(k => b[i + k] == (byte)s[k]);
            if (at(0, "\u0089PNG\r\n")) return ".png";
            if (at(0, "\u00FF\u00D8\u00FF")) return ".jpg";
            if (at(0, "RIFF") && at(8, "ACON")) return ".ani";
            if (at(0, "\0\0\u0002\0")) return ".cur";
            if (at(0, "\0\0\u0001\0")) return ".ico";
            return null;
        }

        // ---------- Packs de cursores e iconos ----------
        public static List<StoreItem> Packs(string home)
        {
            var list = new List<StoreItem>(); var asm = Assembly.GetExecutingAssembly();
            using (var s = new StreamReader(asm.GetManifestResourceStream("tienda.txt")))
                for (string l; (l = s.ReadLine()) != null; )
                {
                    var c = l.TrimStart('#').Split('|');
                    if (l.StartsWith("#")) list.Add(new StoreItem { Id = c[0], Kind = c[1], Name = c[2], Author = c[3], License = c[4], Page = c[5] });
                    else if (c.Length == 4) list[list.Count - 1].Files.Add(new StoreFile { Role = c[0], Url = c[1], Sha = c[2], Size = int.Parse(c[3]) });
                }
            using (var s = asm.GetManifestResourceStream("tienda.png"))
                if (s != null)
                {
                    // Una fila por pack, en el mismo orden que el catálogo.
                    var sheet = new PngBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                    for (int i = 0; i < list.Count && (i + 1) * RowH <= sheet.PixelHeight; i++)
                    { var row = new CroppedBitmap(sheet, new System.Windows.Int32Rect(0, i * RowH, RowW, RowH)); row.Freeze(); list[i].Preview = row; }
                }
            foreach (var i in list) i.Installed = Directory.Exists(PackDir(home, i));
            return list;
        }
        public const int RowW = 204, RowH = 60;

        public static string PackDir(string home, StoreItem i) { return Path.Combine(home, "tienda", i.Id); }

        // Nombre del archivo en los packs de ful1e5 y para qué lo usa Windows.
        static readonly string[][] CursorFiles = {
            new[] { "Arrow", "pointer", "default" }, new[] { "Help", "help" }, new[] { "AppStarting", "work" }, new[] { "Wait", "busy" }, new[] { "Crosshair", "cross" },
            new[] { "IBeam", "text", "ibeam" }, new[] { "NWPen", "handwriting" }, new[] { "No", "unavailable", "unavailiable" }, new[] { "SizeNS", "vert", "vertical" },
            new[] { "SizeWE", "horz", "horizontal" }, new[] { "SizeNWSE", "dgn1", "dng1", "diagonal_1" }, new[] { "SizeNESW", "dgn2", "dng2", "diagonal_2" },
            new[] { "SizeAll", "move" }, new[] { "UpArrow", "alternate" }, new[] { "Hand", "link" }, new[] { "Pin", "pin" }, new[] { "Person", "person" } };

        // Se prepara en una carpeta aparte: si algo falla, no queda un pack a medias.
        public static string InstallPack(string home, StoreItem i)
        {
            string dir = PackDir(home, i), tmp = dir + ".nuevo";
            if (Directory.Exists(dir)) return dir;
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            try
            {
                if (i.Kind == "cursor") ExtractCursors(Verified(i.Files[0]), tmp);
                else
                    foreach (var f in i.Files)
                    {
                        var data = Verified(f); string type = TypeOf(data), to = Path.Combine(tmp, f.Role + ".ico");
                        if (type == ".ico") File.WriteAllBytes(to, data);
                        else if (type == ".png") Art.SavePicture(Decode(data, 0), to);
                        else throw new InvalidOperationException("El pack contiene un archivo que no es una imagen.");
                    }
                File.WriteAllText(Path.Combine(tmp, "creditos.txt"), i.Name + "\r\nAutor: " + i.Author + "\r\nLicencia: " + i.License + "\r\n" + i.Page + "\r\n");
                Directory.Move(tmp, dir);
            }
            catch { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); throw; }
            return dir;
        }

        public static void ExtractCursors(byte[] zip, string dir)
        {
            using (var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
                foreach (var e in z.Entries)
                {
                    var m = Regex.Match(e.FullName, @"(?i)(^|[/\\])[^/\\]*-Regular-Windows[/\\]([\w\-]+)\.(cur|ani)$");
                    if (!m.Success) continue;
                    var role = CursorFiles.FirstOrDefault(r => r.Skip(1).Contains(m.Groups[2].Value.ToLowerInvariant()));
                    if (role == null) continue;
                    byte[] data; using (var s = e.Open()) data = ReadAll(s, 8 * MB);
                    string type = TypeOf(data);
                    if (type != ".cur" && type != ".ani") throw new InvalidOperationException("El pack contiene un archivo que no es un cursor.");
                    // El nombre lo pone Brisa; el del zip nunca se usa como ruta.
                    File.WriteAllBytes(Path.Combine(dir, role[0] + type), data);
                }
            if (!File.Exists(Path.Combine(dir, "Arrow.cur")) && !File.Exists(Path.Combine(dir, "Arrow.ani"))) throw new InvalidOperationException("El pack no trae el puntero principal.");
        }

        static BitmapSource Decode(byte[] data, int width)
        {
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(data);
            if (width > 0) b.DecodePixelWidth = width;
            b.EndInit(); b.Freeze(); return b;
        }

        // ---------- Fotos destacadas de Wikimedia Commons ----------
        const string Api = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo&iiprop=url%7Csize%7Cextmetadata&iiextmetadatafilter=LicenseShortName%7CArtist&iiurlwidth=500";

        static Dictionary<string, object> Ask(string url)
        {
            for (int attempt = 0; ; attempt++)
            {
                var j = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 8 * MB }.DeserializeObject(System.Text.Encoding.UTF8.GetString(Fetch(url, 8 * MB)));
                if (!j.ContainsKey("error")) return j;
                if (attempt == 2) throw new InvalidOperationException("Wikimedia está ocupada ahora mismo. Inténtalo en un momento.");
                Sleep(1200 * (attempt + 1));
            }
        }

        static IEnumerable<Dictionary<string, object>> Pages(Dictionary<string, object> j)
        {
            if (!j.ContainsKey("query")) return new Dictionary<string, object>[0];
            return ((object[])((Dictionary<string, object>)j["query"])["pages"]).Cast<Dictionary<string, object>>().Where(p => p.ContainsKey("imageinfo"))
                .OrderBy(p => p.ContainsKey("index") ? (int)p["index"] : 0);
        }
        static Dictionary<string, object> Info(Dictionary<string, object> page) { return (Dictionary<string, object>)((object[])page["imageinfo"])[0]; }
        // Las direcciones traen etiquetas de seguimiento; se quitan.
        static string Clean(object url) { return Regex.Replace((string)url, @"\?.*$", ""); }

        public static List<StoreItem> Photos(string home, string words, ref int offset)
        {
            var j = Ask(Api + "&generator=search&gsrnamespace=6&gsrlimit=30&gsroffset=" + offset + "&gsrsearch=" +
                Uri.EscapeDataString("incategory:\"Featured pictures on Wikimedia Commons\" filemime:jpeg filew:>3840 " + words));
            offset = j.ContainsKey("continue") && ((Dictionary<string, object>)j["continue"]).ContainsKey("gsroffset") ? (int)((Dictionary<string, object>)j["continue"])["gsroffset"] : -1;
            var list = new List<StoreItem>();
            foreach (var p in Pages(j))
            {
                var i = Info(p); double ratio = Convert.ToDouble(i["width"]) / Convert.ToDouble(i["height"]);
                string license = Meta(i, "LicenseShortName"), title = (string)p["title"];
                if (ratio < 1.3 || ratio > 2.4 || !Regex.IsMatch(license, @"(?i)^(cc0|cc by|public domain)") || !i.ContainsKey("thumburl")) continue;
                string author = Meta(i, "Artist"); if (author.Length > 60) author = author.Substring(0, 57) + "…";
                var item = new StoreItem { Id = title, Kind = "fondo", Name = Regex.Replace(title, @"^[^:]+:|\.\w+$", "").Replace('_', ' '), Author = author == "" ? "Autor sin indicar" : author,
                    License = license, Page = Clean(i["descriptionurl"]), Thumb = Clean(i["thumburl"]) };
                // La versión de 3840 píxeles está junto a la miniatura: no hace falta otra consulta por foto.
                // Los originales no se piden nunca; Wikimedia bloquea unos minutos a quien baja varios.
                if (Convert.ToInt32(i["width"]) <= 3840 || !item.Thumb.Contains("/500px-")) continue;
                item.Full = item.Thumb.Replace("/500px-", "/3840px-");
                item.Installed = File.Exists(PhotoFile(home, item)); list.Add(item);
            }
            return list;
        }

        static string Meta(Dictionary<string, object> info, string name)
        {
            object all, v; if (!info.TryGetValue("extmetadata", out all) || !(all is Dictionary<string, object>) || !((Dictionary<string, object>)all).TryGetValue(name, out v)) return "";
            string t = Regex.Replace(Convert.ToString(((Dictionary<string, object>)v)["value"]), "<[^>]*>", " ");
            return Regex.Replace(WebUtility.HtmlDecode(t), @"\s+", " ").Trim();
        }

        public static void LoadThumbs(List<StoreItem> items)
        {
            System.Threading.Tasks.Parallel.ForEach(items.Where(i => i.Preview == null && i.Thumb != null), new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
            {
                try { var d = Fetch(i.Thumb, 3 * MB); if (TypeOf(d) == ".jpg") i.Preview = Decode(d, 500); }
                catch (InvalidOperationException) { } catch (NotSupportedException) { } catch (IOException) { }
            });
        }

        public static string PhotoDir(string home) { return Path.Combine(home, "tienda", "fondos"); }
        public static string PhotoFile(string home, StoreItem i)
        {
            string name = Regex.Replace(i.Name, @"[^\p{L}\p{Nd} \-]", "").Trim(); if (name.Length > 60) name = name.Substring(0, 60).Trim();
            string sha; using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(i.Id)), 0, 4).Replace("-", "").ToLowerInvariant();
            return Path.Combine(PhotoDir(home), (name + " " + sha).Trim() + ".jpg");
        }

        public static string InstallPhoto(string home, StoreItem i)
        {
            string file = PhotoFile(home, i);
            if (File.Exists(file)) return file;
            var data = Fetch(i.Full, 60 * MB);
            if (TypeOf(data) != ".jpg") throw new InvalidOperationException("El archivo recibido no es una foto.");
            try { Decode(data, 64); } catch (Exception) { throw new InvalidOperationException("La foto llegó dañada. Inténtalo de nuevo."); }
            Directory.CreateDirectory(PhotoDir(home));
            File.WriteAllBytes(file + ".tmp", data); File.Move(file + ".tmp", file);
            File.AppendAllText(Path.Combine(PhotoDir(home), "creditos.txt"), Path.GetFileName(file) + "\r\n  " + i.Name + ". Autor: " + i.Author + ". Licencia: " + i.License + ". " + i.Page + "\r\n");
            return file;
        }
    }
}
