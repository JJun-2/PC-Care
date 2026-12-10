using PcCare.Core;
using PcCare.UI.Pages;

namespace PcCare.UI;

/// <summary>다크/라이트, 강조색, 글자 크기 바꾸기 → 열린 창을 다시 그림 (보던 화면 유지)</summary>
public static class Appearance
{
    public static event Action Changed;

    public static void Apply(AppHost h)
    {
        Theme.Init(h.S.ThemeMode, h.S.AccentColor, h.S.FontSize);
        Changed?.Invoke();
    }

    static System.Windows.Forms.Timer _soon;
    /// <summary>휠을 여러 번 굴릴 때 매번 다시 그리지 않고, 멈춘 뒤 한 번만 적용</summary>
    public static void ApplySoon(AppHost h)
    {
        if (_soon == null)
        {
            _soon = new System.Windows.Forms.Timer { Interval = 350 };
            _soon.Tick += (_, _) => { _soon.Stop(); h.Save(); Apply(h); };
        }
        _soon.Stop(); _soon.Start();
    }

    static readonly string[] Days = { "일", "월", "화", "수", "목", "금", "토" };

    /// <summary>2026년 11월 18일 (수)  오후 10:26:18</summary>
    public static string DateText(DateTime t) => $"{t:yyyy년 M월 d일} ({Days[(int)t.DayOfWeek]})";

    public static string TimeText(DateTime t, AppSettings s)
    {
        string fmt = s.Clock24h ? (s.ClockSeconds ? "HH:mm:ss" : "HH:mm") : (s.ClockSeconds ? "h:mm:ss" : "h:mm");
        string ampm = s.Clock24h ? "" : (t.Hour < 12 ? "오전 " : "오후 ");
        return ampm + t.ToString(fmt);
    }
}

/// <summary>메인 창: 위쪽 제목줄(날짜·시간, 버전, Made By J) + 왼쪽 메뉴 + 오른쪽 화면 + 아래 상태줄</summary>
public sealed class MainForm : Form
{
    readonly AppHost H;
    Panel _content;
    Stack _nav;
    Label _statusBar, _date, _time, _weather;
    Action _layoutTop;
    Panel _statusPanel;
    BatteryGauge _battery;
    readonly Dictionary<string, Control> _pages = new();
    readonly List<NavButton> _navButtons = new();
    /// <summary>펼친 묶음 메뉴 (처음에는 모두 접힘)</summary>
    readonly HashSet<string> _expanded = new();

    /// <summary>묶음 메뉴(예: 인터넷 속도)를 누르면 펼치고 그 화면으로. 이미 펼쳐져 있고 그 화면이면 접기</summary>
    void NavClick(NavButton nb)
    {
        if (nb.IsGroup)
        {
            if (_expanded.Contains(nb.PageId) && CurrentPageId == nb.PageId) _expanded.Remove(nb.PageId);
            else _expanded.Add(nb.PageId);
            ApplyGroups();
        }
        Navigate(nb.PageId);
    }

    /// <summary>왼쪽 메뉴 버튼만 다시 만들기 (화면 전체를 다시 그리지 않아서 깜박이지 않음)</summary>
    void BuildNav()
    {
        bool compact = H.S.CompactMenu;
        _nav.SuspendLayout();
        foreach (var old in _navButtons) { _nav.Children.Remove(old); old.Dispose(); }
        _navButtons.Clear();
        foreach (var p in H.Features.OrderedPages(H.S.MenuOrder))
        {
            if (H.S.HiddenPages.Contains(p.Id) && p.Id is not ("home" or "settings" or "appearance")) continue;
            if (p.Parent != null && H.S.HiddenPages.Contains(p.Parent)) continue; // 묶음을 숨기면 안쪽 메뉴도
            if (p.Id == "publish" && !H.IsPublisher) continue; // 만든 사람 PC 에만 보임 (배포 받은 PC 에는 없음)
            var nb = new NavButton(p.Id, p.Title, p.Glyph) { Compact = compact, Child = p.Parent != null, ParentId = p.Parent };
            nb.IsGroup = H.Features.Pages.Any(c => c.Parent == p.Id);
            if (nb.Child && !compact) nb.Height = Theme.S(34);
            nb.Click += (_, _) => NavClick(nb);
            var tip = Help.PageTips.TryGetValue(p.Id, out var pt) ? pt : p.Title;
            Help.Attach(nb, compact ? $"{p.Title}: {tip}" : tip);
            nb.Selected = nb.PageId == CurrentPageId;
            _nav.Add(nb);
            _navButtons.Add(nb);
        }
        ApplyGroups();
        _nav.ResumeLayout(true);
    }

    /// <summary>메뉴 순서·숨김을 바꿨을 때 (화면 꾸미기)</summary>
    public void RefreshNav() { if (!IsDisposed) BuildNav(); }

    void ApplyGroups()
    {
        foreach (var b in _navButtons)
        {
            if (b.IsGroup) b.Expanded = _expanded.Contains(b.PageId);
            if (b.ParentId != null) b.Visible = _expanded.Contains(b.ParentId);
        }
        _nav?.Relayout();
    }
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };
    Control _current;
    public bool AllowClose { get; set; }
    public string CurrentPageId { get; private set; }
    public static MainForm Instance { get; private set; }

    public MainForm(AppHost h)
    {
        H = h;
        Instance = this;
        Text = $"{AppInfo.Name} {AppInfo.VersionLabel} - {AppInfo.Author}";
        Icon = AppInfo.AppIcon;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        int w = h.S.MainWidth > 0 ? h.S.MainWidth : Theme.S(1200), hh = h.S.MainHeight > 0 ? h.S.MainHeight : Theme.S(780);
        Size = new Size(w, hh);
        MinimumSize = new Size(Theme.S(760), Theme.S(520));
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F1) { e.Handled = true; Navigate("manual"); }
            // 만든 사람용 숨은 단축키: 열쇠가 아직 없는 새 PC 에서 배포 메뉴 열기/닫기
            if (e.KeyCode == Keys.F12 && e.Control && e.Shift)
            {
                e.Handled = true;
                H.S.PublisherUnlocked = !H.S.PublisherUnlocked || UpdateSign.HasPrivateKey;
                H.Save();
                Appearance.Apply(H);
                if (H.IsPublisher) Navigate("publish");
            }
        };

        BuildChrome();

        H.StatusChanged += OnStatus;
        Appearance.Changed += Rebuild;
        H.Weather.Changed += OnWeatherChanged;
        _clock.Tick += (_, _) => { UpdateClock(); if (H.RunningWork.Count > 0 || H.LastDone.until > DateTime.Now.AddSeconds(-1)) UpdateStatusText(); };
        _clock.Start();
        ResizeEnd += (_, _) => { if (WindowState == FormWindowState.Normal) { H.S.MainWidth = Width; H.S.MainHeight = Height; H.Save(); } };
        PlaceOnMonitor();
        Navigate(H.S.StartPage == "last" ? H.S.LastPage : "home");
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.ApplyTitleBar(this); }

    /// <summary>제목줄, 메뉴, 상태줄, 내용 영역 만들기</summary>
    void BuildChrome()
    {
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.Base;
        _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        // 왼쪽 메뉴도 테마 스크롤바를 쓰는 Stack (Windows 기본 흰 스크롤바 안 씀)
        _nav = new Stack(true) { Dock = DockStyle.Left, BackColor = Theme.Panel };
        _nav.Padding = new Padding(Theme.S(8), Theme.S(10), Theme.S(4), Theme.S(10));
        _nav.Gap = Theme.S(2);

        // ---- 위쪽 제목줄 ----
        var timeFont = Theme.F(H.S.MainClockSize, FontStyle.Bold);
        var dateFont = Theme.F(H.S.MainDateSize);
        int clockH = TextRenderer.MeasureText("0", timeFont).Height + TextRenderer.MeasureText("0", dateFont).Height;
        var top = new Panel { Dock = DockStyle.Top, Height = Math.Max(Theme.S(56), H.S.ShowClock ? clockH + Theme.S(8) : 0), BackColor = Theme.Panel };
        int dy = (top.Height - Theme.S(56)) / 2; // 시계를 키워 제목줄이 높아지면 나머지는 세로 가운데로
        var logo = new PictureBox { Image = AppInfo.AppIcon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(Theme.S(30), Theme.S(30)), Location = new Point(Theme.S(16), Theme.S(13) + dy) };
        var title = new Label { Text = AppInfo.Name, Font = Theme.Title, ForeColor = Theme.Text, AutoSize = true, Location = new Point(Theme.S(54), Theme.S(12) + dy) };
        var ver = new Label { Text = AppInfo.VersionLabel + (H.SafeMode ? "  · 안전 모드" : "") + (SysInfo.IsAdmin ? "  · 관리자" : ""), Font = Theme.Small, ForeColor = H.SafeMode ? Theme.Warn : Theme.Sub, AutoSize = true };
        title.SizeChanged += (_, _) => ver.Location = new Point(title.Right + Theme.S(6), Theme.S(22) + dy);
        Help.Attach(ver, "지금 쓰고 있는 버전입니다. 바뀐 내용은 설정 > 버전 정보에서 봅니다.");

        // 날짜·시간 (가운데)
        _date = new Label { Font = dateFont, ForeColor = Theme.Sub, AutoSize = true, BackColor = Color.Transparent };
        _time = new Label { Font = timeFont, ForeColor = Theme.Text, AutoSize = true, BackColor = Color.Transparent };
        _date.Visible = _time.Visible = H.S.ShowClock;
        Help.Attach(_time, "시계 크기와 표시 방식은 '화면 꾸미기'에서 바꿉니다. (Ctrl+마우스 휠로도 크기 조절)");
        WheelRouter.OnCtrlWheel(_time, ClockWheel);
        WheelRouter.OnCtrlWheel(_date, ClockWheel);

        // 날씨 (시계 왼쪽)
        _weather = new Label
        {
            Font = Theme.F(Math.Max(9, H.S.MainDateSize + 1)), ForeColor = Theme.Text, AutoSize = true,
            BackColor = Color.Transparent, Cursor = Cursors.Hand, Visible = false, UseMnemonic = false
        };
        _weather.Click += (_, _) => Shell.Open(H.Weather.PageUrl);
        UpdateWeather();

        var madeBy = new Label
        {
            Text = AppInfo.Author, Font = Theme.F(10.5f, FontStyle.Bold | FontStyle.Italic), ForeColor = Theme.Accent,
            AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        var helpBtn = Theme.Btn("?", (_, _) => Navigate("manual"));
        helpBtn.Width = Theme.S(38);
        helpBtn.Tip = "사용 설명서 (F1)";
        var themeBtn = Theme.Btn("", (_, _) => ToggleTheme(), false, Theme.IsDark ? "\uE706" : "\uE708");
        themeBtn.Width = Theme.S(44);
        themeBtn.Tip = Theme.IsDark ? "라이트 모드로 바꾸기 (보던 화면은 그대로)" : "다크 모드로 바꾸기 (보던 화면은 그대로)";
        var editBtn = Theme.Btn("", (_, _) => Navigate("appearance"), false, "\uE771");
        editBtn.Width = Theme.S(44);
        editBtn.Tip = "화면 꾸미기: 테마, 글자 크기, 메뉴, 시계, 위젯 구성";
        top.Controls.AddRange(new Control[] { logo, title, ver, _weather, _date, _time, madeBy, helpBtn, themeBtn, editBtn });
        FlatBtn adminBtn = null;
        if (!SysInfo.IsAdmin)
        {
            adminBtn = Theme.Btn("관리자 모드", (_, _) => H.RestartAsAdmin(), false, "\uE7EF");
            top.Controls.Add(adminBtn);
        }
        void LayoutTop()
        {
            int y = (top.Height - helpBtn.Height) / 2;
            madeBy.Location = new Point(top.Width - madeBy.Width - Theme.S(20), (top.Height - madeBy.Height) / 2);
            helpBtn.Location = new Point(madeBy.Left - helpBtn.Width - Theme.S(14), y);
            themeBtn.Location = new Point(helpBtn.Left - themeBtn.Width - Theme.S(6), y);
            editBtn.Location = new Point(themeBtn.Left - editBtn.Width - Theme.S(6), y);
            int right = editBtn.Left;
            if (adminBtn != null) { adminBtn.Location = new Point(editBtn.Left - adminBtn.Width - Theme.S(6), y); right = adminBtn.Left; }
            // 시계는 가운데, 공간이 모자라면 오른쪽 버튼들 왼쪽에 붙임
            int cw = H.S.ShowClock ? Math.Max(_date.Width, _time.Width) : 0;
            int cx = Math.Max(ver.Right + Theme.S(24), Math.Min(top.Width / 2 - cw / 2, right - cw - Theme.S(20)));
            int blockH = _time.Height + _date.Height - Theme.S(2);
            _time.Location = new Point(cx + (cw - _time.Width) / 2, Math.Max(0, (top.Height - blockH) / 2));
            _date.Location = new Point(cx + (cw - _date.Width) / 2, _time.Bottom - Theme.S(2));
            bool fits = cx + cw < right - Theme.S(8);
            _date.Visible = _time.Visible = H.S.ShowClock && fits;
            bool wOn = H.S.WeatherEnabled && H.S.WeatherOnMain && !string.IsNullOrEmpty(_weather.Text);
            int wx = (H.S.ShowClock && fits ? cx : right) - _weather.Width - Theme.S(22);
            _weather.Location = new Point(wx, (top.Height - _weather.Height) / 2);
            _weather.Visible = wOn && wx > ver.Right + Theme.S(16);
        }
        top.Resize += (_, _) => LayoutTop();
        _time.SizeChanged += (_, _) => LayoutTop();
        _weather.SizeChanged += (_, _) => LayoutTop();
        _layoutTop = LayoutTop;
        UpdateClock();

        // ---- 왼쪽 메뉴 ----
        bool compact = H.S.CompactMenu;
        _nav.Width = Theme.S(compact ? 62 : 210);
        BuildNav();

        // ---- 아래 상태줄 ----
        _statusPanel = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(30), BackColor = Theme.Panel, Visible = H.S.ShowStatusBar, Padding = new Padding(Theme.S(10), 0, 0, 0) };
        _battery = new BatteryGauge { Dock = DockStyle.Left, Width = Theme.S(78), Visible = false };
        Help.Attach(_battery, "진행 중인 작업의 진행률");
        _statusBar = new Label
        {
            Dock = DockStyle.Fill, BackColor = Theme.Panel, ForeColor = Theme.Sub, Font = Theme.Small,
            TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Theme.S(8), 0, 0, 0), UseMnemonic = false
        };
        _statusPanel.Controls.Add(_statusBar);
        _statusPanel.Controls.Add(_battery);

        Controls.Add(_content);
        Controls.Add(_nav);
        Controls.Add(top);
        Controls.Add(_statusPanel);
    }

    void ClockWheel(int dir)
    {
        H.S.MainClockSize = Math.Clamp(H.S.MainClockSize + dir, 9, 30);
        H.S.MainDateSize = Math.Clamp((int)Math.Round(H.S.MainClockSize * 0.6), 8, 18);
        Appearance.ApplySoon(H);
    }

    void OnWeatherChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(new Action(() => { UpdateWeather(); _layoutTop?.Invoke(); }));
    }

    void UpdateWeather()
    {
        if (_weather == null || _weather.IsDisposed) return;
        var w = H.Weather.Now;
        _weather.Text = w == null || !H.S.WeatherEnabled ? "" : $"{w.Short}  ·  {w.Region}";
        Help.Attach(_weather, w == null ? "" :
            $"{w.Area} {w.Region}\n{w.Text} {w.Temp:0.#}° (체감 {w.Feels:0.#}°)" +
            (w.Min != null ? $"\n최저 {w.Min:0}° / 최고 {w.Max:0}°" : "") +
            (w.RainProb != null ? $" · 강수확률 {w.RainProb}%" : "") +
            $"\n습도 {w.Humid:0}% · 바람 {w.Wind:0.#}m/s" +
            (w.Pm10.Length > 0 ? $"\n미세먼지 {w.Pm10} · 초미세먼지 {w.Pm25}" : "") +
            $"\n{H.Weather.Status}\n(누르면 네이버 날씨 열기)");
    }

    void UpdateClock()
    {
        if (_time == null || _time.IsDisposed) return;
        var now = DateTime.Now;
        var t = Appearance.TimeText(now, H.S);
        if (_time.Text != t) _time.Text = t;
        var d = Appearance.DateText(now);
        if (_date.Text != d) _date.Text = d;
    }

    void ToggleTheme()
    {
        H.S.ThemeMode = Theme.IsDark ? "light" : "dark";
        H.Save();
        Appearance.Apply(H);
    }

    /// <summary>테마·레이아웃이 바뀌면 다시 그림. 보고 있던 화면과 스크롤 위치는 그대로</summary>
    public void Rebuild()
    {
        if (IsDisposed) return;
        string id = CurrentPageId ?? "home";
        int scroll = _current is Stack st ? st.ScrollOffset : 0;
        if (_current is Page old) { try { old.OnHide(); } catch { } }
        SuspendLayout();
        var oldControls = Controls.Cast<Control>().ToList();
        Controls.Clear();
        foreach (var c in oldControls) c.Dispose();
        _pages.Clear(); _navButtons.Clear(); _current = null;
        BuildChrome();
        ResumeLayout(true);
        Navigate(id);
        Theme.ApplyTitleBar(this);
        if (scroll > 0 && _current is Stack ns)
            BeginInvoke(new Action(() => { ns.PerformLayout(); ns.ScrollTo(scroll); }));
        Invalidate(true);
    }

    public void PlaceOnMonitor()
    {
        var s = Monitors.Find(H.S.MainMonitor);
        var wa = s.WorkingArea;
        Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        Location = Monitors.Center(s, Size);
    }

    System.Windows.Forms.Timer _slim;

    /// <summary>창을 숨긴 뒤 1분이 지나고 진행 중인 작업이 없으면, 보고 있지 않은 화면을 정리하고 메모리를 Windows 에 돌려줌</summary>
    void StartSlimTimer()
    {
        _slim ??= new System.Windows.Forms.Timer { Interval = 60000 };
        _slim.Tick -= SlimTick;
        _slim.Tick += SlimTick;
        _slim.Stop(); _slim.Start();
    }

    void SlimTick(object s, EventArgs e)
    {
        if (Visible) { _slim.Stop(); return; }
        if (H.RunningWork.Count > 0) return; // 작업이 끝날 때까지 기다림
        _slim.Stop();
        foreach (var (id, page) in _pages.ToList())
        {
            if (page == _current) continue;
            _content.Controls.Remove(page);
            _pages.Remove(id);
            try { page.Dispose(); } catch { }
        }
        H.TrimMemory();
    }

    public void ShowMain()
    {
        _slim?.Stop();
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (Monitors.OffScreen(Bounds)) PlaceOnMonitor();
        Activate();
        BringToFront();
    }

    public void Navigate(string id)
    {
        if (id == "publish" && !H.IsPublisher) id = "home";
        var feat = H.Features.Pages.FirstOrDefault(p => p.Id == id) ?? H.Features.Pages.First();
        if (!_pages.TryGetValue(feat.Id, out var page))
        {
            try { page = feat.Create(); }
            catch (Exception ex)
            {
                Log.Error("화면 만들기 " + feat.Id, ex);
                page = new Label { Text = "이 화면을 여는 중 오류가 났습니다: " + ex.Message, ForeColor = Theme.Bad, Dock = DockStyle.Fill };
            }
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _content.Controls.Add(page);
            _pages[feat.Id] = page;
        }
        if (_current is Page old && _current != page) old.OnHide();
        if (_current != null && _current != page) _current.Visible = false;
        page.Visible = true;
        _current = page;
        CurrentPageId = feat.Id;
        if (H.S.LastPage != feat.Id) { H.S.LastPage = feat.Id; }
        // 안쪽 메뉴로 가면(다른 화면의 버튼으로 와도) 그 묶음을 펼침
        if (feat.Parent != null && _expanded.Add(feat.Parent)) ApplyGroups();
        foreach (var nb in _navButtons) nb.Selected = nb.PageId == feat.Id;
        if (page is Page pg)
        {
            try { pg.OnShow(); } catch (Exception ex) { Log.Error("화면 표시 " + feat.Id, ex); }
            pg.Relayout();
        }
    }


    void OnStatus()
    {
        if (!Visible || _statusBar == null || _statusBar.IsDisposed) return;
        if (ActiveForm != this && H.Game.ShouldPause(this)) return; // 게임과 같은 모니터 뒤에 깔린 창은 다시 그리지 않음 (다른 모니터는 계속)
        UpdateStatusText();
        if (_current is Page p) { try { p.OnTick(); } catch { } }
    }

    /// <summary>아래 상태줄: 진행 중인 작업이 있으면 그걸 먼저, 끝나면 결과를 잠깐, 평소엔 PC 상태</summary>
    void UpdateStatusText()
    {
        if (_statusBar == null || _statusBar.IsDisposed) return;
        var work = H.RunningWork;
        if (work.Count > 0)
        {
            var w = work[0];
            var el = DateTime.Now - w.Start;
            string more = work.Count > 1 ? $"   (그 밖에 {work.Count - 1}개: {string.Join(", ", work.Skip(1).Select(x => x.Name))})" : "";
            _statusPanel.Visible = true;
            _battery.Visible = true;
            _battery.Set(w.Percent);
            _statusBar.ForeColor = Theme.Accent;
            _statusBar.Font = Theme.Bold;
            string pct = w.Percent >= 0 ? $"{w.Percent}%" : "진행 중";
            string prog = string.IsNullOrEmpty(w.Progress) || w.Progress.Trim() == $"{w.Percent}%" ? "" : "  · " + w.Progress;
            _statusBar.Text = $"{w.Name}  {pct}  ·  {(int)el.TotalMinutes}:{el.Seconds:00} 지남{prog}   잠시 기다려 주세요{more}";
            return;
        }
        var done = H.LastDone;
        if (done.text != null && DateTime.Now < done.until)
        {
            _statusPanel.Visible = true;
            _battery.Visible = true;
            _battery.Set(100, done: !done.text.Contains("실패") && !done.text.Contains("오류"));
            _statusBar.ForeColor = Theme.Good;
            _statusBar.Font = Theme.Bold;
            _statusBar.Text = done.text;
            return;
        }
        _statusPanel.Visible = H.S.ShowStatusBar;
        _battery.Visible = false;
        _statusBar.ForeColor = Theme.Sub;
        _statusBar.Font = Theme.Small;
        var feats = H.RunningFeatures().Where(f => f.on).Select(f => f.name);
        var m = H.Monitor;
        _statusBar.Text = $"CPU {m.Cpu:0}%{(H.Watch.CpuTemp is int ct && H.S.WatchTemp ? $" {ct}°C" : "")}   메모리 {m.MemLoad}%{(H.Watch.GpuTemp is int gt && H.S.WatchTemp ? $"   그래픽 {gt}°C" : "")}   {SysInfo.SystemDrive} 여유 {SysInfo.Gb(m.DiskFree)}     |     실행 중: {string.Join(" · ", feats)}";
    }

    /// <summary>X 를 누르면 트레이로 (설정에서 바꿀 수 있음). 최소화는 보통 프로그램처럼 작업 표시줄로</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && H.S.CloseToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (_current is Page p) p.OnHide();
            H.Save();
            StartSlimTimer();
            return;
        }
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
        {
            // 트레이로 보내지 않는 설정이면 프로그램 종료
            e.Cancel = true;
            H.Exit();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _clock.Dispose(); _slim?.Dispose(); Appearance.Changed -= Rebuild; H.Weather.Changed -= OnWeatherChanged; }
        base.Dispose(disposing);
    }
}

/// <summary>왼쪽 메뉴 버튼</summary>
public sealed class NavButton : Control
{
    public string PageId { get; }
    readonly string _glyph;
    bool _hover, _selected;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    public bool Compact { get; set; }
    /// <summary>묶음 안쪽 메뉴 (들여쓰기 + 작은 높이)</summary>
    public bool Child { get; set; }
    public string ParentId { get; set; }
    /// <summary>안쪽 메뉴가 있는 묶음 (오른쪽에 ▸ / ▾)</summary>
    public bool IsGroup { get; set; }
    bool _expanded;
    public bool Expanded { get => _expanded; set { _expanded = value; Invalidate(); } }

    public NavButton(string id, string text, string glyph)
    {
        PageId = id; Text = text; _glyph = glyph;
        Height = Theme.S(40) + (int)(Theme.S(4) * (Theme.FontScale - 1) * 10); Cursor = Cursors.Hand; Font = Theme.Base;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Theme.Panel);
        if (_selected || _hover)
        {
            using var b = new SolidBrush(_selected ? Theme.Card : Theme.NavHover);
            using var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(8));
            g.FillPath(b, p);
        }
        if (_selected)
        {
            using var b = new SolidBrush(Theme.Accent);
            g.FillRectangle(b, 0, Theme.S(10), Theme.S(3), Height - Theme.S(20));
        }
        var c = _selected ? Theme.Text : Theme.Sub;
        if (Compact)
        {
            TextRenderer.DrawText(g, _glyph, Theme.GlyphBig, ClientRectangle, _selected ? Theme.Accent : c,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            return;
        }
        int ind = Child ? Theme.S(18) : 0;
        if (Child)
        {
            using var lp = new Pen(Theme.Border);
            g.DrawLine(lp, Theme.S(22), 0, Theme.S(22), Height / 2);
            g.DrawLine(lp, Theme.S(22), Height / 2, Theme.S(28), Height / 2);
        }
        TextRenderer.DrawText(g, _glyph, Theme.Glyph, new Rectangle(Theme.S(12) + ind, 0, Theme.S(24), Height), _selected ? Theme.Accent : c,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        int arrow = IsGroup ? Theme.S(18) : 0;
        TextRenderer.DrawText(g, Text, _selected ? Theme.Bold : (Child ? Theme.Small : Theme.Base), new Rectangle(Theme.S(44) + ind, 0, Width - Theme.S(48) - ind - arrow, Height), c,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        if (IsGroup)
            TextRenderer.DrawText(g, _expanded ? "\uE70D" : "\uE76C", Theme.Glyph, new Rectangle(Width - Theme.S(26), 0, Theme.S(20), Height), Theme.Sub,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}
