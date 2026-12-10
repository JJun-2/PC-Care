using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>프로그램 하나가 게임 중에 쓴 양</summary>
public sealed class ProcUse
{
    public string Name { get; set; } = "";
    public double AvgCpu { get; set; }     // 전체 CPU 대비 %
    public double MaxCpu { get; set; }
    public double DiskMBps { get; set; }   // 평균 읽기+쓰기
    public long MemMB { get; set; }
    public string Hint { get; set; } = "";
}

public sealed class GameReport
{
    public string Game { get; set; } = "";
    public DateTime Start { get; set; }
    public int Minutes { get; set; }
    public double GameCpu { get; set; }
    public double SelfCpu { get; set; }    // PC Care 자신
    public long SelfMemMB { get; set; }
    public List<ProcUse> Others { get; set; } = new();
}

/// <summary>
/// 게임 중 다른 프로그램 살펴보기: 30초마다 프로그램별 CPU·디스크 사용량을 재서(프로그램을 띄우지 않고 Windows 에 바로 물음)
/// 게임이 끝나면 게임을 방해한 프로그램과 PC Care 자신이 쓴 양을 알려 줌. 게임 전 점검(지금 방해하는 것)도 여기서
/// </summary>
public sealed class GameWatch
{
    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
    [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IoCounters c);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    readonly AppHost H;
    readonly string _path = Path.Combine(AppInfo.DataDir, "gamereport.json");
    System.Threading.Timer _timer;
    int _gamePid, _busy;
    string _game = "";
    DateTime _start, _last;
    Dictionary<int, (string name, double cpuMs, ulong io)> _prev = new();
    readonly Dictionary<string, (double cpuMs, ulong io, double max, long mem)> _acc = new(StringComparer.OrdinalIgnoreCase);
    double _wallMs;
    public GameReport Last { get; private set; }

    public GameWatch(AppHost h)
    {
        H = h;
        try { if (File.Exists(_path)) Last = JsonSerializer.Deserialize<GameReport>(File.ReadAllText(_path)); } catch { }
    }

    /// <summary>흔히 게임을 방해하는 프로그램과 할 일</summary>
    public static readonly Dictionary<string, string> Hints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MsMpEng"] = "Windows 보안(백신) 검사 — 게임 전에 검사가 끝났는지 보세요. 계속이면 '빠른 검사' 시간을 게임 안 하는 시간으로",
        ["MpDefenderCoreService"] = "Windows 보안(백신)",
        ["TiWorker"] = "Windows 업데이트 설치 중 — 게임 전에 업데이트를 끝내 두세요",
        ["MoUsoCoreWorker"] = "Windows 업데이트 확인·내려받기 — 게임 전에 업데이트를 끝내 두세요",
        ["TrustedInstaller"] = "Windows 업데이트 설치",
        ["SearchIndexer"] = "Windows 검색 색인 — 파일이 많이 바뀌면 한동안 바쁨",
        ["CompatTelRunner"] = "Windows 호환성 진단 (가끔 오래 돎)",
        ["OneDrive"] = "OneDrive 동기화 — 게임 중에는 작업 표시줄 OneDrive 아이콘 > 동기화 일시 중지",
        ["GoogleDriveFS"] = "구글 드라이브 동기화", ["Dropbox"] = "드롭박스 동기화", ["NaverCloud"] = "네이버 클라우드 동기화",
        ["chrome"] = "크롬 — 동영상·탭이 많으면 CPU 를 씀. 게임 중에는 닫거나 탭을 줄이세요",
        ["msedge"] = "엣지 — 동영상·탭이 많으면 CPU 를 씀", ["whale"] = "웨일 — 동영상·탭이 많으면 CPU 를 씀", ["firefox"] = "파이어폭스",
        ["Discord"] = "디스코드 — 오버레이·화면 공유·하드웨어 가속이 프레임을 먹을 수 있음 (설정 > 게임 오버레이 끄기)",
        ["steam"] = "스팀 — 다른 게임 업데이트를 내려받는 중일 수 있음 (다운로드 > 게임 중 다운로드 허용 끄기)",
        ["steamwebhelper"] = "스팀 화면(웹) — 스팀 창을 닫거나 '작은 모드'로",
        ["EpicGamesLauncher"] = "에픽 런처 — 다른 게임 내려받는 중일 수 있음", ["Battle.net"] = "배틀넷 — 업데이트 내려받는 중일 수 있음",
        ["NVIDIA Share"] = "엔비디아 오버레이·녹화 (Alt+Z) — 안 쓰면 끄세요", ["nvcontainer"] = "엔비디아 서비스 (녹화·오버레이)",
        ["GameBar"] = "Xbox Game Bar — 안 쓰면 설정 > 게임 > Xbox Game Bar 끄기", ["GameBarFTServer"] = "Xbox Game Bar",
        ["RTSS"] = "RivaTuner 오버레이", ["MSIAfterburner"] = "MSI 애프터버너",
        ["WmiPrvSE"] = "다른 프로그램이 시스템 정보를 자주 물어봄 (모니터링·RGB 프로그램 등)",
        ["audiodg"] = "소리 효과 처리 — 높으면 사운드 효과·가상 서라운드 끄기",
        ["dwm"] = "화면 합성 — 창 모드 게임이면 '전체 화면'이 더 빠름",
        ["KakaoTalk"] = "카카오톡", ["obs64"] = "OBS (방송·녹화)",
    };
    static readonly HashSet<string> Ignore = new(StringComparer.OrdinalIgnoreCase) { "Idle", "System Idle Process", "Memory Compression", "Registry", "Secure System" };

    // ---------------------------------------------------------------- 게임 중

    public void Begin(int gamePid, string game)
    {
        if (!H.S.Game.WatchOthers) return;
        _gamePid = gamePid; _game = game; _start = _last = DateTime.Now;
        _acc.Clear(); _wallMs = 0; _prev = Snapshot();
        _timer?.Dispose();
        _timer = new System.Threading.Timer(_ => Sample(), null, 60_000, 60_000); // 1분에 한 번 (예전 30초)
    }

    static Dictionary<int, (string name, double cpuMs, ulong io)> Snapshot() => Snapshot(null);

    /// <summary>프로그램별 CPU 시간·디스크 (mem 을 주면 메모리도 같이 — 프로그램을 두 번 열지 않게)</summary>
    static Dictionary<int, (string name, double cpuMs, ulong io)> Snapshot(Dictionary<int, long> mem)
    {
        var r = new Dictionary<int, (string, double, ulong)>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try
                {
                    if (p.Id <= 4) continue;
                    double cpu = p.TotalProcessorTime.TotalMilliseconds;
                    ulong io = 0;
                    var h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                    if (h != IntPtr.Zero) { if (GetProcessIoCounters(h, out var c)) io = c.ReadBytes + c.WriteBytes; CloseHandle(h); }
                    r[p.Id] = (p.ProcessName, cpu, io);
                    if (mem != null) try { mem[p.Id] = p.WorkingSet64 / 1048576; } catch { }
                }
                catch { }
            }
        return r;
    }

    void Sample()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var now = DateTime.Now;
            var mems = new Dictionary<int, long>();
            var cur = Snapshot(mems);
            double wall = (now - _last).TotalMilliseconds; _last = now; _wallMs += wall;
            int cores = Environment.ProcessorCount;
            foreach (var (pid, c) in cur)
            {
                if (!_prev.TryGetValue(pid, out var p) || p.name != c.name) continue;
                double dc = Math.Max(0, c.cpuMs - p.cpuMs);
                ulong di = c.io >= p.io ? c.io - p.io : 0;
                var key = pid == _gamePid ? "\u0001game" : c.name;
                _acc.TryGetValue(key, out var a);
                long mem = mems.TryGetValue(pid, out var mm) ? mm : 0;
                // 같은 이름 여러 개(크롬 등)는 합침: 이번 차례 합계로 최대값을 보려고 따로 더함
                _acc[key] = (a.cpuMs + dc, a.io + di, a.max, Math.Max(a.mem, mem));
            }
            // 이번 차례 프로그램별 % (최대값)
            foreach (var g in cur.Where(x => _prev.TryGetValue(x.Key, out var p) && p.name == x.Value.name)
                                 .GroupBy(x => x.Key == _gamePid ? "\u0001game" : x.Value.name))
            {
                double sum = g.Sum(x => Math.Max(0, x.Value.cpuMs - _prev[x.Key].cpuMs)) * 100 / (wall * cores);
                var a = _acc[g.Key];
                if (sum > a.max) _acc[g.Key] = (a.cpuMs, a.io, sum, a.mem);
            }
            _prev = cur;
            H.Game.ReapplyBackground(); // 게임 중에 새로 켜진 백그라운드 프로그램도 우선순위 낮춤
        }
        catch (Exception ex) { Log.Warn("게임 중 살펴보기: " + ex.Message); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>게임이 끝나면 보고서 (게임이 1분 넘었을 때만)</summary>
    public GameReport End()
    {
        _timer?.Dispose(); _timer = null;
        if (_wallMs < 30_000 || _acc.Count == 0) return null;
        Sample();
        int cores = Environment.ProcessorCount;
        double Pct(double ms) => ms * 100 / (_wallMs * cores);
        var self = Process.GetCurrentProcess().ProcessName;
        var rep = new GameReport { Game = _game, Start = _start, Minutes = (int)(DateTime.Now - _start).TotalMinutes };
        foreach (var (k, a) in _acc)
        {
            if (k == "\u0001game") { rep.GameCpu = Math.Round(Pct(a.cpuMs), 1); continue; }
            if (k.Equals(self, StringComparison.OrdinalIgnoreCase)) { rep.SelfCpu = Math.Round(Pct(a.cpuMs), 2); rep.SelfMemMB = a.mem; continue; }
            if (Ignore.Contains(k)) continue;
            double avg = Pct(a.cpuMs), mbps = a.io / 1048576.0 / (_wallMs / 1000);
            if (avg < 1.5 && a.max < 10 && mbps < 3) continue; // 조용했던 것은 뺌
            rep.Others.Add(new ProcUse { Name = k, AvgCpu = Math.Round(avg, 1), MaxCpu = Math.Round(a.max, 1), DiskMBps = Math.Round(mbps, 1), MemMB = a.mem, Hint = Hints.TryGetValue(k, out var h) ? h : "" });
        }
        rep.Others = rep.Others.OrderByDescending(o => o.AvgCpu + o.DiskMBps / 5).Take(8).ToList();
        Last = rep;
        try { File.WriteAllText(_path, JsonSerializer.Serialize(rep)); } catch { }
        return rep;
    }

    public static string Short(GameReport r)
    {
        if (r == null) return "";
        var top = r.Others.Where(o => o.AvgCpu >= 2 || o.DiskMBps >= 5).Take(3).ToList();
        var s = top.Count == 0 ? "게임을 방해한 프로그램 없음" : "게임 중 많이 쓴 다른 프로그램: " + string.Join(", ", top.Select(o => $"{o.Name} {o.AvgCpu:0.#}%" + (o.DiskMBps >= 5 ? $"·디스크 {o.DiskMBps:0}MB/s" : "")));
        return s + $" · PC Care {r.SelfCpu:0.##}%";
    }

    // ---------------------------------------------------------------- 게임 전 점검

    /// <summary>2초 동안 재서 지금 CPU·디스크를 쓰는 프로그램</summary>
    public static async Task<List<ProcUse>> NowAsync()
    {
        return await Task.Run(() =>
        {
            var a = Snapshot(); var t0 = DateTime.Now;
            Thread.Sleep(2000);
            var b = Snapshot(); double wall = (DateTime.Now - t0).TotalMilliseconds; int cores = Environment.ProcessorCount;
            var r = new Dictionary<string, ProcUse>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pid, c) in b)
            {
                if (!a.TryGetValue(pid, out var p) || p.name != c.name || Ignore.Contains(c.name)) continue;
                double pct = Math.Max(0, c.cpuMs - p.cpuMs) * 100 / (wall * cores);
                double mb = (c.io >= p.io ? c.io - p.io : 0) / 1048576.0 / (wall / 1000);
                if (!r.TryGetValue(c.name, out var u)) r[c.name] = u = new ProcUse { Name = c.name, Hint = Hints.TryGetValue(c.name, out var h) ? h : "" };
                u.AvgCpu += pct; u.DiskMBps += mb;
                try { using var pr = Process.GetProcessById(pid); u.MemMB += pr.WorkingSet64 / 1048576; } catch { }
            }
            return r.Values.OrderByDescending(x => x.AvgCpu + x.DiskMBps / 5).ToList();
        });
    }

    // ---------------------------------------------------------------- 게임 전 점검 (찾은 것 → 고치기)

    static readonly HashSet<string> SystemCore = new(StringComparer.OrdinalIgnoreCase)
    { "System", "dwm", "csrss", "smss", "wininit", "services", "lsass", "svchost", "explorer", "audiodg", "MsMpEng", "MpDefenderCoreService", "TrustedInstaller", "TiWorker", "MoUsoCoreWorker", "SearchIndexer", "WmiPrvSE", "Registry", "fontdrvhost", "ctfmon" };
    static readonly (string proc, string what)[] Overlays =
    {
        ("Discord", "디스코드 (게임 오버레이)"), ("GameBar", "Xbox Game Bar"), ("NVIDIA Share", "엔비디아 오버레이 (Alt+Z)"),
        ("RTSS", "RivaTuner 오버레이"), ("MSIAfterburner", "MSI 애프터버너"), ("Overwolf", "Overwolf"), ("Medal", "Medal (자동 녹화)"), ("obs64", "OBS (방송·녹화)")
    };

    public static async Task<(List<HealthFinding> found, List<string> ok)> CheckAsync(AppHost h, Action<string> log)
    {
        var f = new List<HealthFinding>(); var ok = new List<string>();
        log?.Invoke("· 지금 CPU·디스크를 쓰는 프로그램 재기 (2초)");
        var now = await NowAsync();
        var self = Process.GetCurrentProcess().ProcessName;
        var me = now.FirstOrDefault(x => x.Name.Equals(self, StringComparison.OrdinalIgnoreCase));
        ok.Add($"PC Care 자신: CPU {(me?.AvgCpu ?? 0):0.0}% · 메모리 {(me?.MemMB ?? 0)}MB");
        var g = h.S.Game;
        foreach (var u in now.Where(x => !x.Name.Equals(self, StringComparison.OrdinalIgnoreCase) && (x.AvgCpu >= 5 || x.DiskMBps >= 8)).Take(8))
        {
            var name = u.Name;
            bool sys = SystemCore.Contains(name);
            bool already = g.BackgroundApps.Contains(name, StringComparer.OrdinalIgnoreCase);
            var title = $"'{name}' 이(가) 지금 CPU {u.AvgCpu:0}%" + (u.DiskMBps >= 1 ? $" · 디스크 {u.DiskMBps:0}MB/s" : "") + " 사용 중";
            var detail = (u.Hint.Length > 0 ? u.Hint + "\n" : "") + (sys ? "Windows 기본 기능이라 끄지 않습니다. 끝날 때까지 기다렸다가 게임하세요." :
                already ? "이미 '게임 중 우선순위 낮출 프로그램'에 있어서 게임이 시작되면 자동으로 낮춥니다. 지금 안 쓰면 닫는 게 가장 좋습니다." :
                "게임 중에 계속 이러면 프레임이 떨어질 수 있습니다. 고치면 게임할 때마다 이 프로그램 우선순위를 낮춥니다 (끝나면 원래대로). 안 쓰면 닫으세요.");
            f.Add(new HealthFinding
            {
                Id = "gchk.proc." + name, Title = title, Detail = detail, Sev = u.AvgCpu >= 20 || u.DiskMBps >= 30 ? Severity.Warning : Severity.Info,
                Recommended = false, FixText = "게임할 때 우선순위 낮추기",
                Fix = sys || already ? null : (_, _) => { g.BackgroundApps.Add(name); h.Save(); return Task.FromResult($"'{name}' 은(는) 게임 중 우선순위를 낮춥니다"); }
            });
        }
        if (f.Count == 0) ok.Add("지금 CPU·디스크를 많이 쓰는 다른 프로그램 없음");

        // 지난 게임 보고서에서 자주 방해한 것
        var last = h.Game.Others.Last;
        if (last != null)
            foreach (var o in last.Others.Where(o => (o.AvgCpu >= 3 || o.DiskMBps >= 10) && !SystemCore.Contains(o.Name) && !g.BackgroundApps.Contains(o.Name, StringComparer.OrdinalIgnoreCase)).Take(4))
            {
                var name = o.Name;
                f.Add(new HealthFinding
                {
                    Id = "gchk.last." + name, Title = $"지난 게임({last.Game}) 중 '{name}' 이(가) 평균 CPU {o.AvgCpu:0.#}% (최대 {o.MaxCpu:0}%)" + (o.DiskMBps >= 1 ? $" · 디스크 {o.DiskMBps:0}MB/s" : ""),
                    Detail = (o.Hint.Length > 0 ? o.Hint + "\n" : "") + "고치면 게임할 때마다 이 프로그램 우선순위를 낮춥니다 (끝나면 원래대로).",
                    Sev = Severity.Info, Recommended = true, FixText = "게임할 때 우선순위 낮추기",
                    Fix = (_, _) => { if (!g.BackgroundApps.Contains(name, StringComparer.OrdinalIgnoreCase)) g.BackgroundApps.Add(name); h.Save(); return Task.FromResult($"'{name}' 은(는) 게임 중 우선순위를 낮춥니다"); }
                });
            }

        log?.Invoke("· 오버레이·녹화 프로그램 확인");
        var running = new HashSet<string>(Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } finally { p.Dispose(); } }), StringComparer.OrdinalIgnoreCase);
        var ov = Overlays.Where(o => running.Contains(o.proc)).Select(o => o.what).ToList();
        if (ov.Count > 0)
            f.Add(new HealthFinding
            {
                Id = "gchk.overlay", Title = $"게임 위에 뜨는 오버레이·녹화 프로그램이 켜져 있음: {string.Join(", ", ov)}", Sev = Severity.Info, Recommended = false, Guide = true,
                Detail = "오버레이(게임 화면 위에 뜨는 창)와 자동 녹화는 프레임을 조금씩 먹습니다. 안 쓰는 것은 각 프로그램 설정에서 '게임 오버레이'·'즉시 리플레이'를 끄세요. Xbox Game Bar 는 아래 버튼으로 설정을 엽니다.",
                FixText = "게임 설정 열기", Fix = (_, _) => { Shell.Open("ms-settings:gaming-gamebar"); return Task.FromResult("Windows 설정 > 게임을 열었습니다"); }
            });
        else ok.Add("오버레이·녹화 프로그램 없음");

        log?.Invoke("· Windows 게임 설정 확인");
        foreach (var id in new[] { "perf.gamemode", "perf.gamedvr" })
        {
            var t = h.Tweaks.Get(id);
            if (t == null) continue;
            if (h.Tweaks.IsApplied(t)) { ok.Add(t.Title + " ✔"); continue; }
            if (h.Tweaks.IsLocked(t)) continue;
            var tt = t;
            f.Add(new HealthFinding { Id = "gchk." + id, Title = t.Title + " 안 됨", Detail = t.Desc, Sev = Severity.Warning, FixText = t.Title, Admin = t.Admin,
                Fix = (_, _) => Task.FromResult(h.Tweaks.Apply(tt) ? tt.Title + " 했습니다" : throw new Exception("바꾸지 못했습니다")) });
        }
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
            var hags = k?.GetValue("HwSchMode");
            if (hags is int v && v == 1)
                f.Add(new HealthFinding { Id = "gchk.hags", Title = "하드웨어 가속 GPU 예약이 꺼져 있음", Sev = Severity.Info, Recommended = false, Guide = true,
                    Detail = "그래픽카드가 지원하면 켜는 게 보통 지연이 줄어듭니다 (다시 시작 필요). 켠 뒤 오히려 끊기면 다시 끄세요.",
                    FixText = "그래픽 설정 열기", Fix = (_, _) => { Shell.Open("ms-settings:display-advancedgraphics"); return Task.FromResult("설정 > 디스플레이 > 그래픽을 열었습니다"); } });
            else if (hags is int v2 && v2 == 2) ok.Add("하드웨어 가속 GPU 예약 켜짐");
        }
        catch { }

        // 모니터 주사율: 144Hz 모니터를 60Hz 로 쓰는 경우가 흔함 (부드러움에 가장 크게 영향)
        log?.Invoke("· 모니터 주사율 확인");
        foreach (var (dev, cur, max, w, hgt) in LowImpact.RefreshRates())
        {
            var nm = dev.Replace("\\\\.\\", "");
            if (max > cur && cur > 0)
                f.Add(new HealthFinding { Id = "gchk.hz." + nm, Title = $"모니터({nm}, {w}×{hgt})가 {cur}Hz 로 설정됨 — {max}Hz 까지 됨", Sev = Severity.Warning, Recommended = false, Guide = true,
                    Detail = $"모니터는 {max}Hz 를 지원하는데 {cur}Hz 로 쓰고 있습니다. 올리면 게임·마우스 움직임이 훨씬 부드러워집니다. 설정 > 디스플레이 > 고급 디스플레이 > '새로 고침 빈도 선택'에서 {max}Hz 를 고르세요. (그래픽카드에 연결한 케이블이 DP·HDMI 2.0 이상이어야 할 수 있음)",
                    FixText = "고급 디스플레이 설정 열기", Fix = (_, _) => { Shell.Open("ms-settings:display-advanced"); return Task.FromResult("설정 > 고급 디스플레이를 열었습니다"); } });
            else if (cur > 0) ok.Add($"모니터 {nm} {cur}Hz (최대)");
        }

        // 노트북 배터리
        try
        {
            var ps = SystemInformation.PowerStatus;
            if (!ps.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery) && ps.PowerLineStatus == PowerLineStatus.Offline)
                f.Add(new HealthFinding { Id = "gchk.battery", Title = "배터리로 쓰는 중 — 성능이 제한됨", Sev = Severity.Warning, Recommended = false, Guide = true,
                    Detail = "노트북은 충전기를 빼면 CPU·그래픽카드 속도를 크게 낮춥니다. 게임·무거운 작업은 충전기를 꽂고 하세요.", FixText = "전원 설정 열기",
                    Fix = (_, _) => { Shell.Open("ms-settings:powersleep"); return Task.FromResult("전원 설정을 열었습니다"); } });
        }
        catch { }

        // 메모리 무결성 (보안 기능, 게임 성능을 몇 % 깎음)
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity");
            if (k?.GetValue("Enabled") is int hv && hv == 1)
                f.Add(new HealthFinding { Id = "gchk.hvci", Title = "메모리 무결성(코어 격리)이 켜져 있음 — 게임 프레임을 조금 깎을 수 있음", Sev = Severity.Info, Recommended = false, Guide = true,
                    Detail = "보안 기능이라 그대로 두는 것을 권합니다. 프레임이 꼭 필요하면 Windows 보안 > 장치 보안 > 코어 격리에서 끌 수 있지만, 그만큼 악성 프로그램 방어가 약해집니다 (다시 시작 필요).",
                    FixText = "코어 격리 설정 열기", Fix = (_, _) => { Shell.Open("windowsdefender://coreisolation"); return Task.FromResult("Windows 보안 > 코어 격리를 열었습니다"); } });
        }
        catch { }

        // 업데이트 뒤 다시 시작 대기
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            if (k != null)
                f.Add(new HealthFinding { Id = "gchk.reboot", Title = "Windows 업데이트를 마치려면 다시 시작이 필요함", Sev = Severity.Info, Recommended = false, Guide = true,
                    Detail = "다시 시작하기 전까지 업데이트 작업이 뒤에서 가끔 돌 수 있습니다. 게임 전에 한 번 다시 시작하면 깔끔합니다.", FixText = "Windows 업데이트 열기",
                    Fix = (_, _) => { Shell.Open("ms-settings:windowsupdate"); return Task.FromResult("Windows 업데이트를 열었습니다"); } });
        }
        catch { }

        // C 드라이브 공간 (셰이더 캐시·가상 메모리)
        try
        {
            var c = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            if (c.IsReady && c.AvailableFreeSpace < Math.Min(c.TotalSize / 10, 20L * 1024 * 1024 * 1024))
                f.Add(new HealthFinding { Id = "gchk.disk", Title = $"C 드라이브 남은 공간이 {c.AvailableFreeSpace / 1e9:0}GB 뿐", Sev = Severity.Warning, Recommended = false, Guide = true,
                    Detail = "가상 메모리·그래픽 캐시가 C 드라이브를 씁니다. 공간이 부족하면 게임 중 끊길 수 있습니다. 20GB 이상 비워 두세요.", FixText = "용량 관리 열기",
                    Fix = (_, _) => { h.Navigate("disk"); return Task.FromResult("용량 관리로 갑니다"); } });
        }
        catch { }

        var mem = SysInfo.Memory();
        if (mem.load >= 80)
        {
            var big = now.Where(x => !SystemCore.Contains(x.Name) && x.MemMB >= 500).OrderByDescending(x => x.MemMB).Take(3).Select(x => $"{x.Name} {x.MemMB / 1024.0:0.0}GB");
            f.Add(new HealthFinding { Id = "gchk.mem", Title = $"메모리를 {mem.load}% 쓰는 중", Sev = Severity.Warning, Recommended = false, Guide = true,
                Detail = "게임 전에 안 쓰는 프로그램을 닫으면 끊김이 줄어듭니다. 많이 쓰는 것: " + string.Join(", ", big), FixText = "메모리 정리 화면", Fix = (_, _) => { h.Navigate("memory"); return Task.FromResult("메모리 정리 화면으로 갑니다"); } });
        }
        else ok.Add($"메모리 {mem.load}% (여유)");
        if (!g.SwitchPowerPlan) ok.Add("게임 때 전원 고성능 전환은 꺼 둠");
        return (f, ok);
    }
}
