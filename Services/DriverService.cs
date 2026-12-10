using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>Windows Update 에 올라온 드라이버 하나</summary>
public sealed class DriverUpdate
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Class { get; set; } = "";
    public string Maker { get; set; } = "";
    public string Model { get; set; } = "";
    public DateTime? Date { get; set; }
    public long Size { get; set; }
    public string ClassName => Class.ToLowerInvariant() switch
    {
        "display" => "그래픽", "net" => "네트워크", "media" => "오디오", "bluetooth" => "블루투스", "system" => "칩셋·시스템",
        "firmware" => "펌웨어(BIOS)", "hidclass" => "입력 장치", "usb" => "USB", "hdc" or "scsiadapter" => "저장 장치", "camera" or "image" => "카메라",
        "printer" => "프린터", "monitor" => "모니터", "battery" => "배터리", "sensor" => "센서", "extension" => "확장", "softwarecomponent" => "소프트웨어 구성",
        "" => "기타", _ => Class
    };
}

/// <summary>이 PC 장치 하나의 지금 드라이버</summary>
public sealed class DeviceDriver
{
    public string Name { get; set; } = "";
    public string Class { get; set; } = "";
    public string Maker { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTime? Date { get; set; }
}

/// <summary>회사 드라이버 페이지 하나</summary>
public sealed record DriverLink(string What, string Title, string Url, string Note);

/// <summary>
/// 드라이버 업데이트:
/// ① Windows Update 의 드라이버(제조사가 Microsoft 에 올린 그래픽·칩셋·메인보드·네트워크·오디오 등) → 찾아서 PC Care 안에서 바로 설치 (관리자)
/// ② 그래픽카드·CPU·칩셋·메인보드/노트북 회사 드라이버 페이지 (이 PC 모델에 맞게) → 열기
/// </summary>
public sealed class DriverService
{
    readonly AppHost H;
    public DriverService(AppHost h) => H = h;
    public List<DriverUpdate> Found { get; private set; } = new();
    public string PcMaker { get; private set; } = "";
    public string PcModel { get; private set; } = "";
    public string BoardMaker { get; private set; } = "";
    public string BoardModel { get; private set; } = "";
    public string Cpu { get; private set; } = "";
    public bool Laptop { get; private set; }

    static JsonElement[] Arr(string o)
    {
        var t = o.Trim(); var i = t.IndexOfAny(new[] { '[', '{' });
        if (i < 0) return Array.Empty<JsonElement>();
        t = t[i..];
        using var d = JsonDocument.Parse(t.StartsWith("{") ? "[" + t + "]" : t);
        return d.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
    }
    static string S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : e.TryGetProperty(k, out var n) && n.ValueKind == JsonValueKind.Number ? n.ToString() : "";

    /// <summary>Windows Update 에서 이 PC 에 맞는 새 드라이버 찾기 (30초~2분)</summary>
    public async Task<List<DriverUpdate>> SearchAsync(Action<string> log)
    {
        log?.Invoke("Windows Update 에서 이 PC 에 맞는 드라이버를 찾는 중… (30초~2분)");
        const string ps = """
            $s = New-Object -ComObject Microsoft.Update.Session
            $s.ClientApplicationID = 'PC Care'
            $q = $s.CreateUpdateSearcher()
            $q.ServerSelection = 2
            $q.Online = $true
            $r = $q.Search("IsInstalled=0 and Type='Driver' and IsHidden=0")
            @($r.Updates | ForEach-Object { [pscustomobject]@{ Id=$_.Identity.UpdateID; Title=$_.Title; Class=[string]$_.DriverClass; Maker=[string]$_.DriverManufacturer; Model=[string]$_.DriverModel;
              Date=$(if ($_.DriverVerDate) { ([datetime]$_.DriverVerDate).ToString('yyyy-MM-dd') } else { '' }); Size=[long]$_.MaxDownloadSize } }) | ConvertTo-Json -Compress
            """;
        var o = await Shell.PowerShell(ps, 10 * 60_000);
        var list = new List<DriverUpdate>();
        try
        {
            foreach (var e in Arr(o))
                list.Add(new DriverUpdate
                {
                    Id = S(e, "Id"), Title = S(e, "Title"), Class = S(e, "Class"), Maker = S(e, "Maker"), Model = S(e, "Model"),
                    Date = DateTime.TryParse(S(e, "Date"), out var d) ? d : null, Size = long.TryParse(S(e, "Size"), out var z) ? z : 0
                });
        }
        catch (Exception ex) { log?.Invoke("결과를 읽지 못했습니다: " + ex.Message); }
        if (list.Count == 0 && o.Contains("0x8024", StringComparison.OrdinalIgnoreCase)) log?.Invoke("Windows Update 오류: " + o.Trim().Split('\n').LastOrDefault());
        // 같은 장치 드라이버가 여러 개면 날짜가 가장 새 것만
        Found = list.GroupBy(x => x.Model.Length > 0 ? x.Model : x.Title).Select(g => g.OrderByDescending(x => x.Date ?? DateTime.MinValue).First()).ToList();
        log?.Invoke($"새 드라이버 {Found.Count}개");
        return Found;
    }

    /// <summary>고른 드라이버를 내려받아 설치 (관리자). 결과 문장</summary>
    public async Task<string> InstallAsync(List<DriverUpdate> sel, Action<string> log, CancellationToken ct)
    {
        if (!SysInfo.IsAdmin) return "드라이버 설치는 관리자 권한이 필요합니다. 오른쪽 위 '관리자 모드'로 다시 실행한 뒤 눌러 주세요.";
        if (sel.Count == 0) return "설치할 드라이버를 골라 주세요.";
        var ids = string.Join(",", sel.Select(x => "'" + x.Id.Replace("'", "") + "'"));
        var ps = $$"""
            $want = @({{ids}})
            $s = New-Object -ComObject Microsoft.Update.Session
            $s.ClientApplicationID = 'PC Care'
            $q = $s.CreateUpdateSearcher(); $q.ServerSelection = 2; $q.Online = $true
            $r = $q.Search("IsInstalled=0 and Type='Driver' and IsHidden=0")
            $c = New-Object -ComObject Microsoft.Update.UpdateColl
            foreach ($u in $r.Updates) { if ($want -contains $u.Identity.UpdateID) { if (-not $u.EulaAccepted) { $u.AcceptEula() }; [void]$c.Add($u) } }
            if ($c.Count -eq 0) { 'NONE'; return }
            "내려받는 중: $($c.Count)개"
            $d = $s.CreateUpdateDownloader(); $d.Updates = $c; [void]$d.Download()
            "설치하는 중…"
            $i = $s.CreateUpdateInstaller(); $i.Updates = $c; $res = $i.Install()
            for ($k = 0; $k -lt $c.Count; $k++) { "RESULT|$($c.Item($k).Title)|$($res.GetUpdateResult($k).ResultCode)" }
            "REBOOT|$($res.RebootRequired)"
            """;
        var o = await Shell.PowerShell(ps, 60 * 60_000, log);
        if (o.Contains("NONE")) return "고른 드라이버를 Windows Update 에서 다시 찾지 못했습니다 (이미 설치됐을 수 있음). '드라이버 찾기'를 다시 눌러 주세요.";
        var lines = o.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("RESULT|")).Select(l => l.Split('|')).ToList();
        int ok = lines.Count(p => p.Length > 2 && p[2] is "2" or "3"), fail = lines.Count - ok; // 2 = 성공, 3 = 일부 성공
        bool reboot = o.Contains("REBOOT|True", StringComparison.OrdinalIgnoreCase);
        Log.Act($"드라이버 설치: 성공 {ok} · 실패 {fail}");
        return $"드라이버 {ok}개 설치" + (fail > 0 ? $" · ⚠ {fail}개 실패 (진행 기록 참고)" : "") + (reboot ? " · 다시 시작하면 적용됩니다" : "");
    }

    /// <summary>지금 그래픽·네트워크·오디오·블루투스 드라이버 날짜 (오래된 것 확인용)</summary>
    public async Task<List<DeviceDriver>> CurrentAsync()
    {
        const string ps = """
            Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceClass -in 'DISPLAY','NET','MEDIA','BLUETOOTH' -and $_.DeviceName -and $_.DeviceName -notmatch 'Microsoft|WAN Miniport|Virtual|Hyper-V|Bluetooth Device \(|Remote|Kernel Debug|Teredo|IP-HTTPS|6to4' } |
              ForEach-Object { [pscustomobject]@{ Name=$_.DeviceName; Class=[string]$_.DeviceClass; Maker=[string]$_.Manufacturer; Ver=[string]$_.DriverVersion; Date=$(if ($_.DriverDate) { $_.DriverDate.ToString('yyyy-MM-dd') } else { '' }) } } | ConvertTo-Json -Compress
            """;
        var r = new List<DeviceDriver>();
        try
        {
            foreach (var e in Arr(await Shell.PowerShell(ps, 60_000)))
                r.Add(new DeviceDriver { Name = S(e, "Name"), Class = S(e, "Class"), Maker = S(e, "Maker"), Version = S(e, "Ver"), Date = DateTime.TryParse(S(e, "Date"), out var d) ? d : null });
        }
        catch { }
        return r.GroupBy(x => x.Name).Select(g => g.First()).OrderBy(x => x.Class).ThenBy(x => x.Name).ToList();
    }

    // ------------------------------------------------------------------ 회사 드라이버 페이지

    public async Task ReadPcAsync()
    {
        const string ps = """
            $c = Get-CimInstance Win32_ComputerSystem; $b = Get-CimInstance Win32_BaseBoard; $p = Get-CimInstance Win32_Processor | Select-Object -First 1
            $e = Get-CimInstance Win32_SystemEnclosure | Select-Object -First 1
            [pscustomobject]@{ PcMaker=[string]$c.Manufacturer; PcModel=[string]$c.Model; BMaker=[string]$b.Manufacturer; BModel=[string]$b.Product; Cpu=[string]$p.Name; Type=[int]$c.PCSystemType; Chassis=[string]($e.ChassisTypes -join ',') } | ConvertTo-Json -Compress
            """;
        try
        {
            var e = Arr(await Shell.PowerShell(ps, 30000)).FirstOrDefault();
            if (e.ValueKind != JsonValueKind.Object) return;
            PcMaker = S(e, "PcMaker").Trim(); PcModel = S(e, "PcModel").Trim(); BoardMaker = S(e, "BMaker").Trim(); BoardModel = S(e, "BModel").Trim(); Cpu = S(e, "Cpu").Trim();
            var chassis = S(e, "Chassis").Split(',').Select(x => int.TryParse(x, out var v) ? v : 0);
            Laptop = S(e, "Type") == "2" || chassis.Any(c => c is 8 or 9 or 10 or 14 or 30 or 31 or 32);
        }
        catch { }
    }

    static string G(string q) => "https://www.google.com/search?q=" + Uri.EscapeDataString(q);

    /// <summary>이 PC 에 맞는 회사 드라이버 페이지들</summary>
    public List<DriverLink> Links(IEnumerable<GpuCard> gpus)
    {
        var r = new List<DriverLink>();
        foreach (var g in gpus)
        {
            switch (g.Vendor)
            {
                case "nvidia":
                    r.Add(new("그래픽카드", $"{g.Name} — 엔비디아 앱 (자동으로 최신 드라이버)", "https://www.nvidia.com/ko-kr/software/nvidia-app/", "설치하면 엔비디아 앱이 새 드라이버를 알려 주고 바로 설치합니다"));
                    r.Add(new("그래픽카드", $"{g.Name} — 엔비디아 드라이버 직접 찾기", "https://www.nvidia.com/ko-kr/drivers/", "제품을 고르면 최신 드라이버를 받을 수 있습니다"));
                    break;
                case "amd":
                    r.Add(new("그래픽카드", $"{g.Name} — AMD 드라이버 (자동 감지 프로그램 포함)", "https://www.amd.com/ko/support/download/drivers.html", "'자동 감지 및 설치' 프로그램을 받으면 그래픽·칩셋 드라이버를 한 번에"));
                    break;
                case "intel":
                    r.Add(new("그래픽", $"{g.Name} — 인텔 드라이버 및 지원 도우미", "https://www.intel.co.kr/content/www/kr/ko/support/detect.html", "인텔 그래픽·와이파이·블루투스·칩셋 드라이버를 자동으로 찾아 설치"));
                    break;
            }
        }
        if (Cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase))
            r.Add(new("CPU·칩셋", $"{Cpu} — AMD 칩셋 드라이버", "https://www.amd.com/ko/support/download/drivers.html", "메인보드 칩셋(라이젠) 드라이버. 'Chipsets'에서 메인보드 칩셋(B650·X670 등)을 고르세요"));
        else if (Cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !r.Any(x => x.Url.Contains("intel.co.kr/content/www/kr/ko/support/detect")))
            r.Add(new("CPU·칩셋", $"{Cpu} — 인텔 드라이버 및 지원 도우미", "https://www.intel.co.kr/content/www/kr/ko/support/detect.html", "인텔 칩셋·관리 엔진·와이파이 드라이버를 자동으로 찾아 설치"));

        // 노트북·완제품 PC 는 PC 회사, 조립 PC 는 메인보드 회사
        var maker = (Laptop || !IsBoardOnly(PcMaker)) ? PcMaker : BoardMaker;
        var model = (Laptop || !IsBoardOnly(PcMaker)) ? PcModel : BoardModel;
        var m = maker.ToLowerInvariant();
        string what = Laptop ? "노트북" : IsBoardOnly(PcMaker) ? "메인보드" : "PC";
        if (m.Contains("samsung"))
        {
            r.Add(new(what, $"삼성 {model} — Samsung Update (자동 드라이버·BIOS 업데이트)", "ms-windows-store://pdp/?productid=9NQ3HDB99VBF", "삼성 노트북·PC 의 드라이버와 BIOS 를 한 번에 업데이트하는 삼성 공식 앱"));
            r.Add(new(what, $"삼성 {model} — 삼성전자 서비스 다운로드 자료실", "https://www.samsungsvc.co.kr/download", "모델명으로 드라이버·BIOS 를 직접 찾기"));
        }
        else if (m.Contains("lg")) r.Add(new(what, $"LG {model} — LG전자 드라이버", "https://www.lge.co.kr/support/software-driver", "모델명으로 찾기 (LG Update & Recovery 앱도 있음)"));
        else if (m.Contains("lenovo")) r.Add(new(what, $"레노버 {model} — Lenovo Vantage / 드라이버", "https://pcsupport.lenovo.com/kr/ko", "'제품 감지'로 이 PC 드라이버를 자동으로 찾기"));
        else if (m.Contains("dell")) r.Add(new(what, $"델 {model} — 드라이버 및 다운로드", "https://www.dell.com/support/home/ko-kr", "'PC 감지'로 드라이버 자동 찾기"));
        else if (m.Contains("hp") || m.Contains("hewlett")) r.Add(new(what, $"HP {model} — HP 드라이버", "https://support.hp.com/kr-ko/drivers", "'HP 지원 도우미'로 자동 업데이트"));
        else if (m.Contains("asus")) r.Add(new(what, $"ASUS {model} — ASUS 지원", "https://www.asus.com/kr/support/download-center/", "모델명으로 드라이버·BIOS 찾기 (MyASUS·Armoury Crate 앱도 있음)"));
        else if (m.Contains("micro-star") || m.Contains("msi")) r.Add(new(what, $"MSI {model} — MSI 지원", "https://kr.msi.com/support", "모델명으로 드라이버·BIOS 찾기 (MSI Center 앱도 있음)"));
        else if (m.Contains("gigabyte")) r.Add(new(what, $"기가바이트 {model} — GIGABYTE 지원", "https://www.gigabyte.com/kr/Support", "모델명으로 드라이버·BIOS 찾기 (GIGABYTE Control Center 앱도 있음)"));
        else if (m.Contains("asrock")) r.Add(new(what, $"ASRock {model} — ASRock 지원", "https://www.asrock.com/support/index.kr.asp", "모델명으로 드라이버·BIOS 찾기"));
        else if (m.Contains("acer")) r.Add(new(what, $"에이서 {model} — Acer 지원", "https://www.acer.com/kr-ko/support", "모델명으로 드라이버 찾기"));
        if (maker.Length > 0 && model.Length > 0)
            r.Add(new(what, $"{maker} {model} 드라이버 검색", G($"{maker} {model} 드라이버 다운로드"), "위에 없거나 모델 페이지를 바로 찾고 싶을 때"));
        r.Add(new("Windows", "Windows 업데이트 > 고급 옵션 > 선택적 업데이트", "ms-settings:windowsupdate-optionalupdates", "Windows 가 찾은 드라이버를 직접 보고 설치하는 곳"));
        return r;
    }

    static bool IsBoardOnly(string pcMaker) => string.IsNullOrWhiteSpace(pcMaker) || pcMaker.Contains("To Be Filled", StringComparison.OrdinalIgnoreCase) || pcMaker.Contains("System manufacturer", StringComparison.OrdinalIgnoreCase)
        || pcMaker.Contains("Default string", StringComparison.OrdinalIgnoreCase) || System.Text.RegularExpressions.Regex.IsMatch(pcMaker, "ASUSTeK COMPUTER INC\\.$|Micro-Star|Gigabyte|ASRock", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !pcMaker.Contains("Notebook");
}
