using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>이 PC 가 지난번에 서버와 맞춘 상태 (일정 하나마다)</summary>
public sealed class DavKnown
{
    public string Href { get; set; } = "";
    public string Etag { get; set; } = "";
    /// <summary>지난번 서버 쪽 내용 지문 (서버에서 바뀌었는지 비교)</summary>
    public string RemoteHash { get; set; } = "";
    /// <summary>지난번 이 PC 쪽 내용 지문 (이 PC 에서 바뀌었는지 비교)</summary>
    public string LocalFp { get; set; } = "";
    public string ItemId { get; set; } = "";
    /// <summary>서버 목록에서 실제로 본 적이 있음. 올리기만 하고 못 본 일정은 '서버에서 지워졌다'고 보지 않음 (이 PC 일정을 지우지 않음)</summary>
    public bool Seen { get; set; }
    /// <summary>올렸는데 서버 목록에 안 보여서 다시 올린 횟수</summary>
    public int Tries { get; set; }
}

public sealed class DavState
{
    public string CalUrl { get; set; } = "";
    public Dictionary<string, DavKnown> Known { get; set; } = new();
    /// <summary>서버의 반복 일정(네이버 앱에서 만든 매주 회의 등)을 펼쳐 넣는 칸 (지운 날짜 기억용)</summary>
    public CalSub Repeat { get; set; } = new() { Id = CalDavSync.RepeatSource, Name = "네이버 캘린더 (반복 일정)", Enabled = false };
    /// <summary>이 서버가 받아 주는 일정 글 형식 (0 = 전부, 1 = 기본 칸만, 2 = 기본 칸 + 지역 시간)</summary>
    public int IcsStyle { get; set; }
}

/// <summary>
/// CalDAV 로 일정 맞추기 (네이버 캘린더·애플 iCloud 등).
/// 클라우드 폴더 프로그램 없이 PC Care 가 직접 달력 서버와 주고받음 → 어느 PC 든 같은 계정이면 같은 일정, 휴대폰 네이버 캘린더에도 보임.
/// - 직접 쓴 일정 하나 = 서버 일정 하나 (UID pccare-일정id). 제목·날짜·시간·메모·알람은 보통 칸에,
///   중요도·분류·완료·반복 같은 PC Care 정보는 X-PCCARE-ITEM 칸에 같이 넣음 (끝낸 일정은 제목 앞에 ✔)
/// - 서버에서(휴대폰 등) 고친 제목·날짜·시간·메모는 PC 로 들어옴. 네이버 앱에서 새로 만든 일정도 들어옴
/// - 반복 일정(RRULE)은 펼쳐서 읽기 전용으로 보여 줌
/// - 지난번 상태(지문)를 기억해서 어느 쪽이 바뀌었는지 알아냄. 양쪽이 다 바뀌었으면 나중에 고친 쪽
/// </summary>
public sealed class CalDavSync
{
    public const string RepeatSource = "caldav-repeat";
    public static CalDavSync Current { get; private set; }
    readonly AppHost H;
    readonly string _statePath = Path.Combine(AppInfo.DataDir, "caldav.json");
    DavState _st;
    System.Threading.Timer _timer, _soon;
    bool _busy, _merging;
    public event Action Changed;
    public static readonly List<string> LastLog = new();

    public CalDavSync(AppHost h) { H = h; Current = this; }

    public static readonly (string name, string server, string help)[] Presets =
    {
        ("네이버 캘린더", "https://caldav.calendar.naver.com",
            "아이디 칸: 네이버 아이디 (예: hong123, @naver.com 없이). 비밀번호 칸: 2단계 인증을 쓰면 '애플리케이션 비밀번호'(아래 버튼 → 보안설정 → 2단계 인증 관리 → 애플리케이션 비밀번호 관리 → 직접 입력 'PC Care' → 생성). 메일 알림에 쓰는 앱 비밀번호를 그대로 써도 됩니다."),
        ("애플 iCloud", "https://caldav.icloud.com",
            "아이디 칸: 애플 ID (메일 주소). 비밀번호 칸: appleid.apple.com → 로그인 및 보안 → 앱 암호에서 만든 암호."),
        ("직접 입력", "", "CalDAV 서버 주소를 넣으세요 (Nextcloud·Synology 캘린더 등)."),
    };
    public static string AppPasswordUrl(string server) =>
        server.Contains("icloud", StringComparison.OrdinalIgnoreCase) ? "https://appleid.apple.com/account/manage"
        : "https://nid.naver.com/user2/help/myInfoV2?m=viewSecurity&lang=ko_KR";

    public bool Enabled => H.S.DavOn && H.S.DavCalUrl.Length > 0 && H.S.DavUser.Length > 0 && H.S.DavPassProtected.Length > 0;
    public CalSub RepeatSub => State.Repeat;

    DavState State
    {
        get
        {
            if (_st != null) return _st;
            try { if (File.Exists(_statePath)) _st = JsonSerializer.Deserialize<DavState>(File.ReadAllText(_statePath)); } catch { }
            _st ??= new DavState();
            _st.Known ??= new(); _st.Repeat ??= new() { Id = RepeatSource, Name = "네이버 캘린더 (반복 일정)", Enabled = false };
            return _st;
        }
    }
    void SaveState()
    {
        try
        {
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(State));
            File.Move(tmp, _statePath, true);
        }
        catch (Exception ex) { Log.Warn("CalDAV 상태 저장: " + ex.Message); }
    }

    // ================================================================== 켜고 끄기

    public void Start()
    {
        Stop();
        if (!Enabled) return;
        H.Planner.Changed += OnLocalChanged;
        _timer = new System.Threading.Timer(_ => Kick(), null, TimeSpan.FromSeconds(12), TimeSpan.FromMinutes(5));
    }

    public void Stop()
    {
        H.Planner.Changed -= OnLocalChanged;
        _timer?.Dispose(); _timer = null;
        _soon?.Dispose(); _soon = null;
    }

    void OnLocalChanged()
    {
        if (_merging || !Enabled) return;
        _soon?.Dispose();
        _soon = new System.Threading.Timer(_ => Kick(), null, TimeSpan.FromSeconds(4), Timeout.InfiniteTimeSpan); // 고칠 때마다가 아니라 잠깐 모았다가
    }

    void Kick()
    {
        if (H.QuietNow) return; // 게임·작업 중에는 쉼 (끝나면 5분 안에 맞춤)
        if (H.Ui != null) H.Ui.Post(async _ => { try { await SyncAsync(); } catch (Exception ex) { Log.Warn("CalDAV: " + ex.Message); } }, null);
    }

    /// <summary>끄기: 이 PC 는 더 맞추지 않음. 서버 일정은 그대로 둠. 펼쳐 넣었던 반복 일정은 지움</summary>
    public void TurnOff()
    {
        Stop();
        H.S.DavOn = false; H.Save();
        H.Planner.Data.Items.RemoveAll(i => i.Source == RepeatSource);
        H.Planner.Save();
        SetResult("꺼짐");
    }

    /// <summary>다른 달력으로 바꾸면 지난 상태를 버림 (새 달력과 처음부터 맞춤)</summary>
    public void ResetState(string calUrl)
    {
        _st = new DavState { CalUrl = calUrl };
        H.Planner.Data.Items.RemoveAll(i => i.Source == RepeatSource);
        SaveState();
    }

    string SetResult(string s) { H.S.DavResult = s; H.S.DavLast = DateTime.Now; Changed?.Invoke(); return s; }

    // ================================================================== HTTP

    static void Note(string s) { lock (LastLog) { LastLog.Add($"{DateTime.Now:HH:mm:ss} {s}"); if (LastLog.Count > 120) LastLog.RemoveAt(0); } }

    sealed class Dav : IDisposable
    {
        readonly HttpClient _c;
        public string User;
        readonly string _pass;
        public Dav(string user, string pass)
        {
            User = user; _pass = pass;
            _c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(40) };
            _c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"PcCare/{AppInfo.Version}");
        }
        public void Dispose() => _c.Dispose();

        public async Task<(HttpStatusCode code, string body, string etag, Uri url)> Send(string method, string url, string body = null, string depth = null, string type = "application/xml; charset=utf-8", string ifNoneMatch = null)
        {
            var uri = new Uri(url);
            for (int hop = 0; hop < 6; hop++)
            {
                using var req = new HttpRequestMessage(new HttpMethod(method), uri);
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{User}:{_pass}")));
                if (depth != null) req.Headers.TryAddWithoutValidation("Depth", depth);
                if (ifNoneMatch != null) req.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch); // "*" = 없을 때만 만들기
                if (body != null) req.Content = new StringContent(body, new UTF8Encoding(false), type.Split(';')[0]) { Headers = { ContentType = MediaTypeHeaderValue.Parse(type) } };
                using var res = await _c.SendAsync(req);
                var code = res.StatusCode;
                Note($"{method} {uri.AbsolutePath} → {(int)code}");
                if ((int)code is 301 or 302 or 303 or 307 or 308 && res.Headers.Location != null)
                {
                    uri = res.Headers.Location.IsAbsoluteUri ? res.Headers.Location : new Uri(uri, res.Headers.Location);
                    continue;
                }
                var text = await res.Content.ReadAsStringAsync();
                var etag = res.Headers.ETag?.Tag ?? (res.Headers.TryGetValues("ETag", out var ev) ? ev.FirstOrDefault() : "") ?? "";
                return (code, text, etag, uri);
            }
            throw new Exception("주소가 너무 여러 번 옮겨졌습니다");
        }
    }

    static readonly XNamespace D = "DAV:", C = "urn:ietf:params:xml:ns:caldav";

    static Exception Fail(HttpStatusCode code, string what) => new(code switch
    {
        HttpStatusCode.Unauthorized => "아이디 또는 비밀번호가 맞지 않습니다. 2단계 인증을 쓰면 '애플리케이션 비밀번호'를 넣으세요.",
        HttpStatusCode.Forbidden => "서버가 막았습니다 (권한 없음). 아이디·비밀번호와 달력을 확인하세요.",
        HttpStatusCode.NotFound => "서버에 그 주소가 없습니다. 서버 주소를 확인하세요.",
        _ => $"{what} 실패 (서버 응답 {(int)code})"
    });

    static string Abs(Uri baseUri, string href) => new Uri(baseUri, href.Trim()).ToString();

    /// <summary>로그인해서 달력 목록 찾기 → (이름, 주소). 아이디는 @ 앞만으로도 다시 시도</summary>
    public static async Task<(List<(string name, string url)> cals, string user)> DiscoverAsync(string server, string user, string pass)
    {
        lock (LastLog) LastLog.Clear();
        server = server.Trim();
        if (!server.StartsWith("http", StringComparison.OrdinalIgnoreCase)) server = "https://" + server;
        if (!server.EndsWith("/")) server += "/";
        var tries = new List<string> { user.Trim() };
        if (user.Contains('@')) tries.Add(user.Trim().Split('@')[0]);
        Exception last = null;
        foreach (var u in tries)
        {
            try { return (await DiscoverOnce(server, u, pass), u); }
            catch (Exception ex) { last = ex; if (!ex.Message.StartsWith("아이디 또는")) break; Note($"— 아이디를 '{u}' 로 해서 안 됨"); }
        }
        throw last ?? new Exception("연결 실패");
    }

    static async Task<List<(string, string)>> DiscoverOnce(string server, string user, string pass)
    {
        using var dav = new Dav(user, pass);
        const string pPrincipal = "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:current-user-principal/><d:resourcetype/></d:prop></d:propfind>";
        var r = await dav.Send("PROPFIND", server, pPrincipal, "0");
        if (r.code == HttpStatusCode.NotFound || r.code == HttpStatusCode.MethodNotAllowed)
            r = await dav.Send("PROPFIND", new Uri(new Uri(server), "/.well-known/caldav").ToString(), pPrincipal, "0");
        if ((int)r.code != 207) throw Fail(r.code, "로그인");
        var x = XDocument.Parse(r.body);
        // 넣은 주소가 달력 하나면 그것만
        if (x.Descendants(D + "resourcetype").Any(t => t.Element(C + "calendar") != null))
            return new() { (Path.GetFileName(r.url.AbsolutePath.TrimEnd('/')), r.url.ToString()) };
        var principal = x.Descendants(D + "current-user-principal").Elements(D + "href").FirstOrDefault()?.Value;
        var homeBase = r.url;
        string home = null;
        if (principal != null)
        {
            var pr = await dav.Send("PROPFIND", Abs(r.url, principal),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:prop><c:calendar-home-set/></d:prop></d:propfind>", "0");
            if ((int)pr.code == 207)
            {
                var h = XDocument.Parse(pr.body).Descendants(C + "calendar-home-set").Elements(D + "href").FirstOrDefault()?.Value;
                if (h != null) { home = Abs(pr.url, h); }
            }
        }
        home ??= r.url.ToString();
        var lr = await dav.Send("PROPFIND", home,
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:prop><d:resourcetype/><d:displayname/><c:supported-calendar-component-set/></d:prop></d:propfind>", "1");
        if ((int)lr.code != 207) throw Fail(lr.code, "달력 목록");
        var list = new List<(string, string)>();
        foreach (var resp in XDocument.Parse(lr.body).Descendants(D + "response"))
        {
            var props = resp.Descendants(D + "prop").ToList();
            if (!props.Any(p => p.Element(D + "resourcetype")?.Element(C + "calendar") != null)) continue;
            var comps = props.SelectMany(p => p.Descendants(C + "comp")).Select(c => (string)c.Attribute("name")).ToList();
            if (comps.Count > 0 && !comps.Contains("VEVENT")) continue; // 할 일 전용 목록 등
            var href = resp.Element(D + "href")?.Value;
            if (href == null) continue;
            var name = props.Select(p => p.Element(D + "displayname")?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? Path.GetFileName(href.TrimEnd('/'));
            list.Add((name.Trim(), Abs(lr.url, href)));
        }
        if (list.Count == 0) throw new Exception("로그인은 됐지만 일정을 넣을 수 있는 달력이 없습니다.");
        return list;
    }

    // ================================================================== 일정 ↔ iCal

    sealed class Remote
    {
        public string Href = "", Etag = "", Ics = "", Uid = "";
        public bool Recurring;
        public string Title = "", Note = "", Time = "", Categories = "";
        public DateTime Date;
        public bool Done, HasStart, HasAlarm;
        public int AlarmMin, IcalPriority;
        public DateTime? LastMod;
        public PlanItem Embedded;
        public string EmbeddedRaw = "";
        public string Hash = "";
    }

    static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\\n");

    /// <summary>iCal 줄은 75바이트마다 접음 (한글이 깨지지 않게 글자 단위로)</summary>
    static string Fold(string line)
    {
        var sb = new StringBuilder();
        int bytes = 0;
        foreach (var ch in line)
        {
            int b = Encoding.UTF8.GetByteCount(ch.ToString());
            if (bytes + b > 74) { sb.Append("\r\n "); bytes = 1; }
            sb.Append(ch); bytes += b;
        }
        return sb.ToString();
    }

    public static string UidOf(PlanItem i) => i.Uid.Length > 0 ? i.Uid : "pccare-" + i.Id;
    static string IdFromUid(string uid) => uid.StartsWith("pccare-") ? uid[7..] : "dav_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(uid)))[..20].ToLowerInvariant();
    static int ToIcalPriority(int p) => p switch { 3 => 1, 2 => 3, 0 => 9, _ => 5 };
    static int FromIcalPriority(int p) => p switch { 0 => 1, <= 2 => 3, <= 4 => 2, 5 => 1, _ => 0 };

    static string Embed(PlanItem i)
    {
        var c = JsonSerializer.Deserialize<PlanItem>(JsonSerializer.Serialize(i));
        c.Alarmed = false; c.SnoozeUntil = null;
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c)));
    }

    public static string ToIcs(PlanItem i, int style = 0)
    {
        var L = new List<string> { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//PC Care//KO", "CALSCALE:GREGORIAN" };
        // 형식 2: 'Z'(세계 표준시) 대신 지역 시간 + 시간대 (일부 서버는 이것만 받음)
        var off = TimeZoneInfo.Local.BaseUtcOffset;
        var tzid = off == TimeSpan.FromHours(9) ? "Asia/Seoul" : "PCCare-Local";
        if (style >= 2 && i.HasTime)
        {
            var o = (off < TimeSpan.Zero ? "-" : "+") + off.Duration().ToString("hhmm");
            L.AddRange(new[] { "BEGIN:VTIMEZONE", "TZID:" + tzid, "BEGIN:STANDARD", "DTSTART:19700101T000000", "TZOFFSETFROM:" + o, "TZOFFSETTO:" + o, "END:STANDARD", "END:VTIMEZONE" });
        }
        L.Add("BEGIN:VEVENT");
        string Utc(DateTime local) => local.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'");
        L.Add("UID:" + UidOf(i));
        L.Add("DTSTAMP:" + DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'"));
        var mod = i.Modified == default ? DateTime.UtcNow : DateTime.SpecifyKind(i.Modified, DateTimeKind.Utc);
        L.Add("LAST-MODIFIED:" + mod.ToString("yyyyMMdd'T'HHmmss'Z'"));
        if (i.HasTime && style >= 2)
        {
            L.Add($"DTSTART;TZID={tzid}:" + i.Due.ToString("yyyyMMdd'T'HHmmss"));
            L.Add($"DTEND;TZID={tzid}:" + i.Due.AddHours(1).ToString("yyyyMMdd'T'HHmmss"));
        }
        else if (i.HasTime)
        {
            L.Add("DTSTART:" + Utc(i.Due));
            L.Add("DTEND:" + Utc(i.Due.AddHours(1)));
        }
        else
        {
            L.Add("DTSTART;VALUE=DATE:" + i.Date.ToString("yyyyMMdd"));
            L.Add("DTEND;VALUE=DATE:" + i.Date.AddDays(1).ToString("yyyyMMdd"));
        }
        L.Add("SUMMARY:" + Esc((i.Done ? "✔ " : "") + i.Title));
        if (i.Note.Length > 0) L.Add("DESCRIPTION:" + Esc(i.Note));
        if (style == 0)
        {
            if (i.Category.Length > 0) L.Add("CATEGORIES:" + Esc(i.Category));
            L.Add("PRIORITY:" + ToIcalPriority(i.Priority));
            L.Add("X-PCCARE-ITEM:" + Embed(i));
        }
        if (i.Alarm && style == 0)
        {
            var before = i.HasTime ? i.AlarmBefore : (i.AlarmBefore >= 1440 ? 15 * 60 : -9 * 60); // 하루 종일: 그날(전날) 오전 9시
            L.AddRange(new[] { "BEGIN:VALARM", "ACTION:DISPLAY", "DESCRIPTION:" + Esc(i.Title),
                "TRIGGER:" + (before >= 0 ? $"-PT{before}M" : $"PT{-before}M"), "END:VALARM" });
        }
        L.AddRange(new[] { "END:VEVENT", "END:VCALENDAR" });
        return string.Join("\r\n", L.Select(Fold)) + "\r\n";
    }

    static Remote ParseRemote(string href, string etag, string ics)
    {
        var r = new Remote { Href = href, Etag = etag ?? "", Ics = ics };
        var lines = new List<string>();
        foreach (var raw in ics.Replace("\r\n", "\n").Split('\n'))
        {
            if ((raw.StartsWith(" ") || raw.StartsWith("\t")) && lines.Count > 0) lines[^1] += raw[1..];
            else lines.Add(raw.TrimEnd('\r'));
        }
        int depth = 0; bool inEvent = false, inAlarm = false, gotMain = false, cur = false;
        foreach (var line in lines)
        {
            if (line == "BEGIN:VEVENT") { inEvent = true; depth++; cur = !gotMain; continue; }
            if (line == "END:VEVENT") { inEvent = false; if (cur) gotMain = true; cur = false; continue; }
            if (line == "BEGIN:VALARM") { inAlarm = true; continue; }
            if (line == "END:VALARM") { inAlarm = false; continue; }
            if (!inEvent || !cur) continue;
            int colon = line.IndexOf(':'); if (colon <= 0) continue;
            var head = line[..colon]; var val = line[(colon + 1)..];
            int semi = head.IndexOf(';');
            var name = (semi < 0 ? head : head[..semi]).ToUpperInvariant();
            var prm = semi < 0 ? "" : head[(semi + 1)..];
            if (inAlarm)
            {
                if (name == "TRIGGER" && !r.HasAlarm) { r.HasAlarm = true; r.AlarmMin = ParseTrigger(val); }
                continue;
            }
            switch (name)
            {
                case "RECURRENCE-ID": cur = false; break; // 반복 일정의 바뀐 하루: 본 일정만 봄
                case "UID": r.Uid = val.Trim(); break;
                case "SUMMARY": r.Title = CalendarSync.Unescape(val); break;
                case "DESCRIPTION": r.Note = CalendarSync.Unescape(val); break;
                case "CATEGORIES": r.Categories = CalendarSync.Unescape(val.Split(',')[0]); break;
                case "PRIORITY": int.TryParse(val, out r.IcalPriority); break;
                case "RRULE": r.Recurring = true; break;
                case "LAST-MODIFIED": if (CalendarSync.ParseDate(val, prm, out var lm, out _)) r.LastMod = lm.ToUniversalTime(); break;
                case "X-PCCARE-ITEM":
                    r.EmbeddedRaw = val.Trim();
                    try { r.Embedded = JsonSerializer.Deserialize<PlanItem>(Encoding.UTF8.GetString(Convert.FromBase64String(r.EmbeddedRaw))); } catch { r.Embedded = null; }
                    break;
                case "DTSTART":
                    if (CalendarSync.ParseDate(val, prm, out var ds, out var allDay))
                    { r.HasStart = true; r.Date = ds.Date; r.Time = allDay ? "" : $"{ds.Hour:00}:{ds.Minute:00}"; }
                    break;
            }
        }
        if (r.Title.StartsWith("✔")) { r.Done = true; r.Title = r.Title[1..].Trim(); }
        r.Hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f",
            r.Title, r.Done, r.Date.ToString("yyyyMMdd"), r.Time, r.Note.Trim(), r.HasAlarm ? r.AlarmMin.ToString() : "-", r.Recurring, r.EmbeddedRaw))));
        return r;
    }

    static int ParseTrigger(string v)
    {
        // -PT10M · -PT1H · -P1D · -P1DT2H · PT9H(그날 9시 같은 양수) → 몇 분 전
        var m = System.Text.RegularExpressions.Regex.Match(v.Trim(), @"^(-|\+)?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$");
        if (!m.Success) return 10;
        int Num(int g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value) : 0;
        int min = Num(2) * 7 * 1440 + Num(3) * 1440 + Num(4) * 60 + Num(5);
        return m.Groups[1].Value == "-" ? min : -min;
    }

    /// <summary>서버 일정 → PC Care 일정. 같은 일정이 이미 있으면 그 값을 바탕으로 서버에서 고친 칸만 바꿈</summary>
    static PlanItem FromRemote(Remote r, PlanItem local)
    {
        PlanItem x;
        if (r.Embedded != null)
        {
            x = r.Embedded;
            x.Id = local?.Id ?? IdFromUid(r.Uid);
        }
        else
        {
            x = local != null ? JsonSerializer.Deserialize<PlanItem>(JsonSerializer.Serialize(local)) : new PlanItem { Id = IdFromUid(r.Uid), Priority = 1, Created = DateTime.Now };
            if (local == null)
            {
                if (r.IcalPriority > 0) x.Priority = FromIcalPriority(r.IcalPriority);
                if (r.Categories.Length > 0 && PlannerService.CategoryNames.Contains(r.Categories)) x.Category = r.Categories;
            }
        }
        // 보통 칸(휴대폰 앱에서 고칠 수 있는 것)이 기준
        bool phoneEdit = r.Embedded != null && (r.Embedded.Title != r.Title || r.Embedded.Done != r.Done || r.Embedded.Date.Date != r.Date ||
                                                r.Embedded.Time != r.Time || r.Embedded.Note.Trim() != r.Note.Trim());
        x.Title = r.Title.Length > 0 ? r.Title : "(제목 없음)";
        if (r.HasStart) { x.Date = r.Date; x.Time = r.Time; }
        if (r.Embedded == null || phoneEdit) x.Note = r.Note;
        if (x.Done != r.Done) { x.Done = r.Done; x.DoneAt = r.Done ? DateTime.Now : null; x.AutoDone = false; }
        if (r.Embedded == null)
        {
            x.Alarm = r.HasAlarm;
            if (r.HasAlarm) x.AlarmBefore = x.HasTime ? Math.Max(0, r.AlarmMin) : r.AlarmMin > 0 ? 1440 : 0; // 하루 종일: 전날이면 하루 전, 아니면 그날 9시
        }
        x.Source = ""; x.Uid = r.Uid.StartsWith("pccare-") ? "" : r.Uid;
        x.Modified = phoneEdit || r.Embedded == null ? (r.LastMod ?? DateTime.UtcNow) : x.Modified;
        return x;
    }

    // ================================================================== 맞추기

    /// <summary>서버와 한 번 맞춤. 결과 문장</summary>
    public async Task<string> SyncAsync()
    {
        if (!Enabled) return SetResult(H.S.DavOn ? "아이디·비밀번호·달력을 먼저 정하세요." : "꺼짐");
        if (_busy) return "맞추는 중입니다.";
        _busy = true;
        try
        {
            var pass = Secret.Unprotect(H.S.DavPassProtected) ?? "";
            var st = State;
            if (st.CalUrl != H.S.DavCalUrl) { ResetState(H.S.DavCalUrl); st = State; }
            using var dav = new Dav(H.S.DavUser, pass);
            var calUrl = H.S.DavCalUrl.EndsWith("/") ? H.S.DavCalUrl : H.S.DavCalUrl + "/";
            var from = DateTime.Today.AddDays(-180);

            // ① 서버 일정 받기 (서버마다 지원하는 방식이 달라서 여러 방법으로)
            var remote = await FetchAsync(dav, calUrl, from, st);
            var P = H.Planner;
            var locals = P.Data.Items.Where(i => i.Source.Length == 0).GroupBy(UidOf).ToDictionary(g => g.Key, g => g.First());
            var incoming = new List<PlanItem>();
            var deleted = new Dictionary<string, DateTime>();
            var toPut = new List<PlanItem>();
            var toDelete = new List<(string uid, string href)>();
            var newKnown = new Dictionary<string, DavKnown>();
            var unseen = new List<(string uid, PlanItem li, DavKnown k)>();
            var tries = new Dictionary<string, int>();
            int got = 0, gone = 0, notOnServer = 0;

            // ② 이 PC 일정 하나씩
            foreach (var (uid, li) in locals)
            {
                if (li.Date.Date < from) { if (st.Known.TryGetValue(uid, out var keep)) newKnown[uid] = keep; continue; } // 오래된 일정은 건드리지 않음
                st.Known.TryGetValue(uid, out var k);
                bool localChanged = k == null || k.LocalFp != PlannerService.Fp(li);
                if (remote.TryGetValue(uid, out var r))
                {
                    if (r.Recurring) continue;
                    bool remoteChanged = k == null || k.RemoteHash != r.Hash;
                    if (k == null)
                    {
                        // 처음 맞춤: 내용이 같으면 그대로, 다르면 나중에 고친 쪽
                        var x = FromRemote(r, li);
                        if (PlannerService.Fp(x) == PlannerService.Fp(li)) { newKnown[uid] = Known(r.Href, r.Etag, r.Hash, li); continue; }
                        if ((r.LastMod ?? DateTime.MinValue) > li.Modified) { Bump(x, li); incoming.Add(x); }
                        else toPut.Add(li);
                    }
                    else if (localChanged && remoteChanged)
                    {
                        if ((r.LastMod ?? r.Embedded?.Modified ?? DateTime.MinValue) > li.Modified) { var x = FromRemote(r, li); Bump(x, li); incoming.Add(x); }
                        else toPut.Add(li);
                    }
                    else if (localChanged) toPut.Add(li);
                    else if (remoteChanged) { var x = FromRemote(r, li); Bump(x, li); incoming.Add(x); }
                    else newKnown[uid] = k;
                    if (!toPut.Contains(li) && !newKnown.ContainsKey(uid)) newKnown[uid] = Known(r.Href, r.Etag, r.Hash, null); // 받은 뒤 지문은 아래에서
                }
                else if (k != null && k.Seen && !localChanged)
                {
                    deleted[li.Id] = DateTime.UtcNow; gone++; // 서버 목록에 있던 것이 사라짐 = 서버(다른 PC·휴대폰)에서 지움
                }
                else if (k != null && !localChanged) unseen.Add((uid, li, k)); // 올리기만 하고 서버 목록에서 본 적 없음 → 절대 지우지 않음 (아래에서 다시 올리거나 그대로 둠)
                else toPut.Add(li); // 새 일정 또는 서버에서 지웠지만 이 PC 에서 고친 것 → 다시 올림
            }

            // ③ 서버에만 있는 일정
            var repeatEvents = new List<CalendarSync.Ev>();
            foreach (var (uid, r) in remote)
            {
                if (r.Recurring)
                {
                    if (!uid.StartsWith("pccare-")) repeatEvents.AddRange(CalendarSync.Parse(r.Ics));
                    continue;
                }
                if (locals.ContainsKey(uid)) continue;
                // 올렸는데 못 본 일정이 서버에 다른 주소·UID 로 있으면 같은 일정으로 이어 줌 (새로 받지 않음 → 겹치지 않음)
                var m = unseen.FirstOrDefault(u => Same(u.li, r));
                if (m.li != null)
                {
                    unseen.Remove(m);
                    newKnown[m.uid] = Known(r.Href, r.Etag, r.Hash, m.li);
                    Note($"서버가 다른 주소로 저장한 일정을 찾음: {m.li.Title} → {r.Href}");
                    continue;
                }
                var id = IdFromUid(uid);
                st.Known.TryGetValue(uid, out var k);
                bool wasDeletedHere = k != null || P.Data.Deleted.ContainsKey(id);
                if (wasDeletedHere && (k == null || k.RemoteHash == r.Hash)) { toDelete.Add((uid, r.Href)); continue; } // 이 PC 에서 지움 → 서버에서도
                if (r.HasStart && r.Date < from) continue;
                var x = FromRemote(r, null);
                x.Id = id;
                if (wasDeletedHere) x.Modified = DateTime.UtcNow; // 지운 뒤 서버에서 또 고친 것 → 살림
                if (x.Modified == default) x.Modified = DateTime.UtcNow;
                incoming.Add(x);
                newKnown[uid] = Known(r.Href, r.Etag, r.Hash, null);
            }

            // 올렸는데 서버 목록에 안 보이는 일정: 3번까지 다시 올려 보고, 그래도 안 되면 이 PC 에만 그대로 둠
            foreach (var (uid, li, k) in unseen)
            {
                if (k.Tries < 3) { toPut.Add(li); tries[uid] = k.Tries + 1; }
                else { newKnown[uid] = k; notOnServer++; }
            }
            if (unseen.Count > 0) Note($"올렸는데 서버 목록에 안 보이는 일정 {unseen.Count}개 (이 PC 일정은 지우지 않음)");

            // 안전장치: 서버를 제대로 못 읽었을 수 있는 상황(서버가 비어 보임, 한 번에 많이 사라짐)에서는 PC 일정을 지우지 않음
            int knownHere = st.Known.Count(k => locals.ContainsKey(k.Key));
            if (deleted.Count > 0 && ((remote.Count == 0 && knownHere >= 2) || (deleted.Count >= 5 && deleted.Count * 2 > knownHere)))
            {
                Note($"⚠ 서버에서 {deleted.Count}개가 한꺼번에 사라진 것으로 보여 지우지 않음 (서버 일정 {remote.Count}개, 맞춘 적 있는 일정 {knownHere}개)");
                foreach (var id in deleted.Keys.ToList())
                {
                    var li = locals.Values.FirstOrDefault(x => x.Id == id);
                    if (li != null) { var u = UidOf(li); if (st.Known.TryGetValue(u, out var kk)) newKnown[u] = kk; }
                }
                deleted.Clear(); gone = 0;
                _massGuard = true;
            }

            // ④ 받은 것 합치기 (나중에 고친 쪽, 지운 기록)
            if (incoming.Count + deleted.Count > 0)
            {
                _merging = true;
                try { var (a, u, rm) = P.MergeRemote(incoming, null, deleted); got = a + u; gone = rm; }
                finally { _merging = false; }
            }
            foreach (var x in incoming)
            {
                var uid = UidOf(x);
                var li = P.Data.Items.FirstOrDefault(i => i.Id == x.Id);
                if (li != null && newKnown.TryGetValue(uid, out var nk)) { nk.LocalFp = PlannerService.Fp(li); nk.ItemId = li.Id; }
                else if (li != null && remote.TryGetValue(uid, out var r)) newKnown[uid] = Known(r.Href, r.Etag, r.Hash, li);
            }
            foreach (var (uid, li) in locals)
                if (newKnown.TryGetValue(uid, out var nk) && nk.LocalFp.Length == 0 && P.Data.Items.Contains(li)) { nk.LocalFp = PlannerService.Fp(li); nk.ItemId = li.Id; }

            // ⑤ 이 PC 의 변경 올리기
            int put = 0, del = 0, failed = 0;
            var fresh = new List<(string uid, PlanItem li)>();
            foreach (var li in toPut)
            {
                if (!P.Data.Items.Contains(li)) continue;
                var uid = UidOf(li);
                if (li.Modified == default) li.Modified = DateTime.UtcNow;
                var onServer = remote.TryGetValue(uid, out var r);
                var href = onServer ? r.Href : calUrl + Uri.EscapeDataString(uid) + ".ics";
                var ics = ToIcs(li, st.IcsStyle);
                var pr = await dav.Send("PUT", href, ics, null, "text/calendar; charset=utf-8");
                if ((int)pr.code is >= 200 and < 300)
                {
                    // 서버 목록에 있던 일정을 고친 것이면 '본 적 있음' 그대로, 새로 올린 것은 다음 확인에서 보일 때까지 '못 봄'
                    var nk = Known(href, pr.etag, ParseRemote(href, pr.etag, ics).Hash, li, onServer);
                    nk.Tries = tries.GetValueOrDefault(uid);
                    newKnown[uid] = nk;
                    if (!onServer) fresh.Add((uid, li));
                    put++;
                }
                else { failed++; if (st.Known.TryGetValue(uid, out var old)) newKnown[uid] = old; if (failed == 1) Note("올리기 실패 응답: " + Short(pr.body)); }
            }
            foreach (var (uid, href) in toDelete)
            {
                var dr = await dav.Send("DELETE", href);
                if ((int)dr.code is >= 200 and < 300 or 404) del++;
                else { failed++; if (st.Known.TryGetValue(uid, out var old)) newKnown[uid] = old; }
            }

            // ⑤-2 새로 올린 일정이 서버 목록에 정말 생겼는지 확인. 안 생겼으면 더 단순한 형식으로 다시 올려 봄
            if (fresh.Count > 0) notOnServer += await VerifyPuts(dav, calUrl, from, st, newKnown, fresh);

            // ⑥ 반복 일정 (읽기 전용으로 펼침)
            _merging = true;
            try { H.CalSync.Merge(st.Repeat, repeatEvents); }
            finally { _merging = false; }

            st.Known = newKnown;
            SaveState();
            _merging = true;
            try { P.Save(); } finally { _merging = false; }

            var parts = new List<string>();
            if (got > 0) parts.Add($"받음 {got}개");
            if (gone > 0) parts.Add($"지움 {gone}개 ('지운 일정'에서 되살릴 수 있음)");
            if (put > 0) parts.Add($"올림 {put}개");
            if (del > 0) parts.Add($"서버에서 지움 {del}개");
            if (failed > 0) parts.Add($"⚠ 못 올림 {failed}개");
            if (notOnServer > 0) parts.Add($"⚠ 서버가 저장하지 않은 일정 {notOnServer}개 (이 PC 에는 그대로 있음 · '연결 기록 보기')");
            var msg = (parts.Count == 0 ? "서버와 같습니다" : string.Join(" · ", parts)) + $" (서버 일정 {remote.Count}개{(_how.Length > 0 ? " · " + _how : "")})"
                      + (_massGuard ? " · ⚠ 서버를 제대로 못 읽은 것 같아 이 PC 일정은 지우지 않았습니다 ('연결 기록 보기')" : "");
            _massGuard = false;
            return SetResult(msg);
        }
        catch (Exception ex)
        {
            Note("오류: " + ex.Message);
            return SetResult("실패: " + ex.Message);
        }
        finally { _busy = false; }
    }

    // ================================================================== 내 PC들: 상태 주고받기
    // 2000-01-01 하루 종일 일정 하나에 PC 상태를 넣어 둠 (달력에서 눈에 띄지 않게 아주 옛날 날짜, 내용은 메모 칸에)

    static readonly DateTime StatusDay = new(2000, 1, 1);
    static string StatusUid(string machine) => "pccare-status-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(machine)))[..12].ToLowerInvariant();

    public async Task PutStatusAsync(string machine, string json)
    {
        using var dav = new Dav(H.S.DavUser, Secret.Unprotect(H.S.DavPassProtected) ?? "");
        var calUrl = H.S.DavCalUrl.EndsWith("/") ? H.S.DavCalUrl : H.S.DavCalUrl + "/";
        var uid = StatusUid(machine);
        var L = new[] { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//PC Care//KO", "BEGIN:VEVENT", "UID:" + uid,
            "DTSTAMP:" + DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'"),
            "DTSTART;VALUE=DATE:" + StatusDay.ToString("yyyyMMdd"), "DTEND;VALUE=DATE:" + StatusDay.AddDays(1).ToString("yyyyMMdd"),
            "SUMMARY:" + Esc($"PC Care 상태 · {machine} (자동, 지우지 마세요)"),
            "DESCRIPTION:pccare-status:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)),
            "TRANSP:TRANSPARENT", "END:VEVENT", "END:VCALENDAR" };
        var r = await dav.Send("PUT", calUrl + uid + ".ics", string.Join("\r\n", L.Select(Fold)) + "\r\n", null, "text/calendar; charset=utf-8");
        if ((int)r.code is < 200 or >= 300) throw Fail(r.code, "PC 상태 올리기");
    }

    public async Task<List<string>> GetStatusesAsync()
    {
        using var dav = new Dav(H.S.DavUser, Secret.Unprotect(H.S.DavPassProtected) ?? "");
        var calUrl = H.S.DavCalUrl.EndsWith("/") ? H.S.DavCalUrl : H.S.DavCalUrl + "/";
        var q = "<?xml version=\"1.0\" encoding=\"utf-8\"?><c:calendar-query xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\">" +
                "<d:prop><c:calendar-data/></d:prop><c:filter><c:comp-filter name=\"VCALENDAR\"><c:comp-filter name=\"VEVENT\">" +
                "<c:time-range start=\"19991231T000000Z\" end=\"20000103T000000Z\"/></c:comp-filter></c:comp-filter></c:filter></c:calendar-query>";
        var res = await dav.Send("REPORT", calUrl, q, "1");
        var list = new List<string>();
        if ((int)res.code != 207) return list;
        foreach (var data in XDocument.Parse(res.body).Descendants(C + "calendar-data").Select(x => x.Value))
        {
            var r = ParseRemote("", "", data);
            if (!r.Uid.StartsWith("pccare-status-")) continue;
            var i = r.Note.IndexOf("pccare-status:", StringComparison.Ordinal);
            if (i < 0) continue;
            try { list.Add(Encoding.UTF8.GetString(Convert.FromBase64String(r.Note[(i + 14)..].Trim()))); } catch { }
        }
        return list;
    }

    // ================================================================== 메일은 한 대만: '이 메일은 내가 보냄' 표시
    // 2000-01-02 하루 종일 일정에 표시를 남김. '없을 때만 만들기'(If-None-Match: *)로 먼저 만든 PC 만 보냄

    static readonly DateTime ClaimDay = new(2000, 1, 2);
    static string ClaimUid(string key) => "pccare-mail-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();

    /// <summary>key(예: daily-20261130) 메일을 이 PC 가 보낼 차례인지. (내 차례?, 보낸/보낼 PC 이름). 서버 오류면 null</summary>
    public async Task<(bool mine, string who)?> ClaimMailAsync(string key, string machine)
    {
        if (!Enabled) return null;
        try
        {
            using var dav = new Dav(H.S.DavUser, Secret.Unprotect(H.S.DavPassProtected) ?? "");
            var calUrl = H.S.DavCalUrl.EndsWith("/") ? H.S.DavCalUrl : H.S.DavCalUrl + "/";
            var href = calUrl + ClaimUid(key) + ".ics";
            var nonce = Guid.NewGuid().ToString("N");
            var L = new[] { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//PC Care//KO", "BEGIN:VEVENT", "UID:" + ClaimUid(key),
                "DTSTAMP:" + DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'"),
                "DTSTART;VALUE=DATE:" + ClaimDay.ToString("yyyyMMdd"), "DTEND;VALUE=DATE:" + ClaimDay.AddDays(1).ToString("yyyyMMdd"),
                "SUMMARY:" + Esc("PC Care 메일 보냄 표시 (자동, 지우지 마세요)"),
                "DESCRIPTION:" + Esc($"pccare-mail:{key}|{machine}|{nonce}|{DateTime.Now:yyyy-MM-dd HH:mm}"),
                "TRANSP:TRANSPARENT", "END:VEVENT", "END:VCALENDAR" };
            string Owner(string ics, out string n)
            {
                n = "";
                var note = ParseRemote("", "", ics).Note;
                var i = note.IndexOf("pccare-mail:", StringComparison.Ordinal);
                if (i < 0) return "";
                var parts = note[(i + 12)..].Split('|');
                if (parts.Length > 2) n = parts[2].Trim();
                return parts.Length > 1 ? parts[1].Trim() : "";
            }
            var r = await dav.Send("PUT", href, string.Join("\r\n", L.Select(Fold)) + "\r\n", null, "text/calendar; charset=utf-8", "*");
            if ((int)r.code == 412) // 이미 있음 = 다른 PC 가 먼저
            {
                var g0 = await dav.Send("GET", href);
                var who0 = (int)g0.code == 200 ? Owner(g0.body, out _) : "";
                Note($"메일 '{key}': 이미 표시 있음 ({who0})");
                return (who0 == machine, who0.Length > 0 ? who0 : "다른 PC");
            }
            if ((int)r.code is < 200 or >= 300) { Note($"메일 표시 남기기 실패 {(int)r.code}"); return null; }
            // '없을 때만'을 무시하고 덮어쓰는 서버도 있어서, 잠깐 뒤 다시 읽어 마지막에 남은 표시가 내 것인지 확인
            await Task.Delay(2500);
            var g = await dav.Send("GET", href);
            if ((int)g.code != 200) return (true, machine);
            var who = Owner(g.body, out var n);
            return n.Length == 0 ? (true, machine) : (n == nonce, who.Length > 0 ? who : "다른 PC");
        }
        catch (Exception ex) { Note("메일 표시 확인 실패: " + ex.Message); return null; }
    }

    /// <summary>10일 지난 메일 보냄 표시 지우기 (하루 한 번)</summary>
    public async Task CleanupMailClaimsAsync()
    {
        if (!Enabled) return;
        try
        {
            using var dav = new Dav(H.S.DavUser, Secret.Unprotect(H.S.DavPassProtected) ?? "");
            var calUrl = H.S.DavCalUrl.EndsWith("/") ? H.S.DavCalUrl : H.S.DavCalUrl + "/";
            var q = "<?xml version=\"1.0\" encoding=\"utf-8\"?><c:calendar-query xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\">" +
                    "<d:prop><d:getetag/><c:calendar-data/></d:prop><c:filter><c:comp-filter name=\"VCALENDAR\"><c:comp-filter name=\"VEVENT\">" +
                    "<c:time-range start=\"20000101T000000Z\" end=\"20000104T000000Z\"/></c:comp-filter></c:comp-filter></c:filter></c:calendar-query>";
            var res = await dav.Send("REPORT", calUrl, q, "1");
            if ((int)res.code != 207) return;
            foreach (var resp in XDocument.Parse(res.body).Descendants(D + "response"))
            {
                var href = resp.Element(D + "href")?.Value?.Trim();
                var data = resp.Descendants(C + "calendar-data").FirstOrDefault()?.Value;
                if (href == null || data == null || !href.Contains("pccare-mail-")) continue;
                var note = ParseRemote("", "", data).Note;
                var m = System.Text.RegularExpressions.Regex.Match(note, @"\|(\d{4}-\d{2}-\d{2}) \d{2}:\d{2}\s*$");
                if (m.Success && DateTime.TryParse(m.Groups[1].Value, out var when) && when < DateTime.Today.AddDays(-10))
                    await dav.Send("DELETE", Abs(res.url, href));
            }
        }
        catch (Exception ex) { Note("메일 표시 정리 실패: " + ex.Message); }
    }

    bool _massGuard;
    string _how = "";

    /// <summary>
    /// 서버 일정 가져오기. ① 기간 조건 목록 ② 조건 없는 목록 ③ 주소 목록(PROPFIND) 순서로 시도하고,
    /// 내용 없이 주소만 온 일정은 ④ 한꺼번에 받기(multiget) ⑤ 하나씩 받기(GET) 로 채움
    /// </summary>
    async Task<Dictionary<string, Remote>> FetchAsync(Dav dav, string calUrl, DateTime from, DavState st)
    {
        var remote = new Dictionary<string, Remote>();
        var missing = new Dictionary<string, string>(); // 주소 → etag (내용 없이 온 것)
        Uri baseUri = new(calUrl);
        int responses = 0;
        void Take(string body, Uri b)
        {
            foreach (var resp in XDocument.Parse(body).Descendants(D + "response"))
            {
                var href = resp.Element(D + "href")?.Value?.Trim();
                if (string.IsNullOrEmpty(href)) continue;
                var abs = Abs(b, href);
                if (abs.TrimEnd('/') == calUrl.TrimEnd('/')) continue; // 달력 자신
                if (resp.Descendants(D + "collection").Any()) continue;
                responses++;
                var etag = resp.Descendants(D + "getetag").FirstOrDefault()?.Value ?? "";
                var data = resp.Descendants(C + "calendar-data").FirstOrDefault()?.Value;
                if (string.IsNullOrWhiteSpace(data)) { if (!abs.Contains("pccare-status-") && !abs.Contains("pccare-mail-")) missing[abs] = etag; continue; }
                Add(ParseRemote(abs, etag, data));
            }
        }
        void Add(Remote r)
        {
            if (r.Uid.Length == 0 || r.Uid.StartsWith("pccare-status-") || r.Uid.StartsWith("pccare-mail-")) return; // PC 상태·메일 보냄 표시 (일정 아님)
            // 서버가 UID 를 바꿔 저장해도 지난번에 올린 주소로 알아봄
            var byHref = st.Known.FirstOrDefault(k => k.Value.Href.Length > 0 && k.Value.Href.TrimEnd('/') == r.Href.TrimEnd('/'));
            if (byHref.Key != null && byHref.Key != r.Uid) { Note($"서버가 UID 를 바꿔 저장함: {r.Uid} → {byHref.Key} 로 봄"); r.Uid = byHref.Key; }
            remote[r.Uid] = r;
        }
        string Q(string filter) => "<?xml version=\"1.0\" encoding=\"utf-8\"?><c:calendar-query xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\">" +
            "<d:prop><d:getetag/><c:calendar-data/></d:prop><c:filter><c:comp-filter name=\"VCALENDAR\">" + filter + "</c:comp-filter></c:filter></c:calendar-query>";

        // ① 기간 조건 (지난 6개월부터)
        var res = await dav.Send("REPORT", calUrl, Q($"<c:comp-filter name=\"VEVENT\"><c:time-range start=\"{from.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}\"/></c:comp-filter>"), "1");
        if ((int)res.code == 207) { Take(res.body, res.url); _how = "목록"; }
        // ② 조건 없이 (기간 조건을 못 알아듣거나 아무것도 안 준 서버)
        if ((int)res.code != 207 || responses == 0)
        {
            Note($"기간 조건 목록: {(int)res.code}, {responses}개 → 조건 없이 다시");
            res = await dav.Send("REPORT", calUrl, Q("<c:comp-filter name=\"VEVENT\"/>"), "1");
            if ((int)res.code == 207) { Take(res.body, res.url); _how = "전체 목록"; }
        }
        // ③ 주소 목록 (PROPFIND)
        if (responses == 0)
        {
            var pf = await dav.Send("PROPFIND", calUrl, "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:getetag/><d:resourcetype/><d:getcontenttype/></d:prop></d:propfind>", "1");
            if ((int)pf.code == 207) { Take(pf.body, pf.url); _how = "주소 목록"; }
            else if ((int)res.code != 207) { Note("받기 실패 응답: " + Short(res.body)); throw Fail(res.code, "일정 받기"); }
        }
        Note($"서버 응답 일정 {responses}개 · 내용 같이 옴 {remote.Count}개 · 내용 따로 받아야 함 {missing.Count}개");
        // ④ 한꺼번에 받기 (40개씩)
        if (missing.Count > 0)
        {
            int before = remote.Count;
            foreach (var chunk in missing.Keys.Chunk(40))
            {
                var hrefs = string.Concat(chunk.Select(h => $"<d:href>{System.Security.SecurityElement.Escape(new Uri(h).AbsolutePath)}</d:href>"));
                var mg = await dav.Send("REPORT", calUrl, "<?xml version=\"1.0\" encoding=\"utf-8\"?><c:calendar-multiget xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:prop><d:getetag/><c:calendar-data/></d:prop>" + hrefs + "</c:calendar-multiget>", "1");
                if ((int)mg.code != 207) break;
                foreach (var resp in XDocument.Parse(mg.body).Descendants(D + "response"))
                {
                    var href = resp.Element(D + "href")?.Value?.Trim();
                    var data = resp.Descendants(C + "calendar-data").FirstOrDefault()?.Value;
                    if (href == null || string.IsNullOrWhiteSpace(data)) continue;
                    var abs = Abs(mg.url, href);
                    Add(ParseRemote(abs, resp.Descendants(D + "getetag").FirstOrDefault()?.Value ?? missing.GetValueOrDefault(abs, ""), data));
                    missing.Remove(abs);
                }
            }
            if (remote.Count > before) _how += " + 한꺼번에 받기";
        }
        // ⑤ 하나씩 받기 (많으면 최근 것 위주로 500개까지)
        if (missing.Count > 0)
        {
            int n = 0;
            foreach (var (href, etag) in missing.Take(500))
            {
                var g = await dav.Send("GET", href);
                if ((int)g.code is >= 200 and < 300 && g.body.Contains("BEGIN:VCALENDAR")) { Add(ParseRemote(href, g.etag.Length > 0 ? g.etag : etag, g.body)); n++; }
            }
            if (n > 0) _how += " + 하나씩 받기";
            Note($"하나씩 받기 {n}/{Math.Min(500, missing.Count)}개");
        }
        return remote;
    }

    /// <summary>새로 올린 일정이 서버 목록에 보이는지 확인. 안 보이면 형식을 바꿔(전부 → 기본 칸만 → 지역 시간) 다시 올림. 남은 '안 보임' 개수</summary>
    async Task<int> VerifyPuts(Dav dav, string calUrl, DateTime from, DavState st, Dictionary<string, DavKnown> known, List<(string uid, PlanItem li)> fresh)
    {
        var how = _how;
        try
        {
            var left = fresh.ToList();
            for (int style = st.IcsStyle; ; style++)
            {
                var check = await FetchAsync(dav, calUrl, from, new DavState { CalUrl = st.CalUrl, Known = known });
                foreach (var f in left.ToList())
                {
                    Remote hit = check.TryGetValue(f.uid, out var rr) ? rr : check.Values.FirstOrDefault(x => Same(f.li, x));
                    if (hit == null) continue;
                    known[f.uid] = Known(hit.Href, hit.Etag, hit.Hash, f.li);
                    left.Remove(f);
                    if (style != st.IcsStyle) { Note($"이 서버는 형식 {style} 로 받아 줌 → 앞으로 이 형식으로 올림"); st.IcsStyle = style; }
                }
                if (left.Count == 0 || style >= 2) break;
                Note($"올린 일정 {left.Count}개가 서버 목록에 안 보임 → 형식 {style + 1} 로 다시 올림");
                foreach (var f in left)
                {
                    var href = known.TryGetValue(f.uid, out var k) && k.Href.Length > 0 ? k.Href : calUrl + Uri.EscapeDataString(f.uid) + ".ics";
                    var ics = ToIcs(f.li, style + 1);
                    var pr = await dav.Send("PUT", href, ics, null, "text/calendar; charset=utf-8");
                    if ((int)pr.code is >= 200 and < 300 && k != null) { k.Etag = pr.etag ?? ""; k.RemoteHash = ParseRemote(href, pr.etag, ics).Hash; }
                    else Note($"다시 올리기 응답 {(int)pr.code}: " + Short(pr.body));
                }
            }
            foreach (var f in left) Note($"서버가 저장하지 않음: {f.li.Date:M'/'d} {f.li.Title}");
            return left.Count;
        }
        catch (Exception ex) { Note("올린 일정 확인 실패: " + ex.Message); return 0; }
        finally { _how = how; }
    }

    static string Short(string s) => s == null ? "" : s.Length > 200 ? s[..200] : s;

    static DavKnown Known(string href, string etag, string hash, PlanItem li, bool seen = true) =>
        new() { Href = href, Etag = etag ?? "", RemoteHash = hash, LocalFp = li == null ? "" : PlannerService.Fp(li), ItemId = li?.Id ?? "", Seen = seen };

    /// <summary>서버가 주소·UID 를 바꿔 저장했을 때 내용으로 같은 일정인지 (제목·날짜·시간)</summary>
    static bool Same(PlanItem li, Remote r) =>
        r.HasStart && !r.Recurring && r.Date.Date == li.Date.Date && (r.Time ?? "") == (li.Time ?? "") &&
        string.Equals(r.Title.Trim(), li.Title.Trim().TrimStart('✔').Trim(), StringComparison.Ordinal);

    /// <summary>서버 쪽이 이기게: 고친 시각을 이 PC 것보다 뒤로</summary>
    static void Bump(PlanItem x, PlanItem local)
    {
        if (local != null && x.Modified <= local.Modified) x.Modified = local.Modified.AddMilliseconds(1);
    }
}
