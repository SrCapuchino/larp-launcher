// Ajustes gráficos y de rendimiento que el launcher sabe cambiar, en cuatro sitios:
//   settings.ini (Larp\data\7952987A): los del menú F10 de LarpCity. Se edita como lo hace larp (settings/file.rs):
//     se cambia solo la línea de la clave, conservando su comentario; si falta, va al final de su sección.
//   options.ini (Larp): frame_rate y stream_budget, que el launcher escribe desde LarpLauncher.ini antes de jugar.
//   Variables LARP_* que el launcher pone al arrancar (Config.Env), para lo que no tiene sitio en los .ini.
//   LarpLauncher.ini: consola (Series S/X) e intro.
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
        public bool Tested = true;       // false: [untested] en settings.ini (LarpCity no sabe aún su efecto)
        public bool AtStart;             // se aplica al arrancar el juego (no al momento)
        public List<Choice> Choices = new List<Choice>();
        public Func<Hardware, bool> Shown = h => true;

        public string LabelOf(string v)
        {
            var c = Choices.FirstOrDefault(x => x.Value == v);
            return c != null ? c.Label : v;
        }
    }

    // settings.ini de larp, línea a línea.
    class SettingsFile
    {
        public readonly string Path;
        List<string> lines = new List<string>();

        public SettingsFile(string installDir)
        {
            Path = System.IO.Path.Combine(Core.LarpDir(installDir), "data", Saves.TitleId, "settings.ini");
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

        public string Get(string key)
        {
            string k, v;
            foreach (string l in lines) if (Entry(l, out k, out v) && k == key) return v == "" ? "default" : v;
            return "default";
        }

        public void Set(string key, string value, string section)
        {
            string k, v;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!Entry(lines[i], out k, out v) || k != key) continue;
                string rest = lines[i].Substring(lines[i].IndexOf('=') + 1);
                var cm = Regex.Match(rest, "[;#].*$");
                lines[i] = key + " = " + value + (cm.Success ? " " + cm.Value.TrimEnd() : "");
                return;
            }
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
                lines.InsertRange(0, new[] { "; Ajustes de LarpCity para este juego. El menú del juego (F10) y Rampa los cambian aquí.", "" });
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
                        case "fps": return cfg.FrameRate;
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
                        case "fps": cfg.FrameRate = value; break;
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
            Quality = "Calidad del juego", Advanced = "Avanzado";
        public static readonly string[] Groups = { Screen, Scaling, Vram, Quality, Advanced };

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
                Help = "Series S pide mucha menos memoria de vídeo. Series X tiene más detalle y necesita una gráfica de 16 GB.",
                Choices = C("s", "Xbox Series S", "x", "Xbox Series X") });
            add(new SettingDef { Key = "resolution", Group = Screen, AtStart = true, Label = "Resolución",
                Help = "Tamaño de la imagen y de la ventana. Más baja pide menos a la gráfica y menos memoria de vídeo.",
                Choices = C("default", "Del juego (1080p)", "1280x720", "720p", "1664x936", "936p", "1920x1080", "1080p", "2560x1440", "1440p",
                            "3440x1440", "3440×1440 panorámica", "3840x2160", "4K", "5120x1440", "5120×1440 panorámica") });
            add(new SettingDef { Key = "LARP_DISPLAY_MODE", Store = Store.Env, Group = Screen, AtStart = true, Label = "Ventana",
                Help = "Sin bordes ocupa toda la pantalla. Alt+Intro cambia entre los dos mientras juegas.",
                Choices = C("default", "En ventana", "borderless", "Pantalla completa sin bordes") });
            add(new SettingDef { Key = "fps", Store = Store.Config, Group = Screen, AtStart = true, Label = "Fotogramas por segundo",
                Help = "El máximo que intenta el juego. En una gráfica justa, 30 o 40 estables se juegan mejor que 60 a tirones.",
                Choices = C("30", "30", "40", "40", "60", "60") });

            // ---- Reescalado y fluidez ----
            add(new SettingDef { Key = "upscaler", Group = Scaling, Label = "Reescalado",
                Help = "Dibuja la imagen más pequeña y la amplía. Es lo que más rendimiento da. Por defecto LarpCity usa DLSS si puede y si no FSR.",
                Choices = C("default", "Automático", "dlss", "NVIDIA DLSS", "fsr", "AMD FSR", "off", "El del juego") });
            add(new SettingDef { Key = "upscaler_mode", Group = Scaling, Label = "Calidad del reescalado",
                Help = "Cuánto más pequeña se dibuja la imagen antes de ampliarla. Rendimiento dibuja la mitad de ancho y de alto.",
                Choices = C("default", "Rendimiento (por defecto)", "native", "Nativa", "quality", "Calidad", "balanced", "Equilibrado",
                            "performance", "Rendimiento", "ultra performance", "Ultra rendimiento") });
            add(new SettingDef { Key = "upscaler_sharpening", Group = Scaling, Label = "Nitidez",
                Help = "Afila la imagen reescalada. Útil con Rendimiento o Ultra rendimiento.",
                Choices = C("default", "Sin nitidez", "0.2", "Poca", "0.4", "Media", "0.6", "Bastante", "0.8", "Mucha") });
            add(new SettingDef { Key = "frame_generation", Group = Scaling, Label = "Generación de fotogramas",
                Help = "Inventa imágenes entre las del juego: se ve más fluido, pero no responde antes y gasta algo de memoria de vídeo.",
                Choices = C("default", "No", "2x", "2x", "3x", "3x", "4x", "4x") });
            add(new SettingDef { Key = "frame_generator", Group = Scaling, Label = "Quién genera los fotogramas",
                Help = "DLSS solo en RTX 40 y 50. FSR funciona en cualquier gráfica. MVFG es el propio de LarpCity.",
                Choices = C("default", "Automático", "dlss", "DLSS", "fsr", "FSR", "mvfg", "MVFG de LarpCity") });
            add(new SettingDef { Key = "reflex", Group = Scaling, Label = "NVIDIA Reflex", Shown = h => h.Gpu != null && h.Gpu.Vendor == "nvidia",
                Help = "Reduce el retraso entre el mando y la pantalla. Boost además mantiene la gráfica a tope de reloj.",
                Choices = C("default", "Activado (por defecto)", "off", "Desactivado", "boost", "Boost") });
            add(new SettingDef { Key = "motion_blur", Group = Scaling, Label = "Desenfoque de movimiento",
                Choices = C("default", "Del juego", "off", "Desactivado", "on", "Activado") });

            // ---- Memoria de vídeo ----
            add(new SettingDef { Key = "memoria", Store = Store.Config, Group = Vram, AtStart = true, Label = "Presupuesto de texturas",
                Help = "Memoria que usa el juego para texturas y modelos que carga sobre la marcha. Más bajo evita cierres y tirones en gráficas de 8 GB o menos; demasiado bajo hace que las texturas se vean borrosas a ratos.",
                Choices = C("auto", "Automático", "default", "El del juego", "3500", "3.500 MB", "3000", "3.000 MB", "2500", "2.500 MB", "2000", "2.000 MB", "1500", "1.500 MB") });
            add(new SettingDef { Key = "texture_detail", Group = Vram, Label = "Detalle de texturas",
                Help = "Cada nivel menos quita unas tres cuartas partes de la memoria de las texturas cercanas.",
                Choices = C("default", "Completo", "1 level down", "Un nivel menos", "2 levels down", "Dos niveles menos") });
            add(new SettingDef { Key = "LARP_KEPT_MIPS_MB", Store = Store.Env, Group = Vram, AtStart = true, Label = "Reserva de texturas sin usar",
                Help = "Texturas que LarpCity guarda por si vuelves a una zona. Menos deja más memoria libre, a cambio de recargarlas.",
                Choices = C("default", "Automática", "128", "128 MB", "256", "256 MB", "512", "512 MB") });

            // ---- Calidad (sin probar por LarpCity) ----
            Action<string, string, string> q = (key, label, help) => add(new SettingDef { Key = key, Section = "untested", Group = Quality, Tested = false,
                Label = label, Help = help, Choices = Levels });
            q("rt_directional_shadows", "Sombras del sol con trazado de rayos", "Las que más cuestan en muchas gráficas.");
            Action<string, string, string, List<Choice>> q2 = (key, label, help, ch) => add(new SettingDef { Key = key, Section = "untested", Group = Quality, Tested = false,
                Label = label, Help = help, Choices = ch });
            q2("rt_local_shadows", "Sombras de luces con trazado de rayos", "Farolas, faros y demás luces.", C("default", "Del juego", "off", "No", "on", "Sí"));
            q2("global_illumination_quality", "Iluminación global", "La luz que rebota. En AMD, la más alta puede dar fallos visuales en coches.",
                C("default", "Del juego", "0", "Baja", "1", "Media", "2", "Alta", "3", "Ultra"));
            q("directional_shadow_quality", "Sombras del sol", "");
            q("shadow_soft_shadows", "Sombras suaves", "");
            q("reflection_quality", "Reflejos", "");
            q("volumetrics_quality", "Niebla y rayos de luz", "");
            q2("water_quality", "Agua de calidad", "", C("default", "Del juego", "off", "No", "on", "Sí"));
            q("particle_quality", "Partículas", "Humo, polvo, chispas.");
            q("tree_quality", "Árboles", "");
            add(new SettingDef { Key = "grass_lod", Section = "untested", Group = Quality, Tested = false, Label = "Distancia de la hierba",
                Choices = C("default", "Del juego", "0.5", "Corta", "0.75", "Media", "1", "Normal", "1.5", "Larga") });
            add(new SettingDef { Key = "object_detail_distance", Section = "untested", Group = Quality, Tested = false, Label = "Distancia de detalle de objetos",
                Choices = C("default", "Del juego", "0.5", "Corta", "0.75", "Media", "1", "Normal", "1.5", "Larga") });

            // ---- Avanzado ----
            add(new SettingDef { Key = "LARP_PRELOAD_THREADS", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Hilos para preparar los gráficos",
                Help = "Cuántos núcleos compilan los gráficos. Cada hilo gasta medio GB de RAM mientras compila: con 16 GB, mejor Pocos o Medio.",
                Choices = C("default", "Automático", "low", "Pocos", "medium", "Medio", "high", "Muchos") });
            add(new SettingDef { Key = "LARP_PIPELINE_WAIT_MS", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Menos tirones al conducir",
                Help = "Espera unos milisegundos por cada efecto nuevo en vez de saltárselo. Quita tirones la primera vez que algo aparece.",
                Choices = C("default", "No", "4", "4 ms", "8", "8 ms") });
            add(new SettingDef { Key = "LARP_MFG_UNLOCKER", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Generación de fotogramas DLSS en RTX 20 y 30",
                Shown = h => h.Class.Dlss && !h.Class.DlssFrameGen,
                Help = "Desbloquea la de DLSS en gráficas que no la traen de serie (luego elígela en Reescalado y fluidez). Gasta algo de memoria de vídeo: con 6 GB o menos, mejor no.",
                Choices = C("default", "No", "1", "Sí") });
            add(new SettingDef { Key = "LARP_DLSS_PRESET", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Modelo de DLSS",
                Shown = h => h.Class.Dlss, Help = "M es el que usa LarpCity. K y L son otros modelos transformer: a veces más nítidos.",
                Choices = C("default", "M (por defecto)", "K", "K", "L", "L") });
            add(new SettingDef { Key = "LARP_PERF_OVERLAY", Store = Store.Env, Group = Advanced, AtStart = true, Label = "Panel de rendimiento al empezar",
                Help = "El que sale con F9: fotogramas, tiempos y memoria.",
                Choices = C("default", "No", "mini", "Pequeño", "medium", "Grande") });
            add(new SettingDef { Key = "LARP_HDR", Store = Store.Env, Group = Advanced, AtStart = true, Label = "HDR",
                Help = "Solo si tu pantalla tiene HDR y está activado en Windows.",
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
        public static readonly string[] Keys = { "consola", "resolution", "fps", "upscaler", "upscaler_mode", "upscaler_sharpening",
            "frame_generation", "frame_generator", "memoria", "texture_detail", "LARP_KEPT_MIPS_MB" };

        static string Res(Hardware h, int maxH)
        {
            int w = h.ScreenW > 0 ? h.ScreenW : 1920, ht = h.ScreenH > 0 ? h.ScreenH : 1080;
            if (w == 3440 && ht == 1440 && maxH >= 1440) return "3440x1440";
            if (w == 5120 && ht == 1440 && maxH >= 1440) return "5120x1440";
            var opts = new[] { new { W = 1280, H = 720 }, new { W = 1664, H = 936 }, new { W = 1920, H = 1080 }, new { W = 2560, H = 1440 }, new { W = 3840, H = 2160 } };
            var best = opts.Where(o => o.H <= maxH && o.W <= Math.Max(w, 1280) && o.H <= Math.Max(ht, 720)).LastOrDefault() ?? opts[0];
            return best.W + "x" + best.H;
        }

        static Dictionary<string, string> Make(Hardware h, string console, int maxH, string fps, string mode, string sharpen, bool fg, string mem, string tex, string mips)
        {
            bool nv = h.Gpu != null && h.Gpu.Vendor == "nvidia" && h.Class.Dlss;
            var d = new Dictionary<string, string>();
            d["consola"] = console;
            d["resolution"] = Res(h, maxH);
            d["fps"] = fps;
            d["upscaler"] = nv ? "dlss" : "fsr";
            d["upscaler_mode"] = mode;
            d["upscaler_sharpening"] = sharpen;
            d["frame_generation"] = fg ? "2x" : "default";
            d["frame_generator"] = fg ? (h.Class.DlssFrameGen ? "dlss" : "fsr") : "default";
            d["memoria"] = mem;
            d["texture_detail"] = tex;
            d["LARP_KEPT_MIPS_MB"] = mips;
            return d;
        }

        public static readonly List<Profile> All = new List<Profile>
        {
            // 6 GB: las texturas se bajan dos niveles en origen y el juego conserva su presupuesto. Recortar el presupuesto
            // (como se hacía hasta la v1.5) deja al juego pidiendo texturas que no caben: tirones y texturas borrosas o negras.
            new Profile { Id = "minimo", Name = "Mínimo", Blurb = "Para gráficas de 6 GB o justas: 1080p, 30 fps, texturas dos niveles menos.",
                Values = h => Make(h, "s", 1080, "30", "performance", "0.4", false, "default", "2 levels down", "128") },
            new Profile { Id = "bajo", Name = "Bajo", Blurb = "Para gráficas de 8 GB: 1080p, 40 fps y menos memoria de texturas.",
                Values = h => Make(h, "s", 1080, "40", "performance", "0.4", false, "2500", "default", "default") },
            new Profile { Id = "equilibrado", Name = "Equilibrado", Blurb = "Hasta 1440p a 60 fps, con generación de fotogramas si tu gráfica la tiene.",
                Values = h => Make(h, "s", 1440, "60", "performance", "0.2", h.Class.DlssFrameGen, "auto", "default", "default") },
            new Profile { Id = "alto", Name = "Alto", Blurb = "Como Series X y reescalado Equilibrado. Para gráficas de 16 GB.",
                Values = h => Make(h, "x", 2160, "60", "balanced", "0.2", h.Class.DlssFrameGen, "auto", "default", "default") },
            new Profile { Id = "ultra", Name = "Ultra", Blurb = "Series X con reescalado Calidad. Solo gráficas muy potentes de 16 GB o más.",
                Values = h => Make(h, "x", 2160, "60", "quality", "default", h.Class.DlssFrameGen, "auto", "default", "default") },
        };

        public static Profile Find(string id) { return All.FirstOrDefault(p => p.Id == id); }

        // El perfil cuyos valores coinciden con los de ahora, o null (personalizado).
        public static Profile Current(SettingsStore st, Hardware h)
        {
            foreach (var p in All)
            {
                var v = p.Values(h);
                if (v.All(kv => Same(kv.Key, st.Get(Catalog.Find(kv.Key)), kv.Value))) return p;
            }
            return null;
        }

        static bool Same(string key, string now, string want)
        {
            if (now == want) return true;
            // "default" y su valor real son lo mismo.
            if (key == "upscaler_mode" && (now == "default" || now == "performance") && (want == "default" || want == "performance")) return true;
            if (key == "LARP_KEPT_MIPS_MB" || key == "texture_detail" || key == "frame_generation" || key == "frame_generator")
                return (now == "default" || now == "" || now == "full" || now == "off") && (want == "default" || want == "full" || want == "off");
            return false;
        }

        public static void Apply(Profile p, SettingsStore st, Hardware h, Config cfg)
        {
            foreach (var kv in p.Values(h)) st.Set(Catalog.Find(kv.Key), kv.Value);
            cfg.Profile = p.Id;
            st.Save();
            Core.Log("Perfil gráfico «" + p.Name + "» aplicado: " + string.Join(", ", p.Values(h).Select(kv => kv.Key + "=" + kv.Value)));
        }

        // Resumen de una línea de cómo está ahora: "1440p, DLSS en Rendimiento, generación 2x, 60 fps".
        public static string Summary(SettingsStore st)
        {
            var parts = new List<string>();
            string res = st.Get(Catalog.Find("resolution"));
            parts.Add(res == "default" ? "1080p" : Catalog.Find("resolution").LabelOf(res).Replace(" panorámica", ""));
            string up = st.Get(Catalog.Find("upscaler")), mode = st.Get(Catalog.Find("upscaler_mode"));
            string upName = up == "dlss" ? "DLSS" : up == "fsr" ? "FSR" : up == "off" ? "" : "reescalado";
            if (upName != "") parts.Add(upName + " en " + Catalog.Find("upscaler_mode").LabelOf(mode).Replace(" (por defecto)", ""));
            string fg = st.Get(Catalog.Find("frame_generation"));
            if (fg != "default" && fg != "off") parts.Add("generación " + fg);
            parts.Add(st.Get(Catalog.Find("fps")) + " fps");
            return string.Join(", ", parts);
        }
    }
}
