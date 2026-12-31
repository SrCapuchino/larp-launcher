// Rampa: instala, actualiza y arranca VODKA (hoy Vodka Continued, git.gtahub.st/ClemEsBot1/vodka-continued) con pocos clics.
// Lanzador NO oficial. No contiene ni descarga archivos del juego: cada uno pone su propia copia.
//
// Un solo .exe portable (WPF, .NET Framework 4.8, que ya trae Windows 10/11). Se compila con build.cmd.
// Los archivos se llaman LarpLauncher.* (el .exe, el .ini, el .log, el repositorio larp-launcher) porque así se llamaba
// antes y la autoactualización de las versiones ya repartidas los busca con ese nombre.
//
// Qué hace:
//   1. Pide una carpeta de instalación y la carpeta del juego (busca game_scarlett_master.exe dentro).
//   2. Descarga vodka-win64.zip de GitHub Releases, comprueba su SHA-256, lo pone en <carpeta>\Rampa\motor y baja sus
//      componentes (DLSS, FSR, XeSS, Direct3D...) con el scripts\get-runtimes.ps1 del propio VODKA (Motor.cs).
//   3. JUGAR arranca vodka.exe con las mismas variables y argumentos que su launcher, y lee su registro.
//   4. Al abrirse se actualiza a sí mismo desde github.com/SrCapuchino/larp-launcher (asset LarpLauncher.exe) y luego
//      busca versión nueva de VODKA; solo cambia motor\, nunca partidas, ajustes ni gráficos ya preparados.
//   5. Quien venía de LarpCity: sus partidas, estadísticas y mods pasan de Larp\ a Rampa\, y lo demás se puede borrar.
//
// Modos de prueba sin interfaz (ninguno abre el juego):
//   LarpLauncher.exe --prueba <carpetaInstalacion> <carpetaJuego> <archivoLog>      instala y actualiza VODKA de verdad
//   LarpLauncher.exe --prueba-vodka <carpeta> <salida>                              versiones, notas y paso desde LarpCity
//   LarpLauncher.exe --prueba-arranque <inst> <juego> <salida>                      cómo se arrancaría vodka.exe
//   LarpLauncher.exe --prueba-autoactualizacion <archivoLog>   (se reemplaza por la última versión publicada)
//   LarpLauncher.exe --preparar <carpetaJuego> <archivoLog> [partida.zip nombre]   (instalación real, sin ventana)

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Rampa")]
[assembly: System.Reflection.AssemblyDescription("Lanzador no oficial para VODKA")]
[assembly: System.Reflection.AssemblyProduct("Rampa")]
[assembly: System.Reflection.AssemblyVersion("2.0.9.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.0.9.0")]

namespace LarpLauncher
{
    // ------------------------------------------------------------------------------------------
    // Configuración del launcher (LarpLauncher.ini junto al .exe: portable).
    // ------------------------------------------------------------------------------------------
    class Config
    {
        public string InstallDir = "";
        public string GameDir = "";
        public string PrevTag = "";            // versión de VODKA que había antes de la última actualización (para volver)
        public string SkipTag = "";            // versión que falló y de la que se volvió: no se reinstala hasta que salga otra más nueva
        public string Console = "";            // "" = el recomendado, s, x
        public string Resolution = "default";  // LARP_RESOLUTION: una de Catalog.Resolutions, o default (la del juego, 4K)
        public string LegacyFps = "";          // «fps =» de Rampa 2.0.0: SettingsMigration lo pasa a settings.ini (frame_rate)
        public string Memory = "auto";         // auto | default | número de MB (stream_budget)
        public bool AutoUpdate = true;
        public bool Intro = false;
        public bool FirstPlayDone = false;
        public string SaveSet = "";            // id de la partida elegida (Rampa\partidas\<id>)
        public string Profile = "";            // perfil gráfico aplicado: "" (ninguno), minimo, bajo, equilibrado, alto, ultra
        public int LastExit = 0;               // código con el que se cerró el juego la última vez
        public string LastExitAt = "";         // cuándo (ISO), para relacionarlo con el play.log
        public bool LeftoversOffered = false;  // ya se ofreció borrar los restos de LarpCity al cambiar a VODKA
        public string FilePath = "";

        // Variables de VODKA que pone el launcher al arrancar (las que no tienen sitio en settings.ini).
        // Clave = nombre de la variable (LARP_...), valor tal cual. Vacío = no se pone.
        public readonly SortedDictionary<string, string> Env = new SortedDictionary<string, string>(StringComparer.Ordinal);

        public static readonly string[] MemoryValues = { "auto", "default", "3500", "3000", "2500", "2000", "1500" };

        public static string Locate()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string p = Path.Combine(exeDir, "LarpLauncher.ini");
            if (Core.IsWritableDir(exeDir)) return p;
            string alt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LarpLauncher");
            Directory.CreateDirectory(alt);
            return Path.Combine(alt, "LarpLauncher.ini");
        }

        public static Config Load() { return LoadFrom(Locate()); }

        public static Config LoadFrom(string path)
        {
            var c = new Config();
            c.FilePath = path;
            if (!File.Exists(c.FilePath)) return c;
            foreach (string raw in File.ReadAllLines(c.FilePath, Encoding.UTF8))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0) continue;
                string k = raw.Substring(0, eq).Trim().ToLowerInvariant();
                string v = raw.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "carpeta_instalacion": c.InstallDir = v; break;
                    case "carpeta_juego": c.GameDir = v; break;
                    // canal, canal_larp, version_anterior y saltar_version eran de las versiones de LarpCity: ya no valen.
                    case "vodka_anterior": c.PrevTag = v; break;
                    case "vodka_saltar": c.SkipTag = v; break;
                    case "restos_larp_ofrecidos": c.LeftoversOffered = v == "1"; break;
                    case "consola": c.Console = (v == "s" || v == "x") ? v : ""; break;
                    case "resolucion": if (Catalog.Resolutions.Contains(v)) c.Resolution = v; break;
                    case "fps": c.LegacyFps = v; break;   // ahora va en settings.ini, donde F10 lo puede cambiar
                    case "memoria": if (MemoryValues.Contains(v)) c.Memory = v; break;
                    case "actualizar_solo": c.AutoUpdate = v != "0"; break;
                    case "intro": c.Intro = v == "1"; break;
                    case "primera_partida_hecha": c.FirstPlayDone = v == "1"; break;
                    case "partida": c.SaveSet = v; break;
                    case "perfil": c.Profile = v; break;
                    case "ultima_salida": int.TryParse(v, out c.LastExit); break;
                    case "ultima_salida_fecha": c.LastExitAt = v; break;
                    default:
                        if (k.StartsWith("env.larp_") && v != "") c.Env[k.Substring(4).ToUpperInvariant()] = v;
                        break;
                }
            }
            // De LarpCity: su panel admitía «mini» y «medium» (VODKA, 0 o 1), y su desbloqueo de la generación de fotogramas
            // se pedía con 1 (VODKA lo pone solo; aquí solo se guarda «off» para quitarlo).
            string ov;
            if (c.Env.TryGetValue("LARP_PERF_OVERLAY", out ov) && ov != "1") c.Env.Remove("LARP_PERF_OVERLAY");
            if (c.Env.TryGetValue("LARP_MFG_UNLOCKER", out ov) && ov != "off") c.Env.Remove("LARP_MFG_UNLOCKER");
            return c;
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("; Ajustes de Rampa. Se pueden cambiar desde el propio launcher.");
            sb.AppendLine("carpeta_instalacion = " + InstallDir);
            sb.AppendLine("carpeta_juego = " + GameDir);
            sb.AppendLine("vodka_anterior = " + PrevTag);
            sb.AppendLine("vodka_saltar = " + SkipTag);
            sb.AppendLine("consola = " + Console);
            sb.AppendLine("resolucion = " + Resolution);
            if (LegacyFps != "") sb.AppendLine("fps = " + LegacyFps);
            sb.AppendLine("memoria = " + Memory);
            sb.AppendLine("actualizar_solo = " + (AutoUpdate ? "1" : "0"));
            sb.AppendLine("intro = " + (Intro ? "1" : "0"));
            sb.AppendLine("primera_partida_hecha = " + (FirstPlayDone ? "1" : "0"));
            sb.AppendLine("partida = " + SaveSet);
            sb.AppendLine("perfil = " + Profile);
            sb.AppendLine("ultima_salida = " + LastExit);
            sb.AppendLine("ultima_salida_fecha = " + LastExitAt);
            sb.AppendLine("restos_larp_ofrecidos = " + (LeftoversOffered ? "1" : "0"));
            foreach (var kv in Env)
                if (kv.Value != "") sb.AppendLine("env." + kv.Key.ToLowerInvariant() + " = " + kv.Value);
            try { File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception e) { Core.Log("No pude guardar los ajustes: " + e.Message); }
        }
    }

    // ------------------------------------------------------------------------------------------
    // Lógica sin interfaz: GPU, GitHub, descarga, instalación, opciones, juego.
    // ------------------------------------------------------------------------------------------
    class Gpu
    {
        public string Name = "";
        public string Vendor = "otra";   // nvidia | amd | intel | otra
        public long Vram;                // bytes
        public string DriverVersion = "";  // la del registro, p. ej. 32.0.15.6094
        public double VramGb { get { return Vram / 1073741824.0; } }
        // Versión del driver como la anuncia el fabricante (NVIDIA: 560.94).
        public string DriverText
        {
            get
            {
                var p = DriverVersion.Split('.');
                if (Vendor == "nvidia" && p.Length == 4 && p[2].Length >= 1 && p[3].Length == 4)
                {
                    string five = p[2].Substring(p[2].Length - 1) + p[3];
                    return five.Substring(0, 3) + "." + five.Substring(3);
                }
                return DriverVersion;
            }
        }
        public string VramText { get { return Vram > 0 ? Math.Round(Vram / 1073741824.0) + " GB" : "memoria desconocida"; } }
    }

    class Release
    {
        public string Tag = "", Title = "", Url = "", AssetName = "", Sha256 = "", Published = "", Notes = "", SumsUrl = "";
        public string LocalZip = "";   // el paquete guardado en Rampa\motores, si ya no se puede descargar
        public long Size;
        public bool Pre;
    }

    // Lo que una versión de VODKA le hace a los gráficos ya preparados, según sus notas.
    enum ShaderImpact { Unknown, None, Rebuild }

    class SelfUpdate
    {
        public Version Ver;
        public string Tag = "", Url = "", Sha256 = "";
        public long Size;
    }

    static partial class Core
    {
        public const string SelfRepo = "SrCapuchino/larp-launcher";

        public static Version OwnVersion
        {
            get { var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); }
        }
        public static string OwnExe { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }

        // Versión publicada del launcher más nueva que la nuestra, o null.
        public static SelfUpdate FindSelfUpdate()
        {
            var r = Json(GetString("https://api.github.com/repos/" + SelfRepo + "/releases/latest")) as Dictionary<string, object>;
            if (r == null) return null;
            var m = Regex.Match(Str(r, "tag_name"), @"(\d+)\.(\d+)\.(\d+)");
            if (!m.Success) return null;
            var v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            if (v <= OwnVersion) return null;
            var assets = r.ContainsKey("assets") ? r["assets"] as object[] : null;
            if (assets == null) return null;
            foreach (object o in assets)
            {
                var a = o as Dictionary<string, object>;
                if (a == null || !Str(a, "name").Equals("LarpLauncher.exe", StringComparison.OrdinalIgnoreCase)) continue;
                var u = new SelfUpdate();
                u.Ver = v; u.Tag = Str(r, "tag_name"); u.Url = Str(a, "browser_download_url");
                u.Size = a.ContainsKey("size") ? Convert.ToInt64(a["size"]) : 0;
                string dg = Str(a, "digest");
                if (dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) u.Sha256 = dg.Substring(7).ToLowerInvariant();
                return u;
            }
            return null;
        }

        // Descarga la versión nueva y la pone en lugar del .exe actual (Windows deja renombrar un .exe abierto).
        // El viejo queda como <nombre>.old y se borra en el siguiente arranque.
        public static void ApplySelfUpdate(SelfUpdate u, Action<string, int> progress)
        {
            string exe = OwnExe;
            string dir = Path.GetDirectoryName(exe);
            string fresh = exe + ".new";
            string old = exe + ".old";
            Download(u.Url, fresh, u.Size, (done, total) =>
                progress("Actualizando el launcher a " + u.Tag + "...", total > 0 ? (int)(done * 100 / total) : 0));
            if (u.Sha256 != "" && Sha256Of(fresh) != u.Sha256)
            {
                File.Delete(fresh);
                throw new Exception("la descarga del launcher está dañada (SHA-256 distinto)");
            }
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(fresh, exe); }
            catch { File.Move(old, exe); throw; }
            Log("Launcher actualizado a " + u.Tag + " en " + dir);
        }

        public static void CleanOldSelf()
        {
            string old = OwnExe + ".old";
            for (int i = 0; i < 10 && File.Exists(old); i++)
            {
                try { File.Delete(old); } catch { Thread.Sleep(300); }
            }
            try { if (File.Exists(OwnExe + ".new")) File.Delete(OwnExe + ".new"); } catch { }
        }
        public const string GameExe = "game_scarlett_master.exe";

        public static Action<string> LogSink = delegate { };
        public static void Log(string s) { LogSink(s); }

        public static bool IsWritableDir(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string t = Path.Combine(dir, ".prueba-escritura-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(t, "x");
                File.Delete(t);
                return true;
            }
            catch { return false; }
        }

        // ---- GPU (registro de Windows: da la VRAM real, WMI la corta en 4 GB) ----
        public static List<Gpu> DetectGpus()
        {
            var list = new List<Gpu>();
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return list;
                    foreach (string sub in cls.GetSubKeyNames())
                    {
                        if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
                        try
                        {
                            using (var k = cls.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string name = Convert.ToString(k.GetValue("DriverDesc") ?? "");
                                string prov = Convert.ToString(k.GetValue("ProviderName") ?? "");
                                if (name == "" || name.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0
                                    || name.IndexOf("Basic Render", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                var g = new Gpu();
                                g.Name = name;
                                string both = (name + " " + prov).ToLowerInvariant();
                                if (both.Contains("nvidia")) g.Vendor = "nvidia";
                                else if (both.Contains("radeon") || both.Contains("amd") || both.Contains("advanced micro")) g.Vendor = "amd";
                                else if (both.Contains("intel")) g.Vendor = "intel";
                                g.Vram = ReadMem(k.GetValue("HardwareInformation.qwMemorySize"));
                                if (g.Vram <= 0) g.Vram = ReadMem(k.GetValue("HardwareInformation.MemorySize"));
                                g.DriverVersion = Convert.ToString(k.GetValue("DriverVersion") ?? "");
                                if (list.Any(x => x.Name == g.Name && x.Vram == g.Vram)) continue;
                                list.Add(g);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception e) { Log("No pude leer las tarjetas gráficas: " + e.Message); }
            return list;
        }

        static long ReadMem(object v)
        {
            if (v == null) return 0;
            if (v is long) return (long)v;
            if (v is int) return (long)(uint)(int)v;
            var b = v as byte[];
            if (b != null && b.Length >= 8) return BitConverter.ToInt64(b, 0);
            if (b != null && b.Length >= 4) return BitConverter.ToUInt32(b, 0);
            return 0;
        }

        public static Gpu MainGpu(List<Gpu> gpus)
        {
            // Con una NVIDIA presente se usa esa (los Ryzen traen una "AMD Radeon Graphics" integrada al lado).
            var nv = gpus.Where(g => g.Vendor == "nvidia").OrderByDescending(g => g.Vram).FirstOrDefault();
            if (nv != null) return nv;
            var amd = gpus.Where(g => g.Vendor == "amd").OrderByDescending(g => g.Vram).FirstOrDefault();
            if (amd != null) return amd;
            return gpus.OrderByDescending(g => g.Vram).FirstOrDefault();
        }

        public static bool RecommendSeriesX(Gpu g) { return g != null && g.Vram >= 15L * 1073741824; }

        // ---- HTTP ----
        static HttpWebRequest Req(string url)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Rampa/2.0";
            r.Timeout = 30000;
            r.ReadWriteTimeout = 60000;
            r.AllowAutoRedirect = true;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            return r;
        }

        public static string GetString(string url)
        {
            var r = Req(url);
            r.Accept = "application/vnd.github+json";
            try
            {
                using (var resp = (HttpWebResponse)r.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException we)
            {
                var hr = we.Response as HttpWebResponse;
                if (hr != null && (int)hr.StatusCode == 403)
                    throw new Exception("GitHub ha limitado las consultas (demasiadas en una hora). Prueba más tarde.");
                throw;
            }
        }

        static object Json(string s)
        {
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser.DeserializeObject(s);
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : "";
        }

        public static void Download(string url, string dest, long expected, Action<long, long> progress)
        {
            Exception last = null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    var r = Req(url);
                    r.Accept = "application/octet-stream";
                    using (var resp = (HttpWebResponse)r.GetResponse())
                    using (var src = resp.GetResponseStream())
                    using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                    {
                        long total = resp.ContentLength > 0 ? resp.ContentLength : expected;
                        var buf = new byte[1 << 16];
                        long done = 0;
                        int n;
                        var sw = Stopwatch.StartNew();
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            dst.Write(buf, 0, n);
                            done += n;
                            if (sw.ElapsedMilliseconds > 150) { progress(done, total); sw.Restart(); }
                        }
                        progress(done, total);
                        if (expected > 0 && done != expected) throw new IOException("descarga incompleta (" + done + " de " + expected + " bytes)");
                    }
                    return;
                }
                catch (Exception e)
                {
                    last = e;
                    Log("Fallo al descargar (intento " + attempt + " de 3): " + e.Message);
                    Thread.Sleep(2000 * attempt);
                }
            }
            throw new Exception("No se pudo descargar: " + (last != null ? last.Message : "?"));
        }

        public static string Sha256Of(string file)
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        public static long FreeBytes(string dir)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace; }
            catch { return -1; }
        }

        // ---- archivos .ini ----
        public static Dictionary<string, string> ReadIni(string path)
        {
            var d = new Dictionary<string, string>();
            foreach (string line in File.ReadAllLines(path))
            {
                string t = Regex.Replace(line, "[;#].*$", "").Trim();
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                d[t.Substring(0, eq).Trim().ToLowerInvariant()] = t.Substring(eq + 1).Trim();
            }
            return d;
        }

        // ---- Juego ----
        public static string FindGameDir(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
            var q = new Queue<KeyValuePair<string, int>>();
            q.Enqueue(new KeyValuePair<string, int>(root, 0));
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                if (File.Exists(Path.Combine(cur.Key, GameExe))) return cur.Key;
                if (cur.Value >= 4) continue;
                string[] subs;
                try { subs = Directory.GetDirectories(cur.Key); } catch { continue; }
                foreach (string s in subs)
                {
                    string n = Path.GetFileName(s).ToLowerInvariant();
                    if (n == "$recycle.bin" || n == "windows" || n == "system volume information" || n == "larp" || n == "rampa") continue;
                    q.Enqueue(new KeyValuePair<string, int>(s, cur.Value + 1));
                }
            }
            return null;
        }

        // null si todo bien; si no, un aviso (no bloquea).
        public static string GameWarning(string gameDir)
        {
            if (!Directory.GetFiles(gameDir, "*.rpf").Any())
                return "no veo archivos .rpf junto al juego. Puede que la copia esté incompleta.";
            if (!File.Exists(Path.Combine(gameDir, @"data\ttdb\graphics\ttdb_graphics.ttpf")))
                return "falta data\\ttdb\\graphics\\ttdb_graphics.ttpf. Sin él, el juego se cierra tras la pantalla de título.";
            return null;
        }

        public static bool IsInside(string child, string parent)
        {
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(parent)) return false;
            string c = Path.GetFullPath(child).TrimEnd('\\') + "\\";
            string p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }

        // Nombres (en minúsculas, sin .exe) de los programas abiertos, para avisar de los que molestan al juego.
        public static List<string> RunningNames()
        {
            try { return Process.GetProcesses().Select(p => { try { return p.ProcessName.ToLowerInvariant(); } catch { return ""; } }).Where(n => n != "").Distinct().ToList(); }
            catch { return new List<string>(); }
        }

        // Activa la programación de GPU acelerada por hardware (HwSchMode = 2). Pide administrador; vale tras reiniciar.
        public static int? EnableHags()
        {
            string reg = Path.Combine(Environment.SystemDirectory, "reg.exe");
            return RunElevated(reg, "add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\" /v HwSchMode /t REG_DWORD /d 2 /f");
        }

        // Ejecuta con permiso de administrador (Windows enseña su ventana de UAC). Devuelve el código de salida, o null si se canceló.
        public static int? RunElevated(string file, string args, string workDir = null)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = true; psi.Verb = "runas"; psi.WindowStyle = ProcessWindowStyle.Hidden;
                if (workDir != null) psi.WorkingDirectory = workDir;
                using (var p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return null; throw; }
        }

        // Portátiles / PCs con gráfica integrada: Windows → Gráficos → Alto rendimiento para vodka.exe.
        public static void SetHighPerformanceGpu(string exe)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"))
                    k.SetValue(exe, "GpuPreference=2;", RegistryValueKind.String);
            }
            catch (Exception e) { Log("No pude marcar la GPU de alto rendimiento: " + e.Message); }
        }

        public static string ExitAdvice(int code, Gpu gpu)
        {
            switch (code)
            {
                case 0: return null;
                case -2005270523: // 0x887A0005
                    return "La tarjeta gráfica se ha reiniciado (error 0x887A0005).\n\n"
                        + "• Pulsa «Hacer el ajuste» (ajuste de NVIDIA) si aparece.\n"
                        + "• Usa el modo Series S.\n"
                        + "• En Gráficos baja el «Presupuesto de texturas» o elige el perfil Bajo.";
                case -2005270522: // 0x887A0006
                    return "La tarjeta gráfica se ha colgado (error 0x887A0006).\n\nActualiza el driver de la gráfica, usa Series S y en Gráficos baja el «Presupuesto de texturas».";
                case -1073740791:
                    return "Se ha usado la gráfica equivocada o se ha quedado sin memoria de vídeo.\n\nUsa el modo Series S y en Gráficos elige el perfil Mínimo.";
                case -1073741819:
                    return (gpu != null && gpu.Vendor != "nvidia")
                        ? "El programa se ha cerrado por un fallo (0xC0000005). VODKA solo funciona con gráficas NVIDIA RTX."
                        : "El programa se ha cerrado por un fallo (0xC0000005).\n\nCrea un informe de errores y compártelo con los de VODKA (" + EngineIssues + ").";
                case -2147483645:
                    return "El juego se ha cerrado por un fallo interno.\n\nSuele ser una copia del juego incompleta: comprueba que existe data\\ttdb\\graphics\\ttdb_graphics.ttpf en la carpeta del juego.";
                case -1073741515:
                    return "Falta un componente de Windows (Visual C++). Instala «Visual C++ 2015-2022 x64» desde https://aka.ms/vs/17/release/vc_redist.x64.exe";
                default:
                    return "El juego se ha cerrado con el código " + code + " (0x" + code.ToString("X8") + ").\n\nPuedes crear un informe de errores para pedir ayuda.";
            }
        }
    }

    // ------------------------------------------------------------------------------------------
    // Selector de carpetas moderno (el de Windows Vista+), con respaldo al clásico.
    // ------------------------------------------------------------------------------------------
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
            void GetResults(out IntPtr ppenum);
            void GetSelectedItems(out IntPtr ppsai);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem ppv);

        // owner: ventana dueña (HWND). null si se cancela. Si Windows no tiene el diálogo moderno, lanza excepción.
        public static string Pick(IntPtr owner, string title, string initial)
        {
            var dlg = (IFileOpenDialog)new FileOpenDialogRCW();
            dlg.SetOptions(0x20 | 0x40 | 0x800); // PICKFOLDERS | FORCEFILESYSTEM | PATHMUSTEXIST
            dlg.SetTitle(title);
            dlg.SetOkButtonLabel("Elegir esta carpeta");
            if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial))
            {
                IShellItem item;
                SHCreateItemFromParsingName(initial, IntPtr.Zero, typeof(IShellItem).GUID, out item);
                dlg.SetFolder(item);
            }
            int hr = dlg.Show(owner);
            if (hr != 0) return null;
            IShellItem res;
            dlg.GetResult(out res);
            string path;
            res.GetDisplayName(0x80058000, out path); // SIGDN_FILESYSPATH
            return path;
        }
    }

    // ------------------------------------------------------------------------------------------
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            ServicePointManager.DefaultConnectionLimit = 8;

            if (args.Length >= 1 && args[0] == "--prueba") return SelfTest(args);
            if (args.Length >= 2 && args[0] == "--prueba-autoactualizacion") return SelfUpdateTest(args[1]);
            if (args.Length >= 4 && args[0] == "--prueba-partidas") return SavesTest(args[1], args[2], args[3]);
            if (args.Length >= 2 && args[0] == "--captura") return Capture(args[1]);
            if (args.Length >= 3 && args[0] == "--preparar") return Prepare(args);

            if (args.Length >= 2 && args[0] == "--icono") return Gui.WriteIcon(args[1]);
            if (args.Length >= 3 && args[0] == "--prueba-mods") return ModsTest(args[1], args[2], args.Length >= 4 ? args[3] : null);
            if (args.Length >= 3 && args[0] == "--prueba-estadisticas") return StatsTest(args[1], args[2]);
            if (args.Length >= 8 && args[0] == "--prueba-consejos") return AdviceTest(args);
            if (args.Length >= 3 && args[0] == "--prueba-cambio") return SwitchTest(args[1], args[2]);
            if (args.Length >= 3 && args[0] == "--prueba-vodka") return VodkaTest(args[1], args[2]);
            if (args.Length >= 2 && args[0] == "--prueba-pc")
            {
                var h = Hardware.Detect("");
                File.WriteAllText(args[1], "gpu " + (h.Gpu == null ? "-" : h.Gpu.Name + " " + h.Gpu.VramGb.ToString("0.0")) + "\r\nhags " + h.Hags
                    + "\r\nabiertos " + string.Join(" ", Core.RunningNames().Where(n => new[] { "rtss", "msiafterburner", "ds4windows", "dsx", "rewasd", "x360ce", "joytokey", "antimicrox", "discord" }.Contains(n))));
                return 0;
            }
            if (args.Length >= 4 && args[0] == "--prueba-arranque") return LaunchTest(args[1], args[2], args[3]);

            bool created;
            using (var mutex = new Mutex(true, "LarpLauncher-una-sola-ventana", out created))
            {
                if (!created)
                {
                    // Tras actualizarse, la versión vieja tarda un momento en cerrarse.
                    bool got = false;
                    if (args.Contains("--tras-actualizar"))
                    {
                        try { got = mutex.WaitOne(20000); } catch (AbandonedMutexException) { got = true; }
                    }
                    if (!got) { Gui.AlreadyOpen(); return 0; }
                }
                Gui.Run(false, null);
                try { mutex.ReleaseMutex(); } catch { }
            }
            return 0;
        }

        // Lo mismo que «Instalar y preparar», sin ventana, para dejarle el launcher listo a alguien:
        //   --preparar <carpetaJuego> <archivoLog> [partida.zip nombre]
        // Instala junto al exe (como la ventana), guarda las carpetas en LarpLauncher.ini y, si se da,
        // importa una partida y la deja elegida. No abre el juego.
        static int Prepare(string[] a)
        {
            string log = a[2];
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            try
            {
                var cfg = Config.Load();
                string inst = cfg.InstallDir != "" ? cfg.InstallDir : AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                string game = Core.FindGameDir(a[1]);
                if (game == null) throw new Exception("no encuentro game_scarlett_master.exe en " + a[1]);
                string warn = Core.GameWarning(game);
                if (warn != null) Core.Log("Aviso: " + warn);
                if (!Core.IsWritableDir(inst)) throw new Exception("no puedo escribir en " + inst);

                cfg.InstallDir = inst;
                cfg.GameDir = game;
                cfg.Save();

                var gpus = Core.DetectGpus();
                var gpu = Core.MainGpu(gpus);
                Core.Log("Gráfica: " + (gpu == null ? "?" : gpu.Name + " " + gpu.VramText));
                foreach (string problem in Core.MigrateFromLarp(inst)) Core.Log("Aviso: " + problem);
                var rel = Core.FindRelease();
                Core.Log("Versión elegida: VODKA " + rel.Tag);
                int last = -10;
                Core.Install(rel, inst, (t, p) => { if (p < 0 || p >= last + 10) { last = p; Core.Log(t + (p >= 0 ? " " + p + " %" : "")); } });
                if (gpus.Count > 1) Core.SetHighPerformanceGpu(Core.EngineExe(inst));
                Core.Log("Instalado VODKA " + Core.InstalledTag(inst) + " en " + Core.EngineDir(inst) + ", juego en " + game);

                Saves.EnsureLibrary(inst);
                if (a.Length >= 5)
                {
                    var s = Saves.ImportZip(inst, a[3], a[4]);
                    cfg.SaveSet = s.Id;
                    cfg.Save();
                    Core.Log("Partida «" + s.Name + "» importada y elegida: " + s.Summary);
                }
                Core.Log("LISTO");
                return 0;
            }
            catch (Exception e) { Core.Log("ERROR: " + e.Message); return 1; }
        }

        // Capturas de cada página (para revisar el diseño sin tocar nada): <base>-inicio.png, -partidas.png...
        // Prueba de los mods sobre una carpeta de mentira: descarga, activa, ajusta, quita y respeta un archivo ajeno.
        // Prueba de las estadísticas sobre una copia de Rampa (no abre el juego): <inst> con partidas, data y LarpLauncher.log al lado.
        // Consejos para el play.log de otro PC: --prueba-consejos <inst> <play.log> <salida> <gráfica> <MB de vídeo> <memoria> <fps> [resolución]
        // (<inst> es una carpeta con Rampa\data\7952987A\settings.ini de ese PC; no se toca nada; en la gráfica, «-» por espacio).
        static int AdviceTest(string[] a)
        {
            try
            {
                var cfg = new Config { InstallDir = a[1], Memory = a[6] };
                if (a.Length > 8) cfg.Resolution = a[8];
                var p = new Analysis.SessionParser(); p.FeedFile(a[2]);
                var hw = new Hardware { Gpu = new Gpu { Name = a[4].Replace('-', ' '), Vendor = "nvidia", Vram = long.Parse(a[5]) * 1048576L } };
                hw.Class = GpuClass.Of(hw.Gpu);
                var sb = new StringBuilder();
                var s = p.S;
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "fps {0:0.0}  bajos {1:0.0}  gráfica {2:0}%  espera a la gráfica {7:0}%  vram {3}/{4}  rechazos/min {5}  presupuesto {6}",
                    s.AvgFps, s.LowFps, s.AvgBusy, s.VramPeak, s.VramBudget, s.StreamRefusalsMax, s.StreamBudgetMb, s.AvgGpuWait * 100));
                foreach (var ad in Analysis.Advise(s, hw, new SettingsStore(cfg), int.Parse(a[7]), 0))
                    sb.AppendLine("- " + ad.Title + ": " + ad.Detail + "\r\n    " + string.Join(", ", ad.Changes.Select(c => c.Key + "=" + c.Value)) + (ad.Action != "" ? " [" + ad.Action + "]" : ""));
                // Lo que ocupan otros programas en la gráfica de este PC, y el aviso que daría con la de la prueba.
                var mine = Core.MainGpu(Core.DetectGpus());
                var users = Hardware.VramUsers(mine);
                sb.AppendLine("otros programas en la gráfica de este PC (" + (mine != null ? mine.Name : "?") + "): " + string.Join(", ", users.Select(u => u.Key + " " + u.Value + " MB")));
                var va = Analysis.VramUsersAdvice(hw, users);
                if (va != null) sb.AppendLine("- " + va.Title + ": " + va.Detail);
                File.WriteAllText(a[3], sb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception e) { File.WriteAllText(a[3], e.ToString()); return 1; }
        }

        // Versiones de VODKA en GitHub, lo que dicen sus notas de los gráficos, el ini viejo, y el paso desde LarpCity
        // sobre una carpeta de mentira: --prueba-vodka <carpeta> <salida>
        static int VodkaTest(string dir, string outFile)
        {
            var sb = new StringBuilder();
            bool ok = true;
            Action<bool, string> check = (c, what) => { sb.AppendLine((c ? "OK    " : "FALLO ") + what); if (!c) ok = false; };
            Core.LogSink = s => sb.AppendLine("      log: " + s);
            try
            {
                var rel = Core.FindRelease();
                sb.AppendLine("última: " + rel.Tag + " " + rel.AssetName + " " + rel.Size + " sha=" + rel.Sha256 + " sums=" + rel.SumsUrl);
                check((rel.Sha256.Length == 64 || rel.SumsUrl != "") && rel.Url.EndsWith("/" + Core.EngineAsset) && Core.CompareVersions(rel.Tag, "v0.9.2") > 0 && !rel.Pre, "trae el zip con su huella, va por delante de las v0.x y no es de prueba");
                var list = Core.KnownReleases.OrderBy(r => Core.VersionKey(r.Tag), Core.VersionComparer).ToList();
                for (int i = 0; i < list.Count; i++)
                    sb.AppendLine("  " + list[i].Tag + ": " + Core.NotesImpact(list[i].Notes) + (i > 0 ? "   (desde " + list[i - 1].Tag + ": " + Core.UpdateImpact(list[i - 1].Tag, list[i].Tag) + ")" : ""));
                if (list.Count > 3) sb.AppendLine("  de " + list[list.Count - 4].Tag + " a " + rel.Tag + ": " + Core.UpdateImpact(list[list.Count - 4].Tag, rel.Tag));
                var back = list.Count > 1 ? Core.FindReleaseByTag(list[list.Count - 2].Tag, "") : null;
                check(back != null && (back.Sha256 != "" || back.SumsUrl != ""), "volver: encuentra la anterior con su huella");
                check(Core.CompareVersions("v0.6.3", "v0.6.2") > 0 && Core.CompareVersions("v0.10.0", "v0.9.9") > 0 && Core.CompareVersions("v0.5.0", "v0.4.15") > 0, "orden de versiones");
                check(Core.NotesImpact("No settings reset or shader cache deletion is needed. The shader pack is unchanged, with 0% shader translation cache invalidation.") == ShaderImpact.None, "notas: 0% invalidation");
                check(Core.NotesImpact("**Keep your shader cache.** This release invalidates 0% of translated shaders") == ShaderImpact.None, "notas: keep your shader cache");
                check(Core.NotesImpact("> **One-time shader recompile:** your shader cache will rebuild once after updating") == ShaderImpact.Rebuild, "notas: recompile");
                check(Core.NotesImpact("triggers a one-time CPU DXIL re-translation and recompiles only the ~5% of pipelines") == ShaderImpact.Rebuild, "notas: re-translation");
                check(Core.NotesImpact("Upgrading from v0.7.6 triggers a one-time shader translation and pipeline rebuild. Keep your existing cache folder so blobs can be reused.") == ShaderImpact.Rebuild, "notas: rebuild aunque diga keep your cache");
                check(Core.NotesImpact("Keep your existing shader cache. v0.7.6 preserves cached blobs with zero full shader rebuild.") == ShaderImpact.None, "notas: zero full shader rebuild");
                check(Core.NotesImpact("The launcher offers it to you. Your saves, settings and shaders stay.") == ShaderImpact.None, "notas: shaders stay");
                check(Core.NotesImpact("- The first start can take longer, because some shaders are prepared again.") == ShaderImpact.Rebuild, "notas: prepared again");
                check(Core.NotesImpact("**The first start takes longer,** because Native prepares its shaders again.") == ShaderImpact.Unknown, "notas: lo de Native no cuenta");
                check(Core.UpdateImpact("v0.8.1", "v1.1.5") == ShaderImpact.Rebuild && Core.CompareVersions("v1.1.6-beta.1", "v1.1.6") < 0, "del VODKA original a Vodka Continued: rehace una parte");
                check(Core.FindReleaseByTag("v0.8.1", dir) == null, "una v0.x sin copia guardada: no se busca en internet");
                check(Core.NotesImpact("Fixed the minimap.") == ShaderImpact.Unknown, "notas: no dicen nada");

                Directory.CreateDirectory(dir);
                string ini = Path.Combine(dir, "viejo.ini");
                File.WriteAllText(ini, "canal_larp = arreglos\r\nversion_anterior = v1.3.1-rc.3\r\nsaltar_version = v1.3.1-rc.4\r\nfps = 30\r\nenv.larp_perf_overlay = mini\r\nenv.larp_mfg_unlocker = 1\r\nenv.larp_display_mode = borderless\r\n");
                var c1 = Config.LoadFrom(ini);
                check(c1.PrevTag == "" && c1.SkipTag == "" && c1.LegacyFps == "30" && c1.Resolution == "default", "ini viejo: sin versiones de LarpCity, guarda los fps para pasarlos");
                check(!c1.Env.ContainsKey("LARP_PERF_OVERLAY") && !c1.Env.ContainsKey("LARP_MFG_UNLOCKER") && c1.Env["LARP_DISPLAY_MODE"] == "borderless", "ini viejo: variables adaptadas a VODKA");
                c1.PrevTag = "v0.6.2"; c1.SkipTag = "v0.6.3"; c1.LeftoversOffered = true; c1.Save();
                var c2 = Config.LoadFrom(ini);
                check(c2.PrevTag == "v0.6.2" && c2.SkipTag == "v0.6.3" && c2.LeftoversOffered, "se guardan anterior, saltada y restos ofrecidos");

                // Ajustes donde VODKA los lee: resolución al arrancar; fps, ventana y HDR en settings.ini; fuera lo de LarpCity.
                string mi = Path.Combine(dir, "migra");
                string sini = Path.Combine(Core.HomeDir(mi), "data", Saves.TitleId, "settings.ini");
                Directory.CreateDirectory(Path.GetDirectoryName(sini));
                File.WriteAllText(sini, "; mío\r\n[picture]\r\nlanguage = default\r\nresolution = 2560x1440\r\nframe_rate = default\r\nupscaler = dlss ; comentario\r\n"
                    + "upscaler_mode = quality\r\nray_reconstruction = on\r\n[untested]\r\nobject_detail_distance = default\r\ntexture_distance_all = default\r\ngrass_lod = 0.75\r\n"
                    + "[layer]\r\npipeline_cache_dir = default\r\nkeep_graphics_pipelines = default\r\n");
                var c3 = new Config { InstallDir = mi, FilePath = Path.Combine(dir, "migra.ini"), LegacyFps = "40" };
                c3.Env["LARP_DISPLAY_MODE"] = "windowed"; c3.Env["LARP_HDR"] = "1"; c3.Env["LARP_PIPELINE_WAIT_MS"] = "4"; c3.Env["LARP_DLSS_PRESET"] = "M";
                SettingsMigration.Run(c3);
                var c4 = Config.LoadFrom(c3.FilePath);
                var gs = Core.ReadIni(sini);
                string after = File.ReadAllText(sini);
                check(c4.Resolution == "2560x1440" && c4.LegacyFps == "" && c4.Env.Count == 1 && c4.Env["LARP_DLSS_PRESET"] == "M",
                    "migración: resolución al launcher, sin variables que fijen F10: " + string.Join(",", c4.Env.Keys));
                check(!gs.ContainsKey("resolution") && !gs.ContainsKey("language") && !gs.ContainsKey("object_detail_distance") && !gs.ContainsKey("texture_distance_all")
                    && !gs.ContainsKey("pipeline_cache_dir") && !after.Contains("[layer]"), "migración: fuera la resolución y lo de LarpCity de settings.ini");
                check(gs["frame_rate"] == "40" && gs["display_mode"] == "windowed" && gs["hdr"] == "on" && gs["upscaler_mode"] == "quality" && gs["grass_lod"] == "0.75"
                    && after.Contains("upscaler = dlss ; comentario") && after.StartsWith("; mío"), "migración: fps, ventana y HDR a settings.ini; lo demás igual");
                check(Regex.Matches(after, "^frame_rate", RegexOptions.Multiline).Count == 1, "migración: frame_rate una sola vez");
                SettingsMigration.Run(c4);
                check(File.ReadAllText(sini) == after, "migración: la segunda vez no cambia nada");
                var st = new SettingsStore(c4);
                check(Profiles.Res(new Hardware { ScreenW = 2560, ScreenH = 1440 }, 1440) == "2560x1440" && Profiles.Res(new Hardware { ScreenW = 1920, ScreenH = 1200 }, 1440) == "1920x1200"
                    && Profiles.Res(new Hardware { ScreenW = 3440, ScreenH = 1440 }, 1440) == "3440x1440" && Profiles.Res(new Hardware { ScreenW = 5120, ScreenH = 1440 }, 1440) == "2560x1440"
                    && Profiles.Res(new Hardware { ScreenW = 1920, ScreenH = 1080 }, 2160) == "1920x1080", "perfiles: resolución según la pantalla");
                var h6 = new Hardware { ScreenW = 1920, ScreenH = 1080, Gpu = new Gpu { Name = "NVIDIA GeForce RTX 3050", Vendor = "nvidia", Vram = 6L << 30 } };
                check(Analysis.Recommend(h6).ProfileId == "patata", "6 GB: se recomienda Patata");
                var cp = new Config { InstallDir = Path.Combine(dir, "patata"), FilePath = Path.Combine(dir, "patata.ini") };
                var sp = new SettingsStore(cp);
                Profiles.Apply(Profiles.Find("patata"), sp, h6, cp);   // sin saber que tiene DLSS (sin Class): FSR
                var gp = Core.ReadIni(new SettingsFile(cp.InstallDir).Path);
                check(cp.Resolution == "1280x720" && gp["upscaler_mode"] == "quality" && gp["texture_detail"] == "2 levels down" && gp["frame_rate"] == "30" && gp["traffic_density"] == "50%"
                    && !cp.Env.ContainsKey("LARP_DLSS_PRESET") && Profiles.Current(new SettingsStore(cp), h6).Id == "patata", "Patata sin DLSS: 720p en Calidad, texturas -2, 30 fps, menos tráfico; se reconoce");
                h6.Class = GpuClass.Of(h6.Gpu);
                Profiles.Apply(Profiles.Find("patata"), new SettingsStore(cp), h6, cp);
                gp = Core.ReadIni(new SettingsFile(cp.InstallDir).Path);
                check(cp.Resolution == "1920x1080" && gp["upscaler"] == "dlss" && gp["upscaler_mode"] == "ultra performance" && gp["draw_scale"] == "70%"
                    && cp.Env.ContainsKey("LARP_DLSS_PRESET") && cp.Env["LARP_DLSS_PRESET"] == "L" && Profiles.Current(new SettingsStore(cp), h6).Id == "patata",
                    "Patata con DLSS: 1080p en Ultra rendimiento con el modelo L; se reconoce");
                Profiles.Apply(Profiles.Find("minimo"), new SettingsStore(cp), h6, cp);
                gp = Core.ReadIni(new SettingsFile(cp.InstallDir).Path);
                check(cp.Resolution == "1920x1080" && gp["traffic_density"] == "default" && gp["draw_scale"] == "default" && !cp.Env.ContainsKey("LARP_DLSS_PRESET")
                    && Profiles.Current(new SettingsStore(cp), h6).Id == "minimo",
                    "de Patata a Mínimo: vuelven la distancia, el tráfico, la gente y el modelo de DLSS");
                sb.AppendLine("  resumen tras migrar: " + Profiles.Summary(st));
                check(Profiles.Summary(st).StartsWith("1440p, DLSS en Calidad, Ray Reconstruction") && Profiles.Summary(st).EndsWith("40 fps"), "resumen");

                // Paso desde LarpCity sobre una carpeta de mentira.
                string inst = Path.Combine(dir, "inst");
                if (Directory.Exists(inst)) Core.DeleteTree(inst);
                string old = Core.OldDir(inst);
                foreach (string d in new[] { @"bin\shader-replace", @"cache\pipelines", "logs", @"data\7952987A\saves\0123456789ABCDEF", @"partidas\p1\saves", "estadisticas", "mods" })
                    Directory.CreateDirectory(Path.Combine(old, d));
                File.WriteAllText(Path.Combine(old, @"bin\larp.exe"), "viejo");
                File.WriteAllText(Path.Combine(old, @"cache\pipelines\a.bin"), new string('x', 5000));
                File.WriteAllText(Path.Combine(old, @"data\7952987A\saves\0123456789ABCDEF\partida.sav"), "no tocar");
                File.WriteAllText(Path.Combine(old, @"partidas\p1\info.ini"), "nombre = Mi partida");
                File.WriteAllText(Path.Combine(old, @"estadisticas\sesiones.tsv"), "x");
                File.WriteAllText(Path.Combine(old, @"mods\estado.ini"), "mandy-love = on");
                Directory.CreateDirectory(Path.Combine(inst, "Larp-descarga"));
                // Una partida que ya estuviera en Rampa\partidas no se mezcla.
                Directory.CreateDirectory(Path.Combine(Core.HomeDir(inst), @"partidas\otra"));
                check(Core.NeedsMigration(inst), "hay que pasar cosas de LarpCity");
                var problems = Core.MigrateFromLarp(inst);
                string home = Core.HomeDir(inst);
                check(File.ReadAllText(Path.Combine(home, @"data\7952987A\saves\0123456789ABCDEF\partida.sav")) == "no tocar"
                    && File.Exists(Path.Combine(home, @"estadisticas\sesiones.tsv")) && File.Exists(Path.Combine(home, @"mods\estado.ini")), "data, estadisticas y mods pasados a Rampa");
                check(problems.Count == 1 && Directory.Exists(Path.Combine(old, @"partidas\p1")), "partidas en las dos: no se mezclan, aviso: " + string.Join(" | ", problems));
                var left = Core.Leftovers(inst);
                check(left.Count == 4 && !left.Contains(old), "con partidas aún en Larp solo se ofrecen bin, cache, logs y descargas: " + string.Join(", ", left.Select(Path.GetFileName)));
                try { Core.DeleteLeftovers(inst, (t, p) => { }); } catch (Exception e) { sb.AppendLine("      " + e.Message); }
                check(Directory.Exists(Path.Combine(old, @"partidas\p1")) && !Directory.Exists(Path.Combine(old, "bin")) && !Directory.Exists(Path.Combine(old, "cache")), "borra lo de LarpCity y deja las partidas que no se pudieron pasar");
                Core.DeleteTree(Path.Combine(home, @"partidas\otra"));
                problems = Core.MigrateFromLarp(inst);
                check(problems.Count == 0 && File.Exists(Path.Combine(home, @"partidas\p1\info.ini")), "segundo intento: partidas pasadas");
                left = Core.Leftovers(inst);
                check(left.Count == 1 && left[0] == old, "ahora se ofrece Larp entera");
                Core.DeleteLeftovers(inst, (t, p) => { });
                check(!Directory.Exists(old) && Directory.Exists(Path.Combine(home, "data")) && !Core.NeedsMigration(inst) && Core.Leftovers(inst).Count == 0, "Larp borrada, Rampa intacta");
            }
            catch (Exception e) { sb.AppendLine("EXCEPCION " + e); ok = false; }
            sb.AppendLine(ok ? "PRUEBA OK" : "PRUEBA FALLIDA");
            File.WriteAllText(outFile, sb.ToString(), Encoding.UTF8);
            return ok ? 0 : 1;
        }

        static int StatsTest(string inst, string log)
        {
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            string launcherLog = Path.Combine(inst, "LarpLauncher.log");
            try
            {
                var d = Stats.Refresh(inst, launcherLog, true, null, () => 0, true);
                Core.Log("sesiones=" + d.Plays.Count + " total=" + Stats.Duration(d.Total) + " cierres=" + d.Crashes);
                foreach (var p in d.Plays) Core.Log("  " + p.Start.ToString("s") + " " + Stats.Duration(p.Length) + " codigo=" + p.Exit + " partida=" + p.SetName + " (" + p.SetId + ") " + p.Source);
                Core.Log("misiones propias=" + d.OwnMissionCount + " de " + d.Missions.Count);
                foreach (var m in d.Missions) Core.Log("  " + m.When.ToString("s") + " [" + m.SetId + "] " + m.Title + (m.Imported ? " (importada)" : ""));
                Core.Log("fotos=" + d.Photos.Count);
                foreach (var t in d.Trophies) Core.Log("  " + (t.Done ? "SI " : "no ") + t.Id + " " + t.Have.ToString("0.##") + "/" + t.Need);
                Core.Log("nuevos=" + d.NewlyUnlocked.Count);
                var ga = d.GameAchievements;
                Core.Log("logros del juego=" + ga.Count + ", conseguidos " + ga.Count(t => t.Done) + ": "
                    + string.Join(", ", ga.Where(t => t.Done || t.Have > 0).Select(t => t.Name + (t.Done ? " (" + t.Got.ToString("s") + ")" : " " + t.Have + " %"))));
                var ps = Saves.List(inst).OrderByDescending(x => x.Created).FirstOrDefault();
                if (ps == null) Core.Log("(sin partidas: las cabeceras no se prueban)");
                else
                {
                    int noted = Stats.NoteSaves(inst, ps.Id, ps.Created);
                    Core.Log("OK    cabeceras leidas en juego: " + noted + " nuevas (partida " + ps.Name + ")");
                }
                var d2 = Stats.Refresh(inst, launcherLog, true, null, () => 0, true);
                Core.Log((d2.NewlyUnlocked.Count == 0 && d2.Plays.Count == d.Plays.Count && d2.Photos.Count == d.Photos.Count ? "OK    " : "FALLO ") + "segunda pasada igual (nuevos=" + d2.NewlyUnlocked.Count + ")");
                Stats.Record(inst, launcherLog, new PlayRecord { Start = DateTime.Now.AddHours(-3.5), End = DateTime.Now, SetId = "x", SetName = "Prueba", Target = 30, AvgFps = 30, LowFps = 29, PlaySec = 3600, Compiled = true });
                var d3 = Stats.Refresh(inst, launcherLog, true, null, () => 1, true);
                Core.Log((d3.Plays.Count == d.Plays.Count + 1 ? "OK    " : "FALLO ") + "sesion apuntada; nuevos: " + string.Join(", ", d3.NewlyUnlocked.Select(t => t.Name)));
                return 0;
            }
            catch (Exception e) { Core.Log("ERROR " + e); return 1; }
        }

        // --prueba-mods <inst> <log> [carpeta mods del repo]: con ella, lo que aloja el repo (el pack de logros, la radio
        // con Deezer) se copia de ahí en vez de descargarlo (antes de publicar la versión, sus enlaces aún no existen).
        static int ModsTest(string inst, string log, string repoMods)
        {
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            Func<string, string> bin = f => Path.Combine(Core.EngineDir(inst), f);
            Action<bool, string> check = (ok, what) => { Core.Log((ok ? "OK    " : "FALLO ") + what); if (!ok) throw new Exception("falla: " + what); };
            try
            {
                Directory.CreateDirectory(bin("shader-replace"));
                File.WriteAllText(bin("vodka.exe"), "falso");
                var m = Mods.Catalog(inst).Mods.First(x => x.Id == "mandy-love");
                check(Mods.StateOf(inst, m) == ModState.Missing, "sin descargar");
                Mods.Download(inst, m, (t, p) => { });
                check(Mods.StateOf(inst, m) == ModState.Off, "descargado y apagado");
                Mods.Enable(inst, m);
                var w = Mods.Apply(inst);
                check(w.Count == 0 && File.Exists(bin("winmm.dll")) && Core.Sha256Of(bin("winmm.dll")) == m.Files[0].Sha256, "puesto motor\\winmm.dll (junto a vodka.exe)");
                check(Mods.Active(inst).Count == 1, "activo");
                Mods.SetSetting(inst, m, "lucia_look", "3");
                check(Mods.GetSetting(inst, m, m.Settings.First(s => s.Key == "lucia_look")) == "3", "ajuste lucia_look = 3");
                File.AppendAllText(bin("protagonist-swap.log"), "game found\r\n5 hooks placed (dress)\r\n");
                string tail;
                check(Mods.LoadedOk(inst, m, out tail) == true, "registro: cargó bien");
                check(Mods.EverLoaded(inst, m), "se ha usado");
                Mods.StartRemoving(inst, m);
                Mods.Apply(inst);
                check(File.Exists(bin("winmm.dll")) && File.ReadAllText(bin("protagonist-swap.ini")).Contains("mod = off"), "retirando: sigue puesto y apagado");
                Mods.Remove(inst, m);
                Mods.Apply(inst);
                check(!File.Exists(bin("winmm.dll")) && !File.Exists(bin("protagonist-swap.ini")), "quitado del todo");
                File.WriteAllText(bin("winmm.dll"), "de otro mod");
                Mods.Enable(inst, m);
                w = Mods.Apply(inst);
                check(w.Count == 1 && File.ReadAllText(bin("winmm.dll")) == "de otro mod", "archivo ajeno respetado: " + (w.Count > 0 ? w[0] : ""));
                Mods.Remove(inst, m);
                Mods.Apply(inst);
                check(File.ReadAllText(bin("winmm.dll")) == "de otro mod", "al quitar no borra el ajeno");

                // Logros: el DLL va a motor\mods y su pack en español a motor\mods\achievements.
                var lg = Mods.Catalog(inst).Mods.First(x => x.Id == "logros");
                check(lg.SettingsAtStart && lg.Files.Count == 5 && lg.Files.Count(f => f.To.StartsWith("bin/mods/achievements/")) == 4, "logros: DLL y 4 archivos del pack");
                if (repoMods == null) Mods.Download(inst, lg, (t, p) => { });
                else
                {
                    string md = Path.Combine(Mods.Dir(inst), "logros");
                    Directory.CreateDirectory(md);
                    foreach (var f in lg.Files)
                        if (f.To.StartsWith("bin/mods/achievements/")) File.Copy(Path.Combine(repoMods, "logros-es", f.Name), Path.Combine(md, f.Name), true);
                        else Core.Download(f.Url, Path.Combine(md, f.Name), f.Size, (a, b) => { });
                }
                foreach (var f in lg.Files)
                    check(Core.Sha256Of(Path.Combine(Mods.Dir(inst), "logros", f.Name)) == f.Sha256, "logros: SHA-256 del catálogo = " + f.Name);
                Mods.Enable(inst, lg);
                w = Mods.Apply(inst);
                check(w.Count == 0 && File.Exists(bin(@"mods\Achievements.dll")) && File.Exists(bin(@"mods\achievements\names.es.tsv")) && File.Exists(bin(@"mods\achievements\list.tsv")),
                    "logros: puestos motor\\mods\\Achievements.dll y el pack");
                check(File.ReadAllText(bin(@"mods\achievements\names.es.tsv"), Encoding.UTF8).Contains("3\tPasta de la droga a lo bestia\t"), "logros: nombres en español");
                Mods.SetSetting(inst, lg, "language", "es");
                check(Mods.GetSetting(inst, lg, lg.Settings.First(s => s.Key == "language")) == "es" && File.Exists(Path.Combine(Core.HomeDir(inst), @"data\achievements\config.ini")), "logros: ajuste en data\\achievements\\config.ini");
                Mods.Remove(inst, lg);
                Mods.Apply(inst);
                check(!File.Exists(bin(@"mods\Achievements.dll")) && !Directory.Exists(bin(@"mods\achievements")) && Directory.Exists(bin("mods")), "logros: quitado, sin carpeta vacía y motor\\mods sigue");

                // Radio Spotify: va a motor\mods con su vi_radio.toml, y su actualización propia siempre apagada.
                var rs = Mods.Catalog(inst).Mods.First(x => x.Id == "radio-spotify");
                Func<string> toml = () => File.ReadAllText(bin(@"mods\vi_radio.toml"));
                Mods.Download(inst, rs, (t, p) => { });
                Mods.Enable(inst, rs);
                w = Mods.Apply(inst);
                check(w.Count == 0 && Core.Sha256Of(bin(@"mods\vi_radio.asi")) == rs.Files[0].Sha256 && toml().Contains("auto_update = off"), "radio: puesto motor\\mods\\vi_radio.asi y auto_update = off");
                Mods.SetSetting(inst, rs, "album_art", "true");
                File.AppendAllText(bin(@"mods\vi_radio.toml"), "auto_update = on # a mano\r\n");
                Mods.Apply(inst);
                check(Mods.GetSetting(inst, rs, rs.Settings.First(s => s.Key == "album_art")) == "true" && !toml().Contains("auto_update = on"), "radio: album_art = true y auto_update vuelve a off");
                Mods.Remove(inst, rs);
                Mods.Apply(inst);
                check(!File.Exists(bin(@"mods\vi_radio.asi")) && !File.Exists(bin(@"mods\vi_radio.toml")), "radio: quitado");

                // Radio Deezer: el mismo archivo con player = deezer fijo; no va a la vez que Radio Spotify.
                var rd = Mods.Catalog(inst).Mods.First(x => x.Id == "radio-deezer");
                Mods.Download(inst, rd, (t, p) => { });
                check(Core.Sha256Of(Path.Combine(Mods.Dir(inst), "radio-deezer", "vi_radio.asi")) == rd.Files[0].Sha256, "deezer: SHA-256 del catálogo = vi_radio.asi");
                Mods.Enable(inst, rd);
                w = Mods.Apply(inst);
                check(w.Count == 0 && Core.Sha256Of(bin(@"mods\vi_radio.asi")) == rd.Files[0].Sha256 && toml().Contains("player = deezer") && toml().Contains("auto_update = off"),
                    "deezer: puesto motor\\mods\\vi_radio.asi con player = deezer y auto_update = off");
                check(Mods.Clash(inst, rs) == rd, "deezer: Radio Spotify choca con él");
                Mods.Remove(inst, rd);
                Mods.Apply(inst);
                check(!File.Exists(bin(@"mods\vi_radio.asi")) && !File.Exists(bin(@"mods\vi_radio.toml")), "deezer: quitado");

                // Distancia de dibujado: motor\mods\distancia.asi y su distancia.toml, que relee mientras se juega.
                var dd = Mods.Catalog(inst).Mods.First(x => x.Id == "distancia");
                check(!dd.SettingsAtStart && dd.Files.Count == 1 && dd.Settings[0].Default == "0.75" && dd.Settings[0].Choices.Any(c => c.Value == "mirar"), "distancia: catálogo");
                if (repoMods == null) Mods.Download(inst, dd, (t, p) => { });
                else
                {
                    string md = Path.Combine(Mods.Dir(inst), "distancia");
                    Directory.CreateDirectory(md);
                    File.Copy(Path.Combine(repoMods, "distancia", "distancia.asi"), Path.Combine(md, "distancia.asi"), true);
                }
                check(Core.Sha256Of(Path.Combine(Mods.Dir(inst), "distancia", "distancia.asi")) == dd.Files[0].Sha256, "distancia: SHA-256 del catálogo = distancia.asi");
                Mods.Enable(inst, dd);
                w = Mods.Apply(inst);
                check(w.Count == 0 && Core.Sha256Of(bin(@"mods\distancia.asi")) == dd.Files[0].Sha256, "distancia: puesto motor\\mods\\distancia.asi");
                Mods.SetSetting(inst, dd, "distancia", "mirar");
                check(Mods.GetSetting(inst, dd, dd.Settings[0]) == "mirar" && File.ReadAllText(bin(@"mods\distancia.toml")).Contains("distancia = mirar"), "distancia: ajuste en motor\\mods\\distancia.toml");
                Mods.Remove(inst, dd);
                Mods.Apply(inst);
                check(!File.Exists(bin(@"mods\distancia.asi")) && !File.Exists(bin(@"mods\distancia.toml")), "distancia: quitado");
                // Modmee: sale de dos zips (VISE y el editor), copia las partidas antes y respeta vise.ini.
                var md2 = Mods.Catalog(inst).Mods.First(x => x.Id == "modmee");
                var set = Saves.Create(inst, "De prueba", "prueba");
                File.WriteAllText(Path.Combine(set.SavesDir, "guardado"), "progreso");
                Mods.Download(inst, md2, (t, p) => { });
                check(Mods.StateOf(inst, md2) == ModState.Off, "modmee: descargado de sus dos zips");
                Mods.Enable(inst, md2);
                string copia = Saves.SnapshotDir(inst, "modmee");
                check(copia != null && File.ReadAllText(Path.Combine(copia, set.Id, "saves", "guardado")) == "progreso", "modmee: partidas copiadas antes de activarlo");
                var wm = Mods.Apply(inst);
                check(wm.Count == 0 && md2.Files.All(x => File.Exists(bin(x.To.Substring(4).Replace('/', '\\')))), "modmee: " + md2.Files.Count + " archivos en su sitio " + string.Join(" ", wm));
                check(File.Exists(bin("xinput1_4.dll")) && File.Exists(bin(@"plugins\modmee_core\modmee_core.dll")), "modmee: cargador y editor");
                File.AppendAllText(bin("vise.ini"), "hide_cursor = true\r\n");
                wm = Mods.Apply(inst);
                check(wm.Count == 0 && File.ReadAllText(bin("vise.ini")).Contains("hide_cursor = true"), "modmee: vise.ini cambiado se respeta, sin avisos");
                File.WriteAllText(bin(@"plugins\modmee.ini"), "suyo");
                Mods.Remove(inst, md2);
                wm = Mods.Apply(inst);
                check(wm.Count == 0 && !File.Exists(bin("xinput1_4.dll")) && !File.Exists(bin(@"plugins\modmee.asi")) && File.Exists(bin("vodka.exe")), "modmee: quitado " + string.Join(" ", wm));
                check(File.Exists(bin(@"plugins\modmee.ini")) && File.Exists(Path.Combine(copia, set.Id, "saves", "guardado")), "modmee: sus archivos propios y la copia se quedan");

                // Registros de partidas anteriores.
                string pl = Path.Combine(Core.LogsDir(inst), "play.log");
                Directory.CreateDirectory(Core.LogsDir(inst));
                for (int i = 0; i < 12; i++) { File.WriteAllText(pl, "partida " + i); File.SetLastWriteTime(pl, new DateTime(2026, 1, 1, 10, i, 0)); Core.Launch.KeepOld(pl); }
                check(Directory.GetFiles(Path.Combine(Core.LogsDir(inst), "anteriores")).Length == 10, "registros: se guardan los 10 últimos");

                Core.Log("TODO BIEN");
                return 0;
            }
            catch (Exception e) { Core.Log("ERROR: " + e); return 1; }
        }

        // Cómo se arrancaría vodka.exe (variables y argumentos), sin arrancarlo: --prueba-arranque <inst> <juego> <salida>.
        // Con el LarpLauncher.ini de junto al .exe si es de esa <inst> (y le pasa SettingsMigration, como al jugar).
        static int LaunchTest(string inst, string game, string outFile)
        {
            try
            {
                var cfg = Config.Load();
                if (!string.Equals(Path.GetFullPath(cfg.InstallDir == "" ? "." : cfg.InstallDir).TrimEnd('\\'), Path.GetFullPath(inst).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    cfg = new Config { InstallDir = inst, FilePath = Path.Combine(Path.GetDirectoryName(outFile), "prueba-arranque.ini"), Resolution = "2560x1440" };
                    cfg.Env["LARP_DLSS_PRESET"] = "K";
                }
                SettingsMigration.Run(cfg);
                var psi = Core.GameStartInfo(inst, game, cfg.Console != "x", cfg.Intro, cfg.Resolution, "2000", cfg.Env);
                var sb = new StringBuilder();
                sb.AppendLine(psi.FileName + " " + psi.Arguments);
                sb.AppendLine("en " + psi.WorkingDirectory);
                foreach (string k in psi.EnvironmentVariables.Keys.Cast<string>().Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase) || k == "NO_COLOR").OrderBy(k => k))
                    sb.AppendLine(k + " = " + psi.EnvironmentVariables[k]);
                File.WriteAllText(outFile, sb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception e) { File.WriteAllText(outFile, e.ToString()); return 1; }
        }

        static int Capture(string pngBase)
        {
            try { Gui.Run(true, pngBase); return 0; }
            catch (Exception e) { File.WriteAllText(pngBase + "-error.txt", e.ToString()); return 1; }
        }

        // Prueba del cargador de partidas sobre una carpeta de mentira (no abre el juego).
        static int SavesTest(string inst, string zip, string log)
        {
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            Func<string, string> data = rel => File.ReadAllText(Path.Combine(Saves.DataSaves(inst), rel));
            try
            {
                Directory.CreateDirectory(Core.HomeDir(inst));
                Saves.EnsureLibrary(inst);
                var a = Saves.ImportZip(inst, zip, "data");
                Core.Log("Importada «" + a.Name + "»: " + a.Summary);
                foreach (var sl in a.Slots) Core.Log("  " + sl.Container + " | " + sl.Display + " | " + sl.WhenText + " | sarc=" + sl.IsSarc + " auto=" + sl.IsAuto);
                var oldest = a.Games.Last();
                var b = Saves.FromSlot(inst, a, oldest, "desde el más viejo");
                Core.Log("FromSlot «" + b.Name + "»: " + b.Summary + " | contenedores " + b.Slots.Count + " (sarc " + b.Games.Count + ")");

                // Jugar con A: el "juego" escribe una versión nueva en data\.
                Saves.Activate(inst, a.Id);
                string latest = Saves.ReadSlots(Saves.DataSaves(inst)).Where(x => x.IsSarc).OrderByDescending(x => x.When).First().Dir;
                string newV = Path.Combine(latest, "v999");
                Directory.CreateDirectory(newV);
                File.Copy(Path.Combine(Directory.GetDirectories(latest).First(d => !d.EndsWith("v999")), "manifest"), Path.Combine(newV, "manifest"));
                File.WriteAllText(Path.Combine(newV, "0"), "progreso nuevo");
                Directory.CreateDirectory(Path.Combine(latest, "v1000.new"));
                Saves.SyncBack(inst);
                bool synced = File.Exists(Path.Combine(a.SavesDir, latest.Substring(Saves.DataSaves(inst).Length + 1), "v999", "0"));
                bool noNew = !Directory.Exists(Path.Combine(a.SavesDir, latest.Substring(Saves.DataSaves(inst).Length + 1), "v1000.new"));

                // Cambiar a B y volver a A.
                Saves.Activate(inst, b.Id);
                int inData = Saves.ReadSlots(Saves.DataSaves(inst)).Count(x => x.IsSarc);
                Saves.Activate(inst, a.Id);
                bool back = Directory.GetFiles(Saves.DataSaves(inst), "0", SearchOption.AllDirectories).Any(f => File.ReadAllText(f) == "progreso nuevo");

                // Exportar y reimportar.
                string ex = Path.Combine(Path.GetDirectoryName(log), "exportada.zip");
                Saves.Export(Saves.Find(inst, a.Id), ex);
                var c = Saves.ImportZip(inst, ex, "reimportada");
                bool roundTrip = c.Slots.Count == a.Slots.Count;

                // Borrar la activa: data\ queda vacía, hay copia, y la lista sigue bien.
                Saves.Delete(inst, Saves.Find(inst, a.Id));
                bool deleted = Saves.Find(inst, a.Id) == null && !Directory.Exists(Saves.DataSaves(inst)) && Saves.ActiveId(inst) == "";
                int backups = Directory.GetDirectories(Path.Combine(Saves.Root(inst), "_copias")).Length;

                Core.Log(string.Format("sync={0} sinNew={1} enDataConB={2} vueltaA={3} exportar={4} borrar={5} copias={6} partidas={7}",
                    synced, noNew, inData, back, roundTrip, deleted, backups, string.Join(", ", Saves.List(inst).Select(x => x.Name))));
                bool ok = synced && noNew && inData == 1 && back && roundTrip && deleted && backups >= 2;
                Core.Log(ok ? "PRUEBA OK" : "PRUEBA FALLIDA");
                return ok ? 0 : 1;
            }
            catch (Exception e) { Core.Log("EXCEPCION: " + e); return 3; }
        }

        // Paso del VODKA original a Vodka Continued y vuelta, sobre una instalación copiada (nunca la de verdad):
        // --prueba-cambio <inst con el motor v0.x> <log>
        static int SwitchTest(string inst, string log)
        {
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            bool ok = true;
            Action<bool, string> check = (c, what) => { Core.Log((c ? "OK    " : "FALLO ") + what); if (!c) ok = false; };
            Func<string, string> print = dir => string.Join("\n", !Directory.Exists(dir) ? new string[0] : Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                .Where(f => !f.Contains("\\_antes-de-")).OrderBy(f => f, StringComparer.Ordinal).Select(f => f.Substring(dir.Length) + " " + Core.Sha256Of(f)));
            try
            {
                string home = Core.HomeDir(inst), motor = Core.EngineDir(inst), have = Core.InstalledTag(inst);
                if (!Core.IsOriginal(have)) { Core.Log("Hace falta una instalación con el VODKA original, y tiene la " + have); return 2; }
                string data = print(Path.Combine(home, "data")), sets = print(Saves.Root(inst)), mods = print(Path.Combine(motor, "mods"));
                string oldExe = Core.Sha256Of(Core.EngineExe(inst)), oldShaders = print(Path.Combine(motor, "shader-replace")), oldMfg = print(Path.Combine(motor, "mfg"));
                Func<bool> same = () => data == print(Path.Combine(home, "data")) && sets == print(Saves.Root(inst)) && mods == print(Path.Combine(motor, "mods"));

                var rel = Core.FindRelease();
                Core.Install(rel, inst, (t, p) => { });
                check(Core.InstalledTag(inst) == rel.Tag && Core.IsInstalled(inst) && Path.GetFileName(Core.EngineExe(inst)) == "vodka-continued.exe", "puesta la " + rel.Tag);
                check(!File.Exists(Path.Combine(motor, "vodka.exe")) && !File.Exists(Path.Combine(motor, "vodka-continued-launcher.exe")) && !Directory.Exists(Path.Combine(motor, "native")), "sin el programa viejo, su launcher ni Native");
                check(same(), "partidas, ajustes, logros y mods idénticos tras cambiar");
                string copy = Directory.Exists(Saves.CopiesDir(inst)) ? Directory.GetFiles(Saves.CopiesDir(inst), "*.zip").FirstOrDefault() : null;
                int inZip = 0;
                if (copy != null) using (var z = System.IO.Compression.ZipFile.OpenRead(copy)) inZip = z.Entries.Count(e => e.FullName.StartsWith("data/") || e.FullName.StartsWith("partidas/"));
                check(inZip > 0, "copia de seguridad con " + inZip + " archivos en " + copy);
                check(Core.KeptReleases(inst).Any(r => r.Tag == have), "guardada la " + have);

                var back = Core.FindReleaseByTag(have, inst);
                Core.Install(back, inst, (t, p) => { });
                check(Core.InstalledTag(inst) == have && Core.Sha256Of(Core.EngineExe(inst)) == oldExe && Path.GetFileName(Core.EngineExe(inst)) == "vodka.exe" && !File.Exists(Path.Combine(motor, "vodka-continued.exe")), "vuelta a la " + have);
                check(print(Path.Combine(motor, "shader-replace")) == oldShaders && print(Path.Combine(motor, "mfg")) == oldMfg, "shader-replace y mfg como estaban");
                check(same(), "partidas, ajustes, logros y mods idénticos tras volver");
                Core.Log(ok ? "PRUEBA OK" : "PRUEBA FALLIDA");
                return ok ? 0 : 1;
            }
            catch (Exception e) { Core.Log("EXCEPCION: " + e); return 3; }
        }

        static int SelfUpdateTest(string log)
        {
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            try
            {
                Core.Log("Versión propia: " + Core.OwnVersion + " (" + Core.OwnExe + ")");
                var u = Core.FindSelfUpdate();
                if (u == null) { Core.Log("No hay versión más nueva."); return 0; }
                Core.Log("Nueva: " + u.Tag + " " + u.Size + " bytes sha=" + u.Sha256);
                Core.ApplySelfUpdate(u, (t, p) => { });
                Core.Log("Reemplazado. PRUEBA OK");
                return 0;
            }
            catch (Exception e) { Core.Log("EXCEPCION: " + e); return 3; }
        }

        // Prueba de instalación + actualización de VODKA sin interfaz y sin abrir el juego: --prueba <inst> <juego> <log>
        static int SelfTest(string[] a)
        {
            if (a.Length < 4) return 2;
            string inst = a[1], game = a[2], log = a[3];
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            Action<string, int> prog = (t, p) => { if (p < 0) Core.Log("  progreso: " + t); };
            try
            {
                var gpus = Core.DetectGpus();
                foreach (var g in gpus) Core.Log("GPU: " + g.Name + " | " + g.Vendor + " | " + g.VramText);
                var main = Core.MainGpu(gpus);
                Core.Log("Principal: " + (main == null ? "-" : main.Name) + ", Series X recomendado: " + Core.RecommendSeriesX(main) + ", Visual C++: " + Core.HasVcRuntime());
                Core.Log("Juego encontrado: " + (Core.FindGameDir(game) ?? "NO"));

                var all = Core.ListReleases().OrderBy(r => Core.VersionKey(r.Tag), Core.VersionComparer).ToList();
                var newest = Core.FindRelease();
                var older = all[all.Count - 2];
                Core.Install(older, inst, prog);
                string motor = Core.EngineDir(inst);
                Core.Log("Instalado: " + Core.InstalledTag(inst) + " | componentes: " + string.Join(", ", Directory.GetDirectories(motor).Select(Path.GetFileName)));

                // Datos del usuario y restos de otra versión; luego se actualiza.
                string home = Core.HomeDir(inst);
                Directory.CreateDirectory(Path.Combine(home, @"data\7952987A\saves"));
                File.WriteAllText(Path.Combine(home, @"data\7952987A\saves\partida-prueba.sav"), "no tocar");
                Directory.CreateDirectory(Path.Combine(home, @"cache\pipelines"));
                File.WriteAllText(Path.Combine(home, @"cache\pipelines\x.bin"), "cache");
                File.WriteAllText(Core.BindingsFile(inst), "; mio");
                File.WriteAllText(Path.Combine(motor, "winmm.dll"), "un mod");
                File.WriteAllText(Path.Combine(motor, @"shader-replace\resto-viejo.bin"), "x");
                File.WriteAllText(Path.Combine(motor, "QUITADO.md"), "x");
                File.AppendAllText(Path.Combine(motor, "paquete.txt"), "QUITADO.md\r\n");
                long dlss = new FileInfo(Path.Combine(motor, @"dlss\nvngx_dlss.dll")).LastWriteTimeUtc.Ticks;

                Core.Install(newest, inst, prog);
                bool ok = File.ReadAllText(Path.Combine(home, @"data\7952987A\saves\partida-prueba.sav")) == "no tocar"
                    && File.ReadAllText(Path.Combine(home, @"cache\pipelines\x.bin")) == "cache"
                    && File.ReadAllText(Core.BindingsFile(inst)) == "; mio"
                    && File.ReadAllText(Path.Combine(motor, "winmm.dll")) == "un mod"
                    && !File.Exists(Path.Combine(motor, @"shader-replace\resto-viejo.bin"))
                    && !File.Exists(Path.Combine(motor, "QUITADO.md"))
                    && !File.Exists(Path.Combine(motor, "vodka-launcher.exe"))
                    && new FileInfo(Path.Combine(motor, @"dlss\nvngx_dlss.dll")).LastWriteTimeUtc.Ticks == dlss
                    && Core.InstalledTag(inst) == newest.Tag && Core.IsInstalled(inst);
                Core.Log("Actualizado de " + older.Tag + " a " + Core.InstalledTag(inst) + " (gráficos: " + Core.UpdateImpact(older.Tag, newest.Tag) + ")");
                Core.Log(ok ? "PRUEBA OK" : "PRUEBA FALLIDA");
                return ok ? 0 : 1;
            }
            catch (Exception e) { Core.Log("EXCEPCION: " + e); return 3; }
        }
    }
}
