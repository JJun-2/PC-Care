using System.Diagnostics;
using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>켜고 끌 대상 하나 (서비스·시작 프로그램·예약 작업·PC Care 자동 기능)</summary>
public sealed class HuntItem
{
    public string Kind { get; set; } = "";   // svc · run · task · pccare
    public string Id { get; set; } = "";     // 서비스 이름 · 시작 프로그램 이름 · 작업 경로
    public string Name { get; set; } = "";   // 보여 줄 이름
    public string Orig { get; set; } = "";   // 서비스 원래 시작 방식 (auto · delayed-auto)
    public string Location { get; set; } = "";
    public string Company { get; set; } = "";
    public string Role { get; set; } = "";      // 하는 일
    public int Risk { get; set; } = 1;          // 멈춤 의심 0 낮음 · 1 중간 · 2 높음
    public string RiskWhy { get; set; } = "";
    public double MemMB { get; set; }           // 지금 쓰는 메모리 (서비스)
    public bool Protected { get; set; }         // 끄려 했는데 막힘 (보안 프로그램 자체 보호)
}

public sealed class HuntState
{
    public bool Active { get; set; }
    public string Phase { get; set; } = "";             // clean · narrow · done
    public List<HuntItem> All { get; set; } = new();
    public List<string> Suspects { get; set; } = new();  // 아직 범인일 수 있는 것 (Kind:Id)
    public List<string> Good { get; set; } = new();      // 켜도 멈추지 않은 것
    public List<string> Batch { get; set; } = new();     // 이번 부팅에 시험 삼아 켠 것
    public DateTime? TestBoot { get; set; }              // 시험 중인 부팅 시각 (null = 다음 부팅이 시험)
    public bool Passed { get; set; }                     // 시험 부팅이 15분을 버텼는지
    public string Culprit { get; set; } = "";
    public string Conclusion { get; set; } = "";
    public List<string> Log { get; set; } = new();
    public DateTime Started { get; set; }
    public List<string> ManualOff { get; set; } = new(); // 직접 고른 모드에서 끈 것
    // ---- 완전 자동 모드 (재시작까지 PC Care 가 알아서)
    public bool Auto { get; set; }                       // true = 시험이 끝나면 PC Care 가 직접 다시 시작함
    public int PassMin { get; set; } = 15;               // 이만큼 멈추지 않으면 통과
    public List<string> Queue { get; set; } = new();     // 아직 켜 보지 않은 것 (의심 낮은 것부터)
    public List<string> Culprits { get; set; } = new();  // 찾은 범인들 (하나 찾아도 나머지를 끝까지 시험)
    public int Size { get; set; } = 4;                   // 다음에 한꺼번에 켜 볼 개수 (통과할 때마다 2배)
    public int Rounds { get; set; }                      // 자동 재시작 횟수
    public DateTime? RebootAt { get; set; }              // 예약된 자동 재시작 시각
    public DateTime? PassDue { get; set; }               // 이번 시험이 통과되는 시각
    public bool Final { get; set; }                      // 마무리 확인 중 (범인만 빼고 모두 켠 상태)
    public int FinalTries { get; set; }
    public bool FinalFailed { get; set; }
    public bool AwaitResume { get; set; }                // 멈춤 뒤 강제 재시작: 사용자가 '이어서 진행'을 누를 때까지 기다림
    public string FreezeNote { get; set; } = "";         // 멈춘 시각·켜 둔 것 (사용자에게 보여 줌)
    public DateTime? LastAlive { get; set; }             // PC Care 가 마지막으로 살아 있다고 적은 시각 (30초마다) → 멈춘 시각 추정
    public bool LogonManaged { get; set; }               // PC Care 가 임시 자동 로그인을 켜 둠 (비밀번호는 여기 없음)
    public bool LockAfterLogon { get; set; } = true;     // 자동 로그인 뒤 화면 잠금
}

/// <summary>
/// 부팅 후 몇 분 안에 PC 가 굳을 때 자동으로 범인 찾기.
/// ① 처음: 타사 서비스·시작 프로그램·예약 작업·PC Care 자동 기능을 모두 끔 (= 클린 부팅). 이것만으로 멈추지 않으면 그대로 써도 됨.
/// ② 그 뒤로는 부팅이 15분을 버틸 때마다 남은 후보의 절반을 다시 켬. 멈추면 다음에 켤 때 그 절반을 바로 다시 끄고 반으로 나눔.
///    → 사용자는 평소처럼 쓰고, 멈추면 지금처럼 강제로 다시 켜기만 하면 됨. 후보 60개도 6~7번 부팅이면 찾음.
/// ③ 모두 꺼도 멈추면 프로그램 탓이 아님 → 모두 원래대로 되돌리고 '최근 바뀐 것(업데이트·드라이버)·복원 지점'을 안내.
/// </summary>
public sealed class BootHunt
{
    readonly AppHost H;
    static string PathOf => Path.Combine(AppInfo.DataDir, "boothunt.json");
    public HuntState State { get; private set; } = new();
    public event Action Changed;
    System.Windows.Forms.Timer _passTimer;
    int PassMinutes => State.PassMin is >= 3 and <= 120 ? State.PassMin : 15;
    const int MaxRounds = 40; // 자동 재시작이 끝없이 이어지지 않게 하는 안전 한도

    public BootHunt(AppHost h)
    {
        H = h;
        State = LoadFile(PathOf) ?? LoadFile(PathOf + ".bak") ?? new(); // 쓰다가 전원이 끊겨 파일이 깨졌으면 직전 백업에서 이어감
        Enrich(State.All); // 예전 버전(v1.26.7)이 모은 목록은 '하는 일'·'멈춤 의심'이 비어 있음 → 채움
    }

    static string JournalPath => Path.Combine(AppInfo.DataDir, "boothunt-journal.log");
    static HuntState LoadFile(string path)
    {
        try { if (File.Exists(path)) { var st = JsonSerializer.Deserialize<HuntState>(File.ReadAllText(path)); if (st != null) return st; } } catch { }
        return null;
    }

    /// <summary>
    /// 멈춤으로 강제 재시작하면 PC Care 가 쓰던 중이었을 수 있어서, 파일을 '임시 파일에 다 쓰고 디스크에 밀어 넣은 뒤 바꿔치기'로 저장하고
    /// 바꾸기 직전 파일은 .bak 로 남김 (둘 다 깨질 일이 없게). 처음부터 다시 하는 일이 없도록.
    /// </summary>
    void WriteState()
    {
        try
        {
            var tmp = PathOf + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(State, new JsonSerializerOptions { WriteIndented = true });
                fs.Write(bytes, 0, bytes.Length); fs.Flush(true); // true = 디스크까지
            }
            if (File.Exists(PathOf)) File.Replace(tmp, PathOf, PathOf + ".bak"); else File.Move(tmp, PathOf);
        }
        catch { }
    }
    void Save() { WriteState(); Changed?.Invoke(); }
    void Note(string s)
    {
        var line = $"{DateTime.Now:M'/'d HH:mm} {s}";
        State.Log.Add(line); if (State.Log.Count > 200) State.Log.RemoveAt(0); Log.Act("멈춤 범인 찾기: " + s);
        try // 사람이 읽는 전체 기록 (멈춰서 화면이 안 보였던 때를 나중에 확인). 400KB 넘으면 앞부분을 버림
        {
            var jp = JournalPath; if (File.Exists(jp) && new FileInfo(jp).Length > 400_000) File.WriteAllLines(jp, File.ReadAllLines(jp).Skip(1500));
            File.AppendAllText(jp, line + Environment.NewLine);
        }
        catch { }
    }

    bool _ready;
    /// <summary>30초마다 '살아 있음' 기록. 멈춘 뒤 다시 켜면 이 시각으로 언제쯤 멈췄는지 알 수 있음 (화면 갱신 없이 조용히 저장)</summary>
    public void Beat()
    {
        if (!_ready || !State.Active || State.TestBoot == null || State.Passed || State.AwaitResume) return;
        if (State.LastAlive is DateTime l && (DateTime.Now - l).TotalSeconds < 30) return;
        State.LastAlive = DateTime.Now; WriteState();
    }
    public event Action ResumeAsked;

    public static DateTime BootTime => DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
    public static string Key(HuntItem i) => i.Kind + ":" + i.Id;

    /// <summary>PC Care 자동 기능을 쉬어야 하는지 (범인 찾기 중 PC Care 도 후보일 때)</summary>
    public bool PcCareQuiet => (State.Active && State.All.Any(i => i.Kind == "pccare") && !Enabled("pccare:self"))
                               || State.Culprit == "pccare:self" || State.Culprits.Contains("pccare:self"); // PC Care 가 범인이면 끝난 뒤에도 자동 기능을 계속 쉼 ('모두 원래대로'를 누르면 풀림)

    bool Enabled(string key) => State.Phase switch
    {
        "clean" => false,
        "manual" => !State.ManualOff.Contains(key),
        _ => State.Good.Contains(key) || State.Batch.Contains(key) || !State.All.Any(i => Key(i) == key)
    };

    /// <summary>목록 한 줄의 상태 글</summary>
    public string StatusOf(HuntItem i)
    {
        var k = Key(i);
        if (i.Protected) return "끌 수 없음 (자체 보호)";
        if (State.Culprit == k || State.Culprits.Contains(k)) return "범인 (꺼 둠)";
        if (!State.Active) return "켜져 있음";
        return State.Phase switch
        {
            "clean" => "꺼 둠 (시험)",
            "manual" => State.ManualOff.Contains(k) ? "꺼 둠 (직접)" : "켜져 있음",
            "auto" => State.Good.Contains(k) ? "괜찮음 (켬)" : State.Batch.Contains(k) ? "시험 중 (켬)" : State.Suspects.Contains(k) ? "의심 (꺼 둠)" : State.Queue.Contains(k) ? "순서 기다림 (꺼 둠)" : "켜져 있음",
            "narrow" => State.Good.Contains(k) ? "괜찮음 (켬)" : State.Batch.Contains(k) ? "시험 중 (켬)" : State.Suspects.Contains(k) ? "의심 (꺼 둠)" : "켜져 있음",
            _ => "켜져 있음"
        };
    }

    /// <summary>목록 항목에 하는 일·멈춤 의심 채우기 (예전 이름 앞의 '예약 작업: '·'시작 프로그램: ' 도 뗌)</summary>
    static void Enrich(List<HuntItem> list)
    {
        foreach (var i in list)
        {
            foreach (var pre in new[] { "예약 작업: ", "시작 프로그램: " })
                if (i.Name.StartsWith(pre)) i.Name = i.Name[pre.Length..];
            if (i.Kind == "pccare") { if (i.Role.Length == 0) { i.Role = "PC Care 의 자동 정리·감시·동기화·광고 창 감시"; i.RiskWhy = "부팅 직후 여러 가지를 확인합니다. 후보에서 빼지 않고 같이 시험합니다."; } continue; }
            if (i.Role.Length > 0) continue;
            var info = ProgramKb.Of(i.Name, i.Company, i.Location);
            i.Role = info.Role.Length > 0 ? info.Role : i.Kind switch { "svc" => "서비스 (뒤에서 늘 도는 프로그램)", "task" => "예약 작업 (켜질 때 실행)", _ => "시작 프로그램 (로그인하면 실행)" };
            i.Risk = info.Risk; i.RiskWhy = info.RiskWhy;
        }
    }

    /// <summary>바꾸지 않고 목록만 불러오기 (화면에 보여 주려고). 진행 중이면 지금 목록 그대로</summary>
    public async Task<List<HuntItem>> PreviewAsync()
    {
        if (State.Active && State.All.Count > 0) return State.All;
        var items = await CollectAsync();
        var keep = State.All.Where(i => i.Protected).Select(Key).ToHashSet();
        foreach (var i in items) i.Protected = keep.Contains(Key(i));
        State.All = items; Save();
        return items;
    }

    /// <summary>직접 고른 것만 끄거나 켜기 (자동 범인 찾기 대신). 끈 것은 다음 부팅부터 적용, '모두 원래대로'로 되돌림</summary>
    public async Task<string> ManualAsync(IEnumerable<string> keys, bool off)
    {
        if (!SysInfo.IsAdmin) return "관리자 권한이 필요합니다.";
        string switched = "";
        if (State.Active && State.Phase != "manual")
        {
            // 예전엔 여기서 거절해서 '체크한 것 켜기'가 아무것도 안 했음 → 자동을 멈추고 직접 고른 모드로 바꿈 (지금 꺼진 것은 꺼진 채로)
            var offNow = State.All.Where(i => !i.Protected && !Enabled(Key(i))).Select(Key).ToList();
            State.Phase = "manual"; State.ManualOff = offNow; State.TestBoot = null; State.Passed = false;
            State.Auto = false; State.AwaitResume = false; WipeLogon("직접 고르기로 바꿈");
            _passTimer?.Stop();
            switched = "자동 범인 찾기를 멈추고 직접 고르기로 바꿨습니다. ";
            Note("자동 범인 찾기 → 직접 고르기로 바꿈 (꺼 둔 것 " + offNow.Count + "개는 그대로)");
        }
        if (State.All.Count == 0) await PreviewAsync();
        if (!State.Active) { State.Active = true; State.Phase = "manual"; State.ManualOff = new(); State.Started = DateTime.Now; State.Culprit = ""; State.Conclusion = ""; }
        int n = 0; var failed = new List<string>();
        foreach (var k in keys.Distinct())
        {
            var i = State.All.FirstOrDefault(x => Key(x) == k);
            if (i == null) continue;
            if (await SetAsync(i, !off))
            {
                if (i.Kind == "svc") await Shell.Run("sc.exe", $"{(off ? "stop" : "start")} \"{i.Id}\"");
                if (off) { if (!State.ManualOff.Contains(k)) State.ManualOff.Add(k); } else State.ManualOff.Remove(k);
                n++;
            }
            else { if (off) i.Protected = true; failed.Add(i.Name); }
        }
        if (State.ManualOff.Count == 0 && off == false) { State.Active = false; State.Phase = ""; } // 모두 켰으면 끝
        Note($"직접: {n}개 {(off ? "끔" : "켬")}" + (failed.Count > 0 ? $" · 끄지 못함 {failed.Count}개: {string.Join(", ", failed.Take(4))}" : ""));
        Save();
        return switched + $"{n}개를 {(off ? "껐습니다" : "켰습니다")}. 다음에 PC 를 켤 때부터 적용됩니다 (서비스는 지금도 바로 {(off ? "멈춤" : "켬")})." + (failed.Count > 0 ? (off ? $" 끄지 못한 것 {failed.Count}개는 그 프로그램이 스스로 막고 있습니다 (자체 보호)." : $" 켜지 못한 것 {failed.Count}개: {string.Join(", ", failed.Take(3))} (프로그램이 지워졌거나 위치가 바뀜)") : "");
    }

    // ------------------------------------------------------------ 시작·끝

    /// <summary>후보를 모으고 모두 끔. 복원 지점을 먼저 만듦</summary>
    public async Task<string> StartAsync(Action<string> log, bool auto = false, int passMin = 15, string password = null)
    {
        if (!SysInfo.IsAdmin) return "관리자 권한이 필요합니다. PC Care 를 관리자 모드로 다시 시작한 뒤 눌러 주세요.";
        if (State.Active) return "이미 범인 찾기 중입니다.";
        if (auto)
        {
            // 다 끈 뒤에 알게 되면 늦으니, 로그인이 이어지는지 먼저 확인 (비밀번호는 어디에도 기록하지 않음)
            var blocker = H.Logon.Blocker(); if (blocker != null) return blocker;
            if (!H.Logon.AlreadyOn) { var v = H.Logon.Verify(password); if (!v.ok) return v.msg; }
        }
        log?.Invoke("복원 지점 만드는 중…");
        await Shell.PowerShell("Checkpoint-Computer -Description 'PC Care 멈춤 범인 찾기 전' -RestorePointType MODIFY_SETTINGS -ErrorAction SilentlyContinue", 120000);
        log?.Invoke("켜지는 프로그램(서비스·시작 프로그램·예약 작업) 모으는 중…");
        var items = await CollectAsync();
        if (items.Count == 0) return "끌 수 있는 타사 프로그램을 찾지 못했습니다.";
        State = new HuntState { Active = true, Phase = "clean", All = items, Started = DateTime.Now, Auto = auto, PassMin = passMin };
        if (auto && !H.Logon.AlreadyOn)
        {
            var en = H.Logon.Enable(password, MaxRounds + 5);
            password = null;
            if (!en.ok) { State = new(); return en.msg; }
            State.LogonManaged = true;
            Note("임시 자동 로그인을 켰습니다 (비밀번호는 Windows 보안 저장소에만 두고, 끝나면 지웁니다)");
        }
        password = null; // 의심 높은 것부터 정렬돼 있음 → 반으로 나눌 때 높은 것끼리 먼저
        Note($"시작: 후보 {items.Count}개 (서비스 {items.Count(i => i.Kind == "svc")} · 시작 프로그램 {items.Count(i => i.Kind == "run")} · 예약 작업 {items.Count(i => i.Kind == "task")} · PC Care 자동 기능) 모두 끔");
        var failed = await ApplyAsync(log);
        if (failed.Count > 0) Note($"끄지 못한 것 {failed.Count}개 (보안 프로그램이 스스로 막음): {string.Join(", ", failed.Take(5))} — 이것들은 켜진 채로 시험됩니다");
        State.TestBoot = null; State.Passed = false;
        Save();
        if (auto)
        {
            await EnsureAutoRunAsync();
            await RebootSoonAsync(90, "모두 끈 상태로 시험을 시작합니다");
            return $"후보 {items.Count}개를 모두 껐습니다. 90초 뒤 PC 가 저절로 다시 시작됩니다 (저장하지 않은 작업은 지금 저장하세요. 취소하려면 '자동 재시작 취소'). 그 뒤로는 PC 가 {PassMinutes}분을 버틸 때마다 알아서 다음 후보를 켜고 다시 시작하며 범인을 찾습니다. 멈추면 전원 버튼으로 강제로 다시 켜기만 하세요.";
        }
        return $"후보 {items.Count}개를 모두 껐습니다. 이제 PC 를 다시 시작하세요. 다시 켠 뒤 {PassMinutes}분 동안 멈추지 않으면 PC Care 가 알아서 절반씩 다시 켜 보며 범인을 찾습니다. 멈추면 지금처럼 강제로 다시 켜기만 하세요.";
    }

    /// <summary>그만두고 모두 원래대로 (범인을 찾았으면 범인만 계속 끈 채로 둘 수 있음)</summary>
    public async Task<string> StopAsync(bool keepCulpritOff)
    {
        if (keepCulpritOff && State.Culprit.Length == 0 && State.Culprits.Count == 0)
            return "아직 범인을 찾지 못했습니다. 끝내려면 '그만두고 모두 원래대로'를 누르세요 (꺼 둔 것을 모두 다시 켬).";
        if (!State.Active && State.All.Count == 0) return "진행 중인 범인 찾기가 없습니다.";
        var keepOff = new HashSet<string>();
        if (keepCulpritOff) { foreach (var c in State.Culprits) keepOff.Add(c); if (State.Culprit.Length > 0) keepOff.Add(State.Culprit); }
        else { State.Culprit = ""; State.Culprits.Clear(); } // '모두 원래대로' = 범인 표시도 지움 (PC Care 자동 기능도 다시 켜짐)
        if (State.RebootAt != null) { await Shell.Run("shutdown.exe", "/a"); State.RebootAt = null; } // 예약된 자동 재시작 취소
        State.Auto = false; State.Queue.Clear(); State.PassDue = null;
        State.Phase = "restore";
        foreach (var i in State.All) await SetAsync(i, !keepOff.Contains(Key(i)));
        State.Active = false; State.AwaitResume = false; State.FreezeNote = "";
        WipeLogon("범인 찾기 끝");
        var names = string.Join(", ", keepOff.Select(NameOf));
        Note(keepOff.Count > 0 ? $"끝: 범인 '{names}' 만 꺼 두고 나머지는 원래대로" : "끝: 모두 원래대로 되돌림");
        Save();
        return keepOff.Count > 0 ? $"'{names}' 만 꺼 두고 나머지는 모두 원래대로 켰습니다." : "모두 원래대로 되돌렸습니다. 다음 부팅부터 적용됩니다.";
    }

    /// <summary>임시 자동 로그인 지우기 (여러 번 불러도 안전). 못 지우면 다음 PC Care 시작 때 다시 지움</summary>
    void WipeLogon(string why)
    {
        try
        {
            if (!H.Logon.Managed) { State.LogonManaged = false; return; }
            bool ok = H.Logon.Clear();
            State.LogonManaged = !ok;
            Note(ok ? $"임시 자동 로그인과 비밀번호 기록을 지웠습니다 ({why})" : "임시 자동 로그인을 지우지 못했습니다 → 다음에 PC Care 가 켜질 때 다시 지웁니다");
        }
        catch (Exception ex) { Log.Warn("자동 로그인 지우기: " + ex.GetType().Name); }
    }

    /// <summary>멈춘 뒤 강제 재시작해서 켜진 지금, 사용자가 정함: 이어서 진행 / 여기서 그만</summary>
    public async Task<string> ResumeAsync(bool go)
    {
        if (!State.Active || !State.AwaitResume) return "이어서 진행할 멈춤 기록이 없습니다.";
        State.AwaitResume = false; State.FreezeNote = "";
        if (go)
        {
            State.Auto = true; Save();
            await RebootSoonAsync(60, "멈춤을 기록했습니다. 이어서 다음 후보를 시험합니다");
            return "이어서 진행합니다. 60초 뒤 자동으로 다시 시작합니다 (저장하지 않은 작업을 저장하세요). 취소하려면 '자동 재시작 취소'.";
        }
        State.Conclusion = State.Culprits.Count > 0 ? $"도중에 그만두었습니다. 지금까지 찾은 범인: {string.Join(", ", State.Culprits.Select(NameOf))} (이것만 꺼 두고 나머지는 원래대로 켰습니다)." : "도중에 그만두었습니다. 범인은 아직 정하지 못했고 모두 원래대로 켰습니다.";
        var msg = await StopAsync(State.Culprits.Count > 0);
        State.Phase = "done"; Save();
        return msg;
    }

    /// <summary>PC Care 가 Windows 시작 때 관리자 권한으로 저절로 켜져야 재시작 뒤에도 이어서 시험함</summary>
    async Task EnsureAutoRunAsync()
    {
        try
        {
            if (H.S.AutoStart && H.S.AutoStartElevated && await H.AutoStart.TaskExistsAsync()) return;
            H.S.AutoStart = true; H.S.AutoStartElevated = true; H.Save();
            await H.AutoStart.EnableAsync(true);
            Note("재시작 뒤에도 이어서 시험하려고 'Windows 시작할 때 관리자 권한으로 자동 실행'을 켰습니다");
        }
        catch (Exception ex) { Log.Warn("범인 찾기 자동 실행 등록: " + ex.Message); }
    }

    /// <summary>자동 재시작 예약 (저장 안 한 작업을 강제로 닫지는 않음)</summary>
    async Task RebootSoonAsync(int sec, string why)
    {
        if (State.Rounds >= MaxRounds)
        {
            State.Auto = false; Note($"자동 재시작 {MaxRounds}번에 이르러 멈춤 (안전 한도). 이어서 하려면 직접 다시 시작하세요"); WipeLogon("안전 한도"); Save();
            H.Notify("멈춤 범인 찾기", $"자동 재시작을 {MaxRounds}번 했습니다. 안전을 위해 여기서 멈춥니다. 직접 다시 시작하면 이어서 진행합니다.", true, "repair", true);
            return;
        }
        State.Rounds++; State.RebootAt = DateTime.Now.AddSeconds(sec);
        await Shell.Run("shutdown.exe", $"/r /t {sec} /c \"PC Care 범인 찾기: {why}. {sec}초 뒤 다시 시작합니다. 취소하려면 PC Care > 멈춤 해결 > '자동 재시작 취소'\"");
        Note($"{sec}초 뒤 자동 재시작 ({why}) — {State.Rounds}번째");
        Save();
        H.Notify("멈춤 범인 찾기", $"{why}. {sec}초 뒤 PC 가 저절로 다시 시작됩니다. 저장하지 않은 작업을 저장하세요. 멈추려면 PC Care 에서 '자동 재시작 취소'를 누르세요.", true, "repair", true);
    }

    /// <summary>예약된 자동 재시작을 취소하고 자동 모드를 끔 (시험 상태는 그대로 두고, 직접 다시 시작하면 이어감)</summary>
    public async Task<string> CancelRebootAsync()
    {
        if (!State.Active || !State.Auto) return "취소할 자동 재시작이 없습니다.";
        if (State.RebootAt != null) await Shell.Run("shutdown.exe", "/a");
        State.RebootAt = null; State.Auto = false; if (State.Rounds > 0) State.Rounds--;
        Note("자동 재시작을 취소함 → 직접 다시 시작하면 이어서 진행");
        WipeLogon("자동 재시작 취소");
        Save();
        return "자동 재시작을 취소했습니다. 지금까지의 시험 상태는 그대로이고, 직접 PC 를 다시 시작하면 이어서 진행합니다. (끝내려면 '그만두고 모두 원래대로')";
    }

    string NameOf(string key) => State.All.FirstOrDefault(i => Key(i) == key)?.Name ?? key;

    // ------------------------------------------------------------ 부팅마다

    /// <summary>PC Care 가 켜질 때 (UI 스레드). 지난 시험 부팅이 멈췄는지 보고 다음 단계를 정함</summary>
    public async Task OnStartupAsync()
    {
        try
        {
            // 자동 로그인 안전장치: 자동 모드가 아니거나 24시간이 지났으면 비밀번호 기록을 지움
            if (H.Logon.Managed && (!State.Active || !State.Auto && !State.AwaitResume || H.Logon.AgeHours > 24))
            {
                if (State.Active && State.Auto) { State.Auto = false; Note("임시 자동 로그인이 24시간을 넘겨 자동 재시작을 멈춤"); }
                WipeLogon("자동 모드가 아님 또는 24시간 경과"); Save();
            }
        }
        catch { }
        if (!State.Active || State.Phase == "manual") { _ready = true; return; } // 직접 고른 모드는 자동 판단 안 함
        if (State.AwaitResume) { _ready = true; AskResume(); return; }             // 아직 사용자 결정 전: 시험하지 않고 다시 물음
        try
        {
            var boot = BootTime;
            State.RebootAt = null; // 다시 켜졌으니 예약된 재시작은 끝남
            if (State.TestBoot == null)
            {
                // 설정을 바꾼 뒤 첫 부팅 = 이번 부팅이 시험
                State.TestBoot = boot; State.Passed = false; Save();
            }
            else if (boot > State.TestBoot.Value.AddMinutes(1))
            {
                // 시험 부팅이 끝나고 새로 켜짐. 15분을 버텼으면 그때 이미 다음 단계로 넘어가서 TestBoot 가 비어 있음 → 여기 오면 못 버틴 것
                bool crashed = !State.Passed && await CrashedBetweenAsync(State.TestBoot.Value, boot);
                if (crashed)
                {
                    var upMin = State.LastAlive is DateTime la ? (int)Math.Max(0, (la - State.TestBoot.Value).TotalMinutes) : -1;
                    State.FreezeNote = (State.LastAlive is DateTime la2 ? $"{la2:M'/'d HH:mm} 쯤 멈춘 것으로 보입니다 (켠 지 약 {upMin}분 뒤)" : "멈춘 시각은 알 수 없습니다") + $". 그때 켜 둔 시험 묶음: {string.Join(", ", State.Batch.Take(6).Select(NameOf))}{(State.Batch.Count > 6 ? " …" : "")}";
                    Note("멈춤 기록: " + State.FreezeNote);
                    await DecideAsync(froze: true); // 다음 설정을 적용하고, 이번 부팅은 의심 서비스를 멈춘 채로 씀 (다음 부팅이 새 시험)
                    return;
                }
                if (!State.Passed) Note("지난 부팅은 15분 전에 정상 종료돼서 판단하지 못함 → 같은 상태로 한 번 더 시험");
                State.TestBoot = boot; State.Passed = false; Save();
            }
            else if (State.Passed) { _ready = true; return; } // 이번 부팅은 이미 통과
            if (State.Auto && State.LogonManaged && State.LockAfterLogon) H.Logon.LockAfter(25); // 자리를 비운 사이 남이 못 쓰게 (시험은 그대로 돌아감)
            StartPassTimer();
        }
        catch (Exception ex) { Log.Warn("범인 찾기: " + ex.Message); }
        finally { _ready = true; }
    }

    void StartPassTimer()
    {
        _passTimer?.Dispose();
        // 켜진 때가 아니라 PC Care 가 뜬 때(= 로그인 때)부터 잼: 로그인이 늦어도 로그인한 뒤 시간만큼 지켜봄
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        try { var ps = DateTime.Now - Process.GetCurrentProcess().StartTime; if (ps < up) up = ps; } catch { }
        var left = TimeSpan.FromMinutes(PassMinutes) - up;
        _passTimer = new System.Windows.Forms.Timer { Interval = (int)Math.Clamp(left.TotalMilliseconds, 1000, int.MaxValue) };
        State.PassDue = DateTime.Now.AddMilliseconds(_passTimer.Interval);
        _passTimer.Tick += async (_, _) =>
        {
            _passTimer.Stop();
            if (!State.Active || State.Passed) return;
            State.Passed = true; Save();
            await DecideAsync(froze: false);
        };
        _passTimer.Start();
    }

    /// <summary>지난 시험 결과로 다음 단계 정하기</summary>
    internal async Task DecideAsync(bool froze)
    {
        if (State.Phase == "auto") { await AutoStepAsync(froze, false); return; }
        if (State.Phase == "clean")
        {
            if (froze)
            {
                var prot = State.All.Where(i => i.Protected).Select(i => i.Name).ToList();
                State.Conclusion = prot.Count > 0
                    ? $"끌 수 있는 것을 모두 꺼도 멈췄습니다. 그런데 스스로 꺼지지 않는 보안 프로그램 {prot.Count}개({string.Join(", ", prot.Take(3))})는 켜진 채였습니다 → 이것들이 가장 의심스럽습니다. 그 프로그램 설정에서 '자체 보호'를 끄거나 잠시 지운 뒤 다시 시험하세요 (회사 보안이면 전산 담당자에게). 그래도 멈추면 Windows 업데이트·드라이버·장치 쪽입니다."
                    : "모두 꺼도 멈췄습니다 → 프로그램 탓이 아닙니다. Windows 업데이트·드라이버·장치 쪽입니다. '멈춤 원인 찾기'의 '최근 바뀐 것'과 '복원 지점'을 보세요.";
                Note("모두 끈 상태에서도 멈춤 → 프로그램 탓 아님. 모두 원래대로");
                await StopAsync(false);
                State.Phase = "done"; Save();
                H.Notify("멈춤 범인 찾기", State.Conclusion, true, "repair", true);
                return;
            }
            if (State.Auto)
            {
                Note($"모두 끈 상태로 {PassMinutes}분 버팀 → 범인은 후보 안에 있음. 의심 낮은 것부터 몇 개씩 켜 봅니다");
                State.Phase = "auto"; State.Good.Clear(); State.Suspects.Clear(); State.Batch.Clear(); State.Culprits.Clear(); State.Size = 4;
                State.Queue = State.All.Where(i => !i.Protected).OrderBy(i => i.Risk).ThenBy(i => i.Kind).ThenBy(i => i.Name).Select(Key).ToList();
                await AutoStepAsync(false, true);
                return;
            }
            Note($"모두 끈 상태로 {PassMinutes}분 버팀 → 범인은 후보 안에 있음. 절반씩 켜 봅니다");
            State.Phase = "narrow";
            State.Suspects = State.All.Where(i => !i.Protected).Select(Key).ToList();
            State.Good.Clear();
        }
        else if (State.Phase == "narrow")
        {
            if (froze) { Note($"켠 {State.Batch.Count}개 중에 범인이 있음 → 그 안에서 다시 반으로"); State.Suspects = State.Batch.ToList(); }
            else { Note($"켠 {State.Batch.Count}개는 괜찮음"); State.Good.AddRange(State.Batch); State.Suspects = State.Suspects.Except(State.Batch).ToList(); }
        }
        else return;

        if (State.Suspects.Count == 1)
        {
            State.Culprit = State.Suspects[0];
            State.Conclusion = State.Culprit == "pccare:self"
                ? "범인은 PC Care 자동 기능이었습니다. 죄송합니다. PC Care 는 자동 기능(정리·감시·동기화 등)을 끈 채로 기록만 합니다. 나머지는 원래대로 켰습니다. 이 결과를 알려 주시면 고치겠습니다."
                : $"범인을 찾았습니다: '{NameOf(State.Culprit)}'. 이것만 꺼 두고 나머지는 원래대로 켰습니다. 이 프로그램을 업데이트하거나 지우세요.";
            Note("범인: " + NameOf(State.Culprit));
            await StopAsync(keepCulpritOff: true);
            State.Phase = "done"; Save();
            H.Notify("멈춤 범인을 찾았습니다", State.Conclusion, true, "repair", true);
            return;
        }
        if (State.Suspects.Count == 0)
        {
            State.Conclusion = "다시 켠 뒤로는 멈추지 않았습니다 (멈춤이 다시 나오지 않음). 모두 원래대로 되돌렸습니다. 또 멈추면 다시 시작하세요.";
            await StopAsync(false);
            State.Phase = "done"; Save();
            return;
        }
        // 남은 후보의 절반을 켜서 다음 부팅에 시험
        State.Batch = State.Suspects.Take((State.Suspects.Count + 1) / 2).ToList();
        var failed = await ApplyAsync(null);
        if (froze) await StopNowAsync(); // 지금 부팅도 같은 상태라 또 멈출 수 있음 → 의심 서비스를 바로 멈춤
        State.TestBoot = null; // 설정은 다음 부팅부터 → 다음 부팅이 새 시험
        State.Passed = false;
        Note($"다음 부팅 시험: 후보 {State.Suspects.Count}개 중 {State.Batch.Count}개 켬 ({string.Join(", ", State.Batch.Take(4).Select(NameOf))}{(State.Batch.Count > 4 ? " …" : "")})");
        Save();
        if (!froze) H.Notify("멈춤 범인 찾기", $"{PassMinutes}분 동안 멈추지 않았습니다. 다음에 PC 를 켤 때 후보 {State.Batch.Count}개를 다시 켜서 시험합니다 (남은 후보 {State.Suspects.Count}개). 평소처럼 쓰세요.", false, "repair");
    }

    /// <summary>
    /// 완전 자동: 의심 낮은 것 몇 개를 켜 보고, 통과하면 개수를 2배로 늘려 다음 것을, 멈추면 그 묶음을 반으로 줄여 가며 범인을 찾음.
    /// 범인 하나를 찾아도 아직 켜 보지 않은 것을 끝까지 시험함. 시험이 끝날 때마다 PC 를 저절로 다시 시작.
    /// </summary>
    async Task AutoStepAsync(bool froze, bool first)
    {
        var S = State;
        bool skipUpdate = false;
        if (!first && S.Final)
        {
            // 마무리 확인 결과: 범인만 빼고 모두 켠 상태
            S.Final = false;
            if (!froze) { await FinishAutoAsync(); return; }
            S.FinalFailed = true;
            Note("마무리 확인에서 또 멈춤 → 범인이 더 있음 (놓쳤거나 겹쳐야 멈춤). 켜 둔 것 안에서 다시 좁힘");
            S.Suspects = S.Good.ToList(); S.Good.Clear(); S.Batch = new();
            skipUpdate = true;
        }
        if (!first && !skipUpdate)
        {
            bool narrowing = S.Suspects.Count > 0;
            if (froze)
            {
                // 멈춤 → 이번에 켠 묶음 안에 범인. 묶음 밖 후보는 대기열 앞으로 돌려서 나중에 다시 시험
                var group = narrowing ? S.Suspects : S.Batch;
                var rest = group.Except(S.Batch).ToList();
                S.Queue.InsertRange(0, rest);
                S.Suspects = S.Batch.ToList();
                Note($"켠 {S.Batch.Count}개 중에 범인이 있음 → 그 안에서 다시 좁힘");
            }
            else
            {
                S.Good.AddRange(S.Batch);
                if (narrowing) S.Suspects = S.Suspects.Except(S.Batch).ToList(); else S.Size = Math.Min(S.Size * 2, 64);
                Note($"켠 {S.Batch.Count}개는 괜찮음");
                if (narrowing && S.Suspects.Count == 0) Note("묶음 전체가 다시 괜찮았음 → 멈춤이 다시 나오지 않아 범인을 확정하지 못함");
            }
            S.Batch = new();
            if (S.Suspects.Count == 1)
            {
                var c = S.Suspects[0]; S.Suspects.Clear();
                S.Culprits.Add(c); S.Culprit = S.Culprits[0];
                Note("범인 후보 확정: " + NameOf(c));
            }
        }
        // 다음에 켤 것
        if (S.Suspects.Count > 1) S.Batch = S.Suspects.Take((S.Suspects.Count + 1) / 2).ToList();
        else if (S.Queue.Count > 0) { int n = Math.Min(Math.Max(S.Size, 1), S.Queue.Count); S.Batch = S.Queue.Take(n).ToList(); S.Queue.RemoveRange(0, n); }
        else if (S.Culprits.Count > 0 && S.FinalTries < 2)
        {
            // 마무리 확인: 범인만 빼고 나머지를 모두 켜서 한 번 더 (범인이 더 있었거나, 겹쳐야 멈추는 경우를 잡음). 멈추지 않으면 강제 재시작이 필요 없음
            S.Final = true; S.FinalTries++; S.FinalFailed = false; S.Batch = new();
            Note($"마무리 확인: 범인 {S.Culprits.Count}개만 빼고 나머지 {S.Good.Count}개를 모두 켜서 {PassMinutes}분 시험");
        }
        else { await FinishAutoAsync(); return; }

        await ApplyAsync(null);
        if (froze) await StopNowAsync();
        S.TestBoot = null; S.Passed = false; S.PassDue = null;
        Note($"다음 시험: {S.Batch.Count}개 켬 ({string.Join(", ", S.Batch.Take(4).Select(NameOf))}{(S.Batch.Count > 4 ? " …" : "")}) · 괜찮은 것 {S.Good.Count} · 남은 후보 {S.Queue.Count + S.Suspects.Count}");
        Save();
        if (froze && S.Auto)
        {
            // 멈춘 뒤에는 사용자가 자리에 와 있다: 기록해 두고 '이어서 진행할까요?' 먼저 물음 (자동으로 재시작하지 않음)
            S.AwaitResume = true; Save();
            H.Notify("멈춤을 기록했습니다", "멈춤이 기록됐습니다. 눌러서 이어서 진행할지 정하세요. 정할 때까지 PC 를 다시 시작하지 않습니다.", true, "repair", true);
            AskResume();
            return;
        }
        if (S.Auto) await RebootSoonAsync(froze ? 60 : 120, froze ? "멈춘 뒤 다음 후보를 시험합니다" : $"{PassMinutes}분 동안 멈추지 않았습니다. 다음 후보 {S.Batch.Count}개를 켜서 시험합니다");
        else H.Notify("멈춤 범인 찾기", $"다음에 PC 를 켤 때 후보 {S.Batch.Count}개를 켜서 시험합니다 (남은 후보 {S.Queue.Count + S.Suspects.Count}개).", false, "repair");
    }

    void AskResume() { try { H.Ui?.Post(_ => ResumeAsked?.Invoke(), null); } catch { } }

    /// <summary>화면에 보일 멈춤 기록 (이어서 진행 물음용)</summary>
    public string ResumeText =>
        $"{State.FreezeNote}\n\n지금까지: 괜찮은 것 {State.Good.Count}개 · 범인 {State.Culprits.Count}개{(State.Culprits.Count > 0 ? " (" + string.Join(", ", State.Culprits.Select(NameOf).Take(3)) + ")" : "")} · 남은 후보 {State.Queue.Count + State.Suspects.Count}개. 진행 기록은 저장돼 있어 처음부터 다시 하지 않습니다.\n이어서 진행하면 60초 뒤 자동으로 다시 시작합니다.";

    async Task FinishAutoAsync()
    {
        var S = State;
        var names = string.Join(", ", S.Culprits.Select(NameOf));
        if (S.Culprits.Count > 0)
            S.Conclusion = S.Culprits.Contains("pccare:self")
                ? $"멈춤 범인: {names}. PC Care 자동 기능이 범인에 들어 있습니다. 죄송합니다. PC Care 는 자동 기능을 끈 채로 기록만 합니다. 이 결과를 알려 주시면 고치겠습니다. 나머지는 원래대로 켰습니다."
                : $"범인을 찾았습니다: {names}. 이것만 꺼 두고 나머지는 원래대로 켰습니다. 이 프로그램을 업데이트하거나 지우세요 ({S.Rounds}번 다시 시작하며 확인).";
        else
            S.Conclusion = $"모두 다시 켠 뒤에도 {PassMinutes}분씩 버텼습니다 (멈춤이 다시 나오지 않음). 모두 원래대로 되돌렸습니다. 또 멈추면 기록과 함께 다시 시작하세요.";
        if (S.Culprits.Count > 0 && S.FinalFailed) S.Conclusion += " 단, 마무리 확인이 끝까지 깔끔히 통과하지는 못했습니다. 그래도 멈추면 다시 시작하세요.";
        else if (S.Culprits.Count > 0) S.Conclusion += " (범인만 빼고 모두 켠 마무리 확인도 통과했습니다.)";
        Note(S.Culprits.Count > 0 ? "자동 범인 찾기 끝: " + names : "자동 범인 찾기 끝: 범인 없음");
        await StopAsync(keepCulpritOff: S.Culprits.Count > 0);
        S.Phase = "done"; Save();
        H.Notify(S.Culprits.Count > 0 ? "멈춤 범인을 찾았습니다" : "멈춤 범인 찾기 끝", S.Conclusion, S.Culprits.Count > 0, "repair", true);
    }

    /// <summary>멈춘 뒤 켜진 이번 부팅: 시험하던(의심) 서비스를 바로 멈춰서 또 멈추지 않게</summary>
    async Task StopNowAsync()
    {
        foreach (var i in State.All.Where(i => i.Kind == "svc" && !State.Good.Contains(Key(i)) && !State.Batch.Contains(Key(i))))
            await Shell.Run("sc.exe", $"stop \"{i.Id}\"");
    }

    static async Task<bool> CrashedBetweenAsync(DateTime from, DateTime to)
    {
        var r = await Shell.PowerShell($"@(Get-WinEvent -FilterHashtable @{{LogName='System';ProviderName='Microsoft-Windows-Kernel-Power';Id=41;StartTime=[datetime]'{from:yyyy-MM-dd HH:mm:ss}'}} -ErrorAction SilentlyContinue).Count", 60000);
        return int.TryParse(r.Trim(), out var n) && n > 0;
    }

    // ------------------------------------------------------------ 모으기·적용

    const string CollectScript = """
        $o=@()
        Get-CimInstance Win32_Service -ErrorAction SilentlyContinue | ? { $_.StartMode -eq 'Auto' -and $_.PathName } | % {
          $p=$_.PathName.Trim(); if($p.StartsWith('"')){ $p=$p.Substring(1, $p.IndexOf('"',1)-1) } else { $p=($p -split ' ')[0] }
          $p=[Environment]::ExpandEnvironmentVariables($p)
          $co=''; try { $co=(Get-Item $p -ErrorAction Stop).VersionInfo.CompanyName } catch {}
          $mem=0; if($_.ProcessId){ try { $mem=[math]::Round((Get-Process -Id $_.ProcessId -ErrorAction Stop).WorkingSet64/1MB,1) } catch {} }
          if ($co -notmatch 'Microsoft' -and $p -notmatch '\\Windows\\(System32|SysWOW64)\\svchost') { $o += [pscustomobject]@{Kind='svc';Id=$_.Name;Name="$($_.DisplayName)";Company="$co";Orig=$(if($_.DelayedAutoStart){'delayed-auto'}else{'auto'});Location=$p;MemMB=$mem} }
        }
        Get-ScheduledTask -ErrorAction SilentlyContinue | ? { $_.State -ne 'Disabled' -and $_.TaskPath -notlike '\Microsoft\*' -and $_.TaskName -notmatch 'PcCare' -and ($_.Triggers | ? { $_.CimClass.CimClassName -match 'Logon|Boot' }) } | % {
          $ex=''; try { $ex=($_.Actions | Select -First 1).Execute } catch {}
          $o += [pscustomobject]@{Kind='task';Id="$($_.TaskPath)$($_.TaskName)";Name="$($_.TaskName)";Company="$($_.Author)";Orig='';Location="$ex";MemMB=0}
        }
        @($o) | ConvertTo-Json -Compress -Depth 3
        """;

    async Task<List<HuntItem>> CollectAsync()
    {
        var list = new List<HuntItem>();
        try
        {
            var json = await Shell.PowerShell(CollectScript, 180000);
            var i = json.IndexOf('[') is var a && a >= 0 ? a : json.IndexOf('{');
            if (i >= 0)
            {
                var t = json[i..].Trim();
                if (t.StartsWith("{")) t = "[" + t + "]";
                list.AddRange(JsonSerializer.Deserialize<List<HuntItem>>(t) ?? new());
            }
        }
        catch (Exception ex) { Log.Warn("범인 찾기 모으기: " + ex.Message); }
        foreach (var e in H.Startup.List().Where(e => e.Enabled))
            list.Add(new HuntItem { Kind = "run", Id = e.Name, Name = e.Name, Location = e.Location, Company = e.Command });
        list.Add(new HuntItem { Kind = "pccare", Id = "self", Name = "PC Care 자동 기능", Role = "PC Care 의 자동 정리·감시·동기화·광고 창 감시", Risk = 1, RiskWhy = "부팅 직후 여러 가지를 확인합니다. 후보에서 빼지 않고 같이 시험합니다." });
        foreach (var i in list.Where(i => i.Kind != "pccare"))
        {
            var info = ProgramKb.Of(i.Name, i.Company, i.Location);
            i.Role = info.Role.Length > 0 ? info.Role : i.Kind switch { "svc" => "서비스 (뒤에서 늘 도는 프로그램)", "task" => "예약 작업 (켜질 때 실행)", _ => "시작 프로그램 (로그인하면 실행)" };
            i.Risk = info.Risk; i.RiskWhy = info.RiskWhy;
            if (i.Kind == "run") i.Company = "";
        }
        // 의심 높은 것부터 (반으로 나눌 때 높은 것끼리 먼저 시험)
        return list.GroupBy(Key).Select(g => g.First()).OrderByDescending(i => i.Risk).ThenBy(i => i.Kind).ThenBy(i => i.Name).ToList();
    }

    /// <summary>지금 상태대로 켜고 끔 (Good·Batch 만 켬, clean 이면 모두 끔). 실패한 이름</summary>
    async Task<List<string>> ApplyAsync(Action<string> log)
    {
        var failed = new List<string>();
        foreach (var i in State.All)
        {
            bool on = Enabled(Key(i));
            if (i.Protected) continue;
            if (!await SetAsync(i, on)) { failed.Add(i.Name); if (!on) i.Protected = true; }
        }
        log?.Invoke($"적용: 켬 {State.All.Count(i => Enabled(Key(i)))}개 · 끔 {State.All.Count(i => !Enabled(Key(i)))}개");
        return failed;
    }

    async Task<bool> SetAsync(HuntItem i, bool on)
    {
        try
        {
            switch (i.Kind)
            {
                case "svc":
                    return await Shell.Run("sc.exe", $"config \"{i.Id}\" start= {(on ? (i.Orig.Length > 0 ? i.Orig : "auto") : "disabled")}") == 0;
                case "task":
                    return await Shell.Run("schtasks.exe", $"/Change /TN \"{i.Id}\" {(on ? "/ENABLE" : "/DISABLE")}") == 0;
                case "run":
                    var e = H.Startup.List().FirstOrDefault(x => x.Name == i.Id && x.Location == i.Location);
                    return e != null && H.Startup.SetEnabled(e, on);
                case "pccare":
                    return true; // PcCareQuiet 로 다음 시작부터 반영
            }
        }
        catch { }
        return false;
    }

    /// <summary>화면에 보일 한 줄 상태</summary>
    public string Summary()
    {
        var s = State;
        if (!s.Active) return s.Conclusion.Length > 0 ? s.Conclusion : s.All.Count > 0 ? $"후보 {s.All.Count}개 (의심 높음 {s.All.Count(i => i.Risk == 2)}개). 자동으로 찾거나, 아래에서 골라 직접 꺼 보세요." : "진행 중이 아닙니다. '목록 불러오기'를 누르면 켜지는 프로그램을 보여 줍니다.";
        if (s.Phase == "manual") return $"직접 고른 모드: {s.ManualOff.Count}개를 꺼 둠. 다시 켠 뒤 멈추는지 보세요. 멈추지 않으면 범인은 꺼 둔 것 중에 있습니다.";
        if (s.Phase == "clean") return $"1단계: 후보 {s.All.Count}개를 모두 끈 상태로 시험 중 — " + (s.TestBoot == null ? "PC 를 다시 시작하세요." : s.Passed ? "통과" : $"켠 뒤 {PassMinutes}분 동안 멈추지 않으면 다음 단계로 넘어갑니다.");
        if (s.Phase == "auto" && s.AwaitResume) return "멈춤을 기록했습니다 — '이어서 진행'을 누르면 계속합니다. " + s.FreezeNote;
        if (s.Phase == "auto")
        {
            string stage = s.RebootAt is DateTime r ? (r > DateTime.Now ? $"{(int)Math.Ceiling((r - DateTime.Now).TotalSeconds)}초 뒤 자동 재시작" : "곧 다시 시작합니다")
                : s.TestBoot == null ? (s.Auto ? "곧 자동으로 다시 시작합니다." : "PC 를 다시 시작하세요.")
                : s.Passed ? "통과"
                : s.PassDue is DateTime d ? $"시험 중 — 멈추지 않고 {Math.Max(0, (int)Math.Ceiling((d - DateTime.Now).TotalMinutes))}분 더 지나면 통과" : "시험 중";
            return $"자동 시험 {s.Rounds}번째{(s.Final ? " · 마무리 확인" : "")}{(s.Auto ? "" : " (자동 재시작 꺼짐)")}: 괜찮은 것 {s.Good.Count} · 이번 시험 {s.Batch.Count} · 남은 후보 {s.Queue.Count + s.Suspects.Count}" + (s.Culprits.Count > 0 ? $" · 범인 후보 {s.Culprits.Count}" : "") + " — " + stage;
        }
        return $"좁히는 중: 남은 후보 {s.Suspects.Count}개 · 괜찮은 것 {s.Good.Count}개 · 이번 시험 {s.Batch.Count}개 — " +
               (s.TestBoot == null ? "다음에 PC 를 켤 때 시험합니다." : $"켠 뒤 {PassMinutes}분 동안 멈추지 않으면 통과");
    }
}
