using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

static class UiX
{
    public static FlatBtn Btn(string text, string tip, Action a, string glyph, bool primary = false)
    {
        var b = Theme.Btn(text, (_, _) => a(), primary, glyph);
        b.Tip = tip;
        return b;
    }

    public static void Relayout(Control c)
    {
        while (c != null && c is not Page) c = c.Parent;
        (c as Page)?.Relayout();
    }
}

/// <summary>PC 사양 화면: 노트북 배터리 수명</summary>
public sealed class BatteryCard : Card
{
    readonly Label _res = Theme.Lbl("", Theme.Base, Theme.Text);
    readonly Meter _meter = new() { Label = "배터리 수명" };

    public BatteryCard() : base("배터리 수명 (노트북)", "처음 만들어졌을 때 용량과 지금 완전히 충전했을 때 용량을 비교합니다. 80% 아래면 사용 시간이 눈에 띄게 줄고, 60% 아래면 교체를 고려하세요.")
    {
        Add(_meter);
        Add(_res);
        Add(Theme.Row(
            UiX.Btn("배터리 검사", "Windows 배터리 보고서로 설계 용량·완충 용량·충전 횟수를 읽습니다", Check, "", true),
            UiX.Btn("자세한 보고서 열기", "최근 사용 기록과 용량 변화 그래프가 있는 Windows 배터리 보고서를 브라우저로 엽니다", async () => { _res.Text = await BatteryTool.OpenReportAsync(); UiX.Relayout(this); }, "")));
        Add(Theme.Note("수명 늘리는 법: 늘 꽂아 쓰면 제조사 프로그램(삼성 Settings·LG Smart Assistant·레노버 Vantage 등)의 '배터리 보호(80~85% 충전)'를 켜세요. 0% 까지 자주 쓰거나 뜨거운 곳에 두면 빨리 닳습니다."));
        _meter.Set(0, "검사 전");
    }

    async void Check()
    {
        _res.Text = "검사 중…"; _res.ForeColor = Theme.Accent; UiX.Relayout(this);
        var list = await BatteryTool.ReadAsync();
        if (list.Count == 0) { _res.Text = "배터리 정보를 읽지 못했습니다. (데스크톱이거나 배터리 정보를 주지 않는 노트북)"; _res.ForeColor = Theme.Sub; UiX.Relayout(this); return; }
        var b = list[0];
        _meter.Set(b.Percent, $"{b.Percent:0}%  {b.Verdict}");
        _res.ForeColor = b.Percent >= 80 ? Theme.Good : b.Percent >= 60 ? Theme.Warn : Theme.Bad;
        _res.Text = string.Join("\n", list.Select(x =>
            $"{(x.Maker + " " + x.Name).Trim()}: 설계 {x.Design / 1000.0:0.#} Wh → 지금 완충 {x.Full / 1000.0:0.#} Wh ({x.Percent:0}%, {x.Verdict})" +
            (x.Cycles > 0 ? $" · 충전 횟수 {x.Cycles}회" : "")));
        Log.Act($"배터리 수명 {b.Percent:0}%");
        UiX.Relayout(this);
    }
}

/// <summary>시작 프로그램 화면: 부팅 시간 기록</summary>
public sealed class BootTimeCard : Card
{
    readonly DarkList _list = new(("부팅한 때", 140), ("전체", 80), ("바탕화면까지", 100), ("그 뒤 준비", 90)) { Height = Theme.S(180) };
    readonly Label _res = Theme.Lbl("", Theme.Base, Theme.Sub);

    public BootTimeCard() : base("부팅 시간 기록", "Windows 가 기록한 최근 부팅 시간입니다. 시작 프로그램을 끈 뒤 다시 켜 보면 얼마나 빨라졌는지 비교할 수 있습니다.")
    {
        Add(Theme.Row(UiX.Btn("부팅 시간 보기", "최근 부팅 기록을 읽습니다 (관리자)", Read, "", true)));
        Add(_list);
        Add(_res);
        var fs = BootTimeTool.FastStartup;
        var up = BootTimeTool.Uptime;
        Add(Theme.Note($"마지막으로 켠 뒤 {(int)up.TotalDays}일 {up.Hours}시간 지남 (빠른 시작이 켜져 있으면 '시스템 종료'는 진짜로 끄지 않아서 이 시간이 계속 늘어납니다. 가끔 '다시 시작'을 해 주세요)" +
            (fs == true ? " · 빠른 시작: 켜짐" : fs == false ? " · 빠른 시작: 꺼짐" : "")));
    }

    async void Read()
    {
        if (!SysInfo.IsAdmin) { _res.Text = "부팅 기록은 관리자 모드에서만 읽을 수 있습니다. 오른쪽 위 '관리자 모드'로 다시 켜 주세요."; _res.ForeColor = Theme.Warn; UiX.Relayout(this); return; }
        _res.Text = "읽는 중…"; UiX.Relayout(this);
        try
        {
            var list = await BootTimeTool.ReadAsync();
            _list.BeginUpdate(); _list.Items.Clear();
            foreach (var b in list)
                _list.Items.Add(new ListViewItem(new[] { b.When.ToString("M'/'d HH:mm"), $"{b.Seconds:0.0}초", $"{b.MainSeconds:0.0}초", $"{b.PostSeconds:0.0}초" })
                { ForeColor = b.Seconds > 90 ? Theme.Warn : Theme.Text });
            _list.EndUpdate();
            if (list.Count == 0) { _res.Text = "기록이 없습니다."; }
            else
            {
                var avg = list.Average(b => b.Seconds);
                _res.Text = $"최근 {list.Count}번 평균 {avg:0}초 " + (avg <= 30 ? "(빠름)" : avg <= 60 ? "(보통)" : avg <= 120 ? "(느린 편: 시작 프로그램을 줄여 보세요)" : "(매우 느림: 시작 프로그램 정리, 디스크 건강 확인, SSD 교체를 고려하세요)") +
                           "\n'바탕화면까지'는 로그인 화면이 뜨기까지, '그 뒤 준비'는 시작 프로그램이 다 켜지기까지 걸린 시간입니다.";
                _res.ForeColor = avg <= 60 ? Theme.Good : Theme.Warn;
            }
        }
        catch (Exception ex) { _res.Text = "읽지 못했습니다: " + ex.Message; _res.ForeColor = Theme.Warn; }
        UiX.Relayout(this);
    }
}

/// <summary>프로그램 업데이트: winget 으로 설치된 프로그램의 새 버전 찾기·업데이트</summary>
public sealed class UpdatesPage : Page
{
    readonly DarkList _list = new(("프로그램", 240), ("지금 버전", 110), ("새 버전", 110), ("ID", 230)) { Height = Theme.S(320) };
    readonly Label _res = Theme.Lbl("'새 버전 찾기'를 누르세요 (10~30초).", Theme.Base, Theme.Sub);
    readonly LogCard _log = new("프로그램업데이트");
    List<AppUpdate> _items = new();
    readonly DarkList _drv = new(("분류", 90), ("드라이버", 380), ("회사", 140), ("날짜", 90), ("크기", 70)) { Height = Theme.S(200) };
    readonly Label _drvRes = Theme.Lbl("'Windows Update 드라이버 찾기'를 누르세요.", Theme.Base, Theme.Sub);
    readonly DarkList _cur = new(("장치", 330), ("분류", 80), ("회사", 150), ("버전", 140), ("날짜", 90)) { Height = Theme.S(170) };
    readonly Stack _links = new(false) { Gap = Theme.S(4) };
    CancellationTokenSource _dcts;
    bool _driversLoaded;
    CancellationTokenSource _cts;
    bool _busy;

    public UpdatesPage(AppHost h) : base(h, "프로그램 업데이트",
        "설치된 프로그램(크롬·카카오톡·7-Zip·VLC·자바 등) 중 새 버전이 나온 것을 찾아 한 번에 업데이트합니다. 오래된 프로그램은 느리고 보안에 약합니다. Windows 기본 '앱 설치 관리자(winget)'를 씁니다.")
    {
        var c = new Card("새 버전이 있는 프로그램", null);
        c.Add(Theme.Row(
            UiX.Btn("새 버전 찾기", "winget 으로 업데이트할 수 있는 프로그램을 찾습니다", Scan, "", true),
            UiX.Btn("모두 업데이트", "목록의 프로그램을 전부 업데이트합니다", () => Upgrade(_items), ""),
            UiX.Btn("선택한 것만 업데이트", "목록에서 고른 프로그램만 업데이트합니다", () => Upgrade(_list.SelectedItems.Cast<ListViewItem>().Select(i => (AppUpdate)i.Tag).ToList()), ""),
            UiX.Btn("멈추기", "다음 프로그램부터 멈춥니다 (지금 설치 중인 것은 끝까지 진행)", () => _cts?.Cancel(), "")));
        c.Add(_list);
        c.Add(_res);
        c.Add(Theme.Note("업데이트하는 프로그램은 미리 꺼 두세요. 일부 프로그램은 설치할 때 관리자 확인(UAC) 창이 뜹니다. 게임 런처·회사 프로그램처럼 스스로 업데이트하는 것은 목록에 나와도 건너뛰어도 됩니다."));
        Add(c);

        // ---- 드라이버 ----
        var dc = new Card("드라이버 업데이트 (그래픽·CPU 칩셋·메인보드·네트워크·오디오)",
            "① 'Windows Update 드라이버 찾기': 장치 회사가 Microsoft 에 올린 새 드라이버를 찾아 PC Care 안에서 바로 설치합니다 (관리자, 30초~2분). " +
            "② 아래 '회사 드라이버 페이지': Windows Update 에 없는 최신 드라이버(특히 그래픽카드)는 이 PC 에 맞는 회사 페이지·자동 업데이트 앱을 엽니다.");
        dc.Add(AdminHint("드라이버 설치"));
        dc.Add(Theme.Row(
            UiX.Btn("Windows Update 드라이버 찾기", "이 PC 장치에 맞는 새 드라이버를 Windows Update 에서 찾습니다", DriverScan, "", true),
            UiX.Btn("모두 설치", "찾은 드라이버를 전부 설치합니다 (관리자)", () => DriverInstall(H.Drivers.Found), ""),
            UiX.Btn("선택한 것만 설치", "목록에서 고른 드라이버만 설치합니다 (관리자)", () => DriverInstall(_drv.SelectedItems.Cast<ListViewItem>().Select(i => (DriverUpdate)i.Tag).ToList()), "")));
        dc.Add(_drv);
        dc.Add(_drvRes);
        dc.Add(Theme.Lbl("회사 드라이버 페이지 (이 PC 에 맞게)", Theme.Bold, Theme.Text));
        dc.Add(_links);
        dc.Add(Theme.Lbl("지금 드라이버 (그래픽·네트워크·오디오·블루투스)", Theme.Bold, Theme.Text));
        dc.Add(_cur);
        dc.Add(Theme.Note("드라이버 설치 중에는 화면이 잠깐 깜빡이거나 인터넷·소리가 몇 초 끊길 수 있습니다. 설치 뒤 '다시 시작'하라고 나오면 다시 시작하세요. 문제가 생기면 장치 관리자에서 '드라이버 롤백'으로 되돌릴 수 있습니다."));
        Add(dc);
        Add(_log);
    }

    public override async void OnShow()
    {
        if (_driversLoaded) return;
        _driversLoaded = true; // 처음 열 때 한 번: 이 PC 정보·지금 드라이버·회사 페이지 (가벼움, 몇 초)
        try
        {
            await H.Drivers.ReadPcAsync();
            if (H.Gpu.Gpus.Count == 0) await H.Gpu.ReadGpusAsync();
            FillLinks();
            var cur = await H.Drivers.CurrentAsync();
            _cur.BeginUpdate(); _cur.Items.Clear();
            foreach (var d in cur)
            {
                var it = new ListViewItem(new[] { d.Name, d.Class switch { "DISPLAY" => "그래픽", "NET" => "네트워크", "MEDIA" => "오디오", "BLUETOOTH" => "블루투스", _ => d.Class }, d.Maker, d.Version, d.Date?.ToString("yyyy-MM-dd") ?? "-" });
                if (d.Date is DateTime dt && dt < DateTime.Today.AddYears(-2)) it.ForeColor = Theme.Warn; // 2년 넘은 드라이버
                _cur.Items.Add(it);
            }
            _cur.EndUpdate();
            Relayout();
        }
        catch (Exception ex) { _log.Write("드라이버 정보: " + ex.Message); }
    }

    void FillLinks()
    {
        foreach (Control x in _links.Controls.Cast<Control>().ToList()) x.Dispose();
        _links.Controls.Clear();
        var info = H.Drivers;
        _links.Add(Theme.Note($"이 PC: {(info.PcMaker.Length > 0 ? info.PcMaker + " " + info.PcModel : "-")}{(info.Laptop ? " (노트북)" : "")} · 메인보드 {info.BoardMaker} {info.BoardModel} · CPU {info.Cpu}"));
        foreach (var l in info.Links(H.Gpu.Gpus))
        {
            var url = l.Url;
            var b = Theme.Btn("열기", (_, _) => { if (!Shell.Open(url)) DarkDialog.Info(Owner, "열기", "열지 못했습니다: " + url); }, false, "\uE8A7");
            b.Tip = url;
            var row = Theme.Row(Theme.Caption(l.What, 90), b, Theme.Lbl(l.Title, Theme.Base, Theme.Text), Theme.Lbl("· " + l.Note, Theme.Small, Theme.Sub));
            _links.Add(row);
        }
        Relayout();
    }

    async void DriverScan()
    {
        if (_busy) return;
        _busy = true;
        _drvRes.Text = "Windows Update 에서 찾는 중… (30초~2분)"; _drvRes.ForeColor = Theme.Accent; Relayout();
        using var task = H.BeginTask("드라이버 찾기");
        try
        {
            var list = await H.Drivers.SearchAsync(_log.Write);
            _drv.BeginUpdate(); _drv.Items.Clear();
            foreach (var d in list)
                _drv.Items.Add(new ListViewItem(new[] { d.ClassName, d.Title, d.Maker, d.Date?.ToString("yyyy-MM-dd") ?? "-", d.Size > 0 ? $"{d.Size / 1048576.0:0.#}MB" : "-" }) { Tag = d, ToolTipText = d.Model });
            _drv.EndUpdate();
            _drvRes.Text = list.Count == 0 ? "✔ Windows Update 에 새 드라이버가 없습니다. 그래픽카드처럼 회사가 직접 내는 최신 드라이버는 아래 '회사 드라이버 페이지'에서 확인하세요."
                : $"새 드라이버 {list.Count}개. '모두 설치' 또는 골라서 '선택한 것만 설치' (관리자).";
            _drvRes.ForeColor = list.Count == 0 ? Theme.Good : Theme.Warn;
            task.Result = $"{list.Count}개";
        }
        catch (Exception ex) { _drvRes.Text = "찾지 못했습니다: " + ex.Message; _drvRes.ForeColor = Theme.Bad; }
        finally { _busy = false; Relayout(); }
    }

    async void DriverInstall(List<DriverUpdate> sel)
    {
        if (_busy) return;
        if (sel.Count == 0) { _drvRes.Text = H.Drivers.Found.Count == 0 ? "먼저 'Windows Update 드라이버 찾기'를 눌러 주세요." : "설치할 드라이버를 골라 주세요."; _drvRes.ForeColor = Theme.Warn; Relayout(); return; }
        if (!SysInfo.IsAdmin)
        {
            if (DarkDialog.Confirm(Owner, "관리자 권한 필요", "드라이버를 설치하려면 관리자 권한이 필요합니다. 관리자 모드로 다시 실행할까요? (다시 실행한 뒤 '드라이버 찾기'를 한 번 더 눌러 주세요)", "관리자 모드로", "아니오")) H.RestartAsAdmin();
            return;
        }
        if (!DarkDialog.Confirm(Owner, "드라이버 설치", $"드라이버 {sel.Count}개를 설치할까요?\n• {string.Join("\n• ", sel.Take(10).Select(d => d.Title))}{(sel.Count > 10 ? "\n…" : "")}\n\n설치 중에 화면이 깜빡이거나 인터넷·소리가 잠깐 끊길 수 있습니다. 게임·작업은 저장해 두세요.")) return;
        _busy = true; _dcts = new CancellationTokenSource();
        _drvRes.Text = "내려받고 설치하는 중… (몇 분 걸릴 수 있음)"; _drvRes.ForeColor = Theme.Accent; Relayout();
        using var task = H.BeginTask("드라이버 설치");
        try
        {
            var r = await H.Drivers.InstallAsync(sel, _log.Write, _dcts.Token);
            _drvRes.Text = r; _drvRes.ForeColor = r.Contains("⚠") || r.Contains("못") ? Theme.Warn : Theme.Good;
            task.Result = r;
            H.Notify("드라이버 설치", r, r.Contains("⚠"), "updates");
        }
        catch (Exception ex) { _drvRes.Text = "설치 실패: " + ex.Message; _drvRes.ForeColor = Theme.Bad; }
        finally { _busy = false; Relayout(); }
    }

    async void Scan()
    {
        if (_busy) return;
        _busy = true;
        _res.Text = "찾는 중… (10~30초)"; _res.ForeColor = Theme.Accent; Relayout();
        using var task = H.BeginTask("프로그램 새 버전 찾기");
        try
        {
            if (!await WingetTool.AvailableAsync())
            {
                _res.Text = "이 PC 에 '앱 설치 관리자(winget)'가 없습니다. Microsoft Store 에서 '앱 설치 관리자'를 설치하거나 업데이트한 뒤 다시 눌러 주세요.";
                _res.ForeColor = Theme.Warn;
                if (DarkDialog.Confirm(Owner, "앱 설치 관리자 필요", "Microsoft Store 에서 '앱 설치 관리자'를 열까요?")) Shell.Open("ms-windows-store://pdp/?productid=9NBLGGH4NNS1");
                return;
            }
            _items = await WingetTool.ListAsync(_log.Write);
            Fill();
            _res.Text = _items.Count == 0 ? "✔ 모든 프로그램이 최신입니다." : $"새 버전이 있는 프로그램 {_items.Count}개. '모두 업데이트' 또는 골라서 '선택한 것만 업데이트'.";
            _res.ForeColor = _items.Count == 0 ? Theme.Good : Theme.Warn;
            task.Result = $"{_items.Count}개";
        }
        catch (Exception ex) { _res.Text = "찾지 못했습니다: " + ex.Message; _res.ForeColor = Theme.Bad; }
        finally { _busy = false; Relayout(); }
    }

    void Fill()
    {
        _list.BeginUpdate(); _list.Items.Clear();
        foreach (var a in _items) _list.Items.Add(new ListViewItem(new[] { a.Name, a.Version, a.Available, a.Id }) { Tag = a });
        _list.EndUpdate();
    }

    async void Upgrade(List<AppUpdate> sel)
    {
        if (_busy) return;
        if (sel.Count == 0) { _res.Text = _items.Count == 0 ? "먼저 '새 버전 찾기'를 눌러 주세요." : "업데이트할 프로그램을 골라 주세요."; _res.ForeColor = Theme.Warn; Relayout(); return; }
        if (!DarkDialog.Confirm(Owner, "프로그램 업데이트", $"{sel.Count}개 프로그램을 업데이트할까요?\n• {string.Join("\n• ", sel.Take(12).Select(a => $"{a.Name} {a.Version} → {a.Available}"))}{(sel.Count > 12 ? "\n…" : "")}\n\n업데이트할 프로그램은 미리 꺼 주세요.")) return;
        _busy = true; _cts = new CancellationTokenSource();
        using var task = H.BeginTask("프로그램 업데이트");
        int ok = 0, i = 0;
        var fails = new List<string>();
        try
        {
            foreach (var a in sel)
            {
                if (_cts.IsCancellationRequested) break;
                i++;
                H.SetProgress((i - 1) * 100 / sel.Count, $"{a.Name} 업데이트 ({i}/{sel.Count})");
                _res.Text = $"업데이트 중 {i}/{sel.Count}: {a.Name}…"; _res.ForeColor = Theme.Accent; Relayout();
                _log.Write($"▶ {a.Name} {a.Version} → {a.Available}");
                string err;
                try { err = await WingetTool.UpgradeAsync(a, _log.Write, CancellationToken.None); } catch (Exception ex) { err = ex.Message; }
                if (err == null) { ok++; _items.Remove(a); _log.Write("  ✔ 완료"); }
                else { fails.Add($"{a.Name}: {err}"); _log.Write("  ✖ " + err); }
            }
            Fill();
            _res.Text = $"{ok}개 업데이트했습니다." + (fails.Count > 0 ? $"\n못 한 것 {fails.Count}개: {string.Join(" / ", fails.Take(5))}\n(프로그램이 켜져 있으면 끄고 다시 해보세요)" : "");
            _res.ForeColor = fails.Count == 0 ? Theme.Good : Theme.Warn;
            task.Result = $"{ok}개 업데이트";
            Log.Act($"프로그램 업데이트 {ok}개, 실패 {fails.Count}개");
        }
        finally { _busy = false; Relayout(); }
    }
}
