using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>인터넷 속도 (묶음 첫 화면): 지금 인터넷 · 한 번에 최적화 · 속도 측정 + 그래프 · 끊김 감시</summary>
public sealed class InternetPage : Page
{
    readonly Label _info = Theme.Lbl("", Theme.Base, Theme.Text);
    readonly Label _speed = Theme.Lbl("", Theme.F(14f, FontStyle.Bold), Theme.Text);
    readonly Label _speedNote = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly SpeedChart _chart = new();
    readonly DarkList _speedLog = new(("측정 시각", 120), ("내려받기", 90), ("올리기", 80), ("핑", 70), ("공유기", 70), ("연결", 90), ("신호", 60), ("이름", 150)) { Height = Theme.S(160) };
    readonly Label _watchStat = Theme.Lbl("", Theme.Base, Theme.Text);
    readonly Label _watchVerdict = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly TextBox _watchLog = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = Theme.S(120),
        BackColor = Theme.Panel, ForeColor = Theme.Sub, BorderStyle = BorderStyle.None, Font = Theme.Mono
    };
    readonly ComboBox _watchMin = Theme.Combo(new[] { "5분", "15분", "30분", "1시간", "3시간" }, 90);
    readonly LogCard _log = new("인터넷속도");
    FlatBtn _speedBtn, _watchBtn;
    bool _speedBusy;
    DateTime _lastWatchUi;

    public InternetPage(AppHost h) : base(h, "인터넷 속도",
        "인터넷이 느릴 때 여기서 시작하세요: 속도를 재고, 와이파이·인터넷 설정을 한 번에 점검·고친 뒤 다시 재서 비교합니다. 자세한 것은 아래 '와이파이 최적화'·'인터넷 최적화' 메뉴에 있습니다.")
    {
        Add(AdminHint("와이파이·인터넷 설정 바꾸기"));

        var now = new Card("지금 인터넷", null);
        now.Add(_info);
        now.Add(Theme.Row(Theme.Btn("새로 고침", (_, _) => ShowLink(), false, ""),
            Theme.Btn("와이파이 최적화", (_, _) => H.Navigate("wifi"), false, ""),
            Theme.Btn("인터넷 최적화", (_, _) => H.Navigate("netopt"), false, "")));
        Add(now);

        // ---- 속도 측정 ----
        var sp = new Card("속도 측정", "고치기 전에 한 번, 고친 뒤에 한 번 재서 비교해 보세요. 약 25초, 데이터 100~300MB 정도를 씁니다 (휴대폰 테더링이면 주의).");
        _speedBtn = Theme.Btn("속도 측정", null, true, "");
        _speedBtn.Tip = "공유기·인터넷까지 핑, 내려받기·올리기 속도를 잽니다 (Cloudflare 측정 서버).";
        _speedBtn.Click += async (_, _) => await Speed();
        sp.Add(Theme.Row(_speedBtn, Theme.Btn("기록 지우기", (_, _) => { St.WifiSpeedLog.Clear(); H.Save(); FillSpeedLog(); }, false, "")));
        sp.Add(_speed);
        sp.Add(_speedNote);
        sp.Add(_chart);
        sp.Add(_speedLog);
        Add(sp);

        // ---- 한 번에 ----
        var all = new Card("한 번에 점검하고 고치기 (와이파이 + 인터넷)", null);
        var panel = new FindingsPanel(H, "전체 점검 시작", "인터넷 전체 점검",
            "버튼 하나로 와이파이(연결돼 있으면)와 인터넷 설정을 모두 검사합니다 (30초~1분). 찾은 것만 체크 목록으로 나옵니다.",
            ScanAllAsync, _log.Write);
        panel.Done += ShowLink;
        all.Add(panel);
        all.Add(Theme.Note("어댑터 설정을 바꾸면 인터넷이 2~5초 끊겼다가 다시 연결됩니다. 바꾼 설정은 모두 기록되고 '원래대로 되돌리기'로 처음 값으로 돌아갑니다. 공유기 위치·채널처럼 PC 에서 바꿀 수 없는 것은 방법을 알려줍니다."));
        Add(all);

        // ---- 끊김 감시 ----
        var wc = new Card("끊김 감시", "인터넷이 가끔 끊기거나 게임 중 렉이 걸릴 때 켜 두세요. 2초마다 공유기와 인터넷에 신호를 보내서, 끊긴 횟수와 지연이 튄 횟수를 세고 문제가 와이파이·공유기 쪽인지 통신사 쪽인지 알려줍니다. 다른 화면으로 가도 계속 잽니다.");
        _watchMin.SelectedIndex = 2;
        _watchBtn = Theme.Btn("감시 시작", null, true, "");
        _watchBtn.Click += (_, _) => ToggleWatch();
        wc.Add(Theme.Row(Theme.Caption("감시 시간", 80), _watchMin, _watchBtn,
            Theme.Btn("기록 복사", (_, _) => { try { Clipboard.SetText(WatchReport()); } catch { } }, false, "")));
        wc.Add(_watchStat);
        wc.Add(_watchVerdict);
        wc.Add(_watchLog);
        Add(wc);
        Add(_log);

        H.NetWatch.Changed += OnWatch;
        Disposed += (_, _) => H.NetWatch.Changed -= OnWatch;
        FillSpeedLog();
        UpdateWatch();
    }

    async Task<(List<HealthFinding>, List<string>)> ScanAllAsync(Action<string> log, CancellationToken ct)
    {
        var found = new List<HealthFinding>();
        var ok = new List<string>();
        var w = WlanApi.Current();
        if (w != null && (w.Connected || w.NoPermission))
        {
            found.AddRange(await H.Wifi.ScanAsync(log, ct));
            ok.AddRange(H.Wifi.Ok);
        }
        found.AddRange((await H.NetOpt.ScanAsync(log, ct)).Where(f => !found.Any(x => x.Id == f.Id)));
        ok.AddRange(H.NetOpt.Ok.Where(o => !ok.Contains(o)));
        return (found.OrderByDescending(x => x.Sev).ThenBy(x => x.Fix == null).ToList(), ok);
    }

    public override void OnShow() => ShowLink();

    void ShowLink()
    {
        var l = NetOptService.Active();
        if (l == null) { _info.Text = "인터넷에 연결되어 있지 않습니다. 랜선·와이파이를 확인하세요."; _info.ForeColor = Theme.Warn; Relayout(); return; }
        _info.ForeColor = Theme.Text;
        var s = $"{l.Kind}  ·  {l.Desc}\n";
        if (l.Wifi && WlanApi.Current() is { Connected: true, NoPermission: false } w)
            s += $"와이파이 '{w.Ssid}'  ·  신호 {w.Signal}%  ·  {w.Band} 채널 {w.Channel}  ·  {w.Standard}  ·  무선 연결 {Math.Max(w.RxMbps, w.TxMbps)} Mbps\n";
        else s += $"연결 속도 {(l.SpeedBps >= 1_000_000_000 ? $"{l.SpeedBps / 1e9:0.#} Gbps" : $"{l.SpeedBps / 1_000_000} Mbps")}\n";
        var last = St.WifiSpeedLog.FirstOrDefault();
        s += last == null ? "아직 속도를 잰 적이 없습니다." : $"마지막 측정 ({last.When:M'/'d HH:mm}): 내려받기 {last.Down:0.0} · 올리기 {Math.Max(0, last.Up):0.0} Mbps · 핑 {(last.PingNet < 0 ? "-" : last.PingNet.ToString("0"))}ms";
        if (St.WifiChanges.Count > 0) s += $"\nPC Care 가 바꾼 인터넷 설정 {St.WifiChanges.Count}개 (되돌리기 가능)";
        _info.Text = s;
        Relayout();
    }

    // ------------------------------------------------------------ 속도

    async Task Speed()
    {
        if (_speedBusy) return;
        _speedBusy = true;
        _speedBtn.Enabled = false;
        _speed.Text = "측정 중… (약 25초)"; _speed.ForeColor = Theme.Accent; _speedNote.Text = ""; Relayout();
        using var task = H.BeginTask("인터넷 속도 측정");
        try
        {
            var r = await H.Wifi.SpeedTestAsync(_log.Write, CancellationToken.None);
            _speed.ForeColor = Theme.Text;
            _speed.Text = $"내려받기 {r.Down:0.0} Mbps   ·   올리기 {(r.Up < 0 ? "-" : r.Up.ToString("0.0"))} Mbps   ·   핑 {(r.PingNet < 0 ? "-" : r.PingNet.ToString("0"))} ms";
            _speedNote.Text = Explain(r);
            task.Result = $"↓{r.Down:0} ↑{Math.Max(0, r.Up):0} Mbps";
            FillSpeedLog();
            ShowLink();
        }
        catch (Exception ex) { _speed.Text = "측정 실패: " + ex.Message; _speed.ForeColor = Theme.Bad; }
        finally { _speedBusy = false; _speedBtn.Enabled = true; Relayout(); }
    }

    string Explain(SpeedRecord r)
    {
        var s = new List<string>();
        if (r.PingGw >= 0) s.Add($"공유기까지 {r.PingGw:0}ms" + (r.PingGw > 20 ? " (PC↔공유기 구간이 느림: 와이파이 신호·혼잡 확인)" : " (좋음)"));
        if (r.Jitter >= 0) s.Add($"흔들림 {r.Jitter:0}ms" + (r.Jitter > 20 ? " (게임·통화가 끊길 수 있음)" : ""));
        if (r.Loss > 0) s.Add($"손실 {r.Loss:0}%");
        if (r.Link > 0)
        {
            bool on24 = r.Band == "2.4GHz";
            // 2.4GHz 는 연결 속도(숫자)는 높게 나와도 주변 와이파이·전자레인지·USB 3.0 포트 잡음과 겹쳐 실제 속도가 훨씬 낮음.
            // 그래서 2.4GHz 일 때 '회선이 병목'이라고 하지 않음 (예전엔 그렇게 잘못 안내했음)
            string why = r.Down >= r.Link * 0.25 ? "" :
                on24 ? " → 2.4GHz 는 주변 와이파이와 겹쳐 실제 속도가 연결 속도보다 훨씬 낮습니다. 같은 공유기의 5GHz(또는 6GHz) 이름으로 연결하세요" :
                       " → 와이파이보다 회선·공유기·다른 기기 사용량이 병목일 가능성";
            s.Add($"무선 연결 속도 {r.Link} Mbps 중 {Math.Min(100, r.Down * 100 / r.Link):0}% 사용" + why);
            if (on24 && r.Up > r.Down * 1.8)
                s.Add("올리기는 빠른데 내려받기만 느림 → PC 쪽에서 받는 신호가 잡음에 묻힘: USB 무선랜은 받침대·연장선으로 본체와 USB 3.0 포트(파란 포트)에서 떨어뜨려 책상 위 높은 곳에 두세요");
        }
        var prev = St.WifiSpeedLog.Skip(1).FirstOrDefault();
        if (prev != null && prev.Down > 0) s.Add($"지난번({prev.When:M'/'d HH:mm}) {prev.Down:0.0} Mbps 보다 {(r.Down >= prev.Down ? "+" : "")}{(r.Down - prev.Down) * 100 / prev.Down:0}%");
        return string.Join("  ·  ", s);
    }

    void FillSpeedLog()
    {
        _chart.SetData(St.WifiSpeedLog);
        _speedLog.BeginUpdate(); _speedLog.Items.Clear();
        foreach (var r in St.WifiSpeedLog)
            _speedLog.Items.Add(new ListViewItem(new[]
            {
                r.When.ToString("M'/'d HH:mm"), $"{r.Down:0.0}", r.Up < 0 ? "-" : $"{r.Up:0.0}", r.PingNet < 0 ? "-" : $"{r.PingNet:0}ms",
                r.PingGw < 0 ? "-" : $"{r.PingGw:0}ms", string.IsNullOrEmpty(r.Band) ? "유선" : r.Band, r.Signal > 0 ? $"{r.Signal}%" : "-", r.Ssid
            }));
        _speedLog.EndUpdate();
        Relayout();
    }

    // ------------------------------------------------------------ 끊김 감시

    void ToggleWatch()
    {
        var w = H.NetWatch;
        if (w.Running) { w.Stop(); UpdateWatch(); return; }
        int min = _watchMin.SelectedIndex switch { 0 => 5, 1 => 15, 2 => 30, 3 => 60, _ => 180 };
        w.Start(min);
        Core.Log.Act($"끊김 감시 시작 ({min}분)");
        UpdateWatch();
    }

    void OnWatch()
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (H.NetWatch.Running && (DateTime.Now - _lastWatchUi).TotalMilliseconds < 1500) return; // 너무 자주 그리지 않게
        _lastWatchUi = DateTime.Now;
        BeginInvoke(new Action(UpdateWatch));
    }

    void UpdateWatch()
    {
        var w = H.NetWatch;
        _watchBtn.Text = w.Running ? "감시 멈추기" : "감시 시작";
        _watchBtn.Invalidate();
        if (w.Samples == 0 && !w.Running) { _watchStat.Text = "감시 기록이 없습니다."; _watchVerdict.Text = ""; Relayout(); return; }
        var left = w.Until - DateTime.Now;
        _watchStat.Text = (w.Running ? $"감시 중 · 남은 시간 {Math.Max(0, (int)left.TotalMinutes)}분 {Math.Max(0, left.Seconds)}초" : $"감시 끝 ({w.Started:HH:mm} ~)") +
            $"\n공유기: 끊김 {w.GwDrops}번 · 응답 없음 {w.GwFail}번 · 평균 {(w.GwAvg < 0 ? "-" : w.GwAvg.ToString("0"))}ms" +
            $"\n인터넷: 끊김 {w.NetDrops}번 · 응답 없음 {w.NetFail}번 · 평균 {(w.NetAvg < 0 ? "-" : w.NetAvg.ToString("0"))}ms · 최대 {w.NetMax:0}ms · 지연 튐 {w.Spikes}번  (측정 {w.Samples}번)";
        _watchVerdict.Text = "→ " + w.Verdict();
        _watchVerdict.ForeColor = w.GwDrops + w.NetDrops > 0 ? Theme.Warn : Theme.Good;
        lock (w.Events) _watchLog.Text = string.Join("\r\n", w.Events);
        Relayout();
    }

    string WatchReport()
    {
        var w = H.NetWatch;
        lock (w.Events) return $"{_watchStat.Text}\n{_watchVerdict.Text}\n\n{string.Join("\n", w.Events)}";
    }
}
