using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>용량 관리</summary>
public sealed class DiskPage : Page
{
    readonly Stack _drives = new(false) { BackColor = Theme.Card, Gap = Theme.S(6) };
    readonly Stack _cats = new(false) { BackColor = Theme.Card, Gap = Theme.S(2) };
    readonly Dictionary<string, Toggle> _toggles = new();
    readonly Label _total = Theme.Lbl("", Theme.Bold);
    readonly Label _result;
    readonly DarkList _big = new(("파일", 420), ("크기", 100), ("수정한 날", 120)) { Height = Theme.S(280) };
    CancellationTokenSource _bigCts;
    // 용량이 부족한 이유 찾기
    readonly DarkList _space = new(("판정", 110), ("분류", 110), ("항목", 320), ("크기", 100), ("이유", 640)) { CheckBoxes = true, Height = Theme.S(340), SaveKey = "space.list" };
    readonly Label _spaceSummary = Theme.Lbl("", Theme.Bold);
    readonly Label _spaceBreak = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly Label _spaceInfo = Theme.Lbl("항목을 누르면 왜 차지하는지, 어디에 있는지 나옵니다.", Theme.Base, Theme.Sub);
    SpaceReport _report;
    CancellationTokenSource _spaceCts;
    bool _filling;

    public DiskPage(AppHost h) : base(h, "용량 관리", "임시 파일·캐시·업데이트 찌꺼기를 지우고, 공간을 많이 차지하는 큰 파일을 찾습니다.")
    {
        Add(AdminHint("Windows 임시 파일·업데이트 캐시 정리"));
        Add(Theme.Note("안 쓰는 프로그램 지우기는 '프로그램 관리 > 프로그램 지우기'로 합쳤습니다."));
        var dc = new Card("드라이브", null);
        dc.Add(_drives);
        Add(dc);

        Add(BuildSpaceCard());

        var jc = new Card("쓸모없는 파일 정리", "지워도 되는 것만 골라두었습니다. 사용 중인 파일은 자동으로 건너뜁니다.");
        foreach (var c in H.Disk.Categories)
        {
            var t = new Toggle(c.Name, c.DefaultOn && H.Disk.CanRun(c));
            t.Enabled = H.Disk.CanRun(c);
            t.CheckedChanged += (_, _) => UpdateTotal();
            _toggles[c.Id] = t;
            _cats.Add(t);
            _cats.Add(Theme.Lbl("      " + c.Desc + (c.Admin && !SysInfo.IsAdmin ? " (관리자 필요)" : ""), Theme.Small, Theme.Sub));
        }
        jc.Add(_cats);
        jc.Add(_total);
        var scan = Theme.Btn("크기 계산", null, false, "");
        var clean = Theme.Btn("선택 항목 정리", null, true, "");
        _result = Result();
        scan.Click += (_, _) => Run(scan, async () => { await H.Disk.ScanAsync(); UpdateSizes(); return ""; });
        clean.Click += (_, _) => Run(clean, async () =>
        {
            var sel = H.Disk.Categories.Where(c => _toggles[c.Id].Checked).ToList();
            if (sel.Any(c => c.IsRecycleBin) && !DarkDialog.Confirm(Owner, "휴지통 비우기", "휴지통을 비우면 되살릴 수 없습니다. 계속할까요?")) return "취소했습니다";
            long freed = await H.Disk.CleanAsync(sel);
            St.LastJunkClean = DateTime.Now; H.Save();
            await H.Disk.ScanAsync(); UpdateSizes(); LoadDrives();
            return $"{SysInfo.Size(freed)} 확보했습니다";
        }, _result);
        var dism = Theme.Btn("Windows 업데이트 찌꺼기 정리", null, false, "\uE895");
        dism.Tip = "설치가 끝난 업데이트의 옛 구성요소를 정리합니다 (DISM). 5~20분, 관리자 권한 필요.";
        dism.Click += (_, _) =>
        {
            if (!SysInfo.IsAdmin) { _result.Text = "관리자 모드에서 해 주세요 (제목줄 '관리자 모드')."; _result.ForeColor = Theme.Warn; Relayout(); return; }
            Run(dism, async () =>
            {
                long before = new DriveInfo(SysInfo.SystemDrive).AvailableFreeSpace;
                await Shell.Run("DISM.exe", "/Online /Cleanup-Image /StartComponentCleanup");
                long after = new DriveInfo(SysInfo.SystemDrive).AvailableFreeSpace;
                LoadDrives();
                return $"정리 끝: {SysInfo.Size(Math.Max(0, after - before))} 확보";
            }, _result);
        };
        jc.Add(Theme.Row(scan, clean, dism));
        jc.Add(_result);
        var weekly = new Toggle("주 1회 자동으로 안전한 항목 정리", St.AutoJunkWeekly);
        weekly.CheckedChanged += (_, _) => { St.AutoJunkWeekly = weekly.Checked; H.Save(); };
        var alert = new Toggle("시스템 드라이브 공간이 부족하면 알림", St.LowDiskAlert);
        alert.CheckedChanged += (_, _) => { St.LowDiskAlert = alert.Checked; H.Save(); };
        jc.Add(weekly);
        jc.Add(alert);
        Add(jc);

        // 큰 파일
        var bc = new Card("큰 파일 찾기", "선택한 폴더에서 300MB 넘는 파일을 찾습니다. 지우면 휴지통으로 가서 되살릴 수 있습니다.");
        var folder = Theme.Input(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 360);
        folder.Height = Theme.S(28);
        var pick = Theme.Btn("폴더 선택", (_, _) =>
        {
            using var fd = new FolderBrowserDialog { SelectedPath = folder.Text };
            if (fd.ShowDialog(Owner) == DialogResult.OK) folder.Text = fd.SelectedPath;
        });
        var minSize = Theme.Num(50, 100000, 300, 90);
        var find = Theme.Btn("찾기", null, true, "");
        var bigStatus = Theme.Lbl("", Theme.Small, Theme.Sub);
        find.Click += async (_, _) =>
        {
            if (_bigCts != null) { _bigCts.Cancel(); return; }
            _bigCts = new CancellationTokenSource();
            find.Text = "멈추기";
            using var task = H.BeginTask("큰 파일 찾기");
            try
            {
                var list = await DiskService.FindLargeFilesAsync(folder.Text, (long)minSize.Value * 1024 * 1024,
                    s => BeginInvoke(new Action(() => bigStatus.Text = s)), _bigCts.Token);
                _big.BeginUpdate(); _big.Items.Clear();
                foreach (var f in list)
                    _big.Items.Add(new ListViewItem(new[] { f.Path, SysInfo.Size(f.Size), f.Modified.ToString("yyyy-MM-dd") }) { Tag = f.Path });
                _big.EndUpdate();
                bigStatus.Text = $"{list.Count}개 · 합계 {SysInfo.Size(list.Sum(x => x.Size))}";
            }
            finally { _bigCts = null; find.Text = "찾기"; Relayout(); }
        };
        bc.Add(Theme.Row(folder, pick, Theme.Caption("MB 이상"), minSize, find));
        bc.Add(bigStatus);
        bc.Add(_big);
        bc.Add(Theme.Row(
            Theme.Btn("위치 열기", (_, _) => { if (_big.SelectedItems.Count > 0) Shell.OpenFolder((string)_big.SelectedItems[0].Tag); }, false, ""),
            Theme.Btn("휴지통으로 보내기", (_, _) =>
            {
                var files = _big.SelectedItems.Cast<ListViewItem>().ToList();
                if (files.Count == 0) return;
                if (!DarkDialog.Confirm(Owner, "파일 삭제", $"{files.Count}개 파일을 휴지통으로 보낼까요?")) return;
                foreach (var it in files) if (Native.SendToRecycleBin((string)it.Tag)) _big.Items.Remove(it);
                LoadDrives();
            }, false, ""),
            Theme.Btn("Windows 저장소 설정", (_, _) => Shell.Open("ms-settings:storagesense"), false, "")));
        Add(bc);
    }

    /// <summary>용량이 부족한 이유 찾기: 무엇이 얼마나 차지하는지, Windows 설정 때문인지, 지워도 되는 것은 무엇인지</summary>
    Card BuildSpaceCard()
    {
        var sc = new Card("용량이 부족한 이유 찾기",
            "드라이브를 훑어 무엇이 얼마나 차지하는지 쉬운 말로 알려 주고, Windows 설정 때문에 생긴 것(절전 파일·복원 지점·이전 Windows 등)은 바로잡고, 지워도 되는 것만 골라 정리를 제안합니다. 내 문서·사진·동영상은 자동으로 지우지 않습니다. 몇 분 걸립니다.");
        var res = Result();
        var run = Theme.Btn("원인 분석 시작", null, true, "\uE721");
        var stop = Theme.Btn("멈추기", (_, _) => _spaceCts?.Cancel(), false, "");
        var fix = Theme.Btn("체크한 것 고치기·정리", null, false, "\uE73E");
        var open = Theme.Btn("위치 열기", (_, _) =>
        {
            if (_space.SelectedItems.Count > 0 && _space.SelectedItems[0].Tag is SpaceFinding f && f.Path.Length > 0)
                Shell.OpenFolder(File.Exists(f.Path) ? f.Path : Directory.Exists(f.Path) ? f.Path : Path.GetDirectoryName(f.Path) ?? f.Path);
        }, false, "");
        var copy = Theme.Btn("결과 복사", (_, _) => { if (_report != null) try { Clipboard.SetText(_report.ToText()); res.Text = "결과를 복사했습니다."; Relayout(); } catch { } }, false, "");
        var save = Theme.Btn("결과 저장", (_, _) =>
        {
            if (_report == null) return;
            using var sd = new SaveFileDialog { FileName = $"용량분석_{DateTime.Now:yyyyMMdd_HHmm}.txt", Filter = "텍스트|*.txt" };
            if (sd.ShowDialog(this) == DialogResult.OK) File.WriteAllText(sd.FileName, _report.ToText(), System.Text.Encoding.UTF8);
        }, false, "");
        var reset = Theme.Btn("칸 너비 원래대로", (_, _) => _space.ResetWidths(), false, "");

        _space.ItemCheck += (_, e) =>
        {
            if (_filling) return;
            if (e.Index >= 0 && e.Index < _space.Items.Count && _space.Items[e.Index].Tag is SpaceFinding f && !f.CanFix) e.NewValue = CheckState.Unchecked; // 자동으로 고칠 수 없는 항목은 체크 불가
        };
        _space.SelectedIndexChanged += (_, _) =>
        {
            if (_space.SelectedItems.Count == 0 || _space.SelectedItems[0].Tag is not SpaceFinding f) return;
            _spaceInfo.Text = $"{f.Title} — {SysInfo.Size(f.Size)}\n{f.Why}" + (f.Path.Length > 0 ? $"\n위치: {f.Path}" : "") + (f.CanFix ? $"\n고치기: {f.FixLabel}" + (f.FixWarn.Length > 0 ? $" — 주의: {f.FixWarn}" : "") : "");
            Relayout();
        };

        run.Click += (_, _) => Run(run, async () =>
        {
            _spaceCts?.Dispose(); _spaceCts = new CancellationTokenSource();
            res.Text = "쓸모없는 파일 크기 확인 중…"; Relayout();
            await H.Disk.ScanAsync(); UpdateSizes();
            long junk = H.Disk.Categories.Where(c => c.DefaultOn && H.Disk.CanRun(c) && !c.IsRecycleBin).Sum(c => c.Size);
            try
            {
                _report = await H.Space.AnalyzeAsync(junk, m => BeginInvoke(new Action(() => { res.Text = m; Relayout(); })), _spaceCts.Token);
            }
            catch (OperationCanceledException) { return "분석을 멈췄습니다."; }
            FillSpace();
            return $"분석 끝: 항목 {_report.Items.Count}개. " + (SysInfo.IsAdmin ? "" : "관리자 모드에서 하면 복원 지점·시스템 폴더까지 더 정확히 봅니다.");
        }, res);

        fix.Click += (_, _) =>
        {
            var sel = _space.Items.Cast<ListViewItem>().Where(i => i.Checked && i.Tag is SpaceFinding f && f.CanFix).Select(i => (SpaceFinding)i.Tag).ToList();
            if (sel.Count == 0) { res.Text = "먼저 고치거나 정리할 항목에 체크하세요."; res.ForeColor = Theme.Warn; Relayout(); return; }
            var msg = "아래를 실행합니다.\n\n" + string.Join("\n", sel.Select(f => $"• {f.Title} ({SysInfo.Size(f.Size)}) — {f.FixLabel}" + (f.FixWarn.Length > 0 ? $"\n   주의: {f.FixWarn}" : ""))) + "\n\n계속할까요?";
            if (!DarkDialog.Confirm(Owner, "용량 고치기·정리", msg)) return;
            Run(fix, async () =>
            {
                long total = 0; var lines = new List<string>();
                foreach (var f in sel)
                {
                    BeginInvoke(new Action(() => { res.Text = f.Title + " 처리 중…"; Relayout(); }));
                    (long freed, string m) r;
                    if (f.Id == "junk")
                    {
                        long fr = await H.Disk.CleanAsync(H.Disk.Categories.Where(c => c.DefaultOn && H.Disk.CanRun(c) && !c.IsRecycleBin));
                        St.LastJunkClean = DateTime.Now; H.Save();
                        r = (fr, $"임시 파일·캐시를 정리했습니다. {SysInfo.Size(fr)} 확보.");
                    }
                    else r = await H.Space.FixAsync(f);
                    total += r.freed; lines.Add($"{f.Title}: {r.m}");
                }
                LoadDrives();
                return $"{SysInfo.Size(total)} 확보했습니다 (휴지통으로 보낸 것은 비워야 늘어납니다).\n" + string.Join("\n", lines) + "\n다시 '원인 분석 시작'을 누르면 새 상태를 볼 수 있습니다.";
            }, res);
        };

        sc.Add(_spaceSummary);
        sc.Add(_spaceBreak);
        sc.Add(Theme.Row(run, stop, fix, open, copy, save, reset));
        sc.Add(_space);
        sc.Add(_spaceInfo);
        sc.Add(res);
        sc.Add(Theme.Note("'지워도 됨'은 지워도 다시 생기거나 되살릴 수 있는 것, '설정 바꾸기'는 Windows 설정을 바로잡는 것(되돌릴 수 있음), '확인 후'는 무엇인지 보고 직접 정할 것, '내 파일'은 PC Care 가 지우지 않는 것입니다. 파일은 휴지통으로 가는 것을 먼저 쓰고, 소유권을 가져와 지우는 것(이전 Windows 등)은 확인 창에서 한 번 더 묻습니다."));
        return sc;
    }

    void FillSpace()
    {
        if (_report == null) return;
        _spaceSummary.Text = _report.Summary;
        _spaceBreak.Text = _report.Breakdown;
        _filling = true;
        try
        {
            _space.BeginUpdate(); _space.Items.Clear();
            foreach (var f in _report.Items)
            {
                var it = new ListViewItem(new[] { f.Verdict, f.Group, f.Title, SysInfo.Size(f.Size), f.Why }) { Tag = f, UseItemStyleForSubItems = false };
                it.SubItems[0].ForeColor = f.Verdict == "지워도 됨" ? Theme.Good : f.Verdict == "설정 바꾸기" ? Theme.Warn : f.Verdict == "건드리지 마세요" ? Theme.Bad : Theme.Sub;
                _space.Items.Add(it);
            }
            foreach (ListViewItem it in _space.Items) if (it.Tag is SpaceFinding f && f.CanFix && f.Checked) it.Checked = true; // 다 넣은 뒤에 체크 (넣는 도중 체크하면 오류)
            _space.EndUpdate();
        }
        finally { _filling = false; }
        Relayout();
    }

    void UpdateSizes()
    {
        foreach (var c in H.Disk.Categories)
            if (_toggles.TryGetValue(c.Id, out var t))
            {
                t.Text = c.Size > 0 ? $"{c.Name}  ·  {SysInfo.Size(c.Size)}" : c.Name;
                t.Width = TextRenderer.MeasureText(t.Text, t.Font).Width + Theme.S(60);
                t.Invalidate();
            }
        UpdateTotal();
    }

    /// <summary>켜 둔 항목만 합계 (스위치를 바꿀 때마다 다시 계산)</summary>
    void UpdateTotal()
    {
        var on = H.Disk.Categories.Where(c => _toggles.TryGetValue(c.Id, out var t) && t.Checked).ToList();
        _total.Text = $"정리할 수 있는 크기: {SysInfo.Size(on.Sum(c => c.Size))}  (켠 항목 {on.Count}개)";
        Relayout();
    }

    void LoadDrives()
    {
        foreach (Control c in _drives.Controls.Cast<Control>().ToList()) c.Dispose();
        _drives.Controls.Clear();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable)))
        {
            double used = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / Math.Max(1, d.TotalSize);
            var m = new Meter { Label = $"{d.Name}  {d.VolumeLabel}", BackColor = Theme.Card };
            m.Set(used, $"남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)} / {SysInfo.Gb(d.TotalSize)}");
            _drives.Add(m);
        }
        Relayout();
    }

    public override void OnShow()
    {
        LoadDrives();
        if (H.Disk.Categories.All(c => c.Size == 0)) _ = H.Disk.ScanAsync().ContinueWith(_ => BeginInvoke(new Action(UpdateSizes)));
        else UpdateSizes();
    }
}
