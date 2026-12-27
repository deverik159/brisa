using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Brisa
{
    // Revisa versiones y actualiza con winget, el gestor de programas que ya trae Windows.
    public static class Winget
    {
        // Sustituible en las pruebas, para no instalar nada de verdad.
        public static Func<string, Tuple<int, string>> Run = args =>
        {
            string output, alias = Sys.Local + @"\Microsoft\WindowsApps\winget.exe";
            try { int code = Sys.Run(File.Exists(alias) ? alias : "winget.exe", args, out output); return Tuple.Create(code, output); }
            catch (Win32Exception) { throw new InvalidOperationException("No encontré winget. Instala «Instalador de aplicación» desde Microsoft Store."); }
        };

        const int NothingToUpdate = unchecked((int)0x8A15002B), RebootToFinish = unchecked((int)0x8A150109);

        public static List<InstalledProgram> Check()
        {
            var r = Run("upgrade --source winget --disable-interactivity");
            var list = Parse(r.Item2);
            if (list.Count == 0 && r.Item1 != 0 && r.Item1 != NothingToUpdate) throw new InvalidOperationException(Explain(r.Item1));
            return list;
        }

        // La tabla está traducida al idioma de Windows, así que se lee por la posición de sus columnas.
        public static List<InstalledProgram> Parse(string text)
        {
            var list = new List<InstalledProgram>(); int[] at = null;
            var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Select(l => l.Substring(l.LastIndexOf('\r') + 1)).ToList();
            for (int i = 0; i < lines.Count; i++)
            {
                string l = lines[i];
                if (i + 1 < lines.Count && Regex.IsMatch(lines[i + 1], @"^-{10,}\s*$"))
                {
                    at = Regex.Matches(l, @"\S+").Cast<Match>().Select(m => m.Index).ToArray();
                    if (at.Length < 4 || at.Length > 5) at = null;
                    i++; continue;
                }
                if (at == null || l.Length <= at[3] || at.Skip(1).Any(c => c < l.Length && l[c - 1] != ' ')) continue;
                Func<int, string> col = n => l.Substring(at[n], (n + 1 < at.Length ? Math.Min(at[n + 1], l.Length) : l.Length) - at[n]).Trim();
                string id = col(1), next = col(3);
                // Un identificador recortado con «…» no serviría para actualizar.
                if (!ValidId(id) || next == "" || list.Any(p => p.UpdateId == id)) continue;
                list.Add(new InstalledProgram { Name = col(0), UpdateId = id, Version = col(2), NewVersion = next });
            }
            return list;
        }
        static bool ValidId(string id) { return Regex.IsMatch(id, @"^[\p{L}\p{Nd}][\p{L}\p{Nd}._+\-]*$"); }

        // Devuelve null si salió bien, o una explicación.
        public static string Update(InstalledProgram p, out bool reboot)
        {
            reboot = false;
            if (!ValidId(p.UpdateId)) return "El identificador no es válido.";
            int code = Run("upgrade --id " + p.UpdateId + " --exact --source winget --silent --disable-interactivity --accept-package-agreements").Item1;
            reboot = code == RebootToFinish;
            return code == 0 || reboot ? null : Explain(code);
        }

        static string Explain(int code)
        {
            try
            {
                var lines = Run("error 0x" + code.ToString("X8") + " --disable-interactivity").Item2.Split('\n').Select(l => l.Trim()).Where(l => l != "").ToList();
                if (lines.Count >= 2) return lines[lines.Count - 1];
            }
            catch (InvalidOperationException) { }
            return "winget devolvió el error 0x" + code.ToString("X8") + ".";
        }
    }
}
