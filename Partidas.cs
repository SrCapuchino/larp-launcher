// Cargador de partidas: el juego no tiene menú para elegir partida (siempre sigue por la última), así que el
// launcher guarda varias "partidas" (cada una, una carpeta saves completa) y antes de jugar pone la elegida en
// Larp\data\7952987A\saves; al cerrar el juego copia el progreso de vuelta a su partida.
//
// Formato (el de larp, crates/larp-hle/src/modules/xgamesave.rs):
//   saves\<XUID 16 hex>\<config>\<contenedor>~<hash>\v<N>\{manifest, 0, 1, ...}
//   la versión válida es la v<N> más alta (las v<N>.new son escrituras a medias);
//   manifest = cadenas (u32 longitud + UTF-8): nombre, nombre visible, nombres de los blobs (blob i = archivo i).
//   El blob "Save Game Header" del juego lleva la fecha (u32 Unix en 0x10) y el título (UTF-16 desde 0x24).
//   Los contenedores SARCnnnn son los guardados; Player y SettingsProfileSettings van con la partida.
//
// Biblioteca: Larp\partidas\<id>\{info.ini, saves\}; Larp\partidas\activa.txt = la que está ahora en data\;
// Larp\partidas\_copias\<fecha>\saves = copia de seguridad de data\ antes de cada cambio (se guardan 20).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LarpLauncher
{
    class SaveSlot
    {
        public string Container = "", Title = "", Dir = "";
        public DateTime When = DateTime.MinValue;
        public bool IsSarc;
        public string WhenText { get { return When == DateTime.MinValue ? "" : When.ToString("dd/MM/yyyy HH:mm"); } }
        public bool IsAuto { get { return Title.StartsWith("(") && Title.IndexOf("auto", StringComparison.OrdinalIgnoreCase) >= 0; } }
        public string Display { get { return Title != "" ? Title : Container; } }
    }

    class SaveSet
    {
        public string Id = "", Name = "", Dir = "", Origin = "";
        public DateTime Created = DateTime.Now;
        public List<SaveSlot> Slots = new List<SaveSlot>();
        public string SavesDir { get { return Path.Combine(Dir, "saves"); } }
        public List<SaveSlot> Games { get { return Slots.Where(s => s.IsSarc).OrderByDescending(s => s.When).ToList(); } }
        public SaveSlot Latest { get { return Games.FirstOrDefault(); } }
        public string Summary
        {
            get
            {
                var l = Latest;
                if (l == null) return "Vacía: el juego empieza desde cero";
                return "Sigue desde «" + l.Display + "»" + (l.When != DateTime.MinValue ? ", del " + l.When.ToString("d 'de' MMMM 'a las' HH:mm", Es) : "");
            }
        }
        public string Count
        {
            get
            {
                int n = Games.Count;
                var l = Latest;
                if (n == 0) return "Sin guardados";
                return (n == 1 ? "1 guardado" : n + " guardados") + (l != null && l.When != DateTime.MinValue ? ", el último del " + l.When.ToString("d 'de' MMMM", Es) : "");
            }
        }
        public static readonly System.Globalization.CultureInfo Es = new System.Globalization.CultureInfo("es-ES");
        public override string ToString() { return Name; }
    }

    static class Saves
    {
        public const string TitleId = "7952987A";
        const string HeaderBlob = "Save Game Header";
        const int KeepBackups = 20;

        public static string Root(string inst) { return Path.Combine(Core.LarpDir(inst), "partidas"); }
        public static string DataSaves(string inst) { return Path.Combine(Core.LarpDir(inst), "data", TitleId, "saves"); }
        static string ActiveFile(string inst) { return Path.Combine(Root(inst), "activa.txt"); }

        public static string ActiveId(string inst)
        {
            try { string f = ActiveFile(inst); return File.Exists(f) ? File.ReadAllText(f).Trim() : ""; }
            catch { return ""; }
        }

        static void SetActive(string inst, string id)
        {
            Directory.CreateDirectory(Root(inst));
            if (string.IsNullOrEmpty(id)) { if (File.Exists(ActiveFile(inst))) File.Delete(ActiveFile(inst)); }
            else File.WriteAllText(ActiveFile(inst), id, new UTF8Encoding(false));
        }

        // ---- lectura ----
        public static List<SaveSet> List(string inst)
        {
            var l = new List<SaveSet>();
            string root = Root(inst);
            if (!Directory.Exists(root)) return l;
            foreach (string d in Directory.GetDirectories(root))
            {
                if (Path.GetFileName(d).StartsWith("_") || !File.Exists(Path.Combine(d, "info.ini"))) continue;
                try { l.Add(Load(d)); } catch (Exception e) { Core.Log("Partida ilegible en " + d + ": " + e.Message); }
            }
            return l.OrderBy(s => s.Created).ToList();
        }

        public static SaveSet Find(string inst, string id)
        {
            if (string.IsNullOrEmpty(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            string d = Path.Combine(Root(inst), id);
            return File.Exists(Path.Combine(d, "info.ini")) ? Load(d) : null;
        }

        public static SaveSet Load(string dir)
        {
            var s = new SaveSet();
            s.Dir = dir;
            s.Id = Path.GetFileName(dir);
            s.Name = s.Id;
            foreach (string raw in File.ReadAllLines(Path.Combine(dir, "info.ini"), Encoding.UTF8))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0) continue;
                string k = raw.Substring(0, eq).Trim(), v = raw.Substring(eq + 1).Trim();
                if (k == "nombre" && v != "") s.Name = v;
                else if (k == "origen") s.Origin = v;
                else if (k == "creada") { DateTime t; if (DateTime.TryParse(v, null, System.Globalization.DateTimeStyles.RoundtripKind, out t)) s.Created = t; }
            }
            s.Slots = ReadSlots(s.SavesDir);
            return s;
        }

        static void WriteInfo(SaveSet s)
        {
            File.WriteAllText(Path.Combine(s.Dir, "info.ini"),
                "nombre = " + s.Name.Replace("\r", " ").Replace("\n", " ") + "\r\ncreada = " + s.Created.ToString("o") + "\r\norigen = " + s.Origin + "\r\n",
                new UTF8Encoding(false));
        }

        public static List<SaveSlot> ReadSlots(string savesDir)
        {
            var l = new List<SaveSlot>();
            if (!Directory.Exists(savesDir)) return l;
            foreach (string user in Directory.GetDirectories(savesDir))
                foreach (string config in Directory.GetDirectories(user))
                    foreach (string cont in Directory.GetDirectories(config))
                    {
                        string v = CurrentVersion(cont);
                        if (v == null) continue;
                        var slot = new SaveSlot();
                        slot.Dir = cont;
                        slot.Container = Path.GetFileName(cont);
                        int tilde = slot.Container.IndexOf('~');
                        if (tilde > 0) slot.Container = slot.Container.Substring(0, tilde);
                        try
                        {
                            var m = ParseManifest(File.ReadAllBytes(Path.Combine(v, "manifest")));
                            if (m.Count > 0) slot.Container = m[0];
                            int hi = m.IndexOf(HeaderBlob);
                            if (hi >= 2)
                            {
                                string hf = Path.Combine(v, (hi - 2).ToString());
                                if (File.Exists(hf)) ParseHeader(File.ReadAllBytes(hf), slot);
                            }
                        }
                        catch { }
                        slot.IsSarc = slot.Container.StartsWith("SARC", StringComparison.OrdinalIgnoreCase);
                        l.Add(slot);
                    }
            return l;
        }

        // La versión confirmada más alta (v<N> con manifest), o null.
        static string CurrentVersion(string containerDir)
        {
            string best = null;
            long bestN = -1;
            foreach (string d in Directory.GetDirectories(containerDir))
            {
                var m = Regex.Match(Path.GetFileName(d), @"^v(\d+)$");
                long n;
                if (!m.Success || !long.TryParse(m.Groups[1].Value, out n) || !File.Exists(Path.Combine(d, "manifest"))) continue;
                if (n > bestN) { bestN = n; best = d; }
            }
            return best;
        }

        static List<string> ParseManifest(byte[] b)
        {
            var l = new List<string>();
            int p = 0;
            while (p + 4 <= b.Length)
            {
                int len = BitConverter.ToInt32(b, p);
                p += 4;
                if (len < 0 || p + len > b.Length) break;
                l.Add(Encoding.UTF8.GetString(b, p, len));
                p += len;
            }
            return l;
        }

        static void ParseHeader(byte[] h, SaveSlot s)
        {
            if (h.Length >= 0x14)
            {
                uint t = BitConverter.ToUInt32(h, 0x10);
                if (t > 1000000000u && t < 4000000000u)
                    s.When = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t).ToLocalTime();
            }
            var sb = new StringBuilder();
            for (int i = 0x24; i + 1 < h.Length && sb.Length < 128; i += 2)
            {
                char c = (char)BitConverter.ToUInt16(h, i);
                if (c == '\0') break;
                sb.Append(c);
            }
            s.Title = sb.ToString().Trim();
        }

        static bool HasContainers(string savesDir) { return ReadSlots(savesDir).Count > 0; }

        // ---- copias ----
        static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src))
            {
                string n = Path.GetFileName(d);
                if (n.EndsWith(".new", StringComparison.OrdinalIgnoreCase)) continue; // escritura a medias del juego
                CopyDir(d, Path.Combine(dst, n));
            }
        }

        static long CountFiles(string dir)
        {
            return Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).LongLength : 0;
        }

        // Deja `dst` igual que `src` (o vacía si `src` no existe), sin que un fallo a medias deje `dst` rota.
        static void Mirror(string src, string dst)
        {
            string tmp = dst + ".copiando";
            string old = dst + ".anterior";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            if (Directory.Exists(src)) CopyDir(src, tmp); else Directory.CreateDirectory(tmp);
            if (Directory.Exists(old)) Directory.Delete(old, true);
            if (Directory.Exists(dst)) Directory.Move(dst, old);
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            Directory.Move(tmp, dst);
            if (Directory.Exists(old)) Directory.Delete(old, true);
        }

        // Copia de seguridad de lo que hay en data\ (si hay algo).
        public static void Backup(string inst)
        {
            string data = DataSaves(inst);
            if (CountFiles(data) == 0) return;
            string dir = Path.Combine(Root(inst), "_copias", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            CopyDir(data, Path.Combine(dir, "saves"));
            File.WriteAllText(Path.Combine(dir, "de-que-partida.txt"), ActiveId(inst));
            var all = Directory.GetDirectories(Path.Combine(Root(inst), "_copias")).OrderByDescending(d => d, StringComparer.Ordinal).ToList();
            foreach (string d in all.Skip(KeepBackups)) try { Directory.Delete(d, true); } catch { }
        }

        // ---- operaciones ----
        public static SaveSet Create(string inst, string name, string origin)
        {
            string root = Root(inst);
            Directory.CreateDirectory(root);
            string id;
            int n = 0;
            do { id = "p" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + (n == 0 ? "" : "-" + n); n++; }
            while (Directory.Exists(Path.Combine(root, id)));
            var s = new SaveSet { Id = id, Name = name, Origin = origin, Dir = Path.Combine(root, id), Created = DateTime.Now };
            Directory.CreateDirectory(s.SavesDir);
            WriteInfo(s);
            return s;
        }

        // Al abrir el launcher: si no hay ninguna partida, la que haya en data\ pasa a ser "Mi partida".
        public static void EnsureLibrary(string inst)
        {
            if (List(inst).Count > 0) return;
            string data = DataSaves(inst);
            bool has = HasContainers(data);
            var s = Create(inst, "Mi partida", has ? "la que había en Larp\\data" : "nueva");
            if (has) Mirror(data, s.SavesDir);
            SetActive(inst, s.Id);
            Core.Log("Partidas: creada «" + s.Name + "»" + (has ? " con la partida que ya tenías." : " (vacía)."));
        }

        // Tras jugar: el progreso de data\ vuelve a su partida.
        public static void SyncBack(string inst)
        {
            if (Core.LarpRunning()) return;
            var s = Find(inst, ActiveId(inst));
            string data = DataSaves(inst);
            if (s == null || !Directory.Exists(data)) return;
            Mirror(data, s.SavesDir);
        }

        // Antes de jugar: pone la partida `id` en data\.
        public static void Activate(string inst, string id)
        {
            if (Core.LarpRunning()) throw new Exception("el juego está abierto");
            var target = Find(inst, id);
            if (target == null) throw new Exception("no encuentro esa partida");
            string data = DataSaves(inst);
            string active = ActiveId(inst);
            if (active == id && Directory.Exists(data)) return; // ya está puesta
            Backup(inst);
            if (Find(inst, active) != null) SyncBack(inst);
            else if (HasContainers(data))
            {
                var rescued = Create(inst, "Partida recuperada " + DateTime.Now.ToString("dd-MM HH.mm"), "estaba en Larp\\data sin partida asignada");
                Mirror(data, rescued.SavesDir);
                Core.Log("Partidas: lo que había en data\\ se ha guardado como «" + rescued.Name + "».");
            }
            Mirror(target.SavesDir, data);
            if (CountFiles(data) != CountFiles(target.SavesDir)) throw new Exception("la copia de la partida no ha salido completa");
            SetActive(inst, id);
            Core.Log("Partidas: puesta «" + target.Name + "» (" + target.Summary + ").");
        }

        public static SaveSet ImportZip(string inst, string zipPath, string name)
        {
            using (var z = ZipFile.OpenRead(zipPath))
            {
                string prefix = null;
                foreach (var e in z.Entries)
                {
                    var seg = e.FullName.Replace('\\', '/').Split('/');
                    for (int i = 0; i + 1 < seg.Length; i++)
                    {
                        bool savesHere = seg[i].Equals("saves", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(seg[i + 1], "^[0-9A-Fa-f]{16}$");
                        bool userAtRoot = i == 0 && Regex.IsMatch(seg[0], "^[0-9A-Fa-f]{16}$") && seg.Length > 2;
                        if (savesHere) { prefix = string.Join("/", seg.Take(i + 1)) + "/"; break; }
                        if (userAtRoot) { prefix = ""; break; }
                    }
                    if (prefix != null) break;
                }
                if (prefix == null) throw new Exception("ese .zip no tiene una carpeta de partidas (saves) de larp");
                var s = Create(inst, name, "importada de " + Path.GetFileName(zipPath));
                string root = Path.GetFullPath(s.SavesDir).TrimEnd('\\') + "\\";
                try
                {
                    foreach (var e in z.Entries)
                    {
                        string n = e.FullName.Replace('\\', '/');
                        if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || n.EndsWith("/")) continue;
                        string rel = n.Substring(prefix.Length);
                        if (rel.Split('/').Any(p => p.EndsWith(".new", StringComparison.OrdinalIgnoreCase))) continue;
                        string target = Path.GetFullPath(Path.Combine(s.SavesDir, rel.Replace('/', '\\')));
                        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        e.ExtractToFile(target, true);
                    }
                    s.Slots = ReadSlots(s.SavesDir);
                    if (s.Slots.Count == 0) throw new Exception("ese .zip no tiene ningún guardado");
                }
                catch { try { Directory.Delete(s.Dir, true); } catch { } throw; }
                return s;
            }
        }

        // Una carpeta "saves" (la que contiene la carpeta de 16 cifras) en `dir` o debajo.
        public static string FindSavesDir(string dir)
        {
            var q = new Queue<KeyValuePair<string, int>>();
            q.Enqueue(new KeyValuePair<string, int>(dir, 0));
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                string[] subs;
                try { subs = Directory.GetDirectories(c.Key); } catch { continue; }
                if (subs.Any(x => Regex.IsMatch(Path.GetFileName(x), "^[0-9A-Fa-f]{16}$")) && HasContainers(c.Key)) return c.Key;
                if (c.Value < 6) foreach (string s in subs) q.Enqueue(new KeyValuePair<string, int>(s, c.Value + 1));
            }
            return null;
        }

        public static SaveSet ImportFolder(string inst, string dir, string name)
        {
            string src = FindSavesDir(dir);
            if (src == null) throw new Exception("en esa carpeta no hay partidas de larp (busco la carpeta saves)");
            var s = Create(inst, name, "importada de " + dir);
            CopyDir(src, s.SavesDir);
            s.Slots = ReadSlots(s.SavesDir);
            return s;
        }

        // Mismo formato que un data.zip: data\7952987A\saves\..., para pasárselo a otro.
        public static void Export(SaveSet s, string zipPath)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            string baseDir = Path.GetFullPath(s.SavesDir).TrimEnd('\\') + "\\";
            using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                foreach (string f in Directory.GetFiles(s.SavesDir, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetFullPath(f).Substring(baseDir.Length).Replace('\\', '/');
                    if (rel.Split('/').Any(p => p.EndsWith(".new", StringComparison.OrdinalIgnoreCase))) continue;
                    z.CreateEntryFromFile(f, "data/" + TitleId + "/saves/" + rel, CompressionLevel.Optimal);
                }
        }

        public static SaveSet Duplicate(string inst, SaveSet s, string name)
        {
            if (ActiveId(inst) == s.Id) SyncBack(inst);
            var d = Create(inst, name, "copia de «" + s.Name + "»");
            CopyDir(s.SavesDir, d.SavesDir);
            d.Slots = ReadSlots(d.SavesDir);
            return d;
        }

        public static void Rename(SaveSet s, string name) { s.Name = name; WriteInfo(s); }

        public static void Delete(string inst, SaveSet s)
        {
            if (ActiveId(inst) == s.Id)
            {
                if (Core.LarpRunning()) throw new Exception("el juego está abierto con esa partida");
                Backup(inst);
                string data = DataSaves(inst);
                if (Directory.Exists(data)) Directory.Delete(data, true);
                SetActive(inst, null);
            }
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(s.Dir,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }

        // Partida nueva que solo tiene ese guardado (más el perfil), para que el juego siga desde él.
        public static SaveSet FromSlot(string inst, SaveSet s, SaveSlot slot, string name)
        {
            if (ActiveId(inst) == s.Id) SyncBack(inst);
            var src = Find(inst, s.Id);
            var d = Create(inst, name, "desde «" + slot.Display + "» de «" + s.Name + "»");
            string baseDir = Path.GetFullPath(src.SavesDir).TrimEnd('\\') + "\\";
            foreach (var x in src.Slots)
            {
                if (x.IsSarc && x.Container != slot.Container) continue;
                string rel = Path.GetFullPath(x.Dir).Substring(baseDir.Length);
                CopyDir(x.Dir, Path.Combine(d.SavesDir, rel));
            }
            d.Slots = ReadSlots(d.SavesDir);
            return d;
        }
    }

    // ------------------------------------------------------------------------------------------
    // Ventana "Partidas".
    // ------------------------------------------------------------------------------------------
    class PartidasForm : Form
    {
        readonly string inst;
        readonly float scale;
        readonly TwoLineList lstSets, lstSlots;
        readonly Label lblName, lblOrigin, lblHint;
        readonly Btn btnFromSlot, btnUse;
        readonly List<Btn> setActions = new List<Btn>();
        public string SelectedId;

        int S(float px) { return (int)Math.Round(px * scale); }
        Rectangle R(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }

        public PartidasForm(string installDir, string selectedId, float scale)
        {
            inst = installDir;
            SelectedId = selectedId;
            this.scale = scale;
            Theme.Apply(this);
            Text = "Partidas";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(860), S(600));
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            Theme.Label(this, "Partidas", R(30, 20, 400, 36), Theme.Display(18f), Theme.Foam);
            Theme.Label(this, "El juego siempre sigue por el último guardado. Aquí eliges con qué partida arranca.", R(30, 58, 800, 22), Theme.Body(9.5f), Theme.Mist);

            // Columna izquierda: las partidas.
            lstSets = new TwoLineList(scale, 58) { Bounds = R(30, 96, 290, 380) };
            lstSets.Line1 = o => ((SaveSet)o).Name;
            lstSets.Line2 = o => ((SaveSet)o).Count;
            Controls.Add(lstSets);
            var add = new Btn("Añadir partida", ButtonKind.Outline) { Bounds = R(30, 488, 290, 40) };
            add.Click += (s, e) => AddMenu(add);
            Controls.Add(add);

            // Columna derecha: la partida elegida y sus guardados.
            lblName = Theme.Label(this, "", R(350, 92, 480, 34), Theme.Display(15f), Theme.Foam);
            lblOrigin = Theme.Label(this, "", R(350, 126, 480, 20), Theme.Body(8.5f), Theme.Mist);
            lstSlots = new TwoLineList(scale, 52) { Bounds = R(350, 154, 480, 214) };
            lstSlots.Line1 = o => ((SaveSlot)o).Display;
            lstSlots.Line2 = o => { var x = (SaveSlot)o; return x.When == DateTime.MinValue ? "" : x.When.ToString("dddd d 'de' MMMM, HH:mm", SaveSet.Es); };
            lstSlots.Tag2 = o => lstSlots.Items.Count > 0 && lstSlots.Items[0] == o ? "Sigue desde aquí" : "";
            Controls.Add(lstSlots);
            lblHint = Theme.Label(this, "", R(350, 374, 480, 38), Theme.Body(8.5f), Theme.Mist);
            btnFromSlot = new Btn("Seguir desde este guardado", ButtonKind.Outline) { Bounds = R(350, 414, 250, 40), Enabled = false };
            btnFromSlot.Click += (s, e) => FromSlot();
            Controls.Add(btnFromSlot);

            string[] names = { "Renombrar", "Duplicar", "Exportar .zip", "Abrir carpeta", "Borrar" };
            Action[] acts = { Rename, Duplicate, Export, OpenDir, Delete };
            int x0 = S(350);
            for (int i = 0; i < names.Length; i++)
            {
                var b = new Btn(names[i], i == 4 ? ButtonKind.Danger : ButtonKind.Ghost);
                int w = b.Natural();
                b.Bounds = new Rectangle(x0, S(470), w, S(28));
                var a = acts[i];
                b.Click += (s, e) => Run(a);
                Controls.Add(b);
                setActions.Add(b);
                x0 += w + S(20);
            }

            Paint += (s, e) => { using (var pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, S(30), S(544), S(830), S(544)); };
            var close = new Btn("Cerrar", ButtonKind.Ghost) { Bounds = R(560, 552, 70, 40) };
            close.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(close);
            btnUse = new Btn("Usar esta partida", ButtonKind.Sign) { Bounds = R(640, 552, 190, 40), TextSize = 13f };
            btnUse.Click += (s, e) =>
            {
                var cur = Current();
                if (cur == null) return;
                SelectedId = cur.Id; DialogResult = DialogResult.OK; Close();
            };
            Controls.Add(btnUse);

            lstSets.SelectedIndexChanged += (s, e) => ShowSlots();
            lstSlots.SelectedIndexChanged += (s, e) => btnFromSlot.Enabled = lstSlots.SelectedIndex > 0;
            Reload(selectedId);
        }

        SaveSet Current() { return lstSets.SelectedItem as SaveSet; }

        void Reload(string select)
        {
            var sets = Saves.List(inst);
            lstSets.BeginUpdate();
            lstSets.Items.Clear();
            foreach (var s in sets) lstSets.Items.Add(s);
            lstSets.EndUpdate();
            int idx = sets.FindIndex(s => s.Id == select);
            if (idx < 0 && sets.Count > 0) idx = 0;
            if (idx >= 0) lstSets.SelectedIndex = idx; else ShowSlots();
        }

        void ShowSlots()
        {
            lstSlots.BeginUpdate();
            lstSlots.Items.Clear();
            var s = Current();
            if (s != null) foreach (var slot in s.Games) lstSlots.Items.Add(slot);
            lstSlots.EndUpdate();
            btnFromSlot.Enabled = false;
            foreach (var b in setActions) b.Enabled = s != null;
            btnUse.Enabled = s != null;
            if (s == null)
            {
                lblName.Text = "No hay partidas";
                lblOrigin.Text = "";
                lblHint.Text = "Pulsa «Añadir partida» para importar una o empezar de cero.";
                return;
            }
            lblName.Text = s.Name;
            lblOrigin.Text = s.Origin == "" ? "" : char.ToUpper(s.Origin[0]) + s.Origin.Substring(1);
            lblHint.Text = s.Games.Count == 0
                ? "Sin guardados: el juego empezará una partida desde cero."
                : s.Games.Count == 1 ? "El juego seguirá desde este guardado."
                : "Para seguir desde otro guardado que no sea el de arriba, elígelo y pulsa el botón. La partida original no se toca.";
        }

        void AddMenu(Control anchor)
        {
            var m = Theme.Menu();
            m.ShowCheckMargin = false;
            var items = new[]
            {
                new KeyValuePair<string, Action>("Importar un .zip", ImportZip),
                new KeyValuePair<string, Action>("Importar una carpeta", ImportFolder),
                new KeyValuePair<string, Action>("Empezar una partida de cero", NewEmpty),
            };
            foreach (var kv in items)
            {
                var a = kv.Value;
                var it = new ToolStripMenuItem(kv.Key) { ForeColor = Theme.Foam, Padding = new Padding(S(6), S(4), 0, S(4)) };
                it.Click += (s, e) => Run(a);
                m.Items.Add(it);
            }
            m.MinimumSize = new Size(anchor.Width, 0);
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            m.Show(anchor, new Point(0, anchor.Height + S(4)));
        }

        string Ask(string title, string label, string value) { return AskBox.Show(this, scale, title, label, value); }

        void Run(Action a)
        {
            try { UseWaitCursor = true; a(); }
            catch (Exception e) { MessageBox.Show(this, "No se ha podido: " + e.Message, "Partidas", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            finally { UseWaitCursor = false; }
        }

        bool GameOpen()
        {
            if (!Core.LarpRunning()) return false;
            MessageBox.Show(this, "Cierra el juego antes de cambiar las partidas.", "Partidas");
            return true;
        }

        static string NameFor(SaveSet s, string fallback)
        {
            var l = s != null ? s.Latest : null;
            return l != null && l.Title != "" ? l.Title.Replace("(Autoguardado)", "").Replace("(Autosave)", "").Trim() : fallback;
        }

        void ImportZip()
        {
            using (var d = new OpenFileDialog { Title = "Elige el .zip con la partida", Filter = "Archivo .zip|*.zip" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string guess = Path.GetFileNameWithoutExtension(d.FileName);
                var s = Saves.ImportZip(inst, d.FileName, guess);
                if (guess.Equals("data", StringComparison.OrdinalIgnoreCase) || guess.Equals("saves", StringComparison.OrdinalIgnoreCase))
                    Saves.Rename(s, NameFor(s, guess));
                string name = Ask("Partida importada", "Ponle un nombre para reconocerla:", s.Name);
                if (name != null) Saves.Rename(s, name);
                Reload(s.Id);
            }
        }

        void ImportFolder()
        {
            string dir = FolderPicker.Pick(this, "Elige la carpeta con la partida (data o saves)", null);
            if (dir == null) return;
            var s = Saves.ImportFolder(inst, dir, Path.GetFileName(dir.TrimEnd('\\')));
            Saves.Rename(s, NameFor(s, s.Name));
            string name = Ask("Partida importada", "Ponle un nombre para reconocerla:", s.Name);
            if (name != null) Saves.Rename(s, name);
            Reload(s.Id);
        }

        void NewEmpty()
        {
            string name = Ask("Partida de cero", "El juego empezará la historia desde el principio. Nombre de la partida:", "Partida nueva");
            if (name == null) return;
            Reload(Saves.Create(inst, name, "nueva").Id);
        }

        void Duplicate()
        {
            var s = Current(); if (s == null) return;
            if (Saves.ActiveId(inst) == s.Id && GameOpen()) return;
            string name = Ask("Duplicar", "Nombre de la copia:", s.Name + " (copia)");
            if (name == null) return;
            Reload(Saves.Duplicate(inst, s, name).Id);
        }

        void Rename()
        {
            var s = Current(); if (s == null) return;
            string name = Ask("Renombrar", "Nombre nuevo:", s.Name);
            if (name == null) return;
            Saves.Rename(s, name);
            Reload(s.Id);
        }

        void Export()
        {
            var s = Current(); if (s == null) return;
            if (Saves.ActiveId(inst) == s.Id) { if (GameOpen()) return; Saves.SyncBack(inst); s = Saves.Find(inst, s.Id); }
            string safe = string.Join("_", s.Name.Split(Path.GetInvalidFileNameChars()));
            using (var d = new SaveFileDialog { Title = "Guardar la partida como .zip", Filter = "Archivo .zip|*.zip", FileName = safe + ".zip" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Saves.Export(s, d.FileName);
                MessageBox.Show(this, "Partida guardada en:\n" + d.FileName + "\n\nEn otro launcher se mete con «Añadir partida», «Importar un .zip».", "Partidas");
            }
        }

        void Delete()
        {
            var s = Current(); if (s == null) return;
            if (Saves.ActiveId(inst) == s.Id && GameOpen()) return;
            if (MessageBox.Show(this, "¿Borrar la partida «" + s.Name + "»?\n\nVa a la papelera de reciclaje y de ahí se puede recuperar.",
                "Borrar partida", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Saves.Delete(inst, s);
            Reload(null);
        }

        void OpenDir()
        {
            var s = Current();
            string dir = s != null ? s.Dir : Saves.Root(inst);
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
        }

        void FromSlot()
        {
            var s = Current();
            if (s == null || lstSlots.SelectedItem == null) return;
            var slot = (SaveSlot)lstSlots.SelectedItem;
            if (Saves.ActiveId(inst) == s.Id && GameOpen()) return;
            string name = Ask("Seguir desde este guardado",
                "Creo una partida nueva que solo tiene «" + slot.Display + "», así el juego sigue desde ahí. La partida original no se toca.\n\nNombre:",
                slot.Display.Replace("(Autoguardado)", "").Trim() + " (" + slot.When.ToString("d MMM HH.mm", SaveSet.Es) + ")");
            if (name == null) return;
            Run(() => Reload(Saves.FromSlot(inst, s, slot, name).Id));
        }
    }
}
