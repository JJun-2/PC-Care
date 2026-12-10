using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>다른 달력 구독 (구글·아웃룩·애플·네이버 등 iCal 주소)</summary>
public sealed class CalSub
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>iCal 주소 (비공개 주소일 수 있어 이 PC 에서만 풀 수 있게 암호화해 저장)</summary>
    public string UrlProtected { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>가져온 일정에 알람 (분 전, -1 = 없음)</summary>
    public int AlarmBefore { get; set; } = -1;
    public DateTime? LastSync { get; set; }
    public string LastResult { get; set; } = "";
    public int Count { get; set; }
    /// <summary>사용자가 지운 가져온 일정 (다시 안 가져옴): uid|날짜</summary>
    public List<string> Ignored { get; set; } = new();
}

/// <summary>
/// iCal(.ics) 가져오기: 구독 주소는 30분마다 다시 받아서 맞춤(추가·변경·삭제), 파일은 한 번 가져오기.
/// 가져온 일정은 PlanItem 으로 들어가고 Source(구독 id)·Uid 로 구분. 완료 체크·알람은 다음 동기화 때도 유지.
/// 반복 일정(RRULE: DAILY/WEEKLY/MONTHLY/YEARLY, INTERVAL, COUNT, UNTIL, BYDAY)은 지난 60일 ~ 앞으로 1년 안에서 펼침.
/// </summary>
public sealed class CalendarSync
{
    readonly AppHost H;
    System.Threading.Timer _timer;
    public CalendarSync(AppHost h) => H = h;

    public static string Url(CalSub s) => Secret.Unprotect(s.UrlProtected) ?? "";

    public void Start()
    {
        _timer?.Dispose();
        // 받아온 일정을 합치는 것은 UI 스레드에서 (화면이 일정 목록을 보는 중에 바뀌어 꺼지는 일 방지)
        _timer = new System.Threading.Timer(_ =>
        {
            if (H.QuietNow || H.Ui == null) return;
            H.Ui.Post(async __ =>
            {
                try { await SyncAllAsync(); } catch (Exception ex) { Log.Warn("달력 동기화: " + ex.Message); }
            }, null);
        }, null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(30));
    }

    public void Stop() { _timer?.Dispose(); _timer = null; }

    public async Task<string> SyncAllAsync()
    {
        var subs = H.Planner.Data.Subs.Where(s => s.Enabled).ToList();
        if (subs.Count == 0) return "가져올 달력이 없습니다.";
        var r = new List<string>();
        foreach (var s in subs) r.Add($"{s.Name}: {await SyncAsync(s)}");
        return string.Join("\n", r);
    }

    public async Task<string> SyncAsync(CalSub s)
    {
        try
        {
            var url = Url(s).Trim();
            if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[9..];
            using var c = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"PcCare/{AppInfo.Version}");
            var ics = await c.GetStringAsync(url);
            if (!ics.Contains("BEGIN:VCALENDAR")) throw new Exception("iCal(.ics) 형식이 아닙니다. 주소를 확인하세요.");
            var events = Parse(ics);
            int n = Merge(s, events);
            s.LastSync = DateTime.Now; s.Count = n; s.LastResult = $"일정 {n}개";
            H.Planner.Save();
            return s.LastResult;
        }
        catch (Exception ex)
        {
            s.LastSync = DateTime.Now; s.LastResult = "실패: " + ex.Message;
            H.Planner.Save();
            return s.LastResult;
        }
    }

    /// <summary>.ics 파일을 한 번 가져오기 (일반 일정으로 들어감, 같은 일정은 다시 안 넣음)</summary>
    public int ImportFile(string path)
    {
        var events = Parse(File.ReadAllText(path, Encoding.UTF8));
        var items = H.Planner.Data.Items;
        int added = 0;
        foreach (var e in events)
        {
            if (items.Any(i => i.Uid == e.Uid && i.Date.Date == e.Date.Date)) continue;
            items.Add(new PlanItem { Date = e.Date.Date, Time = e.Time, Title = e.Title, Note = e.Note, Uid = e.Uid, Priority = 1 });
            added++;
        }
        H.Planner.Save();
        Log.Act($".ics 가져오기 {added}개: {Path.GetFileName(path)}");
        return added;
    }

    internal int Merge(CalSub s, List<Ev> events)
    {
        var items = H.Planner.Data.Items;
        var mine = items.Where(i => i.Source == s.Id).GroupBy(i => i.Uid + "|" + PlannerService.Key(i.Date)).ToDictionary(g => g.Key, g => g.First());
        // 같은 일정이 두 번 들어가 있으면 하나만 남김
        foreach (var g in items.Where(i => i.Source == s.Id).GroupBy(i => i.Uid + "|" + PlannerService.Key(i.Date)).Where(g => g.Count() > 1).ToList())
            foreach (var dup in g.Skip(1)) items.Remove(dup);
        var seen = new HashSet<string>();
        foreach (var e in events)
        {
            var key = e.Uid + "|" + PlannerService.Key(e.Date);
            if (s.Ignored.Contains(key) || !seen.Add(key)) continue;
            if (mine.TryGetValue(key, out var it))
            {
                it.Title = e.Title; it.Time = e.Time; it.Note = e.Note; // 완료·알람·분류는 그대로
            }
            else
            {
                items.Add(new PlanItem
                {
                    Date = e.Date.Date, Time = e.Time, Title = e.Title, Note = e.Note, Source = s.Id, Uid = e.Uid, Priority = 1,
                    Alarm = s.AlarmBefore >= 0, AlarmBefore = Math.Max(0, s.AlarmBefore),
                    Alarmed = e.Date.Date < DateTime.Today // 지난 일정은 울리지 않음
                });
            }
        }
        // 원래 달력에서 지워진 일정은 여기서도 지움 (끝낸 것은 기록으로 남김)
        items.RemoveAll(i => i.Source == s.Id && !i.Done && !seen.Contains(i.Uid + "|" + PlannerService.Key(i.Date)));
        return seen.Count;
    }

    public void RemoveSub(CalSub s)
    {
        H.Planner.Data.Subs.Remove(s);
        H.Planner.Data.Items.RemoveAll(i => i.Source == s.Id);
        H.Planner.Save();
    }

    // ================================================================== iCal 읽기

    public sealed class Ev { public string Uid = "", Title = "", Note = "", Time = ""; public DateTime Date; }

    public static List<Ev> Parse(string ics)
    {
        // 줄 이어 붙이기 (다음 줄이 공백·탭으로 시작하면 이어진 줄)
        var lines = new List<string>();
        foreach (var raw in ics.Replace("\r\n", "\n").Split('\n'))
        {
            if ((raw.StartsWith(" ") || raw.StartsWith("\t")) && lines.Count > 0) lines[^1] += raw[1..];
            else lines.Add(raw);
        }
        var r = new List<Ev>();
        Dictionary<string, (string prm, string val)> cur = null;
        var exdates = new List<DateTime>();
        bool recurrenceId = false;
        foreach (var line in lines)
        {
            if (line == "BEGIN:VEVENT") { cur = new(); exdates = new(); recurrenceId = false; continue; }
            if (line == "END:VEVENT" && cur != null)
            {
                try { r.AddRange(Expand(cur, exdates, recurrenceId)); } catch { }
                cur = null; continue;
            }
            if (cur == null) continue;
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var head = line[..colon]; var val = line[(colon + 1)..];
            int semi = head.IndexOf(';');
            var name = (semi < 0 ? head : head[..semi]).ToUpperInvariant();
            var prm = semi < 0 ? "" : head[(semi + 1)..];
            if (name == "EXDATE") { foreach (var v in val.Split(',')) if (ParseDate(v, prm, out var d, out _)) exdates.Add(d.Date); continue; }
            if (name == "RECURRENCE-ID") recurrenceId = true;
            if (!cur.ContainsKey(name)) cur[name] = (prm, val);
        }
        return r;
    }

    internal static string Unescape(string s) => s.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();

    static IEnumerable<Ev> Expand(Dictionary<string, (string prm, string val)> e, List<DateTime> exdates, bool isOverride)
    {
        if (!e.TryGetValue("DTSTART", out var ds) || !ParseDate(ds.val, ds.prm, out var start, out bool allDay)) yield break;
        if (e.TryGetValue("STATUS", out var st) && st.val.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) yield break;
        var title = e.TryGetValue("SUMMARY", out var su) ? Unescape(su.val) : "(제목 없음)";
        var note = "";
        if (e.TryGetValue("LOCATION", out var lo) && lo.val.Length > 0) note = "장소: " + Unescape(lo.val);
        if (e.TryGetValue("DESCRIPTION", out var de) && de.val.Length > 0) note = (note.Length > 0 ? note + "\n" : "") + Unescape(de.val);
        if (note.Length > 300) note = note[..300] + "…";
        var uid = e.TryGetValue("UID", out var u) ? u.val : title + start.ToString("o");
        var time = allDay ? "" : $"{start.Hour:00}:{start.Minute:00}";
        var from = DateTime.Today.AddDays(-60); var to = DateTime.Today.AddDays(366);

        if (isOverride || !e.TryGetValue("RRULE", out var rr))
        {
            if (start >= from && start <= to) yield return new Ev { Uid = uid, Title = title, Note = note, Time = time, Date = start.Date };
            yield break;
        }
        var rule = rr.val.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].ToUpperInvariant(), p => p[1]);
        var freq = rule.GetValueOrDefault("FREQ", "");
        int interval = int.TryParse(rule.GetValueOrDefault("INTERVAL", "1"), out var iv) && iv > 0 ? iv : 1;
        int count = int.TryParse(rule.GetValueOrDefault("COUNT", "0"), out var cn) ? cn : 0;
        DateTime until = to;
        if (rule.TryGetValue("UNTIL", out var un) && ParseDate(un, "", out var ud, out _)) until = ud < to ? ud : to;
        var byDay = rule.TryGetValue("BYDAY", out var bd)
            ? bd.Split(',').Select(x => Regex.Match(x, "(MO|TU|WE|TH|FR|SA|SU)$").Value).Where(x => x.Length > 0)
                .Select(x => (DayOfWeek)Array.IndexOf(new[] { "SU", "MO", "TU", "WE", "TH", "FR", "SA" }, x)).ToHashSet()
            : null;
        int made = 0, guard = 0;
        var d = start.Date;
        while (d <= until.Date && guard++ < 3000)
        {
            IEnumerable<DateTime> days = freq == "WEEKLY" && byDay is { Count: > 0 }
                ? Enumerable.Range(0, 7).Select(k => d.AddDays(k - (int)d.DayOfWeek)).Where(x => byDay.Contains(x.DayOfWeek) && x >= start.Date)
                : new[] { d };
            foreach (var x in days.OrderBy(x => x))
            {
                if (x > until.Date) break;
                if (count > 0 && made >= count) yield break;
                made++;
                if (x >= from && !exdates.Contains(x)) yield return new Ev { Uid = uid, Title = title, Note = note, Time = time, Date = x };
            }
            d = freq switch
            {
                "DAILY" => d.AddDays(interval),
                "WEEKLY" => (byDay is { Count: > 0 } ? d.AddDays(-(int)d.DayOfWeek) : d).AddDays(7 * interval),
                "MONTHLY" => start.Date.AddMonths(interval * (guard)),
                "YEARLY" => start.Date.AddYears(interval * (guard)),
                _ => until.AddDays(1)
            };
        }
    }

    /// <summary>20261124 / 20261124T080000 / 20261124T080000Z / TZID=Asia/Seoul:… → 이 PC 시간</summary>
    internal static bool ParseDate(string v, string prm, out DateTime d, out bool allDay)
    {
        v = v.Trim();
        allDay = v.Length == 8 || prm.Contains("VALUE=DATE", StringComparison.OrdinalIgnoreCase) && !v.Contains('T');
        if (allDay) return DateTime.TryParseExact(v[..Math.Min(8, v.Length)], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        bool utc = v.EndsWith("Z");
        if (!DateTime.TryParseExact(v.TrimEnd('Z')[..Math.Min(15, v.TrimEnd('Z').Length)], "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return false;
        if (utc) { d = DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime(); return true; }
        var tz = Regex.Match(prm, "TZID=([^;]+)").Groups[1].Value.Trim('"');
        if (tz.Length > 0)
        {
            try
            {
                TimeZoneInfo zi = null;
                try { zi = TimeZoneInfo.FindSystemTimeZoneById(tz); }
                catch { if (TimeZoneInfo.TryConvertIanaIdToWindowsId(tz, out var win)) zi = TimeZoneInfo.FindSystemTimeZoneById(win); }
                if (zi != null) d = TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(d, DateTimeKind.Unspecified), zi, TimeZoneInfo.Local);
            }
            catch { }
        }
        return true;
    }
}
