using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>PC 사양·상태 검사 + 사양에 맞게 설정</summary>
public sealed class SpecPage : Page
{
    readonly Label _status = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly Label _tier = Theme.Lbl("", Theme.Title);
    readonly Label _reasons = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly DarkList _hw = new(("항목", 150), ("내용", 420)) { Height = Theme.S(330) };
    readonly DarkList _mon = new(("모니터", 200), ("해상도", 140), ("주사율", 90), ("배율", 80)) { Height = Theme.S(120) };
    readonly FlatBtn _scan, _apply;

    public SpecPage(AppHost h) : base(h, "PC 사양·상태", "이 PC 의 부품과 지금 상태를 검사해서 사양에 맞는 설정을 추천합니다.")
    {
        var top = new Card();
        _scan = Theme.Btn("사양 검사 시작", null, true, "");
        _apply = Theme.Btn("사양에 맞게 설정", null, false, "");
        _apply.Enabled = false;
        _scan.Click += async (_, _) => await ScanAsync();
        _apply.Click += (_, _) => ApplyFor(H.Spec.Last);
        top.Add(_tier);
        top.Add(_reasons);
        top.Add(Theme.Row(_scan, _apply));
        top.Add(_status);
        Add(top);

        var hw = new Card("부품 정보", null);
        hw.Add(_hw);
        Add(hw);

        var mon = new Card("모니터", "위젯과 메인 창을 띄울 모니터는 '설정 > 화면 위치'에서 고릅니다.");
        mon.Add(_mon);
        mon.Add(Theme.Row(Theme.Btn("화면 위치 설정으로", (_, _) => H.Navigate("settings"), false, "")));
        Add(mon);
        if (BatteryTool.HasBattery) Add(new BatteryCard());
    }

    public override void OnShow()
    {
        // 저장된 검사 결과가 있으면 껐다 켜도 그대로 보여 줌 ('사양 다시 검사'를 누를 때만 바뀜)
        var last = H.Spec.Last;
        if (last != null) Show(last, H.Spec.ScannedAt);
        else
        {
            _tier.Text = "아직 검사하지 않았습니다";
            _reasons.Text = "검사는 10초 정도 걸립니다. 결과는 이 PC 안에만 저장됩니다.";
            _scan.Text = "사양 검사 시작"; _scan.Invalidate();
        }
        Relayout();
    }

    public async Task ScanAsync(bool offerApply = true)
    {
        _scan.Enabled = false; _apply.Enabled = false;
        using var task = H.BeginTask("사양 검사");
        try
        {
            var spec = await H.Spec.ScanAsync(s => BeginInvoke(new Action(() => { _status.Text = s; Relayout(); })));
            Show(spec, H.Spec.ScannedAt);
            task.Result = $"이 PC 는 {spec.TierName}";
            task.Dispose();
            if (offerApply) ApplyFor(spec);
        }
        catch (Exception ex) { _status.Text = "검사 실패: " + ex.Message; Log.Error("사양 검사", ex); }
        finally { _scan.Enabled = true; Relayout(); }
    }

    void ApplyFor(PcSpec spec)
    {
        if (spec == null) return;
        var changes = H.Spec.Recommend(spec);
        using var d = new SpecApplyDialog(spec, changes, St.SpecSkipped.ToHashSet());
        if (d.ShowDialog(Owner) == DialogResult.OK)
        {
            // 체크를 뺀 항목은 기억 (이번에 안 나온 항목의 예전 선택도 그대로 둠 → 부품을 바꿔 다시 검사해도 유지)
            var shown = d.ShownTitles.ToHashSet();
            St.SpecSkipped = St.SpecSkipped.Where(t => !shown.Contains(t)).Concat(d.UncheckedTitles).Distinct().ToList();
            H.Save();
            int n = H.Spec.ApplyChanges(d.Chosen);
            _status.Text = $"{n}개 설정을 이 PC 사양에 맞게 바꿨습니다.";
            _status.ForeColor = Theme.Good;
            Relayout();
        }
    }

    void Show(PcSpec s, DateTime scannedAt)
    {
        _scan.Text = "사양 다시 검사"; _scan.Invalidate();
        _apply.Enabled = true;
        _tier.Text = $"이 PC 는 {s.TierName} 입니다";
        _tier.ForeColor = s.Tier == "high" ? Theme.Good : s.Tier == "low" ? Theme.Warn : Theme.Accent;
        _reasons.Text = string.Join("\n", s.TierReasons.Select(r => "• " + r));

        _hw.Items.Clear();
        void R(string k, string v, Color? c = null)
        {
            var it = new ListViewItem(new[] { k, v });
            if (c != null) it.SubItems[1].ForeColor = c.Value;
            _hw.Items.Add(it);
        }
        R("운영체제", s.Os);
        R("제조사/모델", string.IsNullOrWhiteSpace(s.Board) ? "-" : s.Board);
        R("종류", s.IsLaptop ? $"노트북{(s.BatteryPercent >= 0 ? $" (배터리 {s.BatteryPercent}%)" : "")}" : "데스크탑");
        R("CPU", $"{s.Cpu} · {s.Cores}코어 {s.Threads}스레드" + (s.CpuMhz > 0 ? $" · {s.CpuMhz / 1000.0:0.0}GHz" : ""));
        R("메모리", $"{SysInfo.Gb(s.RamBytes)}" + (s.RamMhz > 0 ? $" · {s.RamMhz}MHz" : "") + $" · 지금 {s.MemLoad}% 사용", Theme.Level(s.MemLoad));
        foreach (var g in s.Gpus)
            R("그래픽", $"{g.Name}" + (g.VramBytes > 0 ? $" · {SysInfo.Gb(g.VramBytes)}" : "") + (g.Driver.Length > 0 ? $" · 드라이버 {g.Driver}" : ""));
        foreach (var d in s.Disks)
            R("디스크", $"{d.Name} · {d.Media} {d.Bus} · {SysInfo.Gb(d.Size)} · 건강: {d.Health}",
                d.Health.Equals("Healthy", StringComparison.OrdinalIgnoreCase) ? null : Theme.Bad);
        R("시스템 드라이브", $"{SysInfo.SystemDrive} 여유 {s.SysFreePercent:0}% · {(s.SystemOnSsd ? "SSD" : "HDD")}", s.SysFreePercent < 15 ? Theme.Warn : null);
        R("켜둔 시간", $"{(int)s.Uptime.TotalDays}일 {s.Uptime.Hours}시간", s.Uptime.TotalDays >= 7 ? Theme.Warn : null);
        _hw.Height = Theme.S(34 + _hw.Items.Count * 24);

        _mon.Items.Clear();
        var screens = Screen.AllScreens;
        for (int i = 0; i < s.Monitors.Count; i++)
        {
            var m = s.Monitors[i];
            _mon.Items.Add(new ListViewItem(new[] { $"모니터 {i + 1}{(m.Primary ? " (주)" : "")}", $"{m.Width}×{m.Height}", $"{m.Hz}Hz", $"{m.ScalePercent}%" }));
        }
        _mon.Height = Theme.S(40 + _mon.Items.Count * 24);
        _status.Text = $"검사한 시각: {(scannedAt == default ? "-" : scannedAt.ToString("yyyy-MM-dd HH:mm"))}  ·  '사양 다시 검사'를 누르기 전까지 이 내용을 그대로 보여 줍니다 (메모리 사용률·켜둔 시간은 검사 당시 값). 검사 결과는 이 PC 안에만 저장되고 밖으로 보내지 않습니다.";
        _status.ForeColor = Theme.Sub;
        Relayout();
    }
}
