using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>시작 프로그램 관리</summary>
public sealed class StartupPage : Page
{
    readonly DarkList _list = new(("이름", 200), ("상태", 90), ("위치", 150), ("명령", 400)) { Height = Theme.S(420) };
    readonly Label _result;
    List<StartupEntry> _entries = new();

    public StartupPage(AppHost h) : base(h, "시작 프로그램",
        "Windows 켤 때 같이 켜지는 프로그램입니다. 꺼도 프로그램이 지워지지 않고, 언제든 다시 켤 수 있습니다. (작업 관리자와 같은 방식)")
    {
        Add(AdminHint("'모든 사용자' 항목 변경"));
        var c = new Card();
        c.Add(_list);
        _result = Result();
        var off = Theme.Btn("사용 안 함", null, true, "");
        off.Click += (_, _) => Run(off, () => Task.FromResult(Set(false)), _result);
        var on = Theme.Btn("사용", null, false, "");
        on.Click += (_, _) => Run(on, () => Task.FromResult(Set(true)), _result);
        c.Add(Theme.Row(off, on,
            Theme.Btn("새로 고침", (_, _) => Load(), false, ""),
            Theme.Btn("파일 위치 열기", (_, _) => OpenLocation(), false, ""),
            Theme.Btn("작업 관리자에서 보기", (_, _) => Shell.Open("taskmgr.exe", "/0 /startup"), false, "")));
        c.Add(_result);
        Add(c);
        Add(new BootTimeCard());
    }

    string Set(bool enabled)
    {
        var sel = _list.SelectedItems.Cast<ListViewItem>().Select(i => (StartupEntry)i.Tag).ToList();
        if (sel.Count == 0) return "항목을 먼저 선택하세요";
        int ok = sel.Count(e => H.Startup.SetEnabled(e, enabled));
        Load();
        return $"{ok}개 {(enabled ? "사용" : "사용 안 함")}" + (ok < sel.Count ? $" · {sel.Count - ok}개는 관리자 권한 필요" : "");
    }

    void OpenLocation()
    {
        if (_list.SelectedItems.Count == 0) return;
        var cmd = ((StartupEntry)_list.SelectedItems[0].Tag).Command;
        var path = cmd.StartsWith("\"") ? cmd.Split('"')[1] : cmd.Split(" -")[0].Split(" /")[0].Trim();
        Shell.OpenFolder(Environment.ExpandEnvironmentVariables(path));
    }

    void Load()
    {
        _entries = H.Startup.List();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var e in _entries.OrderBy(e => !e.Enabled).ThenBy(e => e.Name))
        {
            var it = new ListViewItem(new[] { e.Name, e.Enabled ? "사용" : "사용 안 함", e.Location, e.Command }) { Tag = e, ToolTipText = e.Command };
            it.SubItems[1].ForeColor = e.Enabled ? Theme.Good : Theme.Sub;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
    }

    public override void OnShow() => Load();
}
