using System.Net.Security;
using System.Net.Sockets;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 일정 알림 메일: 사용자의 메일 계정(SMTP)으로 사용자에게 보냄.
/// 구글·네이버는 앱 비밀번호/SMTP 사용 설정이 필요. 비밀번호는 이 PC 에서만 풀 수 있게 암호화해 저장.
/// System.Net.Mail 은 465(SSL 바로 연결)를 못 해서 작은 SMTP 클라이언트를 직접 씀 (465·587 둘 다).
/// </summary>
public sealed class MailService
{
    readonly AppHost H;
    System.Threading.Timer _daily;
    public MailService(AppHost h) => H = h;

    public static readonly (string name, string host, int port, string help)[] Presets =
    {
        ("구글 (Gmail)", "smtp.gmail.com", 587, "구글은 일반 비밀번호로는 안 됩니다: 구글 계정 → 보안 → 2단계 인증 켜기 → '앱 비밀번호'(아래 버튼)에서 16자리를 만들어 비밀번호 칸에 (띄어쓰기 없이)."),
        ("네이버", "smtp.naver.com", 465, "① 네이버 메일 → 환경설정 → POP3/IMAP 설정 → 'IMAP/SMTP 사용'을 '사용함'. ② 2단계 인증을 쓰면: 네이버 내정보 → 보안설정 → 2단계 인증 '관리' → '애플리케이션 비밀번호 관리' → 종류 '직접 입력'(예: PC Care) → 생성된 비밀번호를 비밀번호 칸에. 계정 칸은 네이버 아이디."),
        ("다음·카카오", "smtp.daum.net", 465, "① 다음 메일 → 환경설정 → IMAP/SMTP → 사용함. ② 카카오 계정 2단계 인증을 쓰면: 카카오계정 → 계정 보안 → 2단계 인증 → '앱 비밀번호'를 만들어 넣으세요. 계정 칸은 다음 메일 주소."),
        ("아웃룩·핫메일", "smtp-mail.outlook.com", 587, "마이크로소프트 계정에 2단계 인증이 켜져 있으면 '앱 암호'를 만들어 넣으세요."),
        ("직접 입력", "", 587, "회사 메일 등: 메일 관리자에게 SMTP 서버 주소와 포트를 물어보세요."),
    };

    /// <summary>앱 비밀번호 만드는 곳 (메일 종류별)</summary>
    public static string AppPasswordUrl(string host) => host switch
    {
        "smtp.gmail.com" => "https://myaccount.google.com/apppasswords",
        "smtp.naver.com" => "https://nid.naver.com/user2/help/myInfoV2?m=viewSecurity&lang=ko_KR",
        "smtp.daum.net" => "https://accounts.kakao.com/weblogin/account/security",
        _ => "https://account.live.com/proofs/AppPassword"
    };

    /// <summary>받는 메일 포트(POP3·IMAP)를 넣었으면 보내는 포트로</summary>
    public static int FixPort(int port) => port is 995 or 993 or 110 or 143 or 0 ? 465 : port;

    public bool Ready => H.S.MailTo.Contains('@') && (H.S.MailMethod == "outlook" || (H.S.MailHost.Length > 0 && H.S.MailUser.Length > 0 && H.S.MailPassProtected.Length > 0));

    /// <summary>마지막 SMTP 연결 기록 (비밀번호는 가림) — 어디서 막혔는지 보기</summary>
    public static readonly List<string> LastLog = new();

    // ------------------------------------------------------------ 아웃룩 프로그램으로 보내기

    public static bool OutlookInstalled => Type.GetTypeFromProgID("Outlook.Application") != null;

    /// <summary>PC 에 설치된 (클래식) 아웃룩으로 보냄. 아웃룩에 로그인된 계정이 보내므로 앱 비밀번호가 필요 없음</summary>
    static Task SendViaOutlookAsync(string to, string subject, string body, string html = null)
    {
        var tcs = new TaskCompletionSource();
        var th = new Thread(() =>
        {
            try
            {
                var t = Type.GetTypeFromProgID("Outlook.Application") ?? throw new Exception("이 PC 에 아웃룩(Microsoft Outlook) 프로그램이 없습니다. '내 메일 계정' 방식을 쓰세요. (새 아웃룩 앱은 지원하지 않습니다)");
                dynamic app = Activator.CreateInstance(t);
                dynamic mail = app.CreateItem(0);
                mail.To = to; mail.Subject = subject; if (html != null) mail.HTMLBody = html; else mail.Body = body;
                mail.Send();
                tcs.SetResult();
            }
            catch (Exception ex) { tcs.SetException(ex is System.Runtime.InteropServices.COMException ? new Exception("아웃룩으로 보내지 못했습니다: " + ex.Message + " (아웃룩을 한 번 켜서 계정 로그인을 확인하세요)") : ex); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.IsBackground = true;
        th.Start();
        return tcs.Task;
    }

    // ------------------------------------------------------------ 보내기

    public async Task SendAsync(string subject, string body, string html = null)
    {
        var s = H.S;
        if (!Ready) throw new Exception("메일 설정이 비어 있습니다. 일정·메모 화면의 '메일 알림'에서 받는 주소와 보내는 계정을 넣어 주세요.");
        if (s.MailMethod == "outlook") { await SendViaOutlookAsync(s.MailTo, subject, body, html); Log.Act($"메일 보냄(아웃룩): {subject}"); return; }
        var pass = Secret.Unprotect(s.MailPassProtected) ?? "";
        var from = s.MailUser.Contains('@') ? s.MailUser : s.MailUser + "@" + DomainOf(s.MailHost);
        int port = FixPort(s.MailPort);
        // 로그인 아이디: 네이버는 아이디만, 그 밖은 전체 주소가 보통. 거절되면 다른 형태로 한 번 더
        var user = s.MailUser.Trim();
        var alt = user.Contains('@') ? user[..user.IndexOf('@')] : user + "@" + DomainOf(s.MailHost);
        if (s.MailHost == "smtp.naver.com" && user.Contains('@')) (user, alt) = (alt, user);
        async Task Try(int p)
        {
            try { await SmtpSendAsync(s.MailHost, p, user, pass, from, s.MailTo, subject, body, html: html); }
            catch (Exception ex) when (ex.Message.StartsWith("로그인 실패"))
            {
                LastLog.Add($"— 아이디를 '{alt}' 형태로 다시 시도");
                await SmtpSendAsync(s.MailHost, p, alt, pass, from, s.MailTo, subject, body, append: true, html: html);
            }
        }
        try { await Try(port); }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or TimeoutException)
        {
            // 연결이 안 되면 다른 보내는 포트로 한 번 더 (465 ↔ 587)
            int other = port == 465 ? 587 : 465;
            try { await Try(other); port = other; }
            catch (Exception ex2) when (ex2 is SocketException or IOException or OperationCanceledException or TimeoutException)
            { throw new Exception($"메일 서버({s.MailHost})에 연결하지 못했습니다 (포트 {port}, {other} 둘 다). 서버 주소를 확인하고, 회사·학교 인터넷이면 메일 포트가 막혀 있을 수 있습니다."); }
        }
        if (port != s.MailPort) { s.MailPort = port; H.Save(); }
        Log.Act($"메일 보냄: {subject}");
    }

    static string DomainOf(string host) => host switch
    {
        "smtp.naver.com" => "naver.com", "smtp.gmail.com" => "gmail.com", "smtp.daum.net" => "daum.net",
        _ => host.StartsWith("smtp.") ? host[5..] : host
    };

    public static string ItemText(PlanItem i, PlannerService p)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"■ {i.Title}");
        sb.AppendLine($"· 날짜: {i.Date:yyyy년 M월 d일} ({"일월화수목금토"[(int)i.Date.DayOfWeek]}) {(i.HasTime ? i.Time : "하루 종일")}");
        sb.AppendLine($"· 중요도: {i.PriorityName} · 분류: {i.Kind}" + (i.Repeat.Length > 0 ? " · 반복" : ""));
        if (i.Note.Length > 0) sb.AppendLine($"· 메모: {i.Note}");
        if (i.Checks.Count > 0)
        {
            sb.AppendLine($"· 체크리스트 {i.ChecksDone}/{i.Checks.Count}:");
            foreach (var c in i.Checks) sb.AppendLine($"   {(c.Done ? "[v]" : "[ ]")} {c.Text}");
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------ 맞추는 PC 중 한 대만 보내기

    /// <summary>
    /// 달력을 맞추는 PC(네이버 캘린더 같은 달력 서버 또는 공유 폴더)가 여러 대면, 정해진 메일(아침 요약·주간·알람)은 한 대만 보냄.
    /// 먼저 '보냄 표시'를 남긴 PC 가 보내고 나머지는 건너뜀. 맞추는 곳이 없거나 확인이 안 되면 이 PC 가 보냄 (메일이 빠지지 않게)
    /// </summary>
    public async Task<bool> ShouldSendAsync(string key, string what)
    {
        var s = H.S;
        var me = Environment.MachineName;
        void Note(string t) { s.MailClaimNote = $"{DateTime.Now:M'/'d HH:mm} {what}: {t}"; H.Save(); Log.Info("메일 한 대만: " + s.MailClaimNote); }
        if (s.MailSender == "never") { Note("이 PC 는 보내지 않게 정해 둠"); return false; }
        if (s.MailSender == "this") return true;
        bool dav = H.CalDav.Enabled, folder = H.PlanSync.Enabled;
        if (!dav && !folder) return true;
        // PC 마다 조금씩 다른 때에 확인 (동시에 확인하는 일을 줄임). 공유 폴더는 다른 PC 에 퍼지는 데 시간이 걸려서 더 길게
        int rank = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(me))[0] % 8;
        await Task.Delay(TimeSpan.FromSeconds(dav ? rank * 4 : rank * 30));
        (bool mine, string who)? r = null;
        if (dav) r = await H.CalDav.ClaimMailAsync(key, me);
        if (r == null && folder) r = await ClaimInFolderAsync(key, me);
        if (r == null) { Note("다른 PC 확인이 안 돼서 이 PC 가 보냄"); return true; }
        Note(r.Value.mine ? "이 PC 가 보냄" : $"'{r.Value.who}' 에서 보내서 이 PC 는 건너뜀");
        if (r.Value.mine && dav && key.StartsWith("daily-")) _ = H.CalDav.CleanupMailClaimsAsync();
        return r.Value.mine;
    }

    /// <summary>공유 폴더에 표시 파일. 동시에 만들어져 사본이 생기면 이름이 앞서는 PC 가 보냄</summary>
    async Task<(bool mine, string who)?> ClaimInFolderAsync(string key, string me)
    {
        try
        {
            var dir = Path.Combine(H.S.PlanSyncFolder, "PcCare_메일발송");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "*.txt").Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddDays(-10))) try { File.Delete(old); } catch { }
            var path = Path.Combine(dir, key + ".txt");
            var nonce = Guid.NewGuid().ToString("N");
            try
            {
                using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                var b = Encoding.UTF8.GetBytes($"{me}|{nonce}|{DateTime.Now:yyyy-MM-dd HH:mm}");
                await fs.WriteAsync(b);
            }
            catch (IOException) { }
            await Task.Delay(4000);
            // 구름 저장소가 동시에 만든 것을 'key (1).txt' 처럼 사본으로 남길 수 있음 → 모두 읽고 이름 순서로 한 대
            var owners = Directory.GetFiles(dir, key + "*.txt").Select(f => { try { return File.ReadAllText(f).Split('|'); } catch { return Array.Empty<string>(); } })
                                  .Where(p => p.Length >= 2).ToList();
            if (owners.Count == 0) return null;
            var win = owners.OrderBy(p => p[0], StringComparer.Ordinal).ThenBy(p => p[1], StringComparer.Ordinal).First();
            return (win[0] == me, win[0]);
        }
        catch (Exception ex) { Log.Warn("메일 표시 파일: " + ex.Message); return null; }
    }

    /// <summary>알람 시간에 보내는 메일</summary>
    public async Task<string> SendAlarmAsync(PlanItem i)
    {
        try
        {
            if (!await ShouldSendAsync($"alarm-{i.Id}-{i.AlarmAt:yyyyMMddHHmm}", $"알람 메일 '{i.Title}'")) return null;
            var left = i.Due - DateTime.Now;
            var when = !i.HasTime ? "오늘" : left.TotalMinutes > 1 ? (left.TotalHours >= 1 ? $"{left.TotalHours:0.#}시간 뒤" : $"{(int)left.TotalMinutes}분 뒤") : "지금";
            await SendAsync($"[PC Care 일정] {when}: {i.Title}", ItemText(i, H.Planner) + Footer());
            return null;
        }
        catch (Exception ex) { Log.Warn("알람 메일: " + ex.Message); return ex.Message; }
    }

    /// <summary>그날 달력에 적힌 일정이 있는지 (숨긴 분류·숨긴 일정은 없는 것으로 봄)</summary>
    public bool HasPlans(DateTime day) => H.Planner.On(day).Count > 0;

    /// <summary>오늘(또는 고른 날) 일정 요약 메일</summary>
    public async Task SendDayAsync(DateTime day)
    {
        var p = H.Planner;
        var items = p.On(day);
        var sb = new StringBuilder();
        sb.AppendLine($"{day:yyyy년 M월 d일} ({"일월화수목금토"[(int)day.DayOfWeek]}) 일정 {items.Count}개" + (items.Count(x => x.Done) > 0 ? $" (완료 {items.Count(x => x.Done)}개)" : ""));
        sb.AppendLine();
        foreach (var i in items) sb.AppendLine((i.Done ? "[완료] " : "") + ItemText(i, p));
        if (items.Count == 0) sb.AppendLine("일정이 없습니다.");
        if (day.Date == DateTime.Today)
        {
            var over = p.Overdue;
            if (over.Count > 0) { sb.AppendLine($"\n밀린 일 {over.Count}개:"); foreach (var o in over.Take(10)) sb.AppendLine($"· {o.Date:M'/'d} {o.Title}"); }
            var picks = p.Recommend(5);
            if (picks.Count > 0) { sb.AppendLine("\n먼저 할 일 (추천):"); int n = 0; foreach (var k in picks) sb.AppendLine($"{++n}. {k.Item.Title} [{k.Group}] {k.Why}"); }
            var dd = p.PinnedDDays().Take(5).ToList();
            if (dd.Count > 0) { sb.AppendLine("\n디데이:"); foreach (var d in dd) sb.AppendLine($"· {d.Badge} {d.Title}"); }
        }
        await SendAsync($"[PC Care 일정] {day:M월 d일}({"일월화수목금토"[(int)day.DayOfWeek]}) 일정 {items.Count}개 · 남은 일 {items.Count(x => !x.Done)}개", sb + Footer(),
            H.S.MailHtml ? MailReport.Daily(p, day, AppInfo.VersionLabel) : null);
    }

    /// <summary>지난 7일 + 다음 7일에 일정이 하나라도 있는지</summary>
    public bool HasWeekPlans() => Enumerable.Range(-6, 14).Any(k => H.Planner.On(DateTime.Today.AddDays(k)).Count > 0);

    /// <summary>주간 돌아보기: 지난 7일 끝낸 일·못 끝낸 일·분류·연속 달성 + 다음 7일 미리보기</summary>
    public async Task SendWeekAsync()
    {
        var p = H.Planner;
        var t = DateTime.Today;
        var past = Enumerable.Range(-6, 7).SelectMany(k => p.On(t.AddDays(k))).ToList();
        int done = past.Count(i => i.Done);
        var sb = new StringBuilder();
        sb.AppendLine($"이번 주 돌아보기 ({t.AddDays(-6):M'/'d} ~ {t:M'/'d})");
        sb.AppendLine();
        sb.AppendLine(past.Count == 0 ? "지난 7일에는 일정이 없었습니다." : $"끝낸 일 {done}/{past.Count}개 (완료율 {done * 100 / past.Count}%)");
        int streak = p.Streak();
        if (streak > 0) sb.AppendLine($"연속 달성: {streak}일 연속으로 그날 일정을 다 끝냄");
        var miss = past.Where(i => !i.Done).OrderBy(i => i.Due).ToList();
        if (miss.Count > 0)
        {
            sb.AppendLine($"\n못 끝낸 일 {miss.Count}개:");
            foreach (var i in miss.Take(10)) sb.AppendLine($"· {i.Date:M'/'d} {i.Title} [{i.Kind} · {i.PriorityName}]");
        }
        var kinds = past.GroupBy(i => i.Kind).Select(g => (g.Key, g.Count(), g.Count(i => i.Done))).OrderByDescending(x => x.Item2).ToList();
        if (kinds.Count > 0)
        {
            sb.AppendLine("\n분류별:");
            foreach (var (k, n, d) in kinds) sb.AppendLine($"· {k}: {n}개 (끝냄 {d})");
        }
        sb.AppendLine("\n다음 7일:");
        int any = 0;
        for (int k = 1; k <= 7; k++)
        {
            var day = t.AddDays(k);
            var l = p.On(day);
            if (l.Count == 0) continue;
            any++;
            sb.AppendLine($"[{day:M'/'d} ({"일월화수목금토"[(int)day.DayOfWeek]})]");
            foreach (var i in l) sb.AppendLine($"  · {(i.HasTime ? i.Time + " " : "")}{i.Title}{(i.Priority >= 2 ? " ★" : "")}{(i.Checks.Count > 0 ? " " + i.ChecksText : "")}");
        }
        if (any == 0) sb.AppendLine("  일정이 없습니다.");
        var over = p.Overdue;
        if (over.Count > 0) sb.AppendLine($"\n아직 밀린 일 {over.Count}개 — 날짜를 다시 잡거나 끝내세요.");
        var dd = p.PinnedDDays().Where(d => (d.Next - t).TotalDays <= 14).Take(5).ToList();
        if (dd.Count > 0) { sb.AppendLine("\n2주 안 디데이:"); foreach (var d in dd) sb.AppendLine($"· {d.Badge} {d.Title}"); }
        await SendAsync($"[PC Care 일정] 주간 보고서 {t.AddDays(-6):M'/'d}~{t:M'/'d} · 완료율 {(past.Count == 0 ? 0 : done * 100 / past.Count)}% ({done}/{past.Count})", sb + Footer(),
            H.S.MailHtml ? MailReport.Weekly(p, AppInfo.VersionLabel) : null);
    }

    static string Footer() => $"\n—\nPC Care {AppInfo.VersionLabel} 일정·메모에서 보낸 메일입니다. (메일 알림은 일정·메모 화면에서 끌 수 있습니다)";

    // ------------------------------------------------------------ 매일 아침 요약

    public void Start()
    {
        _daily?.Dispose();
        _daily = new System.Threading.Timer(_ => H.Ui?.Post(async __ =>
        {
            await WeeklyCheck(); // 주간 메일은 아침 요약과 따로
            try
            {
            var s = H.S;
            if (!s.MailDaily || !Ready) return;
            if (!TimeSpan.TryParse(s.MailDailyTime, out var at)) at = new TimeSpan(7, 30, 0);
            var now = DateTime.Now;
            if (now.TimeOfDay < at || s.MailDailyLast.Date == now.Date) return;
            if (now.TimeOfDay > at + TimeSpan.FromHours(4)) { s.MailDailyLast = now.Date; H.Save(); return; } // 너무 늦게 켰으면 건너뜀
            s.MailDailyLast = now.Date; H.Save();
            if (s.MailDailySkipEmpty && !HasPlans(now.Date)) { Log.Info("오늘 달력에 일정이 없어 아침 요약 메일을 보내지 않음"); return; }
            if (!await ShouldSendAsync($"daily-{now:yyyyMMdd}", "아침 요약")) return;
            try { await SendDayAsync(now.Date); } catch (Exception ex) { Log.Warn("요약 메일: " + ex.Message); H.Notify("요약 메일 실패", ex.Message, true, "planner"); }
            }
            catch (Exception ex) { Log.Warn("요약 메일 확인: " + ex.Message); }
        }, null), null, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1));
    }

    /// <summary>일요일 정한 시간에 주간 돌아보기 (일정이 없는 주는 '일정이 없는 날은 보내지 않기'를 따름)</summary>
    async Task WeeklyCheck()
    {
        try
        {
            var s = H.S;
            if (!s.MailWeekly || !Ready) return;
            var now = DateTime.Now;
            if (now.DayOfWeek != DayOfWeek.Sunday || s.MailWeeklyLast.Date == now.Date) return;
            if (!TimeSpan.TryParse(s.MailWeeklyTime, out var at)) at = new TimeSpan(20, 0, 0);
            if (now.TimeOfDay < at) return;
            s.MailWeeklyLast = now.Date; H.Save();
            if (now.TimeOfDay > at + TimeSpan.FromHours(4)) return; // 너무 늦게 켰으면 건너뜀
            if (s.MailDailySkipEmpty && !HasWeekPlans()) { Log.Info("일정이 없는 주라 주간 돌아보기 메일을 보내지 않음"); return; }
            if (!await ShouldSendAsync($"weekly-{now:yyyyMMdd}", "주간 보고서")) return;
            await SendWeekAsync();
        }
        catch (Exception ex) { Log.Warn("주간 메일: " + ex.Message); H.Notify("주간 돌아보기 메일 실패", ex.Message, true, "planner"); }
    }

    public void Stop() { _daily?.Dispose(); _daily = null; }

    // ------------------------------------------------------------ SMTP

    static async Task SmtpSendAsync(string host, int port, string user, string pass, string from, string to, string subject, string body, bool append = false, string html = null)
    {
        lock (LastLog) { if (!append) LastLog.Clear(); LastLog.Add($"{DateTime.Now:HH:mm:ss} {host}:{port} 연결 ({(port == 465 ? "SSL" : "STARTTLS")})"); }
        void Note(string s) { lock (LastLog) { LastLog.Add(s); if (LastLog.Count > 80) LastLog.RemoveAt(0); } }
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await tcp.ConnectAsync(host, port, cts.Token);
        Stream stream = tcp.GetStream();
        if (port == 465)
        {
            var ssl = new SslStream(stream);
            await ssl.AuthenticateAsClientAsync(host);
            stream = ssl;
        }
        var rd = new StreamReader(stream, Encoding.ASCII);
        async Task<string> Read(string expect)
        {
            string line, all = "";
            do { line = await rd.ReadLineAsync(cts.Token) ?? throw new Exception("메일 서버 연결이 끊겼습니다."); all += line + "\n"; }
            while (line.Length > 3 && line[3] == '-');
            Note("← " + all.Trim().Replace("\n", " / "));
            if (!all.StartsWith(expect)) throw new Exception(Explain(all.Trim()));
            return all;
        }
        int authStep = 0;
        async Task Cmd(string c, string expect)
        {
            Note("→ " + (authStep == 2 ? "(비밀번호 가림)" : authStep == 1 ? $"(아이디 {user})" : c));
            if (authStep > 0) authStep = authStep == 1 ? 2 : 0;
            var b = Encoding.ASCII.GetBytes(c + "\r\n");
            await stream.WriteAsync(b, cts.Token);
            await Read(expect);
        }
        await Read("220");
        await Cmd("EHLO pccare", "250");
        if (port != 465)
        {
            await Cmd("STARTTLS", "220");
            var ssl = new SslStream(stream);
            await ssl.AuthenticateAsClientAsync(host);
            stream = ssl;
            rd = new StreamReader(stream, Encoding.ASCII);
            await Cmd("EHLO pccare", "250");
        }
        await Cmd("AUTH LOGIN", "334");
        authStep = 1;
        await Cmd(Convert.ToBase64String(Encoding.UTF8.GetBytes(user)), "334");
        await Cmd(Convert.ToBase64String(Encoding.UTF8.GetBytes(pass)), "235");
        await Cmd($"MAIL FROM:<{from}>", "250");
        await Cmd($"RCPT TO:<{to}>", "250");
        await Cmd("DATA", "354");
        string B(string s) => "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?=";
        var msg = new StringBuilder();
        msg.Append($"From: {B("PC Care 일정")} <{from}>\r\n");
        msg.Append($"To: <{to}>\r\n");
        msg.Append($"Subject: {B(subject)}\r\n");
        msg.Append($"Date: {DateTime.UtcNow:r}\r\n");
        void B64(string text)
        {
            var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").Replace("\n", "\r\n")));
            for (int i = 0; i < b64.Length; i += 76) msg.Append(b64.Substring(i, Math.Min(76, b64.Length - i))).Append("\r\n");
        }
        if (html == null)
        {
            msg.Append("MIME-Version: 1.0\r\nContent-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n");
            B64(body);
        }
        else
        {
            // 글자만 보는 메일 프로그램용 본문 + 보고서(HTML) 본문
            var bd = "pccare-" + Guid.NewGuid().ToString("N");
            msg.Append($"MIME-Version: 1.0\r\nContent-Type: multipart/alternative; boundary=\"{bd}\"\r\n\r\n");
            msg.Append($"--{bd}\r\nContent-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n");
            B64(body);
            msg.Append($"--{bd}\r\nContent-Type: text/html; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n");
            B64(html);
            msg.Append($"--{bd}--\r\n");
        }
        msg.Append(".\r\n");
        var data = Encoding.ASCII.GetBytes(msg.ToString());
        await stream.WriteAsync(data, cts.Token);
        await Read("250");
        try { await Cmd("QUIT", "221"); } catch { }
    }

    static string Explain(string reply)
    {
        if (reply.StartsWith("535") || reply.Contains("Authentication", StringComparison.OrdinalIgnoreCase) || reply.StartsWith("534"))
            return "로그인 실패: 아이디·비밀번호가 거절되었습니다. ① 메일 환경설정에서 IMAP/SMTP 사용을 켰는지 ② 2단계 인증을 쓰면 로그인 비밀번호 대신 '앱(애플리케이션) 비밀번호'를 넣었는지 ③ 네이버는 계정 칸에 아이디만 넣어 보세요. (" + reply + ")";
        if (reply.StartsWith("550") || reply.StartsWith("553")) return "받는 주소나 보내는 주소가 거절되었습니다 (" + reply + ")";
        return "메일 서버 응답: " + reply;
    }
}
