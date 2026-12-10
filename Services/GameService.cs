using System.Text.Json;
using System.Text.RegularExpressions;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>게임 부스트: 게임 감지 → 전원 고성능, 메모리 정리, 우선순위, 지정 앱 닫기. 게임 끝나면 원래대로</summary>
public sealed class GameService
{
    readonly AppHost H;
    System.Threading.Timer _timer;
    readonly Dictionary<int, string> _pathCache = new();
    Guid? _prevPlan;
    bool _manual;
    DateTime _boostStart;
    int _busy;

    public bool Boosted { get; private set; }
    /// <summary>게임 중 다른 프로그램 살펴보기</summary>
    public GameWatch Others { get; private set; }
    /// <summary>게임 창이 있는 모니터 (듀얼 모니터에서 다른 모니터의 위젯은 계속 움직이게)</summary>
    public string GameScreen { get; private set; }

    void NoteGameScreen(int pid)
    {
        try
        {
            var hwnd = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(hwnd, out var fp);
            if (hwnd != IntPtr.Zero && (pid <= 0 || fp == pid)) GameScreen = Screen.FromHandle(hwnd).DeviceName;
            else GameScreen ??= Screen.PrimaryScreen?.DeviceName;
        }
        catch { }
    }

    /// <summary>
    /// 게임 중 이 화면(위젯·달력·창)을 멈출지. 설정: auto = 게임과 같은 모니터만 멈춤(다른 모니터는 계속), always = 계속 움직임, never = 모두 멈춤
    /// </summary>
    public bool ShouldPause(Control c)
    {
        if (!Boosted) return false;
        var mode = H.S.Game.LiveOtherScreens;
        if (mode == "always") return false;
        if (mode == "never" || c == null || c.IsDisposed) return true;
        try { return GameScreen == null || Screen.FromControl(c).DeviceName == GameScreen; } catch { return true; }
    }
    public int ActiveGamePid { get; private set; } = -1;
    public string ActiveGameName { get; private set; } = "";

    static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "UnrealCEFSubProcess",
        "CrashReportClient", "UnityCrashHandler64", "RiotClientServices", "RiotClientUx", "Battle.net", "Agent",
        "EADesktop", "EABackgroundService", "upc", "UbisoftConnect", "GalaxyClient", "nexon_runtime", "NexonPlug",
        "vgc", "vgtray", "BEService", "EasyAntiCheat", "EasyAntiCheat_EOS", "xigncode", "PcCare"
    };

    /// <summary>
    /// 전체 화면이어도 게임이 아닌 것: 화면 캡처·녹화·방송, 동영상·사진 보기, 웹 브라우저(전체 화면 동영상), 발표·원격·화상 회의, Windows 화면
    /// (예전에는 캡처 도구로 녹화하면 게임으로 잘못 알고 게임 부스트를 켜서 다른 프로그램이 느려졌음)
    /// </summary>
    /// <summary>게임이 아닌 것 (캡처·녹화·화면 공유 도구, 런처 등): 목록에 있어도 게임으로 보지 않음</summary>
    public static bool IsNotGame(string name) => !string.IsNullOrEmpty(name) && (NotFullscreenGames.Contains(name) || Launchers.Contains(name));
    static readonly HashSet<string> NotFullscreenGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "SnippingTool", "ScreenClippingHost", "ScreenSketch", "ShareX", "Greenshot", "Lightshot", "obs64", "obs32", "obs",
        "Bandicam", "bdcam", "XboxGameBar", "GameBar", "GameBarFTServer", "ApplicationFrameHost", "Photos", "Microsoft.Photos", "Video.UI",
        "PotPlayerMini64", "PotPlayerMini", "PotPlayer", "vlc", "mpc-hc64", "mpc-hc", "mpc-be64", "KMPlayer", "KMPlayer64X", "GOM", "GOMPlayer", "Netflix",
        "msedge", "chrome", "whale", "firefox", "opera", "brave", "POWERPNT", "mstsc", "msrdc", "Zoom", "Teams", "ms-teams", "KakaoTalk", "Discord",
        "LockApp", "TextInputHost", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "explorer", "Taskmgr", "mspaint", "Magnify"
    };

    static readonly string[] GameDirHints =
    {
        @"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\Battle.net\", @"\EA Games\",
        @"\Ubisoft Game Launcher\games\", @"\GOG Galaxy\Games\", @"\XboxGames\", @"\Nexon\", @"\NEXON\", @"\Smilegate\", @"\Pearl Abyss\"
    };

    public GameService(AppHost h) { H = h; Others = new GameWatch(h); }

    public void Start() => _timer = new System.Threading.Timer(_ => Tick(), null, 5000, 5000);
    public void Stop() { _timer?.Dispose(); _timer = null; }

    public string Status => Boosted
        ? $"켜짐 ({(string.IsNullOrEmpty(ActiveGameName) ? "수동" : ActiveGameName)})"
        : H.S.Game.AutoDetect ? "대기 (게임 자동 감지)" : "꺼짐";

    void Tick()
    {
        if (_manual || !H.S.Game.AutoDetect) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            // 전체 화면으로 감지한 게임은 창을 잠깐 내려도(Alt+Tab) 프로그램이 꺼질 때까지 유지
            if (Boosted && _fromFullscreen)
            {
                if (!Alive(ActiveGamePid)) _ = UnboostAsync();
                return;
            }
            // 게임은 보통 맨 앞 창: 맨 앞 프로그램만 먼저 보고, 전체 프로그램 훑기는 30초에 한 번 (CPU 덜 씀)
            var game = ForegroundGame();
            if (game == null && (DateTime.Now - _lastFullScan).TotalSeconds >= 30)
            {
                _lastFullScan = DateTime.Now;
                game = FindRunningGame();
            }
            bool fullscreen = false;
            if (game == null && H.S.Game.DetectFullscreen)
            {
                var fs = FullscreenApp();
                if (fs != null && fs.Value.pid == _fsCandidate) { _fsCount++; }
                else { _fsCandidate = fs?.pid ?? -1; _fsCount = fs != null ? 1 : 0; }
                if (fs != null && _fsCount >= 2) { game = fs; fullscreen = true; } // 10초 이상 전체 화면이면 게임으로 봄
            }
            if (game != null && !Boosted) { _fromFullscreen = fullscreen; _ = BoostAsync(game.Value.pid, game.Value.name); }
            else if (game == null && Boosted)
            {
                // 게임 창을 잠깐 내려도(Alt+Tab) 게임이 살아 있으면 유지
                if (!Alive(ActiveGamePid)) _ = UnboostAsync();
            }
            else if (game != null) { ActiveGamePid = game.Value.pid; NoteGameScreen(game.Value.pid); } // 게임 창을 다른 모니터로 옮기면 따라감
        }
        catch (Exception ex) { Log.Error("게임 감지", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    int _fsCandidate = -1, _fsCount;
    DateTime _lastFullScan = DateTime.MinValue;

    /// <summary>맨 앞 창의 프로그램이 등록된 게임·게임 폴더면 그 게임</summary>
    (int pid, string name)? ForegroundGame()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(hwnd, out var upid);
        int pid = (int)upid;
        if (pid <= 4 || pid == Environment.ProcessId) return null;
        string name;
        try { using var p = Process.GetProcessById(pid); name = p.ProcessName; } catch { return null; }
        if (Launchers.Contains(name)) return null;
        var exes = new HashSet<string>(H.S.Game.GameExes.Select(x => Path.GetFileNameWithoutExtension(x)), StringComparer.OrdinalIgnoreCase);
        var dirs = new List<string>();
        foreach (var l in H.S.Launchers.Where(l => l.Kind == "game"))
        {
            if (!string.IsNullOrEmpty(l.GameDir)) dirs.Add(l.GameDir.TrimEnd('\\') + "\\");
            if (l.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exes.Add(Path.GetFileNameWithoutExtension(l.Target));
        }
        if (IsNotGame(name)) return null;
        if (exes.Contains(name)) return (pid, name);
        if (!_pathCache.TryGetValue(pid, out var path)) { path = Native.ProcessPath(pid) ?? ""; _pathCache[pid] = path; }
        if (path.Length > 0 && (dirs.Any(d => path.StartsWith(d, StringComparison.OrdinalIgnoreCase)) || GameDirHints.Any(h => path.Contains(h, StringComparison.OrdinalIgnoreCase))))
            return (pid, name);
        return null;
    }
    bool _fromFullscreen;
    readonly Dictionary<int, ProcessPriorityClass> _lowered = new();

    static bool Alive(int pid)
    {
        if (pid <= 0) return false;
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch { return false; }
    }

    /// <summary>지금 앞에 있는 창이 모니터 전체를 덮으면 (브라우저·동영상·바탕화면 제외)</summary>
    (int pid, string name)? FullscreenApp()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var r)) return null;
        var cls = Native.ClassOf(hwnd);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow") return null;
        var scr = Screen.FromHandle(hwnd).Bounds;
        if (r.Left > scr.Left || r.Top > scr.Top || r.Right < scr.Right || r.Bottom < scr.Bottom) return null;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return null;
        string name;
        try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { return null; }
        if (Launchers.Contains(name) || NotFullscreenGames.Contains(name) || H.S.Game.FullscreenExclude.Contains(name, StringComparer.OrdinalIgnoreCase)) return null;
        return ((int)pid, name);
    }

    /// <summary>게임 중 백그라운드 프로그램 우선순위 낮추기 (원래 값 기록)</summary>
    /// <summary>게임 중에 새로 켜진 백그라운드 프로그램도 낮춤</summary>
    public void ReapplyBackground() { if (Boosted && H.S.Game.LowerBackground) LowerBackground(); }

    int LowerBackground()
    {
        lock (_lowered) return LowerBackgroundCore();
    }

    int LowerBackgroundCore()
    {
        int n = 0;
        foreach (var name in H.S.Game.BackgroundApps)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    try
                    {
                        if (p.Id == ActiveGamePid || _lowered.ContainsKey(p.Id)) continue;
                        var old = p.PriorityClass;
                        if (old is ProcessPriorityClass.Idle or ProcessPriorityClass.BelowNormal) continue;
                        p.PriorityClass = ProcessPriorityClass.BelowNormal;
                        _lowered[p.Id] = old;
                        n++;
                    }
                    catch { }
                }
            }
        }
        return n;
    }

    void RestoreBackground()
    {
        lock (_lowered)
        {
            foreach (var (pid, prio) in _lowered)
            {
                try { using var p = Process.GetProcessById(pid); p.PriorityClass = prio; } catch { }
            }
            _lowered.Clear();
        }
    }

    (int pid, string name)? FindRunningGame()
    {
        var exes = new HashSet<string>(H.S.Game.GameExes.Select(x => Path.GetFileNameWithoutExtension(x)), StringComparer.OrdinalIgnoreCase);
        var dirs = new List<string>();
        foreach (var l in H.S.Launchers.Where(l => l.Kind == "game"))
        {
            if (!string.IsNullOrEmpty(l.GameDir)) dirs.Add(l.GameDir.TrimEnd('\\') + "\\");
            if (l.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exes.Add(Path.GetFileNameWithoutExtension(l.Target));
        }
        var alive = new HashSet<int>();
        (int, string)? found = null;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                alive.Add(p.Id);
                if (found != null || p.Id <= 4 || p.SessionId == 0 || Launchers.Contains(p.ProcessName)) continue;
                if (IsNotGame(p.ProcessName)) continue;
                if (exes.Contains(p.ProcessName)) { found = (p.Id, p.ProcessName); continue; }
                if (!_pathCache.TryGetValue(p.Id, out var path))
                {
                    path = Native.ProcessPath(p.Id) ?? "";
                    _pathCache[p.Id] = path;
                }
                if (path.Length == 0) continue;
                if (dirs.Any(d => path.StartsWith(d, StringComparison.OrdinalIgnoreCase)) ||
                    GameDirHints.Any(h => path.Contains(h, StringComparison.OrdinalIgnoreCase)))
                    found = (p.Id, p.ProcessName);
            }
        }
        foreach (var dead in _pathCache.Keys.Where(k => !alive.Contains(k)).ToList()) _pathCache.Remove(dead);
        return found;
    }

    public async Task<string> ToggleManualAsync()
    {
        if (Boosted) { _manual = false; return await UnboostAsync(); }
        _manual = true;
        return await BoostAsync(-1, "");
    }

    public async Task<string> BoostAsync(int pid, string name)
    {
        if (Boosted) return "이미 게임 부스트 중";
        Boosted = true; ActiveGamePid = pid; ActiveGameName = name; _boostStart = DateTime.Now;
        H.Watch?.GameStarted();
        NoteGameScreen(pid);
        if (H.S.GpuAutoPrefGames && pid > 0)
            try { using var gp = Process.GetProcessById(pid); var path = gp.MainModule?.FileName; if (path != null && H.Gpu.EnsureHighPerf(path)) Log.Act($"'{name}' 을(를) 고성능 그래픽카드로 지정 (다음 실행부터)"); } catch { }
        Others.Begin(pid, name);
        H.QuietChanged();
        H.RaiseStatus();
        var g = H.S.Game;
        var done = new List<string>();
        try
        {
            if (g.SwitchPowerPlan)
            {
                _prevPlan = await PowerPlan.ActiveAsync();
                var hp = await PowerPlan.EnsureHighPerfAsync();
                if (hp != null && hp != _prevPlan && await PowerPlan.SetAsync(hp.Value)) done.Add("전원 고성능");
            }
            if (g.CloseListedApps && g.CloseApps.Count > 0)
            {
                int closed = 0;
                foreach (var app in g.CloseApps)
                {
                    foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(app)))
                        using (p) { try { p.CloseMainWindow(); if (!p.WaitForExit(3000)) p.Kill(); closed++; } catch { } }
                }
                if (closed > 0) done.Add($"앱 {closed}개 닫음");
            }
            if (g.CleanMemory)
            {
                // 예전: 모든 프로그램을 비우고 Windows 캐시까지 통째로 비움 → 게임이 방금 읽은 데이터까지 버려져 오히려 끊김
                var r = g.LightClean ? await H.Memory.LightCleanAsync() : await H.Memory.CleanAsync(deep: SysInfo.IsAdmin, auto: true);
                done.Add(r.StartsWith("메모리가 넉넉") ? "메모리 넉넉 (정리 안 함)" : "메모리 가볍게 정리");
            }
            if (g.RaisePriority && pid > 0)
            {
                try { using var p = Process.GetProcessById(pid); p.PriorityClass = ProcessPriorityClass.AboveNormal; done.Add("게임 우선순위 높임"); } catch { }
            }
            if (g.LowerBackground)
            {
                int low = LowerBackground();
                if (low > 0) done.Add($"백그라운드 {low}개 우선순위 낮춤");
            }
            if (g.HideWidgetInGame) H.Ui?.Post(_ => UI.WidgetForm.SetGameHidden(true), null);
            if (g.QuietNotifications) done.Add("알림 모아두기");
            var msg = $"게임 부스트 켜짐{(name.Length > 0 ? $" - {name}" : "")}: {string.Join(", ", done)}";
            Log.Act(msg);
            H.Notify("게임 부스트", msg); // 게임 위에 알림을 띄우지 않음 (알림 모아보기에만 남고, 끝날 때 요약)
            return msg;
        }
        catch (Exception ex) { Log.Error("게임 부스트", ex); return "게임 부스트 일부 실패: " + ex.Message; }
        finally { H.RaiseStatus(); }
    }

    public async Task<string> UnboostAsync()
    {
        if (!Boosted) return "게임 부스트가 꺼져 있습니다";
        try
        {
            if (_prevPlan != null) await PowerPlan.SetAsync(_prevPlan.Value);
            _prevPlan = null;
        }
        catch { }
        RestoreBackground();
        var played = DateTime.Now - _boostStart;
        string game = ActiveGameName;
        if (!string.IsNullOrEmpty(game)) H.Usage?.RecordGame(game, played.TotalMinutes);
        Boosted = false; ActiveGamePid = -1; ActiveGameName = ""; _fromFullscreen = false; _fsCount = 0; _fsCandidate = -1; GameScreen = null;
        H.QuietChanged();
        H.Ui?.Post(_ => UI.WidgetForm.SetGameHidden(false), null);
        Log.Act("게임 부스트 꺼짐 (전원·우선순위·위젯 원래대로)");
        // 게임 중 모아둔 알림을 한 번에
        var held = H.TakeHeldNotifications();
        string playedText = played.TotalHours >= 1 ? $"{(int)played.TotalHours}시간 {played.Minutes}분" : $"{Math.Max(1, played.Minutes)}분";
        var summary = $"{(string.IsNullOrEmpty(game) ? "게임" : game)} {playedText} · 전원·우선순위·위젯을 원래대로 돌렸습니다."
                      + (H.Watch?.GameMaxText() is { Length: > 0 } tmax ? "\n" + tmax : "")
                      + (Others?.End() is GameReport rep ? "\n" + GameWatch.Short(rep) : "")
                      + (held.Count > 0 ? $"\n게임 중 미뤄둔 알림 {held.Count}개: " + string.Join(" / ", held.Take(3)) : "");
        H.Notify("게임 끝 · 원래대로", summary, force: true);
        H.RaiseStatus();
        return "게임 부스트를 끄고 원래 상태로 돌렸습니다";
    }

    // ------------------ 설치된 게임 찾기 ------------------
    public static List<LaunchItem> ScanInstalledGames()
    {
        var list = new List<LaunchItem>();
        try { list.AddRange(ScanSteam()); } catch (Exception ex) { Log.Warn("Steam 검색: " + ex.Message); }
        try { list.AddRange(ScanEpic()); } catch (Exception ex) { Log.Warn("Epic 검색: " + ex.Message); }
        try
        {
            var known = new HashSet<string>(list.Select(x => (x.GameDir ?? "").TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
            foreach (var g in ScanUninstall())
                if (!known.Contains((g.GameDir ?? "").TrimEnd('\\')) && list.All(x => !x.Name.Equals(g.Name, StringComparison.OrdinalIgnoreCase)))
                    list.Add(g);
        }
        catch (Exception ex) { Log.Warn("설치 정보 검색: " + ex.Message); }
        Log.Act($"설치된 게임 찾기: {list.Count}개");
        return list.OrderBy(x => x.Name).ToList();
    }

    static readonly string[] GamePublishers =
    {
        "Riot Games", "Blizzard", "Nexon", "NEXON", "NCSOFT", "NCSoft", "Smilegate", "Pearl Abyss", "Kakao Games", "Netmarble",
        "KRAFTON", "Krafton", "Electronic Arts", "Ubisoft", "CD PROJEKT", "Rockstar Games", "Bandai Namco", "SEGA", "Square Enix",
        "CAPCOM", "Capcom", "miHoYo", "HoYoverse", "Cognosphere", "Wargaming", "Gravity", "WEBZEN", "Webzen", "NHN", "Neowiz", "NEOWIZ",
        "Com2uS", "Shift Up", "Mojang", "Microsoft Studios", "Xbox Game Studios", "Hoyoverse", "Garena", "Tencent", "Valve", "Bethesda"
    };

    static readonly string[] NotGames =
    {
        "Launcher", "launcher", "Battle.net", "Riot Client", "EA app", "Origin", "Ubisoft Connect", "Steam", "Epic Games", "Redistributable",
        "Runtime", "Anti-Cheat", "AntiCheat", "Vanguard", "Uninstall", "Update", "Driver", "SDK", "Overlay", "Plug", "넥슨플러그", "GameGuard"
    };

    /// <summary>Windows '설치된 앱' 정보에서 게임 찾기 (라이엇·배틀넷·넥슨 등)</summary>
    static IEnumerable<LaunchItem> ScanUninstall()
    {
        var roots = new (RegistryHive hive, RegistryView view)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64)
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view) in roots)
        {
            RegistryKey un;
            try { un = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"); } catch { continue; }
            if (un == null) continue;
            using (un)
            foreach (var sub in un.GetSubKeyNames())
            {
                LaunchItem item = null;
                try
                {
                    using var k = un.OpenSubKey(sub);
                    if (k == null) continue;
                    var name = (k.GetValue("DisplayName") as string ?? "").Trim();
                    var pub = k.GetValue("Publisher") as string ?? "";
                    var loc = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
                    var icon = (k.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim().Trim('"');
                    var unstr = k.GetValue("UninstallString") as string ?? "";
                    if (name.Length == 0 || k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (NotGames.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase))) continue;
                    bool byPub = GamePublishers.Any(p => pub.Contains(p, StringComparison.OrdinalIgnoreCase));
                    bool byDir = GameDirHints.Any(h => (loc + "\\").Contains(h, StringComparison.OrdinalIgnoreCase) || icon.Contains(h, StringComparison.OrdinalIgnoreCase));
                    if (!byPub && !byDir) continue;
                    if (!seen.Add(name)) continue;

                    // 라이엇 게임: 라이엇 클라이언트로 실행
                    var riot = System.Text.RegularExpressions.Regex.Match(unstr, "\"?([^\"]*RiotClientServices\\.exe)\"?.*--uninstall-product=(\\S+)(?:.*--uninstall-patchline=(\\S+))?");
                    if (riot.Success)
                    {
                        item = new LaunchItem
                        {
                            Name = name, Kind = "game", Target = riot.Groups[1].Value,
                            Args = $"--launch-product={riot.Groups[2].Value} --launch-patchline={(riot.Groups[3].Success ? riot.Groups[3].Value : "live")}",
                            GameDir = loc, IconPath = File.Exists(icon) ? icon : ""
                        };
                    }
                    else
                    {
                        string exe = icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon) && !icon.Contains("unins", StringComparison.OrdinalIgnoreCase) ? icon : FindMainExe(loc);
                        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) continue;
                        item = new LaunchItem { Name = name, Kind = "game", Target = exe, GameDir = string.IsNullOrEmpty(loc) ? Path.GetDirectoryName(exe) : loc, IconPath = exe };
                    }
                }
                catch { }
                if (item != null) yield return item;
            }
        }
    }

    static IEnumerable<LaunchItem> ScanSteam()
    {
        string steam = null;
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) steam = k?.GetValue("SteamPath") as string;
        if (string.IsNullOrEmpty(steam))
            using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(@"SOFTWARE\Valve\Steam"))
                steam = k?.GetValue("InstallPath") as string;
        if (string.IsNullOrEmpty(steam)) yield break;
        steam = steam.Replace('/', '\\');
        var libs = new List<string> { steam };
        var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        var skip = new HashSet<string> { "228980", "1070560", "1391110", "1628350", "1493710" }; // 재배포 패키지, 런타임
        foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
            {
                var t = File.ReadAllText(acf);
                string V(string key) { var m = Regex.Match(t, $"\"{key}\"\\s+\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : ""; }
                var id = V("appid"); var name = V("name"); var dir = V("installdir");
                if (id.Length == 0 || skip.Contains(id) || name.Contains("Redistributable") || name.Contains("Proton")) continue;
                var gameDir = Path.Combine(apps, "common", dir);
                yield return new LaunchItem
                {
                    Name = name, Kind = "game", Target = $"steam://rungameid/{id}", GameDir = gameDir,
                    IconPath = FindMainExe(gameDir)
                };
            }
        }
    }

    static IEnumerable<LaunchItem> ScanEpic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.GetFiles(dir, "*.item"))
        {
            JsonElement root;
            try { root = JsonDocument.Parse(File.ReadAllText(f)).RootElement; } catch { continue; }
            string S(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            var name = S("DisplayName"); var loc = S("InstallLocation"); var exe = S("LaunchExecutable");
            if (name.Length == 0 || loc.Length == 0) continue;
            var url = $"com.epicgames.launcher://apps/{S("CatalogNamespace")}%3A{S("CatalogItemId")}%3A{S("AppName")}?action=launch&silent=true";
            var exePath = exe.Length > 0 ? Path.Combine(loc, exe) : FindMainExe(loc);
            yield return new LaunchItem { Name = name, Kind = "game", Target = url, GameDir = loc, IconPath = exePath ?? "" };
        }
    }

    static string FindMainExe(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return "";
            return new DirectoryInfo(dir).GetFiles("*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !Regex.IsMatch(f.Name, "unins|crash|setup|redist|launcher|helper|report", RegexOptions.IgnoreCase))
                .OrderByDescending(f => f.Length).FirstOrDefault()?.FullName ?? "";
        }
        catch { return ""; }
    }
}
