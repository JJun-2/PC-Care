using PcCare.Core;

namespace PcCare.Services;

public sealed class InstalledApp
{
    public string Key, Name, Publisher, Version, InstallLocation, UninstallString, QuietUninstall, DisplayIcon;
    public DateTime? InstallDate;
    public long Bytes;
    public bool Machine;          // HKLM (모든 사용자) → 지울 때 관리자 권한 필요할 수 있음
    public string Category = "";  // bank | junk | ""
    public string Note = "";      // 무슨 프로그램인지 한 줄 설명
    public bool Background;       // 지금 백그라운드 실행 중(프로세스·서비스)
    public string BackgroundWhat = "";
}

/// <summary>
/// 설치된 프로그램 목록 + 분류 + 삭제.
/// - 은행·관공서 보안 프로그램: 사이트 들어갈 때 깔리고, 그 뒤 계속 백그라운드에서 돌며 PC 를 느리게 함. 지워도 인증서 파일(NPKI)은 남고 필요하면 사이트에서 다시 설치하라고 안내함.
/// - 광고·불필요 의심: 끼워 깔린 체험판·툴바·가짜 최적화 프로그램
/// </summary>
public sealed class AppsService
{
    readonly AppHost H;
    public AppsService(AppHost h) => H = h;

    /// <summary>(이름에 들어가는 말, 설명)</summary>
    internal static readonly (string match, string note)[] Bank =
    {
        ("Safe Transaction", "안랩 세이프 트랜잭션 - 은행 사이트 키보드 해킹 방지"),
        ("AhnLab Online Security", "안랩 온라인 시큐리티 - 은행·카드사 보안"),
        ("ASTx", "안랩 ASTx - 은행 보안"),
        ("TouchEn", "라온시큐어 터치엔 - 키보드 보안"),
        ("nxKey", "키보드 보안 (터치엔 nxKey)"),
        ("IPinside", "인터리젠 IPinside - 접속 PC 정보 수집"),
        ("Interezen", "인터리젠 - 접속 정보 수집"),
        ("nProtect", "잉카 nProtect - 온라인 보안·키보드 보안"),
        ("INCA Internet", "잉카인터넷 보안 프로그램"),
        ("Veraport", "위즈베라 베라포트 - 보안 프로그램 설치 관리자"),
        ("Wizvera", "위즈베라 보안·설치 관리 프로그램"),
        ("Delfino", "위즈베라 델피노 - 공동인증서 로그인"),
        ("MagicLine", "드림시큐리티 매직라인 - 공동인증서"),
        ("Dream Security", "드림시큐리티 인증서 프로그램"),
        ("AnySign", "한컴시큐어 AnySign - 전자서명"),
        ("XecureWeb", "XecureWeb - 공동인증서·암호화"),
        ("Xecure", "Xecure 보안 프로그램"),
        ("INISAFE", "이니텍 INISAFE - 공동인증서"),
        ("CrossWeb", "이니텍 CrossWeb EX - 공동인증서"),
        ("KSign", "KSign - 공동인증서"),
        ("KSignCASE", "KSignCASE - 공동인증서"),
        ("UniSign", "UniSign - 전자서명"),
        ("SignKorea", "코스콤 SignKorea - 인증서"),
        ("TradeSign", "TradeSign - 인증서"),
        ("CrossCert", "한국전자인증 - 인증서"),
        ("MoaSign", "모아사인 - 인증서"),
        ("ePageSAFER", "마크애니 ePageSAFER - 관공서 문서 인쇄 보안"),
        ("MarkAny", "마크애니 - 문서 보안·인쇄 보안"),
        ("Document SAFER", "마크애니 문서 보안"),
        ("K-Defense", "K-Defense - 키보드 보안"),
        ("Kings Online Security", "킹스정보통신 - 온라인 보안"),
        ("KDefense", "키보드 보안"),
        ("SecuKeyPad", "보안 키패드"),
        ("Secure KeyStroke", "소프트캠프 - 키보드 보안"),
        ("SoftCamp", "소프트캠프 보안 프로그램"),
        ("ClientKeeper", "키보드 보안"),
        ("SKCertService", "인증서 서비스"),
        ("CertService", "인증서 서비스"),
        ("UbiKey", "유비키 - 인증서 보관"),
        ("Ubikey", "유비키 - 인증서 보관"),
        ("ezPDF Reader TCD", "관공서 문서 뷰어"),
        ("Printmade", "관공서 출력 보안"),
        ("ClipReport", "관공서·은행 출력 프로그램"),
        ("RexpertViewer", "관공서 출력 뷰어"),
        ("AhnLab Policy Agent", "안랩 보안 정책 에이전트"),
        ("WebCube", "웹큐브 - 키보드 보안"),
        ("Wizin", "위즈인 - 보안"),
        ("NOS ", "nProtect Online Security"),
    };

    internal static readonly (string match, string note)[] Junk =
    {
        ("McAfee", "맥아피 - 새 PC 에 끼워 깔린 체험판인 경우가 많음 (다른 백신을 쓰면 지워도 됨)"),
        ("Norton", "노턴 - 체험판인 경우가 많음 (다른 백신을 쓰면 지워도 됨)"),
        ("WildTangent", "끼워 깔린 게임 광고 프로그램"),
        ("IObit", "IObit - 광고·끼워팔기가 많은 최적화 프로그램"),
        ("Driver Booster", "드라이버 부스터 - 광고·유료 유도"),
        ("Advanced SystemCare", "어드밴스드 시스템케어 - 광고·유료 유도"),
        ("Toolbar", "브라우저 툴바 - 광고·검색 변경"),
        ("Ask.com", "애스크 툴바 - 광고"),
        ("Conduit", "콘듀잇 - 검색 납치 프로그램"),
        ("Baidu", "바이두 - 끼워 깔린 프로그램"),
        ("360 Total Security", "360 - 끼워 깔린 보안 프로그램"),
        ("Segurazo", "Segurazo - 악성 의심 백신"),
        ("ByteFence", "ByteFence - 끼워 깔리는 광고성 프로그램"),
        ("Reimage", "Reimage - 가짜 PC 수리 유료 유도"),
        ("Restoro", "Restoro - 가짜 PC 수리 유료 유도"),
        ("PC Optimizer", "가짜 최적화 프로그램 의심"),
        ("SpeedUpMyPC", "가짜 최적화 프로그램 의심"),
        ("OneSafe", "가짜 PC 클리너 의심"),
        ("WebDiscover", "광고 브라우저"),
        ("Wajam", "광고 프로그램"),
        ("Yandex", "끼워 깔린 브라우저·툴바"),
        ("Hola", "Hola VPN - 내 PC 를 남이 쓰게 하는 VPN"),
        ("Shopping", "쇼핑 광고 프로그램 의심"),
        ("Coupon", "쿠폰 광고 프로그램 의심"),
        ("Search Protect", "검색 납치 프로그램"),
        ("Booking.com", "끼워 깔린 광고 바로가기"),
    };

    /// <summary>절대 목록에 '지워도 됨'으로 표시하지 않을 것 (백신·드라이버·런타임 등)</summary>
    internal static readonly string[] Never =
    {
        "V3 Lite", "V3 365", "V3 Internet Security", "Microsoft", "Windows", "NVIDIA", "AMD Software", "Radeon", "Intel", "Realtek",
        "Visual C++", ".NET", "DirectX", "Graphics Driver", "Audio Driver", "Chipset", "Steam", "PC Care"
    };

    public List<InstalledApp> Last { get; private set; } = new();

    public Task<List<InstalledApp>> ScanAsync() => Task.Run(() =>
    {
        var list = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64), (RegistryHive.CurrentUser, RegistryView.Registry32) })
        {
            RegistryKey un;
            try { un = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"); } catch { continue; }
            if (un == null) continue;
            using (un)
            foreach (var sub in un.GetSubKeyNames())
            {
                try
                {
                    using var k = un.OpenSubKey(sub);
                    if (k == null) continue;
                    var name = (k.GetValue("DisplayName") as string ?? "").Trim();
                    if (name.Length == 0) continue;
                    if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (k.GetValue("ParentKeyName") != null) continue; // 업데이트·하위 항목
                    var rt = k.GetValue("ReleaseType") as string ?? "";
                    if (rt.Contains("Update") || rt.Contains("Hotfix") || rt.Contains("Security")) continue;
                    var unstr = (k.GetValue("UninstallString") as string ?? "").Trim();
                    var quiet = (k.GetValue("QuietUninstallString") as string ?? "").Trim();
                    if (unstr.Length == 0 && quiet.Length == 0) continue;
                    var ver = k.GetValue("DisplayVersion") as string ?? "";
                    if (!seen.Add(name + "|" + ver)) continue;
                    var app = new InstalledApp
                    {
                        Key = $"{hive}|{view}|{sub}", Name = name, Version = ver,
                        Publisher = (k.GetValue("Publisher") as string ?? "").Trim(),
                        InstallLocation = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"'),
                        DisplayIcon = (k.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim().Trim('"'),
                        UninstallString = unstr, QuietUninstall = quiet,
                        Machine = hive == RegistryHive.LocalMachine
                    };
                    if (k.GetValue("EstimatedSize") is int kb && kb > 0) app.Bytes = kb * 1024L;
                    var d = k.GetValue("InstallDate") as string;
                    if (d != null && d.Length == 8 && DateTime.TryParseExact(d, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt)) app.InstallDate = dt;
                    Classify(app);
                    list.Add(app);
                }
                catch { }
            }
        }
        MarkBackground(list);
        Last = list.OrderBy(a => a.Category == "bank" ? 0 : a.Category == "junk" ? 1 : 2).ThenBy(a => a.Name).ToList();
        return Last;
    });

    static void Classify(InstalledApp a)
    {
        string text = a.Name + " " + a.Publisher;
        if (Never.Any(n => a.Name.Contains(n, StringComparison.OrdinalIgnoreCase))) return;
        var b = Bank.FirstOrDefault(x => text.Contains(x.match, StringComparison.OrdinalIgnoreCase));
        if (b.match != null) { a.Category = "bank"; a.Note = b.note; return; }
        var j = Junk.FirstOrDefault(x => text.Contains(x.match, StringComparison.OrdinalIgnoreCase));
        if (j.match != null) { a.Category = "junk"; a.Note = j.note; }
    }

    static string FolderOf(InstalledApp a)
    {
        if (!string.IsNullOrEmpty(a.InstallLocation) && Directory.Exists(a.InstallLocation)) return a.InstallLocation.TrimEnd('\\') + "\\";
        if (!string.IsNullOrEmpty(a.DisplayIcon) && File.Exists(a.DisplayIcon))
        {
            var dir = Path.GetDirectoryName(a.DisplayIcon);
            // C:\Windows 같은 공용 폴더 아이콘은 무시
            if (dir != null && !dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return dir.TrimEnd('\\') + "\\";
        }
        return null;
    }

    /// <summary>프로그램 폴더에서 실행 중인 프로세스·자동 시작 서비스가 있으면 '백그라운드'</summary>
    static void MarkBackground(List<InstalledApp> list)
    {
        var procs = new List<(string name, string path)>();
        foreach (var p in Process.GetProcesses())
            using (p) { var path = Native.ProcessPath(p.Id); if (!string.IsNullOrEmpty(path)) procs.Add((p.ProcessName, path)); }
        var services = new List<(string name, string path)>();
        try
        {
            using var sk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            foreach (var n in sk?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                try
                {
                    using var s = sk.OpenSubKey(n);
                    if (s?.GetValue("Start") is not int start || start > 2) continue; // 2 = 자동 시작
                    var img = Environment.ExpandEnvironmentVariables(s.GetValue("ImagePath") as string ?? "").Trim().Trim('"');
                    if (img.Length > 0) services.Add((n, img));
                }
                catch { }
            }
        }
        catch { }
        foreach (var a in list)
        {
            var dir = FolderOf(a);
            if (dir == null) continue;
            var running = procs.Where(p => p.path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)).Select(p => p.name).Distinct().ToList();
            var svc = services.Where(s => s.path.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || s.path.StartsWith("\"" + dir, StringComparison.OrdinalIgnoreCase)).Select(s => s.name).ToList();
            if (running.Count + svc.Count == 0) continue;
            a.Background = true;
            a.BackgroundWhat = string.Join(", ", running.Take(3).Concat(svc.Take(2).Select(s => "서비스 " + s)));
            if (a.Bytes == 0) try { a.Bytes = MoveService.SizeOf(dir); } catch { }
        }
    }

    /// <summary>제거 명령을 (실행 파일, 인수) 로 나눔. MSI 는 /I 를 /X(제거)로</summary>
    static (string file, string args) Parse(string cmd)
    {
        cmd = cmd.Trim();
        var m = System.Text.RegularExpressions.Regex.Match(cmd, @"^msiexec(\.exe)?\s+(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
        {
            var args = System.Text.RegularExpressions.Regex.Replace(m.Groups[2].Value, @"/I\s*\{", "/X{", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return ("msiexec.exe", args);
        }
        if (cmd.StartsWith("\""))
        {
            int end = cmd.IndexOf('"', 1);
            if (end > 0) return (cmd[1..end], cmd[(end + 1)..].Trim());
        }
        int exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) return (cmd[..(exe + 4)], cmd[(exe + 4)..].Trim());
        return (cmd, "");
    }

    bool StillInstalled(InstalledApp a)
    {
        try
        {
            var parts = a.Key.Split('|');
            var hive = Enum.Parse<RegistryHive>(parts[0]); var view = Enum.Parse<RegistryView>(parts[1]);
            using var k = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + parts[2]);
            return k != null;
        }
        catch { return false; }
    }

    /// <summary>제거 프로그램 실행 → 끝날 때까지 기다림 → 정말 지워졌는지 확인</summary>
    public async Task<string> UninstallAsync(InstalledApp a, CancellationToken ct)
    {
        var cmd = !string.IsNullOrEmpty(a.QuietUninstall) ? a.QuietUninstall : a.UninstallString;
        var (file, args) = Parse(cmd);
        var psi = new ProcessStartInfo(file, args) { UseShellExecute = true };
        if (a.Machine && !SysInfo.IsAdmin) psi.Verb = "runas";
        try
        {
            using var p = Process.Start(psi);
            if (p != null) await p.WaitForExitAsync(ct);
        }
        catch (System.ComponentModel.Win32Exception) { return $"✖ {a.Name}: 관리자 권한을 허용하지 않아 지우지 않았습니다."; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return $"✖ {a.Name}: 제거 프로그램을 실행하지 못했습니다 ({ex.Message})."; }
        // 제거 프로그램이 다른 창을 띄우고 먼저 끝나는 경우가 있어 잠깐 기다리며 확인
        for (int i = 0; i < 20 && StillInstalled(a); i++) await Task.Delay(1500, ct);
        if (StillInstalled(a)) return $"… {a.Name}: 제거 창이 아직 떠 있거나 취소된 것 같습니다. 제거 창을 끝까지 진행한 뒤 '새로 고침'을 눌러 확인하세요.";
        Log.Act("프로그램 삭제: " + a.Name);
        return $"✔ {a.Name} 삭제됨";
    }
}
