using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI;

/// <summary>어두운 테마 대화상자 기본</summary>
public class DarkDialog : Form
{
    protected readonly Stack Body;
    protected readonly FlowLayoutPanel Buttons;

    public DarkDialog(string title, int width = 520)
    {
        Text = title;
        Icon = AppInfo.AppIcon;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.Base;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Theme.S(width), Theme.S(200));

        Buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = Theme.S(58),
            Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(8)), BackColor = Theme.Panel
        };
        Body = new Stack(false) { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(22), Theme.S(18), Theme.S(22), Theme.S(12)) };
        Controls.Add(Body);
        Controls.Add(Buttons);
    }

    protected FlatBtn AddButton(string text, DialogResult result, bool primary = false, Action onClick = null)
    {
        var b = Theme.Btn(text, (_, _) => { onClick?.Invoke(); if (result != DialogResult.None) { DialogResult = result; Close(); } }, primary); // None = 창을 닫지 않는 버튼
        b.Margin = new Padding(Theme.S(8), 0, 0, 0);
        Buttons.Controls.Add(b);
        return b;
    }

    /// <summary>내용 높이에 맞춰 창 크기 조절</summary>
    protected void FitHeight()
    {
        int h = Body.Measure(ClientSize.Width) + Buttons.Height;
        // 부모 창이 있는 화면 기준 (듀얼 모니터에서도 프로그램이 있는 화면에)
        var scr = Owner != null ? Screen.FromControl(Owner) : Screen.FromPoint(Cursor.Position);
        var wa = scr.WorkingArea;
        ClientSize = new Size(Math.Min(ClientSize.Width, wa.Width - Theme.S(40)), Math.Min(h, wa.Height - Theme.S(80)));
        // 높이를 바꾼 뒤 다시 가운데로 (예전에는 가운데에 놓은 뒤 높이가 늘어서 아래가 작업 표시줄에 가려졌음)
        Location = new Point(wa.Left + Math.Max(0, (wa.Width - Width) / 2), wa.Top + Math.Max(0, (wa.Height - Height) / 2));
    }

    protected override void OnShown(EventArgs e) { FitHeight(); base.OnShown(e); }

    public static void Info(IWin32Window owner, string title, string msg)
    {
        using var d = new DarkDialog(title);
        d.Body.Add(Theme.Lbl(msg));
        d.AddButton("확인", DialogResult.OK, true);
        d.ShowDialog(owner);
    }

    public static bool Confirm(IWin32Window owner, string title, string msg, string yes = "예", string no = "아니오")
    {
        using var d = new DarkDialog(title);
        d.Body.Add(Theme.Lbl(msg));
        d.AddButton(no, DialogResult.No);
        d.AddButton(yes, DialogResult.Yes, true);
        return d.ShowDialog(owner) == DialogResult.Yes;
    }

    /// <summary>비밀번호 입력 (글자는 ●로 가림, 앞뒤 공백도 비밀번호의 일부라 자르지 않음). 취소하면 null</summary>
    public static string AskPassword(IWin32Window owner, string title, string label)
    {
        using var d = new DarkDialog(title, 540);
        d.Body.Add(Theme.Lbl(label));
        var tb = d.Body.Add(Theme.Input(""));
        tb.UseSystemPasswordChar = true; tb.Height = Theme.S(28);
        d.AddButton("취소", DialogResult.Cancel);
        d.AddButton("확인", DialogResult.OK, true);
        d.AcceptButton = (IButtonControl)d.Buttons.Controls[1];
        var pw = d.ShowDialog(owner) == DialogResult.OK ? tb.Text : null;
        tb.Text = ""; // 화면 칸의 글자는 바로 지움
        return pw;
    }

    public static string Ask(IWin32Window owner, string title, string label, string value = "")
    {
        using var d = new DarkDialog(title, 460);
        d.Body.Add(Theme.Lbl(label));
        var tb = d.Body.Add(Theme.Input(value));
        tb.Height = Theme.S(28);
        d.AddButton("취소", DialogResult.Cancel);
        d.AddButton("확인", DialogResult.OK, true);
        d.AcceptButton = (IButtonControl)d.Buttons.Controls[1];
        return d.ShowDialog(owner) == DialogResult.OK ? tb.Text.Trim() : null;
    }
}

/// <summary>처음 실행할 때 기본 선택</summary>
public sealed class WelcomeDialog : DarkDialog
{
    public WelcomeDialog(AppHost h) : base($"{AppInfo.Name} 시작하기 · {AppInfo.VersionLabel}", 560)
    {
        var s = h.S;
        Body.Add(Theme.Lbl($"{AppInfo.Name} 에 오신 걸 환영합니다", Theme.Title));
        Body.Add(Theme.Note("PC 를 늘 가볍게 유지하도록 도와드립니다. 아래 선택은 나중에 '설정'에서 언제든 바꿀 수 있습니다.\n" +
                            "버튼에 마우스를 올리면 설명이 뜨고, F1 을 누르면 사용 설명서가 열립니다."));

        var auto = Body.Add(new Toggle("Windows 시작할 때 자동 실행", s.AutoStart));
        var widget = Body.Add(new Toggle("바탕화면 위젯 표시", s.ShowWidget));
        var clean = Body.Add(new Toggle("메모리 자동 정리 (부족할 때 + 주기적으로)", s.AutoCleanEnabled));
        var spec = Body.Add(new Toggle("내 PC 사양을 검사해서 알맞게 설정하기", true));

        var monRow = Theme.Row(Theme.Caption("위젯을 띄울 모니터", 140));
        var mons = Monitors.List();
        var monCombo = Theme.Combo(mons.Select(m => m.label), 300);
        monCombo.SelectedIndex = Math.Max(0, mons.FindIndex(m => m.device == s.WidgetMonitor));
        monRow.Controls.Add(monCombo);
        if (Screen.AllScreens.Length > 1) Body.Add(monRow);

        Body.Add(Theme.Header("광고 처리"));
        Body.Add(Theme.Note("Windows 의 추천·광고와, 다른 프로그램이 띄우는 광고 팝업을 어떻게 할까요? 이 선택은 앞으로 계속 적용됩니다."));
        var rBlock = Radio("계속 안 보이게 차단 (추천)", s.AdChoice != "allow");
        var rLater = Radio("이번엔 넘어가고 다음에 다시 묻기", false);
        var rAllow = Radio("그냥 보이게 두기 (다시 묻지 않음)", s.AdChoice == "allow");
        Body.Add(rBlock); Body.Add(rLater); Body.Add(rAllow);

        AddButton("시작하기", DialogResult.OK, true, () =>
        {
            s.AutoStart = auto.Checked;
            s.ShowWidget = widget.Checked;
            s.AutoCleanEnabled = clean.Checked;
            s.WidgetMonitor = mons[Math.Max(0, monCombo.SelectedIndex)].device;
            s.AdChoice = rBlock.Checked ? "block" : rAllow.Checked ? "allow" : "ask";
            s.FirstRunDone = true;
            RunSpecScan = spec.Checked;
            h.Save();
        });
    }

    public bool RunSpecScan { get; private set; }

    static RadioButton Radio(string text, bool on) => new()
    {
        Text = text, Checked = on, ForeColor = Theme.Text, Font = Theme.Base, Height = Theme.S(26), BackColor = Color.Transparent
    };
}

/// <summary>"다음에 다시 묻기"를 고른 경우 다음 실행 때 묻는 창</summary>
public sealed class AdChoiceDialog : DarkDialog
{
    public AdChoiceDialog(AppHost h) : base("광고 차단 선택", 480)
    {
        Body.Add(Theme.Lbl("Windows 추천·광고와 광고 팝업을 계속 안 보이게 할까요?", Theme.Big));
        Body.Add(Theme.Note("선택하면 앞으로 계속 적용됩니다. 설정 > 광고 차단에서 바꿀 수 있습니다."));
        AddButton("다음에", DialogResult.Ignore);
        AddButton("보이게 두기", DialogResult.No, false, () => { h.S.AdChoice = "allow"; h.Save(); });
        AddButton("계속 차단", DialogResult.Yes, true, () => { h.S.AdChoice = "block"; h.Save(); });
    }
}

/// <summary>광고 같은 창이 처음 떴을 때 오른쪽 아래에 뜨는 질문 창</summary>
public sealed class AdPromptToast : Form
{
    readonly System.Windows.Forms.Timer _timeout = new() { Interval = 25000 };

    public AdPromptToast(AppHost h, AdWindow w)
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual; BackColor = Theme.Panel; ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(Theme.S(380), Theme.S(170));
        var wa = Screen.FromRectangle(w.Bounds).WorkingArea;
        Location = new Point(wa.Right - Width - Theme.S(16), wa.Bottom - Height - Theme.S(16));

        var body = new Stack(false) { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(8)), Gap = Theme.S(6) };
        body.Add(Theme.Lbl("광고 창이 뜬 것 같습니다", Theme.Bold, Theme.Warn));
        var title = string.IsNullOrWhiteSpace(w.Title) ? "(제목 없음)" : w.Title;
        body.Add(Theme.Lbl($"{w.Process} · {title}", Theme.Small, Theme.Sub));
        body.Add(Theme.Lbl("앞으로 이 창을 계속 안 보이게 할까요?"));
        void Pick(string d) { _timeout.Stop(); h.AdGuard.Decide(w, d); Close(); }
        var row = Theme.Row(
            Theme.Btn("계속 숨기기", (_, _) => Pick("block"), true),
            Theme.Btn("이번만 닫기", (_, _) => Pick("once")),
            Theme.Btn("광고 아님", (_, _) => Pick("allow")));
        Help.Attach(row.Controls[row.Controls.Count - 1], $"'{w.Process}' 프로그램의 창은 앞으로 묻지 않습니다");
        body.Add(row);
        Controls.Add(body);
        _timeout.Tick += (_, _) => { _timeout.Stop(); Close(); };
        _timeout.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(Theme.Accent, Theme.S(2));
        e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }

    protected override void Dispose(bool disposing) { if (disposing) _timeout.Dispose(); base.Dispose(disposing); }
}

/// <summary>오류가 났을 때</summary>
public sealed class CrashDialog : DarkDialog
{
    public string Choice { get; private set; } = "continue";

    public CrashDialog(Exception ex, bool fatal) : base("문제가 생겼습니다", 520)
    {
        Body.Add(Theme.Lbl("PC Care 에서 예상하지 못한 오류가 났습니다.", Theme.Big));
        Body.Add(Theme.Note("다시 시작하면 대부분 해결됩니다. 계속 반복되면 '초기화 후 다시 시작'을 눌러 주세요. (만든 백업과 Windows 는 영향 없음)"));
        var msg = ex?.Message ?? "알 수 없는 오류";
        Body.Add(Theme.Lbl(msg.Length > 300 ? msg[..300] + "..." : msg, Theme.Small, Theme.Sub));
        Body.Add(Theme.Note("자세한 기록: " + AppInfo.LogDir));
        AddButton("종료", DialogResult.Abort, false, () => Choice = "exit");
        if (!fatal) AddButton("무시하고 계속", DialogResult.Ignore, false, () => Choice = "continue");
        AddButton("초기화 후 다시 시작", DialogResult.Retry, false, () => Choice = "reset");
        AddButton("다시 시작", DialogResult.OK, true, () => Choice = "restart");
    }
}

/// <summary>바로 가기 추가/수정</summary>
public sealed class LaunchEditDialog : DarkDialog
{
    public LaunchItem Item { get; }

    static readonly (string id, string name)[] Kinds = { ("app", "프로그램"), ("game", "게임"), ("folder", "폴더"), ("web", "웹사이트") };

    public LaunchEditDialog(LaunchItem item, bool isNew) : base(isNew ? "바로 가기 추가" : "바로 가기 수정", 540)
    {
        Item = item;
        TextBox Field(string label, string value)
        {
            var row = Theme.Row(Theme.Caption(label, 90));
            var tb = Theme.Input(value, 320);
            tb.Height = Theme.S(28);
            row.Controls.Add(tb);
            Body.Add(row);
            return tb;
        }

        var kindRow = Theme.Row(Theme.Caption("종류", 90));
        var kind = Theme.Combo(Kinds.Select(k => k.name), 160);
        kind.SelectedIndex = Math.Max(0, Array.FindIndex(Kinds, k => k.id == item.Kind));
        kindRow.Controls.Add(kind);
        Body.Add(kindRow);

        var name = Field("이름", item.Name);
        var target = Field("경로/주소", item.Target);
        var browse = Theme.Btn("찾아보기...", (_, _) =>
        {
            var k = Kinds[kind.SelectedIndex].id;
            if (k == "folder")
            {
                using var fd = new FolderBrowserDialog { SelectedPath = target.Text };
                if (fd.ShowDialog(this) == DialogResult.OK) { target.Text = fd.SelectedPath; if (name.Text == "") name.Text = new DirectoryInfo(fd.SelectedPath).Name; }
            }
            else if (k != "web")
            {
                using var od = new OpenFileDialog { Filter = "실행 파일 (*.exe;*.lnk;*.url;*.bat)|*.exe;*.lnk;*.url;*.bat;*.cmd|모든 파일|*.*" };
                if (od.ShowDialog(this) == DialogResult.OK) { target.Text = od.FileName; if (name.Text == "") name.Text = Path.GetFileNameWithoutExtension(od.FileName); }
            }
        });
        ((FlowLayoutPanel)target.Parent).Controls.Add(browse);
        var args = Field("실행 옵션", item.Args);
        var onWidget = Body.Add(new Toggle("바탕화면 위젯에 표시", item.OnWidget));
        Body.Add(Theme.Note("웹사이트는 https:// 로 시작하는 주소를, 게임은 exe 또는 steam://rungameid/번호 를 넣으면 됩니다."));

        AddButton("취소", DialogResult.Cancel);
        AddButton("저장", DialogResult.OK, true, () =>
        {
            item.Kind = Kinds[Math.Max(0, kind.SelectedIndex)].id;
            item.Name = string.IsNullOrWhiteSpace(name.Text) ? Path.GetFileNameWithoutExtension(target.Text) : name.Text.Trim();
            item.Target = target.Text.Trim();
            if (item.Kind == "web" && !item.Target.Contains("://")) item.Target = "https://" + item.Target;
            item.Args = args.Text.Trim();
            item.OnWidget = onWidget.Checked;
        });
    }
}

/// <summary>사양 맞춤 설정 미리보기</summary>
public sealed class SpecApplyDialog : DarkDialog
{
    readonly List<(SpecChange c, ListViewItem it)> _rows = new();
    /// <summary>체크한(적용할) 항목</summary>
    public List<SpecChange> Chosen => _chosenSnap ?? _rows.Where(r => !r.c.Locked && r.it.Checked).Select(r => r.c).ToList();
    /// <summary>이번에 보여 준 항목 중 체크를 뺀 것의 이름 (다음 검사 때도 빼 둠)</summary>
    public List<string> UncheckedTitles => _uncheckedSnap ?? _rows.Where(r => !r.c.Locked && !r.it.Checked).Select(r => r.c.Title).ToList();
    // 창이 닫히기 전(목록이 살아 있을 때) 눌린 시점의 선택을 복사해 둠
    List<SpecChange> _chosenSnap; List<string> _uncheckedSnap;
    /// <summary>이번에 보여 준 항목 이름 전부</summary>
    public List<string> ShownTitles => _rows.Select(r => r.c.Title).ToList();

    public SpecApplyDialog(PcSpec spec, List<SpecChange> changes, ISet<string> skipped = null) : base("사양에 맞게 설정하기", 620)
    {
        skipped ??= new HashSet<string>();
        Body.Add(Theme.Lbl($"이 PC 는 {spec.TierName} 입니다", Theme.Title));
        Body.Add(Theme.Note(string.Join(" · ", spec.TierReasons)));
        if (changes.Count == 0)
        {
            Body.Add(Theme.Lbl("이미 사양에 맞게 설정되어 있습니다. 바꿀 것이 없습니다.", null, Theme.Good));
            AddButton("닫기", DialogResult.Cancel, true);
            return;
        }
        Body.Add(Theme.Lbl("적용할 것에 체크하세요 (체크를 뺀 항목은 다음에 다시 검사해도 빠진 채로 둡니다):"));
        var list = new DarkList(("항목", 260), ("지금", 110), ("바뀜", 160)) { Height = Theme.S(Math.Min(320, 34 + changes.Count * 26)), CheckBoxes = true };
        FlatBtn apply = null;
        // 체크 상태 변화에는 창이 완전히 뜬 뒤(Shown)부터만 반응: 창이 만들어지는 중에는 목록 항목이 아직 다 만들어지지 않아
        // 그때 항목의 체크 상태를 읽으면 "'-1' 은 'index' 에 사용할 수 없습니다" 오류가 남
        bool ready = false;
        foreach (var c in changes)
        {
            var it = new ListViewItem(new[] { c.Title, c.From, c.Locked ? "잠금 - 그대로 둠" : c.To });
            if (c.Locked) it.ForeColor = Theme.Sub;
            list.Items.Add(it);
            _rows.Add((c, it));
        }
        // 시작 체크 상태는 항목을 다 넣은 뒤에 한 번에 (넣는 도중에는 이벤트가 없도록)
        foreach (var (c, it) in _rows) it.Checked = !c.Locked && !skipped.Contains(c.Title);
        void UpdateBtn()
        {
            if (!ready || apply == null) return;
            try { int n = Chosen.Count; apply.Text = $"{n}개 적용"; apply.Enabled = n > 0; apply.Invalidate(); }
            catch (Exception ex) { Log.Error("사양 맞춤 창 갱신", ex); }
        }
        list.ItemCheck += (_, e) =>
        {
            if (!ready) return;
            try { var row = _rows.FirstOrDefault(r => r.it.Index == e.Index); if (row.c != null && row.c.Locked) e.NewValue = e.CurrentValue; }   // 잠근 항목은 체크 못 함
            catch (Exception ex) { Log.Error("사양 맞춤 체크", ex); }
        };
        list.ItemChecked += (_, _) => UpdateBtn();
        Shown += (_, _) => { ready = true; UpdateBtn(); };
        Body.Add(list);
        Body.Add(Theme.Note("'내 설정 유지'로 잠근 항목은 바꾸지 않습니다. 바뀐 Windows 설정은 '설정 점검'에서 원래대로 되돌릴 수 있습니다. 이 선택은 이 PC 설정에만 저장됩니다."));
        AddButton("취소", DialogResult.Cancel);
        apply = AddButton($"{_rows.Count(r => !r.c.Locked && !skipped.Contains(r.c.Title))}개 적용", DialogResult.OK, true, () =>
        {
            _chosenSnap = _rows.Where(r => !r.c.Locked && r.it.Checked).Select(r => r.c).ToList();
            _uncheckedSnap = _rows.Where(r => !r.c.Locked && !r.it.Checked).Select(r => r.c.Title).ToList();
        });
    }
}

/// <summary>이 PC 에 설치할지 묻기</summary>
public sealed class InstallDialog : DarkDialog
{
    public bool Desktop { get; private set; } = true;

    public InstallDialog() : base("PC Care 설치", 520)
    {
        Body.Add(Theme.Lbl("이 PC 에 PC Care 를 설치할까요?", Theme.Big));
        Body.Add(Theme.Note("지금은 '" + AppInfo.ExeDir + "' 에서 실행 중입니다.\n" +
                            "설치하면 사용자 폴더에 복사되고 시작 메뉴에 등록됩니다. 새 버전이 나오면 관리자 권한 창 없이 자동으로 업데이트됩니다.\n" +
                            "설치해도 설정은 그대로입니다. 받은 exe 파일은 지워도 됩니다."));
        var desk = Body.Add(new Toggle("바탕화면에 바로가기 만들기", true));
        AddButton("그냥 여기서 실행", DialogResult.Cancel);
        AddButton("설치 (권장)", DialogResult.OK, true, () => Desktop = desk.Checked);
    }
}

/// <summary>업데이트 직후 '새로워진 점' (변경 기록에서 이전 버전 다음부터 지금까지 자동으로 뽑음)</summary>
public sealed class WhatsNewDialog : DarkDialog
{
    public WhatsNewDialog(AppHost h, string fromVersion) : base($"새로워진 점 - {AppInfo.Name} {AppInfo.VersionLabel}", 640)
    {
        var notes = ChangeNotes.Since(fromVersion);
        if (string.IsNullOrWhiteSpace(notes)) notes = ChangeNotes.Since(null);
        Body.Add(Theme.Lbl(string.IsNullOrEmpty(fromVersion) || fromVersion == AppInfo.Version
            ? $"{AppInfo.VersionLabel} 에서 바뀐 점입니다."
            : $"v{fromVersion} → {AppInfo.VersionLabel} 로 업데이트되었습니다. 설정은 그대로 유지됩니다.", Theme.Bold));
        var tb = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
            Text = notes.Replace("\r\n", "\n").Replace("\n", "\r\n"),
            BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Height = Theme.S(340), Font = Theme.Base
        };
        tb.Select(0, 0);
        Body.Add(tb);
        var again = new Toggle("업데이트한 뒤 이 창을 보여주기", h.S.ShowWhatsNew);
        again.CheckedChanged += (_, _) => { h.S.ShowWhatsNew = again.Checked; h.Save(); };
        Body.Add(again);
        AddButton("확인", DialogResult.OK, true);
        var save = Theme.Btn("저장", (_, _) =>
        {
            using var sd = new SaveFileDialog { FileName = $"PcCare_{AppInfo.VersionLabel}_바뀐점.txt", Filter = "텍스트|*.txt" };
            if (sd.ShowDialog(this) == DialogResult.OK) File.WriteAllText(sd.FileName, tb.Text, System.Text.Encoding.UTF8);
        }, false, "");
        save.Margin = new Padding(Theme.S(8), 0, 0, 0);
        Buttons.Controls.Add(save);
        var copy = Theme.Btn("복사", (_, _) => { try { Clipboard.SetText(tb.Text); } catch { } }, false, "");
        copy.Margin = new Padding(Theme.S(8), 0, 0, 0);
        Buttons.Controls.Add(copy);
    }

    public static void Show(AppHost h, string from, IWin32Window owner = null)
    {
        using var d = new WhatsNewDialog(h, from);
        d.ShowDialog(owner);
    }
}

/// <summary>잃어버린 일정 찾기: 이전 판·보관함·공유 폴더·기록에서 찾은 일정을 골라 되살림</summary>
public sealed class LostPlansDialog : DarkDialog
{
    public LostPlansDialog(AppHost h) : base("잃어버린 일정 찾기", 680)
    {
        var found = h.Planner.FindLost(h.S.PlanSyncFolder);
        Body.Add(Theme.Lbl(found.Count == 0 ? "지금 달력에 없는 일정을 찾지 못했습니다." : $"지금 달력에 없는 일정 {found.Count}개를 찾았습니다. 되살릴 일정에 체크하세요.", Theme.Bold));
        Body.Add(Theme.Note("찾는 곳: 지운 일정 보관함 · 일정 저장 파일의 이전 판과 하루 보관본(14일) · 공유 폴더 파일 · 기록 파일의 '일정 추가' 줄(14일, 제목·날짜만). " +
                            "제목과 날짜가 같은 일정이 이미 달력에 있으면 빼고 보여 줍니다."));
        var list = new DarkList(("날짜", 110), ("시간", 60), ("제목", 300), ("찾은 곳", 170)) { CheckBoxes = true, Height = Theme.S(300) };
        foreach (var (item, from) in found)
        {
            var it = new ListViewItem(new[] { $"{item.Date:yyyy-MM-dd}({"일월화수목금토"[(int)item.Date.DayOfWeek]})", item.HasTime ? item.Time : "", item.Title, from })
            { Tag = item, Checked = from != "기록 파일" };
            list.Items.Add(it);
        }
        Body.Add(list);
        if (found.Count > 0)
            Body.Add(Theme.Row(
                Theme.Btn("모두 체크", (_, _) => { foreach (ListViewItem i in list.Items) i.Checked = true; }, false, ""),
                Theme.Btn("모두 해제", (_, _) => { foreach (ListViewItem i in list.Items) i.Checked = false; }, false, "")));
        Body.Add(Theme.Note("이것으로도 없으면: 파일 탐색기에서 %APPDATA%\\PcCare\\planner.json 을 오른쪽 클릭 > '이전 버전 복원'에 예전 판이 있는지 보세요 (Windows 파일 기록·복원 지점이 켜져 있을 때)."));
        AddButton("닫기", DialogResult.Cancel);
        if (found.Count > 0)
            AddButton("체크한 일정 되살리기", DialogResult.OK, true, () =>
            {
                var pick = list.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (PcCare.Services.PlanItem)i.Tag).ToList();
                var n = h.Planner.RestoreFound(pick);
                if (n > 0) h.Notify("일정 되살림", $"{n}개를 되살렸습니다. 다음 맞추기 때 다른 PC·달력 서버에도 다시 올라갑니다.");
            });
    }
}


/// <summary>
/// 일정 내역: 년별 → 월별 → 일자별로 내려가며 보기 (두 번 누르면 한 단계 자세히).
/// 일정이 없는 달·날도 빈 줄로 보여서 흐름이 보임. 위에서 기간을 고르면 아래에 그 기간 일정
/// </summary>
public sealed class PlanHistoryDialog : DarkDialog
{
    public PcCare.Services.PlanItem Picked { get; private set; }
    readonly PcCare.Services.PlannerService P;
    readonly DarkList _periods = new(("기간", 170), ("일정", 55), ("끝냄", 55), ("못 끝냄", 65), ("남음", 55), ("완료율", 170), ("가장 많은 분류", 130)) { Height = Theme.S(250), MultiSelect = false };
    readonly DarkList _items = new(("날짜", 120), ("시간", 75), ("일정", 290), ("분류", 100), ("중요도", 60), ("상태", 70), ("메모", 170)) { Height = Theme.S(220), MultiSelect = false };
    readonly Label _sum = Theme.Lbl("", Theme.Bold);
    readonly Label _path = Theme.Lbl("", Theme.Base, Theme.Accent);
    readonly Label _sel = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly FlatBtn[] _units = new FlatBtn[3];
    readonly FlatBtn _up;
    readonly ComboBox _kind, _range;
    string _unit = "month";
    DateTime? _scopeYear, _scopeMonth;   // 두 번 눌러 들어간 해·달

    public PlanHistoryDialog(PcCare.Services.PlannerService p) : base("일정 내역", 940)
    {
        P = p;
        var names = new[] { ("year", "년별"), ("month", "월별"), ("day", "일자별") };
        for (int k = 0; k < 3; k++)
        {
            var (u, n) = names[k];
            _units[k] = Theme.Btn(n, (_, _) => { _unit = u; if (u == "year") { _scopeYear = null; _scopeMonth = null; } else if (u == "month") _scopeMonth = null; Fill(); }, false, "");
        }
        _up = Theme.Btn("▲ 위로", (_, _) => Up(), false, "");
        _periods.SaveKey = "history.periods"; _items.SaveKey = "history.items";
        _kind = Theme.Combo(new[] { "모든 분류" }.Concat(PcCare.Services.PlannerService.CategoryNames), 130);
        _kind.SelectedIndex = 0;
        _kind.SelectedIndexChanged += (_, _) => Fill();
        _range = Theme.Combo(new[] { "지난 일정 + 앞으로 일정", "지난 일정만 (오늘까지)", "앞으로 일정만 (오늘부터)" }, 190);
        _range.SelectedIndex = 0;
        _range.SelectedIndexChanged += (_, _) => Fill();
        Body.Add(Theme.Row(_units[0], _units[1], _units[2], _up, _kind, _range));
        Body.Add(_path);
        Body.Add(_sum);
        Body.Add(_periods);
        Body.Add(_sel);
        Body.Add(_items);
        Body.Add(Theme.Note("위 목록을 두 번 누르면 한 단계 자세히 봅니다 (년 → 그해의 달 → 그달의 날). 아래 일정을 두 번 누르면 달력에서 그 일정을 엽니다. 일정이 없는 기간은 흐리게 보입니다. " +
                            "칸 너비는 글자에 맞춰 저절로 넓어지고, 머리줄 칸 경계를 끌어서 바꿀 수도 있습니다 (바꾼 너비는 기억함)."));
        Body.Add(Theme.Row(Theme.Btn("칸 너비 원래대로", (_, _) => { _periods.ResetWidths(); _items.ResetWidths(); }, false, "")));
        _periods.SelectedIndexChanged += (_, _) => ShowItems();
        _periods.DoubleClick += (_, _) => Drill();
        _items.DoubleClick += (_, _) => { if (_items.SelectedItems.Count > 0 && _items.SelectedItems[0].Tag is PcCare.Services.PlanItem i) { Picked = i; DialogResult = DialogResult.OK; Close(); } };
        // 완료율 칸: 막대로 그림
        _periods.DrawSubItem += (_, e) =>
        {
            if (e.ColumnIndex != 5 || e.Item.Tag is not PcCare.Services.PlanOffice.Period x) return;
            // 글자는 칸 높이 전체에 (예전엔 위아래를 줄여서 % 가 잘렸음)
            var r = Rectangle.Inflate(e.Bounds, -Theme.S(6), 0);
            const TextFormatFlags tf = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping;
            if (x.All == 0) { TextRenderer.DrawText(e.Graphics, "-", Font, r, Theme.Sub, tf); return; }
            int tw = TextRenderer.MeasureText("100%", Theme.Bold).Width + Theme.S(4);
            int bh = Math.Max(Theme.S(6), Math.Min(Theme.S(10), r.Height - Theme.S(8)));
            var bar = new Rectangle(r.X, r.Y + (r.Height - bh) / 2, Math.Max(Theme.S(20), r.Width - tw - Theme.S(8)), bh);
            using (var bg = new SolidBrush(Color.FromArgb(60, Theme.Sub))) e.Graphics.FillRectangle(bg, bar);
            var col = x.RatePct >= 80 ? Theme.Good : x.RatePct >= 50 ? Theme.Warn : Theme.Bad;
            int w = bar.Width * x.Done / Math.Max(1, x.All), wm = bar.Width * x.Missed / Math.Max(1, x.All);
            using (var b1 = new SolidBrush(Theme.Good)) e.Graphics.FillRectangle(b1, bar.X, bar.Y, w, bar.Height);
            using (var b2 = new SolidBrush(Color.FromArgb(170, Theme.Bad))) e.Graphics.FillRectangle(b2, bar.X + w, bar.Y, wm, bar.Height);
            TextRenderer.DrawText(e.Graphics, x.RatePct + "%", Theme.Bold, new Rectangle(bar.Right + Theme.S(6), e.Bounds.Y, tw, e.Bounds.Height), e.Item.Selected ? Theme.OnAccent : col, tf);
        };
        AddButton("닫기", DialogResult.Cancel);
        AddButton("이 기간 워드로", DialogResult.None, false, () => Export(false));
        AddButton("이 기간 엑셀로", DialogResult.None, false, () => Export(true));
        Fill();
    }

    IEnumerable<PcCare.Services.PlanItem> Source()
    {
        var k = _kind.SelectedIndex <= 0 ? null : _kind.Text;
        var today = DateTime.Today;
        return P.Data.Items.Where(i => P.Visible(i) && (k == null || i.Kind == k) &&
                                       (_range.SelectedIndex != 1 || i.Date.Date <= today) && (_range.SelectedIndex != 2 || i.Date.Date >= today));
    }

    void Fill()
    {
        var names = new[] { "year", "month", "day" };
        for (int k = 0; k < 3; k++)
        {
            bool on = names[k] == _unit;
            _units[k].BackColor = on ? Theme.Accent : Theme.Card; _units[k].ForeColor = on ? Theme.OnAccent : Theme.Text; _units[k].Invalidate();
        }
        var items = Source().ToList();
        var today = DateTime.Today;
        // 보여 줄 기간: 두 번 눌러 들어간 곳이 있으면 그 안, 없으면 일정이 있는 처음 ~ 끝 (오늘도 넣음)
        DateTime from, to;
        if (_unit == "day" && _scopeMonth is DateTime sm) { from = sm; to = sm.AddMonths(1).AddDays(-1); }
        else if (_unit == "month" && _scopeYear is DateTime sy) { from = sy; to = sy.AddMonths(11); }
        else if (_unit == "day" && _scopeYear is DateTime sy2) { from = sy2; to = sy2.AddYears(1).AddDays(-1); }
        else
        {
            var first = items.Count > 0 ? items.Min(i => i.Date.Date) : today;
            var last = items.Count > 0 ? items.Max(i => i.Date.Date) : today;
            if (_range.SelectedIndex != 2 && today > last) last = today;
            if (_range.SelectedIndex != 1 && today < first) first = today;
            if (_range.SelectedIndex == 1 && last > today) last = today;
            from = first; to = last;
            // 일자별은 오늘 앞뒤 45일 (예전엔 마지막 일정 기준이라 내년 생일부터 보였음)
            if (_unit == "day" && (to - from).TotalDays > 91)
            {
                from = today.AddDays(-45) < first ? first : today.AddDays(-45);
                to = today.AddDays(45) > last ? last : today.AddDays(45);
                if (from > to) (from, to) = (to, from);
            }
        }
        var list = PcCare.Services.PlanOffice.Range(items, _unit, from, to);
        _path.Text = "보는 곳: 전체" + (_scopeYear is DateTime y ? $" › {y:yyyy}년" : "") + (_scopeMonth is DateTime m ? $" › {m.Month}월" : "") +
                     $" · {(_unit == "year" ? "년별" : _unit == "month" ? "월별" : "일자별")}";
        _up.Enabled = _scopeYear != null || _scopeMonth != null; _up.Invalidate();
        int all = list.Sum(x => x.All), done = list.Sum(x => x.Done), missed = list.Sum(x => x.Missed), withItems = list.Count(x => x.All > 0);
        var unitName = _unit == "year" ? "해" : _unit == "month" ? "달" : "날";
        _sum.Text = all == 0 ? "이 범위에는 일정이 없습니다." :
            $"{unitName} {list.Count}개 중 일정이 있는 {unitName} {withItems}개 · 일정 {all}개 · 끝냄 {done} · 못 끝냄 {missed} · 남음 {all - done - missed} · 완료율 {done * 100 / all}%";
        _periods.BeginUpdate(); _periods.Items.Clear();
        ListViewItem pick = null;
        foreach (var x in list)
        {
            var it = new ListViewItem(new[] { x.Label + (x.Start <= today && today < x.End ? "  ← 지금" : ""), x.All.ToString(), x.Done.ToString(), x.Missed.ToString(), x.Open.ToString(), "", x.TopKind }) { Tag = x, UseItemStyleForSubItems = false };
            var c = x.All == 0 ? Theme.Sub : Theme.Text;
            foreach (ListViewItem.ListViewSubItem si in it.SubItems) si.ForeColor = c;
            if (x.Missed > 0) it.SubItems[3].ForeColor = Theme.Bad;
            if (x.Done > 0) it.SubItems[2].ForeColor = Theme.Good;
            it.ForeColor = c;
            _periods.Items.Add(it);
            if (x.Start <= today && today < x.End) pick = it;
        }
        _periods.EndUpdate();
        pick ??= _periods.Items.Cast<ListViewItem>().LastOrDefault(i => ((PcCare.Services.PlanOffice.Period)i.Tag).All > 0) ?? _periods.Items.Cast<ListViewItem>().LastOrDefault();
        if (pick != null) { pick.Selected = true; pick.Focused = true; pick.EnsureVisible(); }
        else ShowItems();
    }

    void Drill()
    {
        if (Cur is not PcCare.Services.PlanOffice.Period x) return;
        if (_unit == "year") { _scopeYear = x.Start; _unit = "month"; Fill(); }
        else if (_unit == "month") { _scopeYear = new DateTime(x.Start.Year, 1, 1); _scopeMonth = x.Start; _unit = "day"; Fill(); }
    }

    void Up()
    {
        if (_scopeMonth != null) { _scopeMonth = null; _unit = "month"; }
        else if (_scopeYear != null) { _scopeYear = null; _unit = "year"; }
        Fill();
    }

    PcCare.Services.PlanOffice.Period Cur => _periods.SelectedItems.Count > 0 ? _periods.SelectedItems[0].Tag as PcCare.Services.PlanOffice.Period : null;

    void ShowItems()
    {
        var x = Cur;
        _items.BeginUpdate(); _items.Items.Clear();
        if (x != null)
            foreach (var i in x.Items)
            {
                var st = PcCare.Services.PlanOffice.Status(i);
                var it = new ListViewItem(new[] { $"{i.Date:yyyy-MM-dd}({"일월화수목금토"[(int)i.Date.DayOfWeek]})", i.HasTime ? i.Time : "하루 종일", i.Title, i.Kind, i.PriorityName, st, i.Note.Replace("\n", " ") })
                { Tag = i, UseItemStyleForSubItems = false };
                foreach (ListViewItem.ListViewSubItem si in it.SubItems) si.ForeColor = Theme.Text;
                it.SubItems[5].ForeColor = st == "끝냄" ? Theme.Good : st == "못 끝냄" ? Theme.Bad : Theme.Accent;
                _items.Items.Add(it);
            }
        _items.EndUpdate();
        _sel.Text = x == null ? "" : x.All == 0 ? $"{x.Label} · 일정 없음" :
            $"{x.Label} · 일정 {x.All}개 (끝냄 {x.Done} · 못 끝냄 {x.Missed} · 남음 {x.Open})" + (_unit != "day" ? " — 두 번 누르면 더 자세히" : "");
    }

    void Export(bool excel)
    {
        var x = Cur;
        var items = x?.Items ?? new();
        var name = x == null ? "일정 내역" : x.Label.Replace(" ", "_").Replace("(", "").Replace(")", "");
        if (excel) PlanOfficeExport.Xlsx(this, items, P, name, false); else PlanOfficeExport.Docx(this, items, x?.Label ?? "일정 내역");
    }
}
