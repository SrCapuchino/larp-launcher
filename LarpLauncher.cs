// Rampa (antes Larp Launcher): instala, actualiza y arranca LarpCity (github.com/larpcity/larp) con pocos clics.
// Lanzador NO oficial. No contiene ni descarga archivos del juego: cada uno pone su propia copia.
//
// Un solo .exe portable (WinForms, .NET Framework 4.x, que ya trae Windows 10/11). Se compila con
// build.cmd (usa el csc.exe de Windows; C# 5, así que nada de $"..." ni ?.).
//
// Qué hace:
//   1. Pide una carpeta de instalación y la carpeta del juego (busca game_scarlett_master.exe dentro).
//   2. Mira la tarjeta gráfica (NVIDIA / AMD) y descarga el paquete FULL oficial que le toca desde
//      GitHub Releases, comprueba su SHA-256 y lo descomprime en <carpeta>\Larp.
//   3. Escribe game-dir.txt (lo mismo que configure.cmd), aplica el ajuste de NVIDIA (nv-profile,
//      con permiso de administrador) y la preferencia de GPU de alto rendimiento (portátiles).
//   4. JUGAR arranca bin\launch.ps1 del propio paquete, igual que series-s.cmd / series-x.cmd.
//   5. Al abrirse se actualiza a sí mismo desde github.com/SrCapuchino/larp-launcher (Releases, asset
//      LarpLauncher.exe) y después (y antes de jugar si hace rato) busca versión nueva de LarpCity y la instala sola, sin tocar
//      partidas (data\), caché de shaders (cache\), logs, mods, estadisticas, controls.ini ni game-dir.txt;
//      options.ini se fusiona (se conservan tus valores).
//
// Modo de prueba sin interfaz (no abre el juego):
//   LarpLauncher.exe --prueba <carpetaInstalacion> <carpetaJuego> <archivoLog>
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
[assembly: System.Reflection.AssemblyDescription("Lanzador no oficial para LarpCity")]
[assembly: System.Reflection.AssemblyProduct("Rampa")]
[assembly: System.Reflection.AssemblyVersion("1.6.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.6.0.0")]

namespace LarpLauncher
{
    // ------------------------------------------------------------------------------------------
    // Configuración del launcher (LarpLauncher.ini junto al .exe: portable).
    // ------------------------------------------------------------------------------------------
    class Config
    {
        public string InstallDir = "";
        public string GameDir = "";
        public string Channel = "arreglos";    // estable | arreglos | pruebas (ver Core.FindRelease)
        public string PrevTag = "";            // versión de LarpCity que había antes de la última actualización (para volver)
        public string SkipTag = "";            // versión que falló y de la que se volvió: no se reinstala hasta que salga otra más nueva
        public string Console = "";            // "" = el recomendado, s, x
        public string FrameRate = "60";        // 30 | 40 | 60
        public string Memory = "auto";         // auto | default | número de MB (stream_budget)
        public bool AutoUpdate = true;
        public bool Intro = false;
        public bool FirstPlayDone = false;
        public string SaveSet = "";            // id de la partida elegida (Larp\partidas\<id>)
        public string Profile = "";            // perfil gráfico aplicado: "" (ninguno), minimo, bajo, equilibrado, alto, ultra
        public int LastExit = 0;               // código con el que se cerró el juego la última vez
        public string LastExitAt = "";         // cuándo (ISO), para relacionarlo con el play.log
        public string FilePath = "";

        // Variables de LarpCity que pone el launcher al arrancar (las que no tienen sitio en settings.ini).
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
            bool seenChannel = false;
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
                    // «canal» es de antes de la v1.5.0, cuando solo había estables y pruebas: quien estaba en estables
                    // pasa a «con arreglos», el nuevo por defecto. Desde entonces se guarda en «canal_larp».
                    case "canal": if (!seenChannel) c.Channel = v == "pruebas" ? "pruebas" : "arreglos"; break;
                    case "canal_larp": seenChannel = true; c.Channel = v == "pruebas" || v == "estable" ? v : "arreglos"; break;
                    case "version_anterior": c.PrevTag = v; break;
                    case "saltar_version": c.SkipTag = v; break;
                    case "consola": c.Console = (v == "s" || v == "x") ? v : ""; break;
                    case "fps": if (v == "30" || v == "40" || v == "60") c.FrameRate = v; break;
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
            return c;
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("; Ajustes de Rampa. Se pueden cambiar desde el propio launcher.");
            sb.AppendLine("carpeta_instalacion = " + InstallDir);
            sb.AppendLine("carpeta_juego = " + GameDir);
            sb.AppendLine("canal_larp = " + Channel);
            sb.AppendLine("version_anterior = " + PrevTag);
            sb.AppendLine("saltar_version = " + SkipTag);
            sb.AppendLine("consola = " + Console);
            sb.AppendLine("fps = " + FrameRate);
            sb.AppendLine("memoria = " + Memory);
            sb.AppendLine("actualizar_solo = " + (AutoUpdate ? "1" : "0"));
            sb.AppendLine("intro = " + (Intro ? "1" : "0"));
            sb.AppendLine("primera_partida_hecha = " + (FirstPlayDone ? "1" : "0"));
            sb.AppendLine("partida = " + SaveSet);
            sb.AppendLine("perfil = " + Profile);
            sb.AppendLine("ultima_salida = " + LastExit);
            sb.AppendLine("ultima_salida_fecha = " + LastExitAt);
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
        public string Tag = "", Title = "", Url = "", AssetName = "", Sha256 = "", Published = "", Notes = "";
        public long Size;
        public bool Pre;
    }

    // Lo que una versión de LarpCity le hace a los gráficos ya preparados, según sus notas.
    enum ShaderImpact { Unknown, None, Rebuild }

    class SelfUpdate
    {
        public Version Ver;
        public string Tag = "", Url = "", Sha256 = "";
        public long Size;
    }

    static class Core
    {
        public const string Repo = "larpcity/larp";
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
        public const string VersionFile = "launcher-version.txt";
        static readonly string Api = "https://api.github.com/repos/" + Repo;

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

        public static string Flavor(Gpu g)
        {
            if (g == null) return "nvidia";
            if (g.Vendor == "amd") return "amd";
            if (g.Vendor == "intel" && g.Name.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0) return "arc";
            return "nvidia";
        }

        public static bool RecommendSeriesX(Gpu g) { return g != null && g.Vram >= 15L * 1073741824; }

        // ---- HTTP ----
        static HttpWebRequest Req(string url)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "LarpLauncher/1.0";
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

        // Paquetes FULL de Windows: larp-<tag>-windows-FULL.zip (NVIDIA), …-windows-amd-FULL.zip, …-windows-arc-FULL.zip.
        public static bool AssetMatches(string name, string flavor)
        {
            string n = name.ToLowerInvariant();
            if (!n.EndsWith("-full.zip") || n.Contains("linux") || !n.Contains("windows")) return false;
            bool amd = n.Contains("-amd"), arc = n.Contains("-arc");
            if (flavor == "amd") return amd;
            if (flavor == "arc") return arc;
            return !amd && !arc;
        }

        static Release FromJson(Dictionary<string, object> r, string flavor)
        {
            if (r == null || (r.ContainsKey("draft") && (bool)r["draft"])) return null;
            var assets = r.ContainsKey("assets") ? r["assets"] as object[] : null;
            if (assets == null) return null;
            foreach (object o in assets)
            {
                var a = o as Dictionary<string, object>;
                if (a == null || !AssetMatches(Str(a, "name"), flavor)) continue;
                var rel = new Release();
                rel.Tag = Str(r, "tag_name");
                rel.Title = Str(r, "name");
                rel.Pre = r.ContainsKey("prerelease") && (bool)r["prerelease"];
                rel.Published = Str(r, "published_at");
                rel.Notes = Str(r, "body");
                rel.AssetName = Str(a, "name");
                rel.Url = Str(a, "browser_download_url");
                rel.Size = a.ContainsKey("size") ? Convert.ToInt64(a["size"]) : 0;
                string dg = Str(a, "digest");
                if (dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) rel.Sha256 = dg.Substring(7).ToLowerInvariant();
                return rel;
            }
            return null;
        }

        // La versión de LarpCity que toca según el canal. flavor: nvidia | amd | arc.
        //   estable:  la que LarpCity marca como «Latest» (solo las versiones grandes).
        //   arreglos: la de número más alto entre estables, versiones de arreglos que salen como pre-release (v1.2.5)
        //             y candidatas (-rc.N). Sin las builds de diagnóstico (-testN), que son para un fallo concreto.
        //   pruebas:  la última que se haya publicado, sea lo que sea.
        // Desde la v1.3.0 la versión estable ("latest") trae NVIDIA y AMD juntas. Intel Arc solo sale de prueba.
        public static Release FindRelease(string flavor, string channel)
        {
            if (channel == "estable")
            {
                var latest = FromJson(Json(GetString(Api + "/releases/latest")) as Dictionary<string, object>, flavor);
                if (latest != null) return latest;
            }
            var found = ListReleases(flavor, channel);
            var newest = found.OrderByDescending(x => x.Published, StringComparer.Ordinal).ToList();
            Release best;
            if (channel == "pruebas") best = newest.FirstOrDefault();
            else if (channel == "arreglos")
            {
                best = newest.Where(x => !IsDiagnosticBuild(x.Tag))
                    .OrderByDescending(x => VersionKey(x.Tag), VersionComparer).ThenByDescending(x => x.Published, StringComparer.Ordinal)
                    .FirstOrDefault();
            }
            // Estable sin paquete en "latest": la estable más nueva; si no hay ninguna (Arc), la prueba más nueva.
            else best = newest.FirstOrDefault(x => !x.Pre) ?? newest.FirstOrDefault();
            if (best == null) throw new Exception("No encontré ningún paquete para Windows " + FlavorName(flavor) + " en GitHub.");
            return best;
        }

        // Las versiones con paquete para esta gráfica. GitHub a veces devuelve la lista de versiones vacía aunque existan
        // (pasó el 10-12-2026 con larpcity/larp: «0 releases», y cada una por su etiqueta sí respondía). Entonces se sacan
        // de la lista de etiquetas, pidiendo solo las más altas del tipo de esta gráfica.
        static List<Release> ListReleases(string flavor, string channel)
        {
            var found = new List<Release>();
            var all = Json(GetString(Api + "/releases?per_page=60")) as object[];
            if (all != null)
                foreach (object o in all)
                {
                    var rel = FromJson(o as Dictionary<string, object>, flavor);
                    if (rel != null) found.Add(rel);
                }
            if (found.Count > 0) return found;

            var tags = Json(GetString(Api + "/tags?per_page=100")) as object[];
            if (tags == null) throw new Exception("GitHub no devolvió la lista de versiones.");
            var names = tags.Select(o => Str(o as Dictionary<string, object>, "name"))
                .Where(n => Regex.IsMatch(n, @"^v\d{1,2}\.\d+\.\d+") && TagFlavor(n) == flavor)
                .Where(n => channel == "pruebas" || !IsDiagnosticBuild(n))
                .OrderByDescending(VersionKey, VersionComparer)
                .Take(channel == "estable" ? 12 : 4).ToList();
            foreach (string n in names)
            {
                Release rel = null;
                try { rel = FromJson(Json(GetString(Api + "/releases/tags/" + Uri.EscapeDataString(n))) as Dictionary<string, object>, flavor); }
                catch (Exception e) { Log("Versión " + n + ": " + e.Message); }
                if (rel == null) continue;
                found.Add(rel);
                if (channel == "arreglos") break;               // ya va ordenado: la primera que existe es la que toca
                if (channel == "estable" && !rel.Pre) break;    // la estable más alta
            }
            Log("GitHub dio la lista de versiones vacía; sacadas de las etiquetas: " + string.Join(", ", found.Select(x => x.Tag)));
            return found;
        }

        // De qué gráfica es una etiqueta de LarpCity: v1.3.1-amd-rc.3, v1.3.1-arc-rc.3, v1.3.1-linux-rc.3, v1.3.1-rc.3 (NVIDIA).
        static string TagFlavor(string tag)
        {
            string t = tag.ToLowerInvariant();
            return t.Contains("-linux") ? "linux" : t.Contains("-amd") ? "amd" : t.Contains("-arc") ? "arc" : "nvidia";
        }

        // Una versión concreta, para volver a ella. null si ya no está en GitHub o no trae paquete para esta gráfica.
        public static Release FindReleaseByTag(string tag, string flavor)
        {
            return FromJson(Json(GetString(Api + "/releases/tags/" + Uri.EscapeDataString(tag))) as Dictionary<string, object>, flavor);
        }

        // Builds de diagnóstico: «v1.3.1-rc.3-test1», «… [Test build]». Se hacen para seguir un fallo concreto.
        public static bool IsDiagnosticBuild(string tag)
        {
            return Regex.IsMatch(tag, @"-test\d*$|\btest\d*\b", RegexOptions.IgnoreCase);
        }

        // Clave para ordenar versiones: mayor, menor, parche; luego la final va por delante de sus candidatas,
        // y entre candidatas o arreglos de una misma versión («-rc.3», «-amd.2») gana el número más alto.
        public static int[] VersionKey(string tag)
        {
            var m = Regex.Match(tag ?? "", @"^v?(\d+)\.(\d+)\.(\d+)(.*)$");
            if (!m.Success) return new[] { -1, -1, -1, -1, -1 };
            string rest = m.Groups[4].Value;
            var rc = Regex.Match(rest, @"rc\.?(\d+)", RegexOptions.IgnoreCase);
            var extra = Regex.Match(rest, @"\.(\d+)$");
            return new[] { int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                rc.Success ? 0 : 1, rc.Success ? int.Parse(rc.Groups[1].Value) : extra.Success ? int.Parse(extra.Groups[1].Value) : 0 };
        }

        public static readonly IComparer<int[]> VersionComparer = Comparer<int[]>.Create((a, b) =>
        {
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++) if (a[i] != b[i]) return a[i].CompareTo(b[i]);
            return 0;
        });

        public static int CompareVersions(string a, string b) { return VersionComparer.Compare(VersionKey(a), VersionKey(b)); }

        // Qué le hace a los gráficos ya preparados pasar de «from» a esta versión. Lo dicen las notas de cada versión,
        // en «### Shader cache impact», con una línea por origen:
        //   - **Coming from `v1.3.1-rc.2`:** NONE. Nothing is translated again…
        //   - **Coming from `v1.3.0-rc.1`, `v1.3.0-amd-rc.1/rc.2` or `v1.3.0-linux-rc.1`: NONE.** No shader…
        //   - **Coming from `v1.2.x`:** FULL, once…
        public static ShaderImpact CacheImpactFrom(string notes, string from)
        {
            if (string.IsNullOrEmpty(notes) || string.IsNullOrEmpty(from)) return ShaderImpact.Unknown;
            var sec = Regex.Match(notes, @"^#+\s*Shader cache impact\s*$(.*?)(?=^#|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (!sec.Success) return ShaderImpact.Unknown;
            foreach (string raw in sec.Groups[1].Value.Split('\n'))
            {
                string line = raw.Replace("**", "").Trim();
                // Las versiones de origen van seguidas al principio («`a`, `b` or `c`:»); lo que sigue es el veredicto,
                // que puede nombrar otras cosas entre comillas (`larp.exe`) que no son versiones.
                var m = Regex.Match(line, @"^-\s*Coming from\s+((?:`[^`]+`[\s,]*(?:or\s+|and\s+)?)+):?\s*(.*)$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                var tags = Regex.Matches(m.Groups[1].Value, "`([^`]+)`").Cast<Match>().Select(t => t.Groups[1].Value).ToList();
                if (!tags.Any(t => TagMatches(t, from))) continue;
                string verdict = m.Groups[2].Value.TrimStart(' ', ':', ',', '.', ')').Trim();
                if (verdict.StartsWith("NONE", StringComparison.OrdinalIgnoreCase)) return ShaderImpact.None;
                return ShaderImpact.Rebuild;    // FULL, o «every shader is translated again», o pipelines que se rehacen
            }
            return ShaderImpact.Unknown;
        }

        // «v1.3.1-rc.2» con «v1.3.1-rc.2»; «v1.2.x» con cualquier v1.2; «v1.3.0-amd-rc.1/rc.2» con rc.1 y rc.2.
        static bool TagMatches(string pattern, string tag)
        {
            pattern = pattern.Trim();
            if (string.Equals(pattern, tag, StringComparison.OrdinalIgnoreCase)) return true;
            if (pattern.EndsWith(".x", StringComparison.OrdinalIgnoreCase))
                return tag.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.OrdinalIgnoreCase);
            if (pattern.Contains("/"))
            {
                var parts = pattern.Split('/');
                string first = parts[0];
                if (string.Equals(first, tag, StringComparison.OrdinalIgnoreCase)) return true;
                int dash = first.LastIndexOf('-');
                if (dash > 0)
                    foreach (string alt in parts.Skip(1))
                        if (string.Equals(first.Substring(0, dash + 1) + alt, tag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static string FlavorName(string flavor)
        {
            return flavor == "amd" ? "AMD Radeon" : flavor == "arc" ? "Intel Arc" : "NVIDIA";
        }

        // Notas de una versión de LarpCity (el cuerpo de la release, en markdown), o "".
        public static string ReleaseNotes(string tag)
        {
            var r = Json(GetString(Api + "/releases/tags/" + Uri.EscapeDataString(tag))) as Dictionary<string, object>;
            return r == null ? "" : Str(r, "body");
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

        // ---- Instalación ----
        public static string LarpDir(string installDir) { return Path.Combine(installDir, "Larp"); }
        public static string LarpExe(string installDir) { return Path.Combine(LarpDir(installDir), "bin", "larp.exe"); }
        public static bool IsInstalled(string installDir) { return installDir != "" && File.Exists(LarpExe(installDir)); }

        public static string InstalledTag(string installDir)
        {
            string larp = LarpDir(installDir);
            try
            {
                string vf = Path.Combine(larp, VersionFile);
                if (File.Exists(vf)) { string t = File.ReadAllText(vf).Trim(); if (t != "") return t; }
                string bf = Path.Combine(larp, "BUILD.txt");
                if (File.Exists(bf))
                {
                    var m = Regex.Match(File.ReadLines(bf).FirstOrDefault() ?? "", @"(v\d+\.\d+\.\d+\S*)");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return "";
        }

        public static string BuildLine(string installDir)
        {
            try
            {
                string bf = Path.Combine(LarpDir(installDir), "BUILD.txt");
                if (File.Exists(bf)) return File.ReadLines(bf).FirstOrDefault() ?? "";
            }
            catch { }
            return "";
        }

        public static string CacheImpact(string installDir)
        {
            try
            {
                string bf = Path.Combine(LarpDir(installDir), "BUILD.txt");
                if (!File.Exists(bf)) return "";
                var m = Regex.Match(File.ReadAllText(bf), @"Shader Cache Impact:\s*(\w+)", RegexOptions.IgnoreCase);
                return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "";
            }
            catch { return ""; }
        }

        // Archivos y carpetas del usuario: una actualización nunca los pisa.
        static bool IsUserPath(string rel)
        {
            string r = rel.Replace('\\', '/').ToLowerInvariant();
            return r == "controls.ini" || r == "game-dir.txt" || r == "options.ini"
                || r.StartsWith("data/") || r.StartsWith("partidas/") || r.StartsWith("cache/") || r.StartsWith("logs/") || r.StartsWith("mods/") || r.StartsWith("estadisticas/");
        }

        // Carpetas que son entera del paquete: se vacían antes de actualizar para que no queden restos viejos.
        static readonly string[] PackageDirs = { @"bin\shader-replace", @"bin\dlss", @"bin\fsr", @"bin\D3D12" };

        public static long FreeBytes(string dir)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace; }
            catch { return -1; }
        }

        // Descarga el FULL de `rel` y lo deja en <installDir>\Larp. Sirve para instalar y para actualizar.
        public static void Install(Release rel, string installDir, Action<string, int> progress, bool keepZip)
        {
            string larp = LarpDir(installDir);
            bool fresh = !File.Exists(Path.Combine(larp, "bin", "larp.exe"));
            if (LarpRunning()) throw new Exception("El juego está abierto. Ciérralo antes de instalar o actualizar.");

            long free = FreeBytes(installDir);
            long need = rel.Size * 3 + (fresh ? 3L * 1073741824 : 0);
            if (free >= 0 && free < need)
                throw new Exception(string.Format("No hay espacio suficiente en el disco: quedan {0:0.0} GB y hacen falta unos {1:0.0} GB.", free / 1073741824.0, need / 1073741824.0));

            string tmp = Path.Combine(installDir, "Larp-descarga");
            Directory.CreateDirectory(tmp);
            string zip = Path.Combine(tmp, rel.AssetName);

            bool haveZip = File.Exists(zip) && rel.Sha256 != "" && Sha256Of(zip) == rel.Sha256;
            if (!haveZip)
            {
                string part = zip + ".part";
                Log("Descargando " + rel.AssetName + " (" + (rel.Size / 1048576) + " MB)...");
                Download(rel.Url, part, rel.Size, (done, total) =>
                {
                    int pct = total > 0 ? (int)(done * 100 / total) : 0;
                    progress(string.Format("Descargando {0}: {1} de {2} MB", rel.Tag, done / 1048576, total / 1048576), pct);
                });
                progress("Comprobando que la descarga está bien...", -1);
                if (rel.Sha256 != "")
                {
                    string got = Sha256Of(part);
                    if (got != rel.Sha256)
                    {
                        File.Delete(part);
                        throw new Exception("La descarga está dañada (la huella SHA-256 no coincide). Vuelve a intentarlo.");
                    }
                    Log("SHA-256 correcto: " + got);
                }
                else Log("GitHub no da la huella SHA-256 de este archivo: no se puede comprobar.");
                if (File.Exists(zip)) File.Delete(zip);
                File.Move(part, zip);
            }

            // Valores de options.ini que el usuario tenía, para conservarlos.
            string optPath = Path.Combine(larp, "options.ini");
            Dictionary<string, string> oldOpts = File.Exists(optPath) ? ReadIni(optPath) : null;

            if (!fresh)
                foreach (string d in PackageDirs)
                {
                    string p = Path.Combine(larp, d);
                    if (Directory.Exists(p)) Directory.Delete(p, true);
                }

            string root = Path.GetFullPath(larp).TrimEnd('\\') + "\\";
            using (var z = ZipFile.OpenRead(zip))
            {
                var entries = z.Entries.Where(e => e.FullName.Replace('\\', '/').StartsWith("Larp/")).ToList();
                if (!entries.Any(e => e.FullName.Replace('\\', '/') == "Larp/bin/larp.exe"))
                    throw new Exception("El paquete descargado no trae Larp\\bin\\larp.exe: no es el esperado.");
                int i = 0;
                foreach (var e in entries)
                {
                    i++;
                    string relPath = e.FullName.Replace('\\', '/').Substring(5);
                    if (relPath == "") continue;
                    string target = Path.GetFullPath(Path.Combine(larp, relPath.Replace('/', '\\')));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // ruta rara en el zip
                    if (relPath.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                    if (IsUserPath(relPath) && File.Exists(target)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    e.ExtractToFile(target, true);
                    if (i % 20 == 0 || i == entries.Count) progress("Instalando archivos... " + i + " de " + entries.Count, i * 100 / entries.Count);
                }
                // options.ini: el nuevo del paquete con los valores que ya tenías (si la opción sigue existiendo).
                var optEntry = z.GetEntry("Larp/options.ini");
                if (optEntry != null && oldOpts != null)
                {
                    string fresher;
                    using (var sr = new StreamReader(optEntry.Open(), Encoding.UTF8)) fresher = sr.ReadToEnd();
                    string merged = MergeIni(fresher, oldOpts);
                    File.WriteAllText(optPath, merged, new UTF8Encoding(false));
                }
            }
            File.WriteAllText(Path.Combine(larp, VersionFile), rel.Tag, new UTF8Encoding(false));
            foreach (string d in new[] { "cache", "data", "logs" }) Directory.CreateDirectory(Path.Combine(larp, d));

            if (!keepZip) try { Directory.Delete(tmp, true); } catch { }
            Log("Instalado " + rel.Tag + " en " + larp);
        }

        // ---- options.ini ----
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

        // Cambia el valor de las claves que ya están en el texto; nunca añade claves que el paquete no conoce.
        public static string MergeIni(string text, Dictionary<string, string> values)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var m = Regex.Match(lines[i], @"^(\s*)([A-Za-z0-9_]+)(\s*=\s*)([^;#]*?)(\s*([;#].*)?)$");
                if (!m.Success) continue;
                string k = m.Groups[2].Value.ToLowerInvariant();
                string v;
                if (values.TryGetValue(k, out v))
                    lines[i] = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + v + m.Groups[5].Value;
            }
            return string.Join("\r\n", lines);
        }

        public static void SetOptions(string installDir, Dictionary<string, string> values)
        {
            string p = Path.Combine(LarpDir(installDir), "options.ini");
            if (!File.Exists(p)) return;
            string text = File.ReadAllText(p);
            string merged = MergeIni(text, values);
            if (merged != text) File.WriteAllText(p, merged, new UTF8Encoding(false));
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
                    if (n == "$recycle.bin" || n == "windows" || n == "system volume information" || n == "larp") continue;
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

        // Igual que configure.ps1 (Set-Content -Encoding utf8 en PowerShell 5 = UTF-8 con BOM, que launch.ps1 lee bien con tildes).
        public static void WriteGameDir(string installDir, string gameDir)
        {
            File.WriteAllText(Path.Combine(LarpDir(installDir), "game-dir.txt"), gameDir + "\r\n", new UTF8Encoding(true));
        }

        public static bool IsInside(string child, string parent)
        {
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(parent)) return false;
            string c = Path.GetFullPath(child).TrimEnd('\\') + "\\";
            string p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }

        public static List<Process> LarpProcesses()
        {
            var l = new List<Process>();
            foreach (var p in Process.GetProcessesByName("larp")) l.Add(p);
            return l;
        }
        public static bool LarpRunning() { return LarpProcesses().Count > 0; }

        // ---- Arranque ----
        // bin\launch.ps1 del paquete pone unas variables LARP_*, borra las demás y arranca larp.exe. Para poder añadir
        // las nuestras (las opciones avanzadas), el launcher hace lo mismo que él: lee sus líneas $env: y sus argumentos.
        // Si el script trae algo que no sabemos reproducir, se usa el script tal cual (sin las opciones avanzadas).
        public class LaunchScript
        {
            public readonly Dictionary<string, string> Env = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly List<string> Unknown = new List<string>();
            public bool Ok { get { return Unknown.Count == 0; } }
        }

        static readonly HashSet<string> KnownArgLines = new HashSet<string>(StringComparer.Ordinal)
        {
            "$args_ = @('run', \"`\"$title`\"\", '--execute')",
            "if ($SeriesS) { $args_ += @('--console', 'series-s') }",
            "if ($opt['stream_budget'] -ne 'default') { $args_ += @('--stream-budget', $opt['stream_budget']) }",
            "$args_ += '--'",
            "if (-not $Intro) { $args_ += '-skipToIIS' }",
            "$p = Start-Process -FilePath (Join-Path $bin 'larp.exe') -ArgumentList $args_ -NoNewWindow -PassThru `",
        };

        public static LaunchScript ReadLaunchScript(string installDir)
        {
            var r = new LaunchScript();
            string larp = LarpDir(installDir), bin = Path.Combine(larp, "bin");
            string path = Path.Combine(bin, "launch.ps1");
            if (!File.Exists(path)) { r.Unknown.Add("no hay bin\\launch.ps1"); return r; }
            foreach (string raw in File.ReadAllLines(path))
            {
                string t = raw.Trim();
                if (t == "" || t.StartsWith("#")) continue;
                Match m;
                if ((m = Regex.Match(t, @"^\$env:(LARP_\w+)\s*=\s*'([^']*)'$")).Success) r.Env[m.Groups[1].Value] = m.Groups[2].Value;
                else if ((m = Regex.Match(t, @"^\$env:(LARP_\w+)\s*=\s*Join-Path \$(here|bin) '([^']+)'$")).Success)
                    r.Env[m.Groups[1].Value] = Path.Combine(m.Groups[2].Value == "here" ? larp : bin, m.Groups[3].Value);
                else if ((m = Regex.Match(t, @"^\$env:(LARP_\w+)\s*=\s*\$opt\['(\w+)'\]$")).Success) r.Env[m.Groups[1].Value] = "$opt:" + m.Groups[2].Value;
                else if (t.StartsWith("$env:", StringComparison.OrdinalIgnoreCase)) r.Unknown.Add(t);
                else if (t.Contains("$args_") && !KnownArgLines.Contains(t)) r.Unknown.Add(t);
                else if (t.StartsWith("$opt = @{") && t != "$opt = @{ frame_rate = '60'; stream_budget = 'default' }") r.Unknown.Add(t);
            }
            if (!r.Env.ContainsKey("LARP_CACHE_DIR") || !r.Env.ContainsKey("LARP_DATA_DIR")) r.Unknown.Add("faltan LARP_CACHE_DIR / LARP_DATA_DIR");
            return r;
        }

        public class Launch
        {
            public Process Proc;
            public bool Direct;          // true: larp.exe arrancado por el launcher; false: por launch.ps1
            public string Note = "";     // por qué no se pudo arrancar directo
            public string Log = "";      // logs\play.log
            Task copyOut, copyErr;
            FileStream outFile, errFile;

            internal void Pipe(Process p, string log)
            {
                Log = log;
                outFile = new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                errFile = new FileStream(log + ".err", FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                copyOut = CopyFlushing(p.StandardOutput.BaseStream, outFile);
                copyErr = CopyFlushing(p.StandardError.BaseStream, errFile);
            }

            // Copia y vuelca a disco a cada trozo, para que el launcher pueda leer el registro mientras se juega.
            static async Task CopyFlushing(Stream from, FileStream to)
            {
                var buf = new byte[1 << 16];
                int n;
                while ((n = await from.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                {
                    await to.WriteAsync(buf, 0, n).ConfigureAwait(false);
                    await to.FlushAsync().ConfigureAwait(false);
                }
            }

            // Tras salir el juego: como launch.ps1, los errores al final del play.log.
            public void Finish()
            {
                if (!Direct) return;
                try { Task.WaitAll(new[] { copyOut, copyErr }, 10000); } catch { }
                try { outFile.Dispose(); errFile.Dispose(); } catch { }
                try
                {
                    string err = Log + ".err";
                    if (File.Exists(err))
                    {
                        var bytes = File.ReadAllBytes(err);
                        if (bytes.Length > 0) using (var f = new FileStream(Log, FileMode.Append)) f.Write(bytes, 0, bytes.Length);
                        File.Delete(err);
                    }
                }
                catch (Exception e) { Core.Log("No pude juntar los errores al play.log: " + e.Message); }
            }
        }

        // Arranca el juego. extraEnv: variables LARP_* del launcher (ganan a las del script). Lanza excepción si no se puede.
        public static Launch StartGame(string installDir, bool seriesS, bool intro, IDictionary<string, string> extraEnv)
        {
            string larp = LarpDir(installDir), bin = Path.Combine(larp, "bin");
            var l = new Launch();
            var script = ReadLaunchScript(installDir);
            bool wantExtras = extraEnv != null && extraEnv.Count > 0;

            if (!script.Ok)
            {
                l.Note = "bin\\launch.ps1 de esta versión trae algo que el launcher no sabe reproducir (" + string.Join("; ", script.Unknown.Take(2)) + ")";
                Log(l.Note + (wantExtras ? ": arranco con launch.ps1 y sin las opciones avanzadas." : ": arranco con launch.ps1."));
                string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                var psi = new ProcessStartInfo(ps, "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(bin, "launch.ps1") + "\"" + (seriesS ? " -SeriesS" : "") + (intro ? " -Intro" : ""));
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                psi.WorkingDirectory = larp;
                psi.EnvironmentVariables.Remove("PSModulePath");
                l.Proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                l.Proc.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Log(e.Data); };
                l.Proc.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Log("! " + e.Data); };
                l.Proc.Start();
                l.Proc.BeginOutputReadLine();
                l.Proc.BeginErrorReadLine();
                l.Log = Path.Combine(larp, "logs", "play.log");
                return l;
            }

            // Lo mismo que launch.ps1: game-dir.txt, options.ini, variables, argumentos, registro.
            string gameDir = (File.ReadLines(Path.Combine(larp, "game-dir.txt")).FirstOrDefault() ?? "").Trim().TrimStart('﻿');
            string title = Path.Combine(gameDir, GameExe);
            if (!File.Exists(title)) throw new Exception("no está el juego en " + title);
            var opt = new Dictionary<string, string> { { "frame_rate", "60" }, { "stream_budget", "default" } };
            string ini = Path.Combine(larp, "options.ini");
            if (File.Exists(ini))
                foreach (var kv in ReadIni(ini))
                {
                    if (!opt.ContainsKey(kv.Key)) throw new Exception("options.ini: no es una opción: " + kv.Key);
                    opt[kv.Key] = kv.Value.ToLowerInvariant();
                }
            if (!new[] { "30", "40", "60" }.Contains(opt["frame_rate"])) throw new Exception("options.ini: frame_rate es 30, 40 o 60, no " + opt["frame_rate"]);
            if (!Regex.IsMatch(opt["stream_budget"], "^(default|[1-9][0-9]{0,6})$")) throw new Exception("options.ini: stream_budget es default o un número de MB, no " + opt["stream_budget"]);

            var psi2 = new ProcessStartInfo(Path.Combine(bin, "larp.exe"));
            psi2.UseShellExecute = false; psi2.CreateNoWindow = true;
            psi2.RedirectStandardOutput = true; psi2.RedirectStandardError = true;
            psi2.WorkingDirectory = larp;
            foreach (string k in psi2.EnvironmentVariables.Keys.Cast<string>().ToList())
                if (k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)) psi2.EnvironmentVariables.Remove(k);
            foreach (var kv in script.Env)
                psi2.EnvironmentVariables[kv.Key] = kv.Value.StartsWith("$opt:") ? opt[kv.Value.Substring(5)] : kv.Value;
            if (extraEnv != null)
                foreach (var kv in extraEnv) psi2.EnvironmentVariables[kv.Key] = kv.Value;

            var args = new List<string> { "run", "\"" + title + "\"", "--execute" };
            if (seriesS) args.AddRange(new[] { "--console", "series-s" });
            if (opt["stream_budget"] != "default") args.AddRange(new[] { "--stream-budget", opt["stream_budget"] });
            args.Add("--");
            if (!intro) args.Add("-skipToIIS");
            psi2.Arguments = string.Join(" ", args);

            string logs = Path.Combine(larp, "logs");
            foreach (string d in new[] { psi2.EnvironmentVariables["LARP_CACHE_DIR"], psi2.EnvironmentVariables["LARP_DATA_DIR"], logs })
                if (!string.IsNullOrEmpty(d)) Directory.CreateDirectory(d);

            Log(BuildLine(installDir) + " - builds oficiales: github.com/larpcity/larp/releases");
            Log("juego: " + title + ", como Xbox Series " + (seriesS ? "S" : "X"));
            Log("options.ini: " + opt["frame_rate"] + " fotogramas por segundo, stream budget " + opt["stream_budget"]);
            if (extraEnv != null && extraEnv.Count > 0) Log("opciones avanzadas: " + string.Join(", ", extraEnv.Select(kv => kv.Key + "=" + kv.Value)));

            l.Direct = true;
            l.Proc = new Process { StartInfo = psi2, EnableRaisingEvents = true };
            l.Proc.Start();
            l.Pipe(l.Proc, Path.Combine(logs, "play.log"));
            return l;
        }

        // ---- NVIDIA: tamaño del "shader heap" (larp.exe nv-profile). -1 = no se sabe / no hay NVIDIA.
        public static int NvHeapMb(string larpExe)
        {
            try
            {
                var psi = new ProcessStartInfo(larpExe, "nv-profile");
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                psi.WorkingDirectory = Path.GetDirectoryName(larpExe);
                using (var p = Process.Start(psi))
                {
                    var errTask = p.StandardError.ReadToEndAsync();
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return -1; }
                    o += errTask.Result;
                    var m = Regex.Match(o, @"shader heap (\d+) MiB");
                    if (m.Success) return int.Parse(m.Groups[1].Value);
                    if (o.Contains("not set") || o.Contains("in no profile")) return 0;
                    Log("nv-profile: " + o.Trim());
                    return -1;
                }
            }
            catch (Exception e) { Log("nv-profile no se pudo comprobar: " + e.Message); return -1; }
        }

        public static int NvTargetMb(Gpu g) { return g != null && g.Vram > 0 && g.Vram < 11L * 1073741824 ? 1024 : 2048; }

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
        public static int? RunElevated(string file, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = true; psi.Verb = "runas"; psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (var p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return null; throw; }
        }

        // Portátiles / PCs con gráfica integrada: Windows → Gráficos → Alto rendimiento para larp.exe.
        public static void SetHighPerformanceGpu(string larpExe)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"))
                    k.SetValue(larpExe, "GpuPreference=2;", RegistryValueKind.String);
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
                    return (gpu != null && gpu.Vendor == "amd")
                        ? "El programa se ha cerrado por un fallo (0xC0000005), típico de AMD.\n\nAsegúrate de tener la última versión (Buscar actualizaciones) y el driver de AMD al día."
                        : "El programa se ha cerrado por un fallo (0xC0000005).\n\nCrea un informe de errores y compártelo con los desarrolladores de LarpCity.";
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
            if (args.Length >= 3 && args[0] == "--prueba-mods") return ModsTest(args[1], args[2]);
            if (args.Length >= 3 && args[0] == "--prueba-estadisticas") return StatsTest(args[1], args[2]);
            if (args.Length >= 8 && args[0] == "--prueba-consejos") return AdviceTest(args);
            if (args.Length >= 3 && args[0] == "--prueba-canales") return ChannelTest(args[1], args[2]);
            if (args.Length >= 2 && args[0] == "--prueba-pc")
            {
                var h = Hardware.Detect("");
                File.WriteAllText(args[1], "gpu " + (h.Gpu == null ? "-" : h.Gpu.Name + " " + h.Gpu.VramGb.ToString("0.0")) + "\r\nhags " + h.Hags
                    + "\r\nabiertos " + string.Join(" ", Core.RunningNames().Where(n => new[] { "rtss", "msiafterburner", "ds4windows", "dsx", "rewasd", "x360ce", "joytokey", "antimicrox", "discord" }.Contains(n))));
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--prueba-arranque") return LaunchScriptTest(args[1], args[2]);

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
                var rel = Core.FindRelease(Core.Flavor(gpu), cfg.Channel);
                Core.Log("Versión elegida: " + rel.Tag + " (" + rel.AssetName + ")");
                int last = -10;
                Core.Install(rel, inst, (t, p) => { if (p < 0 || p >= last + 10) { last = p; Core.Log(t + (p >= 0 ? " " + p + " %" : "")); } }, false);
                Core.WriteGameDir(inst, game);
                if (gpus.Count > 1) Core.SetHighPerformanceGpu(Core.LarpExe(inst));
                Core.Log("Instalado " + Core.InstalledTag(inst) + " en " + Core.LarpDir(inst) + ", juego en " + game);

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
        // Prueba de los mods sobre una carpeta Larp de mentira: descarga, activa, ajusta, quita y respeta un archivo ajeno.
        // Prueba de las estadísticas sobre una copia de Larp (no abre el juego): <inst> con partidas, data y LarpLauncher.log al lado.
        // Consejos para el play.log de otro PC: --prueba-consejos <inst> <play.log> <salida> <gráfica> <MB de vídeo> <memoria> <fps>
        // (<inst> es una carpeta con Larp\data\7952987A\settings.ini de ese PC; no se toca nada).
        static int AdviceTest(string[] a)
        {
            try
            {
                var cfg = new Config { InstallDir = a[1], Memory = a[6], FrameRate = a[7] };
                var p = new Analysis.SessionParser(); p.FeedFile(a[2]);
                var hw = new Hardware { Gpu = new Gpu { Name = a[4], Vendor = "nvidia", Vram = long.Parse(a[5]) * 1048576L } };
                var sb = new StringBuilder();
                var s = p.S;
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "fps {0:0.0}  bajos {1:0.0}  gráfica {2:0}%  vram {3}/{4}  rechazos/min {5}  presupuesto {6}",
                    s.AvgFps, s.LowFps, s.AvgBusy, s.VramPeak, s.VramBudget, s.StreamRefusalsMax, s.StreamBudgetMb));
                foreach (var ad in Analysis.Advise(s, hw, new SettingsStore(cfg), int.Parse(a[7]), 0))
                    sb.AppendLine("- " + ad.Title + ": " + ad.Detail + "\r\n    " + string.Join(", ", ad.Changes.Select(c => c.Key + "=" + c.Value)) + (ad.Action != "" ? " [" + ad.Action + "]" : ""));
                File.WriteAllText(a[3], sb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception e) { File.WriteAllText(a[3], e.ToString()); return 1; }
        }

        // Canales de versiones contra GitHub, el aviso de gráficos de las notas y el paso del ini viejo: --prueba-canales <carpeta> <salida>
        static int ChannelTest(string dir, string outFile)
        {
            var sb = new StringBuilder();
            bool ok = true;
            Action<bool, string> check = (c, what) => { sb.AppendLine((c ? "OK    " : "FALLO ") + what); if (!c) ok = false; };
            try
            {
                foreach (var fl in new[] { "nvidia", "amd" })
                    foreach (var ch in new[] { "estable", "arreglos", "pruebas" })
                    {
                        var r = Core.FindRelease(fl, ch);
                        sb.AppendLine(fl + " " + ch + ": " + r.Tag + " (" + (r.Pre ? "pre" : "estable") + ") " + r.AssetName);
                        if (ch == "arreglos")
                        {
                            check(!Core.IsDiagnosticBuild(r.Tag), "arreglos no elige una build de diagnóstico");
                            foreach (var from in new[] { "v1.3.0", "v1.3.1-rc.2", "v1.3.1-rc.1", "v1.2.4", "v1.3.1-rc.3-test1", "" })
                                sb.AppendLine("    desde " + (from == "" ? "(nada)" : from) + ": " + Core.CacheImpactFrom(r.Notes, from));
                        }
                    }
                var back = Core.FindReleaseByTag("v1.3.0", "nvidia");
                check(back != null && back.Tag == "v1.3.0" && back.AssetName == "larp-v1.3.0-windows-FULL.zip" && back.Sha256 != "", "volver: encuentra la v1.3.0 NVIDIA con su huella");
                check(Core.CompareVersions("v1.3.1-rc.3", "v1.3.0") > 0, "rc.3 de 1.3.1 > 1.3.0");
                check(Core.CompareVersions("v1.3.1", "v1.3.1-rc.3") > 0, "1.3.1 > su rc.3");
                check(Core.CompareVersions("v1.3.1-rc.10", "v1.3.1-rc.9") > 0, "rc.10 > rc.9");
                check(Core.CompareVersions("v1.3.1-amd-rc.3", "v1.3.1-rc.3") == 0, "amd-rc.3 = rc.3");
                check(Core.CompareVersions("v1.2.5", "v1.2.4") > 0, "1.2.5 > 1.2.4");
                check(Core.CompareVersions("v1.2.3-amd.2", "v1.2.3-amd.1") > 0, "1.2.3-amd.2 > amd.1");
                check(Core.IsDiagnosticBuild("v1.3.1-rc.3-test1") && !Core.IsDiagnosticBuild("v1.3.1-rc.3") && !Core.IsDiagnosticBuild("v1.2.5"), "builds de diagnóstico");
                string notes = "### Shader cache impact\n- **Coming from `v1.3.0-rc.1`, `v1.3.0-amd-rc.1/rc.2` or `v1.3.0-linux-rc.1`: NONE.** No shader.\n- **Coming from `v1.2.x`: FULL, once.** All.\n### Otra cosa\n- **Coming from `v9.9.9`:** NONE.";
                check(Core.CacheImpactFrom(notes, "v1.3.0-amd-rc.2") == ShaderImpact.None, "formato v1.3.0: amd-rc.2 sin cambios");
                check(Core.CacheImpactFrom(notes, "v1.2.4") == ShaderImpact.Rebuild, "formato v1.3.0: v1.2.x rehace");
                check(Core.CacheImpactFrom(notes, "v9.9.9") == ShaderImpact.Unknown, "fuera de la sección no cuenta");
                string rc3 = "### Shader cache impact\n- **Coming from `v1.3.1-rc.2`:** NONE. Nothing is translated again. The first start sets the pipelines up again once (larp's list of them is keyed to `larp.exe`), so it is slower once.\n- **Coming from `v1.3.0`:** every shader is translated again once on the first start.";
                check(Core.CacheImpactFrom(rc3, "v1.3.1-rc.2") == ShaderImpact.None, "formato rc.3: rc.2 sin cambios aunque nombre `larp.exe`");
                check(Core.CacheImpactFrom(rc3, "v1.3.0") == ShaderImpact.Rebuild, "formato rc.3: v1.3.0 rehace");

                Directory.CreateDirectory(dir);
                string ini = Path.Combine(dir, "viejo.ini");
                File.WriteAllText(ini, "canal = estable\r\nfps = 30\r\n");
                var c1 = Config.LoadFrom(ini);
                check(c1.Channel == "arreglos", "ini viejo en estables pasa a con arreglos");
                File.WriteAllText(ini, "canal = pruebas\r\n");
                check(Config.LoadFrom(ini).Channel == "pruebas", "ini viejo en pruebas sigue en pruebas");
                c1.Channel = "estable"; c1.PrevTag = "v1.3.0"; c1.SkipTag = "v1.3.1-rc.3"; c1.Save();
                var c2 = Config.LoadFrom(ini);
                check(c2.Channel == "estable" && c2.PrevTag == "v1.3.0" && c2.SkipTag == "v1.3.1-rc.3", "estables elegido a mano se respeta y se guardan anterior y saltada");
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
                var ps = Saves.List(inst).OrderByDescending(x => x.Created).First();
                int noted = Stats.NoteSaves(inst, ps.Id, ps.Created);
                Core.Log("OK    cabeceras leidas en juego: " + noted + " nuevas (partida " + ps.Name + ")");
                var d2 = Stats.Refresh(inst, launcherLog, true, null, () => 0, true);
                Core.Log((d2.NewlyUnlocked.Count == 0 && d2.Plays.Count == d.Plays.Count && d2.Photos.Count == d.Photos.Count ? "OK    " : "FALLO ") + "segunda pasada igual (nuevos=" + d2.NewlyUnlocked.Count + ")");
                Stats.Record(inst, launcherLog, new PlayRecord { Start = DateTime.Now.AddHours(-3.5), End = DateTime.Now, SetId = "x", SetName = "Prueba", Target = 30, AvgFps = 30, LowFps = 29, PlaySec = 3600, Compiled = true });
                var d3 = Stats.Refresh(inst, launcherLog, true, null, () => 1, true);
                Core.Log((d3.Plays.Count == d.Plays.Count + 1 ? "OK    " : "FALLO ") + "sesion apuntada; nuevos: " + string.Join(", ", d3.NewlyUnlocked.Select(t => t.Name)));
                return 0;
            }
            catch (Exception e) { Core.Log("ERROR " + e); return 1; }
        }

        static int ModsTest(string inst, string log)
        {
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            Func<string, string> bin = f => Path.Combine(Core.LarpDir(inst), "bin", f);
            Action<bool, string> check = (ok, what) => { Core.Log((ok ? "OK    " : "FALLO ") + what); if (!ok) throw new Exception("falla: " + what); };
            try
            {
                Directory.CreateDirectory(bin(""));
                File.WriteAllText(bin("larp.exe"), "falso");
                var m = Mods.Catalog(inst).Mods.First(x => x.Id == "mandy-love");
                check(Mods.StateOf(inst, m) == ModState.Missing, "sin descargar");
                Mods.Download(inst, m, (t, p) => { });
                check(Mods.StateOf(inst, m) == ModState.Off, "descargado y apagado");
                Mods.Enable(inst, m);
                var w = Mods.Apply(inst);
                check(w.Count == 0 && File.Exists(bin("winmm.dll")) && Core.Sha256Of(bin("winmm.dll")) == m.Files[0].Sha256, "puesto bin\\winmm.dll");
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
                Core.Log("TODO BIEN");
                return 0;
            }
            catch (Exception e) { Core.Log("ERROR: " + e); return 1; }
        }

        // Comprueba, sin arrancar nada, si el launcher sabe reproducir el launch.ps1 de una instalación.
        static int LaunchScriptTest(string inst, string log)
        {
            var r = Core.ReadLaunchScript(inst);
            var sb = new StringBuilder();
            sb.AppendLine("ok=" + r.Ok);
            foreach (var u in r.Unknown) sb.AppendLine("desconocido: " + u);
            foreach (var kv in r.Env) sb.AppendLine(kv.Key + " = " + kv.Value);
            File.WriteAllText(log, sb.ToString());
            return r.Ok ? 0 : 1;
        }

        static int Capture(string pngBase)
        {
            try { Gui.Run(true, pngBase); return 0; }
            catch (Exception e) { File.WriteAllText(pngBase + "-error.txt", e.ToString()); return 1; }
        }

        // Prueba del cargador de partidas sobre una carpeta Larp de mentira (no abre el juego).
        static int SavesTest(string inst, string zip, string log)
        {
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            Func<string, string> data = rel => File.ReadAllText(Path.Combine(Saves.DataSaves(inst), rel));
            try
            {
                Directory.CreateDirectory(Path.Combine(Core.LarpDir(inst), "bin"));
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

        // Prueba de instalación + actualización sin interfaz y sin abrir el juego.
        static int SelfTest(string[] a)
        {
            if (a.Length < 4) return 2;
            string inst = a[1], game = a[2], log = a[3];
            Core.LogSink = s => File.AppendAllText(log, s + "\r\n");
            Action<string, int> prog = (t, p) => { };
            try
            {
                var gpus = Core.DetectGpus();
                foreach (var g in gpus) Core.Log("GPU: " + g.Name + " | " + g.Vendor + " | " + g.VramText);
                var main = Core.MainGpu(gpus);
                Core.Log("Principal: " + (main == null ? "-" : main.Name) + " -> " + Core.Flavor(main) + ", Series X recomendado: " + Core.RecommendSeriesX(main));
                foreach (var fl in new[] { "nvidia", "amd" })
                    foreach (var t in new[] { "estable", "arreglos", "pruebas" })
                    {
                        var r = Core.FindRelease(fl, t);
                        Core.Log("Release " + fl + " " + t + ": " + r.Tag + " " + r.AssetName + " " + r.Size + " sha=" + r.Sha256);
                    }
                Core.Log("Juego encontrado: " + (Core.FindGameDir(game) ?? "NO"));

                var rel = Core.FindRelease("nvidia", "estable");
                Core.Install(rel, inst, prog, true);
                Core.WriteGameDir(inst, game);
                Core.Log("Instalado: " + Core.InstalledTag(inst) + " | " + Core.BuildLine(inst) + " | impacto caché " + Core.CacheImpact(inst));

                // Simula datos del usuario y una versión vieja, y actualiza.
                string larp = Core.LarpDir(inst);
                Directory.CreateDirectory(Path.Combine(larp, @"data\7952987A\saves"));
                File.WriteAllText(Path.Combine(larp, @"data\7952987A\saves\partida-prueba.sav"), "no tocar");
                File.WriteAllText(Path.Combine(larp, "controls.ini"), "; mio");
                var d = new Dictionary<string, string>(); d["frame_rate"] = "40"; d["stream_budget"] = "2500";
                Core.SetOptions(inst, d);
                File.WriteAllText(Path.Combine(larp, @"bin\shader-replace\resto-viejo.bin"), "x");
                File.WriteAllText(Path.Combine(larp, Core.VersionFile), "v0.0.0-viejo");

                var upd = Core.FindRelease("nvidia", "pruebas");
                Core.Install(upd, inst, prog, false);
                Core.WriteGameDir(inst, game);
                var opts = Core.ReadIni(Path.Combine(larp, "options.ini"));
                bool ok = File.ReadAllText(Path.Combine(larp, @"data\7952987A\saves\partida-prueba.sav")) == "no tocar"
                    && File.ReadAllText(Path.Combine(larp, "controls.ini")) == "; mio"
                    && opts["frame_rate"] == "40" && opts["stream_budget"] == "2500"
                    && !File.Exists(Path.Combine(larp, @"bin\shader-replace\resto-viejo.bin"))
                    && Core.InstalledTag(inst) == upd.Tag
                    && File.ReadAllText(Path.Combine(larp, "game-dir.txt")).Trim() == game;
                Core.Log("Actualizado a " + Core.InstalledTag(inst) + " | " + Core.BuildLine(inst));
                Core.Log("game-dir.txt bytes: " + BitConverter.ToString(File.ReadAllBytes(Path.Combine(larp, "game-dir.txt")).Take(6).ToArray()));
                Core.Log(ok ? "PRUEBA OK" : "PRUEBA FALLIDA");
                return ok ? 0 : 1;
            }
            catch (Exception e) { Core.Log("EXCEPCION: " + e); return 3; }
        }
    }
}
