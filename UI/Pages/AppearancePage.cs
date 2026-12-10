using PcCare.Core;

namespace PcCare.UI.Pages;

/// <summary>화면 꾸미기: 프로그램 테마·글자·메뉴·시계 + 위젯 구역·버튼·바로 가기·크기</summary>
public sealed class AppearancePage : Page
{
    readonly DarkList _menuList = new(("메뉴 (위에서부터 순서)", 260), ("표시", 80)) { Height = Theme.S(260), MultiSelect = false };
    static string _menuSel;   // 다시 그린 뒤에도 고른 메뉴 유지

    List<PcCare.Core.PageFeature> TopMenus() => H.Features.OrderedPages(St.MenuOrder)
        .Where(p => p.Parent == null && (p.Id != "publish" || H.IsPublisher)).ToList();

    void FillMenu()
    {
        _menuList.BeginUpdate(); _menuList.Items.Clear();
        foreach (var p in TopMenus())
        {
            bool fixedOn = p.Id is "home" or "settings" or "appearance";
            bool on = fixedOn || !St.HiddenPages.Contains(p.Id);
            var kids = H.Features.Pages.Where(x => x.Parent == p.Id).Select(x => x.Title).ToList();
            var it = new ListViewItem(new[] { p.Title + (kids.Count > 0 ? "  ▾ 묶음" : ""), fixedOn ? "항상" : on ? "✔ 보임" : "숨김" }) { Tag = p.Id };
            it.SubItems[1].ForeColor = on ? Theme.Good : Theme.Sub;
            _menuList.Items.Add(it);
            if (p.Id == _menuSel) { it.Selected = true; it.Focused = true; }
            // 묶음 안 메뉴: 하나씩 숨길 수 있음 (순서는 묶음 안에서 정해져 있음)
            foreach (var k in H.Features.Pages.Where(x => x.Parent == p.Id && (x.Id != "publish" || H.IsPublisher)).OrderBy(x => x.Order))
            {
                bool kFixed = k.Id is "appearance";
                bool kOn = kFixed || (on && !St.HiddenPages.Contains(k.Id));
                var ki = new ListViewItem(new[] { "      └ " + k.Title, kFixed ? "항상" : !on ? "(묶음 숨김)" : kOn ? "✔ 보임" : "숨김" }) { Tag = k.Id };
                ki.SubItems[1].ForeColor = kOn ? Theme.Good : Theme.Sub;
                _menuList.Items.Add(ki);
                if (k.Id == _menuSel) { ki.Selected = true; ki.Focused = true; }
            }
        }
        _menuList.EndUpdate();
        if (_menuList.SelectedItems.Count > 0) _menuList.SelectedItems[0].EnsureVisible();
    }

    void MoveMenu(int dir)
    {
        if (_menuList.SelectedItems.Count == 0) return;
        var id = (string)_menuList.SelectedItems[0].Tag;
        var order = TopMenus().Select(p => p.Id).ToList();
        int i = order.IndexOf(id);
        if (i < 0) return; // 묶음 안 메뉴는 묶음째로 옮기세요
        int n = dir == -100 ? (order[0] == "home" && id != "home" ? 1 : 0) : i + dir;
        if (i < 0 || n < 0 || n >= order.Count || n == i) return;
        order.RemoveAt(i); order.Insert(n, id);
        // 배포 메뉴처럼 안 보이는 것도 순서에서 빠지지 않게
        foreach (var p in H.Features.Pages.Where(p => p.Parent == null && !order.Contains(p.Id))) order.Add(p.Id);
        St.MenuOrder = order;
        _menuSel = id;
        ApplyNav();
    }

    void ToggleMenuItem()
    {
        if (_menuList.SelectedItems.Count == 0) return;
        var id = (string)_menuList.SelectedItems[0].Tag;
        if (id is "home" or "settings" or "appearance") return;
        if (!St.HiddenPages.Remove(id)) St.HiddenPages.Add(id);
        _menuSel = id;
        ApplyNav();
    }

    readonly DarkList _sections = new(("위젯 구역 (위에서부터 순서)", 260), ("표시", 80)) { Height = Theme.S(175) };
    readonly DarkList _actions = new(("바로 실행 버튼", 220), ("위젯", 70), ("설명", 320)) { Height = Theme.S(260) };
    readonly DarkList _links = new(("바로 가기", 200), ("종류", 80), ("위젯", 70), ("경로/주소", 300)) { Height = Theme.S(240) };
    readonly ImageList _icons = new() { ImageSize = new Size(Theme.S(18), Theme.S(18)), ColorDepth = ColorDepth.Depth32Bit };

    public AppearancePage(AppHost h) : base(h, "화면 꾸미기",
        "프로그램과 바탕화면 위젯의 모양·배치·구성을 바꿉니다. 바꾸면 바로 적용되고, 보고 있던 화면은 그대로 유지됩니다.")
    {
        BuildProgram();
        BuildWidget();
        BuildWeather();
        _links.SmallImageList = _icons;
    }

    void ApplyApp() { H.Save(); Appearance.Apply(H); }
    /// <summary>메뉴 순서·숨김만 바꿀 때: 왼쪽 메뉴만 다시 그림 (깜박임 없음)</summary>
    void ApplyNav()
    {
        H.Save();
        if (FindForm() is MainForm mf) mf.RefreshNav(); else Appearance.Apply(H);
        FillMenu();
        _syncing = true;
        foreach (var (id, tg) in _pageToggles) tg.Checked = !St.HiddenPages.Contains(id);
        _syncing = false;
    }
    bool _syncing;
    readonly List<(string id, Toggle t)> _pageToggles = new();
    void ApplyWidget() { H.Save(); WidgetForm.Rebuild(); }

    static RadioButton Radio(string text, bool on) => new()
    {
        Text = text, Checked = on, ForeColor = Theme.Text, Font = Theme.Base, AutoSize = true, BackColor = Color.Transparent,
        Margin = new Padding(0, Theme.S(4), Theme.S(20), 0)
    };

    // ======================= 프로그램 =======================
    void BuildProgram()
    {
        var c = new Card("프로그램", null);

        // 테마
        c.Add(Theme.Lbl("테마", Theme.Bold));
        var rDark = Radio("다크", St.ThemeMode == "dark");
        var rLight = Radio("라이트", St.ThemeMode == "light");
        var rSys = Radio("Windows 설정 따라가기", St.ThemeMode == "system");
        Help.Attach(rSys, "Windows 설정 > 개인 설정 > 색의 '앱 모드'를 따라갑니다.");
        void ThemeChanged(object s, EventArgs e)
        {
            if (s is RadioButton r && !r.Checked) return;
            St.ThemeMode = rDark.Checked ? "dark" : rLight.Checked ? "light" : "system";
            BeginInvoke(new Action(ApplyApp));
        }
        rDark.CheckedChanged += ThemeChanged; rLight.CheckedChanged += ThemeChanged; rSys.CheckedChanged += ThemeChanged;
        var themeRow = new FlowLayoutPanel { BackColor = Color.Transparent };
        themeRow.Controls.AddRange(new Control[] { rDark, rLight, rSys });
        c.Add(themeRow);

        // 강조색
        c.Add(Theme.Lbl("강조색", Theme.Bold));
        var colors = Theme.Row();
        foreach (var a in Theme.Accents)
        {
            var ac = a;
            var sw = new Panel
            {
                Size = new Size(Theme.S(38), Theme.S(30)), BackColor = Theme.IsDark ? a.dark : a.light, Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, Theme.S(8), Theme.S(4)), BorderStyle = St.AccentColor == a.id ? BorderStyle.Fixed3D : BorderStyle.None
            };
            Help.Attach(sw, a.name + (St.AccentColor == a.id ? " (지금 쓰는 색)" : ""));
            sw.Click += (_, _) => { St.AccentColor = ac.id; BeginInvoke(new Action(ApplyApp)); };
            colors.Controls.Add(sw);
        }
        c.Add(colors);

        // 글자 크기 / 시작 화면
        var sizes = new[] { ("small", "작게"), ("normal", "보통"), ("large", "크게"), ("xlarge", "아주 크게") };
        var size = Theme.Combo(sizes.Select(x => x.Item2), 130);
        size.SelectedIndex = Math.Max(0, Array.FindIndex(sizes, x => x.Item1 == St.FontSize));
        size.SelectedIndexChanged += (_, _) => { St.FontSize = sizes[size.SelectedIndex].Item1; BeginInvoke(new Action(ApplyApp)); };
        Help.Attach(size, "메뉴·버튼·글 전체 크기를 바꿉니다.");
        var starts = new[] { ("home", "홈"), ("last", "마지막에 보던 화면") };
        var start = Theme.Combo(starts.Select(x => x.Item2), 170);
        start.SelectedIndex = Math.Max(0, Array.FindIndex(starts, x => x.Item1 == St.StartPage));
        start.SelectedIndexChanged += (_, _) => { St.StartPage = starts[start.SelectedIndex].Item1; H.Save(); };
        Help.Attach(start, "프로그램을 열 때 처음 보여줄 화면");
        c.Add(Theme.Row(Theme.Caption("글자 크기", 90), size, Theme.Caption("   시작 화면"), start));

        // 메뉴 / 상태줄 / 시계
        Toggle T(string text, bool v, Action<bool> set, bool rebuild = true)
        {
            var t = new Toggle(text, v);
            t.CheckedChanged += (_, _) => { set(t.Checked); if (rebuild) BeginInvoke(new Action(ApplyApp)); else H.Save(); };
            c.Add(t);
            return t;
        }
        Help.Attach(T("간단 메뉴 (왼쪽 메뉴를 아이콘만 보이게)", St.CompactMenu, v => St.CompactMenu = v), "화면을 넓게 쓰고 싶을 때. 아이콘에 마우스를 올리면 이름이 뜹니다.");
        Help.Attach(T("아래 상태줄 보이기", St.ShowStatusBar, v => St.ShowStatusBar = v), "CPU·메모리·디스크와 실행 중인 기능을 보여주는 맨 아래 줄");
        Help.Attach(T("맨 위에 날짜·시간 보이기", St.ShowClock, v => St.ShowClock = v), "제목줄 가운데에 날짜와 시간을 보여줍니다.");
        Help.Attach(T("24시간제 (끄면 오전/오후)", St.Clock24h, v => St.Clock24h = v, false), "프로그램과 위젯 시계 모두에 적용됩니다.");
        Help.Attach(T("시계에 초 표시", St.ClockSeconds, v => St.ClockSeconds = v, false), "프로그램과 위젯 시계 모두에 적용됩니다.");
        var mClock = Theme.Num(9, 30, St.MainClockSize, 64);
        var mDate = Theme.Num(8, 18, St.MainDateSize, 64);
        mClock.ValueChanged += (_, _) => { St.MainClockSize = (int)mClock.Value; Appearance.ApplySoon(H); };
        mDate.ValueChanged += (_, _) => { St.MainDateSize = (int)mDate.Value; Appearance.ApplySoon(H); };
        c.Add(Theme.Row(Theme.Caption("시간 글자 크기", 110), mClock, Theme.Caption("   날짜 글자 크기"), mDate,
            Theme.Btn("기본 크기", (_, _) => { St.MainClockSize = 17; St.MainDateSize = 10; ApplyApp(); }, false, "\uE72C")));
        Help.Attach(mClock, "제목줄 시계 크기 (9~30). 시계 위에서 Ctrl+마우스 휠로도 바꿀 수 있습니다.");
        Help.Attach(mDate, "제목줄 날짜 크기 (8~18)");

        // 메인 창 모니터
        var mons = Monitors.List();
        var mMon = Theme.Combo(mons.Select(m => m.label), 300);
        mMon.SelectedIndex = Math.Max(0, mons.FindIndex(m => m.device == St.MainMonitor));
        mMon.SelectedIndexChanged += (_, _) =>
        {
            St.MainMonitor = mons[Math.Max(0, mMon.SelectedIndex)].device; H.Save();
            if (FindForm() is MainForm mf) mf.PlaceOnMonitor();
        };
        c.Add(Theme.Row(Theme.Caption("메인 창 모니터", 110), mMon, Theme.Btn("모니터 번호 확인", (_, _) => SettingsPage.IdentifyMonitors(), false, "")));

        // 메뉴 항목 숨기기
        c.Add(Theme.Lbl("왼쪽 메뉴에 보일 항목", Theme.Bold));
        c.Add(Theme.Note("잘 안 쓰는 메뉴를 숨길 수 있습니다. 홈·화면 꾸미기·설정은 항상 보입니다."));
        var pages = Theme.Row();
        foreach (var p in H.Features.Pages.Where(p => p.Id is not ("home" or "settings" or "appearance") && (p.Id != "publish" || H.IsPublisher)))
        {
            var pid = p.Id;
            var t = new Toggle(p.Title, !St.HiddenPages.Contains(pid)) { Margin = new Padding(0, 0, Theme.S(14), Theme.S(2)) };
            t.CheckedChanged += (_, _) =>
            {
                if (_syncing) return;
                if (t.Checked) St.HiddenPages.Remove(pid); else if (!St.HiddenPages.Contains(pid)) St.HiddenPages.Add(pid);
                BeginInvoke(new Action(ApplyNav));
            };
            _pageToggles.Add((pid, t));
            pages.Controls.Add(t);
        }
        c.Add(pages);

        // 메뉴 순서
        c.Add(Theme.Lbl("왼쪽 메뉴 순서", Theme.Bold));
        c.Add(Theme.Note("메뉴를 골라 '위로'·'아래로'를 누르면 바로 바뀝니다. 묶음 메뉴(인터넷 속도)는 안쪽 메뉴와 함께 움직입니다."));
        FillMenu();
        _menuList.DoubleClick += (_, _) => ToggleMenuItem();
        c.Add(_menuList);
        c.Add(Theme.Row(
            Btn("위로", "고른 메뉴를 한 칸 위로", () => MoveMenu(-1), "\uE70E"),
            Btn("아래로", "고른 메뉴를 한 칸 아래로", () => MoveMenu(1), "\uE70D"),
            Btn("맨 위로", "고른 메뉴를 맨 위로 (홈 바로 아래)", () => MoveMenu(-100), "\uE74A"),
            Btn("보이기/숨기기", "고른 메뉴를 왼쪽 메뉴에서 보이거나 숨깁니다 (더블클릭해도 됨)", ToggleMenuItem, "\uE7B3"),
            Btn("기본 순서로", "메뉴 순서를 처음대로 되돌립니다", () => { St.MenuOrder.Clear(); ApplyNav(); }, "\uE72C")));
        c.Add(Theme.Row(Theme.Btn("프로그램 화면 기본값으로", (_, _) =>
        {
            St.ThemeMode = "dark"; St.AccentColor = "blue"; St.FontSize = "normal"; St.CompactMenu = false; St.ShowStatusBar = true;
            St.ShowClock = true; St.Clock24h = true; St.ClockSeconds = true; St.HiddenPages.Clear(); St.StartPage = "home";
            St.MainClockSize = 17; St.MainDateSize = 10;
            St.MainWidth = 0; St.MainHeight = 0;
            BeginInvoke(new Action(ApplyApp));
        }, false, "")));
        Add(c);
    }

    // ======================= 위젯 =======================
    void BuildWidget()
    {
        var c = new Card("바탕화면 위젯", $"연결된 모니터 {Screen.AllScreens.Length}개. 위젯 빈 곳을 오른쪽 클릭해도 버튼·바로 가기를 넣고 뺄 수 있습니다.");
        var show = new Toggle("위젯 표시", St.ShowWidget);
        show.CheckedChanged += (_, _) => { St.ShowWidget = show.Checked; H.Save(); WidgetForm.SetVisible(show.Checked); };
        var locked = new Toggle("위치 잠금 (끌어서 옮기지 않기)", St.WidgetLocked);
        locked.CheckedChanged += (_, _) => { St.WidgetLocked = locked.Checked; ApplyWidget(); };
        c.Add(Theme.Row(show, locked));

        var modes = new[] { ("desktop", "바탕화면에 배경처럼 (다른 창 뒤)"), ("topmost", "항상 위"), ("normal", "일반 창") };
        var mode = Theme.Combo(modes.Select(m => m.Item2), 260);
        mode.SelectedIndex = Math.Max(0, Array.FindIndex(modes, m => m.Item1 == St.WidgetMode));
        mode.SelectedIndexChanged += (_, _) => { St.WidgetMode = modes[mode.SelectedIndex].Item1; ApplyWidget(); };
        var op = Theme.Num(30, 100, St.WidgetOpacity, 70);
        op.ValueChanged += (_, _) => { St.WidgetOpacity = (int)op.Value; H.Save(); WidgetForm.Instance?.ApplyOpacity(); };
        c.Add(Theme.Row(Theme.Caption("방식", 90), mode, Theme.Caption("   불투명도 %"), op));

        var mons = Monitors.List();
        var wMon = Theme.Combo(mons.Select(m => m.label), 300);
        wMon.SelectedIndex = Math.Max(0, mons.FindIndex(m => m.device == St.WidgetMonitor));
        var corners = new[] { ("top-right", "오른쪽 위"), ("top-left", "왼쪽 위"), ("bottom-right", "오른쪽 아래"), ("bottom-left", "왼쪽 아래"), ("custom", "직접 옮긴 위치") };
        var wCorner = Theme.Combo(corners.Select(x => x.Item2), 150);
        wCorner.SelectedIndex = Math.Max(0, Array.FindIndex(corners, x => x.Item1 == St.WidgetCorner));
        void Pos()
        {
            St.WidgetMonitor = mons[Math.Max(0, wMon.SelectedIndex)].device;
            St.WidgetCorner = corners[Math.Max(0, wCorner.SelectedIndex)].Item1;
            if (St.WidgetCorner != "custom") { St.WidgetX = -1; St.WidgetY = -1; }
            H.Save(); WidgetForm.Instance?.PlaceOnMonitor();
        }
        wMon.SelectedIndexChanged += (_, _) => Pos();
        wCorner.SelectedIndexChanged += (_, _) => Pos();
        c.Add(Theme.Row(Theme.Caption("모니터", 90), wMon, Theme.Caption("   위치"), wCorner));

        var width = Theme.Num(200, 1200, St.WidgetWidth, 80);
        width.Increment = 10;
        width.ValueChanged += (_, _) => { St.WidgetWidth = (int)width.Value; ApplyWidget(); };
        var cols = Theme.Num(1, 4, St.WidgetButtonCols, 60);
        cols.ValueChanged += (_, _) => { St.WidgetButtonCols = (int)cols.Value; ApplyWidget(); };
        var icon = Theme.Num(28, 72, St.WidgetIconSize, 70);
        icon.Increment = 4;
        icon.ValueChanged += (_, _) => { St.WidgetIconSize = (int)icon.Value; ApplyWidget(); };
        c.Add(Theme.Row(Theme.Caption("폭", 90), width, Theme.Caption("   버튼 열 수"), cols, Theme.Caption("   아이콘 크기"), icon));
        Help.Attach(width, "위젯 가로 크기 (200~1200). 위젯 왼쪽·오른쪽 가장자리를 마우스로 끌어도 바뀝니다.");
        var height = Theme.Num(0, 2000, St.WidgetHeight, 80);
        height.Increment = 20;
        height.ValueChanged += (_, _) => { St.WidgetHeight = height.Value is > 0 and < 120 ? 120 : (int)height.Value; ApplyWidget(); };
        var wClock = Theme.Num(12, 96, St.WidgetClockSize, 64);
        wClock.Increment = 2;
        wClock.ValueChanged += (_, _) => { St.WidgetClockSize = (int)wClock.Value; ApplyWidget(); };
        var wDate = Theme.Num(8, 36, St.WidgetDateSize, 64);
        wDate.ValueChanged += (_, _) => { St.WidgetDateSize = (int)wDate.Value; ApplyWidget(); };
        c.Add(Theme.Row(Theme.Caption("높이", 90), height, Theme.Caption("   시간 글자"), wClock, Theme.Caption("   날짜 글자"), wDate));
        Help.Attach(height, "0 = 내용에 맞춰 자동. 위젯 아래 가장자리를 끌어도 바뀝니다. 내용보다 작으면 위젯 안에서 스크롤됩니다.");
        Help.Attach(wClock, "위젯 시계 크기 (12~96). 위젯 시계 위에서 Ctrl+마우스 휠로도 바꿉니다.");
        Help.Attach(wDate, "위젯 날짜 크기 (8~36)");
        c.Add(Theme.Note("위젯 크기는 위젯 왼쪽·오른쪽·아래 가장자리를 마우스로 끌어서 바꿀 수도 있습니다. (위치 잠금을 켜면 안 바뀜)"));
        Help.Attach(cols, "바로 실행 버튼을 한 줄에 몇 개씩 놓을지 (3개 이상이면 아이콘 없이 글자만)");
        Help.Attach(icon, "바로 가기 아이콘 크기");

        // 구역
        c.Add(Theme.Lbl("구역 순서와 표시", Theme.Bold));
        c.Add(_sections);
        var mrow = Theme.Row(Theme.Caption("성능 구역에 보일 것", 150));
        foreach (var (key, name) in WidgetForm.Meters)
        {
            var k = key;
            var t = new Toggle(name + " 보이기", !St.WidgetHiddenMeters.Contains(k)) { Margin = new Padding(0, 0, Theme.S(14), Theme.S(2)) };
            t.CheckedChanged += (_, _) =>
            {
                if (t.Checked) St.WidgetHiddenMeters.Remove(k); else if (!St.WidgetHiddenMeters.Contains(k)) St.WidgetHiddenMeters.Add(k);
                ApplyWidget();
            };
            Help.Attach(t, $"위젯에 '{name}'({PerfMetrics.All.First(x => x.Key == k).Desc})을(를) 보이거나 숨깁니다. 위젯 오른쪽 클릭 메뉴에서도 됩니다. 홈 화면 '성능 한눈에'에서도 볼 수 있습니다.");
            mrow.Controls.Add(t);
        }
        c.Add(mrow);
        c.Add(Theme.Row(
            Btn("위로", "선택한 구역을 위로", () => MoveSection(-1), ""),
            Btn("아래로", "선택한 구역을 아래로", () => MoveSection(1), ""),
            Btn("보이기/숨기기", "선택한 구역을 위젯에서 보이거나 숨깁니다", ToggleSection, "")));

        // 버튼
        c.Add(Theme.Lbl("바로 실행 버튼", Theme.Bold));
        c.Add(Theme.Note("✔ 표시된 버튼이 위젯에 보입니다. 추가 기능(플러그인) 버튼도 여기 나옵니다."));
        c.Add(_actions);
        _actions.DoubleClick += (_, _) => ToggleAction();
        c.Add(Theme.Row(
            Btn("넣기/빼기", "선택한 버튼을 위젯에 넣거나 뺍니다 (더블클릭해도 됨)", ToggleAction, ""),
            Btn("위로", "위젯에서 앞쪽으로", () => MoveAction(-1), ""),
            Btn("아래로", "위젯에서 뒤쪽으로", () => MoveAction(1), "")));

        // 바로 가기
        c.Add(Theme.Lbl("바로 가기 (프로그램·게임·폴더·웹사이트)", Theme.Bold));
        c.Add(_links);
        _links.DoubleClick += (_, _) => ToggleLink();
        var addRow = Theme.Row();
        foreach (var (kind, name) in LaunchHelper.Kinds)
        {
            var k = kind;
            addRow.Controls.Add(Btn(name + " 추가", $"{name}을(를) 골라서 위젯에 넣습니다", () => { LaunchHelper.Prompt(Owner, H, k); Load(); }, ""));
        }
        foreach (Control ctl in addRow.Controls) ctl.Margin = new Padding(0, 0, Theme.S(8), Theme.S(8));
        c.Add(addRow);
        c.Add(Theme.Row(
            Btn("위젯에 넣기/빼기", "선택한 바로 가기를 위젯에 보이거나 숨깁니다 (더블클릭해도 됨)", ToggleLink, ""),
            Btn("수정", "이름·경로·옵션 고치기", EditLink, ""),
            Btn("위로", "위젯에서 앞쪽으로", () => MoveLink(-1), ""),
            Btn("아래로", "위젯에서 뒤쪽으로", () => MoveLink(1), ""),
            Btn("목록에서 삭제", "바로 가기를 완전히 지웁니다 (실제 프로그램은 그대로)", DeleteLink, "")));
        c.Add(Theme.Row(Theme.Btn("위젯 기본값으로", (_, _) =>
        {
            St.WidgetWidth = 300; St.WidgetButtonCols = 2; St.WidgetIconSize = 40; St.WidgetOpacity = 94; St.WidgetMode = "desktop";
            St.WidgetHeight = 0; St.WidgetClockSize = 32; St.WidgetDateSize = 12;
            St.WidgetSections = new() { "clock", "weather", "plan", "meters", "status", "actions", "launchers" }; St.WidgetHiddenSections = new() { "plan" }; St.WidgetHiddenMeters = PerfMetrics.Extra.ToList();
            St.WidgetCorner = "top-right"; St.WidgetX = St.WidgetY = -1; St.WidgetLocked = false;
            ApplyWidget(); H.Navigate("appearance");
        }, false, "")));
        Add(c);
    }

    // ======================= 날씨 =======================
    Label _wxStatus;
    void BuildWeather()
    {
        var c = new Card("날씨 (네이버 날씨)", "원할 때만 켭니다. 내 위치를 쓰려면 먼저 허용 여부를 묻고, 허용하지 않으면 지역을 직접 고르면 됩니다.");
        var on = new Toggle("날씨 보이기", St.WeatherEnabled);
        var main = new Toggle("메인 창 제목줄에도 보이기", St.WeatherOnMain);
        _wxStatus = Theme.Lbl("", Theme.Small, Theme.Sub);
        void Status()
        {
            var w = H.Weather.Now;
            _wxStatus.Text = !St.WeatherEnabled ? "꺼져 있습니다."
                : $"지역: {St.WeatherRegionName} ({(St.WeatherMode == "gps" ? "내 위치" : "직접 고른 지역")})" +
                  (w != null ? $"\n지금: {w.Short} · 체감 {w.Feels:0.#}° · 습도 {w.Humid:0}%" + (w.Min != null ? $" · 최저 {w.Min:0}° / 최고 {w.Max:0}°" : "") : "") +
                  $"\n{H.Weather.Status}";
            Relayout();
        }
        on.CheckedChanged += (_, _) => BeginInvoke(new Action(() =>
        {
            if (on.Checked)
            {
                if (!WeatherSetup.Begin(Owner, H)) on.Checked = false;
            }
            else { St.WeatherEnabled = false; H.Save(); H.Weather.Stop(); }
            WidgetForm.Rebuild(); Appearance.Apply(H);
        }));
        main.CheckedChanged += (_, _) => { St.WeatherOnMain = main.Checked; ApplyApp(); };
        c.Add(Theme.Row(on, main));
        var every = Theme.Num(10, 180, St.WeatherIntervalMin, 70);
        every.Increment = 10;
        every.ValueChanged += (_, _) => { St.WeatherIntervalMin = (int)every.Value; H.Save(); if (St.WeatherEnabled) H.Weather.Start(); };
        c.Add(Theme.Row(Theme.Caption("새로 고침 (분)", 110), every,
            Btn("지역 바꾸기", "내 위치로 다시 찾거나 다른 지역을 고릅니다", () => { if (WeatherSetup.Begin(Owner, H, change: true)) { WidgetForm.Rebuild(); Appearance.Apply(H); } }, "\uE707"),
            Btn("지금 새로 고침", "네이버 날씨에서 다시 가져옵니다", async () => { await H.Weather.RefreshAsync(); Status(); }, "\uE72C"),
            Btn("네이버 날씨 열기", "브라우저에서 이 지역 네이버 날씨를 엽니다", () => Shell.Open(H.Weather.PageUrl), "\uE774")));
        c.Add(_wxStatus);
        c.Add(Theme.Note("날씨는 위젯의 '날씨' 구역과 메인 창 위쪽(시계 왼쪽)에 나옵니다. 게임 중에는 새로 고침을 쉽니다. 위치를 허용하면 좌표는 이 PC 에만 저장됩니다."));
        H.Weather.Changed += WxChanged;
        Disposed += (_, _) => H.Weather.Changed -= WxChanged;
        void WxChanged() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Status)); }
        Status();
        Add(c);
    }

    static FlatBtn Btn(string text, string tip, Action a, string glyph)
    {
        var b = Theme.Btn(text, (_, _) => a(), false, glyph);
        b.Tip = tip;
        return b;
    }

    // ---- 구역 ----
    void MoveSection(int dir)
    {
        if (_sections.SelectedItems.Count == 0) return;
        var id = (string)_sections.SelectedItems[0].Tag;
        var list = St.WidgetSections;
        int i = list.IndexOf(id), n = i + dir;
        if (n < 0 || n >= list.Count) return;
        list.RemoveAt(i); list.Insert(n, id);
        ApplyWidget(); Load(); Select(_sections, n);
    }

    void ToggleSection()
    {
        if (_sections.SelectedItems.Count == 0) return;
        int idx = _sections.SelectedIndices[0];
        var id = (string)_sections.SelectedItems[0].Tag;
        if (!St.WidgetHiddenSections.Remove(id)) St.WidgetHiddenSections.Add(id);
        ApplyWidget(); Load(); Select(_sections, idx);
    }

    // ---- 버튼 ----
    void ToggleAction()
    {
        if (_actions.SelectedItems.Count == 0) return;
        int idx = _actions.SelectedIndices[0];
        foreach (ListViewItem it in _actions.SelectedItems)
        {
            var id = (string)it.Tag;
            if (St.WidgetActions.Remove(id)) { if (!St.UserRemovedActions.Contains(id)) St.UserRemovedActions.Add(id); }
            else { St.WidgetActions.Add(id); St.UserRemovedActions.Remove(id); }
        }
        ApplyWidget(); Load(); Select(_actions, idx);
    }

    void MoveAction(int dir)
    {
        if (_actions.SelectedItems.Count == 0) return;
        var id = (string)_actions.SelectedItems[0].Tag;
        var list = St.WidgetActions;
        int i = list.IndexOf(id);
        if (i < 0) return; // 위젯에 없는 버튼은 순서 없음
        int n = i + dir;
        if (n < 0 || n >= list.Count) return;
        list.RemoveAt(i); list.Insert(n, id);
        ApplyWidget(); Load(); Select(_actions, _actions.Items.Cast<ListViewItem>().ToList().FindIndex(x => (string)x.Tag == id));
    }

    // ---- 바로 가기 ----
    LaunchItem SelLink => _links.SelectedItems.Count > 0 ? (LaunchItem)_links.SelectedItems[0].Tag : null;

    void ToggleLink()
    {
        if (_links.SelectedItems.Count == 0) return;
        int idx = _links.SelectedIndices[0];
        foreach (ListViewItem it in _links.SelectedItems) ((LaunchItem)it.Tag).OnWidget = !((LaunchItem)it.Tag).OnWidget;
        H.LaunchersUpdated(); Load(); Select(_links, idx);
    }

    void EditLink()
    {
        if (SelLink == null) return;
        using var d = new LaunchEditDialog(SelLink, false);
        if (d.ShowDialog(Owner) == DialogResult.OK) { H.LaunchersUpdated(); Load(); }
    }

    void MoveLink(int dir)
    {
        var item = SelLink; if (item == null) return;
        var list = St.Launchers;
        int i = list.IndexOf(item), n = i + dir;
        if (n < 0 || n >= list.Count) return;
        list.RemoveAt(i); list.Insert(n, item);
        H.LaunchersUpdated(); Load(); Select(_links, n);
    }

    void DeleteLink()
    {
        var sel = _links.SelectedItems.Cast<ListViewItem>().Select(i => (LaunchItem)i.Tag).ToList();
        if (sel.Count == 0 || !DarkDialog.Confirm(Owner, "삭제", $"{sel.Count}개 바로 가기를 지울까요? (실제 프로그램·폴더는 그대로)")) return;
        foreach (var i in sel) St.Launchers.Remove(i);
        H.LaunchersUpdated(); Load();
    }

    static void Select(ListView lv, int idx)
    {
        if (idx < 0 || idx >= lv.Items.Count) return;
        lv.SelectedItems.Clear();
        lv.Items[idx].Selected = true;
        lv.Items[idx].EnsureVisible();
        lv.Focus();
    }

    void Load()
    {
        _sections.BeginUpdate(); _sections.Items.Clear();
        foreach (var id in St.WidgetSections)
        {
            var name = WidgetForm.Sections.FirstOrDefault(x => x.id == id).name ?? id;
            bool on = !St.WidgetHiddenSections.Contains(id);
            var it = new ListViewItem(new[] { name, on ? "✔ 보임" : "숨김" }) { Tag = id };
            it.SubItems[1].ForeColor = on ? Theme.Good : Theme.Sub;
            _sections.Items.Add(it);
        }
        _sections.EndUpdate();

        _actions.BeginUpdate(); _actions.Items.Clear();
        var ordered = St.WidgetActions.Select(H.Features.Action).Where(a => a != null)
            .Concat(H.Features.Actions.Values.Where(a => !St.WidgetActions.Contains(a.Id)));
        foreach (var a in ordered)
        {
            bool on = St.WidgetActions.Contains(a.Id);
            var it = new ListViewItem(new[] { a.Title, on ? "✔" : "", a.TipOf() }) { Tag = a.Id, ToolTipText = a.TipOf() };
            it.SubItems[1].ForeColor = Theme.Good;
            _actions.Items.Add(it);
        }
        _actions.EndUpdate();

        _links.BeginUpdate(); _links.Items.Clear();
        foreach (Image img in _icons.Images) img.Dispose();
        _icons.Images.Clear();
        foreach (var l in St.Launchers)
        {
            _icons.Images.Add(Theme.IconFor(l, Theme.S(18)));
            var kind = LaunchHelper.Kinds.FirstOrDefault(k => k.kind == l.Kind).name ?? "프로그램";
            var it = new ListViewItem(new[] { l.Name, kind, l.OnWidget ? "✔" : "", l.Target }) { Tag = l, ImageIndex = _icons.Images.Count - 1, ToolTipText = l.Target };
            it.SubItems[2].ForeColor = Theme.Good;
            _links.Items.Add(it);
        }
        _links.EndUpdate();
        _links.Height = Theme.S(Math.Clamp(34 + St.Launchers.Count * 24, 120, 340));
    }

    public override void OnShow() { Load(); Relayout(); }
}
