// Ajustes gráficos y de rendimiento que el launcher sabe cambiar, en tres sitios:
//   settings.ini (Rampa\data\7952987A): los del menú F10 de VODKA (crates/larp-game/src/settings.rs, SETTINGS). Se edita
//     como lo hace el launcher de VODKA (launcher/src-tauri/src/settings.rs): solo la línea de la clave, conservando su
//     comentario; si falta, va al final de su sección. Aquí van también los fps, la ventana y el HDR: si se dieran por
//     su variable (LARP_FRAME_RATE…), VODKA los fijaría y el menú F10 ya no los podría cambiar.
//   Variables LARP_* que el launcher pone al arrancar (Config.Env), para lo que no tiene sitio en settings.ini.
//   LarpLauncher.ini: consola (Series S/X), resolución, presupuesto de texturas e intro, que van al arrancar vodka.exe
//   (--console, LARP_RESOLUTION, --stream-budget, -skipToIIS). La resolución solo se puede dar así: VODKA no la lee
//   de settings.ini ni está en F10 (el juego hace su ventana una vez, al empezar).
// Los perfiles (Mínimo… Ultra) son conjuntos de valores de este catálogo, elegidos según el PC.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpLauncher
{
    enum Store { Settings, Env, Config }

    class Choice
    {
        public string Value, Label;
        public Choice(string v, string l) { Value = v; Label = l; }
    }

    class SettingDef
    {
        public string Key = "";          // clave de settings.ini, nombre LARP_* o clave del launcher (consola, fps, memoria, intro)
        public Store Store;
        public string Section = "picture";
        public string Group = "";
        public string Label = "", Help = "";
        public bool Tested = true;       // false: [untested] en settings.ini (VODKA no sabe aún su efecto)
        public bool AtStart;             // se aplica al arrancar el juego (no al momento)
        public List<Choice> Choices = new List<Choice>();
        public Func<Hardware, bool> Shown = h => true;

        public string LabelOf(string v)
        {
            var c = Choices.FirstOrDefault(x => x.Value == v);
            return c != null ? c.Label : v;
        }
    }

    // settings.ini de VODKA, línea a línea.
    class SettingsFile
    {
        public readonly string Path;
        List<string> lines = new List<string>();

        public SettingsFile(string installDir)
        {
            Path = System.IO.Path.Combine(Core.HomeDir(installDir), "data", Saves.TitleId, "settings.ini");
            if (File.Exists(Path)) lines = File.ReadAllLines(Path, Encoding.UTF8).ToList();
        }

        public bool Exists { get { return File.Exists(Path); } }

        static bool Entry(string line, out string key, out string value)
        {
            key = value = null;
            string t = line.Trim().TrimStart('﻿');
            if (t == "" || t[0] == ';' || t[0] == '#' || t[0] == '[') return false;
            int eq = t.IndexOf('=');
            if (eq <= 0) return false;
            key = t.Substring(0, eq).Trim().ToLowerInvariant();
            value = Regex.Split(t.Substring(eq + 1), "[;#]")[0].Trim();
            return true;
        }

        public bool Changed { get; private set; }

        // Si una clave está repetida, VODKA se queda con la última: aquí también.
        int LastLine(string key)
        {
            string k, v;
            for (int i = lines.Count - 1; i >= 0; i--) if (Entry(lines[i], out k, out v) && k == key) return i;
            return -1;
        }

        public string Get(string key)
        {
            int i = LastLine(key);
            if (i < 0) return "default";
            string k, v; Entry(lines[i], out k, out v);
            return v == "" ? "default" : v;
        }

        // Quita la clave (todas sus líneas) con los comentarios pegados encima, que en el archivo de VODKA (y en el de
        // LarpCity) son su explicación; y una línea en blanco, si quedarían dos seguidas. Devuelve el valor que valía,
        // o null si no estaba.
        public string Remove(string key)
        {
            string found = null, k, v;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if (!Entry(lines[i], out k, out v) || k != key) continue;
                if (found == null) found = v;
                lines.RemoveAt(i);
                int j = i - 1;
                while (j >= 0 && lines[j].TrimStart().StartsWith(";")) { lines.RemoveAt(j); j--; }
                if (j >= 0 && lines[j].Trim() == "" && (j + 1 >= lines.Count || lines[j + 1].Trim() == "")) lines.RemoveAt(j);
                i = Math.Min(j + 1, lines.Count);
                Changed = true;
            }
            return found;
        }

        // Quita la sección [section] si ya no le queda ninguna clave: su cabecera con los comentarios pegados encima, y lo
        // que haya dentro (comentarios y líneas en blanco).
        public void DropIfEmpty(string section)
        {
            int at = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (at < 0) return;
            int end = lines.FindIndex(at + 1, l => l.Trim().StartsWith("["));
            if (end < 0) end = lines.Count;
            string k, v;
            for (int i = at + 1; i < end; i++) if (Entry(lines[i], out k, out v)) return;
            // Los comentarios de encima, si no son los de la última clave de la sección anterior (esos van pegados a ella).
            int start = at;
            while (start > 0 && lines[start - 1].TrimStart().StartsWith(";")) start--;
            if (start > 0 && Entry(lines[start - 1], out k, out v)) start = at;
            lines.RemoveRange(start, end - start);
            while (start > 0 && lines[start - 1].Trim() == "" && (start == lines.Count || lines[start].Trim() == "")) { lines.RemoveAt(start - 1); start--; }
            Changed = true;
        }

        public void Set(string key, string value, string section)
        {
            if (Get(key) == value && LastLine(key) >= 0) return;
            Changed = true;
            int at0 = LastLine(key);
            if (at0 >= 0)
            {
                string rest = lines[at0].Substring(lines[at0].IndexOf('=') + 1);
                var cm = Regex.Match(rest, "[;#].*$");
                lines[at0] = key + " = " + value + (cm.Success ? " " + cm.Value.TrimEnd() : "");
                return;
            }
            string k, v;
            string header = "[" + section + "]";
            int at = lines.FindIndex(l => l.Trim() == header);
            if (at < 0)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Trim() != "") lines.Add("");
                lines.Add(header);
                lines.Add(key + " = " + value);
                return;
            }
            int end = lines.FindIndex(at + 1, l => l.Trim().StartsWith("["));
            if (end < 0) end = lines.Count;
            int last = at;
            for (int i = at + 1; i < end; i++) if (Entry(lines[i], out k, out v)) last = i;
            lines.Insert(last + 1, key + " = " + value);
        }

        public void Save()
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            if (!File.Exists(Path) && lines.All(l => !l.TrimStart().StartsWith(";")))
                lines.InsertRange(0, new[] { "; Ajustes de VODKA para este juego. El menú del juego (F10) y Rampa los cambian aquí.", "" });
            File.WriteAllText(Path, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
        }
    }

    // Lee y escribe cualquier ajuste del catálogo, venga de donde venga.
    class SettingsStore
    {
        readonly Config cfg;
        readonly SettingsFile file;
        public SettingsStore(Config cfg) { this.cfg = cfg; file = new SettingsFile(cfg.InstallDir); }

        public string Get(SettingDef d)
        {
            switch (d.Store)
            {
                case Store.Settings: return file.Get(d.Key);
                case Store.Env: { string v; return cfg.Env.TryGetValue(d.Key, out v) && v != "" ? v : "default"; }
                default:
                    switch (d.Key)
                    {
                        case "consola": return cfg.Console == "" ? "s" : cfg.Console;
                        case "resolution": return cfg.Resolution;
                        case "memoria": return cfg.Memory;
                        case "intro": return cfg.Intro ? "on" : "off";
                    }
                    return "";
            }
        }

        // No guarda: llama a Save() después de una o varias.
        public void Set(SettingDef d, string value)
        {
            switch (d.Store)
            {
                case Store.Settings: file.Set(d.Key, value, d.Section); break;
                case Store.Env: if (value == "default") cfg.Env.Remove(d.Key); else cfg.Env[d.Key] = value; break;
                default:
                    switch (d.Key)
                    {
                        case "consola": cfg.Console = value; break;
                        case "resolution": cfg.Resolution = Catalog.Resolutions.Contains(value) ? value : "default"; break;
                        case "memoria": cfg.Memory = value; break;
                        case "intro": cfg.Intro = value == "on"; break;
                    }
                    break;
            }
        }

        public void Save() { file.Save(); cfg.Save(); }
    }

    static class Catalog
    {
        public const string Screen = "Consola y pantalla", Scaling = "Reescalado y fluidez", Vram = "Memoria de vídeo",
            World = "Mundo (procesador)", Quality = "Calidad del juego", Advanced = "Avanzado";
        public static readonly string[] Groups = { Screen, Scaling, Vram, World, Quality, Advanced };

        // Las de LARP_RESOLUTION que admite VODKA (crates/larp-game/src/settings.rs, la opción resolution). Las que el juego
        // no tiene en su lista (16:10 y 3440x1440) las pone VODKA con sus parches de cualquier resolución.
        public static readonly string[] Resolutions = { "1280x720", "1280x800", "1664x936", "1680x1050", "1920x1080", "1920x1200",
            "2560x1440", "2560x1600", "3440x1440", "3840x2160", "3840x2400" };

        // Lo que hace el juego sin LARP_RESOLUTION: la de sus ajustes guardados, que de serie es 4K (se ve en el play.log:
        // «back-buffer block … for a 3840x2160 output»).
        public const string GameResolution = "3840x2160";

        // El límite de fps de ahora (frame_rate en settings.ini); el del juego, si no hay, es 30.
        public static int TargetFps(Config cfg)
        {
            int f;
            return int.TryParse(new SettingsFile(cfg.InstallDir).Get("frame_rate"), out f) && f > 0 ? f : 30;
        }

        static List<Choice> C(params string[] pairs)
        {
            var l = new List<Choice>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) l.Add(new Choice(pairs[i], pairs[i + 1]));
            return l;
        }

        static readonly List<Choice> Levels = C("default", "Del juego", "low", "Baja", "medium", "Media", "high", "Alta", "ultra", "Ultra");

        public static readonly List<SettingDef> All = Build();

        public static SettingDef Find(string key) { return All.First(d => d.Key == key); }

        static List<SettingDef> Build()
        {
            var l = new List<SettingDef>();
            Func<SettingDef, SettingDef> add = d => { l.Add(d); return d; };

            // ---- Consola y pantalla ----
            add(new SettingDef { Key = "consola", Store = Store.Config, Group = Screen, AtStart = true, Label = "Consola que imita",
                Help = "Series S pide mucha menos memoria de vídeo y menos gráfica. Series X tiene más detalle y necesita una gráfica de 16 GB.",
                Choices = C("s", "Xbox Series S", "x", "Xbox Series X") });
            add(new SettingDef { Key = "resolution", Store = Store.Config, Group = Screen, AtStart = true, Label = "Resolución",
                Help = "Tamaño de la imagen y de la ventana. Junto con el reescalado, es lo que más pesa en el rendimiento. Va al arrancar el juego: el menú F10 no la tiene. "
                     + "La del juego suele ser 4K, que es la más exigente.",
                Choices = C("default", "La del juego (suele ser 4K)",
                            "1280x720", "720p (1280×720)", "1280x800", "1280×800 (16:10)", "1664x936", "936p (1664×936)", "1680x1050", "1680×1050 (16:10)",
                            "1920x1080", "1080p (1920×1080)", "1920x1200", "1920×1200 (16:10)", "2560x1440", "1440p (2560×1440)", "2560x1600", "2560×1600 (16:10)",
                            "3440x1440", "3440×1440 panorámica", "3840x2160", "4K (3840×2160)", "3840x2400", "3840×2400 (16:10)") });
            add(new SettingDef { Key = "display_mode", Group = Screen, Label = "Ventana",
                Help = "Sin bordes ocupa toda la pantalla y cambia de programa al momento. Alt+Intro cambia entre los dos mientras juegas.",
                Choices = C("default", "Pantalla completa sin bordes", "windowed", "En ventana") });
            add(new SettingDef { Key = "frame_rate", Group = Screen, Label = "Límite de fotogramas por segundo",
                Help = "El máximo que intenta el juego. En una gráfica justa, 30 o 40 estables se juegan mejor que 60 a tirones. También se cambia en F10.",
                Choices = C("default", "El del juego (30)", "20", "20", "30", "30", "40", "40", "60", "60") });
            add(new SettingDef { Key = "hdr", Group = Screen, AtStart = true, Label = "HDR",
                Help = "Solo si tu pantalla tiene HDR y está activado en Windows. Si no, el juego sale normal.",
                Choices = C("default", "No", "on", "Sí") });

            // ---- Reescalado y fluidez ----
            add(new SettingDef { Key = "upscaler", Group = Scaling, Label = "Reescalado",
                Help = "Dibuja la imagen más pequeña y la amplía: es lo que más rendimiento da. VODKA usa DLSS en las NVIDIA. "
                     + "El del juego (TAAU) no deja elegir la calidad.",
                Choices = C("default", "Automático (DLSS)", "dlss", "NVIDIA DLSS", "fsr", "AMD FSR", "xess", "Intel XeSS", "off", "El del juego (TAAU)") });
            add(new SettingDef { Key = "upscaler_mode", Group = Scaling, Label = "Calidad del reescalado",
                Help = "A qué parte de la resolución se dibuja antes de ampliar. Nativa 100 %, Ultra calidad 77 %, Calidad 67 %, Equilibrado 58 %, Rendimiento 50 %, Ultra rendimiento 33 %. "
                     + "Con Series S, Nativa solo va con DLSS y hasta 1440p.",
                Choices = C("default", "Rendimiento (por defecto)", "native", "Nativa (DLAA)", "ultra quality", "Ultra calidad", "quality", "Calidad",
                            "balanced", "Equilibrado", "performance", "Rendimiento", "ultra performance", "Ultra rendimiento") });
            add(new SettingDef { Key = "upscaler_sharpening", Group = Scaling, Label = "Nitidez",
                Help = "Afila la imagen reescalada. Útil con Rendimiento o Ultra rendimiento. Con el reescalado del juego no hace nada.",
                Choices = C("default", "Poca (por defecto)", "off", "Sin nitidez", "0.1", "Muy poca", "0.4", "Media", "0.6", "Bastante", "0.8", "Mucha", "1", "Máxima") });
            add(new SettingDef { Key = "ray_reconstruction", Group = Scaling, Label = "Ray Reconstruction de DLSS", Shown = h => h.Class.Dlss,
                Help = "DLSS limpia los reflejos y las sombras con trazado de rayos. Se ven mejor, pero cuesta bastante a la gráfica: quítalo si vas justo.",
                Choices = C("default", "No (por defecto)", "on", "Sí") });
            add(new SettingDef { Key = "frame_generation", Group = Scaling, Label = "Generación de fotogramas",
                Help = "Inventa imágenes entre las del juego: se ve más fluido, pero no responde antes y gasta algo de memoria de vídeo. Necesita DLSS, FSR o XeSS.",
                Choices = C("default", "No", "2x", "2x", "3x", "3x", "4x", "4x") });
            add(new SettingDef { Key = "frame_generator", Group = Scaling, Label = "Quién genera los fotogramas",
                Help = "DLSS en RTX 40 y 50, y en RTX 20 y 30 con el desbloqueo que pone VODKA. FSR (solo 2x) en cualquier gráfica. XeSS hace 2x en NVIDIA.",
                Choices = C("default", "Automático (DLSS)", "dlss", "DLSS", "fsr", "FSR", "xess", "Intel XeSS") });
            add(new SettingDef { Key = "reflex", Group = Scaling, Label = "NVIDIA Reflex", Shown = h => h.Gpu != null && h.Gpu.Vendor == "nvidia",
                Help = "Reduce el retraso entre el mando y la pantalla. Boost además mantiene la gráfica a tope de reloj.",
                Choices = C("default", "Activado (por defecto)", "off", "Desactivado", "boost", "Boost") });
            add(new SettingDef { Key = "motion_blur", Group = Scaling, Label = "Desenfoque de movimiento",
                Choices = C("default", "El del juego", "off", "Desactivado", "on", "Activado") });

            // ---- Memoria de vídeo ----
            add(new SettingDef { Key = "memoria", Store = Store.Config, Group = Vram, AtStart = true, Label = "Presupuesto de texturas",
                Help = "Memoria que usa el juego para texturas y modelos que carga sobre la marcha. Más bajo evita cierres y tirones en gráficas de 8 GB o menos; demasiado bajo hace que las texturas se vean borrosas a ratos.",
                Choices = C("auto", "Automático", "default", "El del juego", "3500", "3.500 MB", "3000", "3.000 MB", "2500", "2.500 MB", "2000", "2.000 MB", "1500", "1.500 MB") });
            add(new SettingDef { Key = "texture_detail", Group = Vram, Label = "Detalle de texturas",
                Help = "Cada nivel menos quita unas tres cuartas partes de la memoria de las texturas cercanas.",
                Choices = C("default", "Completo", "1 level down", "Un nivel menos", "2 levels down", "Dos niveles menos") });
            add(new SettingDef { Key = "LARP_KEPT_MIPS_MB", Store = Store.Env, Group = Vram, AtStart = true, Label = "Reserva de texturas sin usar",
                Help = "Texturas que VODKA guarda por si vuelves a una zona. Menos deja más memoria libre, a cambio de recargarlas.",
                Choices = C("default", "Automática", "128", "128 MB", "256", "256 MB", "512", "512 MB") });

            // ---- Mundo: lo que carga al procesador ----
            add(new SettingDef { Key = "draw_scale", Group = World, Label = "Distancia de dibujado",
                Help = "Hasta dónde se ven los objetos y la hierba con detalle. Menos de 100 % quita además objetos pequeños: alivia al procesador. Se cambia al momento.",
                Choices = C("default", "100 % (por defecto)", "50%", "50 %", "60%", "60 %", "70%", "70 %", "80%", "80 %", "90%", "90 %", "125%", "125 %", "150%", "150 %") });
            add(new SettingDef { Key = "traffic_density", Group = World, Label = "Tráfico",
                Help = "Cuántos coches circulan y están aparcados. Menos alivia al procesador, sobre todo al conducir rápido.",
                Choices = C("default", "100 % (por defecto)", "25%", "25 %", "50%", "50 %", "75%", "75 %", "125%", "125 %", "150%", "150 %") });
            add(new SettingDef { Key = "crowd_density", Group = World, Label = "Gente por la calle",
                Help = "Cuántos peatones hay. Menos alivia al procesador en las zonas con mucha gente.",
                Choices = C("default", "100 % (por defecto)", "25%", "25 %", "50%", "50 %", "75%", "75 %", "125%", "125 %", "150%", "150 %") });

            // ---- Calidad (sin probar por VODKA) ----
            Action<string, string, string> q = (key, label, help) => add(new SettingDef { Key = key, Section = "untested", Group = Quality, Tested = false,
                Label = label, Help = help, Choices = Levels });
            q("rt_directional_shadows", "Sombras del sol con trazado de rayos", "Las que más cuestan en muchas gráficas.");
            q("rt_local_shadows", "Sombras de luces con trazado de rayos", "Farolas, faros y demás luces.");
            q("global_illumination_quality", "Iluminación global", "La luz que rebota. Cuesta mucho a la gráfica.");
            q("directional_shadow_quality", "Sombras del sol", "");
            q("shadow_soft_shadows", "Sombras suaves", "");
            q("reflection_quality", "Reflejos", "Se aplica al volver a abrir el juego.");
            q("volumetrics_quality", "Niebla y rayos de luz", "");
            q("water_quality", "Agua", "");
            q("particle_quality", "Partículas", "Humo, polvo, chispas.");
            q("tree_quality", "Árboles", "");
            add(new SettingDef { Key = "grass_lod", Section = "untested", Group = Quality, Tested = false, Label = "Distancia de la hierba",
                Choices = C("default", "Del juego", "0.5", "Corta", "0.75", "Media", "1", "Normal", "1.5", "Larga") });

            // ---- Avanzado ----
            add(new SettingDef { Key = "LARP_PRELOAD_THREADS", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Hilos para preparar los gráficos",
                Help = "Cuántos núcleos compilan los gráficos. Cada hilo gasta medio GB de RAM mientras compila: con 16 GB, mejor Pocos o Medio.",
                Choices = C("default", "Automático", "low", "Pocos", "medium", "Medio", "high", "Muchos") });
            add(new SettingDef { Key = "LARP_MFG_UNLOCKER", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Desbloqueo de la generación de fotogramas DLSS",
                Shown = h => h.Class.Dlss && !h.Class.MultiFrameGen,
                Help = "VODKA lo pone para que las RTX 20 y 30 tengan la de DLSS y las RTX 40 la de 3x y 4x (luego elígela en Reescalado y fluidez). Si te da problemas, quítalo.",
                Choices = C("default", "Puesto (por defecto)", "off", "Quitado") });
            add(new SettingDef { Key = "LARP_DLSS_PRESET", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Modelo de DLSS",
                Shown = h => h.Class.Dlss, Help = "Por defecto, K. L y M son modelos más nuevos: alguno puede verse más nítido y costar algo más.",
                Choices = C("default", "K (por defecto)", "L", "L", "M", "M") });
            add(new SettingDef { Key = "LARP_RT", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Trazado de rayos",
                Help = "Apagado, la gráfica se ahorra los rayos (luces, sombras y reflejos) y en las gráficas justas da bastantes más fps. A cambio los interiores se ven peor: luz rara y ventanas que deslumbran. Es experimental: si algo falla, vuelve a Activado.",
                Choices = C("default", "Activado (por defecto)", "off", "Apagado (experimental)") });
            add(new SettingDef { Key = "LARP_PERF_OVERLAY", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Panel de rendimiento al empezar",
                Help = "El que sale con F9: fotogramas, tiempos y memoria.",
                Choices = C("default", "No", "1", "Sí") });
            add(new SettingDef { Key = "intro", Store = Store.Config, Group = Advanced, AtStart = true, Label = "Vídeo de introducción",
                Choices = C("off", "Saltarlo", "on", "Verlo") });
            return l;
        }
    }

    class Profile
    {
        public string Id = "", Name = "", Blurb = "";
        public Func<Hardware, Dictionary<string, string>> Values;
    }

    static class Profiles
    {
        // Lo que tocan los perfiles. El resto de ajustes no lo cambia ningún perfil.
        public static readonly string[] Keys = { "consola", "resolution", "frame_rate", "upscaler", "upscaler_mode", "upscaler_sharpening",
            "ray_reconstruction", "frame_generation", "frame_generator", "memoria", "texture_detail", "LARP_KEPT_MIPS_MB",
            "draw_scale", "traffic_density", "crowd_density", "LARP_DLSS_PRESET" };

        static int[] Size(string res)
        {
            var m = Regex.Match(res ?? "", @"^(\d+)x(\d+)$");
            return m.Success ? new[] { int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value) } : null;
        }

        // La más grande de las de VODKA que no pasa de maxH ni de la pantalla, con la forma de la pantalla (16:9, 16:10,
        // 21:9); si la pantalla tiene otra (32:9…), en 16:9.
        public static string Res(Hardware h, int maxH)
        {
            int w = h.ScreenW > 0 ? h.ScreenW : 1920, ht = h.ScreenH > 0 ? h.ScreenH : 1080;
            double aspect = (double)w / ht;
            var all = Catalog.Resolutions.Select(r => new { R = r, S = Size(r) }).ToList();
            Func<double, bool> fits = a => Math.Abs(a - aspect) < 0.03;
            var shaped = all.Where(o => fits((double)o.S[0] / o.S[1])).ToList();
            if (shaped.Count == 0) shaped = all.Where(o => o.S[0] * 9 == o.S[1] * 16).ToList();
            var best = shaped.Where(o => o.S[1] <= maxH && o.S[0] <= Math.Max(w, 1280) && o.S[1] <= Math.Max(ht, 720)).LastOrDefault() ?? shaped[0];
            return best.R;
        }

        static Dictionary<string, string> Make(Hardware h, string console, int maxH, string fps, string mode, string sharpen, bool rr, bool fg, string mem, string tex, string mips,
            string draw = "default", string density = "default", string preset = "default")
        {
            bool nv = h.Gpu != null && h.Gpu.Vendor == "nvidia" && h.Class.Dlss;
            var d = new Dictionary<string, string>();
            d["consola"] = console;
            d["resolution"] = Res(h, maxH);
            d["frame_rate"] = fps;
            d["upscaler"] = nv ? "dlss" : "fsr";
            d["upscaler_mode"] = mode;
            d["upscaler_sharpening"] = sharpen;
            d["ray_reconstruction"] = rr && nv ? "on" : "default";
            d["frame_generation"] = fg ? "2x" : "default";
            d["frame_generator"] = fg ? (h.Class.DlssFrameGen ? "dlss" : "fsr") : "default";
            d["memoria"] = mem;
            d["texture_detail"] = tex;
            d["LARP_KEPT_MIPS_MB"] = mips;
            d["draw_scale"] = draw;
            d["traffic_density"] = density;
            d["crowd_density"] = density;
            d["LARP_DLSS_PRESET"] = nv ? preset : "default";
            return d;
        }

        public static readonly List<Profile> All = new List<Profile>
        {
            // 6 GB: las texturas se bajan dos niveles en origen y el juego conserva su presupuesto. Recortar el presupuesto
            // (como se hacía hasta la v1.5) deja al juego pidiendo texturas que no caben: tirones y texturas borrosas o negras.
            // Patata: lo menos que pide memoria de vídeo, para que una gráfica de 6 GB no parpadee. Con las texturas dos niveles
            // menos (el máximo de VODKA) su presión de memoria ya no sube y baja la calidad de las texturas a ratos
            // (cardmem.rs, band_drop); sin generación de fotogramas y con menos mundo, coches y gente, queda sitio para los
            // modelos que el juego carga, que son los que desaparecen y vuelven cuando no caben.
            // Con DLSS, 1080p en Ultra rendimiento con el modelo L (el de NVIDIA para ese modo): la gráfica dibuja 640×368,
            // menos de la mitad que 720p en Calidad (854×480), y DLSS lo reconstruye a 1080p, que se ve mejor que una salida
            // de 720p. En una RTX 3050 de 6 GB, 1080p en Calidad (dibujando a 720p) se quedaba en 15 fps esperando a la
            // gráfica. Sin DLSS, FSR desde tan poco se ve mal: 720p en Calidad.
            new Profile { Id = "patata", Name = "Patata", Blurb = "Para gráficas de 6 GB o flojas que parpadean o van a tirones: 30 fps, reescalado al máximo, texturas dos niveles menos, menos distancia, tráfico y gente.",
                Values = h => h.Gpu != null && h.Gpu.Vendor == "nvidia" && h.Class.Dlss
                    ? Make(h, "s", 1080, "30", "ultra performance", "0.4", false, false, "default", "2 levels down", "128", "70%", "50%", "L")
                    : Make(h, "s", 720, "30", "quality", "0.4", false, false, "default", "2 levels down", "128", "70%", "50%") },
            new Profile { Id = "minimo", Name = "Mínimo", Blurb = "Para gráficas de 6 GB o justas: 1080p, 30 fps, texturas dos niveles menos.",
                Values = h => Make(h, "s", 1080, "30", "performance", "0.4", false, false, "default", "2 levels down", "128") },
            new Profile { Id = "bajo", Name = "Bajo", Blurb = "Para gráficas de 8 GB: 1080p, 40 fps y menos memoria de texturas.",
                Values = h => Make(h, "s", 1080, "40", "performance", "0.4", false, false, "2500", "default", "default") },
            new Profile { Id = "equilibrado", Name = "Equilibrado", Blurb = "Hasta 1440p a 60 fps, con generación de fotogramas si tu gráfica la tiene.",
                Values = h => Make(h, "s", 1440, "60", "performance", "default", false, h.Class.DlssFrameGen, "auto", "default", "default") },
            new Profile { Id = "alto", Name = "Alto", Blurb = "Como Series X, hasta 1440p con reescalado Equilibrado. Para gráficas de 16 GB.",
                Values = h => Make(h, "x", 1440, "60", "balanced", "default", false, h.Class.DlssFrameGen, "auto", "default", "default") },
            new Profile { Id = "ultra", Name = "Ultra", Blurb = "Series X hasta 4K con reescalado Calidad y Ray Reconstruction. Solo gráficas muy potentes de 16 GB o más.",
                Values = h => Make(h, "x", 2160, "60", "quality", "default", true, h.Class.DlssFrameGen, "auto", "default", "default") },
        };

        public static Profile Find(string id) { return All.FirstOrDefault(p => p.Id == id); }

        // El perfil cuyos valores coinciden con los de ahora, o null (personalizado).
        public static Profile Current(SettingsStore st, Hardware h)
        {
            foreach (var p in All)
            {
                var v = p.Values(h);
                if (v.All(kv => Same(kv.Key, st.Get(Catalog.Find(kv.Key)), kv.Value, h))) return p;
            }
            return null;
        }

        // "default" y lo que VODKA hace por defecto son lo mismo.
        static bool Same(string key, string now, string want, Hardware h)
        {
            if (now == want) return true;
            Func<string[], bool> both = vals => vals.Contains(now) && vals.Contains(want);
            switch (key)
            {
                case "upscaler_mode": return both(new[] { "default", "performance" });
                case "upscaler_sharpening": return both(new[] { "default", "0.2" });
                case "upscaler": return both(new[] { "default", h.Gpu != null && h.Gpu.Vendor == "nvidia" && h.Class.Dlss ? "dlss" : "fsr" });
                case "ray_reconstruction": return both(new[] { "default", "off" });
                case "draw_scale": case "traffic_density": case "crowd_density": return both(new[] { "default", "100%" });
                case "LARP_DLSS_PRESET": return both(new[] { "default", "", "K" });
                case "LARP_KEPT_MIPS_MB": case "texture_detail": case "frame_generation": case "frame_generator":
                    return both(new[] { "default", "", "full", "off" });
            }
            return false;
        }

        public static void Apply(Profile p, SettingsStore st, Hardware h, Config cfg)
        {
            foreach (var kv in p.Values(h)) st.Set(Catalog.Find(kv.Key), kv.Value);
            cfg.Profile = p.Id;
            st.Save();
            Core.Log("Perfil gráfico «" + p.Name + "» aplicado: " + string.Join(", ", p.Values(h).Select(kv => kv.Key + "=" + kv.Value)));
        }

        // "1440p", "4K", "1920×1200".
        public static string ShortRes(string res)
        {
            switch (res)
            {
                case "default": return "4K";
                case "1280x720": return "720p";
                case "1664x936": return "936p";
                case "1920x1080": return "1080p";
                case "2560x1440": return "1440p";
                case "3840x2160": return "4K";
            }
            return (res ?? "").Replace("x", "×");
        }

        // Resumen de una línea de cómo está ahora: "1440p, DLSS en Rendimiento, generación 2x, 60 fps".
        public static string Summary(SettingsStore st)
        {
            var parts = new List<string>();
            parts.Add(ShortRes(st.Get(Catalog.Find("resolution"))));
            string up = st.Get(Catalog.Find("upscaler")), mode = st.Get(Catalog.Find("upscaler_mode"));
            if (up == "off") parts.Add("reescalado del juego");
            else
            {
                string upName = up == "fsr" ? "FSR" : up == "xess" ? "XeSS" : "DLSS";
                parts.Add(upName + " en " + Catalog.Find("upscaler_mode").LabelOf(mode).Replace(" (por defecto)", "").Replace(" (DLAA)", ""));
            }
            if (st.Get(Catalog.Find("ray_reconstruction")) == "on") parts.Add("Ray Reconstruction");
            string fg = st.Get(Catalog.Find("frame_generation"));
            if (fg != "default" && fg != "off") parts.Add("generación " + fg);
            string fps = st.Get(Catalog.Find("frame_rate"));
            parts.Add((fps == "default" ? "30" : fps) + " fps");
            return string.Join(", ", parts);
        }
    }

    // Pone en su sitio lo que dejaron Rampa 2.0.0 y LarpCity donde VODKA no lo lee, o donde le impide a F10 cambiarlo.
    // Se puede llamar siempre: si ya está todo en su sitio, no toca nada.
    static class SettingsMigration
    {
        // Claves de settings.ini que eran de LarpCity y VODKA no conoce: las ignora y avisa de cada una en cada arranque.
        static readonly string[] LarpCityKeys = {
            "language", "hud_placement", "hud_scale", "exposure", "nvapi_cvv", "decoration_texture_shift", "object_detail_distance",
            "texture_distance_all", "texture_distance_high_mat", "texture_distance_medium_mat", "texture_distance_low_mat",
            "texture_distance_buildings", "texture_distance_objects", "texture_distance_hd_models", "texture_distance_lone_hd",
            "texture_distance_distant", "texture_distance_far_1", "texture_distance_far_2", "texture_distance_far_3", "texture_distance_far_4",
            "texture_upgrades_a_frame", "people_texture_limit", "people_props_texture_limit", "vehicle_texture_limit", "weapon_texture_limit",
            "texture_level_bias", "pipeline_cache_dir", "keep_graphics_pipelines" };

        static readonly string[] FrameRates = { "20", "30", "40", "60" };

        public static void Run(Config cfg)
        {
            if (string.IsNullOrEmpty(cfg.InstallDir)) return;
            try { Tidy(cfg); }
            catch (Exception e) { Core.Log("No pude ordenar los ajustes de VODKA: " + e.Message); }
        }

        static void Tidy(Config cfg)
        {
            var file = new SettingsFile(cfg.InstallDir);
            var notes = new List<string>();
            bool cfgChanged = false;
            Func<string, string> asRes = v => { string r = (v ?? "").Trim().ToLowerInvariant(); return Catalog.Resolutions.Contains(r) ? r : null; };

            // La resolución: Rampa 2.0.0 la escribía en settings.ini y VODKA solo la toma de LARP_RESOLUTION.
            string res = file.Remove("resolution");
            if (res != null)
            {
                if (cfg.Resolution == "default" && asRes(res) != null) { cfg.Resolution = asRes(res); cfgChanged = true; }
                notes.Add("resolución " + res + " de settings.ini (VODKA no la lee ahí) -> al arrancar el juego");
            }
            int gone = LarpCityKeys.Count(k => file.Remove(k) != null);
            if (gone > 0) notes.Add(gone + " claves de LarpCity quitadas de settings.ini");
            file.DropIfEmpty("layer");

            // Variables que fijan un ajuste de F10 (VODKA las antepone al archivo y F10 ya no lo puede cambiar): a settings.ini.
            Action<string, string, Func<string, string>> move = (env, key, map) =>
            {
                string v;
                if (!cfg.Env.TryGetValue(env, out v)) return;
                cfg.Env.Remove(env); cfgChanged = true;
                string to = map((v ?? "").Trim().ToLowerInvariant());
                if (to != null && file.Get(key) == "default") file.Set(key, to, "picture");
                notes.Add(env + "=" + v + " -> " + key + " = " + (to ?? "default") + " en settings.ini");
            };
            move("LARP_DISPLAY_MODE", "display_mode", v => v == "windowed" || v == "0" ? "windowed" : null);   // sin bordes es lo de VODKA
            move("LARP_HDR", "hdr", v => v == "1" || v == "on" ? "on" : null);
            move("LARP_FRAME_RATE", "frame_rate", v => FrameRates.Contains(v) ? v : null);
            string envRes;
            if (cfg.Env.TryGetValue("LARP_RESOLUTION", out envRes))
            {
                cfg.Env.Remove("LARP_RESOLUTION"); cfgChanged = true;
                if (cfg.Resolution == "default" && asRes(envRes) != null) cfg.Resolution = asRes(envRes);
                notes.Add("LARP_RESOLUTION=" + envRes + " -> resolución del launcher");
            }
            if (cfg.Env.Remove("LARP_PIPELINE_WAIT_MS")) { cfgChanged = true; notes.Add("LARP_PIPELINE_WAIT_MS quitada (VODKA no la usa)"); }

            // Los fps del launcher (fps = en LarpLauncher.ini, que se daban con LARP_FRAME_RATE).
            if (cfg.LegacyFps != "")
            {
                if (FrameRates.Contains(cfg.LegacyFps) && file.Get("frame_rate") == "default") file.Set("frame_rate", cfg.LegacyFps, "picture");
                notes.Add("fps " + cfg.LegacyFps + " -> frame_rate en settings.ini");
                cfg.LegacyFps = ""; cfgChanged = true;
            }

            if (file.Changed) file.Save();
            if (cfgChanged) cfg.Save();
            if (notes.Count > 0) Core.Log("Ajustes puestos donde VODKA los lee: " + string.Join("; ", notes));
        }
    }
}
