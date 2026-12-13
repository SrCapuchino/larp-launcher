// Página de Estadísticas: tiempo jugado, misiones, fotos y la vitrina de trofeos. Los datos salen de Stats.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace LarpLauncher
{
    partial class MainWindow
    {
        StatsData stats;
        DateTime statsAt = DateTime.MinValue;
        bool statsBusy;
        int unseenTrophies;
        Ellipse statsDot;
        string missionsSet;

        static readonly Dictionary<string, string> GroupIcon = new Dictionary<string, string>
        {
            { "Tiempo", "M9,2.5 A6.5,6.5 0 1 1 8.99,2.5 M9,5.6 V9 L11.6,10.6" },
            { "Historia", "M4.5,16 V2.5 M4.5,3 H14 L12,6.25 L14,9.5 H4.5" },
            { "Fotos", "M2.5,6 H5.5 L7,4 H11 L12.5,6 H15.5 V14.5 H2.5 Z M9,7.7 A2.5,2.5 0 1 1 8.99,7.7" },
            { "Técnica", "M2.5,14 A6.5,6.5 0 1 1 15.5,14 M9,14 L12,8.5" },
            { Stats.GameGroup, "M5.5,2.5 H12.5 V7 A3.5,3.5 0 0 1 5.5,7 Z M5.5,4 H3 A2.6,2.6 0 0 0 5.8,7.8 M12.5,4 H15 A2.6,2.6 0 0 1 12.2,7.8 M9,10.5 V13.5 M6,15.5 H12" },
        };

        int ModsUsed(string inst)
        {
            // Cuenta solo si el mod llegó a cargarse en el juego (su registro lo dice), no por haberlo instalado.
            try { string tail; return Mods.Catalog(inst).Mods.Count(m => Mods.LoadedOk(inst, m, out tail) == true); }
            catch { return 0; }
        }

        // Pone al día las estadísticas en segundo plano (lee archivos pequeños; con el juego abierto no toca nada suyo).
        async Task<StatsData> RefreshStats()
        {
            if (statsBusy || !Core.IsInstalled(cfg.InstallDir)) return null;
            statsBusy = true;
            string inst = cfg.InstallDir;
            bool write = !Capturing;
            var last = lastSession;
            try
            {
                var d = await Task.Run(() => Stats.Refresh(inst, logFile, write, last, () => ModsUsed(inst)));
                stats = d;
                statsAt = DateTime.Now;
                if (d.NewlyUnlocked.Count > 0)
                {
                    unseenTrophies += d.NewlyUnlocked.Count;
                    foreach (var t in d.NewlyUnlocked) Core.Log("Trofeo conseguido: " + t.Name + " (" + t.Desc + ")");
                }
                UpdateStatsDot();
                if (page == "estadisticas") ShowPage("estadisticas");
                return d;
            }
            catch (Exception e) { Core.Log("Estadísticas: " + e.Message); return stats; }
            finally { statsBusy = false; }
        }

        // Apunta la sesión que acaba de terminar, con lo que dice el play.log si es de esta misma sesión.
        void RecordPlay(DateTime started, int code, string setId)
        {
            var set = Saves.Find(cfg.InstallDir, setId);
            double target = Catalog.TargetFps(cfg);
            var r = new PlayRecord { Start = started, End = DateTime.Now, Exit = code, Killed = killedByUser, SetId = setId ?? "", SetName = set != null ? set.Name : "", Target = target };
            var s = lastSession;
            if (s != null && s.Start != DateTime.MinValue && s.Start >= started.ToUniversalTime().AddMinutes(-2))
            {
                r.AvgFps = s.AvgFps; r.LowFps = s.LowFps;
                r.PlaySec = (int)s.PlayTime.TotalSeconds;
                r.Compiled = s.CompileDone || s.HasPlay;
            }
            try { Stats.Record(cfg.InstallDir, logFile, r); }
            catch (Exception e) { Core.Log("Estadísticas: no pude apuntar la sesión: " + e.Message); }
        }

        // Mientras se juega (lo llama PollLive cada 3 s): una vez por minuto mira las cabeceras de los guardados.
        int peekTicks;
        bool peeking;
        string playSetId;
        DateTime playSetCreated;

        void PeekSaves()
        {
            if (++peekTicks < 20 || peeking || playSetId == null) return;
            peekTicks = 0;
            peeking = true;
            string inst = cfg.InstallDir, id = playSetId;
            DateTime created = playSetCreated;
            Task.Run(() =>
            {
                try { int n = Stats.NoteSaves(inst, id, created); if (n > 0) Core.Log("Estadísticas: " + n + (n == 1 ? " misión nueva" : " misiones nuevas") + " en los guardados."); }
                catch (Exception e) { Core.Log("Estadísticas: " + e.Message); }
                finally { peeking = false; }
            });
        }

        void UpdateStatsDot()
        {
            if (statsDot != null) statsDot.Visibility = unseenTrophies > 0 && page != "estadisticas" ? Visibility.Visible : Visibility.Collapsed;
        }

        // ================================================================ ESTADÍSTICAS
        FrameworkElement StatsPage()
        {
            if (stats == null)
            {
                try { stats = Stats.Refresh(cfg.InstallDir, logFile, !Capturing, lastSession, () => ModsUsed(cfg.InstallDir)); statsAt = DateTime.Now; }
                catch (Exception e) { Core.Log("Estadísticas: " + e.Message); stats = new StatsData(); }
            }
            else if (!playing && !statsBusy && !Capturing && (DateTime.Now - statsAt).TotalSeconds > 20)
                Dispatcher.BeginInvoke(new Action(async () => await RefreshStats()));
            unseenTrophies = 0;
            UpdateStatsDot();

            var d = stats;
            var body = new StackPanel();

            // Cifras.
            int done = d.Trophies.Count(t => t.Done);
            var figs = new UniformGrid { Rows = 1 };
            figs.Children.Add(Figure(d.Plays.Count == 0 ? "0 h" : Stats.Duration(d.Total), "jugadas en total"));
            figs.Children.Add(Figure(d.Plays.Count.ToString(), d.Plays.Count == 1 ? "sesión" : "sesiones"));
            figs.Children.Add(Figure(d.OwnMissionCount.ToString(), "misiones alcanzadas"));
            figs.Children.Add(Figure(d.Photos.Count.ToString(), d.Photos.Count == 1 ? "foto" : "fotos"));
            figs.Children.Add(Figure(done + " de " + d.Trophies.Count, "trofeos"));
            body.Children.Add(Gui.Card(figs));

            // Tiempo: por día y por partida.
            body.Children.Add(Gui.Gap(Columns(16, Gui.Card(TimeByDay(d), "Horas por día"), Gui.Card(TimeBySet(d), "Por partida")), 0, 16, 0, 0));

            // Misiones y fotos.
            body.Children.Add(Gui.Gap(Columns(16, Gui.Card(MissionsBlock(d), "Misiones"), Gui.Card(PhotosBlock(d), "Fotos")), 0, 16, 0, 0));

            // Vitrina.
            var head = Gui.H(Gui.T("Vitrina", "H2"));
            body.Children.Add(Gui.Gap(head, 2, 30, 0, 4));
            body.Children.Add(Gui.Gap(Gui.T("Trofeos del launcher, no de Xbox: salen de lo que el launcher ve de tus partidas. " + done + " de " + d.Trophies.Count + " conseguidos.", "Small", 13), 2, 0, 0, 10));
            var bar = new ProgressBar { Style = Gui.S("Thin"), Minimum = 0, Maximum = Math.Max(1, d.Trophies.Count), Value = done, Margin = new Thickness(2, 0, 2, 8), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, Width = 420 };
            body.Children.Add(bar);
            foreach (var g in d.Trophies.GroupBy(t => t.Group))
            {
                body.Children.Add(Gui.Gap(Colored(g.Key, "Mist", "H3", 14), 2, 18, 0, 10));
                var grid = new UniformGrid { Columns = 3 };
                foreach (var t in g.OrderByDescending(t => t.Done).ThenByDescending(t => t.Ratio)) grid.Children.Add(TrophyTile(t));
                body.Children.Add(grid);
            }

            // Los logros del juego, si está el mod «Logros».
            body.Children.Add(Gui.Gap(Gui.H(Gui.T(Stats.GameGroup, "H2")), 2, 30, 0, 4));
            var ga = d.GameAchievements;
            if (ga.Count == 0)
                body.Children.Add(Gui.Gap(Gui.T("Los logros del propio juego se ven aquí con el mod «Logros»: actívalo en la pestaña Mods.", "Small", 13), 2, 0, 0, 10));
            else
            {
                int gotGame = ga.Count(t => t.Done);
                body.Children.Add(Gui.Gap(Gui.T("Los que el juego te da, apuntados por el mod «Logros» mientras juegas. " + gotGame + " de " + ga.Count + " conseguidos."
                    + (gotGame == 0 ? " Los que ya tenías aparecen después de cargar una partida con el mod puesto." : ""), "Small", 13), 2, 0, 0, 10));
                body.Children.Add(new ProgressBar { Style = Gui.S("Thin"), Minimum = 0, Maximum = ga.Count, Value = gotGame, Margin = new Thickness(2, 0, 2, 18), Width = 420, HorizontalAlignment = HorizontalAlignment.Left });
                var grid = new UniformGrid { Columns = 3 };
                foreach (var t in ga.OrderByDescending(t => t.Done).ThenByDescending(t => t.Got).ThenByDescending(t => t.Ratio)) grid.Children.Add(TrophyTile(t));
                body.Children.Add(grid);
            }

            return Page("Estadísticas", "Lo que llevas jugado según lo que ve el launcher. Se calcula con el juego cerrado, así que no le quita rendimiento.", body);
        }

        // ---------- tiempo ----------
        FrameworkElement TimeByDay(StatsData d)
        {
            const int Days = 21;
            var today = DateTime.Today;
            var hours = new double[Days];
            foreach (var p in d.Plays)
            {
                int i = Days - 1 - (int)(today - p.Start.Date).TotalDays;
                if (i >= 0 && i < Days) hours[i] += p.Length.TotalHours;
            }
            var p2 = new StackPanel();
            if (d.Plays.Count == 0)
            {
                p2.Children.Add(Gui.T("Cuando juegues, aquí verás cuánto juegas cada día.", "Small", 13));
                return p2;
            }
            p2.Children.Add(new DayBars { Hours = hours, First = today.AddDays(1 - Days), Height = 132 });

            var withFps = d.Plays.Where(x => x.AvgFps > 0 && x.PlaySec >= 120).ToList();
            var parts = new List<string>();
            var longest = d.Plays.OrderByDescending(x => x.Length).First();
            parts.Add("La sesión más larga: " + Stats.Duration(longest.Length) + ", el " + longest.Start.ToString("d 'de' MMMM", SaveSet.Es) + ".");
            if (withFps.Count > 0) parts.Add("De media, " + withFps.Average(x => x.AvgFps).ToString("0") + " fps en " + (withFps.Count == 1 ? "la sesión medida" : "las " + withFps.Count + " sesiones medidas") + ".");
            int crashes = d.Crashes;
            parts.Add(crashes == 0 ? "El juego no se ha cerrado solo ninguna vez." : crashes == 1 ? "El juego se ha cerrado solo 1 vez." : "El juego se ha cerrado solo " + crashes + " veces.");
            var t = Gui.T(string.Join(" ", parts), "Small", 12.5);
            t.Margin = new Thickness(0, 12, 0, 0);
            p2.Children.Add(t);
            return p2;
        }

        FrameworkElement TimeBySet(StatsData d)
        {
            var p = new StackPanel();
            var rows = d.Plays.GroupBy(x => x.SetId != "" ? x.SetId : "?" + x.SetName)
                .Select(g => new { Name = g.Last().SetName != "" ? g.Last().SetName : "Sin saber cuál", Time = TimeSpan.FromTicks(g.Sum(x => x.Length.Ticks)), Count = g.Count(), Last = g.Max(x => x.End), Id = g.Key })
                .OrderByDescending(x => x.Last).ToList();
            if (rows.Count == 0) { p.Children.Add(Gui.T("Todavía no hay sesiones apuntadas.", "Small", 13)); return p; }
            double max = rows.Max(r => r.Time.TotalHours);
            foreach (var r in rows.Take(6))
            {
                var name = new TextBlock { Text = r.Name, Foreground = Gui.B("Foam"), FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
                if (r.Id == cfg.SaveSet) name.FontFamily = Gui.F("Display");
                var line = Row(name, Gui.T(Stats.Duration(r.Time), "Small", 13));
                var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Gui.B("Sodium"), HorizontalAlignment = HorizontalAlignment.Left };
                var track = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 4) };
                track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Gui.B("Line") });
                track.Children.Add(fill);
                double ratio = max > 0 ? r.Time.TotalHours / max : 0;
                track.SizeChanged += (s, e) => fill.Width = Math.Max(4, e.NewSize.Width * ratio);
                var sub = Gui.T((r.Count == 1 ? "1 sesión" : r.Count + " sesiones") + ", la última el " + r.Last.ToString("d 'de' MMMM", SaveSet.Es), "Small", 12);
                p.Children.Add(Gui.Gap(Gui.V(line, track, sub), 0, 0, 0, 14));
            }
            return p;
        }

        // ---------- misiones ----------
        FrameworkElement MissionsBlock(StatsData d)
        {
            var p = new StackPanel();
            var sets = Saves.List(cfg.InstallDir).Where(s => d.Missions.Any(m => m.SetId == s.Id)).ToList();
            if (sets.Count == 0)
            {
                p.Children.Add(Gui.T("Cuando guardes la partida, aquí irán apareciendo las misiones por las que pasas, con su fecha.", "Small", 13));
                p.Children.Add(Gui.Gap(SpeciesNote(), 0, 12, 0, 0));
                return p;
            }
            if (missionsSet == null || !sets.Any(s => s.Id == missionsSet))
                missionsSet = sets.Any(s => s.Id == cfg.SaveSet) ? cfg.SaveSet : sets.Last().Id;
            if (sets.Count > 1)
            {
                var pick = new Picker(sets.Select(s => new Choice(s.Id, s.Name)).ToList()) { Value = missionsSet, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
                pick.Changed += v => { missionsSet = v; ShowPage("estadisticas"); };
                p.Children.Add(pick);
            }
            var mine = d.Missions.Where(m => m.SetId == missionsSet).ToList();
            var own = mine.Where(m => !m.Imported).OrderByDescending(m => m.When).ToList();
            var imported = mine.Where(m => m.Imported).ToList();
            if (own.Count == 0) p.Children.Add(Gui.T("Todavía no has guardado en esta partida.", "Small", 13));
            foreach (var m in own.Take(12))
            {
                var date = Gui.T(m.When.ToString("d MMM, HH:mm", SaveSet.Es), "Small", 12);
                date.Width = 104;
                var title = new TextBlock { Text = m.Title, Foreground = Gui.B("Foam"), FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = m.Title };
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
                DockPanel.SetDock(date, Dock.Left);
                row.Children.Add(date); row.Children.Add(title);
                p.Children.Add(new Border { Child = row, Padding = new Thickness(0, 7, 0, 7), BorderBrush = Gui.B("Line"), BorderThickness = new Thickness(0, 0, 0, 1) });
            }
            if (own.Count > 12) p.Children.Add(Gui.Gap(Gui.T("Y " + (own.Count - 12) + " más antes.", "Small", 12), 0, 8, 0, 0));
            if (imported.Count > 0)
                p.Children.Add(Gui.Gap(Colored(imported.Count == 1 ? "Además, 1 misión venía ya en la partida importada: no cuenta para los trofeos."
                    : "Además, " + imported.Count + " misiones venían ya en la partida importada: no cuentan para los trofeos.", "Dim", "Small", 12), 0, 10, 0, 0));
            p.Children.Add(Gui.Gap(SpeciesNote(), 0, 12, 0, 0));
            return p;
        }

        static TextBlock SpeciesNote()
        {
            var t = Colored("Salen del nombre que el juego pone a cada guardado. El resto del progreso (especies analizadas, coleccionables, porcentaje de la historia) va cifrado dentro del guardado y el launcher no puede leerlo.", "Dim", "Small", 12);
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        // ---------- fotos ----------
        FrameworkElement PhotosBlock(StatsData d)
        {
            var p = new StackPanel();
            if (d.Photos.Count == 0)
            {
                p.Children.Add(Gui.T("Las fotos que hagas con el móvil del juego aparecerán aquí. El launcher guarda una copia de cada una para que no se pierdan.", "Small", 13));
                return p;
            }
            var grid = new UniformGrid { Columns = 2 };
            foreach (var ph in d.Photos.Take(6)) grid.Children.Add(PhotoTile(ph));
            p.Children.Add(grid);
            string more = d.Photos.Count > 6 ? "Las " + d.Photos.Count + " fotos" : d.Photos.Count == 1 ? "La foto" : "Las fotos";
            var t = Gui.T(more + " están copiadas en la carpeta del launcher, aunque el juego las borre.", "Small", 12.5);
            t.Margin = new Thickness(0, 6, 0, 10);
            p.Children.Add(t);
            var open = Gui.Btn("Abrir la carpeta de fotos", "Btn", () => OpenFolder(Stats.PhotoDir(cfg.InstallDir)));
            open.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(open);
            return p;
        }

        FrameworkElement PhotoTile(PhotoFile ph)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 8), Height = 112, Background = Gui.B("Night"), Cursor = Cursors.Hand,
                ToolTip = ph.Taken.ToString("d 'de' MMMM 'de' yyyy, HH:mm", SaveSet.Es) };
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(ph.Path);
                img.DecodePixelWidth = 420;
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                img.Freeze();
                b.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom };
            }
            catch { }
            string path = ph.Path;
            b.MouseLeftButtonUp += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { Info("No se ha podido abrir la foto", ex.Message); }
            };
            return b;
        }

        // ---------- vitrina ----------
        FrameworkElement TrophyTile(Trophy t)
        {
            var medal = new Grid { Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0) };
            medal.Children.Add(new Ellipse
            {
                Fill = t.Done ? Gui.B("Sodium") : Brushes.Transparent,
                Stroke = t.Done ? Gui.B("SodiumHi") : Gui.B("Line"),
                StrokeThickness = t.Done ? 1 : 1.5,
            });
            string icon;
            GroupIcon.TryGetValue(t.Group, out icon);
            if (icon != null)
                medal.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(icon), Width = 18, Height = 18, Stretch = Stretch.None, StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                    Stroke = t.Done ? Gui.B("SodiumInk") : Gui.B("Dim"), LayoutTransform = new ScaleTransform(1.15, 1.15),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });

            var text = new StackPanel();
            var name = Gui.T(t.Name, "H3", 15);
            name.TextWrapping = TextWrapping.Wrap;   // los logros del juego tienen nombres largos
            if (!t.Done) name.Foreground = Gui.B("Mist");
            text.Children.Add(name);
            var desc = Gui.T(t.Desc, "Small", 12.5);
            desc.TextWrapping = TextWrapping.Wrap;
            desc.Margin = new Thickness(0, 3, 0, 8);
            text.Children.Add(desc);
            if (t.Done) text.Children.Add(Colored("Conseguido el " + t.Got.ToString("d 'de' MMMM", SaveSet.Es), "Mint", "Small", 12));
            else if (t.Need > 1 && !(t.Unit == "%" && t.Have <= 0))
            {
                text.Children.Add(new ProgressBar { Style = Gui.S("Thin"), Minimum = 0, Maximum = 1, Value = t.Ratio, Margin = new Thickness(0, 0, 0, 5) });
                text.Children.Add(Colored(t.Unit == "%" ? Amount(t.Have, "") + " %" : Amount(t.Have, "") + " de " + Amount(t.Need, t.Unit), "Dim", "Small", 12));
            }
            else text.Children.Add(Colored("Sin conseguir", "Dim", "Small", 12));

            var g = new DockPanel();
            DockPanel.SetDock(medal, Dock.Left);
            g.Children.Add(medal);
            g.Children.Add(text);
            return new Border { Style = Gui.S("Card"), Child = g, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(18, 16, 18, 16), Opacity = t.Done ? 1 : 0.85 };
        }

        static string Amount(double v, string unit)
        {
            if (unit == "" && v > 0 && v < 100 && v != Math.Floor(v)) return (Math.Floor(v * 10) / 10).ToString("0.#", SaveSet.Es);
            if (unit == "h")
            {
                if (v < 1 && v > 0) return Math.Round(v * 60) + " min";
                return (v >= 10 ? Math.Floor(v).ToString("0") : (Math.Floor(v * 10) / 10).ToString("0.#", SaveSet.Es)) + " h";
            }
            return Math.Floor(v).ToString("0") + (unit != "" ? " " + unit : "");
        }
    }

    // Barras de horas por día: una serie, un color; la etiqueta de cada barra sale al pasar el ratón.
    class DayBars : Grid
    {
        public double[] Hours = new double[0];
        public DateTime First;
        bool built;

        public DayBars() { Loaded += (s, e) => Build(); SizeChanged += (s, e) => { if (built) Layout(); }; }

        readonly List<Border> bars = new List<Border>();
        Canvas plot;
        TextBlock topLabel;
        Border topLine;
        double top;

        void Build()
        {
            if (built) return;
            built = true;
            double max = Hours.Length == 0 ? 0 : Hours.Max();
            top = max <= 1 ? 1 : max <= 2 ? 2 : max <= 4 ? 4 : Math.Ceiling(max / 2) * 2;

            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            plot = new Canvas { ClipToBounds = false };
            Children.Add(plot);

            topLine = new Border { Height = 1, Background = Gui.B("Line"), Opacity = 0.6 };
            topLabel = new TextBlock { Text = top.ToString("0") + " h", FontSize = 11, Foreground = Gui.B("Dim") };
            plot.Children.Add(topLine); plot.Children.Add(topLabel);
            var baseLine = new Border { Height = 1, Background = Gui.B("Line"), VerticalAlignment = VerticalAlignment.Bottom };
            Children.Add(baseLine);

            for (int i = 0; i < Hours.Length; i++)
            {
                var day = First.AddDays(i);
                double h = Hours[i];
                var hit = new Border { Background = Brushes.Transparent, ToolTip = day.ToString("dddd d 'de' MMMM", SaveSet.Es) + ": " + (h <= 0 ? "no jugaste" : Stats.Duration(TimeSpan.FromHours(h))) };
                var bar = new Border { Background = Gui.B(day == DateTime.Today ? "SodiumHi" : "Sodium"), CornerRadius = new CornerRadius(4, 4, 0, 0), IsHitTestVisible = false, Tag = h };
                hit.MouseEnter += (s, e) => bar.Opacity = 0.8;
                hit.MouseLeave += (s, e) => bar.Opacity = 1;
                hit.Tag = bar;
                plot.Children.Add(bar);
                plot.Children.Add(hit);
                bars.Add(hit);
            }

            // Fechas: el primer día, cada semana y hoy.
            var labels = new Grid();
            Grid.SetRow(labels, 1);
            Children.Add(labels);
            for (int i = 0; i < Hours.Length; i++) labels.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < Hours.Length; i += 7)
            {
                var day = First.AddDays(i);
                var t = new TextBlock { Text = day.ToString("d MMM", SaveSet.Es), FontSize = 11, Foreground = Gui.B("Dim"), Margin = new Thickness(0, 5, 0, 0) };
                Grid.SetColumn(t, i); Grid.SetColumnSpan(t, 5);
                labels.Children.Add(t);
            }
            var today = new TextBlock { Text = "hoy", FontSize = 11, Foreground = Gui.B("Dim"), Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(today, Hours.Length - 3); Grid.SetColumnSpan(today, 3);
            labels.Children.Add(today);
            Layout();
        }

        void Layout()
        {
            double w = plot.ActualWidth, h = plot.ActualHeight;
            if (w < 10 || h < 10) { Dispatcher.BeginInvoke(new Action(Layout), System.Windows.Threading.DispatcherPriority.Loaded); return; }
            double slot = w / Math.Max(1, Hours.Length), gap = 2, usable = h - 6;
            topLine.Width = w; Canvas.SetTop(topLine, h - usable);
            Canvas.SetTop(topLabel, h - usable - 15); Canvas.SetLeft(topLabel, 0);
            for (int i = 0; i < bars.Count; i++)
            {
                var hit = bars[i];
                var bar = (Border)hit.Tag;
                double v = (double)bar.Tag;
                double bh = v <= 0 ? 0 : Math.Max(4, v / top * usable);
                double bw = Math.Max(3, Math.Min(22, slot - gap * 2));
                double x = i * slot + (slot - bw) / 2;
                bar.Width = bw; bar.Height = bh;
                Canvas.SetLeft(bar, x); Canvas.SetTop(bar, h - bh);
                hit.Width = slot; hit.Height = h;
                Canvas.SetLeft(hit, i * slot); Canvas.SetTop(hit, 0);
            }
        }
    }
}
