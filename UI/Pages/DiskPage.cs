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

    public DiskPage(AppHost h) : base(h, "용량 관리", "임시 파일·캐시·업데이트 찌꺼기를 지우고, 공간을 많이 차지하는 큰 파일을 찾습니다.")
    {
        Add(AdminHint("Windows 임시 파일·업데이트 캐시 정리"));
        Add(Theme.Note("안 쓰는 프로그램 지우기는 '프로그램 관리 > 프로그램 지우기'로 합쳤습니다."));
        var dc = new Card("드라이브", null);
        dc.Add(_drives);
        Add(dc);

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
