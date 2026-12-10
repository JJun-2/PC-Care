using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>진행 기록 칸 (복사·저장·지우기). 여러 화면이 같이 씀</summary>
public sealed class LogCard : Card
{
    readonly TextBox _out = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = Theme.S(150),
        BackColor = Theme.Panel, ForeColor = Theme.Sub, BorderStyle = BorderStyle.None, Font = Theme.Mono
    };

    public LogCard(string fileName) : base("진행 기록", null)
    {
        Add(_out);
        Add(Theme.Row(
            Theme.Btn("결과 복사", (_, _) => { try { Clipboard.SetText(_out.Text.Length > 0 ? _out.Text : " "); } catch { } }, false, ""),
            Theme.Btn("결과 저장", (_, _) =>
            {
                using var sd = new SaveFileDialog { FileName = $"{fileName}_{DateTime.Now:yyyyMMdd_HHmm}.txt", Filter = "텍스트|*.txt" };
                if (sd.ShowDialog(FindForm()) == DialogResult.OK) File.WriteAllText(sd.FileName, _out.Text, System.Text.Encoding.UTF8);
            }, false, ""),
            Theme.Btn("지우기", (_, _) => _out.Clear(), false, "")));
    }

    public void Write(string s)
    {
        if (string.IsNullOrEmpty(s) || IsDisposed) return;
        if (InvokeRequired) { if (IsHandleCreated) BeginInvoke(new Action(() => Write(s))); return; }
        _out.AppendText(s.TrimEnd() + "\r\n");
    }
}

/// <summary>와이파이 최적화: 지금 연결 · 와이파이 점검/고치기 · 주변 와이파이·채널 · 빠른 도구</summary>
public sealed class WifiPage : Page
{
    readonly Label _info = Theme.Lbl("", Theme.Base, Theme.Text);
    readonly Meter _signal = new() { Label = "신호" };
    readonly DarkList _near = new(("와이파이 이름", 200), ("신호", 60), ("대역", 70), ("채널", 60), ("표준", 150), ("BSSID", 140)) { Height = Theme.S(220) };
    readonly Label _chan = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly Label _toolRes = Theme.Lbl("", Theme.Base, Theme.Good);
    readonly LogCard _log = new("와이파이점검");

    public WifiPage(AppHost h) : base(h, "와이파이 최적화",
        "PC 쪽에서 와이파이 속도를 깎는 설정을 찾아 고칩니다. 속도 측정·DNS 는 '인터넷 속도'와 '인터넷 최적화'에 있습니다.")
    {
        Add(AdminHint("무선 어댑터 설정 바꾸기"));

        var now = new Card("지금 연결", null);
        now.Add(_signal);
        now.Add(_info);
        now.Add(Theme.Row(Theme.Btn("새로 고침", (_, _) => ShowLink(), false, ""),
            Theme.Btn("속도 측정하러 가기", (_, _) => H.Navigate("internet"), false, "")));
        Add(now);

        var c = new Card("와이파이 점검하고 고치기", null);
        var panel = new FindingsPanel(H, "와이파이 점검 시작", "와이파이 점검",
            "'와이파이 점검 시작'을 누르면 신호·대역·채널 혼잡·어댑터 절전·송신 출력·5GHz 우선·무선 표준·드라이버를 검사합니다 (20~40초).",
            async (log, ct) => { var f = await H.Wifi.ScanAsync(log, ct); return (f, H.Wifi.Ok); }, _log.Write);
        panel.Done += () => { ShowLink(); FillNearby(); };
        c.Add(panel);
        c.Add(Theme.Note("어댑터 설정을 바꾸면 와이파이가 2~5초 끊겼다가 다시 연결됩니다. 바꾼 설정은 모두 기록해 두고 '원래대로 되돌리기'로 되돌릴 수 있습니다."));
        Add(c);

        var nb = new Card("주변 와이파이 · 채널", "주변 와이파이가 같은 채널을 많이 쓰면 서로 속도를 나눠 씁니다. 붐비면 공유기 채널을 바꾸는 게 효과가 큽니다.");
        nb.Add(Theme.Row(
            Btn("주변 와이파이 찾기", "근처 와이파이 목록과 채널 혼잡도를 봅니다", Nearby, ""),
            Btn("공유기 관리 화면 열기", "공유기 설정 화면(보통 192.168.0.1)을 브라우저로 엽니다. 채널은 여기서 바꿉니다", () =>
            {
                var gw = WifiService.Gateway();
                if (gw != null) Shell.Open("http://" + gw);
                _chan.Text = gw == null ? "공유기 주소를 찾지 못했습니다." : $"http://{gw} 를 열었습니다. 관리자 비밀번호는 공유기 바닥 스티커에 있는 경우가 많습니다.";
                Relayout();
            }, "")));
        nb.Add(_near);
        nb.Add(_chan);
        Add(nb);

        var tl = new Card("빠른 도구", "갑자기 느려지거나 끊길 때 차례로 해보세요.");
        tl.Add(Theme.Row(
            Btn("와이파이 다시 연결", "지금 와이파이를 끊었다가 바로 다시 연결합니다", async () => Tool(await H.Wifi.ReconnectAsync(_log.Write)), ""),
            Btn("어댑터 다시 시작", "무선 어댑터를 껐다 켭니다 (관리자)", async () => Tool(await H.Wifi.RestartAdapterAsync(_log.Write)), ""),
            Btn("인터넷 최적화로", "유선·DNS·TCP·프록시 점검 화면으로 갑니다", () => H.Navigate("netopt"), "")));
        tl.Add(_toolRes);
        Add(tl);
        Add(_log);
    }

    static FlatBtn Btn(string text, string tip, Action a, string glyph)
    {
        var b = Theme.Btn(text, (_, _) => a(), false, glyph);
        b.Tip = tip;
        return b;
    }

    public override void OnShow() => ShowLink();

    void Tool(string r) { _toolRes.Text = r; _toolRes.ForeColor = r.Contains("못") || r.Contains("필요") ? Theme.Warn : Theme.Good; _log.Write(r); ShowLink(); }

    void ShowLink()
    {
        var l = WlanApi.Current();
        if (l == null) { _info.Text = "무선(와이파이) 어댑터가 없습니다. 유선 연결이면 '인터넷 최적화'를 쓰세요."; _signal.Set(0, "-"); Relayout(); return; }
        if (l.NoPermission) { _info.Text = "와이파이에 연결되어 있지만, Windows 위치 권한이 꺼져 있어 이름·신호를 읽지 못합니다.\n설정 > 개인 정보 및 보안 > 위치 > '데스크톱 앱이 위치에 액세스하도록 허용'을 켜 주세요."; _signal.Set(0, "권한 필요"); Relayout(); return; }
        if (!l.Connected) { _info.Text = $"와이파이에 연결되어 있지 않습니다.\n어댑터: {l.Adapter}"; _signal.Set(0, "연결 안 됨"); Relayout(); return; }
        _signal.Set(l.Signal, $"{l.Signal}%  {(l.Signal >= 75 ? "좋음" : l.Signal >= 55 ? "보통" : l.Signal >= 40 ? "약함" : "매우 약함")}");
        _info.Text = $"와이파이: {l.Ssid}   ·   {l.Band} 채널 {l.Channel}   ·   {l.Standard}\n" +
                     $"무선 연결 속도: 받기 {l.RxMbps} Mbps / 보내기 {l.TxMbps} Mbps  (PC↔공유기 구간 최대치, 실제 인터넷 속도는 '인터넷 속도'의 속도 측정)\n" +
                     $"어댑터: {l.Adapter}" + (H.Wifi.Adapter?.DriverVersion is { Length: > 0 } v ? $"   ·   드라이버 {v}" + (H.Wifi.Adapter.DriverDate is DateTime d ? $" ({d:yyyy-MM-dd})" : "") : "");
        // 무선 어댑터가 여러 개면 모두 보여 줌 (어느 쪽으로 인터넷이 나가는지)
        var all = WlanApi.All();
        if (all.Count > 1)
        {
            _info.Text += $"\n\n무선 어댑터 {all.Count}개 — 위가 지금 인터넷이 나가는 어댑터입니다:";
            foreach (var o in all.Where(x => x.InterfaceGuid != l.InterfaceGuid))
                _info.Text += o.Connected ? $"\n· {o.Adapter}: '{o.Ssid}' {o.Band} {o.Standard}, 무선 {o.RxMbps} Mbps, 신호 {o.Signal}% (연결돼 있지만 예비)" : $"\n· {o.Adapter}: 연결 안 됨";
            if (all.Count(x => x.Connected) > 1) _info.Text += "\n두 어댑터가 함께 연결돼 있습니다. '와이파이 점검 시작'을 누르면 빠른 쪽을 먼저 쓰도록 고칠 수 있습니다.";
        }
        Relayout();
    }

    async void Nearby()
    {
        var l = WlanApi.Current();
        if (l == null) { _chan.Text = "와이파이 어댑터가 없습니다."; Relayout(); return; }
        _chan.Text = "찾는 중… (4초)"; Relayout();
        H.Wifi.Nearby = await WlanApi.ScanAsync(l.InterfaceGuid);
        FillNearby();
    }

    void FillNearby()
    {
        var list = H.Wifi.Nearby;
        var me = WlanApi.Current();
        _near.BeginUpdate(); _near.Items.Clear();
        foreach (var b in list.OrderByDescending(x => x.Quality))
            _near.Items.Add(new ListViewItem(new[] { b.Ssid.Length == 0 ? "(숨김)" : b.Ssid, $"{b.Quality}%", b.Band, b.Channel.ToString(), WlanApi.PhyName(b.PhyType), b.Bssid })
            { ForeColor = me != null && b.Bssid == me.Bssid ? Theme.Accent : Theme.Text });
        _near.EndUpdate();
        if (list.Count == 0) { _chan.Text = me?.NoPermission == true ? "위치 권한이 꺼져 있어 주변 와이파이를 볼 수 없습니다." : "주변 와이파이를 찾지 못했습니다. '주변 와이파이 찾기'를 눌러 보세요."; Relayout(); return; }
        int Crowd(int ch) => list.Count(b => b.Band == "2.4GHz" && Math.Abs(b.Channel - ch) <= 4 && b.Quality >= 25);
        var c24 = new[] { 1, 6, 11 }.Select(ch => (ch, n: Crowd(ch))).ToList();
        var best = c24.OrderBy(x => x.n).First();
        var five = list.Where(b => b.Band == "5GHz" && b.Quality >= 25).GroupBy(b => b.Channel).OrderByDescending(g => g.Count()).Take(3)
                       .Select(g => $"{g.Key}번 {g.Count()}개");
        _chan.Text = "2.4GHz 혼잡도: " + string.Join(", ", c24.Select(x => $"{x.ch}번 {x.n}개")) + $"  → 공유기 2.4GHz 채널은 {best.ch}번 추천\n" +
                     $"5GHz 많이 쓰는 채널: {(five.Any() ? string.Join(", ", five) : "없음")}  · 파란 줄이 지금 연결된 와이파이" +
                     (me?.Connected == true ? $"\n지금: {me.Ssid} {me.Band} 채널 {me.Channel}" : "");
        _chan.ForeColor = Theme.Sub;
        Relayout();
    }
}
