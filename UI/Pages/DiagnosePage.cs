using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>느려지는 원인 찾기</summary>
public sealed class DiagnosePage : Page
{
    readonly Label _score = Theme.Lbl("검사를 시작하세요", Theme.Title);
    readonly Label _status = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly Stack _issues = new(false) { Gap = Theme.S(10) };
    readonly FlatBtn _scan, _fixAll;
    readonly Label _fixResult;

    public DiagnosePage(AppHost h) : base(h, "느려짐 원인 찾기", "메모리·CPU·디스크·시작 프로그램·전원·Windows 설정·디스크 건강을 검사합니다.")
    {
        var top = new Card();
        _scan = Theme.Btn("검사 시작", null, true, "");
        _fixAll = Theme.Btn("안전한 항목 모두 고치기", null, false, "");
        _fixAll.Enabled = false;
        _fixResult = Result();
        _scan.Click += async (_, _) => await ScanAsync();
        _fixAll.Click += (_, _) => Run(_fixAll, async () => { var r = await H.Diag.FixSafeAsync(); await ScanAsync(); return r; }, _fixResult);
        top.Add(_score);
        top.Add(Theme.Row(_scan, _fixAll));
        top.Add(_status);
        top.Add(_fixResult);
        Add(top);
        Add(_issues);
    }

    public override void OnShow()
    {
        if (H.Diag.Last.Count > 0 || H.Diag.LastScan != default) Render(H.Diag.Last);
    }

    public async Task ScanAsync()
    {
        _scan.Enabled = false; _fixAll.Enabled = false;
        using var task = H.BeginTask("느려짐 원인 검사");
        try
        {
            var list = await H.Diag.ScanAsync(s => BeginInvoke(new Action(() => { _status.Text = s; Relayout(); })));
            Render(list);
            task.Result = $"확인할 항목 {list.Count}개, {H.Diag.Score}점";
        }
        catch (Exception ex) { _status.Text = "검사 실패: " + ex.Message; Log.Error("진단", ex); }
        finally { _scan.Enabled = true; }
    }

    void Render(List<Issue> list)
    {
        int score = H.Diag.Score;
        _score.Text = list.Count == 0 ? "문제 없음 · 100점" : $"PC 상태 {score}점 · 확인할 항목 {list.Count}개";
        _score.ForeColor = score >= 85 ? Theme.Good : score >= 60 ? Theme.Warn : Theme.Bad;
        _status.Text = $"검사 시각 {H.Diag.LastScan:HH:mm:ss}";
        _fixAll.Enabled = list.Any(i => i.Safe && i.Fix != null);

        _issues.SuspendLayout();
        foreach (Control c in _issues.Controls.Cast<Control>().ToList()) c.Dispose();
        _issues.Controls.Clear();
        foreach (var i in list)
        {
            var issue = i;
            var card = new Card();
            var color = i.Sev switch { Severity.Critical => Theme.Bad, Severity.Warning => Theme.Warn, _ => Theme.Accent };
            var tag = i.Sev switch { Severity.Critical => "심각", Severity.Warning => "주의", _ => "참고" };
            card.Add(Theme.Lbl($"[{tag}]  {i.Title}", Theme.Bold, color));
            card.Add(Theme.Lbl(i.Detail ?? "", Theme.Small, Theme.Sub));
            var res = Result();
            var row = Theme.Row();
            if (i.Fix != null)
            {
                var fb = Theme.Btn(i.FixLabel, null, true);
                fb.Click += (_, _) => Run(fb, issue.Fix, res);
                row.Controls.Add(fb);
            }
            if (i.GoPage != null)
                row.Controls.Add(Theme.Btn("자세히", (_, _) => H.Navigate(issue.GoPage)));
            row.Controls.Add(Theme.Btn("무시 (다시 안 보기)", (_, _) =>
            {
                if (!St.IgnoredIssues.Contains(issue.Id)) St.IgnoredIssues.Add(issue.Id);
                H.Save();
                H.Diag.Last.Remove(issue);
                Render(H.Diag.Last);
            }));
            foreach (Control c in row.Controls) c.Margin = new Padding(0, 0, Theme.S(8), Theme.S(4));
            card.Add(row);
            card.Add(res);
            _issues.Controls.Add(card);
        }
        if (list.Count == 0)
        {
            var ok = new Card();
            ok.Add(Theme.Lbl("✔ 느려질 만한 원인을 찾지 못했습니다. 지금 PC 상태가 좋습니다.", Theme.Bold, Theme.Good));
            _issues.Controls.Add(ok);
        }
        if (St.IgnoredIssues.Count > 0)
        {
            var reset = Theme.Btn($"무시한 항목 {St.IgnoredIssues.Count}개 다시 보기", (_, _) => { St.IgnoredIssues.Clear(); H.Save(); _ = ScanAsync(); });
            _issues.Controls.Add(Theme.Row(reset));
        }
        _issues.ResumeLayout();
        Relayout();
    }
}
