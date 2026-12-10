using Microsoft.Win32;
using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>그래픽카드 최적화: 점검 → 체크해서 고치기(추천은 미리 체크) → 원래대로. 게임별 그래픽카드 지정</summary>
public sealed class GpuPage : Page
{
    readonly Label _now = Theme.Lbl("", Theme.Big, Theme.Text);
    readonly Label _nowSub = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly DarkList _games = new(("게임", 220), ("그래픽카드", 120), ("경로", 520)) { Height = Theme.S(200) };
    readonly Label _gameRes = Theme.Lbl("", Theme.Base, Theme.Sub);
    const string PrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    public GpuPage(AppHost h) : base(h, "그래픽카드 최적화",
        "그래픽카드를 최대한 쓰도록 Windows 쪽 설정을 점검하고 고칩니다. '점검 시작' → 추천 항목은 미리 체크되어 있으니 확인하고 '모두 고치기' 또는 골라서 '선택한 항목 고치기'. 바꾼 것은 모두 기록해 두고 '원래대로 되돌리기'로 되돌립니다.")
    {
        Add(AdminHint("GPU 하드웨어 예약 켜기"));
        var nc = new Card("지금 그래픽카드", null);
        nc.Add(_now); nc.Add(_nowSub);
        Add(nc);

        var c = new Card("점검하고 고치기", null);
        var panel = new FindingsPanel(H, "그래픽카드 점검 시작", "그래픽카드 최적화",
            "GPU 하드웨어 예약, 창 모드 게임 최적화·가변 주사율, 게임별 고성능 그래픽카드, PCI Express 절전, Windows 게임 모드·백그라운드 녹화, 드라이버, 모니터 주사율을 봅니다 (약 10초).",
            async (log, ct) => await H.Gpu.ScanAsync(log, ct), null);
        panel.AfterFixHint = "게임은 다시 켜야 바뀐 설정이 적용됩니다. GPU 예약은 PC 를 다시 시작해야 적용됩니다.";
        panel.RescanAfterFix = true;
        panel.UseRestore("그래픽카드", () => St.GpuChanges.Select(x => x.Title).ToList(), log => H.Gpu.RestoreAllAsync(log));
        panel.Done += () => { FillGames(); ShowNow(); };
        c.Add(panel);
        var auto = new Toggle("게임이 감지되면 그 게임을 '고성능 그래픽카드'로 자동 지정 (다음 실행부터)", St.GpuAutoPrefGames);
        auto.CheckedChanged += (_, _) => { St.GpuAutoPrefGames = auto.Checked; H.Save(); };
        Help.Attach(auto, "게임 부스트가 게임을 알아채면, 그 게임 exe 를 Windows 그래픽 설정에 '고성능'으로 넣습니다. 노트북(내장+외장 그래픽)에서 특히 효과가 큽니다. 되돌리기에 포함됩니다.");
        c.Add(auto);
        Add(c);

        var gc = new Card("게임별 그래픽카드", "Windows 설정 > 시스템 > 디스플레이 > 그래픽과 같습니다. 게임을 골라 '고성능으로'를 누르면 다음 실행부터 외장 그래픽카드로 돕니다. ('바로 가기'에 넣은 게임과 게임 부스트가 알아챈 게임이 보입니다)");
        gc.Add(_games);
        gc.Add(Theme.Row(
            Theme.Btn("고른 게임: 고성능으로", (_, _) => SetPref(2), true, ""),
            Theme.Btn("고른 게임: Windows 에 맡기기", (_, _) => SetPref(-1), false, ""),
            Theme.Btn("exe 골라서 추가", (_, _) =>
            {
                using var od = new OpenFileDialog { Filter = "실행 파일|*.exe" };
                if (od.ShowDialog(Owner) != DialogResult.OK) return;
                _gameRes.Text = H.Gpu.EnsureHighPerf(od.FileName) ? $"{Path.GetFileName(od.FileName)} 을(를) 고성능으로 지정했습니다" : "이미 고성능입니다";
                FillGames();
            }, false, ""),
            Theme.Btn("Windows 그래픽 설정 열기", (_, _) => Shell.Open("ms-settings:display-advancedgraphics"), false, "")));
        gc.Add(_gameRes);
        Add(gc);
        FillGames(); ShowNow();
    }

    public override void OnShow() { FillGames(); ShowNow(); }
    public override void OnTick() => ShowNow();

    void ShowNow()
    {
        var g = LowImpact.Gpu();
        var list = H.Gpu.Gpus;
        if (g is var (t, l, mu, mt) && (t != null || l != null))
        {
            _now.Text = $"{(LowImpact.GpuName.Length > 0 ? LowImpact.GpuName : "그래픽카드")}{(t != null ? $" · {t}°C" : "")}{(l != null ? $" · 사용률 {l}%" : "")}{(mu != null && mt != null ? $" · 메모리 {mu / 1024.0:0.0}/{mt / 1024.0:0}GB" : "")}";
            _now.ForeColor = t >= St.WatchGpuHot ? Theme.Bad : Theme.Text;
            if (t == null) _now.Text += " (이 그래픽카드는 온도를 Windows 에 알려 주지 않음)";
        }
        else _now.Text = list.Count > 0 ? string.Join("  ·  ", list.Select(x => x.Name)) : "'그래픽카드 점검 시작'을 누르면 그래픽카드 정보를 읽습니다";
        _nowSub.Text = list.Count == 0 ? "" : (H.Gpu.Hybrid ? "내장 그래픽 + 외장 그래픽카드가 함께 있는 PC 입니다 (게임은 외장으로 돌아야 빠름) · " : "") +
                       string.Join(" · ", list.Select(x => $"{x.Name} 드라이버 {x.Driver}{(x.DriverDate is DateTime d ? $" ({d:yyyy-MM-dd})" : "")}"));
        Relayout();
    }

    void FillGames()
    {
        _games.BeginUpdate(); _games.Items.Clear();
        using var k = Registry.CurrentUser.OpenSubKey(PrefKey);
        var paths = H.Gpu.GamePaths();
        // Windows 그래픽 설정에 이미 들어 있는 것도 보여 줌
        if (k != null) foreach (var n in k.GetValueNames().Where(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) if (!paths.Contains(n, StringComparer.OrdinalIgnoreCase)) paths.Add(n);
        foreach (var p in paths.OrderBy(Path.GetFileName))
        {
            var v = k?.GetValue(p) as string ?? "";
            var pref = v.Contains("GpuPreference=2;") ? "고성능" : v.Contains("GpuPreference=1;") ? "절전" : "Windows 가 정함";
            var it = new ListViewItem(new[] { Path.GetFileNameWithoutExtension(p), pref, p }) { Tag = p };
            it.ForeColor = pref == "고성능" ? Theme.Good : pref == "절전" ? Theme.Warn : Theme.Text;
            _games.Items.Add(it);
        }
        _games.EndUpdate();
        Relayout();
    }

    void SetPref(int mode)
    {
        var sel = _games.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList();
        if (sel.Count == 0) { _gameRes.Text = "목록에서 게임을 고르세요 (Ctrl·Shift 로 여러 개)"; Relayout(); return; }
        int n = 0;
        if (mode == 2) n = sel.Count(H.Gpu.EnsureHighPerf);
        else
        {
            using var k = Registry.CurrentUser.OpenSubKey(PrefKey, true);
            foreach (var p in sel) { if (k?.GetValue(p) != null) { k.DeleteValue(p, false); n++; } }
        }
        _gameRes.Text = mode == 2 ? $"{n}개를 고성능 그래픽카드로 지정했습니다 (게임을 다시 켜면 적용)" : $"{n}개를 Windows 에 맡겼습니다";
        FillGames();
    }
}
