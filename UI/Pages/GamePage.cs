using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

public sealed class GamePage : Page
{
    readonly Label _status = Theme.Lbl("", Theme.Big);
    readonly FlatBtn _toggle;
    readonly Label _result;
    readonly DarkList _close = new(("게임할 때 닫을 프로그램", 360)) { Height = Theme.S(150) };
    readonly DarkList _exes = new(("게임으로 인식할 exe", 360)) { Height = Theme.S(150) };
    readonly DarkList _bg = new(("게임 중 우선순위를 낮출 프로그램", 360)) { Height = Theme.S(150) };
    readonly DarkList _fsx = new(("전체 화면이어도 게임이 아닌 프로그램", 360)) { Height = Theme.S(150) };
    readonly DarkList _rep = new(("프로그램", 170), ("평균 CPU", 80), ("최대 CPU", 80), ("디스크", 90), ("메모리", 80), ("이게 뭔지·할 일", 520)) { Height = Theme.S(190) };
    readonly Label _repInfo = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly DarkList _found = new(("찾은 게임", 240), ("출처", 100), ("상태", 90), ("설치 위치", 380)) { Height = Theme.S(220) };
    List<LaunchItem> _scan = new();

    public GamePage(AppHost h) : base(h, "게임 부스트",
        "게임을 켜면 자동으로 감지해서 전원을 고성능으로, 메모리를 정리하고, 지정한 프로그램을 닫습니다. 게임을 끄면 원래대로 돌아갑니다.")
    {
        var top = new Card();
        top.Add(_status);
        _toggle = Theme.Btn("지금 켜기", null, true, "");
        _result = Result();
        _toggle.Click += (_, _) => Run(_toggle, async () => { var r = await H.Game.ToggleManualAsync(); OnTick(); return r; }, _result);
        top.Add(Theme.Row(_toggle));
        top.Add(_result);
        Add(top);

        // ---- PC Care 가 게임에 주는 영향 (재서 보여 줌) ----
        var self = new Card("PC Care 가 게임에 주는 영향 (직접 재기)",
            "느려진 것 같으면 게임을 켠 채로 이 버튼을 누르세요. 지금 게임으로 알아챘는지, PC Care 가 무엇을 켜 두고 있는지, 5초 동안 PC Care 자신이 쓴 CPU 를 그대로 보여 줍니다.");
        var selfRes = Theme.Lbl("", Theme.Base, Theme.Text);
        FlatBtn selfBtn = null;
        selfBtn = Theme.Btn("지금 재기 (5초)", async (_, _) =>
        {
            selfBtn.Enabled = false; selfRes.Text = "재는 중… (5초)"; Relayout();
            try
            {
                using var me = System.Diagnostics.Process.GetCurrentProcess();
                var c0 = me.TotalProcessorTime; var t0 = DateTime.Now;
                await Task.Delay(5000);
                me.Refresh();
                double pct = (me.TotalProcessorTime - c0).TotalMilliseconds * 100 / ((DateTime.Now - t0).TotalMilliseconds * Environment.ProcessorCount);
                var lines = new List<string>
                {
                    H.Game.Boosted ? $"✔ 게임으로 알아챔: {(H.Game.ActiveGameName.Length > 0 ? H.Game.ActiveGameName : "게임")} — PC Care 는 조용히 하는 중" :
                                     "⚠ 지금 게임으로 알아채지 못했습니다 → 게임 중에도 PC Care 가 평소처럼 돕니다. 아래 '설치된 게임 찾기'로 넣거나 '게임으로 인식할 exe'에 게임을 넣으세요.",
                    $"PC Care 자신: CPU {pct:0.00}% (5초 평균, 모든 코어 기준) · 메모리 {me.WorkingSet64 / 1048576}MB" + (LowImpact.Quiet ? " · 효율 모드" : ""),
                    $"마우스 감시(광고 칸 고르기): {(H.AdPick.Active ? "켜짐 — 마우스 움직임을 PC Care 가 거쳐 봄. 게임 중이면 광고 차단 화면에서 'Ctrl+오른쪽 클릭 늘 받기'를 끄세요" : "꺼짐")}",
                    $"광고 창 감시(창이 뜰 때): {(H.AdGuard.Active ? "켜짐" : "꺼짐 (게임 중엔 자동으로 꺼짐)")}",
                    $"게임 중 다른 프로그램 살펴보기: {(H.S.Game.WatchOthers ? "켜짐 (1분에 한 번)" : "꺼짐")} · 게임 중 온도 읽기: {(H.S.Game.TempInGame ? "켜짐" : "꺼짐")}",
                };
                if (H.Game.Others.Last is { } r) lines.Add($"지난 게임({r.Start:M'/'d HH:mm}, {r.Minutes}분) 중 PC Care 자신: CPU 평균 {r.SelfCpu:0.##}% · 메모리 {r.SelfMemMB}MB");
                lines.Add(pct < 0.5 ? "→ PC Care 가 지금 쓰는 CPU 는 아주 적습니다." : pct < 2 ? "→ 조금 씁니다. 다른 모니터에 띄운 위젯·메인 창을 닫으면 더 줄어듭니다." : "→ 많이 씁니다. 이 화면을 캡처해서 알려 주세요.");
                lines.Add("가장 확실한 확인: 트레이 아이콘 오른쪽 클릭 → '종료' 하고 같은 게임을 해 보세요. 그때도 느리면 PC Care 때문이 아닙니다.");
                selfRes.Text = string.Join("\n", lines);
            }
            catch (Exception ex) { selfRes.Text = "재지 못했습니다: " + ex.Message; }
            selfBtn.Enabled = true; Relayout();
        }, true, "\uE9D9");
        self.Add(selfBtn);
        self.Add(selfRes);
        Add(self);

        // ---- 게임 전 점검 ----
        var chk = new Card("게임 전 점검 (게임을 방해하는 것 찾기)", "게임하기 전에 누르세요. 지금 CPU·디스크를 많이 쓰는 프로그램, 지난 게임 중 방해한 프로그램, 오버레이·녹화, Windows 게임 설정, 메모리를 봅니다 (약 3초). PC Care 자신이 쓰는 양도 보여 줍니다.");
        var panel = new FindingsPanel(H, "게임 전 점검 시작", "게임 전 점검", "", async (log, ct) => await GameWatch.CheckAsync(H, log), null, restore: false);
        chk.Add(panel);
        Add(chk);

        // ---- 지난 게임 보고서 ----
        var rc = new Card("지난 게임 중 다른 프로그램", "게임 중 1분마다 프로그램별 CPU·디스크 사용량을 가볍게 재서, 게임이 끝나면 방해한 프로그램을 알려 줍니다.");
        rc.Add(_repInfo);
        rc.Add(_rep);
        rc.Add(Theme.Row(Theme.Btn("고른 프로그램: 게임할 때 우선순위 낮추기", (_, _) =>
        {
            int n = 0;
            foreach (ListViewItem it in _rep.SelectedItems)
                if (it.Tag is string nm && !St.Game.BackgroundApps.Contains(nm, StringComparer.OrdinalIgnoreCase)) { St.Game.BackgroundApps.Add(nm); n++; }
            H.Save(); LoadLists();
            _repInfo.Text = n > 0 ? $"{n}개를 '게임 중 우선순위를 낮출 프로그램'에 넣었습니다." : "목록에서 고르세요 (이미 들어 있는 것은 그대로)."; Relayout();
        }, false, "\uE74A"),
            Theme.Btn("고른 프로그램: 게임할 때 닫기", (_, _) =>
        {
            int n = 0;
            foreach (ListViewItem it in _rep.SelectedItems)
                if (it.Tag is string nm && !St.Game.CloseApps.Contains(nm, StringComparer.OrdinalIgnoreCase)) { St.Game.CloseApps.Add(nm); n++; }
            H.Save(); LoadLists();
            _repInfo.Text = n > 0 ? $"{n}개를 '게임할 때 닫을 프로그램'에 넣었습니다. (게임이 켜지면 닫힘)" : "목록에서 고르세요."; Relayout();
        }, false, "\uE711")));
        Add(rc);
        FillReport();

        var g = St.Game;
        var opt = new Card("부스트할 때 할 일", null);
        Toggle T(string text, bool v, Action<bool> set)
        {
            var t = new Toggle(text, v);
            t.CheckedChanged += (_, _) => { set(t.Checked); H.Save(); H.RaiseStatus(); };
            opt.Add(t);
            return t;
        }
        T("게임 실행 자동 감지 (Steam·Epic·라이엇·넥슨 등 + 바로 가기의 게임)", g.AutoDetect, v => g.AutoDetect = v);
        T("전원을 고성능으로 (게임 끝나면 원래대로)", g.SwitchPowerPlan, v => g.SwitchPowerPlan = v);
        T("메모리 정리 (게임은 제외)", g.CleanMemory, v => g.CleanMemory = v);
        var lc = T("  └ 가볍게: 메모리 70% 넘을 때만, 쉬고 있는 큰 프로그램만 · Windows 캐시는 그대로 (추천, 끊김 방지)", g.LightClean, v => g.LightClean = v);
        Help.Attach(lc, "끄면 예전처럼 모든 프로그램 메모리를 비우고 Windows 캐시까지 비웁니다. 게임이 방금 읽은 데이터까지 버려져서 게임 초반에 오히려 끊길 수 있습니다.");
        T("게임 우선순위 높이기", g.RaisePriority, v => g.RaisePriority = v);
        T("게임 중에는 자동 정리·백업 멈춤 (끊김 방지)", g.PauseAutoCare, v => g.PauseAutoCare = v);
        T("아래 목록의 프로그램 닫기", g.CloseListedApps, v => g.CloseListedApps = v);
        Add(opt);

        var quiet = new Card("방해 금지 (게임 중 자동 조정 → 끝나면 원래대로)", "게임이 감지되면 아래를 자동으로 하고, 게임을 끄면 모두 원래대로 돌린 뒤 요약을 알려줍니다.");
        Toggle Q(string text, bool v, Action<bool> set)
        {
            var t = new Toggle(text, v);
            t.CheckedChanged += (_, _) => { set(t.Checked); H.Save(); };
            quiet.Add(t);
            return t;
        }
        Q("전체 화면으로 10초 넘게 실행된 프로그램도 게임으로 감지 (브라우저·동영상 제외)", g.DetectFullscreen, v => g.DetectFullscreen = v);
        Q("PC Care 알림은 모아뒀다가 게임이 끝나면 한 번에 보여주기", g.QuietNotifications, v => g.QuietNotifications = v);
        Q("백그라운드 프로그램(클라우드 동기화·업데이트 등) 우선순위 낮추기", g.LowerBackground, v => g.LowerBackground = v);
        Q("위젯 숨기기 (위젯이 '항상 위'·'일반 창' 방식일 때)", g.HideWidgetInGame, v => g.HideWidgetInGame = v);
        Q("광고 팝업 질문 미루기 (등록한 차단 규칙은 계속 적용)", g.PauseAdPrompts, v => g.PauseAdPrompts = v);
        Q("게임 중 다른 프로그램 살펴보기 (1분마다 가볍게, 끝나면 방해한 프로그램 알림)", g.WatchOthers, v => g.WatchOthers = v);
        var liveModes = new[] { ("auto", "게임이 없는 다른 모니터는 계속 움직이기 (추천)"), ("always", "모든 모니터에서 계속 움직이기"), ("never", "모두 멈추기 (가장 가벼움)") };
        var live = Theme.Combo(liveModes.Select(x => x.Item2), 330);
        live.SelectedIndex = Math.Max(0, Array.FindIndex(liveModes, x => x.Item1 == g.LiveOtherScreens));
        live.SelectedIndexChanged += (_, _) => { g.LiveOtherScreens = liveModes[Math.Max(0, live.SelectedIndex)].Item1; H.Save(); };
        Help.Attach(live, "듀얼 모니터에서 보조 모니터에 띄운 위젯·바탕화면 달력·PC Care 창을 게임 중에도 움직이게 할지. 게임과 같은 모니터에 있는 것은 어차피 가려지므로 멈춥니다. 게임 창을 다른 모니터로 옮기면 따라갑니다.");
        quiet.Add(Theme.Row(Theme.Caption("게임 중 위젯·달력", 130), live));
        var tg = Q("게임 중에도 온도 읽기 (2분마다)", g.TempInGame, v => g.TempInGame = v);
        Help.Attach(tg, "켜면 게임 중에도 2분마다 온도를 읽고 '게임 끝' 알림에 게임 중 최고 온도가 나옵니다. 그래픽카드 드라이버·Windows 에 바로 물어서 가볍습니다. 다른 모니터의 위젯에 온도를 띄워 두면 이 설정과 상관없이 30초마다 읽습니다.");
        quiet.Add(Theme.Note("게임 중 PC Care 는 스스로 조용해집니다: 효율 모드·낮은 우선순위로 돌고, 쓰던 메모리를 게임에 돌려주고, 광고 창 감시·날씨·동기화·업데이트 확인·사용 기록·디스크 검사를 쉬고, 게임과 같은 모니터의 위젯·달력은 다시 그리지 않습니다. 게임이 끝나면 모두 다시 합니다."));
        quiet.Add(Theme.Note("※ 자동 메모리 정리·예약 백업·주간 정리를 멈추는 설정은 위 '부스트할 때 할 일'에 있습니다."));
        quiet.Add(_bg);
        quiet.Add(Theme.Row(
            Theme.Btn("추가", (_, _) => AddTo(g.BackgroundApps, "게임 중 우선순위를 낮출 프로그램 이름 (예: OneDrive)"), false, "\uE710"),
            Theme.Btn("삭제", (_, _) => RemoveFrom(_bg, g.BackgroundApps), false, "\uE74D")));
        quiet.Add(_fsx);
        quiet.Add(Theme.Row(
            Theme.Btn("추가", (_, _) => AddTo(g.FullscreenExclude, "전체 화면이어도 게임으로 보지 않을 프로그램 (예: chrome)"), false, "\uE710"),
            Theme.Btn("삭제", (_, _) => RemoveFrom(_fsx, g.FullscreenExclude), false, "\uE74D")));
        Add(quiet);
        Add(Theme.Note("※ Windows 게임 모드 켜기, 백그라운드 녹화 끄기, 게임 우선순위 설정은 '설정 점검' 화면에서 할 수 있습니다."));

        var lists = new Card("목록", "닫을 프로그램은 직접 넣은 것만 닫습니다. 카카오톡·디스코드처럼 필요한 건 넣지 마세요.");
        lists.Add(_close);
        lists.Add(Theme.Row(
            Theme.Btn("추가", (_, _) => AddTo(g.CloseApps, "게임할 때 닫을 프로그램 이름 (예: OneDrive, chrome)"), false, ""),
            Theme.Btn("삭제", (_, _) => RemoveFrom(_close, g.CloseApps), false, "")));
        lists.Add(_exes);
        lists.Add(Theme.Row(
            Theme.Btn("exe 선택", (_, _) =>
            {
                using var od = new OpenFileDialog { Filter = "게임 실행 파일|*.exe" };
                if (od.ShowDialog(Owner) == DialogResult.OK)
                {
                    g.GameExes.Add(Path.GetFileName(od.FileName));
                    g.RemovedGameExes.RemoveAll(x => x.Equals(Path.GetFileNameWithoutExtension(od.FileName), StringComparison.OrdinalIgnoreCase)); // 직접 다시 넣으면 다시 게임으로
                    H.Save(); LoadLists();
                }
            }, false, ""),
            Theme.Btn("삭제", (_, _) =>
            {
                foreach (ListViewItem it in _exes.SelectedItems)
                {
                    var n = Path.GetFileNameWithoutExtension(it.Text);
                    if (!g.RemovedGameExes.Contains(n, StringComparer.OrdinalIgnoreCase)) g.RemovedGameExes.Add(n); // 자동 학습이 다시 넣지 않게
                    H.Usage.ForgetGame(n);
                }
                RemoveFrom(_exes, g.GameExes);
            }, false, "")));
        Add(lists);

        var found = new Card("설치된 게임 찾기", "Steam·Epic 과 라이엇·배틀넷·EA·유비소프트·넥슨·엔씨·스마일게이트·카카오게임즈 등 설치된 게임을 찾아 바로 가기(위젯)에 넣습니다. 넣은 게임은 자동 감지됩니다.");
        var scanRes = Result();
        var scan = Theme.Btn("게임 찾기", null, true, "\uE721");
        scan.Click += (_, _) =>
        {
            scanRes.Text = "설치된 게임을 찾는 중입니다... (10초쯤 걸립니다)"; scanRes.ForeColor = Theme.Accent; Relayout();
            Run(scan, async () =>
            {
                _scan = await Task.Run(GameService.ScanInstalledGames);
                FillFound();
                var r = _scan.Count == 0
                    ? "설치된 게임을 찾지 못했습니다. '바로 가기 > 게임 추가'로 게임 exe 를 직접 넣어 주세요."
                    : $"{_scan.Count}개 찾음 · 넣을 게임을 고르고 '선택한 게임 넣기'를 누르세요 (선택 안 하면 아직 안 넣은 것 전부)";
                scanRes.ForeColor = _scan.Count == 0 ? Theme.Warn : Theme.Good;
                return r;
            }, scanRes);
        };
        var addSel = Theme.Btn("선택한 게임 넣기", (_, _) =>
        {
            if (_scan.Count == 0) { scanRes.Text = "먼저 '게임 찾기'를 눌러 주세요."; scanRes.ForeColor = Theme.Warn; Relayout(); return; }
            var sel = _found.SelectedItems.Cast<ListViewItem>().Select(i => (LaunchItem)i.Tag).ToList();
            if (sel.Count == 0) sel = _scan.Where(x => !Already(x)).ToList();
            int n = 0;
            foreach (var it in sel) if (!Already(it)) { it.OnWidget = true; H.AddLauncher(it); n++; }
            FillFound();
            scanRes.Text = n == 0 ? "새로 넣을 게임이 없습니다 (이미 모두 들어 있음)" : $"{n}개 게임을 바로 가기와 위젯에 넣었습니다";
            scanRes.ForeColor = Theme.Good; Relayout();
        }, false, "\uE710");
        addSel.Tip = "고른 게임을 바로 가기·위젯에 넣습니다. 아무것도 고르지 않으면 아직 안 넣은 게임 전부를 넣습니다.";
        found.Add(Theme.Row(scan, addSel));
        found.Add(scanRes);
        found.Add(_found);
        _found.DoubleClick += (_, _) => { if (_found.SelectedItems.Count > 0) H.Launch((LaunchItem)_found.SelectedItems[0].Tag); };
        Add(found);
    }

    bool Already(LaunchItem it) => St.Launchers.Any(l => l.Target.Equals(it.Target, StringComparison.OrdinalIgnoreCase));

    void FillFound()
    {
        _found.BeginUpdate(); _found.Items.Clear();
        foreach (var it in _scan)
        {
            bool has = Already(it);
            var li = new ListViewItem(new[] { it.Name, it.Args.StartsWith("#") ? it.Args[1..] : Source(it), has ? "✔ 넣음" : "", it.GameDir }) { Tag = it, ToolTipText = "더블클릭하면 실행: " + it.Target };
            li.SubItems[2].ForeColor = Theme.Good;
            _found.Items.Add(li);
        }
        _found.EndUpdate();
        _found.Height = Theme.S(Math.Clamp(34 + _scan.Count * 24, 120, 420));
        Relayout();
    }

    static string Source(LaunchItem it) =>
        it.Target.StartsWith("steam://") ? "Steam" : it.Target.StartsWith("com.epicgames") ? "Epic" : "설치 정보";

    void AddTo(List<string> list, string prompt)
    {
        var n = DarkDialog.Ask(Owner, "추가", prompt);
        if (string.IsNullOrWhiteSpace(n)) return;
        n = Path.GetFileNameWithoutExtension(n.Trim());
        if (!list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
        H.Save(); LoadLists();
    }

    void RemoveFrom(DarkList view, List<string> list)
    {
        foreach (ListViewItem it in view.SelectedItems) list.Remove(it.Text);
        H.Save(); LoadLists();
    }

    void LoadLists()
    {
        _close.Items.Clear(); foreach (var a in St.Game.CloseApps) _close.Items.Add(a);
        _exes.Items.Clear(); foreach (var a in St.Game.GameExes) _exes.Items.Add(a);
        _bg.Items.Clear(); foreach (var a in St.Game.BackgroundApps) _bg.Items.Add(a);
        _fsx.Items.Clear(); foreach (var a in St.Game.FullscreenExclude) _fsx.Items.Add(a);
    }

    public override void OnShow() { LoadLists(); OnTick(); FillReport(); }

    public override void OnTick()
    {
        var st = "게임 부스트: " + H.Game.Status;
        if (_status.Text != st) _status.Text = st;
        _status.ForeColor = H.Game.Boosted ? Theme.Good : Theme.Text;
        var tt = H.Game.Boosted ? "끄기 (원래대로)" : "지금 켜기";
        if (_toggle.Text != tt) _toggle.Text = tt;
    }

    void FillReport()
    {
        var r = H.Game.Others.Last;
        _rep.BeginUpdate(); _rep.Items.Clear();
        if (r == null) _repInfo.Text = "아직 기록이 없습니다. 게임을 1분 넘게 하면 생깁니다.";
        else
        {
            _repInfo.Text = $"{r.Start:M'/'d HH:mm} {(r.Game.Length > 0 ? r.Game : "게임")} {r.Minutes}분 · 게임 CPU {r.GameCpu:0.#}% · PC Care 자신 CPU {r.SelfCpu:0.##}% (메모리 {r.SelfMemMB}MB)" +
                            (r.Others.Count == 0 ? " · 방해한 프로그램 없음" : "");
            foreach (var o in r.Others)
            {
                var it = new ListViewItem(new[] { o.Name, $"{o.AvgCpu:0.#}%", $"{o.MaxCpu:0}%", o.DiskMBps >= 0.1 ? $"{o.DiskMBps:0.#}MB/s" : "-", $"{o.MemMB}MB", o.Hint }) { Tag = o.Name, ToolTipText = o.Hint };
                if (o.AvgCpu >= 5 || o.DiskMBps >= 10) it.ForeColor = Theme.Warn;
                _rep.Items.Add(it);
            }
        }
        _rep.EndUpdate();
        Relayout();
    }
}
