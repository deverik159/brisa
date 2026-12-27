using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Brisa
{
    // Cierra y vuelve a abrir el Explorador con el Administrador de reinicio de Windows, el mismo que usan los instaladores.
    // Lo pide con educación (no lo mata) y lo abre otra vez con los permisos normales del usuario.
    public static class ExplorerRestart
    {
        [StructLayout(LayoutKind.Sequential)]
        struct UniqueProcess { public int Pid; public System.Runtime.InteropServices.ComTypes.FILETIME Start; }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint session, int flags, System.Text.StringBuilder key);
        [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint session);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint session, uint files, string[] names, uint apps, [In] UniqueProcess[] processes, uint services, string[] serviceNames);
        [DllImport("rstrtmgr.dll")] static extern int RmShutdown(uint session, uint flags, IntPtr status);
        [DllImport("rstrtmgr.dll")] static extern int RmRestart(uint session, int flags, IntPtr status);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();

        // Devuelve false si algún programa no quiso cerrarse. Lo que se haya cerrado se vuelve a abrir siempre.
        public static bool Restart(IEnumerable<Process> targets, Action whileClosed)
        {
            uint session; var key = new System.Text.StringBuilder(64);
            if (RmStartSession(out session, 0, key) != 0) throw new InvalidOperationException("Windows no permitió preparar el reinicio.");
            try
            {
                var list = targets.Select(p =>
                {
                    long t = p.StartTime.ToFileTime();
                    var u = new UniqueProcess { Pid = p.Id };
                    u.Start.dwLowDateTime = unchecked((int)t); u.Start.dwHighDateTime = (int)(t >> 32);
                    return u;
                }).ToArray();
                if (RmRegisterResources(session, 0, null, (uint)list.Length, list, 0, null) != 0) throw new InvalidOperationException("Windows no permitió preparar el reinicio.");
                bool closed = RmShutdown(session, 0, IntPtr.Zero) == 0;
                try { if (closed) whileClosed(); }
                finally { RmRestart(session, 0, IntPtr.Zero); }
                return closed;
            }
            finally { RmEndSession(session); }
        }

        public static void Run()
        {
            string exe = Path.Combine(Sys.Windows, "explorer.exe"); int mine;
            using (var me = Process.GetCurrentProcess()) mine = me.SessionId;
            var all = Process.GetProcessesByName("explorer").Where(p => p.SessionId == mine).ToList();
            bool closed;
            try { closed = all.Count == 0 || Restart(all, ClearIconCache); }
            finally
            {
                foreach (var p in all) p.Dispose();
                // Nunca se deja a la persona sin barra de tareas.
                if (!Wait(8000)) { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); Wait(8000); }
            }
            if (!closed) throw new InvalidOperationException("El Explorador no quiso cerrarse; quizá está copiando archivos. Espera a que termine e inténtalo de nuevo.");
        }

        static bool Wait(int ms)
        {
            for (int t = 0; t < ms; t += 250) { if (GetShellWindow() != IntPtr.Zero) return true; Thread.Sleep(250); }
            return GetShellWindow() != IntPtr.Zero;
        }

        // Windows vuelve a crear esta caché; solo guarda copias de los iconos.
        static void ClearIconCache()
        {
            string dir = Path.Combine(Sys.Local, @"Microsoft\Windows\Explorer");
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "iconcache_*.db"))
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
