// Larp Launcher: instala, actualiza y arranca LarpCity (github.com/larpcity/larp) con pocos clics.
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
//      partidas (data\), caché de shaders (cache\), logs, mods, controls.ini ni game-dir.txt;
//      options.ini se fusiona (se conservan tus valores).
//
// Modo de prueba sin interfaz (no abre el juego):
//   LarpLauncher.exe --prueba <carpetaInstalacion> <carpetaJuego> <archivoLog>
//   LarpLauncher.exe --prueba-autoactualizacion <archivoLog>   (se reemplaza por la última versión publicada)

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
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
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Larp Launcher")]
[assembly: System.Reflection.AssemblyDescription("Lanzador no oficial para LarpCity")]
[assembly: System.Reflection.AssemblyProduct("Larp Launcher")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]

namespace LarpLauncher
{
    // ------------------------------------------------------------------------------------------
    // Configuración del launcher (LarpLauncher.ini junto al .exe: portable).
    // ------------------------------------------------------------------------------------------
    class Config
    {
        public string InstallDir = "";
        public string GameDir = "";
        public string Channel = "estable";     // estable | pruebas
        public string Console = "";            // "" = el recomendado, s, x
        public string FrameRate = "60";        // 30 | 40 | 60
        public string Memory = "auto";         // auto | default | 2500 | 2000
        public bool AutoUpdate = true;
        public bool Intro = false;
        public bool FirstPlayDone = false;
        public string SaveSet = "";            // id de la partida elegida (Larp\partidas\<id>)
        public string FilePath = "";

        public static string Locate()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string p = Path.Combine(exeDir, "LarpLauncher.ini");
            if (Core.IsWritableDir(exeDir)) return p;
            string alt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LarpLauncher");
            Directory.CreateDirectory(alt);
            return Path.Combine(alt, "LarpLauncher.ini");
        }

        public static Config Load()
        {
            var c = new Config();
            c.FilePath = Locate();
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
                    case "canal": c.Channel = v == "pruebas" ? "pruebas" : "estable"; break;
                    case "consola": c.Console = (v == "s" || v == "x") ? v : ""; break;
                    case "fps": if (v == "30" || v == "40" || v == "60") c.FrameRate = v; break;
                    case "memoria": if (v == "auto" || v == "default" || v == "2500" || v == "2000") c.Memory = v; break;
                    case "actualizar_solo": c.AutoUpdate = v != "0"; break;
                    case "intro": c.Intro = v == "1"; break;
                    case "primera_partida_hecha": c.FirstPlayDone = v == "1"; break;
                    case "partida": c.SaveSet = v; break;
                }
            }
            return c;
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("; Ajustes de Larp Launcher. Se pueden cambiar desde el propio launcher.");
            sb.AppendLine("carpeta_instalacion = " + InstallDir);
            sb.AppendLine("carpeta_juego = " + GameDir);
            sb.AppendLine("canal = " + Channel);
            sb.AppendLine("consola = " + Console);
            sb.AppendLine("fps = " + FrameRate);
            sb.AppendLine("memoria = " + Memory);
            sb.AppendLine("actualizar_solo = " + (AutoUpdate ? "1" : "0"));
            sb.AppendLine("intro = " + (Intro ? "1" : "0"));
            sb.AppendLine("primera_partida_hecha = " + (FirstPlayDone ? "1" : "0"));
            sb.AppendLine("partida = " + SaveSet);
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
        public string VramText { get { return Vram > 0 ? Math.Round(Vram / 1073741824.0) + " GB" : "memoria desconocida"; } }
    }

    class Release
    {
        public string Tag = "", Title = "", Url = "", AssetName = "", Sha256 = "", Published = "";
        public long Size;
        public bool Pre;
    }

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

        public static string Flavor(Gpu g) { return g != null && g.Vendor == "amd" ? "amd" : "nvidia"; }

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

        static bool AssetMatches(string name, string flavor)
        {
            string n = name.ToLowerInvariant();
            if (!n.EndsWith("-full.zip") || n.Contains("linux") || !n.Contains("windows")) return false;
            return flavor == "amd" ? n.Contains("amd") : !n.Contains("amd");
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
                rel.AssetName = Str(a, "name");
                rel.Url = Str(a, "browser_download_url");
                rel.Size = a.ContainsKey("size") ? Convert.ToInt64(a["size"]) : 0;
                string dg = Str(a, "digest");
                if (dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) rel.Sha256 = dg.Substring(7).ToLowerInvariant();
                return rel;
            }
            return null;
        }

        // flavor: nvidia | amd. pruebas: también pre-releases (release candidates).
        public static Release FindRelease(string flavor, bool pruebas)
        {
            if (flavor == "nvidia" && !pruebas)
            {
                var latest = FromJson(Json(GetString(Api + "/releases/latest")) as Dictionary<string, object>, flavor);
                if (latest != null) return latest;
            }
            var all = Json(GetString(Api + "/releases?per_page=60")) as object[];
            if (all == null) throw new Exception("GitHub no devolvió la lista de versiones.");
            var found = new List<Release>();
            foreach (object o in all)
            {
                var rel = FromJson(o as Dictionary<string, object>, flavor);
                if (rel == null) continue;
                // Las de AMD siempre salen como pre-release: en AMD el canal estable es la más nueva de AMD.
                if (flavor == "nvidia" && !pruebas && rel.Pre) continue;
                found.Add(rel);
            }
            var best = found.OrderByDescending(x => x.Published, StringComparer.Ordinal).FirstOrDefault();
            if (best == null) throw new Exception("No encontré ningún paquete para Windows " + (flavor == "amd" ? "AMD" : "NVIDIA") + " en GitHub.");
            return best;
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
                || r.StartsWith("data/") || r.StartsWith("partidas/") || r.StartsWith("cache/") || r.StartsWith("logs/") || r.StartsWith("mods/");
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
                        + "• Pulsa «Arreglar» en el ajuste de NVIDIA si aparece.\n"
                        + "• Usa el modo Series S.\n"
                        + "• En Opciones pon «Memoria de vídeo: Baja».";
                case -2005270522: // 0x887A0006
                    return "La tarjeta gráfica se ha colgado (error 0x887A0006).\n\nActualiza el driver de la gráfica, usa Series S y en Opciones pon «Memoria de vídeo: Baja».";
                case -1073740791:
                    return "Se ha usado la gráfica equivocada o se ha quedado sin memoria de vídeo.\n\nUsa el modo Series S y en Opciones pon «Memoria de vídeo: Muy baja».";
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

        public static string Pick(IWin32Window owner, string title, string initial)
        {
            try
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
                int hr = dlg.Show(owner == null ? IntPtr.Zero : owner.Handle);
                if (hr != 0) return null;
                IShellItem res;
                dlg.GetResult(out res);
                string path;
                res.GetDisplayName(0x80058000, out path); // SIGDN_FILESYSPATH
                return path;
            }
            catch
            {
                using (var fb = new FolderBrowserDialog())
                {
                    fb.Description = title;
                    if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) fb.SelectedPath = initial;
                    return fb.ShowDialog(owner) == DialogResult.OK ? fb.SelectedPath : null;
                }
            }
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

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => MessageBox.Show("Error inesperado:\n\n" + e.Exception.Message, "Larp Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                    if (!got) { MessageBox.Show("Larp Launcher ya está abierto.", "Larp Launcher"); return 0; }
                }
                Application.Run(new MainForm());
                try { mutex.ReleaseMutex(); } catch { }
            }
            return 0;
        }

        // Captura de la ventana principal y de la de partidas (para revisar el diseño sin tocar nada).
        static int Capture(string pngBase)
        {
            Application.EnableVisualStyles();
            var f = new MainForm { CaptureMode = true, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
            f.Shown += async (s, e) =>
            {
                await Task.Delay(1500);
                f.CaptureTo(pngBase + "-principal.png");
                f.CaptureOptions(pngBase + "-opciones.png");
                f.ShowSetupForCapture();
                await Task.Delay(500);
                f.CaptureTo(pngBase + "-config.png");
                var cfgSet = Config.Load();
                var p = new PartidasForm(cfgSet.InstallDir, cfgSet.SaveSet, f.UiScale) { StartPosition = FormStartPosition.Manual, Location = new Point(60, 60) };
                p.Shown += async (s2, e2) =>
                {
                    await Task.Delay(1500);
                    MainForm.ScreenShot(p, pngBase + "-partidas.png");
                    p.Close();
                    f.Close();
                };
                p.Show(f);
            };
            Application.Run(f);
            return 0;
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
                    foreach (var t in new[] { false, true })
                    {
                        var r = Core.FindRelease(fl, t);
                        Core.Log("Release " + fl + (t ? " pruebas" : " estable") + ": " + r.Tag + " " + r.AssetName + " " + r.Size + " sha=" + r.Sha256);
                    }
                Core.Log("Juego encontrado: " + (Core.FindGameDir(game) ?? "NO"));

                var rel = Core.FindRelease("nvidia", false);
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

                var upd = Core.FindRelease("nvidia", true);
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
