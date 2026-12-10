using PcCare.Core;

namespace PcCare.Services;

public enum Severity { Info, Warning, Critical }

public sealed class Issue
{
    public string Id, Title, Detail, FixLabel = "고치기";
    public Severity Sev = Severity.Warning;
    /// <summary>"자동으로 고치기"에 포함해도 안전한 항목</summary>
    public bool Safe;
    /// <summary>고치기 버튼 동작. 결과 문장 반환. null 이면 안내만</summary>
    public Func<Task<string>> Fix;
    /// <summary>연결된 화면 (고치기 대신 이동)</summary>
    public string GoPage;
}

/// <summary>컴퓨터가 느려지는 원인 찾기</summary>
public sealed class DiagnosticService
{
    readonly AppHost H;
    public List<Issue> Last { get; private set; } = new();
    public DateTime LastScan { get; private set; }
    public DiagnosticService(AppHost h) => H = h;

    public int Score
    {
        get
        {
            int s = 100;
            foreach (var i in Last) s -= i.Sev switch { Severity.Critical => 20, Severity.Warning => 8, _ => 2 };
            return Math.Clamp(s, 0, 100);
        }
    }

    /// <summary>전체 검사. light=true 면 무거운 검사(CPU 측정, PowerShell)는 생략 (주기 점검용)</summary>
    public async Task<List<Issue>> ScanAsync(Action<string> progress = null, bool light = false)
    {
        var list = new List<Issue>();
        int step = 0;
        void P(string s)
        {
            progress?.Invoke(s);
            if (!light) H.SetProgress(Math.Min(99, ++step * 100 / 13), s);
        }

        // 1. 메모리
        P("메모리 확인 중...");
        var mem = SysInfo.Memory();
        if (mem.load >= 85)
            list.Add(new Issue { Id = "mem.high", Sev = mem.load >= 93 ? Severity.Critical : Severity.Warning, Safe = true,
                Title = $"메모리 사용률이 높습니다 ({mem.load}%)",
                Detail = "메모리가 부족하면 디스크를 대신 쓰게 돼서 크게 느려집니다.",
                FixLabel = "메모리 정리", Fix = () => H.Memory.CleanAsync(SysInfo.IsAdmin) });
        if (mem.total > 0 && mem.total < 7.5 * 1024 * 1024 * 1024)
            list.Add(new Issue { Id = "mem.small", Sev = Severity.Info,
                Title = $"설치된 메모리가 적습니다 ({SysInfo.Gb(mem.total)})",
                Detail = "요즘 프로그램·게임은 8GB 이상, 게임은 16GB 를 권장합니다. 메모리 추가(업그레이드)를 고려해 보세요." });

        // 2. CPU / 메모리 많이 쓰는 프로그램
        if (!light)
        {
            P("CPU 를 많이 쓰는 프로그램 측정 중...");
            var top = await MemoryService.TopProcessesAsync(1500);
            foreach (var p in top.Where(p => p.CpuPercent >= 25).OrderByDescending(p => p.CpuPercent).Take(3))
            {
                var name = p.Name;
                bool prot = H.S.ProtectedProcesses.Contains(name, StringComparer.OrdinalIgnoreCase);
                list.Add(new Issue { Id = "cpu." + name, Sev = p.CpuPercent >= 60 ? Severity.Critical : Severity.Warning,
                    Title = $"'{name}' 이(가) CPU 를 많이 씁니다 ({p.CpuPercent:0}%)",
                    Detail = prot ? "보호 목록에 있는 프로그램이라 종료하지 않습니다." : "지금 쓰지 않는 프로그램이면 종료하세요.",
                    FixLabel = "종료", Fix = prot ? null : () => Task.FromResult(H.Memory.EndProcess(name)) });
            }
            long totalMem = (long)mem.total;
            foreach (var p in top.Where(p => totalMem > 0 && p.MemBytes > totalMem * 0.25).OrderByDescending(p => p.MemBytes).Take(2))
            {
                var name = p.Name;
                list.Add(new Issue { Id = "ram." + name, Sev = Severity.Warning,
                    Title = $"'{name}' 이(가) 메모리를 많이 씁니다 ({SysInfo.Size(p.MemBytes)})",
                    Detail = "브라우저라면 안 쓰는 탭을 닫아 보세요.", FixLabel = "메모리 정리", Fix = () => H.Memory.CleanAsync(false) });
            }
        }

        // 3. 디스크 공간
        P("디스크 공간 확인 중...");
        var d = SysInfo.SysDrive;
        if (d is { IsReady: true })
        {
            double pct = 100.0 * d.AvailableFreeSpace / d.TotalSize;
            if (pct < 15 || d.AvailableFreeSpace < 15L * 1024 * 1024 * 1024)
                list.Add(new Issue { Id = "disk.low", Sev = pct < 7 ? Severity.Critical : Severity.Warning, Safe = true,
                    Title = $"{d.Name} 드라이브 공간이 부족합니다 (남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)}, {pct:0}%)",
                    Detail = "시스템 드라이브 여유 공간이 15% 미만이면 업데이트 실패와 느려짐이 생깁니다.",
                    FixLabel = "빠른 정리", Fix = () => H.Disk.QuickCleanAsync(), GoPage = "move" });
        }

        // 4. 쓸모없는 파일
        P("쓸모없는 파일 확인 중...");
        await H.Disk.ScanAsync();
        long junk = H.Disk.Categories.Where(c => c.DefaultOn && !c.IsRecycleBin).Sum(c => c.Size);
        if (junk > 1024L * 1024 * 1024)
            list.Add(new Issue { Id = "disk.junk", Sev = Severity.Info, Safe = true,
                Title = $"정리할 수 있는 파일이 {SysInfo.Size(junk)} 있습니다",
                Detail = "임시 파일, 브라우저 캐시, 업데이트 찌꺼기 등", FixLabel = "정리", Fix = () => H.Disk.QuickCleanAsync() });

        // 5. 시작 프로그램
        P("시작 프로그램 확인 중...");
        var startup = H.Startup.List().Where(e => e.Enabled).ToList();
        if (startup.Count > 8)
            list.Add(new Issue { Id = "startup.many", Sev = startup.Count > 14 ? Severity.Warning : Severity.Info,
                Title = $"부팅할 때 같이 켜지는 프로그램이 {startup.Count}개입니다",
                Detail = "필요 없는 것은 끄면 부팅이 빨라지고 메모리가 남습니다. (끈 것은 언제든 다시 켤 수 있음)",
                FixLabel = "관리하기", GoPage = "startup" });

        // 5-2. 백그라운드에서 도는 은행·관공서 보안 프로그램·광고성 프로그램
        if (!light)
        {
            P("백그라운드 프로그램 확인 중...");
            try
            {
                var apps = await H.Apps.ScanAsync();
                var bg = apps.Where(a => a.Background && a.Category != "").ToList();
                if (bg.Count > 0)
                    list.Add(new Issue { Id = "apps.background", Sev = bg.Count >= 3 ? Severity.Warning : Severity.Info,
                        Title = $"일에 필요 없는 보안·광고성 프로그램 {bg.Count}개가 백그라운드에서 돌고 있습니다",
                        Detail = string.Join(", ", bg.Take(6).Select(a => a.Name)) + (bg.Count > 6 ? " …" : "") +
                                 "\n은행·관공서 사이트용 보안 프로그램은 지워도 인증서는 남고, 필요할 때 사이트에서 다시 설치하라고 안내합니다.",
                        FixLabel = "정리하기", GoPage = "disk" });
            }
            catch { }
        }

        // 6. 켜둔 시간
        var up = SysInfo.Uptime;
        if (up.TotalDays >= 7)
            list.Add(new Issue { Id = "uptime", Sev = Severity.Info,
                Title = $"PC 를 {up.TotalDays:0}일 동안 다시 시작하지 않았습니다",
                Detail = "오래 켜두면 메모리 누수와 업데이트 대기로 느려집니다. 한 번 다시 시작하세요. ('빠른 시작' 때문에 종료만 하면 초기화되지 않습니다)" });

        // 7. 전원
        if (!light)
        {
            P("전원 설정 확인 중...");
            if (!SysInfo.OnBattery && await PowerPlan.IsPowerSaverAsync())
                list.Add(new Issue { Id = "power.saver", Sev = Severity.Warning, Safe = true,
                    Title = "전원이 '절전' 모드입니다 (충전기 연결 상태)",
                    Detail = "절전 모드는 CPU 속도를 낮춥니다. '균형 조정'으로 바꾸는 것을 권장합니다.",
                    FixLabel = "균형 조정으로", Fix = async () => await PowerPlan.SetAsync(PowerPlan.Balanced) ? "전원을 균형 조정으로 바꿨습니다" : "바꾸지 못했습니다" });
        }

        // 8. 권장 설정
        P("Windows 설정 확인 중...");
        var notApplied = H.Tweaks.All.Where(t => t.Recommended && !t.IsAd && H.Tweaks.State(t) == TweakState.NotApplied && H.Tweaks.CanApply(t)).ToList();
        if (notApplied.Count > 0)
            list.Add(new Issue { Id = "tweaks", Sev = Severity.Info, Safe = true,
                Title = $"성능에 좋은 설정 {notApplied.Count}개가 꺼져 있습니다",
                Detail = string.Join(", ", notApplied.Select(t => t.Title)) + "\n('내 설정 유지'로 잠근 항목은 제외됨)",
                FixLabel = "적용", Fix = () => Task.FromResult($"{H.Tweaks.ApplyRecommended()}개 설정 적용") });

        // 9. 광고
        var adsOn = H.Tweaks.Ads.Where(t => H.Tweaks.State(t) == TweakState.NotApplied).ToList();
        if (adsOn.Count > 0 && H.S.AdChoice != "allow")
            list.Add(new Issue { Id = "ads", Sev = Severity.Info, Safe = H.S.AdChoice == "block",
                Title = $"Windows 광고·추천 {adsOn.Count}개가 켜져 있습니다",
                Detail = string.Join(", ", adsOn.Select(t => t.Title)),
                FixLabel = "광고 끄기", Fix = () => { H.S.AdChoice = "block"; return Task.FromResult($"{H.Tweaks.ApplyAds()}개 광고 설정 끔"); } });

        // 10. 가상 메모리(페이지 파일)
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            if (k?.GetValue("PagingFiles") is string[] pf && (pf.Length == 0 || pf.All(string.IsNullOrWhiteSpace)))
                list.Add(new Issue { Id = "pagefile", Sev = Severity.Warning,
                    Title = "가상 메모리(페이지 파일)가 꺼져 있습니다",
                    Detail = "메모리가 부족할 때 프로그램이 갑자기 꺼질 수 있습니다. 시스템 속성 > 고급 > 성능 > 가상 메모리에서 '자동 관리'를 권장합니다.",
                    FixLabel = "설정 열기", Fix = () => { Shell.Open("SystemPropertiesPerformance.exe"); return Task.FromResult("성능 옵션을 열었습니다"); } });
        }
        catch { }

        // 11. 디스크 건강 / 종류
        if (!light)
        {
            P("디스크 건강 확인 중...");
            var r = await Shell.PowerShell("Get-PhysicalDisk | ForEach-Object { \"$($_.MediaType)|$($_.HealthStatus)|$($_.FriendlyName)\" }", 20000);
            foreach (var line in r.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split('|');
                if (parts.Length < 3) continue;
                if (!parts[1].Equals("Healthy", StringComparison.OrdinalIgnoreCase))
                    list.Add(new Issue { Id = "disk.health." + parts[2], Sev = Severity.Critical,
                        Title = $"디스크 '{parts[2]}' 상태: {parts[1]}",
                        Detail = "디스크 고장이 의심됩니다. 중요한 파일을 지금 바로 백업하세요!",
                        FixLabel = "지금 백업", Fix = () => H.Backup.RunAsync(), GoPage = "backup" });
                if (parts[0].Equals("HDD", StringComparison.OrdinalIgnoreCase) && list.All(i => i.Id != "disk.hdd"))
                    list.Add(new Issue { Id = "disk.hdd", Sev = Severity.Info,
                        Title = "하드디스크(HDD)를 사용 중입니다",
                        Detail = "Windows 가 HDD 에 설치되어 있다면 SSD 로 바꾸는 것이 가장 큰 속도 향상입니다." });
            }

            P("장치 오류 확인 중...");
            var dev = await Shell.PowerShell("(Get-PnpDevice -PresentOnly | Where-Object { $_.Status -eq 'Error' } | Measure-Object).Count", 20000);
            if (int.TryParse(dev.Trim(), out var nDev) && nDev > 0)
                list.Add(new Issue { Id = "devices", Sev = Severity.Warning,
                    Title = $"오류가 있는 장치가 {nDev}개 있습니다",
                    Detail = "드라이버가 없거나 고장난 장치입니다.", FixLabel = "점검 화면", GoPage = "repair" });
        }

        list = list.Where(i => !H.S.IgnoredIssues.Contains(i.Id)).OrderByDescending(i => i.Sev).ToList();
        Last = list; LastScan = DateTime.Now;
        Log.Info($"진단 완료: {list.Count}개 항목, 점수 {Score}");
        P("검사 완료");
        return list;
    }

    /// <summary>안전한 항목만 모두 고치기</summary>
    public async Task<string> FixSafeAsync()
    {
        var done = new List<string>();
        foreach (var i in Last.Where(i => i.Safe && i.Fix != null).ToList())
        {
            try { done.Add(await i.Fix()); Last.Remove(i); } catch (Exception ex) { Log.Error("고치기 " + i.Id, ex); }
        }
        H.Save();
        return done.Count == 0 ? "자동으로 고칠 항목이 없습니다" : string.Join("\n", done);
    }
}
