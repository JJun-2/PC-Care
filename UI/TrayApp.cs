using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI;

/// <summary>프로그램 전체 생명주기: 트레이 아이콘, 메인 창, 위젯, 알림, 재시작/종료</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly AppHost H;
    readonly NotifyIcon _tray;
    MainForm _main;
    readonly HotkeyWindow _hotkeys;
    string _balloonPage;
    bool _exiting;

    public TrayApp(AppHost h, bool startHidden)
    {
        H = h;
        H.Start();
        BuiltInPages.Register(H);

        _tray = new NotifyIcon { Icon = AppInfo.AppIcon, Text = $"{AppInfo.Name} {AppInfo.VersionLabel}", Visible = true, ContextMenuStrip = BuildMenu() };
        _tray.DoubleClick += (_, _) => ShowMain("home");
        _tray.BalloonTipClicked += (_, _) =>
        {
            H.Usage.RecordNotify(_balloonPage ?? "none", true);
            if (_balloonPage != null) ShowMain(_balloonPage);
        };
        _tray.BalloonTipClosed += (_, _) => { if (_balloonPage == "diagnose") H.Usage.NotifyIgnored(); };

        H.Notification += OnNotify;
        H.StatusChanged += () =>
        {
            var w = H.RunningWork;
            var t = w.Count > 0 ? $"{AppInfo.Name} - {w[0].Name} {(w[0].Percent >= 0 ? w[0].Percent + "%" : "진행 중")}" : $"{AppInfo.Name} {AppInfo.VersionLabel}";
            if (t.Length > 63) t = t[..63];
            if (_tray.Text != t) _tray.Text = t;
        };
        H.Hunt.ResumeAsked += () =>
        {
            // 멈춘 뒤 강제 재시작으로 켜짐: 기록을 보여 주고 이어서 진행할지 물음 (정할 때까지 재시작 안 함)
            bool go = DarkDialog.Confirm(null, "멈춤 범인 찾기 - 이어서 진행할까요?", H.Hunt.ResumeText, "이어서 진행", "나중에 정하기");
            if (go) _ = H.Hunt.ResumeAsync(true);
        };
        H.LifecycleRequested += OnLifecycle;
        H.NavigateRequested += id => ShowMain(id);
        H.AdGuard.AskUser += w =>
        {
            bool on = H.Notices.Allowed("ad");
            H.Notices.Record("ad", "광고인가요?", $"{w.Process} · {w.Title}", false, "ads", on);
            if (on) new AdPromptToast(H, w).Show(); // 꺼 두면 묻지 않고 그대로 둠 (막지 않음)
        };

        H.AdPick.PickRequested += (pt, hwnd) => AdPickMenu.Show(H, pt, hwnd, (t, m) => Balloon(t, m, false, "ads"));
        _hotkeys = new HotkeyWindow();
        _hotkeys.PickPressed += () =>
        {
            if (!H.S.AdPickOn) return;
            H.AdPick.StartSession(15);
            ShowBalloon("광고 칸 고르기", "15초 안에 숨길 광고를 클릭하세요 (왼쪽·오른쪽 아무거나). 그동안만 마우스를 봅니다.", false, null);
        };
        _hotkeys.Pressed += () => Balloon("광고 차단", H.AdGuard.BlockForeground(), false, null);

        // 메인 창은 미리 만들어 두되 필요할 때만 보여줌
        // 메인 창은 보여줄 때 만듦 (트레이로 시작하면 만들지 않아서 시작이 빠르고 메모리를 덜 씀)
        bool first = !H.S.FirstRunDone;
        if (!startHidden || first || !H.S.StartHidden) { _main = new MainForm(H); _main.ShowMain(); }

        WidgetForm.Init(H);
        CalendarWidget.Init(H);
        H.Planner.AlarmDue += i =>
        {
            var text = $"{i.Title}\n{i.Date:M'/'d} {(i.HasTime ? i.Time : "하루 종일")}";
            bool on = H.Notices.Allowed("alarm");
            H.Notices.Record("alarm", "⏰ 일정 알림", text, false, "planner", on);
            if (!on) { }   // 꺼 두면 창·풍선·소리 없이 기록만 (메일은 아래에서 그대로)
            else if (H.S.AlarmPopup) AlarmPopup.ShowFor(H.Planner, i, H.S, H.S.AlarmSound);
            else
            {
                if (H.S.AlarmSound) AlarmSound.Play(H.S, false);
                ShowBalloon("⏰ 일정 알림", text, false, "planner");
            }
            Log.Act($"일정 알림: {i.Title}");
            if (i.Mail && H.Mail.Ready)
                Task.Run(async () =>
                {
                    var err = await H.Mail.SendAlarmAsync(i);
                    if (err != null) H.Notify("일정 메일 실패", $"{i.Title}: {err}", true, "planner");
                });
        };
        H.LiveUi = () => (WidgetForm.Instance is { IsDisposed: false, Visible: true } w && !H.Game.ShouldPause(w))
                         || (CalendarWidget.Instance is { IsDisposed: false, Visible: true } c && !H.Game.ShouldPause(c))
                         || (_main is { IsDisposed: false, Visible: true } m && m.WindowState != FormWindowState.Minimized && !H.Game.ShouldPause(m));
        H.UiVisible = () => (_main != null && !_main.IsDisposed && _main.Visible && _main.WindowState != FormWindowState.Minimized)
                            || (WidgetForm.Instance != null && !WidgetForm.Instance.IsDisposed && WidgetForm.Instance.Visible);

        // 업데이트한 뒤(또는 처음): 그림 설명서를 새 화면으로 다시 만들기 — 2분 뒤, 게임·다른 작업 중이 아닐 때
        if (H.S.ManualAutoBuild && H.S.ManualBuiltVersion != AppInfo.Version && !H.SafeMode)
        {
            var mt = new System.Windows.Forms.Timer { Interval = 120000 };
            mt.Tick += async (_, _) =>
            {
                if (H.QuietNow || H.RunningWork.Count > 0) return;
                mt.Dispose();
                try
                {
                    using var task = H.BeginTask("그림 설명서 새로 만들기");
                    var f = await ManualShots.SaveHtmlAsync(H, (p, s) => H.SetProgress(p, "설명서: " + s));
                    task.Result = "완료";
                    Balloon("사용 설명서", $"{AppInfo.VersionLabel} 화면으로 그림 설명서를 새로 만들었습니다.\n(눌러서 설명서 열기)", false, "manual");
                }
                catch (Exception ex) { Log.Warn("그림 설명서 자동 만들기: " + ex.Message); }
            };
            mt.Start();
        }

        // 업데이트 직후: 바뀐 내용 보여주기 (게임 중이면 끝난 뒤로 미룸)
        if (!first && H.S.ShowWhatsNew && !string.IsNullOrEmpty(H.S.PendingWhatsNew))
        {
            var wt = new System.Windows.Forms.Timer { Interval = 5000 };
            wt.Tick += (_, _) =>
            {
                if (H.Game.Boosted || H.RunningWork.Count > 0) return;
                wt.Dispose();
                var from = H.S.PendingWhatsNew;
                H.S.PendingWhatsNew = ""; H.Save();
                ShowWhatsNew(from);
            };
            wt.Start();
        }

        if (first)
        {
            var ft = new System.Windows.Forms.Timer { Interval = 600 };
            ft.Tick += (_, _) => { ft.Dispose(); BeginFirstRun(); };
            ft.Start();
        }
        else if (H.S.AdChoice == "ask")
        {
            var t = new System.Windows.Forms.Timer { Interval = 4000 };
            t.Tick += (_, _) =>
            {
                t.Dispose();
                using var d = new AdChoiceDialog(H);
                if (d.ShowDialog() == DialogResult.Yes) { H.Tweaks.ApplyAds(); H.AdGuard.Start(); }
            };
            t.Start();
        }

        if (!first && H.Installer.ShouldOffer)
        {
            var it = new System.Windows.Forms.Timer { Interval = 2500 };
            it.Tick += async (_, _) => { it.Dispose(); await OfferInstallAsync(); };
            it.Start();
        }

        if (H.SafeMode)
            Balloon("안전 모드", "여러 번 문제가 생겨서 자동 기능을 끄고 시작했습니다. 설정 > 문제가 있을 때에서 다시 시작하거나 초기화하세요.", true, "settings");

        CrashGuard.MarkStartedLater();
        // 시작 후 메모리 가볍게
        var trim = new System.Windows.Forms.Timer { Interval = 15000 };
        trim.Tick += (_, _) => { trim.Dispose(); GC.Collect(); Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1)); };
        trim.Start();
    }

    async void BeginFirstRun()
    {
        using var w = new WelcomeDialog(H);
        w.ShowDialog(_main);
        H.S.FirstRunDone = true; H.Save();
        if (H.S.AutoStart) await H.AutoStart.EnableAsync(H.S.AutoStartElevated);
        if (H.S.AdChoice == "block") { await Task.Run(() => H.Tweaks.ApplyAds()); H.AdGuard.Start(); }
        if (H.S.AdChoice == "allow") H.AdGuard.Stop();
        WidgetForm.SetVisible(H.S.ShowWidget);
        WidgetForm.Instance?.PlaceOnMonitor();
        Log.Act("처음 설정 완료");
        if (H.Installer.ShouldOffer && await OfferInstallAsync()) return; // 설치하면 설치된 exe 로 다시 시작
        if (w.RunSpecScan)
        {
            ShowMain("spec");
            // 사양 화면에서 바로 검사 시작
            await Task.Delay(300);
            if (_main?.CurrentPageId == "spec")
                foreach (Control c in AllControls(_main)) if (c is Pages.SpecPage sp) { await sp.ScanAsync(); break; }
        }
    }

    /// <summary>다운로드 폴더 등에서 실행했으면 이 PC 에 설치할지 묻기 (자동 업데이트가 관리자 창 없이 되도록)</summary>
    async Task<bool> OfferInstallAsync()
    {
        if (!H.Installer.ShouldOffer) return false;
        using var d = new InstallDialog();
        var r = d.ShowDialog(_main);
        H.S.InstallAsked = true; H.Save();
        if (r != DialogResult.OK) return false;
        var msg = await H.Installer.InstallAsync(d.Desktop);
        return msg.StartsWith("설치했습니다");
    }

    static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var d in AllControls(c)) yield return d;
        }
    }

    ContextMenuStrip BuildMenu()
    {
        var m = new ContextMenuStrip { Font = Theme.Base, ShowItemToolTips = true };
        m.Items.Add(new ToolStripMenuItem($"{AppInfo.Name} {AppInfo.VersionLabel} · {AppInfo.Author}") { Enabled = false });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("열기", null, (_, _) => ShowMain("home"));
        m.Items.Add("사용 설명서", null, (_, _) => ShowMain("manual"));
        var bell = new ToolStripMenuItem("알림 모아보기", null, (_, _) => ShowMain("notices")) { ToolTipText = "지난 알림을 한곳에서 보고, 종류별로 켜고 끕니다." };
        m.Opening += (_, _) => bell.Text = H.Notices.Unread > 0 ? $"알림 모아보기 (새 알림 {H.Notices.Unread})" : "알림 모아보기";
        m.Items.Add(bell);
        m.Items.Add("위젯 보이기/숨기기", null, (_, _) =>
        {
            bool on = !(WidgetForm.Instance?.Visible ?? false);
            H.S.ShowWidget = on; H.Save(); WidgetForm.SetVisible(on);
        });
        m.Items.Add(new ToolStripSeparator());
        foreach (var id in new[] { "opt.oneclick", "mem.clean", "mem.deep", "disk.quick", "game.toggle", "backup.now", "sys.explorer" })
        {
            var a = H.Features.Action(id);
            if (a == null) continue;
            var mi = new ToolStripMenuItem(a.Title, null, async (_, _) => Balloon(a.Title, await H.RunAction(a), false, null)) { ToolTipText = a.TipOf() };
            m.Items.Add(mi);
        }
        var go = new ToolStripMenuItem("바로 가기");
        m.Opening += (_, _) =>
        {
            go.DropDownItems.Clear();
            foreach (var l in H.S.Launchers.Take(25))
            {
                var item = l;
                go.DropDownItems.Add(l.Name, null, (_, _) => H.Launch(item));
            }
            if (go.DropDownItems.Count == 0) go.DropDownItems.Add(new ToolStripMenuItem("(없음)") { Enabled = false });
        };
        m.Items.Add(go);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("다시 시작", null, (_, _) => OnLifecycle("restart"));
        if (!SysInfo.IsAdmin) m.Items.Add("관리자 모드로 다시 시작", null, (_, _) => OnLifecycle("restart-admin"));
        m.Items.Add("설정 초기화...", null, (_, _) =>
        {
            if (DarkDialog.Confirm(null, "설정 초기화", "PC Care 설정을 처음 상태로 되돌리고 다시 시작할까요?")) H.ResetAll(false);
        });
        m.Items.Add("종료", null, (_, _) => OnLifecycle("exit"));
        return m;
    }

    void ShowMain(string page)
    {
        if (page == "whatsnew") { ShowWhatsNew(null); return; }
        if (_main == null || _main.IsDisposed) _main = new MainForm(H);
        _main.ShowMain();
        if (page != null) _main.Navigate(page);
    }

    bool _whatsNewOpen;
    void ShowWhatsNew(string from)
    {
        if (_whatsNewOpen) return;
        _whatsNewOpen = true;
        try { WhatsNewDialog.Show(H, from ?? (string.IsNullOrEmpty(H.S.LastUpdatedFrom) ? null : H.S.LastUpdatedFrom)); }
        finally { _whatsNewOpen = false; }
    }

    // H.Notify 로 온 알림은 AppHost 에서 이미 기록·켜짐 확인을 했으므로 바로 띄움
    void OnNotify(string title, string msg, bool warn, string page) => ShowBalloon(title, msg, warn, page);

    /// <summary>여기서 직접 띄우는 알림: 기록하고, 꺼 둔 종류면 띄우지 않음</summary>
    void Balloon(string title, string msg, bool warn, string page)
    {
        if (string.IsNullOrEmpty(msg)) return;
        var kind = NotifyCenter.Classify(title, page);
        bool on = H.Notices.Allowed(kind);
        H.Notices.Record(kind, title, msg, warn, page, on);
        if (on) ShowBalloon(title, msg, warn, page);
    }

    void ShowBalloon(string title, string msg, bool warn, string page)
    {
        if (string.IsNullOrEmpty(msg)) return;
        _balloonPage = page;
        if (page != null) H.Usage.RecordNotify(page, false);
        _tray.ShowBalloonTip(5000, title, msg.Length > 250 ? msg[..250] + "..." : msg, warn ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    void OnLifecycle(string what)
    {
        if (_exiting) return;
        switch (what)
        {
            case "restart":
                _exiting = true;
                Shell.RelaunchSelf();
                break;
            case "restart-noreset":
                _exiting = true;
                Shell.RelaunchSelf();
                break;
            case "restart-admin":
                if (!Shell.RelaunchAsAdmin()) { Balloon("관리자 모드", "관리자 권한을 허용하지 않아 그대로 실행합니다.", true, null); return; }
                _exiting = true;
                break;
            default:
                _exiting = true;
                break;
        }
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        _exiting = true;
        try
        {
            CrashGuard.MarkCleanExit();
            _hotkeys.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            WidgetForm.Instance?.Close();
            if (_main != null) { _main.AllowClose = true; _main.Close(); }
            H.Shutdown();
        }
        catch (Exception ex) { Log.Error("종료 처리", ex); }
        base.ExitThreadCore();
    }
}

/// <summary>전역 단축키 Ctrl+Alt+B</summary>
public sealed class HotkeyWindow : NativeWindow, IDisposable
{
    public event Action Pressed;
    /// <summary>Ctrl+Alt+A: 광고 칸 고르기 (그때만 잠깐 마우스를 봄)</summary>
    public event Action PickPressed;
    const int Id = 0x4A01, PickId = 0x4A02;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams());
        Native.RegisterHotKey(Handle, Id, 0x1 | 0x2 | 0x4000, (uint)Keys.B); // ALT | CTRL | NOREPEAT
        Native.RegisterHotKey(Handle, PickId, 0x1 | 0x2 | 0x4000, (uint)Keys.A);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == Id) Pressed?.Invoke();
        if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == PickId) PickPressed?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Native.UnregisterHotKey(Handle, Id);
        Native.UnregisterHotKey(Handle, PickId);
        DestroyHandle();
    }
}
