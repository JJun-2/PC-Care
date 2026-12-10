using System.Runtime.InteropServices;

namespace PcCare.Core;

/// <summary>
/// PC Care 자신을 가볍게: 게임·무거운 작업 중에는 효율 모드(EcoQoS: Windows 11 은 효율 코어·낮은 클럭에서 돌림) + 낮은 우선순위.
/// 그리고 CPU 부근 온도를 PowerShell 없이 바로 읽기 (성능 카운터 PDH)
/// </summary>
public static class LowImpact
{
    [StructLayout(LayoutKind.Sequential)]
    struct PowerThrottling { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(IntPtr h, int cls, ref PowerThrottling info, int size);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetPriorityClass(IntPtr h, uint cls);
    const int ProcessPowerThrottling = 4;
    const uint ExecutionSpeed = 1, NORMAL = 0x20, BELOW_NORMAL = 0x4000;

    public static bool Quiet { get; private set; }

    /// <summary>켜면 PC Care 가 효율 모드·낮은 우선순위로 (게임·작업에 CPU 를 양보)</summary>
    public static void SetQuiet(bool on)
    {
        if (Quiet == on) return;
        Quiet = on;
        try
        {
            var st = new PowerThrottling { Version = 1, ControlMask = ExecutionSpeed, StateMask = on ? ExecutionSpeed : 0 };
            SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref st, Marshal.SizeOf<PowerThrottling>());
            SetPriorityClass(GetCurrentProcess(), on ? BELOW_NORMAL : NORMAL);
        }
        catch { }
    }

    // ---------------------------------------------------------------- 온도 (PDH)

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string src, IntPtr user, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);
    const uint PDH_FMT_DOUBLE = 0x200, PDH_MORE_DATA = 0x800007D2;
    static IntPtr _q, _c;
    static bool _tenths, _failed;
    static readonly object _lock = new();

    /// <summary>Windows 온도 센서 중 가장 높은 값(°C). 센서가 없거나 못 읽으면 null. 매우 가벼움 (프로그램을 따로 띄우지 않음)</summary>
    public static int? ThermalZoneMax()
    {
        lock (_lock)
        {
            if (_failed) return null;
            try
            {
                if (_q == IntPtr.Zero)
                {
                    if (PdhOpenQuery(null, IntPtr.Zero, out _q) != 0) { _failed = true; return null; }
                    if (PdhAddEnglishCounter(_q, @"\Thermal Zone Information(*)\High Precision Temperature", IntPtr.Zero, out _c) == 0) _tenths = true;
                    else if (PdhAddEnglishCounter(_q, @"\Thermal Zone Information(*)\Temperature", IntPtr.Zero, out _c) != 0) { _failed = true; return null; }
                }
                if (PdhCollectQueryData(_q) != 0) return null;
                uint size = 0;
                var r = PdhGetFormattedCounterArray(_c, PDH_FMT_DOUBLE, ref size, out var count, IntPtr.Zero);
                if (r != PDH_MORE_DATA || size == 0) return null;
                var buf = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (PdhGetFormattedCounterArray(_c, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return null;
                    double best = double.NaN;
                    int item = IntPtr.Size + 16; // 이름 포인터 + (상태 4 + 빈칸 4 + double 8)
                    for (int i = 0; i < count; i++)
                    {
                        var p = buf + i * item;
                        if (Marshal.ReadInt32(p + IntPtr.Size) != 0) continue; // 상태가 정상 아님
                        double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p + IntPtr.Size + 8));
                        double c = (_tenths ? v / 10.0 : v) - 273.15;
                        if (c is > 5 and < 125 && (double.IsNaN(best) || c > best)) best = c;
                    }
                    return double.IsNaN(best) ? null : (int)Math.Round(best);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { _failed = true; return null; }
        }
    }

    // ---------------------------------------------------------------- 엔비디아 그래픽카드 (NVML 직접 호출)
    // nvidia-smi.exe 를 띄우면 그때마다 드라이버를 새로 열어 게임이 순간 끊길 수 있음 → 드라이버 라이브러리(nvml.dll)를 한 번 열어 두고 바로 물음

    [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct NvMem { public ulong Total, Free, Used; }
    delegate int FnInit();
    delegate int FnHandle(uint index, out IntPtr dev);
    delegate int FnTemp(IntPtr dev, int sensor, out uint temp);
    delegate int FnUtil(IntPtr dev, out NvUtil u);
    delegate int FnMem(IntPtr dev, out NvMem m);
    delegate int FnName(IntPtr dev, byte[] name, uint len);
    static IntPtr _nvDev; static bool _nvTried, _nvOk;
    static FnTemp _nvTemp; static FnUtil _nvUtil; static FnMem _nvMem;
    public static string NvName { get; private set; } = "";

    static bool NvInit()
    {
        if (_nvTried) return _nvOk;
        _nvTried = true;
        try
        {
            IntPtr lib = IntPtr.Zero;
            foreach (var p in new[] { System.IO.Path.Combine(Environment.SystemDirectory, "nvml.dll"),
                                      System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll") })
                if (System.IO.File.Exists(p) && NativeLibrary.TryLoad(p, out lib)) break;
            if (lib == IntPtr.Zero) return false;
            T F<T>(string n) where T : Delegate => NativeLibrary.TryGetExport(lib, n, out var a) ? Marshal.GetDelegateForFunctionPointer<T>(a) : null;
            var init = F<FnInit>("nvmlInit_v2"); var handle = F<FnHandle>("nvmlDeviceGetHandleByIndex_v2");
            _nvTemp = F<FnTemp>("nvmlDeviceGetTemperature"); _nvUtil = F<FnUtil>("nvmlDeviceGetUtilizationRates"); _nvMem = F<FnMem>("nvmlDeviceGetMemoryInfo");
            var name = F<FnName>("nvmlDeviceGetName");
            if (init == null || handle == null || _nvTemp == null || init() != 0 || handle(0, out _nvDev) != 0) return false;
            if (name != null) { var b = new byte[96]; if (name(_nvDev, b, (uint)b.Length) == 0) NvName = System.Text.Encoding.ASCII.GetString(b).TrimEnd('\0'); }
            _nvOk = true;
        }
        catch { _nvOk = false; }
        return _nvOk;
    }

    public static bool HasNvml => NvInit();
    /// <summary>그래픽카드 이름 (엔비디아는 NVML, 그 밖은 Windows 가 알려 준 이름)</summary>
    public static string GpuName => NvName.Length > 0 ? NvName : _winName;
    /// <summary>온도·사용률을 읽을 수 있는 그래픽카드가 있는지 (회사 상관없이)</summary>
    public static bool HasGpuSensor { get { var g = Gpu(); return g != null && (g.Value.temp != null || g.Value.load != null); } }

    // ---------------------------------------------------------------- 그 밖의 그래픽카드 (AMD·인텔·기타): 작업 관리자와 같은 방법

    [StructLayout(LayoutKind.Sequential)] struct AdapterInfo { public uint hAdapter; public uint LuidLow; public int LuidHigh; public uint NumOfSources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] struct EnumAdapters2 { public uint NumAdapters; public IntPtr pAdapters; }
    [StructLayout(LayoutKind.Sequential)] struct QueryInfo { public uint hAdapter; public int Type; public IntPtr pData; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] struct CloseAdapter { public uint hAdapter; }
    [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref EnumAdapters2 e);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref QueryInfo q);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref CloseAdapter c);
    const int KMTQAITYPE_GETSEGMENTSIZE = 3, KMTQAITYPE_ADAPTERREGISTRYINFO = 8, KMTQAITYPE_ADAPTERPERFDATA = 62;
    static string _winName = "";
    static (uint low, int high)? _winLuid;
    static long _winMemTotalMB;
    static IntPtr _gq, _gEng, _gMem;
    static bool _winFailed;

    static int Query(uint h, int type, IntPtr buf, int size)
    {
        var q = new QueryInfo { hAdapter = h, Type = type, pData = buf, Size = (uint)size };
        return D3DKMTQueryAdapterInfo(ref q);
    }

    /// <summary>그래픽 메모리가 가장 큰 어댑터(보통 외장 그래픽카드)를 골라 온도(작업 관리자와 같은 값)·이름·메모리 크기</summary>
    static int? WinPerf()
    {
        var e = new EnumAdapters2();
        if (D3DKMTEnumAdapters2(ref e) != 0 || e.NumAdapters == 0) return null;
        int sz = Marshal.SizeOf<AdapterInfo>();
        var arr = Marshal.AllocHGlobal(sz * (int)e.NumAdapters);
        try
        {
            e.pAdapters = arr;
            if (D3DKMTEnumAdapters2(ref e) != 0) return null;
            int? bestTemp = null; long bestMem = -1;
            for (int i = 0; i < e.NumAdapters; i++)
            {
                var a = Marshal.PtrToStructure<AdapterInfo>(arr + i * sz);
                try
                {
                    // 이름
                    var reg = Marshal.AllocHGlobal(2080 * 2);
                    string name = "";
                    try { if (Query(a.hAdapter, KMTQAITYPE_ADAPTERREGISTRYINFO, reg, 2080 * 2) == 0) name = Marshal.PtrToStringUni(reg, 260).TrimEnd('\0'); }
                    finally { Marshal.FreeHGlobal(reg); }
                    if (name.Length == 0 || name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) || name.Contains("Remote", StringComparison.OrdinalIgnoreCase)) continue;
                    // 전용 그래픽 메모리 크기
                    long mem = 0;
                    var seg = Marshal.AllocHGlobal(24);
                    try { if (Query(a.hAdapter, KMTQAITYPE_GETSEGMENTSIZE, seg, 24) == 0) mem = Marshal.ReadInt64(seg) / 1048576; }
                    finally { Marshal.FreeHGlobal(seg); }
                    if (mem <= bestMem) continue;
                    // 온도 (WDDM 2.4 이상, 1/10 °C)
                    int? temp = null;
                    var perf = Marshal.AllocHGlobal(64);
                    try
                    {
                        for (int k = 0; k < 64; k += 4) Marshal.WriteInt32(perf + k, 0);
                        if (Query(a.hAdapter, KMTQAITYPE_ADAPTERPERFDATA, perf, 64) == 0) { var t = Marshal.ReadInt32(perf + 56); if (t > 0 && t < 1500) temp = (int)Math.Round(t / 10.0); }
                    }
                    finally { Marshal.FreeHGlobal(perf); }
                    bestMem = mem; bestTemp = temp; _winName = name; _winLuid = (a.LuidLow, a.LuidHigh); _winMemTotalMB = mem;
                }
                finally { var c = new CloseAdapter { hAdapter = a.hAdapter }; D3DKMTCloseAdapter(ref c); }
            }
            return bestTemp;
        }
        finally { Marshal.FreeHGlobal(arr); }
    }

    static (int? temp, int? load, int? memUsed, int? memTotal)? WinGpu()
    {
        if (_winFailed) return null;
        try
        {
            int? temp = WinPerf();
            if (_winLuid == null) { _winFailed = true; return null; }
            var luid = $"luid_0x{_winLuid.Value.high:X8}_0x{_winLuid.Value.low:X8}";
            // 사용률·사용 중인 메모리: 성능 카운터 (처음 한 번은 0)
            if (_gq == IntPtr.Zero)
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out _gq) != 0) { _winFailed = true; return null; }
                PdhAddEnglishCounter(_gq, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gEng);
                PdhAddEnglishCounter(_gq, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _gMem);
            }
            int? load = null, used = null;
            if (PdhCollectQueryData(_gq) == 0)
            {
                var eng = Items(_gEng).Where(x => x.name.Contains(luid, StringComparison.OrdinalIgnoreCase)).ToList();
                if (eng.Count > 0)
                    load = (int)Math.Round(Math.Min(100, eng.GroupBy(x => System.Text.RegularExpressions.Regex.Match(x.name, "engtype_(.+)$").Groups[1].Value).Max(g => g.Sum(x => x.value))));
                var mem = Items(_gMem).Where(x => x.name.Contains(luid, StringComparison.OrdinalIgnoreCase)).Sum(x => x.value);
                if (mem > 0) used = (int)(mem / 1048576);
            }
            return (temp, load, used, _winMemTotalMB > 0 ? (int)_winMemTotalMB : null);
        }
        catch { _winFailed = true; return null; }
    }

    /// <summary>성능 카운터 묶음 읽기 → (인스턴스 이름, 값)</summary>
    static List<(string name, double value)> Items(IntPtr counter)
    {
        var r = new List<(string, double)>();
        if (counter == IntPtr.Zero) return r;
        uint size = 0;
        if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out var count, IntPtr.Zero) != PDH_MORE_DATA || size == 0) return r;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return r;
            int item = IntPtr.Size + 16;
            for (int i = 0; i < count; i++)
            {
                var p = buf + i * item;
                if (Marshal.ReadInt32(p + IntPtr.Size) != 0) continue;
                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "";
                r.Add((name, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p + IntPtr.Size + 8))));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return r;
    }

    /// <summary>
    /// 그래픽카드 온도(°C)·사용률(%)·메모리(MB). 엔비디아는 드라이버(NVML), 그 밖(AMD·인텔 등)은 작업 관리자와 같은 Windows 방법(D3DKMT·성능 카운터).
    /// 못 읽으면 null
    /// </summary>
    public static (int? temp, int? load, int? memUsed, int? memTotal)? Gpu()
    {
        lock (_lock)
        {
            if (!NvInit()) return WinGpu();
            try
            {
                int? t = _nvTemp(_nvDev, 0, out var tv) == 0 ? (int)tv : null;
                int? l = _nvUtil != null && _nvUtil(_nvDev, out var u) == 0 ? (int)u.Gpu : null;
                int? mu = null, mt = null;
                if (_nvMem != null && _nvMem(_nvDev, out var m) == 0) { mu = (int)(m.Used / 1048576); mt = (int)(m.Total / 1048576); }
                return (t, l, mu, mt);
            }
            catch { return null; }
        }
    }

    // ---------------------------------------------------------------- 모니터 주사율

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra; public uint Fields;
        public int PosX, PosY; public uint Orientation, FixedOutput;
        public short Color, Duplex, YRes, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels; public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int mode, ref DevMode dm);

    /// <summary>모니터마다 (이름, 지금 주사율, 같은 해상도에서 가장 높은 주사율)</summary>
    public static List<(string device, int now, int max, int w, int h)> RefreshRates()
    {
        var r = new List<(string, int, int, int, int)>();
        foreach (var scr in Screen.AllScreens)
        {
            try
            {
                var cur = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
                if (!EnumDisplaySettings(scr.DeviceName, -1, ref cur)) continue; // ENUM_CURRENT_SETTINGS
                int max = (int)cur.DisplayFrequency;
                for (int i = 0; i < 2000; i++)
                {
                    var dm = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
                    if (!EnumDisplaySettings(scr.DeviceName, i, ref dm)) break;
                    if (dm.PelsWidth == cur.PelsWidth && dm.PelsHeight == cur.PelsHeight && dm.DisplayFrequency > max && dm.DisplayFrequency < 1000) max = (int)dm.DisplayFrequency;
                }
                r.Add((scr.DeviceName, (int)cur.DisplayFrequency, max, (int)cur.PelsWidth, (int)cur.PelsHeight));
            }
            catch { }
        }
        return r;
    }

    /// <summary>PC Care 가 쓰던 메모리를 돌려줌 (게임 시작 때)</summary>
    public static void TrimSelf()
    {
        try { GC.Collect(); GC.WaitForPendingFinalizers(); Native.SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1)); } catch { }
    }
}
