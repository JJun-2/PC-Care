using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>C 드라이브 공간 확보: 다른 드라이브로 옮기기</summary>
public sealed class MovePage : Page
{
    readonly Meter _c = new() { Label = "C 드라이브", BackColor = Theme.Card };
    readonly Label _advice = Theme.Lbl("");
    readonly Label _drivesInfo = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly ComboBox _target;
    readonly TextBox _dest;
    readonly DarkList _known = new(("개인 폴더", 110), ("지금 위치", 380), ("크기", 100), ("상태", 120)) { Height = Theme.S(205) };
    readonly DarkList _big = new(("폴더", 260), ("크기", 100), ("전체 경로", 420)) { Height = Theme.S(300) };
    readonly DarkList _moved = new(("옮긴 폴더", 160), ("원래 위치", 300), ("옮긴 곳", 300), ("크기", 90)) { Height = Theme.S(160) };
    readonly TextBox _root;
    /// <summary>칸마다 버튼 바로 아래에 보이는 진행 막대·진행 글·결과</summary>
    sealed class Line
    {
        public readonly Meter Bar = new() { Label = "", Compact = true, BackColor = Theme.Card, Height = Theme.S(18), Visible = false };
        public readonly Label Prog = Theme.Lbl("", Theme.Small, Theme.Sub);
        public readonly Label Res = Theme.Lbl("", Theme.Base, Theme.Good);
        public void AddTo(Card c) { c.Add(Bar); c.Add(Prog); c.Add(Res); }
    }
    readonly Line _l1 = new(), _l2 = new(), _l3 = new(), _l4 = new();
    Label _res => _l2.Res;
    List<DriveInfo> _drives = new();
    CancellationTokenSource _cts;

    public MovePage(AppHost h) : base(h, "C 드라이브 옮기기",
        "C 드라이브(Windows 가 있는 곳)는 여유 공간이 15% 이상 있어야 업데이트와 가상 메모리가 잘 동작합니다. 큰 파일·폴더를 다른 드라이브로 옮겨서 공간을 만듭니다.")
    {
        // ---- 상태 ----
        var st = new Card("지금 상태", null);
        st.Add(_c);
        st.Add(_advice);
        st.Add(_drivesInfo);
        _target = Theme.Combo(Array.Empty<string>(), 380);
        _target.SelectedIndexChanged += (_, _) =>
        {
            if (_target.SelectedIndex >= 0 && _target.SelectedIndex < _drives.Count)
            {
                var root = _drives[_target.SelectedIndex].Name;
                // 고른 폴더가 다른 드라이브면 그 드라이브의 기본 폴더로
                if (string.IsNullOrWhiteSpace(_dest.Text) || !_dest.Text.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    _dest.Text = Path.Combine(root, "옮긴폴더");
            }
        };
        st.Add(Theme.Row(Theme.Caption("옮길 드라이브", 110), _target,
            Theme.Btn("새로 고침", (_, _) => LoadAll(), false, "\uE72C")));
        _dest = Theme.Input(St.MoveDestFolder, 380);
        _dest.Height = Theme.S(28);
        _dest.PlaceholderText = @"예: D:\옮긴폴더  또는  D:\게임";
        _dest.Leave += (_, _) => { St.MoveDestFolder = _dest.Text.Trim(); H.Save(); };
        var pickDest = Theme.Btn("폴더 고르기", (_, _) =>
        {
            using var fd = new FolderBrowserDialog { Description = "옮길 곳 폴더를 고르세요 (C 드라이브가 아닌 곳)", SelectedPath = Directory.Exists(_dest.Text) ? _dest.Text : (_drives.FirstOrDefault()?.Name ?? ""), ShowNewFolderButton = true };
            if (fd.ShowDialog(Owner) == DialogResult.OK) { _dest.Text = fd.SelectedPath; St.MoveDestFolder = fd.SelectedPath; H.Save(); }
        }, false, "\uE8B7");
        pickDest.Tip = "옮길 곳을 드라이브 안의 원하는 폴더로 고릅니다. '새 폴더 만들기'도 됩니다.";
        st.Add(Theme.Row(Theme.Caption("옮길 곳 폴더", 110), _dest, pickDest));
        st.Add(Theme.Note("개인 폴더는 이 폴더 안에 Desktop·Documents… 이름으로, 큰 폴더는 원래 이름 그대로(예: 옮길 곳\\Palworld.v0.3.6) 들어갑니다."));

        Add(st);

        // ---- 1. 개인 폴더 ----
        var c1 = new Card("1. 개인 폴더 옮기기 (가장 안전, 추천)", "바탕화면·문서·다운로드·사진·동영상·음악을 다른 드라이브로 옮깁니다. Windows 공식 방법이라 모든 프로그램이 새 위치를 그대로 씁니다. 언제든 되돌릴 수 있습니다.");
        c1.Add(_known);
        var mv = Theme.Btn("선택한 폴더 옮기기", null, true, "\uE8DE");
        mv.Tip = "선택한 개인 폴더를 고른 드라이브의 '사용자폴더' 아래로 옮깁니다 (여러 개 선택 가능).";
        mv.Click += (_, _) => RunKnown(mv, false, _l1);
        var back = Theme.Btn("원래 위치로 되돌리기", null, false, "\uE7A7");
        back.Tip = "선택한 개인 폴더를 C 드라이브의 원래 위치로 되돌립니다.";
        back.Click += (_, _) => RunKnown(back, true, _l1);
        c1.Add(Theme.Row(mv, back, StopBtn()));
        _l1.AddTo(c1);
        c1.Add(Theme.Note("옮기는 동안 그 폴더의 파일을 열어 둔 프로그램은 닫아 주세요. OneDrive 가 백업 중인 폴더는 OneDrive 설정에서 백업을 끈 뒤 옮기세요."));
        Add(c1);

        // ---- 2. 큰 폴더 ----
        var c2 = new Card("2. 큰 폴더 옮기기 (연결 유지)", "게임·프로그램 데이터처럼 큰 폴더를 다른 드라이브로 옮기고 원래 자리에 '연결'을 남깁니다. 프로그램은 원래 경로 그대로 찾아가므로 다시 설치할 필요가 없습니다.");
        _root = Theme.Input(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 420);
        _root.Height = Theme.S(28);
        var scan = Theme.Btn("큰 폴더 찾기", null, true, "\uE721");
        scan.Tip = "고른 폴더 안의 하위 폴더 크기를 재서 큰 순서로 보여줍니다.";
        scan.Click += (_, _) => Scan(scan);
        c2.Add(Theme.Row(_root,
            Theme.Btn("폴더 고르기", (_, _) =>
            {
                using var fd = new FolderBrowserDialog { SelectedPath = _root.Text };
                if (fd.ShowDialog(Owner) == DialogResult.OK) _root.Text = fd.SelectedPath;
            }, false, "\uE8B7"), scan));
        c2.Add(Theme.Row(
            Quick("사용자 폴더", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            Quick("AppData\\Local", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            Quick("Program Files", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
            Quick("Program Files (x86)", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)),
            Quick("C:\\ 전체", SysInfo.SystemDrive)));
        c2.Add(_big);
        _big.DoubleClick += (_, _) => { if (_big.SelectedItems.Count > 0) { _root.Text = (string)_big.SelectedItems[0].Tag; Scan(scan); } };
        var move = Theme.Btn("선택한 폴더 옮기기", null, true, "\uE8DE");
        move.Tip = "목록에서 고른 폴더를(고른 게 없으면 위 칸에 적힌 폴더를) 다른 드라이브로 옮기고 원래 자리에 연결을 남깁니다.";
        move.Click += (_, _) => RunBig(move);
        var open = Theme.Btn("탐색기에서 보기", (_, _) => { if (_big.SelectedItems.Count > 0) Shell.OpenFolder((string)_big.SelectedItems[0].Tag); }, false, "\uE838");
        c2.Add(Theme.Row(move, open, StopBtn()));
        _l2.AddTo(c2);
        c2.Add(Theme.Note("더블클릭하면 그 폴더 안으로 들어가서 다시 찾습니다. Windows·Program Files 자체·사용자 폴더 자체 같은 기본 폴더는 막혀 있고, 그 안의 큰 하위 폴더(예: 게임 하나)를 옮기면 됩니다. 옮기기 전에 그 폴더를 쓰는 프로그램을 꼭 끄세요."));
        Add(c2);

        // ---- 옮긴 기록 ----
        var c3 = new Card("옮긴 폴더 기록", "여기 있는 폴더는 언제든 원래대로 되돌릴 수 있습니다.");
        c3.Add(_moved);
        var undo = Theme.Btn("선택한 것 되돌리기", null, false, "\uE7A7");
        undo.Click += (_, _) => RunUndo(undo, _l3);
        c3.Add(Theme.Row(undo, Theme.Btn("옮긴 곳 열기", (_, _) =>
        {
            if (_moved.SelectedItems.Count > 0) Shell.OpenFolder(((MovedFolder)_moved.SelectedItems[0].Tag).Target);
        }, false, "\uE838"), StopBtn()));
        _l3.AddTo(c3);
        Add(c3);

        // ---- 3. 그 밖에 ----
        var c4 = new Card("3. 그 밖에 C 드라이브 공간 만들기", null);
        var hib = MoveService.HiberSize();
        var hb = Theme.Btn($"최대 절전 파일 끄기{(hib > 0 ? $" ({SysInfo.Size(hib)} 확보)" : "")}", null, false, "\uE708");
        hb.Tip = "hiberfil.sys 를 지웁니다. 최대 절전 모드와 '빠른 시작'을 못 쓰게 됩니다 (데스크탑은 대부분 상관없음). 관리자 권한 필요.";
        var other = Result();
        hb.Click += (_, _) =>
        {
            if (!SysInfo.IsAdmin) { other.Text = "관리자 모드에서 해 주세요 (제목줄 '관리자 모드')."; other.ForeColor = Theme.Warn; Relayout(); return; }
            if (!DarkDialog.Confirm(Owner, "최대 절전 끄기", "최대 절전 모드와 빠른 시작을 끄고 hiberfil.sys 를 지웁니다. 노트북에서 최대 절전을 쓰신다면 하지 마세요. 진행할까요?")) return;
            Run(hb, async () => { await Shell.Run("powercfg.exe", "/h off"); return "최대 절전 파일을 껐습니다. 되돌리려면 관리자 명령 프롬프트에서 powercfg /h on"; }, other);
        };
        var wu = Theme.Btn("Windows 업데이트 찌꺼기 정리", null, false, "\uE895");
        wu.Tip = "설치가 끝난 업데이트의 옛 구성요소를 정리합니다 (DISM). 5~20분, 관리자 권한 필요.";
        wu.Click += (_, _) =>
        {
            if (!SysInfo.IsAdmin) { other.Text = "관리자 모드에서 해 주세요."; other.ForeColor = Theme.Warn; Relayout(); return; }
            Run(wu, async () =>
            {
                long before = new DriveInfo(SysInfo.SystemDrive).AvailableFreeSpace;
                await Shell.Run("DISM.exe", "/Online /Cleanup-Image /StartComponentCleanup");
                long after = new DriveInfo(SysInfo.SystemDrive).AvailableFreeSpace;
                return $"정리 끝: {SysInfo.Size(Math.Max(0, after - before))} 확보";
            }, other);
        };
        c4.Add(Theme.Row(hb, wu,
            Tip(Theme.Btn("새 앱·파일 저장 위치 바꾸기", (_, _) => Shell.Open("ms-settings:savelocations"), false, "\uE713"), "새로 설치할 앱, 새 문서·사진 등을 처음부터 다른 드라이브에 저장하게 합니다."),
            Tip(Theme.Btn("용량 관리로", (_, _) => H.Navigate("disk"), false, "\uEDA2"), "임시 파일·캐시 정리, 큰 파일 찾기")));
        c4.Add(other);
        c4.Add(Theme.Note("게임은 Steam·Epic 등 런처의 '설치 폴더 옮기기' 기능을 써도 됩니다 (Steam: 설정 > 저장 공간)."));
        Add(c4);
    }

    static FlatBtn Tip(FlatBtn b, string t) { b.Tip = t; return b; }

    FlatBtn StopBtn()
    {
        var b = Theme.Btn("멈추기", (_, _) => _cts?.Cancel(), false, "\uE71A");
        b.Tip = "진행 중인 옮기기를 멈춥니다. 큰 폴더 옮기기는 원래대로 되돌립니다.";
        return b;
    }

    static void Say(Line l, string text, Color c) { l.Res.Text = text; l.Res.ForeColor = c; }

    FlatBtn Quick(string name, string path)
    {
        var b = Theme.Btn(name, (_, _) => _root.Text = path);
        b.Font = Theme.Small; b.Height = Theme.S(28);
        b.Tip = path;
        return b;
    }

    /// <summary>옮길 곳 폴더 확인. 문제가 있으면 l 에 이유를 쓰고 null</summary>
    string Dest(Line l)
    {
        var d = _dest.Text.Trim().Trim('"');
        var why = MoveService.CheckDest(d);
        if (why != null) { Say(l, why, Theme.Warn); Relayout(); return null; }
        d = Path.GetFullPath(d);
        St.MoveDestFolder = d; H.Save();
        return d;
    }

    IProgress<(int, string)> NewProgress(Line l)
    {
        l.Bar.Visible = true; l.Bar.Set(0, "0%"); l.Prog.Text = "준비 중..."; l.Res.Text = ""; Relayout();
        return new Progress<(int pct, string msg)>(p =>
        {
            l.Bar.Set(Math.Clamp(p.pct, 0, 100), $"{Math.Clamp(p.pct, 0, 100)}%");
            l.Prog.Text = p.msg;
            H.SetProgress(p.pct, p.msg);
        });
    }

    void Done(Line l) { l.Bar.Visible = false; l.Prog.Text = ""; Relayout(); }

    void RunKnown(FlatBtn b, bool restore, Line l)
    {
        var sel = _known.SelectedItems.Cast<ListViewItem>().Select(i => (KnownFolder)i.Tag).ToList();
        if (sel.Count == 0) { Say(l, "위 목록에서 옮길 개인 폴더를 먼저 클릭해서 선택하세요 (Ctrl 을 누르고 클릭하면 여러 개).", Theme.Warn); Relayout(); return; }
        string root = restore ? null : Dest(l);
        if (!restore && root == null) return;
        var names = string.Join(", ", sel.Select(k => k.Name));
        if (!DarkDialog.Confirm(Owner, restore ? "원래 위치로" : "개인 폴더 옮기기",
            restore ? $"{names} 을(를) C 드라이브 원래 위치로 되돌릴까요?" : $"{names} 을(를) {root} 로 옮길까요?\n그 폴더의 파일을 열어 둔 프로그램은 먼저 닫아 주세요.")) return;
        _cts = new CancellationTokenSource();
        var prog = NewProgress(l);
        Run(b, async () =>
        {
            var lines = new List<string>();
            try
            {
                foreach (var k in sel)
                    lines.Add(restore ? await H.Mover.RestoreKnownAsync(k, prog, _cts.Token) : await H.Mover.MoveKnownAsync(k, root, prog, _cts.Token));
            }
            catch (OperationCanceledException) { lines.Add("멈췄습니다."); }
            Done(l); LoadAll();
            return string.Join("\n", lines);
        }, l.Res);
    }

    void Scan(FlatBtn b)
    {
        var root = _root.Text.Trim();
        if (!Directory.Exists(root)) { Say(_l2, "그 폴더가 없습니다. 경로를 확인하세요.", Theme.Warn); Relayout(); return; }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Run(b, async () =>
        {
            _l2.Prog.Text = "크기 계산 중...";
            List<FolderSize> list;
            try { list = await Task.Run(() => MoveService.SubfolderSizes(root, s => BeginInvoke(new Action(() => _l2.Prog.Text = s)), ct), ct); }
            catch (OperationCanceledException) { _l2.Prog.Text = ""; return "멈췄습니다."; }
            _big.BeginUpdate(); _big.Items.Clear();
            foreach (var f in list.Take(60))
            {
                var why = MoveService.Blocked(f.Path);
                var it = new ListViewItem(new[] { (f.IsLink ? "↪ " : "") + f.Name, f.IsLink ? "옮겨짐" : SysInfo.Size(f.Bytes), f.Path })
                { Tag = f.Path, ToolTipText = why ?? "옮길 수 있음 · 더블클릭하면 안으로 들어가서 찾기" };
                if (why != null) it.ForeColor = Theme.Sub;
                _big.Items.Add(it);
            }
            _big.EndUpdate();
            _l2.Prog.Text = "";
            if (list.Count == 0) return $"{root} 안에는 하위 폴더가 없습니다. 이 폴더 자체를 옮기려면 목록에서 아무것도 고르지 말고 '선택한 폴더 옮기기'를 누르세요.";
            return $"{root} 안의 폴더 {list.Count}개 · 합계 {SysInfo.Size(list.Sum(x => x.Bytes))} (회색은 옮길 수 없는 기본 폴더)";
        }, _res);
    }

    void RunBig(FlatBtn b)
    {
        // 목록에서 고른 폴더, 없으면 위 칸에 적힌 폴더
        string src = _big.SelectedItems.Count > 0 ? (string)_big.SelectedItems[0].Tag : _root.Text.Trim().Trim('"');
        if (string.IsNullOrEmpty(src) || !Directory.Exists(src)) { Say(_l2, "옮길 폴더를 위 칸에 적거나('폴더 고르기'), '큰 폴더 찾기' 후 목록에서 고르세요.", Theme.Warn); Relayout(); return; }
        var why = MoveService.Blocked(src);
        if (why != null) { Say(_l2, $"{src}\n→ {why}", Theme.Warn); Relayout(); return; }
        var root = Dest(_l2);
        if (root == null) return;
        if (!DarkDialog.Confirm(Owner, "폴더 옮기기",
            $"{src}\n→ {Path.Combine(root, Path.GetFileName(src))} 로 옮기고, 원래 자리에 연결을 남깁니다.\n\n이 폴더를 쓰는 프로그램(게임·런처 등)을 모두 끄셨나요?\n크기에 따라 몇 분~수십 분 걸릴 수 있습니다.")) return;
        _cts = new CancellationTokenSource();
        var prog = NewProgress(_l2);
        Run(b, async () => { var r = await H.Mover.MoveWithLinkAsync(src, root, prog, _cts.Token); Done(_l2); LoadAll(); return r; }, _l2.Res);
    }

    void RunUndo(FlatBtn b, Line l)
    {
        if (_moved.SelectedItems.Count == 0 || _moved.SelectedItems[0].Tag is not MovedFolder m)
        { Say(l, "되돌릴 항목을 목록에서 선택하세요.", Theme.Warn); Relayout(); return; }
        if (!DarkDialog.Confirm(Owner, "되돌리기", $"{m.Name} 을(를) 원래 위치({m.Source})로 되돌릴까요?\n쓰고 있는 프로그램은 먼저 닫아 주세요.")) return;
        _cts = new CancellationTokenSource();
        var prog = NewProgress(l);
        Run(b, async () =>
        {
            string r;
            if (m.Kind == "known")
            {
                var k = MoveService.Known.FirstOrDefault(x => x.Name == m.Name);
                r = k == null ? "알 수 없는 폴더입니다." : await H.Mover.RestoreKnownAsync(k, prog, _cts.Token);
            }
            else r = await H.Mover.RestoreLinkAsync(m, prog, _cts.Token);
            Done(l); LoadAll();
            return r;
        }, l.Res);
    }

    void LoadAll()
    {
        var c = new DriveInfo(SysInfo.SystemDrive);
        double used = 100.0 * (c.TotalSize - c.AvailableFreeSpace) / Math.Max(1, c.TotalSize);
        double freePct = 100 - used;
        _c.Set(used, $"남은 공간 {SysInfo.Gb(c.AvailableFreeSpace)} / {SysInfo.Gb(c.TotalSize)} ({freePct:0}%)");
        long need = (long)(c.TotalSize * 0.15) - c.AvailableFreeSpace;
        _advice.Text = freePct >= 15 ? "✔ C 드라이브 여유 공간이 충분합니다." : $"⚠ C 드라이브 여유가 {freePct:0}% 입니다. 15% 가 되려면 약 {SysInfo.Gb(need)} 더 비워야 합니다.";
        _advice.ForeColor = freePct >= 15 ? Theme.Good : freePct >= 8 ? Theme.Warn : Theme.Bad;

        _drives = MoveService.TargetDrives();
        int sel = _target.SelectedIndex;
        _target.Items.Clear();
        foreach (var d in _drives) _target.Items.Add($"{d.Name}  {d.VolumeLabel}  · 남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)} ({d.DriveFormat})");
        if (_drives.Count > 0)
        {
            int want = sel >= 0 ? sel : Math.Max(0, _drives.FindIndex(d => !string.IsNullOrEmpty(St.MoveDestFolder) && St.MoveDestFolder.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)));
            _target.SelectedIndex = Math.Clamp(want, 0, _drives.Count - 1);
        }
        _drivesInfo.Text = _drives.Count == 0 ? "다른 드라이브(D: 등)가 없습니다. 외장 하드는 빼면 파일을 못 쓰므로 옮길 곳으로 쓰지 않습니다." : "";

        _known.BeginUpdate(); _known.Items.Clear();
        foreach (var k in MoveService.Known)
        {
            var p = MoveService.PathOf(k) ?? "";
            bool onC = MoveService.OnSystemDrive(p);
            var it = new ListViewItem(new[] { k.Name, p, "…", onC ? "C 드라이브" : "✔ 옮겨짐" }) { Tag = k, ToolTipText = p };
            it.SubItems[3].ForeColor = onC ? Theme.Warn : Theme.Good;
            _known.Items.Add(it);
        }
        _known.EndUpdate();
        // 크기는 뒤에서 계산
        var items = _known.Items.Cast<ListViewItem>().ToList();
        Task.Run(() =>
        {
            foreach (var it in items)
            {
                var path = MoveService.PathOf((KnownFolder)it.Tag);
                var size = path != null && Directory.Exists(path) ? SysInfo.Size(MoveService.SizeOf(path)) : "-";
                try { BeginInvoke(new Action(() => { if (!it.ListView?.IsDisposed ?? false) it.SubItems[2].Text = size; })); } catch { }
            }
        });

        _moved.BeginUpdate(); _moved.Items.Clear();
        foreach (var m in St.MovedFolders)
            _moved.Items.Add(new ListViewItem(new[] { m.Name + (m.Kind == "known" ? " (개인 폴더)" : ""), m.Source, m.Target, SysInfo.Size(m.Bytes) }) { Tag = m });
        if (St.MovedFolders.Count == 0) _moved.Items.Add(new ListViewItem(new[] { "(아직 없음)", "", "", "" }));
        _moved.EndUpdate();
        Relayout();
    }

    public override void OnShow() => LoadAll();
}
