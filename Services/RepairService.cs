using System.Net.NetworkInformation;
using PcCare.Core;

namespace PcCare.Services;

public sealed class RepairTool
{
    public string Id, Group, Title, Desc;
    public bool Admin, Confirm;
    public string ConfirmText;
    public Func<Action<string>, CancellationToken, Task> Run;
}

/// <summary>고장 점검 / 복구 도구</summary>
public sealed class RepairService
{
    public List<RepairTool> Tools { get; }
    public RepairService() => Tools = Build();

    static Task Cmd(Action<string> o, CancellationToken ct, string file, string args)
    {
        o($"> {file} {args}");
        return Shell.Run(file, args, o, ct);
    }

    static async Task Cmds(Action<string> o, CancellationToken ct, params (string f, string a)[] list)
    {
        foreach (var (f, a) in list) { ct.ThrowIfCancellationRequested(); await Cmd(o, ct, f, a); }
    }

    static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    static List<RepairTool> Build() => new()
    {
        // ---------------- 점검 ----------------
        new() { Id = "check.all", Group = "점검", Title = "자동 고장 점검 (추천)",
            Desc = "디스크 건강, 문제 있는 장치, 최근 시스템 오류, 인터넷 연결을 한 번에 확인합니다.",
            Run = FullCheck },
        new() { Id = "check.disk", Group = "점검", Title = "디스크 건강 상태",
            Desc = "SSD/HDD 의 건강 상태(정상/경고/고장 위험)를 확인합니다.",
            Run = async (o, ct) => o(await Shell.PowerShell("Get-PhysicalDisk | Format-Table FriendlyName, MediaType, HealthStatus, OperationalStatus, @{n='Size(GB)';e={[math]::Round($_.Size/1GB)}} -AutoSize | Out-String -Width 200")) },
        new() { Id = "check.devices", Group = "점검", Title = "문제 있는 장치 찾기",
            Desc = "드라이버 오류로 작동하지 않는 장치를 찾습니다.",
            Run = CheckDevices },
        new() { Id = "check.events", Group = "점검", Title = "최근 시스템 오류 기록",
            Desc = "최근 7일간 갑자기 꺼짐, 블루스크린 기록을 확인합니다.",
            Run = CheckEvents },
        new() { Id = "check.net", Group = "점검", Title = "인터넷 연결 점검",
            Desc = "공유기, 인터넷, DNS 중 어디가 문제인지 확인합니다.",
            Run = CheckNetwork },
        new() { Id = "check.battery", Group = "점검", Title = "배터리 상태 보고서 (노트북)",
            Desc = "배터리 수명 보고서를 만들어 엽니다.",
            Run = async (o, ct) =>
            {
                var path = Path.Combine(Path.GetTempPath(), "battery-report.html");
                await Cmd(o, ct, "powercfg.exe", $"/batteryreport /output \"{path}\"");
                if (File.Exists(path)) Shell.Open(path); else o("배터리가 없는 PC 이거나 보고서를 만들 수 없습니다.");
            } },

        // ---------------- 복구 ----------------
        new() { Id = "fix.sfc", Group = "복구", Title = "시스템 파일 검사·복구 (SFC)", Admin = true,
            Desc = "손상된 Windows 파일을 찾아 고칩니다. 10~20분 걸립니다.",
            Run = (o, ct) => Cmd(o, ct, "sfc.exe", "/scannow") },
        new() { Id = "fix.dism", Group = "복구", Title = "Windows 이미지 복구 (DISM)", Admin = true,
            Desc = "SFC 로 안 고쳐질 때 Windows 원본을 내려받아 복구합니다. 인터넷 필요, 10~30분.",
            Run = (o, ct) => Cmds(o, ct, ("DISM.exe", "/Online /Cleanup-Image /ScanHealth"), ("DISM.exe", "/Online /Cleanup-Image /RestoreHealth")) },
        new() { Id = "fix.chkdsk", Group = "복구", Title = "디스크 오류 검사", Admin = true,
            Desc = "C 드라이브의 파일 시스템 오류를 온라인으로 검사합니다 (재부팅 없이).",
            Run = (o, ct) => Cmd(o, ct, "chkdsk.exe", SysInfo.SystemDrive.TrimEnd('\\') + " /scan") },
        new() { Id = "fix.net", Group = "복구", Title = "네트워크 초기화", Admin = true, Confirm = true,
            ConfirmText = "인터넷 설정(Winsock, TCP/IP, DNS)을 초기화합니다. 끝나면 재부팅이 필요합니다. 진행할까요?",
            Desc = "인터넷이 안 될 때 네트워크 설정을 기본값으로 되돌립니다.",
            Run = async (o, ct) =>
            {
                await Cmds(o, ct, ("ipconfig.exe", "/flushdns"), ("netsh.exe", "winsock reset"), ("netsh.exe", "int ip reset"), ("ipconfig.exe", "/release"), ("ipconfig.exe", "/renew"));
                o("완료. PC를 다시 시작하면 적용됩니다.");
            } },
        new() { Id = "fix.dns", Group = "복구", Title = "DNS 캐시 비우기",
            Desc = "특정 사이트만 안 열릴 때 도움이 됩니다.",
            Run = (o, ct) => Cmd(o, ct, "ipconfig.exe", "/flushdns") },
        new() { Id = "fix.explorer", Group = "복구", Title = "탐색기(바탕화면·작업표시줄) 다시 시작",
            Desc = "작업 표시줄이나 바탕화면이 멈췄을 때 사용합니다.",
            Run = async (o, ct) => { o(await RestartExplorerAsync()); } },
        new() { Id = "fix.icons", Group = "복구", Title = "아이콘 깨짐 고치기",
            Desc = "아이콘이 하얗게 보이거나 잘못 나올 때 아이콘 캐시를 다시 만듭니다.",
            Run = async (o, ct) =>
            {
                foreach (var p in Process.GetProcessesByName("explorer")) using (p) try { p.Kill(); } catch { }
                await Task.Delay(1500, ct);
                int n = 0;
                foreach (var f in new[] { Path.Combine(Local, "IconCache.db") }
                    .Concat(SafeFiles(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "iconcache_*.db")))
                    try { File.Delete(f); n++; } catch { }
                Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                o($"아이콘 캐시 {n}개 삭제, 탐색기 다시 시작함");
            } },
        new() { Id = "fix.wu", Group = "복구", Title = "Windows 업데이트 오류 고치기", Admin = true, Confirm = true,
            ConfirmText = "업데이트 서비스를 멈추고 업데이트 캐시를 초기화합니다. 진행할까요?",
            Desc = "업데이트가 계속 실패할 때 업데이트 구성요소를 초기화합니다.",
            Run = async (o, ct) =>
            {
                await Cmds(o, ct, ("net.exe", "stop wuauserv"), ("net.exe", "stop bits"), ("net.exe", "stop cryptsvc"));
                foreach (var (dir, old) in new[] { (Path.Combine(Win, "SoftwareDistribution"), Path.Combine(Win, "SoftwareDistribution.old")),
                                                   (Path.Combine(Win, @"System32\catroot2"), Path.Combine(Win, @"System32\catroot2.old")) })
                {
                    try { if (Directory.Exists(old)) Directory.Delete(old, true); Directory.Move(dir, old); o($"{dir} 초기화"); }
                    catch (Exception ex) { o($"{dir}: {ex.Message}"); }
                }
                await Cmds(o, ct, ("net.exe", "start cryptsvc"), ("net.exe", "start bits"), ("net.exe", "start wuauserv"));
                o("완료. 설정 > Windows 업데이트에서 다시 확인해 보세요.");
            } },
        new() { Id = "fix.spooler", Group = "복구", Title = "프린터 대기열 초기화", Admin = true,
            Desc = "인쇄가 멈춰 있을 때 대기 중인 인쇄 작업을 지웁니다.",
            Run = async (o, ct) =>
            {
                await Cmd(o, ct, "net.exe", "stop spooler");
                foreach (var f in SafeFiles(Path.Combine(Win, @"System32\spool\PRINTERS"), "*")) try { File.Delete(f); } catch { }
                await Cmd(o, ct, "net.exe", "start spooler");
            } },
        new() { Id = "fix.store", Group = "복구", Title = "Microsoft Store 초기화",
            Desc = "스토어가 안 열리거나 앱 설치가 안 될 때 캐시를 지웁니다.",
            Run = (o, ct) => { Shell.Open("wsreset.exe"); o("wsreset 실행함 (잠시 후 스토어가 열립니다)"); return Task.CompletedTask; } },
        new() { Id = "fix.time", Group = "복구", Title = "시간 동기화", Admin = true,
            Desc = "PC 시계가 틀려서 인터넷/게임 접속이 안 될 때.",
            Run = (o, ct) => Cmds(o, ct, ("net.exe", "start w32time"), ("w32tm.exe", "/resync /force")) },
        new() { Id = "fix.drivers", Group = "복구", Title = "장치 다시 검색", Admin = true,
            Desc = "인식이 안 되는 장치를 다시 찾고 드라이버를 붙입니다.",
            Run = (o, ct) => Cmd(o, ct, "pnputil.exe", "/scan-devices") },

        // ---------------- 고급 ----------------
        new() { Id = "adv.restore", Group = "고급", Title = "시스템 복원 열기",
            Desc = "문제가 생기기 전 시점으로 Windows 설정을 되돌립니다 (개인 파일은 유지).",
            Run = (o, ct) => { Shell.Open("rstrui.exe"); return Task.CompletedTask; } },
        new() { Id = "adv.memtest", Group = "고급", Title = "메모리(RAM) 검사",
            Desc = "재부팅해서 RAM 고장을 검사합니다. 블루스크린이 자주 뜰 때.",
            Run = (o, ct) => { Shell.Open("mdsched.exe"); return Task.CompletedTask; } },
        new() { Id = "adv.recovery", Group = "고급", Title = "복구 모드로 재부팅", Confirm = true,
            ConfirmText = "지금 바로 재부팅해서 Windows 복구 환경(시동 복구, 안전 모드 등)으로 들어갑니다. 저장 안 한 작업은 사라집니다. 진행할까요?",
            Desc = "부팅이 잘 안 될 때 시동 복구·안전 모드·시스템 복원을 쓸 수 있는 화면으로 재부팅합니다.",
            Run = (o, ct) => Cmd(o, ct, "shutdown.exe", "/r /o /t 5") },
        new() { Id = "adv.usb", Group = "고급", Title = "복구 USB 만들기",
            Desc = "PC가 아예 안 켜질 때를 대비해 복구용 USB를 만듭니다.",
            Run = (o, ct) => { Shell.Open("RecoveryDrive.exe"); return Task.CompletedTask; } },
        new() { Id = "adv.reliability", Group = "고급", Title = "안정성 기록 보기",
            Desc = "언제 어떤 프로그램이 오류를 냈는지 날짜별로 봅니다.",
            Run = (o, ct) => { Shell.Open("perfmon.exe", "/rel"); return Task.CompletedTask; } },
    };

    static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    public static async Task<string> RestartExplorerAsync()
    {
        foreach (var p in Process.GetProcessesByName("explorer")) using (p) try { p.Kill(); } catch { }
        await Task.Delay(1200);
        if (Process.GetProcessesByName("explorer").Length == 0)
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        Log.Act("탐색기 다시 시작");
        return "탐색기를 다시 시작했습니다";
    }

    static async Task CheckDevices(Action<string> o, CancellationToken ct)
    {
        var r = await Shell.PowerShell("Get-PnpDevice -PresentOnly | Where-Object { $_.Status -ne 'OK' -and $_.Status -ne 'Unknown' } | Format-Table Status, Class, FriendlyName -AutoSize | Out-String -Width 200");
        o(string.IsNullOrWhiteSpace(r) ? "✔ 문제 있는 장치가 없습니다." : "문제 있는 장치:\n" + r + "\n→ '장치 다시 검색' 또는 제조사 드라이버 설치를 해보세요.");
    }

    static async Task CheckEvents(Action<string> o, CancellationToken ct)
    {
        var r = await Shell.PowerShell(
            "$e = Get-WinEvent -FilterHashtable @{LogName='System'; Id=41,1001,6008; StartTime=(Get-Date).AddDays(-7)} -ErrorAction SilentlyContinue; " +
            "if ($e) { $e | Select-Object -First 15 TimeCreated, Id, @{n='내용';e={($_.Message -split \"`n\")[0]}} | Format-Table -AutoSize -Wrap | Out-String -Width 200 } else { 'NONE' }");
        if (r.Trim() == "NONE") o("✔ 최근 7일간 갑작스런 종료나 블루스크린 기록이 없습니다.");
        else
        {
            o("최근 7일 시스템 오류 기록 (41=갑자기 꺼짐, 1001=블루스크린, 6008=비정상 종료):");
            o(r);
            o("→ 자주 반복되면: 메모리 검사, 디스크 건강 확인, 그래픽 드라이버 업데이트, 과열(먼지) 점검을 권장합니다.");
        }
    }

    static async Task CheckNetwork(Action<string> o, CancellationToken ct)
    {
        string gw = null;
        try
        {
            gw = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString();
        }
        catch { }
        o(gw == null ? "✖ 연결된 네트워크(공유기)가 없습니다. 랜선/와이파이를 확인하세요." : $"공유기 주소: {gw}");
        async Task<bool> P(string host)
        {
            try { using var p = new Ping(); var r = await p.SendPingAsync(host, 2000); return r.Status == IPStatus.Success; } catch { return false; }
        }
        bool gwOk = gw != null && await P(gw);
        bool netOk = await P("1.1.1.1") || await P("8.8.8.8");
        bool dnsOk = false;
        try { dnsOk = (await System.Net.Dns.GetHostAddressesAsync("www.naver.com", ct)).Length > 0; } catch { }
        o((gwOk ? "✔" : "✖") + " 공유기 연결");
        o((netOk ? "✔" : "✖") + " 인터넷 연결");
        o((dnsOk ? "✔" : "✖") + " 주소 찾기(DNS)");
        if (!gwOk) o("→ 공유기/모뎀 전원을 껐다 켜거나 랜선을 다시 꽂아 보세요.");
        else if (!netOk) o("→ 공유기까지는 되는데 인터넷이 안 됩니다. 통신사 문제이거나 모뎀 재시작이 필요합니다.");
        else if (!dnsOk) o("→ DNS 문제입니다. 'DNS 캐시 비우기' 또는 '네트워크 초기화'를 해보세요.");
        else o("✔ 인터넷 정상");
    }

    static async Task FullCheck(Action<string> o, CancellationToken ct)
    {
        o("━━ 1. 디스크 건강 ━━");
        var disk = await Shell.PowerShell("Get-PhysicalDisk | ForEach-Object { \"$($_.FriendlyName) : $($_.HealthStatus) / $($_.MediaType)\" }");
        o(disk);
        if (disk.Contains("Warning") || disk.Contains("Unhealthy")) o("⚠ 디스크 상태가 좋지 않습니다! 지금 바로 백업하세요.");
        ct.ThrowIfCancellationRequested();
        o("━━ 2. 장치 ━━"); await CheckDevices(o, ct);
        ct.ThrowIfCancellationRequested();
        o("━━ 3. 시스템 오류 기록 ━━"); await CheckEvents(o, ct);
        ct.ThrowIfCancellationRequested();
        o("━━ 4. 인터넷 ━━"); await CheckNetwork(o, ct);
        o("━━ 5. 저장 공간 ━━");
        var d = SysInfo.SysDrive;
        if (d is { IsReady: true })
        {
            double pct = 100.0 * d.AvailableFreeSpace / d.TotalSize;
            o($"{d.Name} 남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)} ({pct:0}%)" + (pct < 10 ? "  ⚠ 부족 → '용량 관리'에서 정리하세요" : "  ✔"));
        }
        o("━━ 점검 끝 ━━");
        o("Windows 파일 손상이 의심되면 관리자 모드에서 'SFC' → 'DISM' 순서로 실행하세요.");
    }
}
