using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Brisa
{
    public class InstalledProgram : Notify
    {
        public string Name { get; set; }
        public string Publisher = "", Version = "", Command, PackageFullName, IconSource, InstallDir;
        public bool IsStore, IsMsi;
        public string UpdateId, NewVersion;   // solo en la lista de actualizaciones
        public string ActionText { get { return UpdateId == null ? "Desinstalar" : "Actualizar"; } }
        public string RegistryId = "";   // colmena|vista|clave, para saber si sigue instalado
        public long Size;
        public ImageSource Icon { get; set; }
        public string Initial { get { return Name.Substring(0, 1).ToUpper(); } }
        public string Subtitle
        {
            get { return UpdateId != null ? Version + "  →  " + NewVersion : string.Join("  ·  ", new[] { Publisher, Version }.Where(s => !string.IsNullOrEmpty(s))); }
        }
        public string SizeText { get { return Size > 0 ? Fmt.Size(Size) : ""; } }
    }

    public static class ProgramCatalog
    {
        const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        public static List<InstalledProgram> Desktop()
        {
            var list = ReadAll(false);
            foreach (var p in list) p.Icon = LoadIcon(p.IconSource);
            return list;
        }

        // Con "hidden" incluye componentes que Windows no muestra: sirven para no borrar carpetas compartidas.
        public static List<InstalledProgram> ReadAll(bool hidden)
        {
            var found = new Dictionary<string, InstalledProgram>(StringComparer.OrdinalIgnoreCase);
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, found, hidden);
            Read(RegistryHive.LocalMachine, RegistryView.Registry32, found, hidden);
            Read(RegistryHive.CurrentUser, RegistryView.Registry64, found, hidden);
            return found.Values.ToList();
        }

        public static bool StillInstalled(InstalledProgram p)
        {
            var id = p.RegistryId.Split(new[] { '|' }, 3);
            using (var b = RegistryKey.OpenBaseKey((RegistryHive)Enum.Parse(typeof(RegistryHive), id[0]), (RegistryView)Enum.Parse(typeof(RegistryView), id[1])))
            using (var k = b.OpenSubKey(Key + "\\" + id[2])) return k != null && S(k, "DisplayName") != "";
        }

        static string S(RegistryKey k, string n) { var v = k.GetValue(n) as string; return v == null ? "" : v.Trim(); }
        static int I(RegistryKey k, string n) { object v = k.GetValue(n); return v is int ? (int)v : 0; }

        static void Read(RegistryHive hive, RegistryView view, Dictionary<string, InstalledProgram> found, bool hidden)
        {
            using (var b = RegistryKey.OpenBaseKey(hive, view))
            using (var root = b.OpenSubKey(Key))
            {
                if (root == null) return;
                foreach (var id in root.GetSubKeyNames())
                {
                    try
                    {
                        using (var k = root.OpenSubKey(id))
                        {
                            string name = S(k, "DisplayName"), cmd = S(k, "UninstallString");
                            if (name == "" || (!hidden && (I(k, "SystemComponent") == 1 || S(k, "ParentKeyName") != "" || I(k, "NoRemove") == 1))) continue;
                            bool msi = I(k, "WindowsInstaller") == 1 && Regex.IsMatch(id, @"^\{[0-9A-Fa-f\-]{36}\}$");
                            if (cmd == "" && !msi && !hidden) continue;
                            var p = new InstalledProgram
                            {
                                Name = name, Publisher = S(k, "Publisher"), Version = S(k, "DisplayVersion"),
                                Size = (long)(uint)I(k, "EstimatedSize") * 1024, IconSource = S(k, "DisplayIcon"),
                                IsMsi = msi, Command = msi ? id : cmd, InstallDir = S(k, "InstallLocation"),
                                RegistryId = hive + "|" + view + "|" + id
                            };
                            string key = hidden ? p.RegistryId : name + "|" + p.Version + "|" + p.Command;
                            if (!found.ContainsKey(key)) found[key] = p;
                        }
                    }
                    catch (System.Security.SecurityException) { }
                }
            }
        }

        public static string IconPath(string src)
        {
            return Regex.Replace(Environment.ExpandEnvironmentVariables(src ?? ""), @",\s*-?\d+\s*$", "").Trim('"', ' ');
        }

        static ImageSource LoadIcon(string src)
        {
            string path = IconPath(src);
            if (path == "") return null;
            // Una ruta de red podría dejar la lista esperando a un servidor apagado.
            if (path.StartsWith(@"\\") || !File.Exists(path)) return null;
            try
            {
                using (var i = path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                    ? new System.Drawing.Icon(path, 32, 32) : System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze(); return bmp;
                }
            }
            catch { return null; }
        }

        // Aplicaciones que Windows necesita o que cuesta recuperar si se quitan.
        static readonly string[] Keep = { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.StorePurchaseApp",
            "Microsoft.SecHealthUI", "Microsoft.WindowsTerminal", "MicrosoftWindows.", "Microsoft.Windows." };

        public static List<InstalledProgram> Store()
        {
            const string script = "$n=@{};Get-StartApps|%{$f=$_.AppID.Split('!')[0];if(-not $n[$f]){$n[$f]=$_.Name}};" +
                "Get-AppxPackage|?{-not $_.IsFramework -and -not $_.NonRemovable -and -not $_.IsResourcePackage -and $n[$_.PackageFamilyName]}|" +
                "%{$_.PackageFullName,$_.Name,$n[$_.PackageFamilyName],$_.Version,$_.InstallLocation -join [char]9}";
            string output;
            if (Sys.PowerShell(script, out output) != 0) throw new InvalidOperationException("No se pudo leer la lista de Microsoft Store.");
            var list = new List<InstalledProgram>();
            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var c = line.Split('\t');
                if (c.Length != 5 || c[2].Trim() == "" || Keep.Any(k => c[1].StartsWith(k, StringComparison.OrdinalIgnoreCase))) continue;
                var p = new InstalledProgram { IsStore = true, PackageFullName = c[0], Name = c[2].Trim(), Version = c[3], InstallDir = c[4] };
                ReadManifest(p);
                list.Add(p);
            }
            return list;
        }

        static void ReadManifest(InstalledProgram p)
        {
            try
            {
                var doc = XDocument.Load(Path.Combine(p.InstallDir, "AppxManifest.xml"));
                var props = doc.Root.Elements().First(e => e.Name.LocalName == "Properties");
                string pub = props.Elements().First(e => e.Name.LocalName == "PublisherDisplayName").Value;
                if (!pub.StartsWith("ms-resource:")) p.Publisher = pub;
                string logo = Path.Combine(p.InstallDir, props.Elements().First(e => e.Name.LocalName == "Logo").Value);
                string file = File.Exists(logo) ? logo : Directory.GetFiles(Path.GetDirectoryName(logo),
                    Path.GetFileNameWithoutExtension(logo) + ".*" + Path.GetExtension(logo))
                    .Where(f => f.IndexOf("contrast", StringComparison.OrdinalIgnoreCase) < 0)
                    .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                if (file == null) return;
                var img = new BitmapImage();
                img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.DecodePixelWidth = 64;
                img.UriSource = new Uri(file); img.EndInit(); img.Freeze();
                p.Icon = img;
            }
            catch { }
        }

        // Separa el ejecutable de sus argumentos. Muchos programas guardan la ruta con espacios y sin comillas.
        public static bool Split(string command, Func<string, bool> exists, out string exe, out string args)
        {
            command = Environment.ExpandEnvironmentVariables(command).Trim();
            exe = args = "";
            if (command.StartsWith("\""))
            {
                int end = command.IndexOf('"', 1);
                if (end < 0) return false;
                exe = command.Substring(1, end - 1); args = command.Substring(end + 1).Trim();
                return exe != "";
            }
            foreach (Match m in Regex.Matches(command, @"\.(exe|cmd|bat|com)(?=\s|$)", RegexOptions.IgnoreCase))
            {
                string candidate = command.Substring(0, m.Index + m.Length);
                if (!exists(candidate)) continue;
                exe = candidate; args = command.Substring(candidate.Length).Trim(); return true;
            }
            int sp = command.IndexOf(' ');
            exe = sp < 0 ? command : command.Substring(0, sp);
            args = sp < 0 ? "" : command.Substring(sp + 1).Trim();
            // Solo nombres sueltos como "MsiExec.exe": nunca un trozo de una ruta partida por un espacio.
            return exe != "" && exe.IndexOf('\\') < 0;
        }

        static bool Find(InstalledProgram p, out string exe, out string args)
        {
            if (p.IsMsi) { exe = Sys.System32 + @"\msiexec.exe"; args = "/x" + p.Command; return true; }
            return Split(p.Command, File.Exists, out exe, out args) && (exe.IndexOf('\\') < 0 || File.Exists(exe));
        }
        public static bool HasUninstaller(InstalledProgram p) { string e, a; return p.IsStore || Find(p, out e, out a); }

        public static void RemoveStoreApp(InstalledProgram p)
        {
                if (!Regex.IsMatch(p.PackageFullName, @"^[A-Za-z0-9._~\-]+$")) throw new InvalidOperationException("El nombre del paquete no es válido.");
                string o;
                if (Sys.PowerShell("Remove-AppxPackage -Package '" + p.PackageFullName + "' -ErrorAction Stop", out o) != 0)
                    throw new InvalidOperationException("Windows no permitió quitar " + p.Name + ".");
        }

        // Puede devolver null: algunos desinstaladores se los pasa Windows a un programa ya abierto.
        public static Process StartUninstaller(InstalledProgram p)
        {
            string exe, args;
            if (!Find(p, out exe, out args)) throw new InvalidOperationException("No se encontró el desinstalador de " + p.Name + ".");
            return Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
        }
    }
}
