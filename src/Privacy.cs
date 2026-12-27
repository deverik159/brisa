using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using Microsoft.Win32;

namespace Brisa
{
    // Guarda el valor original de cada ajuste antes de tocarlo, para poder deshacerlo.
    public class BackupStore
    {
        readonly string file;
        readonly Dictionary<string, string> data = new Dictionary<string, string>();

        public BackupStore(string path)
        {
            file = path;
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file))
            {
                int i = line.IndexOf('\t');
                if (i > 0) data[line.Substring(0, i)] = Uri.UnescapeDataString(line.Substring(i + 1));
            }
        }
        public List<string> Keys(string prefix) { return data.Keys.Where(k => k.StartsWith(prefix)).ToList(); }
        public bool Has(string key) { return data.ContainsKey(key); }
        public string Get(string key) { return data[key]; }
        public void Set(string key, string value) { data[key] = value; Flush(); }
        public void Remove(string key) { if (data.Remove(key)) Flush(); }

        void Flush()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp = file + ".tmp";
            File.WriteAllLines(tmp, data.Select(p => p.Key + "\t" + Uri.EscapeDataString(p.Value)));
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }
    }

    public abstract class TweakAction
    {
        public abstract string Key { get; }
        public virtual bool Exists { get { return true; } }
        public abstract bool? IsApplied();      // null: no se puede leer sin permisos
        public abstract string Capture();
        public abstract void Apply();
        public abstract void Restore(string saved);  // null: volver al valor de fábrica
    }

    public class RegAction : TweakAction
    {
        readonly RegistryHive hive; readonly string path, name; readonly int value;
        public RegAction(RegistryHive hive, string path, string name, int value)
        { this.hive = hive; this.path = path; this.name = name; this.value = value; }

        public override string Key { get { return "reg|" + hive + "|" + path + "|" + name; } }

        object Read()
        {
            using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
            using (var k = b.OpenSubKey(path)) return k == null ? null : k.GetValue(name);
        }
        public override bool? IsApplied()
        {
            try { object v = Read(); return v is int && (int)v == value; }
            catch (System.Security.SecurityException) { return null; }
        }
        public override string Capture()
        {
            object v = Read();
            if (v == null) return "absent";
            if (v is int) return "dword:" + (int)v;
            if (v is string) return "sz:" + (string)v;
            throw new InvalidOperationException("El ajuste tiene un formato inesperado y no se modificó.");
        }
        public override void Apply() { Write(value, RegistryValueKind.DWord); }
        public override void Restore(string saved)
        {
            if (saved == null || saved == "absent")
            {
                using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = b.OpenSubKey(path, true)) if (k != null) k.DeleteValue(name, false);
            }
            else if (saved.StartsWith("dword:")) Write(int.Parse(saved.Substring(6)), RegistryValueKind.DWord);
            else Write(saved.Substring(3), RegistryValueKind.String);
        }
        void Write(object v, RegistryValueKind kind)
        {
            using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
            using (var k = b.CreateSubKey(path)) k.SetValue(name, v, kind);
        }
    }

    public class ServiceAction : TweakAction
    {
        readonly string name;
        public ServiceAction(string name) { this.name = name; }
        string RegPath { get { return @"SYSTEM\CurrentControlSet\Services\" + name; } }
        public override string Key { get { return "svc|" + name; } }

        int Value(string v)
        {
            using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = b.OpenSubKey(RegPath)) { object o = k == null ? null : k.GetValue(v); return o is int ? (int)o : -1; }
        }
        public override bool Exists { get { return Value("Start") >= 0; } }
        public override bool? IsApplied() { return Value("Start") == 4; }
        public override string Capture()
        {
            int s = Value("Start");
            return s == 2 ? (Value("DelayedAutostart") == 1 ? "delayed-auto" : "auto") : s == 3 ? "demand" : "disabled";
        }
        void Config(string start)
        {
            string o;
            if (Sys.Run(Sys.System32 + @"\sc.exe", "config " + name + " start= " + start, out o) != 0)
                throw new InvalidOperationException("Windows no permitió cambiar el servicio " + name + ".");
        }
        public override void Apply()
        {
            Config("disabled");
            // Si no se detiene ahora, ya no arrancará en el próximo inicio.
            try { using (var s = new ServiceController(name)) if (s.CanStop) s.Stop(); } catch { }
        }
        public override void Restore(string saved)
        {
            string start = saved ?? "auto";
            Config(start);
            if (start == "auto" || start == "delayed-auto")
                try { using (var s = new ServiceController(name)) s.Start(); } catch { }
        }
    }

    public class TaskAction : TweakAction
    {
        readonly string folder, name;
        public TaskAction(string folder, string name) { this.folder = folder; this.name = name; }
        public override string Key { get { return "task|" + folder + "|" + name; } }

        dynamic Open()
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            return svc.GetFolder(folder).GetTask(name);
        }
        public override bool Exists
        {
            get
            {
                try { Open(); return true; }
                catch (FileNotFoundException) { return false; }
                catch (DirectoryNotFoundException) { return false; }
                catch { return true; }
            }
        }
        public override bool? IsApplied() { try { return !(bool)Open().Enabled; } catch { return null; } }
        public override string Capture() { return (bool)Open().Enabled ? "on" : "off"; }
        public override void Apply() { Open().Enabled = false; }
        public override void Restore(string saved) { Open().Enabled = saved != "off"; }
    }

    public class Tweak : Notify
    {
        public string Id { get; set; }
        public string Group { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public bool NeedsAdmin { get; set; }
        public List<TweakAction> Actions = new List<TweakAction>();

        public bool Allowed { get { return !NeedsAdmin || Sys.IsAdmin; } }
        public bool Active { get; private set; }
        public bool Unknown { get; private set; }
        public string Status
        {
            get
            {
                if (Unknown) return "Requiere administrador para verlo";
                if (Active) return "Protegido";
                return Allowed ? "Sin activar" : "Requiere administrador";
            }
        }

        public void Refresh()
        {
            var s = Actions.Select(a => a.IsApplied()).ToList();
            Unknown = s.Any(x => x == null) && !s.Any(x => x == false);
            Active = s.Count > 0 && s.All(x => x == true);
        }

        public void Apply(BackupStore store)
        {
            var done = new List<TweakAction>();
            try
            {
                foreach (var a in Actions)
                {
                    if (a.IsApplied() == true) continue;
                    if (!store.Has(a.Key)) store.Set(a.Key, a.Capture());
                    done.Add(a);
                    a.Apply();
                }
            }
            catch
            {
                // O se aplica entero o no se aplica.
                foreach (var a in done) try { a.Restore(store.Get(a.Key)); store.Remove(a.Key); } catch { }
                throw;
            }
            finally { Refresh(); }
        }

        public void Undo(BackupStore store)
        {
            try
            {
                bool ours = Actions.Any(a => store.Has(a.Key));
                foreach (var a in Actions)
                {
                    if (store.Has(a.Key)) { a.Restore(store.Get(a.Key)); store.Remove(a.Key); }
                    else if (!ours && a.IsApplied() == true) a.Restore(null);
                }
            }
            finally { Refresh(); }
        }
    }

    public static class PrivacyCatalog
    {
        const RegistryHive U = RegistryHive.CurrentUser, M = RegistryHive.LocalMachine;
        const string CV = @"Software\Microsoft\Windows\CurrentVersion\";
        const string PW = @"SOFTWARE\Policies\Microsoft\Windows\";
        const string User = "Tu cuenta", Pc = "Todo el equipo";

        static Tweak W(string id, string title, string desc, params TweakAction[] a)
        {
            return new Tweak { Id = id, Group = User, Title = title, Description = desc, Actions = a.ToList() };
        }
        static Tweak A(string id, string title, string desc, params TweakAction[] a)
        {
            var t = W(id, title, desc, a); t.Group = Pc; t.NeedsAdmin = true; return t;
        }

        public static List<Tweak> Build()
        {
            string cdm = CV + "ContentDeliveryManager";
            var list = new List<Tweak>
            {
                W("adid", "Identificador de publicidad", "Impide que las aplicaciones usen un identificador para mostrarte anuncios personalizados.",
                    new RegAction(U, CV + "AdvertisingInfo", "Enabled", 0)),
                W("sugg", "Anuncios y sugerencias de Windows", "Quita recomendaciones en Inicio y Configuración, y evita que se instalen aplicaciones promocionadas.",
                    new RegAction(U, cdm, "SilentInstalledAppsEnabled", 0),
                    new RegAction(U, cdm, "SystemPaneSuggestionsEnabled", 0),
                    new RegAction(U, cdm, "SoftLandingEnabled", 0),
                    new RegAction(U, cdm, "SubscribedContent-310093Enabled", 0),
                    new RegAction(U, cdm, "SubscribedContent-338388Enabled", 0),
                    new RegAction(U, cdm, "SubscribedContent-338389Enabled", 0),
                    new RegAction(U, cdm, "SubscribedContent-338393Enabled", 0),
                    new RegAction(U, cdm, "SubscribedContent-353694Enabled", 0),
                    new RegAction(U, cdm, "SubscribedContent-353696Enabled", 0)),
                W("tailored", "Experiencias personalizadas", "Microsoft deja de usar tus datos de diagnóstico para ofrecerte consejos y anuncios.",
                    new RegAction(U, CV + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0)),
                W("typing", "Datos de escritura", "No se recopila lo que escribes para mejorar el teclado y el reconocimiento de escritura.",
                    new RegAction(U, @"Software\Microsoft\Input\TIPC", "Enabled", 0),
                    new RegAction(U, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1),
                    new RegAction(U, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1),
                    new RegAction(U, @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0)),
                W("speech", "Voz en línea", "Tu voz no se envía a Microsoft. El dictado con Windows + H deja de funcionar.",
                    new RegAction(U, @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0)),
                W("track", "Seguimiento de aplicaciones", "Windows deja de registrar qué programas abres. Inicio ya no muestra los más usados.",
                    new RegAction(U, CV + @"Explorer\Advanced", "Start_TrackProgs", 0)),
                W("explorer", "Avisos en el Explorador", "Quita los mensajes promocionales, como los de OneDrive, dentro del Explorador de archivos.",
                    new RegAction(U, CV + @"Explorer\Advanced", "ShowSyncProviderNotifications", 0)),
                W("feedback", "Solicitudes de opinión", "Windows deja de pedirte comentarios.",
                    new RegAction(U, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)),

                A("diag", "Datos de diagnóstico", "Reduce el envío al mínimo que tu edición permite. Home y Pro siempre mandan los datos obligatorios.",
                    new RegAction(M, PW + "DataCollection", "AllowTelemetry", 0),
                    new RegAction(M, PW + "DataCollection", "DoNotShowFeedbackNotifications", 1)),
                A("diagtrack", "Servicio de telemetría", "Detiene y desactiva DiagTrack, el servicio que envía los datos de uso.",
                    new ServiceAction("DiagTrack")),
                A("tasks", "Tareas de recopilación", "Desactiva las tareas programadas que analizan tus programas y tu uso del equipo.",
                    new TaskAction(@"\Microsoft\Windows\Application Experience", "Microsoft Compatibility Appraiser"),
                    new TaskAction(@"\Microsoft\Windows\Application Experience", "ProgramDataUpdater"),
                    new TaskAction(@"\Microsoft\Windows\Customer Experience Improvement Program", "Consolidator"),
                    new TaskAction(@"\Microsoft\Windows\Customer Experience Improvement Program", "UsbCeip")),
                A("activity", "Historial de actividad", "No se guarda ni se sube el registro de documentos y aplicaciones que usas.",
                    new RegAction(M, PW + "System", "EnableActivityFeed", 0),
                    new RegAction(M, PW + "System", "PublishUserActivities", 0),
                    new RegAction(M, PW + "System", "UploadUserActivities", 0)),
                A("recall", "Capturas de Recall", "Impide que Windows guarde imágenes de tu pantalla en los equipos compatibles.",
                    new RegAction(M, PW + "WindowsAI", "DisableAIDataAnalysis", 1)),
                A("bing", "Bing en el menú Inicio", "Lo que buscas en Inicio se queda en tu equipo y no se manda a internet.",
                    new RegAction(U, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)),
                A("wer", "Envío de informes de error", "Los detalles de los programas que fallan no se envían a Microsoft.",
                    new RegAction(M, @"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1)),
                A("edge", "Telemetría de Edge", "Edge deja de enviar datos de uso. Mostrará el aviso «administrado por tu organización».",
                    new RegAction(M, @"SOFTWARE\Policies\Microsoft\Edge", "DiagnosticData", 0),
                    new RegAction(M, @"SOFTWARE\Policies\Microsoft\Edge", "PersonalizationReportingEnabled", 0)),
            };
            foreach (var t in list) t.Actions = t.Actions.Where(a => a.Exists).ToList();
            list = list.Where(t => t.Actions.Count > 0).ToList();
            foreach (var t in list) t.Refresh();
            return list;
        }
    }
}
