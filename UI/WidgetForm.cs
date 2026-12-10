using PcCare.Core;

namespace PcCare.UI;

/// <summary>
/// 바탕화면 위젯. 기본은 "바탕화면에 배경처럼" (다른 창 뒤에 깔리고, 바탕화면 보기에도 사라지지 않음).
/// 구역: 날짜·시간 / CPU·메모리·디스크 / 실행 중인 기능 / 바로 실행 버튼 / 바로 가기 아이콘
/// 구역 순서·표시, 폭, 버튼 열 수, 아이콘 크기는 '화면 꾸미기'나 위젯 오른쪽 클릭 메뉴에서 바꿉니다.
/// </summary>
public sealed class WidgetForm : Form
{
    public static WidgetForm Instance { get; private set; }
    static AppHost _h;
    static bool _hiddenForGame;

    public static readonly (string id, string name)[] Sections =
    {
        ("clock", "날짜·시간"), ("weather", "날씨"), ("plan", "오늘 일정"), ("meters", "성능 (CPU·메모리·온도 등)"), ("status", "실행 중인 기능"), ("actions", "바로 실행 버튼"), ("launchers", "바로 가기")
    };

    public static readonly (string key, string name)[] Meters = PerfMetrics.All.Select(m => (m.Key, m.Name)).ToArray();

    readonly AppHost H;
    readonly Stack _root;
    readonly Dictionary<string, Meter> _meters = PerfMetrics.All.ToDictionary(m => m.Key, m => new Meter { Label = m.Name, Compact = true });
    readonly Label _features, _result, _time, _date, _wxMain, _wxSub, _wxMore, _plan;
    // 가장자리를 끌어서 크기 바꾸기
    const int WM_NCHITTEST = 0x84, WM_ENTERSIZEMOVE = 0x231, WM_EXITSIZEMOVE = 0x232;
    const int HTLEFT = 10, HTRIGHT = 11, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;
    readonly int _edge;
    bool _sizing;
    Size _sizeBefore;
    readonly ToolTip _tip = new() { InitialDelay = 300 };
    readonly bool _desktopMode;
    readonly System.Windows.Forms.Timer _resultTimer = new() { Interval = 6000 };
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };

    public static void Init(AppHost h)
    {
        _h = h;
        Appearance.Changed += () => Rebuild();
        if (h.S.ShowWidget) SetVisible(true);
    }

    public static void SetVisible(bool on)
    {
        if (on)
        {
            if (_hiddenForGame) return;
            if (Instance == null || Instance.IsDisposed) { Instance = new WidgetForm(_h); Instance.Show(); }
            else Instance.Show();
        }
        else Instance?.Hide();
    }

    /// <summary>게임 중에는 방해되지 않게 숨김 (바탕화면 모드는 게임 뒤에 있으므로 그대로)</summary>
    public static void SetGameHidden(bool hidden)
    {
        if (_h == null) return;
        if (hidden)
        {
            if (_h.S.WidgetMode == "desktop" || !_h.S.Game.HideWidgetInGame) return;
            if (Instance != null && !_h.Game.ShouldPause(Instance)) return; // 게임이 없는 다른 모니터에 있으면 그대로 둠
            _hiddenForGame = true;
            Instance?.Hide();
        }
        else if (_hiddenForGame)
        {
            _hiddenForGame = false;
            if (_h.S.ShowWidget) SetVisible(true);
        }
    }

    /// <summary>설정이 바뀌면 다시 만들기</summary>
    public static void Rebuild()
    {
        if (_h == null) return;
        bool vis = Instance != null && !Instance.IsDisposed && Instance.Visible;
        if (Instance != null && !Instance.IsDisposed) { Instance.Close(); Instance.Dispose(); }
        Instance = null;
        if ((vis || _h.S.ShowWidget) && !_hiddenForGame) SetVisible(true);
    }

    WidgetForm(AppHost h)
    {
        H = h;
        _desktopMode = h.S.WidgetMode == "desktop";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Panel;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = h.S.WidgetMode == "topmost";
        Width = Theme.S(h.S.WidgetWidth);
        _edge = Theme.S(6);
        Padding = new Padding(_edge, 1, _edge, _edge); // 가장자리 몇 픽셀은 크기 조절용으로 비워 둠
        MinimumSize = new Size(Theme.S(200), Theme.S(100));
        AllowDrop = true;
        Text = AppInfo.Name + " 위젯";

        _features = Theme.Lbl("", Theme.Small, Theme.Sub);
        _result = Theme.Lbl("", Theme.Small, Theme.Good);
        _time = Theme.Lbl("", Theme.F(h.S.WidgetClockSize, FontStyle.Bold), Theme.Text);
        _date = Theme.Lbl("", Theme.F(h.S.WidgetDateSize), Theme.Sub);
        _time.MouseDown += DragMove;
        _date.MouseDown += DragMove;
        WheelRouter.OnCtrlWheel(_time, ClockWheel);
        WheelRouter.OnCtrlWheel(_date, ClockWheel);
        _tip.SetToolTip(_time, "Ctrl + 마우스 휠: 시계 크기 조절");

        _wxMain = Theme.Lbl("", Theme.F(Math.Max(12, h.S.WidgetClockSize * 0.6f), FontStyle.Bold), Theme.Text);
        _wxSub = Theme.Lbl("", Theme.F(Math.Max(9, h.S.WidgetDateSize)), Theme.Text);
        _wxMore = Theme.Lbl("", Theme.Small, Theme.Sub);
        foreach (var l in new[] { _wxMain, _wxSub, _wxMore })
        {
            l.Cursor = Cursors.Hand;
            l.UseMnemonic = false;
            l.Click += (_, _) => { if (H.S.WeatherEnabled && !string.IsNullOrEmpty(H.S.WeatherRegionCode)) Shell.Open(H.Weather.PageUrl); else H.Navigate("appearance"); };
        }

        _plan = Theme.Lbl("", Theme.Small, Theme.Text);
        _plan.Cursor = Cursors.Hand; _plan.UseMnemonic = false;
        _plan.Click += (_, _) => H.Navigate("planner");
        _tip.SetToolTip(_plan, "누르면 일정·메모 화면을 엽니다");

        _root = new Stack(true) { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(Theme.S(14), Theme.S(10), Theme.S(14), Theme.S(12)), Gap = Theme.S(6) };
        Controls.Add(_root);
        Build();
        ApplyOpacity();

        H.StatusChanged += Tick;
        H.Weather.Changed += OnWeather;
        H.Planner.Changed += OnPlan;
        H.LaunchersChanged += OnLaunchersChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        DragEnter += (_, e) => e.Effect = e.Data!.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            if (e.Data!.GetData(DataFormats.FileDrop) is string[] files) foreach (var f in files) H.AddLauncher(AppHost.ItemFromPath(f));
            else if (e.Data.GetData(DataFormats.Text) is string t && t.StartsWith("http")) H.AddLauncher(AppHost.ItemFromPath(t.Trim()));
        };
        _resultTimer.Tick += (_, _) => { _resultTimer.Stop(); _result.Text = ""; FitHeight(); };
        _clock.Tick += (_, _) => UpdateClock();
        _clock.Start();
    }

    void OnLaunchersChanged() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Build)); }

    void OnDisplayChanged(object s, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(new Action(PlaceOnMonitor)); // 모니터를 빼거나 해상도가 바뀌면 다시 배치
    }

    public void ApplyOpacity() => Opacity = Math.Clamp(H.S.WidgetOpacity, 30, 100) / 100.0;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)Native.WS_EX_TOOLWINDOW; // Alt+Tab 에 안 보이게
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_desktopMode)
        {
            // 바탕화면(Progman)에 소속시키면 '바탕화면 보기(Win+D)'에도 남고 다른 창 뒤에 깔림
            var progman = Native.FindWindow("Progman", null);
            if (progman != IntPtr.Zero) Native.SetWindowLongPtr(Handle, Native.GWLP_HWNDPARENT, progman);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST)
        {
            base.WndProc(ref m);
            int ht = HitEdge(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            if (ht != 0) m.Result = (IntPtr)ht;
            return;
        }
        if (m.Msg == WM_ENTERSIZEMOVE) { _sizing = true; _sizeBefore = Size; }
        if (m.Msg == WM_EXITSIZEMOVE && _sizing) { base.WndProc(ref m); EndSizing(); return; }
        if (_desktopMode && m.Msg == Native.WM_WINDOWPOSCHANGING)
        {
            var wp = Marshal.PtrToStructure<Native.WINDOWPOS>(m.LParam);
            wp.hwndInsertAfter = Native.HWND_BOTTOM;
            wp.flags &= ~Native.SWP_NOZORDER;
            Marshal.StructureToPtr(wp, m.LParam, false);
        }
        base.WndProc(ref m);
    }

    protected override bool ShowWithoutActivation => _desktopMode;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        PlaceOnMonitor();
        if (_desktopMode) Native.SetWindowPos(Handle, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>설정한 모니터·모서리에 배치. 직접 옮긴 위치가 화면 밖이면 모서리로</summary>
    public void PlaceOnMonitor()
    {
        var s = H.S;
        var scr = Monitors.Find(s.WidgetMonitor);
        if (s.WidgetCorner == "custom" && s.WidgetX != -1 && s.WidgetY != -1)
        {
            var r = new Rectangle(s.WidgetX, s.WidgetY, Width, Height);
            if (!Monitors.OffScreen(r)) { Location = Monitors.Clamp(r, Screen.FromRectangle(r)); return; }
        }
        Location = Monitors.Corner(scr, Size, s.WidgetCorner == "custom" ? "top-right" : s.WidgetCorner, Theme.S(18));
    }

    void Build()
    {
        if (IsDisposed) return;
        var s = H.S;
        _root.SuspendLayout();
        var keep = new HashSet<Control>(_meters.Values) { _features, _result, _time, _date, _wxMain, _wxSub, _wxMore, _plan };
        foreach (Control c in _root.Children.Cast<Control>().ToList()) { _root.Children.Remove(c); if (!keep.Contains(c)) c.Dispose(); }

        // 제목줄 (항상 맨 위)
        var head = new Panel { Height = Theme.S(30), BackColor = Theme.Panel, Cursor = s.WidgetLocked ? Cursors.Default : Cursors.SizeAll };
        var t = new Label { Text = AppInfo.Name, Font = Theme.Bold, ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, Theme.S(5)) };
        var v = new Label { Text = AppInfo.VersionLabel, Font = Theme.Small, ForeColor = Theme.Sub, AutoSize = true };
        t.SizeChanged += (_, _) => v.Location = new Point(t.Right + Theme.S(2), Theme.S(8));
        var made = new Label { Text = AppInfo.Author, Font = Theme.F(8.5f, FontStyle.Bold | FontStyle.Italic), ForeColor = Theme.Accent, AutoSize = true };
        var open = GlyphBtn("", "메인 창 열기", () => H.Navigate("home"));
        var edit = GlyphBtn("", "위젯 꾸미기 (구역, 버튼, 바로 가기, 크기)", () => H.Navigate("appearance"));
        var help = GlyphBtn("", "사용 설명서", () => H.Navigate("manual"));
        var hide = GlyphBtn("", "위젯 숨기기 (트레이 메뉴에서 다시 표시)", () => { H.S.ShowWidget = false; H.Save(); Hide(); });
        head.Controls.AddRange(new Control[] { t, v, made, edit, help, open, hide });
        head.Resize += (_, _) =>
        {
            hide.Location = new Point(head.Width - hide.Width, Theme.S(2));
            open.Location = new Point(hide.Left - open.Width, Theme.S(2));
            help.Location = new Point(open.Left - help.Width, Theme.S(2));
            edit.Location = new Point(help.Left - edit.Width, Theme.S(2));
            made.Location = new Point(edit.Left - made.Width - Theme.S(4), Theme.S(8));
            made.Visible = made.Left > v.Right + Theme.S(4);
        };
        foreach (Control c in new Control[] { head, t, v, made }) c.MouseDown += DragMove;
        _root.Add(head);

        foreach (var sec in s.WidgetSections)
        {
            if (s.WidgetHiddenSections.Contains(sec)) continue;
            switch (sec)
            {
                case "clock":
                    _time.TextAlign = ContentAlignment.MiddleLeft;
                    _root.Add(_time);
                    _root.Add(_date);
                    UpdateClock();
                    break;
                case "weather":
                    if (!s.WeatherEnabled) break;
                    _root.Add(_wxMain);
                    _root.Add(_wxSub);
                    _root.Add(_wxMore);
                    UpdateWeather();
                    break;
                case "plan":
                    _root.Add(_plan);
                    UpdatePlan();
                    break;
                case "meters":
                    foreach (var pm in PerfMetrics.All)
                    {
                        if (s.WidgetHiddenMeters.Contains(pm.Key)) continue; // 하나씩 보이기·숨기기
                        var m = _meters[pm.Key];
                        m.Height = Theme.S(30); m.BackColor = Theme.Panel; _root.Add(m);
                    }
                    H.Watch.ShownSomewhere = PerfMetrics.AnyTempShown(s); // 온도·그래픽카드를 띄우면 15초마다 읽음
                    H.Watch.LiveTempShown = () => !IsDisposed && Visible && PerfMetrics.AnyTempShown(H.S) && !H.Game.ShouldPause(this); // 게임 중 다른 모니터에서 보이면 30초마다
                    break;
                case "status":
                    _root.Add(_features);
                    break;
                case "actions":
                    BuildActions();
                    break;
                case "launchers":
                    BuildLaunchers();
                    break;
            }
        }
        _root.Add(_result);

        var menu = WidgetMenu();
        SetMenu(_root, menu);
        _root.ResumeLayout();
        Tick();
        FitHeight();
    }

    void BuildActions()
    {
        var acts = H.S.WidgetActions.Select(H.Features.Action).Where(a => a != null).ToList();
        if (acts.Count == 0) return;
        int cols = Math.Clamp(H.S.WidgetButtonCols, 1, 4);
        int gap = Theme.S(6);
        var grid = new Theme.ButtonGrid(cols, Theme.S(32), gap);
        foreach (var a in acts)
        {
            var act = a;
            var b = new FlatBtn(a.Title, cols >= 3 ? null : a.Glyph) { Height = Theme.S(32), Font = Theme.Small };
            b.Tip = act.TipOf();
            b.Click += async (_, _) =>
            {
                b.Enabled = false;
                try { ShowResult(await H.RunAction(act)); }
                catch (Exception ex) { ShowResult("오류: " + ex.Message); }
                finally { b.Enabled = true; }
            };
            grid.Controls.Add(b);
        }
        _root.Add(grid);
    }

    void BuildLaunchers()
    {
        var items = H.S.Launchers.Where(l => l.OnWidget).ToList();
        if (items.Count == 0)
        {
            _root.Add(Theme.Lbl("프로그램·폴더를 여기로 끌어다 놓거나, 오른쪽 클릭 → 바로 가기 추가", Theme.Small, Theme.Sub));
            return;
        }
        _root.Add(Theme.Lbl("바로 가기", Theme.Small, Theme.Sub));
        var icons = Theme.Row();
        int size = Theme.S(H.S.WidgetIconSize);
        foreach (var it in items)
        {
            var item = it;
            var pb = new PictureBox
            {
                Size = new Size(size, size), SizeMode = PictureBoxSizeMode.CenterImage, Cursor = Cursors.Hand, BackColor = Theme.Card,
                Image = Theme.IconFor(item, (int)(size * 0.7)), Margin = new Padding(0, 0, Theme.S(6), Theme.S(6))
            };
            _tip.SetToolTip(pb, $"{item.Name}\n{item.Target}\n(오른쪽 클릭: 수정·빼기)");
            pb.MouseEnter += (_, _) => pb.BackColor = Theme.CardHover;
            pb.MouseLeave += (_, _) => pb.BackColor = Theme.Card;
            pb.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) ShowResult(H.Launch(item));
                else if (e.Button == MouseButtons.Right) ItemMenu(item).Show(pb, e.Location);
            };
            icons.Controls.Add(pb);
        }
        _root.Add(icons);
    }

    /// <summary>위젯 빈 곳 오른쪽 클릭 메뉴: 넣고 빼기</summary>
    ContextMenuStrip WidgetMenu()
    {
        var m = new ContextMenuStrip { ShowItemToolTips = true };
        var s = H.S;

        var acts = new ToolStripMenuItem("바로 실행 버튼 넣기/빼기");
        foreach (var a in H.Features.Actions.Values)
        {
            var act = a;
            var mi = new ToolStripMenuItem(a.Title) { Checked = s.WidgetActions.Contains(a.Id), CheckOnClick = true, ToolTipText = a.TipOf() };
            mi.CheckedChanged += (_, _) =>
            {
                if (mi.Checked) { if (!s.WidgetActions.Contains(act.Id)) s.WidgetActions.Add(act.Id); s.UserRemovedActions.Remove(act.Id); }
                else { s.WidgetActions.Remove(act.Id); if (!s.UserRemovedActions.Contains(act.Id)) s.UserRemovedActions.Add(act.Id); }
                H.Save(); BeginInvoke(new Action(Build));
            };
            acts.DropDownItems.Add(mi);
        }
        m.Items.Add(acts);

        var add = new ToolStripMenuItem("바로 가기 추가");
        foreach (var (kind, name) in LaunchHelper.Kinds)
        {
            var k = kind;
            add.DropDownItems.Add(name + "...", null, (_, _) => LaunchHelper.Prompt(this, H, k));
        }
        m.Items.Add(add);

        var show = new ToolStripMenuItem("바로 가기 보이기/숨기기");
        foreach (var l in s.Launchers)
        {
            var item = l;
            var mi = new ToolStripMenuItem(l.Name) { Checked = l.OnWidget, CheckOnClick = true };
            mi.CheckedChanged += (_, _) => { item.OnWidget = mi.Checked; H.LaunchersUpdated(); };
            show.DropDownItems.Add(mi);
        }
        if (show.DropDownItems.Count == 0) show.DropDownItems.Add(new ToolStripMenuItem("(없음)") { Enabled = false });
        m.Items.Add(show);

        var secs = new ToolStripMenuItem("구역 보이기/숨기기");
        foreach (var (id, name) in Sections)
        {
            var sid = id;
            var mi = new ToolStripMenuItem(name) { Checked = !s.WidgetHiddenSections.Contains(id), CheckOnClick = true };
            mi.CheckedChanged += (_, _) =>
            {
                if (mi.Checked) s.WidgetHiddenSections.Remove(sid); else if (!s.WidgetHiddenSections.Contains(sid)) s.WidgetHiddenSections.Add(sid);
                H.Save(); BeginInvoke(new Action(Build));
            };
            secs.DropDownItems.Add(mi);
        }
        m.Items.Add(secs);

        var meters = new ToolStripMenuItem("성능 항목 고르기 (CPU·온도·그래픽카드·인터넷 등)");
        foreach (var (key, name) in Meters)
        {
            var k = key;
            var mi = new ToolStripMenuItem(name) { Checked = !s.WidgetHiddenMeters.Contains(k), CheckOnClick = true, ToolTipText = PerfMetrics.All.First(x => x.Key == k).Desc };
            mi.CheckedChanged += (_, _) =>
            {
                if (mi.Checked) s.WidgetHiddenMeters.Remove(k); else if (!s.WidgetHiddenMeters.Contains(k)) s.WidgetHiddenMeters.Add(k);
                H.Save(); BeginInvoke(new Action(Build));
            };
            meters.DropDownItems.Add(mi);
        }
        m.Items.Add(meters);

        var wx = new ToolStripMenuItem("날씨 보이기 (네이버 날씨)") { Checked = s.WeatherEnabled, CheckOnClick = true };
        wx.CheckedChanged += (_, _) => BeginInvoke(new Action(() =>
        {
            if (wx.Checked) { WeatherSetup.Begin(this, H); }
            else { s.WeatherEnabled = false; H.Save(); H.Weather.Stop(); }
            Build();
        }));
        m.Items.Add(wx);
        if (s.WeatherEnabled) m.Items.Add("날씨 지역 바꾸기...", null, (_, _) => { WeatherSetup.Begin(this, H, change: true); Build(); });
        if (s.WeatherEnabled) m.Items.Add("날씨 새로 고침", null, async (_, _) => ShowResult(await H.Weather.RefreshAsync()));

        var size = new ToolStripMenuItem("크기");
        size.DropDownItems.Add("시계 크게", null, (_, _) => ClockWheel(1));
        size.DropDownItems.Add("시계 작게", null, (_, _) => ClockWheel(-1));
        size.DropDownItems.Add(new ToolStripSeparator());
        size.DropDownItems.Add("위젯 넓게", null, (_, _) => { s.WidgetWidth = Math.Min(1200, s.WidgetWidth + 40); H.Save(); WidgetForm.Rebuild(); });
        size.DropDownItems.Add("위젯 좁게", null, (_, _) => { s.WidgetWidth = Math.Max(200, s.WidgetWidth - 40); H.Save(); WidgetForm.Rebuild(); });
        var autoH = new ToolStripMenuItem("높이는 내용에 맞추기") { Checked = s.WidgetHeight == 0, CheckOnClick = true };
        autoH.CheckedChanged += (_, _) => { s.WidgetHeight = autoH.Checked ? 0 : Height * 100 / Math.Max(1, Theme.S(100)); H.Save(); BeginInvoke(new Action(FitHeight)); };
        size.DropDownItems.Add(autoH);
        size.DropDownItems.Add(new ToolStripMenuItem("(위젯 가장자리를 끌어도 크기가 바뀝니다)") { Enabled = false });
        m.Items.Add(size);
        m.Items.Add(new ToolStripSeparator());
        var lockItem = new ToolStripMenuItem("위치 잠금 (끌어서 옮기지 않기)") { Checked = s.WidgetLocked, CheckOnClick = true };
        lockItem.CheckedChanged += (_, _) => { s.WidgetLocked = lockItem.Checked; H.Save(); BeginInvoke(new Action(Build)); };
        m.Items.Add(lockItem);
        m.Items.Add("위젯 꾸미기...", null, (_, _) => H.Navigate("appearance"));
        m.Items.Add("메인 창 열기", null, (_, _) => H.Navigate("home"));
        m.Items.Add("위젯 숨기기", null, (_, _) => { H.S.ShowWidget = false; H.Save(); Hide(); });
        return m;
    }

    static void SetMenu(Control c, ContextMenuStrip m)
    {
        if (c is PictureBox) return; // 바로 가기 아이콘은 자기 메뉴
        c.ContextMenuStrip = m;
        foreach (Control ch in c.Controls) SetMenu(ch, m);
    }

    ContextMenuStrip ItemMenu(LaunchItem item)
    {
        var m = new ContextMenuStrip();
        m.Items.Add("실행", null, (_, _) => ShowResult(H.Launch(item)));
        m.Items.Add("수정...", null, (_, _) =>
        {
            using var d = new LaunchEditDialog(item, false);
            if (d.ShowDialog() == DialogResult.OK) H.LaunchersUpdated();
        });
        if (item.Kind != "web") m.Items.Add("파일 위치 열기", null, (_, _) => Shell.OpenFolder(item.Target));
        m.Items.Add("앞으로", null, (_, _) => MoveItem(item, -1));
        m.Items.Add("뒤로", null, (_, _) => MoveItem(item, 1));
        m.Items.Add("위젯에서 빼기 (목록에는 남김)", null, (_, _) => { item.OnWidget = false; H.LaunchersUpdated(); });
        m.Items.Add("완전히 삭제", null, (_, _) => { H.S.Launchers.Remove(item); H.LaunchersUpdated(); });
        return m;
    }

    void MoveItem(LaunchItem item, int dir)
    {
        var list = H.S.Launchers;
        int i = list.IndexOf(item), n = i + dir;
        if (i < 0 || n < 0 || n >= list.Count) return;
        list.RemoveAt(i); list.Insert(n, item);
        H.LaunchersUpdated();
    }

    Label GlyphBtn(string glyph, string tip, Action click)
    {
        var l = new Label
        {
            Text = glyph, Font = Theme.Glyph, ForeColor = Theme.Sub, Size = new Size(Theme.S(24), Theme.S(26)),
            TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand
        };
        l.MouseEnter += (_, _) => l.ForeColor = Theme.Text;
        l.MouseLeave += (_, _) => l.ForeColor = Theme.Sub;
        l.Click += (_, _) => click();
        _tip.SetToolTip(l, tip);
        return l;
    }

    void ClockWheel(int dir)
    {
        var s = H.S;
        s.WidgetClockSize = Math.Clamp(s.WidgetClockSize + dir * 2, 12, 96);
        s.WidgetDateSize = Math.Clamp((int)Math.Round(s.WidgetClockSize * 0.38), 8, 36);
        _time.Font = Theme.F(s.WidgetClockSize, FontStyle.Bold);
        _date.Font = Theme.F(s.WidgetDateSize);
        _wxMain.Font = Theme.F(Math.Max(12, s.WidgetClockSize * 0.6f), FontStyle.Bold);
        _wxSub.Font = Theme.F(Math.Max(9, s.WidgetDateSize));
        H.Save();
        FitHeight();
    }

    void OnPlan() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => { UpdatePlan(); FitHeight(); })); }

    void UpdatePlan()
    {
        if (IsDisposed) return;
        var P = H.Planner;
        var s = P.Stats();
        var today = P.On(DateTime.Today).Where(i => !i.Done).Take(4).ToList();
        var sb = new StringBuilder($"오늘 일정 {s.todayLeft}개 남음" + (s.todayDone > 0 ? $" · {s.todayDone}개 완료" : "") + (s.overdue > 0 ? $" · 밀린 일 {s.overdue}개" : ""));
        foreach (var i in today) sb.Append($"\n{(i.Alarm ? "⏰" : "•")} {(i.HasTime ? i.Time + " " : "")}{i.Title}");
        if (today.Count == 0)
        {
            var next = P.Recommend(1).FirstOrDefault();
            sb.Append(next == null ? "\n(남은 일 없음)" : $"\n다음: {next.Item.Title} ({next.Why})");
        }
        _plan.Text = sb.ToString();
        _plan.ForeColor = s.overdue > 0 ? Theme.Warn : Theme.Text;
    }

    void OnWeather() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => { UpdateWeather(); FitHeight(); })); }

    void UpdateWeather()
    {
        if (IsDisposed) return;
        var w = H.Weather.Now;
        if (w == null)
        {
            _wxMain.Text = "";
            _wxSub.Text = string.IsNullOrEmpty(H.Weather.Status) ? "날씨 불러오는 중…" : H.Weather.Status;
            _wxMore.Text = H.S.WeatherRegionName;
            return;
        }
        _wxMain.Text = $"{w.Icon} {w.Temp:0.#}°  {w.Text}";
        var diff = w.DiffYesterday is double d && Math.Abs(d) >= 0.5 ? $" · 어제보다 {Math.Abs(d):0.#}° {(d > 0 ? "높음" : "낮음")}" : "";
        _wxSub.Text = $"{w.Region} · 체감 {w.Feels:0.#}°{diff}";
        var parts = new List<string>();
        if (w.Min != null) parts.Add($"최저 {w.Min:0}° / 최고 {w.Max:0}°");
        if (w.RainProb != null) parts.Add($"강수 {w.RainProb}%");
        parts.Add($"습도 {w.Humid:0}%");
        if (w.Pm10.Length > 0) parts.Add($"미세 {w.Pm10} · 초미세 {w.Pm25}");
        _wxMore.Text = string.Join("  ·  ", parts) + $"\n{H.Weather.Status}";
        var week = string.Join("\n", w.Week.Take(5).Select(x => $"{x.day}  {PcCare.Services.WeatherService.IconOf(x.text)} {x.text}  {x.min:0}° / {x.max:0}°  강수 {x.rain}%"));
        foreach (var l in new[] { _wxMain, _wxSub, _wxMore }) _tip.SetToolTip(l, $"{w.Area} {w.Region}\n{week}\n(누르면 네이버 날씨 열기)");
    }

    void UpdateClock()
    {
        if (IsDisposed || (_time.Text.Length > 0 && H.Game.ShouldPause(this))) return;
        var now = DateTime.Now;
        var t = Appearance.TimeText(now, H.S);
        if (_time.Text != t) _time.Text = t;
        var d = Appearance.DateText(now);
        if (_date.Text != d) _date.Text = d;
    }

    void ShowResult(string r)
    {
        _result.Text = r ?? "";
        FitHeight();
        _resultTimer.Stop(); _resultTimer.Start();
    }

    void FitHeight()
    {
        if (_sizing) return;
        // 내용 높이보다 크게는 만들지 않음 (아래 빈 공간 없음). 직접 정한 높이가 더 작으면 그 높이 + 스크롤
        int content = _root.Measure(Width - Padding.Horizontal) + Padding.Vertical;
        int h = H.S.WidgetHeight > 0 ? Math.Min(Theme.S(H.S.WidgetHeight), content) : content;
        var wa = Screen.FromControl(this).WorkingArea;
        h = Math.Min(h, wa.Height - Theme.S(20));
        if (Height != h) Height = h;
        _root.PerformLayout();
        Invalidate();
    }

    /// <summary>위젯 테두리에서 마우스가 크기 조절 모양으로 바뀌게</summary>
    int HitEdge(Point screen)
    {
        if (H.S.WidgetLocked) return 0;
        var p = PointToClient(screen);
        bool l = p.X < _edge, r = p.X >= Width - _edge, b = p.Y >= Height - _edge;
        if (b && l) return HTBOTTOMLEFT;
        if (b && r) return HTBOTTOMRIGHT;
        if (l) return HTLEFT;
        if (r) return HTRIGHT;
        if (b) return HTBOTTOM;
        return 0;
    }

    void EndSizing()
    {
        _sizing = false;
        if (Size == _sizeBefore) return;
        var s = H.S;
        float k = Theme.S(100) / 100f;
        s.WidgetWidth = Math.Clamp((int)Math.Round(Width / k), 200, 1200);
        if (Height != _sizeBefore.Height)
        {
            int content = _root.Measure(Width - Padding.Horizontal) + Padding.Vertical;
            // 내용보다 크게 끌면 '자동 높이'로 (빈 공간 대신 내용에 딱 맞춤)
            s.WidgetHeight = Height >= content - Theme.S(4) ? 0 : Math.Clamp((int)Math.Round(Height / k), 120, 2000);
        }
        s.WidgetX = Left; s.WidgetY = Top; s.WidgetCorner = "custom";
        s.WidgetMonitor = Screen.FromControl(this).DeviceName;
        H.Save();
        if (Width != _sizeBefore.Width) Build(); // 버튼 폭 다시 계산
        else FitHeight();
    }

    void DragMove(object s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || H.S.WidgetLocked) return;
        Native.ReleaseCapture();
        Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
        // 끌기가 끝나면 위치 저장
        H.S.WidgetX = Left; H.S.WidgetY = Top;
        H.S.WidgetCorner = "custom";
        H.S.WidgetMonitor = Screen.FromControl(this).DeviceName;
        H.Save();
    }

    void Tick()
    {
        if (IsDisposed || !Visible || H.Game.ShouldPause(this)) return; // 게임과 같은 모니터면 다시 그리지 않음 (다른 모니터는 계속)
        foreach (var pm in PerfMetrics.All)
            if (!H.S.WidgetHiddenMeters.Contains(pm.Key)) PerfMetrics.Apply(_meters[pm.Key], pm.Key, PerfMetrics.Read(H, pm.Key));
        var work = H.RunningWork;
        var txt = work.Count > 0
            ? $"⏳ {work[0].Name} {(work[0].Percent >= 0 ? work[0].Percent + "%" : "진행 중…")}" + (work.Count > 1 ? $" 외 {work.Count - 1}개" : "")
            : string.Join("   ", H.RunningFeatures().Take(5).Select(f => (f.on ? "● " : "○ ") + f.name));
        _features.ForeColor = work.Count > 0 ? Theme.Accent : Theme.Sub;
        if (_features.Text != txt) { _features.Text = txt; FitHeight(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            H.StatusChanged -= Tick;
            H.Weather.Changed -= OnWeather;
            H.Planner.Changed -= OnPlan;
            H.LaunchersChanged -= OnLaunchersChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _resultTimer.Dispose();
            _clock.Dispose();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
