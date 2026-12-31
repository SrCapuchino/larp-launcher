// Ventana principal: barra lateral, páginas y la lógica de instalar, actualizar y jugar. Las páginas están en Pages.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace LarpLauncher
{
    partial class MainWindow : Window
    {
        public string CaptureBase;
        bool Capturing { get { return CaptureBase != null; } }

        readonly Config cfg;
        Hardware hw;
        Verdict verdict;
        bool busy, playing, restarting;
        DateTime lastCheck = DateTime.MinValue;
        Release latestKnown;
        string declinedTag = "";       // versión de VODKA que el usuario ha dejado «para luego» mientras el launcher siga abierto
        int nvState = -2;                // perfil de NVIDIA para vodka.exe: -2 sin comprobar, -1 no se sabe, 0 falta, 1 puesto
        long leftoverBytes = -1;         // lo que ocupan los restos de LarpCity (-1: sin calcular)
        bool leftoverSizing;
        Core.Launch launch;
        bool killedByUser;
        Analysis.SessionParser live;
        DispatcherTimer liveTimer;
        Session lastSession;
        readonly string logFile;
        readonly StringBuilder logBuf = new StringBuilder();

        Grid root;
        ContentControl host;
        readonly Dictionary<string, RadioButton> nav = new Dictionary<string, RadioButton>();
        TextBlock sideEngine, statusText;
        ProgressBar statusBar;
        Border statusStrip;
        string page = "";
        readonly List<UIElement> busyOff = new List<UIElement>();

        public MainWindow()
        {
            cfg = Config.Load();
            logFile = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(cfg.FilePath), "LarpLauncher.log");
            try { if (File.Exists(logFile) && new FileInfo(logFile).Length > 2000000) File.Delete(logFile); } catch { }
            Core.LogSink = AppendLog;

            Title = "Rampa";
            Width = 1200; Height = 790; MinWidth = 1040; MinHeight = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Gui.B("Night");
            Icon = new DrawingImage(Gui.Logo(true));
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Gui.Chrome(this, 40);
            BuildShell();

            hw = Hardware.Detect(cfg.InstallDir);
            verdict = Analysis.Recommend(hw);
            foreach (var g in hw.Gpus) Core.Log("Gráfica: " + g.Name + " (" + g.VramText + ", driver " + g.DriverText + ")");

            Loaded += async (s, e) => await OnStart();
            Closing += (s, e) =>
            {
                if (busy && !playing && !restarting && !Capturing
                    && !Dialog.Show(this, "Se está instalando", "Si cierras ahora, la próxima vez se vuelve a intentar desde el principio.", "Cerrar igualmente", "Seguir esperando"))
                    e.Cancel = true;
            };
            StateChanged += (s, e) => root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        }

        // ---------- carcasa ----------
        void BuildShell()
        {
            root = new Grid { Background = Gui.B("Night") };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            // Barra lateral.
            var side = new DockPanel { Background = Gui.B("Deep") };
            var sideBorder = new Border { Child = side, BorderBrush = Gui.B("Line"), BorderThickness = new Thickness(0, 0, 1, 0) };
            var brand = Gui.H(Gui.LogoImage(40), Gui.Gap(Gui.V(Gui.T("Rampa", "H3", 17.5), Gui.T("launcher", "Small", 12)), 12, 1, 0, 0));
            brand.Margin = new Thickness(22, 26, 16, 30);
            DockPanel.SetDock(brand, Dock.Top);
            side.Children.Add(brand);

            var foot = new StackPanel { Margin = new Thickness(22, 0, 16, 20) };
            sideEngine = Gui.T("", "Small", 12);
            foot.Children.Add(sideEngine);
            foot.Children.Add(Gui.Gap(Gui.T("Rampa v" + Core.OwnVersion, "Small", 12), 0, 2, 0, 0));
            ((TextBlock)foot.Children[1]).Foreground = Gui.B("Dim");
            DockPanel.SetDock(foot, Dock.Bottom);
            side.Children.Add(foot);

            var navPanel = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            AddNav(navPanel, "inicio", "Inicio", "M3,9 L9,3.5 L15,9 M5,7.8 V15 H13 V7.8");
            AddNav(navPanel, "partidas", "Partidas", "M4.5,2.5 H13.5 V15.5 L9,12 L4.5,15.5 Z");
            AddNav(navPanel, "estadisticas", "Estadísticas", "M3.5,15.5 V10.5 M7.5,15.5 V5.5 M11.5,15.5 V8.5 M15.5,15.5 V2.5");
            // Punto ámbar junto a «Estadísticas» cuando hay trofeos nuevos sin ver.
            statsDot = new Ellipse { Width = 7, Height = 7, Fill = Gui.B("Sodium"), Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            ((Panel)nav["estadisticas"].Content).Children.Add(statsDot);
            AddNav(navPanel, "mods", "Mods", "M2.5,9.5 H8 V15.5 H2.5 Z M10,9.5 H15.5 V15.5 H10 Z M6.25,2.5 H11.75 V8 H6.25 Z");
            AddNav(navPanel, "graficos", "Gráficos", "M3,5 H15 M3,9.5 H15 M3,14 H15 M6.5,3.2 V6.8 M11.5,7.7 V11.3 M8,12.2 V15.8");
            AddNav(navPanel, "rendimiento", "Rendimiento", "M2.5,14 A6.5,6.5 0 1 1 15.5,14 M9,14 L12,8.5");
            AddNav(navPanel, "ajustes", "Ajustes", "M9,6.2 A2.8,2.8 0 1 1 8.99,6.2 M9,1.8 V3.6 M9,14.4 V16.2 M1.8,9 H3.6 M14.4,9 H16.2 M3.9,3.9 L5.2,5.2 M12.8,12.8 L14.1,14.1 M3.9,14.1 L5.2,12.8 M12.8,5.2 L14.1,3.9");
            side.Children.Add(navPanel);
            root.Children.Add(sideBorder);

            // Contenido.
            var right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            right.RowDefinitions.Add(new RowDefinition());
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(right, 1);

            var caps = Gui.H(
                CaptionButton("M0,5 H10", "Minimizar", () => WindowState = WindowState.Minimized, false),
                CaptionButton("M0.5,0.5 H9.5 V9.5 H0.5 Z", "Maximizar", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, false),
                CaptionButton("M0,0 L10,10 M10,0 L0,10", "Cerrar", Close, true));
            caps.HorizontalAlignment = HorizontalAlignment.Right;
            caps.VerticalAlignment = VerticalAlignment.Top;
            right.Children.Add(caps);

            host = new ContentControl { Margin = new Thickness(36, 4, 36, 26), Focusable = false };
            Grid.SetRow(host, 1);
            right.Children.Add(host);

            statusText = Gui.T("", "Small", 13); statusText.Foreground = Gui.B("Foam"); statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            statusBar = new ProgressBar { Style = Gui.S("Thin"), Minimum = 0, Maximum = 100, Margin = new Thickness(0, 8, 0, 0) };
            statusStrip = new Border { Background = Gui.B("Deep"), BorderBrush = Gui.B("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(36, 12, 36, 14),
                Child = Gui.V(statusText, statusBar), Visibility = Visibility.Collapsed };
            Grid.SetRow(statusStrip, 2);
            right.Children.Add(statusStrip);
            root.Children.Add(right);
            Content = root;
        }

        void AddNav(Panel p, string id, string text, string icon)
        {
            var rb = new RadioButton { Style = Gui.S("Nav"), GroupName = "nav", Content = Gui.H(Gui.Icon(icon), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }) };
            rb.Checked += (s, e) => { if (page != id) ShowPage(id); };
            nav[id] = rb;
            p.Children.Add(rb);
        }

        Button CaptionButton(string glyph, string tip, Action a, bool close)
        {
            var b = new Button { Style = Gui.S(close ? "CaptionClose" : "Caption"), ToolTip = tip };
            var path = new System.Windows.Shapes.Path { Data = Geometry.Parse(glyph), StrokeThickness = 1, Width = 10, Height = 10, Stretch = Stretch.None, SnapsToDevicePixels = true };
            path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            b.Content = path;
            b.Click += (s, e) => a();
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        public void ShowPage(string id)
        {
            page = id;
            busyOff.Clear();
            homeLive = null;
            foreach (var kv in nav) kv.Value.IsChecked = kv.Key == id;
            foreach (var kv in nav) kv.Value.IsEnabled = id != "setup" || Core.IsInstalled(cfg.InstallDir);
            FrameworkElement view;
            switch (id)
            {
                case "partidas": view = SavesPage(); break;
                case "mods": view = ModsPage(); break;
                case "estadisticas": view = StatsPage(); break;
                case "graficos": view = GraphicsPage(); break;
                case "rendimiento": view = PerformancePage(); break;
                case "ajustes": view = SettingsPage(); break;
                case "setup": view = SetupPage(); break;
                default: view = HomePage(); break;
            }
            host.Content = view;
            ApplyBusy();
            RefreshSide();
        }

        void RefreshSide()
        {
            string tag = Core.InstalledTag(cfg.InstallDir);
            sideEngine.Text = tag == "" ? "VODKA sin instalar" : "VODKA " + tag;
        }

        // ---------- registro y estado ----------
        void AppendLog(string s)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + s;
            try { File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd ") + line + "\r\n"); } catch { }
            lock (logBuf)
            {
                logBuf.AppendLine(line);
                if (logBuf.Length > 80000) logBuf.Remove(0, 40000);
            }
            Dispatcher.BeginInvoke(new Action(() => { if (logView != null) { logView.Text = LogText(); logView.ScrollToEnd(); } }));
        }

        string LogText() { lock (logBuf) return logBuf.ToString(); }

        void Status(string text, int pct)
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => Status(text, pct))); return; }
            statusStrip.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
            statusText.Text = text;
            statusBar.Visibility = pct == 0 && !busy ? Visibility.Collapsed : Visibility.Visible;
            statusBar.IsIndeterminate = pct < 0;
            if (pct >= 0) statusBar.Value = pct;
        }

        void SetBusy(bool b)
        {
            busy = b;
            ApplyBusy();
            Cursor = b && !playing ? Cursors.AppStarting : null;
            if (!b && !playing) Status("", 0);
        }

        void ApplyBusy() { foreach (var e in busyOff) e.IsEnabled = !busy; }

        T Busy<T>(T e) where T : UIElement { busyOff.Add(e); e.IsEnabled = !busy; return e; }

        void Info(string title, string text) { Dialog.Show(this, title, text, "Vale"); }
        bool Confirm(string title, string text, string yes, string no = "Ahora no") { return Dialog.Show(this, title, text, yes, no); }

        // ---------- arranque ----------
        async Task OnStart()
        {
            Core.Log("Rampa v" + Core.OwnVersion + ", ajustes en " + cfg.FilePath);
            Core.CleanOldSelf();
            if (Capturing) { await CaptureAll(); return; }
            if (await UpdateSelf()) return;
            string inst = cfg.InstallDir;
            _ = Task.Run(() => { hw.Slow(inst); }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => { verdict = Analysis.Recommend(hw); if (page == "rendimiento") ShowPage(page); })));

            // Venía de LarpCity: sus partidas, estadísticas y mods pasan a la carpeta nueva y se instala VODKA.
            bool fromLarp = inst != "" && Core.NeedsMigration(inst);
            if (fromLarp)
            {
                var problems = Core.MigrateFromLarp(inst);
                if (problems.Count > 0) Info("No he podido pasarlo todo a la carpeta nueva", string.Join("\n\n", problems) + "\n\nNo he borrado nada. Lo intento otra vez la próxima vez que abras Rampa.");
            }
            // Resolución, fps, ventana y HDR donde VODKA los lee (y F10 los puede cambiar).
            if (inst != "") SettingsMigration.Run(cfg);
            if (inst != "" && cfg.GameDir != "" && !Core.IsInstalled(inst) && Directory.Exists(Core.OldDir(inst)))
            {
                ShowPage("setup");
                if (Confirm("Rampa ahora usa VODKA", "Rampa ya no usa LarpCity: ahora arranca el juego con VODKA (" + Core.EnginePage + ").\n\n"
                    + "Tus partidas, estadísticas y mods ya están en la carpeta nueva (" + Core.HomeDir(inst) + "). Falta descargar VODKA y sus componentes (DLSS, FSR, XeSS…): unos minutos.\n\n"
                    + "La primera vez que juegues, VODKA vuelve a preparar los gráficos (la caché de LarpCity no le vale).", "Instalar VODKA", "Ahora no"))
                    await DoSetup(inst, cfg.GameDir);
                return;
            }
            if (cfg.InstallDir != "" && Core.IsInstalled(cfg.InstallDir) && cfg.GameDir != "")
            {
                PrepareSaves();
                LoadLastSession();
                ShowPage("inicio");
                _ = RefreshStats();
                if (cfg.AutoUpdate) await CheckUpdates(true, false);
                await RefreshNvidia();
                await OfferLeftovers();
            }
            else ShowPage("setup");
        }

        // Solo lee: no sincroniza partidas ni escribe ajustes.
        async Task CaptureAll()
        {
            LoadLastSession();
            try { await Task.Run(() => Core.ListReleases()); } catch { }   // para que Ajustes enseñe las versiones
            foreach (var p in new[] { "inicio", "partidas", "estadisticas", "mods", "graficos", "rendimiento", "ajustes", "setup" })
            {
                ShowPage(p);
                await Task.Delay(700);
                Gui.SavePng(root, CaptureBase + "-" + p + ".png");
                var sv = FindScroll(host.Content as DependencyObject);
                if (sv != null && sv.ScrollableHeight > 10)
                {
                    if (sv.ScrollableHeight > sv.ViewportHeight)
                    {
                        sv.ScrollToVerticalOffset(sv.ScrollableHeight / 2);
                        await Task.Delay(400);
                        Gui.SavePng(root, CaptureBase + "-" + p + "-medio.png");
                    }
                    sv.ScrollToEnd();
                    await Task.Delay(400);
                    Gui.SavePng(root, CaptureBase + "-" + p + "-abajo.png");
                }
            }
            Close();
        }

        static ScrollViewer FindScroll(DependencyObject d)
        {
            if (d == null) return null;
            if (d is ScrollViewer) return (ScrollViewer)d;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var r = FindScroll(VisualTreeHelper.GetChild(d, i));
                if (r != null) return r;
            }
            return null;
        }

        // true si se ha actualizado y se va a reiniciar.
        async Task<bool> UpdateSelf()
        {
            if (!Core.IsWritableDir(System.IO.Path.GetDirectoryName(Core.OwnExe))) return false;
            SetBusy(true);
            try
            {
                Status("Buscando versión nueva del launcher", -1);
                var u = await Task.Run(() => Core.FindSelfUpdate());
                if (u == null) return false;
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
                return false;
            }
            finally { if (!restarting) SetBusy(false); }
        }

        void LoadLastSession()
        {
            try { lastSession = Analysis.Read(Analysis.PlayLog(cfg.InstallDir)); }
            catch (Exception e) { Core.Log("No pude leer el play.log: " + e.Message); lastSession = null; }
        }

        // ---------- instalación ----------
        async Task DoSetup(string inst, string gameDir)
        {
            if (busy) return;
            cfg.InstallDir = inst;
            cfg.GameDir = gameDir;
            cfg.Save();
            bool firstTime = !Core.IsInstalled(inst);

            SetBusy(true);
            try
            {
                await Task.Run(() => Core.MigrateFromLarp(inst));
                if (firstTime)
                {
                    Status("Buscando la última versión de VODKA", -1);
                    var rel = await Task.Run(() => Core.FindRelease());
                    Core.Log("Versión elegida: VODKA " + rel.Tag);
                    await Task.Run(() => Core.Install(rel, inst, Status));
                    latestKnown = rel;
                    lastCheck = DateTime.Now;
                }
                if (hw.Gpus.Count > 1) Core.SetHighPerformanceGpu(Core.EngineExe(inst));
                if (cfg.Profile == "")
                {
                    var p = Profiles.Find(verdict.ProfileId);
                    Profiles.Apply(p, new SettingsStore(cfg), hw, cfg);
                }
            }
            catch (Exception ex)
            {
                Core.Log("ERROR: " + ex.Message);
                SetBusy(false);
                Info("No se ha podido instalar", ex.Message + "\n\nComprueba que tienes internet y vuelve a pulsar el botón.");
                return;
            }
            SetBusy(false);
            PrepareSaves();
            ShowPage("inicio");
            await RefreshNvidia();
            if (hw.Gpu != null && hw.Gpu.Vendor == "nvidia" && nvState == 0) await FixNvidia(false);
            if (!Core.HasVcRuntime()) AskVcRuntime();
            if (firstTime && Profiles.Find(cfg.Profile) != null)
                Info("Todo listo", "He puesto los gráficos en el perfil " + Profiles.Find(cfg.Profile).Name + ", el que mejor le va a tu PC. Puedes cambiarlo en Gráficos.\n\nDespués de jugar, en Rendimiento te digo si conviene subir o bajar algo.");
            await OfferLeftovers();
        }

        // vodka.exe necesita Visual C++ 2015-2022 (LarpCity lo traía dentro; VODKA no).
        bool AskVcRuntime()
        {
            if (Confirm("Falta un componente de Windows", "VODKA necesita «Visual C++ 2015-2022 x64» de Microsoft y no lo tienes. Sin él, el juego no arranca.\n\n"
                + "Te abro la descarga oficial de Microsoft: ábrela, pulsa Instalar y vuelve.", "Descargarlo", "Ahora no"))
                OpenUrl(Core.VcRuntimeUrl);
            return Core.HasVcRuntime();
        }

        // Una sola vez tras pasar a VODKA: lo que dejó LarpCity y ya no sirve.
        async Task OfferLeftovers()
        {
            if (cfg.LeftoversOffered || !Core.IsInstalled(cfg.InstallDir) || Core.Leftovers(cfg.InstallDir).Count == 0) return;
            cfg.LeftoversOffered = true; cfg.Save();
            await CleanLeftovers(true);
        }

        // Borrar lo que dejó LarpCity (el programa, su caché de gráficos, registros, scripts y descargas).
        async Task CleanLeftovers(bool offered)
        {
            if (busy) return;
            string inst = cfg.InstallDir;
            var dirs = Core.Leftovers(inst);
            if (dirs.Count == 0) { if (!offered) Info("No queda nada de LarpCity", "Ya está todo limpio."); return; }
            Status("Mirando cuánto ocupa lo que dejó LarpCity", -1);
            leftoverBytes = await Task.Run(() => Core.TreeBytes(dirs));
            Status("", 0);
            bool userLeft = Core.NeedsMigration(inst);
            string text = "LarpCity dejó " + Analysis.SizeText(leftoverBytes) + " que VODKA no usa: el programa, su caché de gráficos (VODKA prepara la suya), registros y scripts.\n\n"
                + string.Join("\n", dirs) + "\n\n"
                + (userLeft ? "Tus partidas que aún están en " + Core.OldDir(inst) + " no se tocan." : "Tus partidas, estadísticas y mods ya están en " + Core.HomeDir(inst) + " y no se tocan.");
            if (!Confirm(offered ? "Restos de LarpCity" : "Borrar los restos de LarpCity", text, "Borrar", offered ? "Ahora no (en Ajustes)" : "Cancelar")) { if (page == "ajustes") ShowPage(page); return; }
            SetBusy(true);
            try
            {
                await Task.Run(() => Core.DeleteLeftovers(inst, Status));
                Core.Log("Restos de LarpCity borrados: " + Analysis.SizeText(leftoverBytes) + " libres.");
                Info("Hecho", "He borrado lo que dejó LarpCity. Tienes " + Analysis.SizeText(leftoverBytes) + " más libres.");
                leftoverBytes = 0;
            }
            catch (Exception e) { Core.Log("Restos de LarpCity: " + e.Message); Info("No he podido borrarlo todo", e.Message); leftoverBytes = -1; }
            finally { SetBusy(false); if (page == "ajustes") ShowPage(page); }
        }

        // ---------- NVIDIA ----------
        // El perfil del driver de NVIDIA para vodka.exe (vodka.exe nvprofile): sin él, el juego puede cerrarse con 0x887A0005.
        async Task RefreshNvidia()
        {
            if (hw.Gpu == null || hw.Gpu.Vendor != "nvidia" || !Core.IsInstalled(cfg.InstallDir)) return;
            string inst = cfg.InstallDir;
            nvState = await Task.Run(() => Core.NvProfileState(inst));
            if (nvState >= 0) Core.Log("Ajuste NVIDIA (perfil de vodka.exe): " + (nvState == 1 ? "puesto" : "falta"));
            if (page == "inicio" || page == "ajustes") ShowPage(page);
        }

        async Task FixNvidia(bool fromButton)
        {
            if (!Confirm("Ajuste de NVIDIA", "Las gráficas NVIDIA necesitan un ajuste del driver, una sola vez, para que el juego no se cierre con el error 0x887A0005.\n\n"
                + "Lo hace el propio VODKA. Windows te va a pedir permiso de administrador: pulsa «Sí».", "Hacer el ajuste")) return;
            string inst = cfg.InstallDir;
            bool? done;
            try { done = await Task.Run(() => Core.FixNvProfile(inst)); }
            catch (Exception e) { Info("No se ha podido hacer el ajuste", e.Message); return; }
            if (done == null) { Core.Log("Ajuste NVIDIA cancelado."); if (fromButton) Info("Cancelado", "Puedes hacerlo luego desde Inicio o Ajustes."); return; }
            await RefreshNvidia();
            if (done == true && nvState != 0) Info("Ajuste hecho", "El driver de NVIDIA ya tiene el ajuste para VODKA.");
            else Info("El ajuste no se ha guardado", "Prueba otra vez o actualiza el driver de NVIDIA.");
        }

        async Task EnableHags()
        {
            int? code;
            try { code = await Task.Run(() => Core.EnableHags()); }
            catch (Exception e) { Info("No se ha podido activar", e.Message); return; }
            if (code == null) { Core.Log("Programación de GPU acelerada: cancelado."); return; }
            if (code != 0) { Info("No se ha podido activar", "Windows devolvió el código " + code + "."); return; }
            Core.Log("Programación de GPU acelerada por hardware: activada; vale al reiniciar.");
            hw.Hags = 2;
            Info("Activada", "La programación de GPU acelerada por hardware queda activada. Reinicia el PC antes de jugar para que valga.");
            if (page == "rendimiento") ShowPage(page);
        }

        // ---------- actualizaciones ----------
        async Task<bool> CheckUpdates(bool silent, bool manual)
        {
            if (busy && !manual) return false;
            if (playing) { if (manual) Info("El juego está abierto", "Ciérralo antes de actualizar."); return false; }
            SetBusy(true);
            try
            {
                Status("Buscando actualizaciones de VODKA", -1);
                var rel = await Task.Run(() => Core.FindRelease());
                lastCheck = DateTime.Now;
                string have = Core.InstalledTag(cfg.InstallDir);

                // La versión de la que se volvió atrás no se pone otra vez hasta que salga una más nueva.
                if (cfg.SkipTag != "")
                {
                    if (rel.Tag != have && Core.CompareVersions(rel.Tag, cfg.SkipTag) <= 0)
                    {
                        latestKnown = null;
                        if (manual) Info("Te quedas en la " + have, "Volviste atrás desde la " + cfg.SkipTag + " y todavía no ha salido una más nueva. En Ajustes puedes probar la " + cfg.SkipTag + " otra vez.");
                        return false;
                    }
                    Core.Log("Ya hay una versión más nueva que la " + cfg.SkipTag + ", de la que volviste: la " + rel.Tag + ".");
                    cfg.SkipTag = ""; cfg.Save();
                }

                latestKnown = rel;
                if (rel.Tag == have) { if (manual) Info("Estás al día", "Tienes la última versión de VODKA, la " + have + "."); return false; }
                if (Core.EngineRunning()) { Core.Log("Hay una versión nueva, la " + rel.Tag + ". Se instala cuando cierres el juego."); return false; }

                var impact = Core.UpdateImpact(have, rel.Tag);
                bool crossing = have != "" && Core.IsOriginal(have) && !Core.IsOriginal(rel.Tag);
                string what = (crossing ? "El VODKA original ha cerrado. Lo sigue otra gente con el nombre de Vodka Continued, y Rampa pasa a usar ese.\n\n" : "")
                    + "VODKA " + rel.Tag + ". Tienes " + (have == "" ? "una versión a medio instalar" : "la " + have) + ".\n\n"
                    + ImpactText(impact) + "\n\nAntes copio tus partidas y ajustes" + (crossing ? ", y guardo la " + have + " en tu PC" : "") + ". Si te va peor, en Ajustes puedes volver a la " + (have == "" ? "anterior" : have) + ".";
                if (manual)
                {
                    if (!Confirm("Hay una versión nueva", what, "Actualizar")) return false;
                }
                else if (impact != ShaderImpact.None)
                {
                    // Actualizar solo, pero sin que te toque esperar a los gráficos sin haberlo elegido.
                    if (declinedTag == rel.Tag) return false;
                    if (!Confirm("Hay una versión nueva", what, "Actualizar", "Ahora no"))
                    {
                        declinedTag = rel.Tag;
                        Core.Log("La " + rel.Tag + " queda para luego.");
                        return false;
                    }
                }

                Core.Log("Actualizando de " + (have == "" ? "?" : have) + " a " + rel.Tag + " (gráficos: " + impact + ")");
                string inst = cfg.InstallDir;
                await Task.Run(() => Core.Install(rel, inst, Status));
                if (have != "" && have != rel.Tag) { cfg.PrevTag = have; cfg.Save(); }
                RefreshSide();
                if (impact == ShaderImpact.Rebuild)
                    Info("VODKA actualizado a la " + rel.Tag, "Esta versión vuelve a preparar parte de los gráficos: la próxima vez tardará más en arrancar. Es normal; el launcher te enseña el progreso.");
                else if (!silent || manual) Info("VODKA actualizado", "Ya tienes la " + rel.Tag + "." + (impact == ShaderImpact.None ? " No hace falta volver a preparar los gráficos." : ""));
                else Core.Log("VODKA actualizado a la " + rel.Tag + " sin volver a preparar los gráficos.");
                return true;
            }
            catch (Exception ex)
            {
                Core.Log("No se pudo comprobar o instalar la actualización: " + ex.Message);
                if (manual) Info("No se ha podido actualizar", ex.Message);
                return false;
            }
            finally
            {
                SetBusy(false);
                if (page == "inicio" || page == "ajustes") ShowPage(page);
            }
        }

        // Copia a mano de todas las partidas, ajustes, controles y logros (Ajustes, Copias de seguridad).
        async Task CopyNow()
        {
            if (busy) return;
            if (playing || Core.EngineRunning()) { Info("El juego está abierto", "Ciérralo antes de hacer la copia, para que no quede un guardado a medias."); return; }
            string inst = cfg.InstallDir;
            SetBusy(true);
            try
            {
                Status("Copiando tus partidas y ajustes", -1);
                string zip = await Task.Run(() => Saves.SafetyCopy(inst, "a-mano"));
                if (zip == null) Info("No hay nada que copiar", "Todavía no tienes partidas ni ajustes.");
                else Info("Copia hecha", "Está comprobada y guardada en:\n\n" + zip);
            }
            catch (Exception ex) { Core.Log("No se pudo hacer la copia: " + ex.Message); Info("No se ha podido hacer la copia", ex.Message); }
            finally { SetBusy(false); if (page == "ajustes") ShowPage(page); }
        }

        static string ImpactText(ShaderImpact impact)
        {
            switch (impact)
            {
                case ShaderImpact.None: return "Según sus notas, no vuelve a preparar los gráficos.";
                case ShaderImpact.Rebuild: return "Según sus notas, vuelve a preparar parte de los gráficos: el primer arranque tardará más.";
                default: return "Sus notas no dicen si vuelve a preparar los gráficos: puede que el primer arranque tarde.";
            }
        }

        // Volver a la versión de VODKA que había antes de la última actualización.
        async Task RollBack()
        {
            string have = Core.InstalledTag(cfg.InstallDir), prev = cfg.PrevTag;
            if (busy || prev == "" || prev == have) return;
            if (playing || Core.EngineRunning()) { Info("El juego está abierto", "Ciérralo antes de cambiar de versión."); return; }
            if (!Confirm("Volver a la " + prev, "Vuelvo a poner VODKA " + prev + ". La " + have + " no se volverá a instalar sola hasta que salga una más nueva.\n\n"
                + "Tus partidas y ajustes no se tocan. " + ImpactText(Core.UpdateImpact(have, prev)), "Volver a la " + prev, "Cancelar")) return;
            SetBusy(true);
            try
            {
                Status("Buscando la " + prev, -1);
                var rel = await Task.Run(() => Core.FindReleaseByTag(prev, cfg.InstallDir));
                if (rel == null) throw new Exception("La " + prev + " ya no se puede descargar.");
                string inst = cfg.InstallDir;
                await Task.Run(() => Core.Install(rel, inst, Status));
                cfg.SkipTag = have; cfg.PrevTag = ""; cfg.Save();
                latestKnown = null;
                Core.Log("Vuelta atrás: de " + have + " a " + prev + ". La " + have + " no se reinstala hasta que salga una más nueva.");
                RefreshSide();
                Info("Has vuelto a la " + prev, "La " + have + " no se volverá a instalar sola. Cuando salga una versión más nueva, sí.");
            }
            catch (Exception ex)
            {
                Core.Log("No se pudo volver a la " + prev + ": " + ex.Message);
                Info("No se ha podido volver a la " + prev, ex.Message);
            }
            finally
            {
                SetBusy(false);
                if (page == "inicio" || page == "ajustes") ShowPage(page);
            }
        }

        // Poner una versión concreta de VODKA, elegida en Ajustes. Si es anterior a la más reciente, esa más reciente (y las
        // que haya hasta ella) no se instala sola: como al volver atrás, hasta que salga una más nueva.
        async Task InstallVersion(string tag)
        {
            string have = Core.InstalledTag(cfg.InstallDir);
            if (busy || tag == have) { if (page == "ajustes") ShowPage(page); return; }
            if (playing || Core.EngineRunning()) { Info("El juego está abierto", "Ciérralo antes de cambiar de versión."); ShowPage(page); return; }
            var newest = Core.KnownReleases.Where(r => !r.Pre).OrderByDescending(r => Core.VersionKey(r.Tag), Core.VersionComparer).FirstOrDefault();
            bool older = newest != null && Core.CompareVersions(tag, newest.Tag) < 0;
            string text = "Pongo VODKA " + tag + " en lugar de la " + (have == "" ? "que tienes" : have) + ".\n\n"
                + (older ? "Como no es la más reciente (la " + newest.Tag + "), no se actualizará sola hasta que salga una más nueva. En Ajustes puedes volver a la que quieras.\n\n" : "")
                + "Tus partidas y ajustes no se tocan. " + ImpactText(Core.UpdateImpact(have, tag));
            if (!Confirm("Poner la " + tag, text, "Poner la " + tag, "Cancelar")) { ShowPage(page); return; }
            SetBusy(true);
            try
            {
                Status("Buscando la " + tag, -1);
                var rel = await Task.Run(() => Core.FindReleaseByTag(tag, cfg.InstallDir));
                if (rel == null) throw new Exception("La " + tag + " ya no se puede descargar.");
                string inst = cfg.InstallDir;
                await Task.Run(() => Core.Install(rel, inst, Status));
                if (have != "") cfg.PrevTag = have;
                cfg.SkipTag = older ? newest.Tag : "";
                cfg.Save();
                latestKnown = older ? null : rel;
                Core.Log("Versión elegida a mano: de " + (have == "" ? "?" : have) + " a " + tag + (older ? ". No se actualiza sola hasta que salga una más nueva que la " + newest.Tag + "." : "."));
                RefreshSide();
                Info("Ya tienes la " + tag, older ? "No se actualizará sola hasta que salga una versión más nueva que la " + newest.Tag + "." : "Es la más reciente.");
            }
            catch (Exception ex)
            {
                Core.Log("No se pudo poner la " + tag + ": " + ex.Message);
                Info("No se ha podido poner la " + tag, ex.Message);
            }
            finally
            {
                SetBusy(false);
                if (page == "inicio" || page == "ajustes") ShowPage(page);
            }
        }

        // Volver a poner la versión que hay (por si falta o se ha estropeado algún archivo). No toca partidas ni gráficos ya preparados.
        async Task RepairEngine()
        {
            if (busy) return;
            if (playing || Core.EngineRunning()) { Info("El juego está abierto", "Ciérralo antes de reparar VODKA."); return; }
            string have = Core.InstalledTag(cfg.InstallDir);
            SetBusy(true);
            try
            {
                Status("Buscando VODKA " + (have == "" ? "" : have), -1);
                var rel = have == "" ? await Task.Run(() => Core.FindRelease()) : await Task.Run(() => Core.FindReleaseByTag(have, cfg.InstallDir));
                if (rel == null) throw new Exception("La " + have + " ya no se puede descargar. Pulsa «Buscar ahora» para poner la última.");
                string inst = cfg.InstallDir;
                await Task.Run(() => Core.Install(rel, inst, Status));
                RefreshSide();
                Info("VODKA reparado", "He vuelto a poner VODKA " + rel.Tag + " y sus componentes. Tus partidas y gráficos ya preparados siguen igual.");
            }
            catch (Exception ex) { Core.Log("No se pudo reparar VODKA: " + ex.Message); Info("No se ha podido reparar", ex.Message); }
            finally { SetBusy(false); if (page == "inicio" || page == "ajustes") ShowPage(page); }
        }

        // Quitar el «no la vuelvas a poner» de una versión de la que se volvió atrás, e instalarla.
        async Task RetrySkipped()
        {
            if (busy) return;
            Core.Log("Probar otra vez la " + cfg.SkipTag + ".");
            cfg.SkipTag = ""; cfg.Save();
            await CheckUpdates(false, true);
        }

        // ---------- jugar ----------
        async Task Play()
        {
            if (busy && !playing) return;
            if (playing) { StopGame(); return; }
            if (Core.EngineRunning()) { Info("El juego ya está abierto", "Búscalo en la barra de tareas."); return; }
            if (!File.Exists(System.IO.Path.Combine(cfg.GameDir, Core.GameExe)))
            {
                Info("No encuentro el juego", cfg.GameDir + "\n\nEn Ajustes, pulsa «Cambiar carpetas» y elige la carpeta del juego.");
                return;
            }
            if (!Core.IsInstalled(cfg.InstallDir)) { ShowPage("setup"); return; }
            if (hw.Gpu != null && !hw.Class.Supported
                && !Confirm("Tu gráfica no es compatible", "Tu " + hw.Gpu.Name + " no sirve para VODKA: " + hw.Class.Why + ".\n\nPuedes probar igualmente, pero lo normal es que no arranque.", "Probar igualmente", "Cancelar")) return;
            if (!Core.HasVcRuntime() && !AskVcRuntime()) return;

            if (cfg.AutoUpdate && (DateTime.Now - lastCheck).TotalMinutes > 30) await CheckUpdates(true, false);

            string inst = cfg.InstallDir;
            if (hw.Gpu != null && hw.Gpu.Vendor == "nvidia" && nvState == 0) await FixNvidia(false);

            string setId = cfg.SaveSet;
            try { await Task.Run(() => Saves.Activate(inst, setId)); }
            catch (Exception e)
            {
                Core.Log("Partidas: " + e.Message);
                Info("No he podido poner la partida elegida", e.Message + "\n\nNo se ha tocado nada. Hay copia de seguridad en Rampa\\partidas\\_copias.");
                return;
            }

            // Mods: poner los activos y quitar los demás.
            try
            {
                var modWarn = await Task.Run(() => Mods.Apply(inst));
                var active = Mods.Active(inst);
                if (active.Count > 0) Core.Log("Mods activos: " + string.Join(", ", active.Select(m => m.Name)));
                if (modWarn.Count > 0)
                {
                    foreach (var w in modWarn) Core.Log("Mods: " + w);
                    if (!Confirm("Aviso sobre los mods", string.Join("\n\n", modWarn), "Jugar igualmente", "Cancelar")) return;
                }
            }
            catch (Exception e)
            {
                Core.Log("Mods: " + e.Message);
                if (!Confirm("No he podido preparar los mods", e.Message, "Jugar sin tocar los mods", "Cancelar")) return;
            }

            // Con 8 GB o menos, lo que ocupan otros programas en la gráfica le falta al juego: queda en el registro, y con
            // 6 GB, que es donde más se nota (parpadeo de texturas), se avisa antes de jugar.
            if (hw.Gpu != null && hw.Gpu.VramGb > 0 && hw.Gpu.VramGb <= 8.5)
            {
                var users = await Task.Run(() => Hardware.VramUsers(hw.Gpu));
                if (users.Count > 0) Core.Log("Memoria de la gráfica en otros programas: " + string.Join(", ", users.Take(8).Select(u => u.Key + " " + u.Value + " MB")));
                var va = hw.SmallVram ? Analysis.VramUsersAdvice(hw, users) : null;
                if (va != null && !Confirm(va.Title, va.Detail + "\n\nPuedes cerrarlos ahora y pulsar Jugar otra vez.", "Jugar igualmente", "Cancelar")) return;
            }

            string cache = Core.CacheDir(inst);
            bool firstBuild = !Directory.Exists(cache) || !Directory.EnumerateFileSystemEntries(cache).Any();
            if (firstBuild)
                Info("La primera vez tarda", "El juego prepara los gráficos antes de dejarte jugar: entre 10 y 60 minutos según el PC. Aquí verás el progreso.\n\n"
                    + "Mientras tanto el teclado y el mando no responden: es normal. Si lo cierras a medias no se pierde lo ya preparado.\n\nCuando termine, pulsa Intro (o A en el mando) en la pantalla gris.");

            bool seriesS = cfg.Console != "x";
            Core.Log("Arrancando como Xbox Series " + (seriesS ? "S" : "X"));
            DateTime started = DateTime.Now;
            SettingsMigration.Run(cfg);
            var extras = new Dictionary<string, string>(cfg.Env);
            string game = cfg.GameDir, res = cfg.Resolution, mem = cfg.Memory == "auto" ? Analysis.AutoMemory(hw) : cfg.Memory;
            try { launch = await Task.Run(() => Core.StartGame(inst, game, seriesS, cfg.Intro, res, mem, extras)); }
            catch (Exception ex) { Info("No se ha podido arrancar", ex.Message); return; }

            killedByUser = false;
            playing = true;
            live = new Analysis.SessionParser();
            SetBusy(true);
            Status(firstBuild ? "Jugando. Preparando los gráficos por primera vez." : "Jugando.", -1);
            if (!cfg.FirstPlayDone) { cfg.FirstPlayDone = true; cfg.Save(); }
            if (page == "inicio") ShowPage("inicio");
            var playSet = Saves.Find(inst, setId);
            playSetId = playSet != null ? playSet.Id : null;
            playSetCreated = playSet != null ? playSet.Created : DateTime.MinValue;
            peekTicks = 0;
            liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            liveTimer.Tick += (s, e) => PollLive();
            liveTimer.Start();

            var proc = launch.Proc;
            await Task.Run(() => proc.WaitForExit());
            int code = proc.ExitCode;
            await Task.Run(() => launch.Finish());
            proc.Dispose();
            liveTimer.Stop();

            playing = false;
            SetBusy(false);
            Core.Log("El juego se ha cerrado (código " + code + ").");
            cfg.LastExit = killedByUser ? 0 : code;
            cfg.LastExitAt = DateTime.Now.ToString("s");
            cfg.Save();
            try { await Task.Run(() => Saves.SyncBack(inst)); }
            catch (Exception e) { Core.Log("Partidas: no pude copiar el progreso a su partida: " + e.Message + " (sigue en Rampa\\data)"); }
            LoadLastSession();
            RecordPlay(started, code, setId);
            var newTrophies = (await RefreshStats() ?? new StatsData()).NewlyUnlocked;
            ShowPage(page == "setup" ? "inicio" : page);

            if (code != 0 && !killedByUser)
            {
                string advice = code == 1 ? "No se ha podido arrancar. El motivo está en el registro (Ajustes, Ver registro)." : Core.ExitAdvice(code, hw.Gpu);
                if (Confirm("El juego se ha cerrado", advice + "\n\n¿Creo un informe de errores para pedir ayuda?", "Crear informe", "No")) await ZipLogs();
            }
            else
            {
                string msg = lastSession != null && lastSession.HasPlay ? "Partida terminada: " + lastSession.AvgFps.ToString("0") + " fps de media." : "";
                if (newTrophies.Count > 0)
                    msg += (msg == "" ? "" : " ") + (newTrophies.Count == 1 ? "Trofeo nuevo: " : "Trofeos nuevos: ") + string.Join(", ", newTrophies.Select(t => t.Name)) + ". Míralo en Estadísticas.";
                else if (msg != "") msg += " Mira Rendimiento para ver si conviene cambiar algo.";
                if (msg != "") Status(msg, 0);
            }
            if (cfg.AutoUpdate && latestKnown != null && latestKnown.Tag != Core.InstalledTag(cfg.InstallDir)) await CheckUpdates(true, false);
        }

        void PollLive()
        {
            if (launch == null || live == null) return;
            try { live.FeedFile(launch.Detail); } catch { return; }   // las líneas de fps y de preparar gráficos van ahí; al cerrar se juntan al play.log
            var s = live.S;
            var prog = Analysis.CompileProgress(s);
            if (prog != null)
                Status(string.Format(SaveSet.Es, "Preparando los gráficos: {0:N0} de {1:N0}. El teclado y el mando vuelven al terminar.", prog.Item1, prog.Item2),
                    prog.Item2 > 0 ? (int)(prog.Item1 * 100L / prog.Item2) : -1);
            else if (s.Samples.Count > 0)
            {
                var x = s.Samples[s.Samples.Count - 1];
                Status(string.Format(SaveSet.Es, "Jugando: {0:0} fps{1}, memoria de vídeo {2} de {3}.", x.Fps, x.Busy >= 0 ? ", gráfica al " + x.Busy + " %" : "", Analysis.Mb(x.VramUsed), Analysis.Mb(x.VramBudget)), -1);
            }
            UpdateHomeLive();
            PeekSaves();
        }

        void StopGame()
        {
            if (!Confirm("Cerrar el juego", "Lo que no hayas guardado se pierde. Lo normal es salir desde el menú del juego.\n\nSi está preparando los gráficos, lo ya preparado se queda.", "Cerrar el juego", "Seguir jugando")) return;
            killedByUser = true;
            foreach (var p in Core.EngineProcesses()) { try { p.Kill(); } catch { } }
        }

        // ---------- partidas ----------
        void PrepareSaves()
        {
            string inst = cfg.InstallDir;
            if (!Core.IsInstalled(inst)) return;
            try
            {
                if (!Core.EngineRunning()) Saves.SyncBack(inst);
                Saves.EnsureLibrary(inst);
            }
            catch (Exception e) { Core.Log("Partidas: " + e.Message); }
            var sets = Saves.List(inst);
            var s = sets.FirstOrDefault(x => x.Id == cfg.SaveSet) ?? sets.FirstOrDefault(x => x.Id == Saves.ActiveId(inst)) ?? sets.FirstOrDefault();
            if (s != null && s.Id != cfg.SaveSet) { cfg.SaveSet = s.Id; cfg.Save(); }
        }

        SaveSet CurrentSet() { return Saves.Find(cfg.InstallDir, cfg.SaveSet); }

        // ---------- utilidades ----------
        void OpenFolder(string path)
        {
            try { Directory.CreateDirectory(path); Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception e) { Info("No se ha podido abrir", e.Message); }
        }

        void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception e) { Info("No se ha podido abrir", e.Message); }
        }

        // Un .zip con lo que hace falta para pedir ayuda: el registro del juego, el del launcher y los ajustes (sin partidas).
        async Task ZipLogs()
        {
            string inst = cfg.InstallDir, logs = Core.LogsDir(inst);
            Status("Creando el informe de errores", -1);
            string zip = System.IO.Path.Combine(logs, "informe-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".zip");
            string error = await Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(logs);
                    var files = new List<KeyValuePair<string, string>>
                    {
                        new KeyValuePair<string, string>(System.IO.Path.Combine(logs, "play.log"), "play.log"),
                        new KeyValuePair<string, string>(logFile, "LarpLauncher.log"),
                        new KeyValuePair<string, string>(System.IO.Path.Combine(Core.DataDir(inst), Saves.TitleId, "settings.ini"), "settings.ini"),
                    };
                    var hwText = new StringBuilder();
                    hwText.AppendLine("Rampa " + Core.OwnVersion + ", VODKA " + Core.InstalledTag(inst));
                    foreach (var g in hw.Gpus) hwText.AppendLine("Gráfica: " + g.Name + " (" + g.VramText + ", driver " + g.DriverText + ")");
                    hwText.AppendLine("Procesador: " + hw.CpuName + ", RAM " + Analysis.Gb(hw.RamGb));
                    hwText.AppendLine("Consola: Series " + (cfg.Console == "x" ? "X" : "S") + ", " + Catalog.TargetFps(cfg) + " fps, resolución " + Profiles.ShortRes(cfg.Resolution) + ", memoria " + cfg.Memory);
                    using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                    {
                        foreach (var f in files)
                        {
                            if (!File.Exists(f.Key)) continue;
                            var e = z.CreateEntry(f.Value);
                            using (var src = new FileStream(f.Key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (var dst = e.Open()) src.CopyTo(dst);
                        }
                        using (var w = new StreamWriter(z.CreateEntry("pc.txt").Open(), new UTF8Encoding(false))) w.Write(hwText.ToString());
                    }
                    return null;
                }
                catch (Exception e) { return e.Message; }
            });
            Status("", 0);
            if (error != null) { Info("No he podido crear el informe", error); return; }
            Core.Log("Informe de errores: " + zip);
            Info("Informe creado", "He creado " + System.IO.Path.GetFileName(zip) + " en la carpeta «logs». Te la abro ahora.\n\n"
                + "Lleva el registro del juego y del launcher, los ajustes gráficos y qué PC tienes; no lleva partidas. Antes de compartirlo, mira que no haya datos personales. "
                + "Se puede adjuntar en " + Core.EngineIssues);
            OpenFolder(logs);
        }
    }
}
