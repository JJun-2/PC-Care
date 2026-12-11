using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>고장 점검·복구</summary>
public sealed class RepairPage : Page
{
    readonly TextBox _out = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Console,
        ForeColor = Theme.ConsoleText, Font = Theme.Mono, BorderStyle = BorderStyle.None, Height = Theme.S(280), WordWrap = true
    };
    CancellationTokenSource _cts;
    bool _running;
    readonly Label _hSummary = Theme.Lbl("버튼 하나로 디스크·장치·시스템 파일·인터넷·공간·메모리·업데이트·시계·프린터·탐색기를 한 번에 검사합니다.", Theme.Base, Theme.Sub);
    readonly Stack _hList = new(false) { BackColor = Theme.Card, Gap = Theme.S(6) };
    readonly Label _hOk = Theme.Lbl("", Theme.Small, Theme.Good);
    readonly Label _hRes = Theme.Lbl("", Theme.Base, Theme.Good);
    readonly List<(HealthFinding f, Toggle t)> _checks = new();
    FlatBtn _hScan, _hFixAll, _hFixSel;

    public RepairPage(AppHost h) : base(h, "점검·복구",
        "컴퓨터가 이상할 때 원인을 점검하고 고칩니다. 위에서부터 순서대로 해보세요. 큰 작업 전에는 '백업 > 복원 지점 만들기'를 권장합니다.")
    {
        Add(AdminHint("시스템 파일 복구·디스크 검사·네트워크 초기화"));

        // ---- 통합 점검 ----
        // ---- 멈춤·강제 재부팅 진단 ----
        var fz = new Card("PC 가 멈춰서 강제로 껐을 때 (멈춤 원인 찾기)",
            "마우스·키보드가 전혀 안 먹고 화면이 굳는 멈춤은 '통합 점검'으로는 안 보입니다. 지난 30일 Windows 기록(강제 종료·저장장치 응답 없음·그래픽 드라이버 멈춤·하드웨어 오류·블루스크린·메모리 부족)과 설정(빠른 시작·장치 절전·가상 메모리)을 읽어 원인별로 고칩니다. PC Care 는 30초마다 상태를 적어 두어, 다음에 멈추면 '멈추기 직전 상태'도 보여 줍니다.");
        var fzPanel = new FindingsPanel(H, "멈춤 원인 찾기", "멈춤 진단", "", (log, ct) => FreezeDoctor.ScanAsync(H, log, ct), s => { if (IsHandleCreated) BeginInvoke(new Action(() => Write(s))); });
        fz.Add(fzPanel);
        var fzUndo = Result();
        fz.Add(Theme.Row(Theme.Btn("멈춤 대책 원래대로", async (_, _) => { fzUndo.Text = await FreezeDoctor.UndoAll(H); Relayout(); }, false, "\uE7A7"),
            Theme.Btn("멈춤 기록 파일 열기", (_, _) => { if (File.Exists(FreezeRecorder.PathOf)) Shell.Open(FreezeRecorder.PathOf); else { fzUndo.Text = "아직 기록이 없습니다 (30초마다 쌓임)."; Relayout(); } }, false, "\uE8A5")));
        fz.Add(fzUndo);
        fz.Add(Theme.Note("하드웨어 고장이 아닌 멈춤은 대부분 저장장치·그래픽 드라이버·장치 절전 쪽입니다. 고친 뒤에도 멈추면 이 진단을 다시 눌러 새 기록을 보세요. 메모리 검사에서 오류가 나오거나 디스크 건강 이상이 뜨면 부품 문제입니다."));
        Add(fz);

        // ---- 부팅 후 몇 분 안에 멈출 때: 켜고 끄며 범인 찾기 ----
        var hunt = new Card("부팅하고 몇 분 안에 멈출 때: 범인 찾기",
            "기록에 원인이 안 남는 멈춤용. 아래 목록은 PC 를 켤 때 같이 켜지는 타사 프로그램입니다 (의심 높은 것이 위). 완전 자동: 모두 끈 뒤, 의심 낮은 것부터 몇 개씩 켜 보고 정해 둔 시간 동안 멈추지 않으면 PC 를 저절로 다시 시작해 다음 것을 켭니다. 멈추면 그 묶음을 반으로 줄여 가며 범인을 찾습니다 (하실 일은 멈추면 전원 버튼으로 강제로 다시 켜는 것뿐). 반자동: 다시 시작은 직접. 직접: 의심 가는 것에 체크하고 '체크한 것 끄기' → 다시 켜서 멈추는지 보세요.");
        var huntState = Theme.Lbl(H.Hunt.Summary(), Theme.Bold, Theme.Text);
        var huntList = new DarkList(("상태", 120), ("이름", 220), ("종류", 70), ("회사", 130), ("하는 일", 240), ("멈춤 의심", 80), ("메모리", 70)) { CheckBoxes = true, Height = Theme.S(300), SaveKey = "hunt.list" };
        var huntInfo = Theme.Lbl("줄을 누르면 그 프로그램이 무엇인지, 왜 의심하는지 나옵니다.", Theme.Base, Theme.Sub);
        var huntLog = Theme.Lbl("", Theme.Small, Theme.Sub);
        var huntRes = Result();
        void FillHunt()
        {
            var checkedKeys = huntList.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (string)((HuntItem)i.Tag is var t ? BootHunt.Key(t) : "")).ToHashSet();
            huntList.BeginUpdate(); huntList.Items.Clear();
            foreach (var i in H.Hunt.State.All)
            {
                var kind = i.Kind switch { "svc" => "서비스", "task" => "예약 작업", "run" => "시작 프로그램", _ => "PC Care" };
                var st = H.Hunt.StatusOf(i);
                var it = new ListViewItem(new[] { st, i.Name, kind, i.Company, i.Role, i.Risk switch { 2 => "높음", 1 => "중간", _ => "낮음" }, i.MemMB > 0 ? $"{i.MemMB:0}MB" : "" })
                { Tag = i, UseItemStyleForSubItems = false, Checked = checkedKeys.Contains(BootHunt.Key(i)) };
                foreach (ListViewItem.ListViewSubItem si in it.SubItems) si.ForeColor = Theme.Text;
                it.SubItems[0].ForeColor = st.StartsWith("범인") || st.StartsWith("끌 수 없음") ? Theme.Bad : st.StartsWith("꺼 둠") || st.StartsWith("의심") || st.StartsWith("순서") ? Theme.Warn : st.StartsWith("괜찮음") ? Theme.Good : Theme.Sub;
                it.SubItems[5].ForeColor = i.Risk == 2 ? Theme.Bad : i.Risk == 1 ? Theme.Warn : Theme.Good;
                huntList.Items.Add(it);
            }
            huntList.EndUpdate();
        }
        void ShowHunt()
        {
            if (IsDisposed) return;
            huntState.Text = H.Hunt.Summary();
            huntLog.Text = string.Join("\n", H.Hunt.State.Log.TakeLast(6));
            FillHunt();
            Relayout();
        }
        huntList.SelectedIndexChanged += (_, _) =>
        {
            if (huntList.SelectedItems.Count == 0 || huntList.SelectedItems[0].Tag is not HuntItem i) return;
            huntInfo.Text = $"{i.Name}{(i.Company.Length > 0 ? $" — {i.Company}" : "")}\n하는 일: {i.Role}\n멈춤 의심 {(i.Risk == 2 ? "높음" : i.Risk == 1 ? "중간" : "낮음")}{(i.RiskWhy.Length > 0 ? ": " + i.RiskWhy : "")}" +
                            (i.Protected ? "\n※ 끄려 했지만 이 프로그램이 스스로 막습니다. 그 프로그램 설정에서 '자체 보호'를 끄거나 잠시 지운 뒤 시험하세요 (회사 보안이면 전산 담당자에게)." : "") +
                            (i.Location.Length > 0 ? $"\n위치: {i.Location}" : "");
            Relayout();
        };
        Action onHunt = () => { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(ShowHunt)); };
        H.Hunt.Changed += onHunt;
        Disposed += (_, _) => H.Hunt.Changed -= onHunt;
        var huntTick = new System.Windows.Forms.Timer { Interval = 10000 }; // 남은 시간·재시작 카운트다운만 새로 씀
        huntTick.Tick += (_, _) => { if (!IsDisposed && H.Hunt.State.Active) huntState.Text = H.Hunt.Summary(); };
        huntTick.Start();
        Disposed += (_, _) => huntTick.Dispose();
        List<string> Checked() => huntList.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => BootHunt.Key((HuntItem)i.Tag)).ToList();
        hunt.Add(huntState);
        hunt.Add(Theme.Row(
            Theme.Btn("목록 불러오기", async (_, _) => { huntRes.Text = "켜지는 프로그램을 모으는 중… (10~30초)"; Relayout(); await H.Hunt.PreviewAsync(); huntRes.Text = $"{H.Hunt.State.All.Count}개를 찾았습니다."; ShowHunt(); }, false, "\uE72C"),
            Theme.Btn("의심 높은 것 체크 (추천)", (_, _) => { foreach (ListViewItem it in huntList.Items) it.Checked = ((HuntItem)it.Tag).Risk == 2 && !((HuntItem)it.Tag).Protected; }, false, "\uE73A"),
            Theme.Btn("체크 모두 해제", (_, _) => { foreach (ListViewItem it in huntList.Items) it.Checked = false; }, false, "")));
        hunt.Add(huntList);
        hunt.Add(huntInfo);
        var passBox = Theme.Combo(new[] { "5분", "10분", "15분", "30분" }, 90); passBox.SelectedIndex = 2;
        var passLbl = Theme.Lbl("멈추지 않고 버텨야 통과:", Theme.Base, Theme.Sub);
        hunt.Add(Theme.Row(
            passLbl, passBox,
            Theme.Btn("완전 자동 범인 찾기 (재시작까지 자동)", async (_, _) =>
            {
                int min = new[] { 5, 10, 15, 30 }[Math.Max(0, passBox.SelectedIndex)];
                if (!DarkDialog.Confirm(Owner, "완전 자동 범인 찾기", $"복원 지점을 만든 뒤 목록의 프로그램을 모두 끄고 90초 뒤 PC 를 저절로 다시 시작합니다. 그 뒤로는 PC 가 {min}분 동안 멈추지 않을 때마다 의심 낮은 것부터 몇 개씩 켜고, 또 저절로 다시 시작하며 범인을 찾습니다. 범인이 여러 개일 수 있어 끝까지 시험하고, 마지막에 범인만 뺀 상태로 한 번 더 확인합니다.\n\n• 다시 시작하고 로그인까지 알아서 하려고 다음 창에서 Windows 로그인 비밀번호를 한 번 받습니다. 비밀번호는 Windows 보안 저장소에만 임시로 두고(PC Care 파일·기록·로그에는 쓰지 않음), 범인을 찾거나 그만두거나 취소하면 바로 지웁니다. 어떤 경우에도 24시간 뒤에는 지웁니다. (Microsoft 계정에 'Windows Hello 로그인만 허용'이 켜져 있으면 그 설정도 시험하는 동안만 끄고, 끝나면 원래 값으로 되돌립니다.) 로그인한 뒤에는 화면을 잠가 둡니다.\n• 멈추면 전원 버튼으로 강제로 다시 켜세요. PC Care 가 멈춘 시각과 진행 상황을 기록해 두었다가, 다시 켜지면 '이어서 진행할까요?'라고 묻습니다 (처음부터 다시 하지 않습니다).\n• 다시 시작은 2분 전에 알리고 저장하지 않은 작업을 강제로 닫지는 않습니다. 취소하려면 '자동 재시작 취소'.\n• 'Windows 시작할 때 관리자 권한으로 자동 실행'이 켜집니다. 백신·회사 보안 프로그램도 잠시 꺼질 수 있습니다. 계속할까요?")) return;
                string pw = null;
                if (!H.Logon.AlreadyOn)
                {
                    pw = DarkDialog.AskPassword(Owner, "Windows 로그인 비밀번호", "이 PC 의 Windows 로그인 비밀번호를 입력하세요. 재시작 뒤 자동 로그인에만 쓰고, 끝나면 지웁니다.\n(PIN 이 아니라 비밀번호입니다. 입력한 글자는 PC Care 의 어떤 파일에도 저장하지 않습니다.)");
                    if (pw == null) { huntRes.Text = "비밀번호를 입력하지 않아 시작하지 않았습니다."; Relayout(); return; }
                }
                huntRes.Text = "준비 중…"; Relayout();
                huntRes.Text = await H.Hunt.StartAsync(m => BeginInvoke(new Action(() => { huntRes.Text = m; Relayout(); })), true, min, pw);
                pw = null;
                ShowHunt();
            }, true, "\uE768"),
            Theme.Btn("자동 재시작 취소", async (_, _) => { huntRes.Text = await H.Hunt.CancelRebootAsync(); ShowHunt(); }, false, "\uE711"),
            Theme.Btn("멈춘 뒤 이어서 진행", async (_, _) => { huntRes.Text = await H.Hunt.ResumeAsync(true); ShowHunt(); }, false, "\uE768"),
            Theme.Btn("여기서 그만 (모두 원래대로)", async (_, _) => { huntRes.Text = await H.Hunt.ResumeAsync(false); ShowHunt(); }, false, "\uE7A7")));
        hunt.Add(Theme.Row(
            Theme.Btn("반자동 시작 (재시작은 내가)", async (_, _) =>
            {
                if (!DarkDialog.Confirm(Owner, "멈춤 범인 찾기", "복원 지점을 만든 뒤 목록의 프로그램을 모두 끕니다. 백신·회사 보안 프로그램도 잠시 꺼질 수 있습니다 (회사 규정이 있으면 전산 담당자와 상의하세요).\n그 뒤로는 PC Care 가 알아서 절반씩 켜 보며 범인을 찾고, 찾으면 범인만 꺼 두고 나머지는 되돌립니다. 시작할까요?")) return;
                huntRes.Text = "준비 중…"; Relayout();
                huntRes.Text = await H.Hunt.StartAsync(m => BeginInvoke(new Action(() => { huntRes.Text = m; Relayout(); })));
                ShowHunt();
            }, false, "\uE721"),
            Theme.Btn("모두 끄고 직접 켜 보기", async (_, _) =>
            {
                if (H.Hunt.State.All.Count == 0) await H.Hunt.PreviewAsync();
                if (!DarkDialog.Confirm(Owner, "모두 끄고 직접 켜 보기", "목록의 프로그램을 모두 끄고(자동 범인 찾기 없이), 그 뒤로는 체크한 것만 '체크한 것 켜기'로 하나씩 켜 보며 확인합니다.\n'그만두고 모두 원래대로'를 누르기 전까지는 꺼 둔 것이 그대로 꺼져 있습니다. 시작할까요?")) return;
                huntRes.Text = await H.Hunt.ManualAsync(H.Hunt.State.All.Select(BootHunt.Key), true); ShowHunt();
            }, false, "\uE711"),
            Theme.Btn("체크한 것 끄기", async (_, _) => { var k = Checked(); if (k.Count == 0) { huntRes.Text = "먼저 끌 것에 체크하세요."; Relayout(); return; } huntRes.Text = await H.Hunt.ManualAsync(k, true); ShowHunt(); }, false, "\uE711"),
            Theme.Btn("체크한 것 켜기", async (_, _) => { var k = Checked(); if (k.Count == 0) { huntRes.Text = "먼저 켤 것에 체크하세요."; Relayout(); return; } huntRes.Text = await H.Hunt.ManualAsync(k, false); ShowHunt(); }, false, "\uE73E")));
        hunt.Add(Theme.Row(
            Theme.Btn("지금 다시 시작", (_, _) => { if (DarkDialog.Confirm(Owner, "다시 시작", "저장하지 않은 작업을 저장했나요? 지금 다시 시작합니다.")) _ = Shell.Run("shutdown.exe", "/r /t 5"); }, false, "\uE777"),
            Theme.Btn("그만두고 모두 원래대로", async (_, _) => { huntRes.Text = await H.Hunt.StopAsync(false); ShowHunt(); }, false, "\uE7A7"),
            Theme.Btn("범인만 꺼 두고 끝내기", async (_, _) => { huntRes.Text = await H.Hunt.StopAsync(true); ShowHunt(); }, false, ""),
            Theme.Btn("칸 너비 원래대로", (_, _) => huntList.ResetWidths(), false, "")));
        hunt.Add(huntRes);
        hunt.Add(huntLog);
        hunt.Add(Theme.Note("범인 찾기 중에는 PC Care 의 자동 정리·감시·동기화가 쉬고(PC Care 도 후보라서) 멈춤 기록과 범인 찾기만 합니다. '끌 수 없음 (자체 보호)'은 보안 프로그램이 스스로 꺼지지 않게 막은 것으로, 부팅 직후 멈춤의 가장 흔한 원인이기도 합니다."));
        Add(hunt);
        ShowHunt();
        if (H.Hunt.State.All.Count == 0 && SysInfo.IsAdmin) _ = H.Hunt.PreviewAsync().ContinueWith(_ => { if (IsHandleCreated) BeginInvoke(new Action(ShowHunt)); });

        var hc = new Card("통합 점검 (버튼 하나로 전부)", null);
        hc.Add(_hSummary);
        _hScan = Theme.Btn("통합 점검 시작", null, true, "\uE721");
        _hScan.Tip = "12가지를 차례로 검사합니다 (1~3분). 진행률은 아래 상태줄에 보입니다.";
        _hScan.Click += async (_, _) => await HealthScan();
        _hFixAll = Theme.Btn("모두 고치기", null, false, "\uE90F");
        _hFixAll.Tip = "찾은 문제를 전부 고칩니다 (재부팅이 필요한 것 포함).";
        _hFixAll.Click += async (_, _) => await HealthFix(all: true);
        _hFixSel = Theme.Btn("선택한 항목 고치기", null, false, "\uE73E");
        _hFixSel.Tip = "체크한 항목만 고칩니다.";
        _hFixSel.Click += async (_, _) => await HealthFix(all: false);
        _hFixAll.Enabled = _hFixSel.Enabled = false;
        hc.Add(Theme.Row(_hScan, _hFixAll, _hFixSel, Theme.Btn("멈추기", (_, _) => _cts?.Cancel(), false, "\uE71A")));
        hc.Add(_hList);
        hc.Add(_hRes);
        hc.Add(_hOk);
        hc.Add(Theme.Note("체크가 처음부터 켜진 항목은 안전한 수리입니다. 재부팅이 필요하거나 조심해야 하는 수리는 꺼져 있으니 필요하면 직접 체크하세요. 자세한 진행 기록은 맨 아래 '결과' 칸에 나옵니다."));
        Add(hc);
        foreach (var grp in H.Repair.Tools.GroupBy(t => t.Group))
        {
            var card = new Card(grp.Key switch { "점검" => "1. 점검하기", "복구" => "2. 고치기", _ => "3. 고급 / 부팅 문제" }, null);
            foreach (var t in grp)
            {
                var tool = t;
                var b = Theme.Btn(t.Title + (t.Admin && !SysInfo.IsAdmin ? " (관리자)" : ""), null, t.Id == "check.all", null);
                b.Click += (_, _) => Start(tool, b);
                b.Tip = t.Desc + (t.Admin ? " (관리자 권한 필요)" : "");
                card.Add(Theme.Row(b));
                card.Add(Theme.Lbl("    " + t.Desc, Theme.Small, Theme.Sub));
            }
            Add(card);
        }
        var oc = new Card("결과", null);
        oc.Add(_out);
        oc.Add(Theme.Row(
            Theme.Btn("멈추기", (_, _) => _cts?.Cancel(), false, ""),
            Theme.Btn("결과 복사", (_, _) => { if (_out.TextLength > 0) Clipboard.SetText(_out.Text); }, false, ""),
            Theme.Btn("결과 저장", (_, _) =>
            {
                using var sd = new SaveFileDialog { FileName = $"PcCare_점검_{DateTime.Now:yyyyMMdd_HHmm}.txt", Filter = "텍스트|*.txt" };
                if (sd.ShowDialog(Owner) == DialogResult.OK) File.WriteAllText(sd.FileName, _out.Text, Encoding.UTF8);
            }, false, ""),
            Theme.Btn("지우기", (_, _) => _out.Clear(), false, "")));
        Add(oc);
    }

    async Task HealthScan()
    {
        if (_running) { DarkDialog.Info(Owner, "실행 중", "다른 작업이 실행 중입니다. 끝나거나 '멈추기' 후 다시 해주세요."); return; }
        _running = true; _cts = new CancellationTokenSource();
        _hScan.Enabled = _hFixAll.Enabled = _hFixSel.Enabled = false;
        _hRes.Text = ""; _hSummary.Text = "검사 중입니다… (1~3분)"; _hSummary.ForeColor = Theme.Accent; Relayout();
        using var task = H.BeginTask("통합 점검");
        Write($"\r\n===== 통합 점검 시작 ({DateTime.Now:HH:mm:ss}) =====");
        try
        {
            var list = await H.Health.ScanAsync(l => { if (IsHandleCreated) BeginInvoke(new Action(() => Write(l))); }, _cts.Token);
            task.Result = list.Count == 0 ? "문제 없음" : $"문제 {list.Count}개 찾음";
            RenderHealth();
            Write($"===== 통합 점검 끝: 문제 {list.Count}개 =====");
        }
        catch (OperationCanceledException) { _hSummary.Text = "검사를 멈췄습니다."; _hSummary.ForeColor = Theme.Warn; task.Result = "멈춤"; }
        catch (Exception ex) { _hSummary.Text = "검사 중 오류: " + ex.Message; _hSummary.ForeColor = Theme.Bad; Log.Error("통합 점검", ex); }
        finally { _running = false; _hScan.Enabled = true; Relayout(); }
    }

    void RenderHealth()
    {
        foreach (Control c in _hList.Controls.Cast<Control>().ToList()) c.Dispose();
        _hList.Controls.Clear(); _checks.Clear();
        var list = H.Health.Findings;
        if (list.Count == 0)
        {
            _hSummary.Text = "✔ 문제를 찾지 못했습니다. PC 상태가 좋습니다.";
            _hSummary.ForeColor = Theme.Good;
        }
        else
        {
            int crit = list.Count(f => f.Sev == Severity.Critical);
            _hSummary.Text = $"문제 {list.Count}개 찾음" + (crit > 0 ? $" (심각 {crit}개)" : "") + " · 고칠 항목을 체크하고 '선택한 항목 고치기' 또는 '모두 고치기'를 누르세요.";
            _hSummary.ForeColor = crit > 0 ? Theme.Bad : Theme.Warn;
        }
        foreach (var f in list)
        {
            var color = f.Sev switch { Severity.Critical => Theme.Bad, Severity.Warning => Theme.Warn, _ => Theme.Accent };
            var tag = f.Sev switch { Severity.Critical => "심각", Severity.Warning => "주의", _ => "참고" };
            var t = new Toggle($"[{tag}] {f.Title}", f.Recommended && f.Fix != null) { ForeColor = color };
            t.Enabled = f.Fix != null;
            t.Width = Math.Min(t.Width, Theme.S(1100));
            Help.Attach(t, f.Detail);
            _checks.Add((f, t));
            _hList.Add(t);
            _hList.Add(Theme.Lbl($"      {f.Detail}" + (f.Fix != null ? $"\n      → 고치기: {f.FixText}{(f.Admin ? " (관리자)" : "")}" : ""), Theme.Small, Theme.Sub));
        }
        _hOk.Text = H.Health.Ok.Count == 0 ? "" : "정상: " + string.Join(" · ", H.Health.Ok.Select(o => "✔ " + o));
        _hFixAll.Enabled = _hFixSel.Enabled = list.Any(f => f.Fix != null);
        Relayout();
    }

    async Task HealthFix(bool all)
    {
        if (_running) return;
        var items = _checks.Where(c => c.f.Fix != null && (all || c.t.Checked)).Select(c => c.f).ToList();
        if (items.Count == 0) { _hRes.Text = "고칠 항목을 체크해 주세요."; _hRes.ForeColor = Theme.Warn; Relayout(); return; }
        var needAdmin = items.Where(f => f.Admin && !SysInfo.IsAdmin).ToList();
        if (needAdmin.Count > 0)
        {
            if (DarkDialog.Confirm(Owner, "관리자 권한 필요",
                $"{string.Join(", ", needAdmin.Select(f => f.FixText))} 은(는) 관리자 권한이 필요합니다.\n관리자 모드로 다시 실행할까요? (다시 실행한 뒤 통합 점검을 한 번 더 눌러 주세요)\n\n'아니오'를 누르면 관리자 없이 되는 것만 고칩니다.", "관리자 모드로", "아니오"))
            { H.RestartAsAdmin(); return; }
        }
        var risky = items.Where(f => !f.Recommended).ToList();
        if (risky.Count > 0 && !DarkDialog.Confirm(Owner, "확인", $"아래는 재부팅이 필요하거나 조심해야 하는 수리입니다:\n• {string.Join("\n• ", risky.Select(f => f.FixText))}\n\n저장 안 한 작업을 먼저 저장하세요. 계속할까요?")) return;
        _running = true; _cts = new CancellationTokenSource();
        _hScan.Enabled = _hFixAll.Enabled = _hFixSel.Enabled = false;
        using var task = H.BeginTask("통합 점검 고치기");
        try
        {
            var r = await H.Health.FixAsync(items, l => { if (IsHandleCreated) BeginInvoke(new Action(() => Write(l))); }, _cts.Token);
            _hRes.Text = string.Join("\n", r);
            _hRes.ForeColor = r.Any(x => x.StartsWith("✖") || x.Contains("건너뜀")) ? Theme.Warn : Theme.Good;
            task.Result = $"{r.Count(x => x.StartsWith("✔"))}개 고침";
            Log.Act("통합 점검 고치기: " + task.Result);
        }
        catch (OperationCanceledException) { _hRes.Text = "멈췄습니다."; _hRes.ForeColor = Theme.Warn; }
        finally
        {
            _running = false; _hScan.Enabled = true;
            _hFixAll.Enabled = _hFixSel.Enabled = H.Health.Findings.Any(f => f.Fix != null);
            _hSummary.Text += "  (고친 뒤 '통합 점검 시작'을 다시 눌러 확인해 보세요)";
            Relayout();
        }
    }

    async void Start(RepairTool t, FlatBtn b)
    {
        if (_running) { DarkDialog.Info(Owner, "실행 중", "다른 작업이 실행 중입니다. 끝나거나 '멈추기' 후 다시 해주세요."); return; }
        if (t.Admin && !SysInfo.IsAdmin)
        {
            if (DarkDialog.Confirm(Owner, "관리자 권한 필요", $"'{t.Title}' 은(는) 관리자 권한이 필요합니다. 관리자 모드로 다시 실행할까요?"))
                H.RestartAsAdmin();
            return;
        }
        if (t.Confirm && !DarkDialog.Confirm(Owner, t.Title, t.ConfirmText)) return;
        _running = true;
        using var task = H.BeginTask(t.Title);
        _cts = new CancellationTokenSource();
        b.Enabled = false;
        Write($"\r\n===== {t.Title} 시작 ({DateTime.Now:HH:mm:ss}) =====");
        try
        {
            await t.Run(line => { if (IsHandleCreated) BeginInvoke(new Action(() => Write(line))); }, _cts.Token);
            Write($"===== {t.Title} 끝 =====");
            task.Result = "결과는 '점검·복구' 화면 아래 결과 창에 있습니다";
            Log.Act("점검·복구: " + t.Title);
        }
        catch (OperationCanceledException) { Write("멈췄습니다."); }
        catch (Exception ex) { Write("오류: " + ex.Message); Log.Error(t.Title, ex); }
        finally { _running = false; b.Enabled = true; }
    }

    void Write(string s)
    {
        _out.AppendText(s.Replace("\n", "\r\n") + "\r\n");
        if (_out.TextLength > 200_000) _out.Text = _out.Text[^100_000..];
    }
}
