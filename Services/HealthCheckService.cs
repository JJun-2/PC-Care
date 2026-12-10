using System.Net.NetworkInformation;
using PcCare.Core;

namespace PcCare.Services;

public sealed class HealthFinding
{
    public string Id, Title, Detail, FixText;
    public Severity Sev = Severity.Warning;
    /// <summary>처음부터 체크해 둘지 (안전한 수리)</summary>
    public bool Recommended = true;
    public bool Admin;
    /// <summary>고치기가 창(설정·공유기 화면)을 여는 안내뿐이면 true → '모두 고치기'에서 뺌</summary>
    public bool Guide;
    /// <summary>고치기. 출력 줄을 넘기고 결과 문장을 돌려줌. null 이면 안내만</summary>
    public Func<Action<string>, CancellationToken, Task<string>> Fix;
}

/// <summary>통합 점검: 한 번에 전부 검사 → 문제 목록(고칠 방법 포함) / 정상 목록</summary>
public sealed class HealthCheckService
{
    readonly AppHost H;
    public HealthCheckService(AppHost h) => H = h;

    public List<HealthFinding> Findings { get; private set; } = new();
    public List<string> Ok { get; private set; } = new();
    public DateTime LastRun { get; private set; }

    Func<Action<string>, CancellationToken, Task<string>> Tool(string id) => async (o, ct) =>
    {
        var t = H.Repair.Tools.First(x => x.Id == id);
        await t.Run(o, ct);
        return t.Title + " 실행함";
    };

    static async Task<bool> Ping(string host)
    {
        try { using var p = new Ping(); var r = await p.SendPingAsync(host, 2000); return r.Status == IPStatus.Success; } catch { return false; }
    }

    public async Task<List<HealthFinding>> ScanAsync(Action<string> log, CancellationToken ct)
    {
        var found = new List<HealthFinding>();
        var ok = new List<string>();
        const int total = 12;
        int step = 0;
        void Step(string name) { log?.Invoke($"[{step + 1}/{total}] {name} 확인 중..."); H.SetProgress(step * 100 / total, name); step++; }

        // 1. 디스크 건강
        Step("디스크 건강");
        var disk = await Shell.PowerShell("Get-PhysicalDisk | ForEach-Object { \"$($_.FriendlyName)|$($_.HealthStatus)\" }", 30000);
        var bad = disk.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split('|')).Where(p => p.Length == 2 && !p[1].Equals("Healthy", StringComparison.OrdinalIgnoreCase)).ToList();
        if (bad.Count > 0)
            found.Add(new HealthFinding
            {
                Id = "disk", Sev = Severity.Critical, Title = $"디스크 이상: {string.Join(", ", bad.Select(b => $"{b[0]} ({b[1]})"))}",
                Detail = "디스크가 고장 날 수 있습니다. 소프트웨어로 고칠 수 없으니 중요한 파일을 지금 바로 백업하고 디스크 교체를 준비하세요.",
                FixText = "지금 백업하기", Fix = async (o, c) => await H.Backup.RunAsync(null, c)
            });
        else ok.Add("디스크 건강 정상");
        ct.ThrowIfCancellationRequested();

        // 2. 장치 오류
        Step("장치(드라이버)");
        var dev = await Shell.PowerShell("Get-PnpDevice -PresentOnly | Where-Object { $_.Status -eq 'Error' } | ForEach-Object { $_.FriendlyName }", 30000);
        var devs = dev.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        if (devs.Count > 0)
            found.Add(new HealthFinding
            {
                Id = "devices", Title = $"오류가 있는 장치 {devs.Count}개: {string.Join(", ", devs.Take(3))}{(devs.Count > 3 ? " …" : "")}",
                Detail = "드라이버가 없거나 장치가 제대로 인식되지 않았습니다. 장치를 다시 검색해서 드라이버를 붙입니다. 그래도 안 되면 제조사 드라이버를 설치하세요.",
                FixText = "장치 다시 검색", Admin = true, Fix = Tool("fix.drivers")
            });
        else ok.Add("장치 정상");
        ct.ThrowIfCancellationRequested();

        // 3. 블루스크린·갑자기 꺼짐
        Step("최근 시스템 오류 기록");
        var ev = await Shell.PowerShell("(Get-WinEvent -FilterHashtable @{LogName='System'; Id=41,1001,6008; StartTime=(Get-Date).AddDays(-7)} -ErrorAction SilentlyContinue | Measure-Object).Count", 30000);
        if (int.TryParse(ev.Trim(), out var crashes) && crashes > 0)
            found.Add(new HealthFinding
            {
                Id = "crash", Sev = crashes >= 3 ? Severity.Critical : Severity.Warning, Recommended = false,
                Title = $"최근 7일 블루스크린·갑자기 꺼짐 {crashes}번",
                Detail = "자주 반복되면 이 화면 맨 위 '멈춤 원인 찾기'를 누르세요: 저장장치·그래픽 드라이버·장치 절전·하드웨어 오류 기록을 원인별로 보고 고칩니다. 메모리 검사는 PC 를 다시 시작해서 검사합니다 (예약만 하고 지금 재부팅하지 않음).",
                FixText = "메모리 검사 예약", Fix = Tool("adv.memtest")
            });
        else ok.Add("최근 7일 블루스크린·비정상 종료 없음");
        ct.ThrowIfCancellationRequested();

        // 4. 인터넷
        Step("인터넷");
        string gw = null;
        try
        {
            gw = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString();
        }
        catch { }
        bool net = await Ping("1.1.1.1") || await Ping("8.8.8.8");
        bool dns = false;
        try { dns = (await System.Net.Dns.GetHostAddressesAsync("www.naver.com", ct)).Length > 0; } catch { }
        if (gw == null)
            found.Add(new HealthFinding { Id = "net.none", Sev = Severity.Critical, Recommended = false, Title = "연결된 네트워크가 없습니다",
                Detail = "랜선·와이파이 연결을 확인하세요. 소프트웨어 문제라면 네트워크 초기화가 도움이 됩니다 (끝나면 재부팅 필요).",
                FixText = "네트워크 초기화", Admin = true, Fix = Tool("fix.net") });
        else if (!net)
            found.Add(new HealthFinding { Id = "net.internet", Sev = Severity.Critical, Recommended = false, Title = "공유기까지는 되는데 인터넷이 안 됩니다",
                Detail = "공유기·모뎀 전원을 껐다 켜 보세요. 그래도 안 되면 네트워크 초기화(재부팅 필요)를 하세요.",
                FixText = "네트워크 초기화", Admin = true, Fix = Tool("fix.net") });
        else if (!dns)
            found.Add(new HealthFinding { Id = "net.dns", Title = "인터넷은 되는데 주소 찾기(DNS)가 안 됩니다",
                Detail = "DNS 캐시를 비웁니다. 대부분 이걸로 해결됩니다.", FixText = "DNS 캐시 비우기", Fix = Tool("fix.dns") });
        else ok.Add("인터넷·DNS 정상");
        ct.ThrowIfCancellationRequested();

        // 5. C 드라이브 공간
        Step("C 드라이브 공간");
        var d = SysInfo.SysDrive;
        if (d is { IsReady: true })
        {
            double pct = 100.0 * d.AvailableFreeSpace / d.TotalSize;
            if (pct < 10)
                found.Add(new HealthFinding { Id = "space", Sev = pct < 5 ? Severity.Critical : Severity.Warning,
                    Title = $"C 드라이브 공간 부족 (남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)}, {pct:0}%)",
                    Detail = "임시 파일·캐시·업데이트 찌꺼기 같은 지워도 되는 것만 정리합니다. 더 비우려면 'C 드라이브 옮기기'를 쓰세요.",
                    FixText = "쓸모없는 파일 정리", Fix = async (o, c) => await H.Disk.QuickCleanAsync() });
            else ok.Add($"C 드라이브 공간 충분 ({pct:0}%)");
        }

        // 6. 메모리
        Step("메모리");
        var mem = SysInfo.Memory();
        if (mem.load >= 88)
            found.Add(new HealthFinding { Id = "memory", Title = $"메모리 사용률이 높습니다 ({mem.load}%)",
                Detail = "안 쓰는 메모리를 비웁니다.", FixText = "메모리 정리", Fix = async (o, c) => await H.Memory.CleanAsync(SysInfo.IsAdmin) });
        else ok.Add($"메모리 여유 있음 ({mem.load}%)");

        // 7. Windows 시스템 파일 (DISM 빠른 검사)
        Step("Windows 시스템 파일 (빠른 검사)");
        if (SysInfo.IsAdmin)
        {
            var sb = new StringBuilder();
            await Shell.Run("DISM.exe", "/Online /Cleanup-Image /CheckHealth", l => sb.AppendLine(l), ct);
            var outp = sb.ToString();
            if (outp.Contains("repairable", StringComparison.OrdinalIgnoreCase) || outp.Contains("복구할 수 있") || outp.Contains("손상되었") || outp.Contains("corrupted", StringComparison.OrdinalIgnoreCase))
                found.Add(new HealthFinding { Id = "image", Sev = Severity.Critical, Admin = true,
                    Title = "Windows 시스템 파일이 손상되었습니다",
                    Detail = "DISM 으로 Windows 원본을 내려받아 복구한 뒤 SFC 로 시스템 파일을 고칩니다. 20~40분 걸리고 인터넷이 필요합니다.",
                    FixText = "DISM + SFC 복구", Fix = async (o, c) => { await Tool("fix.dism")(o, c); await Tool("fix.sfc")(o, c); return "DISM + SFC 복구 실행함 (결과는 아래 결과 창)"; } });
            else ok.Add("Windows 시스템 파일 이상 없음 (빠른 검사)");
        }
        else ok.Add("Windows 시스템 파일 검사는 관리자 모드에서만 됩니다 (건너뜀)");
        ct.ThrowIfCancellationRequested();

        // 8. Windows 업데이트 서비스
        Step("Windows 업데이트 서비스");
        var wu = (await Shell.PowerShell("(Get-Service wuauserv -ErrorAction SilentlyContinue).StartType", 15000)).Trim();
        if (wu.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
            found.Add(new HealthFinding { Id = "wu.disabled", Admin = true, Title = "Windows 업데이트 서비스가 꺼져 있습니다",
                Detail = "보안 업데이트를 못 받습니다. 서비스를 '수동(필요할 때 켜짐)'으로 되돌립니다.",
                FixText = "업데이트 서비스 켜기", Fix = async (o, c) => { await Shell.Run("sc.exe", "config wuauserv start= demand", o, c); return "업데이트 서비스를 수동으로 바꿨습니다"; } });
        else ok.Add("Windows 업데이트 서비스 정상");

        // 9. 시간 오차
        Step("PC 시계");
        var w32 = await Shell.Capture("w32tm.exe", "/stripchart /computer:time.windows.com /samples:1 /dataonly", 15000);
        var m = System.Text.RegularExpressions.Regex.Match(w32, @"([+-]\d+(?:\.\d+)?)s");
        if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var off) && Math.Abs(off) > 60)
            found.Add(new HealthFinding { Id = "time", Admin = true, Title = $"PC 시계가 {Math.Abs(off):0}초 틀립니다",
                Detail = "시계가 틀리면 인터넷 사이트·게임 접속·인증서 확인이 실패할 수 있습니다. 인터넷 시간과 맞춥니다.",
                FixText = "시간 동기화", Fix = Tool("fix.time") });
        else ok.Add(m.Success ? "PC 시계 정확함" : "PC 시계 확인 못 함 (인터넷 시간 서버 응답 없음)");

        // 10. 재부팅 대기
        Step("재부팅 대기");
        bool reboot = false;
        try
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) reboot |= k != null;
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) reboot |= k != null;
        }
        catch { }
        if (reboot)
            found.Add(new HealthFinding { Id = "reboot", Sev = Severity.Info, Recommended = false, Title = "업데이트를 마치려면 다시 시작이 필요합니다",
                Detail = "다시 시작해야 업데이트가 끝나고 느려짐이 풀립니다. 저장 안 한 작업을 먼저 저장하세요. 아래 고치기를 하면 1분 뒤 다시 시작합니다.",
                FixText = "1분 뒤 다시 시작", Fix = async (o, c) => { await Shell.Run("shutdown.exe", "/r /t 60 /c \"PC Care: 업데이트를 마치려고 1분 뒤 다시 시작합니다. 취소: shutdown /a\"", o, c); return "1분 뒤 다시 시작합니다 (취소하려면 명령 프롬프트에서 shutdown /a)"; } });
        else ok.Add("재부팅 대기 중인 업데이트 없음");

        // 11. 프린터 대기열
        Step("프린터 대기열");
        try
        {
            var spool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\spool\PRINTERS");
            var stuck = Directory.Exists(spool) ? new DirectoryInfo(spool).GetFiles().Count(f => f.LastWriteTime < DateTime.Now.AddMinutes(-10)) : 0;
            if (stuck > 0)
                found.Add(new HealthFinding { Id = "spooler", Admin = true, Title = $"인쇄 대기열에 멈춘 작업 {stuck}개",
                    Detail = "인쇄가 안 되고 멈춰 있을 때 대기열을 비웁니다.", FixText = "프린터 대기열 초기화", Fix = Tool("fix.spooler") });
            else ok.Add("인쇄 대기열 정상");
        }
        catch { ok.Add("인쇄 대기열 확인 못 함 (관리자 모드 필요)"); }

        // 12. 탐색기
        Step("탐색기(작업 표시줄·바탕화면)");
        bool hung = false;
        foreach (var p in Process.GetProcessesByName("explorer")) using (p) try { if (p.MainWindowHandle != IntPtr.Zero && !p.Responding) hung = true; } catch { }
        if (hung)
            found.Add(new HealthFinding { Id = "explorer", Title = "탐색기가 응답하지 않습니다",
                Detail = "작업 표시줄·바탕화면이 멈췄을 때 탐색기를 다시 시작합니다.", FixText = "탐색기 다시 시작", Fix = async (o, c) => await RepairService.RestartExplorerAsync() });
        else ok.Add("탐색기 정상");

        H.SetProgress(100, "끝");
        Findings = found.OrderByDescending(f => f.Sev).ToList();
        Ok = ok;
        LastRun = DateTime.Now;
        Log.Act($"통합 점검: 문제 {found.Count}개, 정상 {ok.Count}개");
        return Findings;
    }

    /// <summary>고르기한 항목 고치기 (차례로)</summary>
    public async Task<List<string>> FixAsync(IList<HealthFinding> items, Action<string> log, CancellationToken ct)
    {
        var results = new List<string>();
        int i = 0;
        foreach (var f in items)
        {
            ct.ThrowIfCancellationRequested();
            H.SetProgress(i * 100 / Math.Max(1, items.Count), f.FixText);
            i++;
            if (f.Fix == null) { results.Add($"• {f.Title}: 자동으로 고칠 방법이 없습니다 (안내 참고)"); continue; }
            if (f.Admin && !SysInfo.IsAdmin) { results.Add($"• {f.FixText}: 관리자 모드가 필요해서 건너뜀"); continue; }
            log?.Invoke($"===== {f.FixText} =====");
            try { results.Add($"✔ {await f.Fix(log, ct)}"); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { results.Add($"✖ {f.FixText}: {ex.Message}"); }
        }
        H.SetProgress(100);
        return results;
    }
}
