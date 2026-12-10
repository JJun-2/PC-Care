using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>메모리 정리 + 자동 정리 설정 + 보호 프로그램</summary>
public sealed class MemoryPage : Page
{
    readonly Meter _meter = new() { Label = "메모리 사용" };
    readonly Label _result;
    readonly DarkList _procs = new(("프로그램", 220), ("메모리", 110), ("CPU", 80), ("보호", 80)) { Height = Theme.S(300) };
    readonly DarkList _protected = new(("보호할 프로그램 (메모리 정리·종료에서 제외)", 400)) { Height = Theme.S(160) };

    public MemoryPage(AppHost h) : base(h, "메모리 정리", "안 쓰는 메모리를 비워서 PC 를 가볍게 합니다. 지금 보고 있는 창과 게임, 보호 프로그램은 자동 정리에서 제외됩니다.")
    {
        Add(AdminHint("깊은 정리"));
        var c = new Card();
        c.Add(_meter);
        _result = Result();
        var quick = Theme.Btn("빠른 정리", null, true, "");
        var deep = Theme.Btn("깊은 정리 (대기 메모리까지)", null, false, "");
        quick.Click += (_, _) => Run(quick, () => H.Memory.CleanAsync(false), _result);
        deep.Click += (_, _) => Run(deep, () => H.Memory.CleanAsync(true), _result);
        c.Add(Theme.Row(quick, deep));
        c.Add(_result);
        c.Add(Theme.Note("마지막 정리: " + H.Memory.LastResult));
        Add(c);

        // 자동 정리
        var auto = new Card("자동 정리", "정해진 시간마다, 또는 메모리가 부족해지면 알아서 정리합니다.");
        var en = new Toggle("자동 정리 켜기", St.AutoCleanEnabled);
        en.CheckedChanged += (_, _) => { St.AutoCleanEnabled = en.Checked; H.Save(); H.RaiseStatus(); };
        var interval = Theme.Num(5, 1440, St.AutoCleanIntervalMin);
        interval.ValueChanged += (_, _) => { St.AutoCleanIntervalMin = (int)interval.Value; H.Save(); };
        var thr = Theme.Num(50, 98, St.RamThresholdPercent);
        thr.ValueChanged += (_, _) => { St.RamThresholdPercent = (int)thr.Value; H.Save(); };
        var notifyOnly = new Toggle("직접 정리하지 않고 알림만 보내기", St.NotifyOnly);
        notifyOnly.CheckedChanged += (_, _) => { St.NotifyOnly = notifyOnly.Checked; H.Save(); };
        auto.Add(en);
        auto.Add(Theme.Row(Theme.Caption("정리 주기(분)"), interval, Theme.Caption("   메모리 사용률이"), thr, Theme.Caption("% 넘으면 즉시")));
        auto.Add(notifyOnly);
        Add(auto);

        // 프로세스 목록
        var pc = new Card("메모리를 많이 쓰는 프로그램", "같은 이름의 프로그램은 합쳐서 보여줍니다.");
        pc.Add(_procs);
        var refresh = Theme.Btn("새로 고침", null, false, "");
        refresh.Click += async (_, _) => await LoadProcs();
        var protect = Theme.Btn("보호 목록에 추가", (_, _) =>
        {
            foreach (ListViewItem it in _procs.SelectedItems)
                if (!St.ProtectedProcesses.Contains(it.Text, StringComparer.OrdinalIgnoreCase)) St.ProtectedProcesses.Add(it.Text);
            H.Save(); LoadProtected(); _ = LoadProcs();
        }, false, "");
        var kill = Theme.Btn("선택한 프로그램 종료", null, false, "");
        var killRes = Result();
        kill.Click += (_, _) =>
        {
            var names = _procs.SelectedItems.Cast<ListViewItem>().Select(i => i.Text).ToList();
            if (names.Count == 0) return;
            if (!DarkDialog.Confirm(Owner, "프로그램 종료", $"{string.Join(", ", names)} 을(를) 종료할까요?\n저장하지 않은 내용은 사라질 수 있습니다.")) return;
            Run(kill, async () => { var r = string.Join("\n", names.Select(H.Memory.EndProcess)); await LoadProcs(); return r; }, killRes);
        };
        pc.Add(Theme.Row(refresh, protect, kill));
        pc.Add(killRes);
        Add(pc);

        // 보호 목록
        var prot = new Card("보호 프로그램", "여기 있는 프로그램은 메모리 정리와 종료 대상에서 항상 빠집니다. (내 설정 유지)");
        prot.Add(_protected);
        prot.Add(Theme.Row(
            Theme.Btn("직접 추가", (_, _) =>
            {
                var n = DarkDialog.Ask(Owner, "보호 프로그램 추가", "프로그램 이름 (예: chrome, Discord)");
                if (string.IsNullOrWhiteSpace(n)) return;
                n = Path.GetFileNameWithoutExtension(n);
                if (!St.ProtectedProcesses.Contains(n, StringComparer.OrdinalIgnoreCase)) St.ProtectedProcesses.Add(n);
                H.Save(); LoadProtected();
            }, false, ""),
            Theme.Btn("선택 삭제", (_, _) =>
            {
                foreach (ListViewItem it in _protected.SelectedItems) St.ProtectedProcesses.Remove(it.Text);
                H.Save(); LoadProtected();
            }, false, "")));
        Add(prot);
    }

    void LoadProtected()
    {
        _protected.Items.Clear();
        foreach (var p in St.ProtectedProcesses) _protected.Items.Add(p);
    }

    async Task LoadProcs()
    {
        var list = await MemoryService.TopProcessesAsync(800);
        _procs.BeginUpdate();
        _procs.Items.Clear();
        foreach (var p in list.OrderByDescending(p => p.MemBytes).Take(40))
        {
            bool prot = St.ProtectedProcesses.Contains(p.Name, StringComparer.OrdinalIgnoreCase);
            _procs.Items.Add(new ListViewItem(new[] { p.Name, SysInfo.Size(p.MemBytes), $"{p.CpuPercent:0.#}%", prot ? "보호" : "" }));
        }
        _procs.EndUpdate();
    }

    public override void OnShow()
    {
        LoadProtected();
        _ = LoadProcs();
        OnTick();
    }

    public override void OnTick()
    {
        var m = H.Monitor;
        _meter.Set(m.MemLoad, $"{m.MemLoad}%  ({SysInfo.Gb(m.MemTotal - m.MemAvail)} / {SysInfo.Gb(m.MemTotal)})");
    }
}
