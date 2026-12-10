using PcCare.Core;

namespace PcCare.UI;

/// <summary>바로 가기 추가 (위젯 메뉴·화면 꾸미기·바로 가기 화면 공용)</summary>
public static class LaunchHelper
{
    public static readonly (string kind, string name)[] Kinds = { ("app", "프로그램"), ("game", "게임"), ("folder", "폴더"), ("web", "웹사이트") };

    public static LaunchItem Prompt(IWin32Window owner, AppHost h, string kind)
    {
        var item = new LaunchItem { Kind = kind };
        if (kind == "app" || kind == "game")
        {
            using var od = new OpenFileDialog { Title = kind == "game" ? "게임 실행 파일 선택" : "프로그램 선택", Filter = "실행 파일 (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url;*.bat;*.cmd|모든 파일|*.*" };
            if (od.ShowDialog(owner) != DialogResult.OK) return null;
            item = AppHost.ItemFromPath(od.FileName, kind);
            if (kind == "game") { item.Kind = "game"; if (File.Exists(od.FileName)) item.GameDir = Path.GetDirectoryName(od.FileName); }
        }
        else if (kind == "folder")
        {
            using var fd = new FolderBrowserDialog { Description = "바로 가기로 만들 폴더 선택" };
            if (fd.ShowDialog(owner) != DialogResult.OK) return null;
            item = AppHost.ItemFromPath(fd.SelectedPath);
        }
        using var d = new LaunchEditDialog(item, true);
        if (d.ShowDialog(owner) != DialogResult.OK || string.IsNullOrWhiteSpace(item.Target)) return null;
        item.OnWidget = true;
        h.AddLauncher(item);
        Log.Act($"바로 가기 추가: {item.Name}");
        return item;
    }
}
