using PcCare.Core;
using PcCare.UI;

namespace PcCare;

/// <summary>
/// PC Care - Made By J
/// 실행 옵션:
///   --tray     창 없이 트레이·위젯으로 시작 (자동 실행용)
///   --safe     안전 모드 (자동 기능·추가 기능 끔)
///   --reset    설정 초기화 후 시작
///   --restart  이전 실행이 끝나길 기다렸다가 시작 (내부용)
/// </summary>
internal static class Program
{
    static Mutex _mutex;
    const string MutexName = "PcCare_MadeByJ_Instance";
    const string ShowEventName = "PcCare_MadeByJ_Show";

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--apply-update" && int.TryParse(args[2], out var upPid))
        {
            Environment.ExitCode = SelfUpdate.Apply(args[1], upPid);
            return;
        }
        if (args.Length >= 2 && args[0] == "--cleanup" && int.TryParse(args[1], out var clPid))
        {
            Environment.ExitCode = SelfUpdate.Cleanup(clPid, args.Skip(2).ToArray());
            return;
        }
        bool restart = args.Contains("--restart") || args.Contains("--updated") || args.Contains("--installed");
        bool tray = args.Contains("--tray");
        bool safe = args.Contains("--safe");
        if (args.Contains("--reset")) SettingsStore.ResetFiles();

        _mutex = new Mutex(true, MutexName, out bool owner);
        if (!owner)
        {
            if (restart)
            {
                try { owner = _mutex.WaitOne(15000); } catch (AbandonedMutexException) { owner = true; }
            }
            if (!owner)
            {
                // 이미 실행 중이면 그 창을 앞으로
                try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { }
                return;
            }
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => CrashHandler.Handle(e.Exception, false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashHandler.Handle(e.ExceptionObject as Exception, true);
        WheelRouter.Install();
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("백그라운드 작업", e.Exception); e.SetObserved(); };

        safe |= CrashGuard.ShouldStartSafe();
        Log.Info($"===== {AppInfo.Name} {AppInfo.VersionLabel} 시작 (관리자={SysInfo.IsAdmin}, 안전모드={safe}, 인자={string.Join(' ', args)}) =====");

        var host = new AppHost(safe);
        // 늘 관리자 권한으로: 관리자가 필요한 기능(범인 찾기·드라이버·복구 등)을 누를 때마다 다시 켜지 않게
        if (!SysInfo.IsAdmin && host.S.AlwaysAdmin && !args.Contains("--noadmin"))
        {
            try { _mutex.ReleaseMutex(); } catch { }
            if (Shell.RelaunchAsAdmin(string.Join(' ', args.Where(a => a is "--tray" or "--safe")) + " --noadmin")) return;
            Log.Warn("관리자 권한을 허용하지 않아 일반 권한으로 실행");
            try { _mutex.WaitOne(0); } catch { }
        }
        Theme.Init(host.S.ThemeMode, host.S.AccentColor, host.S.FontSize);
        var app = new TrayApp(host, tray);
        ListenForShow(host);
        Application.Run(app);

        try { _mutex.ReleaseMutex(); } catch { }
    }

    /// <summary>두 번째 실행 시 기존 창 띄우기</summary>
    static void ListenForShow(AppHost host)
    {
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var t = new Thread(() =>
        {
            while (true)
            {
                ev.WaitOne();
                host.Navigate("home");
            }
        }) { IsBackground = true, Name = "show-listener" };
        t.Start();
    }
}

/// <summary>시작하다 계속 죽으면 안전 모드로</summary>
internal static class CrashGuard
{
    static string Flag => Path.Combine(AppInfo.DataDir, "starting.flag");

    public static bool ShouldStartSafe()
    {
        try
        {
            int count = 0;
            if (File.Exists(Flag)) int.TryParse(File.ReadAllText(Flag), out count);
            count++;
            File.WriteAllText(Flag, count.ToString());
            if (count >= 3) { Log.Warn($"연속 {count - 1}회 비정상 종료 → 안전 모드"); return true; }
        }
        catch { }
        return false;
    }

    /// <summary>20초 동안 잘 돌면 정상 시작으로 기록</summary>
    public static void MarkStartedLater()
    {
        var t = new System.Windows.Forms.Timer { Interval = 20000 };
        t.Tick += (_, _) => { t.Dispose(); MarkCleanExit(); };
        t.Start();
    }

    public static void MarkCleanExit()
    {
        try { if (File.Exists(Flag)) File.Delete(Flag); } catch { }
    }
}

internal static class CrashHandler
{
    static int _showing;

    public static void Handle(Exception ex, bool fatal)
    {
        Log.Error(fatal ? "치명적 오류" : "오류", ex ?? new Exception("알 수 없음"));
        if (Interlocked.Exchange(ref _showing, 1) == 1) return;
        try
        {
            using var d = new CrashDialog(ex, fatal);
            d.ShowDialog();
            switch (d.Choice)
            {
                case "restart":
                    Shell.RelaunchSelf();
                    Environment.Exit(1);
                    break;
                case "reset":
                    SettingsStore.ResetFiles();
                    Shell.RelaunchSelf();
                    Environment.Exit(1);
                    break;
                case "exit":
                    CrashGuard.MarkCleanExit();
                    Environment.Exit(1);
                    break;
            }
        }
        catch { }
        finally { Interlocked.Exchange(ref _showing, 0); }
        if (fatal) { Shell.RelaunchSelf("--safe"); Environment.Exit(1); }
    }
}
