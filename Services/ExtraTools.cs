using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PcCare.Core;

namespace PcCare.Services;

// ====================================================================== 배터리 수명

public sealed class BatteryHealth
{
    public string Name = "", Maker = "", Chem = "";
    public long Design, Full;      // mWh
    public int Cycles = -1;
    public double Percent => Design > 0 ? Math.Min(100, Full * 100.0 / Design) : -1;
    public string Verdict => Percent < 0 ? "알 수 없음" : Percent >= 80 ? "좋음" : Percent >= 60 ? "닳음 (사용은 괜찮음)" : "많이 닳음 (교체 고려)";
}

/// <summary>노트북 배터리 수명: Windows 의 배터리 보고서(XML, 언어와 상관없음)에서 설계 용량과 지금 완충 용량을 비교</summary>
public static class BatteryTool
{
    public static bool HasBattery => SystemInformation.PowerStatus.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery;

    public static async Task<List<BatteryHealth>> ReadAsync()
    {
        var r = new List<BatteryHealth>();
        var xml = Path.Combine(Path.GetTempPath(), "pccare_battery.xml");
        try
        {
            if (File.Exists(xml)) File.Delete(xml);
            await Shell.Run("powercfg", $"/batteryreport /xml /output \"{xml}\"");
            if (!File.Exists(xml)) return r;
            var doc = XDocument.Load(xml);
            foreach (var b in doc.Descendants().Where(e => e.Name.LocalName == "Battery"))
            {
                string V(string n) => b.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value?.Trim() ?? "";
                var h = new BatteryHealth { Name = V("Id"), Maker = V("Manufacturer"), Chem = V("Chemistry") };
                long.TryParse(V("DesignCapacity"), out h.Design);
                long.TryParse(V("FullChargeCapacity"), out h.Full);
                if (int.TryParse(V("CycleCount"), out var c)) h.Cycles = c;
                if (h.Design > 0) r.Add(h);
            }
        }
        catch (Exception ex) { Log.Warn("배터리 보고서: " + ex.Message); }
        finally { try { File.Delete(xml); } catch { } }
        return r;
    }

    /// <summary>자세한 보고서(HTML, 최근 사용·용량 변화 그래프)를 만들어 열기</summary>
    public static async Task<string> OpenReportAsync()
    {
        var html = Path.Combine(AppInfo.DataDir, "battery-report.html");
        await Shell.Run("powercfg", $"/batteryreport /output \"{html}\"");
        if (!File.Exists(html)) return "보고서를 만들지 못했습니다.";
        Shell.Open(html);
        return "배터리 보고서를 열었습니다.";
    }
}

// ====================================================================== 프로그램 업데이트 (winget)

public sealed class AppUpdate
{
    public string Name = "", Id = "", Version = "", Available = "", Source = "";
}

/// <summary>Windows 기본 '앱 설치 관리자(winget)'로 설치된 프로그램의 새 버전을 찾고 업데이트</summary>
public static class WingetTool
{
    static string Exe => File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"))
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe") : "winget.exe";

    public static async Task<bool> AvailableAsync()
    {
        try { var o = await Shell.Capture(Exe, "--version", 15000); return Regex.IsMatch(o, @"v?\d+\.\d+"); } catch { return false; }
    }

    static readonly Regex Row = new(@"^(?<name>.+?)\s+(?<id>[A-Za-z0-9][\w.\-+]*\.[\w.\-+]+|[A-Z0-9]{12})\s+(?<ver>(?:<\s)?\S+)\s+(?<av>\S+)\s+(?<src>winget|msstore)\s*$");

    public static async Task<List<AppUpdate>> ListAsync(Action<string> log = null)
    {
        var sb = new StringBuilder();
        await Shell.Run(Exe, "upgrade --include-unknown --accept-source-agreements --disable-interactivity", l => sb.AppendLine(l), default, Encoding.UTF8);
        var r = new List<AppUpdate>();
        foreach (var raw in sb.ToString().Split('\n'))
        {
            var line = raw.Split('\r').Last().TrimEnd();   // 진행 표시(\r) 뒤 마지막 부분만
            var m = Row.Match(line);
            if (!m.Success) continue;
            var name = m.Groups["name"].Value.Trim();
            if (name.StartsWith("-") || name.Length == 0) continue;
            r.Add(new AppUpdate { Name = name, Id = m.Groups["id"].Value, Version = m.Groups["ver"].Value, Available = m.Groups["av"].Value, Source = m.Groups["src"].Value });
        }
        log?.Invoke($"업데이트할 수 있는 프로그램 {r.Count}개");
        if (r.Count == 0) // 왜 없는지 볼 수 있게 winget 이 보낸 말을 그대로 (진행 표시 줄은 빼고)
            foreach (var l in sb.ToString().Split('\n').Select(x => x.Split('\r').Last().Trim()).Where(x => x.Length > 1 && !x.All(c => "-\\|/█▒ ".Contains(c))).Take(15))
                log?.Invoke("  winget: " + l);
        return r;
    }

    /// <summary>하나 업데이트. 성공하면 null, 실패하면 이유</summary>
    public static async Task<string> UpgradeAsync(AppUpdate a, Action<string> log, CancellationToken ct)
    {
        int code = await Shell.Run(Exe, $"upgrade --id \"{a.Id}\" -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity",
            l => { var s = l.Split('\r').Last().Trim(); if (s.Length > 2 && !Regex.IsMatch(s, @"^[\s\-\\|/█▒]+$")) log?.Invoke("   " + s); }, ct, Encoding.UTF8);
        return code == 0 ? null : $"코드 {code}" + (code == unchecked((int)0x8A150011) ? " (설치 프로그램이 실행 중이거나 사용 중)" : code == unchecked((int)0x8A15002B) ? " (업데이트할 것 없음)" : "");
    }
}

// ====================================================================== 부팅 시간

public sealed class BootRecord
{
    public DateTime When;
    public double Seconds, MainSeconds, PostSeconds;
}

/// <summary>Windows 성능 진단 기록(이벤트 100)에서 최근 부팅 시간 읽기 (관리자 필요)</summary>
public static class BootTimeTool
{
    public static async Task<List<BootRecord>> ReadAsync()
    {
        const string ps = """
            $e = Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Diagnostics-Performance/Operational'; Id=100} -MaxEvents 15 -ErrorAction Stop
            $e | ForEach-Object {
              $x = [xml]$_.ToXml(); $d = @{}; $x.Event.EventData.Data | ForEach-Object { $d[$_.Name] = $_.'#text' }
              [pscustomobject]@{ T = $_.TimeCreated.ToString('o'); B = [int]$d['BootTime']; M = [int]$d['MainPathBootTime']; P = [int]$d['BootPostBootTime'] }
            } | ConvertTo-Json -Compress
            """;
        var r = new List<BootRecord>();
        var o = await Shell.PowerShell(ps, 45000);
        var json = o.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("[") || l.StartsWith("{"));
        if (json == null) throw new Exception(o.Contains("Access") || o.Contains("액세스") || o.Contains("권한") ? "관리자 권한이 필요합니다." : "부팅 기록이 없습니다.");
        using var doc = JsonDocument.Parse(json);
        IEnumerable<JsonElement> items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray() : new[] { doc.RootElement };
        foreach (var e in items)
            r.Add(new BootRecord
            {
                When = DateTime.Parse(e.GetProperty("T").GetString()!),
                Seconds = e.GetProperty("B").GetInt32() / 1000.0,
                MainSeconds = e.GetProperty("M").GetInt32() / 1000.0,
                PostSeconds = e.GetProperty("P").GetInt32() / 1000.0
            });
        return r;
    }

    /// <summary>빠른 시작(하이브리드 종료) 켜짐 여부. null = 알 수 없음</summary>
    public static bool? FastStartup
    {
        get
        {
            try
            {
                using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
                return k?.GetValue("HiberbootEnabled") is int v ? v == 1 : null;
            }
            catch { return null; }
        }
    }

    public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);
}
