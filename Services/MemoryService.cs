using PcCare.Core;

namespace PcCare.Services;

public sealed record ProcInfo(int Pid, string Name, double CpuPercent, long MemBytes, string Path);

/// <summary>메모리 정리 + 프로세스 정보</summary>
public sealed class MemoryService
{
    readonly AppHost H;
    public DateTime LastClean { get; private set; }
    public string LastResult { get; private set; } = "아직 정리하지 않음";
    int _running;

    static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
        "Memory Compression", "dwm", "audiodg", "fontdrvhost", "MsMpEng", "NisSrv", "SecurityHealthService"
    };

    public MemoryService(AppHost h) => H = h;

    /// <summary>
    /// 메모리 정리. deep = 대기 메모리까지 비움(관리자 필요).
    /// auto = 자동 정리일 때는 지금 쓰고 있는 프로그램(앞 창)과 게임은 건드리지 않음.
    /// </summary>
    public Task<string> CleanAsync(bool deep, bool auto = false) => Task.Run(() => Clean(deep, auto, false));

    /// <summary>
    /// 게임 시작·작업 중용 가벼운 정리: 메모리가 70% 넘을 때만, 쉬고 있는(CPU 를 안 쓰는) 150MB 넘는 프로그램만 비움.
    /// Windows 캐시(대기 메모리)는 85% 넘을 때 우선순위 낮은 것만. 게임이 방금 읽은 데이터까지 버려서 오히려 끊기는 일을 막음
    /// </summary>
    public Task<string> LightCleanAsync() => Task.Run(() => Clean(false, true, true));

    /// <summary>0.4초 동안 CPU 를 쓴 프로그램 (지금 일하는 중 → 메모리를 비우면 바로 다시 읽느라 느려짐)</summary>
    static HashSet<int> BusyPids()
    {
        var t0 = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses()) using (p) { try { t0[p.Id] = p.TotalProcessorTime; } catch { } }
        Thread.Sleep(400);
        var busy = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
            using (p) { try { if (t0.TryGetValue(p.Id, out var a) && (p.TotalProcessorTime - a).TotalMilliseconds >= 8) busy.Add(p.Id); } catch { } } // 한 코어의 2% 이상
        return busy;
    }

    string Clean(bool deep, bool auto, bool light)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return "이미 정리 중입니다";
        try
        {
            var before = SysInfo.Memory();
            if (light && before.load < 70) return $"메모리가 넉넉해서({before.load}%) 정리하지 않았습니다";
            var busy = auto ? BusyPids() : new HashSet<int>();
            long wsBefore = TotalWorkingSet();
            var skip = new HashSet<string>(H.S.ProtectedProcesses, StringComparer.OrdinalIgnoreCase);
            int fgPid = -1;
            if (auto)
            {
                Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var fp);
                fgPid = (int)fp;
            }
            int gamePid = H.Game?.ActiveGamePid ?? -1;
            int self = Environment.ProcessId;
            int count = 0;

            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        if (p.Id <= 4 || p.Id == fgPid || p.Id == gamePid || p.Id == self || busy.Contains(p.Id)) continue;
                        if (light && p.WorkingSet64 < 150L * 1024 * 1024) continue;
                        if (Never.Contains(p.ProcessName) || skip.Contains(p.ProcessName)) continue;
                        var h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION | Native.PROCESS_SET_QUOTA, false, p.Id);
                        if (h == IntPtr.Zero) continue;
                        if (Native.EmptyWorkingSet(h)) count++;
                        Native.CloseHandle(h);
                    }
                    catch { }
                }
            }

            string extra = "";
            if (light && before.load < 85) { }
            else if (SysInfo.IsAdmin && Native.EnablePrivilege("SeProfileSingleProcessPrivilege"))
            {
                // 4 = 대기 목록 전체 비우기, 5 = 우선순위 낮은 대기 목록만
                int cmd = deep && !light ? 4 : 5;
                int r = Native.NtSetSystemInformation(80, ref cmd, sizeof(int));
                if (r == 0) extra = deep ? ", 대기 메모리 비움" : ", 낮은 우선순위 캐시 비움";
            }
            else if (deep) extra = " (깊은 정리는 관리자 권한 필요)";

            // 자기 자신도 가볍게
            Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));

            Thread.Sleep(600);
            var after = SysInfo.Memory();
            long freed = Math.Max(0, wsBefore - TotalWorkingSet());
            LastClean = DateTime.Now;
            LastResult = $"{count}개 프로그램 정리, {SysInfo.Size(freed)} 확보 (사용률 {before.load}% → {after.load}%){extra}";
            Log.Act((auto ? "자동 " : "") + "메모리 정리: " + LastResult);
            H.RaiseStatus();
            return LastResult;
        }
        catch (Exception ex)
        {
            Log.Error("메모리 정리", ex);
            return "메모리 정리 중 오류: " + ex.Message;
        }
        finally { Interlocked.Exchange(ref _running, 0); }
    }

    static long TotalWorkingSet()
    {
        long sum = 0;
        foreach (var p in Process.GetProcesses())
        {
            using (p) { try { sum += p.WorkingSet64; } catch { } }
        }
        return sum;
    }

    /// <summary>CPU 사용률을 sampleMs 동안 측정해서 상위 프로그램 목록</summary>
    public static async Task<List<ProcInfo>> TopProcessesAsync(int sampleMs = 1000)
    {
        return await Task.Run(async () =>
        {
            var first = new Dictionary<int, TimeSpan>();
            foreach (var p in Process.GetProcesses())
                using (p) { try { first[p.Id] = p.TotalProcessorTime; } catch { } }
            var sw = Stopwatch.StartNew();
            await Task.Delay(sampleMs);
            double elapsed = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
            var list = new List<ProcInfo>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        if (p.Id <= 4) continue;
                        double cpu = 0;
                        try
                        {
                            if (first.TryGetValue(p.Id, out var t0))
                                cpu = (p.TotalProcessorTime - t0).TotalMilliseconds / elapsed * 100.0;
                        }
                        catch { }
                        list.Add(new ProcInfo(p.Id, p.ProcessName, Math.Round(cpu, 1), p.WorkingSet64, null));
                    }
                    catch { }
                }
            }
            // 같은 이름(크롬 등 여러 개)은 합쳐서 보여줌
            return list.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ProcInfo(g.OrderByDescending(x => x.MemBytes).First().Pid, g.Key,
                    Math.Round(g.Sum(x => x.CpuPercent), 1), g.Sum(x => x.MemBytes), null))
                .ToList();
        });
    }

    /// <summary>프로그램 종료 (보호 목록은 거부)</summary>
    public string EndProcess(string name)
    {
        if (H.S.ProtectedProcesses.Contains(name, StringComparer.OrdinalIgnoreCase) || Never.Contains(name))
            return $"{name} 은(는) 보호 목록에 있어서 종료하지 않았습니다";
        int n = 0;
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId) continue;
                    if (!p.CloseMainWindow() || !p.WaitForExit(2500)) p.Kill(true);
                    n++;
                }
                catch { }
            }
        }
        Log.Act($"프로그램 종료: {name} ({n}개)");
        return n > 0 ? $"{name} 종료함" : $"{name} 종료 실패 (권한 부족일 수 있음)";
    }
}
