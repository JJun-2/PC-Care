using System.Diagnostics;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 작업 모드: 영상 편집·3D·코딩 빌드처럼 CPU·메모리를 많이 쓰는 작업을 할 때.
/// - 켜지는 때: 등록한 작업 프로그램이 실행 중이거나, CPU 또는 메모리가 오래(30초 넘게) 85% 이상 (자동 감지를 켠 경우) · 또는 직접 켬
/// - 하는 일: PC Care 가 조용해짐(뒤에서 하던 정리·동기화·측정을 멈추고 효율 모드로), 맨 앞 작업 프로그램 우선순위 높임,
///   목록의 백그라운드 프로그램(OneDrive·업데이트 등) 우선순위 낮춤, 메모리 자동 정리는 바쁜 프로그램을 건드리지 않게
/// - 꺼지는 때: 작업 프로그램이 꺼지고 부하가 1분 넘게 60% 아래로 내려가면 (직접 켰으면 직접 끔). 바꾼 우선순위는 모두 원래대로
/// </summary>
public sealed class WorkModeService
{
    readonly AppHost H;
    System.Threading.Timer _timer;
    int _busy, _highTicks, _lowTicks;
    readonly Dictionary<int, ProcessPriorityClass> _changed = new();
    public bool Active { get; private set; }
    public bool Manual { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTime Since { get; private set; }
    public event Action Changed;

    public static readonly string[] DefaultApps =
    {
        "Adobe Premiere Pro", "AfterFX", "Photoshop", "Lightroom", "Illustrator", "Adobe Media Encoder", "Audition",
        "Resolve", "vegas", "vegas200", "vegas210", "Blender", "3dsmax", "maya", "Cinema 4D", "Houdini", "SketchUp", "Revit", "acad",
        "Unity", "UnrealEditor", "devenv", "studio64", "idea64", "rider64", "MATLAB", "HandBrake", "obs64", "FL64", "Ableton Live 12 Suite", "Cubase13", "Reaper",
        "Lightroom Classic", "CapCut", "VREW", "Vrew"
    };

    public WorkModeService(AppHost h) => H = h;

    public void Start() => _timer = new System.Threading.Timer(_ => Tick(), null, 15_000, 10_000);
    public void Stop() { _timer?.Dispose(); _timer = null; Exit(); }

    public string Status => Active ? $"켜짐 ({Reason})" : H.S.WorkAutoDetect ? "대기 (무거운 작업 자동 감지)" : "꺼짐";

    void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (H.Game.Boosted) return; // 게임 중에는 게임 부스트가 맡음
            if (Manual) { KeepForeground(); return; }
            if (!H.S.WorkAutoDetect) { if (Active) H.Ui?.Post(_ => Exit(), null); return; }
            var app = RunningWorkApp();
            var m = H.Monitor;
            bool heavy = m.Cpu >= 85 || m.MemLoad >= 85;
            _highTicks = heavy ? _highTicks + 1 : 0;
            _lowTicks = m.Cpu < 60 && m.MemLoad < 80 ? _lowTicks + 1 : 0;
            if (!Active && (app != null || _highTicks >= 3))
            {
                var why = app != null ? $"{app} 실행 중" : m.Cpu >= 85 ? $"CPU {m.Cpu:0}% 계속" : $"메모리 {m.MemLoad}% 계속";
                H.Ui?.Post(_ => Enter(why, false), null);
            }
            else if (Active && app == null && _lowTicks >= 6) H.Ui?.Post(_ => Exit(), null);
            else if (Active) KeepForeground();
        }
        catch (Exception ex) { Log.Warn("작업 모드: " + ex.Message); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>등록한 작업 프로그램 중 실행 중인 것</summary>
    string RunningWorkApp()
    {
        var names = new HashSet<string>(H.S.WorkApps.Select(x => Path.GetFileNameWithoutExtension(x)), StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0) return null;
        foreach (var p in Process.GetProcesses())
            using (p) { try { if (names.Contains(p.ProcessName)) return p.ProcessName; } catch { } }
        return null;
    }

    public string Toggle()
    {
        if (Active) { Manual = false; Exit(); return "작업 모드를 껐습니다 (바꾼 우선순위는 원래대로)"; }
        Enter("직접 켬", true);
        return "작업 모드를 켰습니다";
    }

    void Enter(string why, bool manual)
    {
        if (Active || H.Game.Boosted) return;
        Active = true; Manual = manual; Reason = why; Since = DateTime.Now;
        int low = 0;
        if (H.S.WorkLowerBackground)
            foreach (var name in H.S.Game.BackgroundApps)
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                    {
                        try
                        {
                            if (_changed.ContainsKey(p.Id)) continue;
                            var old = p.PriorityClass;
                            if (old is ProcessPriorityClass.Idle or ProcessPriorityClass.BelowNormal) continue;
                            p.PriorityClass = ProcessPriorityClass.BelowNormal; _changed[p.Id] = old; low++;
                        }
                        catch { }
                    }
        KeepForeground();
        if (H.S.WorkPowerPlan && SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline) _ = PowerUpAsync();
        H.QuietChanged();
        Log.Act($"작업 모드 켜짐 ({why}) · 백그라운드 {low}개 우선순위 낮춤");
        if (H.S.WorkNotify) H.Notify("작업 모드", $"무거운 작업 중이라 PC Care 를 조용히 했습니다 ({why}).\n뒤에서 하던 정리·동기화를 멈추고, 작업 프로그램에 CPU 를 먼저 줍니다." + (low > 0 ? $"\n백그라운드 프로그램 {low}개 우선순위를 낮췄습니다." : ""), false, "work");
        Changed?.Invoke();
    }

    Guid? _prevPlan;
    async Task PowerUpAsync()
    {
        try
        {
            var cur = await PowerPlan.ActiveAsync();
            var hp = await PowerPlan.EnsureHighPerfAsync();
            if (hp != null && hp != cur && await PowerPlan.SetAsync(hp.Value)) { _prevPlan = cur; Log.Act("작업 모드: 전원 고성능"); }
        }
        catch { }
    }

    int _fgPid = -1;
    /// <summary>맨 앞 작업 프로그램 우선순위를 '보통보다 높음'으로 (바뀌면 전 것은 원래대로)</summary>
    void KeepForeground()
    {
        if (!H.S.WorkBoostForeground) return;
        try
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var up);
            int pid = (int)up;
            if (pid <= 4 || pid == Environment.ProcessId || pid == _fgPid) return;
            using var p = Process.GetProcessById(pid);
            if (p.ProcessName is "explorer" or "dwm" or "ShellExperienceHost" or "SearchHost" or "StartMenuExperienceHost") return;
            RestoreOne(_fgPid);
            var old = p.PriorityClass;
            if (old != ProcessPriorityClass.Normal) { _fgPid = -1; return; } // 이미 바꿔 둔 것은 건드리지 않음
            p.PriorityClass = ProcessPriorityClass.AboveNormal;
            _changed[pid] = old; _fgPid = pid;
        }
        catch { }
    }

    void RestoreOne(int pid)
    {
        if (pid <= 0 || !_changed.TryGetValue(pid, out var old)) return;
        try { using var p = Process.GetProcessById(pid); p.PriorityClass = old; } catch { }
        _changed.Remove(pid);
    }

    void Exit()
    {
        if (!Active) return;
        foreach (var pid in _changed.Keys.ToList()) RestoreOne(pid);
        _fgPid = -1;
        if (_prevPlan is Guid pp && !H.Game.Boosted) { _ = PowerPlan.SetAsync(pp); _prevPlan = null; }
        var mins = (int)(DateTime.Now - Since).TotalMinutes;
        Active = false; Manual = false; _highTicks = _lowTicks = 0;
        H.QuietChanged();
        Log.Act($"작업 모드 꺼짐 ({mins}분) · 우선순위 원래대로");
        Changed?.Invoke();
    }
}
