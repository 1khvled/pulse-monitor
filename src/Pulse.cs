using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class N
{
    [StructLayout(LayoutKind.Sequential)] public class MEMORYSTATUSEX
    {
        public uint dwLength; public uint dwMemoryLoad;
        public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile;
        public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
        public MEMORYSTATUSEX() { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); }
    }
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX m);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool GetDiskFreeSpaceExW(string p, out ulong free, out ulong total, out ulong totalFree);
    [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();

    [StructLayout(LayoutKind.Sequential)] public struct SPI { public long Idle, Kernel, User, Dpc, Interrupt; public uint Count; }
    [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);

    [StructLayout(LayoutKind.Sequential)] public struct PPI { public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; }
    [DllImport("powrprof.dll")] public static extern uint CallNtPowerInformation(int level, IntPtr inBuf, int inSize, IntPtr outBuf, int outSize);

    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr MapViewOfFile(IntPtr map, uint access, uint hi, uint lo, UIntPtr bytes);
    [DllImport("kernel32.dll")] public static extern bool UnmapViewOfFile(IntPtr p);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct CoreTemp
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public uint[] uiLoad;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)] public uint[] uiTjMax;
        public uint uiCoreCnt;
        public uint uiCPUCnt;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public float[] fTemp;
        public float fVID;
        public float fCPUSpeed;
        public float fFSBSpeed;
        public float fMultiplier;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 100)] public byte[] sCPUName;
        public byte ucFahrenheit;
        public byte ucDeltaToTjMax;
    }

    [StructLayout(LayoutKind.Sequential)] public struct NvUtil { public uint gpu; public uint memory; }
    [StructLayout(LayoutKind.Sequential)] public struct NvMem { public ulong total, free, used; }
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] public static extern int nvmlInit_v2();
    [DllImport("nvml.dll", EntryPoint = "nvmlInit")] public static extern int nvmlInit();
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetUtilizationRates(IntPtr d, out NvUtil u);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetTemperature(IntPtr d, uint s, out uint t);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetMemoryInfo(IntPtr d, out NvMem m);
}

class Hit { public string Id; public RectangleF R; }

class Monitor : Form
{
    const int WM_NCLBUTTONDOWN = 0xA1, WM_NCHITTEST = 0x84, HTCAPTION = 2, HTBOTTOMRIGHT = 17;
    const float BW = 330f;

    const int M_CPU = 1, M_GPU = 2, M_RAM = 4, M_TEMP = 8, M_DISK = 16, M_NET = 32;

    readonly Timer tick = new Timer();
    readonly Timer anim = new Timer();
    readonly Timer procs = new Timer();

    int metricMask = M_CPU | M_GPU | M_RAM | M_TEMP;
    bool light;
    int tab;                 // 0 overview, 1 cores, 2 processes
    bool settingsOpen;
    float viewT, viewTarget;

    float cpu, gpu; uint gpuTemp;
    float cpuTemp = -1, tjMax;
    ulong ramUsed, ramTotal, commitUsed;
    double diskFreeGb, diskTotalGb, netDown, netUp;
    float[] coreLoad = new float[0];
    float[] coreTemp = new float[0];
    uint mhz, maxMhz;
    string cpuName = "Processor";

    IntPtr nvDevice = IntPtr.Zero; bool nvOk;
    ulong vramUsed, vramTotal;
    IntPtr ctMap = IntPtr.Zero, ctView = IntPtr.Zero; bool ctOk;

    long[] prevIdle, prevTotal;
    long prevBytesIn = -1, prevBytesOut = -1;

    bool chip;
    Size panelSize = new Size(330, 470);
    Point panelPos, chipPos;
    string cfgFile;
    readonly List<Hit> hits = new List<Hit>();
    string hover = "";
    bool leftDown, dragging; Point downAt;

    RectangleF btnLaunch, btnGear, btnCollapse, btnBack, btnAddApp;

    readonly List<float> hCpu = new List<float>();
    readonly List<float> hGpu = new List<float>();
    readonly List<KeyValuePair<string, string>> apps = new List<KeyValuePair<string, string>>();
    readonly List<Proc> topProcs = new List<Proc>();
    Dictionary<int, long> prevProcCpu = new Dictionary<int, long>();
    DateTime prevProcAt = DateTime.MinValue;

    class Proc { public string Name; public float Cpu; public long Ram; }

    Color cBg, cCard, cFg, cDim, cTrack, cGrid;
    readonly Color blue = Color.FromArgb(10, 132, 255);
    readonly Color purple = Color.FromArgb(191, 90, 242);
    readonly Color green = Color.FromArgb(48, 209, 88);
    readonly Color orange = Color.FromArgb(255, 159, 10);
    readonly Color red = Color.FromArgb(255, 69, 58);
    readonly Color cyan = Color.FromArgb(90, 200, 250);
    readonly Color indigo = Color.FromArgb(94, 92, 230);

    Font fTitle, fLabel, fValue, fSmall, fSwitch, fChip, fIcon, fTab;

    ContextMenuStrip launcherMenu, menu;
    ToolStripMenuItem appsMenu;
    static PrivateFontCollection pfc;
    FontFamily ffReg, ffSemi, ffBold;
    string fam = "Segoe UI";

    public Monitor()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Text = "Pulse";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        MinimumSize = new Size(230, 300);
        MaximumSize = new Size(900, 950);

        cfgFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulse", "cfg.txt");
        LoadFonts();

        ReadCpuName();
        ApplyTheme();
        InitGpu();
        InitCoreTemp();
        BuildMenu();
        LoadCfg();
        ApplyMode();

        tick.Interval = 1000; tick.Tick += OnTick; tick.Start();
        anim.Interval = 16; anim.Tick += OnAnim; anim.Start();
        procs.Interval = 2500; procs.Tick += (s, e) => { try { SampleProcs(); Invalidate(); } catch (Exception ex) { LogErr(ex); } }; procs.Start();

        Sample();
        SaveCfg();

        var boot = new Timer { Interval = 1500 };
        boot.Tick += (s, e) => { boot.Stop(); boot.Dispose(); ReassertPos(); };
        boot.Start();
    }

    void LoadFonts()
    {
        try
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fonts");
            if (!Directory.Exists(dir)) return;
            pfc = new PrivateFontCollection();
            foreach (var f in Directory.GetFiles(dir, "*.ttf"))
            {
                try { pfc.AddFontFile(f); } catch { }
            }
            foreach (var f in pfc.Families)
            {
                var n = f.Name.ToLowerInvariant();
                if (n == "inter") { if (ffReg == null) ffReg = f; }
                else if (n.Contains("semibold")) { if (ffSemi == null) ffSemi = f; }
                else if (n.Contains("bold")) { if (ffBold == null) ffBold = f; }
            }
            if (ffReg == null && pfc.Families.Length > 0) ffReg = pfc.Families[0];
        }
        catch { }
    }

    Font Mk(FontFamily ff, float px, FontStyle want)
    {
        if (ff == null) return new Font(fam, px, want, GraphicsUnit.Point);
        var st = ff.IsStyleAvailable(want) ? want : FontStyle.Regular;
        return new Font(ff, px, st, GraphicsUnit.Point);
    }

    void ReadCpuName()
    {
        try
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            {
                var v = k == null ? null : k.GetValue("ProcessorNameString") as string;
                if (!string.IsNullOrEmpty(v)) cpuName = v.Trim();
            }
        }
        catch { }
    }

    void OnTick(object s, EventArgs e) { try { Sample(); Invalidate(); } catch (Exception ex) { LogErr(ex); } }
    void OnAnim(object s, EventArgs e)
    {
        float d = viewTarget - viewT;
        if (Math.Abs(d) < 0.01f) { if (viewT != viewTarget) { viewT = viewTarget; Invalidate(); } return; }
        viewT += d * 0.22f; Invalidate();
    }

    static void LogErr(Exception e)
    {
        try
        {
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulse", "error.log");
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.AppendAllText(f, DateTime.Now.ToString("s") + "  " + e.GetType().Name + ": " + e.Message + Environment.NewLine + e.StackTrace + Environment.NewLine + Environment.NewLine);
        }
        catch { }
    }

    bool Has(int m) { return (metricMask & m) != 0; }
    int RowCount { get { int n = 0; for (int i = 0; i < 6; i++) if ((metricMask & (1 << i)) != 0) n++; return n; } }

    void ApplyTheme()
    {
        if (light)
        {
            cBg = Color.FromArgb(244, 244, 247); cCard = Color.FromArgb(255, 255, 255);
            cFg = Color.FromArgb(18, 18, 20); cDim = Color.FromArgb(120, 120, 128);
            cTrack = Color.FromArgb(232, 232, 238); cGrid = Color.FromArgb(238, 238, 243);
        }
        else
        {
            cBg = Color.FromArgb(22, 22, 24); cCard = Color.FromArgb(34, 34, 38);
            cFg = Color.FromArgb(248, 248, 250); cDim = Color.FromArgb(142, 142, 152);
            cTrack = Color.FromArgb(56, 56, 62); cGrid = Color.FromArgb(40, 40, 45);
        }
        BackColor = cBg;
    }

    // ---------------- hardware ----------------
    void InitGpu()
    {
        try
        {
            if (N.nvmlInit_v2() != 0 && N.nvmlInit() != 0) { nvOk = false; return; }
            IntPtr d;
            if (N.nvmlDeviceGetHandleByIndex_v2(0, out d) != 0) { nvOk = false; return; }
            nvDevice = d; nvOk = true;
        }
        catch { nvOk = false; }
    }

    void InitCoreTemp()
    {
        try
        {
            ctMap = N.OpenFileMapping(0x0004, false, "CoreTempMappingObjectEx");
            if (ctMap == IntPtr.Zero) ctMap = N.OpenFileMapping(0x0004, false, "CoreTempMappingObject");
            if (ctMap == IntPtr.Zero) { ctOk = false; return; }
            ctView = N.MapViewOfFile(ctMap, 0x0004, 0, 0, UIntPtr.Zero);
            ctOk = ctView != IntPtr.Zero;
        }
        catch { ctOk = false; }
    }

    void SampleCores()
    {
        int n = Environment.ProcessorCount;
        int bytes = n * Marshal.SizeOf(typeof(N.SPI));
        IntPtr buf = Marshal.AllocHGlobal(bytes);
        try
        {
            int ret;
            if (N.NtQuerySystemInformation(8, buf, bytes, out ret) != 0) return;
            if (coreLoad.Length != n) { coreLoad = new float[n]; prevIdle = new long[n]; prevTotal = new long[n]; }
            for (int i = 0; i < n; i++)
            {
                var sp = (N.SPI)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * Marshal.SizeOf(typeof(N.SPI))), typeof(N.SPI));
                long idle = sp.Idle, total = sp.Kernel + sp.User;
                if (prevTotal[i] > 0)
                {
                    long di = idle - prevIdle[i], dt = total - prevTotal[i];
                    if (dt > 0) coreLoad[i] = Math.Max(0f, Math.Min(100f, (float)(1.0 - (double)di / dt) * 100f));
                }
                prevIdle[i] = idle; prevTotal[i] = total;
            }
            float sum = 0; for (int i = 0; i < n; i++) sum += coreLoad[i];
            cpu = sum / n;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    void SampleClock()
    {
        int n = Environment.ProcessorCount;
        int bytes = n * Marshal.SizeOf(typeof(N.PPI));
        IntPtr buf = Marshal.AllocHGlobal(bytes);
        try
        {
            if (N.CallNtPowerInformation(11, IntPtr.Zero, 0, buf, bytes) != 0) return;
            ulong sum = 0; uint mx = 0;
            for (int i = 0; i < n; i++)
            {
                var p = (N.PPI)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * Marshal.SizeOf(typeof(N.PPI))), typeof(N.PPI));
                sum += p.CurrentMhz;
                if (p.MaxMhz > mx) mx = p.MaxMhz;
            }
            mhz = (uint)(sum / (ulong)n);
            maxMhz = mx;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    void ReadCoreTemps(int n)
    {
        if (!ctOk) return;
        if (coreTemp.Length != n) coreTemp = new float[n];
        var d = (N.CoreTemp)Marshal.PtrToStructure(ctView, typeof(N.CoreTemp));
        if (d.fTemp == null || d.uiCoreCnt == 0) return;
        tjMax = d.uiTjMax != null ? d.uiTjMax[0] : 0;
        int cnt = Math.Min((int)d.uiCoreCnt, n);
        for (int i = 0; i < cnt; i++)
        {
            float v = d.fTemp[i];
            if (v <= 0 || v > 150) { coreTemp[i] = -1; continue; }
            if (d.ucDeltaToTjMax != 0) v = (d.uiTjMax != null ? d.uiTjMax[0] : 0) - v;
            if (d.ucFahrenheit != 0) v = (v - 32f) * 5f / 9f;
            coreTemp[i] = v;
        }
        cpuTemp = coreTemp.Length > 0 ? coreTemp[0] : -1;
    }

    void Sample()
    {
        try { SampleCores(); } catch { }
        try { SampleClock(); } catch { }

        try
        {
            var m = new N.MEMORYSTATUSEX();
            if (N.GlobalMemoryStatusEx(m)) { ramTotal = m.ullTotalPhys; ramUsed = m.ullTotalPhys - m.ullAvailPhys; commitUsed = m.ullTotalPageFile - m.ullAvailPageFile; }
        }
        catch { }

        if (nvOk)
        {
            try
            {
                N.NvUtil ut;
                if (N.nvmlDeviceGetUtilizationRates(nvDevice, out ut) == 0) gpu = ut.gpu;
                uint tg;
                if (N.nvmlDeviceGetTemperature(nvDevice, 0, out tg) == 0) gpuTemp = tg;
                N.NvMem vm;
                if (N.nvmlDeviceGetMemoryInfo(nvDevice, out vm) == 0) { vramUsed = vm.used; vramTotal = vm.total; }
            }
            catch { nvOk = false; }
        }

        try { ReadCoreTemps(Environment.ProcessorCount); } catch { cpuTemp = -1; ctOk = false; }

        try
        {
            ulong fa, tot, tf;
            if (N.GetDiskFreeSpaceExW("C:\\", out fa, out tot, out tf)) { diskFreeGb = fa / 1073741824.0; diskTotalGb = tot / 1073741824.0; }
        }
        catch { }

        try
        {
            long bi = 0, bo = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var st = ni.GetIPv4Statistics();
                bi += st.BytesReceived; bo += st.BytesSent;
            }
            if (prevBytesIn >= 0)
            {
                netDown = Math.Max(0, (bi - prevBytesIn) / 1048576.0);
                netUp = Math.Max(0, (bo - prevBytesOut) / 1048576.0);
            }
            prevBytesIn = bi; prevBytesOut = bo;
        }
        catch { }

        hCpu.Add(cpu); if (hCpu.Count > 90) hCpu.RemoveAt(0);
        hGpu.Add(gpu); if (hGpu.Count > 90) hGpu.RemoveAt(0);
    }

    void SampleProcs()
    {
        var now = DateTime.UtcNow;
        double elapsed = prevProcAt == DateTime.MinValue ? 0 : (now - prevProcAt).TotalSeconds;
        prevProcAt = now;
        var list = new List<Proc>();
        var map = new Dictionary<int, long>();
        Process[] all;
        try { all = Process.GetProcesses(); } catch { return; }
        int cores = Environment.ProcessorCount;

        foreach (var p in all)
        {
            try
            {
                long t = p.TotalProcessorTime.Ticks;
                map[p.Id] = t;
                long prev;
                float usage = 0;
                if (elapsed > 0.5 && prevProcCpu.TryGetValue(p.Id, out prev))
                    usage = (float)((t - prev) / (elapsed * 10000000.0 * cores) * 100.0);
                if (usage < 0) usage = 0;
                list.Add(new Proc { Name = p.ProcessName, Cpu = usage, Ram = p.WorkingSet64 });
            }
            catch { }
            finally { p.Dispose(); }
        }
        prevProcCpu = map;
        list.Sort(delegate (Proc a, Proc b) { return b.Cpu.CompareTo(a.Cpu); });
        topProcs.Clear();
        for (int i = 0; i < Math.Min(6, list.Count); i++) topProcs.Add(list[i]);
    }

    // ---------------- config ----------------
    void LoadCfg()
    {
        var wa = Screen.PrimaryScreen.WorkingArea;
        panelPos = new Point(wa.Right - panelSize.Width - 24, wa.Top + 18);
        chipPos = new Point(wa.Right - 210 - 24, wa.Top + 4);
        if (!File.Exists(cfgFile)) return;
        try
        {
            foreach (var raw in File.ReadAllLines(cfgFile))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                int n;
                switch (k)
                {
                    case "mode": chip = v == "chip"; break;
                    case "w": if (int.TryParse(v, out n)) panelSize.Width = Math.Max(MinimumSize.Width, Math.Min(MaximumSize.Width, n)); break;
                    case "h": if (int.TryParse(v, out n)) panelSize.Height = Math.Max(MinimumSize.Height, Math.Min(MaximumSize.Height, n)); break;
                    case "x": if (int.TryParse(v, out n)) panelPos.X = n; break;
                    case "y": if (int.TryParse(v, out n)) panelPos.Y = n; break;
                    case "chipx": if (int.TryParse(v, out n)) chipPos.X = n; break;
                    case "chipy": if (int.TryParse(v, out n)) chipPos.Y = n; break;
                    case "metrics": if (int.TryParse(v, out n)) metricMask = n & 63; break;
                    case "light": light = v == "1"; break;
                    case "tab": if (int.TryParse(v, out n)) tab = Math.Max(0, Math.Min(2, n)); break;
                    case "app":
                        {
                            int bar = v.IndexOf('|');
                            if (bar > 0) apps.Add(new KeyValuePair<string, string>(v.Substring(0, bar), v.Substring(bar + 1)));
                            break;
                        }
                }
            }
        }
        catch { }
        if (metricMask == 0) metricMask = M_CPU | M_RAM;
    }

    void SaveCfg()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cfgFile));
            var l = new List<string>
            {
                "mode=" + (chip ? "chip" : "panel"),
                "w=" + panelSize.Width, "h=" + panelSize.Height,
                "x=" + panelPos.X, "y=" + panelPos.Y,
                "chipx=" + chipPos.X, "chipy=" + chipPos.Y,
                "metrics=" + metricMask, "light=" + (light ? "1" : "0"),
                "tab=" + tab
            };
            foreach (var a in apps) l.Add("app=" + a.Key + "|" + a.Value);
            File.WriteAllLines(cfgFile, l);
        }
        catch { }
    }

    // ---------------- window ----------------
    float S { get { return Math.Max(0.62f, Math.Min(2.4f, Width / BW)); } }

    void RebuildFonts()
    {
        float s = S;
        if (fTitle != null) { fTitle.Dispose(); fLabel.Dispose(); fValue.Dispose(); fSmall.Dispose(); fSwitch.Dispose(); fChip.Dispose(); fIcon.Dispose(); fTab.Dispose(); }
        var semi = ffSemi != null ? ffSemi : ffReg;
        var bold = ffBold != null ? ffBold : ffReg;
        fTitle = Mk(semi, 11f * s, FontStyle.Bold);
        fLabel = Mk(ffReg, 10.5f * s, FontStyle.Regular);
        fValue = Mk(bold, 17f * s, FontStyle.Bold);
        fSmall = Mk(ffReg, 9f * s, FontStyle.Regular);
        fSwitch = Mk(ffReg, 10.5f * s, FontStyle.Regular);
        fIcon = new Font("Segoe Fluent Icons", 11f * s, FontStyle.Regular);
        fTab = Mk(semi, 9.5f * s, FontStyle.Bold);
        fChip = Mk(semi, 9.5f, FontStyle.Bold);
    }

    static GraphicsPath RR(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = Math.Max(1f, r * 2); if (d > w) d = w; if (d > h) d = h;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    void ApplyShape()
    {
        using (var p = RR(0, 0, Width, Height, chip ? Height / 2f : 18f * S)) Region = new Region(p);
    }

    void ApplyMode()
    {
        SuspendLayout();
        if (chip) { MinimumSize = new Size(150, 26); MaximumSize = new Size(480, 48); Size = new Size(216, 32); }
        else { MinimumSize = new Size(230, 300); MaximumSize = new Size(900, 950); Size = panelSize; }
        RebuildFonts(); ApplyShape();
        Location = Clamp(chip ? chipPos : panelPos, Size);
        ResumeLayout();
        Invalidate();
    }

    Point Clamp(Point p, Size sz)
    {
        var wa = Screen.FromPoint(new Point(p.X + sz.Width / 2, p.Y + sz.Height / 2)).WorkingArea;
        return new Point(
            Math.Max(wa.Left + 4, Math.Min(p.X, wa.Right - sz.Width - 4)),
            Math.Max(wa.Top + 2, Math.Min(p.Y, wa.Bottom - sz.Height - 2)));
    }

    void ReassertPos()
    {
        Point target = chip ? chipPos : panelPos;
        Point want = Clamp(target, Size);
        Location = want;
        N.RECT r;
        if (N.GetWindowRect(Handle, out r))
        {
            int dx = r.L - want.X, dy = r.T - want.Y;
            if ((dx != 0 || dy != 0) && Math.Abs(dx) < 80 && Math.Abs(dy) < 80)
            {
                var fx = new Point(target.X - dx, target.Y - dy);
                if (chip) chipPos = fx; else panelPos = fx;
                Location = Clamp(fx, Size);
                SaveCfg();
            }
        }
    }

    void SetChip(bool on)
    {
        if (on == chip) return;
        if (chip) chipPos = Location; else { panelSize = Size; panelPos = Location; }
        chip = on;
        ApplyMode(); SaveCfg();
    }

    void SetPanelSize(Size sz)
    {
        if (chip) SetChip(false);
        sz = new Size(Math.Max(MinimumSize.Width, Math.Min(MaximumSize.Width, sz.Width)),
                      Math.Max(MinimumSize.Height, Math.Min(MaximumSize.Height, sz.Height)));
        panelSize = sz; Size = sz; RebuildFonts(); ApplyShape(); Invalidate(); SaveCfg();
    }

    float ContentDesignH()
    {
        if (tab == 1) return 58f + 34f + 46f + Environment.ProcessorCount * 40f + 20f + 56f;
        if (tab == 2) return 58f + 34f + 46f + 6 * 38f + 30f;
        return 58f + 34f + RowCount * 54f + 24f + 76f + 34f;
    }

    void FitHeight()
    {
        if (chip) SetChip(false);
        SetPanelSize(new Size(Width, Math.Max(MinimumSize.Height, Math.Min(MaximumSize.Height, (int)(ContentDesignH() * S)))));
    }

    void EnsureHeight(float design)
    {
        int need = (int)(design * S);
        if (Height < need && need <= MaximumSize.Height) SetPanelSize(new Size(Width, need));
    }

    // ---------------- menu ----------------
    void BuildMenu()
    {
        menu = new ContextMenuStrip();
        menu.ShowImageMargin = false;
        menu.Items.Add(new ToolStripMenuItem("Open panel", null, (s, e) => SetChip(false)));
        menu.Items.Add(new ToolStripMenuItem("Collapse to the bar", null, (s, e) => SetChip(true)));
        menu.Items.Add(new ToolStripSeparator());
        appsMenu = new ToolStripMenuItem("Applications");
        appsMenu.DropDownOpening += (s, e) => PopulateApps();
        menu.Items.Add(appsMenu);
        menu.Items.Add(new ToolStripMenuItem("Fit to content", null, (s, e) => FitHeight()));
        menu.Items.Add(new ToolStripMenuItem("Reset position", null, (s, e) => ResetPos()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Close", null, (s, e) => { tick.Stop(); SaveCfg(); Application.Exit(); }));
    }

    void PopulateApps()
    {
        var dd = appsMenu.DropDownItems;
        dd.Clear();
        dd.Add(new ToolStripMenuItem("Add an app (.exe)…", null, (s, e) => AddApp()));
        if (apps.Count > 0) dd.Add(new ToolStripSeparator());
        foreach (var a in apps.ToArray())
        {
            var kv = a;
            dd.Add(new ToolStripMenuItem(kv.Key, null, (s, e) => RunApp(kv.Value)));
        }
    }

    void AddApp()
    {
        using (var d = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*", Title = "Pick an app" })
        {
            if (d.ShowDialog() != DialogResult.OK) return;
            apps.Add(new KeyValuePair<string, string>(Path.GetFileNameWithoutExtension(d.FileName), d.FileName));
            SaveCfg();
        }
    }

    void RunApp(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Could not open:\n" + path + "\n\n" + ex.Message, "Pulse"); }
    }

    void ShowAppsMenu()
    {
        if (launcherMenu == null) launcherMenu = new ContextMenuStrip { ShowImageMargin = false };
        var dd = launcherMenu.Items;
        dd.Clear();
        if (apps.Count == 0) dd.Add(new ToolStripMenuItem("No apps yet — add one", null, (s, e) => AddApp()));
        foreach (var a in apps.ToArray())
        {
            var kv = a;
            dd.Add(new ToolStripMenuItem(kv.Key, null, (s, e) => RunApp(kv.Value)));
        }
        dd.Add(new ToolStripSeparator());
        dd.Add(new ToolStripMenuItem("Add an app (.exe)…", null, (s, e) => AddApp()));
        if (btnLaunch.Width <= 0) btnLaunch = new RectangleF(Width - 60, 14, 28, 28);
        launcherMenu.Show(this, new Point((int)btnLaunch.Left - 120 + (int)btnLaunch.Width, (int)btnLaunch.Bottom + 6));
    }

    void ResetPos()
    {
        var wa = Screen.PrimaryScreen.WorkingArea;
        if (chip) { chipPos = new Point(wa.Right - Width - 24, wa.Top + 4); Location = Clamp(chipPos, Size); }
        else { panelPos = new Point(wa.Right - Width - 24, wa.Top + 18); Location = Clamp(panelPos, Size); }
        SaveCfg();
    }

    static string RunKey { get { return @"Software\Microsoft\Windows\CurrentVersion\Run"; } }
    static bool IsStartup()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false)) return k != null && k.GetValue("Pulse") != null;
    }
    static void SetStartup(bool on)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
        {
            if (k == null) return;
            if (on) k.SetValue("Pulse", "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue("Pulse", false);
        }
    }

    // ---------------- paint ----------------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        hits.Clear();
        using (var b = new SolidBrush(chip ? cCard : cBg)) g.FillRectangle(b, ClientRectangle);
        using (var b = new SolidBrush(light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(16, 255, 255, 255)))
            g.FillRectangle(b, 1, 1, Width - 2, 1);

        if (chip) { DrawChip(g); return; }

        var old = g.Save();
        g.SetClip(ClientRectangle);
        if (viewT < 0.99f)
        {
            var st = g.Save();
            g.TranslateTransform(-viewT * Width, 0);
            DrawMain(g);
            g.Restore(st);
        }
        if (viewT > 0.01f)
        {
            var st = g.Save();
            g.TranslateTransform((1f - viewT) * Width, 0);
            DrawSettings(g);
            g.Restore(st);
        }
        g.Restore(old);
    }

    void AddHit(string id, RectangleF r) { hits.Add(new Hit { Id = id, R = r }); }
    bool Hovered(string id) { return hover == id; }

    Color Tone(float pct, Color normal)
    {
        if (pct >= 90) return red;
        if (pct >= 75) return orange;
        return normal;
    }

    void GlassButton(Graphics g, RectangleF r, string glyph, string id, float s)
    {
        bool h = Hovered(id);
        using (var b = new SolidBrush(light ? (h ? Color.FromArgb(228, 228, 235) : Color.FromArgb(236, 236, 242)) : (h ? Color.FromArgb(52, 52, 58) : Color.FromArgb(44, 44, 50))))
        using (var p = RR(r.X, r.Y, r.Width, r.Height, 9 * s)) g.FillPath(b, p);
        using (var b = new SolidBrush(h ? cFg : cDim))
        using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(glyph, fIcon, b, r, f);
        AddHit(id, r);
    }

    void DrawMain(Graphics g)
    {
        float s = S, pad = 16 * s;
        float w = Width;

        float bx = w - pad - 30 * s;
        btnCollapse = new RectangleF(bx, 14 * s, 30 * s, 30 * s);
        btnGear = new RectangleF(bx - 34 * s, 14 * s, 30 * s, 30 * s);
        btnLaunch = new RectangleF(bx - 68 * s, 14 * s, 30 * s, 30 * s);
        GlassButton(g, btnLaunch, "\uE768", "launch", s);
        GlassButton(g, btnGear, "\uE713", "gear", s);
        GlassButton(g, btnCollapse, "\uE921", "collapse", s);

        if (tab == 0)
        {
            using (var b = new SolidBrush(cDim))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
                g.DrawString("ACTIVITY", fSmall, b, new RectangleF(pad, 12 * s, 120 * s, 12 * s), f);
            using (var b = new SolidBrush(cFg))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
                g.DrawString(StatusLine(), fTitle, b, new RectangleF(pad, 24 * s, w - pad * 2 - 96 * s, 22 * s), f);
        }
        else if (tab == 1)
        {
            using (var b = new SolidBrush(cDim))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
                g.DrawString("CPU", fSmall, b, new RectangleF(pad, 12 * s, 60 * s, 12 * s), f);
            using (var b = new SolidBrush(cFg))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(cpuName, fTitle, b, new RectangleF(pad, 24 * s, w - pad * 2 - 96 * s, 22 * s), f);
        }
        else
        {
            using (var b = new SolidBrush(cDim))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
                g.DrawString("RUNNING NOW", fSmall, b, new RectangleF(pad, 12 * s, 120 * s, 12 * s), f);
            using (var b = new SolidBrush(cFg))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
                g.DrawString(StatusLine(), fTitle, b, new RectangleF(pad, 24 * s, w - pad * 2 - 96 * s, 22 * s), f);
        }

        DrawTabs(g, pad, 52 * s, s);

        float y = 92 * s;
        if (tab == 0) DrawOverview(g, ref y, s, pad);
        else if (tab == 1) DrawCores(g, ref y, s, pad);
        else DrawProcs(g, ref y, s, pad);

        using (var b = new SolidBrush(cDim))
        using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(FooterText(), fSmall, b, new RectangleF(pad, Height - 26 * s, Width - pad * 2, 16 * s), f);

        using (var pen = new Pen(Color.FromArgb(60, cDim), Math.Max(1f, 1.2f * s)))
        {
            float gx = Width - 7, gy = Height - 7;
            for (int i = 0; i < 3; i++) g.DrawLine(pen, gx - i * 4 * s, gy - 4 * s, gx - 4 * s, gy - i * 4 * s);
        }
    }

    string FooterText()
    {
        if (tab == 0) return "Last 90 seconds";
        if (tab == 1) return (tjMax > 0 ? "TjMax " + tjMax.ToString("0") + "°  ·  " : "") + Environment.ProcessorCount + " threads";
        return "Updated every 2 seconds";
    }

    void DrawTabs(Graphics g, float pad, float y, float s)
    {
        var r = new RectangleF(pad, y, Width - pad * 2, 30 * s);
        using (var b = new SolidBrush(light ? Color.FromArgb(232, 232, 238) : Color.FromArgb(30, 30, 34)))
        using (var p = RR(r.X, r.Y, r.Width, r.Height, 9 * s)) g.FillPath(b, p);

        string[] names = { "Overview", "Cores", "Apps" };
        float segW = r.Width / 3;
        for (int i = 0; i < 3; i++)
        {
            var seg = new RectangleF(r.X + i * segW, r.Y + 2 * s, segW, r.Height - 4 * s);
            if (i == tab)
            {
                using (var b = new SolidBrush(light ? Color.White : Color.FromArgb(58, 58, 64)))
                using (var p = RR(seg.X + 2 * s, seg.Y, seg.Width - 4 * s, seg.Height, 7 * s)) g.FillPath(b, p);
            }
            using (var b = new SolidBrush(i == tab ? cFg : cDim))
            using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(names[i], fTab, b, seg, f);
            AddHit("tab" + i, seg);
        }
    }

    string StatusLine()
    {
        if (tab == 2) return cpu.ToString("0") + "% CPU  ·  " + (ramUsed / 1073741824.0).ToString("0.0") + " GB";
        float worst = Math.Max(cpu, Math.Max(gpu, cpuTemp > 0 ? cpuTemp : 0));
        if (worst >= 88) return "Under heavy load";
        if (worst >= 70) return "Working hard";
        return "Everything is calm";
    }

    void DrawOverview(Graphics g, ref float y, float s, float pad)
    {
        if (Has(M_CPU))
            y = MetricCard(g, y, "Processor", cpu.ToString("0") + "%", cpu, 100, blue, "CPU load", mhz > 0 ? mhz + " MHz" : "", s);
        if (Has(M_GPU))
        {
            string v = nvOk ? gpu.ToString("0") + "%" : "n/a";
            string sub = nvOk ? (gpuTemp > 0 ? gpuTemp + "°C  ·  " : "") + (vramTotal > 0 ? (vramUsed / 1073741824.0).ToString("0.0") + " GB VRAM" : "") : "no NVIDIA GPU";
            y = MetricCard(g, y, "Graphics", v, nvOk ? gpu : 0, 100, purple, "GPU load", sub, s);
        }
        if (Has(M_RAM))
        {
            float pct = ramTotal > 0 ? (float)((double)ramUsed / ramTotal * 100.0) : 0;
            y = MetricCard(g, y, "Memory", pct.ToString("0") + "%", pct, 100, green, "in use",
                (ramUsed / 1073741824.0).ToString("0.0") + " of " + (ramTotal / 1073741824.0).ToString("0.0") + " GB", s);
        }
        if (Has(M_TEMP))
        {
            string v = cpuTemp > 0 ? cpuTemp.ToString("0") + "°" : "n/a";
            string st = cpuTemp <= 0 ? "start Core Temp" : cpuTemp < 55 ? "Cool" : cpuTemp < 72 ? "Normal" : cpuTemp < 85 ? "Warm" : "Hot";
            y = MetricCard(g, y, "Temperature", v, cpuTemp > 0 ? Math.Min(100, cpuTemp) : 0, 100, green, "CPU package", st, s);
        }
        if (Has(M_DISK))
        {
            float pct = diskTotalGb > 0 ? (float)((1 - diskFreeGb / diskTotalGb) * 100) : 0;
            y = MetricCard(g, y, "Storage", pct.ToString("0") + "%", pct, 100, indigo, "C: used", diskFreeGb.ToString("0.0") + " GB free", s);
        }
        if (Has(M_NET))
            y = MetricCard(g, y, "Network", netDown.ToString("0.0") + " MB/s", (float)Math.Min(100, netDown * 20), 100, cyan, "download", "↑ " + netUp.ToString("0.0") + " MB/s", s);

        float gh = Height - y - 34 * s;
        if (gh > 20 * s) DrawGraph(g, new RectangleF(pad, y + 2 * s, Width - pad * 2, gh), s);
    }

    void DrawCores(Graphics g, ref float y, float s, float pad)
    {
        using (var b = new SolidBrush(cDim))
        using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
            g.DrawString(mhz > 0 ? (mhz + " MHz now  ·  " + maxMhz + " MHz max") : "", fSmall, b, new RectangleF(pad, y - 6 * s, Width - pad * 2, 16 * s), f);
        y += 16 * s;

        for (int i = 0; i < coreLoad.Length; i++)
        {
            var card = new RectangleF(pad, y, Width - pad * 2, 34 * s);
            using (var p = RR(card.X, card.Y, card.Width, card.Height, 10 * s))
            {
                using (var b = new SolidBrush(cCard)) g.FillPath(b, p);
                using (var pen = new Pen(light ? Color.FromArgb(255, 229, 229, 235) : Color.FromArgb(255, 42, 42, 48), 1f)) g.DrawPath(pen, p);
            }

            using (var b = new SolidBrush(cDim))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
                g.DrawString("Core " + i, fLabel, b, new RectangleF(card.X + 10 * s, card.Y, 70 * s, card.Height), f);

            float load = i < coreLoad.Length ? coreLoad[i] : 0;
            float temp = i < coreTemp.Length ? coreTemp[i] : -1;
            Color tone = Tone(load, blue);

            float barX = card.X + 74 * s, barW = card.Width - 74 * s - (temp > 0 ? 54 * s : 12 * s);
            float barY = card.Y + card.Height / 2 - 2.5f * s, barH = Math.Max(3.5f, 5 * s);
            using (var b = new SolidBrush(cTrack))
            { var p = RR(barX, barY, barW, barH, barH / 2); g.FillPath(b, p); p.Dispose(); }
            float fw = Math.Max(barH, barW * (Math.Max(0, Math.Min(100, load)) / 100f));
            using (var b = new SolidBrush(tone))
            { var p = RR(barX, barY, fw, barH, barH / 2); g.FillPath(b, p); p.Dispose(); }

            using (var b = new SolidBrush(cFg))
            using (var f = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                g.DrawString(load.ToString("0") + "%", fLabel, b, new RectangleF(barX, card.Y, barW, card.Height), f);

            if (temp > 0)
            {
                using (var b = new SolidBrush(Tone(temp, green)))
                using (var f = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    g.DrawString(temp.ToString("0") + "°", fLabel, b, new RectangleF(card.Right - 54 * s, card.Y, 44 * s, card.Height), f);
            }
            y += 40 * s;
        }
    }

    void DrawProcs(Graphics g, ref float y, float s, float pad)
    {
        if (topProcs.Count == 0)
        {
            using (var b = new SolidBrush(cDim))
            using (var f = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString("Collecting…", fLabel, b, new RectangleF(pad, y + 20 * s, Width - pad * 2, 20 * s), f);
            return;
        }

        foreach (var p in topProcs)
        {
            var card = new RectangleF(pad, y, Width - pad * 2, 34 * s);
            using (var path = RR(card.X, card.Y, card.Width, card.Height, 10 * s))
            {
                using (var b = new SolidBrush(cCard)) g.FillPath(b, path);
                using (var pen = new Pen(light ? Color.FromArgb(255, 229, 229, 235) : Color.FromArgb(255, 42, 42, 48), 1f)) g.DrawPath(pen, path);
            }

            string nm = p.Name.Length > 18 ? p.Name.Substring(0, 17) + "…" : p.Name;
            using (var b = new SolidBrush(cFg))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
                g.DrawString(nm, fLabel, b, new RectangleF(card.X + 10 * s, card.Y, card.Width - 90 * s, card.Height), f);

            using (var b = new SolidBrush(cDim))
            using (var f = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                g.DrawString((p.Ram / 1048576).ToString("0") + " MB", fSmall, b, new RectangleF(card.X + card.Width - 140 * s, card.Y, 74 * s, card.Height), f);

            using (var b = new SolidBrush(Tone(p.Cpu, blue)))
            using (var f = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                g.DrawString(p.Cpu.ToString("0.0") + "%", fLabel, b, new RectangleF(card.X + card.Width - 62 * s, card.Y, 52 * s, card.Height), f);

            y += 38 * s;
        }
    }

    float MetricCard(Graphics g, float y, string label, string value, float val, float max, Color color, string caption, string extra, float s)
    {
        float pad = 16 * s, h = 48 * s;
        var card = new RectangleF(pad, y, Width - pad * 2, h);

        using (var p = RR(card.X, card.Y, card.Width, card.Height, 12 * s))
        {
            using (var b = new SolidBrush(cCard)) g.FillPath(b, p);
            using (var pen = new Pen(light ? Color.FromArgb(255, 229, 229, 235) : Color.FromArgb(255, 42, 42, 48), 1f)) g.DrawPath(pen, p);
        }

        Color tone = Tone(max > 0 ? val / max * 100f : 0, color);

        using (var b = new SolidBrush(cDim))
        using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
            g.DrawString(label, fLabel, b, new RectangleF(card.X + 12 * s, card.Y + 5 * s, 150 * s, 18 * s), f);

        using (var b = new SolidBrush(cFg))
        using (var f = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            g.DrawString(value, fValue, b, new RectangleF(card.X + card.Width - 150 * s, card.Y + 2 * s, 138 * s, 24 * s), f);

        if (extra.Length > 0)
        {
            using (var b = new SolidBrush(cDim))
            using (var f = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                g.DrawString(extra, fSmall, b, new RectangleF(card.X + card.Width - 160 * s, card.Y + 24 * s, 148 * s, 14 * s), f);
        }

        float barY = card.Bottom - 12 * s, barH = Math.Max(4f, 5 * s), barW = card.Width - 24 * s;
        using (var b = new SolidBrush(cTrack))
        { var p = RR(card.X + 12 * s, barY, barW, barH, barH / 2); g.FillPath(b, p); p.Dispose(); }
        float fw = Math.Max(barH, barW * (Math.Max(0f, Math.Min(max, val)) / max));
        using (var b = new SolidBrush(tone))
        { var p = RR(card.X + 12 * s, barY, fw, barH, barH / 2); g.FillPath(b, p); p.Dispose(); }

        return y + h + 8 * s;
    }

    void DrawGraph(Graphics g, RectangleF area, float s)
    {
        using (var p = RR(area.X, area.Y, area.Width, area.Height, 12 * s))
        {
            using (var b = new SolidBrush(cCard)) g.FillPath(b, p);
            using (var pen = new Pen(light ? Color.FromArgb(255, 229, 229, 235) : Color.FromArgb(255, 42, 42, 48), 1f)) g.DrawPath(pen, p);
        }

        var inner = new RectangleF(area.X + 10 * s, area.Y + 8 * s, area.Width - 20 * s, area.Height - 16 * s);
        for (int i = 1; i < 3; i++)
        {
            float gy = inner.Y + inner.Height * i / 3f;
            using (var pen = new Pen(cGrid, 1f)) g.DrawLine(pen, inner.X, gy, inner.Right, gy);
        }
        DrawSeries(g, hGpu, inner, purple, 1.6f * s, false);
        DrawSeries(g, hCpu, inner, blue, 1.8f * s, true);
    }

    void DrawSeries(Graphics g, List<float> data, RectangleF area, Color color, float thick, bool fill)
    {
        if (data.Count < 2) return;
        int n = data.Count;
        var pts = new PointF[n];
        for (int i = 0; i < n; i++)
        {
            float x = area.X + area.Width * i / 89f;
            float v = Math.Max(0, Math.Min(100, data[i])) / 100f;
            pts[i] = new PointF(x, area.Bottom - area.Height * v);
        }
        if (fill)
        {
            var poly = new List<PointF>(pts);
            poly.Add(new PointF(pts[n - 1].X, area.Bottom));
            poly.Add(new PointF(pts[0].X, area.Bottom));
            using (var brush = new LinearGradientBrush(
                new RectangleF(area.X, area.Y - 1, Math.Max(1, area.Width), Math.Max(2, area.Height)),
                Color.FromArgb(90, color), Color.FromArgb(0, color), LinearGradientMode.Vertical))
                g.FillPolygon(brush, poly.ToArray());
        }
        using (var pen = new Pen(color, Math.Max(1.1f, thick)))
        {
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, pts);
        }
    }

    void DrawSettings(Graphics g)
    {
        float s = S, pad = 16 * s;

        btnBack = new RectangleF(pad, 16 * s, 30 * s, 30 * s);
        GlassButton(g, btnBack, "\uE72B", "back", s);

        using (var b = new SolidBrush(cFg))
        using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
            g.DrawString("Settings", fTitle, b, new RectangleF(pad + 38 * s, 18 * s, 160 * s, 26 * s), f);

        GlassButton(g, new RectangleF(Width - pad - 30 * s, 16 * s, 30 * s, 30 * s), "\uE711", "close", s);

        float y = 58 * s;
        y = SectionLabel(g, y, "SHOW IN OVERVIEW", s);
        y = SwitchRow(g, y, "Processor", Has(M_CPU), "m0", s);
        y = SwitchRow(g, y, "Graphics", Has(M_GPU), "m1", s);
        y = SwitchRow(g, y, "Memory", Has(M_RAM), "m2", s);
        y = SwitchRow(g, y, "Temperature", Has(M_TEMP), "m3", s);
        y = SwitchRow(g, y, "Storage", Has(M_DISK), "m4", s);
        y = SwitchRow(g, y, "Network", Has(M_NET), "m5", s);

        y += 6 * s;
        y = SectionLabel(g, y, "APPEARANCE", s);

        DrawSegment(g, new RectangleF(pad, y, Width - pad * 2, 30 * s), new string[] { "Dark", "Light" }, light ? 1 : 0, new string[] { "theme0", "theme1" }, s);
        y += 38 * s;

        y = SwitchRow(g, y, "Start with Windows", IsStartup(), "startup", s);

        y += 4 * s;
        btnAddApp = new RectangleF(pad, y, Width - pad * 2, 32 * s);
        bool hov = Hovered("addapp");
        using (var b = new SolidBrush(light ? (hov ? Color.FromArgb(230, 230, 236) : Color.FromArgb(238, 238, 243)) : (hov ? Color.FromArgb(48, 48, 54) : Color.FromArgb(40, 40, 46))))
        using (var p = RR(btnAddApp.X, btnAddApp.Y, btnAddApp.Width, btnAddApp.Height, 10 * s)) g.FillPath(b, p);

        using (var b = new SolidBrush(cFg))
        using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString("+  Add an app", fLabel, b, btnAddApp, f);
        AddHit("addapp", btnAddApp);
    }

    float SectionLabel(Graphics g, float y, string text, float s)
    {
        using (var b = new SolidBrush(cDim))
        using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
            g.DrawString(text, fSmall, b, new RectangleF(16 * s, y, Width - 32 * s, 16 * s), f);
        return y + 20 * s;
    }

    float SwitchRow(Graphics g, float y, string label, bool on, string id, float s)
    {
        float pad = 16 * s, h = 28 * s;
        var row = new RectangleF(pad, y, Width - pad * 2, h);
        if (Hovered(id))
        {
            using (var b = new SolidBrush(light ? Color.FromArgb(236, 236, 242) : Color.FromArgb(36, 36, 42)))
            using (var p = RR(row.X - 4 * s, row.Y, row.Width + 8 * s, row.Height, 8 * s)) g.FillPath(b, p);
        }
        using (var b = new SolidBrush(cFg))
        using (var f = new StringFormat { LineAlignment = StringAlignment.Center })
            g.DrawString(label, fSwitch, b, new RectangleF(row.X + 4 * s, row.Y, row.Width - 60 * s, h), f);
        DrawSwitch(g, new RectangleF(row.Right - 42 * s, row.Y + (row.Height - 22 * s) / 2f, 42 * s, 22 * s), on, s);
        AddHit(id, row);
        return y + h;
    }

    void DrawSwitch(Graphics g, RectangleF r, bool on, float s)
    {
        Color back = on ? green : (light ? Color.FromArgb(214, 214, 220) : Color.FromArgb(72, 72, 78));
        using (var b = new SolidBrush(back))
        using (var p = RR(r.X, r.Y, r.Width, r.Height, r.Height / 2)) g.FillPath(b, p);
        float k = r.Height - 4 * s, kx = on ? r.Right - k - 2 * s : r.X + 2 * s;
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx, r.Y + 2 * s, k, k);
    }

    void DrawSegment(Graphics g, RectangleF r, string[] labels, int selected, string[] ids, float s)
    {
        using (var b = new SolidBrush(light ? Color.FromArgb(232, 232, 238) : Color.FromArgb(30, 30, 34)))
        using (var p = RR(r.X, r.Y, r.Width, r.Height, 9 * s)) g.FillPath(b, p);
        float segW = r.Width / labels.Length;
        for (int i = 0; i < labels.Length; i++)
        {
            var seg = new RectangleF(r.X + i * segW, r.Y + 2 * s, segW, r.Height - 4 * s);
            if (i == selected)
            {
                using (var b = new SolidBrush(light ? Color.White : Color.FromArgb(58, 58, 64)))
                using (var p = RR(seg.X + 2 * s, seg.Y, seg.Width - 4 * s, seg.Height, 7 * s)) g.FillPath(b, p);
            }
            using (var b = new SolidBrush(i == selected ? cFg : cDim))
            using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(labels[i], fLabel, b, seg, f);
            AddHit(ids[i], seg);
        }
    }

    void DrawChip(Graphics g)
    {
        float x = 13, cy = Height / 2f;
        var parts = new List<KeyValuePair<string, Color>>();
        if (Has(M_CPU)) parts.Add(new KeyValuePair<string, Color>(cpu.ToString("0") + "%", Tone(cpu, blue)));
        if (Has(M_GPU) && nvOk) parts.Add(new KeyValuePair<string, Color>(gpu.ToString("0") + "%", Tone(gpu, purple)));
        if (Has(M_TEMP) && cpuTemp > 0) parts.Add(new KeyValuePair<string, Color>(cpuTemp.ToString("0") + "°", Tone(cpuTemp, green)));
        if (Has(M_RAM)) parts.Add(new KeyValuePair<string, Color>((ramUsed / 1073741824.0).ToString("0.0") + "G", green));

        using (var sf = new StringFormat { LineAlignment = StringAlignment.Center })
        using (var b = new SolidBrush(cFg))
        {
            foreach (var p in parts)
            {
                using (var dot = new SolidBrush(p.Value)) g.FillEllipse(dot, x, cy - 2.5f, 5, 5);
                x += 9;
                var sz = g.MeasureString(p.Key, fChip);
                g.DrawString(p.Key, fChip, b, new RectangleF(x, 0, sz.Width + 2, Height), sf);
                x += sz.Width + 11;
                if (x > Width - 14) break;
            }
        }
    }

    // ---------------- input ----------------
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST && !chip)
        {
            int lp = m.LParam.ToInt32();
            int x = unchecked((short)(lp & 0xFFFF)), y = unchecked((short)((lp >> 16) & 0xFFFF));
            var p = PointToClient(new Point(x, y));
            if (p.X >= Width - 14 && p.Y >= Height - 14) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
        }
        base.WndProc(ref m);
    }

    string HitAt(Point p)
    {
        for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i].Id;
        return "";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (leftDown && !dragging && (Math.Abs(e.X - downAt.X) > 4 || Math.Abs(e.Y - downAt.Y) > 4))
        {
            dragging = true;
            N.ReleaseCapture();
            N.SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            return;
        }
        string h = HitAt(e.Location);
        if (h != hover) { hover = h; Cursor = h.Length > 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) { menu.Show(this, e.Location); return; }
        if (e.Button == MouseButtons.Left)
        {
            if (HitAt(e.Location).Length > 0) return;
            leftDown = true; dragging = false; downAt = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        leftDown = false;
        if (chip) chipPos = Location; else { panelSize = Size; panelPos = Location; }
        SaveCfg();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            string id = HitAt(e.Location);
            if (id.Length > 0) { Dispatch(id); return; }
            if (chip) SetChip(false);
        }
        base.OnMouseClick(e);
    }

    void Dispatch(string id)
    {
        if (id == "gear") { settingsOpen = true; EnsureHeight(404f); viewTarget = 1; Invalidate(); return; }
        if (id == "back") { settingsOpen = false; viewTarget = 0; Invalidate(); return; }
        if (id == "collapse") { SetChip(true); return; }
        if (id == "launch") { ShowAppsMenu(); return; }
        if (id == "quit" || id == "close") { tick.Stop(); SaveCfg(); Application.Exit(); return; }
        if (id == "addapp") { AddApp(); return; }
        if (id == "startup") { SetStartup(!IsStartup()); Invalidate(); return; }
        if (id == "theme0") { light = false; ApplyTheme(); SaveCfg(); Invalidate(); return; }
        if (id == "theme1") { light = true; ApplyTheme(); SaveCfg(); Invalidate(); return; }
        if (id == "tab0" || id == "tab1" || id == "tab2")
        {
            tab = id[3] - '0'; SaveCfg(); EnsureHeight(ContentDesignH()); Invalidate(); return;
        }
        if (id.StartsWith("m") && id.Length == 2)
        {
            int bit = 1 << (id[1] - '0');
            if ((metricMask ^ bit) == 0) return;
            metricMask ^= bit; SaveCfg(); EnsureHeight(ContentDesignH()); Invalidate();
            return;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (chip) SetChip(false);
        base.OnMouseDoubleClick(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (IsHandleCreated)
        {
            if (!chip) panelSize = Size;
            RebuildFonts(); ApplyShape(); Invalidate();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        try
        {
            if (ctView != IntPtr.Zero) N.UnmapViewOfFile(ctView);
            if (ctMap != IntPtr.Zero) N.CloseHandle(ctMap);
        }
        catch { }
        base.OnFormClosing(e);
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => LogErr(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (s, e) => LogErr(e.ExceptionObject as Exception);

        bool made;
        using (var mutex = new System.Threading.Mutex(true, "Pulse.Single", out made))
        {
            if (!made) return;
            try { Application.Run(new Monitor()); }
            catch (Exception ex) { LogErr(ex); }
            GC.KeepAlive(mutex);
        }
    }
}
