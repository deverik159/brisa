using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Brisa
{
    // Lee y cambia el icono de accesos directos y carpetas.
    public static class ShellFiles
    {
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int index);
        }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SizeI size, int flags, out IntPtr bitmap); }
        [StructLayout(LayoutKind.Sequential)] struct SizeI { public int W, H; }
        [StructLayout(LayoutKind.Sequential)]
        struct Header { public int Size, W, H; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref Header h, uint usage);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        public static string Downloads()
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B"); IntPtr p;
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out p) != 0) return "";
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }

        public static bool IsShortcut(string f) { return Regex.IsMatch(f, @"(?i)\.(lnk|url)$"); }

        public static string GetIcon(string file)
        {
            if (file.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            {
                var m = Regex.Match(Decode(File.ReadAllBytes(file)).Item1, @"(?im)^\s*IconFile\s*=\s*(.*?)\s*$");
                return m.Success ? m.Groups[1].Value : "";
            }
            var link = (IShellLink)new ShellLink(); ((IPersistFile)link).Load(file, 0);
            var sb = new StringBuilder(1024); int i; link.GetIconLocation(sb, sb.Capacity, out i);
            Marshal.ReleaseComObject(link);
            return sb.ToString();
        }

        public static void SetIcon(string file, string icon)
        {
            if (file.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            {
                File.WriteAllBytes(file, EditIni(File.ReadAllBytes(file), "InternetShortcut", new[] { "IconFile=" + icon, "IconIndex=0" }));
                return;
            }
            var link = (IShellLink)new ShellLink();
            try { ((IPersistFile)link).Load(file, 2); link.SetIconLocation(icon, 0); ((IPersistFile)link).Save(file, true); }
            finally { Marshal.ReleaseComObject(link); }
        }

        // ---------- Archivos .ini: se conserva todo lo demás y la codificación ----------
        static Tuple<string, Encoding> Decode(byte[] b)
        {
            Encoding e = b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE ? Encoding.Unicode
                : b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? Encoding.UTF8 : null;
            if (e == null) return Tuple.Create(Encoding.Default.GetString(b), (Encoding)null);
            int skip = e.GetPreamble().Length;
            return Tuple.Create(e.GetString(b, skip, b.Length - skip), e);
        }

        public static byte[] EditIni(byte[] original, string section, string[] values)
        {
            var d = original == null ? Tuple.Create("", (Encoding)Encoding.Unicode) : Decode(original);
            var lines = Regex.Split(d.Item1, "\r?\n").ToList();
            int at = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (at < 0) { if (lines.Count == 1 && lines[0] == "") lines.Clear(); at = lines.Count; lines.Add("[" + section + "]"); lines.Add(""); }
            for (int i = at + 1; i < lines.Count && !lines[i].TrimStart().StartsWith("["); )
                if (Regex.IsMatch(lines[i], @"(?i)^\s*(IconFile|IconIndex|IconResource)\s*=")) lines.RemoveAt(i); else i++;
            lines.InsertRange(at + 1, values);
            string text = string.Join("\r\n", lines);
            return d.Item2 == null ? Encoding.Default.GetBytes(text) : d.Item2.GetPreamble().Concat(d.Item2.GetBytes(text)).ToArray();
        }

        // Los desktop.ini son ocultos y de sistema: hay que quitar los atributos para escribir y devolverlos.
        public static void WriteKeepingAttributes(string file, byte[] data, FileAttributes ifNew)
        {
            var attr = File.Exists(file) ? File.GetAttributes(file) : ifNew;
            if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
            try { File.WriteAllBytes(file, data); } finally { if (File.Exists(file)) File.SetAttributes(file, attr); }
        }

        // ---------- Imagen del icono actual, sin la flecha de acceso directo ----------
        public static BitmapSource Image(string file, params int[] sizes)
        {
            // Si el programa solo tiene un icono pequeño, a 256 Windows lo devuelve diminuto dentro de un marco.
            BitmapSource last = null;
            foreach (int n in sizes.Length > 0 ? sizes : new[] { 256, 48, 32 })
            {
                double filled; var img = Image(file, n, out filled);
                if (img != null) last = img;
                if (img != null && filled > (n == 96 ? 0.35 : 0.12)) return img;   // a 96, uno de 48 ya ocupa la cuarta parte
            }
            return last;
        }

        static BitmapSource Image(string file, int n, out double filled)
        {
            filled = 0;
            var iid = typeof(IShellItemImageFactory).GUID; IShellItemImageFactory f; IntPtr bmp;
            SHCreateItemFromParsingName(file, IntPtr.Zero, ref iid, out f);
            try { if (f.GetImage(new SizeI { W = n, H = n }, 0x4, out bmp) != 0) return null; } finally { Marshal.ReleaseComObject(f); }
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                var h = new Header { Size = Marshal.SizeOf(typeof(Header)), W = n, H = -n, Planes = 1, Bits = 32 };
                var px = new byte[n * n * 4];
                if (GetDIBits(dc, bmp, 0, (uint)n, px, ref h, 0) == 0) return null;
                for (int i = 3; i < px.Length; i += 4) if (px[i] > 8) filled += 1.0 / (n * n);
                return Crop(px, n);
            }
            finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bmp); }
        }

        // Muchos iconos solo existen en pequeño y Windows los devuelve rodeados de transparencia.
        static BitmapSource Crop(byte[] px, int n)
        {
            int x0 = n, y0 = n, x1 = -1, y1 = -1;
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                if (px[(y * n + x) * 4 + 3] > 8) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 < 0) return null;
            var all = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
            int side = Math.Max(x1 - x0, y1 - y0) + 1;
            int cx = Math.Max(0, Math.Min(n - side, (x0 + x1 + 1 - side) / 2)), cy = Math.Max(0, Math.Min(n - side, (y0 + y1 + 1 - side) / 2));
            var c = new CroppedBitmap(all, new System.Windows.Int32Rect(cx, cy, side, side)); c.Freeze();
            return c;
        }
    }
}
