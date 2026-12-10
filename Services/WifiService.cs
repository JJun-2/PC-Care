using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>PC Care 가 바꾼 와이파이 관련 설정 (되돌리기용)</summary>
public sealed class WifiChange
{
    public string Kind { get; set; } = "";     // power | pm | adv | tcp | do | dns
    public string Target { get; set; } = "";   // 어댑터 이름 / 인터페이스 번호 / 전원 하위 그룹
    public string Key { get; set; } = "";      // 고급 속성 키워드
    public string Old { get; set; } = "";      // 원래 값
    public string Title { get; set; } = "";
    public DateTime When { get; set; } = DateTime.Now;
}

public sealed class SpeedRecord
{
    public DateTime When { get; set; } = DateTime.Now;
    public double Down { get; set; }   // Mbps
    public double Up { get; set; }
    public double PingGw { get; set; } = -1;
    public double PingNet { get; set; } = -1;
    public double Jitter { get; set; } = -1;
    public double Loss { get; set; }   // %
    public string Ssid { get; set; } = "";
    public string Band { get; set; } = "";
    public int Signal { get; set; }
    public int Link { get; set; }       // 무선 연결 속도 Mbps
}

public sealed class DnsResult
{
    public string Name = "", Address = "";
    public double Ms = -1;   // 평균 (실패면 -1)
    public int Fail;
    public bool Current;
}

/// <summary>
/// 와이파이 점검·최적화.
/// 공유기·통신사가 주는 속도 이상으로 빨라지게 할 수는 없지만, PC 쪽에서 속도를 깎는 것들을 찾아 고칩니다:
/// 무선 어댑터 절전, 전원 옵션의 무선 절전, 어댑터 고급 설정(송신 출력·5GHz 선호·MIMO 절전·무선 표준 제한),
/// TCP 수신 창 자동 조정, 업데이트를 인터넷의 다른 PC 로 올려주기, 느린 DNS, 오래된 드라이버.
/// 공유기 채널 혼잡·약한 신호·2.4GHz 연결은 고칠 방법을 안내합니다.
/// 바꾼 설정은 모두 기록해 두고 '원래대로 되돌리기'로 되돌립니다.
/// </summary>
public sealed class WifiService
{
    readonly AppHost H;
    public WifiService(AppHost h) => H = h;

    public WifiLink Link { get; private set; }
    public List<WifiBss> Nearby { get; set; } = new();
    public List<HealthFinding> Findings { get; private set; } = new();
    public List<string> Ok { get; private set; } = new();
    public List<DnsResult> LastDns { get; private set; } = new();
    public AdapterInfo Adapter { get; private set; }

    const string WifiPowerSetting = "12bbebe6-58d6-4636-95bb-3217ef867c1a"; // 전원 옵션 > 무선 어댑터 설정 > 절전 모드

    public static readonly (string name, string a, string b)[] DnsList =
    {
        ("Cloudflare", "1.1.1.1", "1.0.0.1"),
        ("Google", "8.8.8.8", "8.8.4.4"),
        ("Quad9", "9.9.9.9", "149.112.112.112"),
        ("KT", "168.126.63.1", "168.126.63.2"),
        ("SK브로드밴드", "210.220.163.82", "219.250.36.130"),
        ("LG유플러스", "164.124.101.2", "203.248.252.2"),
    };

    // ================================================================== 어댑터 정보

    public sealed class AdvProp { public string DisplayName = "", DisplayValue = "", Keyword = ""; public List<string> Valid = new(); }

    public sealed class AdapterInfo
    {
        public string Name = "";
        public int Index;
        public DateTime? DriverDate;
        public string DriverVersion = "", DriverProvider = "";
        public string AllowTurnOff = "";   // Enabled / Disabled / ""
        public string AutoTuning = "";
        public List<AdvProp> Adv = new();
        public HashSet<string> Supported = new(); // ax, ac, n ...
    }

    /// <summary>어댑터 GUID → Windows 어댑터 이름 (예: Wi-Fi 2)</summary>
    public static string NicName(Guid g)
    {
        try { return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => Guid.TryParse(x.Id, out var id) && id == g)?.Name; }
        catch { return null; }
    }

    public static string Q(string s) => "'" + (s ?? "").Replace("'", "''") + "'";

    public static async Task<AdapterInfo> ReadAdapterAsync(Guid g)
    {
        var ps = $$"""
            $a = Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.InterfaceGuid -eq '{{g.ToString("B")}}' } | Select-Object -First 1
            if (-not $a) { '{}'; return }
            $adv = @(Get-NetAdapterAdvancedProperty -Name $a.Name -ErrorAction SilentlyContinue | ForEach-Object {
              [pscustomobject]@{ D = [string]$_.DisplayName; V = [string]$_.DisplayValue; K = [string]$_.RegistryKeyword; L = @($_.ValidDisplayValues | ForEach-Object { [string]$_ }) } })
            $pm = Get-NetAdapterPowerManagement -Name $a.Name -ErrorAction SilentlyContinue
            $tcp = (Get-NetTCPSetting -SettingName Internet -ErrorAction SilentlyContinue).AutoTuningLevelLocal
            [pscustomobject]@{ Name = $a.Name; Index = $a.ifIndex; Date = [string]$a.DriverDate; Ver = [string]$a.DriverVersion; Prov = [string]$a.DriverProvider;
              Allow = [string]$pm.AllowComputerToTurnOffDevice; Tcp = [string]$tcp; Adv = $adv } | ConvertTo-Json -Depth 4 -Compress
            """;
        var info = new AdapterInfo();
        try
        {
            var o = await Shell.PowerShell(ps, 45000);
            var line = o.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("{")) ?? "{}";
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            info.Name = S("Name");
            if (r.TryGetProperty("Index", out var ix) && ix.ValueKind == JsonValueKind.Number) info.Index = ix.GetInt32();
            if (DateTime.TryParse(S("Date"), out var dd)) info.DriverDate = dd;
            info.DriverVersion = S("Ver"); info.DriverProvider = S("Prov");
            info.AllowTurnOff = S("Allow"); info.AutoTuning = S("Tcp");
            if (r.TryGetProperty("Adv", out var adv) && adv.ValueKind == JsonValueKind.Array)
                foreach (var a in adv.EnumerateArray())
                {
                    var p = new AdvProp
                    {
                        DisplayName = a.GetProperty("D").GetString() ?? "",
                        DisplayValue = a.GetProperty("V").GetString() ?? "",
                        Keyword = a.GetProperty("K").GetString() ?? ""
                    };
                    if (a.TryGetProperty("L", out var l) && l.ValueKind == JsonValueKind.Array)
                        p.Valid = l.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
                    info.Adv.Add(p);
                }
        }
        catch (Exception ex) { Log.Warn("와이파이 어댑터 정보: " + ex.Message); }
        try
        {
            var d = await Shell.Capture("netsh", "wlan show drivers", 15000);
            // 어댑터가 여러 개면 블록마다 나옴 → 이 어댑터 블록만 (다른 어댑터의 Wi-Fi 6 을 이 어댑터 것으로 착각하지 않게)
            var blocks = Regex.Split(d, @"(?m)^\s*(?=(?:Interface name|인터페이스 이름)\s*:)");
            var mine = blocks.FirstOrDefault(b => info.Name.Length > 0 && Regex.IsMatch(b, @"^(?:Interface name|인터페이스 이름)\s*:\s*" + Regex.Escape(info.Name) + @"\s*$", RegexOptions.Multiline))
                       ?? (blocks.Count(b => Regex.IsMatch(b, @"^(?:Interface name|인터페이스 이름)\s*:", RegexOptions.Multiline)) <= 1 ? d : "");
            foreach (Match m in Regex.Matches(mine, @"802\.11(be|ax|ac|n|a|g|b)\b")) info.Supported.Add(m.Groups[1].Value);
        }
        catch { }
        return info;
    }

    // ================================================================== 고급 속성 규칙

    public static readonly Regex Off = new(@"^(disabled?|off|사용 ?안 ?함|사용 안함|끄기|꺼짐|no smps|smps 없음|none|없음)$", RegexOptions.IgnoreCase);
    public static readonly Regex On = new(@"^(enabled?|on|사용|사용함|켜기|켜짐)$", RegexOptions.IgnoreCase);

    sealed class AdvRule
    {
        public string Id, Title, Detail, FixText;
        public Severity Sev = Severity.Warning;
        public bool Recommended = true;
        public Func<AdvProp, bool> Match;
        public Func<AdvProp, string> Pick; // 바꿀 값 (지금이 이미 좋으면 null)
    }

    public static string First(IEnumerable<string> vals, params string[] patterns)
    {
        foreach (var pat in patterns)
        {
            var re = new Regex(pat, RegexOptions.IgnoreCase);
            var v = vals.FirstOrDefault(x => re.IsMatch(x));
            if (v != null) return v;
        }
        return null;
    }

    static int StdScore(string v)
    {
        var s = v.ToLowerInvariant();
        if (Off.IsMatch(v.Trim())) return 0;
        int sc = 0;
        if (s.Contains("be") && s.Contains("802.11")) sc = 50;
        else if (s.Contains("ax") || s.Contains("wi-fi 6") || s.Contains("wifi 6")) sc = 40;
        else if (s.Contains("ac")) sc = 30;
        else if (Regex.IsMatch(s, @"(11n|/n\b|\bn\b)")) sc = 20;
        else if (Regex.IsMatch(s, @"(11g|\bg\b)")) sc = 10;
        if (On.IsMatch(v.Trim()) || s.Contains("auto") || s.Contains("자동")) sc = Math.Max(sc, 5);
        return sc;
    }

    List<AdvRule> Rules(bool fiveGhzNearby, bool on24) => new()
    {
        new AdvRule
        {
            Id = "adv.mimo", Title = "무선 어댑터 MIMO 절전 켜짐",
            Detail = "안테나 일부를 꺼서 전기를 아끼는 설정입니다. 켜져 있으면 속도가 낮게 나올 수 있습니다.",
            FixText = "MIMO 절전 끄기",
            Match = p => p.Keyword.Contains("MIMOPowerSave", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(p.DisplayName, "MIMO", RegexOptions.IgnoreCase),
            Pick = p => Regex.IsMatch(p.DisplayValue, "no smps|없음|disable|사용 ?안", RegexOptions.IgnoreCase) ? null
                : First(p.Valid, "no smps", "smps.*없음", "없음", "disable", "사용 ?안")
        },
        new AdvRule
        {
            Id = "adv.txpower", Title = "무선 송신 출력이 최대가 아님",
            Detail = "PC 가 공유기로 보내는 전파 세기입니다. 낮으면 멀리 있을 때 업로드·반응 속도가 떨어집니다.",
            FixText = "송신 출력 최고로",
            Match = p => Regex.IsMatch(p.Keyword, "TxPower|TransmitPower", RegexOptions.IgnoreCase) || Regex.IsMatch(p.DisplayName, "transmit power|전송 전력|송신 전력|송신 출력", RegexOptions.IgnoreCase),
            Pick = p =>
            {
                var best = First(p.Valid, "highest", "최고", "^100", "100%", "maximum", "최대", "high", "높음");
                return best == null || best == p.DisplayValue ? null : best;
            }
        },
        new AdvRule
        {
            Id = "adv.band", Title = "5GHz 를 쓸 수 있는데 2.4GHz 를 우선함",
            Detail = "같은 공유기의 5GHz 신호가 보입니다. 5GHz 가 보통 2~5배 빠르고 덜 붐빕니다. (벽 너머로는 2.4GHz 가 더 멀리 가니 신호가 약하면 그대로 두세요)",
            FixText = "5GHz 대역 우선",
            Match = p => fiveGhzNearby && on24 && (Regex.IsMatch(p.Keyword, "PreferredBand|BandPreference|RoamingPreferredBandType", RegexOptions.IgnoreCase)
                || Regex.IsMatch(p.DisplayName, "prefer.*band|band.*prefer|선호.*대역|대역.*선호", RegexOptions.IgnoreCase)),
            Pick = p =>
            {
                if (Regex.IsMatch(p.DisplayValue, @"5\s?g", RegexOptions.IgnoreCase) && !p.DisplayValue.Contains("2.4")) return null;
                return p.Valid.FirstOrDefault(v => Regex.IsMatch(v, @"5\s?g", RegexOptions.IgnoreCase) && !v.Contains("2.4") && !Regex.IsMatch(v, @"6\s?g", RegexOptions.IgnoreCase));
            }
        },
        new AdvRule
        {
            Id = "adv.psm", Title = "무선 어댑터 자체 절전 기능 켜짐",
            Detail = "어댑터가 쉬는 틈마다 전파를 꺼서 반응이 느려지거나 끊길 수 있습니다.",
            FixText = "어댑터 절전 끄기",
            Match = p => !Regex.IsMatch(p.DisplayName + p.Keyword, "MIMO|wake|깨우", RegexOptions.IgnoreCase)
                && (Regex.IsMatch(p.DisplayName, @"^(power ?sav(e|ing)( mode)?|절전 모드|전원 절약( 모드)?|u-?apsd)", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(p.Keyword, @"^\*?PowerSav(e|ing)Mode$|^PSPXlinkMode$", RegexOptions.IgnoreCase)),
            Pick = p => Off.IsMatch(p.DisplayValue.Trim()) || Regex.IsMatch(p.DisplayValue, "max.*perf|최대 성능", RegexOptions.IgnoreCase) ? null
                : First(p.Valid, "max.*perf", "최대 성능", @"^(disabled?|off|사용 ?안 ?함|끄기)$")
        },
        new AdvRule
        {
            Id = "adv.std", Title = "무선 표준이 낮게 제한됨",
            Detail = "어댑터 설정에서 802.11ax/ac 같은 빠른 표준이 꺼져 있거나 낮은 표준으로 묶여 있습니다.",
            FixText = "가장 빠른 표준 사용",
            Match = p => Regex.IsMatch(p.DisplayName, @"802\.11(be|ax|ac|n)|wireless mode|무선 모드|he mode|vht", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(p.DisplayName, "channel width|채널 폭|bandwidth|대역폭|wmm|qos|greenfield|guard|stbc|ldpc", RegexOptions.IgnoreCase),
            Pick = p =>
            {
                if (p.Valid.Count == 0) return null;
                var best = p.Valid.OrderByDescending(StdScore).First();
                return StdScore(best) > StdScore(p.DisplayValue) ? best : null;
            }
        },
        new AdvRule
        {
            Id = "adv.coalesce", Title = "패킷 병합 켜짐 (게임·통화 반응 조금 늦음)", Sev = Severity.Info, Recommended = false,
            Detail = "받은 데이터를 모아서 한 번에 처리해 전기를 아끼는 기능입니다. 끄면 반응이 조금 빨라지고 전기를 조금 더 씁니다.",
            FixText = "패킷 병합 끄기",
            Match = p => Regex.IsMatch(p.DisplayName, "packet coalescing|패킷 병합|패킷 통합", RegexOptions.IgnoreCase) || p.Keyword.Contains("PacketCoalescing", StringComparison.OrdinalIgnoreCase),
            Pick = p => Off.IsMatch(p.DisplayValue.Trim()) ? null : First(p.Valid, @"^(disabled?|off|사용 ?안 ?함|끄기)$")
        },
        new AdvRule
        {
            Id = "adv.booster", Title = "처리량 부스터 꺼짐", Sev = Severity.Info, Recommended = false,
            Detail = "이 PC 가 공유기를 더 많이 쓰게 해서 큰 파일 내려받기가 빨라집니다. 같은 공유기를 쓰는 다른 기기는 조금 느려질 수 있습니다.",
            FixText = "처리량 부스터 켜기",
            Match = p => Regex.IsMatch(p.DisplayName, "throughput booster|처리량 부스터|처리량 향상", RegexOptions.IgnoreCase) || p.Keyword.Contains("ThroughputBooster", StringComparison.OrdinalIgnoreCase),
            Pick = p => On.IsMatch(p.DisplayValue.Trim()) ? null : First(p.Valid, @"^(enabled?|on|사용|켜기)$")
        },
    };

    // ================================================================== 점검

    public async Task<List<HealthFinding>> ScanAsync(Action<string> log, CancellationToken ct)
    {
        var f = new List<HealthFinding>();
        var ok = new List<string>();
        void Step(int pct, string name) { H.SetProgress(pct, name); log?.Invoke("· " + name); }

        Step(5, "와이파이 연결 확인");
        Link = await Task.Run(WlanApi.Current, ct);
        if (Link == null)
        {
            Findings = new(); Ok = new() { "무선(와이파이) 어댑터가 없습니다. 유선 연결이면 '점검·복구'의 인터넷 점검을 쓰세요." };
            return Findings;
        }
        if (Link.NoPermission)
            f.Add(new HealthFinding { Id = "wifi.perm", Title = "위치 권한이 꺼져 있어 와이파이 정보를 읽지 못함", Sev = Severity.Warning, Recommended = false,
                Detail = "Windows 11 은 위치 권한이 있어야 프로그램이 와이파이 이름·신호·주변 와이파이를 볼 수 있습니다. 설정 > 개인 정보 및 보안 > 위치에서 '위치 서비스'와 '데스크톱 앱이 위치에 액세스하도록 허용'을 켠 뒤 다시 점검하세요. (위치가 PC Care 밖으로 보내지지는 않습니다)",
                Guide = true, FixText = "위치 설정 열기", Fix = (_, _) => { Shell.Open("ms-settings:privacy-location"); return Task.FromResult("위치 설정을 열었습니다. 켠 뒤 다시 점검하세요"); } });
        if (!Link.Connected)
            f.Add(new HealthFinding { Id = "wifi.off", Title = "와이파이에 연결되어 있지 않음", Sev = Severity.Critical, Detail = "작업 표시줄 오른쪽 와이파이 아이콘에서 연결한 뒤 다시 점검하세요.", Fix = null });

        Step(15, "주변 와이파이 찾기");
        Nearby = await WlanApi.ScanAsync(Link.InterfaceGuid);
        ct.ThrowIfCancellationRequested();
        if (Link.Connected && Link.FreqKhz == 0)
        {
            var me = Nearby.FirstOrDefault(b => b.Bssid == Link.Bssid);
            if (me != null) Link.FreqKhz = me.FreqKhz;
        }

        Step(30, "무선 어댑터 설정 읽기");
        Adapter = await ReadAdapterAsync(Link.InterfaceGuid);
        ct.ThrowIfCancellationRequested();
        var A = Adapter;
        bool admin = SysInfo.IsAdmin;

        if (Link.Connected)
        {
            // 신호
            if (Link.Signal < 40)
                f.Add(new HealthFinding { Id = "wifi.signal", Title = $"신호가 약함 ({Link.Signal}%)", Sev = Severity.Critical,
                    Detail = "약한 신호는 속도를 가장 크게 떨어뜨립니다. 공유기와 가깝게, 벽·철문·어항·전자레인지를 피하고, 공유기를 바닥보다 높은 곳 가운데 쪽에 두세요. 집이 넓으면 메시(Mesh) 공유기나 중계기가 효과가 큽니다." });
            else if (Link.Signal < 60)
                f.Add(new HealthFinding { Id = "wifi.signal", Title = $"신호가 보통 이하 ({Link.Signal}%)", Sev = Severity.Warning,
                    Detail = "공유기와 PC 사이 벽을 줄이거나 공유기 위치를 높이면 속도가 올라갑니다. 공유기 안테나는 세워 두세요." });
            else ok.Add($"신호 {Link.Signal}%");

            // 대역
            var same5 = Nearby.Where(b => b.Ssid == Link.Ssid && b.Band is "5GHz" or "6GHz").OrderByDescending(b => b.Quality).FirstOrDefault();
            var other5 = Nearby.Where(b => b.Ssid != Link.Ssid && b.Band == "5GHz" && b.Ssid.Length > 0 && (b.Ssid.Contains(Link.Ssid) || Link.Ssid.Contains(b.Ssid.Replace("_5G", "").Replace("-5G", "")))).OrderByDescending(b => b.Quality).FirstOrDefault();
            bool on24 = Link.Band == "2.4GHz";
            if (on24 && same5 == null && other5 != null)
                f.Add(new HealthFinding { Id = "wifi.5g", Title = $"5GHz 와이파이 '{other5.Ssid}' 가 따로 있음", Sev = Severity.Warning,
                    Detail = $"지금 2.4GHz '{Link.Ssid}' 에 연결되어 있습니다. 같은 공유기의 5GHz 이름(신호 {other5.Quality}%)으로 연결하면 보통 훨씬 빠릅니다. 작업 표시줄 와이파이 목록에서 '{other5.Ssid}' 를 고르고 '자동으로 연결'을 켜세요.",
                    Guide = true, FixText = "와이파이 목록 열기", Recommended = false, Fix = (_, _) => { Shell.Open("ms-availablenetworks:"); return Task.FromResult("와이파이 목록을 열었습니다"); } });
            else if (!on24) ok.Add($"{Link.Band} 사용 중");

            // 혼잡
            if (on24 && Link.Channel > 0)
            {
                int Crowd(int ch) => Nearby.Count(b => b.Band == "2.4GHz" && b.Bssid != Link.Bssid && Math.Abs(b.Channel - ch) <= 4 && b.Quality >= 25);
                int now = Crowd(Link.Channel);
                var best = new[] { 1, 6, 11 }.OrderBy(Crowd).First();
                if (now >= 6)
                    f.Add(new HealthFinding { Id = "wifi.crowd", Title = $"2.4GHz 채널 {Link.Channel} 이 붐빔 (겹치는 와이파이 {now}개)", Sev = Severity.Warning,
                        Detail = $"주변 와이파이가 같은 채널을 나눠 쓰면 속도가 줄어듭니다. 공유기 관리 화면(보통 192.168.0.1 또는 192.168.1.1)에서 무선 채널을 {best}번(겹치는 와이파이 {Crowd(best)}개)으로 바꾸거나 5GHz 를 쓰세요.",
                        Guide = true, FixText = "공유기 관리 화면 열기", Recommended = false, Fix = (_, _) => { var gw = Gateway(); if (gw != null) Shell.Open("http://" + gw); return Task.FromResult(gw == null ? "공유기 주소를 찾지 못했습니다" : $"공유기 관리 화면을 열었습니다 (http://{gw})"); } });
                else ok.Add($"채널 {Link.Channel} 혼잡도 보통");
            }
            else if (Link.Band == "5GHz" && Link.Channel > 0)
            {
                int same = Nearby.Count(b => b.Band == "5GHz" && b.Bssid != Link.Bssid && b.Channel == Link.Channel && b.Quality >= 30);
                if (same >= 4)
                    f.Add(new HealthFinding { Id = "wifi.crowd5", Title = $"5GHz 채널 {Link.Channel} 을 쓰는 와이파이가 많음 ({same}개)", Sev = Severity.Info,
                        Detail = "공유기 관리 화면에서 5GHz 채널을 '자동'이나 덜 쓰는 채널(36·149 등)로 바꾸면 나아질 수 있습니다." });
            }

            // 무선 어댑터 2개 이상이 동시에 연결
            bool dualCovers = false;
            var linked = WlanApi.All().Where(l => l.Connected && !l.NoPermission).ToList();
            if (linked.Count >= 2)
            {
                var best = linked.OrderByDescending(l => l.PhyType).ThenByDescending(l => l.Band == "2.4GHz" ? 0 : 1).ThenByDescending(l => l.RxMbps).ThenByDescending(l => l.Signal).First();
                var slow = linked.Where(l => l != best).ToList();
                bool usingBest = best.InterfaceGuid == Link.InterfaceGuid;
                string Desc(WifiLink l) => $"· {l.Adapter}: '{l.Ssid}' {l.Band} {l.Standard}, 무선 속도 {l.RxMbps} Mbps, 신호 {l.Signal}%" + (l.InterfaceGuid == Link.InterfaceGuid ? "  ← 지금 인터넷이 이쪽으로 나감" : "");
                var list = string.Join("\n", linked.Select(Desc));
                int bestIdx = WlanApi.IfIndexOf(best.InterfaceGuid);
                var slowIdx = slow.Select(l => (l, idx: WlanApi.IfIndexOf(l.InterfaceGuid))).Where(x => x.idx > 0).ToList();
                dualCovers = !usingBest || best.PhyType > Link.PhyType;
                f.Add(new HealthFinding
                {
                    Id = "wifi.dual", Admin = true, Recommended = !usingBest, Sev = usingBest ? Severity.Info : Severity.Warning,
                    Title = usingBest ? $"와이파이 어댑터 {linked.Count}개가 함께 연결됨 (빠른 {best.Standard} 쪽을 쓰는 중)"
                                      : $"인터넷이 느린 어댑터({Link.Standard})로 나가고 있음 — {best.Standard} 어댑터가 따로 연결돼 있음",
                    Detail = $"이 PC 에 무선 어댑터가 {linked.Count}개 꽂혀 있고 모두 연결돼 있습니다.\n{list}\n" +
                             (usingBest ? "지금은 빠른 쪽을 쓰고 있지만, Windows 가 상황에 따라 느린 쪽으로 바꿀 수 있습니다. 고치면 빠른 어댑터를 항상 먼저 쓰도록 고정합니다."
                                        : $"고치면 '{best.Adapter}'({best.Standard})를 항상 먼저 쓰도록 우선순위를 바꿉니다. 느린 어댑터는 연결된 채로 예비로 남습니다. (쓰지 않는 어댑터는 빼 두는 게 가장 좋습니다)"),
                    FixText = "빠른 어댑터를 먼저 쓰기",
                    Fix = bestIdx <= 0 ? null : async (o, ct2) =>
                    {
                        foreach (var (idx, metric) in new[] { (bestIdx, 15) }.Concat(slowIdx.Select(x => (x.idx, 75))))
                        {
                            var old = (await Shell.PowerShell($"$i = Get-NetIPInterface -InterfaceIndex {idx} -AddressFamily IPv4 -ErrorAction SilentlyContinue; if ($i) {{ \"$($i.AutomaticMetric)|$($i.InterfaceMetric)\" }}", 20000)).Trim();
                            var res = await Shell.PowerShell($"Set-NetIPInterface -InterfaceIndex {idx} -InterfaceMetric {metric} -ErrorAction Stop; 'ok'", 20000, o);
                            if (!res.Contains("ok")) throw new Exception("우선순위를 바꾸지 못했습니다 (관리자 권한이 필요합니다)");
                            var parts = old.Split('|');
                            Record(new WifiChange { Kind = "metric", Target = idx.ToString(), Old = parts.Length == 2 && parts[0].StartsWith("Enabled", StringComparison.OrdinalIgnoreCase) ? "auto" : parts.Length == 2 ? parts[1] : "auto",
                                Title = $"어댑터 우선순위 (인터페이스 {idx}) → {metric}" });
                        }
                        await Task.Delay(1500);
                        return $"이제 인터넷이 '{best.Adapter}'({best.Standard})로 먼저 나갑니다";
                    }
                });
                foreach (var (sl, idx) in slowIdx)
                {
                    var s0 = sl; var sName = NicName(sl.InterfaceGuid);
                    if (string.IsNullOrEmpty(sName)) continue;
                    f.Add(new HealthFinding
                    {
                        Id = "wifi.dualoff." + idx, Admin = true, Recommended = false, Sev = Severity.Info,
                        Title = $"쓰지 않는 무선 어댑터 끄기: {s0.Adapter} ({s0.Standard})",
                        Detail = $"같은 와이파이에 두 어댑터가 함께 붙어 있으면 공유기 자리를 하나 더 차지하고 전파도 서로 방해합니다. 쓰지 않으면 이 어댑터를 꺼 둡니다 (USB 를 뽑는 것과 같음). '원래대로 되돌리기'로 다시 켤 수 있습니다.",
                        FixText = "이 어댑터 끄기",
                        Fix = async (o, ct2) =>
                        {
                            var res = await Shell.PowerShell($"Disable-NetAdapter -Name {Q(sName)} -Confirm:$false -ErrorAction Stop; 'ok'", 30000, o);
                            if (!res.Contains("ok")) throw new Exception("어댑터를 끄지 못했습니다 (관리자 권한이 필요합니다)");
                            Record(new WifiChange { Kind = "disable", Target = sName, Old = "on", Title = $"어댑터 끔: {s0.Adapter}" });
                            return $"'{s0.Adapter}' 를 껐습니다";
                        }
                    });
                }
            }

            // 표준
            bool canAx = A.Supported.Contains("ax") || A.Supported.Contains("be");
            bool canAc = canAx || A.Supported.Contains("ac");
            if (Link.PhyType > 0 && Link.PhyType <= 7 && canAc && !dualCovers)
                f.Add(new HealthFinding { Id = "wifi.std", Title = $"{Link.Standard} 로 연결됨 (이 어댑터는 {(canAx ? "Wi-Fi 6" : "Wi-Fi 5")} 가능)", Sev = Severity.Info,
                    Detail = on24
                        ? (canAx ? "공유기가 2.4GHz 에서 Wi-Fi 6 을 켜지 않았을 수 있습니다. 공유기 관리 화면에서 2.4GHz 무선 모드를 802.11ax 포함으로 바꾸거나 5GHz 로 연결하세요."
                                 : $"이 어댑터({Link.Adapter})는 Wi-Fi 5(ac) 어댑터라 2.4GHz 에서는 Wi-Fi 4 까지만 됩니다 (ac 는 5GHz 전용). 공유기의 5GHz 로 연결해야 Wi-Fi 5 속도가 납니다.")
                        : "공유기가 오래된 모델일 수 있습니다. Wi-Fi 5(ac) 이상 공유기로 바꾸면 크게 빨라집니다." });
            else if (Link.PhyType >= 8) ok.Add(Link.Standard);
        }

        // 고급 속성
        bool fiveNearby = Link.Connected && Nearby.Any(b => b.Ssid == Link.Ssid && b.Band is "5GHz" or "6GHz");
        bool on24now = Link.Connected && Link.Band == "2.4GHz";
        foreach (var rule in Rules(fiveNearby, on24now))
        {
            var p = A.Adv.FirstOrDefault(rule.Match);
            if (p == null) continue;
            var target = rule.Pick(p);
            if (target == null || target == p.DisplayValue) { if (rule.Recommended) ok.Add($"{p.DisplayName}: {p.DisplayValue}"); continue; }
            var prop = p; var name = A.Name; var tv = target; var r0 = rule;
            f.Add(new HealthFinding
            {
                Id = rule.Id, Title = rule.Title, Sev = rule.Sev, Recommended = rule.Recommended, Admin = true,
                Detail = $"{rule.Detail}\n지금: {p.DisplayName} = {p.DisplayValue} → {tv}",
                FixText = rule.FixText,
                Fix = async (o, ct2) =>
                {
                    var res = await SetAdvAsync(name, prop.Keyword, tv, o);
                    if (res == null)
                    {
                        Record(new WifiChange { Kind = "adv", Target = name, Key = prop.Keyword, Old = prop.DisplayValue, Title = $"{prop.DisplayName}: {prop.DisplayValue} → {tv}" });
                        MarkRestart(name);
                        return $"{prop.DisplayName}: {tv}";
                    }
                    throw new Exception(res);
                }
            });
        }

        Step(50, "절전 설정 확인");
        // 어댑터 전원 관리 (전원 절약을 위해 이 장치를 끌 수 있음)
        if (A.AllowTurnOff.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
        {
            var name = A.Name;
            f.Add(new HealthFinding
            {
                Id = "wifi.pm", Title = "Windows 가 절전하려고 와이파이 어댑터를 끌 수 있음", Admin = true,
                Detail = "잠깐 쉬었다가 돌아오면 와이파이가 끊기거나 느리게 다시 붙는 원인입니다.",
                FixText = "어댑터 끄기 허용 해제",
                Fix = async (o, _) =>
                {
                    var r = await Shell.PowerShell($"Set-NetAdapterPowerManagement -Name {Q(name)} -AllowComputerToTurnOffDevice Disabled -NoRestart -ErrorAction Stop; 'OK'", 30000, o);
                    if (!r.Contains("OK")) throw new Exception(r);
                    Record(new WifiChange { Kind = "pm", Target = name, Old = "Enabled", Title = $"'{name}' 어댑터 끄기 허용 해제" });
                    MarkRestart(name);
                    return "어댑터 끄기 허용 해제";
                }
            });
        }
        else if (A.AllowTurnOff.Length > 0) ok.Add("어댑터 자동 꺼짐 없음");

        // 전원 옵션의 무선 절전
        var wp = await WifiPowerAsync();
        if (wp != null && wp.Value.ac > 0)
        {
            var (sub, ac, dc) = wp.Value;
            f.Add(new HealthFinding
            {
                Id = "wifi.power", Title = "전원 옵션에서 무선 어댑터 절전 켜짐",
                Detail = $"전원 연결 시 무선 절전 단계 {ac} (0 = 최대 성능). 절전 단계가 높으면 반응이 늦고 속도가 오르내립니다.",
                FixText = "무선 어댑터 최대 성능",
                Fix = async (o, _) =>
                {
                    int newDc = Math.Min(dc, 1); // 배터리일 때는 약한 절전까지만 허용
                    await Shell.Run("powercfg", $"/setacvalueindex SCHEME_CURRENT {sub} {WifiPowerSetting} 0", o);
                    await Shell.Run("powercfg", $"/setdcvalueindex SCHEME_CURRENT {sub} {WifiPowerSetting} {newDc}", o);
                    await Shell.Run("powercfg", "/setactive SCHEME_CURRENT", o);
                    Record(new WifiChange { Kind = "power", Target = sub, Old = $"{ac},{dc}", Title = "전원 옵션 무선 절전 → 최대 성능" });
                    return "무선 어댑터 최대 성능 (전원 옵션)";
                }
            });
        }
        else if (wp != null) ok.Add("전원 옵션 무선 최대 성능");

        // 드라이버
        if (A.DriverDate is DateTime dd && dd < DateTime.Now.AddYears(-2))
            f.Add(new HealthFinding
            {
                Id = "wifi.driver", Title = $"와이파이 드라이버가 오래됨 ({dd:yyyy-MM-dd}, {A.DriverVersion})", Sev = Severity.Info, Recommended = false,
                Detail = $"제조사: {A.DriverProvider}. 새 드라이버가 속도·끊김 문제를 고치는 경우가 많습니다. Windows 업데이트의 '선택적 업데이트'나 노트북·어댑터 제조사 홈페이지에서 받으세요. (인텔은 '인텔 드라이버 지원 도우미')",
                Guide = true, FixText = "선택적 업데이트 열기",
                Fix = (_, _) => { Shell.Open("ms-settings:windowsupdate-optionalupdates"); return Task.FromResult("Windows 업데이트 > 선택적 업데이트를 열었습니다"); }
            });
        else if (A.DriverDate != null) ok.Add($"드라이버 {A.DriverDate:yyyy-MM}");

        Step(95, "정리");
        Findings = f.OrderByDescending(x => x.Sev).ThenBy(x => x.Fix == null).ToList();
        Ok = ok;
        H.SetProgress(100, "와이파이 점검");
        return Findings;
    }

    readonly HashSet<string> _restart = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>고치기가 끝나면 이 어댑터를 한 번 다시 시작 (고급 설정 적용)</summary>
    public void MarkRestart(string adapter) { if (!string.IsNullOrEmpty(adapter)) lock (_restart) _restart.Add(adapter); }

    /// <summary>고르기 → 고치기. 어댑터 설정을 바꿨으면 마지막에 어댑터를 한 번만 다시 시작</summary>
    public async Task<List<string>> FixAsync(IList<HealthFinding> items, Action<string> log, CancellationToken ct)
    {
        var res = new List<string>();
        lock (_restart) _restart.Clear();
        int i = 0;
        foreach (var f in items)
        {
            ct.ThrowIfCancellationRequested();
            H.SetProgress(++i * 90 / Math.Max(1, items.Count), f.FixText);
            if (f.Fix == null) continue;
            if (f.Admin && !SysInfo.IsAdmin) { res.Add($"– {f.FixText}: 관리자 권한이 필요해서 건너뜀"); continue; }
            try { res.Add("✔ " + await f.Fix(log, ct)); }
            catch (Exception ex) { res.Add($"✖ {f.FixText}: {ex.Message}"); Log.Warn("와이파이 고치기: " + ex.Message); }
        }
        List<string> restart;
        lock (_restart) restart = _restart.ToList();
        foreach (var name in restart)
        {
            log?.Invoke($"'{name}' 어댑터를 다시 시작합니다 (인터넷이 몇 초 끊깁니다)…");
            await Shell.PowerShell($"Restart-NetAdapter -Name {Q(name)} -Confirm:$false", 60000, log);
            res.Add($"✔ '{name}' 어댑터 다시 시작 (바뀐 설정 적용)");
        }
        if (restart.Count > 0) await WaitOnlineAsync(25);
        H.SetProgress(100, "인터넷 고치기");
        Log.Act("인터넷 최적화: " + string.Join(" / ", res));
        return res;
    }

    public static async Task<string> SetAdvAsync(string adapter, string keyword, string display, Action<string> log)
    {
        var r = await Shell.PowerShell($"Set-NetAdapterAdvancedProperty -Name {Q(adapter)} -RegistryKeyword {Q(keyword)} -DisplayValue {Q(display)} -NoRestart -ErrorAction Stop; 'OK'", 30000, log);
        return r.Contains("OK") ? null : (r.Length > 0 ? r : "바꾸지 못했습니다");
    }

    public static async Task WaitOnlineAsync(int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            await Task.Delay(1000);
            if (NetworkInterface.GetIsNetworkAvailable() && Gateway() != null) { await Task.Delay(1500); return; }
        }
    }

    static async Task WaitConnectedAsync(int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            await Task.Delay(1000);
            if (WlanApi.Current()?.Connected == true && NetworkInterface.GetIsNetworkAvailable()) { await Task.Delay(1500); return; }
        }
    }

    public void Record(WifiChange c)
    {
        var list = H.S.WifiChanges;
        // 같은 항목을 여러 번 바꿔도 '처음 값'만 남김
        if (!list.Any(x => x.Kind == c.Kind && x.Target == c.Target && x.Key == c.Key)) list.Add(c);
        H.Save();
    }

    /// <summary>PC Care 가 바꾼 와이파이 설정을 모두 원래대로</summary>
    public async Task<string> RestoreAllAsync(Action<string> log)
    {
        var list = H.S.WifiChanges.ToList();
        if (list.Count == 0) return "되돌릴 설정이 없습니다. (PC Care 가 바꾼 인터넷·와이파이 설정이 없음)";
        if (!SysInfo.IsAdmin && list.Any(c => c.Kind is not ("power" or "proxy"))) return "관리자 권한이 필요합니다. 관리자 모드로 다시 실행한 뒤 눌러 주세요.";
        var done = new List<string>();
        var adapters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Enumerable.Reverse(list))
        {
            try
            {
                switch (c.Kind)
                {
                    case "adv":
                        var e = await SetAdvAsync(c.Target, c.Key, c.Old, log);
                        if (e != null) throw new Exception(e);
                        adapters.Add(c.Target); break;
                    case "pm":
                        await Shell.PowerShell($"Set-NetAdapterPowerManagement -Name {Q(c.Target)} -AllowComputerToTurnOffDevice Enabled -NoRestart", 30000, log);
                        adapters.Add(c.Target); break;
                    case "power":
                        var p = c.Old.Split(',');
                        await Shell.Run("powercfg", $"/setacvalueindex SCHEME_CURRENT {c.Target} {WifiPowerSetting} {p[0]}", log);
                        await Shell.Run("powercfg", $"/setdcvalueindex SCHEME_CURRENT {c.Target} {WifiPowerSetting} {p[1]}", log);
                        await Shell.Run("powercfg", "/setactive SCHEME_CURRENT", log);
                        break;
                    case "tcp":
                        await Shell.Run("netsh", $"int tcp set global autotuninglevel={c.Old}", log);
                        break;
                    case "do":
                        SetDoMode(int.TryParse(c.Old, out var m) ? m : 3);
                        break;
                    case "dns":
                        await RestoreDnsCoreAsync(int.Parse(c.Target), c.Old, log);
                        break;
                    case "rss":
                        await Shell.Run("netsh", "int tcp set global rss=disabled", log);
                        break;
                    case "mtu":
                        await Shell.Run("netsh", $"interface ipv4 set subinterface \"{c.Target}\" mtu={c.Old} store=persistent", log);
                        break;
                    case "proxy":
                        NetOptService.RestoreProxy(c.Old);
                        break;
                    case "throttle":
                        NetOptService.RestoreThrottle(c.Old);
                        break;
                    case "metric":
                        await Shell.PowerShell(c.Old == "auto" ? $"Set-NetIPInterface -InterfaceIndex {c.Target} -AutomaticMetric Enabled" : $"Set-NetIPInterface -InterfaceIndex {c.Target} -InterfaceMetric {c.Old}", 20000, log);
                        break;
                    case "disable":
                        await Shell.PowerShell($"Enable-NetAdapter -Name {Q(c.Target)} -Confirm:$false", 30000, log);
                        break;
                }
                H.S.WifiChanges.Remove(c);
                done.Add(c.Title);
            }
            catch (Exception ex) { log?.Invoke($"✖ {c.Title}: {ex.Message}"); }
        }
        H.Save();
        foreach (var a in adapters) await Shell.PowerShell($"Restart-NetAdapter -Name {Q(a)} -Confirm:$false", 60000, log);
        if (adapters.Count > 0) await WaitOnlineAsync(25);
        Log.Act("인터넷 설정 되돌림: " + string.Join(", ", done));
        return done.Count == list.Count ? $"{done.Count}개 설정을 원래대로 돌렸습니다." : $"{done.Count}/{list.Count}개를 되돌렸습니다. (나머지는 결과 기록 참고)";
    }

    // ================================================================== 전원 옵션 · 배달 최적화

    static async Task<(string sub, int ac, int dc)?> WifiPowerAsync()
    {
        try
        {
            var o = await Shell.Capture("powercfg", "/q SCHEME_CURRENT", 20000);
            var lines = o.Replace("\r", "").Split('\n');
            var guid = new Regex(@"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.IgnoreCase);
            string sub = null;
            for (int i = 0; i < lines.Length; i++)
            {
                var l = lines[i];
                if (l.StartsWith("  ") && !l.StartsWith("    ") && guid.IsMatch(l)) sub = guid.Match(l).Value;
                if (!l.Contains(WifiPowerSetting, StringComparison.OrdinalIgnoreCase) || sub == null) continue;
                var vals = new List<int>();
                for (int j = i + 1; j < lines.Length && vals.Count < 2; j++)
                {
                    if (lines[j].StartsWith("  ") && !lines[j].StartsWith("    ") && guid.IsMatch(lines[j])) break;
                    if (lines[j].Contains(" GUID", StringComparison.OrdinalIgnoreCase) && guid.IsMatch(lines[j])) break;
                    var m = Regex.Match(lines[j], @"0x([0-9a-f]{8})", RegexOptions.IgnoreCase);
                    if (m.Success) vals.Add(Convert.ToInt32(m.Groups[1].Value, 16));
                }
                if (vals.Count == 2) return (sub, vals[0], vals[1]);
            }
        }
        catch { }
        return null;
    }

    const string DoKey = @"S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings";
    const string DoPolicy = @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization";

    public static int DoMode()
    {
        try
        {
            using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using (var pol = hk.OpenSubKey(DoPolicy)) if (pol?.GetValue("DODownloadMode") is int pv) return pv; // 회사 정책이면 그대로
            using var u = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
            using var k = u.OpenSubKey(DoKey);
            return k?.GetValue("DownloadMode") is int v ? v : -1;
        }
        catch { return -1; }
    }

    public static void SetDoMode(int v)
    {
        using var u = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
        using var k = u.CreateSubKey(DoKey, true);
        k.SetValue("DownloadMode", v, RegistryValueKind.DWord);
    }

    // ================================================================== DNS

    public static string Gateway()
    {
        try
        {
            var g = WlanApi.Current()?.InterfaceGuid;
            var nics = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up);
            var nic = g != null ? nics.FirstOrDefault(n => n.Id.Trim('{', '}').Equals(g.Value.ToString(), StringComparison.OrdinalIgnoreCase)) : null;
            nic ??= nics.FirstOrDefault(n => n.GetIPProperties().GatewayAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork));
            return nic?.GetIPProperties().GatewayAddresses.Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
        }
        catch { return null; }
    }

    static List<string> CurrentDns()
    {
        try
        {
            var g = WlanApi.Current()?.InterfaceGuid;
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => g != null && n.Id.Trim('{', '}').Equals(g.Value.ToString(), StringComparison.OrdinalIgnoreCase))
                      ?? NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0);
            return nic?.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).Distinct().ToList() ?? new();
        }
        catch { return new(); }
    }

    static readonly string[] TestNames = { "www.naver.com", "www.google.com", "www.youtube.com", "www.kakao.com", "www.daum.net", "www.coupang.com" };

    public async Task<List<DnsResult>> DnsBenchAsync(CancellationToken ct)
    {
        var cur = CurrentDns();
        var list = new List<DnsResult>();
        foreach (var c in cur) list.Add(new DnsResult { Name = NameOf(c) is string n ? $"지금 사용 중 ({n})" : "지금 사용 중", Address = c, Current = true });
        foreach (var (name, a, _) in DnsList)
            if (!cur.Contains(a)) list.Add(new DnsResult { Name = name, Address = a });
        await Task.WhenAll(list.Select(async d =>
        {
            var times = new List<double>();
            foreach (var host in TestNames)
            {
                ct.ThrowIfCancellationRequested();
                var ms = await QueryAsync(d.Address, host);
                if (ms < 0) d.Fail++; else times.Add(ms);
            }
            if (times.Count > 0) { times.Sort(); d.Ms = times[times.Count / 2]; } // 가운데 값 (튀는 값 무시)
        }));
        LastDns = list.OrderBy(d => d.Ms < 0 ? double.MaxValue : d.Ms).ToList();
        return LastDns;
    }

    static string NameOf(string addr) => DnsList.FirstOrDefault(d => d.a == addr || d.b == addr).name;

    /// <summary>DNS 서버에 A 레코드 질문 하나 보내고 걸린 시간 (ms). 실패 -1</summary>
    static async Task<double> QueryAsync(string server, string host)
    {
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            var q = new List<byte> { (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256), 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (var part in host.Split('.')) { q.Add((byte)part.Length); q.AddRange(Encoding.ASCII.GetBytes(part)); }
            q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(q.ToArray(), q.Count, new IPEndPoint(IPAddress.Parse(server), 53));
            var recv = udp.ReceiveAsync();
            if (await Task.WhenAny(recv, Task.Delay(1500)) != recv) return -1;
            var r = recv.Result.Buffer;
            sw.Stop();
            if (r.Length < 12 || r[0] != q[0] || r[1] != q[1] || (r[3] & 0x0F) != 0) return -1;
            return sw.Elapsed.TotalMilliseconds;
        }
        catch { return -1; }
    }

    static bool IsDhcpDns(Guid g)
    {
        try
        {
            using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = hk.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + g.ToString("B"));
            return string.IsNullOrWhiteSpace(k?.GetValue("NameServer") as string);
        }
        catch { return true; }
    }

    /// <summary>DNS 바꾸기 (이름은 DnsList 의 이름)</summary>
    public async Task<string> ApplyDnsAsync(int ifIndex, string name, Action<string> log)
    {
        var d = DnsList.First(x => x.name == name);
        if (!SysInfo.IsAdmin) return "관리자 권한이 필요합니다.";
        if (ifIndex <= 0) ifIndex = Adapter?.Index ?? 0;
        if (ifIndex <= 0)
        {
            var a = WlanApi.Current();
            if (a != null) Adapter = await ReadAdapterAsync(a.InterfaceGuid);
            ifIndex = Adapter?.Index ?? 0;
        }
        if (ifIndex <= 0) throw new Exception("와이파이 어댑터를 찾지 못했습니다.");
        var g = WlanApi.Current()?.InterfaceGuid ?? Guid.Empty;
        var old = IsDhcpDns(g) ? "dhcp" : string.Join(",", CurrentDns());
        var r = await Shell.PowerShell($"Set-DnsClientServerAddress -InterfaceIndex {ifIndex} -ServerAddresses ('{d.a}','{d.b}') -ErrorAction Stop; Clear-DnsClientCache; 'OK'", 30000, log);
        if (!r.Contains("OK")) throw new Exception(r);
        Record(new WifiChange { Kind = "dns", Target = ifIndex.ToString(), Old = old, Title = $"DNS → {d.name}" });
        return $"DNS 를 {d.name}({d.a}, {d.b}) 로 바꿨습니다";
    }

    /// <summary>DNS 를 원래(공유기 자동 또는 예전 주소)로</summary>
    public async Task<string> RestoreDnsAsync(Action<string> log)
    {
        if (!SysInfo.IsAdmin) return "관리자 권한이 필요합니다.";
        var c = H.S.WifiChanges.FirstOrDefault(x => x.Kind == "dns");
        int idx = c != null ? int.Parse(c.Target) : Adapter?.Index ?? 0;
        if (idx <= 0)
        {
            var a = WlanApi.Current();
            if (a != null) Adapter = await ReadAdapterAsync(a.InterfaceGuid);
            idx = Adapter?.Index ?? 0;
        }
        if (idx <= 0) return "와이파이 어댑터를 찾지 못했습니다.";
        await RestoreDnsCoreAsync(idx, c?.Old ?? "dhcp", log);
        if (c != null) { H.S.WifiChanges.Remove(c); H.Save(); }
        return c == null || c.Old == "dhcp" ? "DNS 를 자동(공유기에서 받기)으로 돌렸습니다." : $"DNS 를 원래 주소({c.Old})로 돌렸습니다.";
    }

    static async Task RestoreDnsCoreAsync(int idx, string old, Action<string> log)
    {
        var cmd = old == "dhcp" || string.IsNullOrWhiteSpace(old)
            ? $"Set-DnsClientServerAddress -InterfaceIndex {idx} -ResetServerAddresses"
            : $"Set-DnsClientServerAddress -InterfaceIndex {idx} -ServerAddresses ({string.Join(",", old.Split(',').Select(Q))})";
        await Shell.PowerShell(cmd + "; Clear-DnsClientCache", 30000, log);
    }

    // ================================================================== 속도 측정

    static readonly string[] DownUrls =
    {
        "https://speed.cloudflare.com/__down?bytes=100000000",
        "https://proof.ovh.net/files/100Mb.dat",
    };

    /// <summary>핑(공유기·인터넷) → 내려받기 → 올리기. 약 25초</summary>
    public async Task<SpeedRecord> SpeedTestAsync(Action<string> log, CancellationToken ct)
    {
        var rec = new SpeedRecord();
        var l = WlanApi.Current();
        if (l != null) { rec.Ssid = l.Ssid; rec.Band = l.Band; rec.Signal = l.Signal; rec.Link = Math.Max(l.RxMbps, l.TxMbps); }

        H.SetProgress(2, "속도 측정: 핑");
        var gw = Gateway();
        if (gw != null)
        {
            var (avg, _, loss) = await PingSeries(gw, 15, ct);
            rec.PingGw = avg; rec.Loss = loss;
            log?.Invoke(avg < 0 ? $"공유기({gw}) 응답 없음" : $"공유기까지 {avg:0}ms, 손실 {loss:0}%");
        }
        H.SetProgress(10, "속도 측정: 핑");
        var (navg, jit, nloss) = await PingSeries("1.1.1.1", 15, ct);
        if (navg < 0) (navg, jit, nloss) = await PingSeries("8.8.8.8", 10, ct);
        rec.PingNet = navg; rec.Jitter = jit; rec.Loss = Math.Max(rec.Loss, nloss);
        log?.Invoke(navg < 0 ? "인터넷 핑 응답 없음 (막혀 있을 수 있음)" : $"인터넷까지 {navg:0}ms, 흔들림 {jit:0}ms, 손실 {nloss:0}%");

        H.SetProgress(20, "속도 측정: 내려받기");
        rec.Down = await DownloadAsync(8, p => H.SetProgress(20 + p * 50 / 100, "속도 측정: 내려받기"), log, ct);
        log?.Invoke($"내려받기 {rec.Down:0.0} Mbps");

        H.SetProgress(70, "속도 측정: 올리기");
        rec.Up = await UploadAsync(6, p => H.SetProgress(70 + p * 28 / 100, "속도 측정: 올리기"), ct);
        log?.Invoke(rec.Up < 0 ? "올리기 측정 실패" : $"올리기 {rec.Up:0.0} Mbps");

        var logList = H.S.WifiSpeedLog;
        logList.Insert(0, rec);
        while (logList.Count > 20) logList.RemoveAt(logList.Count - 1);
        H.Save();
        H.SetProgress(100, "속도 측정");
        return rec;
    }

    static async Task<(double avg, double jitter, double loss)> PingSeries(string host, int n, CancellationToken ct)
    {
        var t = new List<double>();
        int lost = 0;
        using var p = new Ping();
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var r = await p.SendPingAsync(host, 1500);
                if (r.Status == IPStatus.Success) t.Add(r.RoundtripTime); else lost++;
            }
            catch { lost++; }
            await Task.Delay(150, ct);
        }
        if (t.Count == 0) return (-1, -1, 100);
        double jit = t.Count > 1 ? t.Zip(t.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
        return (t.Average(), jit, lost * 100.0 / n);
    }

    static HttpClient SpeedClient()
    {
        var c = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 8, AutomaticDecompression = DecompressionMethods.None }) { Timeout = TimeSpan.FromSeconds(40) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"PcCare/{AppInfo.Version}");
        return c;
    }

    /// <summary>4개 연결로 seconds 초 동안 받기 → Mbps</summary>
    static async Task<double> DownloadAsync(int seconds, Action<int> progress, Action<string> log, CancellationToken ct)
    {
        foreach (var url in DownUrls)
        {
            using var c = SpeedClient();
            long total = 0;
            var sw = Stopwatch.StartNew();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(TimeSpan.FromSeconds(seconds + 2));
            var deadline = TimeSpan.FromSeconds(seconds);
            bool anyOk = false;
            var tasks = Enumerable.Range(0, 4).Select(async _ =>
            {
                try
                {
                    while (sw.Elapsed < deadline)
                    {
                        using var resp = await c.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                        resp.EnsureSuccessStatusCode();
                        anyOk = true;
                        using var s = await resp.Content.ReadAsStreamAsync(stop.Token);
                        var buf = new byte[81920];
                        int n;
                        while (sw.Elapsed < deadline && (n = await s.ReadAsync(buf, stop.Token)) > 0)
                        {
                            Interlocked.Add(ref total, n);
                            progress((int)Math.Min(100, sw.Elapsed.TotalSeconds * 100 / seconds));
                        }
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                catch (HttpRequestException) { }
                catch (IOException) { }
            }).ToList();
            await Task.WhenAll(tasks);
            ct.ThrowIfCancellationRequested();
            var secs = Math.Min(sw.Elapsed.TotalSeconds, seconds + 2);
            if (anyOk && total > 0) return total * 8 / secs / 1_000_000;
            log?.Invoke("측정 서버 응답 없음, 다른 서버로 다시 시도…");
        }
        return 0;
    }

    static async Task<double> UploadAsync(int seconds, Action<int> progress, CancellationToken ct)
    {
        using var c = SpeedClient();
        var chunk = new byte[2_000_000];
        Random.Shared.NextBytes(chunk);
        long total = 0;
        var sw = Stopwatch.StartNew();
        var deadline = TimeSpan.FromSeconds(seconds);
        bool ok = false;
        var tasks = Enumerable.Range(0, 3).Select(async _ =>
        {
            try
            {
                while (sw.Elapsed < deadline)
                {
                    using var content = new ByteArrayContent(chunk);
                    using var resp = await c.PostAsync("https://speed.cloudflare.com/__up", content, ct);
                    if (!resp.IsSuccessStatusCode) return;
                    ok = true;
                    Interlocked.Add(ref total, chunk.Length);
                    progress((int)Math.Min(100, sw.Elapsed.TotalSeconds * 100 / seconds));
                }
            }
            catch (HttpRequestException) { }
            catch (IOException) { }
        }).ToList();
        await Task.WhenAll(tasks);
        ct.ThrowIfCancellationRequested();
        return ok && total > 0 ? total * 8 / sw.Elapsed.TotalSeconds / 1_000_000 : -1;
    }

    // ================================================================== 빠른 도구

    public async Task<string> ReconnectAsync(Action<string> log)
    {
        var l = WlanApi.Current();
        if (l == null) return "와이파이 어댑터가 없습니다.";
        if (string.IsNullOrEmpty(l.Profile)) return "연결된 와이파이가 없습니다.";
        var a = Adapter ?? await ReadAdapterAsync(l.InterfaceGuid);
        var ifName = a.Name.Length > 0 ? $" interface=\"{a.Name}\"" : "";
        await Shell.Run("netsh", $"wlan disconnect{ifName}", log);
        await Task.Delay(1500);
        await Shell.Run("netsh", $"wlan connect name=\"{l.Profile}\"{ifName}", log);
        await WaitConnectedAsync(15);
        var n = WlanApi.Current();
        return n?.Connected == true ? $"'{n.Ssid}' 에 다시 연결했습니다 (신호 {n.Signal}%, {n.Band})" : "다시 연결하지 못했습니다. 와이파이 목록에서 직접 연결해 주세요.";
    }

    public async Task<string> RestartAdapterAsync(Action<string> log)
    {
        if (!SysInfo.IsAdmin) return "관리자 권한이 필요합니다.";
        var l = WlanApi.Current();
        if (l == null) return "와이파이 어댑터가 없습니다.";
        var a = await ReadAdapterAsync(l.InterfaceGuid);
        if (a.Name.Length == 0) return "어댑터를 찾지 못했습니다.";
        await Shell.PowerShell($"Restart-NetAdapter -Name {Q(a.Name)} -Confirm:$false", 60000, log);
        await WaitConnectedAsync(25);
        var n = WlanApi.Current();
        return n?.Connected == true ? $"어댑터를 다시 시작했습니다. '{n.Ssid}' 연결됨" : "어댑터를 다시 시작했습니다. 연결이 안 되면 와이파이 목록에서 연결해 주세요.";
    }

    public static async Task<string> FlushDnsAsync(Action<string> log)
    {
        await Shell.Run("ipconfig", "/flushdns", log);
        return "DNS 캐시를 비웠습니다.";
    }
}
