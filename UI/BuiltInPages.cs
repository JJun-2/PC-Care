using PcCare.Core;
using PcCare.UI.Pages;

namespace PcCare.UI;

/// <summary>
/// 기본 메뉴 등록. 새 화면을 추가하려면 Page 를 상속한 클래스를 만들고 여기 한 줄 추가하면 됩니다.
/// </summary>
public static class BuiltInPages
{
    public static void Register(AppHost h)
    {
        void P(string id, string title, string glyph, int order, Func<Control> create, string parent = null) =>
            h.Features.AddPage(new PageFeature { Id = id, Title = title, Glyph = glyph, Order = order, Create = create, Parent = parent });

        // 왼쪽 메뉴: 하는 일 기준으로 묶음 (묶음 머리를 누르면 '종합 분석'과 안에 든 기능)
        P("home", "홈", "\uE80F", 10, () => new DashboardPage(h));
        P("planner", "일정·메모", "\uE787", 12, () => new PlannerPage(h));
        P("launcher", "바로 가기", "\uE71D", 14, () => new LauncherPage(h));

        P("speed", "PC 빠르게", "\uE945", 20, () => new HubPage(h, "speed", "PC 빠르게", "PC 가 느릴 때: 한 번에 분석하고, 메모리·시작 프로그램·Windows 설정을 정리하고, 게임이나 무거운 작업을 할 때 PC 를 거기에 맞춥니다."));
        P("diagnose", "느려짐 원인 찾기", "\uE9D9", 21, () => new DiagnosePage(h), "speed");
        P("memory", "메모리 정리", "\uE945", 22, () => new MemoryPage(h), "speed");
        P("startup", "시작 프로그램", "\uE768", 23, () => new StartupPage(h), "speed");
        P("tweaks", "설정 점검", "\uE713", 24, () => new TweaksPage(h), "speed");
        P("gpu", "그래픽카드 최적화", "\uE7F4", 25, () => new GpuPage(h), "speed");
        P("game", "게임 부스트", "\uE7FC", 26, () => new GamePage(h), "speed");
        P("work", "작업 모드", "\uE945", 27, () => new WorkPage(h), "speed");

        P("restore", "고장·멈춤 해결", "\uE90F", 30, () => new HubPage(h, "restore", "고장·멈춤 해결", "PC 가 멈추거나 이상할 때: 원인을 찾아 고치고, 중요한 파일을 백업·복원합니다."));
        P("repair", "점검·복구 (멈춤·오류)", "\uE90F", 31, () => new RepairPage(h), "restore");
        P("backup", "백업·복원", "\uE777", 32, () => new BackupPage(h), "restore");

        P("apps", "프로그램 관리", "\uE71D", 35, () => new HubPage(h, "apps", "프로그램 관리", "필요 없는 프로그램 지우기, 지운 뒤 남은 찌꺼기 정리, 프로그램·드라이버를 새 버전으로."));
        P("uninstall", "프로그램 지우기", "\uE74D", 36, () => new UninstallPage(h), "apps");
        P("leftovers", "지운 프로그램 찌꺼기", "\uE74D", 37, () => new LeftoverPage(h), "apps");
        P("updates", "프로그램·드라이버 업데이트", "\uE895", 38, () => new UpdatesPage(h), "apps");

        P("storage", "저장 공간", "\uE8B7", 40, () => new HubPage(h, "storage", "저장 공간", "C 드라이브가 꽉 찼을 때: 큰 파일·임시 파일 정리, 다른 드라이브로 옮기기."));
        P("disk", "용량 관리", "\uEDA2", 41, () => new DiskPage(h), "storage");
        P("move", "C 드라이브 옮기기", "\uE8DE", 42, () => new MovePage(h), "storage");

        P("internet", "인터넷 속도", "\uEC4A", 50, () => new InternetPage(h));
        P("wifi", "와이파이 최적화", "\uE701", 51, () => new WifiPage(h), "internet");
        P("netopt", "인터넷 최적화", "\uE968", 52, () => new NetOptPage(h), "internet");

        P("pcwatch", "PC 건강 지킴이", "\uE9D9", 60, () => new PcWatchPage(h));
        P("spec", "PC 사양·상태", "\uE7F8", 61, () => new SpecPage(h), "pcwatch");
        P("mypcs", "내 PC들", "\uE977", 62, () => new MyPcsPage(h), "pcwatch");
        P("insights", "사용 패턴", "\uE9D2", 63, () => new InsightsPage(h), "pcwatch");

        P("security", "보안·광고", "\uE8D7", 70, () => new HubPage(h, "security", "보안·광고", "광고 창·광고 칸 막기, Windows·브라우저 개인정보 정리."));
        P("ads", "광고 차단", "\uEA18", 71, () => new AdBlockPage(h), "security");
        P("privacy", "개인정보 정리", "\uE72E", 72, () => new PrivacyPage(h), "security");

        P("notices", "알림 모아보기", "\uEA8F", 940, () => new NoticesPage(h));
        P("manual", "사용 설명서", "\uE897", 950, () => new ManualPage(h));
        P("settings", "설정", "\uE115", 1000, () => new SettingsPage(h));
        P("appearance", "화면 꾸미기", "\uE771", 1001, () => new AppearancePage(h), "settings");
        P("plugins", "추가 기능", "\uEA86", 1002, () => new ExtensionsPage(h), "settings");
        P("publish", "배포 (만든 사람용)", "\uE898", 1003, () => new PublishPage(h), "settings");
    }
}
