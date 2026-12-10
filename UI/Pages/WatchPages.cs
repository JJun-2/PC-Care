using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>PC 건강 지킴이 (묶음 첫 화면): 온도 · 남은 공간 예측 · 디스크 건강</summary>
public sealed class PcWatchPage : Page
{
    readonly Label _temp = Theme.Lbl("", Theme.F(14f, FontStyle.Bold), Theme.Text);
    readonly Label _tempNote = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly DarkList _drives = new(("드라이브", 80), ("남은 공간", 130), ("하루 변화", 110), ("가득 찰 때", 200), ("기록", 80)) { Height = Theme.S(130) };
    readonly DarkList _health = new(("디스크", 220), ("종류", 60), ("상태", 80), ("온도", 60), ("마모", 60), ("읽기 오류", 80), ("쓰기 오류", 80), ("켜진 시간", 100)) { Height = Theme.S(120) };
    readonly Label _healthRes = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly Label _driveNote = Theme.Lbl("", Theme.Small, Theme.Sub);

    public PcWatchPage(AppHost h) : base(h, "PC 건강 지킴이",
        "PC 가 뜨거워지거나, C 드라이브가 차 가거나, 디스크가 나빠지기 시작하면 미리 알려 줍니다. 켜 두기만 하면 알아서 기록합니다. 아래 메뉴: PC 사양·상태 · 내 PC들 · 사용 패턴")
    {
        // ---- 온도 ----
        var tc = new Card("온도", null);
        tc.Add(_temp);
        tc.Add(_tempNote);
        var on = new Toggle("온도 보기·과열 알림", St.WatchTemp);
        on.CheckedChanged += (_, _) => { St.WatchTemp = on.Checked; H.Save(); ShowData(); };
        var gpuHot = Theme.Num(70, 100, St.WatchGpuHot, 70); gpuHot.ValueChanged += (_, _) => { St.WatchGpuHot = (int)gpuHot.Value; H.Save(); };
        var cpuHot = Theme.Num(70, 110, St.WatchCpuHot, 70); cpuHot.ValueChanged += (_, _) => { St.WatchCpuHot = (int)cpuHot.Value; H.Save(); };
        tc.Add(Theme.Row(on, Theme.Caption("  알림: 그래픽카드", 120), gpuHot, Theme.Caption("°C  CPU 부근", 90), cpuHot, Theme.Caption("°C 이상", 60),
            Theme.Btn("지금 읽기", async (_, _) => { await H.Watch.ReadTemps(); ShowData(); }, false, "")));
        tc.Add(Theme.Note("그래픽카드 온도는 엔비디아·AMD·인텔 모두 읽습니다 (작업 관리자 '성능' 탭에 GPU 온도가 나오는 그래픽카드). 'CPU 부근'은 Windows 가 메인보드 센서로 알려 주는 값이라 실제 CPU 온도와 다를 수 있습니다 (PC 에 따라 없음). 게임이 끝나면 '게임 끝' 알림에 게임 중 최고 온도가 같이 나옵니다."));
        Add(tc);

        // ---- 남은 공간 예측 ----
        var dc = new Card("드라이브 남은 공간 예측", "날마다 남은 공간을 기록해서, 줄어드는 속도로 언제 가득 찰지 계산합니다. 5일 넘게 기록이 쌓이면 예측이 나옵니다.");
        dc.Add(_drives);
        dc.Add(_driveNote);
        var days = Theme.Num(7, 120, St.WatchFullDays, 70); days.ValueChanged += (_, _) => { St.WatchFullDays = (int)days.Value; H.Save(); };
        dc.Add(Theme.Row(Theme.Caption("C 드라이브가", 90), days, Theme.Caption("일 안에 가득 찰 것 같으면 알림", 220),
            Theme.Btn("용량 관리", (_, _) => H.Navigate("disk"), false, ""),
            Theme.Btn("C 드라이브 옮기기", (_, _) => H.Navigate("move"), false, "")));
        Add(dc);

        // ---- 디스크 건강 ----
        var hc = new Card("디스크 건강 기록", "하루 한 번 디스크의 상태·마모·오류·온도를 기록합니다. 상태가 나빠지거나 오류가 늘기 시작하면 바로 알리고 백업을 권합니다. (마모·오류 수는 디스크와 권한에 따라 안 나올 수 있습니다)");
        hc.Add(_health);
        FlatBtn chk = null;
        chk = Theme.Btn("지금 검사", (_, _) => Run(chk, async () => { var r = await H.Watch.CheckHealthAsync(true); ShowData(); return r; }, _healthRes), false, "");
        hc.Add(Theme.Row(chk, Theme.Btn("백업 열기", (_, _) => H.Navigate("backup"), false, "")));
        hc.Add(_healthRes);
        Add(hc);

        H.Watch.Changed += OnWatch;
        Disposed += (_, _) => H.Watch.Changed -= OnWatch;
        ShowData();
    }

    void OnWatch() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(ShowData)); }
    public override void OnShow() { H.Watch.Watching = true; H.Watch.RecordDisks(); ShowData(); }
    public override void OnHide() { H.Watch.Watching = false; }

    void ShowData()
    {
        var w = H.Watch;
        if (!St.WatchTemp) { _temp.Text = "온도 보기가 꺼져 있습니다"; _temp.ForeColor = Theme.Sub; }
        else
        {
            var parts = new List<string>();
            if (w.GpuTemp is int g) parts.Add($"그래픽카드 {g}°C");
            if (w.CpuTemp is int c) parts.Add($"CPU 부근 {c}°C");
            var diskT = w.LatestHealth().Where(x => x.Temp > 0).Select(x => x.Temp!.Value).DefaultIfEmpty().Max();
            if (diskT > 0) parts.Add($"디스크 {diskT}°C");
            _temp.Text = parts.Count == 0 ? (w.TempAt == default ? "읽는 중…" : "이 PC 에서는 온도를 읽을 수 없습니다") : string.Join("   ·   ", parts);
            bool hot = w.GpuTemp >= St.WatchGpuHot || w.CpuTemp >= St.WatchCpuHot;
            _temp.ForeColor = hot ? Theme.Bad : w.GpuTemp >= St.WatchGpuHot - 10 || w.CpuTemp >= St.WatchCpuHot - 10 ? Theme.Warn : Theme.Good;
            _tempNote.Text = (w.GpuName.Length > 0 ? w.GpuName + " · " : "") + $"오늘 최고: " +
                string.Join(" · ", new[] { w.D.GpuMaxToday is int gm ? $"그래픽카드 {gm}°C" : null, w.D.CpuMaxToday is int cm ? $"CPU 부근 {cm}°C" : null }.Where(x => x != null).DefaultIfEmpty("-")) +
                (w.TempAt == default ? "" : $" · {w.TempAt:HH:mm:ss} 읽음");
        }
        _drives.BeginUpdate(); _drives.Items.Clear();
        foreach (var d in w.D.Disk.Select(x => x.Drive).Distinct().OrderBy(x => x))
        {
            var f = w.Forecast(d);
            var pts = w.D.Disk.Count(x => x.Drive == d);
            var when = f.daysLeft is int n ? $"약 {n}일 뒤 ({DateTime.Today.AddDays(n):M월 d일})" : f.perDay == null ? "기록 모으는 중" : f.perDay >= -0.05 ? "줄지 않음 (걱정 없음)" : "-";
            var it = new ListViewItem(new[] { d, $"{f.free:0.0} / {f.total:0}GB", f.perDay is double pd ? $"{pd:+0.00;-0.00}GB/일" : "-", when, $"{pts}일" });
            if (f.daysLeft is int k && k <= St.WatchFullDays) it.ForeColor = Theme.Warn;
            _drives.Items.Add(it);
        }
        _drives.EndUpdate();
        _driveNote.Text = "하루 변화가 - 면 줄어드는 중, + 면 늘어나는 중. 남은 공간이 전체의 5% 가 되는 날을 '가득 찰 때'로 봅니다.";
        _health.BeginUpdate(); _health.Items.Clear();
        foreach (var x in w.LatestHealth())
        {
            var it = new ListViewItem(new[] { x.Name, x.Media, x.Health switch { "Healthy" => "정상", "Warning" => "경고", "Unhealthy" => "고장 위험", "" => "-", _ => x.Health },
                x.Temp is int t ? $"{t}°C" : "-", x.Wear is int wr ? $"{wr}%" : "-", x.ReadErr?.ToString() ?? "-", x.WriteErr?.ToString() ?? "-", x.Hours is long hr ? $"{hr:N0}시간" : "-" });
            if (x.Health is "Warning" or "Unhealthy") it.ForeColor = Theme.Bad;
            _health.Items.Add(it);
        }
        _health.EndUpdate();
        var probs = w.Problems();
        if (_healthRes.Text.Length == 0 || probs.Count > 0)
        {
            _healthRes.Text = w.D.Health.Count == 0 ? "아직 기록이 없습니다. '지금 검사'를 누르세요." : probs.Count == 0 ? $"모두 정상 (마지막 검사 {w.D.HealthAt:M'/'d HH:mm})" : string.Join("\n", probs);
            _healthRes.ForeColor = probs.Count > 0 ? Theme.Bad : Theme.Good;
        }
        Relayout();
    }
}

/// <summary>개인정보 정리: Windows 개인정보 설정 + 브라우저 방문 기록·쿠키</summary>
public sealed class PrivacyPage : Page
{
    readonly DarkList _list = new(("설정", 260), ("지금", 90), ("설명", 520)) { Height = Theme.S(250) };
    readonly Label _res = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly Stack _browsers = new(false) { Gap = Theme.S(6) };

    public PrivacyPage(AppHost h) : base(h, "개인정보 정리",
        "Windows 가 마이크로소프트·광고에 보내는 정보를 줄이고, 브라우저 방문 기록·쿠키를 지웁니다. Windows 설정은 바꾸기 전 값을 기록해 두어 언제든 '되돌리기' 할 수 있습니다.")
    {
        Add(AdminHint("활동 기록·진단 데이터 설정"));
        var c = new Card("Windows 개인정보 설정", "'광고 ID 끄기' 같은 광고 항목은 '광고 차단' 화면에도 있습니다. 위치 정보는 날씨 기능이 쓰므로 여기서 끄지 않습니다.");
        c.Add(_list);
        FlatBtn all = null, sel = null, undo = null;
        all = Theme.Btn("모두 끄기 (추천)", (_, _) => Run(all, () => Task.FromResult(ApplyAll()), _res), true, "");
        sel = Theme.Btn("고른 것 끄기", (_, _) => Run(sel, () => Task.FromResult(Apply(Selected())), _res), false, "");
        undo = Theme.Btn("고른 것 되돌리기", (_, _) => Run(undo, () => Task.FromResult(Undo(Selected())), _res), false, "");
        c.Add(Theme.Row(all, sel, undo));
        c.Add(_res);
        Add(c);

        var bc = new Card("브라우저 방문 기록·쿠키 지우기", "쿠키를 지우면 모든 사이트에서 로그아웃됩니다 (다시 로그인하면 됨). 브라우저가 켜져 있으면 닫고 지울지 묻습니다. 캐시(임시 파일)는 '용량 관리'에서 지웁니다.");
        bc.Add(_browsers);
        Add(bc);
        Fill(); FillBrowsers();
    }

    IEnumerable<Tweak> Privacy => H.Tweaks.All.Where(t => t.Category == "개인정보" || t.Id == "ad.id");
    List<Tweak> Selected() => _list.SelectedItems.Cast<ListViewItem>().Select(i => (Tweak)i.Tag).ToList();

    string ApplyAll() => Apply(Privacy.ToList());
    string Apply(List<Tweak> l)
    {
        if (l.Count == 0) return "목록에서 고르세요 (Ctrl·Shift 로 여러 개)";
        int ok = 0, admin = 0, locked = 0;
        foreach (var t in l)
        {
            if (!H.Tweaks.CanApply(t)) { admin++; continue; }
            if (H.Tweaks.IsLocked(t)) { locked++; continue; }
            if (H.Tweaks.Apply(t)) ok++;
        }
        Fill();
        return $"{ok}개 껐습니다" + (admin > 0 ? $" · 관리자 권한이 필요한 {admin}개는 건너뜀 (위 '관리자로 다시 실행')" : "") + (locked > 0 ? $" · '내 설정 유지'로 잠근 {locked}개는 건너뜀" : "");
    }
    string Undo(List<Tweak> l)
    {
        if (l.Count == 0) return "목록에서 고르세요";
        int ok = l.Count(t => H.Tweaks.Undo(t));
        Fill();
        return $"{ok}개를 원래대로 되돌렸습니다";
    }

    void Fill()
    {
        _list.BeginUpdate(); _list.Items.Clear();
        foreach (var t in Privacy)
        {
            var st = H.Tweaks.State(t);
            var it = new ListViewItem(new[] { t.Title, st == TweakState.Applied ? "꺼짐 ✔" : st == TweakState.Locked ? "내 설정 유지" : "켜져 있음", t.Desc + (t.Admin ? " (관리자)" : "") }) { Tag = t };
            it.ForeColor = st == TweakState.Applied ? Theme.Good : Theme.Text;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
    }

    void FillBrowsers()
    {
        foreach (Control x in _browsers.Controls.Cast<Control>().ToList()) x.Dispose();
        _browsers.Controls.Clear();
        var list = PrivacyService.Browsers();
        if (list.Count == 0) _browsers.Add(Theme.Lbl("크롬·엣지·웨일·파이어폭스를 찾지 못했습니다.", Theme.Base, Theme.Sub));
        foreach (var b in list)
        {
            var br = b;
            var hist = new Toggle("방문 기록", !b.Firefox) { Enabled = !b.Firefox };
            var cook = new Toggle("쿠키 (로그아웃됨)", false);
            var res = Theme.Lbl("", Theme.Small, Theme.Sub);
            FlatBtn go = null;
            go = Theme.Btn("지우기", (_, _) => Run(go, async () =>
            {
                if (!hist.Checked && !cook.Checked) return "지울 것을 고르세요";
                if (br.Running)
                {
                    if (!DarkDialog.Confirm(FindForm(), br.Name, $"{br.Name} 이(가) 켜져 있습니다. 닫고 지울까요? (열려 있던 탭은 브라우저를 다시 켤 때 복원할 수 있습니다)", "닫고 지우기", "취소")) return "취소했습니다";
                    await PrivacyService.CloseAsync(br);
                }
                return await Task.Run(() => PrivacyService.Clean(br, hist.Checked, cook.Checked));
            }, res), false, "");
            _browsers.Add(Theme.Row(Theme.Caption(b.Name + (b.Profiles.Count > 1 ? $" (프로필 {b.Profiles.Count}개)" : ""), 170), hist, cook, go));
            _browsers.Add(res);
        }
        Relayout();
    }

    public override void OnShow() => Fill();
}

/// <summary>지운 프로그램 찌꺼기: 남은 폴더 · 실행 파일이 없는 시작 항목 · 예약 작업</summary>
public sealed class LeftoverPage : Page
{
    readonly DarkList _list = new(("지워도 되나", 110), ("종류", 90), ("이름", 220), ("크기", 80), ("마지막으로 바뀜", 110), ("위치", 380)) { Height = Theme.S(320), CheckBoxes = true, SaveKey = "leftover.list" };
    readonly Label _res = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly Label _info = Theme.Lbl("줄을 누르면 지워도 되는지와 그 이유가 나옵니다.", Theme.Base, Theme.Sub);
    List<Leftover> _items = new();
    readonly Dictionary<Leftover, (string v, string why)> _verdict = new();

    static readonly string[] UserFiles = { ".doc", ".docx", ".hwp", ".hwpx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".jpg", ".jpeg", ".png", ".psd", ".mp4", ".mov", ".zip", ".pst", ".txt", ".csv", ".sav", ".db", ".sqlite", ".kdbx", ".pfx", ".der", ".key" };

    /// <summary>지워도 되나: remove(지워도 됨) · check(확인 후) · keep(지우지 마세요) + 이유</summary>
    static (string v, string why) Judge(Leftover x)
    {
        if (x.Kind != "folder")
            return ("remove", "실행할 파일이 이미 없는 고장 난 항목입니다. 지워도 아무 영향이 없습니다.");
        var info = ProgramKb.Of(x.Name, "", x.Path);
        if (info.Verdict == "keep" && info.Role.Length > 0)
            return ("keep", $"{info.Role} 쪽 폴더로 보입니다. 다른 프로그램이 쓸 수 있어 지우지 마세요.");
        try
        {
            int files = 0, user = 0, exe = 0; string sample = "";
            foreach (var f in Directory.EnumerateFiles(x.Path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (++files > 3000) break;
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (UserFiles.Contains(ext)) { user++; if (sample.Length == 0) sample = Path.GetFileName(f); }
                if (ext is ".exe" or ".dll" or ".sys") exe++;
            }
            int months = (int)((DateTime.Now - x.Changed).TotalDays / 30);
            if (files == 0) return ("remove", "빈 폴더입니다.");
            if (user > 0) return ("check", $"문서·사진·저장 파일로 보이는 것이 {user}개 있습니다 (예: {sample}). 필요한 파일이 없는지 '폴더 열어 보기'로 확인한 뒤 지우세요.");
            if (info.Risk == 2 || info.Verdict == "check" && info.Role.Length > 0) return ("check", $"{info.Role} 쪽 폴더로 보입니다. 그 프로그램을 더 안 쓰면 지워도 됩니다.");
            if (months >= 6) return ("remove", $"{months}개월 넘게 바뀐 적 없고 문서·사진 같은 내 파일이 없습니다. 설치된 프로그램과도 이름이 안 맞습니다. 휴지통으로 가니 되살릴 수 있습니다.");
            return ("check", $"내 파일은 없지만 {Math.Max(2, months)}개월 전에 바뀌었습니다. 이름을 보고 지운 프로그램이 맞으면 지우세요." + (exe > 0 ? " (실행 파일이 남아 있음)" : ""));
        }
        catch { return ("check", "폴더 안을 읽지 못했습니다. 이름을 보고 판단하세요."); }
    }

    public LeftoverPage(AppHost h) : base(h, "지운 프로그램 찌꺼기",
        "프로그램을 지운 뒤 남은 폴더, 실행 파일이 없어진 시작 항목·예약 작업을 찾고, 하나하나 지워도 되는지 알려 줍니다. 지운 폴더는 휴지통으로 가서 되살릴 수 있습니다.")
    {
        Add(AdminHint("모든 사용자용 시작 항목·예약 작업 지우기"));
        var c = new Card("찾은 것", null);
        FlatBtn scan = null, del = null, all = null;
        scan = Theme.Btn("찾기", (_, _) => Run(scan, async () =>
        {
            _items = await LeftoverService.ScanAsync(H.Apps, s => BeginInvoke(new Action(() => { _res.Text = s; _res.ForeColor = Theme.Sub; Relayout(); })));
            BeginInvoke(new Action(() => { _res.Text = "지워도 되는지 살펴보는 중…"; Relayout(); }));
            var judged = await Task.Run(() => _items.Select(x => (x, j: Judge(x))).ToList());
            _verdict.Clear(); foreach (var (x, j) in judged) _verdict[x] = j;
            Fill();
            int ok = _verdict.Values.Count(v => v.v == "remove");
            return _items.Count == 0 ? "찌꺼기를 찾지 못했습니다. 깨끗합니다!" : $"{_items.Count}개 찾았습니다 — 지워도 됨 {ok}개 · 확인 후 {_verdict.Values.Count(v => v.v == "check")}개 · 지우지 마세요 {_verdict.Values.Count(v => v.v == "keep")}개. '지워도 됨'은 체크해 두었습니다.";
        }, _res), true, "");
        del = Theme.Btn("체크한 것 지우기", (_, _) => Run(del, async () =>
        {
            var sel = _list.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (Leftover)i.Tag).ToList();
            if (sel.Count == 0) return "지울 것에 체크하세요";
            return await Remove(sel);
        }, _res), false, "\uE74D");
        all = Theme.Btn("전체 지우기", (_, _) => Run(all, async () =>
        {
            var sel = _items.Where(x => V(x) != "keep").ToList();
            if (sel.Count == 0) return "지울 것이 없습니다";
            int check = sel.Count(x => V(x) == "check");
            if (check > 0 && !DarkDialog.Confirm(FindForm(), "전체 지우기", $"'확인 후' 항목 {check}개도 같이 지웁니다 (문서·사진이 든 폴더가 있을 수 있음). 휴지통으로 가니 되살릴 수 있습니다. 계속할까요?\n('지우지 마세요' 항목은 빼고 지웁니다)")) return "취소했습니다";
            return await Remove(sel, confirm: check == 0);
        }, _res), false, "\uE74D");
        c.Add(Theme.Row(scan,
            Theme.Btn("'지워도 됨' 모두 체크", (_, _) => { foreach (ListViewItem it in _list.Items) it.Checked = V((Leftover)it.Tag) == "remove"; }, false, "\uE73A"),
            Theme.Btn("체크 해제", (_, _) => { foreach (ListViewItem it in _list.Items) it.Checked = false; }, false, "")));
        c.Add(_list);
        c.Add(_info);
        c.Add(Theme.Row(del, all, Theme.Btn("폴더 열어 보기", (_, _) =>
        {
            if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is Leftover x)
            {
                var p = x.Kind == "folder" ? x.Path : Path.GetDirectoryName(x.Path);
                if (Directory.Exists(p)) Shell.OpenFolder(p); else DarkDialog.Info(FindForm(), "폴더", "그 폴더는 이미 없습니다 (그래서 고장 난 항목입니다).");
            }
        }, false, ""), Theme.Btn("칸 너비 원래대로", (_, _) => _list.ResetWidths(), false, "")));
        c.Add(_res);
        c.Add(Theme.Note("'전체 지우기'는 '지우지 마세요'를 빼고 모두 지웁니다. 폴더는 휴지통으로 가므로 실수해도 되살릴 수 있습니다."));
        Add(c);
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not Leftover x) return;
            var (v, why) = _verdict.TryGetValue(x, out var j) ? j : ("check", "");
            _info.Text = $"{x.Name} — {(v == "remove" ? "지워도 됨" : v == "keep" ? "지우지 마세요" : "확인 후 지우기")}\n{why}\n위치: {x.Path}";
            Relayout();
        };
    }

    string V(Leftover x) => _verdict.TryGetValue(x, out var j) ? j.v : "check";

    async Task<string> Remove(List<Leftover> sel, bool confirm = true)
    {
        if (confirm && !DarkDialog.Confirm(FindForm(), "찌꺼기 지우기", $"{sel.Count}개를 지울까요?\n" + string.Join("\n", sel.Take(8).Select(x => $"· {x.Name} ({x.Path})")) + (sel.Count > 8 ? $"\n… 외 {sel.Count - 8}개" : "") + "\n\n폴더는 휴지통으로 갑니다.")) return "취소했습니다";
        var r = await LeftoverService.RemoveAsync(sel);
        _items.RemoveAll(sel.Contains);
        Fill();
        return r;
    }

    void Fill()
    {
        _list.BeginUpdate(); _list.Items.Clear();
        foreach (var x in _items.OrderBy(x => V(x) switch { "remove" => 0, "check" => 1, _ => 2 }).ThenBy(x => x.Kind != "folder").ThenByDescending(x => x.Bytes))
        {
            var kind = x.Kind switch { "folder" => x.Detail, "run" => "시작 항목", _ => "예약 작업" };
            var v = V(x);
            var it = new ListViewItem(new[] { v == "remove" ? "지워도 됨" : v == "keep" ? "지우지 마세요" : "확인 후", kind, x.Name, x.Kind == "folder" ? (x.Bytes >= 1e9 ? $"{x.Bytes / 1e9:0.0}GB" : $"{x.Bytes / 1e6:0}MB") : "-",
                x.Kind == "folder" ? x.Changed.ToString("yyyy-MM-dd") : "-", x.Path }) { Tag = x, Checked = v == "remove", UseItemStyleForSubItems = false };
            foreach (ListViewItem.ListViewSubItem si in it.SubItems) si.ForeColor = Theme.Text;
            it.SubItems[0].ForeColor = v == "remove" ? Theme.Good : v == "keep" ? Theme.Bad : Theme.Warn;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
        Relayout();
    }
}

/// <summary>내 PC들 한눈에 (같은 네이버 캘린더·클라우드 폴더로 맞추는 PC 끼리)</summary>
public sealed class MyPcsPage : Page
{
    readonly DarkList _list = new(("PC", 150), ("마지막 연결", 120), ("C 남은 공간", 130), ("가득 찰 때", 100), ("마지막 백업", 120), ("업데이트", 80), ("디스크", 70), ("오늘 최고 온도", 110), ("확인할 것", 360)) { Height = Theme.S(200) };
    readonly Label _res = Theme.Lbl("", Theme.Base, Theme.Sub);

    public MyPcsPage(AppHost h) : base(h, "내 PC들",
        "집·회사 PC 처럼 PC Care 를 쓰는 내 PC 들의 상태를 한눈에 봅니다. '일정·메모' 화면의 '여러 PC 일정 맞추기'(방법 1 네이버 캘린더 또는 방법 2 클라우드 폴더)를 켜 둔 PC 끼리 30분마다 상태를 주고받습니다. 다른 PC 에 문제가 생기면(백업 2주 넘음, C 드라이브 부족 등) 알려 줍니다.")
    {
        var c = new Card("PC 상태", null);
        c.Add(_list);
        FlatBtn sync = null;
        sync = Theme.Btn("지금 주고받기", (_, _) => Run(sync, async () => { var r = await H.Watch.ShareStatusAsync(); Fill(); return r; }, _res), true, "");
        c.Add(Theme.Row(sync, Theme.Btn("일정·메모 (맞추기 설정)", (_, _) => H.Navigate("planner"), false, ""),
            Theme.Btn("목록에서 고른 PC 빼기", (_, _) =>
            {
                foreach (ListViewItem it in _list.SelectedItems) if (it.Tag is PcStatus s && s.Machine != Environment.MachineName) H.Watch.D.Others.Remove(s.Machine);
                Fill();
            }, false, "")));
        c.Add(_res);
        Add(c);
        H.Watch.Changed += OnW;
        Disposed += (_, _) => H.Watch.Changed -= OnW;
        Fill();
    }
    void OnW() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Fill)); }
    public override void OnShow() => Fill();

    void Fill()
    {
        _list.BeginUpdate(); _list.Items.Clear();
        foreach (var s in H.Watch.AllPcs())
        {
            bool me = s.Machine == Environment.MachineName;
            var ago = DateTime.UtcNow - s.Updated;
            var seen = me ? "이 PC" : ago.TotalMinutes < 60 ? $"{(int)ago.TotalMinutes}분 전" : ago.TotalDays < 1 ? $"{(int)ago.TotalHours}시간 전" : $"{(int)ago.TotalDays}일 전";
            var issues = me ? PcWatchService.IssuesOf(s).Concat(s.Issues).Distinct().ToList() : s.Issues;
            var it = new ListViewItem(new[]
            {
                s.Machine + (me ? " (지금)" : ""), seen,
                s.CTotalGB > 0 ? $"{s.CFreeGB:0}GB ({s.CFreeGB * 100 / s.CTotalGB:0}%)" : "-",
                s.DaysToFull is int d ? $"약 {d}일 뒤" : "-",
                !s.BackupSet ? "설정 안 함" : s.LastBackup is DateTime b ? b.ToString("M'/'d HH:mm") : "안 함",
                s.Updates?.ToString() ?? "-", s.DiskHealth.Length == 0 ? "-" : s.DiskHealth,
                s.MaxTempToday is int t ? $"{t}°C" : "-",
                issues.Count == 0 ? "없음" : string.Join(" · ", issues)
            }) { Tag = s, ToolTipText = issues.Count == 0 ? "" : string.Join("\n", issues) };
            it.ForeColor = issues.Count > 0 ? Theme.Warn : !me && ago.TotalDays > 7 ? Theme.Sub : Theme.Text;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
        if (_res.Text.Length == 0)
            _res.Text = !H.PlanSync.Enabled && !H.CalDav.Enabled ? "지금은 다른 PC 와 연결돼 있지 않습니다. '일정·메모' 화면 아래 '여러 PC 일정 맞추기'를 켜세요." : "";
        Relayout();
    }
}
