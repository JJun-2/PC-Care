using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>광고 칸 후보 (창 안의 작은 창 하나)</summary>
public sealed class AdSpot
{
    public IntPtr Hwnd, Top;
    public Rectangle Bounds;
    public string Process = "", Class = "", Path = "";
    public int Depth;
}

/// <summary>
/// 광고 칸 직접 숨기기: 광고 위에서 Ctrl + 오른쪽 클릭 → 그 자리의 '칸'(프로그램 창 안의 작은 창)을 이번만/계속 숨김.
/// 카카오톡 아래 광고처럼 프로그램이 따로 만든 칸에 통함. 웹 페이지 안 광고(유튜브·사이트)는 칸이 따로 없어서
/// 브라우저 광고 차단 확장을 안내함 (확장의 오른쪽 클릭 '이 요소 차단'으로 같은 일을 함).
/// 계속 숨김은 규칙으로 기억해서 그 프로그램이 다시 그려도 2초마다 다시 숨김 (게임·작업 중엔 쉼).
/// </summary>
public sealed class AdPickService
{
    readonly AppHost H;
    IntPtr _hook;
    Native.LowLevelMouseProc _proc; // GC 방지
    bool _swallowUp;
    System.Windows.Forms.Timer _apply;
    readonly HashSet<IntPtr> _hidden = new();
    static readonly int MyPid = Environment.ProcessId;

    /// <summary>Ctrl+오른쪽 클릭이 눌림 (화면 좌표, 그 자리 창). UI 스레드에서 옴</summary>
    public event Action<Point, IntPtr> PickRequested;

    public static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    { "chrome", "msedge", "whale", "firefox", "opera", "brave", "vivaldi", "iexplore", "naverwhale" };

    public AdPickService(AppHost h) => H = h;

    public bool Active => _hook != IntPtr.Zero && _thread != null;

    Thread _thread;
    uint _threadId;

    /// <summary>
    /// UI 스레드에서 호출. 마우스 감시는 따로 만든 가벼운 스레드에서 돎 —
    /// 화면 스레드가 잠깐 바빠도 PC 전체 마우스가 끊기지 않게 (모든 마우스 움직임이 이 스레드를 거쳐 가므로)
    /// </summary>
    public void Start()
    {
        StartApply();
        // 늘 마우스를 보는 'Ctrl+오른쪽 클릭'은 따로 켠 경우만 (기본은 Ctrl+Alt+A 를 누른 뒤 15초 동안만)
        if (!H.S.AdPickOn || !H.S.AdPickAlways) return;
        StartHook();
    }

    DateTime _sessionUntil = DateTime.MinValue;
    bool InSession => DateTime.Now < _sessionUntil;

    /// <summary>Ctrl+Alt+A: 지금부터 seconds 초 동안만 마우스를 보고, 다음 클릭을 광고 칸 고르기로</summary>
    public void StartSession(int seconds)
    {
        _sessionUntil = DateTime.Now.AddSeconds(seconds);
        StartHook();
        var t = new System.Windows.Forms.Timer { Interval = seconds * 1000 + 200 };
        t.Tick += (_, _) => { t.Dispose(); EndSessionIfIdle(); };
        t.Start();
    }

    void EndSessionIfIdle()
    {
        if (InSession) return;
        if (!(H.S.AdPickOn && H.S.AdPickAlways) || H.Game.Boosted) Stop();
    }

    void StartHook()
    {
        if (_thread != null) return;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = Native.GetCurrentThreadId();
            _proc = MouseProc;
            _hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, Native.GetModuleHandle(null), 0);
            ready.Set();
            Log.Info("광고 칸 고르기(Ctrl+오른쪽 클릭) 시작: " + (_hook != IntPtr.Zero));
            while (Native.GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { } // WM_QUIT 이 오면 끝
            if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }) { IsBackground = true, Name = "PcCare AdPick", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        ready.Wait(2000);
    }

    public void Stop()
    {
        if (_thread == null) return;
        Native.PostThreadMessage(_threadId, 0x0012, IntPtr.Zero, IntPtr.Zero); // WM_QUIT
        _thread.Join(1000);
        _thread = null;
    }

    IntPtr MouseProc(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0)
            {
                int msg = wParam.ToInt32();
                bool session = InSession && (msg == Native.WM_RBUTTONDOWN || msg == 0x201); // 0x201 = 왼쪽 누름
                if (session || (msg == Native.WM_RBUTTONDOWN && (Native.GetAsyncKeyState(Native.VK_CONTROL) & 0x8000) != 0))
                {
                    if (session) { _sessionUntil = DateTime.MinValue; H.Ui?.Post(_ => EndSessionIfIdle(), null); }
                    var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                    var hwnd = Native.WindowFromPoint(info.pt);
                    Native.GetWindowThreadProcessId(hwnd, out var pid);
                    if (hwnd != IntPtr.Zero && pid != MyPid)
                    {
                        _swallowUp = true; // 그 프로그램의 원래 오른쪽 클릭 메뉴는 띄우지 않음
                        var pt = new Point(info.pt.X, info.pt.Y);
                        H.Ui?.Post(_ => PickRequested?.Invoke(pt, hwnd), null);
                        return (IntPtr)1;
                    }
                }
                else if ((msg == Native.WM_RBUTTONUP || msg == 0x202) && _swallowUp) { _swallowUp = false; return (IntPtr)1; }
            }
        }
        catch { }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    // ------------------------------------------------------------ 칸 찾기

    public static string ProcessOf(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; } catch { return ""; }
    }

    static Rectangle RectOf(IntPtr h) { Native.GetWindowRect(h, out var r); return new Rectangle(r.Left, r.Top, r.Width, r.Height); }

    /// <summary>맨 위 창에서 이 창까지 창 종류 경로 (예: EVA_Window_Dblclk>EVA_ChildWindow>EVA_Window)</summary>
    public static string PathOf(IntPtr hwnd, out IntPtr top, out int depth)
    {
        var chain = new List<string>();
        top = hwnd; depth = 0;
        for (var h = hwnd; h != IntPtr.Zero; h = Native.GetParent(h))
        {
            if (Native.GetAncestor(h, 2) == h) { top = h; chain.Add(Native.ClassOf(h)); break; }
            chain.Add(Native.ClassOf(h)); depth++;
            if (chain.Count > 30) break;
        }
        chain.Reverse();
        return string.Join(">", chain);
    }

    /// <summary>웹 화면(브라우저·웹으로 만든 프로그램) 안이라 칸을 따로 숨길 수 없는지</summary>
    public static bool IsWebContent(string process, string cls) =>
        Browsers.Contains(process) || cls.StartsWith("Chrome_RenderWidgetHostHWND", StringComparison.Ordinal) ||
        cls.StartsWith("MozillaWindowClass", StringComparison.Ordinal) || cls.StartsWith("Internet Explorer_Server", StringComparison.Ordinal);

    /// <summary>누른 자리의 광고 칸 후보: 작은 칸부터 바깥 칸까지 (맨 위 창의 85% 보다 큰 칸·아주 작은 칸은 뺌)</summary>
    public static List<AdSpot> Candidates(IntPtr hwnd)
    {
        var list = new List<AdSpot>();
        var proc = ProcessOf(hwnd);
        var top = Native.GetAncestor(hwnd, 2);
        if (top == IntPtr.Zero) return list;
        var tr = RectOf(top);
        double topArea = Math.Max(1.0, (double)tr.Width * tr.Height);
        for (var h = hwnd; h != IntPtr.Zero && h != top; h = Native.GetParent(h))
        {
            var r = RectOf(h);
            if (r.Width < 24 || r.Height < 16) continue;
            if (r.Width * (double)r.Height > topArea * 0.85) break; // 거의 창 전체면 광고 칸이 아님
            if (list.Count > 0 && list[^1].Bounds == r) continue;   // 크기가 같은 겹친 칸은 한 번만
            var path = PathOf(h, out var t, out var d);
            list.Add(new AdSpot { Hwnd = h, Top = top, Bounds = r, Process = proc, Class = Native.ClassOf(h), Path = path, Depth = d });
            if (list.Count >= 4) break;
        }
        return list;
    }

    // ------------------------------------------------------------ 숨기기

    /// <summary>칸 숨기기 + 옆 칸을 늘려 빈자리 채우기. remember = 계속 숨김 규칙으로 저장</summary>
    public string Hide(AdSpot s, bool remember)
    {
        if (!Native.IsWindow(s.Hwnd)) return "그 칸이 이미 없어졌습니다.";
        HideAndFill(s.Hwnd);
        if (remember)
        {
            H.S.AdRules.RemoveAll(r => r.Action == "hidechild" && r.Process.Equals(s.Process, StringComparison.OrdinalIgnoreCase) && r.Path == s.Path);
            H.S.AdRules.Add(new AdRule { Process = s.Process, WindowClass = s.Class, Path = s.Path, W = s.Bounds.Width, H = s.Bounds.Height, Action = "hidechild" });
            H.Save();
            StartApply();
            Log.Act($"광고 칸 계속 숨김: {s.Process} ({s.Bounds.Width}×{s.Bounds.Height})");
            return $"'{s.Process}' 의 이 광고 칸을 앞으로 계속 숨깁니다. 되돌리려면 광고 차단 화면의 규칙에서 지우세요.";
        }
        Log.Act($"광고 칸 이번만 숨김: {s.Process}");
        return "이번만 숨겼습니다. 그 프로그램을 다시 켜면 다시 보일 수 있습니다.";
    }

    void HideAndFill(IntPtr h)
    {
        var ad = RectOf(h);
        Native.ShowWindow(h, 0); // SW_HIDE
        lock (_hidden) _hidden.Add(h);
        var parent = Native.GetParent(h);
        if (parent == IntPtr.Zero) return;
        // 광고 칸 바로 위·아래에 붙은 옆 칸(너비가 비슷한 것)을 광고 높이만큼 늘려 빈자리를 메움
        var sibs = new List<IntPtr>();
        Native.EnumChildWindows(parent, (c, _) => { if (c != h && Native.GetParent(c) == parent && Native.IsWindowVisible(c)) sibs.Add(c); return true; }, IntPtr.Zero);
        foreach (var c in sibs)
        {
            var r = RectOf(c);
            int overlap = Math.Min(r.Right, ad.Right) - Math.Max(r.Left, ad.Left);
            if (overlap < ad.Width * 0.8) continue;
            bool above = Math.Abs(r.Bottom - ad.Top) <= 6, below = Math.Abs(r.Top - ad.Bottom) <= 6;
            if (!above && !below) continue;
            var p = new Native.POINT { X = r.Left, Y = above ? r.Top : r.Top - ad.Height };
            Native.ScreenToClient(parent, ref p);
            Native.SetWindowPos(c, IntPtr.Zero, p.X, p.Y, r.Width, r.Height + ad.Height, 0x0004 | 0x0010); // NOZORDER | NOACTIVATE
            break;
        }
    }

    /// <summary>숨긴 칸 모두 다시 보이기 (규칙은 그대로)</summary>
    public int RestoreAll()
    {
        int n = 0;
        lock (_hidden)
        {
            foreach (var h in _hidden) if (Native.IsWindow(h)) { Native.ShowWindow(h, 5); n++; } // SW_SHOW
            _hidden.Clear();
        }
        return n;
    }

    // ------------------------------------------------------------ 계속 숨김 규칙 적용

    void StartApply()
    {
        if (!H.S.AdRules.Any(r => r.Action == "hidechild")) { _apply?.Stop(); return; }
        if (_apply == null)
        {
            _apply = new System.Windows.Forms.Timer { Interval = 2000 };
            _apply.Tick += (_, _) => { try { ApplyRules(); } catch (Exception ex) { Log.Warn("광고 칸 규칙: " + ex.Message); } };
        }
        if (!_apply.Enabled) _apply.Start();
    }

    /// <summary>계속 숨김 규칙에 맞는 칸이 보이면 숨김. 숨긴 개수</summary>
    public int ApplyRules()
    {
        if (H.QuietNow) return 0;
        var rules = H.S.AdRules.Where(r => r.Action == "hidechild").ToList();
        if (rules.Count == 0) { _apply?.Stop(); return 0; }
        int n = 0;
        foreach (var g in rules.GroupBy(r => r.Process, StringComparer.OrdinalIgnoreCase))
        {
            var pids = new HashSet<uint>();
            foreach (var p in Process.GetProcessesByName(g.Key)) { pids.Add((uint)p.Id); p.Dispose(); }
            if (pids.Count == 0) continue;
            var tops = new List<IntPtr>();
            Native.EnumWindows((w, _) => { Native.GetWindowThreadProcessId(w, out var pid); if (pids.Contains(pid) && Native.IsWindowVisible(w)) tops.Add(w); return true; }, IntPtr.Zero);
            foreach (var top in tops)
            {
                var kids = new List<IntPtr>();
                Native.EnumChildWindows(top, (c, _) => { if (Native.IsWindowVisible(c)) kids.Add(c); return true; }, IntPtr.Zero);
                foreach (var c in kids)
                {
                    var path = PathOf(c, out _, out _);
                    var rule = g.FirstOrDefault(r => r.Path == path && Similar(RectOf(c), r));
                    if (rule == null) continue;
                    HideAndFill(c);
                    rule.HitCount++; n++;
                }
            }
        }
        return n;
    }

    /// <summary>크기가 비슷한지 (창 크기를 바꾸면 광고 칸 너비가 달라질 수 있어 너비는 넉넉히, 높이는 ±30%)</summary>
    static bool Similar(Rectangle r, AdRule rule) =>
        rule.W <= 0 || (r.Height >= rule.H * 0.7 && r.Height <= rule.H * 1.3 + 4 && r.Width >= rule.W * 0.4 && r.Width <= rule.W * 2.5);
}
