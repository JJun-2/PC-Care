using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>인터넷 최적화 (유선·와이파이 공통): 점검/고치기 · DNS 속도 · 인터넷을 쓰는 프로그램 · 빠른 도구</summary>
public sealed class NetOptPage : Page
{
    readonly Label _info = Theme.Lbl("", Theme.Base, Theme.Text);
    readonly DarkList _dns = new(("DNS", 190), ("주소", 130), ("응답 시간", 90), ("실패", 60)) { Height = Theme.S(190) };
    readonly Label _dnsRes = Theme.Lbl("", Theme.Base, Theme.Good);
    readonly DarkList _apps = new(("프로그램", 170), ("인터넷 연결 수", 110), ("설명", 220), ("PID", 70)) { Height = Theme.S(220) };
    readonly Label _appsRes = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly Label _toolRes = Theme.Lbl("", Theme.Base, Theme.Good);
    readonly LogCard _log = new("인터넷점검");

    static readonly HashSet<string> NeverKill = new(StringComparer.OrdinalIgnoreCase)
    { "svchost", "System", "lsass", "services", "wininit", "csrss", "smss", "explorer", "dwm", "PcCare", "MsMpEng", "SearchHost", "StartMenuExperienceHost", "winlogon" };

    public NetOptPage(AppHost h) : base(h, "인터넷 최적화",
        "유선(랜)·와이파이 모두에 해당하는 인터넷 설정을 점검하고 고칩니다. 바꾼 설정은 '원래대로 되돌리기'로 언제든 처음 값으로 돌아갑니다.")
    {
        Add(AdminHint("어댑터·TCP·DNS·MTU 설정 바꾸기"));

        var now = new Card("지금 인터넷 연결", null);
        now.Add(_info);
        now.Add(Theme.Row(Theme.Btn("새로 고침", (_, _) => ShowLink(), false, ""),
            Theme.Btn("네트워크 연결 창", (_, _) => Shell.Open("ncpa.cpl"), false, "")));
        Add(now);

        var c = new Card("인터넷 점검하고 고치기", null);
        var panel = new FindingsPanel(H, "인터넷 점검 시작", "인터넷 점검",
            "'인터넷 점검 시작'을 누르면 랜 연결 속도·랜선, 어댑터 절전, TCP 자동 조정·RSS, 남은 프록시, 패킷 크기(MTU), 업데이트 업로드 공유, DNS 속도, hosts 파일, 인터넷을 많이 쓰는 프로그램을 검사합니다 (20~40초).",
            async (log, ct) => { var f = await H.NetOpt.ScanAsync(log, ct); return (f, H.NetOpt.Ok); }, _log.Write);
        panel.Done += () => { ShowLink(); FillDns(); FillApps(); };
        c.Add(panel);
        Add(c);

        var dn = new Card("DNS 속도 (사이트 주소 찾기)", "DNS 가 느리면 사이트를 열 때마다 처음이 늦습니다. 비교한 뒤 빠른 곳으로 바꿀 수 있고, 언제든 자동으로 되돌립니다.");
        dn.Add(Theme.Row(
            Btn("DNS 속도 비교", "지금 DNS 와 Cloudflare·Google·Quad9·KT·SK·LG 의 응답 시간을 잽니다", DnsBench, ""),
            Btn("가장 빠른 DNS로 바꾸기", "비교 결과 가장 빠른 공개 DNS 로 바꿉니다 (관리자)", () => DnsApply(null), ""),
            Btn("선택한 DNS로 바꾸기", "목록에서 고른 DNS 로 바꿉니다 (관리자)", () => DnsApply(_dns.SelectedItems.Count > 0 ? _dns.SelectedItems[0].Tag as string : ""), ""),
            Btn("DNS 자동으로 되돌리기", "공유기에서 자동으로 받던 DNS(또는 원래 주소)로 돌립니다 (관리자)", async () => { _dnsRes.Text = await H.Wifi.RestoreDnsAsync(_log.Write); _dnsRes.ForeColor = Theme.Good; Relayout(); }, "")));
        dn.Add(_dns);
        dn.Add(_dnsRes);
        Add(dn);

        var ap = new Card("지금 인터넷을 쓰는 프로그램", "바깥 인터넷과 연결된 수가 많은 순서입니다. 클라우드 동기화·게임 런처·토렌트는 뒤에서 인터넷을 크게 씁니다. 게임·화상 통화 중 느리면 잠깐 끄세요.");
        ap.Add(Theme.Row(
            Btn("새로 고침", "지금 인터넷에 연결된 프로그램을 다시 봅니다", FillApps, ""),
            Btn("선택한 프로그램 끝내기", "고른 프로그램을 끝냅니다 (Windows 필수 프로그램·보호 프로그램은 끝내지 않음)", KillSelected, ""),
            Btn("파일 위치 열기", "고른 프로그램의 폴더를 엽니다", () =>
            {
                if (_apps.SelectedItems.Count > 0 && _apps.SelectedItems[0].Tag is NetApp a && a.Path.Length > 0) Shell.Open("explorer.exe", $"/select,\"{a.Path}\"");
            }, "")));
        ap.Add(_apps);
        ap.Add(_appsRes);
        Add(ap);

        var tl = new Card("빠른 도구", "인터넷이 갑자기 안 되거나 느릴 때 차례로 해보세요.");
        tl.Add(Theme.Row(
            Btn("DNS 캐시 비우기", "저장된 사이트 주소를 지웁니다. 특정 사이트만 안 열릴 때", async () => Tool(await WifiService.FlushDnsAsync(_log.Write)), ""),
            Btn("IP 다시 받기", "공유기에서 IP 주소를 새로 받습니다 (인터넷이 몇 초 끊김)", async () =>
            {
                using var t = H.BeginTask("IP 다시 받기");
                Tool(t.Result = await NetOptService.RenewIpAsync(_log.Write));
            }, ""),
            Btn("와이파이 최적화로", "와이파이 전용 점검 화면으로 갑니다", () => H.Navigate("wifi"), ""),
            Btn("네트워크 초기화", "'점검·복구'의 네트워크 초기화로 갑니다 (마지막 방법)", () => H.Navigate("repair"), "")));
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

    public override void OnShow() { ShowLink(); if (_apps.Items.Count == 0) FillApps(); }

    void Tool(string r) { _toolRes.Text = r; _toolRes.ForeColor = r.Contains("못") || r.Contains("필요") || r.Contains("않") ? Theme.Warn : Theme.Good; _log.Write(r); ShowLink(); }

    void ShowLink()
    {
        var l = NetOptService.Active();
        if (l == null) { _info.Text = "인터넷에 연결된 어댑터가 없습니다. 랜선·와이파이 연결을 확인하세요."; _info.ForeColor = Theme.Warn; Relayout(); return; }
        _info.ForeColor = Theme.Text;
        _info.Text = $"{l.Kind}: {l.Name}  ·  {l.Desc}\n" +
                     $"연결 속도 {(l.SpeedBps > 0 ? (l.SpeedBps >= 1_000_000_000 ? $"{l.SpeedBps / 1e9:0.#} Gbps" : $"{l.SpeedBps / 1_000_000} Mbps") : "-")}  ·  IP {l.Ip}  ·  공유기 {l.Gateway}  ·  MTU {l.Mtu}\n" +
                     $"DNS {(l.Dns.Count == 0 ? "-" : string.Join(", ", l.Dns))}";
        Relayout();
    }

    // ------------------------------------------------------------ DNS

    bool _dnsBusy;
    async void DnsBench()
    {
        if (_dnsBusy) return;
        _dnsBusy = true;
        _dnsRes.Text = "비교 중… (5초 정도)"; _dnsRes.ForeColor = Theme.Accent; Relayout();
        using var task = H.BeginTask("DNS 속도 비교");
        try { await H.Wifi.DnsBenchAsync(CancellationToken.None); FillDns(); task.Result = "완료"; }
        catch (Exception ex) { _dnsRes.Text = "비교 실패: " + ex.Message; _dnsRes.ForeColor = Theme.Bad; }
        finally { _dnsBusy = false; Relayout(); }
    }

    void FillDns()
    {
        var list = H.Wifi.LastDns;
        _dns.BeginUpdate(); _dns.Items.Clear();
        foreach (var d in list)
        {
            var named = WifiService.DnsList.FirstOrDefault(x => x.a == d.Address || x.b == d.Address).name;
            _dns.Items.Add(new ListViewItem(new[] { d.Name, d.Address, d.Ms < 0 ? "응답 없음" : $"{d.Ms:0} ms", d.Fail == 0 ? "" : $"{d.Fail}회" })
            { Tag = named ?? "", ForeColor = d.Current ? Theme.Accent : Theme.Text });
        }
        _dns.EndUpdate();
        var cur = list.Where(d => d.Current && d.Ms >= 0).OrderBy(d => d.Ms).FirstOrDefault();
        var best = list.Where(d => d.Ms >= 0 && d.Fail == 0).OrderBy(d => d.Ms).FirstOrDefault();
        if (best == null) { _dnsRes.Text = list.Count == 0 ? "" : "응답한 DNS 가 없습니다. 인터넷 연결을 확인하세요."; _dnsRes.ForeColor = Theme.Warn; }
        else if (best.Current || (cur != null && cur.Ms - best.Ms < 10)) { _dnsRes.Text = $"지금 DNS 가 충분히 빠릅니다 ({cur?.Ms:0} ms). 바꿀 필요 없습니다."; _dnsRes.ForeColor = Theme.Good; }
        else { _dnsRes.Text = $"가장 빠른 곳: {best.Name} {best.Ms:0} ms" + (cur != null ? $" (지금 {cur.Ms:0} ms)" : ""); _dnsRes.ForeColor = Theme.Warn; }
        Relayout();
    }

    async void DnsApply(string name)
    {
        if (name == "") { _dnsRes.Text = "목록에서 공개 DNS(Cloudflare, Google 등)를 하나 골라 주세요."; _dnsRes.ForeColor = Theme.Warn; Relayout(); return; }
        if (name == null)
        {
            if (H.Wifi.LastDns.Count == 0) await H.Wifi.DnsBenchAsync(CancellationToken.None);
            FillDns();
            var best = H.Wifi.LastDns.Where(d => d.Ms >= 0 && d.Fail == 0 && !d.Current).OrderBy(d => d.Ms).FirstOrDefault();
            name = best == null ? null : WifiService.DnsList.FirstOrDefault(x => x.a == best.Address).name;
            if (name == null) { _dnsRes.Text = "바꿀 만한 DNS 를 찾지 못했습니다."; _dnsRes.ForeColor = Theme.Warn; Relayout(); return; }
        }
        if (!SysInfo.IsAdmin)
        {
            if (DarkDialog.Confirm(Owner, "관리자 권한 필요", "DNS 를 바꾸려면 관리자 권한이 필요합니다. 관리자 모드로 다시 실행할까요?", "관리자 모드로", "취소")) H.RestartAsAdmin();
            return;
        }
        try
        {
            var idx = NetOptService.Active()?.IfIndex ?? 0;
            _dnsRes.Text = await H.Wifi.ApplyDnsAsync(idx, name, _log.Write) + ". 'DNS 자동으로 되돌리기'로 언제든 원래대로.";
            _dnsRes.ForeColor = Theme.Good;
        }
        catch (Exception ex) { _dnsRes.Text = "바꾸지 못했습니다: " + ex.Message; _dnsRes.ForeColor = Theme.Bad; }
        ShowLink();
    }

    // ------------------------------------------------------------ 프로그램

    async void FillApps()
    {
        _appsRes.Text = "확인 중…"; Relayout();
        var list = await Task.Run(NetOptService.Apps);
        _apps.BeginUpdate(); _apps.Items.Clear();
        foreach (var a in list)
            _apps.Items.Add(new ListViewItem(new[] { a.Name, a.Connections.ToString(), a.Note, a.Pid.ToString() })
            { Tag = a, ForeColor = a.Heavy ? Theme.Warn : Theme.Text, ToolTipText = a.Path });
        _apps.EndUpdate();
        int heavy = list.Count(a => a.Heavy);
        _appsRes.Text = list.Count == 0 ? "인터넷에 연결된 프로그램이 없습니다." :
            $"{list.Count}개 프로그램" + (heavy > 0 ? $" · 주황색 {heavy}개는 뒤에서 인터넷을 많이 쓸 수 있는 종류입니다." : "") + "  (연결 수가 많다고 꼭 많이 쓰는 것은 아닙니다)";
        _appsRes.ForeColor = heavy > 0 ? Theme.Warn : Theme.Sub;
        Relayout();
    }

    void KillSelected()
    {
        var sel = _apps.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag as NetApp).Where(a => a != null).ToList();
        if (sel.Count == 0) { _appsRes.Text = "끝낼 프로그램을 골라 주세요."; _appsRes.ForeColor = Theme.Warn; Relayout(); return; }
        var skip = sel.Where(a => NeverKill.Contains(a.Name) || St.ProtectedProcesses.Any(p => p.Equals(a.Name, StringComparison.OrdinalIgnoreCase) || p.Equals(a.Name + ".exe", StringComparison.OrdinalIgnoreCase))).ToList();
        var kill = sel.Except(skip).ToList();
        if (kill.Count == 0) { _appsRes.Text = "고른 프로그램은 Windows 필수 프로그램이거나 보호 목록에 있어서 끝내지 않습니다."; _appsRes.ForeColor = Theme.Warn; Relayout(); return; }
        if (!DarkDialog.Confirm(Owner, "프로그램 끝내기", $"{string.Join(", ", kill.Select(a => a.Name).Distinct())} 을(를) 끝낼까요?\n저장하지 않은 작업은 사라질 수 있습니다.")) return;
        int ok = 0;
        foreach (var a in kill)
            try { using var p = Process.GetProcessById(a.Pid); p.Kill(); ok++; } catch { }
        Log.Act($"인터넷 쓰는 프로그램 끝냄: {string.Join(", ", kill.Select(a => a.Name))}");
        FillApps();
        _toolRes.Text = $"{ok}개를 끝냈습니다." + (skip.Count > 0 ? $" ({string.Join(", ", skip.Select(a => a.Name))} 는 보호되어 건너뜀)" : "");
        Relayout();
    }
}
