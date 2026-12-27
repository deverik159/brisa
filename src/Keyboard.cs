using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Brisa
{
    // Detecta el teclado AULA y abre su configurador oficial. Brisa nunca le envía órdenes:
    // el protocolo no está publicado y un comando equivocado podría desconfigurarlo.
    public static class AulaKeyboard
    {
        public const string HubUrl = "https://hub.aulacn.com/";
        const string UsbId = "vid_0c45&pid_80a2";   // AULA MINI 60 HE PRO por cable

        [StructLayout(LayoutKind.Sequential)]
        struct Interface { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buffer, int size);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string filter, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr dev, ref Guid g, int index, ref Interface data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref Interface data, IntPtr detail, int size, out int needed, IntPtr dev);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr template);

        // Devuelve el nombre que da el propio teclado, o null si no está conectado.
        public static string Find()
        {
            Guid g; HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12);   // presentes + interfaces
            if (set == new IntPtr(-1)) return null;
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new Interface(); d.Size = Marshal.SizeOf(typeof(Interface));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) return null;
                    int size; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out size, IntPtr.Zero);
                    if (size <= 0) continue;
                    IntPtr mem = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref d, mem, size, out size, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(mem + 4);
                        if (path.IndexOf(UsbId, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        return Name(path) ?? "MINI 60 HE PRO";
                    }
                    finally { Marshal.FreeHGlobal(mem); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        static string Name(string path)
        {
            // Acceso 0: solo consulta la descripción, sin leer teclas ni escribir.
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                var b = new byte[254];
                if (h.IsInvalid || !HidD_GetProductString(h, b, b.Length)) return null;
                string s = Encoding.Unicode.GetString(b).Split('\0')[0].Trim();
                return s == "" ? null : s;
            }
        }

        static string Browser()
        {
            const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";
            return new[] { "msedge.exe", "chrome.exe" }
                .SelectMany(n => new[] { @"HKEY_LOCAL_MACHINE\", @"HKEY_CURRENT_USER\" }.Select(r => Registry.GetValue(r + key + n, "", null) as string))
                .Where(p => !string.IsNullOrEmpty(p)).Select(p => p.Trim('"')).FirstOrDefault(File.Exists);
        }

        // Ventana propia, sin pestañas, con un perfil separado del navegador de siempre.
        public static Process OpenHub(string profile)
        {
            string exe = Browser();
            if (exe == null) throw new InvalidOperationException("AULA HUB necesita Microsoft Edge o Google Chrome.");
            return Process.Start(new ProcessStartInfo(exe, "--app=" + HubUrl + " --user-data-dir=\"" + profile +
                "\" --window-size=1280,860 --no-first-run --no-default-browser-check") { UseShellExecute = false });
        }
    }
}
