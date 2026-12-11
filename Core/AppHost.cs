using PcCare.Services;

namespace PcCare.Core;

/// <summary>
/// 프로그램 전체를 묶는 중심. 모든 기능(서비스)과 설정, 알림, 바로 실행 버튼을 여기서 관리합니다.
/// 새 기능은 서비스를 만들고 여기 한 줄 + Features 에 등록하면 됩니다.
/// </summary>
public sealed class AppHost
{
    public static AppHost Current { get; private set; }

    public bool SafeMode { get; }
    public SettingsStore Store { get; }
    public AppSettings S => Store.Data;
    public SynchronizationContext Ui { get; private set; }

    public SysMonitor Monitor { get; } = new();
    public MemoryService Memory { get; }
    public DiskService Disk { get; }
    public SpaceDoctor Space { get; } = new();
    public TweakService Tweaks { get; }
    public DiagnosticService Diag { get; }
    public StartupService Startup { get; } = new();
    public AutoStartService AutoStart { get; } = new();
    public AutoLogonService Logon { get; } = new();
    public BackupService Backup { get; }
    public GameService Game { get; }
    public WorkModeService Work { get; }
    public GpuService Gpu { get; }
    public DriverService Drivers { get; }
    public RepairService Repair { get; } = new();
    public AdGuardService AdGuard { get; }
    /// <summary>광고 칸 직접 숨기기 (Ctrl+오른쪽 클릭)</summary>
    public AdPickService AdPick { get; }
    public AutoCareService AutoCare { get; }
    public FeatureRegistry Features { get; }
    public SpecService Spec { get; }
    public UsageService Usage { get; }
    public UpdateService Updater { get; }
    public InstallService Installer { get; }
    public PublishService Publisher { get; }
    public MoveService Mover { get; }
    public AppsService Apps { get; }
    public HealthCheckService Health { get; }
    public WeatherService Weather { get; }
    public WifiService Wifi { get; }
    public NetOptService NetOpt { get; }
    public PlannerService Planner { get; }
    public CalendarSync CalSync { get; }
    public MailService Mail { get; }
    public PlanSync PlanSync { get; }
    public CalDavSync CalDav { get; }
    public PcWatchService Watch { get; }
    /// <summary>알림 켜고 끄기 + 모아 보기</summary>
    public NotifyCenter Notices { get; private set; }
    /// <summary>멈춤 기록기 (30초마다 한 줄)</summary>
    public FreezeRecorder Freeze { get; private set; }
    /// <summary>부팅 후 멈춤 범인 찾기 (켜고 끄며)</summary>
    public BootHunt Hunt { get; private set; }
    public NetWatch NetWatch { get; } = new();

    /// <summary>(제목, 내용, 경고여부, 눌렀을 때 열 화면 id)</summary>
    public event Action<string, string, bool, string> Notification;
    public event Action StatusChanged;
    public event Action LaunchersChanged;
    /// <summary>restart / restart-admin / exit</summary>
    public event Action<string> LifecycleRequested;
    public event Action<string> NavigateRequested;

    System.Windows.Forms.Timer _monitorTimer;
    /// <summary>메인 창이나 위젯이 보이는지 (안 보이면 상태 측정을 느리게)</summary>
    public Func<bool> UiVisible;

    /// <summary>쓰지 않는 메모리를 Windows 에 돌려줌 (창을 숨겼을 때)</summary>
    public void TrimMemory()
    {
        try
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch { }
    }

    public AppHost(bool safeMode)
    {
        Current = this;
        SafeMode = safeMode;
        Store = new SettingsStore();
        var distMsg = DistConfig.Apply(Store.Data);
        if (distMsg != null) { Store.Save(); _startupNotes.Add(distMsg); }
        // 버전이 바뀐 첫 실행: 아무것도 바꾸기 전에 이전 설정을 보관 (업데이트해도 설정 유지)
        if (!string.IsNullOrEmpty(Store.Data.LastVersion) && Store.Data.LastVersion != AppInfo.Version)
            Store.Snapshot($"v{Store.Data.LastVersion}-to-v{AppInfo.Version}");
        Memory = new MemoryService(this);
        Disk = new DiskService(this);
        Tweaks = new TweakService(this);
        Diag = new DiagnosticService(this);
        Backup = new BackupService(this);
        Game = new GameService(this);
        Work = new WorkModeService(this);
        Gpu = new GpuService(this);
        Drivers = new DriverService(this);
        AdGuard = new AdGuardService(this);
        AdPick = new AdPickService(this);
        AutoCare = new AutoCareService(this);
        Features = new FeatureRegistry(this);
        Notices = new NotifyCenter(this);
        Freeze = new FreezeRecorder(this);
        Hunt = new BootHunt(this);
        Spec = new SpecService(this);
        Usage = new UsageService(this);
        Updater = new UpdateService(this);
        Installer = new InstallService(this);
        Publisher = new PublishService(this);
        Mover = new MoveService(this);
        Apps = new AppsService(this);
        Health = new HealthCheckService(this);
        Weather = new WeatherService(this);
        Wifi = new WifiService(this);
        NetOpt = new NetOptService(this);
        Planner = new PlannerService(this);
        CalSync = new CalendarSync(this);
        Mail = new MailService(this);
        PlanSync = new PlanSync(this);
        CalDav = new CalDavSync(this);
        Watch = new PcWatchService(this);
        RegisterActions();
    }

    /// <summary>UI 스레드에서 호출</summary>
    public void Start()
    {
        Ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        Monitor.Sample();
        _monitorTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _monitorTimer.Tick += (_, _) =>
        {
            Monitor.Sample();
            Freeze.Beat(); // 멈춤 기록 (30초마다)
            Hunt.Beat();   // 범인 찾기 진행 기록 (살아 있음 표시)
            // 화면이 안 보이면 5초마다 (자동 정리용 측정만), 보이면 2초마다
            bool vis = UiVisible?.Invoke() ?? true;
            int want = (vis && !(Game.Boosted && !(LiveUi?.Invoke() ?? false))) || RunningWork.Count > 0 ? 2000 : 5000; // 게임 중 보이는(다른 모니터) 화면이 없으면 5초
            if (_monitorTimer.Interval != want) _monitorTimer.Interval = want;
            StatusChanged?.Invoke();
        };
        _monitorTimer.Start();
        _ = Hunt.OnStartupAsync();
        if (Hunt.PcCareQuiet)
        {
            // 멈춤 범인 찾기 중이고 PC Care 자동 기능도 후보: 기록(멈춤 기록기)과 범인 찾기만 하고 나머지는 쉼
            Log.Warn("멈춤 범인 찾기 중 - PC Care 자동 기능 쉼");
            return;
        }

        Planner.Start(); // 일정 알람은 안전 모드에서도
        CalSync.Start();
        Mail.Start();
        PlanSync.Start();
        CalDav.Start();
        // v1.25.4: 예전 맞추기 오류로 사라진 일정이 있으면 한 번 알려 줌
        if (!S.PlanLostChecked)
        {
            S.PlanLostChecked = true; Save();
            try
            {
                var lost = Planner.FindLost(S.PlanSyncFolder).Count(x => x.from != "기록 파일");
                if (lost > 0) Notify("사라진 일정을 찾았습니다", $"이전 판·보관함에 지금 달력에 없는 일정 {lost}개가 있습니다. 일정·메모 > '지운 일정' > '잃어버린 일정 찾기'에서 되살릴 수 있습니다.", true, "planner", true);
            }
            catch (Exception ex) { Log.Warn("사라진 일정 확인: " + ex.Message); }
        }
        Watch.Start();
        if (SafeMode)
        {
            Log.Warn("안전 모드로 시작 - 자동 기능 꺼짐");
            return;
        }
        Features.LoadPlugins();
        AutoCare.Start();
        Game.Start();
        Work.Start();
        Usage.Start();
        Updater.Start();
        Publisher.StartWatch(); // 만든 사람 PC 에서만: 올려 둔 새 버전을 알아서 서명·배포
        if (S.AdPopupGuard && S.AdChoice != "allow") AdGuard.Start();
        AdPick.Start(); // Ctrl+오른쪽 클릭 광고 칸 고르기 + 계속 숨김 규칙
        if (S.AdChoice == "block") Task.Run(() => { H_ApplyAdsQuiet(); });
        if (S.AutoStart) _ = AutoStart.RefreshAsync(S);
        // 만든 사람이 지정한 사본 폴더가 있으면 자동으로 연결
        const string wanted = @"D:\PcCare_v1.4.1_전체";
        if (string.IsNullOrEmpty(S.PubMirrorFolder) && Directory.Exists(wanted))
        {
            S.PubMirrorFolder = wanted; Save();
            Task.Run(() => { var m = Publisher.Mirror(); if (m != null) Notify("사본 폴더", m); });
        }
        if (S.LastVersion != AppInfo.Version)
        {
            Log.Act($"{AppInfo.Name} {AppInfo.VersionLabel} 시작" + (string.IsNullOrEmpty(S.LastVersion) ? "" : $" (이전 v{S.LastVersion} 에서 업데이트)"));
            if (!string.IsNullOrEmpty(S.LastVersion)) Publisher.OnVersionChanged(S.LastVersion);
            if (!string.IsNullOrEmpty(S.LastVersion) && S.CleanOldVersions)
                Task.Run(async () =>
                {
                    await Task.Delay(45000); // 새 버전이 잘 켜진 걸 확인한 뒤
                    var removed = OldVersionCleaner.Run(S);
                    if (removed.Count > 0)
                        Notify("예전 버전 정리", $"예전 버전 파일 {removed.Count}개를 휴지통으로 보냈습니다: {string.Join(", ", removed.Take(4))}{(removed.Count > 4 ? " …" : "")}");
                });
            if (!string.IsNullOrEmpty(S.LastVersion))
            {
                var sum = ChangeNotes.Summary(ChangeNotes.Since(S.LastVersion), 3);
                Notify("업데이트 완료", $"v{S.LastVersion} → {AppInfo.VersionLabel}" + (sum.Length > 0 ? "\n" + sum : "") + "\n(눌러서 바뀐 내용 보기)", false, "whatsnew");
                if (S.ShowWhatsNew) S.PendingWhatsNew = S.LastVersion;
                S.LastUpdatedFrom = S.LastVersion;
            }
            S.LastVersion = AppInfo.Version; Save();
        }
        foreach (var n in _startupNotes) Notify("자동 업데이트", n);
        if (S.WeatherEnabled) Weather.Start();
        if (Store.Restored != null)
            Notify("설정 복구", $"설정 파일에 문제가 있어서 백업({Store.Restored})에서 되살렸습니다. 이전 설정 그대로 씁니다.", true, "settings");
        Task.Run(() => { try { Log.Cleanup(); } catch { } }); // 오래된 기록 정리는 뒤에서
        // 지난 업데이트 파일 정리 (새 exe 사본이 쌓이지 않게)
        Task.Run(() =>
        {
            foreach (var d in new[] { Path.Combine(AppInfo.DataDir, "update"), Path.Combine(Path.GetTempPath(), "pccare_from_zip") })
                try { if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d)) try { File.Delete(f); } catch { } } catch { }
            try { var c = Path.Combine(Path.GetTempPath(), "PcCare_cleanup.exe"); if (File.Exists(c)) File.Delete(c); } catch { }
        });
    }

    void H_ApplyAdsQuiet()
    {
        try { Tweaks.ApplyAds(); S.LastAdReapply = DateTime.Now; Save(); } catch (Exception ex) { Log.Error("광고 설정", ex); }
    }

    public void Shutdown()
    {
        try
        {
            _monitorTimer?.Stop();
            Planner.Stop(); CalSync.Stop(); Mail.Stop(); Planner.Save(); try { if (PlanSync.Enabled) PlanSync.SyncNow(); } catch { } PlanSync.Stop(); CalDav.Stop(); Watch.Stop();
            AutoCare.Stop(); Game.Stop(); Work.Stop(); AdGuard.Stop(); Usage.Stop(); Updater.Stop(); Publisher.StopWatch();
            if (Game.Boosted) Task.Run(() => Game.UnboostAsync()).Wait(5000);
            Save();
        }
        catch (Exception ex) { Log.Error("종료", ex); }
    }

    public void Save() => Store.Save();

    readonly List<string> _held = new();
    readonly List<string> _startupNotes = new();

    /// <summary>게임 중 미뤄둔 알림 꺼내기</summary>
    public List<string> TakeHeldNotifications()
    {
        lock (_held) { var l = _held.ToList(); _held.Clear(); return l; }
    }

    public void Notify(string title, string msg, bool warn = false, string page = null, bool force = false)
    {
        Log.Info($"알림: {title} - {msg}");
        // 종류별로 켜고 끄기 (꺼 둔 종류도 '알림 모아보기'에는 남김)
        var kind = NotifyCenter.Classify(title, page);
        bool allowed = Notices?.Allowed(kind) ?? true;
        bool hold = !force && Game.Boosted && S.Game.QuietNotifications;
        Notices?.Record(kind, title, msg, warn, page, allowed && !hold);
        if (!allowed) return;
        if (hold)
        {
            lock (_held) _held.Add(title);   // 게임 방해 금지: 끝나면 한 번에 보여줌
            return;
        }
        if (Ui == null) return;
        Ui.Post(_ => Notification?.Invoke(title, msg, warn, page), null);
    }

    /// <summary>게임 중이거나 무거운 작업 중: PC Care 는 뒤에서 하던 일(정리·동기화·측정·업데이트)을 쉬고 효율 모드로</summary>
    /// <summary>게임 중에도 움직이는 화면(다른 모니터의 위젯 등)이 있는지</summary>
    public Func<bool> LiveUi { get; set; }

    public bool QuietNow => Game.Boosted || (Work?.Active ?? false);

    /// <summary>게임 부스트·작업 모드가 켜지거나 꺼질 때 (PC Care 자신을 가볍게 · 광고 창 감시 쉬기)</summary>
    public void QuietChanged()
    {
        void Apply()
        {
            bool q = QuietNow;
            LowImpact.SetQuiet(q);
            if (Game.Boosted) LowImpact.TrimSelf(); // 게임 시작: PC Care 가 쓰던 메모리를 게임에 돌려줌
            if (Game.Boosted && S.AdPopupGuard) AdGuard.Stop();               // 게임 중: 창이 뜰 때마다 받는 신호도 끊음
            else if (!Game.Boosted && S.AdPopupGuard && S.AdChoice != "allow") AdGuard.Start();
            if (Game.Boosted) AdPick.Stop(); else AdPick.Start(); // 게임 중엔 마우스 감시도 끔
            StatusChanged?.Invoke();
        }
        if (Ui != null) Ui.Post(_ => Apply(), null); else Apply();
    }

    public void RaiseStatus()
    {
        if (Ui == null) return;
        Ui.Post(_ => StatusChanged?.Invoke(), null);
    }

    public void Navigate(string pageId) => Ui?.Post(_ => NavigateRequested?.Invoke(pageId), null);
    public void Restart() => LifecycleRequested?.Invoke("restart");
    public void RestartAsAdmin() => LifecycleRequested?.Invoke("restart-admin");
    public void Exit() => LifecycleRequested?.Invoke("exit");

    /// <summary>설정 초기화. undoTweaks=true 면 앱이 바꾼 Windows 설정도 원래대로</summary>
    public void ResetAll(bool undoTweaks)
    {
        if (undoTweaks) Tweaks.UndoAll();
        if (Game.Boosted) Task.Run(() => Game.UnboostAsync()).Wait(5000);
        SettingsStore.ResetFiles();
        Store.Load();
        Log.Act("설정 초기화" + (undoTweaks ? " (Windows 설정 원래대로)" : ""));
        LifecycleRequested?.Invoke("restart-noreset");
    }

    /// <summary>실행 중인 기능 목록 (화면/위젯 표시용)</summary>
    public List<(string name, bool on, string detail)> RunningFeatures()
    {
        var list = new List<(string, bool, string)>
        {
            ("자동 정리", S.AutoCleanEnabled && !SafeMode, SafeMode ? "안전 모드" : AutoCare.Status),
            ("게임 부스트", Game.Boosted, Game.Status),
            ("작업 모드", Work.Active, Work.Status),
            ("광고 차단", S.AdChoice == "block" || AdGuard.Active,
                S.AdChoice == "block" ? $"Windows 광고 차단 · 팝업 {AdGuard.BlockedCount}개 숨김" + (Game.Boosted && S.AdPopupGuard ? " · 게임 중 감시 쉼" : "") : AdGuard.Active ? "팝업 감시 중" : "꺼짐"),
            ("예약 백업", S.Backup.Scheduled || Backup.Running,
                Backup.Running ? "백업 중..." : S.Backup.Scheduled ? $"{S.Backup.IntervalHours}시간마다 · 마지막 {(S.Backup.LastBackup == default ? "없음" : S.Backup.LastBackup.ToString("MM-dd HH:mm"))}" : "꺼짐"),
            ("설정 보호", S.ProtectedTweaks.Count > 0 || S.ProtectedProcesses.Count > 0,
                $"잠근 설정 {S.ProtectedTweaks.Count}개 · 보호 프로그램 {S.ProtectedProcesses.Count}개"),
        };
        foreach (var p in Features.Plugins.Where(p => p.Enabled && p.Error == null))
            list.Add(("추가 기능: " + p.Title, true, p.Kind));
        return list;
    }

    /// <summary>만든 사람 PC 인지: 서명 비밀 열쇠가 있거나 Ctrl+Shift+F12 로 직접 연 경우만. 배포 받은 PC 는 false</summary>
    public bool IsPublisher => UpdateSign.HasPrivateKey || S.PublisherUnlocked;

    /// <summary>바로 실행 버튼 실행 (사용 기록 남김, 아래 상태줄에 진행 표시)</summary>
    public async Task<string> RunAction(QuickAction a)
    {
        Usage.RecordAction(a.Id);
        using var t = BeginTask(a.Title);
        try { var r = await a.Run(); t.Result = r; return r; }
        catch (Exception ex) { Log.Error("버튼 " + a.Id, ex); t.Result = "실패: " + ex.Message; return $"{a.Title} 실패: {ex.Message}"; }
    }

    // ---------------- 진행 중인 작업 (아래 상태줄 안내) ----------------
    public sealed class WorkItem : IDisposable
    {
        internal AppHost Host;
        public string Name { get; init; }
        public DateTime Start { get; } = DateTime.Now;
        /// <summary>끝났을 때 상태줄에 잠깐 보여줄 결과</summary>
        public string Result { get; set; }
        string _progress;
        /// <summary>진행 글. "37%" 처럼 % 로 끝나면 진행률(Percent)도 같이 바뀜</summary>
        public string Progress
        {
            get => _progress;
            set
            {
                _progress = value;
                var m = value == null ? null : System.Text.RegularExpressions.Regex.Match(value, @"(\d{1,3})\s*%");
                if (m != null && m.Success && int.TryParse(m.Groups[1].Value, out var p)) Percent = Math.Clamp(p, 0, 100);
            }
        }
        /// <summary>진행률 0~100. -1 이면 알 수 없음 (배터리 안에서 빛이 왔다 갔다)</summary>
        public int Percent { get; set; } = -1;
        public void Dispose() => Host.EndTask(this);
    }

    readonly List<WorkItem> _work = new();
    public (string text, DateTime until) LastDone { get; private set; }

    /// <summary>오래 걸리는 작업 시작 알림. using 으로 감싸면 끝날 때 자동으로 빠짐</summary>
    public WorkItem BeginTask(string name)
    {
        var w = new WorkItem { Host = this, Name = name.Replace(" ...", "").Trim() };
        lock (_work) _work.Add(w);
        Log.Info("작업 시작: " + w.Name);
        RaiseStatus();
        return w;
    }

    void EndTask(WorkItem w)
    {
        bool removed;
        lock (_work) removed = _work.Remove(w);
        if (!removed) return;
        var took = DateTime.Now - w.Start;
        var res = string.IsNullOrWhiteSpace(w.Result) ? "완료" : w.Result.Split('\n')[0];
        if (res.Length > 90) res = res[..90] + "...";
        LastDone = ($"✔ {w.Name} 끝 ({(took.TotalMinutes >= 1 ? $"{(int)took.TotalMinutes}분 {took.Seconds}초" : $"{Math.Max(1, (int)took.TotalSeconds)}초")}) · {res}", DateTime.Now.AddSeconds(8));
        RaiseStatus();
    }

    public List<WorkItem> RunningWork { get { lock (_work) return _work.ToList(); } }

    /// <summary>지금 진행 중인 (가장 최근에 시작한) 작업의 진행률·진행 글 바꾸기</summary>
    public void SetProgress(int percent, string text = null)
    {
        WorkItem w;
        lock (_work) w = _work.LastOrDefault();
        if (w == null) return;
        w.Percent = Math.Clamp(percent, 0, 100);
        if (text != null) w.Progress = text.Replace("%", "％"); // 글 안의 % 가 진행률을 덮어쓰지 않게
        RaiseStatus();
    }

    // ---------------- 바로 가기 실행 ----------------
    public string Launch(LaunchItem item)
    {
        Usage.RecordLaunch(item.Id);
        bool ok;
        if (item.Kind == "folder")
        {
            ok = Directory.Exists(item.Target) ? Shell.Open("explorer.exe", $"\"{item.Target}\"") : false;
        }
        else
        {
            string wd = null;
            if (File.Exists(item.Target)) wd = Path.GetDirectoryName(item.Target);
            ok = Shell.Open(item.Target, item.Args, wd);
        }
        Log.Info($"실행: {item.Name} ({item.Target}) -> {ok}");
        return ok ? $"{item.Name} 실행" : $"{item.Name} 을(를) 열 수 없습니다. 경로를 확인하세요.";
    }

    public void AddLauncher(LaunchItem item)
    {
        if (S.Launchers.Any(l => l.Target.Equals(item.Target, StringComparison.OrdinalIgnoreCase) && l.Args == item.Args)) return;
        S.Launchers.Add(item);
        Save();
        LaunchersChanged?.Invoke();
    }

    public void LaunchersUpdated() { Save(); LaunchersChanged?.Invoke(); }

    /// <summary>파일/폴더/바로가기/URL 경로로 바로 가기 항목 만들기</summary>
    public static LaunchItem ItemFromPath(string path, string kind = null)
    {
        var item = new LaunchItem { Target = path };
        if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            item.Kind = "web";
            try { item.Name = new Uri(path).Host.Replace("www.", ""); } catch { item.Name = path; }
        }
        else if (Directory.Exists(path))
        {
            item.Kind = "folder";
            item.Name = new DirectoryInfo(path).Name;
        }
        else
        {
            item.Kind = kind ?? "app";
            item.Name = Path.GetFileNameWithoutExtension(path);
            if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var url = File.ReadAllLines(path).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase));
                    if (url != null)
                    {
                        item.Target = url[4..];
                        if (item.Target.StartsWith("steam://") || item.Target.StartsWith("com.epicgames")) item.Kind = "game";
                        else if (item.Target.StartsWith("http")) item.Kind = "web";
                    }
                }
                catch { }
            }
        }
        return item;
    }

    // ---------------- 원클릭 최적화 ----------------
    public async Task<string> OneClickAsync(Action<string> progress = null)
    {
        var lines = new List<string>();
        progress?.Invoke("메모리 정리 중...");
        SetProgress(5, "메모리 정리");
        lines.Add("• " + await Memory.CleanAsync(SysInfo.IsAdmin));
        SetProgress(30, "쓸모없는 파일 정리");
        progress?.Invoke("쓸모없는 파일 정리 중...");
        lines.Add("• " + await Disk.QuickCleanAsync());
        progress?.Invoke("Windows 설정 점검 중...");
        SetProgress(80, "Windows 설정 점검");
        int n = await Task.Run(() => Tweaks.ApplyRecommended());
        lines.Add($"• 권장 설정 {n}개 적용 (잠근 설정·직접 바꾼 설정은 그대로)");
        if (S.AdChoice == "block")
        {
            int a = await Task.Run(() => Tweaks.ApplyAds());
            lines.Add($"• 광고 설정 {a}개 추가로 끔");
        }
        Log.Act("원클릭 최적화 완료");
        RaiseStatus();
        return string.Join("\n", lines);
    }

    // ---------------- 기본 바로 실행 버튼 ----------------
    void RegisterActions()
    {
        void A(string id, string title, string glyph, Func<Task<string>> run) =>
            Features.AddAction(new QuickAction { Id = id, Title = title, Glyph = glyph, Run = run });

        A("opt.oneclick", "원클릭 최적화", "", () => OneClickAsync());
        A("mem.clean", "메모리 정리", "", () => Memory.CleanAsync(false));
        A("mem.deep", "메모리 깊은 정리", "", () => Memory.CleanAsync(true));
        A("disk.quick", "임시파일 정리", "", () => Disk.QuickCleanAsync());
        A("game.toggle", "게임 부스트", "", () => Game.ToggleManualAsync());
        A("work.toggle", "작업 모드", "\uE945", () => Task.FromResult(Work.Toggle()));
        A("backup.now", "지금 백업", "", () => Backup.RunAsync());
        A("sys.explorer", "탐색기 재시작", "", RepairService.RestartExplorerAsync);
        A("wifi.reconnect", "와이파이 다시 연결", "\uE701", () => Wifi.ReconnectAsync(null));
        A("wifi.speed", "인터넷 속도 측정", "\uEC4A", async () =>
        {
            using var t = BeginTask("인터넷 속도 측정");
            var r = await Wifi.SpeedTestAsync(null, CancellationToken.None);
            return t.Result = $"내려받기 {r.Down:0.0} · 올리기 {Math.Max(0, r.Up):0.0} Mbps · 핑 {(r.PingNet < 0 ? "-" : r.PingNet.ToString("0"))}ms";
        });
        A("planner.open", "일정·메모", "\uE787", async () => { Navigate("planner"); await Task.CompletedTask; return "일정·메모 화면을 열었습니다"; });
        A("net.dns", "DNS 비우기", "", async () => { await Shell.Run("ipconfig.exe", "/flushdns"); return "DNS 캐시를 비웠습니다"; });
        A("ads.block", "앞 창 광고 등록", "", () => Task.FromResult(AdGuard.BlockForeground()));
        A("diag.scan", "느려짐 진단", "", async () => { Navigate("diagnose"); await Task.CompletedTask; return "진단 화면을 열었습니다"; });
        A("spec.scan", "사양 검사", "", async () => { Navigate("spec"); await Task.CompletedTask; return "사양 화면을 열었습니다"; });
        A("sys.taskmgr", "작업 관리자", "", () => Task.FromResult(Shell.Open("taskmgr.exe") ? "작업 관리자 열림" : "열기 실패"));
    }
}
