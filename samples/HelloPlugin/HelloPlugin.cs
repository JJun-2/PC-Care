// PC Care DLL 플러그인 예시
// 빌드: HelloPlugin.csproj 가 있는 폴더에서  dotnet build -c Release
// 결과 HelloPlugin.dll 을 %APPDATA%\PcCare\Plugins 에 넣고 PC Care 를 다시 시작하면
// 왼쪽 메뉴에 "인사 플러그인" 화면과 위젯용 버튼이 생깁니다.
using System.Windows.Forms;
using PcCare.Core;

namespace HelloPlugin;

public sealed class Hello : IPcCarePlugin
{
    AppHost _host;
    public string Id => "hello";
    public string Title => "인사 플러그인";
    public string Version => "1.0";

    public void Initialize(AppHost host) => _host = host;

    public IEnumerable<PageFeature> Pages => new[]
    {
        new PageFeature
        {
            Id = "hello", Title = "인사 플러그인", Glyph = "", Order = 500, Source = Title,
            Create = () => new Label { Text = $"안녕하세요! 메모리 사용률 {_host.Monitor.MemLoad}%", Dock = DockStyle.Fill }
        }
    };

    public IEnumerable<QuickAction> Actions => new[]
    {
        new QuickAction
        {
            Id = "hello.say", Title = "인사하기", Source = Title,
            Run = () => Task.FromResult("안녕하세요 - Made By J")
        }
    };
}
