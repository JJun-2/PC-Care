using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

public sealed class GpuInfo
{
    public string Name { get; set; } = "";
    public long VramBytes { get; set; }
    public string Driver { get; set; } = "";
}

public sealed class DiskSpec
{
    public string Name { get; set; } = "";
    public string Media { get; set; } = "";
    public string Bus { get; set; } = "";
    public string Health { get; set; } = "";
    public long Size { get; set; }
}

public sealed class MonitorSpec
{
    public string Device { get; set; } = "";
    public bool Primary { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int Hz { get; set; }
    public int ScalePercent { get; set; }
}

public sealed class PcSpec
{
    public string Os { get; set; } = "";
    public string Cpu { get; set; } = "";
    public int Cores { get; set; }
    public int Threads { get; set; }
    public int CpuMhz { get; set; }
    public long RamBytes { get; set; }
    public int RamMhz { get; set; }
    public List<GpuInfo> Gpus { get; set; } = new();
    public List<DiskSpec> Disks { get; set; } = new();
    public List<MonitorSpec> Monitors { get; set; } = new();
    public bool IsLaptop { get; set; }
    public int BatteryPercent { get; set; } = -1;
    public string Board { get; set; } = "";
    public bool SystemOnSsd { get; set; } = true;

    // 상태
    public uint MemLoad { get; set; }
    public double SysFreePercent { get; set; }
    public TimeSpan Uptime { get; set; }

    /// <summary>low / mid / high</summary>
    public string Tier { get; set; } = "mid";
    public int TierScore { get; set; }
    public List<string> TierReasons { get; set; } = new();

    public string BestGpu => Gpus.OrderByDescending(g => g.VramBytes).FirstOrDefault()?.Name ?? "알 수 없음";
    public long BestVram => Gpus.Count == 0 ? 0 : Gpus.Max(g => g.VramBytes);

    public string TierName => Tier switch { "low" => "저사양", "high" => "고사양", _ => "중간 사양" };
}

/// <summary>추천 설정 한 줄 (적용 전 미리보기용)</summary>
public sealed class SpecChange
{
    public string Title { get; set; }
    public string From { get; set; }
    public string To { get; set; }
    public bool Locked { get; set; }
    public Action Apply { get; set; }
}

/// <summary>PC 사양·상태 검사 → 등급 판정 → 사양에 맞는 설정 추천</summary>
public sealed class SpecService
{
    readonly AppHost H;
    public SpecService(AppHost h) => H = h;

    // ---- 검사 결과 보관 (사용자 PC 안에서만) ----
    // 부품·모델 정보라서 설정 파일(백업·내보내기·USB 휴대용 폴더로 따라다닐 수 있음)에 넣지 않고,
    // 이 PC 전용 폴더(LocalApplicationData)의 별도 파일에만 저장합니다. 업로드·메일·'내 PC들' 공유 어디에도 쓰지 않습니다.
    static string CachePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.InternalName, "local", "spec-cache.json");

    sealed class SpecCache { public int V { get; set; } = 1; public DateTime ScannedAt { get; set; } public PcSpec Spec { get; set; } }

    PcSpec _last; bool _loaded;
    /// <summary>마지막 검사 결과. 프로그램을 껐다 켜도 '다시 검사'를 누르기 전까지 그대로 유지</summary>
    public PcSpec Last { get { if (!_loaded) { _loaded = true; LoadCache(); } return _last; } private set { _last = value; _loaded = true; } }
    /// <summary>마지막으로 검사한 시각 (검사한 적 없으면 default)</summary>
    public DateTime ScannedAt { get { _ = Last; return _scannedAt; } }
    DateTime _scannedAt;

    void LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return;
            var c = JsonSerializer.Deserialize<SpecCache>(File.ReadAllText(CachePath, System.Text.Encoding.UTF8));
            if (c?.Spec == null || c.V != 1) return;
            _last = c.Spec; _scannedAt = c.ScannedAt;
        }
        catch (Exception ex) { Log.Error("사양 검사 결과 읽기", ex); }   // 깨진 파일이면 없는 것으로 (다시 검사하면 됨)
    }

    void SaveCache(PcSpec s, DateTime at)
    {
        try
        {
            var dir = Path.GetDirectoryName(CachePath);
            Directory.CreateDirectory(dir);
            var tmp = CachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new SpecCache { ScannedAt = at, Spec = s }), System.Text.Encoding.UTF8);
            File.Move(tmp, CachePath, true);   // 쓰다 꺼져도 예전 파일이 남도록 바꿔치기
        }
        catch (Exception ex) { Log.Error("사양 검사 결과 저장", ex); }
    }

    /// <summary>저장된 검사 결과를 지움 (설정 &gt; 개인정보 정리 등에서 쓸 수 있음)</summary>
    public void ForgetLocal()
    {
        try { if (File.Exists(CachePath)) File.Delete(CachePath); } catch { }
        _last = null; _scannedAt = default; _loaded = true;
    }

    public async Task<PcSpec> ScanAsync(Action<string> progress = null)
    {
        var s = new PcSpec();
        int step = 0;
        void P(string m) { progress?.Invoke(m); H.SetProgress(Math.Min(100, ++step * 25), m); }

        P("운영체제·CPU 확인 중...");
        s.Os = SysInfo.OsName;
        s.Cpu = SysInfo.CpuName;
        s.Threads = Environment.ProcessorCount;
        var mem = SysInfo.Memory();
        s.RamBytes = (long)mem.total;
        s.MemLoad = mem.load;
        s.Uptime = SysInfo.Uptime;
        var d = SysInfo.SysDrive;
        if (d is { IsReady: true }) s.SysFreePercent = 100.0 * d.AvailableFreeSpace / d.TotalSize;

        P("하드웨어 정보 읽는 중 (CPU·메모리·그래픽·디스크)...");
        // PowerShell 한 번으로 전부 JSON 으로 받음
        var json = await Shell.PowerShell(@"
$cpu = Get-CimInstance Win32_Processor | Select-Object -First 1 NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed
$ram = Get-CimInstance Win32_PhysicalMemory | Measure-Object -Property Speed -Maximum
$gpu = Get-CimInstance Win32_VideoController | ForEach-Object {
  @{ Name = $_.Name; Vram = [int64]$_.AdapterRAM; Driver = $_.DriverVersion }
}
$q = Get-ItemProperty 'HKLM:\SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0*' -ErrorAction SilentlyContinue |
     Where-Object { $_.'HardwareInformation.qwMemorySize' } | ForEach-Object { @{ Name = $_.DriverDesc; Vram = [int64]$_.'HardwareInformation.qwMemorySize' } }
$disk = Get-PhysicalDisk | ForEach-Object { @{ Name = $_.FriendlyName; Media = [string]$_.MediaType; Bus = [string]$_.BusType; Health = [string]$_.HealthStatus; Size = [int64]$_.Size } }
$sysDisk = (Get-Partition -DriveLetter ($env:SystemDrive.Substring(0,1)) -ErrorAction SilentlyContinue | Get-Disk -ErrorAction SilentlyContinue | Get-PhysicalDisk -ErrorAction SilentlyContinue).MediaType
$bat = Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue | Select-Object -First 1 EstimatedChargeRemaining
$enc = (Get-CimInstance Win32_SystemEnclosure -ErrorAction SilentlyContinue).ChassisTypes
$board = Get-CimInstance Win32_ComputerSystem | Select-Object -First 1 Manufacturer, Model
$mon = Get-CimInstance -Namespace root\cimv2 Win32_VideoController | ForEach-Object { @{ Hz = [int]$_.CurrentRefreshRate; W = [int]$_.CurrentHorizontalResolution; H = [int]$_.CurrentVerticalResolution } }
@{ Cores = $cpu.NumberOfCores; Threads = $cpu.NumberOfLogicalProcessors; Mhz = $cpu.MaxClockSpeed; RamMhz = [int]$ram.Maximum;
   Gpu = @($gpu); GpuReg = @($q); Disk = @($disk); SysMedia = [string]$sysDisk; Battery = $bat.EstimatedChargeRemaining;
   Chassis = @($enc); Board = ""$($board.Manufacturer) $($board.Model)""; Mon = @($mon) } | ConvertTo-Json -Depth 4 -Compress
", 60000);

        try
        {
            int start = json.IndexOf('{');
            if (start >= 0)
            {
                var root = JsonDocument.Parse(json[start..]).RootElement;
                int I(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                long L(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
                string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
                IEnumerable<JsonElement> Arr(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();

                s.Cores = I(root, "Cores");
                if (I(root, "Threads") > 0) s.Threads = I(root, "Threads");
                s.CpuMhz = I(root, "Mhz");
                s.RamMhz = I(root, "RamMhz");
                s.Board = Str(root, "Board").Trim();

                var regVram = Arr("GpuReg").ToDictionary(e => Str(e, "Name"), e => L(e, "Vram"));
                foreach (var g in Arr("Gpu"))
                {
                    var name = Str(g, "Name");
                    long vram = L(g, "Vram");
                    // Win32_VideoController 는 4GB 이상을 못 읽음 → 레지스트리 값 우선
                    if (regVram.TryGetValue(name, out var rv) && rv > vram) vram = rv;
                    if (vram < 0) vram = 0;
                    s.Gpus.Add(new GpuInfo { Name = name, VramBytes = vram, Driver = Str(g, "Driver") });
                }
                foreach (var k in Arr("Disk"))
                    s.Disks.Add(new DiskSpec { Name = Str(k, "Name"), Media = Str(k, "Media"), Bus = Str(k, "Bus"), Health = Str(k, "Health"), Size = L(k, "Size") });
                var sysMedia = Str(root, "SysMedia");
                s.SystemOnSsd = !sysMedia.Equals("HDD", StringComparison.OrdinalIgnoreCase);
                if (root.TryGetProperty("Battery", out var bat) && bat.ValueKind == JsonValueKind.Number) s.BatteryPercent = bat.GetInt32();
                // 노트북 판별: 배터리가 있거나 섀시 종류가 휴대용(8,9,10,14,30,31,32)
                var portable = new HashSet<int> { 8, 9, 10, 11, 14, 30, 31, 32 };
                s.IsLaptop = s.BatteryPercent >= 0 || Arr("Chassis").Any(c => c.ValueKind == JsonValueKind.Number && portable.Contains(c.GetInt32()));
                var hz = Arr("Mon").Select(m => I(m, "Hz")).Where(x => x > 0).ToList();
                foreach (var scr in Screen.AllScreens)
                    s.Monitors.Add(new MonitorSpec
                    {
                        Device = scr.DeviceName, Primary = scr.Primary, Width = scr.Bounds.Width, Height = scr.Bounds.Height,
                        Hz = hz.Count > 0 ? hz.Max() : 60, ScalePercent = (int)Math.Round(Theme_Scale() * 100)
                    });
            }
        }
        catch (Exception ex) { Log.Error("사양 분석", ex); }

        if (s.Monitors.Count == 0)
            foreach (var scr in Screen.AllScreens)
                s.Monitors.Add(new MonitorSpec { Device = scr.DeviceName, Primary = scr.Primary, Width = scr.Bounds.Width, Height = scr.Bounds.Height, Hz = 60 });
        if (s.Cores == 0) s.Cores = Math.Max(1, s.Threads / 2);

        P("등급 판정 중...");
        Classify(s);
        Last = s;
        _scannedAt = DateTime.Now;
        SaveCache(s, _scannedAt);
        H.S.SpecTier = s.Tier;
        H.S.LastSpecScan = _scannedAt;
        H.S.SpecSummary = $"{s.TierName} · {s.Cpu} · RAM {SysInfo.Gb(s.RamBytes)} · {s.BestGpu}";
        H.Save();
        Log.Act("사양 검사: " + H.S.SpecSummary);
        P("검사 완료");
        return s;
    }

    static float Theme_Scale()
    {
        try { using var g = Graphics.FromHwnd(IntPtr.Zero); return g.DpiX / 96f; } catch { return 1f; }
    }

    /// <summary>점수로 저사양/중간/고사양 판정</summary>
    static void Classify(PcSpec s)
    {
        int score = 0;
        double ramGb = s.RamBytes / 1024d / 1024 / 1024;
        double vramGb = s.BestVram / 1024d / 1024 / 1024;
        bool dedicated = s.Gpus.Any(g => g.Name.Contains("GeForce") || g.Name.Contains("RTX") || g.Name.Contains("GTX") ||
                                         g.Name.Contains("Radeon RX") || g.Name.Contains("Arc A") || g.Name.Contains("Arc B"));

        if (ramGb >= 31) { score += 3; s.TierReasons.Add($"메모리 {ramGb:0}GB (넉넉함)"); }
        else if (ramGb >= 15) { score += 2; s.TierReasons.Add($"메모리 {ramGb:0}GB (적당함)"); }
        else if (ramGb >= 7.5) { score += 1; s.TierReasons.Add($"메모리 {ramGb:0}GB (조금 부족)"); }
        else s.TierReasons.Add($"메모리 {ramGb:0.#}GB (부족)");

        if (s.Threads >= 12) { score += 3; s.TierReasons.Add($"CPU {s.Cores}코어 {s.Threads}스레드 (빠름)"); }
        else if (s.Threads >= 8) { score += 2; s.TierReasons.Add($"CPU {s.Cores}코어 {s.Threads}스레드 (보통)"); }
        else if (s.Threads >= 4) { score += 1; s.TierReasons.Add($"CPU {s.Cores}코어 {s.Threads}스레드 (느린 편)"); }
        else s.TierReasons.Add($"CPU {s.Threads}스레드 (느림)");

        if (dedicated && vramGb >= 7.5) { score += 3; s.TierReasons.Add($"그래픽 {s.BestGpu} {vramGb:0}GB (게임 원활)"); }
        else if (dedicated && vramGb >= 3.5) { score += 2; s.TierReasons.Add($"그래픽 {s.BestGpu} (게임 가능)"); }
        else if (dedicated) { score += 1; s.TierReasons.Add($"그래픽 {s.BestGpu} (낮은 옵션 게임)"); }
        else s.TierReasons.Add($"내장 그래픽 {s.BestGpu} (게임 약함)");

        if (s.SystemOnSsd) { score += 1; s.TierReasons.Add("Windows 가 SSD 에 설치됨"); }
        else s.TierReasons.Add("Windows 가 HDD 에 설치됨 (느림 - SSD 교체 권장)");

        s.TierScore = score;
        s.Tier = score >= 8 ? "high" : score >= 5 ? "mid" : "low";
        if (ramGb < 7.5 || !s.SystemOnSsd) s.Tier = "low";
    }

    /// <summary>사양에 맞는 추천 설정 목록 (적용 전 미리보기)</summary>
    public List<SpecChange> Recommend(PcSpec spec)
    {
        var st = H.S;
        var list = new List<SpecChange>();
        void Val<T>(string title, T from, T to, Action set, Func<T, string> fmt = null)
        {
            if (EqualityComparer<T>.Default.Equals(from, to)) return;
            fmt ??= v => v?.ToString();
            list.Add(new SpecChange { Title = title, From = fmt(from), To = fmt(to), Apply = set });
        }
        string OnOff(bool b) => b ? "켜기" : "끄기";

        int interval = spec.Tier switch { "low" => 30, "high" => 120, _ => 60 };
        int threshold = spec.Tier switch { "low" => 80, "high" => 90, _ => 85 };
        Val("자동 메모리 정리 주기", st.AutoCleanIntervalMin, interval, () => st.AutoCleanIntervalMin = interval, v => $"{v}분");
        Val("메모리 부족 기준", st.RamThresholdPercent, threshold, () => st.RamThresholdPercent = threshold, v => $"{v}%");
        Val("자동 메모리 정리", st.AutoCleanEnabled, true, () => st.AutoCleanEnabled = true, OnOff);
        Val("주 1회 임시파일 자동 정리", st.AutoJunkWeekly, true, () => st.AutoJunkWeekly = true, OnOff);

        bool lowDisk = spec.SysFreePercent < 20;
        int diskPct = lowDisk ? 15 : 10;
        Val("디스크 부족 알림 기준", st.LowDiskPercent, diskPct, () => st.LowDiskPercent = diskPct, v => $"{v}%");

        // 게임 부스트: 노트북은 배터리 소모를 생각해 전원 전환을 끔
        bool power = !spec.IsLaptop;
        Val("게임 시 전원 고성능 전환" + (spec.IsLaptop ? " (노트북 배터리 보호)" : ""), st.Game.SwitchPowerPlan, power, () => st.Game.SwitchPowerPlan = power, OnOff);
        bool gameDeep = spec.Tier != "high";
        Val("게임 시 메모리 정리", st.Game.CleanMemory, gameDeep, () => st.Game.CleanMemory = gameDeep, OnOff);

        // 위젯 투명도: 저사양은 불투명(그리기 부담↓)
        int opacity = spec.Tier == "low" ? 100 : 94;
        Val("위젯 투명도", st.WidgetOpacity, opacity, () => st.WidgetOpacity = opacity, v => $"{v}%");

        // Windows 설정 (잠근 항목은 표시만 하고 적용 안 함)
        void Tw(string id, bool want)
        {
            var t = H.Tweaks.Get(id);
            if (t == null || !H.Tweaks.CanApply(t)) return;
            bool applied = H.Tweaks.IsApplied(t);
            if (applied == want) return;
            bool locked = H.Tweaks.IsLocked(t);
            list.Add(new SpecChange
            {
                Title = t.Title, From = applied ? "적용됨" : "꺼짐", To = want ? "적용" : "원래대로", Locked = locked,
                Apply = locked ? null : want ? () => H.Tweaks.Apply(t) : () => H.Tweaks.Undo(t)
            });
        }
        if (spec.Tier == "low")
        {
            Tw("perf.transparency", true);
            Tw("perf.bgapps", true);
            Tw("perf.menudelay", true);
        }
        Tw("perf.startupdelay", true);
        Tw("perf.gamemode", true);
        if (spec.Gpus.Count > 0 && spec.Tier != "low") Tw("perf.gamedvr", true);
        return list;
    }

    public int ApplyChanges(IEnumerable<SpecChange> changes)
    {
        int n = 0;
        foreach (var c in changes.Where(c => !c.Locked && c.Apply != null))
        {
            try { c.Apply(); n++; } catch (Exception ex) { Log.Error("사양 맞춤 " + c.Title, ex); }
        }
        H.Save();
        Log.Act($"사양 맞춤 설정 {n}개 적용");
        H.RaiseStatus();
        return n;
    }
}
