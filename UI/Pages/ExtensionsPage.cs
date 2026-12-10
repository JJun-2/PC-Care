using PcCare.Core;

namespace PcCare.UI.Pages;

/// <summary>기능 목록 + 추가 기능(플러그인)</summary>
public sealed class ExtensionsPage : Page
{
    readonly DarkList _features = new(("기능", 220), ("출처", 160), ("종류", 120)) { Height = Theme.S(260) };
    readonly DarkList _plugins = new(("추가 기능", 200), ("버전", 70), ("형식", 60), ("상태", 120), ("파일", 300)) { Height = Theme.S(180) };

    public ExtensionsPage(AppHost h) : base(h, "추가 기능",
        "새 기능은 Plugins 폴더에 파일을 넣으면 다음 실행 때 메뉴·위젯에 자동으로 들어옵니다. 프로그램을 다시 만들 필요가 없습니다.")
    {
        var f = new Card("지금 있는 기능", null);
        f.Add(_features);
        Add(f);

        var p = new Card("추가 기능 (플러그인)", null);
        p.Add(_plugins);
        p.Add(Theme.Row(
            Theme.Btn("Plugins 폴더 열기", (_, _) => Shell.OpenFolder(AppInfo.PluginDir), true, ""),
            Theme.Btn("예시 만들기", (_, _) => { var path = FeatureRegistry.WriteSamplePlugin(); Shell.OpenFolder(path); }, false, ""),
            Theme.Btn("켜기/끄기", (_, _) =>
            {
                foreach (ListViewItem it in _plugins.SelectedItems)
                {
                    var info = (PluginInfo)it.Tag;
                    if (St.DisabledPlugins.Contains(info.Id)) St.DisabledPlugins.Remove(info.Id); else St.DisabledPlugins.Add(info.Id);
                }
                H.Save();
                DarkDialog.Info(Owner, "추가 기능", "다시 시작하면 적용됩니다.");
            }, false, ""),
            Theme.Btn("다시 시작해서 불러오기", (_, _) => H.Restart(), false, "")));
        Add(p);

        var help = new Card("기능 추가하는 방법", null);
        help.Add(Theme.Lbl("① 간단한 방법 (JSON): 명령어나 프로그램을 버튼으로 만들기", Theme.Bold));
        help.Add(Theme.Lbl("""
            Plugins 폴더에 아무이름.json 파일을 만들고 아래처럼 적습니다.
            {
              "id": "mytools", "name": "내 도구", "version": "1.0",
              "actions": [
                { "id": "dns", "title": "DNS 비우기", "file": "ipconfig.exe", "args": "/flushdns" },
                { "id": "memo", "title": "메모장", "file": "notepad.exe", "open": true }
              ]
            }
            """, Theme.Mono, Theme.Sub));
        help.Add(Theme.Lbl("② 고급 방법 (DLL): 화면까지 있는 기능", Theme.Bold));
        help.Add(Theme.Lbl("PcCare.exe 와 같은 .NET 8 으로 IPcCarePlugin 인터페이스를 구현한 DLL 을 만들어 Plugins 폴더에 넣습니다. " +
                           "Pages(메뉴 화면)와 Actions(바로 실행 버튼)를 돌려주면 됩니다. 예시는 함께 드린 samples/HelloPlugin 과 README.md 를 보세요.", Theme.Small, Theme.Sub));
        help.Add(Theme.Note("문제가 생긴 추가 기능 때문에 실행이 안 되면, 프로그램이 자동으로 안전 모드(추가 기능 끔)로 시작합니다."));
        Add(help);
    }

    public override void OnShow()
    {
        _features.Items.Clear();
        foreach (var pg in H.Features.Pages) _features.Items.Add(new ListViewItem(new[] { pg.Title, pg.Source, "화면" }));
        foreach (var a in H.Features.Actions.Values) _features.Items.Add(new ListViewItem(new[] { a.Title, a.Source, "바로 실행" }));
        _features.Height = Theme.S(Math.Min(420, 34 + _features.Items.Count * 24));
        _plugins.Items.Clear();
        foreach (var pl in H.Features.Plugins)
        {
            string st = pl.Error != null ? "오류: " + pl.Error : St.DisabledPlugins.Contains(pl.Id) ? "꺼짐" : "켜짐";
            var it = new ListViewItem(new[] { pl.Title, pl.Version, pl.Kind, st, Path.GetFileName(pl.File) }) { Tag = pl };
            it.SubItems[3].ForeColor = pl.Error != null ? Theme.Bad : st == "켜짐" ? Theme.Good : Theme.Sub;
            _plugins.Items.Add(it);
        }
        if (H.Features.Plugins.Count == 0) _plugins.Items.Add(new ListViewItem(new[] { "(아직 없음)", "", "", "", "" }));
        Relayout();
    }
}
