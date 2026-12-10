using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>일정 안의 체크할 일 하나</summary>
public sealed class PlanCheck
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

/// <summary>체크리스트 템플릿 (출장 준비 등)</summary>
public sealed class PlanTemplate
{
    public string Name { get; set; } = "";
    public List<string> Items { get; set; } = new();
}

/// <summary>한 줄 입력을 읽은 결과</summary>
public sealed class QuickParse
{
    public string Title = "";
    public DateTime? Date;
    public string Time;          // "15:00"
    public int? AlarmBefore;     // 분 전
    public int? Priority;
    public bool Any => Date != null || Time != null || AlarmBefore != null || Priority != null;
    public string Describe()
    {
        var l = new List<string>();
        if (Date is DateTime d) l.Add($"📅 {d:M'/'d}({"일월화수목금토"[(int)d.DayOfWeek]})");
        if (Time != null) l.Add("🕒 " + Time);
        if (AlarmBefore is int a) l.Add("⏰ " + (a == 0 ? "정각" : a >= 1440 ? "하루 전" : a >= 60 && a % 60 == 0 ? $"{a / 60}시간 전" : $"{a}분 전"));
        if (Priority is int p) l.Add("중요도 " + PlannerService.PriorityNames[p]);
        return string.Join(" · ", l) + $"  →  제목: {Title}";
    }
}

/// <summary>일정 하나 (할 일)</summary>
public sealed class PlanItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Date { get; set; } = DateTime.Today;     // 날짜 (시간은 Time)
    public string Time { get; set; } = "";                   // "14:30" 또는 "" (하루 종일)
    string _title = "", _note = "", _cat = "";
    [JsonIgnore] string _kindCache;
    public string Title { get => _title; set { _title = value ?? ""; _kindCache = null; } }
    public string Note { get => _note; set { _note = value ?? ""; _kindCache = null; } }
    /// <summary>0 낮음 · 1 보통 · 2 높음 · 3 긴급</summary>
    public int Priority { get; set; } = 1;
    public bool Done { get; set; }
    public DateTime? DoneAt { get; set; }
    public bool Alarm { get; set; }
    public int AlarmBefore { get; set; } = 10;               // 몇 분 전에 알림
    /// <summary>알람 때 메일로도 보냄</summary>
    public bool Mail { get; set; }
    public bool Alarmed { get; set; }
    public DateTime? SnoozeUntil { get; set; }
    /// <summary>"" 없음 · daily · weekly · monthly</summary>
    public string Repeat { get; set; } = "";
    /// <summary>분류. 비어 있으면 제목·메모로 자동 분류</summary>
    public string Category { get => _cat; set { _cat = value ?? ""; _kindCache = null; } }
    /// <summary>가져온 달력 구독 id (직접 쓴 일정은 비어 있음)</summary>
    public string Source { get; set; } = "";
    /// <summary>메모에 붙인 그림 (파일 이름, %APPDATA%\PcCare\plan-images 안)</summary>
    public List<string> Images { get; set; } = new();
    public string Uid { get; set; } = "";
    /// <summary>이 일정만 숨김 (달력·대시보드에 안 보임)</summary>
    public bool Hidden { get; set; }
    /// <summary>날짜가 지나서 자동으로 완료된 것</summary>
    public bool AutoDone { get; set; }
    /// <summary>날짜가 지나면: "" 기본 설정 따름 · "on" 자동 완료 · "off" 직접 체크할 때까지 밀린 일로</summary>
    public string AutoMode { get; set; } = "";
    /// <summary>마지막으로 고친 때 (UTC). 여러 PC 맞추기에서 나중에 고친 쪽이 이김</summary>
    public DateTime Modified { get; set; }
    /// <summary>반복 일정 묶음 id (다음 날짜 일정의 id 를 PC 마다 똑같이 만들어 겹치지 않게)</summary>
    public string SeriesId { get; set; } = "";
    /// <summary>체크리스트 (하위 할 일)</summary>
    public List<PlanCheck> Checks { get; set; } = new();
    [JsonIgnore] public int ChecksDone => Checks?.Count(c => c.Done) ?? 0;
    [JsonIgnore] public string ChecksText => Checks == null || Checks.Count == 0 ? "" : $"☑ {ChecksDone}/{Checks.Count}";
    [JsonIgnore]
    public string Kind => Category.Length > 0 ? Category : _kindCache ??= PlannerService.Classify(Title + " " + Note); // 한 번만 계산
    public DateTime Created { get; set; } = DateTime.Now;

    [JsonIgnore]
    public DateTime Due => TimeSpan.TryParse(Time, out var t) ? Date.Date + t : Date.Date.AddDays(1).AddMinutes(-1);
    [JsonIgnore]
    public bool HasTime => TimeSpan.TryParse(Time, out _);
    /// <summary>알람 울릴 때: 시간이 있으면 그 시간 - N분, 하루 종일이면 그날(하루 전이면 전날) 오전 9시</summary>
    [JsonIgnore]
    public DateTime AlarmAt => HasTime ? Due.AddMinutes(-AlarmBefore) : AlarmBefore >= 1440 ? Date.Date.AddDays(-1).AddHours(9) : Date.Date.AddHours(9);
    [JsonIgnore]
    public string PriorityName => PlannerService.PriorityNames[Math.Clamp(Priority, 0, 3)];
}

/// <summary>디데이: until(그날까지 남은 날) · since(그날부터 지난 날, 100일·주년) · yearly(매년 돌아오는 날)</summary>
public sealed class DDay
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Today;
    public string Kind { get; set; } = "until";
    /// <summary>바탕화면 달력 위쪽·대시보드에 보이기</summary>
    public bool Pinned { get; set; } = true;
    public DateTime Modified { get; set; }

    /// <summary>"D-3", "D-DAY", "D+120" 같은 큰 글자</summary>
    [JsonIgnore] public string Badge => PlannerService.DDayBadge(this).badge;
    /// <summary>설명 한 줄 (다음 기념일 등)</summary>
    [JsonIgnore] public string Info => PlannerService.DDayBadge(this).info;
    /// <summary>다음에 돌아오는 날 (달력 표시용)</summary>
    [JsonIgnore] public DateTime Next => PlannerService.DDayBadge(this).next;
}

public sealed class PlanData
{
    public List<DDay> DDays { get; set; } = new();
    /// <summary>다른 달력 구독 (구글 등 iCal 주소)</summary>
    public List<CalSub> Subs { get; set; } = new();
    public List<PlanItem> Items { get; set; } = new();
    /// <summary>지운 일정·디데이 기록 (id → 지운 때 UTC). 다른 PC 에도 지운 것을 알리려고</summary>
    public Dictionary<string, DateTime> Deleted { get; set; } = new();
    /// <summary>지운 일정 보관함 (30일). 이 PC 에서 지웠든, 다른 PC·네이버 캘린더에서 지워져 따라 지워졌든 여기서 되살릴 수 있음</summary>
    public List<PlanTrash> Trash { get; set; } = new();
    /// <summary>(예전 방식) 날짜별 메모 — 이제는 일정마다 메모(Note). 읽을 때 일정 메모로 옮김</summary>
    public Dictionary<string, string> Memos { get; set; } = new();
}

/// <summary>지운 일정 한 개</summary>
public sealed class PlanTrash
{
    public PlanItem Item { get; set; }
    public DateTime At { get; set; }
    /// <summary>"이 PC" 또는 "동기화"</summary>
    public string Why { get; set; } = "";
}

/// <summary>추천 순서 한 줄</summary>
public sealed class PlanPick
{
    public PlanItem Item;
    public double Score;
    public string Group = "", Why = "";
}

/// <summary>
/// 일정·메모: 저장(%APPDATA%\PcCare\planner.json), 알람, 오늘·밀린 일 집계, 무엇부터 할지 추천.
/// 추천 = 급한 정도(마감까지 남은 시간, 지난 일) + 중요도(긴급·높음·보통·낮음). 급함·중요를 함께 보는 아이젠하워 방식.
/// </summary>
public sealed class PlannerService
{
    public static readonly string[] PriorityNames = { "낮음", "보통", "높음", "긴급" };

    /// <summary>분류와 자동 분류 낱말 (위에서부터 먼저 맞는 것)</summary>
    public static readonly (string name, string[] words)[] Categories =
    {
        ("생일·기념일", new[] { "생일", "생신", "기념일", "결혼기념", "돌잔치", "제사", "추도" }),
        ("시험·공부", new[] { "시험", "기말", "중간고사", "공부", "과제", "레포트", "리포트", "강의", "수업", "학기", "석사", "박사", "논문", "학원", "자격증", "토익", "스터디", "발제", "세미나" }),
        ("출장·여행", new[] { "출장", "여행", "비행", "항공", "기차", "ktx", "srt", "호텔", "숙소", "공항", "체크인", "휴가" }),
        ("업무·회의", new[] { "회의", "미팅", "보고", "업무", "회사", "프로젝트", "제출", "메일", "발표", "결재", "계약", "고객", "마감", "보고서", "면접", "출근", "야근", "워크숍" }),
        ("건강·운동", new[] { "병원", "치과", "진료", "검진", "건강", "약 ", "약국", "운동", "헬스", "요가", "필라테스", "수영", "러닝", "산책", "예방접종" }),
        ("약속·모임", new[] { "약속", "모임", "저녁", "점심", "결혼", "만남", "데이트", "동창", "회식", "파티" }),
        ("돈·납부", new[] { "납부", "결제", "카드값", "세금", "보험", "대출", "월세", "관리비", "적금", "송금", "이체", "연말정산", "공과금" }),
        ("집안·생활", new[] { "장보기", "청소", "빨래", "이사", "수리", "택배", "쇼핑", "마트", "분리수거", "세탁", "정리", "예약" }),
    };
    public const string Etc = "기타";
    public static IEnumerable<string> CategoryNames => Categories.Select(c => c.name).Append(Etc);

    public static string Classify(string text)
    {
        var t = (text ?? "").ToLowerInvariant() + " ";
        foreach (var (name, words) in Categories) if (words.Any(w => t.Contains(w))) return name;
        return Etc;
    }

    /// <summary>분류별 개수 (지난 30일 ~ 앞으로 60일)</summary>
    public List<(string kind, int all, int done)> KindStats()
    {
        var from = DateTime.Today.AddDays(-30); var to = DateTime.Today.AddDays(60);
        return Shown.Where(i => i.Date >= from && i.Date <= to).GroupBy(i => i.Kind)
            .Select(g => (g.Key, g.Count(), g.Count(i => i.Done))).OrderByDescending(x => x.Item2).ToList();
    }

    /// <summary>오늘부터 7일 동안 날짜별 (남은 일, 끝낸 일, 중요한 일 있음)</summary>
    public List<(DateTime day, int left, int done, bool important)> Week()
    {
        var r = new List<(DateTime, int, int, bool)>();
        for (int k = 0; k < 7; k++)
        {
            var d = DateTime.Today.AddDays(k);
            var l = On(d);
            r.Add((d, l.Count(i => !i.Done), l.Count(i => i.Done), l.Any(i => !i.Done && i.Priority >= 2)));
        }
        return r;
    }
    readonly AppHost H;
    readonly string _path = Path.Combine(AppInfo.DataDir, "planner.json");
    readonly object _lock = new();
    System.Threading.Timer _timer;
    public PlanData Data { get; private set; } = new();
    public event Action Changed;
    /// <summary>알람 시간이 된 일정 (UI 스레드에서 불림)</summary>
    public event Action<PlanItem> AlarmDue;

    public PlannerService(AppHost h) { H = h; Load(); }

    // ------------------------------------------------------------ 저장

    void Load()
    {
        foreach (var p in new[] { _path, _path + ".bak" })
        {
            try
            {
                if (!File.Exists(p)) continue;
                Data = JsonSerializer.Deserialize<PlanData>(File.ReadAllText(p, Encoding.UTF8)) ?? new();
                Data.Items ??= new(); Data.Memos ??= new();
                foreach (var it in Data.Items) it.Checks ??= new();
                Data.DDays ??= new(); Data.Subs ??= new(); Data.Deleted ??= new(); Data.Trash ??= new();
                foreach (var s in Data.Subs) s.Ignored ??= new();
                AfterLoad();
                return;
            }
            catch (Exception ex) { Log.Warn($"일정 파일 읽기 실패({Path.GetFileName(p)}): {ex.Message}"); }
        }
    }

    /// <summary>읽은 뒤: 날짜 메모를 일정 메모로 옮기고, 고친 시각·지문을 준비</summary>
    void AfterLoad()
    {
        bool changed = false;
        foreach (var (k, memo) in Data.Memos.ToList())
        {
            if (string.IsNullOrWhiteSpace(memo) || !DateTime.TryParse(k, out var day)) continue;
            var first = Data.Items.Where(i => i.Date.Date == day.Date && i.Source.Length == 0).OrderBy(i => i.Done).FirstOrDefault();
            if (first != null) { if (!first.Note.Contains(memo.Trim())) first.Note = (first.Note + "\n" + memo).Trim(); }
            else
            {
                var line = memo.Trim().Split('\n')[0].Trim();
                Data.Items.Add(new PlanItem { Date = day.Date, Title = line.Length > 30 ? line[..30] + "…" : line, Note = memo.Trim(), Priority = 1 });
            }
            changed = true;
        }
        Data.Memos.Clear();
        foreach (var i in Data.Items) if (i.Modified == default) i.Modified = i.Created.ToUniversalTime();
        foreach (var d in Data.DDays) if (d.Modified == default) d.Modified = DateTime.UtcNow.AddYears(-1);
        _fp.Clear();
        foreach (var i in Data.Items.Where(x => x.Source.Length == 0)) _fp[i.Id] = Fp(i);
        foreach (var d in Data.DDays) _fp["d:" + d.Id] = Fp(d);
        if (changed) { Log.Act("날짜 메모를 일정 메모로 옮김"); SaveFile(); }
    }

    // ---- 바뀐 것 찾기: 저장할 때마다 내용 지문을 비교해서, 바뀐 일정만 '고친 시각'을 찍고 사라진 일정은 '지운 기록'으로
    readonly Dictionary<string, string> _fp = new();
    public static string Fp(PlanItem i) => string.Join("\u001f", i.Title, i.Note, i.Date.ToString("yyyyMMdd"), i.Time, i.Priority, i.Done, i.DoneAt?.ToString("o"), i.Alarm, i.AlarmBefore, i.Mail, i.Repeat, i.Category, i.Hidden, i.AutoMode, i.AutoDone,
        string.Join("\u001e", (i.Checks ?? new()).Select(c => (c.Done ? "1" : "0") + c.Text))) +
        (i.Images?.Count > 0 ? "\u001d" + string.Join("\u001e", i.Images) : "");
    static string Fp(DDay d) => string.Join("\u001f", d.Title, d.Date.ToString("yyyyMMdd"), d.Kind, d.Pinned);

    void Track()
    {
        var now = DateTime.UtcNow;
        var seen = new HashSet<string>();
        foreach (var i in Data.Items.Where(x => x.Source.Length == 0))
        {
            seen.Add(i.Id);
            var f = Fp(i);
            if (!_fp.TryGetValue(i.Id, out var old) || old != f) { i.Modified = now; _fp[i.Id] = f; }
        }
        foreach (var d in Data.DDays)
        {
            var key = "d:" + d.Id; seen.Add(key);
            var f = Fp(d);
            if (!_fp.TryGetValue(key, out var old) || old != f) { d.Modified = now; _fp[key] = f; }
        }
        foreach (var gone in _fp.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            Data.Deleted[gone.StartsWith("d:") ? gone[2..] : gone] = now;
            _fp.Remove(gone);
        }
        foreach (var old in Data.Deleted.Where(x => x.Value < now.AddDays(-120)).Select(x => x.Key).ToList()) Data.Deleted.Remove(old);
    }

    /// <summary>반복 일정의 다음 날짜 일정: 어느 PC 에서 만들어도 같은 id</summary>
    static PlanItem NextOf(PlanItem i, DateTime next)
    {
        var series = i.SeriesId.Length > 0 ? i.SeriesId : i.Id;
        i.SeriesId = series;
        return new PlanItem
        {
            Id = series + "_" + next.ToString("yyyyMMdd"), SeriesId = series, Date = next, Time = i.Time, Title = i.Title, Note = i.Note, Priority = i.Priority,
            Alarm = i.Alarm, AlarmBefore = i.AlarmBefore, Repeat = i.Repeat, Category = i.Category, Mail = i.Mail, AutoMode = i.AutoMode,
            Checks = (i.Checks ?? new()).Select(c => new PlanCheck { Text = c.Text }).ToList() // 체크는 새로
        };
    }

    /// <summary>다른 PC 에서 온 일정 합치기: 나중에 고친 쪽이 이김, 지운 기록은 서로 반영. 알람 울림 여부는 PC 마다 따로</summary>
    public (int added, int updated, int removed) MergeRemote(List<PlanItem> items, List<DDay> ddays, Dictionary<string, DateTime> deleted)
    {
        int a = 0, u = 0, r = 0;
        foreach (var (id, when) in deleted ?? new())
        {
            if (!Data.Deleted.TryGetValue(id, out var t) || t < when) Data.Deleted[id] = when;
            var li = Data.Items.FirstOrDefault(i => i.Id == id && i.Source.Length == 0);
            if (li != null && li.Modified <= when) { ToTrash(li, "동기화"); Data.Items.Remove(li); _fp.Remove(id); r++; }
            var ld = Data.DDays.FirstOrDefault(d => d.Id == id);
            if (ld != null && ld.Modified <= when) { Data.DDays.Remove(ld); _fp.Remove("d:" + id); r++; }
        }
        foreach (var x in (items ?? new()).Where(x => x.Source.Length == 0))
        {
            if (Data.Deleted.TryGetValue(x.Id, out var dt) && dt >= x.Modified) continue;
            var l = Data.Items.FirstOrDefault(i => i.Id == x.Id);
            if (l == null)
            {
                x.Alarmed = x.AlarmAt <= DateTime.Now; x.SnoozeUntil = null; // 이미 지난 알람은 울리지 않음
                Data.Items.Add(x); _fp[x.Id] = Fp(x); a++;
            }
            else if (x.Modified > l.Modified)
            {
                var oldAt = l.AlarmAt;
                l.Title = x.Title; l.Note = x.Note; l.Date = x.Date; l.Time = x.Time; l.Priority = x.Priority; l.Done = x.Done; l.DoneAt = x.DoneAt;
                l.Alarm = x.Alarm; l.AlarmBefore = x.AlarmBefore; l.Mail = x.Mail; l.Repeat = x.Repeat; l.Category = x.Category; l.Hidden = x.Hidden;
                l.AutoMode = x.AutoMode; l.AutoDone = x.AutoDone; l.SeriesId = x.SeriesId; l.Created = x.Created; l.Modified = x.Modified;
                l.Checks = x.Checks ?? new();
                l.Images = x.Images ?? new();
                if (l.AlarmAt != oldAt) { l.Alarmed = l.AlarmAt <= DateTime.Now; l.SnoozeUntil = null; }
                _fp[l.Id] = Fp(l); u++;
            }
        }
        foreach (var x in ddays ?? new())
        {
            if (Data.Deleted.TryGetValue(x.Id, out var dt) && dt >= x.Modified) continue;
            var l = Data.DDays.FirstOrDefault(d => d.Id == x.Id);
            if (l == null) { Data.DDays.Add(x); _fp["d:" + x.Id] = Fp(x); a++; }
            else if (x.Modified > l.Modified) { l.Title = x.Title; l.Date = x.Date; l.Kind = x.Kind; l.Pinned = x.Pinned; l.Modified = x.Modified; _fp["d:" + l.Id] = Fp(l); u++; }
        }
        if (a + u + r > 0) Save();
        return (a, u, r);
    }

    public void Save()
    {
        Track();
        SaveFile();
    }

    void SaveFile()
    {
        _ver++;
        lock (_lock)
        {
            try
            {
                var json = JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true });
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                if (File.Exists(_path))
                {
                    File.Copy(_path, _path + ".bak", true);
                    // 하루 한 번: 그날 처음 바꾸기 전 상태를 따로 보관 (14일)
                    var today = Path.Combine(BackupDir, $"planner-{DateTime.Now:yyyyMMdd}.json");
                    if (!File.Exists(today))
                    {
                        Directory.CreateDirectory(BackupDir);
                        File.Copy(_path, today);
                        foreach (var old in Directory.GetFiles(BackupDir, "planner-*.json").OrderByDescending(f => f).Skip(14)) File.Delete(old);
                    }
                }
                File.Move(tmp, _path, true);
            }
            catch (Exception ex) { Log.Warn("일정 저장 실패: " + ex.Message); }
        }
        Changed?.Invoke();
    }

    // ------------------------------------------------------------ 읽기

    public static string Key(DateTime d) => d.ToString("yyyy-MM-dd");

    /// <summary>보이는 일정만 (숨긴 분류·숨긴 일정 빼고)</summary>
    public bool Visible(PlanItem i) => !i.Hidden && !(H?.S?.PlanHiddenKinds?.Contains(i.Kind) ?? false);
    public IEnumerable<PlanItem> Shown => Data.Items.Where(Visible);

    /// <summary>그날 일정 전부 (숨긴 것 포함, 하루 편집 칸용)</summary>
    public List<PlanItem> AllOn(DateTime d) => Data.Items.Where(i => i.Date.Date == d.Date)
        .OrderBy(i => !Visible(i)).ThenBy(i => i.Done).ThenBy(i => i.HasTime ? i.Due : DateTime.MaxValue).ThenByDescending(i => i.Priority).ToList();

    // 날짜별 묶음 (달력은 한 번 그릴 때 42칸 × 모든 일정을 훑었음 → 저장·설정이 바뀔 때만 다시 만듦)
    Dictionary<DateTime, List<PlanItem>> _byDay;
    int _ver, _byDayVer = -1;
    string _byDayHidden = "";

    Dictionary<DateTime, List<PlanItem>> ByDay()
    {
        var hidden = string.Join(",", H?.S?.PlanHiddenKinds ?? new());
        if (_byDay == null || _byDayVer != _ver || _byDayHidden != hidden)
        {
            _byDay = Shown.GroupBy(i => i.Date.Date).ToDictionary(g => g.Key, g => g
                .OrderBy(i => i.Done).ThenBy(i => i.HasTime ? i.Due : DateTime.MaxValue).ThenByDescending(i => i.Priority).ToList());
            _byDayVer = _ver; _byDayHidden = hidden;
        }
        return _byDay;
    }

    public List<PlanItem> On(DateTime d) => ByDay().TryGetValue(d.Date, out var l) ? l : new List<PlanItem>();

    /// <summary>그날 보이는 일정에 메모가 있는지 (달력 ✎ 표시)</summary>
    public bool HasNotes(DateTime d) => On(d).Any(i => i.Note.Length > 0);

    public List<PlanItem> Overdue => Shown.Where(i => !i.Done && i.Due < DateTime.Now).ToList();

    // ------------------------------------------------------------ 바꾸기

    public void Add(PlanItem i) { Data.Items.Add(i); Save(); Log.Act($"일정 추가: {i.Date:M'/'d} {i.Title}"); }
    public void Remove(PlanItem i)
    {
        // 가져온 일정을 지우면 다음 동기화 때 다시 생기지 않게 기억
        if (i.Source.Length > 0 && (Data.Subs.FirstOrDefault(s => s.Id == i.Source) ?? (i.Source == CalDavSync.RepeatSource ? CalDavSync.Current?.RepeatSub : null)) is CalSub sub)
            sub.Ignored.Add(i.Uid + "|" + Key(i.Date));
        else ToTrash(i, "이 PC");
        Data.Items.Remove(i);
        Save();
    }

    void ToTrash(PlanItem i, string why)
    {
        Data.Trash ??= new();
        Data.Trash.RemoveAll(t => t.Item == null || t.Item.Id == i.Id || t.At < DateTime.Now.AddDays(-30));
        Data.Trash.Add(new PlanTrash { Item = i, At = DateTime.Now, Why = why });
        if (Data.Trash.Count > 300) Data.Trash.RemoveRange(0, Data.Trash.Count - 300);
    }

    /// <summary>보관함 (최근 지운 순, 30일 안)</summary>
    public List<PlanTrash> TrashList() => (Data.Trash ?? new()).Where(t => t.Item != null && t.At >= DateTime.Now.AddDays(-30)).OrderByDescending(t => t.At).ToList();

    /// <summary>되살리기: 새 이름표(Id)로 다시 넣어서 다른 PC·네이버 캘린더에도 새 일정으로 올라가게 함</summary>
    public PlanItem Restore(PlanTrash t)
    {
        Data.Trash.Remove(t);
        var x = t.Item;
        x.Id = Guid.NewGuid().ToString("N");
        x.Modified = DateTime.UtcNow;
        x.Alarmed = x.AlarmAt <= DateTime.Now; x.SnoozeUntil = null;
        Data.Items.Add(x);
        Save();
        return x;
    }

    public void EmptyTrash() { Data.Trash?.Clear(); Save(); }

    static string BackupDir => Path.Combine(AppInfo.DataDir, "planner-backup");

    // ------------------------------------------------------------ 메모 그림

    public static string ImageDir => Path.Combine(AppInfo.DataDir, "plan-images");
    public static string ImagePath(string name) => Path.Combine(ImageDir, Path.GetFileName(name ?? ""));

    /// <summary>그림 파일(png·jpg·bmp·gif)을 메모 그림 폴더로 복사. 새 이름</summary>
    public static string StoreImageFile(string src)
    {
        Directory.CreateDirectory(ImageDir);
        var ext = Path.GetExtension(src).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp")) throw new Exception("그림 파일(png·jpg·bmp·gif)만 넣을 수 있습니다.");
        var name = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..8]}{(ext == ".jpeg" ? ".jpg" : ext)}";
        File.Copy(src, ImagePath(name));
        return name;
    }

    /// <summary>전각(넓은) 영문·숫자·기호·공백을 보통 글자로 (한글 입력기 '전각' 상태로 쓴 'Ｐ１　라인' → 'P1 라인')</summary>
    public static string Half(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        bool any = false;
        foreach (var c in s) if (c == '\u3000' || c is >= '\uFF01' and <= '\uFF5E') { any = true; break; }
        if (!any) return s;
        var a = s.ToCharArray();
        for (int k = 0; k < a.Length; k++)
            a[k] = a[k] == '\u3000' ? ' ' : a[k] is >= '\uFF01' and <= '\uFF5E' ? (char)(a[k] - 0xFEE0) : a[k];
        return new string(a);
    }

    /// <summary>저장된 일정의 전각 글자를 한 번에 고침. 고친 개수</summary>
    public int FixWideChars()
    {
        int n = 0;
        foreach (var i in Data.Items.Where(i => i.Source.Length == 0))
        {
            var t = Half(i.Title); var no = Half(i.Note);
            bool ch = t != i.Title || no != i.Note;
            foreach (var c in i.Checks ?? new()) { var x = Half(c.Text); if (x != c.Text) { c.Text = x; ch = true; } }
            if (ch) { i.Title = t; i.Note = no; n++; }
        }
        foreach (var d in Data.DDays) { var t = Half(d.Title); if (t != d.Title) { d.Title = t; n++; } }
        if (n > 0) { Save(); Log.Act($"넓게 보이던 글자(전각) 고침: 일정 {n}개"); }
        return n;
    }
    sealed class ItemsDoc { public List<PlanItem> Items { get; set; } = new(); }

    /// <summary>
    /// 잃어버린 일정 찾기: 보관함, 저장 파일의 이전 판(.bak·하루 보관본), 공유 폴더 파일, 기록 파일('일정 추가' 줄)에서
    /// 지금 달력에 없는 일정을 모음. 제목+날짜가 같은 일정이 이미 있으면 뺌
    /// </summary>
    public List<(PlanItem item, string from)> FindLost(string syncFolder = null)
    {
        var have = new HashSet<string>(Data.Items.Select(i => i.Title.Trim() + "|" + i.Date.Date.ToString("yyyyMMdd")));
        var ids = new HashSet<string>(Data.Items.Select(i => i.Id));
        var found = new Dictionary<string, (PlanItem item, string from)>();
        void Take(PlanItem i, string from)
        {
            if (i == null || i.Source.Length > 0 || string.IsNullOrWhiteSpace(i.Title)) return;
            var key = i.Title.Trim() + "|" + i.Date.Date.ToString("yyyyMMdd");
            if (ids.Contains(i.Id) || have.Contains(key)) return;
            if (found.TryGetValue(key, out var f) && f.from != "기록 파일") return; // 앞에 찾은 것(더 자세한 것) 우선
            found[key] = (i, from);
        }
        foreach (var t in TrashList()) Take(t.Item, "지운 일정 보관함");
        var files = new List<(string path, string from)> { (_path + ".bak", "저장 파일 이전 판") };
        try { if (Directory.Exists(BackupDir)) files.AddRange(Directory.GetFiles(BackupDir, "planner-*.json").OrderByDescending(f => f).Select(f => (f, $"하루 보관본 {Path.GetFileNameWithoutExtension(f)[8..]}"))); } catch { }
        try { if (!string.IsNullOrEmpty(syncFolder) && Directory.Exists(syncFolder)) files.AddRange(Directory.GetFiles(syncFolder, "PcCare_일정*.json").Select(f => (f, "공유 폴더 " + Path.GetFileName(f)))); } catch { }
        foreach (var (path, from) in files)
        {
            try
            {
                if (!File.Exists(path)) continue;
                var doc = JsonSerializer.Deserialize<ItemsDoc>(File.ReadAllText(path));
                foreach (var i in doc?.Items ?? new()) Take(i, from);
            }
            catch { }
        }
        // 기록 파일: "일정 추가: 11-29 제목" (날짜 구분 기호는 Windows 설정에 따라 - / . )
        try
        {
            var rx = new Regex(@"일정 추가: (\d{1,2})\s*[-/.]\s*(\d{1,2})\.?\s+(.+)$");
            foreach (var f in Directory.Exists(AppInfo.LogDir) ? Directory.GetFiles(AppInfo.LogDir, "*.log") : Array.Empty<string>())
            {
                if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var logDay)) continue;
                foreach (var line in File.ReadLines(f))
                {
                    var m = rx.Match(line);
                    if (!m.Success) continue;
                    int mo = int.Parse(m.Groups[1].Value), d = int.Parse(m.Groups[2].Value);
                    if (mo < 1 || mo > 12 || d < 1 || d > DateTime.DaysInMonth(logDay.Year, mo)) continue;
                    var date = new DateTime(logDay.Year, mo, d);
                    if (date < logDay.AddMonths(-6)) date = date.AddYears(1); // 12월에 1월 일정을 적은 경우
                    Take(new PlanItem { Title = m.Groups[3].Value.Trim(), Date = date, Priority = 1, Created = logDay }, "기록 파일");
                }
            }
        }
        catch { }
        return found.Values.OrderBy(x => x.item.Date).ThenBy(x => x.item.Time).ToList();
    }

    /// <summary>찾은 일정 되살리기: 새 이름표로 넣어서 다른 PC·서버에 새 일정으로 올라가게 함</summary>
    public int RestoreFound(IEnumerable<PlanItem> items)
    {
        int n = 0;
        foreach (var x in items)
        {
            Data.Trash?.RemoveAll(t => t.Item == x);
            x.Id = Guid.NewGuid().ToString("N"); x.Uid = ""; x.Source = "";
            x.Modified = DateTime.UtcNow; x.Checks ??= new(); x.Note ??= ""; x.Time ??= ""; x.Category ??= "";
            x.Alarmed = x.AlarmAt <= DateTime.Now; x.SnoozeUntil = null;
            Data.Items.Add(x); n++;
        }
        if (n > 0) { Save(); Log.Act($"잃어버린 일정 {n}개 되살림"); }
        return n;
    }

    public string SourceName(PlanItem i) => i.Source.Length == 0 ? "" : i.Source == CalDavSync.RepeatSource ? "네이버 캘린더 (반복 일정)" : Data.Subs.FirstOrDefault(s => s.Id == i.Source)?.Name ?? "가져온 달력";
    public void Update(PlanItem i) { Save(); } // 알람 다시 울릴지는 고친 쪽에서 정함 (알람 시간이 바뀐 경우만)

    public void SetDone(PlanItem i, bool done)
    {
        if (i.Done == done) return;
        i.Done = done; i.DoneAt = done ? DateTime.Now : null;
        // 반복 일정: 끝내면 다음 날짜에 새로 하나
        if (done && i.Repeat is "daily" or "weekly" or "monthly")
        {
            var next = i.Repeat switch { "daily" => i.Date.AddDays(1), "weekly" => i.Date.AddDays(7), _ => i.Date.AddMonths(1) };
            var n = NextOf(i, next);
            if (!Data.Items.Any(x => x.Id == n.Id || (x.Title == i.Title && x.Date.Date == next.Date && x.Repeat == i.Repeat)) && !Data.Deleted.ContainsKey(n.Id))
                Data.Items.Add(n);
        }
        Save();
    }

    // ------------------------------------------------------------ 집계 · 추천

    public (int todayLeft, int todayDone, int overdue, int weekLeft, int weekDone, int monthDone, int monthAll) Stats()
    {
        var t = DateTime.Today;
        var ws = t.AddDays(-(int)t.DayOfWeek);       // 이번 주 (일~토)
        var items = Shown.ToList();
        var today = items.Where(i => i.Date.Date == t).ToList();
        var week = items.Where(i => i.Date.Date >= ws && i.Date.Date < ws.AddDays(7)).ToList();
        var month = items.Where(i => i.Date.Year == t.Year && i.Date.Month == t.Month).ToList();
        return (today.Count(i => !i.Done), today.Count(i => i.Done), Overdue.Count,
                week.Count(i => !i.Done), week.Count(i => i.Done), month.Count(i => i.Done), month.Count);
    }

    /// <summary>
    /// 안 끝낸 일 중 먼저 할 순서 (이유와 함께).
    /// ① 해야 하는 날짜가 빠른 것부터 (밀린 일이 맨 앞) ② 같은 날이면 중요도 높은 것 ③ 그다음 시간이 이른 것
    /// ④ '준비·챙기기·예약·사전·미리'가 들어간 일정이 다른 일정과 같은 낱말(예: JNTG, 출장)을 쓰면 그 일정의 준비로 보고 항상 본 일정보다 앞에
    /// </summary>
    public List<PlanPick> Recommend(int max = 7)
    {
        var now = DateTime.Now;
        var picks = new List<PlanPick>();
        foreach (var i in Shown.Where(x => !x.Done && x.Date.Date <= DateTime.Today.AddDays(30)))
        {
            double hours = (i.Due - now).TotalHours;
            string when;
            if (hours < 0) { double days = Math.Ceiling(-hours / 24); when = days <= 1 && i.Date.Date == DateTime.Today ? $"{i.Time} 지남" : $"{(int)days}일 밀림"; }
            else if (hours <= 3) when = $"{(hours < 1 ? $"{(int)(hours * 60)}분" : $"{hours:0.#}시간")} 남음";
            else if (i.Date.Date == DateTime.Today) when = i.HasTime ? $"오늘 {i.Time}" : "오늘까지";
            else if (i.Date.Date == DateTime.Today.AddDays(1)) when = "내일" + (i.HasTime ? " " + i.Time : "");
            else if (hours <= 72) when = $"{i.Date:M'/'d}({"일월화수목금토"[(int)i.Date.DayOfWeek]})" + (i.HasTime ? " " + i.Time : "");
            else when = $"{(i.Date.Date - DateTime.Today).Days}일 뒤 ({i.Date:M'/'d})";
            bool urgent = hours <= 24, important = i.Priority >= 2;
            var group = hours < 0 ? "밀린 일" : urgent && important ? "지금 바로" : urgent ? "오늘 안에" : important ? "계획 세워 미리" : "시간 날 때";
            picks.Add(new PlanPick { Item = i, Group = group, Why = $"{when} · 중요도 {i.PriorityName}" });
        }
        // 날짜 → 중요도 → 시간
        var ordered = picks.OrderBy(p => p.Item.Due < now ? DateTime.MinValue.Date : p.Item.Date.Date)
                           .ThenBy(p => p.Item.Due < now ? p.Item.Due : DateTime.MinValue)
                           .ThenByDescending(p => p.Item.Priority)
                           .ThenBy(p => p.Item.Due).ToList();

        // 준비 일정은 본 일정 앞으로
        foreach (var prep in ordered.Where(p => IsPrep(p.Item.Title)).ToList())
        {
            var main = ordered.Where(m => m != prep && !IsPrep(m.Item.Title) && SharesTopic(prep.Item.Title, m.Item.Title))
                              .OrderBy(m => Math.Abs((m.Item.Date - prep.Item.Date).TotalDays)).FirstOrDefault();
            if (main == null) continue;
            prep.Why += $" · '{Short(main.Item.Title)}'({main.Item.Date:M'/'d}) 전에 할 일";
            if (prep.Item.Date.Date > main.Item.Date.Date) prep.Why += " · ⚠ 준비 날짜가 본 일정보다 늦음 (날짜 확인)";
            if (prep.Group is "시간 날 때" or "계획 세워 미리" && (main.Item.Date.Date - DateTime.Today).TotalDays <= 2) prep.Group = "오늘 안에"; // 본 일정이 코앞이면 준비도 급함
            int pi = ordered.IndexOf(prep), mi = ordered.IndexOf(main);
            if (pi > mi) { ordered.RemoveAt(pi); ordered.Insert(mi, prep); }
        }
        for (int k = 0; k < ordered.Count; k++) ordered[k].Score = ordered.Count - k;
        return ordered.Take(max).ToList();
    }

    static string Short(string s) => s.Length > 14 ? s[..14] + "…" : s;

    static readonly string[] PrepWords = { "준비", "챙기", "챙길", "예약", "사전", "미리", "짐 싸", "짐싸", "예매", "준비물" };
    static readonly HashSet<string> NotTopic = new(StringComparer.OrdinalIgnoreCase)
    { "준비", "전", "후", "다음날", "내일", "오늘", "하기", "가기", "할", "일", "것", "및", "그리고", "챙기기", "예약", "사전", "미리", "확인", "1박", "2일", "3일", "2박" };

    static bool IsPrep(string title) => PrepWords.Any(w => title.Contains(w, StringComparison.OrdinalIgnoreCase)) || System.Text.RegularExpressions.Regex.IsMatch(title, @"\S+\s*전\s*(준비|에|할)");

    /// <summary>두 일정이 같은 일(낱말)을 다루는지: 2글자 이상 낱말이 하나라도 겹치면 (조사 '갈·에·을' 등은 떼고 비교)</summary>
    static bool SharesTopic(string a, string b)
    {
        static HashSet<string> Words(string s) => System.Text.RegularExpressions.Regex.Split(s, @"[^\p{L}\p{Nd}]+")
            .Where(w => w.Length >= 2).Select(w => w.TrimEnd('갈', '에', '을', '를', '이', '가', '은', '는', '의', '로')).Where(w => w.Length >= 2 && !NotTopic.Contains(w)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wa = Words(a); var wb = Words(b);
        return wa.Overlaps(wb);
    }

    // ------------------------------------------------------------ 대시보드 목록 (숫자·그래프를 누르면 보여 줄 것)

    static List<PlanItem> Sorted(IEnumerable<PlanItem> l) => l.OrderBy(i => i.Done).ThenBy(i => i.Due).ThenByDescending(i => i.Priority).ToList();
    static DateTime WeekStart => DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);
    public List<PlanItem> TodayOpen() => Sorted(Shown.Where(i => i.Date.Date == DateTime.Today && !i.Done));
    public List<PlanItem> TodayDone() => Sorted(Shown.Where(i => i.Date.Date == DateTime.Today && i.Done));
    public List<PlanItem> OverdueList() => Sorted(Overdue);
    public List<PlanItem> WeekOpen() => Sorted(Shown.Where(i => !i.Done && i.Date.Date >= WeekStart && i.Date.Date < WeekStart.AddDays(7)));
    public List<PlanItem> MonthItems(string which = "")
    {
        var t = DateTime.Today; var now = DateTime.Now;
        var m = Shown.Where(i => i.Date.Year == t.Year && i.Date.Month == t.Month);
        m = which switch
        {
            "done" => m.Where(i => i.Done),
            "over" => m.Where(i => !i.Done && i.Due < now),
            "left" => m.Where(i => !i.Done && i.Due >= now),
            _ => m
        };
        return Sorted(m);
    }
    /// <summary>분류 하나의 일정 (주로 하는 일과 같은 기간: 지난 30일 ~ 앞으로 60일)</summary>
    public List<PlanItem> KindItems(string kind)
    {
        var from = DateTime.Today.AddDays(-30); var to = DateTime.Today.AddDays(60);
        return Sorted(Shown.Where(i => i.Kind == kind && i.Date >= from && i.Date <= to));
    }

    /// <summary>앞으로 30일 안 끝낸 일, 중요도별 개수 (낮음·보통·높음·긴급)</summary>
    public int[] PriorityLeft()
    {
        var r = new int[4]; var to = DateTime.Today.AddDays(30);
        foreach (var i in Shown.Where(i => !i.Done && i.Date.Date <= to)) r[Math.Clamp(i.Priority, 0, 3)]++;
        return r;
    }
    public List<PlanItem> PriorityItems(int p)
    {
        var to = DateTime.Today.AddDays(30);
        return Sorted(Shown.Where(i => !i.Done && i.Date.Date <= to && Math.Clamp(i.Priority, 0, 3) == p));
    }

    /// <summary>지금부터 가장 가까운, 시간이 정해진 안 끝낸 일정</summary>
    public PlanItem NextTimed()
    {
        var now = DateTime.Now;
        return Shown.Where(i => !i.Done && i.HasTime && i.Due >= now).OrderBy(i => i.Due).FirstOrDefault();
    }

    /// <summary>'다음' 줄에서 셀 때의 기준 시각: 시간이 있으면 그 시간, 하루 종일이면 그날 0시</summary>
    public static DateTime StartOf(PlanItem i) => i.HasTime ? i.Due : i.Date.Date;

    /// <summary>아직 남은 일정 (안 끝냄·보이는 것, 가까운 순)</summary>
    public List<PlanItem> Upcoming(int days = 60, int max = 20)
    {
        var now = DateTime.Now; var until = DateTime.Today.AddDays(days + 1);
        return Shown.Where(i => !i.Done && i.Due >= now && i.Date.Date < until).OrderBy(StartOf).ThenBy(i => i.Title).Take(max).ToList();
    }

    /// <summary>고정해 둔 일정. 끝냈거나 지났거나 지워졌으면 null (그럼 자동으로 돌아감)</summary>
    public PlanItem Pinned(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var i = Shown.FirstOrDefault(x => x.Id == id);
        return i != null && !i.Done && i.Due >= DateTime.Now ? i : null;
    }

    /// <summary>지난 7일(오늘 포함) 날짜별 (해야 했던 일, 끝낸 일)</summary>
    public List<(DateTime day, int all, int done)> Past7()
    {
        var r = new List<(DateTime, int, int)>();
        for (int k = 6; k >= 0; k--)
        {
            var d = DateTime.Today.AddDays(-k);
            var l = Shown.Where(i => i.Date.Date == d).ToList();
            r.Add((d, l.Count, l.Count(i => i.Done)));
        }
        return r;
    }
    public List<PlanItem> DayItems(DateTime d) => Sorted(Shown.Where(i => i.Date.Date == d.Date));

    /// <summary>연속 달성: 어제부터 거슬러 올라가며 일정이 있던 날을 모두 끝낸 날이 며칠 이어졌는지 (일정 없는 날은 건너뜀). 오늘도 다 끝냈으면 오늘 포함</summary>
    public int Streak()
    {
        var byDay = Shown.Where(i => i.Date.Date <= DateTime.Today && i.Date.Date > DateTime.Today.AddDays(-366))
            .GroupBy(i => i.Date.Date).ToDictionary(g => g.Key, g => g.All(i => i.Done));
        int n = 0;
        if (byDay.TryGetValue(DateTime.Today, out var t) && t) n++;
        for (var d = DateTime.Today.AddDays(-1); d > DateTime.Today.AddDays(-366); d = d.AddDays(-1))
        {
            if (!byDay.TryGetValue(d, out var ok)) continue;
            if (!ok) break;
            n++;
        }
        return n;
    }

    // ------------------------------------------------------------ 한 줄 입력

    static readonly string Wd = "일월화수목금토";
    /// <summary>
    /// "내일 3시 치과 30분전 알람", "다음주 화 출장 중요", "12/5 오후 2시반 회의" → 날짜·시간·알람·중요도와 제목.
    /// 시간에 오전/오후가 없으면 1~7시는 오후로 봄. 못 읽은 부분은 제목으로 남김
    /// </summary>
    public static QuickParse Parse(string text, DateTime baseDay)
    {
        var r = new QuickParse();
        var s = " " + (text ?? "").Trim() + " ";
        var today = DateTime.Today;
        string Cut(System.Text.RegularExpressions.Match m) { s = s.Remove(m.Index, m.Length).Insert(m.Index, " "); return m.Value; }
        System.Text.RegularExpressions.Match M(string pat) => System.Text.RegularExpressions.Regex.Match(s, pat);

        // ① 알람 (시간보다 먼저: "1시간 전"이 시간으로 읽히지 않게)
        var m = M(@"(?<=\s)(\d{1,3})\s*분\s*전(\s*(알람|알림))?(?=\s)");
        if (m.Success) { r.AlarmBefore = int.Parse(m.Groups[1].Value); Cut(m); }
        else if ((m = M(@"(?<=\s)(\d{1,2})\s*시간\s*전(\s*(알람|알림))?(?=\s)")).Success) { r.AlarmBefore = int.Parse(m.Groups[1].Value) * 60; Cut(m); }
        else if ((m = M(@"(?<=\s)하루\s*전(\s*(알람|알림))?(?=\s)")).Success) { r.AlarmBefore = 1440; Cut(m); }
        else if ((m = M(@"(?<=\s)정각(\s*(알람|알림))?(?=\s)")).Success) { r.AlarmBefore = 0; Cut(m); }
        else if ((m = M(@"(?<=\s)(알람|알림)(?=\s)")).Success) { r.AlarmBefore = 10; Cut(m); }

        // ② 중요도
        if ((m = M(@"(?<=\s)(긴급|급함|아주\s*중요)(?=\s)")).Success) { r.Priority = 3; Cut(m); }
        else if ((m = M(@"(?<=\s)(중요|중요함|!+)(?=\s)")).Success) { r.Priority = 2; Cut(m); }
        else if ((m = M(@"(?<=\s)(천천히|나중에|낮음)(?=\s)")).Success) { r.Priority = 0; Cut(m); }

        // ③ 날짜
        DateTime NextWd(int wd, bool nextWeek, bool thisWeek)
        {
            var ws = today.AddDays(-(int)today.DayOfWeek); // 이번 주 일요일
            if (nextWeek) return ws.AddDays(7 + wd);
            if (thisWeek) return ws.AddDays(wd);
            int add = (wd - (int)today.DayOfWeek + 7) % 7;
            return today.AddDays(add);
        }
        if ((m = M(@"(?<=\s)(오늘|금일)(?=\s)")).Success) { r.Date = today; Cut(m); }
        else if ((m = M(@"(?<=\s)(내일|낼)(?=\s)")).Success) { r.Date = today.AddDays(1); Cut(m); }
        else if ((m = M(@"(?<=\s)모레(?=\s)")).Success) { r.Date = today.AddDays(2); Cut(m); }
        else if ((m = M(@"(?<=\s)글피(?=\s)")).Success) { r.Date = today.AddDays(3); Cut(m); }
        else if ((m = M(@"(?<=\s)(\d{1,3})\s*일\s*(뒤|후)(?=\s)")).Success) { r.Date = today.AddDays(int.Parse(m.Groups[1].Value)); Cut(m); }
        else if ((m = M(@"(?<=\s)(다음\s*주|담주|이번\s*주)?\s*([일월화수목금토])(요일)?(?=\s)")).Success && (m.Groups[1].Success || m.Groups[3].Success)) // "월" 한 글자만 있으면 요일로 보지 않음 (월세·화요 같은 낱말 보호)
        {
            var w = m.Groups[1].Value.Replace(" ", "");
            r.Date = NextWd(Wd.IndexOf(m.Groups[2].Value[0]), w is "다음주" or "담주", w == "이번주");
            Cut(m);
        }
        else if ((m = M(@"(?<=\s)(\d{4})[-./](\d{1,2})[-./](\d{1,2})(?=\s)")).Success)
        { try { r.Date = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)); Cut(m); } catch { } }
        else if ((m = M(@"(?<=\s)(\d{1,2})\s*월\s*(\d{1,2})\s*일(?=\s)")).Success || (m = M(@"(?<=\s)(\d{1,2})[/.](\d{1,2})(?=\s)")).Success)
        {
            try
            {
                var d = new DateTime(today.Year, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
                if (d < today.AddDays(-30)) d = d.AddYears(1); // 지난 달이면 내년
                r.Date = d; Cut(m);
            }
            catch { }
        }
        else if (!s.Contains('박') && (m = M(@"(?<=\s)(다음\s*달\s*)?(\d{1,2})\s*일(?=\s)")).Success)
        {
            try
            {
                int day = int.Parse(m.Groups[2].Value);
                var mon = new DateTime(today.Year, today.Month, 1);
                if (m.Groups[1].Success || day < today.Day) mon = mon.AddMonths(1);
                r.Date = new DateTime(mon.Year, mon.Month, day); Cut(m);
            }
            catch { }
        }

        // ④ 시간
        m = M(@"(?<=\s)(오전|오후|아침|저녁|밤|낮|새벽)?\s*(\d{1,2})\s*시(?!간)\s*(반|(\d{1,2})\s*분)?(?=\s)");
        var m2 = M(@"(?<=\s)(오전|오후)?\s*(\d{1,2}):(\d{2})(?=\s)");
        if (m.Success || m2.Success)
        {
            var mm = m.Success ? m : m2;
            string ap = mm.Groups[1].Value;
            int h = int.Parse(mm.Groups[2].Value);
            int min = m.Success ? (mm.Groups[3].Value == "반" ? 30 : mm.Groups[4].Success ? int.Parse(mm.Groups[4].Value) : 0) : int.Parse(mm.Groups[3].Value);
            if (ap is "오후" or "저녁" or "밤" or "낮") { if (h < 12) h += 12; if (ap == "낮" && h > 15) h -= 12; }
            else if (ap is "오전" or "아침" or "새벽") { if (h == 12) h = 0; }
            else if (m.Success && h >= 1 && h <= 7) h += 12; // "3시" = 오후 3시
            if (h is >= 0 and < 24 && min is >= 0 and < 60) { r.Time = $"{h:00}:{min:00}"; Cut(mm); }
        }

        var title = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        r.Title = title.Length > 0 ? title : (text ?? "").Trim();
        if (r.Date == null && r.Time == null && r.AlarmBefore == null && r.Priority == null) r.Title = (text ?? "").Trim();
        return r;
    }

    // ------------------------------------------------------------ 체크리스트 템플릿

    public static readonly PlanTemplate[] DefaultTemplates =
    {
        new() { Name = "출장 준비", Items = { "교통편 예약", "숙소 예약", "일정·주소 확인", "노트북·서류 챙기기", "충전기 챙기기", "짐 싸기" } },
        new() { Name = "여행 준비", Items = { "숙소 예약", "교통편 예약", "신분증·여권 확인", "짐 싸기", "충전기·보조배터리", "집 문단속·가스 확인" } },
        new() { Name = "시험 준비", Items = { "시험 범위 정리", "요약 노트", "기출·연습 문제", "준비물(신분증·필기구·계산기)", "시험장 위치·시간 확인" } },
        new() { Name = "회의 준비", Items = { "안건 정리", "자료 만들기", "참석자에게 알림", "회의실·화상회의 링크 확인" } },
        new() { Name = "이사 준비", Items = { "이사 업체 예약", "전입 신고", "공과금 정산", "인터넷 이전 신청", "주소 변경(은행·택배)" } },
    };

    /// <summary>체크를 바꾼 뒤: 다 끝내면 일정도 완료, 하나라도 풀면 완료 해제</summary>
    public void CheckChanged(PlanItem i)
    {
        if (i.Checks.Count > 0 && i.Checks.All(c => c.Done) && !i.Done) { SetDone(i, true); return; }
        if (i.Done && i.Checks.Any(c => !c.Done) && !i.AutoDone) { SetDone(i, false); return; }
        Save();
    }

    /// <summary>대시보드 한 줄 조언</summary>
    public string Advice()
    {
        var s = Stats();
        var top = Recommend(1).FirstOrDefault();
        if (s.overdue > 0) return $"밀린 일이 {s.overdue}개 있습니다. '{top?.Item.Title}' 부터 끝내거나 날짜를 다시 잡으세요.";
        if (top == null) return Data.Items.Count == 0 ? "날짜를 눌러 첫 일정을 적어 보세요." : "남은 일이 없습니다. 잘하셨어요!";
        if (top.Group == "지금 바로") return $"지금은 '{top.Item.Title}' ({top.Why}) 부터 하세요.";
        if (s.todayLeft == 0) return $"오늘 할 일은 끝났습니다. 다음은 '{top.Item.Title}' ({top.Why}).";
        return $"오늘 남은 일 {s.todayLeft}개. 먼저 '{top.Item.Title}' ({top.Why}).";
    }

    // ------------------------------------------------------------ 알람

    public void Start()
    {
        try { FixWideChars(); } catch (Exception ex) { Log.Warn("전각 글자 고치기: " + ex.Message); }
        _timer?.Dispose();
        // 일정 목록은 화면 쪽(UI 스레드)에서만 바꾸도록: 확인도 UI 스레드에서 (동시에 고치다 꺼지는 일 방지)
        _timer = new System.Threading.Timer(_ =>
        {
            if (H?.Ui != null) H.Ui.Post(__ => SafeCheck(), null); else SafeCheck();
        }, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20));
    }

    public void Stop() { _timer?.Dispose(); _timer = null; }

    /// <summary>날짜가 지난 안 끝낸 일정을 자동으로 완료 (설정에서 켠 경우). 반복 일정은 다음 날짜가 생김</summary>
    public int AutoComplete()
    {
        if (H?.S == null) return 0;
        bool def = H.S.PlanAutoDone;
        var old = Data.Items.Where(i => !i.Done && i.Date.Date < DateTime.Today && (i.AutoMode == "on" || (i.AutoMode == "" && def))).ToList();
        if (old.Count == 0) return 0;
        foreach (var i in old)
        {
            i.AutoDone = true;
            i.Done = true; i.DoneAt = i.Due;
            if (i.Repeat is "daily" or "weekly" or "monthly")
            {
                var next = i.Date;
                do next = i.Repeat switch { "daily" => next.AddDays(1), "weekly" => next.AddDays(7), _ => next.AddMonths(1) }; while (next < DateTime.Today);
                var n = NextOf(i, next);
                if (!Data.Items.Any(x => x.Id == n.Id || (x.Title == i.Title && x.Date.Date == next.Date && x.Repeat == i.Repeat)) && !Data.Deleted.ContainsKey(n.Id))
                    Data.Items.Add(n);
            }
        }
        Save();
        Log.Act($"지난 일정 {old.Count}개 자동 완료");
        return old.Count;
    }

    /// <summary>일괄 설정: 모든 일정(또는 안 끝낸 일정)의 자동 완료 방식을 한 번에</summary>
    public int SetAutoModeAll(string mode, bool onlyOpen)
    {
        int n = 0;
        foreach (var i in Data.Items.Where(x => !onlyOpen || !x.Done)) { i.AutoMode = mode; n++; }
        Save();
        if (mode != "off") AutoComplete();
        return n;
    }

    DateTime _lastAuto;

    void SafeCheck() { try { Check(); } catch (Exception ex) { Log.Warn("일정 확인: " + ex.Message); } }

    void Check()
    {
        var now = DateTime.Now;
        if (now - _lastAuto > TimeSpan.FromMinutes(10) || now.Date != _lastAuto.Date) { _lastAuto = now; try { AutoComplete(); } catch { } }
        List<PlanItem> due;
        lock (_lock)
            due = Shown.Where(i => i.Alarm && !i.Done && !i.Alarmed &&
                (i.SnoozeUntil is DateTime sn ? sn <= now : i.AlarmAt <= now) &&
                (i.SnoozeUntil != null || i.AlarmAt > now.AddHours(-12))).ToList();   // 너무 오래 지난 건 울리지 않음 (PC 를 껐다 켠 경우)
        if (due.Count == 0) return;
        foreach (var i in due) { i.Alarmed = true; i.SnoozeUntil = null; }
        Save();
        foreach (var i in due) { try { AlarmDue?.Invoke(i); } catch (Exception ex) { Log.Warn("알람: " + ex.Message); } }
    }

    public void Snooze(PlanItem i, int minutes)
    {
        i.Alarmed = false;
        i.SnoozeUntil = DateTime.Now.AddMinutes(minutes);
        Save();
    }

    // ------------------------------------------------------------ 디데이

    public void AddDDay(DDay d) { Data.DDays.Add(d); Save(); Log.Act($"디데이 추가: {d.Title} {d.Date:yyyy-MM-dd}"); }
    public void RemoveDDay(DDay d) { Data.DDays.Remove(d); Save(); }

    /// <summary>가까운 순서 (보이기로 한 것만)</summary>
    public List<DDay> PinnedDDays() => Data.DDays.Where(d => d.Pinned).OrderBy(d => Math.Abs((d.Next - DateTime.Today).Days)).ToList();

    public static (string badge, string info, DateTime next) DDayBadge(DDay d)
    {
        var today = DateTime.Today;
        var date = d.Date.Date;
        switch (d.Kind)
        {
            case "since":
            {
                int n = (today - date).Days + 1; // 그날을 1일째로 (보통 쓰는 방식)
                if (n < 1) { int left = (date - today).Days; return ($"D-{left}", $"{date:yyyy.M.d} 부터 셈", date); }
                // 다음 기념: 100일 단위 또는 주년 중 가까운 것
                int next100 = (n + 99) / 100 * 100;   // 오늘이 100일째면 오늘
                var d100 = date.AddDays(next100 - 1);
                int years = today.Year - date.Year + (new DateTime(today.Year, date.Month, Math.Min(date.Day, DateTime.DaysInMonth(today.Year, date.Month))) >= today ? 0 : 1);
                if (years < 1) years = 1;
                var dy = date.AddYears(years);
                if (dy < today) dy = date.AddYears(++years);
                var (label, when) = d100 <= dy ? ($"{next100}일", d100) : ($"{years}주년", dy);
                int until = (when - today).Days;
                return ($"{n}일째", until == 0 ? $"오늘 {label}! ({date:yyyy.M.d} 부터)" : $"다음 {label} D-{until} ({when:M'/'d}) · {date:yyyy.M.d} 부터", until == 0 ? today : when);
            }
            case "yearly":
            {
                int day = Math.Min(date.Day, DateTime.DaysInMonth(today.Year, date.Month));
                var nx = new DateTime(today.Year, date.Month, day);
                if (nx < today) { int y2 = today.Year + 1; nx = new DateTime(y2, date.Month, Math.Min(date.Day, DateTime.DaysInMonth(y2, date.Month))); }
                int left = (nx - today).Days;
                int count = nx.Year - date.Year;
                return (left == 0 ? "D-DAY" : $"D-{left}", $"매년 {date:M월 d일}" + (count > 0 ? $" · {count}번째" : "") + $" ({nx:yyyy.M.d})", nx);
            }
            default:
            {
                int left = (date - today).Days;
                return (left == 0 ? "D-DAY" : left > 0 ? $"D-{left}" : $"D+{-left}", left >= 0 ? $"{date:yyyy.M.d} ({"일월화수목금토"[(int)date.DayOfWeek]})" : $"{date:yyyy.M.d} · 지남", date);
            }
        }
    }

    /// <summary>이 날짜가 어떤 디데이의 그날인지 (달력 표시용)</summary>
    public List<DDay> DDaysOn(DateTime day) => Data.DDays.Where(d => d.Kind switch
    {
        "yearly" => d.Date.Month == day.Month && d.Date.Day == day.Day && day >= d.Date.Date,
        "since" => day.Date == d.Date.Date || ((day - d.Date.Date).Days + 1) % 100 == 0 && day > d.Date.Date || (day.Month == d.Date.Month && day.Day == d.Date.Day && day.Year > d.Date.Year),
        _ => day.Date == d.Date.Date
    }).ToList();

    // ------------------------------------------------------------ 공휴일 (참고용)

    static readonly Dictionary<string, string> Fixed = new()
    {
        ["01-01"] = "신정", ["03-01"] = "삼일절", ["05-05"] = "어린이날", ["06-06"] = "현충일", ["08-15"] = "광복절",
        ["10-03"] = "개천절", ["10-09"] = "한글날", ["12-25"] = "성탄절"
    };

    static readonly Dictionary<string, string> Lunar = new()
    {
        ["2025-01-28"] = "설날", ["2025-01-29"] = "설날", ["2025-01-30"] = "설날", ["2025-05-05"] = "부처님오신날",
        ["2025-10-05"] = "추석", ["2025-10-06"] = "추석", ["2025-10-07"] = "추석", ["2025-10-08"] = "대체공휴일",
        ["2026-02-16"] = "설날", ["2026-02-17"] = "설날", ["2026-02-18"] = "설날", ["2026-05-24"] = "부처님오신날", ["2026-05-25"] = "대체공휴일",
        ["2026-09-24"] = "추석", ["2026-09-25"] = "추석", ["2026-09-26"] = "추석",
        ["2027-02-06"] = "설날", ["2027-02-07"] = "설날", ["2027-02-08"] = "설날", ["2027-02-09"] = "대체공휴일", ["2027-05-13"] = "부처님오신날",
        ["2027-09-14"] = "추석", ["2027-09-15"] = "추석", ["2027-09-16"] = "추석",
        ["2028-01-26"] = "설날", ["2028-01-27"] = "설날", ["2028-01-28"] = "설날", ["2028-05-02"] = "부처님오신날",
        ["2028-10-02"] = "추석", ["2028-10-03"] = "추석", ["2028-10-04"] = "추석", ["2028-10-05"] = "대체공휴일",
    };

    public static string Holiday(DateTime d) =>
        Lunar.TryGetValue(Key(d), out var l) ? l : Fixed.TryGetValue(d.ToString("MM-dd"), out var f) ? f : null;
}
