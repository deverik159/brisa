using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Brisa
{
    public class Notify : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        // Un nombre vacío avisa a la interfaz de que cambió todo el objeto.
        public void Raise(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    public static class Fmt
    {
        public static string Size(long bytes)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            string f = (i >= 3 && v < 100) ? "0.0" : "0";
            return v.ToString(f, CultureInfo.CurrentCulture) + " " + u[i];
        }
        public static string Count(int n, string one, string many)
        {
            return n.ToString("N0", CultureInfo.CurrentCulture) + " " + (n == 1 ? one : many);
        }
    }

    public static class Sys
    {
        public static readonly bool IsAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent())
            .IsInRole(WindowsBuiltInRole.Administrator);

        public static string Dir(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }
        public static string Local { get { return Dir(Environment.SpecialFolder.LocalApplicationData); } }
        public static string Roaming { get { return Dir(Environment.SpecialFolder.ApplicationData); } }
        public static string Windows { get { return Dir(Environment.SpecialFolder.Windows); } }
        public static string ProgramData { get { return Dir(Environment.SpecialFolder.CommonApplicationData); } }
        public static string System32 { get { return Dir(Environment.SpecialFolder.System); } }

        public static bool IsRunning(string process)
        {
            var list = Process.GetProcessesByName(process);
            foreach (var p in list) p.Dispose();
            return list.Length > 0;
        }

        // Ejecuta una herramienta de System32 sin ventana y devuelve su salida.
        public static int Run(string exe, string args, out string output)
        {
            var si = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            using (var p = Process.Start(si))
            {
                var err = p.StandardError.ReadToEndAsync();
                output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (output.Trim().Length == 0) output = err.Result;
                return p.ExitCode;
            }
        }

        public static int PowerShell(string script, out string output)
        {
            string full = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script;
            string b64 = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(full));
            return Run(System32 + @"\WindowsPowerShell\v1.0\powershell.exe",
                "-NoProfile -NonInteractive -EncodedCommand " + b64, out output);
        }
    }

    public static class RecycleBin
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Info { public int Size; public long Bytes; public long Items; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string root, ref Info info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        public static void Query(out long bytes, out int items)
        {
            var i = new Info(); i.Size = Marshal.SizeOf(typeof(Info));
            bytes = 0; items = 0;
            if (SHQueryRecycleBin(null, ref i) == 0) { bytes = i.Bytes; items = (int)i.Items; }
        }
        public static bool Empty() { return SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0; }
    }
}
