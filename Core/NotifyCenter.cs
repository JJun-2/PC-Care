using System.Text.Json;

namespace PcCare.Core;

/// <summary>알림 한 개 (모아 보기용)</summary>
public sealed class NotifyEntry
{
    public DateTime At { get; set; }
    public string Kind { get; set; } = "etc";
    public string Title { get; set; } = "";
    public string Msg { get; set; } = "";
    public string Page { get; set; }
    public bool Warn { get; set; }
    /// <summary>화면 오른쪽 아래에 띄웠는지 (꺼 둔 종류·게임 중 미룬 것은 false)</summary>
    public bool Shown { get; set; }
}

/// <summary>
/// 화면 오른쪽 아래 알림을 종류별로 켜고 끄기 + 모든 알림을 모아 두기 (꺼 둔 종류도 기록은 남김, 최근 500개·60일).
/// 알림 풍선·일정 알람 창·'광고인가요?' 창이 모두 여기를 거침
/// </summary>
public sealed class NotifyCenter
{
    /// <summary>종류: id · 이름 · 설명</summary>
    public static readonly (string id, string name, string desc)[] Kinds =
    {
        ("alarm", "일정 알람", "정한 시간에 뜨는 일정 알림 (알람 창·풍선·소리). 꺼도 알람 메일은 그대로 갑니다."),
        ("planner", "일정·메일 소식", "일정 맞추기 결과, 일정 되살림, 메일 보내기 실패 등"),
        ("health", "PC 건강 경고", "PC 가 뜨거움, 메모리·디스크 부족, 디스크 건강, C 드라이브 곧 가득, PC 점검, 다른 PC 확인 필요"),
        ("clean", "자동 정리 결과", "메모리·용량 자동 정리, 직접 바꾼 설정 유지 안내"),
        ("game", "게임 부스트·작업 모드", "게임이 시작·끝날 때, 작업 모드가 켜질 때"),
        ("update", "업데이트·배포", "새 버전, 자동 업데이트, 드라이버 설치, 배포 결과"),
        ("backup", "예약 백업", "예약 백업 시작·결과"),
        ("ad", "광고 창 물어보기·차단", "'광고인가요?' 작은 창과 광고 차단 결과"),
        ("system", "시스템 안내", "안전 모드, 관리자 모드, 사용 설명서, 바로 가기 실행 결과 등"),
        ("etc", "그 밖의 알림", "위에 들지 않는 알림"),
    };

    public static string NameOf(string kind) => Kinds.FirstOrDefault(k => k.id == kind).name ?? "그 밖의 알림";

    /// <summary>제목·이동할 화면으로 종류 정하기</summary>
    public static string Classify(string title, string page)
    {
        title ??= "";
        bool Has(params string[] w) => w.Any(x => title.Contains(x, StringComparison.Ordinal));
        if (title.StartsWith("⏰") || Has("일정 알림")) return "alarm";
        if (Has("광고")) return "ad";
        if (Has("백업") && !Has("디스크 건강")) return "backup";
        if (Has("게임", "작업 모드")) return "game";
        if (Has("업데이트", "배포", "드라이버", "새 버전")) return "update";
        if (Has("뜨겁", "부족", "건강", "가득", "PC 점검", "사양 변경", "확인 필요")) return "health";
        if (Has("자동 정리", "설정 유지")) return "clean";
        if (Has("일정", "메일", "맞추기", "디데이", "사라진")) return "planner";
        if (page is "planner") return "planner";
        if (page is "disk" or "diagnose" or "spec" or "mypcs" or "pcwatch") return "health";
        if (page is "updates" or "publish") return "update";
        if (Has("안전 모드", "관리자", "사용 설명서", "사본 폴더")) return "system";
        return page == null ? "system" : "etc";
    }

    readonly AppHost H;
    readonly string _path = Path.Combine(AppInfo.DataDir, "notifications.json");
    readonly object _lock = new();
    List<NotifyEntry> _list;
    public event Action Changed;

    public NotifyCenter(AppHost h)
    {
        H = h;
        try { _list = File.Exists(_path) ? JsonSerializer.Deserialize<List<NotifyEntry>>(File.ReadAllText(_path)) ?? new() : new(); }
        catch { _list = new(); }
        Trim();
    }

    /// <summary>이 종류를 화면에 띄울지</summary>
    public bool Allowed(string kind) => !H.S.NotifyAllOff && !(H.S.NotifyOff?.Contains(kind) ?? false);

    public void SetAllowed(string kind, bool on)
    {
        H.S.NotifyOff ??= new();
        if (on) H.S.NotifyOff.Remove(kind); else if (!H.S.NotifyOff.Contains(kind)) H.S.NotifyOff.Add(kind);
        H.Save();
    }

    /// <summary>기록 (shown = 실제로 띄웠는지)</summary>
    public void Record(string kind, string title, string msg, bool warn, string page, bool shown)
    {
        lock (_lock)
        {
            _list.Add(new NotifyEntry { At = DateTime.Now, Kind = kind, Title = title ?? "", Msg = msg ?? "", Page = page, Warn = warn, Shown = shown });
            Unread++;
            Trim();
            Save();
        }
        try { Changed?.Invoke(); } catch { }
    }

    public List<NotifyEntry> Items { get { lock (_lock) return _list.OrderByDescending(x => x.At).ToList(); } }

    public int CountSince(string kind, DateTime since) { lock (_lock) return _list.Count(x => x.Kind == kind && x.At >= since); }

    /// <summary>모아 보기를 연 뒤 새로 온 알림 수 (트레이 메뉴에 표시)</summary>
    public int Unread { get; private set; }

    public void Clear()
    {
        lock (_lock) { _list.Clear(); Save(); }
        Unread = 0;
        try { Changed?.Invoke(); } catch { }
    }

    public void MarkRead() { if (Unread == 0) return; Unread = 0; try { Changed?.Invoke(); } catch { } }

    void Trim()
    {
        var cut = DateTime.Now.AddDays(-60);
        _list.RemoveAll(x => x.At < cut);
        if (_list.Count > 500) _list.RemoveRange(0, _list.Count - 500);
    }

    void Save()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_list));
            File.Move(tmp, _path, true);
        }
        catch (Exception ex) { Log.Warn("알림 기록 저장: " + ex.Message); }
    }
}
