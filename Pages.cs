// Las páginas de la ventana principal. Cada una se construye entera al mostrarla (son pocas y baratas).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LarpLauncher
{
    partial class MainWindow
    {
        TextBlock homeLive;
        TextBox logView;
        readonly HashSet<string> appliedAdvice = new HashSet<string>();
        string setupInst, setupGame;

        // ---------- piezas comunes ----------
        // Cabecera de página y contenido con desplazamiento.
        FrameworkElement Page(string title, string lead, UIElement body, UIElement aside = null, bool scroll = true)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            var head = new DockPanel { Margin = new Thickness(0, 6, 0, 22), LastChildFill = true };
            if (aside != null) { DockPanel.SetDock(aside, Dock.Right); head.Children.Add(aside); }
            var titles = Gui.V(Gui.T(title, "H1"));
            if (lead != null) { var l = Gui.T(lead, "Lead"); l.Margin = new Thickness(0, 6, 0, 0); l.MaxWidth = 640; l.HorizontalAlignment = HorizontalAlignment.Left; titles.Children.Add(l); }
            head.Children.Add(titles);
            g.Children.Add(head);
            UIElement content = scroll ? new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(0, 0, 6, 0) } : body;
            Grid.SetRow(content, 1);
            g.Children.Add(content);
            return g;
        }

        static Grid Columns(double gap, params UIElement[] kids)
        {
            var g = new Grid();
            for (int i = 0; i < kids.Length; i++)
            {
                if (i > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(kids[i], i * 2);
                g.Children.Add(kids[i]);
            }
            return g;
        }

        static Grid Row(UIElement left, UIElement right, double rightMin = 0)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = rightMin });
            g.Children.Add(left);
            if (right != null)
            {
                Grid.SetColumn(right, 1);
                if (right is FrameworkElement) { ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center; ((FrameworkElement)right).Margin = new Thickness(24, 0, 0, 0); }
                g.Children.Add(right);
            }
            return g;
        }

        static Border Rule() { return new Border { Height = 1, Background = Gui.B("Line"), Margin = new Thickness(0, 14, 0, 14) }; }

        static TextBlock Colored(string text, string brush, string style = "Small", double size = 0)
        {
            var t = Gui.T(text, style, size);
            t.Foreground = Gui.B(brush);
            return t;
        }

        // Etiqueta pequeña de color (p. ej. «En uso», «Recomendado»).
        static Border Badge(string text, string fg, string bg)
        {
            return new Border { Background = Gui.B(bg), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0), Child = new TextBlock { Text = text, FontSize = 11.5, FontFamily = Gui.F("Display"), Foreground = Gui.B(fg) } };
        }

        Grid StatusLine(string text, string dot, UIElement action = null)
        {
            System.Windows.Shapes.Ellipse e; TextBlock t;
            var g = Gui.StatusRow(out e, out t);
            e.Fill = Gui.B(dot);
            t.Text = text;
            if (action != null)
            {
                var p = new StackPanel();
                g.Children.Remove(t);
                p.Children.Add(t);
                ((FrameworkElement)action).Margin = new Thickness(0, 8, 0, 0);
                ((FrameworkElement)action).HorizontalAlignment = HorizontalAlignment.Left;
                p.Children.Add(action);
                Grid.SetColumn(p, 1);
                g.Children.Add(p);
            }
            return g;
        }

        IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

        // ================================================================ INICIO
        FrameworkElement HomePage()
        {
            var set = CurrentSet();
            var st = new SettingsStore(cfg);

            // Portada: la ilustración, la partida, la consola y el botón de jugar.
            var hero = new Grid { Height = 318 };
            hero.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = Gui.Illustration() });
            var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0xF2, 0x0B, 0x1E, 0x23), 0));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0xC8, 0x0B, 0x1E, 0x23), 0.38));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x0B, 0x1E, 0x23), 0.72));
            hero.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = shade, BorderBrush = Gui.B("Line"), BorderThickness = new Thickness(1) });

            var left = new StackPanel { Margin = new Thickness(36, 30, 36, 30), VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
            left.Children.Add(Colored("Partida", "Mist", "Small", 13));
            var setBtn = new Button { Style = Gui.S("BtnGhost"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0), ToolTip = "Cambiar de partida" };
            setBtn.Content = Gui.H(new TextBlock { Text = set != null ? set.Name : "Partida nueva", FontFamily = Gui.F("Display"), FontSize = 32, Foreground = Gui.B("Foam") }, Gui.Chevron(Gui.B("Sodium")));
            setBtn.Click += (s, e) => SaveMenu(setBtn);
            left.Children.Add(Busy(setBtn));
            var sum = Gui.T(set != null ? set.Summary : "El juego empieza desde cero.", "Lead");
            sum.Margin = new Thickness(0, 2, 0, 22);
            left.Children.Add(sum);

            var console = new Seg(Catalog.Find("consola").Choices.Select(c => new Choice(c.Value, c.Value == "s" ? "Series S" : "Series X")), "consola");
            console.Value = st.Get(Catalog.Find("consola"));
            bool recX = Core.RecommendSeriesX(hw.Gpu);
            console.SetCaption("s", recX ? "Pide menos a la gráfica" : "La que mejor va con tu gráfica");
            console.SetCaption("x", recX ? "La que mejor va con tu gráfica" : "Más detalle, pero pide una gráfica de 16 GB");
            var playCaption = Colored("", "Mist", "Small", 12.5);
            Action caption = () => playCaption.Text = playing ? "Cerrar desde aquí pierde lo que no hayas guardado." : "Como Xbox Series " + (console.Value == "x" ? "X" : "S") + ", " + Profiles.Summary(new SettingsStore(cfg)) + ModsCaption();
            console.Changed += v =>
            {
                var s2 = new SettingsStore(cfg);
                s2.Set(Catalog.Find("consola"), v);
                var cur = Profiles.Current(s2, hw); cfg.Profile = cur != null ? cur.Id : "";
                s2.Save();
                Core.Log("Consola: Series " + v.ToUpperInvariant());
                caption();
            };
            caption();

            Button play;
            if (playing) play = Gui.Btn("Cerrar el juego", "SignStop", StopGame);
            else { play = Gui.Btn("Jugar", "Sign", null); play.Click += async (s, e) => await Play(); Busy(play); }
            play.MinWidth = 220; play.Height = 74;
            var consoleBox = Gui.V(Colored("Consola", "Mist", "Small", 12.5), Gui.Gap(console, 0, 6, 0, 0));
            consoleBox.Margin = new Thickness(26, 0, 0, 0); consoleBox.VerticalAlignment = VerticalAlignment.Center;
            if (!playing) Busy(consoleBox);
            left.Children.Add(Gui.H(play, consoleBox));
            playCaption.Margin = new Thickness(2, 12, 0, 0);
            left.Children.Add(playCaption);
            homeLive = Colored("", "Mint", "Small", 13);
            homeLive.Margin = new Thickness(2, 6, 0, 0);
            homeLive.Visibility = Visibility.Collapsed;
            left.Children.Add(homeLive);
            hero.Children.Add(left);
            UpdateHomeLive();

            // Tarjetas.
            var status = new StackPanel();
            string tag = Core.InstalledTag(cfg.InstallDir);
            string name = "VODKA " + (tag == "" ? "(a medio instalar)" : tag);
            if (latestKnown == null) status.Children.Add(StatusLine(name, "Mist"));
            else if (latestKnown.Tag == tag) status.Children.Add(StatusLine(name + ", la más reciente", "Mint"));
            else
            {
                var up = Busy(Gui.Btn("Actualizar a la " + latestKnown.Tag, "BtnAccent", async () => await CheckUpdates(false, true)));
                status.Children.Add(StatusLine(name + ". Hay una nueva, la " + latestKnown.Tag + (cfg.AutoUpdate && playing && declinedTag != latestKnown.Tag ? ", se instala al cerrar el juego" : ""), "Sodium", up));
            }
            bool gameOk = File.Exists(Path.Combine(cfg.GameDir, Core.GameExe));
            status.Children.Add(StatusLine(gameOk ? "Juego encontrado" : "No encuentro el juego. Mira Ajustes, Carpetas.", gameOk ? "Mint" : "Coral"));
            string g = hw.Gpu == null ? "Gráfica desconocida" : hw.Gpu.Name + ", " + hw.Gpu.VramText;
            if (hw.Gpu != null && hw.Gpu.Vendor == "nvidia")
            {
                if (nvState == 1) status.Children.Add(StatusLine(g + ", ajuste de NVIDIA hecho", "Mint"));
                else if (nvState == 0) status.Children.Add(StatusLine(g + ". Falta el ajuste de NVIDIA", "Sodium", Busy(Gui.Btn("Hacer el ajuste", "BtnAccent", async () => await FixNvidia(true)))));
                else status.Children.Add(StatusLine(g, "Mist"));
            }
            else status.Children.Add(StatusLine(g, hw.Class.Supported ? "Mint" : "Coral"));
            ((FrameworkElement)status.Children[status.Children.Count - 1]).Margin = new Thickness(0);

            var last = new StackPanel();
            if (lastSession != null && lastSession.HasPlay)
            {
                var figs = Gui.H(Gui.T(lastSession.AvgFps.ToString("0"), "Figure", 30), Gui.Gap(Colored("fps de media", "Mist", "Small", 13), 8, 0, 0, 5));
                ((FrameworkElement)figs.Children[1]).VerticalAlignment = VerticalAlignment.Bottom;
                last.Children.Add(figs);
                last.Children.Add(Gui.Gap(Colored(lastSession.LowFps.ToString("0") + " en los peores momentos" + (lastSession.BusyKnown ? ", gráfica al " + lastSession.AvgBusy.ToString("0") + " %" : ""), "Mist", "Small", 12.5), 0, 2, 0, 10));
                last.Children.Add(Chart(lastSession, 62));
            }
            else if (lastSession != null && Analysis.CompileProgress(lastSession) != null)
            {
                var p = Analysis.CompileProgress(lastSession);
                last.Children.Add(Gui.T("Gráficos a medio preparar", "H3"));
                last.Children.Add(Gui.Gap(Gui.T(string.Format(SaveSet.Es, "Quedaron {0:N0} de {1:N0} hechos. La próxima vez sigue desde ahí.", p.Item1, p.Item2), "Small"), 0, 6, 0, 0));
            }
            else last.Children.Add(Gui.T("Cuando juegues un rato, aquí verás a cuántos fps te va y si conviene cambiar algo.", "Small"));
            var lastCard = Gui.Card(last, "Última partida");
            lastCard.Cursor = Cursors.Hand;
            lastCard.MouseLeftButtonUp += (s, e) => ShowPage("rendimiento");

            var cur2 = Profiles.Current(st, hw);
            var gfx = new StackPanel();
            gfx.Children.Add(Gui.T(cur2 != null ? cur2.Name : "Personalizado", "Figure", 24));
            gfx.Children.Add(Gui.Gap(Gui.T(Profiles.Summary(st), "Small"), 0, 4, 0, 12));
            if (cur2 == null || cur2.Id != verdict.ProfileId)
                gfx.Children.Add(Gui.Gap(Colored("Para tu PC recomiendo " + Profiles.Find(verdict.ProfileId).Name + ".", "Sodium", "Small", 12.5), 0, 0, 0, 12));
            var change = Gui.Btn("Cambiar gráficos", "Btn", () => ShowPage("graficos"));
            change.HorizontalAlignment = HorizontalAlignment.Left;
            gfx.Children.Add(change);

            var cards = Columns(16, Gui.Card(status, "Estado"), lastCard, Gui.Card(gfx, "Gráficos"));
            cards.Margin = new Thickness(0, 18, 0, 0);

            var body = Gui.V(hero, cards);
            body.Margin = new Thickness(0, 10, 0, 0);
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            return sv;
        }

        FpsChart Chart(Session s, double height)
        {
            var vals = s.Play.Select(x => x.Fps).ToList();
            // Como mucho 180 puntos: media de cada tramo.
            if (vals.Count > 180)
            {
                int k = (int)Math.Ceiling(vals.Count / 180.0);
                vals = Enumerable.Range(0, (vals.Count + k - 1) / k).Select(i => vals.Skip(i * k).Take(k).Average()).ToList();
            }
            double target = Catalog.TargetFps(cfg);
            return new FpsChart { Values = vals, Target = target > 0 ? target : 60, Height = height };
        }

        void UpdateHomeLive()
        {
            if (homeLive == null) return;
            if (!playing || live == null) { homeLive.Visibility = Visibility.Collapsed; return; }
            var s = live.S;
            var p = Analysis.CompileProgress(s);
            string t;
            if (p != null) t = string.Format(SaveSet.Es, "Preparando los gráficos: {0:N0} de {1:N0} ({2} %)", p.Item1, p.Item2, p.Item2 > 0 ? p.Item1 * 100L / p.Item2 : 0);
            else if (s.Samples.Count > 0)
            {
                var x = s.Samples[s.Samples.Count - 1];
                t = string.Format(SaveSet.Es, "Ahora: {0:0} fps{1}, memoria de vídeo {2} de {3}", x.Fps, x.Busy >= 0 ? ", gráfica al " + x.Busy + " %" : "", Analysis.Mb(x.VramUsed), Analysis.Mb(x.VramBudget));
            }
            else t = "Arrancando…";
            homeLive.Text = t;
            homeLive.Visibility = Visibility.Visible;
        }

        // Menú para cambiar de partida desde la portada.
        void SaveMenu(FrameworkElement anchor)
        {
            var m = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
            foreach (var s in Saves.List(cfg.InstallDir))
            {
                var it = new MenuItem { Header = s.Name, IsChecked = s.Id == cfg.SaveSet, ToolTip = s.Count };
                string id = s.Id;
                it.Click += (a, b) => { cfg.SaveSet = id; cfg.Save(); Core.Log("Partida elegida: " + Saves.Find(cfg.InstallDir, id).Name); ShowPage("inicio"); };
                m.Items.Add(it);
            }
            m.Items.Add(new Separator());
            var manage = new MenuItem { Header = "Gestionar partidas" };
            manage.Click += (a, b) => ShowPage("partidas");
            m.Items.Add(manage);
            m.IsOpen = true;
        }

        // ================================================================ PARTIDAS
        string savesSelected;

        FrameworkElement SavesPage()
        {
            string inst = cfg.InstallDir;
            var sets = Saves.List(inst);
            if (savesSelected == null || !sets.Any(s => s.Id == savesSelected)) savesSelected = cfg.SaveSet;
            var sel = sets.FirstOrDefault(s => s.Id == savesSelected) ?? sets.FirstOrDefault();

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            // Lista de partidas.
            var list = new ListBox { Style = Gui.S("ListPlain"), ItemContainerStyle = Gui.S("ListRow") };
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            foreach (var s in sets)
            {
                var head = Gui.H(new TextBlock { Text = s.Name, FontFamily = Gui.F("Display"), FontSize = 15, Foreground = Gui.B("Foam"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 190 });
                if (s.Id == cfg.SaveSet) head.Children.Add(Badge("La de jugar", "SodiumInk", "Sodium"));
                var row = Gui.V(head, Gui.Gap(Gui.T(s.Count, "Small", 12), 0, 3, 0, 0));
                list.Items.Add(new ListBoxItem { Content = row, Tag = s.Id, IsSelected = sel != null && s.Id == sel.Id });
            }
            list.SelectionChanged += (a, b) =>
            {
                var it = list.SelectedItem as ListBoxItem;
                if (it != null && (string)it.Tag != savesSelected) { savesSelected = (string)it.Tag; ShowPage("partidas"); }
            };
            var add = Busy(Gui.Btn("Añadir partida", "BtnAccent", null));
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            add.Click += (a, b) => AddMenu(add);
            var leftDock = new DockPanel();
            DockPanel.SetDock(add, Dock.Bottom);
            add.Margin = new Thickness(0, 12, 0, 0);
            leftDock.Children.Add(add);
            leftDock.Children.Add(list);
            var leftCard = new Border { Style = Gui.S("Card"), Padding = new Thickness(10, 10, 10, 12), Child = leftDock };
            grid.Children.Add(leftCard);

            // Detalle de la elegida.
            FrameworkElement detail;
            if (sel == null) detail = Gui.Card(Gui.T("No hay ninguna partida. Pulsa «Añadir partida» para importar una o empezar de cero.", "Lead"));
            else detail = SaveDetail(sel);
            Grid.SetColumn(detail, 2);
            grid.Children.Add(detail);

            // Aquí cada lado tiene su propio desplazamiento.
            var page = Page("Partidas", "Cada partida es una carpeta con sus guardados. La que elijas para jugar se copia al juego al arrancar y vuelve a su carpeta al cerrar. Antes de tocar nada se hace copia de seguridad.", grid, null, false);
            return page;
        }

        FrameworkElement SaveDetail(SaveSet s)
        {
            string inst = cfg.InstallDir;
            bool inUse = s.Id == cfg.SaveSet;
            var p = new StackPanel();
            var title = Gui.H(Gui.T(s.Name, "H2", 24));
            if (inUse) title.Children.Add(Badge("La de jugar", "SodiumInk", "Sodium"));
            p.Children.Add(title);
            p.Children.Add(Gui.Gap(Gui.T(s.Summary, "Lead"), 0, 6, 0, 0));
            if (s.Origin != "") p.Children.Add(Gui.Gap(Colored("Origen: " + s.Origin, "Dim", "Small", 12), 0, 4, 0, 0));

            var actions = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
            Action<Button> addAct = b => { b.Margin = new Thickness(0, 0, 8, 8); actions.Children.Add(Busy(b)); };
            if (!inUse) addAct(Gui.Btn("Jugar con esta", "BtnAccent", () => { cfg.SaveSet = s.Id; cfg.Save(); Core.Log("Partida elegida: " + s.Name); ShowPage("inicio"); }));
            addAct(Gui.Btn("Renombrar", "Btn", () =>
            {
                string n = Dialog.Ask(this, "Renombrar partida", "Nombre nuevo:", s.Name);
                if (n == null) return;
                Saves.Rename(s, n); ShowPage("partidas");
            }));
            addAct(Gui.Btn("Duplicar", "Btn", () => Guard(() =>
            {
                if (inUse) Saves.SyncBack(inst);
                var d = Saves.Duplicate(inst, s, s.Name + " (copia)");
                savesSelected = d.Id; ShowPage("partidas");
            })));
            addAct(Gui.Btn("Exportar", "Btn", () =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Exportar partida", FileName = MakeFileName(s.Name) + ".zip", Filter = "Archivo zip|*.zip" };
                if (dlg.ShowDialog(this) != true) return;
                Guard(() => { if (inUse) Saves.SyncBack(inst); Saves.Export(Saves.Find(inst, s.Id), dlg.FileName); Info("Exportada", "Guardada en " + dlg.FileName + ". Para usarla en otro PC: Partidas, Añadir partida, Importar un .zip."); });
            }));
            addAct(Gui.Btn("Abrir carpeta", "BtnGhost", () => OpenFolder(s.Dir)));
            addAct(Gui.Btn("Eliminar", "BtnDanger", () =>
            {
                if (Saves.List(inst).Count <= 1) { Info("Es la única partida", "Crea o importa otra antes de eliminar esta."); return; }
                if (!Confirm("Eliminar «" + s.Name + "»", "Se va a la Papelera de reciclaje, de donde puedes recuperarla.", "Eliminar", "Cancelar")) return;
                Guard(() =>
                {
                    Saves.Delete(inst, s);
                    if (inUse) { var other = Saves.List(inst).FirstOrDefault(); cfg.SaveSet = other != null ? other.Id : ""; cfg.Save(); }
                    savesSelected = null; ShowPage("partidas");
                });
            }));
            p.Children.Add(actions);

            // Guardados.
            p.Children.Add(Rule());
            p.Children.Add(Gui.T("Guardados", "H3"));
            p.Children.Add(Gui.Gap(Gui.T("El juego sigue desde el más reciente. Para seguir desde uno anterior, crea una partida a partir de él: esta no se toca.", "Small"), 0, 4, 0, 10));
            var games = s.Games;
            if (games.Count == 0) p.Children.Add(Gui.T("Todavía no hay guardados: el juego empezará desde el principio.", "Small"));
            foreach (var slot in games)
            {
                var info = Gui.V(new TextBlock { Text = slot.Display, Foreground = Gui.B("Foam"), FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis },
                    Gui.Gap(Gui.T((slot.When != DateTime.MinValue ? slot.When.ToString("d 'de' MMMM 'de' yyyy, HH:mm", SaveSet.Es) : "Sin fecha") + (slot.IsAuto ? ", automático" : ""), "Small", 12), 0, 2, 0, 0));
                SaveSlot sl = slot;
                var from = Busy(Gui.Btn("Seguir desde aquí", "BtnGhost", () =>
                {
                    string n = Dialog.Ask(this, "Partida desde este guardado", "Se crea una partida nueva que solo tiene «" + sl.Display + "». Nombre:", NameFor(sl), "Crear");
                    if (n == null) return;
                    Guard(() => { var d = Saves.FromSlot(inst, s, sl, n); savesSelected = d.Id; ShowPage("partidas"); });
                }));
                if (slot == games[0]) from.Visibility = Visibility.Hidden;
                var r = Row(info, from);
                r.Margin = new Thickness(0, 0, 0, 0);
                p.Children.Add(new Border { Child = r, Padding = new Thickness(0, 9, 0, 9), BorderBrush = Gui.B("Line"), BorderThickness = new Thickness(0, 0, 0, 1) });
            }

            var card = Gui.Card(p);
            return new ScrollViewer { Content = card, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(0, 0, 6, 0) };
        }

        static string NameFor(SaveSlot s)
        {
            string n = s.Display.Replace("(Autoguardado)", "").Replace("(autoguardado)", "").Trim();
            return n == "" ? "Partida" : n;
        }

        static string MakeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        void Guard(Action a)
        {
            try { a(); }
            catch (Exception e) { Core.Log("Partidas: " + e.Message); Info("No se ha podido hacer", e.Message); }
        }

        void AddMenu(FrameworkElement anchor)
        {
            string inst = cfg.InstallDir;
            var m = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Top };
            Action<string, Action> item = (t, a) => { var it = new MenuItem { Header = t }; it.Click += (x, y) => a(); m.Items.Add(it); };
            item("Importar un .zip", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Elige el .zip de la partida", Filter = "Archivo zip|*.zip" };
                if (dlg.ShowDialog(this) != true) return;
                string n = Dialog.Ask(this, "Importar partida", "Nombre de la partida:", Path.GetFileNameWithoutExtension(dlg.FileName), "Importar");
                if (n == null) return;
                Guard(() => { var d = Saves.ImportZip(inst, dlg.FileName, n); savesSelected = d.Id; ShowPage("partidas"); });
            });
            item("Importar una carpeta", () =>
            {
                string dir = FolderPicker.Pick(Handle, "Elige la carpeta de la partida (la que tiene «saves»)", "");
                if (dir == null) return;
                string n = Dialog.Ask(this, "Importar partida", "Nombre de la partida:", Path.GetFileName(dir.TrimEnd('\\')), "Importar");
                if (n == null) return;
                Guard(() => { var d = Saves.ImportFolder(inst, dir, n); savesSelected = d.Id; ShowPage("partidas"); });
            });
            item("Empezar de cero", () =>
            {
                string n = Dialog.Ask(this, "Partida nueva", "El juego empezará desde el principio. Nombre:", "Partida nueva", "Crear");
                if (n == null) return;
                Guard(() => { var d = Saves.Create(inst, n, "nueva"); savesSelected = d.Id; ShowPage("partidas"); });
            });
            m.IsOpen = true;
        }

        // ================================================================ GRÁFICOS
        FrameworkElement GraphicsPage()
        {
            var st = new SettingsStore(cfg);
            var body = new StackPanel();

            // Perfiles.
            var rec = Profiles.Find(verdict.ProfileId);
            var profSeg = new Seg(Profiles.All.Select(p => new Choice(p.Id, p.Name)), "perfil", true);
            foreach (var p in Profiles.All) profSeg.SetCaption(p.Id, p.Blurb);
            var cur = Profiles.Current(st, hw);
            profSeg.Value = cur != null ? cur.Id : null;
            var blurb = Gui.T("", "Small", 13);
            blurb.Margin = new Thickness(0, 12, 0, 0);
            Action describe = () =>
            {
                var c = Profiles.Current(new SettingsStore(cfg), hw);
                blurb.Text = c != null ? c.Blurb : "Personalizado: has cambiado ajustes a mano. Elige un perfil para volver a uno de los de serie.";
                profSeg.Value = c != null ? c.Id : null;
            };
            describe();
            profSeg.Changed += v =>
            {
                var p = Profiles.Find(v);
                var s2 = new SettingsStore(cfg);
                Profiles.Apply(p, s2, hw, cfg);
                ShowPage("graficos");
            };
            var recLine = Gui.H(Gui.T("Perfil", "H3"), Badge("Para tu PC: " + rec.Name, "Sodium", "SodiumWash"));
            var profCard = Gui.Card(Gui.V(recLine, Gui.Gap(Busy(profSeg), 0, 14, 0, 0), blurb));
            body.Children.Add(profCard);

            foreach (string group in Catalog.Groups)
            {
                var defs = Catalog.All.Where(d => d.Group == group && d.Shown(hw)).ToList();
                if (defs.Count == 0) continue;
                var gp = new StackPanel();
                if (group == Catalog.Quality)
                    gp.Children.Add(Gui.Gap(Colored("VODKA todavía no ha comprobado qué hace cada uno de estos. Puede que alguno no se note o dé fallos visuales; «Del juego» es lo seguro.", "Mist", "Small", 12.5), 0, 0, 0, 6));
                for (int i = 0; i < defs.Count; i++)
                {
                    if (i > 0 || group == Catalog.Quality) gp.Children.Add(new Border { Height = 1, Background = Gui.B("Line"), Margin = new Thickness(0, 12, 0, 12), Opacity = 0.7 });
                    gp.Children.Add(SettingRow(defs[i], st, describe));
                }
                if (group == Catalog.Quality)
                {
                    var reset = Busy(Gui.Btn("Dejar todos como el juego", "BtnGhost", () =>
                    {
                        var s2 = new SettingsStore(cfg);
                        foreach (var d in defs) s2.Set(d, "default");
                        s2.Save();
                        ShowPage("graficos");
                    }));
                    reset.HorizontalAlignment = HorizontalAlignment.Left;
                    reset.Margin = new Thickness(0, 16, 0, 0);
                    gp.Children.Add(reset);
                }
                body.Children.Add(Gui.Gap(Gui.Card(gp, group), 0, 16, 0, 0));
            }
            body.Children.Add(Gui.Gap(Gui.T("Dentro del juego, F10 abre estos mismos ajustes, F9 el panel de rendimiento.", "Small"), 4, 16, 0, 4));

            string lead = playing ? "El juego está abierto: cámbialos dentro con F10, o ciérralo para cambiarlos aquí."
                : "Se guardan al momento y se notan la próxima vez que abras el juego.";
            return Page("Gráficos", lead, body);
        }

        FrameworkElement SettingRow(SettingDef d, SettingsStore st, Action changed)
        {
            var text = Gui.V(new TextBlock { Text = d.Label, Foreground = Gui.B("Foam"), FontSize = 14.5, FontFamily = Gui.F("Display") });
            if (d.Help != "") { var h = Gui.T(d.Help, "Small", 12.5); h.Margin = new Thickness(0, 3, 0, 0); h.MaxWidth = 460; h.HorizontalAlignment = HorizontalAlignment.Left; text.Children.Add(h); }
            string value = st.Get(d);
            Action<string> set = v =>
            {
                var s2 = new SettingsStore(cfg);
                s2.Set(d, v);
                var c = Profiles.Current(s2, hw); cfg.Profile = c != null ? c.Id : "";
                s2.Save();
                Core.Log("Ajuste: " + d.Label + " = " + d.LabelOf(v));
                changed();
            };
            FrameworkElement control;
            int len = d.Choices.Sum(c => c.Label.Length);
            if (d.Choices.Count <= 4 && len <= 34)
            {
                var seg = new Seg(d.Choices, d.Key);
                seg.Value = value;
                seg.Changed += set;
                control = seg;
            }
            else
            {
                var pk = new Picker(d.Choices) { MinWidth = 220 };
                pk.Value = value;
                pk.Changed += set;
                control = pk;
            }
            return Row(text, Busy(control));
        }

        // « (12 dic)»: cuándo salió, para elegir sin saberse los números.
        static string ReleaseDate(Release r)
        {
            DateTime d;
            if (!DateTime.TryParse(r.Published, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out d)) return "";
            return " (" + d.ToString("d MMM", new System.Globalization.CultureInfo("es-ES")).TrimEnd('.') + ")";
        }

        // ================================================================ RENDIMIENTO
        FrameworkElement PerformancePage()
        {
            var st = new SettingsStore(cfg);
            var body = new StackPanel();

            // Tu PC.
            var pc = new Grid();
            pc.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pc.ColumnDefinitions.Add(new ColumnDefinition());
            int r = 0;
            Action<string, string> fact = (k, v) =>
            {
                if (string.IsNullOrEmpty(v)) return;
                pc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var a = Gui.T(k, "Small", 13); a.Margin = new Thickness(0, 0, 18, 8);
                var b = new TextBlock { Text = v, Foreground = Gui.B("Foam"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                Grid.SetRow(a, r); Grid.SetRow(b, r); Grid.SetColumn(b, 1);
                pc.Children.Add(a); pc.Children.Add(b);
                r++;
            };
            if (hw.Gpu != null) fact("Gráfica", hw.Gpu.Name + ", " + hw.Gpu.VramText + (hw.Class.Laptop ? " (portátil)" : ""));
            else fact("Gráfica", "No la he podido ver");
            if (hw.Gpu != null && hw.Gpu.DriverText != "") fact("Driver", hw.Gpu.DriverText);
            fact("Procesador", string.Join(", ", new[] { hw.CpuName, hw.Cores > 0 ? hw.Cores + " núcleos" : "", hw.Threads > 0 ? hw.Threads + " hilos" : "" }.Where(x => x != "")));
            if (hw.Ram > 0) fact("RAM", Analysis.Gb(hw.RamGb));
            if (hw.CommitLimit > 0) fact("Memoria virtual", Analysis.Gb(hw.CommitGb) + " (RAM más " + Analysis.Gb(hw.PagefileGb) + " de archivo de paginación)");
            if (hw.ScreenW > 0) fact("Pantalla", hw.ScreenW + "×" + hw.ScreenH + (hw.ScreenHz > 0 ? " a " + hw.ScreenHz + " Hz" : ""));
            string disk = hw.DiskKind == "" ? "" : hw.DiskKind;
            if (hw.DiskFree >= 0) disk += (disk == "" ? "" : ", ") + Analysis.Gb(hw.DiskFree / 1073741824.0) + " libres";
            fact("Disco de Rampa", disk);
            fact("Windows", hw.WindowsName + (hw.WindowsBuild > 0 ? " (compilación " + hw.WindowsBuild + ")" : ""));

            // Recomendación.
            var rec = new StackPanel();
            var rp = Profiles.Find(verdict.ProfileId);
            rec.Children.Add(Gui.T(rp.Name, "Figure", 26));
            rec.Children.Add(Gui.Gap(Gui.T(rp.Blurb, "Small", 12.5), 0, 2, 0, 12));
            foreach (var why in verdict.Reasons) rec.Children.Add(Bullet(why, "Mint"));
            foreach (var w in verdict.Warnings) rec.Children.Add(Bullet(w, "Coral"));
            var cur = Profiles.Current(st, hw);
            if (cur == null || cur.Id != rp.Id)
            {
                var apply = Busy(Gui.Btn("Usar el perfil " + rp.Name, "BtnAccent", () =>
                {
                    Profiles.Apply(rp, new SettingsStore(cfg), hw, cfg);
                    ShowPage("rendimiento");
                }));
                apply.HorizontalAlignment = HorizontalAlignment.Left;
                apply.Margin = new Thickness(0, 8, 0, 0);
                rec.Children.Add(apply);
            }
            else rec.Children.Add(Gui.Gap(Colored("Es el que tienes puesto.", "Mint", "Small", 12.5), 0, 6, 0, 0));

            var top = Columns(16, Gui.Card(pc, "Tu PC"), Gui.Card(rec, "Recomendación"));
            body.Children.Add(top);

            // Última partida.
            var s = lastSession;
            var lp = new StackPanel();
            if (s == null || (!s.HasPlay && Analysis.CompileProgress(s) == null && !s.CommitLow && !s.DeviceRemoved))
                lp.Children.Add(Gui.T("Todavía no hay datos de una partida. Juega al menos un par de minutos y vuelve aquí: te diré a cuántos fps va, cuánta memoria de vídeo usa y qué conviene cambiar.", "Lead"));
            else
            {
                if (s.HasPlay)
                {
                    var figs = new UniformGrid { Rows = 1 };
                    figs.Children.Add(Figure(s.AvgFps.ToString("0"), "fps de media"));
                    figs.Children.Add(Figure(s.LowFps.ToString("0"), "fps en los peores momentos"));
                    figs.Children.Add(s.BusyKnown ? Figure(s.AvgBusy.ToString("0") + " %", "de uso de la gráfica") : Figure("?", "uso de la gráfica: con la generación de fotogramas de DLSS no lo dice"));
                    figs.Children.Add(Figure(Analysis.Mb(s.VramPeak), "de vídeo, de " + Analysis.Mb(s.VramBudget) + " disponibles"));
                    lp.Children.Add(figs);
                    var ch = Chart(s, 120);
                    ch.Margin = new Thickness(0, 18, 0, 4);
                    lp.Children.Add(ch);
                    string when = s.End != DateTime.MinValue ? s.End.ToLocalTime().ToString("d 'de' MMMM 'a las' HH:mm", SaveSet.Es) : "";
                    lp.Children.Add(Colored((when != "" ? "Partida del " + when + ", " : "") + Math.Round(s.PlayTime.TotalMinutes) + " min jugando"
                        + (s.Console != "" ? ", como " + ConsoleName(s.Console) : "") + (s.Resolution != "" ? " a " + s.Resolution.Replace("x", "×") : "") + ".", "Dim", "Small", 12));
                }
                else
                {
                    var p = Analysis.CompileProgress(s);
                    if (p != null) lp.Children.Add(Gui.T(string.Format(SaveSet.Es, "La última vez el juego se cerró mientras preparaba los gráficos ({0:N0} de {1:N0}). No se pierde: sigue desde ahí la próxima vez. Cuando termine y juegues un rato, aquí verás cómo va.", p.Item1, p.Item2), "Lead"));
                    else lp.Children.Add(Gui.T("La última partida fue muy corta para medirla.", "Lead"));
                }
            }
            body.Children.Add(Gui.Gap(Gui.Card(lp, "Última partida"), 0, 16, 0, 0));

            // Consejos: los de la última partida y los del PC, que no necesitan partida.
            {
                int target = Catalog.TargetFps(cfg);
                var advice = s != null ? Analysis.Advise(s, hw, st, target, cfg.LastExit) : new List<Advice>();
                if (hw.Gpu != null && hw.Gpu.Vendor == "nvidia" && nvState == 0)
                    advice.Insert(0, new Advice { Bad = true, Action = "nvidia", ActionLabel = "Hacer el ajuste", Title = "Falta el ajuste de NVIDIA",
                        Detail = "Sin él, el driver deja muy poca memoria a los efectos del juego y se cierra con el error 0x887A0005. Lo hace el propio VODKA, una vez." });
                advice.AddRange(Analysis.PcChecks(hw, st, Core.RunningNames(), hw.Gpu != null && hw.Gpu.VramGb <= 8.5 ? Hardware.VramUsers(hw.Gpu) : null));
                if (advice.Count > 0)
                {
                    body.Children.Add(Gui.Gap(Gui.T("Qué cambiaría", "H2"), 2, 26, 0, 12));
                    foreach (var a in advice) body.Children.Add(Gui.Gap(AdviceCard(a), 0, 0, 0, 12));
                }
            }
            return Page("Rendimiento", "Lo que sé de tu PC y de cómo te fue la última partida, con lo que cambiaría para que vaya mejor.", body);
        }

        static string ConsoleName(string c)
        {
            string l = c.ToLowerInvariant();
            return l.EndsWith("s") ? "Series S" : l.EndsWith("x") ? "Series X" : c;
        }

        FrameworkElement Bullet(string text, string color)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var d = Gui.Dot(Gui.B(color)); d.Width = 6; d.Height = 6; d.Margin = new Thickness(0, 7, 10, 0);
            var t = new TextBlock { Text = text, Foreground = Gui.B("Foam"), FontSize = 13, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
            Grid.SetColumn(t, 1);
            g.Children.Add(d); g.Children.Add(t);
            return g;
        }

        static FrameworkElement Figure(string big, string small)
        {
            var t = Gui.T(small, "Small", 12); t.Margin = new Thickness(0, 2, 12, 0);
            return Gui.V(Gui.T(big, "Figure", 28), t);
        }

        FrameworkElement AdviceCard(Advice a)
        {
            bool done = appliedAdvice.Contains(a.Title);
            var p = new StackPanel();
            p.Children.Add(Gui.T(a.Title, "H3", 16));
            p.Children.Add(Gui.Gap(Gui.T(a.Detail, "Small", 13), 0, 4, 0, 0));
            if (a.Changes.Count > 0)
            {
                var ch = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
                var st = new SettingsStore(cfg);
                foreach (var c in a.Changes)
                {
                    var d = Catalog.Find(c.Key);
                    var line = Gui.H(Gui.T(d.Label + ": ", "Small", 13),
                        Colored(d.LabelOf(st.Get(d)), "Dim", "Small", 13),
                        Gui.Gap(Colored("pasa a", "Dim", "Small", 13), 6, 0, 6, 0),
                        Colored(d.LabelOf(c.Value), "Foam", "Small", 13));
                    ch.Children.Add(line);
                }
                p.Children.Add(ch);
            }
            FrameworkElement right = null;
            if (a.Changes.Count > 0 || a.Action != "")
            {
                if (done) right = Colored("Aplicado", "Mint", "Small", 13);
                else right = Busy(Gui.Btn(a.ActionLabel, a.Bad ? "BtnAccent" : "Btn", async () =>
                {
                    if (a.Action == "pagefile") { OpenPagefile(); return; }
                    if (a.Action == "nvidia") { await FixNvidia(true); ShowPage("rendimiento"); return; }
                    if (a.Action == "hags") { await EnableHags(); return; }
                    var st = new SettingsStore(cfg);
                    foreach (var c in a.Changes) st.Set(Catalog.Find(c.Key), c.Value);
                    var cur = Profiles.Current(st, hw); cfg.Profile = cur != null ? cur.Id : "";
                    st.Save();
                    appliedAdvice.Add(a.Title);
                    Core.Log("Consejo aplicado: " + a.Title + " (" + string.Join(", ", a.Changes.Select(c => c.Key + "=" + c.Value)) + ")");
                    ShowPage("rendimiento");
                }));
            }
            var row = Row(p, right);
            var b = new Border { Style = Gui.S("Card"), Child = row };
            var stripe = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = Gui.B(a.Bad ? "Coral" : a.Changes.Count > 0 ? "Sodium" : "Mint"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 16) };
            var g = new Grid();
            g.Children.Add(b);
            g.Children.Add(stripe);
            return g;
        }

        void OpenPagefile()
        {
            Info("Memoria virtual", "Te abro la ventana de Windows. Allí: pestaña «Opciones avanzadas», «Memoria virtual», «Cambiar…».\n\n"
                + "Lo más sencillo es marcar «Administrar automáticamente el tamaño del archivo de paginación». Si prefieres fijarlo, pon un tamaño personalizado de 32768 MB en un SSD con espacio. Hay que reiniciar el PC.");
            try { Process.Start(Path.Combine(Environment.SystemDirectory, "SystemPropertiesPerformance.exe")); }
            catch (Exception e) { Info("No se ha podido abrir", e.Message); }
        }

        // ================================================================ AJUSTES
        FrameworkElement SettingsPage()
        {
            var body = new StackPanel();

            // Carpetas.
            var f = new StackPanel();
            f.Children.Add(Row(Gui.V(Gui.T("Rampa y VODKA", "H3", 14.5), Gui.Gap(Gui.T(Core.HomeDir(cfg.InstallDir), "Small", 12.5), 0, 3, 0, 0)), Gui.Btn("Abrir", "BtnGhost", () => OpenFolder(Core.HomeDir(cfg.InstallDir)))));
            f.Children.Add(Rule());
            f.Children.Add(Row(Gui.V(Gui.T("Juego", "H3", 14.5), Gui.Gap(Gui.T(cfg.GameDir, "Small", 12.5), 0, 3, 0, 0)), Gui.Btn("Abrir", "BtnGhost", () => OpenFolder(cfg.GameDir))));
            var change = Busy(Gui.Btn("Cambiar carpetas", "Btn", () => { setupInst = null; ShowPage("setup"); }));
            change.HorizontalAlignment = HorizontalAlignment.Left; change.Margin = new Thickness(0, 16, 0, 0);
            f.Children.Add(change);
            body.Children.Add(Gui.Card(f, "Carpetas"));

            // Actualizaciones.
            var u = new StackPanel();
            var auto = new CheckBox { Style = Gui.S("Switch"), IsChecked = cfg.AutoUpdate };
            auto.Click += (s, e) => { cfg.AutoUpdate = auto.IsChecked == true; cfg.Save(); };
            u.Children.Add(Row(Gui.V(Gui.T("Actualizar solo", "H3", 14.5), Gui.Gap(Gui.T("Al abrir el launcher y al cerrar el juego. Tus partidas y gráficos ya preparados no se tocan.", "Small", 12.5), 0, 3, 0, 0)), auto));
            u.Children.Add(Rule());
            string tag = Core.InstalledTag(cfg.InstallDir);
            string known = latestKnown == null ? "Tienes la " + (tag == "" ? "versión desconocida" : tag) + "."
                : latestKnown.Tag == tag ? "Tienes la " + tag + ", la más reciente." : "Tienes la " + tag + ". La más reciente es la " + latestKnown.Tag + ".";
            u.Children.Add(Row(Gui.V(Gui.T("VODKA", "H3", 14.5), Gui.Gap(Gui.T(known + " Salen varias a la semana, a veces varias al día.", "Small", 12.5), 0, 3, 0, 0)),
                Busy(Gui.Btn("Buscar ahora", "Btn", async () => await CheckUpdates(false, true)))));
            if (cfg.SkipTag != "")
            {
                u.Children.Add(Rule());
                u.Children.Add(Row(Gui.V(Gui.T("Te has quedado en la " + tag, "H3", 14.5),
                    Gui.Gap(Gui.T("Volviste atrás desde la " + cfg.SkipTag + ". No se instala sola hasta que salga una más nueva.", "Small", 12.5), 0, 3, 0, 0)),
                    Busy(Gui.Btn("Probar la " + cfg.SkipTag + " otra vez", "Btn", async () => await RetrySkipped()))));
            }
            else if (cfg.PrevTag != "" && cfg.PrevTag != tag)
            {
                u.Children.Add(Rule());
                u.Children.Add(Row(Gui.V(Gui.T("Volver a la versión anterior", "H3", 14.5),
                    Gui.Gap(Gui.T("Si con la " + tag + " te va peor, vuelve a la " + cfg.PrevTag + ". Tus partidas y ajustes no se tocan.", "Small", 12.5), 0, 3, 0, 0)),
                    Busy(Gui.Btn("Volver a la " + cfg.PrevTag, "Btn", async () => await RollBack()))));
            }
            // Cualquier versión reciente, también una anterior si la nueva te va peor.
            u.Children.Add(Rule());
            var versionText = Gui.V(Gui.T("Elegir versión", "H3", 14.5), Gui.Gap(Gui.T("Si con una versión te va peor, pon otra. Si eliges una anterior, no se actualiza sola hasta que salga una más nueva que la de ahora. Tus partidas y ajustes no se tocan.", "Small", 12.5), 0, 3, 0, 0));
            var recent = Core.KnownReleases.Where(r => !r.Pre).OrderByDescending(r => Core.VersionKey(r.Tag), Core.VersionComparer).Take(10).ToList();
            if (recent.Count > 0) recent.AddRange(Core.KeptReleases(cfg.InstallDir).OrderByDescending(r => Core.VersionKey(r.Tag), Core.VersionComparer));
            if (recent.Count == 0)
                u.Children.Add(Row(versionText, Busy(Gui.Btn("Ver versiones", "Btn", async () =>
                {
                    SetBusy(true);
                    try { Status("Buscando las versiones de VODKA", -1); await System.Threading.Tasks.Task.Run(() => Core.ListReleases()); }
                    catch (Exception ex) { Info("No he podido ver las versiones", ex.Message); }
                    finally { SetBusy(false); if (page == "ajustes") ShowPage(page); }
                }))));
            else
            {
                var vchoices = recent.Select((r, i) => new Choice(r.Tag, r.Tag + ReleaseDate(r) + (r.Tag == tag ? ", la que tienes" : i == 0 ? ", la más reciente" : ""))).ToList();
                var vpk = new Picker(vchoices) { MinWidth = 260 };
                vpk.Value = recent.Any(r => r.Tag == tag) ? tag : recent[0].Tag;
                vpk.Changed += async v => await InstallVersion(v);
                u.Children.Add(Row(versionText, Busy(vpk)));
            }
            u.Children.Add(Rule());
            u.Children.Add(Row(Gui.V(Gui.T("Reparar VODKA", "H3", 14.5), Gui.Gap(Gui.T("Vuelve a poner esta versión y sus componentes, por si falta o se ha estropeado algún archivo. Las partidas y los gráficos ya preparados no se tocan.", "Small", 12.5), 0, 3, 0, 0)),
                Busy(Gui.Btn("Reparar", "Btn", async () => await RepairEngine()))));
            body.Children.Add(Gui.Gap(Gui.Card(u, "Actualizaciones"), 0, 16, 0, 0));

            // Copias de seguridad.
            var bk = new StackPanel();
            bk.Children.Add(Row(Gui.V(Gui.T("Copiar mis partidas", "H3", 14.5),
                Gui.Gap(Gui.T("Todas tus partidas, ajustes, controles y logros en un .zip comprobado. También se hace sola antes de cada cambio de versión de VODKA.", "Small", 12.5), 0, 3, 0, 0)),
                Busy(Gui.Btn("Copiar ahora", "Btn", async () => await CopyNow()))));
            if (System.IO.Directory.Exists(Saves.CopiesDir(cfg.InstallDir)))
            {
                bk.Children.Add(Rule());
                bk.Children.Add(Row(Gui.V(Gui.T("Copias guardadas", "H3", 14.5), Gui.Gap(Gui.T(Saves.CopiesDir(cfg.InstallDir), "Small", 12.5), 0, 3, 0, 0)),
                    Gui.Btn("Abrir", "BtnGhost", () => OpenFolder(Saves.CopiesDir(cfg.InstallDir)))));
            }
            body.Children.Add(Gui.Gap(Gui.Card(bk, "Copias de seguridad"), 0, 16, 0, 0));

            // Lo que dejó LarpCity, mientras quede algo.
            var left = Core.Leftovers(cfg.InstallDir);
            if (left.Count > 0)
            {
                var lc = new StackPanel();
                string what = "el programa viejo, su caché de gráficos (VODKA prepara la suya), registros y scripts. Tus partidas no se tocan.";
                string text = leftoverBytes > 0 ? "Ocupan " + Analysis.SizeText(leftoverBytes) + ": " + what : char.ToUpper(what[0]) + what.Substring(1);
                if (leftoverBytes < 0 && !leftoverSizing)
                {
                    // Lo que ocupan se mira aparte (la caché de LarpCity son decenas de miles de archivos) y se enseña al acabar.
                    leftoverSizing = true;
                    var dirs = left;
                    System.Threading.Tasks.Task.Run(() => Core.TreeBytes(dirs)).ContinueWith(r => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        leftoverBytes = r.Result; leftoverSizing = false;
                        if (page == "ajustes" && !busy) ShowPage(page);
                    })));
                }
                lc.Children.Add(Row(Gui.V(Gui.T("Restos de LarpCity", "H3", 14.5), Gui.Gap(Gui.T(text, "Small", 12.5), 0, 3, 0, 0)),
                    Busy(Gui.Btn("Borrar", "BtnAccent", async () => await CleanLeftovers(false)))));
                body.Children.Add(Gui.Gap(Gui.Card(lc, "Limpieza"), 0, 16, 0, 0));
            }

            // Sistema.
            var x = new StackPanel();
            if (hw.Gpu != null && hw.Gpu.Vendor == "nvidia")
            {
                string nv = nvState == 1 ? "Hecho." : nvState == 0 ? "Sin hacer. El juego puede cerrarse con el error 0x887A0005." : "No lo he podido comprobar.";
                x.Children.Add(Row(Gui.V(Gui.T("Ajuste del driver de NVIDIA", "H3", 14.5), Gui.Gap(Gui.T(nv + " Necesita permiso de administrador.", "Small", 12.5), 0, 3, 0, 0)),
                    Busy(Gui.Btn(nvState == 1 ? "Repetir" : "Hacer el ajuste", nvState == 0 ? "BtnAccent" : "Btn", async () => await FixNvidia(true)))));
                x.Children.Add(Rule());
            }
            x.Children.Add(Row(Gui.V(Gui.T("Controles", "H3", 14.5), Gui.Gap(Gui.T("Teclado y ratón. Lo más cómodo es cambiarlos dentro del juego (F10, Controls); aquí se abre su archivo con el Bloc de notas.", "Small", 12.5), 0, 3, 0, 0)), Gui.Btn("Editar", "Btn", EditControls)));
            x.Children.Add(Rule());
            x.Children.Add(Row(Gui.V(Gui.T("Antivirus y caché", "H3", 14.5), Gui.Gap(Gui.T("Opcional. Quita de la revisión de Windows Defender solo la carpeta de la caché de gráficos, que no tiene programas. Ahorra procesador la primera vez.", "Small", 12.5), 0, 3, 0, 0)),
                Gui.Btn("Quitar la caché", "Btn", DefenderExclusion)));
            body.Children.Add(Gui.Gap(Gui.Card(x, "Sistema"), 0, 16, 0, 0));

            // Ayuda.
            var h = new StackPanel();
            h.Children.Add(Row(Gui.V(Gui.T("Informe de errores", "H3", 14.5), Gui.Gap(Gui.T("Un .zip con los registros para pedir ayuda a los de VODKA.", "Small", 12.5), 0, 3, 0, 0)),
                Busy(Gui.Btn("Crear informe", "Btn", async () => await ZipLogs()))));
            h.Children.Add(Rule());
            h.Children.Add(Gui.T("Registro del launcher", "H3", 14.5));
            logView = new TextBox { Text = LogText(), IsReadOnly = true, FontFamily = Gui.F("Mono"), FontSize = 12, Height = 220, TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) };
            logView.Loaded += (s, e) => logView.ScrollToEnd();
            h.Children.Add(logView);
            h.Children.Add(Gui.Gap(Gui.Btn("Abrir el registro del juego", "BtnGhost", () => OpenFolder(Path.Combine(Core.HomeDir(cfg.InstallDir), "logs"))), 0, 10, 0, 0));
            ((FrameworkElement)h.Children[h.Children.Count - 1]).HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(Gui.Gap(Gui.Card(h, "Ayuda"), 0, 16, 0, 0));

            body.Children.Add(Gui.Gap(Colored("Rampa " + Core.OwnVersion + ". No es de los autores de VODKA: solo lo instala y lo arranca.", "Dim", "Small", 12), 4, 16, 0, 4));
            return Page("Ajustes", null, body);
        }

        void EditControls()
        {
            string ctl = Core.BindingsFile(cfg.InstallDir);
            if (!File.Exists(ctl)) { Info("Todavía no hay archivo de controles", "VODKA lo crea la primera vez que juegas. Mientras, puedes cambiarlos dentro del juego: F10, Controls."); return; }
            try { Process.Start("notepad.exe", "\"" + ctl + "\""); }
            catch (Exception e) { Info("No se ha podido abrir", e.Message); }
        }

        void DefenderExclusion()
        {
            string dir = Core.CacheDir(cfg.InstallDir);
            if (!Confirm("Caché y antivirus", "La primera vez se crean unos 75.000 archivos pequeños de caché y el antivirus de Windows los revisa todos, lo que gasta procesador.\n\n"
                + "Esto quita de la revisión SOLO esta carpeta, que no tiene programas:\n" + dir + "\n\nWindows te pedirá permiso.", "Seguir", "Cancelar")) return;
            try
            {
                Directory.CreateDirectory(dir);
                string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                int? code = Core.RunElevated(ps, "-NoProfile -Command \"Add-MpPreference -ExclusionPath '" + dir.Replace("'", "''") + "'\"");
                if (code == null) return;
                if (code == 0) Info("Hecho", "Windows Defender ya no revisa la caché de gráficos.");
                else Info("Windows no ha aceptado el cambio", "Código " + code + ". Puede que uses otro antivirus.");
            }
            catch (Exception e) { Info("No se ha podido hacer", e.Message); }
        }

        // ================================================================ CONFIGURACIÓN INICIAL
        TextBlock gameState;

        FrameworkElement SetupPage()
        {
            if (setupInst == null)
            {
                setupInst = cfg.InstallDir != "" ? cfg.InstallDir : AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                setupGame = cfg.GameDir;
            }
            bool installed = Core.IsInstalled(cfg.InstallDir);
            var body = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };

            // Paso 1.
            var p1 = new StackPanel();
            p1.Children.Add(StepTitle("1", "Dónde va VODKA"));
            p1.Children.Add(Gui.Gap(Gui.T("Una carpeta con unos 10 GB libres, mejor en un SSD. No puede ser la del juego.", "Small", 13), 38, 4, 0, 12));
            var instText = new TextBlock { Text = setupInst, Foreground = Gui.B("Foam"), FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var pickInst = Busy(Gui.Btn("Elegir carpeta", "Btn", () =>
            {
                string p = FolderPicker.Pick(Handle, "Elige dónde instalar VODKA", setupInst);
                if (p == null) return;
                // Si eligen la carpeta Rampa (o la Larp de antes) en vez de la que la contiene.
                string leaf = Path.GetFileName(p.TrimEnd('\\'));
                if ((leaf.Equals("Rampa", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(p, "motor")))
                    || (leaf.Equals("Larp", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(p, "bin", "larp.exe"))))
                    p = Path.GetDirectoryName(p.TrimEnd('\\'));
                setupInst = p;
                ShowPage("setup");
            }));
            p1.Children.Add(Gui.Gap(Row(PathBox(instText), pickInst), 38, 0, 0, 0));
            body.Children.Add(Gui.Card(p1));

            // Paso 2.
            var p2 = new StackPanel();
            p2.Children.Add(StepTitle("2", "Dónde está el juego"));
            p2.Children.Add(Gui.Gap(Gui.T("La carpeta del juego descomprimido, la que tiene " + Core.GameExe + ". Vale una de más arriba: lo busco dentro.", "Small", 13), 38, 4, 0, 12));
            var gameText = new TextBlock { Text = setupGame == "" ? "Sin elegir" : setupGame, Foreground = Gui.B(setupGame == "" ? "Dim" : "Foam"), FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var pickGame = Busy(Gui.Btn("Elegir carpeta", "Btn", () =>
            {
                string p = FolderPicker.Pick(Handle, "Elige la carpeta de tu juego", setupGame != "" ? setupGame : setupInst);
                if (p == null) return;
                Cursor = Cursors.Wait;
                string found = Core.FindGameDir(p);
                Cursor = null;
                setupGame = found ?? p;
                ShowPage("setup");
                if (found == null) Info("No encuentro el juego", "No está " + Core.GameExe + " en esa carpeta ni dentro de ella.\n\nElige la carpeta del juego descomprimido, la que tiene el .exe y los archivos .rpf. Si todavía se está descargando, espera a que termine.");
            }));
            p2.Children.Add(Gui.Gap(Row(PathBox(gameText), pickGame), 38, 0, 0, 0));
            string why; string color;
            bool gameOk = CheckGame(out why, out color);
            gameState = Colored(why, color, "Small", 13);
            gameState.Margin = new Thickness(38, 10, 0, 0);
            p2.Children.Add(gameState);
            body.Children.Add(Gui.Gap(Gui.Card(p2), 0, 14, 0, 0));

            // Gráfica y botón.
            string gtxt = hw.Gpu == null ? "No he podido ver qué gráfica tienes. VODKA funciona con gráficas NVIDIA RTX."
                : "Tu gráfica es una " + hw.Gpu.Name + " de " + hw.Gpu.VramText + ".";
            if (!hw.Class.Supported && hw.Gpu != null) gtxt += " Ojo: " + hw.Class.Why + ".";
            body.Children.Add(Gui.Gap(Gui.T(gtxt, "Small", 13), 4, 22, 0, 16));

            bool have = Core.IsInstalled(setupInst);
            var go = Busy(Gui.Btn(have ? "Guardar y seguir" : "Instalar", "Sign", null));
            go.MinWidth = 240; go.Height = 70; go.FontSize = 26;
            go.Click += async (s, e) =>
            {
                string w, c;
                if (setupInst == "") { Info("Falta un paso", "Elige primero dónde instalar (paso 1)."); return; }
                if (!CheckGame(out w, out c)) { Info("Falta un paso", w); return; }
                if (!Core.IsWritableDir(setupInst)) { Info("No puedo escribir ahí", setupInst + "\n\nElige otra carpeta, por ejemplo una en el Escritorio o en D:\\Juegos."); return; }
                if (setupInst.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase))
                { Info("Carpeta no válida", "Windows no deja escribir en «Archivos de programa». Elige otra carpeta."); return; }
                await DoSetup(setupInst, setupGame);
            };
            var row = Gui.H(go);
            if (installed)
            {
                var back = Gui.Btn("Volver sin cambiar", "BtnGhost", () => { setupInst = null; ShowPage("ajustes"); });
                back.Margin = new Thickness(18, 0, 0, 0); back.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(back);
            }
            body.Children.Add(row);
            body.Children.Add(Gui.Gap(Colored(have ? "VODKA ya está en esa carpeta: solo guardo las carpetas." : "Descarga VODKA de su página y sus componentes (DLSS, FSR, XeSS…) de sus autores, y deja los gráficos ajustados a tu PC.", "Mist", "Small", 12.5), 2, 12, 0, 0));

            return Page(installed ? "Carpetas" : "Bienvenido", installed ? null : "Dos carpetas y listo. Lo demás (versión para tu gráfica, ajustes de gráficos y de NVIDIA) lo hago yo.", body);
        }

        static FrameworkElement StepTitle(string n, string text)
        {
            var num = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderBrush = Gui.B("Sodium"), BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 0, 12, 0),
                Child = new TextBlock { Text = n, Foreground = Gui.B("Sodium"), FontFamily = Gui.F("Display"), FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            return Gui.H(num, new TextBlock { Text = text, Style = Gui.S("H3"), FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        }

        static Border PathBox(TextBlock t)
        {
            return new Border { Background = Gui.B("Night"), BorderBrush = Gui.B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Child = t };
        }

        bool CheckGame(out string text, out string color)
        {
            string d = setupGame ?? "";
            if (d == "") { text = "Elige la carpeta del juego."; color = "Mist"; return false; }
            if (!File.Exists(Path.Combine(d, Core.GameExe))) { text = "Aquí no está " + Core.GameExe + "."; color = "Coral"; return false; }
            if (Core.IsInside(setupInst, d)) { text = "VODKA no puede ir dentro de la carpeta del juego. Elige otra en el paso 1."; color = "Coral"; return false; }
            string w = Core.GameWarning(d);
            if (w != null) { text = "Juego encontrado, pero " + w; color = "Sodium"; }
            else { text = "Juego encontrado."; color = "Mint"; }
            return true;
        }
    }
}
