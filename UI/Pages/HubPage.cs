using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>
/// 묶음 메뉴의 첫 화면: 맨 위 '종합 분석'(이 묶음에서 지금 손볼 것을 한 번에 보고 고치기) + 안에 든 기능 바로 가기
/// </summary>
public sealed class HubPage : Page
{
    readonly string _id;
    readonly Stack _cards = new(false) { Gap = Theme.S(10) };
    readonly Stack _rows = new(false) { Gap = Theme.S(6) };
    readonly Label _anaSum = Theme.Lbl("", Theme.Bold, Theme.Text);
    readonly Label _anaRes;
    readonly FlatBtn _anaBtn, _fixAll;
    bool _analyzed, _busy;
    List<Row> _last = new();

    sealed record Row(Severity Sev, string Text, string Page, string FixLabel = null, Func<Task<string>> Fix = null);

    static bool HasAnalysis(string id) => id is "speed" or "restore" or "apps" or "storage" or "security";

    public HubPage(AppHost h, string id, string title, string subtitle) : base(h, title, subtitle)
    {
        _id = id;
        _anaRes = Result();
        if (HasAnalysis(id))
        {
            var ana = new Card("종합 분석", "이 묶음에서 지금 손볼 것을 한 번에 보여 줍니다. 바로 고칠 수 있는 것은 '고치기', 자세히 볼 것은 '열기'.");
            _anaBtn = Theme.Btn("다시 분석", async (_, _) => await Analyze(), true, "\uE721");
            _fixAll = Theme.Btn("안전한 것 모두 고치기", async (_, _) => await FixAll(), false, "\uE90F");
            ana.Add(Theme.Row(_anaBtn, _fixAll));
            ana.Add(_anaSum);
            ana.Add(_rows);
            ana.Add(_anaRes);
            Add(ana);
        }
        Add(Theme.Lbl("안에 든 기능", Theme.Big, Theme.Text));
        Add(_cards);
        Fill();
    }

    public override void OnShow()
    {
        Fill();
        if (HasAnalysis(_id) && !_analyzed) _ = Analyze();
    }

    void Fill()
    {
        _cards.SuspendLayout();
        foreach (Control c in _cards.Controls.Cast<Control>().ToList()) c.Dispose();
        _cards.Controls.Clear();
        foreach (var p in H.Features.Pages.Where(p => p.Parent == _id && !H.S.HiddenPages.Contains(p.Id) && (p.Id != "publish" || H.IsPublisher)).OrderBy(p => p.Order))
        {
            var pid = p.Id;
            var c = new Card();
            var head = Theme.Lbl(p.Title, Theme.Big, Theme.Text);
            head.Cursor = Cursors.Hand;
            head.Click += (_, _) => H.Navigate(pid);
            var open = Theme.Btn("열기", (_, _) => H.Navigate(pid), false, "");
            c.Add(Theme.Row(head, open));
            if (Help.PageTips.TryGetValue(pid, out var tip)) c.Add(Theme.Note(tip));
            _cards.Add(c);
        }
        _cards.ResumeLayout();
        Relayout();
    }

    // ------------------------------------------------------------ 종합 분석

    async Task Analyze()
    {
        if (_busy) return;
        _busy = true; _analyzed = true;
        _anaBtn.Enabled = false; _anaSum.Text = "분석 중… (몇 초~30초)"; _anaSum.ForeColor = Theme.Sub; Relayout();
        try
        {
            _last = _id switch
            {
                "speed" => await Speed(),
                "restore" => await Restore(),
                "apps" => await Apps(),
                "storage" => Storage(),
                "security" => Security(),
                _ => new()
            };
            ShowRows();
        }
        catch (Exception ex) { _anaSum.Text = "분석하지 못했습니다: " + ex.Message; _anaSum.ForeColor = Theme.Bad; }
        finally { _busy = false; _anaBtn.Enabled = true; Relayout(); }
    }

    void ShowRows()
    {
        _rows.SuspendLayout();
        foreach (Control c in _rows.Controls.Cast<Control>().ToList()) c.Dispose();
        _rows.Controls.Clear();
        int bad = _last.Count(r => r.Sev != Severity.Info);
        _anaSum.Text = bad == 0 ? "✔ 지금 손볼 것이 없습니다." : $"손볼 것 {bad}개" + (_last.Any(r => r.Fix != null) ? $" (바로 고칠 수 있는 것 {_last.Count(r => r.Fix != null)}개)" : "");
        _anaSum.ForeColor = bad == 0 ? Theme.Good : _last.Any(r => r.Sev == Severity.Critical) ? Theme.Bad : Theme.Warn;
        foreach (var r in _last.OrderByDescending(r => r.Sev))
        {
            var icon = r.Sev switch { Severity.Critical => "⚠", Severity.Warning => "•", _ => "✔" };
            var lbl = Theme.Lbl($"{icon} {r.Text}", Theme.Base, r.Sev == Severity.Critical ? Theme.Bad : r.Sev == Severity.Warning ? Theme.Warn : Theme.Text);
            lbl.MaximumSize = new Size(Theme.S(720), 0);
            var row = new List<Control> { lbl };
            if (r.Fix != null)
            {
                FlatBtn fb = null;
                var rr = r;
                fb = Theme.Btn(r.FixLabel ?? "고치기", (_, _) => Run(fb, async () => { var m = await rr.Fix(); _ = Analyze(); return m; }, _anaRes), true, "");
                row.Add(fb);
            }
            if (r.Page != null) { var pg = r.Page; row.Add(Theme.Btn("열기", (_, _) => H.Navigate(pg), false, "")); }
            _rows.Add(Theme.Row(row.ToArray()));
        }
        _fixAll.Enabled = _last.Any(r => r.Fix != null);
        _rows.ResumeLayout();
        Relayout();
    }

    async Task FixAll()
    {
        var fixes = _last.Where(r => r.Fix != null).ToList();
        if (fixes.Count == 0) return;
        _fixAll.Enabled = false;
        var msgs = new List<string>();
        foreach (var r in fixes) { try { msgs.Add(await r.Fix()); } catch (Exception ex) { msgs.Add(ex.Message); } }
        _anaRes.Text = string.Join("\n", msgs.Where(m => !string.IsNullOrWhiteSpace(m))); _anaRes.ForeColor = Theme.Good;
        await Analyze();
    }

    async Task<List<Row>> Speed()
    {
        var rows = new List<Row>();
        var issues = await H.Diag.ScanAsync(null, light: true);
        foreach (var i in issues.Where(i => i.Sev != Severity.Info).Take(8))
            rows.Add(new Row(i.Sev, i.Title + (i.Detail?.Length > 0 ? " — " + (i.Detail.Length > 90 ? i.Detail[..90] + "…" : i.Detail) : ""), i.GoPage ?? "diagnose", i.FixLabel, i.Safe ? i.Fix : null));
        var m = H.Monitor;
        if (m.MemLoad >= 80) rows.Add(new Row(Severity.Warning, $"메모리 {m.MemLoad}% 사용 중", "memory", "가볍게 정리", () => H.Memory.LightCleanAsync()));
        else rows.Add(new Row(Severity.Info, $"메모리 {m.MemLoad}% · CPU {m.Cpu:0}%", null));
        int st = H.Startup.List().Count(e => e.Enabled);
        rows.Add(st >= 12 ? new Row(Severity.Warning, $"켤 때 같이 켜지는 프로그램 {st}개 (많으면 부팅·평소가 느려짐)", "startup") : new Row(Severity.Info, $"시작 프로그램 {st}개", null));
        if (H.Game.Boosted) rows.Add(new Row(Severity.Info, $"게임 부스트 중: {H.Game.ActiveGameName}", "game"));
        return rows;
    }

    async Task<List<Row>> Restore()
    {
        var rows = new List<Row>();
        var hunt = H.Hunt.State;
        if (hunt.Active || hunt.Conclusion.Length > 0) rows.Add(new Row(hunt.Culprit.Length > 0 ? Severity.Warning : Severity.Info, "멈춤 범인 찾기: " + H.Hunt.Summary(), "repair"));
        var n = await Shell.PowerShell("@(Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-Power';Id=41;StartTime=(Get-Date).AddDays(-30)} -ErrorAction SilentlyContinue).Count", 30000);
        if (int.TryParse(n.Trim(), out var crashes) && crashes > 0)
            rows.Add(new Row(crashes >= 3 ? Severity.Critical : Severity.Warning, $"지난 30일 강제로 다시 켠 기록 {crashes}번 → '멈춤 원인 찾기'·'범인 찾기'로 원인을 찾으세요", "repair"));
        else rows.Add(new Row(Severity.Info, "지난 30일 갑자기 꺼진 기록 없음", null));
        var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
        if (d.IsReady && d.AvailableFreeSpace < 10L * 1024 * 1024 * 1024) rows.Add(new Row(Severity.Warning, $"C 드라이브 남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)} (모자라면 멈추고 업데이트가 막힘)", "disk"));
        rows.Add(new Row(Severity.Info, "백업: 중요한 파일은 '백업·복원'에서 미리 백업해 두세요", "backup"));
        return rows;
    }

    async Task<List<Row>> Apps()
    {
        var rows = new List<Row>();
        if (H.Apps.Last.Count == 0) await H.Apps.ScanAsync();
        var all = H.Apps.Last.Select(a => (a, v: ProgramKb.Of(a.Name, a.Publisher ?? "", a.InstallLocation ?? ""))).ToList();
        var junk = all.Where(x => x.a.Category == "junk" || x.v.Verdict == "remove").ToList();
        var old = all.Where(x => x.v.Verdict == "check" && !x.a.Background && x.a.InstallDate is DateTime t && t < DateTime.Today.AddYears(-1)).ToList();
        var av = all.Where(x => x.v.Role.Contains("백신")).Select(x => x.a.Name).Distinct().ToList();
        if (junk.Count > 0) rows.Add(new Row(Severity.Warning, $"지워도 되는 프로그램 {junk.Count}개: {string.Join(", ", junk.Take(4).Select(x => x.a.Name))}{(junk.Count > 4 ? " …" : "")}", "uninstall"));
        if (old.Count > 0) rows.Add(new Row(Severity.Warning, $"1년 넘게 전에 설치했고 지금 안 쓰는 것 같은 프로그램 {old.Count}개", "uninstall"));
        if (av.Count >= 2) rows.Add(new Row(Severity.Critical, $"백신이 {av.Count}개 깔려 있음 ({string.Join(", ", av.Take(3))}) — 둘 이상이면 서로 부딪혀 느려지거나 멈춥니다. 하나만 남기세요", "uninstall"));
        rows.Add(new Row(Severity.Info, $"설치된 프로그램 {all.Count}개", "uninstall"));
        rows.Add(new Row(Severity.Info, "지운 프로그램이 남긴 폴더·고장 난 시작 항목은 '지운 프로그램 찌꺼기'에서", "leftovers"));
        return rows;
    }

    List<Row> Storage()
    {
        var rows = new List<Row>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            double pct = 100.0 * d.AvailableFreeSpace / Math.Max(1, d.TotalSize);
            var text = $"{d.Name.TrimEnd('\\')} 드라이브 남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)} / {SysInfo.Gb(d.TotalSize)} ({pct:0}%)";
            rows.Add(pct < 10 ? new Row(Severity.Critical, text, "disk") : pct < 20 ? new Row(Severity.Warning, text, "disk") : new Row(Severity.Info, text, null));
        }
        return rows;
    }

    List<Row> Security()
    {
        var rows = new List<Row>();
        var ads = H.Tweaks.Ads.ToList();
        int on = ads.Count(t => H.Tweaks.State(t) == TweakState.NotApplied);
        rows.Add(on > 0 ? new Row(Severity.Warning, $"Windows 광고·추천 {on}개가 켜져 있음", "ads", "모두 끄기", () => Task.Run(() => $"{H.Tweaks.ApplyAds()}개 광고 설정을 껐습니다"))
                        : new Row(Severity.Info, "Windows 광고·추천 모두 꺼짐", null));
        rows.Add(H.AdGuard.Active ? new Row(Severity.Info, $"광고 창 감시 켜짐 · 규칙 {H.S.AdRules.Count}개", null) : new Row(Severity.Warning, "광고 창 감시가 꺼져 있음", "ads"));
        rows.Add(new Row(Severity.Info, "브라우저·Windows 사용 기록 정리는 '개인정보 정리'에서", "privacy"));
        return rows;
    }
}
