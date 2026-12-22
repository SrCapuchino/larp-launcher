// Mods: un catálogo (mods/catalog.json en el repo del launcher, con una copia dentro del exe), la descarga de cada
// mod a Rampa\mods\<id>\ comprobando su SHA-256, y su puesta en su sitio (p. ej. winmm.dll junto a vodka.exe) al activarlo.
//
// Las rutas del catálogo empiezan por «bin/» (así eran con LarpCity, y así siguen para que las versiones anteriores del
// launcher entiendan el mismo catálogo): «bin/» es la carpeta de vodka.exe, Rampa\motor. vodka.exe carga winmm.dll
// de su carpeta igual que larp.exe, así que un mod que se hace pasar por winmm.dll entra en el juego igual.
//
// Rampa\mods\ no lo toca ninguna actualización de VODKA. Dentro:
//   catalog.json   la última lista descargada
//   estado.ini     <id> = on | off | retirando, <id>.version = la versión descargada
//   puestos.txt    los archivos que el launcher ha puesto fuera de mods\ (ruta|sha256): solo esos se quitan
//   <id>\          los archivos descargados del mod

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LarpLauncher
{
    class ModChoice { public string Value { get; set; } public string Label { get; set; } }

    class ModSetting
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public string Help { get; set; }
        public string Default { get; set; }
        public List<ModChoice> Choices { get; set; }
    }

    // Un ajuste que el launcher deja siempre así, como apagar la actualización propia de un mod (los archivos los pone
    // el launcher, y solo la versión revisada).
    class ModFixed { public string Key { get; set; } public string Value { get; set; } }

    class ModFileDef
    {
        public string Url { get; set; }
        public string To { get; set; }          // relativa a la carpeta Rampa, con /; «bin/» es la de vodka.exe
        public string Sha256 { get; set; }
        public long Size { get; set; }
        public string Name { get { return To.Replace('\\', '/').Split('/').Last(); } }
        public string Entry { get; set; }       // si está, Url es un .zip y este es el archivo que se saca de él
        public string ZipSha256 { get; set; }
        public long ZipSize { get; set; }
        public bool Keep { get; set; }          // ajustes que el mod o el jugador cambian: se ponen solo si no están
        // Nombre de la copia en Rampa\mods\<id>: los de un zip conservan sus carpetas (puede haber nombres repetidos).
        public string Local { get { return Entry == null ? Name : To.Replace('/', '\\'); } }
    }

    class ModDef
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Author { get; set; }
        public string Version { get; set; }
        public string Summary { get; set; }
        public string Description { get; set; }
        public string Page { get; set; }
        public string License { get; set; }
        public string Credits { get; set; }
        public string Warning { get; set; }
        public string AfterEnable { get; set; }
        public string RemoveSteps { get; set; }
        public string ConfigFile { get; set; }  // como To
        public string LogFile { get; set; }
        public string LogOk { get; set; }       // texto del registro del mod que dice que se cargó bien
        public bool BackupSaves { get; set; }    // copia de todas las partidas antes de activarlo
        public bool SettingsAtStart { get; set; } // el mod lee sus ajustes solo al arrancar el juego
        public string OffKey { get; set; }      // clave del ini que lo apaga sin quitarlo
        public string OffValue { get; set; }
        public string OnValue { get; set; }
        public string MinLauncher { get; set; }
        public List<ModFileDef> Files { get; set; }
        public List<ModSetting> Settings { get; set; }
        public List<ModFixed> Fixed { get; set; }

        public bool TooNew { get { System.Version v; return MinLauncher != null && System.Version.TryParse(MinLauncher, out v) && v > Core.OwnVersion; } }
    }

    class ModCatalog
    {
        public int Version { get; set; }
        public List<ModDef> Mods { get; set; }
    }

    enum ModState { Missing, Off, On, Removing }

    static class Mods
    {
        public static readonly string RemoteUrl = "https://raw.githubusercontent.com/" + Core.SelfRepo + "/main/mods/catalog.json";

        public static string Dir(string inst) { return Path.Combine(Core.HomeDir(inst), "mods"); }
        static string ModDir(string inst, ModDef m) { return Path.Combine(Dir(inst), m.Id); }
        static string Abs(string inst, string rel)
        {
            string r = rel.Replace('\\', '/');
            if (r.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)) return Path.Combine(Core.EngineDir(inst), r.Substring(4).Replace('/', '\\'));
            return Path.Combine(Core.HomeDir(inst), r.Replace('/', '\\'));
        }

        // Cómo se le enseña una ruta del catálogo al jugador.
        static string Shown(string rel) { string r = rel.Replace('\\', '/'); return (r.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) ? "motor/" + r.Substring(4) : r).Replace('/', '\\'); }

        // ---------- catálogo ----------
        static ModCatalog Parse(string json)
        {
            var c = new JavaScriptSerializer().Deserialize<ModCatalog>(json);
            if (c == null || c.Mods == null) throw new Exception("catálogo de mods vacío");
            foreach (var m in c.Mods)
            {
                if (string.IsNullOrEmpty(m.Id) || !Regex.IsMatch(m.Id, "^[a-z0-9-]+$")) throw new Exception("id de mod no válido: " + m.Id);
                if (m.Files == null || m.Files.Count == 0) throw new Exception(m.Id + ": sin archivos");
                foreach (var f in m.Files)
                {
                    if (string.IsNullOrEmpty(f.Sha256) || !Regex.IsMatch(f.Sha256, "^[0-9a-f]{64}$")) throw new Exception(m.Id + ": falta el SHA-256 de " + f.To);
                    if (f.Entry != null && (string.IsNullOrEmpty(f.ZipSha256) || !Regex.IsMatch(f.ZipSha256, "^[0-9a-f]{64}$"))) throw new Exception(m.Id + ": falta el SHA-256 del zip de " + f.To);
                    if (!f.Url.StartsWith("https://")) throw new Exception(m.Id + ": solo descargas https");
                    string to = f.To.Replace('\\', '/');
                    if (to.Contains("..") || to.StartsWith("/") || to.Contains(":") || to.StartsWith("mods/") || to.StartsWith("data/") || to.StartsWith("partidas/"))
                        throw new Exception(m.Id + ": destino no permitido: " + f.To);
                }
                if (m.Settings == null) m.Settings = new List<ModSetting>();
                if (m.Fixed == null) m.Fixed = new List<ModFixed>();
                if (m.Fixed.Count > 0 && m.ConfigFile == null) throw new Exception(m.Id + ": ajustes fijos sin archivo de ajustes");
            }
            return c;
        }

        static ModCatalog embedded;
        static ModCatalog Embedded()
        {
            if (embedded != null) return embedded;
            using (var s = typeof(Mods).Assembly.GetManifestResourceStream("LarpLauncher.mods.json"))
            using (var r = new StreamReader(s, Encoding.UTF8))
                embedded = Parse(r.ReadToEnd());
            return embedded;
        }

        // La lista más nueva entre la que trae el exe y la última descargada.
        public static ModCatalog Catalog(string inst)
        {
            var c = Embedded();
            try
            {
                string p = Path.Combine(Dir(inst), "catalog.json");
                if (File.Exists(p))
                {
                    var d = Parse(File.ReadAllText(p, Encoding.UTF8));
                    if (d.Version > c.Version) c = d;
                }
            }
            catch (Exception e) { Core.Log("Mods: la lista guardada no vale (" + e.Message + "), uso la del launcher."); }
            return c;
        }

        // Descarga la lista del repo del launcher. true si ha cambiado.
        public static bool Refresh(string inst)
        {
            string json = Core.GetString(RemoteUrl);
            var d = Parse(json);
            string p = Path.Combine(Dir(inst), "catalog.json");
            Directory.CreateDirectory(Dir(inst));
            string old = File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : "";
            if (old == json) return false;
            int before = Catalog(inst).Version;
            File.WriteAllText(p, json, new UTF8Encoding(false));
            return d.Version > before;
        }

        // ---------- estado ----------
        static Dictionary<string, string> ReadState(string inst)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string p = Path.Combine(Dir(inst), "estado.ini");
            if (!File.Exists(p)) return d;
            foreach (string l in File.ReadAllLines(p))
            {
                string t = l.Trim();
                if (t == "" || t.StartsWith(";")) continue;
                int eq = t.IndexOf('=');
                if (eq > 0) d[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
            }
            return d;
        }

        static void WriteState(string inst, Dictionary<string, string> d)
        {
            Directory.CreateDirectory(Dir(inst));
            var sb = new StringBuilder("; Mods del launcher: on, off o retirando (apagado dentro del juego, a la espera de quitarlo).\r\n");
            foreach (var kv in d.OrderBy(k => k.Key)) sb.Append(kv.Key + " = " + kv.Value + "\r\n");
            File.WriteAllText(Path.Combine(Dir(inst), "estado.ini"), sb.ToString(), new UTF8Encoding(false));
        }

        public static ModState StateOf(string inst, ModDef m)
        {
            string v;
            var st = ReadState(inst);
            if (!Downloaded(inst, m)) return st.TryGetValue(m.Id, out v) && v == "retirando" ? ModState.Removing : ModState.Missing;
            if (!st.TryGetValue(m.Id, out v)) return ModState.Off;
            return v == "on" ? ModState.On : v == "retirando" ? ModState.Removing : ModState.Off;
        }

        static void SetState(string inst, ModDef m, string s)
        {
            var st = ReadState(inst);
            st[m.Id] = s;
            WriteState(inst, st);
        }

        public static string InstalledVersion(string inst, ModDef m)
        {
            string v;
            return ReadState(inst).TryGetValue(m.Id + ".version", out v) ? v : "";
        }

        public static bool Downloaded(string inst, ModDef m)
        {
            return m.Files.All(f => File.Exists(Path.Combine(ModDir(inst, m), f.Local)));
        }

        // La versión descargada no es la del catálogo.
        public static bool UpdateAvailable(string inst, ModDef m)
        {
            return Downloaded(inst, m) && InstalledVersion(inst, m) != m.Version;
        }

        public static List<ModDef> Active(string inst)
        {
            if (inst == "" || !Core.IsInstalled(inst)) return new List<ModDef>();
            return Catalog(inst).Mods.Where(m => StateOf(inst, m) == ModState.On).ToList();
        }

        // ---------- descarga ----------
        public static void Download(string inst, ModDef m, Action<string, int> progress)
        {
            if (m.TooNew) throw new Exception(m.Name + " necesita una versión más nueva del launcher.");
            string dir = ModDir(inst, m);
            string tmp = dir + ".descarga";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            try
            {
                foreach (var f in m.Files.Where(x => x.Entry == null))
                {
                    string dest = Path.Combine(tmp, f.Local);
                    Fetch(m, f.Url, dest, f.Size, progress);
                    Verify(m, f.Name, dest, f.Sha256);
                }
                // Los que vienen en un zip: se baja una vez, se comprueba y se saca de él solo lo del catálogo.
                int n = 0;
                foreach (var g in m.Files.Where(x => x.Entry != null).GroupBy(x => x.Url))
                {
                    string zip = Path.Combine(tmp, "_paquete" + (n++) + ".zip");
                    var first = g.First();
                    Fetch(m, g.Key, zip, first.ZipSize, progress);
                    Verify(m, Path.GetFileName(new Uri(g.Key).LocalPath), zip, first.ZipSha256);
                    progress("Descomprimiendo " + m.Name + "...", -1);
                    using (var z = ZipFile.OpenRead(zip))
                        foreach (var f in g)
                        {
                            var e = z.GetEntry(f.Entry);
                            if (e == null) throw new Exception("El paquete de " + m.Name + " no trae " + f.Entry + ". No se instala.");
                            string dest = Path.Combine(tmp, f.Local);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            e.ExtractToFile(dest, true);
                            Verify(m, f.Name, dest, f.Sha256);
                        }
                    File.Delete(zip);
                }
            }
            catch
            {
                try { Directory.Delete(tmp, true); } catch { }
                throw;
            }
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.Move(tmp, dir);
            var st = ReadState(inst);
            st[m.Id + ".version"] = m.Version;
            if (!st.ContainsKey(m.Id)) st[m.Id] = "off";
            WriteState(inst, st);
            Core.Log("Mod descargado: " + m.Name + " " + m.Version);
        }

        static void Fetch(ModDef m, string url, string dest, long size, Action<string, int> progress)
        {
            Core.Download(url, dest, size, (done, total) =>
                progress("Descargando " + m.Name + ": " + (done / 1024) + " de " + (total / 1024) + " KB", total > 0 ? (int)(done * 100 / total) : -1));
        }

        static void Verify(ModDef m, string name, string file, string sha)
        {
            if (Core.Sha256Of(file) != sha)
                throw new Exception("El archivo descargado de " + m.Name + " (" + name + ") no es el que se revisó: su SHA-256 no coincide. No se instala.");
        }

        // ---------- archivos puestos ----------
        static Dictionary<string, string> ReadPlaced(string inst)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string p = Path.Combine(Dir(inst), "puestos.txt");
            if (File.Exists(p))
                foreach (string l in File.ReadAllLines(p))
                {
                    var parts = l.Split('|');
                    if (parts.Length == 2) d[parts[0]] = parts[1];
                }
            return d;
        }

        static void WritePlaced(string inst, Dictionary<string, string> d)
        {
            Directory.CreateDirectory(Dir(inst));
            File.WriteAllLines(Path.Combine(Dir(inst), "puestos.txt"), d.Select(kv => kv.Key + "|" + kv.Value));
        }

        // Pone los archivos de los mods activos (o retirándose) y quita los de los demás. Solo quita lo que puso el
        // launcher y no ha cambiado; un archivo ajeno en el mismo sitio no se toca. Devuelve avisos para el jugador.
        public static List<string> Apply(string inst)
        {
            var warn = new List<string>();
            if (!Core.IsInstalled(inst)) return warn;
            var cat = Catalog(inst);
            var placed = ReadPlaced(inst);
            var want = new Dictionary<string, Tuple<ModDef, ModFileDef>>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in cat.Mods)
            {
                var s = StateOf(inst, m);
                if ((s != ModState.On && s != ModState.Removing) || !Downloaded(inst, m)) continue;
                foreach (var f in m.Files)
                {
                    string key = f.To.Replace('\\', '/');
                    if (want.ContainsKey(key)) { warn.Add(m.Name + " y " + want[key].Item1.Name + " usan el mismo archivo (" + key + "): solo va " + want[key].Item1.Name + "."); continue; }
                    want[key] = Tuple.Create(m, f);
                }
            }

            var keep = new HashSet<string>(cat.Mods.SelectMany(m => m.Files).Where(f => f.Keep).Select(f => f.To.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);

            // Quitar lo que ya no toca.
            foreach (var kv in placed.ToList())
            {
                if (want.ContainsKey(kv.Key)) continue;
                string abs = Abs(inst, kv.Key);
                try
                {
                    if (File.Exists(abs) && Core.Sha256Of(abs) == kv.Value) { File.Delete(abs); Core.Log("Mods: quitado " + Shown(kv.Key)); DropEmptyDirs(inst, abs); }
                    else if (File.Exists(abs) && !keep.Contains(kv.Key)) warn.Add(Shown(kv.Key) + " ha cambiado desde que lo puso el launcher: lo dejo como está.");
                    placed.Remove(kv.Key);
                }
                catch (Exception e) { warn.Add("No he podido quitar " + Shown(kv.Key) + ": " + e.Message); }
            }

            // Poner lo que toca.
            foreach (var kv in want)
            {
                var m = kv.Value.Item1; var f = kv.Value.Item2;
                string src = Path.Combine(ModDir(inst, m), f.Local), abs = Abs(inst, kv.Key);
                try
                {
                    string srcSha = Core.Sha256Of(src);
                    if (srcSha != f.Sha256 && !(UpdateAvailable(inst, m))) { warn.Add(m.Name + ": su copia en Rampa\\mods ha cambiado; vuelve a activarlo para descargarlo de nuevo."); continue; }
                    if (f.Keep && File.Exists(abs)) continue;
                    if (File.Exists(abs))
                    {
                        string now = Core.Sha256Of(abs);
                        string mine;
                        bool ours = (placed.TryGetValue(kv.Key, out mine) && mine == now) || now == srcSha;
                        if (!ours) { warn.Add("Ya hay un " + Shown(kv.Key) + " que no ha puesto el launcher (otro mod). No lo toco, así que " + m.Name + " no se carga. Quita ese archivo para usarlo."); continue; }
                        if (now == srcSha) { placed[kv.Key] = now; continue; }
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(abs));
                    File.Copy(src, abs, true);
                    placed[kv.Key] = srcSha;
                    Core.Log("Mods: puesto " + Shown(kv.Key) + " (" + m.Name + ")");
                }
                catch (Exception e) { warn.Add("No he podido poner " + m.Name + " (" + Shown(kv.Key) + "): " + e.Message + (e is UnauthorizedAccessException || e is IOException ? " Puede que el antivirus lo esté bloqueando." : "")); }
            }
            WritePlaced(inst, placed);

            // Los ajustes fijos de los que van a cargarse.
            foreach (var m in cat.Mods.Where(x => x.Fixed.Count > 0 && (StateOf(inst, x) == ModState.On || StateOf(inst, x) == ModState.Removing)))
                try { PinFixed(inst, m); }
                catch (Exception e) { warn.Add("No he podido escribir los ajustes de " + m.Name + " (" + Shown(m.ConfigFile) + "): " + e.Message); }
            return warn;
        }

        // Tras quitar un archivo, borra las carpetas que se quedan vacías (como motor\mods\achievements), sin pasar de la del motor.
        static void DropEmptyDirs(string inst, string file)
        {
            string top = Path.GetFullPath(Core.EngineDir(inst)).TrimEnd('\\');
            string d = Path.GetDirectoryName(Path.GetFullPath(file));
            string keep = Path.Combine(top, "mods");   // la de VODKA se queda aunque esté vacía
            while (d != null && d.StartsWith(top + "\\", StringComparison.OrdinalIgnoreCase) && !d.Equals(keep, StringComparison.OrdinalIgnoreCase)
                   && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
            {
                Directory.Delete(d);
                d = Path.GetDirectoryName(d);
            }
        }

        // ---------- activar y quitar ----------
        // Devuelve el nombre del mod activo que choca con este, o null.
        public static ModDef Clash(string inst, ModDef m)
        {
            var mine = new HashSet<string>(m.Files.Select(f => f.To.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
            return Catalog(inst).Mods.FirstOrDefault(o => o.Id != m.Id && (StateOf(inst, o) == ModState.On || StateOf(inst, o) == ModState.Removing)
                && o.Files.Any(f => mine.Contains(f.To.Replace('\\', '/'))));
        }

        static void PinFixed(string inst, ModDef m)
        {
            foreach (var fx in m.Fixed)
                if (ReadSetting(inst, m, fx.Key) != fx.Value.ToLowerInvariant())
                {
                    SetSetting(inst, m, fx.Key, fx.Value);
                    Core.Log("Mods: " + m.Name + ": " + fx.Key + " = " + fx.Value + " (fijo)");
                }
        }

        public static void Enable(string inst, ModDef m)
        {
            if (m.BackupSaves) Saves.Snapshot(inst, m.Id);
            SetState(inst, m, "on");
            if (m.OffKey != null && ConfigExists(inst, m)) SetSetting(inst, m, m.OffKey, m.OnValue ?? "on");
            Core.Log("Mod activado: " + m.Name);
        }

        // Paso 1 de quitarlo bien: el mod sigue cargándose pero apagado, para que el juego deje la partida como estaba.
        public static void StartRemoving(string inst, ModDef m)
        {
            SetState(inst, m, "retirando");
            SetSetting(inst, m, m.OffKey, m.OffValue);
            Core.Log("Mod apagado para quitarlo: " + m.Name);
        }

        // Quitarlo del todo: deja de ponerse y se borra su ajuste.
        public static void Remove(string inst, ModDef m)
        {
            SetState(inst, m, "off");
            if (m.ConfigFile != null)
            {
                string ini = Abs(inst, m.ConfigFile);
                try { if (File.Exists(ini)) File.Delete(ini); } catch (Exception e) { Core.Log("Mods: no pude borrar " + ini + ": " + e.Message); }
            }
            Core.Log("Mod quitado: " + m.Name);
        }

        // Si se ha usado alguna vez (el mod crea su ini o su registro al cargarse).
        public static bool EverLoaded(string inst, ModDef m)
        {
            return (m.ConfigFile != null && File.Exists(Abs(inst, m.ConfigFile))) || (m.LogFile != null && File.Exists(Abs(inst, m.LogFile)));
        }

        // ---------- ajustes del mod (su .ini, línea a línea) ----------
        static bool ConfigExists(string inst, ModDef m) { return m.ConfigFile != null && File.Exists(Abs(inst, m.ConfigFile)); }

        public static string GetSetting(string inst, ModDef m, ModSetting s) { return ReadSetting(inst, m, s.Key) ?? s.Default; }

        // Comentarios con ; (ini) o # (toml); la última línea con la clave es la que vale. null si no está.
        static string Bare(string line) { return line.Split(';', '#')[0].Trim(); }

        static string ReadSetting(string inst, ModDef m, string key)
        {
            if (m.ConfigFile == null) return null;
            string p = Abs(inst, m.ConfigFile);
            if (!File.Exists(p)) return null;
            string found = null;
            try
            {
                foreach (string l in File.ReadAllLines(p))
                {
                    string t = Bare(l);
                    int eq = t.IndexOf('=');
                    if (eq > 0 && t.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) found = t.Substring(eq + 1).Trim().Trim('"', '\'').ToLowerInvariant();
                }
            }
            catch { }
            return found;
        }

        // Cambia una línea (o la añade). Casi todos los mods releen el archivo cada segundo; los de SettingsAtStart, al arrancar el juego.
        public static void SetSetting(string inst, ModDef m, string key, string value)
        {
            if (m.ConfigFile == null || key == null) return;
            string p = Abs(inst, m.ConfigFile);
            var lines = File.Exists(p) ? File.ReadAllLines(p).ToList() : new List<string>();
            bool done = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string t = Bare(lines[i]);
                int eq = t.IndexOf('=');
                if (eq > 0 && t.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { lines[i] = key + " = " + value; done = true; }
            }
            if (!done) lines.Add(key + " = " + value);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            string tmp = p + ".launcher";
            File.WriteAllText(tmp, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
            if (File.Exists(p)) File.Replace(tmp, p, null); else File.Move(tmp, p);
        }

        // ---------- registro del mod ----------
        // null: no hay registro; true: se cargó bien la última vez; false: se cargó pero no del todo.
        public static bool? LoadedOk(string inst, ModDef m, out string lastLines)
        {
            lastLines = "";
            if (m.LogFile == null) return null;
            string p = Abs(inst, m.LogFile);
            if (!File.Exists(p)) return null;
            try
            {
                string text;
                using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs)) text = r.ReadToEnd();
                var lines = text.Replace("\r\n", "\n").Split('\n').Where(x => x.Trim() != "").ToList();
                lastLines = string.Join("\n", lines.Skip(Math.Max(0, lines.Count - 12)));
                return m.LogOk == null || text.Contains(m.LogOk);
            }
            catch { return null; }
        }

        public static string LogPath(string inst, ModDef m) { return m.LogFile == null ? null : Abs(inst, m.LogFile); }
    }
}
