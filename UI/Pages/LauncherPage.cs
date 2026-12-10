using PcCare.Core;

namespace PcCare.UI.Pages;

/// <summary>프로그램·게임·폴더·웹사이트 바로 가기</summary>
public sealed class LauncherPage : Page
{
    readonly DarkList _list = new(("이름", 200), ("종류", 80), ("위젯", 60), ("경로/주소", 420)) { Height = Theme.S(420) };
    readonly ImageList _icons = new() { ImageSize = new Size(Theme.S(20), Theme.S(20)), ColorDepth = ColorDepth.Depth32Bit };

    static string KindName(string k) => k switch { "game" => "게임", "folder" => "폴더", "web" => "웹사이트", _ => "프로그램" };

    public LauncherPage(AppHost h) : base(h, "바로 가기",
        "자주 쓰는 프로그램·게임·폴더·웹사이트를 버튼 하나로 엽니다. 파일이나 바로가기를 이 목록이나 바탕화면 위젯에 끌어다 놓아도 추가됩니다.")
    {
        _list.SmallImageList = _icons;
        _list.AllowDrop = true;
        _list.DragEnter += (_, e) => e.Effect = e.Data!.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text) ? DragDropEffects.Copy : DragDropEffects.None;
        _list.DragDrop += (_, e) => Drop(e.Data);
        _list.DoubleClick += (_, _) => LaunchSelected();

        var c = new Card();
        c.Add(Theme.Row(
            Theme.Btn("프로그램 추가", (_, _) => AddNew("app"), true, ""),
            Theme.Btn("게임 추가", (_, _) => AddNew("game"), false, ""),
            Theme.Btn("폴더 추가", (_, _) => AddNew("folder"), false, ""),
            Theme.Btn("웹사이트 추가", (_, _) => AddNew("web"), false, "")));
        c.Add(_list);
        c.Add(Theme.Row(
            Theme.Btn("실행", (_, _) => LaunchSelected(), true, ""),
            Theme.Btn("수정", (_, _) => Edit(), false, ""),
            Theme.Btn("삭제", (_, _) => Delete(), false, ""),
            Theme.Btn("위로", (_, _) => MoveItem(-1), false, ""),
            Theme.Btn("아래로", (_, _) => MoveItem(1), false, ""),
            Theme.Btn("위젯 표시 켜기/끄기", (_, _) => ToggleWidget(), false, ""),
            Theme.Btn("설치된 게임 찾기", (_, _) => H.Navigate("game"), false, "")));
        Add(c);
        void OnLaunchers() { if (!IsDisposed && Visible) Load(); }
        H.LaunchersChanged += OnLaunchers;
        Disposed += (_, _) => H.LaunchersChanged -= OnLaunchers; // 숨긴 화면을 정리할 때 연결도 끊음
    }

    LaunchItem Sel => _list.SelectedItems.Count > 0 ? (LaunchItem)_list.SelectedItems[0].Tag : null;

    void AddNew(string kind)
    {
        var item = new LaunchItem { Kind = kind };
        if (kind == "app" || kind == "game")
        {
            using var od = new OpenFileDialog { Filter = "실행 파일 (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url;*.bat;*.cmd|모든 파일|*.*" };
            if (od.ShowDialog(Owner) != DialogResult.OK) return;
            item = AppHost.ItemFromPath(od.FileName, kind);
            if (kind == "game") { item.Kind = "game"; if (File.Exists(od.FileName)) item.GameDir = Path.GetDirectoryName(od.FileName); }
        }
        else if (kind == "folder")
        {
            using var fd = new FolderBrowserDialog();
            if (fd.ShowDialog(Owner) != DialogResult.OK) return;
            item = AppHost.ItemFromPath(fd.SelectedPath);
        }
        using var d = new LaunchEditDialog(item, true);
        if (d.ShowDialog(Owner) != DialogResult.OK || string.IsNullOrWhiteSpace(item.Target)) return;
        H.AddLauncher(item);
        Load();
    }

    void Drop(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] files)
            foreach (var f in files) H.AddLauncher(AppHost.ItemFromPath(f));
        else if (data.GetData(DataFormats.Text) is string t && t.StartsWith("http"))
            H.AddLauncher(AppHost.ItemFromPath(t.Trim()));
        Load();
    }

    void LaunchSelected() { if (Sel != null) H.Launch(Sel); }

    void Edit()
    {
        if (Sel == null) return;
        using var d = new LaunchEditDialog(Sel, false);
        if (d.ShowDialog(Owner) == DialogResult.OK) { H.LaunchersUpdated(); Load(); }
    }

    void Delete()
    {
        var sel = _list.SelectedItems.Cast<ListViewItem>().Select(i => (LaunchItem)i.Tag).ToList();
        if (sel.Count == 0 || !DarkDialog.Confirm(Owner, "삭제", $"{sel.Count}개 바로 가기를 목록에서 뺄까요? (실제 프로그램은 지워지지 않습니다)")) return;
        foreach (var i in sel) St.Launchers.Remove(i);
        H.LaunchersUpdated(); Load();
    }

    void MoveItem(int dir)
    {
        var i = Sel; if (i == null) return;
        int idx = St.Launchers.IndexOf(i), n = idx + dir;
        if (n < 0 || n >= St.Launchers.Count) return;
        St.Launchers.RemoveAt(idx); St.Launchers.Insert(n, i);
        H.LaunchersUpdated(); Load();
        _list.Items[n].Selected = true;
    }

    void ToggleWidget()
    {
        foreach (ListViewItem it in _list.SelectedItems) ((LaunchItem)it.Tag).OnWidget = !((LaunchItem)it.Tag).OnWidget;
        H.LaunchersUpdated(); Load();
    }

    void Load()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (Image img in _icons.Images) img.Dispose();
        _icons.Images.Clear();
        foreach (var l in St.Launchers)
        {
            _icons.Images.Add(Theme.IconFor(l, Theme.S(20)));
            _list.Items.Add(new ListViewItem(new[] { l.Name, KindName(l.Kind), l.OnWidget ? "표시" : "", l.Target }) { Tag = l, ImageIndex = _icons.Images.Count - 1, ToolTipText = $"더블클릭하면 실행: {l.Target}" });
        }
        _list.EndUpdate();
    }

    public override void OnShow() => Load();
}
