using System.Net;
using System.Text;

namespace PcCare.Services;

/// <summary>
/// 일정 메일을 보고서처럼: 숫자 칸·막대그래프·표. 메일 프로그램(네이버·다음·지메일·아웃룩)은 스크립트·SVG 를 지우거나
/// 그림을 막는 경우가 많아서, 그래프도 색칠한 표 칸으로 그림 (어디서나 바로 보임)
/// </summary>
public static class MailReport
{
    const string Font = "'Malgun Gothic','맑은 고딕','Apple SD Gothic Neo',Arial,sans-serif";
    const string Ink = "#1f2430", Sub = "#6b7280", Line = "#e5e7eb", Soft = "#f6f7fb", Accent = "#4c6ef5";
    const string Good = "#2e9e5b", Bad = "#e5534b", Warn = "#f08c00", Empty = "#e9ecef";
    static readonly string[] KindHex = { "#638cff", "#ff9f43", "#2ecc71", "#eb5757", "#ab78ff", "#ffcd40", "#20bfbf", "#9696a0" };
    static readonly string[] PrioHex = { "#9aa0a6", "#4c6ef5", "#f08c00", "#e5534b" };
    static readonly string Days = "일월화수목금토";

    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string Dow(DateTime d) => Days[(int)d.DayOfWeek].ToString();
    static string KindColor(string kind)
    {
        int i = PlannerService.CategoryNames.ToList().IndexOf(kind);
        return KindHex[i < 0 ? KindHex.Length - 1 : Math.Min(i, KindHex.Length - 1)];
    }
    /// <summary>흰색과 섞은 옅은 색 (#RRGGBBAA 는 아웃룩이 못 읽어서)</summary>
    static string Tint(string hex, double keep)
    {
        int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
        int M(int c) => (int)Math.Round(255 - (255 - c) * keep);
        return $"#{M(r):x2}{M(g):x2}{M(b):x2}";
    }
    /// <summary>글자용으로 어둡게 (노랑 같은 밝은 색도 흰 바탕에서 읽히게)</summary>
    static string Shade(string hex, double keep = 0.62)
    {
        int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
        double lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255;
        if (lum < 0.55) return hex;
        int M(int c) => (int)Math.Round(c * keep);
        return $"#{M(r):x2}{M(g):x2}{M(b):x2}";
    }
    static int Pct(int a, int b) => b == 0 ? 0 : (int)Math.Round(a * 100.0 / b);

    // ------------------------------------------------------------ 조각

    static string Page(string title, string period, string body, string version) => $@"<!DOCTYPE html>
<html lang=""ko""><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width""><title>{E(title)}</title></head>
<body style=""margin:0;padding:0;background:{Soft};"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:{Soft};""><tr><td align=""center"" style=""padding:20px 10px;"">
<table role=""presentation"" width=""680"" cellpadding=""0"" cellspacing=""0"" style=""width:100%;max-width:680px;background:#ffffff;border:1px solid {Line};border-radius:10px;font-family:{Font};color:{Ink};"">
<tr><td style=""background:{Accent};border-radius:10px 10px 0 0;padding:20px 24px;"">
  <div style=""font-size:12px;color:#dbe4ff;letter-spacing:.5px;"">PC Care 일정 보고서</div>
  <div style=""font-size:22px;font-weight:bold;color:#ffffff;margin-top:4px;"">{E(title)}</div>
  <div style=""font-size:13px;color:#dbe4ff;margin-top:4px;"">{E(period)}</div>
</td></tr>
{body}
<tr><td style=""padding:16px 24px 20px;border-top:1px solid {Line};font-size:12px;color:{Sub};"">
  PC Care {E(version)} 일정·메모에서 보낸 메일입니다. 메일 알림은 일정·메모 화면에서 끄거나 바꿀 수 있습니다.
</td></tr>
</table></td></tr></table></body></html>";

    static string Section(string title, string inner, string note = "") => $@"
<tr><td style=""padding:18px 24px 4px;"">
  <div style=""font-size:15px;font-weight:bold;color:{Ink};border-left:4px solid {Accent};padding-left:8px;"">{E(title)}{(note.Length > 0 ? $@" <span style=""font-size:12px;font-weight:normal;color:{Sub};"">{E(note)}</span>" : "")}</div>
  <div style=""margin-top:10px;"">{inner}</div>
</td></tr>";

    /// <summary>숫자 칸 여러 개 (한 줄)</summary>
    static string Tiles(params (string label, string value, string sub, string color)[] t)
    {
        var sb = new StringBuilder($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr>");
        int w = 100 / t.Length;
        for (int i = 0; i < t.Length; i++)
        {
            var (label, value, sub, color) = t[i];
            sb.Append($@"<td width=""{w}%"" valign=""top"" style=""padding:{(i == 0 ? "0 4px 0 0" : i == t.Length - 1 ? "0 0 0 4px" : "0 4px")};"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:{Soft};border:1px solid {Line};border-radius:8px;""><tr><td style=""padding:12px 12px 10px;"">
<div style=""font-size:12px;color:{Sub};"">{E(label)}</div>
<div style=""font-size:24px;font-weight:bold;color:{color};margin-top:2px;"">{E(value)}</div>
<div style=""font-size:11px;color:{Sub};margin-top:2px;"">{E(sub)}</div>
</td></tr></table></td>");
        }
        return sb.Append("</tr></table>").ToString();
    }

    /// <summary>가로 막대 (여러 색 이어 붙임). total 이 0 이면 회색 빈 막대</summary>
    static string Bar(int total, int height, params (int value, string color)[] parts)
    {
        var sb = new StringBuilder($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border-radius:4px;""><tr>");
        var shown = parts.Where(p => p.value > 0).ToList();
        int sum = shown.Sum(p => p.value);
        if (total <= 0 || sum == 0) sb.Append($@"<td height=""{height}"" style=""height:{height}px;background:{Empty};border-radius:4px;font-size:1px;line-height:1px;"">&nbsp;</td>");
        else
        {
            int used = 0;
            for (int i = 0; i < shown.Count; i++)
            {
                int pct = i == shown.Count - 1 && sum >= total ? 100 - used : Math.Max(1, (int)Math.Round(shown[i].value * 100.0 / total));
                pct = Math.Min(pct, 100 - used); used += pct;
                sb.Append($@"<td width=""{pct}%"" height=""{height}"" style=""height:{height}px;background:{shown[i].color};font-size:1px;line-height:1px;"">&nbsp;</td>");
            }
            if (used < 100) sb.Append($@"<td width=""{100 - used}%"" height=""{height}"" style=""height:{height}px;background:{Empty};font-size:1px;line-height:1px;"">&nbsp;</td>");
        }
        return sb.Append("</tr></table>").ToString();
    }

    /// <summary>이름 | 막대 | 숫자 줄들</summary>
    static string BarRows(IEnumerable<(string label, string labelColor, int total, (int value, string color)[] parts, string right)> rows, int max)
    {
        var sb = new StringBuilder($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"">");
        foreach (var (label, lc, total, parts, right) in rows)
            sb.Append($@"<tr>
<td width=""120"" style=""padding:4px 8px 4px 0;font-size:13px;color:{Shade(lc)};white-space:nowrap;"">{E(label)}</td>
<td style=""padding:4px 0;"">{BarScaled(total, max, parts)}</td>
<td width=""92"" align=""right"" style=""padding:4px 0 4px 8px;font-size:12px;color:{Sub};white-space:nowrap;"">{E(right)}</td></tr>");
        return sb.Append("</table>").ToString();
    }

    /// <summary>가장 큰 줄을 100% 로 두고 비율대로 (줄마다 길이가 달라 비교가 됨)</summary>
    static string BarScaled(int total, int max, (int value, string color)[] parts)
    {
        if (max <= 0) return Bar(0, 12);
        int len = Math.Max(total > 0 ? 6 : 0, (int)Math.Round(total * 100.0 / max));
        if (len == 0) return Bar(0, 12);
        var inner = Bar(total, 12, parts);
        return len >= 100 ? inner : $@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr><td width=""{len}%"">{inner}</td><td width=""{100 - len}%"" style=""font-size:1px;"">&nbsp;</td></tr></table>";
    }

    static string Chip(string text, string color) =>
        $@"<span style=""display:inline-block;padding:1px 7px;border-radius:10px;background:{Tint(color, 0.15)};color:{Shade(color)};font-size:11px;white-space:nowrap;"">{E(text)}</span>";

    static string Legend(params (string text, string color)[] l) =>
        string.Join("&nbsp;&nbsp;", l.Select(x => $@"<span style=""font-size:12px;color:{Sub};""><span style=""display:inline-block;width:10px;height:10px;background:{x.color};border-radius:2px;""></span> {E(x.text)}</span>"));

    /// <summary>일정 표</summary>
    static string Table(IEnumerable<PlanItem> items, bool showDate, bool showStatus, int max = 40)
    {
        var list = items.Take(max).ToList();
        if (list.Count == 0) return $@"<div style=""font-size:13px;color:{Sub};"">없습니다.</div>";
        var now = DateTime.Now;
        var sb = new StringBuilder($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid {Line};border-radius:8px;border-collapse:separate;"">
<tr style=""background:{Soft};"">{(showDate ? $@"<td style=""padding:8px 10px;font-size:12px;color:{Sub};"">날짜</td>" : "")}<td style=""padding:8px 10px;font-size:12px;color:{Sub};"">시간</td><td style=""padding:8px 10px;font-size:12px;color:{Sub};"">일정</td><td style=""padding:8px 10px;font-size:12px;color:{Sub};"">분류 · 중요도</td>{(showStatus ? $@"<td align=""right"" style=""padding:8px 10px;font-size:12px;color:{Sub};"">상태</td>" : "")}</tr>");
        foreach (var i in list)
        {
            string status = i.Done ? $@"<span style=""color:{Good};font-weight:bold;"">✔ 끝냄</span>" + (i.DoneAt is DateTime da ? $@"<div style=""font-size:11px;color:{Sub};"">{da:M'/'d HH:mm}</div>" : "")
                          : i.Due < now ? $@"<span style=""color:{Bad};font-weight:bold;"">밀림</span>" : $@"<span style=""color:{Accent};"">남음</span>";
            var checks = i.Checks?.Count > 0
                ? $@"<div style=""margin-top:5px;width:160px;"">{Bar(i.Checks.Count, 6, (i.ChecksDone, Good))}</div><div style=""font-size:11px;color:{Sub};margin-top:2px;"">체크리스트 {i.ChecksDone}/{i.Checks.Count}</div>" : "";
            var note = i.Note.Length > 0 ? $@"<div style=""font-size:12px;color:{Sub};margin-top:2px;"">{E(i.Note.Length > 120 ? i.Note[..120] + "…" : i.Note).Replace("\n", "<br>")}</div>" : "";
            sb.Append($@"<tr>
{(showDate ? $@"<td valign=""top"" style=""padding:8px 10px;border-top:1px solid {Line};font-size:13px;white-space:nowrap;"">{i.Date:M'/'d}({Dow(i.Date)})</td>" : "")}
<td valign=""top"" style=""padding:8px 10px;border-top:1px solid {Line};font-size:13px;white-space:nowrap;color:{(i.HasTime ? Ink : Sub)};"">{(i.HasTime ? E(i.Time) : "하루 종일")}</td>
<td valign=""top"" style=""padding:8px 10px;border-top:1px solid {Line};font-size:13px;{(i.Done ? $"color:{Sub};" : "")}""><b>{E(i.Title)}</b>{(i.Repeat.Length > 0 ? $@" <span style=""font-size:11px;color:{Sub};"">↻ 반복</span>" : "")}{note}{checks}</td>
<td valign=""top"" style=""padding:8px 10px;border-top:1px solid {Line};"">{Chip(i.Kind, KindColor(i.Kind))}<div style=""margin-top:4px;"">{Chip(i.PriorityName, PrioHex[Math.Clamp(i.Priority, 0, 3)])}</div></td>
{(showStatus ? $@"<td valign=""top"" align=""right"" style=""padding:8px 10px;border-top:1px solid {Line};font-size:12px;white-space:nowrap;"">{status}</td>" : "")}
</tr>");
        }
        sb.Append("</table>");
        if (items.Count() > max) sb.Append($@"<div style=""font-size:12px;color:{Sub};margin-top:6px;"">… 외 {items.Count() - max}개</div>");
        return sb.ToString();
    }

    static string DDays(PlannerService p, int withinDays)
    {
        var t = DateTime.Today;
        var dd = p.PinnedDDays().Where(d => withinDays <= 0 || (d.Next - t).TotalDays <= withinDays).Take(6).ToList();
        if (dd.Count == 0) return "";
        var sb = new StringBuilder($@"<table role=""presentation"" cellpadding=""0"" cellspacing=""0""><tr>");
        foreach (var d in dd)
            sb.Append($@"<td style=""padding:0 8px 8px 0;""><table role=""presentation"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid {Line};border-radius:8px;""><tr><td style=""padding:8px 12px;"">
<div style=""font-size:18px;font-weight:bold;color:#f06292;"">{E(d.Badge)}</div><div style=""font-size:12px;color:{Ink};"">{E(d.Title)}</div><div style=""font-size:11px;color:{Sub};"">{d.Next:yyyy-MM-dd}</div></td></tr></table></td>");
        return sb.Append("</tr></table>").ToString();
    }

    /// <summary>날짜별 막대 (끝냄 초록 · 못 끝냄 빨강 · 남음 파랑)</summary>
    static string DayBars(PlannerService p, DateTime from, int days)
    {
        var now = DateTime.Now;
        var rows = Enumerable.Range(0, days).Select(k =>
        {
            var d = from.AddDays(k);
            var l = p.On(d);
            int done = l.Count(i => i.Done), late = l.Count(i => !i.Done && i.Due < now), open = l.Count - done - late;
            var label = $"{d:M'/'d} ({Dow(d)})" + (d == DateTime.Today ? " 오늘" : "");
            return (label, d == DateTime.Today ? Accent : d.DayOfWeek is DayOfWeek.Sunday ? Bad : d.DayOfWeek is DayOfWeek.Saturday ? "#3b82f6" : Ink,
                    l.Count, new[] { (done, Good), (late, Bad), (open, Accent) }, l.Count == 0 ? "일정 없음" : $"{done}/{l.Count} 끝냄");
        }).ToList();
        int max = Math.Max(1, rows.Max(r => r.Item3));
        return BarRows(rows, max) + $@"<div style=""margin-top:6px;"">{Legend(("끝냄", Good), ("못 끝냄", Bad), ("남음", Accent))}</div>";
    }

    // ------------------------------------------------------------ 주간 보고서

    public static string Weekly(PlannerService p, string version)
    {
        var t = DateTime.Today;
        var from = t.AddDays(-6);
        var past = Enumerable.Range(0, 7).SelectMany(k => p.On(from.AddDays(k))).ToList();
        var prev = Enumerable.Range(-13, 7).SelectMany(k => p.On(t.AddDays(k))).ToList();
        int done = past.Count(i => i.Done), rate = Pct(done, past.Count), prevRate = Pct(prev.Count(i => i.Done), prev.Count);
        var over = p.Overdue;
        int streak = p.Streak();
        var diff = prev.Count == 0 ? "지난주 일정 없음" : rate == prevRate ? "지난주와 같음" : $"지난주보다 {(rate > prevRate ? "▲" : "▼")} {Math.Abs(rate - prevRate)}%p";

        var body = new StringBuilder();
        body.Append(Section("한눈에 보기", Tiles(
            ("완료율", $"{rate}%", diff, rate >= 80 ? Good : rate >= 50 ? Warn : past.Count == 0 ? Sub : Bad),
            ("끝낸 일", $"{done}/{past.Count}", "지난 7일", Ink),
            ("연속 달성", $"{streak}일", "그날 일정을 다 끝낸 날", streak > 0 ? Good : Sub),
            ("밀린 일", $"{over.Count}개", over.Count > 0 ? "날짜를 다시 잡거나 끝내기" : "없음", over.Count > 0 ? Bad : Good))
            + $@"<div style=""margin-top:12px;"">{Bar(Math.Max(1, past.Count), 14, (done, Good), (past.Count - done, Bad))}</div>
<div style=""font-size:12px;color:{Sub};margin-top:4px;"">전체 {past.Count}개 중 {done}개 끝냄 · {past.Count - done}개 못 끝냄</div>"));

        body.Append(Section("날짜별", DayBars(p, from, 7)));

        // 분류별
        var kinds = past.GroupBy(i => i.Kind).Select(g => (kind: g.Key, all: g.Count(), done: g.Count(i => i.Done))).OrderByDescending(x => x.all).ToList();
        if (kinds.Count > 0)
        {
            int kmax = kinds.Max(k => k.all);
            body.Append(Section("분류별", BarRows(kinds.Select(k => (k.kind, KindColor(k.kind), k.all, new[] { (k.done, KindColor(k.kind)), (k.all - k.done, Tint(KindColor(k.kind), 0.35)) }, $"{k.done}/{k.all} · {Pct(k.done, k.all)}%")), kmax),
                "진한 색 = 끝냄, 옅은 색 = 못 끝냄"));
        }

        // 중요도별 · 시간대별
        if (past.Count > 0)
        {
            var prio = Enumerable.Range(0, 4).Reverse().Select(pr => (pr, all: past.Count(i => i.Priority == pr), done: past.Count(i => i.Priority == pr && i.Done))).Where(x => x.all > 0).ToList();
            string Slot(PlanItem i) => !i.HasTime ? "하루 종일" : i.Due.Hour < 12 ? "오전 (~12시)" : i.Due.Hour < 18 ? "오후 (12~18시)" : "저녁 (18시~)";
            var slots = new[] { "오전 (~12시)", "오후 (12~18시)", "저녁 (18시~)", "하루 종일" }.Select(s => (s, all: past.Count(i => Slot(i) == s), done: past.Count(i => Slot(i) == s && i.Done))).Where(x => x.all > 0).ToList();
            int m2 = Math.Max(prio.Max(x => x.all), slots.Max(x => x.all));
            var left = BarRows(prio.Select(x => (PlannerService.PriorityNames[x.pr], PrioHex[x.pr], x.all, new[] { (x.done, PrioHex[x.pr]), (x.all - x.done, Tint(PrioHex[x.pr], 0.35)) }, $"{x.done}/{x.all}")), m2);
            var right = BarRows(slots.Select(x => (x.s, Ink, x.all, new[] { (x.done, Accent), (x.all - x.done, Tint(Accent, 0.35)) }, $"{x.done}/{x.all}")), m2);
            body.Append(Section("중요도별 · 시간대별", $@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr>
<td width=""50%"" valign=""top"" style=""padding-right:10px;""><div style=""font-size:12px;color:{Sub};margin-bottom:4px;"">중요도</div>{left}</td>
<td width=""50%"" valign=""top"" style=""padding-left:10px;""><div style=""font-size:12px;color:{Sub};margin-bottom:4px;"">시간대</div>{right}</td></tr></table>"));

            // 체크리스트
            var withChecks = past.Where(i => i.Checks?.Count > 0).ToList();
            if (withChecks.Count > 0)
            {
                int ca = withChecks.Sum(i => i.Checks.Count), cd = withChecks.Sum(i => i.ChecksDone);
                body.Append(Section("체크리스트", Bar(ca, 12, (cd, Good)) + $@"<div style=""font-size:12px;color:{Sub};margin-top:4px;"">체크리스트가 있는 일정 {withChecks.Count}개 · 할 일 {ca}개 중 {cd}개 체크 ({Pct(cd, ca)}%)</div>"));
            }
        }

        body.Append(Section($"끝낸 일 {done}개", Table(past.Where(i => i.Done).OrderBy(i => i.Due), true, true), "이번 주에 소화한 일정"));
        var miss = past.Where(i => !i.Done).OrderBy(i => i.Due).ToList();
        if (miss.Count > 0) body.Append(Section($"못 끝낸 일 {miss.Count}개", Table(miss, true, true)));
        var olderOver = over.Where(i => i.Date.Date < from).OrderBy(i => i.Due).ToList();
        if (olderOver.Count > 0) body.Append(Section($"그 전부터 밀린 일 {olderOver.Count}개", Table(olderOver, true, true, 15)));

        var next = Enumerable.Range(1, 7).SelectMany(k => p.On(t.AddDays(k))).ToList();
        body.Append(Section($"다음 7일 · 일정 {next.Count}개", DayBarsFuture(p, t.AddDays(1)) + $@"<div style=""margin-top:12px;"">{Table(next.OrderBy(i => i.Due), true, false)}</div>"));
        var dd = DDays(p, 14);
        if (dd.Length > 0) body.Append(Section("2주 안 디데이", dd));

        return Page("주간 돌아보기", $"{from:yyyy년 M월 d일}({Dow(from)}) ~ {t:M월 d일}({Dow(t)})", body.ToString(), version);
    }

    /// <summary>앞으로 7일 날짜별 개수 (중요도 높음 이상은 주황)</summary>
    static string DayBarsFuture(PlannerService p, DateTime from)
    {
        var rows = Enumerable.Range(0, 7).Select(k =>
        {
            var d = from.AddDays(k);
            var l = p.On(d);
            int hi = l.Count(i => i.Priority >= 2);
            return ($"{d:M'/'d} ({Dow(d)})", d.DayOfWeek is DayOfWeek.Sunday ? Bad : d.DayOfWeek is DayOfWeek.Saturday ? "#3b82f6" : Ink,
                    l.Count, new[] { (hi, Warn), (l.Count - hi, Accent) }, l.Count == 0 ? "없음" : $"{l.Count}개" + (hi > 0 ? $" · 중요 {hi}" : ""));
        }).ToList();
        return BarRows(rows, Math.Max(1, rows.Max(r => r.Item3))) + $@"<div style=""margin-top:6px;"">{Legend(("중요·긴급", Warn), ("보통·낮음", Accent))}</div>";
    }

    // ------------------------------------------------------------ 하루 보고서

    public static string Daily(PlannerService p, DateTime day, string version)
    {
        var items = p.On(day).OrderBy(i => i.HasTime ? 0 : 1).ThenBy(i => i.Due).ToList();
        var now = DateTime.Now;
        int done = items.Count(i => i.Done), left = items.Count - done;
        bool today = day.Date == DateTime.Today;
        var over = today ? p.Overdue.Where(i => i.Date.Date < day.Date).OrderBy(i => i.Due).ToList() : new List<PlanItem>();
        var nextTimed = items.Where(i => !i.Done && i.HasTime && i.Due >= now).OrderBy(i => i.Due).FirstOrDefault();
        int hi = items.Count(i => !i.Done && i.Priority >= 2);

        var body = new StringBuilder();
        body.Append(Section("한눈에 보기", Tiles(
            ("오늘 일정", $"{items.Count}개", items.Count == 0 ? "비어 있음" : $"시간 정해진 일 {items.Count(i => i.HasTime)}개", Ink),
            ("남은 일", $"{left}개", done > 0 ? $"끝냄 {done}개" : "아직 시작 전", left > 0 ? Accent : Good),
            ("중요·긴급", $"{hi}개", hi > 0 ? "먼저 챙기기" : "없음", hi > 0 ? Warn : Sub),
            ("밀린 일", $"{over.Count}개", over.Count > 0 ? "지난 날짜에서 넘어옴" : "없음", over.Count > 0 ? Bad : Good))
            + (nextTimed != null ? $@"<div style=""margin-top:12px;padding:10px 12px;background:#edf2ff;border-radius:8px;font-size:13px;"">⏱ 첫 일정: <b>{E(nextTimed.Time)} {E(nextTimed.Title)}</b></div>" : "")));

        if (items.Count > 0)
        {
            // 분류 구성 막대
            var kinds = items.GroupBy(i => i.Kind).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
            body.Append(Section("오늘 일정 구성", Bar(items.Count, 14, kinds.Select(k => (k.Item2, KindColor(k.Key))).ToArray())
                + $@"<div style=""margin-top:6px;"">{Legend(kinds.Select(k => ($"{k.Key} {k.Item2}", KindColor(k.Key))).ToArray())}</div>"));
            body.Append(Section("오늘 일정", Table(items, false, true, 60)));
        }
        else body.Append(Section("오늘 일정", $@"<div style=""font-size:13px;color:{Sub};"">달력에 적힌 일정이 없습니다.</div>"));

        if (today)
        {
            var picks = p.Recommend(5);
            if (picks.Count > 0)
            {
                var sb = new StringBuilder($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"">");
                int n = 0;
                foreach (var k in picks)
                    sb.Append($@"<tr><td width=""28"" valign=""top"" style=""padding:5px 0;""><div style=""width:22px;height:22px;line-height:22px;text-align:center;border-radius:11px;background:{Accent};color:#fff;font-size:12px;font-weight:bold;"">{++n}</div></td>
<td style=""padding:5px 0 5px 6px;font-size:13px;""><b>{E(k.Item.Title)}</b> {Chip(k.Group, Accent)}<div style=""font-size:12px;color:{Sub};"">{E(k.Why)}</div></td></tr>");
                body.Append(Section("먼저 할 일 (추천 순서)", sb.Append("</table>").ToString()));
            }
            if (over.Count > 0) body.Append(Section($"밀린 일 {over.Count}개", Table(over, true, true, 15)));
            // 이번 주 진행 (월~일)
            var monday = day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            body.Append(Section("이번 주 진행", DayBars(p, monday, 7)));
            var dd = DDays(p, 0);
            if (dd.Length > 0) body.Append(Section("디데이", dd));
        }
        return Page($"{day:M월 d일}({Dow(day)}) 일정", $"{day:yyyy년 M월 d일} {Dow(day)}요일", body.ToString(), version);
    }
}
