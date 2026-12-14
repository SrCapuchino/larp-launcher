// Análisis: qué perfil le va a un PC, y qué pasó en la última partida según logs\play.log de VODKA.
//
// play.log trae cada 5 segundos dos líneas de larp_gpu::host (VODKA viene de LarpCity y conserva sus nombres internos):
//   "37.0 fps, 27.1 ms/frame (…), 3396 draws/frame; dropped per frame: 0 without a host pipeline (0 being made), …; the card about 100% busy"
//   "  card memory, the system's count: the card's own in use 6821 MB of a budget of 11175 MB, the PC's shared with the card in use 869 MB of 15188 MB"
// Con Reflex (el de NVIDIA, que VODKA pone de serie), el hilo del juego espera a la gráfica dentro de Reflex y no en
// «ms on the GPU», que entonces sale casi a 0 aunque la gráfica no dé más. Lo que se ve son las líneas de fotogramas
// lentos: «hitch: frame interval exceeded threshold dt_ms=74.6 … gpu_wait_ms=0.0 … reflex_ms=54.1 …».
// y al compilar: "pipelines: those of the title's creations in earlier runs are queued listed=N queued=N …",
// "(N being made)" en las líneas de arriba y "pipelines: every queued one is made" al acabar.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpLauncher
{
    class Verdict
    {
        public string ProfileId = "equilibrado";
        public string Headline = "";
        public List<string> Reasons = new List<string>();
        public List<string> Warnings = new List<string>();
    }

    class Change
    {
        public string Key, Value;
        public Change(string k, string v) { Key = k; Value = v; }
    }

    class Advice
    {
        public string Title = "", Detail = "";
        public bool Bad;                       // problema (rojo) o mejora posible
        public List<Change> Changes = new List<Change>();
        public string Action = "";             // acción especial: "pagefile", "nvidia"
        public string ActionLabel = "Aplicar";
    }

    class Sample
    {
        public double Seconds, Fps, Ms;
        public int Draws, BeingMade, Busy;     // Busy: % de uso de la gráfica, o -1 si el registro no lo dice
        public int VramUsed, VramBudget, SharedUsed;
        // Parte de los fotogramas lentos de estos 5 s que el juego pasó esperando a la gráfica (Reflex y gpu_wait),
        // o -1 si no hubo fotogramas lentos.
        public double GpuWait = -1;
        public bool Gameplay { get { return Draws >= 800 && BeingMade == 0; } }
    }

    class Session
    {
        public string Build = "", Console = "", Resolution = "";
        public DateTime Start, End;
        public List<Sample> Samples = new List<Sample>();
        public int Queued = -1, Made = -1;      // compilación: en cola al empezar y hechos al acabar
        public int LastBeingMade = -1;
        public bool CompileDone;
        public bool CommitLow;                  // Windows se quedó sin margen de memoria virtual
        public int CommitUsedMb, CommitLimitMb;
        public bool DeviceRemoved, Watchdog;
        public bool GpuUpload;                  // la gráfica deja al procesador escribir en su memoria (ReBAR)
        public string Settings = "";            // "3 of 103 options set: …"
        public long StreamRefusalsMax;          // peticiones de texturas rechazadas en el peor minuto (solo con --stream-budget)
        public int StreamBudgetMb;              // presupuesto de texturas con el que se jugó (0: el del juego)

        public List<Sample> Play { get { return Samples.Where(s => s.Gameplay).ToList(); } }
        public TimeSpan Length { get { return End > Start ? End - Start : TimeSpan.Zero; } }
        public TimeSpan PlayTime { get { return TimeSpan.FromSeconds(Play.Count * 5); } }
        public double AvgFps { get { var p = Play; return p.Count == 0 ? 0 : p.Average(s => s.Fps); } }
        public double LowFps { get { var p = Play.Select(s => s.Fps).OrderBy(x => x).ToList(); return p.Count == 0 ? 0 : p[(int)Math.Floor(p.Count * 0.1)]; } }
        // Media del uso de la gráfica, o -1 si en la mayoría de los ratos jugando no se sabe (Reflex por Streamline,
        // que va con la generación de fotogramas de DLSS, deja «ms on the GPU» a 0).
        public double AvgBusy { get { var p = Play; var k = p.Where(s => s.Busy >= 0).ToList(); return k.Count == 0 || k.Count * 2 < p.Count ? -1 : k.Average(s => s.Busy); } }
        public bool BusyKnown { get { return AvgBusy >= 0; } }
        // Media de GpuWait de los ratos jugando que la tienen, o -1.
        public double AvgGpuWait { get { var p = Play.Where(s => s.GpuWait >= 0).ToList(); return p.Count == 0 ? -1 : p.Average(s => s.GpuWait); } }
        public int VramPeak { get { return Samples.Count == 0 ? 0 : Samples.Max(s => s.VramUsed); } }
        public int VramBudget { get { return Samples.Count == 0 ? 0 : Samples.Max(s => s.VramBudget); } }
        public int SharedPeak { get { return Samples.Count == 0 ? 0 : Samples.Max(s => s.SharedUsed); } }
        public bool HasPlay { get { return Play.Count >= 6; } }   // al menos medio minuto jugando
    }

    static class Analysis
    {
        // ---------- hardware ----------
        public static Verdict Recommend(Hardware h)
        {
            var v = new Verdict();
            var g = h.Gpu;
            double vram = g != null ? g.VramGb : 0;
            double score = h.Class.Score;

            if (g == null) { v.ProfileId = "bajo"; v.Headline = "No he podido ver tu gráfica"; v.Reasons.Add("Uso un perfil prudente hasta que juegues una partida y pueda medirla."); return v; }
            if (!h.Class.Supported) v.Warnings.Add("Tu " + g.Name + " no sirve para VODKA: " + h.Class.Why + ". El juego no arrancará o fallará al entrar en el mundo.");

            if (vram > 0 && vram <= 6.5)
            {
                v.ProfileId = "patata";
                v.Reasons.Add("Con " + Gb(vram) + " de vídeo no cabe todo: el juego quita y vuelve a poner texturas y modelos, y se ven parpadear. "
                    + "Patata pide lo mínimo (texturas dos niveles menos, menos distancia, tráfico y gente" + (h.Class.Dlss && g.Vendor == "nvidia" ? ", y DLSS en Ultra rendimiento a 1080p" : ", a 720p") + "). Si te va sobrado, prueba Mínimo.");
            }
            else if (vram > 0 && vram <= 8.5) { v.ProfileId = "bajo"; v.Reasons.Add("Con " + Gb(vram) + " de vídeo, Series S a 1080p y algo menos de presupuesto de texturas evitan cierres."); }
            else if (vram > 0 && vram <= 12.5) { v.ProfileId = score >= 1.3 || score == 0 ? "equilibrado" : "bajo"; v.Reasons.Add("Con " + Gb(vram) + " de vídeo va bien como Series S; Series X pide 16 GB."); }
            else
            {
                v.ProfileId = score >= 2.4 ? "ultra" : score >= 1.7 || score == 0 ? "alto" : "equilibrado";
                v.Reasons.Add("Con " + Gb(vram) + " de vídeo puedes jugar como Series X.");
            }
            if (score > 0 && score < 0.7 && v.ProfileId != "minimo" && v.ProfileId != "patata") { v.ProfileId = "minimo"; v.Reasons.Add("Tu gráfica es de gama de entrada para este juego: mejor 30 fps estables."); }
            if (h.Class.DlssFrameGen && (v.ProfileId == "equilibrado" || v.ProfileId == "alto" || v.ProfileId == "ultra"))
                v.Reasons.Add("Tu gráfica tiene generación de fotogramas de DLSS: el perfil la activa (2x).");
            else if (h.Class.Dlss) v.Reasons.Add("Tu gráfica tiene DLSS: el perfil lo usa en modo Rendimiento.");

            if (h.Ram > 0 && h.RamGb < 15) v.Warnings.Add("Tienes " + Gb(h.RamGb) + " de RAM. El juego pide 16 GB: cierra el navegador y todo lo que puedas antes de jugar.");
            else if (h.Ram > 0 && h.RamGb < 24) v.Reasons.Add("Con " + Gb(h.RamGb) + " de RAM, VODKA limita solo los hilos que compilan los gráficos.");
            if (h.CommitLimit > 0 && h.CommitGb < 40)
                v.Warnings.Add("La memoria virtual de Windows (RAM más archivo de paginación) es de " + Gb(h.CommitGb) + ". En otros PCs el juego ha llegado a usar casi 40 GB entre todo: sube el archivo de paginación para que no se cierre.");
            if (h.DiskKind == "HDD") v.Warnings.Add("Rampa está en un disco duro mecánico. La primera preparación de gráficos y las cargas serán mucho más lentas: si puedes, ponlo en un SSD.");
            if (g.Vendor == "nvidia" && g.DriverText != "" && Regex.IsMatch(g.DriverText, @"^\d{3}\.") && int.Parse(g.DriverText.Substring(0, 3)) < 560)
                v.Warnings.Add("Tu driver de NVIDIA (" + g.DriverText + ") es viejo. Actualízalo desde la app de NVIDIA o nvidia.com.");

            var p = Profiles.Find(v.ProfileId);
            v.Headline = "Te recomiendo el perfil " + p.Name;
            return v;
        }

        public static string Gb(double gb) { return Math.Round(gb).ToString("0") + " GB"; }

        // Tamaño de unos archivos para el jugador: «850 MB», «3,4 GB».
        public static string SizeText(long bytes)
        {
            if (bytes < 0) return "un tamaño desconocido";
            if (bytes < 1073741824L) return Math.Max(1, (int)Math.Round(bytes / 1048576.0)) + " MB";
            return (bytes / 1073741824.0).ToString("0.0", SaveSet.Es) + " GB";
        }

        // ---------- registro ----------
        static readonly Regex RxFps = new Regex(@"^(\S+)\s+INFO larp_gpu::host: ([\d.]+) fps, ([\d.]+) ms/frame .*?(\d+) draws/frame;.*?\((\d+) being made\).*?the card about (\d+)% busy", RegexOptions.Compiled);
        // LarpCity: «the card's own in use 752 MB of a budget of 11175 MB, the PC's shared with the card in use 183 MB»;
        // VODKA añade «memory» («the card's own memory in use …»).
        // VODKA no dice el % de la gráfica: dice cuánto tarda la gráfica por fotograma («86.6 ms on the GPU»), y de ahí sale.
        static readonly Regex RxFpsVodka = new Regex(@"^(\S+)\s+INFO larp_gpu::host: ([\d.]+) fps, ([\d.]+) ms/frame \(.*?([\d.]+) ms on the GPU;.*?(\d+) draws/frame;.*?\((\d+) being made\)", RegexOptions.Compiled);
        // Y la memoria de vídeo, en su resumen de cada rato: «card memory summary … card_mb=11910 budget_mb=10667».
        static readonly Regex RxMemVodka = new Regex(@"card memory summary .*?\bcard_mb=(\d+) budget_mb=(\d+)", RegexOptions.Compiled);
        static readonly Regex RxHitch = new Regex(@"hitch: frame interval exceeded threshold dt_ms=([\d.]+).*?\bgpu_wait_ms=([\d.]+).*?\breflex_ms=([\d.]+)", RegexOptions.Compiled);
        static readonly Regex RxMem = new Regex(@"card's own (?:memory )?in use (\d+)\s*MB of a budget of (\d+)\s*MB, the PC's shared with the card in use (\d+)\s*MB", RegexOptions.Compiled);
        static readonly Regex RxTime = new Regex(@"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?Z)", RegexOptions.Compiled);
        static readonly Regex RxAnsi = new Regex(@"\x1b\[[0-9;]*m", RegexOptions.Compiled);

        public static string PlayLog(string installDir) { return Path.Combine(Core.HomeDir(installDir), "logs", "play.log"); }

        public static Session Read(string path) { return File.Exists(path) ? Parse(ReadShared(path)) : null; }

        // El juego tiene el archivo abierto mientras se juega: se lee sin bloquearlo.
        public static string ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs, Encoding.UTF8)) return sr.ReadToEnd();
        }

        public static Session Parse(string text)
        {
            var p = new SessionParser();
            p.Feed(text + "\n");
            return p.S;
        }

        // Lee el play.log a trozos (mientras el juego lo escribe): cada Feed añade lo nuevo, las líneas a medias esperan.
        public class SessionParser
        {
            public readonly Session S = new Session();
            Sample last;
            DateTime first = DateTime.MinValue;
            string partial = "";
            long pos;
            double hitchMs, hitchWaitMs;   // fotogramas lentos desde la última línea de fps: su tiempo y su espera a la gráfica

            // Lee lo que se haya añadido al archivo desde la última vez.
            public void FeedFile(string path)
            {
                if (!File.Exists(path)) return;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length < pos) { pos = 0; partial = ""; }   // archivo nuevo
                    fs.Seek(pos, SeekOrigin.Begin);
                    var buf = new byte[fs.Length - pos];
                    int n = 0, r;
                    while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                    pos += n;
                    Feed(Encoding.UTF8.GetString(buf, 0, n));
                }
            }

            public void Feed(string chunk)
            {
                string text = partial + chunk;
                int cut = text.LastIndexOf('\n');
                if (cut < 0) { partial = text; return; }
                partial = text.Substring(cut + 1);
                foreach (string raw in text.Substring(0, cut).Split('\n')) Line(raw);
                S.Start = first;
            }

            void Line(string raw)
            {
                var s = S;
                string l = RxAnsi.Replace(raw, "").TrimEnd('\r');
                if (l.Length == 0) return;
                var tm = RxTime.Match(l);
                DateTime t = DateTime.MinValue;
                if (tm.Success && DateTime.TryParse(tm.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t))
                {
                    if (first == DateTime.MinValue) first = t;
                    s.End = t;
                }
                if (l.StartsWith("console ")) s.Console = l.Substring(8).Trim();
                else if (l.StartsWith("settings ") && l.Contains("options set")) s.Settings = l.Substring(9).Trim();
                else if (l.StartsWith("resolution ") && l.Contains("output size this run:"))
                {
                    var m = Regex.Match(l, @"run: (\d+x\d+)"); if (m.Success) s.Resolution = m.Groups[1].Value;
                }
                if (!tm.Success) return;

                Match f;
                if ((f = RxFps.Match(l)).Success)
                {
                    last = new Sample
                    {
                        Seconds = (t - first).TotalSeconds,
                        Fps = D(f.Groups[2].Value), Ms = D(f.Groups[3].Value),
                        Draws = int.Parse(f.Groups[4].Value), BeingMade = int.Parse(f.Groups[5].Value), Busy = int.Parse(f.Groups[6].Value),
                    };
                    s.Samples.Add(last);
                    s.LastBeingMade = last.BeingMade;
                    return;
                }
                if ((f = RxFpsVodka.Match(l)).Success)
                {
                    double ms = D(f.Groups[3].Value), gpu = D(f.Groups[4].Value);
                    last = new Sample
                    {
                        Seconds = (t - first).TotalSeconds,
                        Fps = D(f.Groups[2].Value), Ms = ms,
                        Draws = int.Parse(f.Groups[5].Value), BeingMade = int.Parse(f.Groups[6].Value),
                        Busy = ms > 0 && gpu >= 0.05 ? (int)Math.Round(Math.Min(100, 100 * gpu / ms)) : -1,
                        GpuWait = hitchMs > 0 ? Math.Min(1, hitchWaitMs / hitchMs) : -1,
                    };
                    hitchMs = hitchWaitMs = 0;
                    s.Samples.Add(last);
                    s.LastBeingMade = last.BeingMade;
                    return;
                }
                if ((f = RxHitch.Match(l)).Success)
                {
                    hitchMs += D(f.Groups[1].Value);
                    hitchWaitMs += D(f.Groups[2].Value) + D(f.Groups[3].Value);
                    return;
                }
                if (last != null && (f = RxMemVodka.Match(l)).Success)
                {
                    last.VramUsed = int.Parse(f.Groups[1].Value); last.VramBudget = int.Parse(f.Groups[2].Value);
                    return;
                }
                if (last != null && (f = RxMem.Match(l)).Success)
                {
                    last.VramUsed = int.Parse(f.Groups[1].Value); last.VramBudget = int.Parse(f.Groups[2].Value); last.SharedUsed = int.Parse(f.Groups[3].Value);
                    return;
                }
                if (l.Contains("vodka build ") || l.Contains("larp build "))
                {
                    var m = Regex.Match(l, @"(?:vodka|larp) build (\S+)"); if (m.Success) s.Build = m.Groups[1].Value;
                }
                else if (l.Contains("pipelines: those of the title's creations in earlier runs are queued"))
                {
                    var m = Regex.Match(l, @"queued=(\d+)"); if (m.Success) s.Queued = int.Parse(m.Groups[1].Value);
                }
                else if (l.Contains("pipelines: every queued one is made") || l.Contains("it was held until every queued pipeline was made"))
                {
                    s.CompileDone = true;
                    var m = Regex.Match(l, @"made=(\d+)"); if (m.Success) s.Made = int.Parse(m.Groups[1].Value);
                }
                else if (l.Contains("commit headroom fell below"))
                {
                    s.CommitLow = true;
                    var m = Regex.Match(l, @"used_mib=(\d+) limit_mib=(\d+)");
                    if (m.Success) { s.CommitUsedMb = int.Parse(m.Groups[1].Value); s.CommitLimitMb = int.Parse(m.Groups[2].Value); }
                }
                else if (l.Contains("pager: streamed memory:") && l.Contains("in the last 60 s"))
                {
                    // «N refusals of X MB in all for the title's budget … in the last 60 s (in use A MB of a B MB budget»
                    var m = Regex.Match(l, @"memory: (\d+) refusals .*?of a ([\d.]+) MB budget");
                    if (m.Success)
                    {
                        s.StreamRefusalsMax = Math.Max(s.StreamRefusalsMax, long.Parse(m.Groups[1].Value));
                        s.StreamBudgetMb = (int)D(m.Groups[2].Value);
                    }
                }
                else if (l.Contains("card memory the CPU maps") && l.Contains("supported=true")) s.GpuUpload = true;
                else if (Regex.IsMatch(l, @"device removed|DEVICE_REMOVED|0x887A000[56]", RegexOptions.IgnoreCase) && !l.Contains("LARP_D3D12_DRED")) s.DeviceRemoved = true;
                else if (l.Contains("watchdog") && l.Contains("kill")) s.Watchdog = true;
            }
        }

        static double D(string x) { return double.Parse(x, CultureInfo.InvariantCulture); }

        // Progreso de la compilación de gráficos para mostrar mientras se juega: (hechos, total) o null si no compila.
        public static Tuple<int, int> CompileProgress(Session s)
        {
            if (s == null || s.CompileDone || s.LastBeingMade <= 0) return null;
            int total = Math.Max(s.Queued, s.LastBeingMade);
            return Tuple.Create(Math.Max(0, total - s.LastBeingMade), total);
        }

        // ---------- consejos ----------
        static readonly string[] ModeSteps = { "native", "ultra quality", "quality", "balanced", "performance", "ultra performance" };
        static readonly double[] ModeScale = { 1, 0.77, 0.667, 0.58, 0.5, 0.333 };   // lado dibujado / lado de la salida

        // La resolución de VODKA con la misma forma que res y el siguiente alto por debajo (down) o por encima (hasta maxH).
        static string StepRes(string res, bool down, int maxH)
        {
            var m = Regex.Match(res, @"^(\d+)x(\d+)$");
            if (!m.Success) return null;
            int w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value);
            var same = Catalog.Resolutions.Select(r => r.Split('x').Select(int.Parse).ToArray())
                .Where(z => Math.Abs((double)z[0] / z[1] - (double)w / h) < 0.03).OrderBy(z => z[1]).ToList();
            var pick = down ? same.LastOrDefault(z => z[1] < h) : same.FirstOrDefault(z => z[1] > h && z[1] <= maxH);
            return pick != null ? pick[0] + "x" + pick[1] : null;
        }

        public static List<Advice> Advise(Session s, Hardware h, SettingsStore st, int target, int lastExit)
        {
            var list = new List<Advice>();
            Func<string, string> get = k => st.Get(Catalog.Find(k));
            string console = get("consola");
            string mode = get("upscaler_mode"); if (mode == "default") mode = "performance";
            string res = get("resolution"); if (res == "default") res = Catalog.GameResolution;
            bool rr = get("ray_reconstruction") == "on";
            string fg = get("frame_generation");
            string mem = get("memoria");
            int resH = 1080; { var m = Regex.Match(res, @"x(\d+)"); if (m.Success) resH = int.Parse(m.Groups[1].Value); }

            // Cierres con error.
            if (lastExit == -2005270523 || lastExit == -2005270522 || s.DeviceRemoved)
            {
                var a = new Advice { Bad = true, Title = "La gráfica se reinició durante la partida",
                    Detail = "Suele ser por quedarse sin memoria de vídeo o, en NVIDIA, por el ajuste del driver. Bajo el presupuesto de texturas y uso Series S." };
                if (console == "x") a.Changes.Add(new Change("consola", "s"));
                a.Changes.Add(new Change("memoria", h.Gpu != null && h.Gpu.VramGb <= 8.5 ? "2000" : "2500"));
                list.Add(a);
            }
            if (s.CommitLow)
                list.Add(new Advice { Bad = true, Action = "pagefile", ActionLabel = "Abrir memoria virtual",
                    Title = "Windows se quedó sin memoria virtual",
                    Detail = "Se usaron " + (s.CommitUsedMb / 1024) + " de " + (s.CommitLimitMb / 1024) + " GB entre RAM y archivo de paginación. Si se agota, el juego se cierra. "
                           + "En la ventana que abro: Opciones avanzadas, Memoria virtual, Cambiar, y deja que Windows la administre en un SSD con espacio (o pon 32 GB o más)." });

            if (!s.HasPlay) return list;

            double avg = s.AvgFps, busy = s.AvgBusy, wait = s.AvgGpuWait;
            // La gráfica marca el paso si va casi llena o si el juego pasa una cuarta parte o más de cada fotograma lento
            // esperándola (con Reflex, la espera no cuenta en «ms on the GPU»).
            bool waitBound = wait >= 0.25;
            bool busyKnown = busy >= 0;
            bool gpuBound = busy >= 88 || waitBound;
            string gpuLoad = waitBound && busy < 88 ? string.Format("y el juego pasa el {0:0} % de cada fotograma esperando a la gráfica", wait * 100)
                                                    : string.Format("con la gráfica al {0:0} %", busy);
            double vramRatio = s.VramBudget > 0 ? (double)s.VramPeak / s.VramBudget : 0;
            bool slow = avg < target * 0.9;
            bool fgOn = fg != "default" && fg != "off";
            // La generación de fotogramas solo ayuda si el juego ya va a 25 fps o más: por debajo se nota
            // a saltos y con retraso, y además le quita tiempo a una gráfica que ya no llega.
            bool fgUseful = avg >= FgMinFps;

            // Presupuesto de texturas tan bajo que el juego se pasa el rato pidiendo texturas que no caben:
            // tirones y texturas borrosas. Pasa por debajo de 2000 MB en Series S.
            bool starved = s.StreamBudgetMb > 0 && s.StreamBudgetMb < MemFloorMb && s.StreamRefusalsMax >= 1000000;

            // 6 GB o menos: lo que mejor va es bajar las texturas dos niveles y dejar al juego su presupuesto,
            // en vez de recortárselo. Si no está así, este consejo sustituye a los de memoria de abajo.
            bool smallFix = h.SmallVram && (get("texture_detail") != "2 levels down" || (mem != "default" && mem != "auto"));
            if (smallFix)
            {
                bool hurt = starved || vramRatio >= 0.93 || s.SharedPeak > 2500;
                var a = new Advice { Bad = hurt, Title = "Texturas para una gráfica de " + Gb(h.Gpu.VramGb),
                    Detail = (starved ? string.Format("Con {0} MB de presupuesto el juego pidió texturas que no cabían {1:0} millones de veces en un minuto. ", s.StreamBudgetMb, s.StreamRefusalsMax / 1e6)
                              : hurt ? "La memoria de vídeo llegó a " + Mb(s.VramPeak) + " de " + Mb(s.VramBudget) + ". " : "")
                        + "Con " + Gb(h.Gpu.VramGb) + " va mejor bajar las texturas dos niveles, que gastan mucha menos memoria, y dejar al juego su presupuesto: no se queda esperando texturas que no caben, que es lo que da tirones y texturas borrosas o negras." };
                if (get("texture_detail") != "2 levels down") a.Changes.Add(new Change("texture_detail", "2 levels down"));
                if (mem != "default" && mem != "auto") a.Changes.Add(new Change("memoria", "default"));
                if (console == "x") a.Changes.Add(new Change("consola", "s"));
                list.Add(a);
                starved = false;
            }
            if (starved)
            {
                var a = new Advice { Bad = true, Title = "Las texturas no caben en su presupuesto",
                    Detail = string.Format("Con {0} MB el juego pidió texturas que no cabían {1:0} millones de veces en un minuto: las carga y las suelta sin parar, y eso da tirones y texturas borrosas. Hace falta al menos {2} MB.",
                        s.StreamBudgetMb, s.StreamRefusalsMax / 1e6, MemFloorMb) };
                a.Changes.Add(new Change("memoria", MemFloorMb.ToString()));
                if (get("texture_detail") == "default") a.Changes.Add(new Change("texture_detail", "1 level down"));
                if (console == "x") a.Changes.Add(new Change("consola", "s"));
                list.Add(a);
            }

            // Memoria de vídeo llena.
            if (!starved && !smallFix && (vramRatio >= 0.93 || s.SharedPeak > 2500))
            {
                var a = new Advice { Bad = true, Title = "La memoria de vídeo va llena",
                    Detail = "Llegó a " + Mb(s.VramPeak) + " de " + Mb(s.VramBudget) + (s.SharedPeak > 2500 ? ", y " + Mb(s.SharedPeak) + " se desbordaron a la RAM" : "") + ". Eso da tirones y cierres." };
                // Una salida de más de 1440p (4K, que es la del juego) llena la memoria con sus imágenes: lo primero, bajarla.
                string lowerOut = resH > 1440 ? StepRes(res, true, 0) : null;
                if (lowerOut != null) a.Changes.Add(new Change("resolution", lowerOut));
                if (rr) a.Changes.Add(new Change("ray_reconstruction", "default"));
                // Con 6 GB el presupuesto se queda en el del juego (recortarlo es lo que hace parpadear las texturas):
                // lo que queda es cargar menos mundo.
                string lower = h.SmallVram ? null : NextLower(mem, h);
                if (lower != null) a.Changes.Add(new Change("memoria", lower));
                else if (get("texture_detail") == "default") a.Changes.Add(new Change("texture_detail", "1 level down"));
                if (h.SmallVram)
                {
                    string draw = LowerStep("draw_scale", get("draw_scale"), "70%"), dens = LowerStep("traffic_density", get("traffic_density"), "50%");
                    if (draw != null) a.Changes.Add(new Change("draw_scale", draw));
                    if (dens != null) { a.Changes.Add(new Change("traffic_density", dens)); a.Changes.Add(new Change("crowd_density", dens)); }
                }
                if (console == "x") a.Changes.Add(new Change("consola", "s"));
                if (fgOn) a.Changes.Add(new Change("frame_generation", "default"));   // también gasta memoria de vídeo
                if (a.Changes.Count > 0) list.Add(a);
            }

            // Generación de fotogramas sobre muy pocos fps: quitarla.
            if (fgOn && !fgUseful)
                list.Add(new Advice { Bad = true, Title = "Quita la generación de fotogramas",
                    Detail = string.Format("El juego hace {0:0} fps de verdad. Con tan pocos, los fotogramas inventados se notan a saltos y el mando responde tarde, y generarlos le quita tiempo a la gráfica. Sirve a partir de {1} fps.", avg, FgMinFps),
                    Changes = { new Change("frame_generation", "default") } });

            if (slow && gpuBound)
            {
                // La gráfica no da más: pedirle menos.
                var a = new Advice { Bad = true, Title = "La gráfica va al límite",
                    Detail = string.Format("Media de {0:0} fps {1}. Para llegar a {2} hay que pedirle menos.", avg, gpuLoad, target) };
                int i = Array.IndexOf(ModeSteps, mode);
                // Hasta 1080p se puede bajar a Ultra rendimiento: DLSS reconstruye 1080p desde 360p mejor que una salida de
                // 720p. Por encima, Rendimiento es el último paso: luego, menos resolución.
                int lastMode = resH <= 1080 ? ModeSteps.Length - 1 : ModeSteps.Length - 2;
                bool dlss = h.Class.Dlss && get("upscaler") != "fsr" && get("upscaler") != "xess" && get("upscaler") != "off";
                string lowerRes = resH > 1080 ? StepRes(res, true, 0) : null;
                if (rr) a.Changes.Add(new Change("ray_reconstruction", "default"));
                if (resH > 1440 && lowerRes != null) a.Changes.Add(new Change("resolution", lowerRes));   // 4K pide demasiado a casi cualquier gráfica
                else if (console == "x") a.Changes.Add(new Change("consola", "s"));
                else if (i >= 0 && i < lastMode)
                {
                    // El paso que quita los píxeles que faltan: la gráfica tarda más o menos lo que dibuja, así que de 16 a
                    // 30 fps hace falta dibujar la mitad (de Calidad a Rendimiento), no un paso más.
                    double need = ModeScale[i] * ModeScale[i] * avg / target * 1.1;
                    int j = i + 1;
                    while (j < lastMode && ModeScale[j] * ModeScale[j] > need) j++;
                    a.Changes.Add(new Change("upscaler_mode", ModeSteps[j]));
                    // El modelo L de DLSS es el que NVIDIA hizo para Ultra rendimiento.
                    if (ModeSteps[j] == "ultra performance" && dlss && get("LARP_DLSS_PRESET") == "default") a.Changes.Add(new Change("LARP_DLSS_PRESET", "L"));
                }
                else if (lowerRes != null) a.Changes.Add(new Change("resolution", lowerRes));
                else if (target > 30) a.Changes.Add(new Change("frame_rate", target > 40 ? "40" : "30"));
                if (h.Class.DlssFrameGen && !fgOn && fgUseful)
                {
                    a.Changes.Add(new Change("frame_generation", "2x"));
                    a.Changes.Add(new Change("frame_generator", "dlss"));
                }
                if (a.Changes.Count > 0) list.Add(a);
                else if (get("LARP_RT") == "default")
                {
                    // Lo último: los rayos. Se gana mucho en gráficas justas, pero los interiores se ven peor.
                    a.Detail = string.Format("Media de {0:0} fps {1}, y el resto ya está en lo más bajo. Queda apagar el trazado de rayos (experimental): "
                        + "da bastantes más fps, pero los interiores se ven peor (luz rara, ventanas que deslumbran). Si no te compensa, vuelve a activarlo en Gráficos, Avanzado.", avg, gpuLoad);
                    a.Changes.Add(new Change("LARP_RT", "off"));
                    list.Add(a);
                }
                else
                {
                    // Ya está en lo más bajo que toca el launcher (Series S, 1080p con reescalado Rendimiento, 30 fps).
                    a.Detail = string.Format("Media de {0:0} fps {1}, y ya está en lo más bajo que el launcher puede poner. "
                        + "{2} queda por debajo de lo que pide el juego. Lo que queda es bajar la calidad dentro del juego: F10, y prueba a poner en low "
                        + "la iluminación global, los volumétricos, los reflejos y las sombras con trazado de rayos; con F9 ves al momento cuántos fps ganas.",
                        avg, gpuLoad, h.Gpu != null && h.Gpu.Name != "" ? "Tu " + h.Gpu.Name : "Tu gráfica");
                    list.Add(a);
                }
            }
            else if (slow && !busyKnown && !waitBound && vramRatio < 0.93)
            {
                // Sin el uso de la gráfica no se puede saber si el límite es ella o el procesador: una prueba que lo dice.
                var a = new Advice { Title = "Por debajo de tu objetivo",
                    Detail = string.Format("Media de {0:0} fps de {1}. Con la generación de fotogramas de DLSS, VODKA no dice cuánto trabaja la gráfica, así que no sé si el límite es ella o el procesador. "
                        + "Prueba esto la próxima vez: si los fps suben, era la gráfica; si no, es el procesador y puedes volver a como estaba.", avg, target) };
                int i = Array.IndexOf(ModeSteps, mode);
                if (i >= 0 && i < ModeSteps.Length - 2) a.Changes.Add(new Change("upscaler_mode", ModeSteps[i + 1]));
                if (a.Changes.Count > 0) list.Add(a);
            }
            else if (slow && busyKnown && busy < 75 && !waitBound && vramRatio < 0.93)
            {
                // (Con la memoria de vídeo llena, la gráfica espera a que le pasen datos: no es el procesador.)
                // La gráfica espera: el límite es el procesador o la carga de datos.
                var a = new Advice { Bad = true, Title = "El procesador no llega",
                    Detail = string.Format("Media de {0:0} fps con la gráfica al {1:0} %: la gráfica espera. Bajar gráficos no ayuda; un límite de fps más bajo da una imagen más estable.", avg, busy) };
                if (target > 40) a.Changes.Add(new Change("frame_rate", "40"));
                else if (target > 30) a.Changes.Add(new Change("frame_rate", "30"));
                if (get("traffic_density") == "default") a.Changes.Add(new Change("traffic_density", "75%"));
                if (get("crowd_density") == "default") a.Changes.Add(new Change("crowd_density", "75%"));
                if (!fgOn && fgUseful && (h.Class.DlssFrameGen || h.Gpu != null))
                {
                    a.Changes.Add(new Change("frame_generation", "2x"));
                    a.Changes.Add(new Change("frame_generator", h.Class.DlssFrameGen ? "dlss" : "fsr"));
                }
                if (a.Changes.Count > 0) list.Add(a);
            }
            else if (!slow && busyKnown && busy < 70 && !waitBound && vramRatio < 0.8)
            {
                // Sobra potencia: se puede subir calidad.
                var a = new Advice { Title = "Te sobra potencia",
                    Detail = string.Format("Media de {0:0} fps con la gráfica al {1:0} %. Puedes ganar nitidez sin perder fluidez.", avg, busy) };
                int i = Array.IndexOf(ModeSteps, mode);
                if (i > 1) a.Changes.Add(new Change("upscaler_mode", ModeSteps[i - 1]));
                else if (h.ScreenH > resH && resH < 1440 && StepRes(res, false, Math.Min(h.ScreenH, 1440)) != null)
                    a.Changes.Add(new Change("resolution", StepRes(res, false, Math.Min(h.ScreenH, 1440))));
                if (a.Changes.Count > 0) list.Add(a);
            }
            else if (!slow)
                list.Add(new Advice { Title = "Todo en orden", Detail = string.Format("Media de {0:0} fps, cerca de tu objetivo de {1}. No hace falta cambiar nada.", avg, target) });

            return list;
        }

        // Por debajo de esto el juego no cabe en su presupuesto de texturas (se vio con 1500 MB en una RTX 3050 de 6 GB:
        // cientos de millones de peticiones rechazadas por minuto). 1500 sigue en el menú, pero los consejos no bajan de aquí.
        const int MemFloorMb = 2000;
        const int FgMinFps = 25;

        // El siguiente porcentaje por debajo del de ahora («default» es 100 %), sin bajar de floor; null si ya está ahí.
        static string LowerStep(string key, string now, string floor)
        {
            Func<string, int> pct = v => { int n; return v == "default" || v == "" ? 100 : int.TryParse(v.TrimEnd('%'), out n) ? n : 100; };
            int[] steps = { 90, 80, 75, 70, 60, 50, 25 };
            int cur = pct(now), min = pct(floor);
            foreach (int st in steps) if (st < cur && st >= min && Catalog.Find(key).Choices.Any(c => c.Value == st + "%")) return st + "%";
            return null;
        }

        static string NextLower(string mem, Hardware h)
        {
            string[] steps = { "default", "3500", "3000", "2500", "2000" };
            if (mem == "auto") mem = AutoMemory(h);
            int i = Array.IndexOf(steps, mem);
            return i >= 0 && i < steps.Length - 1 ? steps[i + 1] : null;
        }

        // Lo que vale "Automático" en el presupuesto de texturas.
        public static string AutoMemory(Hardware h)
        {
            if (h == null || h.Gpu == null || h.Gpu.Vram <= 0) return "default";
            double gb = h.Gpu.VramGb;
            // 6 GB: el presupuesto del juego, con las texturas dos niveles menos (perfil Mínimo); recortarlo las deja sin sitio.
            return gb <= 6.5 ? "default" : gb <= 8.5 ? "2500" : "default";
        }

        // Lo que conviene revisar del PC aunque no haya partida que medir (de la «PC Setup» de VODKA, que lo comprueba al empezar).
        public static List<Advice> PcChecks(Hardware h, SettingsStore st, IList<string> running, List<KeyValuePair<string, int>> vramUsers = null)
        {
            var list = new List<Advice>();
            var vu = VramUsersAdvice(h, vramUsers);
            if (vu != null) list.Add(vu);
            Func<string, string> get = k => st.Get(Catalog.Find(k));
            string fg = get("frame_generation"), gen = get("frame_generator");
            bool dlssFg = h.Class.DlssFrameGen && fg != "default" && fg != "off" && (gen == "dlss" || gen == "default");
            // La generación de fotogramas de DLSS no arranca sin la programación de GPU acelerada por hardware.
            if (dlssFg && h.Hags == 1)
                list.Add(new Advice { Bad = true, Action = "hags", ActionLabel = "Activarla",
                    Title = "Activa la programación de GPU acelerada por hardware",
                    Detail = "La generación de fotogramas de DLSS la necesita. Windows te pedirá permiso de administrador y hay que reiniciar el PC." });
            var overlays = running.Where(n => n == "rtss" || n == "msiafterburner").Select(n => n == "rtss" ? "RivaTuner" : "MSI Afterburner").Distinct().ToList();
            if (overlays.Count > 0)
                list.Add(new Advice { Title = string.Join(" y ", overlays) + (overlays.Count > 1 ? " están abiertos" : " está abierto"),
                    Detail = "Su contador encima del juego puede costar fps y tumbar la generación de fotogramas. Ciérralo mientras juegas; el panel del propio juego (F9) ya enseña los fps." });
            var remap = new Dictionary<string, string> { { "ds4windows", "DS4Windows" }, { "dsx", "DSX" }, { "rewasd", "reWASD" }, { "rewasdengine", "reWASD" },
                { "x360ce", "x360ce" }, { "joytokey", "JoyToKey" }, { "antimicrox", "AntiMicroX" } };
            var mappers = running.Where(remap.ContainsKey).Select(n => remap[n]).Distinct().ToList();
            if (mappers.Count > 0)
                list.Add(new Advice { Title = string.Join(" y ", mappers) + (mappers.Count > 1 ? " están abiertos" : " está abierto"),
                    Detail = "Los programas que cambian los botones del mando pueden cruzar gatillos y botones o mandar cada pulsación dos veces. El juego ya lee mandos de Xbox y PlayStation: ciérralo mientras juegas." });
            return list;
        }

        // Otros programas que ocupan la gráfica (Hardware.VramUsers), o null si no hace falta avisar: con 8 GB o menos,
        // que es cuando cada MB cuenta, y si entre todos pasan de 400 MB. En la RTX 3050 de 6 GB de un jugador, el juego
        // tenía 5,2 GB de presupuesto: el resto lo ocupaban Windows y otros programas.
        public static Advice VramUsersAdvice(Hardware h, List<KeyValuePair<string, int>> users)
        {
            if (h == null || h.Gpu == null || h.Gpu.VramGb <= 0 || h.Gpu.VramGb > 8.5 || users == null) return null;
            int total = users.Sum(u => u.Value);
            if (total < 400) return null;
            var top = users.Where(u => u.Value >= 50).Take(5).Select(u => u.Key + " (" + u.Value.ToString("N0", SaveSet.Es) + " MB)").ToList();
            return new Advice { Bad = true, Title = "Otros programas ocupan tu gráfica",
                Detail = "Ahora mismo usan " + total.ToString("N0", SaveSet.Es) + " MB de los " + Gb(h.Gpu.VramGb) + " de tu gráfica: " + string.Join(", ", top) + ". "
                       + "Es memoria que le falta al juego, y cuando no le cabe se ven parpadear las texturas y va a tirones. "
                       + "Ciérralos antes de jugar (Discord y Steam siguen abiertos junto al reloj: clic derecho, Salir), o quítales la aceleración por hardware en sus ajustes." };
        }

        public static string Mb(int mb) { return (mb / 1024.0).ToString("0.0", SaveSet.Es) + " GB"; }
    }
}
