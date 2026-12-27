using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Brisa
{
    // Avisa si hay una versión nueva de Brisa. No descarga ni instala nada: abre la página para que decida la persona.
    public static class Release
    {
        const string Repo = "deverik159/brisa";
        public const string Page = "https://github.com/" + Repo + "/releases/latest";

        public static Version Current { get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); } }

        // Sustituible en las pruebas.
        public static Func<string> Fetch = () =>
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
            r.UserAgent = "Brisa"; r.Accept = "application/vnd.github+json"; r.Timeout = 15000;
            using (var a = r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream())) return s.ReadToEnd();
        };

        // Devuelve la versión publicada más reciente, o null si aún no hay ninguna.
        public static Version Latest()
        {
            string json;
            try { json = Fetch(); }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null;
                throw new InvalidOperationException("No se pudo consultar GitHub. Revisa tu conexión e inténtalo más tarde.");
            }
            var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?(\\d+\\.\\d+\\.\\d+)\"");
            return m.Success ? new Version(m.Groups[1].Value) : null;
        }
    }
}
