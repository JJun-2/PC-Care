using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>그래픽카드 설정을 바꾼 기록 (되돌리기용)</summary>
public sealed class GpuChange
{
    public string Kind { get; set; } = "";    // reg | pwr | tweak
    public string Target { get; set; } = "";  // reg: HKCU\... 또는 HKLM\... / pwr: 하위그룹 GUID / tweak: id
    public string Key { get; set; } = "";     // reg: 값 이름 / pwr: 설정 GUID
    public string Old { get; set; } = "";     // reg: "<none>" · "d:숫자" · "s:문자" / pwr: "AC값,DC값"
    public string Title { get; set; } = "";
    public DateTime When { get; set; } = DateTime.Now;
}

public sealed class GpuCard
{
    public string Name { get; set; } = "";
    public string Driver { get; set; } = "";
    public DateTime? DriverDate { get; set; }
    public long RamMB { get; set; }
    public string Vendor => Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "nvidia" : Regex.IsMatch(Name, "AMD|Radeon", RegexOptions.IgnoreCase) ? "amd" : Name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "intel" : "";
    public bool Discrete => Vendor == "nvidia" || (Vendor == "amd" && !Regex.IsMatch(Name, @"Radeon\(TM\) Graphics|Vega \d+ Graphics|Radeon Graphics$", RegexOptions.IgnoreCase)) || Regex.IsMatch(Name, "Arc A|Arc B", RegexOptions.IgnoreCase);
}

/// <summary>
/// 그래픽카드 최대한 쓰기: 점검 → 찾은 것만 체크 목록 → 모두/골라서 고치기 → 원래대로.
/// GPU 하드웨어 예약, 창 모드 게임 최적화·가변 주사율, 게임마다 고성능 그래픽카드 지정(노트북 내장+외장),
/// PCI Express 절전 끄기, Windows 게임 모드·백그라운드 녹화, 드라이버, 모니터 주사율, 엔비디아 제어판 안내
/// </summary>
public sealed class GpuService
{
    readonly AppHost H;
    public GpuService(AppHost h) => H = h;
    public List<GpuCard> Gpus { get; private set; } = new();

    const string PrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    const string GlobalName = "DirectXUserGlobalSettings";
    const string HagsKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    const string SubPcie = "501a4d13-42af-4429-9fd1-a8218c268e20", Aspm = "ee12f906-d277-404b-b6da-e5fa1a576df5";

    public bool Hybrid => Gpus.Count(g => g.Discrete) >= 1 && Gpus.Any(g => !g.Discrete && g.Vendor is "intel" or "amd");

    public async Task<List<GpuCard>> ReadGpusAsync()
    {
        var o = await Shell.PowerShell("Get-CimInstance Win32_VideoController | Where-Object { $_.Name -notmatch 'Basic|Remote|Virtual|Parsec|Meta' } | ForEach-Object { [pscustomobject]@{ Name=[string]$_.Name; Driver=[string]$_.DriverVersion; Date=$(if ($_.DriverDate) { $_.DriverDate.ToString('yyyy-MM-dd') } else { '' }); Ram=[long]$_.AdapterRAM } } | ConvertTo-Json -Compress", 30000);
        var list = new List<GpuCard>();
        try
        {
            var t = o.Trim(); var i = t.IndexOfAny(new[] { '[', '{' });
            if (i >= 0)
            {
                t = t[i..];
                using var doc = JsonDocument.Parse(t.StartsWith("{") ? "[" + t + "]" : t);
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    var g = new GpuCard { Name = e.GetProperty("Name").GetString() ?? "", Driver = e.GetProperty("Driver").GetString() ?? "" };
                    if (DateTime.TryParse(e.GetProperty("Date").GetString(), out var d)) g.DriverDate = d;
                    if (e.TryGetProperty("Ram", out var r) && r.ValueKind == JsonValueKind.Number) g.RamMB = Math.Max(0, r.GetInt64()) / 1048576;
                    list.Add(g);
                }
            }
        }
        catch (Exception ex) { Log.Warn("그래픽카드 읽기: " + ex.Message); }
        // AdapterRAM 은 4GB 까지만 나오므로 엔비디아는 드라이버에 다시 물음
        var nv = LowImpact.Gpu();
        if (nv is var (_, _, _, mt) && mt > 0) foreach (var g in list.Where(x => x.Vendor == "nvidia")) g.RamMB = mt.Value;
        Gpus = list;
        return list;
    }

    // ------------------------------------------------------------------ 레지스트리·전원 도우미 (바꾸기 전 값 기록)

    static RegistryKey Root(string target, out string sub)
    {
        var hive = target.StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser;
        sub = target[(target.IndexOf('\\') + 1)..];
        return hive;
    }

    static string ReadOld(string target, string name)
    {
        using var k = Root(target, out var sub).OpenSubKey(sub);
        var v = k?.GetValue(name);
        return v switch { null => "<none>", int i => "d:" + i, _ => "s:" + v };
    }

    void SetReg(string target, string name, object value, string title)
    {
        var old = ReadOld(target, name);
        using var k = Root(target, out var sub).CreateSubKey(sub, true);
        if (value is int i) k.SetValue(name, i, RegistryValueKind.DWord); else k.SetValue(name, value.ToString(), RegistryValueKind.String);
        if (!H.S.GpuChanges.Any(c => c.Kind == "reg" && c.Target == target && c.Key == name)) // 처음 값만 기억
            H.S.GpuChanges.Add(new GpuChange { Kind = "reg", Target = target, Key = name, Old = old, Title = title });
        H.Save();
    }

    static async Task<(int ac, int dc)?> PowerValueAsync(string sub, string setting)
    {
        var o = await Shell.Capture("powercfg", $"/q SCHEME_CURRENT {sub} {setting}", 15000);
        var hex = Regex.Matches(o, @"(?m)^.*AC.*:\s*0x([0-9a-fA-F]+)\s*$").Select(m => m.Groups[1].Value).ToList();
        var hexDc = Regex.Matches(o, @"(?m)^.*DC.*:\s*0x([0-9a-fA-F]+)\s*$").Select(m => m.Groups[1].Value).ToList();
        if (hex.Count == 0) return null;
        return (Convert.ToInt32(hex[^1], 16), hexDc.Count > 0 ? Convert.ToInt32(hexDc[^1], 16) : Convert.ToInt32(hex[^1], 16));
    }

    // ------------------------------------------------------------------ 게임마다 고성능 그래픽카드

    /// <summary>바로 가기의 게임 + 등록한 게임 exe 중 경로를 아는 것</summary>
    public List<string> GamePaths()
    {
        var r = new List<string>();
        foreach (var l in H.S.Launchers.Where(l => l.Kind == "game"))
            if (l.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(l.Target)) r.Add(l.Target);
        foreach (var e in H.S.Game.GameExes.Where(x => Path.IsPathRooted(x) && File.Exists(x))) r.Add(e);
        return r.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string PrefOf(string exe)
    {
        using var k = Registry.CurrentUser.OpenSubKey(PrefKey);
        return k?.GetValue(exe) as string ?? "";
    }

    /// <summary>이 게임을 고성능 그래픽카드로 (다음 실행부터)</summary>
    public bool EnsureHighPerf(string exe)
    {
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
        if (PrefOf(exe).Contains("GpuPreference=2;")) return false;
        try { SetReg(@"HKCU\" + PrefKey, exe, "GpuPreference=2;", $"고성능 그래픽카드: {Path.GetFileName(exe)}"); Log.Act($"고성능 그래픽카드로 지정: {exe}"); return true; }
        catch { return false; }
    }

    // ------------------------------------------------------------------ 점검

    public async Task<(List<HealthFinding> found, List<string> ok)> ScanAsync(Action<string> log, CancellationToken ct)
    {
        var f = new List<HealthFinding>(); var ok = new List<string>();
        log?.Invoke("· 그래픽카드 확인");
        var gpus = await ReadGpusAsync();
        foreach (var g in gpus) ok.Add($"{g.Name}{(g.RamMB > 0 ? $" · {g.RamMB / 1024.0:0.#}GB" : "")} · 드라이버 {g.Driver}{(g.DriverDate is DateTime d ? $" ({d:yyyy-MM-dd})" : "")}");
        if (gpus.Count == 0) ok.Add("그래픽카드 정보를 읽지 못했습니다");

        // 1) GPU 하드웨어 예약
        log?.Invoke("· GPU 하드웨어 예약");
        int? hags = null;
        try { using var k = Registry.LocalMachine.OpenSubKey(HagsKey); hags = k?.GetValue("HwSchMode") as int?; } catch { }
        if (hags == 2) ok.Add("하드웨어 가속 GPU 예약 켜짐");
        else if (hags == 1)
            f.Add(new HealthFinding { Id = "gpu.hags", Title = "하드웨어 가속 GPU 예약이 꺼져 있음", Admin = true, Sev = Severity.Warning, FixText = "GPU 예약 켜기 (다시 시작 뒤 적용)",
                Detail = "그래픽카드가 화면 그리기 순서를 직접 관리하게 해서 지연이 줄고 CPU 부담이 줄어듭니다 (Windows 10 2004 이상, 지원 드라이버). 다시 시작해야 적용됩니다. 켠 뒤 오히려 끊기는 게임이 있으면 '원래대로 되돌리기'.",
                Fix = (_, _) => { SetReg(@"HKLM\" + HagsKey, "HwSchMode", 2, "하드웨어 가속 GPU 예약 켬"); return Task.FromResult("GPU 예약을 켰습니다 — PC 를 다시 시작하면 적용됩니다"); } });
        else ok.Add("GPU 예약: 이 그래픽카드·드라이버는 설정이 없음");

        // 2) 창 모드 게임 최적화 + 가변 주사율 (Windows 11)
        bool win11 = Environment.OSVersion.Version.Build >= 22000;
        string global; using (var k = Registry.CurrentUser.OpenSubKey(PrefKey)) global = k?.GetValue(GlobalName) as string ?? "";
        if (win11)
        {
            bool swap = global.Contains("SwapEffectUpgradeEnable=1"), vrr = global.Contains("VRROptimizeEnable=1");
            if (swap && vrr) ok.Add("창 모드 게임 최적화·가변 주사율 켜짐");
            else
                f.Add(new HealthFinding { Id = "gpu.winopt", Title = "창 모드 게임 최적화" + (!vrr ? "·가변 주사율(VRR) 최적화" : "") + " 꺼져 있음", Sev = Severity.Warning, FixText = "창 모드 게임 최적화 켜기",
                    Detail = "창 모드·전체 창 모드로 하는 게임(DirectX 10·11)을 전체 화면처럼 빠르게 그려서 지연이 줄고 프레임이 오릅니다. 가변 주사율(G-SYNC·FreeSync) 모니터면 화면 찢어짐도 줄어듭니다.",
                    Fix = (_, _) =>
                    {
                        var parts = global.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("SwapEffectUpgradeEnable") && !p.StartsWith("VRROptimizeEnable")).ToList();
                        parts.Add("SwapEffectUpgradeEnable=1"); parts.Add("VRROptimizeEnable=1");
                        SetReg(@"HKCU\" + PrefKey, GlobalName, string.Join(";", parts) + ";", "창 모드 게임 최적화·VRR 켬");
                        return Task.FromResult("창 모드 게임 최적화·가변 주사율 최적화를 켰습니다 (게임을 다시 켜면 적용)");
                    } });
        }

        // 3) 게임마다 고성능 그래픽카드
        log?.Invoke("· 게임별 그래픽카드 지정");
        var games = GamePaths();
        var notSet = games.Where(g => !PrefOf(g).Contains("GpuPreference=2;")).ToList();
        if (notSet.Count > 0)
            f.Add(new HealthFinding { Id = "gpu.pref", Title = $"게임 {notSet.Count}개가 '고성능 그래픽카드'로 지정되지 않음" + (Hybrid ? " (내장 그래픽으로 돌 수 있음)" : ""),
                Sev = Hybrid ? Severity.Warning : Severity.Info, Recommended = true, FixText = "게임을 고성능 그래픽카드로 지정",
                Detail = (Hybrid ? "이 PC 는 내장 그래픽과 외장 그래픽카드가 함께 있어서, 지정하지 않으면 게임이 느린 내장 그래픽으로 실행될 수 있습니다. " : "외장 그래픽카드만 있으면 큰 차이는 없지만, 지정해 두면 Windows 가 늘 고성능 쪽을 고릅니다. ") +
                         "Windows 설정 > 시스템 > 디스플레이 > 그래픽의 '고성능'과 같습니다. 게임을 다시 켜면 적용.\n" + string.Join("\n", notSet.Take(8).Select(g => "· " + Path.GetFileName(g))) + (notSet.Count > 8 ? $"\n… 외 {notSet.Count - 8}개" : ""),
                Fix = (_, _) => Task.FromResult($"게임 {notSet.Count(EnsureHighPerf)}개를 고성능 그래픽카드로 지정했습니다") });
        else if (games.Count > 0) ok.Add($"게임 {games.Count}개 고성능 그래픽카드로 지정됨");
        else ok.Add("경로를 아는 게임이 없음 ('바로 가기'에 게임을 넣거나 '게임 부스트 > 게임 찾기')");

        // 4) PCI Express 절전 (그래픽카드 연결 통로)
        log?.Invoke("· PCI Express 절전");
        var aspm = await PowerValueAsync(SubPcie, Aspm);
        if (aspm is (int ac, int dc) && ac != 0)
            f.Add(new HealthFinding { Id = "gpu.pcie", Title = "PCI Express 링크 절전이 켜져 있음 (충전·전원 연결 때)", Sev = Severity.Warning, FixText = "PCI Express 절전 끄기",
                Detail = "그래픽카드와 메인보드 사이 통로가 절전하느라 잠깐씩 느려질 수 있습니다. 전원이 연결돼 있을 때만 끕니다 (배터리 때는 그대로).",
                Fix = async (o, _) =>
                {
                    await Shell.Run("powercfg", $"/setacvalueindex SCHEME_CURRENT {SubPcie} {Aspm} 0", o);
                    await Shell.Run("powercfg", "/setactive SCHEME_CURRENT", o);
                    if (!H.S.GpuChanges.Any(c => c.Kind == "pwr" && c.Key == Aspm))
                        H.S.GpuChanges.Add(new GpuChange { Kind = "pwr", Target = SubPcie, Key = Aspm, Old = $"{ac},{dc}", Title = "PCI Express 절전 끔 (전원 연결 때)" });
                    H.Save();
                    return "PCI Express 절전을 껐습니다 (전원 연결 때)";
                } });
        else if (aspm != null) ok.Add("PCI Express 절전 꺼짐");

        // 5) Windows 게임 모드·백그라운드 녹화
        foreach (var id in new[] { "perf.gamemode", "perf.gamedvr" })
        {
            var t = H.Tweaks.Get(id);
            if (t == null || H.Tweaks.IsLocked(t)) continue;
            if (H.Tweaks.IsApplied(t)) { ok.Add(t.Title + " ✔"); continue; }
            var tt = t;
            f.Add(new HealthFinding { Id = "gpu." + id, Title = t.Title + " 안 됨", Detail = t.Desc, Sev = Severity.Warning, FixText = t.Title, Admin = t.Admin,
                Fix = (_, _) =>
                {
                    if (!H.Tweaks.Apply(tt)) throw new Exception("바꾸지 못했습니다");
                    H.S.GpuChanges.Add(new GpuChange { Kind = "tweak", Target = tt.Id, Title = tt.Title }); H.Save();
                    return Task.FromResult(tt.Title + " 했습니다");
                } });
        }

        // 6) 드라이버
        foreach (var g in gpus.Where(x => x.Discrete && x.DriverDate is DateTime dd && dd < DateTime.Today.AddMonths(-6)))
        {
            var url = g.Vendor switch { "nvidia" => "https://www.nvidia.com/ko-kr/software/nvidia-app/", "amd" => "https://www.amd.com/ko/support/download/drivers.html", _ => "https://www.intel.co.kr/content/www/kr/ko/download-center/home.html" };
            f.Add(new HealthFinding { Id = "gpu.driver." + g.Vendor, Title = $"{g.Name} 드라이버가 오래됨 ({g.DriverDate:yyyy-MM-dd})", Sev = Severity.Info, Recommended = false, Guide = true,
                Detail = "새 게임은 새 드라이버에서 성능 개선·오류 수정이 많습니다. 그래픽카드 회사 프로그램(엔비디아 앱·AMD 아드레날린·인텔 그래픽 소프트웨어)에서 최신 드라이버를 받으세요. (오래된 그래픽카드는 회사가 새 드라이버를 더 내지 않을 수 있습니다 — 받는 곳에서 이미 최신이면 그대로 두세요)",
                FixText = "드라이버 받는 곳 열기", Fix = (_, _) => Task.FromResult(Shell.Open(url) ? $"드라이버 받는 곳을 열었습니다 ({url})" : throw new Exception("브라우저를 열지 못했습니다: " + url)) });
        }

        // 7) 모니터 주사율
        foreach (var (dev, cur, max, w, hgt) in LowImpact.RefreshRates())
            if (max > cur && cur > 0)
                f.Add(new HealthFinding { Id = "gpu.hz." + dev, Title = $"모니터가 {cur}Hz 로 설정됨 — {max}Hz 까지 됨 ({w}×{hgt})", Sev = Severity.Warning, Recommended = false, Guide = true,
                    Detail = $"그래픽카드가 아무리 빨라도 모니터가 {cur}Hz 면 초당 {cur}장까지만 보입니다. 설정 > 디스플레이 > 고급 디스플레이 > 새로 고침 빈도에서 {max}Hz 를 고르세요.",
                    FixText = "고급 디스플레이 설정 열기", Fix = (_, _) => Task.FromResult(Shell.Open("ms-settings:display-advanced") ? "고급 디스플레이 설정을 열었습니다" : throw new Exception("설정을 열지 못했습니다")) });

        // 8) 엔비디아 제어판 (PC Care 가 바꿀 수 없는 것: 안내)
        if (gpus.Any(g => g.Vendor == "nvidia"))
            f.Add(new HealthFinding { Id = "gpu.nvcp", Title = "엔비디아 제어판에서 확인하면 좋은 것 (직접)", Sev = Severity.Info, Recommended = false, Guide = true,
                Detail = "바탕화면 오른쪽 클릭 > NVIDIA 제어판 > 3D 설정 관리 > 전역 설정:\n· 전원 관리 모드: 최대 성능 선호\n· 저지연 모드: 켜기 (경쟁 게임은 '울트라')\n· 셰이더 캐시 크기: 10GB 이상\n· 수직 동기: 끄기 (G-SYNC 모니터면 G-SYNC 켜고 게임 안에서 프레임 제한)\n이 설정들은 엔비디아만 바꿀 수 있어서 PC Care 는 안내만 합니다.",
                FixText = "NVIDIA 제어판 열기", Fix = (_, _) =>
                {
                    var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\Control Panel Client\nvcplui.exe");
                    if (File.Exists(p)) Shell.Open(p); else Shell.Open("shell:AppsFolder\\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel");
                    return Task.FromResult("NVIDIA 제어판을 열었습니다");
                } });
        if (gpus.Any(g => g.Vendor == "intel" && g.Discrete))
            f.Add(new HealthFinding { Id = "gpu.intel", Title = "인텔 그래픽 소프트웨어에서 확인하면 좋은 것 (직접)", Sev = Severity.Info, Recommended = false, Guide = true,
                Detail = "Intel Graphics Software(또는 Arc Control) > 그래픽: 저지연 모드 켜기, 전원 '성능' 우선. Arc 그래픽카드는 메인보드 BIOS 에서 'Resizable BAR(ReBAR)'를 켜야 제 성능이 나옵니다.",
                FixText = "인텔 드라이버 페이지 열기", Fix = (_, _) => Task.FromResult(Shell.Open("https://www.intel.co.kr/content/www/kr/ko/download-center/home.html") ? "열었습니다" : throw new Exception("브라우저를 열지 못했습니다")) });
        if (gpus.Any(g => g.Vendor == "amd" && g.Discrete) && !gpus.Any(g => g.Vendor == "nvidia"))
            f.Add(new HealthFinding { Id = "gpu.amd", Title = "AMD 아드레날린에서 확인하면 좋은 것 (직접)", Sev = Severity.Info, Recommended = false, Guide = true,
                Detail = "AMD Software(아드레날린) > 게임 > 그래픽: Radeon Anti-Lag 켜기, Radeon Boost(선택), 셰이더 캐시 'AMD 최적화'. 이 설정은 AMD 프로그램에서만 바꿀 수 있습니다.",
                FixText = "AMD 드라이버 페이지 열기", Fix = (_, _) => { Shell.Open("https://www.amd.com/ko/support/download/drivers.html"); return Task.FromResult("열었습니다"); } });

        var nvNow = LowImpact.Gpu();
        if (nvNow is var (t2, l2, mu2, mt2) && t2 != null) ok.Add($"지금 그래픽카드: {t2}°C · 사용률 {l2}% · 메모리 {mu2 / 1024.0:0.0}/{mt2 / 1024.0:0}GB");
        return (f, ok);
    }

    // ------------------------------------------------------------------ 되돌리기

    public async Task<string> RestoreAllAsync(Action<string> log)
    {
        var list = H.S.GpuChanges.ToList();
        if (list.Count == 0) return "되돌릴 그래픽카드 설정이 없습니다.";
        int ok = 0; var fail = new List<string>();
        foreach (var c in Enumerable.Reverse(list))
        {
            try
            {
                switch (c.Kind)
                {
                    case "reg":
                        using (var k = Root(c.Target, out var sub).OpenSubKey(sub, true))
                        {
                            if (k == null) break;
                            if (c.Old == "<none>") k.DeleteValue(c.Key, false);
                            else if (c.Old.StartsWith("d:")) k.SetValue(c.Key, int.Parse(c.Old[2..]), RegistryValueKind.DWord);
                            else k.SetValue(c.Key, c.Old[2..], RegistryValueKind.String);
                        }
                        break;
                    case "pwr":
                        var p = c.Old.Split(',');
                        await Shell.Run("powercfg", $"/setacvalueindex SCHEME_CURRENT {c.Target} {c.Key} {p[0]}", log);
                        await Shell.Run("powercfg", $"/setdcvalueindex SCHEME_CURRENT {c.Target} {c.Key} {p[1]}", log);
                        await Shell.Run("powercfg", "/setactive SCHEME_CURRENT", log);
                        break;
                    case "tweak":
                        if (H.Tweaks.Get(c.Target) is Tweak t) H.Tweaks.Undo(t);
                        break;
                }
                H.S.GpuChanges.Remove(c); ok++;
            }
            catch (Exception ex) { fail.Add($"{c.Title}: {(ex is UnauthorizedAccessException ? "관리자 권한 필요" : ex.Message)}"); }
        }
        H.Save();
        Log.Act($"그래픽카드 설정 되돌림 {ok}개");
        return $"{ok}개를 원래대로 돌렸습니다" + (fail.Count > 0 ? $" · ⚠ 못 한 것: {string.Join(" / ", fail)}" : "") + (list.Any(c => c.Key == "HwSchMode") ? " (GPU 예약은 다시 시작 뒤 적용)" : "");
    }
}
