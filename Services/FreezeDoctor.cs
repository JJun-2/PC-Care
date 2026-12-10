using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 멈춤 기록기: 30초마다 한 줄 (때·CPU·메모리·온도·게임 중인지). 화면이 굳어 강제로 껐을 때
/// '멈추기 직전 PC 상태'를 알 수 있게 함. 디스크에 바로 씀(쓰기 버퍼에 남아 사라지지 않게). 3일치만 둠
/// </summary>
public sealed class FreezeRecorder
{
    readonly AppHost H;
    DateTime _last = DateTime.MinValue;
    public static string PathOf => Path.Combine(AppInfo.DataDir, "heartbeat.log");
    public FreezeRecorder(AppHost h) => H = h;

    /// <summary>화면 측정 타이머(2~5초)에서 부름. 30초가 지났을 때만 씀</summary>
    public void Beat()
    {
        if ((DateTime.Now - _last).TotalSeconds < 30) return;
        _last = DateTime.Now;
        try
        {
            var m = H.Monitor;
            var line = string.Join("|", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), $"{m.Cpu:0}", m.MemLoad,
                H.Watch?.CpuTemp?.ToString() ?? "", H.Watch?.GpuTemp?.ToString() ?? "",
                H.Game.Boosted ? "게임:" + H.Game.ActiveGameName : H.Work?.Active == true ? "작업 모드" : "") + "\r\n";
            var b = Encoding.UTF8.GetBytes(line);
            using (var fs = new FileStream(PathOf, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough))
                fs.Write(b, 0, b.Length);
            var fi = new FileInfo(PathOf);
            if (fi.Length > 600_000) // 약 3일치 넘으면 앞쪽 절반을 버림
            {
                var lines = File.ReadAllLines(PathOf);
                File.WriteAllLines(PathOf, lines.Skip(lines.Length / 2));
            }
        }
        catch { }
    }

    /// <summary>그 때보다 앞선 마지막 기록 (멈추기 직전)</summary>
    public static (DateTime at, string cpu, string mem, string cpuT, string gpuT, string state)? LastBefore(DateTime t)
    {
        try
        {
            if (!File.Exists(PathOf)) return null;
            (DateTime, string, string, string, string, string)? best = null;
            foreach (var l in File.ReadLines(PathOf))
            {
                var p = l.Split('|');
                if (p.Length < 6 || !DateTime.TryParse(p[0], out var at) || at >= t) continue;
                best = (at, p[1], p[2], p[3], p[4], p[5]);
            }
            return best;
        }
        catch { return null; }
    }

    /// <summary>기록된 최고 온도 (CPU, GPU)</summary>
    public static (int cpu, int gpu) MaxTemps(DateTime since)
    {
        int c = 0, g = 0;
        try
        {
            if (!File.Exists(PathOf)) return (0, 0);
            foreach (var l in File.ReadLines(PathOf))
            {
                var p = l.Split('|');
                if (p.Length < 6 || !DateTime.TryParse(p[0], out var at) || at < since) continue;
                if (int.TryParse(p[3], out var ct)) c = Math.Max(c, ct);
                if (int.TryParse(p[4], out var gt)) g = Math.Max(g, gt);
            }
        }
        catch { }
        return (c, g);
    }
}

/// <summary>
/// 멈춤·강제 재부팅 진단: 지난 30일 Windows 기록(갑자기 꺼짐·저장장치 응답 없음·그래픽 드라이버 멈춤·하드웨어 오류·블루스크린·
/// 메모리 부족)과 설정(빠른 시작·장치 절전·가상 메모리·C 드라이브 여유)을 보고, 원인별로 고칠 방법을 냄
/// </summary>
public static class FreezeDoctor
{
    // 전원 옵션 GUID
    const string SubDisk = "0012ee47-9041-4b5d-9b77-535fba8b1442";
    const string AhciLpm = "0b2d69d7-a2a1-449c-9680-f91c70521c60";   // AHCI 링크 절전 (0 = 끔)
    const string NvmeNoppme = "fc7372b6-ab2d-43ee-8797-15e9841f2cca"; // NVMe 비동작 절전 (0 = 끔)
    const string SubUsb = "2a737441-1930-4402-8d77-b2bebba308a3";
    const string UsbSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226"; // USB 선택적 절전 (0 = 끔)
    const string SubPci = "501a4d13-42af-4429-9fd1-a8218c268e20";
    const string Aspm = "ee12f906-d277-404b-b6da-e5fa1a576df5";        // PCIe 링크 절전 (0 = 끔)

    sealed class Data
    {
        public string[] kp { get; set; } = Array.Empty<string>();
        public string[] whea { get; set; } = Array.Empty<string>();
        public string[] disk { get; set; } = Array.Empty<string>();
        public string[] gpu { get; set; } = Array.Empty<string>();
        public string[] lkr { get; set; } = Array.Empty<string>();
        public string[] bsod { get; set; } = Array.Empty<string>();
        public string[] res { get; set; } = Array.Empty<string>();
        public string[] memdiag { get; set; } = Array.Empty<string>();
        public string[] hang { get; set; } = Array.Empty<string>();
        public string[] gpus { get; set; } = Array.Empty<string>();
        public string[] disks { get; set; } = Array.Empty<string>();
        public string bios { get; set; } = "";
        public int? fast { get; set; }
        public bool? autopf { get; set; }
        public int pf { get; set; }
        public double cfree { get; set; }
        public string first { get; set; } = "";
        public string[] updates { get; set; } = Array.Empty<string>();
        public string[] drivers { get; set; } = Array.Empty<string>();
        public string[] apps { get; set; } = Array.Empty<string>();
        public string[] rp { get; set; } = Array.Empty<string>();
    }

    const string Script = """
        $since=(Get-Date).AddDays(-30)
        function Q($h){ try { @(Get-WinEvent -FilterHashtable $h -ErrorAction Stop) } catch { @() } }
        function T($e){ $e.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss') }
        $o=[ordered]@{}
        $o.kp=@(Q @{LogName='System';ProviderName='Microsoft-Windows-Kernel-Power';Id=41;StartTime=$since} | % { $x=[xml]$_.ToXml(); $d=@{}; $x.Event.EventData.Data | % { $d[$_.Name]=$_.'#text' }; "$(T $_)|$($d.BugcheckCode)|$($d.SleepInProgress)|$($d.PowerButtonTimestamp)" })
        $o.whea=@(Q @{LogName='System';ProviderName='Microsoft-Windows-WHEA-Logger';StartTime=$since} | Select -First 30 | % { "$(T $_)|$($_.Id)|$((($_.Message -split "`n")[0]).Trim())" })
        $d=@(); foreach($p in 'disk','Ntfs','storahci','stornvme','iaStorA','iaStorAC','iaStorAVC','iaStorVD','volmgr','nvme','secnvme','amd_sata','amdsata'){ $d += @(Q @{LogName='System';ProviderName=$p;StartTime=$since;Level=1,2,3} | % { "$(T $_)|$p|$($_.Id)" }) }
        $o.disk=@($d | Select -First 300)
        $g=@(Q @{LogName='System';ProviderName='Display';Id=4101;StartTime=$since} | % { "$(T $_)|Display|4101" })
        foreach($p in 'nvlddmkm','amdkmdag','amdkmdap','igfx','igfxn','igfxnd'){ $g += @(Q @{LogName='System';ProviderName=$p;StartTime=$since;Level=1,2} | % { "$(T $_)|$p|$($_.Id)" }) }
        $o.gpu=@($g | Select -First 200)
        $o.lkr=@(Get-ChildItem "$env:SystemRoot\LiveKernelReports" -Recurse -Filter *.dmp -ErrorAction SilentlyContinue | ? { $_.LastWriteTime -gt $since } | % { "$($_.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))|$($_.Directory.Name)|$($_.Name)" })
        $o.bsod=@(Q @{LogName='System';ProviderName='Microsoft-Windows-WER-SystemErrorReporting';Id=1001;StartTime=$since} | % { "$(T $_)|$(($_.Message -split "`n")[0].Trim())" })
        $o.res=@(Q @{LogName='System';ProviderName='Microsoft-Windows-Resource-Exhaustion-Detector';Id=2004;StartTime=$since} | Select -First 10 | % { "$(T $_)|$((($_.Message -split "`n") | ? { $_ -match '\(\d+\)' } | Select -First 3) -join ', ')" })
        $o.memdiag=@(Q @{LogName='System';ProviderName='Microsoft-Windows-MemoryDiagnostics-Results'} | Select -First 3 | % { "$(T $_)|$($_.Id)" })
        $o.hang=@(Q @{LogName='Application';ProviderName='Application Hang';Id=1002;StartTime=$since} | % { "$($_.Properties[0].Value)" } | Group | Sort Count -Desc | Select -First 5 | % { "$($_.Name)|$($_.Count)" })
        $o.gpus=@(Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue | % { "$($_.Name)|$($_.DriverVersion)|$(if($_.DriverDate){$_.DriverDate.ToString('yyyy-MM-dd')})" })
        $o.disks=@(Get-PhysicalDisk -ErrorAction SilentlyContinue | % { "$($_.FriendlyName)|$($_.MediaType)|$($_.BusType)|$($_.HealthStatus)" })
        $o.bios=(Get-CimInstance Win32_BIOS -ErrorAction SilentlyContinue | % { "$($_.Manufacturer) $($_.SMBIOSBIOSVersion)|$(if($_.ReleaseDate){$_.ReleaseDate.ToString('yyyy-MM-dd')})" })
        $o.fast=(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -Name HiberbootEnabled -ErrorAction SilentlyContinue).HiberbootEnabled
        $o.autopf=(Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).AutomaticManagedPagefile
        $o.pf=@(Get-CimInstance Win32_PageFileUsage -ErrorAction SilentlyContinue).Count
        $o.cfree=[math]::Round((Get-PSDrive C).Free/1GB,1)
        $s60=(Get-Date).AddDays(-60)
        $f=@(Q @{LogName='System';ProviderName='Microsoft-Windows-Kernel-Power';Id=41;StartTime=$s60}) | Select -Last 1
        $o.first=$(if($f){T $f}else{''})
        $o.updates=@(Q @{LogName='System';ProviderName='Microsoft-Windows-WindowsUpdateClient';Id=19;StartTime=$s60} | Select -First 40 | % { "$(T $_)|$($_.Properties[0].Value)" })
        $o.drivers=@(Q @{LogName='System';ProviderName='Microsoft-Windows-UserPnp';Id=20001;StartTime=$s60} | Select -First 40 | % { "$(T $_)|$((($_.Message -split "`n")[0]).Trim())" })
        $o.apps=@(Q @{LogName='Application';ProviderName='MsiInstaller';Id=11707;StartTime=$s60} | Select -First 40 | % { "$(T $_)|$($_.Properties[0].Value)" })
        $o.rp=@(Get-ComputerRestorePoint -ErrorAction SilentlyContinue | % { "$($_.SequenceNumber)|$($_.ConvertToDateTime($_.CreationTime).ToString('yyyy-MM-dd HH:mm:ss'))|$($_.Description)" })
        $o | ConvertTo-Json -Compress -Depth 3
        """;

    static string Hex(string dec) => long.TryParse(dec, out var v) ? $"0x{v:x8}" : dec;
    static DateTime At(string line) => DateTime.TryParse(line.Split('|')[0], out var t) ? t : DateTime.MinValue;

    // 블루스크린 코드 → 쉬운 말
    static readonly Dictionary<string, string> Bugchecks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0x0000009f"] = "장치 절전 상태 전환 실패 (절전·드라이버)", ["0x00000133"] = "장치가 너무 오래 응답 안 함 (저장장치·드라이버)",
        ["0x00000116"] = "그래픽 드라이버 응답 없음", ["0x00000117"] = "그래픽 드라이버 응답 없음", ["0x00000124"] = "하드웨어 오류 (CPU·메모리·전원)",
        ["0x0000001a"] = "메모리 관리 오류 (RAM·드라이버)", ["0x00000050"] = "메모리 접근 오류 (RAM·드라이버)", ["0x000000d1"] = "드라이버 오류",
        ["0x0000007e"] = "드라이버·시스템 오류", ["0x000000ef"] = "중요한 Windows 과정이 멈춤 (시스템 파일·저장장치)", ["0x00000101"] = "CPU 응답 없음 (과열·전원·BIOS)",
        ["0x0000000a"] = "드라이버 오류", ["0x0000003b"] = "시스템 서비스 오류 (드라이버)", ["0x0000007a"] = "디스크에서 메모리를 못 읽음 (저장장치)",
    };

    public static async Task<(List<HealthFinding>, List<string>)> ScanAsync(AppHost h, Action<string> log, CancellationToken ct)
    {
        var found = new List<HealthFinding>();
        var ok = new List<string>();
        log?.Invoke("지난 30일 Windows 기록과 설정을 읽는 중… (20초~1분)");
        Data d;
        try
        {
            var json = await Shell.PowerShell(Script, 120000);
            var i = json.IndexOf('{');
            d = JsonSerializer.Deserialize<Data>(i >= 0 ? json[i..] : "{}", new JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString }) ?? new();
        }
        catch (Exception ex) { log?.Invoke("기록 읽기 실패: " + ex.Message); d = new(); }
        ct.ThrowIfCancellationRequested();

        // ① 강제 종료 요약 (전원 버튼을 눌러 끈 것 = 멈춤)
        var kp = d.kp.Select(l => l.Split('|')).Where(p => p.Length >= 4).Select(p => (at: At(p[0] + "|"), code: p[1], sleep: p[2] == "1" || p[2].Equals("true", StringComparison.OrdinalIgnoreCase), button: p[3] != "0" && p[3].Length > 0)).OrderByDescending(x => x.at).ToList();
        int freezes = kp.Count(x => x.code is "0" or "" ), bsodKp = kp.Count - freezes, afterSleep = kp.Count(x => x.sleep);
        if (kp.Count > 0)
        {
            var detail = new StringBuilder($"멈춤(전원을 직접 끔) {freezes}번, 블루스크린으로 꺼짐 {bsodKp}번" + (afterSleep > 0 ? $", 절전에서 깨어나다 꺼짐 {afterSleep}번" : "") + ".\n최근:");
            foreach (var k in kp.Take(6))
            {
                detail.Append($"\n· {k.at:M'/'d} ({"일월화수목금토"[(int)k.at.DayOfWeek]}) {k.at:HH:mm} 다시 켬" + (k.code is "0" or "" ? "" : $" (블루스크린 {Hex(k.code)})") + (k.sleep ? " · 절전 중이었음" : ""));
                if (FreezeRecorder.LastBefore(k.at) is { } b && (k.at - b.at).TotalHours < 24)
                    detail.Append($"\n   멈추기 직전 기록 {b.at:HH:mm:ss}: CPU {b.cpu}% · 메모리 {b.mem}%" + (b.cpuT.Length > 0 ? $" · CPU {b.cpuT}°C" : "") + (b.gpuT.Length > 0 ? $" · 그래픽 {b.gpuT}°C" : "") + (b.state.Length > 0 ? $" · {b.state}" : ""));
            }
            var hours = kp.GroupBy(x => x.at.Hour / 3).OrderByDescending(g => g.Count()).First();
            if (hours.Count() >= 2) detail.Append($"\n자주 멈춘 시간대: {hours.Key * 3}~{hours.Key * 3 + 3}시 ({hours.Count()}번)");
            found.Add(new HealthFinding
            {
                Id = "freeze.summary", Sev = kp.Count >= 3 ? Severity.Critical : Severity.Warning, Recommended = false, Guide = true,
                Title = $"지난 30일 강제로 다시 켠 기록 {kp.Count}번", Detail = detail.ToString() + "\n아래 항목들이 그 원인 후보입니다. 위에서부터 고쳐 보세요.",
            });
        }
        else ok.Add("지난 30일 갑자기 꺼진 기록 없음 (멈춘 뒤 강제로 끈 기록이 없다면 이 PC 는 아직 기록이 안 남았을 수 있음)");

        // ② 저장장치 응답 없음 (멈춤의 가장 흔한 원인)
        var dk = d.disk.Select(l => l.Split('|')).Where(p => p.Length >= 3).ToList();
        int reset = dk.Count(p => p[2] is "129" or "153" or "7" or "51" or "11"); // 장치 재설정·IO 재시도·불량 블록·페이징 오류·컨트롤러 오류
        int ntfs = dk.Count(p => p[1] == "Ntfs" && p[2] is "55" or "98" or "140" or "137");
        bool storageHints = reset > 0 || ntfs > 0;
        found.Add(new HealthFinding
        {
            Id = "freeze.power", Sev = storageHints ? Severity.Critical : Severity.Warning, Recommended = true, Admin = true,
            Title = storageHints ? $"저장장치(SSD·하드)가 응답하지 않은 기록 {reset}번" + (ntfs > 0 ? $" · 파일 시스템 오류 {ntfs}번" : "") : "저장장치·PCIe·USB 절전 (멈춤 예방)",
            Detail = (storageHints ? "저장장치가 잠깐 응답하지 않으면 Windows 전체가 그대로 굳습니다 (마우스·키보드도 안 됨). 아무 입력도 안 되는 멈춤의 가장 흔한 원인입니다.\n" : "원인 기록이 없어도, 장치가 절전에서 깨어나지 못해 PC 가 굳는 일이 흔해서 예방으로 권합니다.\n") +
                     "고치기: 저장장치 링크 절전(AHCI·NVMe), PCIe 링크 절전, USB 선택적 절전을 끄고 하드디스크 끄기를 '안 함'으로 (모든 전원 계획). 전기를 아주 조금 더 씁니다. '원래대로' 버튼으로 되돌릴 수 있습니다.",
            FixText = "장치 절전 끄기", Fix = async (o, c) => await DisablePowerSaving(h, o)
        });
        if (ntfs > 0 || reset >= 3)
            found.Add(new HealthFinding
            {
                Id = "freeze.chkdsk", Sev = Severity.Warning, Recommended = false, Admin = true, Title = "디스크 오류 검사 (C:)",
                Detail = "파일 시스템 오류 기록이 있습니다. 읽기 전용으로 먼저 검사하고, 고칠 것이 있으면 다음 재부팅 때 고칩니다.",
                FixText = "디스크 검사", Fix = async (o, c) =>
                {
                    int code = await Shell.Run("chkdsk.exe", "C: /scan", o, c, Encoding.GetEncoding((int)Native.GetOEMCP()));
                    if (code != 0) { await Shell.Run("cmd.exe", "/c echo Y| chkdsk C: /f", o, c, Encoding.GetEncoding((int)Native.GetOEMCP())); return "고칠 것이 있어 다음 재부팅 때 디스크를 고치도록 예약했습니다."; }
                    return "디스크 검사 끝: 문제 없음.";
                }
            });
        var badDisk = d.disks.Select(l => l.Split('|')).Where(p => p.Length >= 4 && !p[3].Equals("Healthy", StringComparison.OrdinalIgnoreCase)).ToList();
        if (badDisk.Count > 0)
            found.Add(new HealthFinding { Id = "freeze.diskhealth", Sev = Severity.Critical, Recommended = false, Guide = true, Title = "디스크 건강 이상: " + string.Join(", ", badDisk.Select(p => $"{p[0]} ({p[3]})")),
                Detail = "저장장치 자체가 고장 나는 중일 수 있습니다 (하드웨어). 중요한 파일을 바로 백업하고 교체를 준비하세요." });
        else if (d.disks.Length > 0) ok.Add("저장장치 건강 정상: " + string.Join(", ", d.disks.Select(l => l.Split('|')[0])));

        // ③ 그래픽 드라이버 멈춤
        int tdr = d.gpu.Length, lkr = d.lkr.Count(l => l.Contains("WATCHDOG", StringComparison.OrdinalIgnoreCase) || l.Contains("141") || l.Contains("117"));
        if (tdr + lkr > 0)
        {
            var g0 = d.gpus.FirstOrDefault()?.Split('|');
            found.Add(new HealthFinding
            {
                Id = "freeze.gpu", Sev = Severity.Critical, Recommended = true, Admin = true,
                Title = $"그래픽 드라이버가 멈춘 기록 {tdr + lkr}번",
                Detail = $"화면이 굳는 원인입니다. {(g0 != null && g0.Length >= 3 ? $"지금 드라이버: {g0[0]} {g0[1]} ({g0[2]})." : "")}\n고치기: 드라이버가 잠깐 늦을 때 바로 멈춘 것으로 보지 않도록 기다리는 시간을 2초→8초로 늘립니다 (재부팅 후 적용). 함께 '프로그램 업데이트 > 드라이버'에서 그래픽 드라이버를 최신으로 바꾸세요.",
                FixText = "그래픽 멈춤 대기 시간 늘리기", Fix = async (o, c) => { await Task.Yield(); return SetTdr(h, o); }
            });
        }
        else ok.Add("그래픽 드라이버 멈춤 기록 없음");

        // ④ 하드웨어 오류 (WHEA)
        if (d.whea.Length > 0)
        {
            var corrected = d.whea.Count(l => l.Split('|').ElementAtOrDefault(1) is "17" or "19" or "47");
            found.Add(new HealthFinding
            {
                Id = "freeze.whea", Sev = corrected == d.whea.Length ? Severity.Warning : Severity.Critical, Recommended = false, Guide = true,
                Title = $"하드웨어 오류 기록 {d.whea.Length}번" + (corrected == d.whea.Length ? " (Windows 가 바로잡은 오류)" : ""),
                Detail = "CPU·메모리·PCIe(그래픽카드·SSD 연결) 쪽에서 오류가 보고됐습니다. 바로잡힌 PCIe 오류는 위 '장치 절전 끄기'로 줄어드는 경우가 많습니다. 계속 나오면 메모리 검사, BIOS(메인보드) 업데이트, 부품 다시 꽂기를 해 보세요.\n최근: " + string.Join("\n· ", d.whea.Take(3).Select(l => { var p = l.Split('|'); return p.Length >= 3 ? $"{p[0]} {p[2]}" : l; })) + (d.bios.Length > 0 ? $"\nBIOS: {d.bios.Replace('|', ' ')}" : "")
            });
        }
        else ok.Add("하드웨어 오류(WHEA) 기록 없음");

        // ⑤ 블루스크린
        if (d.bsod.Length > 0)
        {
            var codes = d.bsod.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"0x[0-9a-fA-F]{8}").Value).Where(c => c.Length > 0).GroupBy(c => c.ToLowerInvariant()).OrderByDescending(g => g.Count()).ToList();
            found.Add(new HealthFinding
            {
                Id = "freeze.bsod", Sev = Severity.Critical, Recommended = false, Guide = true, Title = $"블루스크린 {d.bsod.Length}번",
                Detail = "코드별 뜻: " + string.Join(" / ", codes.Take(4).Select(g => $"{g.Key} ×{g.Count()} = {(Bugchecks.TryGetValue(g.Key, out var m) ? m : "드라이버·하드웨어 오류")}")) +
                         "\n장치 절전·드라이버 쪽이면 위 항목으로, 메모리 쪽이면 아래 메모리 검사로 확인하세요."
            });
        }

        // ⑥ 메모리 부족·가상 메모리
        if (d.res.Length > 0)
            found.Add(new HealthFinding { Id = "freeze.res", Sev = Severity.Warning, Recommended = false, Guide = true, Title = $"메모리가 모자랐던 기록 {d.res.Length}번",
                Detail = "메모리를 많이 쓴 프로그램: " + string.Join(" / ", d.res.Take(3).Select(l => l.Split('|').ElementAtOrDefault(1) ?? "")) + "\n이 프로그램을 업데이트하거나 오래 켜 두지 마세요. 메모리가 꽉 차면 PC 가 굳은 것처럼 보입니다." });
        if (d.autopf == false && d.pf == 0)
            found.Add(new HealthFinding
            {
                Id = "freeze.pagefile", Sev = Severity.Critical, Recommended = true, Admin = true, Title = "가상 메모리(페이지 파일)가 꺼져 있음",
                Detail = "메모리가 꽉 차는 순간 갈 곳이 없어 PC 가 멈출 수 있습니다. Windows 가 알아서 관리하게 켭니다 (재부팅 후 적용).",
                FixText = "가상 메모리 켜기", Fix = async (o, c) => { await Shell.PowerShell("$cs=Get-CimInstance Win32_ComputerSystem; Set-CimInstance -InputObject $cs -Property @{AutomaticManagedPagefile=$true}", 60000); return "가상 메모리를 Windows 가 관리하도록 켰습니다. 재부팅하면 적용됩니다."; }
            });
        else ok.Add("가상 메모리 켜져 있음");
        if (d.cfree > 0 && d.cfree < 10)
            found.Add(new HealthFinding { Id = "freeze.cfree", Sev = d.cfree < 3 ? Severity.Critical : Severity.Warning, Recommended = false, Guide = true, Title = $"C 드라이브 남은 공간 {d.cfree}GB",
                Detail = "공간이 모자라면 가상 메모리·업데이트가 막혀 굳을 수 있습니다. '저장 공간 > 용량 관리'에서 정리하세요." });

        // ⑦ 빠른 시작 (꺼도 드라이버 상태를 이어 씀)
        if (d.fast == 1)
            found.Add(new HealthFinding
            {
                Id = "freeze.fast", Sev = Severity.Warning, Recommended = true, Admin = true, Title = "빠른 시작 켜짐",
                Detail = "'시스템 종료'를 해도 드라이버 상태를 그대로 이어 써서, 한 번 꼬인 드라이버가 계속 남을 수 있습니다. 강제 재부팅을 자주 했다면 끄는 것이 좋습니다 (켜지는 데 몇 초 더 걸림).",
                FixText = "빠른 시작 끄기", Fix = async (o, c) => { await Task.Yield(); return SetFastStartup(h, false); }
            });
        else ok.Add("빠른 시작 꺼져 있음");

        // ⑧ 과열 (멈춤 기록기)
        var (mc, mg) = FreezeRecorder.MaxTemps(DateTime.Now.AddDays(-30));
        if (mc >= 90 || mg >= 88)
            found.Add(new HealthFinding { Id = "freeze.heat", Sev = Severity.Warning, Recommended = false, Guide = true, Title = $"높은 온도 기록 (CPU {mc}°C · 그래픽 {mg}°C)",
                Detail = "열이 높으면 PC 가 스스로 멈추거나 꺼질 수 있습니다. 통풍구·팬 먼지를 청소하고 PC 주변을 비워 두세요." });
        else if (mc + mg > 0) ok.Add($"온도 기록 정상 (최고 CPU {mc}°C · 그래픽 {mg}°C)");

        // ⑨ 메모리(RAM) 검사
        bool memOk = d.memdiag.Any(l => l.EndsWith("|1201"));
        bool memBad = d.memdiag.Any(l => l.EndsWith("|1202"));
        if (memBad)
            found.Add(new HealthFinding { Id = "freeze.ram", Sev = Severity.Critical, Recommended = false, Guide = true, Title = "메모리 검사에서 오류가 나옴",
                Detail = "RAM 이 고장 났을 가능성이 큽니다 (하드웨어). 메모리를 다시 꽂아 보고, 그래도 나오면 교체하세요." });
        else if (!memOk && kp.Count >= 2)
            found.Add(new HealthFinding
            {
                Id = "freeze.memtest", Sev = Severity.Info, Recommended = false, Title = "메모리(RAM) 검사를 한 적 없음",
                Detail = "소프트웨어 원인을 고쳐도 멈추면 RAM 을 검사해 보세요. 재부팅해서 10~20분 걸립니다 (결과는 다음 진단 때 여기 나옴).",
                FixText = "메모리 검사 창 열기", Fix = async (o, c) => { await Task.Yield(); Shell.Open("mdsched.exe"); return "메모리 검사 창을 열었습니다. '지금 다시 시작하여 문제 확인'을 고르세요."; }
            });
        else if (memOk) ok.Add("메모리 검사 결과 정상");

        // ⑩ 응답 없음이 잦은 프로그램
        if (d.hang.Length > 0)
            found.Add(new HealthFinding { Id = "freeze.hang", Sev = Severity.Info, Recommended = false, Guide = true, Title = "자주 '응답 없음'이 된 프로그램",
                Detail = string.Join(" · ", d.hang.Select(l => { var p = l.Split('|'); return p.Length >= 2 ? $"{p[0]} {p[1]}번" : l; })) + "\n(이 프로그램만 굳는 것은 PC 전체 멈춤과 다릅니다. 업데이트하거나 다시 설치해 보세요.)" });

        // ⑩-2 멈춤이 시작되기 직전에 바뀐 것 (업데이트·드라이버·프로그램) + 그 전 복원 지점
        if (DateTime.TryParse(d.first, out var firstFreeze))
        {
            var from = firstFreeze.AddDays(-14);
            IEnumerable<string> Near(string[] a, string label) => a.Select(l => (t: At(l), text: l.Split('|').ElementAtOrDefault(1) ?? ""))
                .Where(x => x.t >= from && x.t <= firstFreeze.AddDays(1)).OrderByDescending(x => x.t).Take(6).Select(x => $"{x.t:M'/'d} {label}: {x.text}");
            var changes = Near(d.updates, "Windows 업데이트").Concat(Near(d.drivers, "드라이버")).Concat(Near(d.apps, "프로그램 설치")).ToList();
            var rps = d.rp.Select(l => l.Split('|')).Where(p => p.Length >= 3 && DateTime.TryParse(p[1], out _)).Select(p => (seq: p[0], at: DateTime.Parse(p[1]), desc: p[2])).ToList();
            var before = rps.Where(r => r.at < firstFreeze).OrderByDescending(r => r.at).FirstOrDefault();
            var sb = new StringBuilder($"처음 멈춘 기록: {firstFreeze:yyyy-MM-dd HH:mm}. ");
            sb.Append(changes.Count > 0 ? "그 직전 2주 동안 바뀐 것:\n· " + string.Join("\n· ", changes) + "\n이 중 하나가 원인일 수 있습니다. 업데이트는 '업데이트 기록 > 업데이트 제거'로, 드라이버는 장치 관리자 > 속성 > '드라이버 롤백'으로 되돌릴 수 있습니다."
                                        : "그 직전 2주 동안 기록된 업데이트·드라이버·프로그램 설치가 없습니다.");
            if (before.seq != null) sb.Append($"\n멈추기 전 복원 지점: {before.at:yyyy-MM-dd HH:mm} '{before.desc}' — 고치기를 누르면 이 때로 되돌리고 바로 다시 시작합니다 (문서·사진 같은 개인 파일은 그대로, 그 뒤 설치한 프로그램·드라이버는 지워짐).");
            else sb.Append("\n멈추기 전 복원 지점이 없습니다.");
            found.Add(new HealthFinding
            {
                Id = "freeze.recent", Sev = changes.Count > 0 ? Severity.Warning : Severity.Info, Recommended = false, Admin = before.seq != null, Guide = before.seq == null,
                Title = changes.Count > 0 ? $"멈춤이 시작되기 직전에 바뀐 것 {changes.Count}개" : "멈춤이 시작된 때",
                Detail = sb.ToString(),
                FixText = before.seq != null ? $"{before.at:M'/'d} 복원 지점으로 되돌리기 (다시 시작함)" : null,
                Fix = before.seq == null ? null : async (o, c) =>
                {
                    o?.Invoke($"{before.at:yyyy-MM-dd HH:mm} 복원 지점으로 되돌립니다. 잠시 뒤 PC 가 다시 시작됩니다.");
                    await Shell.PowerShell($"Restore-Computer -RestorePoint {before.seq} -Confirm:$false", 120000);
                    return "복원을 시작했습니다. PC 가 다시 시작됩니다.";
                }
            });
        }

        // ⑪ 시스템 파일
        found.Add(new HealthFinding
        {
            Id = "freeze.sfc", Sev = Severity.Info, Recommended = false, Admin = true, Title = "Windows 시스템 파일 검사·복구",
            Detail = "Windows 파일이 손상돼 멈추는 경우를 위해 DISM → SFC 순서로 검사하고 고칩니다 (10~30분).",
            FixText = "검사·복구", Fix = async (o, c) =>
            {
                await Shell.Run("DISM.exe", "/Online /Cleanup-Image /RestoreHealth", o, c);
                await Shell.Run("sfc.exe", "/scannow", o, c, Encoding.Unicode);
                return "시스템 파일 검사·복구를 마쳤습니다. 재부팅하세요.";
            }
        });
        if (!File.Exists(FreezeRecorder.PathOf))
            ok.Add("멈춤 기록기: 지금부터 30초마다 기록합니다. 다음에 멈추면 '멈추기 직전 상태'가 여기 나옵니다.");
        return (found, ok);
    }

    // ------------------------------------------------------------ 고치기

    static async Task<string> PowerCfg(string args, Action<string> o)
    {
        var sb = new StringBuilder();
        int code = await Shell.Run("powercfg.exe", args, l => sb.AppendLine(l));
        if (code != 0) o?.Invoke($"powercfg {args} → {sb.ToString().Trim()}");
        return sb.ToString();
    }

    static async Task<List<string>> Schemes()
    {
        var txt = await PowerCfg("/list", null);
        return System.Text.RegularExpressions.Regex.Matches(txt, @"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}").Select(m => m.Value).Distinct().ToList();
    }

    static async Task<string> Current(string scheme, string sub, string setting)
    {
        var txt = await PowerCfg($"/query {scheme} {sub} {setting}", null);
        var ms = System.Text.RegularExpressions.Regex.Matches(txt, @"0x([0-9a-fA-F]{8})\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
        return ms.Count >= 2 ? Convert.ToInt32(ms[^2].Groups[1].Value, 16).ToString() : null; // 마지막 두 줄 = AC, DC → AC
    }

    /// <summary>저장장치(AHCI·NVMe)·PCIe·USB 절전 끄기 + 하드디스크 끄기 안 함 (모든 전원 계획, AC). 되돌릴 값은 저장</summary>
    static async Task<string> DisablePowerSaving(AppHost h, Action<string> o)
    {
        var undo = new List<string>();
        var items = new[] { (SubDisk, AhciLpm, "저장장치 링크 절전"), (SubDisk, NvmeNoppme, "NVMe 절전"), (SubPci, Aspm, "PCIe 링크 절전"), (SubUsb, UsbSuspend, "USB 선택적 절전"), (SubDisk, "6738e2c4-e8a5-4a42-b16a-e040e769756e", "하드디스크 끄기") };
        foreach (var (sub, set, _) in items) await PowerCfg($"-attributes {sub} {set} -ATTRIB_HIDE", o);
        int changed = 0;
        foreach (var sc in await Schemes())
            foreach (var (sub, set, name) in items)
            {
                var cur = await Current(sc, sub, set);
                if (cur == null) continue; // 이 PC 에 없는 설정
                if (cur == "0") continue;
                undo.Add($"/setacvalueindex {sc} {sub} {set} {cur}");
                await PowerCfg($"/setacvalueindex {sc} {sub} {set} 0", o);
                changed++;
            }
        await PowerCfg("/setactive SCHEME_CURRENT", o);
        if (undo.Count > 0) { h.S.FreezeUndo ??= new(); h.S.FreezeUndo.AddRange(undo); h.Save(); }
        Log.Act($"멈춤 대책: 장치 절전 끔 ({changed}곳)");
        return changed > 0 ? $"장치 절전을 껐습니다 ({changed}곳, 모든 전원 계획). 바로 적용됩니다." : "이미 모두 꺼져 있습니다.";
    }

    static string SetTdr(AppHost h, Action<string> o)
    {
        using var k = Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", true);
        var old = k.GetValue("TdrDelay");
        h.S.FreezeUndo ??= new();
        h.S.FreezeUndo.Add("reg:TdrDelay:" + (old?.ToString() ?? "-"));
        k.SetValue("TdrDelay", 8, RegistryValueKind.DWord);
        h.Save();
        Log.Act("멈춤 대책: 그래픽 멈춤 대기 8초");
        return "그래픽 드라이버 대기 시간을 8초로 늘렸습니다. 재부팅 후 적용됩니다.";
    }

    static string SetFastStartup(AppHost h, bool on)
    {
        using var k = Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", true);
        h.S.FreezeUndo ??= new();
        if (!on) h.S.FreezeUndo.Add("reg:Hiberboot:" + (k.GetValue("HiberbootEnabled")?.ToString() ?? "-"));
        k.SetValue("HiberbootEnabled", on ? 1 : 0, RegistryValueKind.DWord);
        h.Save();
        Log.Act("멈춤 대책: 빠른 시작 " + (on ? "켬" : "끔"));
        return on ? "빠른 시작을 켰습니다." : "빠른 시작을 껐습니다. 다음 시스템 종료부터 적용됩니다.";
    }

    /// <summary>멈춤 대책을 모두 원래대로</summary>
    public static async Task<string> UndoAll(AppHost h)
    {
        var list = h.S.FreezeUndo ?? new();
        if (list.Count == 0) return "되돌릴 멈춤 대책이 없습니다.";
        int n = 0;
        foreach (var u in list.AsEnumerable().Reverse())
        {
            try
            {
                if (u.StartsWith("reg:TdrDelay:"))
                {
                    using var k = Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", true);
                    var v = u["reg:TdrDelay:".Length..];
                    if (v == "-") k.DeleteValue("TdrDelay", false); else k.SetValue("TdrDelay", int.Parse(v), RegistryValueKind.DWord);
                }
                else if (u.StartsWith("reg:Hiberboot:"))
                {
                    using var k = Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", true);
                    var v = u["reg:Hiberboot:".Length..];
                    k.SetValue("HiberbootEnabled", v == "-" ? 1 : int.Parse(v), RegistryValueKind.DWord);
                }
                else await PowerCfg(u, null);
                n++;
            }
            catch { }
        }
        await PowerCfg("/setactive SCHEME_CURRENT", null);
        list.Clear(); h.Save();
        Log.Act("멈춤 대책 원래대로");
        return $"멈춤 대책 {n}개를 원래대로 되돌렸습니다 (그래픽 대기 시간·빠른 시작은 재부팅 후 적용).";
    }
}
