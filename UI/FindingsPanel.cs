using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI;

/// <summary>
/// 점검 → 찾은 것만 체크 목록 → 모두 고치기 / 선택한 항목 고치기 / 원래대로 되돌리기.
/// 인터넷 속도·와이파이·인터넷 최적화 화면이 같이 씁니다. (고치기는 WifiService.FixAsync: 어댑터 다시 시작을 한 번에 모아서)
/// </summary>
public sealed class FindingsPanel : Stack
{
    static bool _busy;
    readonly AppHost H;
    readonly string _task;
    readonly Func<Action<string>, CancellationToken, Task<(List<HealthFinding> found, List<string> ok)>> _scan;
    readonly Action<string> _log;
    readonly Label _summary, _ok, _res;
    readonly Stack _list = new(false) { BackColor = Theme.Card, Gap = Theme.S(6) };
    readonly List<(HealthFinding f, Toggle t)> _checks = new();
    readonly FlatBtn _scanBtn, _fixAll, _fixSel;
    CancellationTokenSource _cts;
    List<HealthFinding> _found = new();

    /// <summary>점검·고치기가 끝나면 (화면 새로 고침용)</summary>
    public event Action Done;

    public FindingsPanel(AppHost h, string scanText, string taskName, string intro,
        Func<Action<string>, CancellationToken, Task<(List<HealthFinding>, List<string>)>> scan, Action<string> log, bool restore = true)
        : base(false)
    {
        H = h; _task = taskName; _scan = scan; _log = log;
        BackColor = Theme.Card; Gap = Theme.S(8);
        _summary = Theme.Lbl(intro, Theme.Base, Theme.Sub);
        _ok = Theme.Lbl("", Theme.Small, Theme.Good);
        _res = Theme.Lbl("", Theme.Base, Theme.Good);
        _scanBtn = Theme.Btn(scanText, null, true, "");
        _scanBtn.Click += async (_, _) => await ScanAsync();
        _fixAll = Theme.Btn("모두 고치기", null, false, "");
        _fixAll.Tip = "찾은 것 중 PC 에서 바로 고칠 수 있는 것을 전부 고칩니다. (공유기·창 열기 안내는 빼고)";
        _fixAll.Click += async (_, _) => await FixAsync(true);
        _fixSel = Theme.Btn("선택한 항목 고치기", null, false, "");
        _fixSel.Tip = "체크한 항목만 고칩니다.";
        _fixSel.Click += async (_, _) => await FixAsync(false);
        _fixAll.Enabled = _fixSel.Enabled = false;
        var row = Theme.Row(_scanBtn, _fixAll, _fixSel);
        if (restore)
        {
            var rb = _restoreBtn = Theme.Btn("원래대로 되돌리기", null, false, "");
            rb.Tip = "PC Care 가 바꾼 인터넷·와이파이 설정(어댑터·전원·TCP·DNS·프록시·MTU 등)을 모두 처음 값으로 돌립니다.";
            rb.Click += async (_, _) => await RestoreAsync();
            row.Controls.Add(rb);
        }
        var stop = Theme.Btn("멈추기", (_, _) => _cts?.Cancel(), false, "");
        row.Controls.Add(stop);
        foreach (Control c in row.Controls) c.Margin = new Padding(0, 0, Theme.S(8), Theme.S(8));
        Add(_summary);
        Add(row);
        Add(_list);
        Add(_res);
        Add(_ok);
    }

    IWin32Window Owner => FindForm();

    void RelayoutPage()
    {
        Control c = this;
        while (c != null && c is not Pages.Page) c = c.Parent;
        if (c is Stack s) s.Relayout(); else PerformLayout();
    }

    void Say(Label l, string s, Color c) { l.Text = s; l.ForeColor = c; RelayoutPage(); }

    /// <summary>고친 뒤 안내 (기본: 인터넷). 다른 화면은 바꿔 씀</summary>
    public string AfterFixHint { get; set; } = "고친 뒤 '인터넷 속도'의 속도 측정으로 전후를 비교해 보세요.";
    /// <summary>고친 뒤 다시 점검해서 정말 바뀌었는지 확인 (바뀐 것은 '정상'으로 옮겨감)</summary>
    public bool RescanAfterFix { get; set; }
    readonly HashSet<HealthFinding> _fixed = new();

    public async Task ScanAsync()
    {
        if (_busy) { Say(_res, "다른 점검·고치기가 실행 중입니다. 끝난 뒤 다시 눌러 주세요.", Theme.Warn); return; }
        _busy = true; _cts = new CancellationTokenSource();
        _scanBtn.Enabled = _fixAll.Enabled = _fixSel.Enabled = false;
        _res.Text = "";
        Say(_summary, "검사 중입니다… (30초~1분)", Theme.Accent);
        using var task = H.BeginTask(_task);
        _log?.Invoke($"===== {_task} ({DateTime.Now:HH:mm:ss}) =====");
        try
        {
            var (found, ok) = await _scan(_log, _cts.Token);
            _found = found; _fixed.Clear();
            Render(ok);
            task.Result = found.Count == 0 ? "문제 없음" : $"찾은 것 {found.Count}개";
        }
        catch (OperationCanceledException) { Say(_summary, "멈췄습니다.", Theme.Warn); task.Result = "멈춤"; }
        catch (Exception ex) { Say(_summary, "점검 중 오류: " + ex.Message, Theme.Bad); Log.Error(_task, ex); }
        finally { _busy = false; _scanBtn.Enabled = true; RelayoutPage(); Done?.Invoke(); }
    }

    void Render(List<string> ok)
    {
        _list.SuspendLayout();
        foreach (Control x in _list.Controls.Cast<Control>().ToList()) x.Dispose();
        _list.Controls.Clear(); _checks.Clear();
        int fixable = _found.Count(f => f.Fix != null && !f.Guide);
        if (_found.Count == 0) { _summary.Text = "✔ 고칠 것을 찾지 못했습니다. 설정이 좋습니다."; _summary.ForeColor = Theme.Good; }
        else
        {
            _summary.Text = $"찾은 것 {_found.Count}개 (PC 에서 바로 고칠 수 있는 것 {fixable}개). 고칠 항목을 체크하고 '선택한 항목 고치기' 또는 '모두 고치기'를 누르세요.";
            _summary.ForeColor = _found.Any(f => f.Sev == Severity.Critical) ? Theme.Bad : Theme.Warn;
        }
        foreach (var f in _found)
        {
            var color = f.Sev switch { Severity.Critical => Theme.Bad, Severity.Warning => Theme.Warn, _ => Theme.Accent };
            var tag = f.Sev switch { Severity.Critical => "심각", Severity.Warning => "주의", _ => "참고" };
            var t = new Toggle($"[{tag}] {f.Title}", f.Recommended && f.Fix != null && !f.Guide) { ForeColor = color, Enabled = f.Fix != null };
            Help.Attach(t, f.Detail);
            _checks.Add((f, t));
            _list.Add(t);
            _list.Add(Theme.Lbl("      " + f.Detail.Replace("\n", "\n      ") +
                (f.Fix == null ? "\n      → PC 에서 바꿀 수 없는 항목이라 방법만 안내합니다"
                 : f.Guide ? $"\n      → 체크하고 고치기를 누르면: {f.FixText}"
                 : $"\n      → 고치기: {f.FixText}{(f.Admin ? " (관리자)" : "")}"), Theme.Small, Theme.Sub));
        }
        _list.ResumeLayout();
        _ok.Text = ok.Count == 0 ? "" : "정상: " + string.Join(" · ", ok.Select(o => "✔ " + o));
        _fixAll.Enabled = _fixSel.Enabled = _found.Any(f => f.Fix != null);
        RelayoutPage();
    }

    async Task FixAsync(bool all)
    {
        if (_busy) return;
        // 모두 고치기: 바로 고칠 수 있는 것 전부 + 체크해 둔 안내 항목(설정 창·드라이버 페이지 열기). 이미 고친 것은 다시 안 함
        var items = _checks.Where(c => c.f.Fix != null && !_fixed.Contains(c.f) && (all ? (!c.f.Guide || c.t.Checked) : c.t.Checked)).Select(c => c.f).ToList();
        if (items.Count == 0) { Say(_res, _fixed.Count > 0 ? "✔ 고를 수 있는 것은 모두 고쳤습니다." : all ? "PC 에서 바로 고칠 항목이 없습니다. 안내 항목은 체크하고 '선택한 항목 고치기'를 누르세요." : "고칠 항목을 체크해 주세요.", _fixed.Count > 0 ? Theme.Good : Theme.Warn); return; }
        var optional = items.Where(f => !f.Recommended && !(f.Guide && _checks.Any(c => c.f == f && c.t.Checked))).ToList(); // 직접 체크한 안내 항목은 다시 묻지 않음
        if (all && optional.Count > 0 && !DarkDialog.Confirm(Owner, "선택 항목 포함",
                $"아래는 상황에 따라 고르는 항목입니다:\n• {string.Join("\n• ", optional.Select(f => f.FixText))}\n\n같이 바꿀까요? ('아니오'를 누르면 이 항목은 빼고 고칩니다)", "같이 바꾸기", "빼고 고치기"))
            items = items.Except(optional).ToList();
        if (items.Count == 0) return;
        var needAdmin = items.Where(f => f.Admin && !SysInfo.IsAdmin).ToList();
        if (needAdmin.Count > 0 && DarkDialog.Confirm(Owner, "관리자 권한 필요",
                $"{string.Join(", ", needAdmin.Select(f => f.FixText))} 은(는) 관리자 권한이 필요합니다.\n관리자 모드로 다시 실행할까요? (다시 실행한 뒤 점검을 한 번 더 눌러 주세요)\n\n'아니오'를 누르면 관리자 없이 되는 것만 고칩니다.", "관리자 모드로", "아니오"))
        { H.RestartAsAdmin(); return; }
        if (SysInfo.IsAdmin && items.Any(f => f.Id.StartsWith("adv.") || f.Id is "wifi.pm" or "net.pm" or "net.duplex" or "net.im" || f.Id.StartsWith("net.eee")) &&
            !DarkDialog.Confirm(Owner, "잠깐 끊김", "네트워크 어댑터 설정을 바꾸면 인터넷이 2~5초 끊겼다가 다시 연결됩니다.\n게임·화상 통화·다운로드 중이면 끝난 뒤에 하세요. 계속할까요?")) return;
        _busy = true; _cts = new CancellationTokenSource();
        _scanBtn.Enabled = _fixAll.Enabled = _fixSel.Enabled = false;
        using var task = H.BeginTask(_task + " 고치기");
        try
        {
            var r = await H.Wifi.FixAsync(items, _log, _cts.Token);
            Say(_res, string.Join("\n", r) + (AfterFixHint.Length > 0 ? "\n\n" + AfterFixHint : ""),
                r.Any(x => x.StartsWith("✖") || x.Contains("건너뜀")) ? Theme.Warn : Theme.Good);
            task.Result = $"{r.Count(x => x.StartsWith("✔"))}개 고침";
            // 고친 항목은 목록에서 '완료'로 표시
            foreach (var (f, t) in _checks.Where(c => items.Contains(c.f)))
                if (!r.Any(x => (x.StartsWith("✖") || x.StartsWith("–")) && x.Contains(f.FixText ?? "\u0000")))
                {
                    // '✔ 고침'으로 표시 (체크를 켠 채 잠가서 꺼진 것처럼 보이지 않게, 다시 고치지 않음)
                    _fixed.Add(f);
                    t.Checked = true; t.Enabled = false; t.ForeColor = Theme.Good;
                    t.Text = (f.Guide ? "✔ [열었음] " : "✔ [고침] ") + f.Title;
                }
        }
        catch (OperationCanceledException) { Say(_res, "멈췄습니다.", Theme.Warn); }
        finally
        {
            _busy = false; _scanBtn.Enabled = true;
            _fixAll.Enabled = _fixSel.Enabled = _found.Any(f => f.Fix != null);
            RelayoutPage();
            Done?.Invoke();
        }
        if (RescanAfterFix && _fixed.Any(f => !f.Guide))
        {
            var keep = (_res.Text, _res.ForeColor);
            await Task.Delay(1200);
            await ScanAsync(); // 정말 바뀌었는지 다시 확인 → 바뀐 것은 아래 '정상' 줄로
            Say(_res, keep.Text + "\n\n다시 점검해서 확인했습니다 — 고친 것은 아래 '정상'에 있습니다.", keep.ForeColor);
        }
    }

    FlatBtn _restoreBtn;
    Func<List<string>> _restoreList;
    Func<Action<string>, Task<string>> _restoreRun;
    string _restoreWhat;

    /// <summary>되돌리기를 다른 기능 것으로 (예: 그래픽카드 설정)</summary>
    public void UseRestore(string what, Func<List<string>> list, Func<Action<string>, Task<string>> run)
    {
        _restoreWhat = what; _restoreList = list; _restoreRun = run;
        if (_restoreBtn != null) _restoreBtn.Tip = $"PC Care 가 바꾼 {what} 설정을 모두 처음 값으로 돌립니다.";
    }

    async Task RestoreAsync()
    {
        if (_busy) return;
        if (_restoreRun != null)
        {
            var items = _restoreList();
            if (items.Count == 0) { Say(_res, $"되돌릴 {_restoreWhat} 설정이 없습니다.", Theme.Sub); return; }
            if (!DarkDialog.Confirm(Owner, "원래대로 되돌리기", $"PC Care 가 바꾼 {_restoreWhat} 설정 {items.Count}개를 처음 값으로 돌립니다:\n• {string.Join("\n• ", items)}\n\n계속할까요?")) return;
            _busy = true;
            using var t2 = H.BeginTask(_restoreWhat + " 설정 되돌리기");
            try { var r = await _restoreRun(_log); t2.Result = r; Say(_res, r, r.Contains("⚠") ? Theme.Warn : Theme.Good); }
            catch (Exception ex) { Say(_res, "되돌리기 실패: " + ex.Message, Theme.Bad); }
            finally { _busy = false; Done?.Invoke(); }
            return;
        }
        int n = H.S.WifiChanges.Count;
        if (n == 0) { Say(_res, "되돌릴 설정이 없습니다. (PC Care 가 바꾼 인터넷·와이파이 설정이 없음)", Theme.Sub); return; }
        var list = string.Join("\n• ", H.S.WifiChanges.Select(c => c.Title));
        if (!DarkDialog.Confirm(Owner, "원래대로 되돌리기", $"PC Care 가 바꾼 설정 {n}개를 처음 값으로 돌립니다:\n• {list}\n\n(어댑터 설정이 있으면 인터넷이 몇 초 끊깁니다) 계속할까요?")) return;
        _busy = true;
        using var task = H.BeginTask("인터넷 설정 되돌리기");
        try { var r = await H.Wifi.RestoreAllAsync(_log); task.Result = r; Say(_res, r, r.Contains("필요") ? Theme.Warn : Theme.Good); }
        catch (Exception ex) { Say(_res, "되돌리기 실패: " + ex.Message, Theme.Bad); }
        finally { _busy = false; Done?.Invoke(); }
    }
}

/// <summary>속도 측정 기록 막대 그래프 (오래된 것 → 최근, 내려받기·올리기)</summary>
public sealed class SpeedChart : Control
{
    List<SpeedRecord> _data = new();
    public SpeedChart()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = Theme.S(150);
        BackColor = Theme.Card;
    }

    public void SetData(IEnumerable<SpeedRecord> newestFirst) { _data = newestFirst.Take(12).Reverse().ToList(); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Card);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        if (_data.Count == 0)
        {
            TextRenderer.DrawText(g, "아직 측정 기록이 없습니다. '속도 측정'을 눌러 보세요.", Theme.Small, ClientRectangle, Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        int top = Theme.S(18), bottom = Height - Theme.S(20), left = Theme.S(40);
        double max = Math.Max(10, _data.Max(d => Math.Max(d.Down, d.Up)) * 1.15);
        using var grid = new Pen(Theme.Border);
        for (int i = 0; i <= 2; i++)
        {
            int y = bottom - (bottom - top) * i / 2;
            g.DrawLine(grid, left, y, Width - Theme.S(4), y);
            TextRenderer.DrawText(g, $"{max * i / 2:0}", Theme.Small, new Rectangle(0, y - Theme.S(8), left - Theme.S(4), Theme.S(16)), Theme.Sub, TextFormatFlags.Right);
        }
        int slot = Math.Max(Theme.S(20), (Width - left - Theme.S(8)) / Math.Max(1, _data.Count));
        int bw = Math.Max(Theme.S(5), slot / 3);
        using var bDown = new SolidBrush(Theme.Accent);
        using var bUp = new SolidBrush(Theme.Good);
        for (int i = 0; i < _data.Count; i++)
        {
            var d = _data[i];
            int x = left + i * slot + (slot - bw * 2 - Theme.S(2)) / 2;
            int hd = (int)((bottom - top) * d.Down / max), hu = (int)((bottom - top) * Math.Max(0, d.Up) / max);
            g.FillRectangle(bDown, x, bottom - hd, bw, hd);
            g.FillRectangle(bUp, x + bw + Theme.S(2), bottom - hu, bw, hu);
            TextRenderer.DrawText(g, d.When.ToString("M'/'d"), Theme.Small, new Rectangle(left + i * slot, bottom + Theme.S(2), slot, Theme.S(16)), Theme.Sub, TextFormatFlags.HorizontalCenter);
        }
        TextRenderer.DrawText(g, "■ 내려받기", Theme.Small, new Point(left, 0), Theme.Accent);
        TextRenderer.DrawText(g, "■ 올리기  (Mbps)", Theme.Small, new Point(left + Theme.S(80), 0), Theme.Good);
    }
}
