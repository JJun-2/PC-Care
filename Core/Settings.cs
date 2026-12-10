using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcCare.Core;

public sealed class LaunchItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    /// <summary>app | game | folder | web</summary>
    public string Kind { get; set; } = "app";
    public string Target { get; set; } = "";
    public string Args { get; set; } = "";
    public string IconPath { get; set; } = "";
    /// <summary>게임 감지용 설치 폴더 (Steam/Epic 게임)</summary>
    public string GameDir { get; set; } = "";
    public bool OnWidget { get; set; } = true;
}

public sealed class AdRule
{
    public string Process { get; set; } = "";
    public string WindowClass { get; set; } = "";
    public string TitleContains { get; set; } = "";
    /// <summary>block = 계속 숨김, allow = 광고 아님</summary>
    public string Action { get; set; } = "block";
    /// <summary>프로그램 안의 광고 칸(창 안의 작은 창): 맨 위 창부터 그 칸까지 창 종류 경로, 크기 (Action = "hidechild")</summary>
    public string Path { get; set; } = "";
    public int W { get; set; }
    public int H { get; set; }
    public int HitCount { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;
}

public sealed class OrigValue
{
    public string Hive { get; set; }
    public string Key { get; set; }
    public string Name { get; set; }
    public bool Existed { get; set; }
    public string Kind { get; set; }
    public string Data { get; set; }
}

public sealed class TweakRecord
{
    public bool Applied { get; set; }
    public DateTime AppliedAt { get; set; }
    public List<OrigValue> Originals { get; set; } = new();
}

public sealed class BackupSettings
{
    public List<string> Sources { get; set; } = new();
    public string Target { get; set; } = "";
    public bool Scheduled { get; set; } = false;
    public int IntervalHours { get; set; } = 24;
    public int KeepCount { get; set; } = 5;
    public bool IncludeAppSettings { get; set; } = true;
    public DateTime LastBackup { get; set; }
    public string LastResult { get; set; } = "";
    public List<string> ExcludeExtensions { get; set; } = new() { ".tmp", ".temp", ".lock", ".crdownload", ".partial" };
}

public sealed class GameSettings
{
    public bool AutoDetect { get; set; } = true;
    public bool SwitchPowerPlan { get; set; } = true;
    public bool CleanMemory { get; set; } = true;
    public bool RaisePriority { get; set; } = true;
    public bool PauseAutoCare { get; set; } = true;
    public bool CloseListedApps { get; set; } = true;
    /// <summary>게임할 때 닫을 프로그램 (사용자가 직접 지정한 것만 닫음)</summary>
    public List<string> CloseApps { get; set; } = new();
    /// <summary>게임으로 인식할 추가 exe 이름</summary>
    public List<string> GameExes { get; set; } = new();
    /// <summary>사용자가 게임 목록에서 지운 것 (자동 학습이 다시 넣지 않음)</summary>
    public List<string> RemovedGameExes { get; set; } = new();

    // 방해 금지 (게임 중 자동 조정, 끝나면 원래대로)
    public bool DetectFullscreen { get; set; } = true;
    public bool QuietNotifications { get; set; } = true;
    public bool LowerBackground { get; set; } = true;
    public bool HideWidgetInGame { get; set; } = true;
    public bool PauseAdPrompts { get; set; } = true;
    /// <summary>게임 중에도 온도 읽기 (그래픽카드 도구가 잠깐 끊김을 만들 수 있어 기본은 끔)</summary>
    public bool TempInGame { get; set; } = false;
    /// <summary>게임 중 위젯·바탕화면 달력·PC Care 창: auto = 게임이 없는 다른 모니터에 있으면 계속 움직임, always = 항상, never = 모두 멈춤</summary>
    public string LiveOtherScreens { get; set; } = "auto";
    /// <summary>게임 중 다른 프로그램이 CPU·디스크를 얼마나 쓰는지 살펴보고 끝나면 알려 줌</summary>
    public bool WatchOthers { get; set; } = true;
    /// <summary>게임 시작 때 메모리 정리: 메모리가 70% 넘을 때만, 쉬고 있는 큰 프로그램만 (캐시는 그대로)</summary>
    public bool LightClean { get; set; } = true;
    /// <summary>게임 중 우선순위를 낮출 백그라운드 프로그램 (게임 끝나면 원래대로)</summary>
    public List<string> BackgroundApps { get; set; } = new()
    {
        "OneDrive", "GoogleDriveFS", "Dropbox", "MicrosoftEdgeUpdate", "GoogleUpdate", "AdobeARM", "AdobeCollabSync",
        "SearchIndexer", "SearchProtocolHost", "CompatTelRunner", "MoUsoCoreWorker", "TiWorker", "WmiPrvSE", "Creative Cloud",
        "jusched", "iCloudDrive", "NaverCloud", "MySingleSignOn"
    };
    /// <summary>전체 화면이어도 게임으로 보지 않을 프로그램 (브라우저·동영상 등)</summary>
    public List<string> FullscreenExclude { get; set; } = new()
    {
        "chrome", "msedge", "firefox", "whale", "opera", "brave", "vlc", "PotPlayerMini64", "PotPlayerMini", "mpc-hc64",
        "Netflix", "POWERPNT", "Teams", "ms-teams", "Zoom", "obs64", "explorer", "ApplicationFrameHost", "mstsc", "KakaoTalk", "Code", "devenv"
    };
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public bool FirstRunDone { get; set; }
    public string LastVersion { get; set; } = "";

    // 시작 / 화면
    public bool AutoStart { get; set; } = true;
    public bool AutoStartElevated { get; set; } = true;
    public bool StartHidden { get; set; } = true;
    public bool ShowWidget { get; set; } = true;
    /// <summary>desktop = 바탕화면 배경처럼, topmost = 항상 위, normal = 일반 창</summary>
    public string WidgetMode { get; set; } = "desktop";
    public int WidgetX { get; set; } = -1;
    public int WidgetY { get; set; } = -1;
    public int WidgetOpacity { get; set; } = 94;
    public bool CloseToTray { get; set; } = true;
    /// <summary>위젯을 띄울 모니터 (DeviceName, 빈 값 = 주 모니터)</summary>
    public string WidgetMonitor { get; set; } = "";
    /// <summary>위젯 위치: 모니터 안 모서리 (top-right, top-left, bottom-right, bottom-left, custom)</summary>
    public string WidgetCorner { get; set; } = "top-right";
    /// <summary>메인 창을 띄울 모니터 (빈 값 = 주 모니터)</summary>
    public string MainMonitor { get; set; } = "";

    // 화면 꾸미기 (프로그램)
    /// <summary>dark | light | system</summary>
    public string ThemeMode { get; set; } = "dark";
    public string AccentColor { get; set; } = "blue";
    /// <summary>small | normal | large | xlarge</summary>
    public string FontSize { get; set; } = "normal";
    public bool CompactMenu { get; set; } = false;
    public bool ShowStatusBar { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public bool Clock24h { get; set; } = true;
    public bool ClockSeconds { get; set; } = true;
    /// <summary>시계 글자 크기 (pt). 메인 창 제목줄 / 위젯</summary>
    public int MainClockSize { get; set; } = 17;
    public int MainDateSize { get; set; } = 10;
    public int WidgetClockSize { get; set; } = 32;
    public int WidgetDateSize { get; set; } = 12;

    // 날씨 (네이버 날씨)
    public bool WeatherEnabled { get; set; } = false;
    /// <summary>gps (내 위치) | manual (지정한 지역)</summary>
    public string WeatherMode { get; set; } = "";
    public string WeatherRegionCode { get; set; } = "";
    public string WeatherRegionName { get; set; } = "";
    public double WeatherLat { get; set; }
    public double WeatherLon { get; set; }
    public bool WeatherOnMain { get; set; } = true;
    public int WeatherIntervalMin { get; set; } = 30;

    // 와이파이 최적화: 바꾼 설정(되돌리기용)과 속도 측정 기록
    public List<PcCare.Services.WifiChange> WifiChanges { get; set; } = new();
    /// <summary>그래픽카드 최적화로 바꾼 것 (되돌리기용)</summary>
    public List<PcCare.Services.GpuChange> GpuChanges { get; set; } = new();
    /// <summary>게임이 감지되면 그 게임을 '고성능 그래픽카드'로 자동 지정 (다음 실행부터)</summary>
    public bool GpuAutoPrefGames { get; set; } = true;
    public List<PcCare.Services.SpeedRecord> WifiSpeedLog { get; set; } = new();

    // 일정·메모 (일정 자체는 planner.json)
    public bool ShowCalendarWidget { get; set; } = false;
    public int CalendarX { get; set; } = -1;
    public int CalendarY { get; set; } = -1;
    public int CalendarW { get; set; } = 1000;
    public int CalendarH { get; set; } = 640;
    public bool AlarmSound { get; set; } = true;
    /// <summary>알람 때 화면 오른쪽 아래 팝업 창 (끄면 트레이 알림만)</summary>
    public bool AlarmPopup { get; set; } = true;
    /// <summary>알람 소리 파일 (.wav, 비어 있으면 기본 알림음), 크기 0~100, 창을 닫을 때까지 반복, 알람 창 자동 닫힘(분, 0=안 닫음)</summary>
    public string AlarmSoundFile { get; set; } = "";
    public int AlarmVolume { get; set; } = 90;
    public bool AlarmLoop { get; set; } = true;
    public int AlarmAutoCloseMin { get; set; } = 10;
    // 메일 알림 (사용자 메일 계정으로 사용자에게)
    public string MailTo { get; set; } = "";
    /// <summary>smtp (내 메일 계정) | outlook (PC 에 설치된 아웃룩으로)</summary>
    public string MailMethod { get; set; } = "smtp";
    public string MailPreset { get; set; } = "";
    public string MailHost { get; set; } = "";
    public int MailPort { get; set; } = 587;
    public string MailUser { get; set; } = "";
    public string MailPassProtected { get; set; } = "";
    /// <summary>새 일정에 '메일로도 알림'을 기본으로 켬</summary>
    public bool MailDefault { get; set; } = false;
    public bool MailDaily { get; set; } = false;
    /// <summary>그날 달력에 일정이 하나도 없으면 아침 요약 메일을 보내지 않음</summary>
    public bool MailDailySkipEmpty { get; set; } = true;
    /// <summary>일요일 저녁 주간 돌아보기 메일</summary>
    public bool MailWeekly { get; set; } = false;
    public string MailWeeklyTime { get; set; } = "20:00";
    public DateTime MailWeeklyLast { get; set; }
    /// <summary>한 줄 입력 ("내일 3시 치과 30분전 알람")을 날짜·시간·알람으로 읽기</summary>
    public bool PlanQuickParse { get; set; } = true;
    /// <summary>대시보드 '다음' 줄에 고정해 둔 일정 (빈칸 = 가장 가까운 시간 있는 일정)</summary>
    public string PlanNextPin { get; set; } = "";
    public bool PlanNextShow { get; set; } = true;
    public bool PlanLostChecked { get; set; }
    /// <summary>일정 메일을 보고서 형식(표·막대그래프)으로</summary>
    public bool MailHtml { get; set; } = true;
    /// <summary>정해진 메일을 보낼 PC: auto = 달력을 맞추는 PC 중 켜져 있는 한 대 · this = 이 PC 가 늘 보냄 · never = 이 PC 는 안 보냄</summary>
    public string MailSender { get; set; } = "auto";
    public string MailClaimNote { get; set; } = "";
    /// <summary>오른쪽 아래 알림 모두 끄기 (기록은 남음)</summary>
    public bool NotifyAllOff { get; set; }
    /// <summary>Ctrl+오른쪽 클릭으로 광고 칸 고르기</summary>
    public bool AdPickOn { get; set; } = true;
    /// <summary>Ctrl+오른쪽 클릭을 늘 받기 (PC 의 모든 마우스 움직임을 PC Care 가 거쳐 봄 → 게임에 좋지 않아 기본 꺼짐)</summary>
    public bool AdPickAlways { get; set; }
    /// <summary>멈춤 대책을 되돌릴 값 (powercfg 인자 또는 reg:이름:값)</summary>
    public List<string> FreezeUndo { get; set; } = new();
    /// <summary>켤 때 늘 관리자 권한으로 (켜질 때 한 번 허용 창. 자동 실행은 허용 창 없이 관리자로)</summary>
    public bool AlwaysAdmin { get; set; } = true;
    /// <summary>꺼 둔 알림 종류 (NotifyCenter.Kinds 의 id)</summary>
    public List<string> NotifyOff { get; set; } = new();
    /// <summary>목록 칸 너비 (사용자가 끌어서 바꾼 것, 목록 이름 → 칸별 너비, -1 = 자동)</summary>
    public Dictionary<string, int[]> ListWidths { get; set; } = new();
    /// <summary>PC 건강 지킴이: 온도 보기·알림 기준, C 드라이브 가득 참 미리 알림 (며칠 전)</summary>
    public bool WatchTemp { get; set; } = true;
    /// <summary>작업 모드 (무거운 작업 중 PC Care 조용히 + 작업 프로그램 우선)</summary>
    public bool WorkAutoDetect { get; set; } = true;
    public bool WorkBoostForeground { get; set; } = true;
    public bool WorkLowerBackground { get; set; } = true;
    public bool WorkNotify { get; set; } = true;
    /// <summary>작업 모드 동안 전원을 고성능으로 (충전 중일 때만, 끝나면 원래대로)</summary>
    public bool WorkPowerPlan { get; set; } = true;
    public List<string> WorkApps { get; set; } = new(PcCare.Services.WorkModeService.DefaultApps);
    public int WatchGpuHot { get; set; } = 87;
    public int WatchCpuHot { get; set; } = 95;
    public int WatchFullDays { get; set; } = 30;
    /// <summary>내가 만든 체크리스트 템플릿</summary>
    public List<PcCare.Services.PlanTemplate> PlanTemplates { get; set; } = new();
    public string MailDailyTime { get; set; } = "07:30";
    public DateTime MailDailyLast { get; set; }
    // 바탕화면 달력 위쪽 정보줄
    public bool CalTopInfo { get; set; } = true;
    /// <summary>바탕화면 달력 전용: 위치 잠금 · 최대화 · 접기(최소화)</summary>
    public bool CalLocked { get; set; } = false;
    /// <summary>날짜가 지난 일정을 자동으로 완료</summary>
    public bool PlanAutoDone { get; set; } = true;
    /// <summary>일정 메모 칸 높이 (손잡이로 조절), 일정·메모 창 크기 (0 = 내용에 맞춤)</summary>
    public int PlanMemoHeight { get; set; } = 110;
    public int PlanDlgW { get; set; } = 0;
    public int PlanDlgH { get; set; } = 0;
    /// <summary>여러 PC 일정 맞추기: 공유 폴더(OneDrive 등). 비어 있으면 안 맞춤</summary>
    public string PlanSyncFolder { get; set; } = "";
    public DateTime PlanSyncLast { get; set; }
    public string PlanSyncResult { get; set; } = "";
    /// <summary>네이버 캘린더 등 CalDAV 서버로 일정 맞추기</summary>
    public bool DavOn { get; set; }
    /// <summary>이 설정을 만든 PC·사용자 (다른 PC 로 옮겨지면 개인 계정 지움)</summary>
    public string OwnerKey { get; set; } = "";
    public string DavPreset { get; set; } = "네이버 캘린더";
    public string DavServer { get; set; } = "https://caldav.calendar.naver.com";
    public string DavUser { get; set; } = "";
    public string DavPassProtected { get; set; } = "";
    public string DavCalUrl { get; set; } = "";
    public string DavCalName { get; set; } = "";
    public DateTime DavLast { get; set; }
    public string DavResult { get; set; } = "";
    /// <summary>업데이트하면 그림 설명서를 새 버전 화면으로 다시 만들기</summary>
    public bool ManualAutoBuild { get; set; } = true;
    public string ManualBuiltVersion { get; set; } = "";
    /// <summary>달력·대시보드에서 숨긴 분류 (예: 생일·기념일)</summary>
    public List<string> PlanHiddenKinds { get; set; } = new();
    public bool CalMaximized { get; set; } = false;
    public bool CalCollapsed { get; set; } = false;
    public bool CalTopWeather { get; set; } = true;
    public bool CalTopSystem { get; set; } = false;
    public bool CalTopDDay { get; set; } = true;

    // 업데이트 후 바뀐 내용 알려주기
    public bool ShowWhatsNew { get; set; } = true;
    /// <summary>업데이트 직후 아직 보여주지 않은 '이전 버전' (보여주면 비움)</summary>
    public string PendingWhatsNew { get; set; } = "";
    /// <summary>마지막 업데이트 전 버전 ('바뀐 내용 보기'에 씀)</summary>
    public string LastUpdatedFrom { get; set; } = "";
    /// <summary>home | last (마지막에 보던 화면)</summary>
    public string StartPage { get; set; } = "home";
    public string LastPage { get; set; } = "home";
    public List<string> HiddenPages { get; set; } = new();
    /// <summary>왼쪽 메뉴 순서 (위쪽 메뉴 id). 비어 있으면 기본 순서. 묶음 안쪽 메뉴는 부모를 따라감</summary>
    public List<string> MenuOrder { get; set; } = new();
    /// <summary>위젯에서 숨긴 게이지: cpu, mem, disk</summary>
    public List<string> WidgetHiddenMeters { get; set; } = new();
    /// <summary>새 성능 항목(온도 등)을 처음엔 숨겨 둠 (한 번만)</summary>
    public bool WidgetMetersV2 { get; set; }
    public int MainWidth { get; set; } = 0;
    public int MainHeight { get; set; } = 0;

    // 화면 꾸미기 (위젯)
    public int WidgetWidth { get; set; } = 300;
    /// <summary>위젯 높이 (0 = 내용에 맞춰 자동)</summary>
    public int WidgetHeight { get; set; } = 0;
    public int WidgetButtonCols { get; set; } = 2;
    public int WidgetIconSize { get; set; } = 40;
    /// <summary>위젯 구역 순서: clock, weather, meters, status, actions, launchers</summary>
    public List<string> WidgetSections { get; set; } = new() { "clock", "weather", "meters", "status", "actions", "launchers" };
    public List<string> WidgetHiddenSections { get; set; } = new();
    public bool WidgetLocked { get; set; } = false;

    // 사양
    public string SpecTier { get; set; } = "";
    public DateTime LastSpecScan { get; set; }
    public string SpecSummary { get; set; } = "";
    /// <summary>'사양에 맞게 설정'에서 사용자가 체크를 뺀 항목 이름 (다시 검사해도 그대로 유지, 부품 정보는 아님)</summary>
    public List<string> SpecSkipped { get; set; } = new();
    /// <summary>"사양을 다시 검사해 보세요" 안내를 마지막으로 보낸 날 (한 달에 한 번만)</summary>
    public DateTime LastSpecNudge { get; set; }
    public List<string> WidgetActions { get; set; } = new() { "opt.oneclick", "mem.clean", "game.toggle", "disk.quick", "backup.now", "sys.explorer" };

    // 자동 관리
    public bool AutoCleanEnabled { get; set; } = true;
    public int AutoCleanIntervalMin { get; set; } = 60;
    public int RamThresholdPercent { get; set; } = 85;
    public bool AutoJunkWeekly { get; set; } = true;
    public DateTime LastJunkClean { get; set; }
    public bool NotifyOnly { get; set; } = false;
    public bool PeriodicCheck { get; set; } = true;
    public bool LowDiskAlert { get; set; } = true;
    public int LowDiskPercent { get; set; } = 10;

    // 보호 (내 설정 유지)
    public List<string> ProtectedProcesses { get; set; } = new();
    public List<string> ProtectedTweaks { get; set; } = new();
    public Dictionary<string, TweakRecord> TweakRecords { get; set; } = new();
    public List<string> IgnoredIssues { get; set; } = new();

    // 광고
    /// <summary>ask = 아직 안 물어봄/다음에 다시, block = 계속 차단, allow = 표시 허용</summary>
    public string AdChoice { get; set; } = "ask";
    public bool AdPopupGuard { get; set; } = true;
    public List<AdRule> AdRules { get; set; } = new();
    public DateTime LastAdReapply { get; set; }

    public List<LaunchItem> Launchers { get; set; } = new();
    public BackupSettings Backup { get; set; } = new();
    public GameSettings Game { get; set; } = new();
    public List<string> DisabledPlugins { get; set; } = new();
    /// <summary>다른 드라이브로 옮긴 폴더 기록 (되돌리기용)</summary>
    public List<PcCare.Services.MovedFolder> MovedFolders { get; set; } = new();
    /// <summary>C 드라이브 옮기기: 옮길 곳 폴더</summary>
    public string MoveDestFolder { get; set; } = "";
    /// <summary>업데이트 후 예전 버전 파일(zip·압축 푼 폴더·.bak)을 휴지통으로</summary>
    public bool CleanOldVersions { get; set; } = true;
    /// <summary>마지막으로 '파일로 업데이트'에 쓴 파일이 있던 폴더</summary>
    public string LastUpdateSourceDir { get; set; } = "";

    // 사용 기록 학습
    public bool SmartLearn { get; set; } = true;
    public bool LearnReorderLaunchers { get; set; } = true;
    public bool LearnPinActions { get; set; } = true;
    public bool LearnPreClean { get; set; } = true;
    public bool LearnGames { get; set; } = true;
    public bool LearnNotify { get; set; } = true;
    /// <summary>학습으로 정한 "미리 정리" 시각 (0~23시)</summary>
    public List<int> PreCleanHours { get; set; } = new();
    /// <summary>사용자가 위젯에서 직접 뺀 버튼 (학습이 다시 넣지 않음)</summary>
    public List<string> UserRemovedActions { get; set; } = new();
    public int PeriodicCheckHours { get; set; } = 6;

    // 업데이트
    public string UpdateUrl { get; set; } = "";
    public bool AutoCheckUpdate { get; set; } = true;
    /// <summary>새 버전이 있으면 묻지 않고 한가할 때 자동 설치</summary>
    public bool AutoInstallUpdate { get; set; } = true;
    public int UpdateCheckHours { get; set; } = 1; // update.json 은 아주 작아서 1시간마다 봐도 부담 없음 (배포 후 1시간 안에 업데이트)
    public bool UpdateHourlyV2 { get; set; }
    /// <summary>새 버전 확인: interval = 켤 때 + 정한 주기마다 · start = 켤 때만 · manual = '새 버전 확인'을 누를 때만</summary>
    public string UpdateCheckMode { get; set; } = "interval";
    /// <summary>새 버전 확인 주기 (분). 화면에서는 분·시간 단위로 고름</summary>
    public int UpdateCheckMinutes { get; set; } = 0;
    public string UpdateCheckUnit { get; set; } = "시간";
    public bool InstallAsked { get; set; }
    /// <summary>만든 사람의 확인용 열쇠 (이 열쇠로 서명된 업데이트만 설치)</summary>
    public string UpdatePublicKey { get; set; } = "";
    public string Publisher { get; set; } = "";

    // 배포 (만든 사람용)
    public bool PublisherMode { get; set; }
    /// <summary>열쇠가 없는 새 PC 에서 만든 사람이 Ctrl+Shift+F12 로 배포 메뉴를 연 경우</summary>
    public bool PublisherUnlocked { get; set; }
    public string PubDriveFolder { get; set; } = "";
    public string PubFeedLink { get; set; } = "";
    public string PubExeLink { get; set; } = "";
    public string PubInstallerLink { get; set; } = "";
    /// <summary>설치 파일을 같이 넣을 네이버 MYBOX 동기화 폴더 (선택)</summary>
    public string PubMyboxFolder { get; set; } = "";
    // GitHub 배포 (배포 전용 공개 저장소의 Releases)
    public string GhOwner { get; set; } = "";
    public string GhRepo { get; set; } = "PcCare-release";
    /// <summary>GitHub 토큰 (DPAPI 로 암호화, 이 PC 의 이 사용자만 풀 수 있음)</summary>
    public string GhTokenProtected { get; set; } = "";

    /// <summary>만든 사람 PC 가 새 버전으로 켜지면 자동으로 배포</summary>
    public bool AutoPublish { get; set; } = true;
    /// <summary>새 버전이 되면 최신 exe 를 복사해 둘 사본 폴더 (예: D:\PcCare_v1.4.1_전체)</summary>
    public string PubMirrorFolder { get; set; } = "";
    public string PubLastVersion { get; set; } = "";
    /// <summary>
    /// 올려 두면 자동 배포: 만든 사람 PC 의 PC Care 가 ① GitHub '올리기'(upload) 초안 ② 배포할 파일 폴더 ③ 다운로드 폴더(묻고)를 보고
    /// 새 버전 zip·exe 가 있으면 서명해서 배포 → 설치된 PC 들(이 PC 포함)이 지금 버전에서 바로 자동 업데이트
    /// </summary>
    public bool PubWatch { get; set; } = true;
    public bool PubWatchDownloads { get; set; } = true;
    /// <summary>GitHub·폴더 확인 주기 (예전 값, 분 단위로 옮김)</summary>
    public int PubWatchHours { get; set; } = 6;
    /// <summary>확인하는 때: interval = 켤 때 + 정한 주기마다 · start = 켤 때만 · manual = 직접 '지금 확인'을 누를 때만</summary>
    public string PubWatchMode { get; set; } = "";
    /// <summary>주기 (분). 화면에서는 분·시간 단위로 고름</summary>
    public int PubWatchMinutes { get; set; } = 360;
    public string PubWatchUnit { get; set; } = "시간";
    /// <summary>이미 보고 넘어간 파일 (경로|바뀐 시각) — 다시 묻지 않게</summary>
    public List<string> PubSeen { get; set; } = new();
    public DateTime LastUpdateCheck { get; set; }
    public string SkipVersion { get; set; } = "";
}

/// <summary>설정 파일 읽기/저장. 깨진 파일은 자동으로 백업하고 기본값으로 시작</summary>
public sealed class SettingsStore
{
    static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string FilePath => Path.Combine(AppInfo.DataDir, "settings.json");
    public AppSettings Data { get; private set; }
    readonly object _gate = new();

    public SettingsStore() => Load();

    public static string BackupDir
    {
        get { var d = Path.Combine(AppInfo.DataDir, "settings-backup"); Directory.CreateDirectory(d); return d; }
    }

    /// <summary>JSON 파일 하나 읽기 (실패하면 null)</summary>
    static AppSettings TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(text)) return null;
            return JsonSerializer.Deserialize<AppSettings>(text, Opt);
        }
        catch (Exception ex) { Log.Warn($"설정 읽기 실패 {Path.GetFileName(path)}: {ex.Message}"); return null; }
    }

    /// <summary>
    /// 설정 읽기. 파일이 깨졌거나 없어졌으면 기본값으로 시작하지 않고
    /// ① settings.json.bak → ② 자동 백업(settings-backup) 중 가장 최근 것 순서로 되살림
    /// </summary>
    public void Load()
    {
        bool existed = File.Exists(FilePath);
        // 사용자가 직접 '설정 초기화'를 했으면 백업에서 되살리지 않음
        var resetFlag = Path.Combine(AppInfo.DataDir, "reset.flag");
        bool userReset = File.Exists(resetFlag);
        if (userReset) { try { File.Delete(resetFlag); } catch { } }
        Data = TryRead(FilePath);
        if (Data == null && existed)
            try { File.Copy(FilePath, FilePath + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { }
        if (Data == null && !userReset)
        {
            var candidates = new List<string> { FilePath + ".bak" };
            try { candidates.AddRange(new DirectoryInfo(BackupDir).GetFiles("settings_*.json").OrderByDescending(f => f.LastWriteTime).Select(f => f.FullName)); } catch { }
            foreach (var c in candidates)
            {
                Data = TryRead(c);
                if (Data != null) { Restored = Path.GetFileName(c); Log.Act("설정을 백업에서 되살렸습니다: " + Restored); break; }
            }
        }
        Data ??= Defaults();
        Normalize(Data);
    }

    /// <summary>백업에서 되살렸으면 그 파일 이름 (알림용)</summary>
    public string Restored { get; private set; }

    /// <summary>지금 설정을 settings-backup 폴더에 보관 (최근 20개만)</summary>
    public string Snapshot(string reason)
    {
        try
        {
            if (!File.Exists(FilePath)) Save();
            var name = $"settings_{DateTime.Now:yyyyMMdd_HHmmss}_{reason}.json";
            var dest = Path.Combine(BackupDir, name);
            File.Copy(FilePath, dest, true);
            foreach (var old in new DirectoryInfo(BackupDir).GetFiles("settings_*.json").OrderByDescending(f => f.LastWriteTime).Skip(20))
                try { old.Delete(); } catch { }
            Log.Info("설정 백업: " + name);
            return dest;
        }
        catch (Exception ex) { Log.Error("설정 백업", ex); return null; }
    }

    /// <summary>설정 파일 내보내기 / 가져오기 (다른 PC 로 옮길 때)</summary>
    public void Export(string path) { Save(); File.Copy(FilePath, path, true); }

    public bool Import(string path)
    {
        var s = TryRead(path);
        if (s == null) return false;
        Snapshot("before-import");
        Normalize(s);
        Data = s;
        Save();
        return true;
    }

    /// <summary>
    /// 개인 계정(네이버 캘린더·메일·GitHub)은 이 PC·이 Windows 사용자 것만: 설정 파일이 다른 PC 로 옮겨지면(휴대용 폴더 복사·남의 설정 가져오기)
    /// 아이디·주소·암호를 지움 → 배포받은 사람에게 만든 사람 아이디가 보이지 않음 (암호는 원래 이 PC 에서만 풀림)
    /// </summary>
    static void ClearIfOtherPc(AppSettings s)
    {
        var me = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName + "|" + Environment.UserName + "|" + Environment.UserDomainName)))[..16];
        if (string.IsNullOrEmpty(s.OwnerKey)) { s.OwnerKey = me; return; }
        if (s.OwnerKey == me) return;
        s.OwnerKey = me;
        s.DavOn = false; s.DavUser = ""; s.DavPassProtected = ""; s.DavCalUrl = ""; s.DavCalName = ""; s.DavResult = "";
        s.MailTo = ""; s.MailUser = ""; s.MailPassProtected = ""; s.MailDaily = false; s.MailWeekly = false;
        s.GhOwner = ""; s.GhTokenProtected = ""; s.PlanSyncFolder = "";
        Log.Info("다른 PC 에서 온 설정이라 개인 계정(캘린더·메일·GitHub) 정보를 지움");
    }

    static void Normalize(AppSettings s)
    {
        ClearIfOtherPc(s);
        s.ProtectedProcesses ??= new(); s.ProtectedTweaks ??= new(); s.TweakRecords ??= new();
        s.PlanTemplates ??= new(); s.PlanNextPin ??= ""; s.ListWidths ??= new(); if (s.MailSender is not ("auto" or "this" or "never")) s.MailSender = "auto"; s.MailClaimNote ??= ""; s.NotifyOff ??= new(); if (s.PubWatchMode == "") { s.PubWatchMode = s.PubWatchHours > 0 ? "interval" : s.PubWatchHours == 0 ? "start" : "manual"; if (s.PubWatchHours > 0) s.PubWatchMinutes = s.PubWatchHours * 60; } s.PubWatchMinutes = Math.Clamp(s.PubWatchMinutes, 5, 7 * 24 * 60); if (s.UpdateCheckMinutes <= 0) s.UpdateCheckMinutes = Math.Max(1, s.UpdateCheckHours) * 60; s.UpdateCheckMinutes = Math.Clamp(s.UpdateCheckMinutes, 5, 7 * 24 * 60); if (!s.UpdateHourlyV2) { if (s.UpdateCheckHours == 6) s.UpdateCheckHours = 1; s.UpdateHourlyV2 = true; } s.PubSeen ??= new(); s.WorkApps ??= new(); s.IgnoredIssues ??= new(); s.AdRules ??= new(); PcCare.Services.AdGuardService.TidyRules(s.AdRules); s.Launchers ??= new(); s.DisabledPlugins ??= new();
        s.Backup ??= new(); s.Game ??= new(); s.WidgetActions ??= new();
        s.Backup.Sources ??= new(); s.Backup.ExcludeExtensions ??= new();
        s.Game.CloseApps ??= new(); s.Game.GameExes ??= new(); s.Game.RemovedGameExes ??= new();
        s.Game.GameExes.RemoveAll(x => PcCare.Services.GameService.IsNotGame(Path.GetFileNameWithoutExtension(x))); // 캡처 도구 등이 예전에 잘못 들어간 것
        s.PreCleanHours ??= new(); s.UserRemovedActions ??= new();
        s.HiddenPages ??= new(); s.WidgetHiddenSections ??= new(); s.MovedFolders ??= new();
        s.WidgetSections ??= new();
        s.WifiChanges ??= new(); s.GpuChanges ??= new(); s.WifiSpeedLog ??= new();
        s.MenuOrder ??= new(); s.WidgetHiddenMeters ??= new();
        if (!s.WidgetMetersV2) { foreach (var k in new[] { "cputemp", "gputemp", "gpu", "net", "battery", "uptime" }) if (!s.WidgetHiddenMeters.Contains(k)) s.WidgetHiddenMeters.Add(k); s.WidgetMetersV2 = true; } s.PlanHiddenKinds ??= new();
        if (s.CalendarW == 760 && s.CalendarH == 430) { s.CalendarW = 1000; s.CalendarH = 640; } // 예전 기본 크기 → 대시보드가 다 보이게
        foreach (var sec in new[] { "clock", "weather", "plan", "meters", "status", "actions", "launchers" })
            if (!s.WidgetSections.Contains(sec))
            {
                if (sec == "plan") { int wi = s.WidgetSections.IndexOf("weather"); s.WidgetSections.Insert(wi >= 0 ? wi + 1 : 0, sec); if (!s.WidgetHiddenSections.Contains(sec)) s.WidgetHiddenSections.Add(sec); continue; } // 처음엔 숨김
                int ci = s.WidgetSections.IndexOf("clock");
                if (sec == "weather" && ci >= 0) s.WidgetSections.Insert(ci + 1, sec); else s.WidgetSections.Add(sec);
            }
        s.Game.BackgroundApps ??= new(); s.Game.FullscreenExclude ??= new();
        s.WidgetWidth = Math.Clamp(s.WidgetWidth, 200, 1200);
        s.WidgetHeight = s.WidgetHeight <= 0 ? 0 : Math.Clamp(s.WidgetHeight, 120, 2000);
        s.MainClockSize = Math.Clamp(s.MainClockSize, 9, 30);
        s.MainDateSize = Math.Clamp(s.MainDateSize, 8, 18);
        s.WidgetClockSize = Math.Clamp(s.WidgetClockSize, 12, 96);
        s.WidgetDateSize = Math.Clamp(s.WidgetDateSize, 8, 36);
        s.WeatherIntervalMin = Math.Clamp(s.WeatherIntervalMin, 10, 180);
        s.WidgetButtonCols = Math.Clamp(s.WidgetButtonCols, 1, 4);
        s.WidgetIconSize = Math.Clamp(s.WidgetIconSize, 28, 72);
        s.PeriodicCheckHours = Math.Clamp(s.PeriodicCheckHours, 1, 72);
        s.AutoCleanIntervalMin = Math.Clamp(s.AutoCleanIntervalMin, 5, 1440);
        s.RamThresholdPercent = Math.Clamp(s.RamThresholdPercent, 50, 98);
        s.WidgetOpacity = Math.Clamp(s.WidgetOpacity, 30, 100);
    }

    public static AppSettings Defaults()
    {
        var s = new AppSettings();
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        s.Backup.Sources = new[] { docs, desk, pics }.Where(Directory.Exists).ToList();
        s.Backup.Target = DefaultBackupTarget();
        s.Launchers = new List<LaunchItem>
        {
            new() { Name = "네이버", Kind = "web", Target = "https://www.naver.com" },
            new() { Name = "유튜브", Kind = "web", Target = "https://www.youtube.com" },
            new() { Name = "구글", Kind = "web", Target = "https://www.google.com" },
            new() { Name = "다운로드", Kind = "folder", Target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") },
        };
        // 기본 보호: 보안 프로그램, 음성채팅, 녹화 등은 메모리 정리 대상에서 제외
        s.ProtectedProcesses = new() { "MsMpEng", "audiodg", "dwm", "csrss", "Discord", "obs64", "explorer" };
        return s;
    }

    /// <summary>C 드라이브가 아닌 다른 하드가 있으면 그쪽을 기본 백업 위치로</summary>
    public static string DefaultBackupTarget()
    {
        try
        {
            var sys = Path.GetPathRoot(Environment.SystemDirectory);
            var other = DriveInfo.GetDrives()
                .Where(d => d.IsReady && d.DriveType == DriveType.Fixed && !string.Equals(d.Name, sys, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.AvailableFreeSpace).FirstOrDefault();
            if (other != null) return Path.Combine(other.Name, "PcCareBackup");
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PcCareBackup");
    }

    public void Save()
    {
        lock (_gate)
        {
            try
            {
                var json = JsonSerializer.Serialize(Data, Opt);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", true);
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Error("설정 저장", ex); }
        }
    }

    /// <summary>설정 파일 초기화 (이전 설정은 .reset-백업 으로 남김)</summary>
    public static void ResetFiles()
    {
        try
        {
            if (File.Exists(FilePath))
                File.Move(FilePath, FilePath + ".reset-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
            File.WriteAllText(Path.Combine(AppInfo.DataDir, "reset.flag"), DateTime.Now.ToString("o"));
            Log.Info("설정 초기화됨");
        }
        catch (Exception ex) { Log.Error("설정 초기화", ex); }
    }
}
