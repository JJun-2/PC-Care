using PcCare.Core;

namespace PcCare.Services;

public sealed class AdWindow
{
    public IntPtr Hwnd;
    public string Process, Class, Title;
    public Rectangle Bounds;
}

/// <summary>
/// 광고 팝업 차단.
/// 1) 새 창이 뜰 때 광고처럼 보이면(구석 팝업·항상 위·광고 단어) 처음 한 번만 "계속 숨길까요?" 물어봄
/// 2) 사용자가 고른 대로 규칙 저장 → 이후 같은 창은 자동으로 숨김
/// 3) Ctrl+Alt+B : 지금 앞에 있는 창을 광고로 등록
/// UI 스레드에서 Start 해야 함 (WinEvent 훅)
/// </summary>
public sealed class AdGuardService
{
    readonly AppHost H;
    IntPtr _hook;
    Native.WinEventDelegate _proc; // GC 방지
    readonly HashSet<string> _askedThisSession = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<IntPtr> _seen = new();
    public int BlockedCount { get; private set; }

    /// <summary>광고 같은 창 발견 → UI 가 물어봄</summary>
    public event Action<AdWindow> AskUser;

    static readonly HashSet<string> SystemProcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "TextInputHost",
        "dwm", "csrss", "ApplicationFrameHost", "SystemSettings", "Taskmgr", "LockApp", "SecurityHealthSystray",
        "ctfmon", "sihost", "PcCare", "ShellHost", "Widgets", "WidgetService", "LogonUI", "consent", "ScreenClippingHost",
        "SnippingTool", "PhoneExperienceHost", "msiexec", "setup", "SndVol", "OneDrive", "Teams", "ms-teams", "Discord",
        "steam", "steamwebhelper", "obs64", "nvcontainer", "NVIDIA Share", "RadeonSoftware", "GameBar", "XboxGameBarWidgets"
    };

    static readonly string[] AdWords = { "광고", "AD ", "[AD]", "(AD)", "이벤트", "특가", "쿠폰", "할인", "추천 상품", "오늘의 뉴스", "핫딜", "Sponsored", "Advertisement" };

    public AdGuardService(AppHost h) => H = h;

    public bool Active => _hook != IntPtr.Zero;

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = OnEvent;
        _hook = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, _proc, 0, 0,
            Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        Log.Info("광고 팝업 감시 시작: " + (_hook != IntPtr.Zero));
    }

    public void Stop()
    {
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    // 창이 뜰 때마다 타이머를 새로 만들지 않고, 대기 목록 하나 + 타이머 하나로 0.4초 뒤에 모아서 봄
    readonly Dictionary<IntPtr, DateTime> _pending = new();
    System.Windows.Forms.Timer _pendingTimer;
    static readonly HashSet<string> SkipClasses = new(StringComparer.Ordinal)
    {
        "tooltips_class32", "#32768", "SysShadow", "Xaml_WindowedPopupClass", "IME", "MSCTFIME UI", "TaskListThumbnailWnd",
        "Shell_TrayWnd", "NotifyIconOverflowWindow", "ForegroundStaging", "MultitaskingViewFrame", "XamlExplorerHostIslandWindow", "DropDown", "ComboLBox"
    };

    void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
        try
        {
            if (Native.GetAncestor(hwnd, 2) != hwnd) return; // 최상위 창만
            if (SkipClasses.Contains(Native.ClassOf(hwnd))) return; // 말풍선·메뉴·그림자 같은 창은 볼 필요 없음
            _pending[hwnd] = DateTime.Now.AddMilliseconds(400); // 창 내용이 그려질 시간을 조금 줌
            if (_pendingTimer == null)
            {
                _pendingTimer = new System.Windows.Forms.Timer { Interval = 200 };
                _pendingTimer.Tick += (_, _) => DrainPending();
            }
            if (!_pendingTimer.Enabled) _pendingTimer.Start();
        }
        catch { }
    }

    void DrainPending()
    {
        var now = DateTime.Now;
        foreach (var (h, at) in _pending.Where(p => p.Value <= now).ToList())
        {
            _pending.Remove(h);
            try { Inspect(h); } catch { }
        }
        if (_pending.Count == 0) _pendingTimer.Stop();
    }

    public AdWindow Describe(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        string proc;
        try { using var p = Process.GetProcessById((int)pid); proc = p.ProcessName; } catch { return null; }
        Native.GetWindowRect(hwnd, out var r);
        return new AdWindow
        {
            Hwnd = hwnd, Process = proc, Class = Native.ClassOf(hwnd), Title = Native.TitleOf(hwnd),
            Bounds = new Rectangle(r.Left, r.Top, r.Width, r.Height)
        };
    }

    /// <summary>
    /// 규칙 찾기: ① 이 창 종류에 딱 맞는 규칙(숨김·광고 아님) ② 그 프로그램에 '광고 아님'이 하나라도 있으면 프로그램 전체를 광고 아님으로.
    /// (카카오톡·문서그림찾기처럼 창 종류를 여러 개 쓰는 프로그램이 창마다 다시 묻지 않게)
    /// </summary>
    public AdRule Match(AdWindow w)
    {
        bool Same(AdRule r) => r.Process.Equals(w.Process, StringComparison.OrdinalIgnoreCase);
        var exact = H.S.AdRules.Where(r => r.Action != "hidechild").OrderBy(r => string.IsNullOrEmpty(r.WindowClass) ? 1 : 0).FirstOrDefault(r => Same(r) && // 창 종류까지 정한 규칙이 먼저 (창 안 광고 칸 규칙은 빼고)
            (string.IsNullOrEmpty(r.WindowClass) || r.WindowClass == w.Class) &&
            (string.IsNullOrEmpty(r.TitleContains) || (w.Title ?? "").Contains(r.TitleContains, StringComparison.OrdinalIgnoreCase)));
        return exact ?? H.S.AdRules.FirstOrDefault(r => Same(r) && r.Action == "allow");
    }

    /// <summary>같은 프로그램의 '광고 아님' 규칙 여러 개를 '프로그램 전체' 하나로 합침 (예전 버전에서 창 종류마다 쌓인 것)</summary>
    public static void TidyRules(List<AdRule> rules)
    {
        foreach (var g in rules.Where(r => r.Action == "allow").GroupBy(r => r.Process.ToLowerInvariant()).ToList())
        {
            var keep = g.OrderBy(r => r.Added).First();
            keep.WindowClass = ""; keep.TitleContains = "";
            foreach (var extra in g.Where(r => r != keep)) rules.Remove(extra);
        }
    }

    void Inspect(IntPtr hwnd)
    {
        if (!H.S.AdPopupGuard || H.S.AdChoice == "allow") return;
        if (!Native.IsWindow(hwnd) || !Native.IsWindowVisible(hwnd)) return;
        var w = Describe(hwnd);
        if (w == null || SystemProcs.Contains(w.Process)) return;

        var rule = Match(w);
        if (rule != null)
        {
            if (rule.Action == "block") { Hide(w); rule.HitCount++; }
            return;
        }
        if (!LooksLikeAd(hwnd, w)) return;
        if (H.Game.Boosted && H.S.Game.PauseAdPrompts) return; // 게임 중에는 묻지 않음 (등록된 규칙은 계속 적용)
        string sig = w.Process.ToLowerInvariant(); // 한 번 켜 있는 동안 프로그램마다 한 번만 물음
        if (!_seen.Add(hwnd) || !_askedThisSession.Add(sig)) return;
        AskUser?.Invoke(w);
    }

    static bool LooksLikeAd(IntPtr hwnd, AdWindow w)
    {
        if (Native.GetWindow(hwnd, 4) != IntPtr.Zero) return false; // 다른 창에 딸린 대화상자 제외
        long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        bool topmost = (ex & Native.WS_EX_TOPMOST) != 0;
        bool noActivate = (ex & Native.WS_EX_NOACTIVATE) != 0 || (ex & Native.WS_EX_TOOLWINDOW) != 0;
        var b = w.Bounds;
        if (b.Width < 120 || b.Height < 80 || b.Width > 1100 || b.Height > 850) return false;
        var wa = Screen.FromRectangle(b).WorkingArea;
        bool corner = b.Right >= wa.Right - 60 && b.Bottom >= wa.Bottom - 60; // 오른쪽 아래 팝업
        bool adWord = AdWords.Any(a => (w.Title ?? "").Contains(a, StringComparison.OrdinalIgnoreCase));
        return adWord || (corner && (topmost || noActivate));
    }

    public void Hide(AdWindow w)
    {
        try
        {
            Native.ShowWindow(w.Hwnd, 0); // SW_HIDE
            Native.PostMessage(w.Hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            BlockedCount++;
            Log.Info($"광고 창 숨김: {w.Process} / {w.Title}");
            H.RaiseStatus();
        }
        catch { }
    }

    /// <summary>사용자의 선택 저장. always=true 면 계속 숨김</summary>
    public void Decide(AdWindow w, string decision)
    {
        switch (decision)
        {
            case "block":
                H.S.AdRules.Add(new AdRule { Process = w.Process, WindowClass = w.Class, Action = "block" });
                Hide(w);
                Log.Act($"광고 창 계속 숨김 등록: {w.Process}");
                break;
            case "once":
                Hide(w);
                break;
            case "allow":
                // 프로그램 전체를 광고 아님으로 (그 프로그램의 다른 창도 다시 묻지 않음). 따로 '계속 숨김'으로 정한 창은 그대로 숨김
                H.S.AdRules.RemoveAll(r => r.Process.Equals(w.Process, StringComparison.OrdinalIgnoreCase) && r.Action == "allow");
                H.S.AdRules.Add(new AdRule { Process = w.Process, WindowClass = "", Action = "allow" });
                Log.Act($"광고 아님 등록 (프로그램 전체): {w.Process}");
                break;
        }
        H.Save();
    }

    /// <summary>Ctrl+Alt+B: 앞에 있는 창을 광고로 등록</summary>
    public string BlockForeground()
    {
        var hwnd = Native.GetForegroundWindow();
        var w = hwnd == IntPtr.Zero ? null : Describe(hwnd);
        if (w == null || w.Process.Equals("PcCare", StringComparison.OrdinalIgnoreCase)) return "등록할 창이 없습니다";
        if (SystemProcs.Contains(w.Process)) return $"{w.Process} 는 Windows 기본 창이라 등록하지 않습니다";
        H.S.AdRules.RemoveAll(r => r.Process.Equals(w.Process, StringComparison.OrdinalIgnoreCase) && r.WindowClass == w.Class);
        H.S.AdRules.Add(new AdRule { Process = w.Process, WindowClass = w.Class, Action = "block" });
        H.Save();
        Hide(w);
        Log.Act($"광고 창 직접 등록: {w.Process} ({w.Title})");
        return $"'{w.Process}' 의 이 창은 앞으로 계속 숨깁니다";
    }
}
