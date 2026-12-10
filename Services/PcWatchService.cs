using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

public sealed class DiskPoint { public DateTime Day { get; set; } public string Drive { get; set; } = ""; public double FreeGB { get; set; } public double TotalGB { get; set; } }

/// <summary>디스크 하나의 건강 기록 (하루 한 번)</summary>
public sealed class HealthPoint
{
    public DateTime Day { get; set; }
    public string Name { get; set; } = "";
    public string Media { get; set; } = "";
    public string Health { get; set; } = "";
    public int? Temp { get; set; }
    public int? Wear { get; set; }
    public long? ReadErr { get; set; }
    public long? WriteErr { get; set; }
    public long? Hours { get; set; }
}

/// <summary>PC 한 대의 상태 (내 PC들 한눈에)</summary>
public sealed class PcStatus
{
    public string Machine { get; set; } = "";
    public DateTime Updated { get; set; }
    public string Version { get; set; } = "";
    public double CFreeGB { get; set; }
    public double CTotalGB { get; set; }
    public int? DaysToFull { get; set; }
    public DateTime? LastBackup { get; set; }
    public bool BackupSet { get; set; }
    public int? Updates { get; set; }
    public string DiskHealth { get; set; } = "";
    public int? MaxTempToday { get; set; }
    public List<string> Issues { get; set; } = new();
}

public sealed class WatchData
{
    public List<DiskPoint> Disk { get; set; } = new();
    public List<HealthPoint> Health { get; set; } = new();
    public DateTime HealthAt { get; set; }
    public int? Updates { get; set; }
    public DateTime UpdatesAt { get; set; }
    public Dictionary<string, DateTime> Alerted { get; set; } = new();
    public Dictionary<string, PcStatus> Others { get; set; } = new();
    public DateTime TempDay { get; set; }
    public int? CpuMaxToday { get; set; }
    public int? GpuMaxToday { get; set; }
}

/// <summary>
/// PC 건강 지킴이:
/// ① 온도 (그래픽카드: 엔비디아는 드라이버, AMD·인텔 등은 작업 관리자와 같은 Windows 방법, CPU 부근: Windows 온도 센서(메인보드), 디스크: 디스크가 알려 주는 온도) · 너무 뜨거우면 알림 · 게임 중 최고 온도
/// ② 드라이브 남은 공간을 날마다 기록 → "이 속도면 약 N일 뒤 가득 참" 예측
/// ③ 디스크 건강(상태·마모·오류·온도)을 날마다 기록 → 나빠지기 시작하면 알림 + 백업 권유
/// ④ 내 PC들: 같은 네이버 캘린더·클라우드 폴더로 맞추는 PC 끼리 상태를 주고받음
/// </summary>
public sealed class PcWatchService
{
    readonly AppHost H;
    readonly string _path = Path.Combine(AppInfo.DataDir, "pcwatch.json");
    public WatchData D { get; private set; } = new();
    System.Threading.Timer _timer;
    bool _busy;
    public event Action Changed;

    public int? CpuTemp { get; private set; }
    public int? GpuTemp { get; private set; }
    public string GpuName { get; private set; } = "";
    /// <summary>그래픽카드 사용률(%)·메모리(MB) (모든 그래픽카드)</summary>
    public int? GpuLoad { get; private set; }
    public int? GpuMemUsed { get; private set; }
    public int? GpuMemTotal { get; private set; }
    /// <summary>위젯·홈에서 온도·그래픽카드를 보여 주는 중이면 더 자주 읽음 (15초)</summary>
    public bool ShownSomewhere { get; set; }
    /// <summary>게임 중에도 계속 움직이는(다른 모니터의) 위젯이 온도·그래픽카드를 보여 주는지</summary>
    public Func<bool> LiveTempShown { get; set; }
    public DateTime TempAt { get; private set; }
    int? _gameMaxCpu, _gameMaxGpu;
    int _hotCount;
    DateTime _lastTemp, _lastMinute, _lastStatus;
    readonly DateTime _started = DateTime.Now;

    public PcWatchService(AppHost h)
    {
        H = h;
        try { if (File.Exists(_path)) D = JsonSerializer.Deserialize<WatchData>(File.ReadAllText(_path)) ?? new(); } catch { }
        D.Disk ??= new(); D.Health ??= new(); D.Alerted ??= new(); D.Others ??= new();
    }

    void Save()
    {
        try { var tmp = _path + ".tmp"; File.WriteAllText(tmp, JsonSerializer.Serialize(D)); File.Move(tmp, _path, true); }
        catch (Exception ex) { Log.Warn("지킴이 저장: " + ex.Message); }
    }

    public void Start()
    {
        _timer?.Dispose();
        // 30초마다 깨어나서 할 일만 (온도: 1분, 게임 중 30초, 화면을 보는 중 10초 / 하루 한 번 기록 / 30분마다 내 PC 상태)
        _timer = new System.Threading.Timer(_ => H.Ui?.Post(async __ => { try { await Tick(); } catch (Exception ex) { Log.Warn("지킴이: " + ex.Message); } }, null),
            null, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(10));
    }
    public void Stop() { _timer?.Dispose(); _timer = null; }

    /// <summary>지킴이 화면을 보고 있으면 온도를 더 자주</summary>
    public bool Watching { get; set; }

    async Task Tick()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var now = DateTime.Now;
            // 온도: 게임 중에는 기본으로 안 읽음 (그래픽카드 도구가 순간 끊김을 만들 수 있음), 작업 모드는 1분
            bool game = H.Game.Boosted, quiet = H.QuietNow;
            bool live = LiveTempShown?.Invoke() ?? false;
            int every = game ? (live ? 30 : 120) : quiet ? 60 : Watching ? 10 : ShownSomewhere ? 15 : 60;
            bool tempOk = H.S.WatchTemp && (!game || H.S.Game.TempInGame || live);
            if (tempOk && (now - _lastTemp).TotalSeconds >= every - 1) { _lastTemp = now; await ReadTemps(); }
            if (quiet) return; // 게임·작업 중에는 기록·검사·주고받기를 쉼
            if ((now - _lastMinute).TotalMinutes >= 5)
            {
                _lastMinute = now;
                RecordDisks();
                if (D.HealthAt.Date != now.Date) await CheckHealthAsync(false);
                if (D.UpdatesAt.Date != now.Date && now.Hour >= 10) await CountUpdates();
            }
            if ((now - _lastStatus).TotalMinutes >= 30 && (now - _started).TotalSeconds > 60)
            {
                _lastStatus = now;
                await ShareStatusAsync();
            }
        }
        finally { _busy = false; }
    }

    // ================================================================== ① 온도

    static string NvSmi()
    {
        foreach (var p in new[] { Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
                                  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe") })
            if (File.Exists(p)) return p;
        return null;
    }
    static bool? _hasZones;
    /// <summary>그래픽카드를 읽을 수 있는지(회사 상관없이) · CPU 부근 온도 센서가 있는지(모르면 null)</summary>
    static bool? _hasGpu;
    public static bool HasGpu => _hasGpu ??= LowImpact.HasNvml || LowImpact.Gpu() != null || NvSmi() != null;
    public static bool? HasCpuSensor => _hasZones;

    public async Task ReadTemps()
    {
        try
        {
            var nvml = LowImpact.Gpu(); // 드라이버에 바로 물음 (가벼움, 게임 중에도 끊김 없음)
            var nv = nvml == null && (!H.Game.Boosted || H.S.Game.TempInGame) ? NvSmi() : null; // 못 하면 nvidia-smi (게임 중에는 직접 켠 경우만)
            if (nvml is var (gt, gl, gmu, gmt))
            {
                GpuTemp = gt; GpuLoad = gl; GpuMemUsed = gmu; GpuMemTotal = gmt;
                if (LowImpact.GpuName.Length > 0) GpuName = LowImpact.GpuName;
            }
            else if (nv != null)
            {
                var o = await Shell.Capture(nv, "--query-gpu=temperature.gpu,utilization.gpu,memory.used,memory.total,name --format=csv,noheader,nounits", 5000);
                var line = o.Split('\n').FirstOrDefault(l => l.Contains(','));
                if (line != null)
                {
                    var c = line.Split(',', 5).Select(x => x.Trim()).ToArray();
                    int? N(int i) => c.Length > i && int.TryParse(c[i], out var v) ? v : null;
                    GpuTemp = N(0); GpuLoad = N(1); GpuMemUsed = N(2); GpuMemTotal = N(3);
                    if (c.Length > 4) GpuName = c[4];
                }
            }
            if (_hasZones != false)
            {
                // Windows 온도 센서 (메인보드가 알려 주는 'CPU 부근' 온도). 성능 카운터로 바로 읽음 (PowerShell 을 띄우지 않아 가벼움)
                var t = LowImpact.ThermalZoneMax();
                if (t is int tc) { CpuTemp = tc; _hasZones = true; }
                else if (_hasZones == null) _hasZones = false; // 센서가 없는 PC: 다시 묻지 않음
            }
            TempAt = DateTime.Now;
            var today = DateTime.Today;
            if (D.TempDay != today) { D.TempDay = today; D.CpuMaxToday = null; D.GpuMaxToday = null; }
            if (CpuTemp is int c2) D.CpuMaxToday = Math.Max(D.CpuMaxToday ?? 0, c2);
            if (GpuTemp is int g2) D.GpuMaxToday = Math.Max(D.GpuMaxToday ?? 0, g2);
            if (H.Game.Boosted) { if (CpuTemp is int c3) _gameMaxCpu = Math.Max(_gameMaxCpu ?? 0, c3); if (GpuTemp is int g3) _gameMaxGpu = Math.Max(_gameMaxGpu ?? 0, g3); }
            // 너무 뜨거우면 (두 번 연달아) 알림, 30분에 한 번
            bool hot = GpuTemp >= H.S.WatchGpuHot || CpuTemp >= H.S.WatchCpuHot;
            _hotCount = hot ? _hotCount + 1 : 0;
            if (_hotCount >= 2 && Once("hot", TimeSpan.FromMinutes(30)))
                H.Notify("PC 가 뜨겁습니다", $"{(GpuTemp >= H.S.WatchGpuHot ? $"그래픽카드 {GpuTemp}°C " : "")}{(CpuTemp >= H.S.WatchCpuHot ? $"CPU 부근 {CpuTemp}°C" : "")}\n먼지·통풍구를 확인하고, 게임 중이면 그래픽 설정을 조금 낮춰 보세요.", true, "pcwatch");
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Warn("온도 읽기: " + ex.Message); }
    }

    public bool HasTemp => CpuTemp != null || GpuTemp != null || D.Health.Any(h => h.Temp > 0);
    public void GameStarted() { _gameMaxCpu = null; _gameMaxGpu = null; }
    /// <summary>게임 끝 알림에 붙일 최고 온도</summary>
    public string GameMaxText()
    {
        var l = new List<string>();
        if (_gameMaxGpu is int g) l.Add($"그래픽카드 {g}°C");
        if (_gameMaxCpu is int c) l.Add($"CPU 부근 {c}°C");
        return l.Count == 0 ? "" : "게임 중 최고 온도: " + string.Join(" · ", l);
    }

    bool Once(string key, TimeSpan gap)
    {
        if (D.Alerted.TryGetValue(key, out var t) && DateTime.Now - t < gap) return false;
        D.Alerted[key] = DateTime.Now; Save();
        return true;
    }

    // ================================================================== ② 남은 공간 예측

    public void RecordDisks()
    {
        var today = DateTime.Today;
        bool changed = false;
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            var name = d.Name.TrimEnd('\\');
            double free = d.AvailableFreeSpace / 1e9, total = d.TotalSize / 1e9;
            var p = D.Disk.FirstOrDefault(x => x.Day == today && x.Drive == name);
            if (p == null) { D.Disk.Add(new DiskPoint { Day = today, Drive = name, FreeGB = free, TotalGB = total }); changed = true; }
            else if (Math.Abs(p.FreeGB - free) > 0.5) { p.FreeGB = Math.Min(p.FreeGB, free); changed = true; } // 하루 중 가장 적었던 값
        }
        D.Disk.RemoveAll(x => x.Day < today.AddDays(-120));
        if (!changed) return;
        Save();
        var f = Forecast(Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'));
        if (f.daysLeft is int n && n <= H.S.WatchFullDays && Once("full", TimeSpan.FromDays(7)))
            H.Notify("C 드라이브가 곧 가득 찹니다", $"지난 {f.span}일 동안 하루 평균 {-f.perDay:0.0}GB 씩 줄었습니다. 이 속도면 약 {n}일 뒤({DateTime.Today.AddDays(n):M월 d일}) 가득 찹니다.\n'용량 관리'에서 정리하거나 'C 드라이브 옮기기'를 써 보세요.", true, "disk");
        Changed?.Invoke();
    }

    /// <summary>최근 30일 기록으로 남은 공간 추세 (하루 GB 변화, 가득 찰 때까지 남은 날 = 남은 공간이 5% 가 될 때)</summary>
    public (double? perDay, int? daysLeft, int span, double free, double total) Forecast(string drive)
    {
        var pts = D.Disk.Where(x => x.Drive.Equals(drive, StringComparison.OrdinalIgnoreCase) && x.Day >= DateTime.Today.AddDays(-30)).OrderBy(x => x.Day).ToList();
        if (pts.Count == 0) return (null, null, 0, 0, 0);
        var last = pts[^1];
        int span = (int)(last.Day - pts[0].Day).TotalDays;
        if (pts.Count < 5 || span < 5) return (null, null, span, last.FreeGB, last.TotalGB);
        // 최소제곱 직선
        double mx = pts.Average(p => (p.Day - pts[0].Day).TotalDays), my = pts.Average(p => p.FreeGB);
        double sxy = pts.Sum(p => ((p.Day - pts[0].Day).TotalDays - mx) * (p.FreeGB - my)), sxx = pts.Sum(p => Math.Pow((p.Day - pts[0].Day).TotalDays - mx, 2));
        double slope = sxx == 0 ? 0 : sxy / sxx;
        int? days = null;
        double floor = last.TotalGB * 0.05;
        if (slope < -0.05) days = (int)Math.Max(0, Math.Floor((last.FreeGB - floor) / -slope));
        return (slope, days, span, last.FreeGB, last.TotalGB);
    }

    // ================================================================== ③ 디스크 건강

    public async Task<string> CheckHealthAsync(bool manual)
    {
        const string ps = "$o = Get-PhysicalDisk | ForEach-Object { $r = $null; try { $r = $_ | Get-StorageReliabilityCounter -ErrorAction Stop } catch {}; " +
            "[pscustomobject]@{ Name=$_.FriendlyName; Media=[string]$_.MediaType; Health=[string]$_.HealthStatus; Temp=$r.Temperature; Wear=$r.Wear; ReadErr=$r.ReadErrorsTotal; WriteErr=$r.WriteErrorsTotal; Hours=$r.PowerOnHours } }; " +
            "ConvertTo-Json -InputObject @($o) -Compress";
        var o = await Shell.PowerShell(ps, 60000);
        var start = o.IndexOf('[');
        if (start < 0) return "디스크 정보를 읽지 못했습니다.";
        List<HealthPoint> now;
        try { now = JsonSerializer.Deserialize<List<HealthPoint>>(o[start..].Trim(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString }) ?? new(); }
        catch (Exception ex) { return "디스크 정보를 읽지 못했습니다: " + ex.Message; }
        var today = DateTime.Today;
        D.Health.RemoveAll(x => x.Day == today);
        foreach (var h in now) { h.Day = today; if (h.Temp == 0) h.Temp = null; D.Health.Add(h); }
        D.Health.RemoveAll(x => x.Day < today.AddDays(-400));
        D.HealthAt = DateTime.Now;
        Save();
        var problems = Problems();
        if (problems.Count > 0 && (manual || Once("health", TimeSpan.FromDays(3))))
        {
            if (!manual) H.Notify("디스크 건강 경고 · 백업하세요", string.Join("\n", problems.Take(3)) + "\n중요한 파일을 지금 백업해 두세요.", true, "backup");
        }
        Changed?.Invoke();
        return problems.Count == 0 ? $"디스크 {now.Count}개 모두 정상입니다." : string.Join("\n", problems);
    }

    /// <summary>나빠진 점: 상태 경고, 마모 80% 이상 또는 30일 사이 5% 넘게 늘어남, 읽기·쓰기 오류가 늘어남</summary>
    public List<string> Problems()
    {
        var r = new List<string>();
        var latest = D.Health.GroupBy(h => h.Name).Select(g => g.OrderBy(x => x.Day).ToList());
        foreach (var hist in latest)
        {
            var cur = hist[^1];
            var old = hist.FirstOrDefault(x => x.Day >= cur.Day.AddDays(-30)) ?? cur;
            if (cur.Health.Length > 0 && !cur.Health.Equals("Healthy", StringComparison.OrdinalIgnoreCase))
                r.Add($"⚠ {cur.Name}: 상태가 '{(cur.Health == "Warning" ? "경고" : cur.Health == "Unhealthy" ? "고장 위험" : cur.Health)}' 입니다");
            if (cur.Wear >= 80) r.Add($"⚠ {cur.Name}: 수명을 {cur.Wear}% 썼습니다 (SSD 마모)");
            else if (cur.Wear - old.Wear >= 5) r.Add($"⚠ {cur.Name}: 한 달 사이 마모가 {cur.Wear - old.Wear}% 늘었습니다");
            if ((cur.ReadErr ?? 0) > (old.ReadErr ?? 0)) r.Add($"⚠ {cur.Name}: 읽기 오류가 늘었습니다 ({old.ReadErr ?? 0} → {cur.ReadErr})");
            if ((cur.WriteErr ?? 0) > (old.WriteErr ?? 0)) r.Add($"⚠ {cur.Name}: 쓰기 오류가 늘었습니다 ({old.WriteErr ?? 0} → {cur.WriteErr})");
            if (cur.Temp >= 70) r.Add($"⚠ {cur.Name}: 디스크 온도가 {cur.Temp}°C 로 높습니다");
        }
        return r;
    }

    public List<HealthPoint> LatestHealth() => D.Health.GroupBy(h => h.Name).Select(g => g.OrderBy(x => x.Day).Last()).ToList();

    // ================================================================== ④ 내 PC들

    async Task CountUpdates()
    {
        D.UpdatesAt = DateTime.Now; Save();
        try
        {
            if (!await WingetTool.AvailableAsync()) return;
            var l = await WingetTool.ListAsync();
            D.Updates = l.Count; Save();
        }
        catch { }
    }

    public PcStatus MyStatus()
    {
        var c = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        var f = Forecast(c);
        DriveInfo di = null; try { di = new DriveInfo(c); } catch { }
        var st = new PcStatus
        {
            Machine = Environment.MachineName, Updated = DateTime.UtcNow, Version = AppInfo.Version,
            CFreeGB = di?.IsReady == true ? Math.Round(di.AvailableFreeSpace / 1e9, 1) : f.free, CTotalGB = di?.IsReady == true ? Math.Round(di.TotalSize / 1e9, 1) : f.total,
            DaysToFull = f.daysLeft, BackupSet = H.S.Backup.Sources.Count > 0 && H.S.Backup.Target.Length > 0,
            LastBackup = H.S.Backup.LastBackup == default ? null : H.S.Backup.LastBackup, Updates = D.Updates,
            MaxTempToday = new[] { D.CpuMaxToday, D.GpuMaxToday }.Max(),
        };
        var probs = Problems();
        st.DiskHealth = D.Health.Count == 0 ? "" : probs.Count == 0 ? "정상" : "경고";
        st.Issues = IssuesOf(st).Concat(probs.Select(p => p.TrimStart('⚠', ' '))).ToList();
        return st;
    }

    /// <summary>상태에서 문제만 뽑기 (백업 2주 넘음, 공간 10% 아래, 곧 가득 참, 업데이트 많음)</summary>
    public static List<string> IssuesOf(PcStatus s)
    {
        var r = new List<string>();
        if (s.BackupSet && (s.LastBackup == null || (DateTime.Now - s.LastBackup.Value).TotalDays > 14))
            r.Add(s.LastBackup == null ? "백업을 한 번도 안 했습니다" : $"백업이 {(int)(DateTime.Now - s.LastBackup.Value).TotalDays}일째 안 됐습니다");
        if (s.CTotalGB > 0 && s.CFreeGB / s.CTotalGB < 0.1) r.Add($"C 드라이브 남은 공간 {s.CFreeGB:0}GB ({s.CFreeGB * 100 / s.CTotalGB:0}%)");
        if (s.DaysToFull is int d && d <= 30) r.Add($"C 드라이브가 약 {d}일 뒤 가득 참");
        if (s.Updates >= 10) r.Add($"업데이트할 프로그램 {s.Updates}개");
        return r;
    }

    public List<PcStatus> AllPcs()
    {
        var me = MyStatus();
        return new[] { me }.Concat(D.Others.Values.Where(o => o.Machine != me.Machine).OrderByDescending(o => o.Updated)).ToList();
    }

    string Folder => H.PlanSync.Enabled ? H.S.PlanSyncFolder : null;

    /// <summary>내 상태 올리고 다른 PC 상태 받기 (네이버 캘린더 · 클라우드 폴더 중 켜진 쪽으로)</summary>
    public async Task<string> ShareStatusAsync()
    {
        var me = MyStatus();
        var json = JsonSerializer.Serialize(me);
        var got = new List<PcStatus>();
        var how = new List<string>();
        if (Folder != null)
        {
            try
            {
                File.WriteAllText(Path.Combine(Folder, $"PcCare_PC상태_{Safe(me.Machine)}.json"), json, new UTF8Encoding(false));
                foreach (var f in Directory.GetFiles(Folder, "PcCare_PC상태_*.json"))
                    try { var s = JsonSerializer.Deserialize<PcStatus>(File.ReadAllText(f)); if (s != null) got.Add(s); } catch { }
                how.Add("클라우드 폴더");
            }
            catch (Exception ex) { Log.Warn("PC 상태(폴더): " + ex.Message); }
        }
        if (H.CalDav.Enabled)
        {
            try
            {
                await H.CalDav.PutStatusAsync(me.Machine, json);
                foreach (var j in await H.CalDav.GetStatusesAsync())
                    try { var s = JsonSerializer.Deserialize<PcStatus>(j); if (s != null) got.Add(s); } catch { }
                how.Add("네이버 캘린더");
            }
            catch (Exception ex) { Log.Warn("PC 상태(캘린더): " + ex.Message); }
        }
        foreach (var s in got.Where(s => s.Machine != me.Machine))
            if (!D.Others.TryGetValue(s.Machine, out var old) || old.Updated < s.Updated) D.Others[s.Machine] = s;
        Save();
        // 다른 PC 문제 알림 (PC·문제마다 하루 한 번)
        foreach (var o in D.Others.Values.Where(o => (DateTime.UtcNow - o.Updated).TotalDays < 7))
            foreach (var issue in o.Issues.Take(2))
                if (Once($"pc:{o.Machine}:{issue.Split(' ')[0]}", TimeSpan.FromDays(1)))
                    H.Notify($"'{o.Machine}' PC 확인 필요", issue, true, "mypcs");
        Changed?.Invoke();
        return how.Count == 0 ? "다른 PC 와 연결돼 있지 않습니다. 일정·메모 화면의 '여러 PC 일정 맞추기'(방법 1 또는 2)를 켜면 PC 끼리 상태도 주고받습니다."
            : $"{string.Join("·", how)}로 상태를 주고받았습니다. (다른 PC {D.Others.Count}대)";
    }

    static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
}
