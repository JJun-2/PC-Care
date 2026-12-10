using PcCare.Core;

namespace PcCare.Services;

public sealed class RegVal
{
    public RegistryHive Hive = RegistryHive.CurrentUser;
    public string Key, Name;
    public object Value;
    public RegistryValueKind Kind = RegistryValueKind.DWord;
    public RegVal(string key, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord, RegistryHive hive = RegistryHive.CurrentUser)
    { Key = key; Name = name; Value = value; Kind = kind; Hive = hive; }
}

public sealed class Tweak
{
    public string Id, Category, Title, Desc;
    public RegVal[] Values;
    public bool Admin, Recommended, IsAd, NeedsRestart;
}

public enum TweakState { Applied, NotApplied, Locked }

/// <summary>
/// Windows 설정 점검/정정.
/// - 바꾸기 전 원래 값을 기록해서 언제든 되돌릴 수 있음
/// - "내 설정 유지"로 잠근 항목은 절대 바꾸지 않음
/// - 앱이 바꾼 설정을 사용자가 직접 다시 바꾸면, 그 뒤로는 자동으로 잠금 (광고 항목 제외)
/// </summary>
public sealed class TweakService
{
    readonly AppHost H;
    public List<Tweak> All { get; }
    public TweakService(AppHost h) { H = h; All = Build(); }

    const string CDM = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    const string ADV = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const string MMSP = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";

    static List<Tweak> Build()
    {
        var L = RegistryHive.LocalMachine;
        var S = RegistryValueKind.String;
        return new List<Tweak>
        {
            // ---------- 성능 ----------
            new() { Id = "perf.gamemode", Category = "게임", Title = "Windows 게임 모드 켜기", Recommended = true,
                Desc = "게임 실행 중 백그라운드 작업을 줄여 프레임을 안정시킵니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) } },
            new() { Id = "perf.gamedvr", Category = "게임", Title = "백그라운드 게임 녹화 끄기", Recommended = true,
                Desc = "Xbox Game Bar 가 게임 화면을 계속 녹화하는 기능. 끄면 프레임이 좋아집니다.",
                Values = new[] { new RegVal(@"System\GameConfigStore", "GameDVR_Enabled", 0),
                                 new RegVal(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0) } },
            new() { Id = "perf.gamesched", Category = "게임", Title = "게임 작업 우선순위 높이기", Admin = true,
                Desc = "멀티미디어 스케줄러에서 게임에 CPU·GPU 우선순위를 더 줍니다.",
                Values = new[] { new RegVal(MMSP + @"\Tasks\Games", "GPU Priority", 8, hive: L),
                                 new RegVal(MMSP + @"\Tasks\Games", "Priority", 6, hive: L),
                                 new RegVal(MMSP + @"\Tasks\Games", "Scheduling Category", "High", S, L) } },
            new() { Id = "perf.netthrottle", Category = "게임", Title = "네트워크 제한 해제", Admin = true,
                Desc = "멀티미디어 재생 시 걸리는 네트워크 속도 제한을 풉니다. 온라인 게임 지연에 도움.",
                Values = new[] { new RegVal(MMSP, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), hive: L),
                                 new RegVal(MMSP, "SystemResponsiveness", 10, hive: L) } },
            new() { Id = "perf.startupdelay", Category = "성능", Title = "시작 프로그램 지연 없애기", Recommended = true,
                Desc = "로그인 후 시작 프로그램을 일부러 늦게 띄우는 대기 시간을 없앱니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0) } },
            new() { Id = "perf.menudelay", Category = "성능", Title = "메뉴 표시 빠르게",
                Desc = "마우스를 올렸을 때 하위 메뉴가 뜨는 시간을 400ms → 100ms 로 줄입니다.",
                Values = new[] { new RegVal(@"Control Panel\Desktop", "MenuShowDelay", "100", S) } },
            new() { Id = "perf.transparency", Category = "성능", Title = "투명 효과 끄기",
                Desc = "작업 표시줄·시작 메뉴의 반투명 효과를 꺼서 저사양 PC를 가볍게 합니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0) } },
            new() { Id = "perf.bgapps", Category = "성능", Title = "앱 백그라운드 실행 끄기",
                Desc = "스토어 앱들이 뒤에서 몰래 실행되는 것을 막습니다. (알림이 늦게 올 수 있음)",
                Values = new[] { new RegVal(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1) } },
            new() { Id = "perf.storagesense", Category = "용량", Title = "저장소 센스 켜기", Recommended = true,
                Desc = "Windows 가 임시 파일을 알아서 정리하도록 합니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 1) } },

            // ---------- 광고 ----------
            new() { Id = "ad.start", Category = "광고", Title = "시작 메뉴 추천 앱 광고 끄기", IsAd = true, Recommended = true,
                Desc = "시작 메뉴에 뜨는 추천 앱(광고)을 숨깁니다.",
                Values = new[] { new RegVal(CDM, "SystemPaneSuggestionsEnabled", 0), new RegVal(CDM, "SubscribedContent-338388Enabled", 0),
                                 new RegVal(ADV, "Start_IrisRecommendations", 0) } },
            new() { Id = "ad.tips", Category = "광고", Title = "팁·제안 알림 끄기", IsAd = true, Recommended = true,
                Desc = "\"Windows 사용 팁\" 같은 알림과 제안을 끕니다.",
                Values = new[] { new RegVal(CDM, "SoftLandingEnabled", 0), new RegVal(CDM, "SubscribedContent-338389Enabled", 0),
                                 new RegVal(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Windows.SystemToast.Suggested", "Enabled", 0) } },
            new() { Id = "ad.lock", Category = "광고", Title = "잠금 화면 광고·재미있는 정보 끄기", IsAd = true, Recommended = true,
                Desc = "잠금 화면에 뜨는 광고성 문구를 끕니다.",
                Values = new[] { new RegVal(CDM, "RotatingLockScreenOverlayEnabled", 0), new RegVal(CDM, "SubscribedContent-338387Enabled", 0) } },
            new() { Id = "ad.silent", Category = "광고", Title = "추천 앱 몰래 설치 막기", IsAd = true, Recommended = true,
                Desc = "Windows 가 광고용 앱을 자동으로 설치하는 것을 막습니다.",
                Values = new[] { new RegVal(CDM, "SilentInstalledAppsEnabled", 0), new RegVal(CDM, "PreInstalledAppsEnabled", 0),
                                 new RegVal(CDM, "OemPreInstalledAppsEnabled", 0) } },
            new() { Id = "ad.settings", Category = "광고", Title = "설정 앱 추천 콘텐츠 끄기", IsAd = true, Recommended = true,
                Desc = "설정 앱 안의 추천/광고 콘텐츠를 숨깁니다.",
                Values = new[] { new RegVal(CDM, "SubscribedContent-338393Enabled", 0), new RegVal(CDM, "SubscribedContent-353694Enabled", 0),
                                 new RegVal(CDM, "SubscribedContent-353696Enabled", 0) } },
            new() { Id = "ad.welcome", Category = "광고", Title = "업데이트 후 '설정 마무리' 화면 끄기", IsAd = true, Recommended = true,
                Desc = "업데이트 후 Microsoft 서비스 가입을 권하는 전체 화면을 끕니다.",
                Values = new[] { new RegVal(CDM, "SubscribedContent-310093Enabled", 0),
                                 new RegVal(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0) } },
            new() { Id = "ad.explorer", Category = "광고", Title = "파일 탐색기 광고 끄기", IsAd = true, Recommended = true,
                Desc = "탐색기 위쪽에 뜨는 OneDrive/Office 홍보 알림을 끕니다.",
                Values = new[] { new RegVal(ADV, "ShowSyncProviderNotifications", 0) } },
            new() { Id = "ad.id", Category = "광고", Title = "광고 ID 끄기", IsAd = true, Recommended = true,
                Desc = "앱들이 맞춤 광고에 쓰는 광고 ID를 끕니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
                                 new RegVal(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0) } },
            new() { Id = "ad.search", Category = "광고", Title = "검색 하이라이트 끄기", IsAd = true, Recommended = true,
                Desc = "검색창에 뜨는 오늘의 이슈·광고성 그림을 끕니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0) } },

            // ---------- 개인정보 ----------
            new() { Id = "priv.feedback", Category = "개인정보", Title = "Windows 피드백 요청 끄기",
                Desc = "'Windows 를 추천하시겠어요?' 같은 피드백 요청 창을 띄우지 않습니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0) } },
            new() { Id = "priv.lang", Category = "개인정보", Title = "웹사이트에 언어 목록 알려 주지 않기",
                Desc = "웹사이트가 내 PC 의 언어 목록으로 맞춤 내용을 보여 주지 못하게 합니다.",
                Values = new[] { new RegVal(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1) } },
            new() { Id = "priv.typing", Category = "개인정보", Title = "입력·필기 기록 보내지 않기",
                Desc = "키보드 입력과 펜 필기 패턴을 모아 마이크로소프트에 보내는 '입력 개인 설정'을 끕니다.",
                Values = new[] { new RegVal(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1),
                                 new RegVal(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1),
                                 new RegVal(@"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0) } },
            new() { Id = "priv.trackprogs", Category = "개인정보", Title = "실행한 앱 기록 안 하기",
                Desc = "시작 메뉴·검색이 내가 실행한 앱을 기록하지 않습니다. (시작 메뉴 '자주 쓰는 앱' 목록이 비게 됩니다)",
                Values = new[] { new RegVal(ADV, "Start_TrackProgs", 0) } },
            new() { Id = "priv.websearch", Category = "개인정보", Title = "시작 메뉴 검색에 웹(Bing) 결과 끄기", NeedsRestart = true,
                Desc = "시작 메뉴에서 검색할 때 내가 친 글자를 인터넷(Bing)으로 보내지 않고 PC 안에서만 찾습니다. 다시 로그인하면 적용됩니다.",
                Values = new[] { new RegVal(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1) } },
            new() { Id = "priv.activity", Category = "개인정보", Title = "활동 기록 보내지 않기", Admin = true,
                Desc = "열어 본 파일·웹사이트·앱 기록(활동 기록)을 저장하거나 마이크로소프트로 올리지 않습니다.",
                Values = new[] { new RegVal(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, hive: L),
                                 new RegVal(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, hive: L) } },
            new() { Id = "priv.telemetry", Category = "개인정보", Title = "진단 데이터 최소로 (필수만)", Admin = true,
                Desc = "마이크로소프트로 보내는 진단 데이터를 꼭 필요한 것만 보내도록 줄입니다. (Windows Update 는 그대로 됩니다)",
                Values = new[] { new RegVal(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1, hive: L) } },
        };
    }

    public Tweak Get(string id) => All.FirstOrDefault(t => t.Id == id);
    public IEnumerable<Tweak> Ads => All.Where(t => t.IsAd);

    static RegistryKey Base(RegistryHive hive) => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

    static object Read(RegVal v)
    {
        try
        {
            using var k = Base(v.Hive).OpenSubKey(v.Key);
            return k?.GetValue(v.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch { return null; }
    }

    static bool Same(object current, RegVal v)
    {
        if (current == null) return false;
        try
        {
            if (v.Kind == RegistryValueKind.DWord)
                return unchecked((uint)Convert.ToInt64(current)) == unchecked((uint)Convert.ToInt64(v.Value));
            return string.Equals(current.ToString(), v.Value.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public bool IsApplied(Tweak t) => t.Values.All(v => Same(Read(v), v));
    public bool IsLocked(Tweak t) => H.S.ProtectedTweaks.Contains(t.Id);

    public TweakState State(Tweak t) => IsLocked(t) ? TweakState.Locked : IsApplied(t) ? TweakState.Applied : TweakState.NotApplied;

    public bool CanApply(Tweak t) => !t.Admin || SysInfo.IsAdmin;

    /// <summary>설정 적용. 잠긴 항목은 force 가 아니면 건너뜀</summary>
    public bool Apply(Tweak t, bool force = false)
    {
        if (IsLocked(t) && !force) return false;
        if (!CanApply(t)) return false;
        try
        {
            if (!H.S.TweakRecords.TryGetValue(t.Id, out var rec) || !rec.Applied)
            {
                rec = new TweakRecord();
                foreach (var v in t.Values)
                {
                    var cur = Read(v);
                    var kind = v.Kind;
                    try { using var rk = Base(v.Hive).OpenSubKey(v.Key); if (cur != null && rk != null) kind = rk.GetValueKind(v.Name); } catch { }
                    if (kind != RegistryValueKind.DWord && kind != RegistryValueKind.String && kind != RegistryValueKind.ExpandString && kind != RegistryValueKind.QWord) kind = v.Kind;
                    rec.Originals.Add(new OrigValue
                    {
                        Hive = v.Hive.ToString(), Key = v.Key, Name = v.Name, Existed = cur != null,
                        Kind = kind.ToString(), Data = cur?.ToString()
                    });
                }
            }
            foreach (var v in t.Values)
            {
                using var k = Base(v.Hive).CreateSubKey(v.Key, true);
                k.SetValue(v.Name, v.Value, v.Kind);
            }
            rec.Applied = true; rec.AppliedAt = DateTime.Now;
            H.S.TweakRecords[t.Id] = rec;
            if (force) H.S.ProtectedTweaks.Remove(t.Id);
            Log.Info("설정 적용: " + t.Title);
            return true;
        }
        catch (Exception ex) { Log.Error("설정 적용 " + t.Id, ex); return false; }
    }

    /// <summary>앱이 바꾸기 전 원래 값으로 되돌림</summary>
    public bool Undo(Tweak t)
    {
        if (!H.S.TweakRecords.TryGetValue(t.Id, out var rec)) return false;
        try
        {
            foreach (var o in rec.Originals)
            {
                var hive = Enum.Parse<RegistryHive>(o.Hive);
                using var k = Base(hive).CreateSubKey(o.Key, true);
                if (!o.Existed) { k.DeleteValue(o.Name, false); continue; }
                var kind = Enum.Parse<RegistryValueKind>(o.Kind);
                object val = kind == RegistryValueKind.DWord ? unchecked((int)long.Parse(o.Data)) : kind == RegistryValueKind.QWord ? long.Parse(o.Data) : o.Data;
                k.SetValue(o.Name, val, kind);
            }
            H.S.TweakRecords.Remove(t.Id);
            Log.Act("원래대로 되돌림: " + t.Title);
            return true;
        }
        catch (Exception ex) { Log.Error("되돌리기 " + t.Id, ex); return false; }
    }

    public void Lock(Tweak t, bool locked)
    {
        if (locked) { if (!H.S.ProtectedTweaks.Contains(t.Id)) H.S.ProtectedTweaks.Add(t.Id); }
        else H.S.ProtectedTweaks.Remove(t.Id);
        H.Save();
    }

    /// <summary>여러 항목 적용 후 적용한 개수</summary>
    public int ApplyMany(IEnumerable<Tweak> list)
    {
        int n = 0;
        foreach (var t in list) if (!IsApplied(t) && Apply(t)) n++;
        H.Save();
        return n;
    }

    public int ApplyRecommended() => ApplyMany(All.Where(t => t.Recommended && !t.IsAd && CanApply(t)));

    public int ApplyAds() => ApplyMany(Ads.Where(CanApply));

    public int UndoAll()
    {
        int n = 0;
        foreach (var t in All) if (H.S.TweakRecords.ContainsKey(t.Id) && Undo(t)) n++;
        H.Save();
        return n;
    }

    /// <summary>
    /// 앱이 바꿨던 설정이 다른 값이 되어 있으면:
    /// 광고 항목(사용자가 계속 차단 선택) = Windows 가 되돌린 것 → 다시 차단
    /// 그 외 항목 = 사용자가 직접 바꾼 것 → 앞으로 건드리지 않도록 잠금
    /// </summary>
    public List<string> CheckUserChanges()
    {
        var changed = new List<string>();
        foreach (var t in All)
        {
            if (!H.S.TweakRecords.TryGetValue(t.Id, out var rec) || !rec.Applied || IsLocked(t)) continue;
            if (IsApplied(t)) continue;
            if (t.IsAd && H.S.AdChoice == "block") { Apply(t); continue; }
            rec.Applied = false;
            H.S.TweakRecords.Remove(t.Id);
            Lock(t, true);
            changed.Add(t.Title);
            Log.Act($"직접 바꾼 설정 감지 → 앞으로 건드리지 않음: {t.Title}");
        }
        if (changed.Count > 0) H.Save();
        return changed;
    }
}

/// <summary>전원 관리 옵션 (powercfg)</summary>
public static class PowerPlan
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerf = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid PowerSaver = new("a1841308-3465-2e99-c8e1-9b7d2a0e3a9e");

    static readonly System.Text.RegularExpressions.Regex GuidRx =
        new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

    public static async Task<Guid?> ActiveAsync()
    {
        var o = await Shell.Capture("powercfg.exe", "/getactivescheme", 8000);
        var m = GuidRx.Match(o);
        return m.Success ? Guid.Parse(m.Value) : null;
    }

    /// <summary>설치된 전원 구성표 목록 (GUID, 이름)</summary>
    public static async Task<List<(Guid id, string name)>> ListAsync()
    {
        var o = await Shell.Capture("powercfg.exe", "/list", 8000);
        var list = new List<(Guid, string)>();
        foreach (var line in o.Split('\n'))
        {
            var m = GuidRx.Match(line);
            if (!m.Success) continue;
            var name = line[(m.Index + m.Length)..].Trim().Trim('*').Trim().Trim('(', ')');
            list.Add((Guid.Parse(m.Value), name));
        }
        return list;
    }

    public static async Task<bool> SetAsync(Guid id) =>
        await Shell.Run("powercfg.exe", "/setactive " + id) == 0;

    /// <summary>고성능 구성표가 없으면 만들고 GUID 반환</summary>
    public static async Task<Guid?> EnsureHighPerfAsync()
    {
        var list = await ListAsync();
        var hp = list.FirstOrDefault(x => x.id == HighPerf || x.name.Contains("고성능") || x.name.Contains("High performance") || x.name.Contains("Ultimate") || x.name.Contains("최고의 성능"));
        if (hp.id != Guid.Empty) return hp.id;
        var o = await Shell.Capture("powercfg.exe", "-duplicatescheme " + HighPerf, 8000);
        var m = GuidRx.Match(o);
        return m.Success ? Guid.Parse(m.Value) : null;
    }

    public static async Task<bool> IsPowerSaverAsync()
    {
        var active = await ActiveAsync();
        if (active == null) return false;
        if (active == PowerSaver) return true;
        var list = await ListAsync();
        var name = list.FirstOrDefault(x => x.id == active).name ?? "";
        return name.Contains("절전") || name.Contains("Power saver");
    }
}
