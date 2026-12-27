using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;

namespace Brisa
{
    public class LaunchItem : Notify
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Initial { get { return Name.Substring(0, 1).ToUpper(); } }
        ImageSource icon; bool pinned;
        public ImageSource Icon { get { return icon; } set { icon = value; Raise("Icon"); } }
        public bool Pinned { get { return pinned; } set { pinned = value; Raise(""); } }
        public string PinText { get { return pinned ? "Quitar de favoritos" : "Añadir a favoritos"; } }
        public string PinGlyph { get { return pinned ? "\uE735" : "\uE734"; } }
    }

    // Los mismos programas que muestra el menú Inicio, de escritorio y de la Store.
    public static class Launcher
    {
        const string Root = @"shell:AppsFolder\";

        // Sustituible en las pruebas, para no abrir nada de verdad.
        public static Action<LaunchItem> Open = i =>
        {
            // Como administrador se pasa por el Explorador, para que el programa se abra con permisos normales.
            var s = !Sys.IsAdmin ? new ProcessStartInfo(Root + i.Id)
                : new ProcessStartInfo(Path.Combine(Sys.Windows, "explorer.exe"), "\"" + (i.Id.Contains("://") ? i.Id : Root + i.Id) + "\"");
            s.UseShellExecute = true;
            using (Process.Start(s)) { }
        };

        // Un clic no debe abrir un desinstalador, y los manuales y las webs no son programas.
        public static bool IsProgram(string name, string id)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || id.Contains("\"")) return false;
            if (Regex.IsMatch(name, @"(?i)\b(uninstall(er)?|desinstala(r|dor)?)\b")) return false;
            if (Regex.IsMatch(id, @"(?i)^(https?|mailto|ftp|file):")) return false;
            if (id.IndexOf('\\') < 0) return true;
            string file = id.Substring(id.LastIndexOf('\\') + 1);
            return Regex.IsMatch(file, @"(?i)\.(exe|msc|cpl|bat|cmd|appref-ms|lnk|jar)$") && !Regex.IsMatch(file, @"(?i)^unins\w*\.exe$");
        }

        public static List<LaunchItem> Read()
        {
            var list = new List<LaunchItem>();
            OnShellThread(() =>
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                try
                {
                    foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
                    {
                        string name = ((string)i.Name ?? "").Trim(), id = i.Path;
                        if (IsProgram(name, id) && !list.Any(x => x.Id == id)) list.Add(new LaunchItem { Name = name, Id = id });
                    }
                }
                finally { Marshal.ReleaseComObject(shell); }
            });
            return list.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static void LoadIcons(List<LaunchItem> items)
        {
            OnShellThread(() =>
            {
                foreach (var i in items)
                    try { i.Icon = ShellFiles.Image(Root + i.Id, 96, 48, 32); }
                    catch (COMException) { } catch (IOException) { } catch (ArgumentException) { }   // se queda con la inicial
            });
        }

        // Los objetos de la consola de Windows esperan un hilo STA.
        static void OnShellThread(Action work)
        {
            Exception error = null;
            var t = new Thread(() => { try { work(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            if (error != null) throw new InvalidOperationException(error.Message, error);
        }
    }
}
