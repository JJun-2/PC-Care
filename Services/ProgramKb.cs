namespace PcCare.Services;

/// <summary>프로그램 한 개에 대한 설명: 하는 일 · 멈춤 의심(0 낮음 1 중간 2 높음) · 지워도 되는지</summary>
public sealed record ProgInfo(string Role, int Risk, string RiskWhy, string Verdict, string VerdictWhy)
{
    public string RiskText => Risk switch { 2 => "높음", 1 => "중간", _ => "낮음" };
    /// <summary>keep = 지우지 마세요 · check = 확인 후 · remove = 지워도 됨</summary>
    public string VerdictText => Verdict switch { "keep" => "지우지 마세요", "remove" => "지워도 됨", _ => "확인 후 지우기" };
}

/// <summary>
/// 이름·회사·경로로 프로그램이 무엇인지 알려 줌 (부팅 멈춤 범인 찾기·프로그램 지우기 화면이 같이 씀).
/// 특히 파일·키보드·디스크를 가로채는 드라이버를 쓰는 보안 프로그램은 PC 전체가 굳는 흔한 원인이라 '멈춤 의심 높음'
/// </summary>
public static class ProgramKb
{
    sealed record Rule(string[] Words, string Role, int Risk, string RiskWhy, string Verdict, string VerdictWhy);

    const string FilterWhy = "파일 열기·저장·디스크 접근을 모두 가로채는 드라이버를 씁니다. 이 드라이버가 걸리면 마우스·키보드까지 PC 전체가 굳습니다 (부팅 직후 멈춤의 대표 원인).";
    const string KeyWhy = "키보드·마우스 입력을 가로채는 드라이버를 씁니다. 문제가 생기면 입력이 전혀 안 먹는 멈춤이 됩니다.";

    static readonly Rule[] Rules =
    {
        // 백신·랜섬웨어 차단
        new(new[] { "AhnLab", "V3 ", "S1 VP", "안랩" }, "안랩 백신·보안 (실시간 감시)", 2, FilterWhy, "check", "백신은 하나만 두세요. 다른 백신을 쓰면 지워도 됩니다. 회사가 깐 것이면 그대로 두세요."),
        new(new[] { "CheckMAL", "AppCheck" }, "앱체크 랜섬웨어 차단 (파일 변경 감시)", 2, FilterWhy, "check", "다른 백신이 랜섬웨어 차단을 하면 겹칩니다. 겹치면 하나를 지우세요."),
        new(new[] { "ESTsoft", "ALYac", "알약" }, "알약 백신 (실시간 감시)", 2, FilterWhy, "check", "백신은 하나만 두세요."),
        new(new[] { "Hauri", "ViRobot" }, "바이로봇 백신", 2, FilterWhy, "check", "백신은 하나만 두세요."),
        new(new[] { "Kaspersky", "Avast", "AVG ", "Bitdefender", "ESET", "Trend Micro", "Sophos", "Symantec", "Malwarebytes", "CrowdStrike", "SentinelOne", "Webroot" }, "백신·보안 (실시간 감시)", 2, FilterWhy, "check", "백신은 하나만 두세요. Windows 보안(디펜더)만으로도 충분합니다."),
        // 회사 보안 (문서 보안·출력 보안·PC 통제·NAC)
        new(new[] { "Fasoo", "SoftCamp", "MarkAny", "DocuSafe", "Somansa", "Jiran", "DRM", "Genian", "Netclient", "PC지키미", "CheckPC", "Genian NAC", "NAC Agent", "Policy Agent", "TrustNet", "SecuPrint", "PrintChaser", "DLP", "Ahnlab Policy", "eCamp", "DLPRO", "PrivacyCenter" },
            "회사 보안 (문서 암호화·출력 보안·PC 통제)", 2, FilterWhy, "keep", "회사가 깐 프로그램입니다. 지우지 말고, 부팅 직후 멈춘다고 전산 담당자에게 알리세요 (최신 버전으로 바꾸면 해결되는 경우가 많음)."),
        // 키보드 보안·금융 보안은 아래에서 AppsService.Bank 로
        // 원격 제어
        new(new[] { "TeamViewer", "AnyDesk", "RemoteView", "rsupport", "Splashtop", "RemoteCall", "RealVNC", "TightVNC" }, "원격 제어 (다른 곳에서 이 PC 조작)", 1, "화면·입력을 가로채는 드라이버를 쓰는 것이 있습니다.", "check", "안 쓰면 지워도 됩니다 (보안에도 좋음). 회사에서 원격 지원에 쓰면 두세요."),
        // 클라우드 동기화
        new(new[] { "Dropbox", "Google Drive", "MYBOX", "NAVER Cloud", "iCloud", "Box Drive", "Synology Drive" }, "클라우드 동기화", 1, "켜질 때 파일을 많이 읽고 써서 부팅 직후 디스크를 붙잡습니다.", "check", "안 쓰면 지워도 됩니다."),
        // 하드웨어 도구 (센서·조명·오버클럭: 낮은 수준 드라이버)
        new(new[] { "Rapid Storage", "IAStor", "iaStor", "Optane" }, "인텔 저장장치 관리 (RST)", 2, "저장장치 드라이버와 붙어 있어 SSD·하드 응답이 끊기면 PC 전체가 굳습니다.", "keep", "저장장치 드라이버라 지우지 마세요. 최신 버전으로 업데이트하세요."),
        new(new[] { "Armoury", "AI Suite", "ASUS ", "MSI Center", "Dragon Center", "Mystic Light", "Gigabyte", "App Center", "EasyTune", "RGB Fusion", "iCUE", "Corsair", "Thermaltake", "NZXT CAM", "Lian Li", "SignalRGB", "OpenRGB" },
            "메인보드·조명·팬 관리 도구", 2, "센서·조명을 직접 건드리는 드라이버를 써서 멈춤·블루스크린을 자주 일으킵니다.", "check", "조명·팬 설정을 안 바꾸면 지워도 됩니다."),
        new(new[] { "HWiNFO", "AIDA64", "Core Temp", "SpeedFan", "Open Hardware", "LibreHardware", "ThrottleStop", "MSI Afterburner", "RivaTuner", "EVGA Precision" }, "온도·성능 측정·오버클럭 도구", 1, "센서를 직접 읽는 드라이버를 씁니다.", "check", "안 쓰면 지워도 됩니다."),
        new(new[] { "NVIDIA" }, "엔비디아 그래픽 드라이버 도우미", 1, "그래픽 드라이버와 같이 움직입니다.", "keep", "그래픽 드라이버 일부입니다."),
        new(new[] { "AMD ", "Radeon" }, "AMD 드라이버 도우미", 1, "그래픽·칩셋 드라이버와 같이 움직입니다.", "keep", "드라이버 일부입니다."),
        new(new[] { "Intel" }, "인텔 드라이버 도우미", 0, "", "keep", "드라이버 일부입니다."),
        new(new[] { "Realtek" }, "리얼텍 소리·랜 드라이버 도우미", 0, "", "keep", "드라이버 일부입니다."),
        new(new[] { "Razer", "Logitech", "G HUB", "SteelSeries", "Roccat", "Wooting" }, "마우스·키보드 설정 도구", 1, "입력 장치를 직접 건드립니다.", "check", "버튼·조명 설정을 안 쓰면 지워도 됩니다."),
        // 업데이트 도우미
        new(new[] { "Update", "Updater", "AdobeARM", "Adobe Acrobat Update", "Google Update", "GoogleUpdater", "Java Update", "jusched", "Brave Update", "Edge Update" }, "자동 업데이트 도우미", 0, "", "keep", "그 프로그램을 최신으로 지켜 줍니다."),
        // 프린터
        new(new[] { "HP ", "Canon", "Epson", "Samsung Printer", "Brother", "Sindoh", "Xerox", "Kyocera", "Ricoh", "Lexmark" }, "프린터·스캐너 도우미", 0, "", "check", "그 프린터를 쓰면 두세요."),
        // 메신저·생활
        new(new[] { "KakaoTalk", "카카오톡", "Telegram", "Discord", "Slack", "LINE Corp", "Zoom", "Webex", "Steam", "Epic Games", "Battle.net", "Riot" }, "메신저·게임 실행기", 0, "", "check", "안 쓰면 지워도 됩니다."),
    };

    public static ProgInfo Of(string name, string company = "", string path = "")
    {
        var s = $"{name} {company} {path}";
        bool Has(string w) => s.Contains(w, StringComparison.OrdinalIgnoreCase);
        // 금융·공공 보안 (키보드 보안·인증서) — 기존 목록 재사용
        foreach (var (m, note) in AppsService.Bank)
            if (Has(m.Trim()))
            {
                bool keyboard = note.Contains("키보드") || note.Contains("보안") && !note.Contains("인증서");
                return new ProgInfo(note, keyboard ? 2 : 1, keyboard ? KeyWhy : "인증서·보안 확인 프로그램입니다.", "check",
                    "은행·관공서 사이트에 들어갈 때만 필요합니다. 안 쓰면 지워도 되고, 필요하면 그 사이트가 다시 깔라고 합니다.");
            }
        foreach (var (m, note) in AppsService.Junk)
            if (Has(m)) return new ProgInfo(note, 1, "필요 없는 일을 하면서 켜질 때 함께 돕니다.", "remove", "끼워 깔린·광고성 프로그램입니다. 지워도 됩니다.");
        foreach (var r in Rules)
            if (r.Words.Any(Has)) return new ProgInfo(r.Role, r.Risk, r.RiskWhy, r.Verdict, r.VerdictWhy);
        foreach (var n in AppsService.Never)
            if (Has(n)) return new ProgInfo("Windows·드라이버·실행 도구", 0, "", "keep", "다른 프로그램이 이것을 씁니다. 지우면 안 됩니다.");
        if (Has("Visual C++") || Has("Runtime") || Has("Redistributable") || Has(".NET") || Has("WebView2"))
            return new ProgInfo("프로그램 실행 도구 (런타임)", 0, "", "keep", "다른 프로그램이 이것을 씁니다. 지우면 안 됩니다.");
        if (Has("Driver") || Has("드라이버") || Has("Chipset"))
            return new ProgInfo("장치 드라이버", 1, "장치와 직접 이야기하는 프로그램입니다.", "keep", "장치가 안 될 수 있어 지우지 마세요.");
        return new ProgInfo("", 1, "어떤 일을 하는지 PC Care 가 모르는 프로그램입니다.", "check", "모르는 프로그램이면 이름을 검색해 보고, 쓰지 않으면 지워도 됩니다.");
    }
}
