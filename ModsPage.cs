// Página de mods: el catálogo, activar y quitar, y los ajustes de cada mod.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace LarpLauncher
{
    partial class MainWindow
    {
        bool modsRefreshed;

        string ModsCaption()
        {
            var a = Mods.Active(cfg.InstallDir);
            return a.Count == 0 ? "" : ", con " + string.Join(" y ", a.Select(m => m.Name));
        }

        FrameworkElement ModsPage()
        {
            string inst = cfg.InstallDir;
            if (!modsRefreshed && !Capturing)
            {
                modsRefreshed = true;
                Task.Run(() =>
                {
                    try { return Mods.Refresh(inst); }
                    catch (Exception e) { Core.Log("Mods: no he podido ver si hay mods nuevos (" + e.Message + ")"); return false; }
                }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => { if (t.Result && page == "mods") ShowPage("mods"); })));
            }

            var body = new StackPanel();
            ModCatalog cat;
            try { cat = Mods.Catalog(inst); }
            catch (Exception e) { return Page("Mods", "No he podido leer la lista de mods: " + e.Message, body); }
            foreach (var m in cat.Mods) body.Children.Add(Gui.Gap(ModCard(m), 0, 0, 0, 16));
            body.Children.Add(Gui.Gap(Colored("Los mods son de sus autores, no de VODKA ni del launcher. El launcher descarga exactamente la versión que se ha revisado y comprueba que no ha cambiado; "
                + "al quitarlo deja la carpeta de VODKA como estaba. Se ponen al pulsar Jugar.", "Dim", "Small", 12), 4, 4, 0, 4));

            string lead = playing ? "El juego está abierto: los ajustes de cada mod se aplican al momento; activar o quitar, al cerrarlo."
                : "Opcionales. Cada uno se activa y se quita con un botón, y solo cambia tu juego.";
            return Page("Mods", lead, body);
        }

        FrameworkElement ModCard(ModDef m)
        {
            string inst = cfg.InstallDir;
            var state = Mods.StateOf(inst, m);
            var p = new StackPanel();

            // Cabecera: nombre, estado y acción principal.
            var title = Gui.H(Gui.T(m.Name, "H2", 22));
            if (state == ModState.On) title.Children.Add(Badge("Activo", "SodiumInk", "Mint"));
            else if (state == ModState.Removing) title.Children.Add(Badge("Quitándose", "SodiumInk", "Sodium"));
            var head = Gui.V(title, Gui.Gap(Colored("De " + m.Author + (m.Version != "" ? ", versión " + m.Version : ""), "Dim", "Small", 12), 0, 3, 0, 0));

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            Action<Button> act = b => { b.Margin = new Thickness(8, 0, 0, 0); actions.Children.Add(Busy(b)); };
            if (m.TooNew)
                actions.Children.Add(Colored("Necesita una versión más nueva del launcher", "Sodium", "Small", 13));
            else switch (state)
            {
                case ModState.Missing: act(Gui.Btn("Instalar y activar", "BtnAccent", async () => await ModEnable(m))); break;
                case ModState.Off: act(Gui.Btn("Activar", "BtnAccent", async () => await ModEnable(m))); break;
                case ModState.On: act(Gui.Btn("Quitar", "Btn", () => ModRemove(m))); break;
                case ModState.Removing:
                    act(Gui.Btn("Volver a activarlo", "BtnGhost", async () => await ModEnable(m)));
                    act(Gui.Btn("Terminar de quitarlo", "BtnAccent", () => ModFinishRemove(m)));
                    break;
            }
            if (!m.TooNew && Mods.UpdateAvailable(inst, m))
                act(Gui.Btn("Actualizar a la " + m.Version, "Btn", async () => await ModUpdate(m)));
            p.Children.Add(Row(head, actions));

            // Qué hace.
            var summary = Gui.T(m.Summary, "Lead"); summary.Foreground = Gui.B("Foam"); summary.Margin = new Thickness(0, 14, 0, 0);
            p.Children.Add(summary);
            if (!string.IsNullOrEmpty(m.Description)) p.Children.Add(Gui.Gap(Text(m.Description), 0, 6, 0, 0));
            if (!string.IsNullOrEmpty(m.Warning)) { var w = Colored(m.Warning, "Sodium", "Small", 12.5); w.MaxWidth = 720; w.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(Gui.Gap(w, 0, 8, 0, 0)); }

            // Cómo fue la última vez y sus ajustes.
            if (state == ModState.On)
            {
                p.Children.Add(Rule());
                string tail;
                var ok = Mods.LoadedOk(inst, m, out tail);
                if (ok == true) p.Children.Add(StatusLine("La última vez que jugaste se cargó bien.", "Mint"));
                else if (ok == false) p.Children.Add(StatusLine("La última vez se cargó pero no terminó de engancharse al juego. Mira su registro y, si sigue, avisa a su autor.", "Coral"));
                else p.Children.Add(StatusLine("Se pone al pulsar Jugar. " + (m.AfterEnable ?? ""), "Sodium"));
                ((FrameworkElement)p.Children[p.Children.Count - 1]).Margin = new Thickness(0, 0, 0, 4);

                if (m.Settings.Count > 0)
                {
                    p.Children.Add(Gui.Gap(Gui.T("Ajustes del mod", "H3", 15), 0, 16, 0, 2));
                    p.Children.Add(Colored(m.SettingsAtStart ? "Se aplican la próxima vez que abras el juego." : "Se aplican al momento, también con el juego abierto.", "Mist", "Small", 12.5));
                    foreach (var s in m.Settings)
                    {
                        p.Children.Add(new Border { Height = 1, Background = Gui.B("Line"), Margin = new Thickness(0, 12, 0, 12), Opacity = 0.7 });
                        p.Children.Add(ModSettingRow(m, s));
                    }
                }
            }
            else if (state == ModState.Removing)
            {
                p.Children.Add(Rule());
                p.Children.Add(Gui.T("Falta un paso para quitarlo", "H3", 15));
                p.Children.Add(Gui.Gap(Text(m.RemoveSteps ?? ""), 0, 6, 0, 0));
                var now = Busy(Gui.Btn("Quitarlo ya, sin esperar", "BtnDanger", () =>
                {
                    if (!Confirm("Quitar " + m.Name + " ya", "Si tu partida se guardó con el mod puesto, puede quedarse con cosas suyas (ropa, por ejemplo).", "Quitarlo ya", "Cancelar")) return;
                    ModFinishRemove(m, false);
                }));
                now.HorizontalAlignment = HorizontalAlignment.Left; now.Margin = new Thickness(0, 12, 0, 0);
                p.Children.Add(now);
            }

            string copy = m.BackupSaves ? Saves.SnapshotDir(inst, m.Id) : null;
            if (copy != null)
                p.Children.Add(Gui.Gap(Colored("Tus partidas de antes de activarlo están guardadas aparte.", "Mist", "Small", 12.5), 0, 14, 0, 0));

            // Enlaces y créditos.
            var links = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
            var page = Gui.Btn("Página del mod", "BtnGhost", () => OpenUrl(m.Page));
            page.Margin = new Thickness(0, 0, 8, 0);
            links.Children.Add(page);
            string log = Mods.LogPath(inst, m);
            if (log != null && File.Exists(log))
                links.Children.Add(Gui.Btn("Ver su registro", "BtnGhost", () =>
                {
                    try { Process.Start("notepad.exe", "\"" + log + "\""); } catch (Exception e) { Info("No se ha podido abrir", e.Message); }
                }));
            if (copy != null)
            {
                var open = Gui.Btn("Ver la copia de partidas", "BtnGhost", () => OpenUrl(copy));
                open.Margin = new Thickness(8, 0, 0, 0);
                links.Children.Add(open);
            }
            p.Children.Add(links);
            if (!string.IsNullOrEmpty(m.Credits))
                p.Children.Add(Gui.Gap(Colored(m.Credits + (m.License != null ? " Licencia " + m.License + "." : ""), "Dim", "Small", 12), 0, 8, 0, 0));

            return Gui.Card(p);
        }

        static TextBlock Text(string s)
        {
            var t = Gui.T(s, "Small", 13);
            t.LineHeight = 19;
            t.MaxWidth = 720;
            t.HorizontalAlignment = HorizontalAlignment.Left;
            return t;
        }

        FrameworkElement ModSettingRow(ModDef m, ModSetting s)
        {
            string inst = cfg.InstallDir;
            var text = Gui.V(new TextBlock { Text = s.Label, Foreground = Gui.B("Foam"), FontSize = 14.5, FontFamily = Gui.F("Display") });
            if (!string.IsNullOrEmpty(s.Help)) { var h = Gui.T(s.Help, "Small", 12.5); h.Margin = new Thickness(0, 3, 0, 0); h.MaxWidth = 460; h.HorizontalAlignment = HorizontalAlignment.Left; text.Children.Add(h); }
            var choices = s.Choices.Select(c => new Choice(c.Value, c.Label)).ToList();
            string value = Mods.GetSetting(inst, m, s);
            Action<string> set = v =>
            {
                try { Mods.SetSetting(inst, m, s.Key, v); Core.Log("Mod " + m.Name + ": " + s.Key + " = " + v); }
                catch (Exception e) { Info("No se ha podido guardar", e.Message); }
            };
            FrameworkElement control;
            if (choices.Count <= 4)
            {
                var seg = new Seg(choices, m.Id + s.Key);
                seg.Value = value;
                seg.Changed += set;
                control = seg;
            }
            else
            {
                var pk = new Picker(choices) { MinWidth = 160 };
                pk.Value = value;
                pk.Changed += set;
                control = pk;
            }
            return Row(text, control);
        }

        // ---------- acciones ----------
        async Task ModEnable(ModDef m)
        {
            if (busy) return;
            string inst = cfg.InstallDir;
            var clash = Mods.Clash(inst, m);
            if (clash != null)
            {
                Info("Choca con otro mod", m.Name + " y " + clash.Name + " usan el mismo archivo. Quita " + clash.Name + " antes.");
                return;
            }
            SetBusy(true);
            try
            {
                if (!Mods.Downloaded(inst, m))
                {
                    Status("Descargando " + m.Name, -1);
                    await Task.Run(() => Mods.Download(inst, m, Status));
                }
                Mods.Enable(inst, m);
                if (!Core.EngineRunning())
                {
                    var warn = await Task.Run(() => Mods.Apply(inst));
                    if (warn.Count > 0) { SetBusy(false); Info("Aviso", string.Join("\n\n", warn)); }
                }
            }
            catch (Exception e)
            {
                Core.Log("Mods: " + e.Message);
                SetBusy(false);
                Info("No se ha podido activar " + m.Name, e.Message);
            }
            finally { SetBusy(false); }
            ShowPage("mods");
            if (Mods.StateOf(inst, m) == ModState.On && !Mods.EverLoaded(inst, m) && !string.IsNullOrEmpty(m.AfterEnable))
                Info(m.Name + " activado", "Se pone la próxima vez que pulses Jugar.\n\n" + m.AfterEnable);
        }

        async Task ModUpdate(ModDef m)
        {
            if (busy) return;
            if (Core.EngineRunning()) { Info("El juego está abierto", "Ciérralo antes de actualizar el mod."); return; }
            string inst = cfg.InstallDir;
            SetBusy(true);
            try
            {
                await Task.Run(() => Mods.Download(inst, m, Status));
                var warn = await Task.Run(() => Mods.Apply(inst));
                if (warn.Count > 0) { SetBusy(false); Info("Aviso", string.Join("\n\n", warn)); }
            }
            catch (Exception e) { SetBusy(false); Info("No se ha podido actualizar " + m.Name, e.Message); }
            finally { SetBusy(false); }
            ShowPage("mods");
        }

        void ModRemove(ModDef m)
        {
            string inst = cfg.InstallDir;
            if (Mods.EverLoaded(inst, m) && m.OffKey != null)
            {
                if (!Confirm("Quitar " + m.Name, (m.RemoveSteps ?? "") + "\n\n¿Lo apago ya?", "Apagarlo", "Cancelar")) return;
                try { Mods.StartRemoving(inst, m); }
                catch (Exception e) { Info("No se ha podido apagar", e.Message); return; }
            }
            else
            {
                if (Mods.EverLoaded(inst, m) && !string.IsNullOrEmpty(m.RemoveSteps))
                {
                    if (Confirm("Quitar " + m.Name, m.RemoveSteps, "Quitar", "Cancelar")) ModFinishRemove(m, false);
                    return;
                }
                if (!Confirm("Quitar " + m.Name, "No lo has usado en ninguna partida, así que se quita sin más. Puedes volver a activarlo cuando quieras.", "Quitar", "Cancelar")) return;
                ModFinishRemove(m, false);
                return;
            }
            ShowPage("mods");
        }

        void ModFinishRemove(ModDef m, bool ask = true)
        {
            string inst = cfg.InstallDir;
            if (ask && !Confirm("Terminar de quitar " + m.Name, "¿Ya has guardado y vuelto a cargar tu partida con el mod apagado, como se explica arriba?", "Sí, quitarlo", "Todavía no")) return;
            if (Core.EngineRunning()) { Info("El juego está abierto", "Ciérralo y vuelve a pulsar el botón."); return; }
            try
            {
                Mods.Remove(inst, m);
                var warn = Mods.Apply(inst);
                if (warn.Count > 0) Info("Aviso", string.Join("\n\n", warn));
            }
            catch (Exception e) { Info("No se ha podido quitar", e.Message); }
            ShowPage("mods");
        }
    }
}
