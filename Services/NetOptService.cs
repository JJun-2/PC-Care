using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>지금 인터넷에 쓰이는 연결 (유선 또는 와이파이)</summary>
public sealed class NetLink
{
    public string Name = "", Desc = "", Id = "";
    public bool Wifi;
    public long SpeedBps;
    public int IfIndex, Mtu;
    public string Ip = "", Gateway = "";
    public List<string> Dns = new();
    public string Kind => Wifi ? "와이파이" : "유선(LAN)";
}

/// <summary>인터넷을 쓰는 프로그램 (연결 수 기준)</summary>
public sealed class NetApp
{
    public int Pid;
    public string Name = "", Path = "", Note = "";
    public int Connections;
    public bool Heavy;     // 많이 쓰는 것으로 알려진 종류 (업데이트·클라우드·토렌트·런처)
}

/// <summary>
/// 인터넷 최적화 (유선·와이파이 공통): 유선 어댑터 절전·속도 설정, 랜선 속도, TCP 자동 조정·RSS, 남은 프록시,
/// MTU(패킷 크기), 업데이트 업로드 공유, 느린 DNS, 게임용 네트워크 제한(선택), hosts 파일.
/// 와이파이 전용은 WifiService. 바꾼 설정은 같은 기록(WifiChanges)에 남겨 함께 되돌립니다.
/// </summary>
public sealed class NetOptService
{
    readonly AppHost H;
    public NetOptService(AppHost h) { H = h; }

    public List<HealthFinding> Findings { get; private set; } = new();
    public List<string> Ok { get; private set; } = new();
    public NetLink Link { get; private set; }

    static string Q(string s) => WifiService.Q(s);

    // ================================================================== 지금 연결

    /// <summary>기본 경로(공유기가 있는) 연결 중 가장 빠른 것</summary>
    public static NetLink Active()
    {
        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (n, p: n.GetIPProperties()))
                .Where(x => x.p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .ToList();
            if (nics.Count == 0) return null;
            // 인터페이스 메트릭이 낮은 것(Windows 가 실제로 쓰는 것) 우선
            // Windows 가 인터넷(8.8.8.8)으로 실제 보내는 어댑터 (경로 메트릭 기준). 못 알아내면 유선 우선
            int route = WlanApi.BestIfIndex();
            int Idx((NetworkInterface n, IPInterfaceProperties p) x) { try { return x.p.GetIPv4Properties()?.Index ?? -1; } catch { return -1; } }
            var best = nics.OrderByDescending(x => Idx(x) == route)
                           .ThenByDescending(x => x.n.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                           .First();
            var v4 = best.p.GetIPv4Properties();
            return new NetLink
            {
                Name = best.n.Name, Desc = best.n.Description, Id = best.n.Id,
                Wifi = best.n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                SpeedBps = best.n.Speed,
                IfIndex = v4?.Index ?? 0, Mtu = v4?.Mtu ?? 0,
                Ip = best.p.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "",
                Gateway = best.p.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "",
                Dns = best.p.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).Distinct().ToList()
            };
        }
        catch { return null; }
    }

    // ================================================================== 점검

    public async Task<List<HealthFinding>> ScanAsync(Action<string> log, CancellationToken ct, int pctFrom = 0, int pctTo = 100)
    {
        var f = new List<HealthFinding>();
        var ok = new List<string>();
        void Step(int pct, string name) { H.SetProgress(pctFrom + pct * (pctTo - pctFrom) / 100, name); log?.Invoke("· " + name); }

        Step(5, "인터넷 연결 확인");
        Link = Active();
        if (Link == null)
        {
            Findings = new() { new HealthFinding { Id = "net.none", Title = "인터넷에 연결된 어댑터가 없음", Sev = Severity.Critical, Detail = "랜선·와이파이 연결을 확인하세요. '점검·복구'의 인터넷 점검과 네트워크 초기화도 있습니다." } };
            Ok = new();
            return Findings;
        }
        var L = Link;
        bool admin = SysInfo.IsAdmin;
        WifiService.AdapterInfo A = null;
        if (Guid.TryParse(L.Id.Trim('{', '}'), out var g)) A = await WifiService.ReadAdapterAsync(g);
        ct.ThrowIfCancellationRequested();

        // ---- 유선 전용 ----
        if (!L.Wifi && A != null)
        {
            Step(20, "유선(LAN) 어댑터 확인");
            long mbps = L.SpeedBps / 1_000_000;
            bool gigaCapable = A.Adv.Any(p => p.Valid.Any(v => Regex.IsMatch(v, @"1\s?(\.0)?\s?g|1000|2\.5\s?g|2500", RegexOptions.IgnoreCase)));
            if (mbps > 0 && mbps <= 100 && gigaCapable)
                f.Add(new HealthFinding
                {
                    Id = "net.link100", Title = $"랜 연결 속도가 {mbps} Mbps 로 잡힘 (기가 가능한 어댑터)", Sev = Severity.Critical,
                    Detail = "기가 인터넷이어도 100Mbps 까지만 나옵니다. 거의 랜선 문제입니다: 랜선을 CAT.5e 이상(선에 인쇄됨)으로 바꾸고, 양쪽 끝을 다시 꽂아 보세요. 공유기의 다른 랜 포트에도 꽂아 보세요. 아래 '속도·이중 설정'이 100으로 고정돼 있으면 같이 고칩니다."
                });
            else if (mbps > 0) ok.Add($"랜 연결 {mbps} Mbps");

            // 속도·이중 고정
            var sd = A.Adv.FirstOrDefault(p => Regex.IsMatch(p.Keyword, @"^\*?SpeedDuplex$", RegexOptions.IgnoreCase) || Regex.IsMatch(p.DisplayName, "speed.*duplex|속도.*이중|속도 및 이중", RegexOptions.IgnoreCase));
            if (sd != null && !Regex.IsMatch(sd.DisplayValue, "auto|자동", RegexOptions.IgnoreCase))
            {
                var auto = WifiService.First(sd.Valid, "auto", "자동");
                if (auto != null) f.Add(AdvFix("net.duplex", "랜 속도·이중 모드가 고정되어 있음", "예전에 문제 해결하려고 고정해 둔 경우가 많습니다. 고정 값이 실제보다 낮으면 그만큼만 나옵니다.", "속도·이중 자동", A.Name, sd, auto, Severity.Warning, true));
            }
            // 절전 이더넷 · 그린 이더넷 · 시스템 유휴 절전
            foreach (var p in A.Adv.Where(p => Regex.IsMatch(p.Keyword, @"^\*?EEE$|EnableGreenEthernet|GigaLite|PowerSavingMode|EnablePME|AutoPowerSaveModeEnabled|ReduceSpeedOnPowerDown|AdvancedEEE", RegexOptions.IgnoreCase)
                                          || Regex.IsMatch(p.DisplayName, "energy.?efficient|green ethernet|절전형 이더넷|에너지 효율|그린 이더넷|gigabit lite|기가비트 라이트|절전 모드|power saving|전원 절약|속도 낮추기|reduce speed", RegexOptions.IgnoreCase)))
            {
                if (Regex.IsMatch(p.DisplayName + p.Keyword, "wake|깨우|PME", RegexOptions.IgnoreCase)) continue;
                if (WifiService.Off.IsMatch(p.DisplayValue.Trim())) continue;
                var off = WifiService.First(p.Valid, @"^(disabled?|off|사용 ?안 ?함|끄기)$");
                if (off == null) continue;
                f.Add(AdvFix("net.eee." + p.Keyword, $"유선 어댑터 절전 기능 켜짐 ({p.DisplayName})", "트래픽이 적을 때 속도를 낮추거나 잠깐 쉬는 기능입니다. 게임·화상 통화에서 지연이 튀거나, 링크가 잠깐 끊기는 원인이 됩니다.", $"{p.DisplayName} 끄기", A.Name, p, off, Severity.Warning, true));
            }
            // 인터럽트 조절 (선택)
            var im = A.Adv.FirstOrDefault(p => Regex.IsMatch(p.Keyword, @"^\*?InterruptModeration$", RegexOptions.IgnoreCase));
            if (im != null && WifiService.On.IsMatch(im.DisplayValue.Trim()))
            {
                var off = WifiService.First(im.Valid, @"^(disabled?|off|사용 ?안 ?함|끄기)$");
                if (off != null) f.Add(AdvFix("net.im", "인터럽트 조절 켜짐 (게임 반응 조금 늦음)", "패킷을 모아서 CPU 부담을 줄이는 기능입니다. 끄면 온라인 게임 반응이 조금 빨라지고 CPU 를 조금 더 씁니다. 일반 사용이면 그대로 두세요.", "인터럽트 조절 끄기", A.Name, im, off, Severity.Info, false));
            }
            if (A.AllowTurnOff.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
            {
                var name = A.Name;
                f.Add(new HealthFinding
                {
                    Id = "net.pm", Title = "Windows 가 절전하려고 랜 어댑터를 끌 수 있음", Admin = true,
                    Detail = "절전 뒤 돌아오면 인터넷이 늦게 붙거나 끊기는 원인입니다.", FixText = "어댑터 끄기 허용 해제",
                    Fix = async (o, _) =>
                    {
                        var r = await Shell.PowerShell($"Set-NetAdapterPowerManagement -Name {Q(name)} -AllowComputerToTurnOffDevice Disabled -NoRestart -ErrorAction Stop; 'OK'", 30000, o);
                        if (!r.Contains("OK")) throw new Exception(r);
                        H.Wifi.Record(new WifiChange { Kind = "pm", Target = name, Old = "Enabled", Title = $"'{name}' 어댑터 끄기 허용 해제" });
                        H.Wifi.MarkRestart(name);
                        return "랜 어댑터 끄기 허용 해제";
                    }
                });
            }
            if (A.DriverDate is DateTime dd && dd < DateTime.Now.AddYears(-3))
                f.Add(new HealthFinding
                {
                    Id = "net.driver", Title = $"랜 드라이버가 오래됨 ({dd:yyyy-MM-dd})", Sev = Severity.Info, Recommended = false,
                    Detail = $"제조사 {A.DriverProvider}. 리얼텍·인텔 홈페이지나 메인보드 제조사 홈페이지의 새 랜 드라이버가 끊김·속도 문제를 고치는 경우가 있습니다.",
                    Guide = true, FixText = "선택적 업데이트 열기", Fix = (_, _) => { Shell.Open("ms-settings:windowsupdate-optionalupdates"); return Task.FromResult("선택적 업데이트를 열었습니다"); }
                });
        }

        Step(35, "TCP 설정 확인");
        var tcp = await TcpGlobalAsync();
        if (tcp.auto.Length > 0 && !tcp.auto.Equals("Normal", StringComparison.OrdinalIgnoreCase))
        {
            var old = tcp.auto;
            f.Add(new HealthFinding
            {
                Id = "net.tcp", Title = $"TCP 수신 창 자동 조정이 '{old}' 로 제한됨", Admin = true,
                Detail = "인터넷 최적화 프로그램이나 예전 설정이 바꿔 둔 경우가 많습니다. 제한되면 빠른 인터넷에서 내려받기 속도가 크게 떨어집니다. Windows 기본값은 normal 입니다.",
                FixText = "자동 조정 기본값(normal)",
                Fix = async (o, _) =>
                {
                    await Shell.Run("netsh", "int tcp set global autotuninglevel=normal", o);
                    H.Wifi.Record(new WifiChange { Kind = "tcp", Old = old.ToLowerInvariant(), Title = "TCP 자동 조정 → normal" });
                    return "TCP 수신 창 자동 조정 normal";
                }
            });
        }
        else if (tcp.auto.Length > 0) ok.Add("TCP 자동 조정 정상");
        if (tcp.rss.Equals("Disabled", StringComparison.OrdinalIgnoreCase) && Environment.ProcessorCount > 1)
            f.Add(new HealthFinding
            {
                Id = "net.rss", Title = "수신 측 확장(RSS) 꺼짐", Admin = true,
                Detail = "받은 데이터를 여러 CPU 코어가 나눠 처리하는 기능입니다. 꺼져 있으면 빠른 인터넷에서 코어 하나가 막혀 속도가 덜 나옵니다. Windows 기본값은 켜짐입니다.",
                FixText = "RSS 켜기",
                Fix = async (o, _) =>
                {
                    await Shell.Run("netsh", "int tcp set global rss=enabled", o);
                    H.Wifi.Record(new WifiChange { Kind = "rss", Old = "disabled", Title = "RSS 켜기" });
                    return "RSS 켬";
                }
            });
        else if (tcp.rss.Length > 0) ok.Add("RSS 켜짐");

        Step(45, "프록시 확인");
        var (proxyOn, proxyServer, pac) = Proxy();
        if (proxyOn || pac.Length > 0)
            f.Add(new HealthFinding
            {
                Id = "net.proxy", Title = "프록시가 켜져 있음" + (proxyServer.Length > 0 ? $" ({proxyServer})" : pac.Length > 0 ? " (자동 구성 스크립트)" : ""), Sev = Severity.Warning, Recommended = false,
                Detail = "모든 인터넷이 이 프록시를 거쳐서 느려지거나 일부 사이트가 안 열릴 수 있습니다. 광고 프로그램·지운 VPN 이 남긴 경우가 많습니다. 회사 PC 라 회사에서 정한 것이면 그대로 두세요.",
                FixText = "프록시 끄기",
                Fix = (_, _) =>
                {
                    var old = $"{(proxyOn ? 1 : 0)}|{pac}";
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", true))
                    {
                        k?.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                        if (pac.Length > 0) k?.DeleteValue("AutoConfigURL", false);
                    }
                    Native.RefreshInternetSettings();
                    H.Wifi.Record(new WifiChange { Kind = "proxy", Old = old, Title = "프록시 끄기" });
                    return Task.FromResult("프록시를 껐습니다");
                }
            });
        else ok.Add("프록시 없음");

        Step(55, "업데이트 업로드 공유 확인");
        if (WifiService.DoMode() == 3)
            f.Add(new HealthFinding
            {
                Id = "net.do", Title = "Windows 업데이트를 인터넷의 다른 PC 에 올려주는 중", Admin = true,
                Detail = "'배달 최적화'가 이 PC 의 업로드로 다른 사람에게 업데이트 조각을 보냅니다. 업로드가 느린 회선에서 게임·화상 통화를 방해합니다. 같은 집 PC 끼리만 주고받게 바꿉니다.",
                FixText = "같은 집 PC 끼리만",
                Fix = (_, _) =>
                {
                    WifiService.SetDoMode(1);
                    H.Wifi.Record(new WifiChange { Kind = "do", Old = "3", Title = "배달 최적화 → 같은 네트워크만" });
                    return Task.FromResult("배달 최적화: 같은 네트워크 PC 끼리만");
                }
            });
        else ok.Add("업데이트 업로드 공유 안 함");

        Step(62, "패킷 크기(MTU) 확인");
        try
        {
            int path = await PathMtuAsync(ct);
            if (path > 0 && L.Mtu > path && L.Mtu - path >= 8)
            {
                string alias = L.Name; int old = L.Mtu, nw = path;
                f.Add(new HealthFinding
                {
                    Id = "net.mtu", Title = $"패킷 크기(MTU)가 회선보다 큼 ({old} → {nw})", Admin = true,
                    Detail = "회선이 받을 수 있는 크기보다 큰 패킷을 보내면 쪼개거나 다시 보내느라 느려지고, 일부 사이트가 늦게 열립니다. (PPPoE·일부 공유기·VPN 에서 생김)",
                    FixText = $"MTU {nw} 로 맞추기",
                    Fix = async (o, _) =>
                    {
                        await Shell.Run("netsh", $"interface ipv4 set subinterface \"{alias}\" mtu={nw} store=persistent", o);
                        H.Wifi.Record(new WifiChange { Kind = "mtu", Target = alias, Old = old.ToString(), Title = $"MTU {old} → {nw}" });
                        return $"MTU {nw}";
                    }
                });
            }
            else if (path > 0) ok.Add($"MTU {L.Mtu} 정상");
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        Step(70, "hosts 파일 확인");
        var hosts = HostsEntries();
        if (hosts.Count > 30)
            f.Add(new HealthFinding
            {
                Id = "net.hosts", Title = $"hosts 파일에 주소가 {hosts.Count}개 들어 있음", Sev = Severity.Info, Recommended = false,
                Detail = "광고 차단·프로그램이 넣은 것이면 괜찮지만, 모르는 사이 넣어진 항목은 특정 사이트를 막거나 엉뚱한 곳으로 보낼 수 있습니다. 메모장으로 열어서 확인하세요.\n예: " + string.Join(", ", hosts.Take(5)),
                Guide = true, FixText = "hosts 파일 위치 열기",
                Fix = (_, _) => { Shell.Open("explorer.exe", "/select,\"" + Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts") + "\""); return Task.FromResult("hosts 파일 위치를 열었습니다"); }
            });

        Step(75, "게임용 네트워크 설정 확인");
        var thr = Throttle();
        if (thr != unchecked((int)0xFFFFFFFF))
            f.Add(new HealthFinding
            {
                Id = "net.throttle", Title = "멀티미디어 재생 중 네트워크 처리 제한 켜짐 (게임용)", Sev = Severity.Info, Recommended = false, Admin = true,
                Detail = "음악·영상이 재생될 때 Windows 가 네트워크 처리량을 일부러 제한합니다 (기본값). 음악을 켜고 온라인 게임을 하거나 큰 파일을 받을 때만 효과가 있습니다.",
                FixText = "네트워크 제한 풀기",
                Fix = (_, _) =>
                {
                    var old = thr == int.MinValue ? "none" : thr.ToString();
                    using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).CreateSubKey(ThrottleKey, true);
                    k.SetValue("NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), RegistryValueKind.DWord);
                    H.Wifi.Record(new WifiChange { Kind = "throttle", Old = old, Title = "네트워크 처리 제한 풀기" });
                    return Task.FromResult("네트워크 처리 제한을 풀었습니다 (다시 시작 후 적용)");
                }
            });

        Step(80, "DNS 속도 비교");
        try
        {
            var dns = await H.Wifi.DnsBenchAsync(ct);
            var cur = dns.Where(d => d.Current && d.Ms >= 0).OrderBy(d => d.Ms).FirstOrDefault();
            var fast = dns.Where(d => !d.Current && d.Ms >= 0 && d.Fail == 0).OrderBy(d => d.Ms).FirstOrDefault();
            if (fast != null && (cur == null || cur.Ms - fast.Ms >= 25 || dns.Where(d => d.Current).All(d => d.Fail >= 2)))
            {
                var idx = L.IfIndex; var fz = fast;
                f.Add(new HealthFinding
                {
                    Id = "net.dns", Title = cur == null ? "지금 DNS 가 응답하지 않거나 매우 느림" : $"DNS 가 느림 ({cur.Ms:0}ms, {fast.Name} 는 {fast.Ms:0}ms)",
                    Sev = Severity.Warning, Recommended = false, Admin = true,
                    Detail = "DNS 는 사이트 주소를 찾는 곳입니다. 느리면 사이트가 열리기 시작할 때마다 늦습니다. 바꾼 뒤에도 'DNS 자동으로 되돌리기'로 언제든 원래대로.",
                    FixText = $"DNS 를 {fast.Name}({fast.Address}) 로",
                    Fix = async (o, _) => await H.Wifi.ApplyDnsAsync(idx, fz.Name, o)
                });
            }
            else if (cur != null) ok.Add($"DNS {cur.Ms:0}ms");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { log?.Invoke("DNS 비교 실패: " + ex.Message); }

        Step(92, "인터넷을 많이 쓰는 프로그램 확인");
        var heavy = Apps().Where(a => a.Heavy).ToList();
        if (heavy.Count > 0)
            f.Add(new HealthFinding
            {
                Id = "net.apps", Title = $"인터넷을 많이 쓸 수 있는 프로그램이 켜져 있음 ({string.Join(", ", heavy.Select(a => a.Name).Distinct().Take(4))})",
                Sev = Severity.Info, Recommended = false,
                Detail = "클라우드 동기화·게임 런처 업데이트·토렌트는 뒤에서 인터넷을 크게 씁니다. 게임·화상 통화 중 느리면 잠깐 끄세요. 아래 '지금 인터넷을 쓰는 프로그램'에서 보고 끌 수 있습니다." + string.Concat(heavy.Select(a => $"\n· {a.Name}: {a.Note}"))
            });

        Findings = f.OrderByDescending(x => x.Sev).ThenBy(x => x.Fix == null).ToList();
        Ok = ok;
        Step(100, "인터넷 점검");
        return Findings;
    }

    HealthFinding AdvFix(string id, string title, string detail, string fixText, string adapter, WifiService.AdvProp p, string target, Severity sev, bool rec) => new()
    {
        Id = id, Title = title, Sev = sev, Recommended = rec, Admin = true,
        Detail = $"{detail}\n지금: {p.DisplayName} = {p.DisplayValue} → {target}", FixText = fixText,
        Fix = async (o, _) =>
        {
            var e = await WifiService.SetAdvAsync(adapter, p.Keyword, target, o);
            if (e != null) throw new Exception(e);
            H.Wifi.Record(new WifiChange { Kind = "adv", Target = adapter, Key = p.Keyword, Old = p.DisplayValue, Title = $"{p.DisplayName}: {p.DisplayValue} → {target}" });
            H.Wifi.MarkRestart(adapter);
            return $"{p.DisplayName}: {target}";
        }
    };

    // ================================================================== 읽기 도우미

    static async Task<(string auto, string rss)> TcpGlobalAsync()
    {
        try
        {
            var o = await Shell.PowerShell("$t=(Get-NetTCPSetting -SettingName Internet -ErrorAction SilentlyContinue).AutoTuningLevelLocal; $r=(Get-NetOffloadGlobalSetting -ErrorAction SilentlyContinue).ReceiveSideScaling; \"$t|$r\"", 30000);
            var line = o.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Contains('|')) ?? "|";
            var p = line.Split('|');
            return (p[0].Trim(), p.Length > 1 ? p[1].Trim() : "");
        }
        catch { return ("", ""); }
    }

    static (bool on, string server, string pac) Proxy()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            bool on = k?.GetValue("ProxyEnable") is int v && v != 0;
            return (on, on ? k?.GetValue("ProxyServer") as string ?? "" : "", k?.GetValue("AutoConfigURL") as string ?? "");
        }
        catch { return (false, "", ""); }
    }

    /// <summary>쪼개지 않고 1.1.1.1 까지 가는 가장 큰 패킷 (헤더 28 포함). 알 수 없으면 0</summary>
    static async Task<int> PathMtuAsync(CancellationToken ct)
    {
        using var p = new Ping();
        var opt = new PingOptions(64, true);
        async Task<bool> Fits(int payload)
        {
            for (int i = 0; i < 2; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var r = await p.SendPingAsync("1.1.1.1", 1500, new byte[payload], opt);
                    if (r.Status == IPStatus.Success) return true;
                    if (r.Status == IPStatus.PacketTooBig) return false;
                }
                catch (PingException) { }
            }
            return false;
        }
        if (!await Fits(1200)) return 0;          // ping 자체가 막혀 있으면 판단 안 함
        if (await Fits(1472)) return 1500;
        int lo = 1200, hi = 1472;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (await Fits(mid)) lo = mid; else hi = mid;
        }
        return lo + 28;
    }

    static List<string> HostsEntries()
    {
        try
        {
            var path = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
            return File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#"))
                       .Select(l => Regex.Split(l, @"\s+")).Where(x => x.Length >= 2 && x[1] != "localhost").Select(x => x[1]).ToList();
        }
        catch { return new(); }
    }

    const string ThrottleKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";

    /// <summary>NetworkThrottlingIndex (없으면 int.MinValue)</summary>
    static int Throttle()
    {
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(ThrottleKey);
            return k?.GetValue("NetworkThrottlingIndex") is int v ? v : int.MinValue;
        }
        catch { return 0; }
    }

    public static void RestoreThrottle(string old)
    {
        using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).CreateSubKey(ThrottleKey, true);
        if (old == "none") k.DeleteValue("NetworkThrottlingIndex", false);
        else k.SetValue("NetworkThrottlingIndex", int.Parse(old), RegistryValueKind.DWord);
    }

    public static void RestoreProxy(string old)
    {
        var p = old.Split('|', 2);
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", true);
        k?.SetValue("ProxyEnable", p[0] == "1" ? 1 : 0, RegistryValueKind.DWord);
        if (p.Length > 1 && p[1].Length > 0) k?.SetValue("AutoConfigURL", p[1]);
        Native.RefreshInternetSettings();
    }

    // ================================================================== 인터넷을 쓰는 프로그램

    static readonly (string exe, string note)[] HeavyApps =
    {
        ("OneDrive", "OneDrive 동기화"), ("GoogleDriveFS", "구글 드라이브 동기화"), ("Dropbox", "드롭박스 동기화"), ("iCloudDrive", "iCloud 동기화"),
        ("NaverMYBOX", "네이버 MYBOX 동기화"), ("MYBOX", "네이버 MYBOX 동기화"),
        ("steam", "스팀 (게임 업데이트·다운로드)"), ("steamwebhelper", "스팀"), ("EpicGamesLauncher", "에픽게임즈 런처"), ("Battle.net", "배틀넷 런처"),
        ("EADesktop", "EA 앱"), ("RiotClientServices", "라이엇 클라이언트"), ("upc", "유비소프트 커넥트"),
        ("qbittorrent", "토렌트"), ("uTorrent", "토렌트"), ("BitTorrent", "토렌트"), ("Transmission", "토렌트"),
        ("MoUsoCoreWorker", "Windows 업데이트"), ("TiWorker", "Windows 업데이트 설치"),
        ("Teams", "Teams"), ("Zoom", "Zoom"), ("Discord", "디스코드"),
    };

    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, int reserved);

    /// <summary>바깥(인터넷)과 연결된 TCP 연결 수가 많은 프로그램 순서</summary>
    public static List<NetApp> Apps()
    {
        var counts = new Dictionary<int, int>();
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 4 /*OWNER_PID_CONNECTIONS*/, 0);
        var buf = Marshal.AllocHGlobal(size + 4096);
        try
        {
            size += 4096;
            if (GetExtendedTcpTable(buf, ref size, false, 2, 4, 0) == 0)
            {
                int n = Marshal.ReadInt32(buf);
                for (int i = 0; i < n; i++)
                {
                    var row = buf + 4 + i * 24;
                    int state = Marshal.ReadInt32(row);
                    uint remote = (uint)Marshal.ReadInt32(row + 12);
                    int pid = Marshal.ReadInt32(row + 20);
                    if (state != 5 /*ESTABLISHED*/ || pid <= 4) continue;
                    var ip = new IPAddress(remote);
                    var b = ip.GetAddressBytes();
                    bool local = b[0] == 127 || b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 169 && b[1] == 254);
                    if (local) continue;
                    counts[pid] = counts.TryGetValue(pid, out var c) ? c + 1 : 1;
                }
            }
        }
        catch { }
        finally { Marshal.FreeHGlobal(buf); }

        var list = new List<NetApp>();
        foreach (var (pid, c) in counts)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                var a = new NetApp { Pid = pid, Name = p.ProcessName, Connections = c };
                try { a.Path = p.MainModule?.FileName ?? ""; } catch { }
                var hv = HeavyApps.FirstOrDefault(h => a.Name.Equals(h.exe, StringComparison.OrdinalIgnoreCase) || a.Name.StartsWith(h.exe, StringComparison.OrdinalIgnoreCase));
                if (hv.exe != null) { a.Heavy = true; a.Note = hv.note; }
                else if (a.Name.Equals("svchost", StringComparison.OrdinalIgnoreCase)) a.Note = "Windows 서비스";
                else if (a.Name is "chrome" or "msedge" or "whale" or "firefox") a.Note = "웹 브라우저";
                list.Add(a);
            }
            catch { }
        }
        return list.OrderByDescending(a => a.Heavy).ThenByDescending(a => a.Connections).ToList();
    }

    // ================================================================== 빠른 도구

    public static async Task<string> RenewIpAsync(Action<string> log)
    {
        await Shell.Run("ipconfig", "/release", log);
        await Shell.Run("ipconfig", "/renew", log);
        await Shell.Run("ipconfig", "/flushdns", log);
        await WifiService.WaitOnlineAsync(20);
        var l = Active();
        return l == null ? "IP 를 다시 받았지만 아직 연결되지 않았습니다. 잠시 뒤 다시 확인하세요." : $"IP 를 다시 받았습니다: {l.Ip} (공유기 {l.Gateway})";
    }
}

/// <summary>
/// 끊김 감시: 정한 시간 동안 2초마다 공유기와 인터넷(1.1.1.1)에 핑을 보내서
/// 끊긴 횟수·지연이 튄 횟수를 세고, 문제가 와이파이·공유기 쪽인지 통신사 쪽인지 알려줍니다.
/// </summary>
public sealed class NetWatch
{
    public bool Running { get; private set; }
    public DateTime Started, Until;
    public int Samples, GwFail, NetFail, GwDrops, NetDrops, Spikes;
    public double GwSum, NetSum, NetMax;
    int _gwN, _netN;
    public readonly List<string> Events = new();
    CancellationTokenSource _cts;
    public event Action Changed;

    public double GwAvg => _gwN == 0 ? -1 : GwSum / _gwN;
    public double NetAvg => _netN == 0 ? -1 : NetSum / _netN;

    public void Start(int minutes)
    {
        Stop();
        _cts = new CancellationTokenSource();
        Running = true; Started = DateTime.Now; Until = Started.AddMinutes(minutes);
        Samples = GwFail = NetFail = GwDrops = NetDrops = Spikes = 0; GwSum = NetSum = NetMax = 0; _gwN = _netN = 0;
        lock (Events) Events.Clear();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            string gw = WifiService.Gateway();
            bool gwDown = false, netDown = false;
            int gwMiss = 0, netMiss = 0;
            using var p1 = new Ping();
            using var p2 = new Ping();
            while (!ct.IsCancellationRequested && DateTime.Now < Until)
            {
                var t1 = gw == null ? Task.FromResult<PingReply>(null) : SafePing(p1, gw);
                var t2 = SafePing(p2, "1.1.1.1");
                await Task.WhenAll(t1, t2);
                Samples++;
                var r1 = t1.Result; var r2 = t2.Result;
                if (gw != null)
                {
                    if (r1?.Status == IPStatus.Success) { GwSum += r1.RoundtripTime; _gwN++; gwMiss = 0; if (gwDown) { gwDown = false; Add("공유기 연결 돌아옴"); } }
                    else { GwFail++; if (++gwMiss == 2 && !gwDown) { gwDown = true; GwDrops++; Add("공유기 응답 없음 (와이파이·랜선 끊김)"); } }
                }
                if (r2?.Status == IPStatus.Success)
                {
                    NetSum += r2.RoundtripTime; _netN++; netMiss = 0;
                    NetMax = Math.Max(NetMax, r2.RoundtripTime);
                    if (r2.RoundtripTime > 150 && NetAvg > 0 && r2.RoundtripTime > NetAvg * 3) { Spikes++; if (Spikes <= 30) Add($"지연 튐 {r2.RoundtripTime}ms"); }
                    if (netDown) { netDown = false; Add("인터넷 연결 돌아옴"); }
                }
                else { NetFail++; if (++netMiss == 2 && !netDown) { netDown = true; NetDrops++; Add(gwDown ? "인터넷 끊김 (공유기까지 끊김)" : "인터넷 끊김 (공유기는 정상 → 통신사·모뎀 쪽)"); } }
                Changed?.Invoke();
                try { await Task.Delay(2000, ct); } catch { break; }
            }
            Running = false;
            Add("감시 끝");
            Changed?.Invoke();
        });
    }

    static async Task<PingReply> SafePing(Ping p, string host)
    {
        try { return await p.SendPingAsync(host, 1500); } catch { return null; }
    }

    void Add(string s) { lock (Events) { Events.Insert(0, $"{DateTime.Now:HH:mm:ss}  {s}"); if (Events.Count > 200) Events.RemoveAt(Events.Count - 1); } }

    public void Stop() { _cts?.Cancel(); Running = false; }

    public string Verdict()
    {
        if (Samples < 5) return "아직 측정 중입니다.";
        if (GwDrops > 0) return $"공유기까지 {GwDrops}번 끊겼습니다 → 와이파이 신호·공유기·랜선 문제입니다. 와이파이 최적화 점검, 공유기 재부팅·위치 변경, 랜선 교체를 해보세요.";
        if (NetDrops > 0) return $"공유기는 괜찮은데 인터넷이 {NetDrops}번 끊겼습니다 → 통신사 회선·모뎀 쪽 문제일 가능성이 큽니다. 모뎀·공유기 전원을 껐다 켜고, 계속되면 통신사에 '끊김 기록'을 알려 점검을 요청하세요.";
        if (GwAvg > 15) return $"끊김은 없지만 공유기까지 평균 {GwAvg:0}ms 로 느립니다 (보통 1~5ms) → 와이파이 신호가 약하거나 혼잡합니다.";
        if (Spikes > Samples / 20) return $"끊김은 없지만 지연이 자주 튑니다 ({Spikes}번) → 다른 기기·프로그램이 인터넷을 많이 쓰거나 와이파이가 혼잡합니다.";
        return $"안정적입니다. 끊김 없음, 인터넷까지 평균 {NetAvg:0}ms.";
    }
}
