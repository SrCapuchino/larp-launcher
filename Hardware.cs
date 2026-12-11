// Lo que el launcher sabe del PC, para el análisis y los perfiles gráficos. Todo se lee de Windows sin instalar nada:
// registro (gráfica, driver, procesador, Windows), GlobalMemoryStatusEx (RAM y memoria virtual), EnumDisplaySettings
// (pantalla) y WMI (núcleos del procesador y si el disco es SSD o NVMe).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LarpLauncher
{
    // Gama de la gráfica, deducida de su nombre. Score: rendimiento aproximado con la RTX 4060 = 1.
    class GpuClass
    {
        public string Family = "";     // "RTX 50", "RX 7000"…
        public double Score;           // 0 = desconocido
        public bool Supported = true;  // false: no tiene lo que LarpCity necesita (DXR 1.1, mesh shaders)
        public string Why = "";        // por qué no
        public bool Laptop;
        public bool DlssFrameGen;      // generación de fotogramas de DLSS (RTX 40 y 50)
        public bool MultiFrameGen;     // 3x y 4x de DLSS (RTX 50)
        public bool Dlss;              // DLSS (cualquier RTX)

        static readonly Dictionary<string, double> Nv = new Dictionary<string, double>
        {
            {"2050",0.35},{"2060",0.6},{"2070",0.75},{"2080",0.9},
            {"3050",0.5},{"3060",0.75},{"3070",1.05},{"3080",1.35},{"3090",1.5},
            {"4050",0.7},{"4060",1.0},{"4070",1.45},{"4080",2.0},{"4090",2.6},
            {"5050",0.85},{"5060",1.15},{"5070",1.6},{"5080",2.2},{"5090",3.0},
        };
        static readonly Dictionary<string, double> Amd = new Dictionary<string, double>
        {
            {"6400",0.3},{"6500",0.35},{"6600",0.8},{"6650",0.85},{"6700",1.0},{"6750",1.05},{"6800",1.35},{"6900",1.5},{"6950",1.6},
            {"7600",0.9},{"7650",0.95},{"7700",1.2},{"7800",1.4},{"7900",1.85},
            {"9060",1.15},{"9070",1.7},
        };

        public static GpuClass Of(Gpu g)
        {
            var c = new GpuClass();
            if (g == null) return c;
            string n = g.Name;
            c.Laptop = Regex.IsMatch(n, @"Laptop|Mobile|Max-Q", RegexOptions.IgnoreCase);
            Match m;
            if (g.Vendor == "nvidia")
            {
                if ((m = Regex.Match(n, @"RTX\s*(\d)0(\d)0\s*(Ti|SUPER)?(\s*SUPER)?", RegexOptions.IgnoreCase)).Success)
                {
                    string key = m.Groups[1].Value + "0" + m.Groups[2].Value + "0";
                    int gen = int.Parse(m.Groups[1].Value);
                    c.Family = "RTX " + gen + "0";
                    double s;
                    c.Score = Nv.TryGetValue(key, out s) ? s : 0;
                    if (m.Groups[3].Success || m.Groups[4].Success) c.Score += 0.12;
                    c.Dlss = true;
                    c.DlssFrameGen = gen >= 4;
                    c.MultiFrameGen = gen >= 5;
                }
                else if (Regex.IsMatch(n, @"GTX|GT\s\d|MX\d", RegexOptions.IgnoreCase))
                {
                    c.Family = "GTX";
                    c.Supported = false;
                    c.Why = "las GeForce GTX no tienen trazado de rayos ni mesh shaders, que LarpCity necesita";
                }
                else if (Regex.IsMatch(n, @"RTX\s*(A|PRO)?\s*\d{4}", RegexOptions.IgnoreCase)) { c.Family = "RTX profesional"; c.Dlss = true; }
            }
            else if (g.Vendor == "amd")
            {
                if ((m = Regex.Match(n, @"RX\s*(\d)(\d)(\d)0\s*(XTX|XT|GRE)?", RegexOptions.IgnoreCase)).Success)
                {
                    int gen = int.Parse(m.Groups[1].Value);
                    string key = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + "0";
                    c.Family = "RX " + gen + "000";
                    double s;
                    c.Score = Amd.TryGetValue(key, out s) ? s : 0;
                    string suf = m.Groups[4].Value.ToUpperInvariant();
                    if (suf == "XTX") c.Score += 0.25; else if (suf == "XT" || suf == "GRE") c.Score += 0.1;
                    if (gen == 5) { c.Supported = false; c.Why = "las Radeon RX 5000 no tienen trazado de rayos, que LarpCity necesita"; }
                }
                else if (Regex.IsMatch(n, @"Radeon\s*(\(TM\)\s*)?Graphics|Vega", RegexOptions.IgnoreCase))
                {
                    c.Family = "integrada"; c.Supported = false; c.Why = "es una gráfica integrada en el procesador, muy por debajo de lo que pide el juego";
                }
            }
            else if (g.Vendor == "intel")
            {
                if ((m = Regex.Match(n, @"Arc\s*(\(TM\)\s*)?([AB])(\d)(\d\d)", RegexOptions.IgnoreCase)).Success)
                {
                    c.Family = "Arc " + m.Groups[2].Value.ToUpperInvariant();
                    if (m.Groups[2].Value.ToUpperInvariant() == "A") { c.Supported = false; c.Why = "las Intel Arc de la serie A no tienen una función de D3D12 que LarpCity necesita"; }
                    else c.Score = m.Groups[3].Value == "5" ? 0.9 : 0.75;
                }
                else { c.Family = "integrada"; c.Supported = false; c.Why = "es una gráfica integrada en el procesador, muy por debajo de lo que pide el juego"; }
            }
            if (c.Laptop) c.Score *= 0.75;
            return c;
        }
    }

    class Hardware
    {
        public List<Gpu> Gpus = new List<Gpu>();
        public Gpu Gpu;
        public GpuClass Class = new GpuClass();
        public string CpuName = "";
        public int Threads, Cores;
        public long Ram, CommitLimit;          // bytes
        public string WindowsName = "";
        public int WindowsBuild;
        public int ScreenW, ScreenH, ScreenHz;
        public string DiskKind = "";           // "NVMe", "SSD", "HDD" o "" si no se sabe
        public long DiskFree = -1;
        public int Hags = -1;                  // programación de GPU acelerada por hardware: 2 activada, 1 desactivada, -1 no se sabe
        public bool SmallVram { get { return Gpu != null && Gpu.VramGb > 0 && Gpu.VramGb <= 6.5; } }

        public double RamGb { get { return Ram / 1073741824.0; } }
        public double CommitGb { get { return CommitLimit / 1073741824.0; } }
        public double PagefileGb { get { return Math.Max(0, (CommitLimit - Ram) / 1073741824.0); } }

        // Rápido: registro y Win32. Slow(): lo que pide WMI (núcleos, tipo de disco), en segundo plano.
        public static Hardware Detect(string installDir)
        {
            var h = new Hardware();
            h.Gpus = Core.DetectGpus();
            h.Gpu = Core.MainGpu(h.Gpus);
            h.Class = GpuClass.Of(h.Gpu);
            h.Threads = Environment.ProcessorCount;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    if (k != null) h.CpuName = Regex.Replace(Convert.ToString(k.GetValue("ProcessorNameString") ?? ""), @"\s+", " ").Trim();
            }
            catch { }
            try
            {
                var ms = new MEMORYSTATUSEX();
                ms.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref ms)) { h.Ram = (long)ms.ullTotalPhys; h.CommitLimit = (long)ms.ullTotalPageFile; }
            }
            catch { }
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber") ?? k.GetValue("CurrentBuild") ?? "0"), out h.WindowsBuild);
                        string disp = Convert.ToString(k.GetValue("DisplayVersion") ?? "");
                        h.WindowsName = (h.WindowsBuild >= 22000 ? "Windows 11" : "Windows 10") + (disp != "" ? " " + disp : "");
                    }
                }
            }
            catch { }
            try
            {
                var dm = new DEVMODE();
                dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (EnumDisplaySettings(null, -1, ref dm)) { h.ScreenW = dm.dmPelsWidth; h.ScreenH = dm.dmPelsHeight; h.ScreenHz = dm.dmDisplayFrequency; }
            }
            catch { }
            h.Hags = HagsState();
            if (!string.IsNullOrEmpty(installDir)) h.DiskFree = Core.FreeBytes(installDir);
            return h;
        }

        public void Slow(string installDir)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT NumberOfCores FROM Win32_Processor"))
                    foreach (ManagementObject o in s.Get()) Cores += Convert.ToInt32(o["NumberOfCores"]);
            }
            catch { }
            try
            {
                if (string.IsNullOrEmpty(installDir)) return;
                string root = Path.GetPathRoot(Path.GetFullPath(installDir));
                if (string.IsNullOrEmpty(root) || root.Length < 2 || root[1] != ':') return;
                char letter = char.ToUpperInvariant(root[0]);
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                uint disk = uint.MaxValue;
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DiskNumber, DriveLetter FROM MSFT_Partition")))
                    foreach (ManagementObject o in s.Get())
                    {
                        object dl = o["DriveLetter"];
                        if (dl != null && Convert.ToChar(dl) == letter) { disk = Convert.ToUInt32(o["DiskNumber"]); break; }
                    }
                if (disk == uint.MaxValue) return;
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, MediaType, BusType FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject o in s.Get())
                    {
                        if (Convert.ToString(o["DeviceId"]) != disk.ToString()) continue;
                        int media = Convert.ToInt32(o["MediaType"] ?? 0), bus = Convert.ToInt32(o["BusType"] ?? 0);
                        DiskKind = bus == 17 ? "NVMe" : media == 4 ? "SSD" : media == 3 ? "HDD" : "";
                    }
            }
            catch { }
        }

        // ---- Win32 ----
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        // Programación de GPU acelerada por hardware, como la ve el driver (no el registro, que sin el valor HwSchMode
        // no dice nada: Windows decide por su cuenta). D3DKMTQueryAdapterInfo con KMTQAITYPE_WDDM_2_7_CAPS en cada
        // gráfica que la admite: bit 0 la admite, bit 1 está activada. 2 activada, 1 desactivada, -1 no se sabe.
        static int HagsState()
        {
            try
            {
                var en = new D3DKMT_ENUMADAPTERS2();
                if (D3DKMTEnumAdapters2(ref en) != 0 || en.NumAdapters == 0) return -1;
                int size = Marshal.SizeOf(typeof(D3DKMT_ADAPTERINFO));
                en.pAdapters = Marshal.AllocHGlobal(size * (int)en.NumAdapters);
                int state = -1;
                try
                {
                    if (D3DKMTEnumAdapters2(ref en) != 0) return -1;
                    for (int i = 0; i < en.NumAdapters; i++)
                    {
                        var ai = (D3DKMT_ADAPTERINFO)Marshal.PtrToStructure(en.pAdapters + i * size, typeof(D3DKMT_ADAPTERINFO));
                        IntPtr caps = Marshal.AllocHGlobal(4);
                        try
                        {
                            Marshal.WriteInt32(caps, 0);
                            var q = new D3DKMT_QUERYADAPTERINFO { hAdapter = ai.hAdapter, Type = 70, pPrivateDriverData = caps, PrivateDriverDataSize = 4 };
                            if (D3DKMTQueryAdapterInfo(ref q) == 0)
                            {
                                int bits = Marshal.ReadInt32(caps);
                                if ((bits & 1) != 0) state = Math.Max(state, (bits & 2) != 0 ? 2 : 1);
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(caps);
                            var c = new D3DKMT_CLOSEADAPTER { hAdapter = ai.hAdapter };
                            D3DKMTCloseAdapter(ref c);
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(en.pAdapters); }
                return state;
            }
            catch { return -1; }
        }

        [StructLayout(LayoutKind.Sequential)] struct D3DKMT_ENUMADAPTERS2 { public uint NumAdapters; public IntPtr pAdapters; }
        [StructLayout(LayoutKind.Sequential)] struct D3DKMT_ADAPTERINFO { public uint hAdapter; public uint LuidLow; public int LuidHigh; public uint NumOfSources; public int bPrecisePresentRegionsPreferred; }
        [StructLayout(LayoutKind.Sequential)] struct D3DKMT_QUERYADAPTERINFO { public uint hAdapter; public int Type; public IntPtr pPrivateDriverData; public uint PrivateDriverDataSize; }
        [StructLayout(LayoutKind.Sequential)] struct D3DKMT_CLOSEADAPTER { public uint hAdapter; }
        [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref D3DKMT_ENUMADAPTERS2 e);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO q);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER c);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
    }
}
