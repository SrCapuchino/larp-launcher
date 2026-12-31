// El motor: Vodka Continued (git.gtahub.st/ClemEsBot1/vodka-continued), que sigue a VODKA desde que cerró el 22-12-2026. Buscar versiones, instalar (el paquete y los componentes que baja
// su propio scripts\get-runtimes.ps1), arrancar el juego, el ajuste del driver de NVIDIA, y el paso desde LarpCity:
// mover lo del usuario a la carpeta nueva y borrar lo que LarpCity dejó.
//
// <carpeta de instalación>\Rampa\
//   motor\          VODKA: vodka-continued.exe (vodka.exe hasta la 0.9), shader-replace\, scripts\ y los componentes (D3D12\, dlss\, streamline\,
//                   mfg\, fsr\, xess\, SDL3.dll). version.txt = la versión puesta; paquete.txt = los archivos del
//                   último paquete, para quitar los que una versión nueva ya no trae. Una actualización solo toca esto.
//   data\           LARP_DATA_DIR: 7952987A\saves (las partidas) y 7952987A\settings.ini (los ajustes de F10)
//   cache\          LARP_CACHE_DIR: los gráficos ya preparados
//   logs\play.log   lo que escribe vodka.exe mientras se juega
//   partidas\ estadisticas\ mods\   del launcher
//   copias\         partidas y ajustes de antes de cada cambio de versión, en .zip
//   motores\        el paquete del VODKA original que se tenía: su página ya no existe y sin esto no se podría volver
//   controles.ini   LARP_MNK_BINDINGS: teclado y ratón (lo crea vodka.exe la primera vez)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LarpLauncher
{
    static partial class Core
    {
        public const string Repo = "ClemEsBot1/vodka-continued";
        public const string EnginePage = "git.gtahub.st/" + Repo;   // la página oficial (CodeFloe es su espejo, sin las descargas)
        public const string EngineName = "VODKA";
        public const string EngineAsset = "vodka-continued-win64.zip";
        public const string EngineIssues = EnginePage + "/issues";
        static readonly string Api = "https://git.gtahub.st/api/v1/repos/" + Repo;   // Forgejo: las mismas claves que GitHub
        // Sus etiquetas son vodka-continued-1.1.5; aquí se llaman v1.1.5, que además queda por delante de las v0.x.
        const string TagPrefix = "vodka-continued-";
        // El programa del juego, del más nuevo al más viejo.
        static readonly string[] EngineExes = { "vodka-continued.exe", "vodka.exe" };

        // Los componentes que el launcher de VODKA instala por defecto (scripts\get-runtimes.ps1 los baja de sus autores
        // y comprueba su SHA-256 y su firma). Los que ya están bien no se vuelven a bajar.
        const string RuntimeList = "D3D12,DLSS,Streamline,MFG,FSR,XeSS,SDL3";
        // Archivos del paquete que no se instalan: el launcher propio de VODKA (Rampa hace su papel).
        // Tampoco lo de Linux ni el motor de dibujo «Native», que solo sabe arrancar su launcher y se cuelga en parte de las
        // NVIDIA: Rampa usa el de siempre («Legacy»).
        static readonly string[] SkippedFiles = { "vodka-launcher.exe", "vodka-continued-launcher.exe" };
        static readonly string[] SkippedDirs = { "linux/", "native/" };

        // ---- Carpetas ----
        public static string HomeDir(string inst) { return Path.Combine(inst, "Rampa"); }
        public static string EngineDir(string inst) { return Path.Combine(HomeDir(inst), "motor"); }
        public static string EngineExe(string inst)
        {
            string dir = EngineDir(inst);
            return Path.Combine(dir, EngineExes.FirstOrDefault(n => File.Exists(Path.Combine(dir, n))) ?? EngineExes[0]);
        }
        public static string DataDir(string inst) { return Path.Combine(HomeDir(inst), "data"); }
        public static string CacheDir(string inst) { return Path.Combine(HomeDir(inst), "cache"); }
        public static string LogsDir(string inst) { return Path.Combine(HomeDir(inst), "logs"); }
        public static string BindingsFile(string inst) { return Path.Combine(HomeDir(inst), "controles.ini"); }

        public static bool IsInstalled(string inst)
        {
            return inst != "" && File.Exists(EngineExe(inst)) && Directory.Exists(Path.Combine(EngineDir(inst), "shader-replace"));
        }

        public static string InstalledTag(string inst)
        {
            try
            {
                string vf = Path.Combine(EngineDir(inst), "version.txt");
                if (File.Exists(vf)) return File.ReadAllText(vf).Trim();
            }
            catch { }
            return "";
        }

        // ---- Versiones de VODKA ----
        // Las últimas que se han visto, con sus notas: para saber si una actualización vuelve a preparar los gráficos.
        public static List<Release> KnownReleases = new List<Release>();

        static Release FromJson(Dictionary<string, object> r)
        {
            if (r == null || (r.ContainsKey("draft") && (bool)r["draft"])) return null;
            var assets = r.ContainsKey("assets") ? r["assets"] as object[] : null;
            if (assets == null) return null;
            Release rel = null;
            string sums = "";
            foreach (object o in assets)
            {
                var a = o as Dictionary<string, object>;
                if (a == null) continue;
                string name = Str(a, "name");
                if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) sums = Str(a, "browser_download_url");
                if (!name.Equals(EngineAsset, StringComparison.OrdinalIgnoreCase)) continue;
                rel = new Release();
                string tag = Str(r, "tag_name");
                rel.Tag = tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase) ? "v" + tag.Substring(TagPrefix.Length) : tag;
                rel.Title = Str(r, "name");
                rel.Pre = r.ContainsKey("prerelease") && (bool)r["prerelease"];
                rel.Published = Str(r, "published_at");
                rel.Notes = Str(r, "body");
                rel.AssetName = name;
                rel.Url = Str(a, "browser_download_url");
                rel.Size = a.ContainsKey("size") ? Convert.ToInt64(a["size"]) : 0;
                string dg = Str(a, "digest");
                if (dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) rel.Sha256 = dg.Substring(7).ToLowerInvariant();
            }
            if (rel != null) rel.SumsUrl = sums;
            return rel;
        }

        public static List<Release> ListReleases()
        {
            var found = new List<Release>();
            var all = Json(GetString(Api + "/releases?limit=50")) as object[];
            if (all != null)
                foreach (object o in all)
                {
                    var rel = FromJson(o as Dictionary<string, object>);
                    if (rel != null && Regex.IsMatch(rel.Tag, @"^v?\d+\.\d+\.\d+")) found.Add(rel);
                }
            if (found.Count > 0) KnownReleases = found;
            return found;
        }

        // La versión estable más nueva. Las de prueba (-beta.N) salen marcadas como tales y no se ofrecen.
        public static Release FindRelease()
        {
            var list = ListReleases();
            var best = list.Where(x => !x.Pre).OrderByDescending(x => VersionKey(x.Tag), VersionComparer).FirstOrDefault();
            if (best == null) best = FromJson(Json(GetString(Api + "/releases/latest")) as Dictionary<string, object>);
            if (best == null) throw new Exception("No encuentro " + EngineAsset + " en las versiones de VODKA (" + EnginePage + ").");
            return best;
        }

        // Una versión concreta, para volver a ella o reinstalarla. null si ya no está.
        public static Release FindReleaseByTag(string tag, string inst)
        {
            var known = KnownReleases.FirstOrDefault(r => r.Tag == tag);
            if (known != null) return known;
            if (IsOriginal(tag)) return KeptRelease(inst, tag);
            return FromJson(Json(GetString(Api + "/releases/tags/" + Uri.EscapeDataString(TagPrefix + tag.TrimStart('v')))) as Dictionary<string, object>);
        }

        // ---- El VODKA original (v0.x) ----
        // GitHub cerró su página el 22-12-2026: sus versiones ya no se pueden descargar. Antes de pasar a Vodka Continued se
        // guarda aquí el paquete que se tenía, para poder volver aunque no haya internet.
        public static bool IsOriginal(string tag) { return VersionKey(tag)[0] == 0; }
        static string KeptDir(string inst) { return Path.Combine(HomeDir(inst), "motores"); }
        static string KeptZip(string inst, string tag) { return Path.Combine(KeptDir(inst), "vodka-" + tag + ".zip"); }

        public static Release KeptRelease(string inst, string tag)
        {
            string zip = KeptZip(inst, tag), sum = zip + ".sha256";
            if (inst == "" || !File.Exists(zip) || !File.Exists(sum)) return null;
            return new Release { Tag = tag, Title = "VODKA " + tag, AssetName = Path.GetFileName(zip), LocalZip = zip,
                Size = new FileInfo(zip).Length, Sha256 = File.ReadAllText(sum).Trim(), Notes = "", Url = "", SumsUrl = "", Published = "" };
        }

        public static List<Release> KeptReleases(string inst)
        {
            if (inst == "" || !Directory.Exists(KeptDir(inst))) return new List<Release>();
            return Directory.GetFiles(KeptDir(inst), "vodka-v*.zip").Select(f => KeptRelease(inst, Path.GetFileNameWithoutExtension(f).Substring("vodka-".Length)))
                .Where(r => r != null).ToList();
        }

        // Guarda el paquete de la versión puesta (los archivos de paquete.txt y el mfg\ que le toca, que cambia de versión) y
        // comprueba lo guardado archivo a archivo. Si no se puede, falla: mejor no actualizar que no poder volver.
        static void KeepEngine(string inst, string tag)
        {
            if (KeptRelease(inst, tag) != null) return;
            string motor = EngineDir(inst), manifest = Path.Combine(motor, "paquete.txt");
            var files = File.Exists(manifest) ? File.ReadAllLines(manifest).Select(l => l.Trim()).Where(l => l != "").ToList() : new List<string>();
            Func<string, IEnumerable<string>> under = d => Directory.Exists(Path.Combine(motor, d))
                ? Directory.GetFiles(Path.Combine(motor, d), "*", SearchOption.AllDirectories).Select(f => f.Substring(motor.Length + 1).Replace('\\', '/')) : new string[0];
            files.Add(Path.GetFileName(EngineExe(inst)));
            files.AddRange(under("shader-replace")); files.AddRange(under("scripts")); files.AddRange(under("mfg"));
            files = files.Distinct(StringComparer.OrdinalIgnoreCase).Where(f => File.Exists(Path.Combine(motor, f.Replace('/', '\\')))).ToList();

            Directory.CreateDirectory(KeptDir(inst));
            string zip = KeptZip(inst, tag), part = zip + ".part";
            if (File.Exists(part)) File.Delete(part);
            using (var z = ZipFile.Open(part, ZipArchiveMode.Create))
                foreach (string f in files) z.CreateEntryFromFile(Path.Combine(motor, f.Replace('/', '\\')), f, CompressionLevel.Fastest);
            using (var z = ZipFile.OpenRead(part))
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                if (z.Entries.Count != files.Count) throw new Exception("La copia de VODKA " + tag + " ha salido incompleta. No actualizo.");
                foreach (var e in z.Entries)
                    using (var s = e.Open())
                        if (BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant() != Sha256Of(Path.Combine(motor, e.FullName.Replace('/', '\\'))))
                            throw new Exception("La copia de VODKA " + tag + " no coincide (" + e.FullName + "). No actualizo.");
            }
            if (File.Exists(zip)) File.Delete(zip);
            File.Move(part, zip);
            File.WriteAllText(zip + ".sha256", Sha256Of(zip), new UTF8Encoding(false));
            Log("VODKA " + tag + " guardado para poder volver: " + zip + " (" + files.Count + " archivos comprobados)");
        }

        // Clave para ordenar versiones: mayor, menor, parche; la final por delante de sus candidatas (-rc.N).
        public static int[] VersionKey(string tag)
        {
            var m = Regex.Match(tag ?? "", @"^v?(\d+)\.(\d+)\.(\d+)(.*)$");
            if (!m.Success) return new[] { -1, -1, -1, -1, -1 };
            string rest = m.Groups[4].Value;
            var rc = Regex.Match(rest, @"(?:rc|beta)\.?(\d+)", RegexOptions.IgnoreCase);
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

        // Lo que dicen las notas de una versión de VODKA sobre los gráficos ya preparados. No tienen un formato fijo:
        //   «0% shader translation cache invalidation», «Keep your shader cache», «zero shader-cache invalidation»: no se rehacen.
        //   «your shader cache will rebuild once», «one-time CPU DXIL re-translation», «recompiles ~5% of pipelines»: sí.
        public static ShaderImpact NotesImpact(string notes)
        {
            if (string.IsNullOrEmpty(notes)) return ShaderImpact.Unknown;
            // Lo que dicen del motor «Native» no cuenta: Rampa no lo usa.
            string n = string.Join("\n", notes.Replace("*", "").Replace("`", "").Split('\n').Where(l => !Regex.IsMatch(l, @"\bnative\b", RegexOptions.IgnoreCase)));
            // «triggers a one-time ... rebuild» manda aunque las notas también digan «keep your cache folder» (v0.7.7).
            if (Regex.IsMatch(n, @"(triggers a one-time|(?<!no )one-time (shader|cpu))[^.\n]{0,90}(rebuild|recompil|re-?translat)", RegexOptions.IgnoreCase))
                return ShaderImpact.Rebuild;
            if (Regex.IsMatch(n, @"(\b0\s*%|\bzero\b)[^.\n]{0,80}invalidat|invalidates 0\s*%|keep (your )?(existing )?(settings and )?(shader )?cache|no (settings reset or )?shader cache deletion|cache[^.\n]{0,40}stays? (valid|intact)|settings and shaders stay", RegexOptions.IgnoreCase))
                return ShaderImpact.None;
            if (Regex.IsMatch(n, @"recompile|rebuil[dt]|shaders are prepared again|re-?translat|translated again|delete (the|your|their) cache", RegexOptions.IgnoreCase))
                return ShaderImpact.Rebuild;
            return ShaderImpact.Unknown;
        }

        // Qué les pasa a los gráficos al ir de «from» a «to» (en cualquier sentido): se miran las notas de todas las
        // versiones entre las dos. Rebuild si alguna los rehace; None solo si todas dicen que no.
        public static ShaderImpact UpdateImpact(string from, string to)
        {
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || from == to) return ShaderImpact.Unknown;
            // Entre el VODKA original y Vodka Continued está la 0.9.0, que rehace una parte (10.906 de 25.904 en NVIDIA).
            if (IsOriginal(from) != IsOriginal(to)) return ShaderImpact.Rebuild;
            if (!KnownReleases.Any(r => r.Tag == from) || !KnownReleases.Any(r => r.Tag == to)) return ShaderImpact.Unknown;
            string lo = CompareVersions(from, to) < 0 ? from : to, hi = lo == from ? to : from;
            var steps = KnownReleases.Where(r => CompareVersions(r.Tag, lo) > 0 && CompareVersions(r.Tag, hi) <= 0).Select(r => NotesImpact(r.Notes)).ToList();
            if (steps.Count == 0) return ShaderImpact.Unknown;
            if (steps.Contains(ShaderImpact.Rebuild)) return ShaderImpact.Rebuild;
            return steps.All(x => x == ShaderImpact.None) ? ShaderImpact.None : ShaderImpact.Unknown;
        }

        // ---- Instalación ----
        // Descarga el paquete de `rel` (o usa el guardado en motores\), comprueba su SHA-256, lo pone en Rampa\motor y baja los componentes.
        // Sirve para instalar, actualizar, volver atrás y reparar. No toca data\, cache\, partidas\ ni nada fuera de motor\.
        public static void Install(Release rel, string inst, Action<string, int> progress)
        {
            if (EngineRunning()) throw new Exception("El juego está abierto. Ciérralo antes de instalar o actualizar.");
            string home = HomeDir(inst), motor = EngineDir(inst);
            bool fresh = !File.Exists(EngineExe(inst));
            long free = FreeBytes(inst);
            long need = rel.Size * 3 + (fresh ? 4L : 1L) * 1073741824;
            if (free >= 0 && free < need)
                throw new Exception(string.Format("No hay espacio suficiente en el disco: quedan {0:0.0} GB y hacen falta unos {1:0.0} GB.", free / 1073741824.0, need / 1073741824.0));

            string tmp = Path.Combine(home, "descarga");
            Directory.CreateDirectory(tmp);
            bool kept = !string.IsNullOrEmpty(rel.LocalZip);
            string zip = kept ? rel.LocalZip : Path.Combine(tmp, "vodka-" + rel.Tag + ".zip");
            string sha = ExpectedSha(rel);
            if (kept && Sha256Of(zip) != sha) throw new Exception("La copia guardada de VODKA " + rel.Tag + " está dañada: " + zip);

            if (!(File.Exists(zip) && Sha256Of(zip) == sha))
            {
                string part = zip + ".part";
                Log("Descargando VODKA " + rel.Tag + " (" + (rel.Size / 1048576) + " MB)...");
                Download(rel.Url, part, rel.Size, (done, total) =>
                    progress(string.Format("Descargando VODKA {0}: {1} de {2} MB", rel.Tag, done / 1048576, Math.Max(1, total / 1048576)), total > 0 ? (int)(done * 100 / total) : 0));
                progress("Comprobando que la descarga está bien...", -1);
                string got = Sha256Of(part);
                if (got != sha)
                {
                    File.Delete(part);
                    throw new Exception("La descarga está dañada (la huella SHA-256 no coincide con la que publica VODKA). Vuelve a intentarlo.");
                }
                Log("SHA-256 correcto: " + got);
                if (File.Exists(zip)) File.Delete(zip);
                File.Move(part, zip);
            }

            Directory.CreateDirectory(motor);
            string versionFile = Path.Combine(motor, "version.txt");
            string manifest = Path.Combine(motor, "paquete.txt");
            string root = Path.GetFullPath(motor).TrimEnd('\\') + "\\";
            using (var z = ZipFile.OpenRead(zip))
            {
                // Los archivos pueden venir sueltos o dentro de una carpeta: se mira dónde está el programa.
                var names = z.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
                string exeName = EngineExes.FirstOrDefault(x => names.Any(n => IsTopFile(n, x)));
                if (exeName == null) throw new Exception("El paquete descargado no trae " + EngineExes[0] + ": no es el esperado.");
                string exeEntry = names.First(n => IsTopFile(n, exeName));
                string prefix = exeEntry.Substring(0, exeEntry.Length - exeName.Length);
                if (!names.Any(n => n.StartsWith(prefix + "shader-replace/", StringComparison.OrdinalIgnoreCase)) || !names.Any(n => n.Equals(prefix + "scripts/get-runtimes.ps1", StringComparison.OrdinalIgnoreCase)))
                    throw new Exception("El paquete descargado no trae shader-replace ni scripts\\get-runtimes.ps1: no es el esperado.");

                // Antes de tocar nada: copia comprobada de las partidas y los ajustes, y del motor si ya no se puede descargar.
                string have = InstalledTag(inst);
                if (have != rel.Tag)
                {
                    progress("Copiando tus partidas y ajustes antes de cambiar de versión", -1);
                    Saves.SafetyCopy(inst, "antes-de-" + rel.Tag + "-desde-" + (have == "" ? "nada" : have));
                    if (have != "" && IsOriginal(have) && !IsOriginal(rel.Tag))
                    {
                        progress("Guardando VODKA " + have + " por si quieres volver", -1);
                        KeepEngine(inst, have);
                    }
                }

                // A medio instalar no hay versión puesta: si algo falla, la próxima vez se instala entera.
                if (File.Exists(versionFile)) File.Delete(versionFile);

                var files = z.Entries.Where(e => !e.FullName.EndsWith("/") && e.FullName.Replace('\\', '/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Select(e => new { E = e, Rel = e.FullName.Replace('\\', '/').Substring(prefix.Length) })
                    .Where(x => x.Rel != "" && !SkippedFiles.Contains(x.Rel, StringComparer.OrdinalIgnoreCase)
                        && !SkippedDirs.Any(d => x.Rel.StartsWith(d, StringComparison.OrdinalIgnoreCase))).ToList();
                var fresher = new HashSet<string>(files.Select(x => x.Rel), StringComparer.OrdinalIgnoreCase);

                // shader-replace es entero del paquete (mezclar archivos de otra versión da gráficos rotos); de lo demás
                // se quita solo lo que puso el paquete anterior y este ya no trae. Los componentes y mods no se tocan.
                string sr = Path.Combine(motor, "shader-replace");
                if (Directory.Exists(sr)) DeleteTree(sr);
                if (File.Exists(manifest))
                    foreach (string old in File.ReadAllLines(manifest).Where(l => l.Trim() != "" && !fresher.Contains(l.Trim())))
                    {
                        string p = Path.GetFullPath(Path.Combine(motor, old.Trim().Replace('/', '\\')));
                        if (p.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(p)) { try { File.Delete(p); } catch { } }
                    }

                foreach (string old in EngineExes.Where(x => !fresher.Contains(x)))
                    if (File.Exists(Path.Combine(motor, old))) File.Delete(Path.Combine(motor, old));

                int i = 0;
                foreach (var x in files)
                {
                    i++;
                    string target = Path.GetFullPath(Path.Combine(motor, x.Rel.Replace('/', '\\')));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // ruta rara en el zip
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    x.E.ExtractToFile(target, true);
                    if (i % 20 == 0 || i == files.Count) progress("Instalando VODKA... " + i + " de " + files.Count, i * 100 / files.Count);
                }
                File.WriteAllLines(manifest, files.Select(x => x.Rel), new UTF8Encoding(false));
            }

            InstallRuntimes(motor, progress);
            foreach (string d in new[] { CacheDir(inst), DataDir(inst), LogsDir(inst) }) Directory.CreateDirectory(d);
            File.WriteAllText(versionFile, rel.Tag, new UTF8Encoding(false));
            try { Directory.Delete(tmp, true); } catch { }
            Log("Instalado VODKA " + rel.Tag + " en " + motor);
        }

        static bool IsTopFile(string n, string file)
        {
            return n.Equals(file, StringComparison.OrdinalIgnoreCase) || n.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase) && n.Count(ch => ch == '/') == 1;
        }

        // La huella que publica VODKA: la de la página o, si no la da, la de su SHA256SUMS.txt. Sin huella no se instala.
        static string ExpectedSha(Release rel)
        {
            if (rel.Sha256 != "") return rel.Sha256;
            if (rel.SumsUrl != "")
            {
                foreach (string line in GetString(rel.SumsUrl).Split('\n'))
                {
                    var m = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
                    if (m.Success && m.Groups[2].Value.Trim().Equals(rel.AssetName, StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value.ToLowerInvariant();
                }
            }
            throw new Exception("VODKA " + rel.Tag + " no publica la huella SHA-256 de su paquete: no lo instalo sin poder comprobarlo.");
        }

        // scripts\get-runtimes.ps1 del propio paquete: baja de sus autores (NVIDIA, AMD, Intel, Microsoft, SDL…) las
        // versiones fijadas, comprueba SHA-256 y firma, y se salta lo que ya está bien.
        static void InstallRuntimes(string motor, Action<string, int> progress)
        {
            string script = Path.Combine(motor, "scripts", "get-runtimes.ps1");
            string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            Func<string, string> q = s => "'" + s.Replace("'", "''") + "'";
            var psi = new ProcessStartInfo(ps, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"& " + q(script) + " -Destination " + q(motor)
                + " -Components " + RuntimeList + "; exit $LASTEXITCODE\"");
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8;
            psi.WorkingDirectory = motor;
            psi.EnvironmentVariables.Remove("PSModulePath");
            var tail = new List<string>();
            progress("Bajando los componentes de VODKA (DLSS, FSR, XeSS, Direct3D...)", -1);
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler onLine = (s, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data)) return;
                    string l = e.Data.Trim();
                    lock (tail) { tail.Add(l); if (tail.Count > 12) tail.RemoveAt(0); }
                    Log("componentes: " + l);
                    var m = Regex.Match(l, @"^Downloading (.+?)\.\.\.$");
                    if (m.Success) progress("Bajando " + m.Groups[1].Value + "...", -1);
                };
                p.OutputDataReceived += onLine;
                p.ErrorDataReceived += onLine;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();   // sin plazo: espera también a que se lea toda la salida
                if (p.ExitCode != 0)
                    throw new Exception("No se han podido bajar los componentes de VODKA (código " + p.ExitCode + "). Lo último que dijo:\n" + string.Join("\n", tail.Skip(Math.Max(0, tail.Count - 4))));
            }
        }

        // ---- Juego abierto ----
        public static List<Process> EngineProcesses() { return new[] { "vodka-continued", "vodka", "vodka-native" }.SelectMany(n => Process.GetProcessesByName(n)).ToList(); }
        public static bool EngineRunning() { return EngineProcesses().Count > 0; }

        // ---- Arranque ----
        public class Launch
        {
            public Process Proc;
            public string Log = "";      // logs\play.log: lo que VODKA escribe en su salida (el resumen del arranque)
            public string Detail { get { return Log + ".err"; } }   // su registro con hora (fps, memoria, tirones), que va por la de errores
            Task copyOut, copyErr;
            FileStream outFile, errFile;

            internal void Pipe(Process p, string log)
            {
                Log = log;
                KeepOld(log);
                outFile = new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                errFile = new FileStream(log + ".err", FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                copyOut = CopyFlushing(p.StandardOutput.BaseStream, outFile);
                copyErr = CopyFlushing(p.StandardError.BaseStream, errFile);
            }

            // El registro de las 10 partidas anteriores, en logs\anteriores: cada partida escribe encima de play.log.
            internal static void KeepOld(string log)
            {
                try
                {
                    var f = new FileInfo(log);
                    if (!f.Exists || f.Length == 0) return;
                    string dir = Path.Combine(f.DirectoryName, "anteriores");
                    Directory.CreateDirectory(dir);
                    File.Copy(log, Path.Combine(dir, "play-" + f.LastWriteTime.ToString("yyyyMMdd-HHmmss") + ".log"), true);
                    foreach (string old in Directory.GetFiles(dir, "play-*.log").OrderByDescending(x => x, StringComparer.Ordinal).Skip(10)) File.Delete(old);
                }
                catch (Exception e) { Core.Log("No pude guardar el registro anterior: " + e.Message); }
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

            // Tras salir el juego: los errores al final del play.log.
            public void Finish()
            {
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

        // Arranca vodka.exe como lo hace el launcher de VODKA (process.rs, prepare_command): las mismas variables y
        // argumentos, con las carpetas de Rampa. resolution: una de Catalog.Resolutions, o "default" (la que tenga guardada
        // el juego). streamBudget: "default" o MB. extraEnv: las variables LARP_* de las opciones de Gráficos (ganan).
        // Los fps, la ventana y el HDR no van por variable sino en settings.ini, para que F10 los pueda cambiar.
        // Lanza excepción si no se puede.
        public static Launch StartGame(string inst, string gameDir, bool seriesS, bool intro, string resolution, string streamBudget, IDictionary<string, string> extraEnv)
        {
            var psi = GameStartInfo(inst, gameDir, seriesS, intro, resolution, streamBudget, extraEnv);
            foreach (string d in new[] { CacheDir(inst), DataDir(inst), LogsDir(inst) }) Directory.CreateDirectory(d);
            Log("VODKA " + InstalledTag(inst) + " - " + (IsOriginal(InstalledTag(inst)) ? "original" : EnginePage + "/releases"));
            Log("juego: " + gameDir + ", como Xbox Series " + (seriesS ? "S" : "X") + ", resolución " + (resolution == "default" ? "la del juego" : resolution)
                + ", stream budget " + (streamBudget ?? "default"));
            var mine = (extraEnv ?? new Dictionary<string, string>()).Where(kv => kv.Key != "LARP_MFG_UNLOCKER" || kv.Value == "off").ToList();
            if (mine.Count > 0) Log("opciones avanzadas: " + string.Join(", ", mine.Select(kv => kv.Key + "=" + kv.Value)));

            var l = new Launch();
            l.Proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            l.Proc.Start();
            l.Pipe(l.Proc, Path.Combine(LogsDir(inst), "play.log"));
            return l;
        }

        // Cómo se arranca, sin arrancarlo (también para comprobarlo en las pruebas).
        public static ProcessStartInfo GameStartInfo(string inst, string gameDir, bool seriesS, bool intro, string resolution, string streamBudget, IDictionary<string, string> extraEnv)
        {
            string motor = EngineDir(inst);
            string title = Path.Combine(gameDir, GameExe);
            if (!File.Exists(title)) throw new Exception("no está el juego en " + title);
            string shaders = Path.Combine(motor, "shader-replace");
            if (!Directory.Exists(shaders)) throw new Exception("falta la carpeta shader-replace de VODKA. En Ajustes, pulsa «Reparar».");
            var extras = new Dictionary<string, string>(extraEnv ?? new Dictionary<string, string>(), StringComparer.Ordinal);

            var env = new SortedDictionary<string, string>(StringComparer.Ordinal);
            env["LARP_LOG"] = "info";
            env["LARP_GAME_DIR"] = gameDir;
            env["LARP_CACHE_DIR"] = CacheDir(inst);
            env["LARP_SHADER_REPLACE"] = shaders;
            env["LARP_DATA_DIR"] = DataDir(inst);
            env["LARP_DLSS_PATH"] = Path.Combine(motor, "dlss");
            env["LARP_FSR_PATH"] = Path.Combine(motor, "fsr");
            env["LARP_XESS_PATH"] = Path.Combine(motor, "xess");
            string streamline = Path.Combine(motor, "streamline");
            bool haveStreamline = File.Exists(Path.Combine(streamline, "sl.interposer.dll"));
            if (haveStreamline) env["LARP_STREAMLINE_DIR"] = streamline;
            env["LARP_MNK_BINDINGS"] = BindingsFile(inst);
            if (Catalog.Resolutions.Contains(resolution ?? "")) env["LARP_RESOLUTION"] = resolution;

            // Generación de fotogramas: la de XeSS va por variable; si no, el desbloqueo de la de DLSS (MFG-Unlocker),
            // que el launcher de VODKA pone por defecto. «off» en las opciones avanzadas lo quita.
            var gs = ReadGameSettings(inst);
            string fgBy, fgMult, mfgPref;
            gs.TryGetValue("frame_generator", out fgBy);
            gs.TryGetValue("frame_generation", out fgMult);
            extras.TryGetValue("LARP_MFG_UNLOCKER", out mfgPref);
            extras.Remove("LARP_MFG_UNLOCKER");
            string mfg = Path.Combine(motor, "mfg", "MFGUnlocker.dll");
            if (fgBy == "xess" && (fgMult == "2x" || fgMult == "3x" || fgMult == "4x")) env["LARP_XESS_FG"] = fgMult.Substring(0, 1);
            else if (mfgPref != "off" && haveStreamline && File.Exists(mfg))
            {
                env["LARP_MFG_UNLOCKER"] = mfg;
                MarkMfgMenuSeen(Path.Combine(motor, "RTX40MFG-UI.ini"));
            }

            env["LARP_RT"] = "hardware";
            // Hilos de dibujado: sin la variable, VODKA (desde la 0.7.3) los ajusta al procesador: 6 con 12 hilos o menos,
            // 7 con 14 y 8 con 16 o más; antes era 8 sin más. Su launcher pone 8 siempre, que satura los procesadores de 6 núcleos.
            env["LARP_LAZY_PIPELINES"] = "0";
            env["LARP_PERF_OVERLAY"] = "0";
            env["LARP_ULTRAWIDE"] = "0";
            foreach (var kv in extras) env[kv.Key] = kv.Value;

            var psi = new ProcessStartInfo(EngineExe(inst));
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.WorkingDirectory = motor;
            foreach (string k in psi.EnvironmentVariables.Keys.Cast<string>().ToList())
                if (k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)) psi.EnvironmentVariables.Remove(k);
            psi.EnvironmentVariables["NO_COLOR"] = "1";
            foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;

            var args = new List<string> { "run", "\"" + title + "\"", "--execute", "--console", seriesS ? "series-s" : "series-x" };
            if (Regex.IsMatch(streamBudget ?? "", "^[1-9][0-9]{0,6}$")) args.AddRange(new[] { "--stream-budget", streamBudget });
            args.Add("--");
            if (!intro) args.Add("-skipToIIS");
            psi.Arguments = string.Join(" ", args);
            return psi;
        }

        // settings.ini del juego (los ajustes de F10), en minúsculas. Vacío si no hay.
        public static Dictionary<string, string> ReadGameSettings(string inst)
        {
            string p = Path.Combine(DataDir(inst), Saves.TitleId, "settings.ini");
            try { return File.Exists(p) ? ReadIni(p) : new Dictionary<string, string>(); }
            catch { return new Dictionary<string, string>(); }
        }

        // El MFG-Unlocker abre su menú sobre el juego la primera vez; VODKA ya lo configura, así que se marca como visto
        // ([Overlay] FirstLaunchMenuShown=1 en RTX40MFG-UI.ini, junto a vodka.exe). Se sigue abriendo con su tecla.
        static void MarkMfgMenuSeen(string ini)
        {
            try
            {
                var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
                string section = "";
                int overlayEnd = -1;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("[")) { section = t.ToLowerInvariant(); continue; }
                    if (section != "[overlay]") continue;
                    overlayEnd = i + 1;
                    int eq = t.IndexOf('=');
                    if (eq > 0 && t.Substring(0, eq).Trim().Equals("FirstLaunchMenuShown", StringComparison.OrdinalIgnoreCase))
                    {
                        if (t.Substring(eq + 1).Trim() == "1") return;
                        lines[i] = "FirstLaunchMenuShown=1";
                        File.WriteAllText(ini, string.Join("\r\n", lines) + "\r\n");
                        return;
                    }
                }
                if (overlayEnd < 0) overlayEnd = lines.FindIndex(x => x.Trim().Equals("[Overlay]", StringComparison.OrdinalIgnoreCase)) + 1;
                if (overlayEnd > 0) lines.Insert(overlayEnd, "FirstLaunchMenuShown=1");
                else
                {
                    if (lines.Count > 0 && lines[lines.Count - 1].Trim() != "") lines.Add("");
                    lines.Add("[Overlay]"); lines.Add("FirstLaunchMenuShown=1");
                }
                File.WriteAllText(ini, string.Join("\r\n", lines) + "\r\n");
            }
            catch (Exception e) { Log("No pude escribir " + ini + ": " + e.Message); }
        }

        // ---- NVIDIA: el perfil del driver para vodka.exe (vodka.exe nvprofile) ----
        // 1 = puesto, 0 = falta (ponerlo necesita administrador), -1 = no se sabe.
        public static int NvProfileState(string inst)
        {
            try
            {
                var psi = new ProcessStartInfo(EngineExe(inst), "nvprofile");
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                psi.WorkingDirectory = EngineDir(inst);
                psi.EnvironmentVariables["LARP_LOG"] = "info"; psi.EnvironmentVariables["NO_COLOR"] = "1";
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return -1; }
                    if (p.ExitCode == 0) return 1;
                    if (p.ExitCode == 2) return 0;
                    Log("nvprofile (código " + p.ExitCode + "): " + (o + err.Result).Trim());
                    return -1;
                }
            }
            catch (Exception e) { Log("nvprofile no se pudo comprobar: " + e.Message); return -1; }
        }

        // Pone el perfil con permiso de administrador. true = hecho, false = falló, null = cancelado en la ventana de Windows.
        public static bool? FixNvProfile(string inst)
        {
            int? code = RunElevated(EngineExe(inst), "nvprofile", EngineDir(inst));
            if (code == null) return null;
            return code == 0 || code == 3;
        }

        // ---- Visual C++: vodka.exe lo necesita y, a diferencia de LarpCity, no lo trae ----
        public static bool HasVcRuntime()
        {
            string sys = Environment.SystemDirectory;
            return new[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" }.All(f => File.Exists(Path.Combine(sys, f)));
        }
        public const string VcRuntimeUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe";

        // ---- Desde LarpCity ----
        public static string OldDir(string inst) { return Path.Combine(inst, "Larp"); }
        // Lo del usuario que estaba en Larp\ y pasa a Rampa\ (VODKA guarda las partidas y los ajustes igual que LarpCity).
        static readonly string[] UserDirs = { "data", "partidas", "estadisticas", "mods" };

        public static bool OldLarpRunning() { return Process.GetProcessesByName("larp").Length > 0; }

        public static bool NeedsMigration(string inst)
        {
            return inst != "" && UserDirs.Any(d => Directory.Exists(Path.Combine(OldDir(inst), d)));
        }

        // Mueve data, partidas, estadisticas y mods de Larp\ a Rampa\. Dentro del mismo disco mover es renombrar:
        // no se copia nada ni puede quedar a medias. Nunca mezcla ni pisa: si ya hay algo en el destino, lo deja y avisa.
        // Devuelve los problemas (vacío si todo bien).
        public static List<string> MigrateFromLarp(string inst)
        {
            var problems = new List<string>();
            if (!NeedsMigration(inst)) return problems;
            if (OldLarpRunning()) { problems.Add("LarpCity está abierto. Ciérralo y vuelve a abrir Rampa."); return problems; }
            string old = OldDir(inst), home = HomeDir(inst);
            Directory.CreateDirectory(home);
            foreach (string d in UserDirs)
            {
                string src = Path.Combine(old, d), dst = Path.Combine(home, d);
                if (!Directory.Exists(src)) continue;
                try
                {
                    if (Directory.Exists(dst))
                    {
                        if (Directory.EnumerateFileSystemEntries(dst).Any())
                        {
                            problems.Add("Hay «" + d + "» en las dos carpetas (" + src + " y " + dst + "). No las mezclo: dejo la vieja donde está.");
                            continue;
                        }
                        Directory.Delete(dst);
                    }
                    Directory.Move(src, dst);
                    Log("Desde LarpCity: " + src + " -> " + dst);
                }
                catch (Exception e) { problems.Add("No he podido mover " + src + ": " + e.Message); }
            }
            return problems;
        }

        // Lo que LarpCity dejó y ya no sirve: el programa, su caché de gráficos (VODKA prepara la suya), registros,
        // scripts y la carpeta de descargas. Si en Larp\ quedara algo del usuario (porque no se pudo mover), solo
        // se ofrecen las carpetas que seguro no lo son.
        public static List<string> Leftovers(string inst)
        {
            var l = new List<string>();
            if (inst == "") return l;
            string old = OldDir(inst);
            if (Directory.Exists(old))
            {
                if (UserDirs.Any(d => Directory.Exists(Path.Combine(old, d))))
                    l.AddRange(new[] { "bin", "cache", "logs" }.Select(d => Path.Combine(old, d)).Where(Directory.Exists));
                else l.Add(old);
            }
            string dl = Path.Combine(inst, "Larp-descarga");
            if (Directory.Exists(dl)) l.Add(dl);
            return l;
        }

        public static long TreeBytes(IEnumerable<string> dirs)
        {
            long n = 0;
            foreach (string d in dirs)
            {
                try { foreach (var f in new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories)) { try { n += f.Length; } catch { } } }
                catch { }
            }
            return n;
        }

        public static void DeleteLeftovers(string inst, Action<string, int> progress)
        {
            if (OldLarpRunning()) throw new Exception("LarpCity está abierto. Ciérralo primero.");
            var dirs = Leftovers(inst);
            string old = OldDir(inst);
            foreach (string d in dirs)
            {
                // Comprobación final: nunca se borra una carpeta con partidas dentro.
                if (Directory.Exists(Path.Combine(d, "data", Saves.TitleId)) || Directory.Exists(Path.Combine(d, "partidas")))
                    throw new Exception("En " + d + " hay partidas: no lo borro.");
                progress("Borrando " + d + "...", -1);
                DeleteTree(d);
                Log("Restos de LarpCity: borrado " + d);
            }
            // La preferencia de gráfica de alto rendimiento que se puso para larp.exe.
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences", true))
                    if (k != null)
                        foreach (string v in k.GetValueNames().Where(v => v.EndsWith(@"\bin\larp.exe", StringComparison.OrdinalIgnoreCase) && IsInside(v, old)))
                            k.DeleteValue(v, false);
            }
            catch (Exception e) { Log("No pude quitar la preferencia de gráfica de larp.exe: " + e.Message); }
        }

        // Borra una carpeta entera, también archivos de solo lectura.
        public static void DeleteTree(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.Delete(f); }
                catch (UnauthorizedAccessException) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
            }
            foreach (string d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                Directory.Delete(d, false);
            Directory.Delete(dir, false);
        }
    }
}
