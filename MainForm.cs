// Ventana principal: configuración inicial y pantalla de jugar. El aspecto está en Ui.cs; la lógica en Core / Saves.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LarpLauncher
{
    class MainForm : Form
    {
        readonly Config cfg;
        readonly List<Gpu> gpus;
        readonly Gpu gpu;
        float scale = 1f;
        bool busy, playing, restarting;
        DateTime lastCheck = DateTime.MinValue;
        Release latestKnown;
        int nvHeap = -2; // -2 sin comprobar
        Process gameProc;
        bool killedByUser;
        readonly string logFile;

        Panel header, setupPanel, mainPanel, logPanel;
        PathField fInstall, fGame;
        Label lblGameStatus, lblGpuSetup, lblSetupStatus, lblStatus;
        ThinBar setupBar, bar;
        Btn btnInstall, btnPickInstall, btnPickGame, btnPlay, btnNvFix, btnLog;
        Segmented segConsole;
        SaveCard card;
        StatusLine stProg, stGame, stGpu;
        TextBox txtLog;
        readonly List<Btn> links = new List<Btn>();

        public bool CaptureMode;
        public float UiScale { get { return scale; } }

        const int W = 760, HeaderH = 76, BodyH = 524, LogH = 170;

        int S(float px) { return (int)Math.Round(px * scale); }

        public MainForm()
        {
            cfg = Config.Load();
            logFile = Path.Combine(Path.GetDirectoryName(cfg.FilePath), "LarpLauncher.log");
            try { if (File.Exists(logFile) && new FileInfo(logFile).Length > 2000000) File.Delete(logFile); } catch { }

            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;
            Theme.Apply(this);
            Text = "Larp Launcher";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(W), S(HeaderH + BodyH));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();
            Core.LogSink = AppendLog;

            gpus = Core.DetectGpus();
            gpu = Core.MainGpu(gpus);
            foreach (var g in gpus) Core.Log("Gráfica: " + g.Name + " (" + g.VramText + ")");

            Shown += async (s, e) => await OnStart();
            FormClosing += (s, e) =>
            {
                if (busy && !playing && !restarting)
                {
                    if (MessageBox.Show(this, "Se está instalando o actualizando. ¿Cerrar igualmente? La próxima vez se vuelve a intentar.",
                        "Larp Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) e.Cancel = true;
                }
            };
        }

        // ---------- interfaz ----------
        Rectangle R(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }

        Btn Add(Control parent, Btn b, Rectangle r) { b.Bounds = r; parent.Controls.Add(b); return b; }

        void BuildUi()
        {
            // Cabecera, común a las dos pantallas.
            header = new Panel { Dock = DockStyle.Top, Height = S(HeaderH), BackColor = Theme.Sea };
            Theme.Label(header, "Larp Launcher", R(30, 22, 400, 40), Theme.Display(21f), Theme.Foam);
            var ver = Theme.Label(header, "v" + Core.OwnVersion, R(W - 130, 34, 100, 22), Theme.Body(9f), Theme.Mist);
            ver.TextAlign = ContentAlignment.MiddleRight;

            // Registro, escondido salvo que se pida.
            logPanel = new Panel { Dock = DockStyle.Bottom, Height = S(LogH), BackColor = Theme.Sea, Visible = false };
            txtLog = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
                BackColor = Theme.Well, ForeColor = Theme.Mist, Font = new Font("Consolas", 8.5f), Bounds = R(30, 4, W - 60, LogH - 24)
            };
            logPanel.Controls.Add(txtLog);

            BuildSetup();
            BuildMain();
            Controls.Add(mainPanel);
            Controls.Add(setupPanel);
            Controls.Add(logPanel);
            Controls.Add(header);
        }

        void BuildSetup()
        {
            setupPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Sea };
            var p = setupPanel;
            Theme.Label(p, "Dos pasos y a jugar.", R(30, 6, 600, 26), Theme.Body(11f), Theme.Mist);

            // Son dos pasos de verdad, en orden: por eso llevan número.
            Theme.Label(p, "1", R(28, 48, 40, 48), Theme.Display(30f), Theme.Sodium);
            Theme.Label(p, "Dónde instalar LarpCity", R(76, 54, 600, 28), Theme.DisplayRegular(13.5f), Theme.Foam);
            fInstall = new PathField { Bounds = R(76, 88, 472, 42) };
            p.Controls.Add(fInstall);
            btnPickInstall = Add(p, new Btn("Elegir carpeta", ButtonKind.Outline), R(560, 88, 170, 42));
            btnPickInstall.Click += (s, e) => PickInstall();
            Theme.Label(p, "Se crea una carpeta Larp dentro. Ocupa unos 5 GB y ahí van también tus partidas.", R(76, 136, 654, 20), Theme.Body(9f), Theme.Mist);

            Theme.Label(p, "2", R(28, 178, 40, 48), Theme.Display(30f), Theme.Sodium);
            Theme.Label(p, "Dónde está tu juego", R(76, 184, 600, 28), Theme.DisplayRegular(13.5f), Theme.Foam);
            fGame = new PathField { Bounds = R(76, 218, 472, 42), Placeholder = "Sin elegir" };
            p.Controls.Add(fGame);
            btnPickGame = Add(p, new Btn("Elegir carpeta", ButtonKind.Outline), R(560, 218, 170, 42));
            btnPickGame.Click += (s, e) => PickGame();
            lblGameStatus = Theme.Label(p, "", R(76, 266, 654, 36), Theme.Body(9f), Theme.Mist);

            lblGpuSetup = Theme.Label(p, "", R(30, 316, 700, 20), Theme.Body(9f), Theme.Mist);
            btnInstall = Add(p, new Btn("Instalar y preparar", ButtonKind.Sign) { TextSize = 20f }, R(30, 348, 700, 88));
            btnInstall.Click += async (s, e) => await DoSetup();

            lblSetupStatus = Theme.Label(p, "", R(30, 452, 700, 22), Theme.Body(9.5f), Theme.Foam);
            setupBar = new ThinBar { Bounds = R(30, 480, 700, 3) };
            p.Controls.Add(setupBar);
        }

        void BuildMain()
        {
            mainPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Sea, Visible = false };
            var p = mainPanel;

            Theme.Label(p, "Partida", R(30, 4, 300, 22), Theme.Body(9.5f), Theme.Mist);
            card = new SaveCard { Bounds = R(30, 28, 700, 70) };
            card.Click += (s, e) => SaveMenu();
            p.Controls.Add(card);

            Theme.Label(p, "Consola que imita", R(30, 114, 300, 22), Theme.Body(9.5f), Theme.Mist);
            segConsole = new Segmented(new[] { "Xbox Series S", "Xbox Series X" }, new[] { "", "" }) { Bounds = R(30, 138, 700, 62) };
            segConsole.Changed += (s, e) => { cfg.Console = segConsole.Selected == 0 ? "s" : "x"; cfg.Save(); UpdatePlayCaption(); };
            p.Controls.Add(segConsole);

            btnPlay = Add(p, new Btn("Jugar", ButtonKind.Sign) { TextSize = 26f }, R(30, 218, 700, 92));
            btnPlay.Click += async (s, e) => { if (playing) StopGame(); else await Play(); };

            lblStatus = Theme.Label(p, "", R(30, 322, 700, 22), Theme.Body(9.5f), Theme.Foam);
            bar = new ThinBar { Bounds = R(30, 350, 700, 3) };
            p.Controls.Add(bar);

            // Debajo del filete: cómo está todo. Arriba: lo que se hace.
            p.Paint += (s, e) => { using (var pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, S(30), S(372), S(730), S(372)); };
            stProg = new StatusLine { Bounds = R(30, 386, 560, 24) };
            stGame = new StatusLine { Bounds = R(30, 412, 560, 24) };
            stGpu = new StatusLine { Bounds = R(30, 438, 560, 24) };
            p.Controls.Add(stProg); p.Controls.Add(stGame); p.Controls.Add(stGpu);
            btnNvFix = Add(p, new Btn("Hacer el ajuste", ButtonKind.Outline) { Visible = false, TextSize = 9f }, R(590, 436, 140, 28));
            btnNvFix.Click += async (s, e) => await FixNvidia(true);

            string[] names = { "Opciones", "Partidas", "Buscar actualización", "Informe de errores", "Cambiar carpetas" };
            Action[] acts = { ShowOptions, ShowSaves, async () => await CheckUpdates(false, true), async () => await ZipLogs(), ShowSetup };
            int x = S(30);
            for (int i = 0; i < names.Length; i++)
            {
                var b = new Btn(names[i], ButtonKind.Ghost);
                int w = b.Natural();
                Add(p, b, new Rectangle(x, S(482), w, S(28)));
                var a = acts[i];
                b.Click += (s, e) => a();
                links.Add(b);
                x += w + S(22);
            }
            btnLog = new Btn("Ver registro", ButtonKind.Ghost);
            int lw = new Btn("Ocultar registro", ButtonKind.Ghost).Natural();
            Add(p, btnLog, new Rectangle(S(730) - lw, S(482), lw, S(28)));
            btnLog.Click += (s, e) => ToggleLog();
        }

        void ToggleLog()
        {
            bool show = !logPanel.Visible;
            logPanel.Visible = show;
            btnLog.Text = show ? "Ocultar registro" : "Ver registro";
            ClientSize = new Size(S(W), S(HeaderH + BodyH + (show ? LogH : 0)));
            if (show) { txtLog.SelectionStart = txtLog.TextLength; txtLog.ScrollToCaret(); }
        }

        // ---------- registro ----------
        void AppendLog(string s)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + s;
            try { File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd ") + line + "\r\n"); } catch { }
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(new Action(() => AppendLog2(line))); } catch { } }
            else AppendLog2(line);
        }
        void AppendLog2(string line)
        {
            if (txtLog.TextLength > 60000) txtLog.Text = txtLog.Text.Substring(30000);
            txtLog.AppendText(line + "\r\n");
        }

        void Status(string text, int pct)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => Status(text, pct))); return; }
            lblStatus.Text = text; lblSetupStatus.Text = text;
            bar.Set(pct); setupBar.Set(pct);
        }

        void SetBusy(bool b)
        {
            busy = b;
            btnInstall.Enabled = !b; btnPickGame.Enabled = !b; btnPickInstall.Enabled = !b;
            btnPlay.Enabled = !b || playing;
            foreach (var x in links) x.Enabled = !b;
            links[3].Enabled = !b || playing; // informe de errores
            card.Enabled = !b; segConsole.Enabled = !b; btnNvFix.Enabled = !b;
            if (!b && !playing) { bar.Set(0); setupBar.Set(0); }
            UseWaitCursor = b && !playing;
        }

        void Info(string text) { MessageBox.Show(this, text, "Larp Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        void Error(string text) { MessageBox.Show(this, text, "Larp Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        // ---------- arranque ----------
        async Task OnStart()
        {
            Core.Log("Larp Launcher v" + Core.OwnVersion + ", ajustes en " + cfg.FilePath);
            Core.CleanOldSelf();
            if (!CaptureMode && await UpdateSelf()) return;
            if (cfg.InstallDir != "" && Core.IsInstalled(cfg.InstallDir) && cfg.GameDir != "")
            {
                ShowMain();
                PrepareSaves();
                if (CaptureMode) return;
                if (cfg.AutoUpdate) await CheckUpdates(true, false);
                await RefreshNvidia();
            }
            else ShowSetup();
        }

        // true si se ha actualizado y se va a reiniciar.
        async Task<bool> UpdateSelf()
        {
            if (!Core.IsWritableDir(Path.GetDirectoryName(Core.OwnExe))) return false;
            SetBusy(true);
            try
            {
                Status("Buscando versión nueva del launcher", -1);
                var u = await Task.Run(() => Core.FindSelfUpdate());
                if (u == null) { Status("", 0); return false; }
                await Task.Run(() => Core.ApplySelfUpdate(u, Status));
                Status("Reiniciando el launcher", 100);
                Process.Start(Core.OwnExe, "--tras-actualizar");
                restarting = true;
                Close();
                return true;
            }
            catch (Exception e)
            {
                Core.Log("No se pudo actualizar el launcher: " + e.Message);
                Status("", 0);
                return false;
            }
            finally { if (!restarting) SetBusy(false); }
        }

        void ShowSetup()
        {
            if (playing) { Info("Cierra el juego antes de cambiar las carpetas."); return; }
            if (cfg.InstallDir == "") cfg.InstallDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            fInstall.Text = cfg.InstallDir;
            fGame.Text = cfg.GameDir;
            UpdateGameStatus();
            string gtxt = gpu == null ? "No he podido ver qué gráfica tienes. Se instala la versión para NVIDIA."
                : "Tu gráfica es una " + gpu.Name + " de " + gpu.VramText + ". Se instala la versión para " + (Core.Flavor(gpu) == "amd" ? "AMD Radeon." : "NVIDIA.");
            if (gpu != null && gpu.Vendor == "intel") gtxt += " Las gráficas Intel no están probadas.";
            lblGpuSetup.Text = gtxt;
            SetInstallText(cfg.InstallDir);
            setupPanel.Visible = true; mainPanel.Visible = false;
        }

        void SetInstallText(string dir)
        {
            bool have = Core.IsInstalled(dir);
            btnInstall.Text = have ? "Guardar y seguir" : "Instalar y preparar";
            btnInstall.Caption = have ? "LarpCity ya está en esa carpeta: solo guardo las carpetas" : "Descarga LarpCity (unos 130 MB) de su página oficial en GitHub";
        }

        void ShowMain()
        {
            setupPanel.Visible = false; mainPanel.Visible = true;
            bool recX = Core.RecommendSeriesX(gpu);
            segConsole.SetCaption(0, recX ? "Pide menos a la gráfica" : "La que mejor va con tu gráfica");
            segConsole.SetCaption(1, recX ? "La que mejor va con tu gráfica" : "Más detalle, pide 16 GB de vídeo");
            string c = cfg.Console != "" ? cfg.Console : (recX ? "x" : "s");
            segConsole.Selected = c == "x" ? 1 : 0;
            RefreshLabels();
            UpdatePlayCaption();
        }

        void UpdatePlayCaption()
        {
            if (playing) return;
            var set = Saves.Find(cfg.InstallDir, cfg.SaveSet);
            btnPlay.Caption = (set != null ? set.Name : "Partida nueva") + " como Xbox Series " + (segConsole.Selected == 0 ? "S" : "X");
        }

        void RefreshLabels()
        {
            string tag = Core.InstalledTag(cfg.InstallDir);
            string name = "LarpCity " + (tag == "" ? "(versión desconocida)" : tag);
            if (latestKnown == null) { stProg.Text = name; stProg.Dot = Theme.Mist; }
            else if (latestKnown.Tag == tag) { stProg.Text = name + ", la versión más reciente"; stProg.Dot = Theme.Mint; }
            else
            {
                stProg.Text = name + ". Hay una nueva, la " + latestKnown.Tag + (cfg.AutoUpdate ? ", que se instala al cerrar el juego" : ": pulsa Buscar actualización");
                stProg.Dot = Theme.Sodium;
            }

            bool gameOk = File.Exists(Path.Combine(cfg.GameDir, Core.GameExe));
            stGame.Text = gameOk ? "Juego en " + cfg.GameDir : "No encuentro el juego en " + cfg.GameDir + ". Pulsa Cambiar carpetas.";
            stGame.Dot = gameOk ? Theme.Mint : Theme.Coral;

            string g = gpu == null ? "Gráfica desconocida" : gpu.Name + ", " + gpu.VramText;
            stGpu.Dot = Theme.Mint;
            btnNvFix.Visible = false;
            if (gpu != null && gpu.Vendor == "nvidia")
            {
                if (nvHeap >= 1024) g += ", con el ajuste de NVIDIA hecho";
                else if (nvHeap == 0) { g += ". Falta el ajuste de NVIDIA"; stGpu.Dot = Theme.Sodium; btnNvFix.Visible = true; }
                else if (nvHeap == -2) { g += ", comprobando el ajuste de NVIDIA"; stGpu.Dot = Theme.Mist; }
            }
            stGpu.Text = g;
        }

        // ---------- configuración ----------
        void PickInstall()
        {
            string p = FolderPicker.Pick(this, "Elige dónde instalar LarpCity", fInstall.Text);
            if (p == null) return;
            // Si eligen la propia carpeta Larp, usamos la de arriba.
            if (Path.GetFileName(p.TrimEnd('\\')).Equals("Larp", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(p, "bin", "larp.exe")))
                p = Path.GetDirectoryName(p.TrimEnd('\\'));
            fInstall.Text = p;
            SetInstallText(p);
            UpdateGameStatus();
        }

        void PickGame()
        {
            string p = FolderPicker.Pick(this, "Elige la carpeta de tu juego", fGame.Text != "" ? fGame.Text : fInstall.Text);
            if (p == null) return;
            Status("Buscando el juego en " + p, -1);
            UseWaitCursor = true;
            string found = Core.FindGameDir(p);
            UseWaitCursor = false;
            Status("", 0);
            if (found == null)
            {
                fGame.Text = p;
                UpdateGameStatus();
                Error("No encuentro " + Core.GameExe + " en esa carpeta ni dentro de ella.\n\n"
                    + "Elige la carpeta del juego descomprimido, la que tiene el .exe y los archivos .rpf. "
                    + "Si todavía se está descargando, espera a que termine.");
                return;
            }
            fGame.Text = found;
            UpdateGameStatus();
        }

        bool UpdateGameStatus()
        {
            string d = fGame.Text;
            Color c;
            bool ok;
            string t;
            if (d == "") { t = "Vale una carpeta de más arriba: busco el juego dentro."; c = Theme.Mist; ok = false; }
            else if (!File.Exists(Path.Combine(d, Core.GameExe))) { t = "Aquí no está " + Core.GameExe + "."; c = Theme.Coral; ok = false; }
            else if (Core.IsInside(fInstall.Text, d)) { t = "LarpCity no puede ir dentro de la carpeta del juego. Elige otra en el paso 1."; c = Theme.Coral; ok = false; }
            else
            {
                string w = Core.GameWarning(d);
                if (w != null) { t = "Juego encontrado, pero " + w; c = Theme.Sodium; }
                else { t = "Juego encontrado."; c = Theme.Mint; }
                ok = true;
            }
            lblGameStatus.Text = t; lblGameStatus.ForeColor = c;
            return ok;
        }

        async Task DoSetup()
        {
            if (busy) return;
            string inst = fInstall.Text.Trim();
            if (inst == "") { Error("Elige primero dónde instalar (paso 1)."); return; }
            if (!UpdateGameStatus()) { Error("Elige primero la carpeta de tu juego (paso 2)."); return; }
            if (!Core.IsWritableDir(inst)) { Error("No puedo escribir en " + inst + ".\n\nElige otra carpeta, por ejemplo una en el Escritorio o en D:\\Juegos."); return; }
            if (inst.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase))
            { Error("Windows no deja escribir en «Archivos de programa». Elige otra carpeta."); return; }

            cfg.InstallDir = inst;
            cfg.GameDir = fGame.Text;
            cfg.Save();

            SetBusy(true);
            try
            {
                if (!Core.IsInstalled(inst))
                {
                    Status("Buscando la última versión en GitHub", -1);
                    var rel = await Task.Run(() => Core.FindRelease(Core.Flavor(gpu), cfg.Channel == "pruebas"));
                    Core.Log("Versión elegida: " + rel.Tag + " (" + rel.AssetName + ")");
                    await Task.Run(() => Core.Install(rel, inst, Status, false));
                    latestKnown = rel;
                    lastCheck = DateTime.Now;
                }
                Core.WriteGameDir(inst, cfg.GameDir);
                if (gpus.Count > 1) Core.SetHighPerformanceGpu(Core.LarpExe(inst));
                ApplyOptions();
                Status("Instalado.", 100);
            }
            catch (Exception ex)
            {
                Core.Log("ERROR: " + ex.Message);
                Status("No se ha podido instalar.", 0);
                SetBusy(false);
                Error("No se ha podido instalar:\n\n" + ex.Message + "\n\nComprueba que tienes internet y vuelve a pulsar el botón.");
                return;
            }
            SetBusy(false);
            ShowMain();
            PrepareSaves();
            await RefreshNvidia();
            if (gpu != null && gpu.Vendor == "nvidia" && nvHeap == 0) await FixNvidia(false);
            Status("Todo listo.", 100);
        }

        void ApplyOptions()
        {
            string mem = cfg.Memory;
            if (mem == "auto") mem = (gpu != null && gpu.Vram > 0 && gpu.Vram <= 8L * 1073741824 + 536870912) ? "2500" : "default";
            var d = new Dictionary<string, string>();
            d["frame_rate"] = cfg.FrameRate;
            d["stream_budget"] = mem;
            try { Core.SetOptions(cfg.InstallDir, d); }
            catch (Exception e) { Core.Log("No pude guardar options.ini: " + e.Message); }
        }

        // ---------- NVIDIA ----------
        async Task RefreshNvidia()
        {
            if (gpu == null || gpu.Vendor != "nvidia" || !Core.IsInstalled(cfg.InstallDir)) { RefreshLabels(); return; }
            string exe = Core.LarpExe(cfg.InstallDir);
            nvHeap = await Task.Run(() => Core.NvHeapMb(exe));
            if (nvHeap >= 0) Core.Log("Ajuste NVIDIA (shader heap): " + (nvHeap == 0 ? "sin poner (512 MB del driver)" : nvHeap + " MB"));
            RefreshLabels();
        }

        async Task FixNvidia(bool fromButton)
        {
            int mb = Core.NvTargetMb(gpu);
            var r = MessageBox.Show(this,
                "Las gráficas NVIDIA necesitan un ajuste del driver, una sola vez, para que el juego no se cierre con el error 0x887A0005.\n\n"
                + "Windows te va a pedir permiso de administrador: pulsa «Sí».\n\n¿Hago el ajuste ahora? (" + mb + " MB)",
                "Ajuste de NVIDIA", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            string exe = Core.LarpExe(cfg.InstallDir);
            int? code;
            try { code = await Task.Run(() => Core.RunElevated(exe, "nv-profile --mb " + mb)); }
            catch (Exception e) { Error("No se ha podido hacer el ajuste: " + e.Message); return; }
            if (code == null) { Core.Log("Ajuste NVIDIA cancelado."); if (fromButton) Info("Cancelado. Puedes hacerlo luego con «Hacer el ajuste»."); return; }
            await RefreshNvidia();
            if (nvHeap >= 1024) Info("Ajuste de NVIDIA hecho (" + nvHeap + " MB).");
            else Error("El ajuste no se ha guardado (código " + code + "). Prueba otra vez o actualiza el driver de NVIDIA.");
        }

        // ---------- actualizaciones ----------
        async Task<bool> CheckUpdates(bool silent, bool manual)
        {
            if (busy && !manual) return false;
            if (playing) { if (manual) Info("Cierra el juego antes de actualizar."); return false; }
            SetBusy(true);
            try
            {
                Status("Buscando actualizaciones", -1);
                string flavor = Core.Flavor(gpu);
                bool test = cfg.Channel == "pruebas";
                var rel = await Task.Run(() => Core.FindRelease(flavor, test));
                lastCheck = DateTime.Now;
                latestKnown = rel;
                string have = Core.InstalledTag(cfg.InstallDir);
                if (rel.Tag == have)
                {
                    Status("", 0);
                    if (manual) Info("Ya tienes la última versión, la " + have + ".");
                    return false;
                }
                if (Core.LarpRunning())
                {
                    Status("Hay una versión nueva, la " + rel.Tag + ". Se instala cuando cierres el juego.", 0);
                    return false;
                }
                if (manual && MessageBox.Show(this, "Hay una versión nueva, la " + rel.Tag + " (tienes " + (have == "" ? "una desconocida" : "la " + have) + ").\n\n"
                        + "Tus partidas, ajustes y caché se quedan como están. ¿Actualizo ahora?", "Actualización",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;

                Core.Log("Actualizando de " + (have == "" ? "?" : have) + " a " + rel.Tag);
                string inst = cfg.InstallDir;
                await Task.Run(() => Core.Install(rel, inst, Status, false));
                Core.WriteGameDir(inst, cfg.GameDir);
                ApplyOptions();
                string impact = Core.CacheImpact(inst);
                Status("Actualizado a la " + rel.Tag + ".", 100);
                if (impact == "FULL")
                    Info("LarpCity se ha actualizado a la " + rel.Tag + ".\n\nEsta versión vuelve a preparar los gráficos: la próxima vez tardará en arrancar, como la primera. Es normal, déjalo terminar.");
                else if (!silent || manual)
                    Info("LarpCity se ha actualizado a la " + rel.Tag + ".");
                return true;
            }
            catch (Exception ex)
            {
                Core.Log("No se pudo comprobar o instalar la actualización: " + ex.Message);
                Status("No he podido buscar actualizaciones. Puedes jugar igual.", 0);
                if (manual) Error("No se ha podido actualizar:\n\n" + ex.Message);
                return false;
            }
            finally
            {
                SetBusy(false);
                RefreshLabels();
            }
        }

        // ---------- jugar ----------
        async Task Play()
        {
            if (busy) return;
            if (Core.LarpRunning()) { Info("El juego ya está abierto."); return; }
            if (!File.Exists(Path.Combine(cfg.GameDir, Core.GameExe)))
            {
                Error("No encuentro el juego en:\n" + cfg.GameDir + "\n\nPulsa «Cambiar carpetas» y elige la carpeta del juego.");
                return;
            }
            if (!Core.IsInstalled(cfg.InstallDir)) { ShowSetup(); return; }

            if (cfg.AutoUpdate && (DateTime.Now - lastCheck).TotalMinutes > 30) await CheckUpdates(true, false);

            string inst = cfg.InstallDir;
            string larp = Core.LarpDir(inst);
            try { Core.WriteGameDir(inst, cfg.GameDir); ApplyOptions(); }
            catch (Exception e) { Error("No he podido preparar la configuración: " + e.Message); return; }

            if (gpu != null && gpu.Vendor == "nvidia" && nvHeap == 0) await FixNvidia(false);

            string setId = cfg.SaveSet;
            try { await Task.Run(() => Saves.Activate(inst, setId)); }
            catch (Exception e)
            {
                Core.Log("Partidas: " + e.Message);
                Error("No he podido poner la partida elegida: " + e.Message + "\n\nNo se ha tocado nada. Hay copia de seguridad en Larp\\partidas\\_copias.");
                return;
            }

            bool firstBuild = !Directory.Exists(Path.Combine(larp, @"cache\pipelines")) || !cfg.FirstPlayDone;
            if (firstBuild)
            {
                Info("La primera vez el juego prepara los gráficos.\n\n"
                    + "Tarda entre 30 y 60 minutos, con una barra de progreso arriba. Mientras tanto el teclado y el mando no responden: es normal.\n\n"
                    + "No lo cierres a medias. Las siguientes veces arranca rápido.\n\nCuando termine, pulsa Enter (o A en el mando) en la pantalla gris.");
            }

            bool seriesS = segConsole.Selected == 0;
            string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            string script = Path.Combine(larp, @"bin\launch.ps1");
            string args = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"" + (seriesS ? " -SeriesS" : "") + (cfg.Intro ? " -Intro" : "");
            var psi = new ProcessStartInfo(ps, args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.WorkingDirectory = larp;
            psi.EnvironmentVariables.Remove("PSModulePath"); // que no se cuelen módulos de PowerShell 7

            Core.Log("Arrancando como Xbox Series " + (seriesS ? "S" : "X"));
            try
            {
                gameProc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                gameProc.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Core.Log(e.Data); };
                gameProc.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Core.Log("! " + e.Data); };
                gameProc.Start();
                gameProc.BeginOutputReadLine();
                gameProc.BeginErrorReadLine();
            }
            catch (Exception ex) { Error("No se ha podido arrancar: " + ex.Message); return; }

            killedByUser = false;
            playing = true;
            btnPlay.Kind = ButtonKind.Stop;
            btnPlay.TextSize = 20f;
            btnPlay.Text = "Cerrar el juego";
            btnPlay.Caption = "Lo normal es salir desde el menú del juego";
            SetBusy(true);
            Status(firstBuild ? "Jugando. Primera vez: preparando los gráficos, entre 30 y 60 minutos." : "Jugando.", -1);
            if (!cfg.FirstPlayDone) { cfg.FirstPlayDone = true; cfg.Save(); }

            var proc = gameProc;
            await Task.Run(() => proc.WaitForExit());
            int code = proc.ExitCode;
            proc.Dispose();
            gameProc = null;

            playing = false;
            btnPlay.Kind = ButtonKind.Sign;
            btnPlay.TextSize = 26f;
            btnPlay.Text = "Jugar";
            SetBusy(false);
            Core.Log("El juego se ha cerrado (código " + code + ").");
            try { await Task.Run(() => Saves.SyncBack(inst)); }
            catch (Exception e) { Core.Log("Partidas: no pude copiar el progreso a su partida: " + e.Message + " (sigue en Larp\\data)"); }
            RefreshSaves();
            Status(code == 0 || killedByUser ? "" : "El juego se ha cerrado con un error (código " + code + ").", 0);

            if (code != 0 && !killedByUser)
            {
                string advice = code == 1 ? "No se ha podido arrancar. El motivo está en el registro (Ver registro)." : Core.ExitAdvice(code, gpu);
                if (MessageBox.Show(this, advice + "\n\n¿Creo un informe de errores para pedir ayuda?", "El juego se ha cerrado",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes) await ZipLogs();
            }
            // Si mientras jugabas salió versión nueva, se instala ahora.
            if (cfg.AutoUpdate && latestKnown != null && latestKnown.Tag != Core.InstalledTag(cfg.InstallDir)) await CheckUpdates(true, false);
        }

        void StopGame()
        {
            if (MessageBox.Show(this, "¿Cerrar el juego a la fuerza?\n\nLo que no hayas guardado se pierde. Lo normal es salir desde el menú del juego.",
                "Cerrar el juego", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            killedByUser = true;
            foreach (var p in Core.LarpProcesses()) { try { p.Kill(); } catch { } }
        }

        // ---------- partidas ----------
        void PrepareSaves()
        {
            string inst = cfg.InstallDir;
            try
            {
                if (!Core.LarpRunning()) Saves.SyncBack(inst); // por si se cerró el launcher con el juego abierto
                Saves.EnsureLibrary(inst);
            }
            catch (Exception e) { Core.Log("Partidas: " + e.Message); }
            RefreshSaves();
        }

        void RefreshSaves()
        {
            var sets = Saves.List(cfg.InstallDir);
            var s = sets.FirstOrDefault(x => x.Id == cfg.SaveSet)
                ?? sets.FirstOrDefault(x => x.Id == Saves.ActiveId(cfg.InstallDir))
                ?? sets.FirstOrDefault();
            if (s != null && s.Id != cfg.SaveSet) { cfg.SaveSet = s.Id; cfg.Save(); }
            card.Title = s == null ? "Sin partidas" : s.Name;
            card.Detail = s == null ? "Pulsa para importar una o empezar de cero" : s.Summary;
            UpdatePlayCaption();
        }

        void SaveMenu()
        {
            if (playing) { Info("Cierra el juego antes de cambiar de partida."); return; }
            var m = Theme.Menu();
            foreach (var s in Saves.List(cfg.InstallDir))
            {
                var set = s;
                var it = new ToolStripMenuItem(set.Name) { Checked = set.Id == cfg.SaveSet, ForeColor = Theme.Foam, Padding = new Padding(0, S(4), 0, S(4)) };
                it.Click += (o, e) => { cfg.SaveSet = set.Id; cfg.Save(); Core.Log("Partida elegida: «" + set.Name + "»."); RefreshSaves(); };
                m.Items.Add(it);
            }
            if (m.Items.Count > 0) m.Items.Add(new ToolStripSeparator());
            var manage = new ToolStripMenuItem("Gestionar partidas") { ForeColor = Theme.Sodium, Padding = new Padding(0, S(4), 0, S(4)) };
            manage.Click += (o, e) => ShowSaves();
            m.Items.Add(manage);
            m.MinimumSize = new Size(card.Width, 0);
            m.Closed += (o, e) => BeginInvoke(new Action(m.Dispose));
            m.Show(card, new Point(0, card.Height + S(4)));
        }

        void ShowSaves()
        {
            if (playing) { Info("Cierra el juego antes de cambiar de partida."); return; }
            try { if (!Core.LarpRunning()) Saves.SyncBack(cfg.InstallDir); } catch (Exception e) { Core.Log("Partidas: " + e.Message); }
            using (var f = new PartidasForm(cfg.InstallDir, cfg.SaveSet, scale))
            {
                if (f.ShowDialog(this) == DialogResult.OK && f.SelectedId != null) { cfg.SaveSet = f.SelectedId; cfg.Save(); }
            }
            RefreshSaves();
        }

        public void CaptureTo(string png) { ScreenShot(this, png); }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

        // Captura la ventana tal cual la pinta (PrintWindow), sin lo que haya detrás ni animaciones de Windows.
        public static void ScreenShot(Form f, string png)
        {
            f.Refresh(); Application.DoEvents();
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    PrintWindow(f.Handle, hdc, 2); // PW_RENDERFULLCONTENT
                    g.ReleaseHdc(hdc);
                }
                bmp.Save(png);
            }
        }

        public void ShowSetupForCapture() { ShowSetup(); }

        public void CaptureOptions(string png)
        {
            var t = new Timer { Interval = 1200 };
            t.Tick += (s, e) =>
            {
                t.Stop(); t.Dispose();
                var dlg = OwnedForms.LastOrDefault() ?? Form.ActiveForm;
                if (dlg != null && dlg != this) { ScreenShot(dlg, png); dlg.Close(); }
            };
            t.Start();
            ShowOptions();
        }

        // ---------- utilidades ----------
        void OpenFolder(string path)
        {
            try { Directory.CreateDirectory(path); Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception e) { Error(e.Message); }
        }

        async Task ZipLogs()
        {
            string exe = Core.LarpExe(cfg.InstallDir);
            if (!File.Exists(exe)) return;
            string larp = Core.LarpDir(cfg.InstallDir);
            Status("Creando el informe de errores", -1);
            string output = await Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo(exe, "zip-logs");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = larp;
                    psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                    psi.EnvironmentVariables["LARP_CACHE_DIR"] = Path.Combine(larp, "cache");
                    psi.EnvironmentVariables["LARP_DATA_DIR"] = Path.Combine(larp, "data");
                    using (var p = Process.Start(psi))
                    {
                        var err = p.StandardError.ReadToEndAsync();
                        string o = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(60000);
                        return (o + err.Result).Trim();
                    }
                }
                catch (Exception e) { return "ERROR: " + e.Message; }
            });
            Core.Log(output);
            Status("Informe creado.", 100);
            string logs = Path.Combine(larp, "logs");
            Info("He creado un .zip con los registros en la carpeta «logs». Te la abro ahora.\n\n"
                + "Antes de compartirlo, mira que no haya datos personales. Se puede adjuntar en:\nhttps://github.com/larpcity/larp/issues\n\n"
                + "Di qué gráfica, driver, procesador y RAM tienes, y si usas Series S o X.");
            OpenFolder(logs);
        }

        void ShowOptions()
        {
            using (var f = new Form())
            {
                Theme.Apply(f);
                f.Text = "Opciones"; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent; f.AutoScaleMode = AutoScaleMode.None;
                f.ClientSize = new Size(S(600), S(612));

                Theme.Label(f, "Opciones", R(30, 20, 400, 36), Theme.Display(18f), Theme.Foam);

                Theme.Label(f, "Fotogramas por segundo, como máximo", R(30, 72, 540, 22), Theme.Body(9.5f), Theme.Mist);
                string[] fpsKeys = { "30", "40", "60" };
                var segFps = new Segmented(new[] { "30", "40", "60" }, null) { Bounds = R(30, 96, 540, 44), Selected = Math.Max(0, Array.IndexOf(fpsKeys, cfg.FrameRate)) };
                f.Controls.Add(segFps);

                Theme.Label(f, "Memoria de vídeo que usa el juego", R(30, 156, 540, 22), Theme.Body(9.5f), Theme.Mist);
                string[] memKeys = { "auto", "default", "2500", "2000" };
                var segMem = new Segmented(new[] { "Automática", "Normal", "Baja", "Muy baja" }, null) { Bounds = R(30, 180, 540, 44), Selected = Math.Max(0, Array.IndexOf(memKeys, cfg.Memory)) };
                f.Controls.Add(segMem);
                Theme.Label(f, "Bájala si el juego se cierra o da tirones porque la gráfica se queda sin memoria.", R(30, 228, 540, 20), Theme.Body(8.5f), Theme.Mist);

                Theme.Label(f, "Versiones de LarpCity", R(30, 262, 540, 22), Theme.Body(9.5f), Theme.Mist);
                var segCh = new Segmented(new[] { "Estables", "De pruebas" }, null) { Bounds = R(30, 286, 540, 44), Selected = cfg.Channel == "pruebas" ? 1 : 0 };
                f.Controls.Add(segCh);

                var chkAuto = new Check("Actualizar LarpCity solo, al abrir el launcher", cfg.AutoUpdate) { Bounds = R(30, 346, 540, 28) };
                var chkIntro = new Check("Ver el vídeo de introducción al arrancar", cfg.Intro) { Bounds = R(30, 378, 540, 28) };
                f.Controls.Add(chkAuto); f.Controls.Add(chkIntro);

                f.Paint += (s, e) => { using (var pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, S(30), S(424), S(570), S(424)); };

                var extras = new List<KeyValuePair<string, Action>>();
                if (gpu != null && gpu.Vendor == "nvidia") extras.Add(new KeyValuePair<string, Action>("Repetir el ajuste de NVIDIA", async () => { f.Close(); await FixNvidia(true); }));
                extras.Add(new KeyValuePair<string, Action>("Editar los controles", EditControls));
                extras.Add(new KeyValuePair<string, Action>("Quitar la caché del antivirus", DefenderExclusion));
                extras.Add(new KeyValuePair<string, Action>("Abrir la carpeta Larp", () => OpenFolder(Core.LarpDir(cfg.InstallDir))));
                for (int i = 0; i < extras.Count; i++)
                {
                    var kv = extras[i];
                    var b = Add(f, new Btn(kv.Key, ButtonKind.Ghost), R(30 + (i % 2) * 280, 438 + (i / 2) * 30, 260, 28));
                    b.Click += (s, e) => kv.Value();
                }
                Theme.Label(f, "Dentro del juego: F10 abre los ajustes (gráficos, DLSS, controles, idioma), F9 el rendimiento y F7 la primera persona.",
                    R(30, 506, 540, 40), Theme.Body(8.5f), Theme.Mist);

                var cancel = Add(f, new Btn("Cancelar", ButtonKind.Ghost), R(330, 556, 80, 36));
                var ok = Add(f, new Btn("Guardar", ButtonKind.Outline), R(420, 556, 150, 36));
                ok.Click += (s, e) => { f.DialogResult = DialogResult.OK; f.Close(); };
                cancel.Click += (s, e) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
                f.KeyPreview = true;
                f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) f.Close(); };
                if (f.ShowDialog(this) != DialogResult.OK) return;

                string oldCh = cfg.Channel;
                cfg.FrameRate = fpsKeys[segFps.Selected];
                cfg.Memory = memKeys[segMem.Selected];
                cfg.Channel = segCh.Selected == 1 ? "pruebas" : "estable";
                cfg.AutoUpdate = chkAuto.Checked;
                cfg.Intro = chkIntro.Checked;
                cfg.Save();
                ApplyOptions();
                Core.Log("Opciones guardadas: " + cfg.FrameRate + " fps, memoria " + cfg.Memory + ", versiones " + cfg.Channel + ", actualizar solo " + (cfg.AutoUpdate ? "sí" : "no"));
                if (oldCh != cfg.Channel) { latestKnown = null; var _ = CheckUpdates(false, true); }
            }
        }

        void EditControls()
        {
            string larp = Core.LarpDir(cfg.InstallDir);
            string ctl = Path.Combine(larp, "controls.ini");
            string ex = Path.Combine(larp, "controls.example.ini");
            try
            {
                if (!File.Exists(ctl) && File.Exists(ex)) File.Copy(ex, ctl);
                Process.Start("notepad.exe", "\"" + ctl + "\"");
            }
            catch (Exception e) { Error(e.Message); }
        }

        void DefenderExclusion()
        {
            string dir = Path.Combine(Core.LarpDir(cfg.InstallDir), @"cache\pipelines");
            if (MessageBox.Show(this, "Opcional. La primera vez se crean unos 75.000 archivos pequeños de caché y el antivirus de Windows los revisa todos, lo que gasta algo de procesador.\n\n"
                + "Esto quita de la revisión SOLO esta carpeta, que no tiene programas:\n" + dir + "\n\nWindows te pedirá permiso. ¿Seguir?",
                "Caché y antivirus", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                Directory.CreateDirectory(dir);
                string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                int? code = Core.RunElevated(ps, "-NoProfile -Command \"Add-MpPreference -ExclusionPath '" + dir.Replace("'", "''") + "'\"");
                if (code == null) return;
                if (code == 0) Info("Hecho."); else Error("Windows no ha aceptado el cambio (código " + code + "). Puede que uses otro antivirus.");
            }
            catch (Exception e) { Error(e.Message); }
        }
    }
}
