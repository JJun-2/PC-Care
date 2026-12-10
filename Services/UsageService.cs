using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

public sealed class UsageData
{
    public DateTime Since { get; set; } = DateTime.Now;
    public Dictionary<string, int> Actions { get; set; } = new();
    public Dictionary<string, int> Launches { get; set; } = new();
    public Dictionary<string, DateTime> LastLaunch { get; set; } = new();
    /// <summary>시간대(0~23)별 평균 CPU/메모리 누적</summary>
    public double[] HourCpu { get; set; } = new double[24];
    public double[] HourMem { get; set; } = new double[24];
    public int[] HourSamples { get; set; } = new int[24];
    /// <summary>시간대별 메모리 부족 횟수</summary>
    public int[] HourMemHigh { get; set; } = new int[24];
    public Dictionary<string, int> GameSessions { get; set; } = new();
    public Dictionary<string, double> GameMinutes { get; set; } = new();
    /// <summary>메모리를 많이 쓰는 프로그램으로 잡힌 횟수</summary>
    public Dictionary<string, int> HeavyProcs { get; set; } = new();
    public Dictionary<string, int> NotifyShown { get; set; } = new();
    public Dictionary<string, int> NotifyClicked { get; set; } = new();
    public int NotifyIgnoredInRow { get; set; }
    public List<string> LearnLog { get; set; } = new();
    public DateTime LastLearn { get; set; }
}

public sealed class Suggestion
{
    public string Id, Title, Detail, ButtonText;
    public Action Accept;
}

/// <summary>
/// 사용 기록을 모아서 스스로 설정을 맞춥니다.
/// - 자주 쓰는 바로 가기를 앞으로, 자주 누르는 버튼은 위젯에 추가
/// - 메모리가 자주 부족해지는 시간대 → 그 시각에 미리 정리
/// - 자주 하는 게임 → 게임 목록에 자동 추가
/// - 계속 무시하는 알림 → 덜 자주
/// - 매달 사양 다시 검사
/// 사용자가 직접 정한 것(잠금, 위젯에서 뺀 버튼, 보호 목록)은 바꾸지 않습니다.
/// </summary>
public sealed class UsageService
{
    readonly AppHost H;
    readonly object _gate = new();
    System.Threading.Timer _timer;
    int _ticks;
    public UsageData D { get; private set; }

    static string FilePath => Path.Combine(AppInfo.DataDir, "usage.json");

    public UsageService(AppHost h)
    {
        H = h;
        try { if (File.Exists(FilePath)) D = JsonSerializer.Deserialize<UsageData>(File.ReadAllText(FilePath)); } catch { }
        // 예전 버전에서 캡처 도구 등이 게임으로 잘못 기록된 것 정리 (자동 학습이 게임 목록에 다시 넣지 않게)
        try
        {
            if (D?.GameSessions != null) foreach (var k in D.GameSessions.Keys.Where(GameService.IsNotGame).ToList()) D.GameSessions.Remove(k);
            if (D?.GameMinutes != null) foreach (var k in D.GameMinutes.Keys.Where(GameService.IsNotGame).ToList()) D.GameMinutes.Remove(k);
        }
        catch { }
        D ??= new UsageData();
        if (D.HourCpu?.Length != 24) D.HourCpu = new double[24];
        if (D.HourMem?.Length != 24) D.HourMem = new double[24];
        if (D.HourSamples?.Length != 24) D.HourSamples = new int[24];
        if (D.HourMemHigh?.Length != 24) D.HourMemHigh = new int[24];
    }

    public void Start() => _timer = new System.Threading.Timer(_ => Sample(), null, 60_000, 60_000);
    public void Stop() { _timer?.Dispose(); Save(); }

    public void Save()
    {
        lock (_gate)
        {
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(D)); } catch (Exception ex) { Log.Error("사용 기록 저장", ex); }
        }
    }

    public void Reset()
    {
        lock (_gate) D = new UsageData();
        Save();
        Log.Act("사용 기록을 지웠습니다");
    }

    static void Inc(Dictionary<string, int> d, string k, int by = 1) => d[k] = (d.TryGetValue(k, out var v) ? v : 0) + by;

    public void RecordAction(string id) { lock (_gate) Inc(D.Actions, id); }

    public void RecordLaunch(string id)
    {
        lock (_gate) { Inc(D.Launches, id); D.LastLaunch[id] = DateTime.Now; }
    }

    /// <summary>게임 목록에서 지운 것: 학습 기록에서도 지움</summary>
    public void ForgetGame(string name)
    {
        lock (_gate)
        {
            foreach (var k in D.GameSessions.Keys.Where(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList()) D.GameSessions.Remove(k);
            foreach (var k in D.GameMinutes.Keys.Where(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList()) D.GameMinutes.Remove(k);
        }
    }

    public void RecordGame(string name, double minutes)
    {
        if (string.IsNullOrEmpty(name) || GameService.IsNotGame(name)) return;
        lock (_gate)
        {
            Inc(D.GameSessions, name);
            D.GameMinutes[name] = (D.GameMinutes.TryGetValue(name, out var m) ? m : 0) + minutes;
        }
    }

    public void RecordNotify(string kind, bool clicked)
    {
        lock (_gate)
        {
            if (clicked) { Inc(D.NotifyClicked, kind); D.NotifyIgnoredInRow = 0; }
            else { Inc(D.NotifyShown, kind); }
        }
    }

    public void NotifyIgnored() { lock (_gate) D.NotifyIgnoredInRow++; }

    /// <summary>1분마다: 시간대별 상태 기록</summary>
    void Sample()
    {
        try
        {
            if (!H.S.SmartLearn) return;
            int hour = DateTime.Now.Hour;
            var m = H.Monitor;
            lock (_gate)
            {
                D.HourCpu[hour] += m.Cpu;
                D.HourMem[hour] += m.MemLoad;
                D.HourSamples[hour]++;
                if (m.MemLoad >= H.S.RamThresholdPercent) D.HourMemHigh[hour]++;
            }
            _ticks++;
            if (_ticks % 10 == 0 && !H.QuietNow) _ = SampleHeavyAsync(); // 프로그램 목록 훑기는 게임·작업 중에 쉼
            if (_ticks % 15 == 0) Save();
            if ((DateTime.Now - D.LastLearn).TotalHours >= 24) Learn();
        }
        catch (Exception ex) { Log.Error("사용 기록", ex); }
    }

    async Task SampleHeavyAsync()
    {
        var mem = SysInfo.Memory();
        if (mem.load < 70) return;
        var top = await MemoryService.TopProcessesAsync(300);
        lock (_gate)
            foreach (var p in top.OrderByDescending(p => p.MemBytes).Take(3))
                if (!p.Name.Equals("PcCare", StringComparison.OrdinalIgnoreCase)) Inc(D.HeavyProcs, p.Name);
    }

    void Note(string msg)
    {
        lock (_gate)
        {
            D.LearnLog.Insert(0, $"{DateTime.Now:MM-dd HH:mm}  {msg}");
            if (D.LearnLog.Count > 80) D.LearnLog.RemoveRange(80, D.LearnLog.Count - 80);
        }
        Log.Act("스스로 조정: " + msg);
    }

    /// <summary>쌓인 기록으로 설정 조정. 바뀐 내용 목록 반환</summary>
    public List<string> Learn(bool manual = false)
    {
        var s = H.S;
        var changes = new List<string>();
        if (!s.SmartLearn && !manual) return changes;
        lock (_gate) D.LastLearn = DateTime.Now;

        // 1) 바로 가기 순서: 많이 쓴 것을 앞으로
        if (s.LearnReorderLaunchers && D.Launches.Count > 0)
        {
            var before = s.Launchers.Select(l => l.Id).ToList();
            var sorted = s.Launchers.Select((l, i) => (l, i))
                .OrderByDescending(x => D.Launches.TryGetValue(x.l.Id, out var c) ? c : 0)
                .ThenBy(x => x.i).Select(x => x.l).ToList();
            if (!before.SequenceEqual(sorted.Select(l => l.Id)))
            {
                s.Launchers.Clear(); s.Launchers.AddRange(sorted);
                changes.Add("자주 쓰는 바로 가기를 앞쪽으로 옮김");
                H.Ui?.Post(_ => H.LaunchersUpdated(), null);
            }
        }

        // 2) 자주 누르는 버튼을 위젯에 추가 (직접 뺀 것은 제외, 최대 8개)
        if (s.LearnPinActions)
        {
            foreach (var (id, count) in D.Actions.OrderByDescending(x => x.Value))
            {
                if (count < 5 || s.WidgetActions.Count >= 8) break;
                if (s.WidgetActions.Contains(id) || s.UserRemovedActions.Contains(id) || H.Features.Action(id) == null) continue;
                s.WidgetActions.Add(id);
                changes.Add($"자주 쓰는 '{H.Features.Action(id).Title}' 버튼을 위젯에 추가");
            }
        }

        // 3) 메모리가 자주 부족해지는 시간대 → 미리 정리
        if (s.LearnPreClean)
        {
            var hours = Enumerable.Range(0, 24).Where(h => D.HourMemHigh[h] >= 6)
                .OrderByDescending(h => D.HourMemHigh[h]).Take(3).OrderBy(h => h).ToList();
            if (!hours.SequenceEqual(s.PreCleanHours))
            {
                s.PreCleanHours = hours;
                changes.Add(hours.Count == 0 ? "미리 정리할 시간대 없음 (메모리 여유)"
                    : $"메모리가 자주 부족한 {string.Join(", ", hours.Select(h => h + "시"))}에 미리 정리하도록 설정");
            }
        }

        // 4) 자주 하는 게임은 게임 목록에 추가 (감지 확실하게)
        if (s.LearnGames)
        {
            foreach (var (game, n) in D.GameSessions.Where(x => x.Value >= 2))
            {
                if (string.IsNullOrEmpty(game) || s.Game.GameExes.Contains(game, StringComparer.OrdinalIgnoreCase)) continue;
                if (GameService.IsNotGame(game) || s.Game.RemovedGameExes.Contains(game, StringComparer.OrdinalIgnoreCase)) continue; // 지운 것·게임 아닌 것은 다시 넣지 않음
                s.Game.GameExes.Add(game);
                changes.Add($"자주 하는 게임 '{game}' 을(를) 게임 목록에 추가");
            }
        }

        // 5) 점검 알림을 계속 무시하면 덜 자주
        if (s.LearnNotify && D.NotifyIgnoredInRow >= 5 && s.PeriodicCheckHours < 24)
        {
            s.PeriodicCheckHours = Math.Min(24, s.PeriodicCheckHours * 2);
            D.NotifyIgnoredInRow = 0;
            changes.Add($"점검 알림을 자주 넘기셔서 {s.PeriodicCheckHours}시간마다로 줄임");
        }

        // 6) 한 달에 한 번 사양 다시 검사 (부품 교체 감지)
        if ((DateTime.Now - s.LastSpecScan).TotalDays >= 30)
        {
            string oldTier = s.SpecTier;
            _ = H.Spec.ScanAsync().ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && oldTier != "" && t.Result.Tier != oldTier)
                    H.Notify("사양 변경 감지", $"PC 등급이 {t.Result.TierName}(으)로 바뀌었습니다. 'PC 사양' 화면에서 맞춤 설정을 다시 해보세요.", false, "spec");
            });
        }

        foreach (var c in changes) Note(c);
        if (changes.Count > 0) { H.Save(); H.Ui?.Post(_ => UI.WidgetForm.Rebuild(), null); }
        else if (manual) Note("바꿀 것이 없습니다 (기록이 더 쌓이면 조정합니다)");
        Save();
        return changes;
    }

    /// <summary>자동으로 바꾸지 않고 물어보는 제안</summary>
    public List<Suggestion> Suggestions()
    {
        var s = H.S;
        var list = new List<Suggestion>();
        foreach (var (name, n) in D.HeavyProcs.OrderByDescending(x => x.Value).Take(5))
        {
            if (n < 5 || s.Game.CloseApps.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                s.ProtectedProcesses.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            var nm = name;
            list.Add(new Suggestion
            {
                Id = "close." + nm, Title = $"'{nm}' 이(가) 메모리를 자주 많이 씁니다 ({n}회)",
                Detail = "게임할 때 자동으로 닫을까요? 필요한 프로그램이면 '보호'를 누르세요.",
                ButtonText = "게임 때 닫기", Accept = () => { s.Game.CloseApps.Add(nm); H.Save(); }
            });
        }
        var unused = s.Launchers.Where(l => l.OnWidget && (!D.LastLaunch.TryGetValue(l.Id, out var t) || (DateTime.Now - t).TotalDays > 60)
                                            && (DateTime.Now - D.Since).TotalDays > 60).ToList();
        foreach (var l in unused.Take(3))
        {
            var item = l;
            list.Add(new Suggestion
            {
                Id = "unused." + l.Id, Title = $"'{l.Name}' 바로 가기를 두 달 넘게 안 쓰셨습니다",
                Detail = "위젯을 깔끔하게 하려면 위젯에서 숨길 수 있습니다 (목록에는 남음).",
                ButtonText = "위젯에서 숨기기", Accept = () => { item.OnWidget = false; H.LaunchersUpdated(); }
            });
        }
        if (s.Backup.LastBackup == default || (DateTime.Now - s.Backup.LastBackup).TotalDays > 14)
            list.Add(new Suggestion
            {
                Id = "backup", Title = "2주 넘게 백업하지 않았습니다",
                Detail = "예약 백업을 켜면 하루에 한 번 알아서 백업합니다.",
                ButtonText = "예약 백업 켜기", Accept = () => { s.Backup.Scheduled = true; s.Backup.IntervalHours = 24; H.Save(); H.RaiseStatus(); }
            });
        return list;
    }

    // ---- 화면 표시용 ----
    public double AvgCpu(int h) => D.HourSamples[h] == 0 ? 0 : D.HourCpu[h] / D.HourSamples[h];
    public double AvgMem(int h) => D.HourSamples[h] == 0 ? 0 : D.HourMem[h] / D.HourSamples[h];
}
