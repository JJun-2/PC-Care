using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

public sealed class BackupPage : Page
{
    readonly DarkList _src = new(("백업할 폴더", 520)) { Height = Theme.S(150) };
    readonly DarkList _hist = new(("백업 파일", 300), ("크기", 100), ("만든 날", 160)) { Height = Theme.S(200) };
    readonly TextBox _target;
    readonly ProgressBar _bar = new() { Height = Theme.S(10), Style = ProgressBarStyle.Continuous };
    readonly Label _progress = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly Label _result;
    readonly Label _last = Theme.Lbl("", Theme.Small, Theme.Sub);
    CancellationTokenSource _cts;

    public BackupPage(AppHost h) : base(h, "백업",
        "중요한 폴더를 압축해서 다른 곳에 보관합니다. 다른 하드(D: 등)나 외장 하드에 저장하는 것을 권장합니다.")
    {
        var b = St.Backup;
        var src = new Card("백업할 폴더", null);
        src.Add(_src);
        src.Add(Theme.Row(
            Theme.Btn("폴더 추가", (_, _) =>
            {
                using var fd = new FolderBrowserDialog();
                if (fd.ShowDialog(Owner) == DialogResult.OK && !b.Sources.Contains(fd.SelectedPath)) { b.Sources.Add(fd.SelectedPath); H.Save(); Load(); }
            }, false, ""),
            Theme.Btn("선택 삭제", (_, _) =>
            {
                foreach (ListViewItem it in _src.SelectedItems) b.Sources.Remove(it.Text);
                H.Save(); Load();
            }, false, "")));
        Add(src);

        var tgt = new Card("저장 위치", null);
        _target = Theme.Input(b.Target, 420);
        _target.Height = Theme.S(28);
        _target.Leave += (_, _) => { b.Target = _target.Text.Trim(); H.Save(); };
        tgt.Add(Theme.Row(_target, Theme.Btn("바꾸기", (_, _) =>
        {
            using var fd = new FolderBrowserDialog { SelectedPath = _target.Text };
            if (fd.ShowDialog(Owner) == DialogResult.OK) { _target.Text = b.Target = Path.Combine(fd.SelectedPath, "PcCareBackup"); H.Save(); Load(); }
        }), Theme.Btn("열기", (_, _) => { Directory.CreateDirectory(b.Target); Shell.OpenFolder(b.Target); })));
        if (Path.GetPathRoot(b.Target)?.Equals(SysInfo.SystemDrive, StringComparison.OrdinalIgnoreCase) == true)
            tgt.Add(Theme.Lbl("⚠ Windows 와 같은 드라이브에 저장 중입니다. 디스크가 고장나면 백업도 같이 사라집니다.", Theme.Small, Theme.Warn));
        var keep = Theme.Num(1, 50, b.KeepCount, 70);
        keep.ValueChanged += (_, _) => { b.KeepCount = (int)keep.Value; H.Save(); };
        tgt.Add(Theme.Row(Theme.Caption("최근 백업"), keep, Theme.Caption("개만 보관 (오래된 것 자동 삭제)")));
        var inc = new Toggle("PC Care 설정도 같이 백업", b.IncludeAppSettings);
        inc.CheckedChanged += (_, _) => { b.IncludeAppSettings = inc.Checked; H.Save(); };
        tgt.Add(inc);
        Add(tgt);

        var run = new Card("백업 실행", null);
        var now = Theme.Btn("지금 백업", null, true, "");
        var cancel = Theme.Btn("취소", (_, _) => _cts?.Cancel());
        _result = Result();
        now.Click += (_, _) =>
        {
            _target.Text = b.Target = _target.Text.Trim(); H.Save();
            _cts = new CancellationTokenSource();
            var prog = new Progress<(int pct, string msg)>(p => { _bar.Value = Math.Clamp(p.pct, 0, 100); _progress.Text = p.msg; });
            Run(now, async () => { var r = await H.Backup.RunAsync(prog, _cts.Token); Load(); return r; }, _result);
        };
        run.Add(Theme.Row(now, cancel));
        run.Add(_bar);
        run.Add(_progress);
        run.Add(_result);
        run.Add(_last);
        var sched = new Toggle("예약 백업", b.Scheduled);
        sched.CheckedChanged += (_, _) => { b.Scheduled = sched.Checked; H.Save(); H.RaiseStatus(); };
        var every = Theme.Num(1, 720, b.IntervalHours, 70);
        every.ValueChanged += (_, _) => { b.IntervalHours = (int)every.Value; H.Save(); };
        run.Add(Theme.Row(sched, Theme.Caption("   "), every, Theme.Caption("시간마다 (PC 가 켜져 있을 때)")));
        Add(run);

        var hist = new Card("백업 기록 / 복원", "복원할 때 이미 있는 파일은 덮어쓸지 물어봅니다.");
        hist.Add(_hist);
        var restore = Theme.Btn("원래 위치로 복원", null, true, "");
        restore.Click += (_, _) => DoRestore(restore, null);
        var restoreTo = Theme.Btn("다른 폴더에 복원", null, false, "");
        restoreTo.Click += (_, _) =>
        {
            using var fd = new FolderBrowserDialog();
            if (fd.ShowDialog(Owner) == DialogResult.OK) DoRestore(restoreTo, fd.SelectedPath);
        };
        var openZip = Theme.Btn("파일 열기", (_, _) => { if (_hist.SelectedItems.Count > 0) Shell.Open((string)_hist.SelectedItems[0].Tag); });
        hist.Add(Theme.Row(restore, restoreTo, openZip));
        Add(hist);

        var rp = new Card("시스템 복원 지점", "Windows 설정·드라이버를 지금 상태로 저장해 둡니다. 문제가 생기면 '복구 > 시스템 복원'으로 되돌립니다.");
        var rpRes = Result();
        var rpBtn = Theme.Btn("복원 지점 만들기", null, false, "");
        rpBtn.Click += (_, _) => Run(rpBtn, BackupService.CreateRestorePointAsync, rpRes);
        rp.Add(AdminHint("복원 지점"));
        rp.Add(Theme.Row(rpBtn));
        rp.Add(rpRes);
        Add(rp);
    }

    void DoRestore(FlatBtn b, string dest)
    {
        if (_hist.SelectedItems.Count == 0) { _result.Text = "복원할 백업을 먼저 선택하세요"; return; }
        var zip = (string)_hist.SelectedItems[0].Tag;
        bool overwrite = DarkDialog.Confirm(Owner, "복원", "이미 같은 이름의 파일이 있으면 어떻게 할까요?", "덮어쓰기", "건너뛰기");
        var prog = new Progress<(int, string)>(p => { _bar.Value = Math.Clamp(p.Item1, 0, 100); _progress.Text = p.Item2; });
        Run(b, () => H.Backup.RestoreAsync(zip, dest, overwrite, prog), _result);
    }

    void Load()
    {
        _src.Items.Clear();
        foreach (var s in St.Backup.Sources) _src.Items.Add(s);
        _hist.Items.Clear();
        foreach (var f in H.Backup.History())
            _hist.Items.Add(new ListViewItem(new[] { f.Name, SysInfo.Size(f.Length), f.CreationTime.ToString("yyyy-MM-dd HH:mm") }) { Tag = f.FullName });
        var b = St.Backup;
        _last.Text = b.LastBackup == default ? "아직 백업한 적이 없습니다" : $"마지막 백업: {b.LastBackup:yyyy-MM-dd HH:mm} · {b.LastResult}";
        Relayout();
    }

    public override void OnShow() => Load();
}
