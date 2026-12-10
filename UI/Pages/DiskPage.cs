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
    CancellationTokenSource _bigCts, _appsCts;
    readonly DarkList _apps = new(("프로그램", 280), ("분류", 130), ("백그라운드", 150), ("크기", 80), ("설치일", 90), ("게시자", 200)) { Height = Theme.S(320) };
    readonly ComboBox _appsFilter;
    readonly TextBox _appsSearch;
    readonly Label _appsProg = Theme.Lbl("", Theme.Small, Theme.Accent);
    Label _appsRes;

    static string Kind(InstalledApp a) => a.Category == "bank" ? "은행·관공서 보안" : a.Category == "junk" ? "광고·불필요 의심" : "";

    static string Summary(List<InstalledApp> l) =>
        $"설치된 프로그램 {l.Count}개 · 은행·관공서 보안 프로그램 {l.Count(a => a.Category == "bank")}개 · 광고·불필요 의심 {l.Count(a => a.Category == "junk")}개 · 백그라운드 실행 중 {l.Count(a => a.Background)}개";

    static string Detail(InstalledApp a) =>
        $"{a.Name} {a.Version}\n게시자: {a.Publisher}\n분류: {(Kind(a) == "" ? "일반" : Kind(a))}{(a.Note == "" ? "" : " - " + a.Note)}\n" +
        $"백그라운드: {(a.Background ? "실행 중 (" + a.BackgroundWhat + ")" : "아님")}\n크기: {(a.Bytes > 0 ? SysInfo.Size(a.Bytes) : "알 수 없음")}\n" +
        $"설치일: {a.InstallDate?.ToString("yyyy-MM-dd") ?? "-"}\n설치 위치: {(string.IsNullOrEmpty(a.InstallLocation) ? "-" : a.InstallLocation)}";

    FlatBtn StopAppsBtn()
    {
        var b = Theme.Btn("멈추기", (_, _) => _appsCts?.Cancel(), false, "\uE71A");
        b.Tip = "지금 지우는 프로그램까지만 하고 나머지는 지우지 않습니다.";
        return b;
    }

    void FillApps()
    {
        var all = H.Apps.Last;
        IEnumerable<InstalledApp> q = _appsFilter.SelectedIndex switch
        {
            0 => all.Where(a => a.Category == "bank"),
            1 => all.Where(a => a.Category == "junk"),
            2 => all.Where(a => a.Background).OrderByDescending(a => a.Category != ""),
            3 => all.OrderByDescending(a => a.Bytes),
            _ => all.OrderBy(a => a.Name)
        };
        var term = _appsSearch.Text.Trim();
        if (term.Length > 0) q = all.Where(a => a.Name.Contains(term, StringComparison.OrdinalIgnoreCase) || a.Publisher.Contains(term, StringComparison.OrdinalIgnoreCase));
        _apps.BeginUpdate(); _apps.Items.Clear();
        foreach (var a in q)
        {
            var it = new ListViewItem(new[] { a.Name, Kind(a), a.Background ? "● 실행 중" : "", a.Bytes > 0 ? SysInfo.Size(a.Bytes) : "", a.InstallDate?.ToString("yyyy-MM-dd") ?? "", a.Publisher })
            { Tag = a, ToolTipText = (a.Note == "" ? "" : a.Note + "\n") + (a.Background ? "백그라운드: " + a.BackgroundWhat : "") };
            it.SubItems[1].ForeColor = a.Category == "bank" ? Theme.Warn : a.Category == "junk" ? Theme.Bad : Theme.Sub;
            it.SubItems[2].ForeColor = Theme.Warn;
            _apps.Items.Add(it);
        }
        if (_apps.Items.Count == 0)
            _apps.Items.Add(new ListViewItem(new[] { all.Count == 0 ? "'프로그램 목록 읽기'를 눌러 주세요" : "이 보기에 해당하는 프로그램이 없습니다", "", "", "", "", "" }));
        _apps.EndUpdate();
    }

    void DeleteApps(FlatBtn b, bool restorePoint)
    {
        var sel = _apps.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<InstalledApp>().ToList();
        if (sel.Count == 0) { _appsRes.Text = "지울 프로그램을 목록에서 선택하세요 (Ctrl 을 누르고 클릭하면 여러 개)."; _appsRes.ForeColor = Theme.Warn; Relayout(); return; }
        var normal = sel.Where(a => a.Category == "").Select(a => a.Name).ToList();
        var msg = $"{sel.Count}개 프로그램을 지웁니다:\n• " + string.Join("\n• ", sel.Take(12).Select(a => a.Name)) + (sel.Count > 12 ? "\n…" : "") +
                  (normal.Count > 0 ? $"\n\n⚠ 이 중 {normal.Count}개는 분류에 없는 일반 프로그램입니다. 쓰는 프로그램이 아닌지 확인하세요." : "") +
                  "\n\n각 프로그램의 제거 창이 뜨면 '예/제거'를 눌러 끝까지 진행해 주세요. 계속할까요?";
        if (!DarkDialog.Confirm(Owner, "프로그램 삭제", msg)) return;
        _appsCts = new CancellationTokenSource();
        var ct = _appsCts.Token;
        Run(b, async () =>
        {
            var lines = new List<string>();
            if (restorePoint && SysInfo.IsAdmin)
            {
                _appsProg.Text = "시스템 복원 지점 만드는 중... (1~2분)"; Relayout();
                lines.Add(await BackupService.CreateRestorePointAsync());
            }
            long before = new DriveInfo(SysInfo.SystemDrive).AvailableFreeSpace;
            int i = 0;
            try
            {
                foreach (var a in sel)
                {
                    ct.ThrowIfCancellationRequested();
                    _appsProg.Text = $"({++i}/{sel.Count}) {a.Name} 지우는 중... 제거 창이 뜨면 진행해 주세요"; Relayout();
                    H.SetProgress((i - 1) * 100 / sel.Count, $"{i}/{sel.Count} {a.Name}");
                    lines.Add(await H.Apps.UninstallAsync(a, ct));
                }
            }
            catch (OperationCanceledException) { lines.Add("멈췄습니다. 나머지는 지우지 않았습니다."); }
            long after = new DriveInfo(SysInfo.SystemDrive).AvailableFreeSpace;
            _appsProg.Text = "목록 다시 읽는 중...";
            await H.Apps.ScanAsync(); FillApps(); LoadDrives();
            _appsProg.Text = "";
            lines.Add($"C 드라이브 {SysInfo.Size(Math.Max(0, after - before))} 확보 · " + Summary(H.Apps.Last));
            return string.Join("\n", lines);
        }, _appsRes);
    }

    public DiskPage(AppHost h) : base(h, "용량 관리", "임시 파일·캐시·업데이트 찌꺼기를 지우고, 공간을 많이 차지하는 큰 파일을 찾습니다.")
    {
        Add(AdminHint("Windows 임시 파일·업데이트 캐시 정리"));
        var dc = new Card("드라이브", null);
        dc.Add(_drives);
        Add(dc);

        // ---- 프로그램 정리 ----
        var ac = new Card("프로그램 정리 (안 쓰는 프로그램 지우기)",
            "은행·관공서 사이트에서 깔린 보안 프로그램, 끼워 깔린 광고성 프로그램처럼 일에 필요 없고 백그라운드에서 PC 를 느리게 하는 프로그램을 찾아 지웁니다.");
        _appsFilter = Theme.Combo(new[] { "은행·관공서 보안 프로그램", "광고·불필요 의심", "백그라운드 실행 중", "전체 (큰 순서)", "전체 (이름 순서)" }, 230);
        _appsFilter.SelectedIndex = 0;
        _appsFilter.SelectedIndexChanged += (_, _) => FillApps();
        _appsSearch = Theme.Input("", 220);
        _appsSearch.Height = Theme.S(28);
        _appsSearch.PlaceholderText = "이름으로 찾기";
        _appsSearch.TextChanged += (_, _) => FillApps();
        var scanApps = Theme.Btn("프로그램 목록 읽기", null, true, "\uE721");
        scanApps.Tip = "설치된 프로그램과 지금 백그라운드에서 도는지를 확인합니다 (몇 초 걸림).";
        scanApps.Click += (_, _) => Run(scanApps, async () => { var l = await H.Apps.ScanAsync(); FillApps(); return Summary(l); }, _appsRes);
        ac.Add(Theme.Row(scanApps, Theme.Caption("보기"), _appsFilter, _appsSearch));
        ac.Add(_apps);
        _apps.DoubleClick += (_, _) => { if (_apps.SelectedItems.Count > 0 && _apps.SelectedItems[0].Tag is InstalledApp a) DarkDialog.Info(Owner, a.Name, Detail(a)); };
        var rp = new Toggle("지우기 전에 시스템 복원 지점 만들기 (관리자, 권장)", SysInfo.IsAdmin);
        rp.Enabled = SysInfo.IsAdmin;
        var del = Theme.Btn("선택한 프로그램 삭제", null, true, "\uE74D");
        del.Tip = "선택한 프로그램의 제거 프로그램을 차례로 실행합니다 (Ctrl·Shift 로 여러 개 선택).";
        del.Click += (_, _) => DeleteApps(del, rp.Checked);
        var appsSettings = Theme.Btn("Windows 앱 설정 열기", (_, _) => Shell.Open("ms-settings:appsfeatures"), false, "\uE713");
        appsSettings.Tip = "Windows 의 설치된 앱 목록을 엽니다.";
        ac.Add(Theme.Row(del, StopAppsBtn(), appsSettings));
        ac.Add(rp);
        _appsRes = Result();
        ac.Add(_appsProg);
        ac.Add(_appsRes);
        ac.Add(Theme.Note("은행·관공서 보안 프로그램을 지워도 공동인증서(NPKI 폴더)는 그대로 남습니다. 은행·정부 사이트에 다시 들어가면 그때 필요한 것만 설치하라고 안내가 나옵니다. 백신(V3 등)·드라이버·Microsoft 구성요소는 '지워도 됨'으로 표시하지 않습니다. 목록을 더블클릭하면 자세한 정보가 나옵니다."));
        Add(ac);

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
        jc.Add(Theme.Row(scan, clean));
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
        if (H.Apps.Last.Count == 0) _ = H.Apps.ScanAsync().ContinueWith(t => { if (IsHandleCreated) BeginInvoke(new Action(() => { FillApps(); _appsRes.Text = Summary(H.Apps.Last); Relayout(); })); });
        else FillApps();
        LoadDrives();
        if (H.Disk.Categories.All(c => c.Size == 0)) _ = H.Disk.ScanAsync().ContinueWith(_ => BeginInvoke(new Action(UpdateSizes)));
        else UpdateSizes();
    }
}
