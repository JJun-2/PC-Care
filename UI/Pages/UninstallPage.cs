using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>프로그램 지우기: 설치된 프로그램마다 무엇인지·지워도 되는지 알려 주고 골라서 지움 (지운 뒤 찌꺼기 정리로 이어짐)</summary>
public sealed class UninstallPage : Page
{
    readonly DarkList _list = new(("지워도 되나", 110), ("이름", 260), ("회사", 150), ("크기", 70), ("설치한 날", 90), ("지금 실행", 70), ("하는 일", 260)) { Height = Theme.S(380), CheckBoxes = true, SaveKey = "uninstall.list" };
    readonly Label _info = Theme.Lbl("줄을 누르면 그 프로그램이 무엇인지, 지워도 되는지 나옵니다.", Theme.Base, Theme.Sub);
    readonly Label _sum = Theme.Lbl("", Theme.Bold);
    readonly ComboBox _filter = Theme.Combo(new[] { "모두", "지워도 됨", "확인 후 지우기", "지우지 마세요" }, 140);
    readonly Label _res;
    CancellationTokenSource _cts;

    public UninstallPage(AppHost h) : base(h, "프로그램 지우기",
        "설치된 프로그램마다 무엇을 하는지, 지워도 되는지 알려 줍니다. '지워도 됨'은 끼워 깔린·광고성 프로그램, '확인 후 지우기'는 안 쓰면 지워도 되는 것, '지우지 마세요'는 Windows·드라이버·실행 도구처럼 다른 것이 쓰는 것입니다.")
    {
        var c = new Card();
        _filter.SelectedIndex = 0;
        _filter.SelectedIndexChanged += (_, _) => Fill();
        _res = Result();
        c.Add(Theme.Row(
            Theme.Btn("다시 찾기", async (_, _) => { _res.Text = "찾는 중…"; Relayout(); await H.Apps.ScanAsync(); Fill(); _res.Text = ""; Relayout(); }, false, ""),
            Theme.Btn("'지워도 됨' 모두 체크", (_, _) => { foreach (ListViewItem it in _list.Items) it.Checked = Verdict((InstalledApp)it.Tag).Verdict == "remove"; }, false, ""),
            Theme.Btn("체크 해제", (_, _) => { foreach (ListViewItem it in _list.Items) it.Checked = false; }, false, ""),
            _filter));
        c.Add(_sum);
        c.Add(_list);
        c.Add(_info);
        c.Add(Theme.Row(
            Theme.Btn("체크한 프로그램 지우기", async (_, _) => await UninstallChecked(), true, ""),
            Theme.Btn("멈추기", (_, _) => _cts?.Cancel(), false, ""),
            Theme.Btn("지운 뒤 남은 찌꺼기 찾기", (_, _) => H.Navigate("leftovers"), false, ""),
            Theme.Btn("칸 너비 원래대로", (_, _) => _list.ResetWidths(), false, "")));
        c.Add(_res);
        c.Add(Theme.Note("지울 때는 그 프로그램의 원래 지우기 창이 뜹니다 (보통 '다음'·'제거'를 누르면 됨). 다 지운 뒤 '지운 뒤 남은 찌꺼기 찾기'로 남은 폴더·설정을 정리하세요. 큰 변경 전에는 '백업 > 복원 지점 만들기'를 권합니다."));
        Add(c);
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not InstalledApp a) return;
            var v = Verdict(a);
            _info.Text = $"{a.Name} {a.Version}{(a.Publisher?.Length > 0 ? $" — {a.Publisher}" : "")}\n" +
                         $"하는 일: {(v.Role.Length > 0 ? v.Role : a.Note.Length > 0 ? a.Note : "PC Care 가 모르는 프로그램 (이름을 검색해 보세요)")}\n" +
                         $"지워도 되나: {v.VerdictText} — {v.VerdictWhy}" +
                         (v.Risk == 2 ? $"\n멈춤 의심 높음: {v.RiskWhy}" : "") +
                         (a.Background ? $"\n지금 뒤에서 실행 중: {a.BackgroundWhat}" : "") +
                         (Unused(a) ? "\n1년 넘게 전에 설치했고 지금 실행 중이 아닙니다 (안 쓰는 프로그램일 수 있음)." : "") +
                         (a.InstallLocation?.Length > 0 ? $"\n위치: {a.InstallLocation}" : "");
            Relayout();
        };
    }

    static ProgInfo Verdict(InstalledApp a)
    {
        var v = ProgramKb.Of(a.Name, a.Publisher ?? "", a.InstallLocation ?? "");
        if (a.Category == "junk" && v.Verdict != "keep") return v with { Verdict = "remove" };
        return v;
    }

    static bool Unused(InstalledApp a) => !a.Background && a.InstallDate is DateTime d && d < DateTime.Today.AddYears(-1);

    public override void OnShow()
    {
        if (H.Apps.Last.Count == 0) _ = H.Apps.ScanAsync().ContinueWith(_ => { if (IsHandleCreated) BeginInvoke(new Action(Fill)); });
        else Fill();
    }

    void Fill()
    {
        var all = H.Apps.Last.Select(a => (a, v: Verdict(a))).ToList();
        var want = _filter.SelectedIndex switch { 1 => "remove", 2 => "check", 3 => "keep", _ => null };
        var show = all.Where(x => want == null || x.v.Verdict == want)
                      .OrderBy(x => x.v.Verdict switch { "remove" => 0, "check" => 1, _ => 2 }).ThenByDescending(x => x.a.Bytes).ToList();
        _sum.Text = $"설치된 프로그램 {all.Count}개 · 지워도 됨 {all.Count(x => x.v.Verdict == "remove")}개 · 확인 후 {all.Count(x => x.v.Verdict == "check")}개 (그중 1년 넘게 안 쓴 것 같은 것 {all.Count(x => x.v.Verdict == "check" && Unused(x.a))}개) · 지우지 마세요 {all.Count(x => x.v.Verdict == "keep")}개";
        var checkedNames = _list.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => ((InstalledApp)i.Tag).Key).ToHashSet();
        _list.BeginUpdate(); _list.Items.Clear();
        foreach (var (a, v) in show)
        {
            var it = new ListViewItem(new[] { v.VerdictText, a.Name, a.Publisher ?? "", a.Bytes > 0 ? SysInfo.Gb(a.Bytes) : "", a.InstallDate?.ToString("yyyy-MM-dd") ?? "", a.Background ? "실행 중" : "",
                v.Role.Length > 0 ? v.Role : a.Note })
            { Tag = a, UseItemStyleForSubItems = false, Checked = checkedNames.Contains(a.Key) };
            foreach (ListViewItem.ListViewSubItem si in it.SubItems) si.ForeColor = Theme.Text;
            it.SubItems[0].ForeColor = v.Verdict == "remove" ? Theme.Good : v.Verdict == "keep" ? Theme.Bad : Theme.Warn;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
        Relayout();
    }

    async Task UninstallChecked()
    {
        var pick = _list.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (InstalledApp)i.Tag).ToList();
        if (pick.Count == 0) { _res.Text = "먼저 지울 프로그램에 체크하세요."; Relayout(); return; }
        var keep = pick.Where(a => Verdict(a).Verdict == "keep").ToList();
        var msg = $"{pick.Count}개를 지웁니다:\n" + string.Join("\n", pick.Take(10).Select(a => "· " + a.Name)) + (pick.Count > 10 ? "\n…" : "") +
                  (keep.Count > 0 ? $"\n\n⚠ 그중 {keep.Count}개는 '지우지 마세요' 프로그램입니다 ({string.Join(", ", keep.Take(3).Select(a => a.Name))}). 다른 프로그램이 안 될 수 있습니다." : "") + "\n\n계속할까요?";
        if (!DarkDialog.Confirm(Owner, "프로그램 지우기", msg)) return;
        _cts = new CancellationTokenSource();
        var lines = new List<string>();
        foreach (var a in pick)
        {
            if (_cts.IsCancellationRequested) break;
            _res.Text = $"지우는 중: {a.Name} (그 프로그램의 지우기 창을 따라 하세요)"; Relayout();
            try { lines.Add(await H.Apps.UninstallAsync(a, _cts.Token)); } catch (Exception ex) { lines.Add($"{a.Name}: {ex.Message}"); }
        }
        await H.Apps.ScanAsync(); Fill();
        _res.Text = string.Join("\n", lines) + "\n다 지웠으면 '지운 뒤 남은 찌꺼기 찾기'를 누르세요."; Relayout();
        Log.Act($"프로그램 지우기 {pick.Count}개");
    }
}
