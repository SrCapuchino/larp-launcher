// Estadísticas y vitrina de trofeos. Todo sale de lo que el launcher puede ver con el juego cerrado:
//   - sesiones: las apunta el launcher al cerrar el juego; las de antes se sacan una vez de LarpLauncher.log
//     ("Arrancando como Xbox Series S" ... "El juego se ha cerrado (código N).");
//   - misiones: el título de la cabecera de cada guardado (lo único sin cifrar del guardado);
//   - fotos: Rampa\data\7952987A\storage\GA411_<uid> son las fotos del móvil del juego: JPEG dentro
//     (etiqueta "JPEG", u32 en +8 = tamaño, datos en +12) y un JSON al final con "creat" (hora Unix real).
// El progreso del juego (especies, coleccionables, %) va cifrado en el guardado y no se lee. Los logros del juego sí,
// si está el mod «Logros»: los apunta en Rampa\data\achievements\progress.txt («id porcentaje hora_unix», 0 = sin
// conseguir) y sus nombres vienen de su pack (list.tsv con el orden, names.es.tsv / names.en.tsv).
//
// Se guarda en Rampa\estadisticas (las actualizaciones de VODKA no lo tocan):
//   sesiones.tsv  inicio, fin, código, cerrado por el usuario, id y nombre de partida, fps medio, fps bajo,
//                 objetivo, segundos jugando, gráficos preparados, origen ("launcher" o "registro")
//   misiones.tsv  primera vez vista, id de partida, título, venía importada (1/0)
//   trofeos.tsv   id, fecha en que se consiguió
//   fotos\        copia de cada foto, "aaaa-mm-dd hh-mm-ss <uid>.jpg"
//   importado.txt el registro antiguo ya se importó

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpLauncher
{
    class PlayRecord
    {
        public DateTime Start, End;
        public int Exit;
        public bool Killed, Compiled;
        public string SetId = "", SetName = "", Source = "launcher";
        public double AvgFps, LowFps, Target;
        public int PlaySec;
        public TimeSpan Length { get { return End > Start ? End - Start : TimeSpan.Zero; } }
        // 1 = no arrancó; -1 = cerrado a la fuerza (los registros antiguos no distinguen quién lo cerró).
        public bool Crash { get { return !Killed && Exit != 0 && Exit != 1 && Exit != -1; } }
    }

    class MissionSeen
    {
        public DateTime When;
        public string SetId = "", Title = "";
        public bool Imported;
    }

    class PhotoFile
    {
        public string Path = "";
        public DateTime Taken;
    }

    class Trophy
    {
        public string Id = "", Group = "", Name = "", Desc = "", Unit = "";
        public double Have, Need;
        public DateTime Got = DateTime.MinValue;
        public DateTime At = DateTime.MinValue;     // cuándo se cumplió según los datos (si se sabe)
        public bool Done { get { return Got != DateTime.MinValue; } }
        public double Ratio { get { return Need <= 0 ? 1 : Math.Max(0, Math.Min(1, Have / Need)); } }
    }

    class StatsData
    {
        public List<PlayRecord> Plays = new List<PlayRecord>();
        public List<MissionSeen> Missions = new List<MissionSeen>();
        public List<PhotoFile> Photos = new List<PhotoFile>();
        public List<Trophy> Trophies = new List<Trophy>();
        public List<Trophy> NewlyUnlocked = new List<Trophy>();
        public List<Trophy> GameAchievements = new List<Trophy>();   // los del juego, del mod «Logros»
        public int SaveSets;

        public TimeSpan Total { get { return TimeSpan.FromTicks(Plays.Sum(p => p.Length.Ticks)); } }
        public int Crashes { get { return Plays.Count(p => p.Crash); } }
        public List<MissionSeen> Own { get { return Missions.Where(m => !m.Imported).ToList(); } }
        public int OwnMissionCount { get { return Own.Select(m => m.SetId + "\t" + m.Title.ToLowerInvariant()).Distinct().Count(); } }
        public TimeSpan TimeIn(string setId) { return TimeSpan.FromTicks(Plays.Where(p => p.SetId == setId).Sum(p => p.Length.Ticks)); }
    }

    static class Stats
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly DateTime LauncherStarted = System.Diagnostics.Process.GetCurrentProcess().StartTime;

        public static string Dir(string inst) { return Path.Combine(Core.HomeDir(inst), "estadisticas"); }
        public static string PhotoDir(string inst) { return Path.Combine(Dir(inst), "fotos"); }
        static string F(string inst, string name) { return Path.Combine(Dir(inst), name); }

        // ---------- lectura y escritura ----------
        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
        static string T(DateTime d) { return d.ToString("yyyy-MM-ddTHH:mm:ss", Inv); }
        static DateTime PT(string s) { DateTime d; return DateTime.TryParseExact(s, "yyyy-MM-ddTHH:mm:ss", Inv, DateTimeStyles.None, out d) ? d : DateTime.MinValue; }
        static double PD(string s) { double d; return double.TryParse(s, NumberStyles.Float, Inv, out d) ? d : 0; }
        static int PI(string s) { int i; return int.TryParse(s, NumberStyles.Integer, Inv, out i) ? i : 0; }

        static IEnumerable<string[]> Rows(string path)
        {
            if (!File.Exists(path)) yield break;
            foreach (string l in File.ReadAllLines(path, Encoding.UTF8))
                if (l.Trim() != "" && !l.StartsWith("#")) yield return l.Split('\t');
        }

        static void WriteAll(string path, string header, IEnumerable<string> lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, "# " + header + "\r\n" + string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        static string Line(PlayRecord p)
        {
            return string.Join("\t", T(p.Start), T(p.End), p.Exit.ToString(Inv), p.Killed ? "1" : "0", Clean(p.SetId), Clean(p.SetName),
                p.AvgFps.ToString("0.#", Inv), p.LowFps.ToString("0.#", Inv), p.Target.ToString("0", Inv), p.PlaySec.ToString(Inv), p.Compiled ? "1" : "0", p.Source);
        }

        const string PlaysHeader = "inicio\tfin\tcodigo\tcerrado_por_ti\tpartida\tnombre\tfps_medio\tfps_bajo\tobjetivo\tsegundos_jugando\tgraficos_listos\torigen";

        static List<PlayRecord> LoadPlays(string inst)
        {
            var l = new List<PlayRecord>();
            foreach (var c in Rows(F(inst, "sesiones.tsv")))
            {
                if (c.Length < 3) continue;
                var p = new PlayRecord { Start = PT(c[0]), End = PT(c[1]), Exit = PI(c[2]) };
                if (p.Start == DateTime.MinValue) continue;
                if (c.Length > 3) p.Killed = c[3] == "1";
                if (c.Length > 5) { p.SetId = c[4]; p.SetName = c[5]; }
                if (c.Length > 8) { p.AvgFps = PD(c[6]); p.LowFps = PD(c[7]); p.Target = PD(c[8]); }
                if (c.Length > 10) { p.PlaySec = PI(c[9]); p.Compiled = c[10] == "1"; }
                if (c.Length > 11) p.Source = c[11];
                l.Add(p);
            }
            return l.OrderBy(p => p.Start).ToList();
        }

        // Apunta una sesión recién terminada.
        public static void Record(string inst, string launcherLog, PlayRecord p)
        {
            Directory.CreateDirectory(Dir(inst));
            ImportLogOnce(inst, launcherLog);
            string path = F(inst, "sesiones.tsv");
            if (!File.Exists(path)) File.WriteAllText(path, "# " + PlaysHeader + "\r\n", new UTF8Encoding(false));
            File.AppendAllText(path, Line(p) + "\r\n", new UTF8Encoding(false));
        }

        // ---------- historial anterior (una sola vez) ----------
        static readonly Regex RxLog = new Regex(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  (.*)$");

        // Saca las sesiones que ya estaban en LarpLauncher.log antes de que existieran las estadísticas.
        // Solo las que empezaron antes de abrir este launcher: las siguientes se apuntan en Record.
        static void ImportLogOnce(string inst, string launcherLog)
        {
            string mark = F(inst, "importado.txt");
            if (File.Exists(mark)) return;
            var found = ParseLauncherLog(launcherLog, Saves.List(inst)).Where(p => p.Start < LauncherStarted).ToList();
            var have = LoadPlays(inst);
            var all = have.Concat(found.Where(f => !have.Any(h => Math.Abs((h.Start - f.Start).TotalSeconds) < 5))).OrderBy(p => p.Start);
            WriteAll(F(inst, "sesiones.tsv"), PlaysHeader, all.Select(Line));
            File.WriteAllText(mark, "Sesiones importadas de LarpLauncher.log el " + T(DateTime.Now) + ": " + found.Count + "\r\n", new UTF8Encoding(false));
            Core.Log("Estadísticas: " + found.Count + " sesiones anteriores sacadas del registro del launcher.");
        }

        public static List<PlayRecord> ParseLauncherLog(string path, List<SaveSet> sets)
        {
            var l = new List<PlayRecord>();
            if (path == null || !File.Exists(path)) return l;
            string[] lines;
            try { lines = Analysis.ReadShared(path).Split('\n'); } catch { return l; }
            string curName = "";
            PlayRecord open = null;
            foreach (string raw in lines)
            {
                var m = RxLog.Match(raw.TrimEnd('\r'));
                if (!m.Success) continue;
                DateTime t;
                if (!DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", Inv, DateTimeStyles.None, out t)) continue;
                string s = m.Groups[2].Value;
                Match k;
                if ((k = Regex.Match(s, @"^Partidas: puesta «(.+?)»")).Success) curName = k.Groups[1].Value;
                else if ((k = Regex.Match(s, @"^Partida elegida: «?(.+?)»?\.?$")).Success) curName = k.Groups[1].Value;
                else if (s.StartsWith("Arrancando como Xbox Series"))
                {
                    var set = sets.FirstOrDefault(x => x.Name == curName);
                    open = new PlayRecord { Start = t, SetName = curName, SetId = set != null ? set.Id : "", Source = "registro" };
                }
                else if ((k = Regex.Match(s, @"^El juego se ha cerrado \(código (-?\d+)\)")).Success && open != null)
                {
                    open.End = t;
                    open.Exit = PI(k.Groups[1].Value);
                    l.Add(open);
                    open = null;
                }
                else if (s.StartsWith("Larp Launcher v") || s.StartsWith("Rampa v")) open = null;   // el launcher se reinició con el juego abierto: no se sabe cuándo acabó
            }
            return l;
        }

        // ---------- misiones ----------
        // "(Autoguardado) Atención no deseada" -> "Atención no deseada"
        public static string MissionName(string title)
        {
            string t = (title ?? "").Trim();
            var m = Regex.Match(t, @"^\([^)]*\)\s*(.*)$");
            if (m.Success) t = m.Groups[1].Value.Trim();
            return t;
        }

        static Dictionary<string, MissionSeen> MissionMap(List<MissionSeen> known)
        {
            var map = new Dictionary<string, MissionSeen>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in known) map[k.SetId + "\t" + k.Title] = k;
            return map;
        }

        // Un guardado anterior a la creación de la partida venía con ella (importada): no es progreso tuyo.
        static void AddSlot(Dictionary<string, MissionSeen> map, string setId, SaveSlot slot, DateTime created)
        {
            if (!slot.IsSarc) return;
            string name = MissionName(slot.Title);
            if (name == "") return;
            DateTime when = slot.When != DateTime.MinValue ? slot.When : DateTime.Now;
            string key = setId + "\t" + name;
            MissionSeen cur;
            bool imported = created != DateTime.MinValue && when < created.AddMinutes(-1);
            if (!map.TryGetValue(key, out cur)) map[key] = new MissionSeen { SetId = setId, Title = name, When = when, Imported = imported };
            else if (when < cur.When) { cur.When = when; cur.Imported = imported; }
        }

        static readonly object missionsLock = new object();

        static void SaveMissions(string inst, IEnumerable<MissionSeen> l)
        {
            WriteAll(F(inst, "misiones.tsv"), "primera_vez\tpartida\tmision\tvenia_importada",
                l.OrderBy(m => m.When).Select(m => string.Join("\t", T(m.When), Clean(m.SetId), Clean(m.Title), m.Imported ? "1" : "0")));
        }

        // Mientras se juega, cada minuto: solo lee las cabeceras de los guardados de data\ (unos 300 bytes cada una)
        // para no perder las misiones que el autoguardado sobrescribe antes de cerrar el juego. Devuelve cuántas son nuevas.
        public static int NoteSaves(string inst, string setId, DateTime created)
        {
            if (string.IsNullOrEmpty(setId)) return 0;
            lock (missionsLock)
            {
                List<SaveSlot> slots;
                try { slots = Saves.ReadSlots(Saves.DataSaves(inst)); }
                catch { return 0; }   // el juego estaba renombrando una carpeta: la próxima vez
                var map = MissionMap(LoadMissions(inst));
                int before = map.Count;
                foreach (var slot in slots) AddSlot(map, setId, slot, created);
                if (map.Count == before) return 0;
                Directory.CreateDirectory(Dir(inst));
                SaveMissions(inst, map.Values);
                return map.Count - before;
            }
        }

        static List<MissionSeen> CollectMissions(string inst, List<SaveSet> sets, List<MissionSeen> known, bool gameOpen)
        {
            var map = MissionMap(known);
            Action<string, SaveSlot, DateTime> add = (setId, slot, created) => AddSlot(map, setId, slot, created);

            var created = sets.ToDictionary(s => s.Id, s => s.Created);
            Func<string, DateTime> createdOf = id => created.ContainsKey(id) ? created[id] : DateTime.MinValue;
            foreach (var s in sets) foreach (var slot in s.Slots) add(s.Id, slot, s.Created);

            // Copias de seguridad: guardados que ya se sobrescribieron.
            string copies = Path.Combine(Saves.Root(inst), "_copias");
            if (Directory.Exists(copies))
                foreach (string d in Directory.GetDirectories(copies))
                {
                    string from = Path.Combine(d, "de-que-partida.txt");
                    string id = File.Exists(from) ? File.ReadAllText(from).Trim() : "";
                    if (id == "" || !created.ContainsKey(id)) continue;
                    foreach (var slot in Saves.ReadSlots(Path.Combine(d, "saves"))) add(id, slot, createdOf(id));
                }

            // Lo que hay ahora en data\ es de la partida activa (más nuevo que su carpeta si no se ha copiado aún).
            string active = Saves.ActiveId(inst);
            if (!gameOpen && created.ContainsKey(active))
                foreach (var slot in Saves.ReadSlots(Saves.DataSaves(inst))) add(active, slot, createdOf(active));

            return map.Values.Where(m => created.ContainsKey(m.SetId) || known.Contains(m)).OrderBy(m => m.When).ToList();
        }

        static List<MissionSeen> LoadMissions(string inst)
        {
            var l = new List<MissionSeen>();
            foreach (var c in Rows(F(inst, "misiones.tsv")))
                if (c.Length >= 3 && PT(c[0]) != DateTime.MinValue)
                    l.Add(new MissionSeen { When = PT(c[0]), SetId = c[1], Title = c[2], Imported = c.Length > 3 && c[3] == "1" });
            return l;
        }

        // ---------- fotos ----------
        static readonly Regex RxCreat = new Regex("\"creat\":(\\d+)");

        // Copia al archivo del launcher las fotos del móvil que aún no tenga.
        static void ArchivePhotos(string inst)
        {
            string storage = Path.Combine(Core.HomeDir(inst), "data", Saves.TitleId, "storage");
            if (!Directory.Exists(storage)) return;
            string dir = PhotoDir(inst);
            var have = Directory.Exists(dir) ? new HashSet<string>(Directory.GetFiles(dir, "*.jpg").Select(f => Uid(f))) : new HashSet<string>();
            foreach (string f in Directory.GetFiles(storage, "GA411_*"))
            {
                string uid = Path.GetFileName(f).Substring(6);
                if (have.Contains(uid)) continue;
                try
                {
                    byte[] b = File.ReadAllBytes(f);
                    int tag = IndexOf(b, Encoding.ASCII.GetBytes("JPEG"), 0x100);
                    if (tag < 0 || tag + 12 > b.Length) continue;
                    int len = BitConverter.ToInt32(b, tag + 8), st = tag + 12;
                    if (len < 4 || st + len > b.Length || b[st] != 0xFF || b[st + 1] != 0xD8) continue;
                    DateTime taken = File.GetLastWriteTime(f);
                    int js = IndexOf(b, Encoding.ASCII.GetBytes("{\"uid\""), st + len);
                    if (js >= 0)
                    {
                        var m = RxCreat.Match(Encoding.ASCII.GetString(b, js, Math.Min(400, b.Length - js)));
                        long u;
                        if (m.Success && long.TryParse(m.Groups[1].Value, out u) && u > 1000000000)
                            taken = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(u).ToLocalTime();
                    }
                    Directory.CreateDirectory(dir);
                    string outFile = Path.Combine(dir, taken.ToString("yyyy-MM-dd HH-mm-ss", Inv) + " " + uid + ".jpg");
                    using (var fs = new FileStream(outFile + ".tmp", FileMode.Create)) fs.Write(b, st, len);
                    if (File.Exists(outFile)) File.Delete(outFile);
                    File.Move(outFile + ".tmp", outFile);
                    File.SetLastWriteTime(outFile, taken);
                    have.Add(uid);
                }
                catch (Exception e) { Core.Log("Estadísticas: no pude copiar la foto " + Path.GetFileName(f) + ": " + e.Message); }
            }
        }

        static string Uid(string jpg)
        {
            string n = Path.GetFileNameWithoutExtension(jpg);
            int sp = n.LastIndexOf(' ');
            return sp >= 0 ? n.Substring(sp + 1) : n;
        }

        static int IndexOf(byte[] b, byte[] pat, int from)
        {
            for (int i = Math.Max(0, from); i <= b.Length - pat.Length; i++)
            {
                int k = 0;
                while (k < pat.Length && b[i + k] == pat[k]) k++;
                if (k == pat.Length) return i;
            }
            return -1;
        }

        static List<PhotoFile> LoadPhotos(string inst)
        {
            string dir = PhotoDir(inst);
            if (!Directory.Exists(dir)) return new List<PhotoFile>();
            return Directory.GetFiles(dir, "*.jpg").Select(f =>
            {
                DateTime t;
                string n = Path.GetFileNameWithoutExtension(f);
                if (n.Length < 19 || !DateTime.TryParseExact(n.Substring(0, 19), "yyyy-MM-dd HH-mm-ss", Inv, DateTimeStyles.None, out t)) t = File.GetLastWriteTime(f);
                return new PhotoFile { Path = f, Taken = t };
            }).OrderByDescending(p => p.Taken).ToList();
        }

        // ---------- todo junto ----------
        // Lee y pone al día las estadísticas. Con write = false no escribe nada (capturas de pantalla).
        // Con el juego abierto no se tocan las fotos ni data\ (el juego puede estar escribiéndolas).
        public static StatsData Refresh(string inst, string launcherLog, bool write, Session last, Func<int> modsUsed, bool ignoreGame = false)
        {
            var d = new StatsData();
            bool gameOpen = !ignoreGame && Core.EngineRunning();
            if (write)
            {
                Directory.CreateDirectory(Dir(inst));
                ImportLogOnce(inst, launcherLog);
                if (!gameOpen) ArchivePhotos(inst);
            }
            d.Plays = LoadPlays(inst);
            if (!write && !File.Exists(F(inst, "importado.txt")))
                d.Plays = d.Plays.Concat(ParseLauncherLog(launcherLog, Saves.List(inst))).OrderBy(p => p.Start).ToList();

            var sets = Saves.List(inst);
            d.SaveSets = sets.Count;
            // El nombre de la partida puede haber cambiado desde que se apuntó.
            foreach (var p in d.Plays) { var s = sets.FirstOrDefault(x => x.Id == p.SetId); if (s != null) p.SetName = s.Name; }

            lock (missionsLock) d.Missions = CollectMissions(inst, sets, LoadMissions(inst), gameOpen);
            d.Photos = LoadPhotos(inst);

            // Trofeos: los conseguidos se quedan con su fecha aunque luego cambien los datos.
            var got = new Dictionary<string, DateTime>();
            foreach (var c in Rows(F(inst, "trofeos.tsv"))) if (c.Length >= 2 && PT(c[1]) != DateTime.MinValue) got[c[0]] = PT(c[1]);
            d.Trophies = Evaluate(d, last, modsUsed != null ? modsUsed() : 0);
            foreach (var t in d.Trophies)
            {
                DateTime when;
                if (got.TryGetValue(t.Id, out when)) t.Got = when;
                else if (t.Have >= t.Need) { t.Got = t.At != DateTime.MinValue && t.At <= DateTime.Now ? t.At : DateTime.Now; d.NewlyUnlocked.Add(t); }
            }

            if (write)
            {
                lock (missionsLock) SaveMissions(inst, d.Missions);
                if (d.NewlyUnlocked.Count > 0)
                    WriteAll(F(inst, "trofeos.tsv"), "trofeo\tconseguido",
                        d.Trophies.Where(t => t.Done).Select(t => t.Id + "\t" + T(t.Got)));
            }
            else d.NewlyUnlocked.Clear();
            try { d.GameAchievements = LoadGameAchievements(inst); }
            catch (Exception e) { Core.Log("Estadísticas: no he podido leer los logros del juego (" + e.Message + ")"); }
            return d;
        }

        // ---------- logros del juego (mod «Logros») ----------
        public const string GameGroup = "Logros del juego";

        // Vacía si el mod nunca se ha instalado. Los nombres, del pack que puso el launcher (la copia descargada en
        // Rampa\mods\logros, o la de motor\mods\achievements); el progreso, del archivo del mod.
        static List<Trophy> LoadGameAchievements(string inst)
        {
            var list = new List<Trophy>();
            if (inst == "") return list;
            string pack = new[] { Path.Combine(Mods.Dir(inst), "logros"), Path.Combine(Core.EngineDir(inst), "mods", "achievements") }
                .FirstOrDefault(p => File.Exists(Path.Combine(p, "list.tsv")));
            if (pack == null) return list;
            var names = new Dictionary<int, string[]>();
            foreach (string lang in new[] { "names.es.tsv", "names.en.tsv" })
                foreach (var c in Rows(Path.Combine(pack, lang)))
                {
                    int id;
                    if (c.Length >= 2 && int.TryParse(c[0].Trim(), out id) && !names.ContainsKey(id) && c[1].Trim() != "")
                        names[id] = new[] { c[1].Trim(), c.Length >= 3 ? c[2].Trim() : "" };
                }
            var progress = new Dictionary<int, long[]>();
            string prog = Path.Combine(Core.HomeDir(inst), "data", "achievements", "progress.txt");
            if (File.Exists(prog))
                foreach (string l in File.ReadAllLines(prog))
                {
                    if (l.Trim() == "" || l.TrimStart().StartsWith("#")) continue;
                    var v = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    long id, pct, at = 0;
                    if (v.Length < 2 || !long.TryParse(v[0], out id) || !long.TryParse(v[1], out pct)) continue;
                    if (v.Length >= 3) long.TryParse(v[2], out at);
                    progress[(int)id] = new[] { Math.Min(100, Math.Max(0, pct)), at };
                }
            var seen = new HashSet<int>();
            foreach (var c in Rows(Path.Combine(pack, "list.tsv")))
            {
                int id;
                if (!int.TryParse(c[0].Trim(), out id) || id <= 0 || !seen.Add(id)) continue;
                string[] n;
                names.TryGetValue(id, out n);
                long[] p;
                progress.TryGetValue(id, out p);
                var t = new Trophy { Id = "logro-" + id, Group = GameGroup, Name = n != null ? n[0] : "Logro " + id, Desc = n != null ? n[1] : "",
                                     Have = p != null ? p[0] : 0, Need = 100, Unit = "%" };
                // Conseguido: el 100 %, con la hora del mod (1 = sin hora, de un archivo antiguo).
                if (p != null && (p[0] >= 100 || p[1] > 0))
                    t.Got = p[1] > 1 ? DateTimeOffset.FromUnixTimeSeconds(p[1]).LocalDateTime : DateTime.Now;
                list.Add(t);
            }
            return list;
        }

        // ---------- trofeos ----------
        static Trophy Tr(List<Trophy> l, string group, string id, string name, string desc, double have, double need, string unit = "")
        {
            var t = new Trophy { Group = group, Id = id, Name = name, Desc = desc, Have = have, Need = need, Unit = unit };
            l.Add(t);
            return t;
        }

        static List<Trophy> Evaluate(StatsData d, Session last, int modsUsed)
        {
            var l = new List<Trophy>();
            double hours = d.Total.TotalHours;
            double longest = d.Plays.Count == 0 ? 0 : d.Plays.Max(p => p.Length.TotalHours);
            int days = d.Plays.Where(p => p.Length.TotalMinutes >= 5).Select(p => p.Start.Date).Distinct().Count();
            bool night = d.Plays.Any(p => NightOwl(p.Start, p.End));
            int own = d.OwnMissionCount;
            int photos = d.Photos.Count;
            bool compiled = d.Plays.Any(p => p.Compiled) || (last != null && last.HasPlay);
            bool smooth = d.Plays.Any(p => p.Target > 0 && p.PlaySec >= 1800 && p.AvgFps >= p.Target * 0.97 && p.LowFps >= p.Target * 0.9)
                || (last != null && last.PlayTime.TotalSeconds >= 1800 && SmoothLast(last, d));
            int streak = 0, best = 0;
            foreach (var p in d.Plays.Where(p => p.Length.TotalMinutes >= 2 || p.Crash))
            {
                if (p.Crash) streak = 0; else streak++;
                best = Math.Max(best, streak);
            }

            // Cuándo se cruzó cada umbral, para fechar bien los trofeos que ya estaban cumplidos.
            var plays = d.Plays.OrderBy(p => p.Start).ToList();
            Func<double, DateTime> hoursAt = need =>
            {
                double acc = 0;
                foreach (var p in plays) { acc += p.Length.TotalHours; if (acc >= need) return p.End; }
                return DateTime.MinValue;
            };
            var photoDates = d.Photos.Select(p => p.Taken).OrderBy(x => x).ToList();
            Func<int, DateTime> photoAt = n => photoDates.Count >= n ? photoDates[n - 1] : DateTime.MinValue;
            var ownDates = d.Own.GroupBy(m => m.SetId + "\t" + m.Title.ToLowerInvariant()).Select(g => g.Min(m => m.When)).OrderBy(x => x).ToList();
            Func<int, DateTime> missionAt = n => ownDates.Count >= n ? ownDates[n - 1] : DateTime.MinValue;
            var dayList = plays.Where(p => p.Length.TotalMinutes >= 5).GroupBy(p => p.Start.Date).Select(g => g.Min(p => p.End)).OrderBy(x => x).ToList();
            var firstLong = plays.FirstOrDefault(p => p.Length.TotalHours >= 3);
            var firstNight = plays.FirstOrDefault(p => NightOwl(p.Start, p.End));

            Tr(l, "Tiempo", "horas-1", "Recién llegado", "Juega tu primera hora.", hours, 1, "h").At = hoursAt(1);
            Tr(l, "Tiempo", "horas-10", "Habitual", "Juega 10 horas.", hours, 10, "h").At = hoursAt(10);
            Tr(l, "Tiempo", "horas-50", "De toda la vida", "Juega 50 horas.", hours, 50, "h").At = hoursAt(50);
            Tr(l, "Tiempo", "horas-100", "Leyenda del barrio", "Juega 100 horas.", hours, 100, "h").At = hoursAt(100);
            Tr(l, "Tiempo", "maraton", "Maratón", "Juega 3 horas seguidas sin cerrar el juego.", longest, 3, "h").At = firstLong != null ? firstLong.End : DateTime.MinValue;
            Tr(l, "Tiempo", "dias-7", "Sin faltar", "Juega en 7 días distintos.", days, 7, "días").At = dayList.Count >= 7 ? dayList[6] : DateTime.MinValue;
            Tr(l, "Tiempo", "noctambulo", "Noctámbulo", "Juega entre las 3 y las 5 de la madrugada.", night ? 1 : 0, 1).At = firstNight != null ? firstNight.End : DateTime.MinValue;

            Tr(l, "Historia", "misiones-5", "En marcha", "Llega a 5 misiones distintas.", own, 5, "misiones").At = missionAt(5);
            Tr(l, "Historia", "misiones-15", "Metido en el lío", "Llega a 15 misiones distintas.", own, 15, "misiones").At = missionAt(15);
            Tr(l, "Historia", "misiones-40", "Hasta el cuello", "Llega a 40 misiones distintas.", own, 40, "misiones").At = missionAt(40);
            Tr(l, "Historia", "partidas-3", "Vidas paralelas", "Ten 3 partidas a la vez en el launcher.", d.SaveSets, 3, "partidas");

            Tr(l, "Fotos", "fotos-1", "Clic", "Haz una foto con el móvil del juego.", photos, 1, "fotos").At = photoAt(1);
            Tr(l, "Fotos", "fotos-25", "Buen ojo", "Haz 25 fotos.", photos, 25, "fotos").At = photoAt(25);
            Tr(l, "Fotos", "fotos-100", "Archivo fotográfico", "Haz 100 fotos.", photos, 100, "fotos").At = photoAt(100);

            Tr(l, "Técnica", "graficos", "Paciencia", "Deja que el juego termine de preparar los gráficos.", compiled ? 1 : 0, 1);
            Tr(l, "Técnica", "fluido", "Como la seda", "Juega 30 minutos seguidos sin bajar de tu objetivo de fps.", smooth ? 1 : 0, 1);
            Tr(l, "Técnica", "estable", "Roca", "Juega 10 sesiones seguidas sin que el juego se cierre solo.", best, 10, "sesiones");
            Tr(l, "Técnica", "mods", "Manitas", "Juega con un mod activado.", modsUsed, 1);
            return l;
        }

        static bool SmoothLast(Session s, StatsData d)
        {
            var last = d.Plays.LastOrDefault();
            double target = last != null && last.Target > 0 ? last.Target : 0;
            return target > 0 && s.AvgFps >= target * 0.97 && s.LowFps >= target * 0.9;
        }

        static bool NightOwl(DateTime a, DateTime b)
        {
            if (b <= a) return false;
            for (var day = a.Date.AddDays(-1); day <= b.Date; day = day.AddDays(1))
            {
                DateTime w0 = day.AddHours(3), w1 = day.AddHours(5);
                if (a < w1 && b > w0) return true;
            }
            return false;
        }

        // "12 h 05 min", "45 min"
        public static string Duration(TimeSpan t)
        {
            int h = (int)t.TotalHours, m = t.Minutes;
            if (h == 0) return m + " min";
            return h + " h" + (m > 0 ? " " + m.ToString("00") + " min" : "");
        }
    }
}
