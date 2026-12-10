using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

public sealed class DashboardPage : Page
{
    readonly Gauge _cpu = new() { Label = "CPU" }, _mem = new() { Label = "메모리" }, _disk = new() { Label = "디스크" };
    readonly Label _features = Theme.Lbl("");
    readonly Label _recent = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly Label _result;
    readonly Label _spec = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly FlowLayoutPanel _quick;
    readonly Dictionary<string, Meter> _perf = new();
    readonly TableLayoutPanel _perfGrid;

    public DashboardPage(AppHost h) : base(h, "홈", null)
    {
        // 사양 요약
        Add(_spec);

        // 게이지 3개
        var gauges = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Height = Theme.S(190), BackColor = Theme.Bg };
        for (int i = 0; i < 3; i++) gauges.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
        foreach (var g in new[] { _cpu, _mem, _disk })
        {
            g.Height = Theme.S(150);
            g.Margin = new Padding(Theme.S(4));
            var holder = new Card { Dock = DockStyle.Fill, Margin = new Padding(Theme.S(4)) };
            holder.Add(g);
            gauges.Controls.Add(holder);
        }
        Add(gauges);

        // 성능 한눈에 (위젯에 고를 수 있는 항목 모두)
        var perf = new Card("성능 한눈에", "위젯에도 보이게 하려면 '화면 꾸미기 > 위젯'이나 위젯 오른쪽 클릭에서 항목을 켜세요. 온도는 'PC 건강 지킴이'에서 자세히 봅니다.");
        _perfGrid = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, BackColor = Theme.Card, Dock = DockStyle.Top };
        for (int i = 0; i < 3; i++) _perfGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
        foreach (var pm in PerfMetrics.All.Where(x => x.Key is not ("cpu" or "mem" or "disk")))
        {
            var m = new Meter { Label = pm.Name, Height = Theme.S(44), Dock = DockStyle.Fill, Margin = new Padding(Theme.S(6), Theme.S(2), Theme.S(10), Theme.S(4)), BackColor = Theme.Card };
            Help.Attach(m, pm.Desc);
            _perf[pm.Key] = m;
            _perfGrid.Controls.Add(m);
        }
        perf.Add(_perfGrid);
        perf.Add(Theme.Row(Theme.Btn("PC 건강 지킴이", (_, _) => H.Navigate("pcwatch"), false, "\uE9D9"),
            Theme.Btn("위젯 항목 고르기", (_, _) => H.Navigate("appearance"), false, "\uE771")));
        Add(perf);

        // 원클릭
        var one = new Card("원클릭 최적화", "메모리 정리 + 쓸모없는 파일 정리 + 권장 설정 + 광고 차단을 한 번에 합니다. 잠근 설정은 건드리지 않습니다.");
        var btn = Theme.Btn("지금 최적화", null, true, "");
        btn.Height = Theme.S(40);
        _result = Result();
        btn.Click += (_, _) => Run(btn, () => H.OneClickAsync(), _result);
        one.Add(Theme.Row(btn, Theme.Btn("느려짐 원인 찾기", (_, _) => H.Navigate("diagnose"), false, ""),
            Theme.Btn("사양 검사", (_, _) => H.Navigate("spec"), false, "")));
        one.Add(_result);
        Add(one);

        // 실행 중인 기능
        var feat = new Card("실행 중인 기능", null);
        feat.Add(_features);
        Add(feat);

        // 바로 실행
        var quick = new Card("바로 실행", "위젯에 보일 버튼은 설정에서 고를 수 있습니다.");
        _quick = Theme.Row();
        quick.Add(_quick);
        Add(quick);

        // 최근 작업
        var rec = new Card("최근 작업", null);
        rec.Add(_recent);
        Add(rec);

        Log.Activity += _ => { if (IsHandleCreated) BeginInvoke(new Action(UpdateRecent)); };
    }

    void BuildQuick()
    {
        _quick.Controls.Clear();
        foreach (var a in H.Features.Actions.Values)
        {
            var act = a;
            var b = Theme.Btn(a.Title, null, false, a.Glyph);
            b.Margin = new Padding(0, 0, Theme.S(8), Theme.S(8));
            b.Tip = act.TipOf();
            b.Click += (_, _) => Run(b, () => H.RunAction(act), _result);
            _quick.Controls.Add(b);
        }
    }

    public override void OnShow()
    {
        H.Watch.ShownSomewhere = true; // 홈을 보는 동안 온도·그래픽카드를 15초마다
        BuildQuick();
        _spec.Text = string.IsNullOrEmpty(St.SpecSummary)
            ? $"{SysInfo.OsName} · {SysInfo.CpuName} · 사양 검사를 하면 PC 에 맞게 설정해 드립니다"
            : $"{SysInfo.OsName} · {St.SpecSummary}";
        UpdateRecent();
        OnTick();
        Relayout();
    }

    void UpdateRecent()
    {
        var r = Log.Recent.Take(8).ToArray();
        _recent.Text = r.Length == 0 ? "아직 기록이 없습니다" : string.Join("\n", r);
        Relayout();
    }

    public override void OnHide() { H.Watch.ShownSomewhere = PerfMetrics.AnyTempShown(H.S) && H.S.ShowWidget; }

    public override void OnTick()
    {
        var m = H.Monitor;
        _cpu.Set(m.Cpu, $"{SysInfo.CpuName.Split('@')[0].Trim()}");
        _mem.Set(m.MemLoad, $"{SysInfo.Gb(m.MemTotal - m.MemAvail)} / {SysInfo.Gb(m.MemTotal)}");
        _disk.Set(m.DiskUsedPercent, $"{SysInfo.SystemDrive} 남은 공간 {SysInfo.Gb(m.DiskFree)}");
        bool layout = false;
        foreach (var (key, meter) in _perf)
        {
            var r = PerfMetrics.Read(H, key);
            // 이 PC 에 없는 것은 숨김 (배터리 없는 데스크톱, 온도를 못 읽는 그래픽카드, 온도 센서 없는 PC)
            bool show = key switch
            {
                "battery" => r.Ok,
                "gputemp" => PcWatchService.HasGpu && (H.Watch.GpuTemp != null || H.Watch.TempAt == default),
                "gpu" => PcWatchService.HasGpu,
                "cputemp" => PcWatchService.HasCpuSensor != false,
                _ => true
            };
            if (meter.Visible != show) { meter.Visible = show; layout = true; }
            if (show) PerfMetrics.Apply(meter, key, r);
        }
        if (layout) Relayout();
        var lines = H.RunningFeatures().Select(f => $"{(f.on ? "●" : "○")}  {f.name}  —  {f.detail}");
        var text = string.Join("\n", lines);
        if (_features.Text != text) { _features.Text = text; Relayout(); }
    }
}
