using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

public sealed class SettingsPage : Page
{
    readonly Label _autoRes;
    readonly Label _version = Theme.Lbl("", Theme.Base, Theme.Sub);

    public SettingsPage(AppHost h) : base(h, "설정", null)
    {
        // ---- 시작 ----
        var start = new Card("시작", null);
        _autoRes = Result();
        var auto = new Toggle("Windows 시작할 때 자동 실행", St.AutoStart);
        auto.CheckedChanged += async (_, _) =>
        {
            St.AutoStart = auto.Checked; H.Save();
            _autoRes.Text = auto.Checked ? await H.AutoStart.EnableAsync(St.AutoStartElevated) : await H.AutoStart.DisableAsync();
            Relayout();
        };
        var elev = new Toggle("관리자 권한으로 자동 실행 (UAC 창 없이, 관리자 모드에서 켜야 적용)", St.AutoStartElevated);
        elev.CheckedChanged += async (_, _) =>
        {
            St.AutoStartElevated = elev.Checked; H.Save();
            if (St.AutoStart) { _autoRes.Text = await H.AutoStart.EnableAsync(elev.Checked); Relayout(); }
        };
        var always = new Toggle("늘 관리자 권한으로 실행 (직접 켤 때 허용 창 한 번)", St.AlwaysAdmin);
        always.CheckedChanged += (_, _) => { St.AlwaysAdmin = always.Checked; H.Save(); };
        Help.Attach(always, "켜 두면 PC Care 를 켤 때 처음부터 관리자로 실행되어, 범인 찾기·드라이버·복구처럼 관리자가 필요한 기능에서 다시 켤 필요가 없습니다. 자동 실행은 허용 창 없이 관리자로 켜집니다.");
        var hidden = new Toggle("시작할 때 창 없이 트레이·위젯으로만", St.StartHidden);
        hidden.CheckedChanged += (_, _) => { St.StartHidden = hidden.Checked; H.Save(); };
        var tray = new Toggle("창을 닫으면(X) 종료하지 않고 트레이로 (최소화는 작업 표시줄로)", St.CloseToTray);
        tray.CheckedChanged += (_, _) => { St.CloseToTray = tray.Checked; H.Save(); };
        start.Add(auto); start.Add(elev); start.Add(always); start.Add(hidden); start.Add(tray); start.Add(_autoRes);
        Add(start);

        // ---- 화면·위젯은 '화면 꾸미기'로 옮김 ----
        var look = new Card("화면 · 위젯", "테마(다크/라이트), 글자 크기, 메뉴, 시계, 모니터, 위젯 구역·버튼·바로 가기는 '화면 꾸미기'에서 바꿉니다.");
        look.Add(Theme.Row(Theme.Btn("화면 꾸미기 열기", (_, _) => H.Navigate("appearance"), true, "\uE771")));
        Add(look);

        // ---- 자동 관리 ----
        var care = new Card("알림", null);
        var periodic = new Toggle("6시간마다 가볍게 점검하고 문제 있으면 알림", St.PeriodicCheck);
        periodic.CheckedChanged += (_, _) => { St.PeriodicCheck = periodic.Checked; H.Save(); };
        var notifyOnly = new Toggle("자동으로 고치지 않고 알림만 (메모리·용량 자동 정리 포함)", St.NotifyOnly);
        notifyOnly.CheckedChanged += (_, _) => { St.NotifyOnly = notifyOnly.Checked; H.Save(); };
        care.Add(periodic); care.Add(notifyOnly);
        Add(care);

        // ---- 문제 해결 ----
        var trouble = new Card("문제가 있을 때", "프로그램이 이상하면 다시 시작 → 그래도 안 되면 초기화 순서로 해보세요.");
        trouble.Add(Theme.Row(
            Theme.Btn("프로그램 다시 시작", (_, _) => H.Restart(), true, ""),
            Theme.Btn(SysInfo.IsAdmin ? "관리자 모드 실행 중" : "관리자 모드로 다시 시작", (_, _) => { if (!SysInfo.IsAdmin) H.RestartAsAdmin(); }, false, ""),
            Theme.Btn("설정 초기화", (_, _) =>
            {
                if (DarkDialog.Confirm(Owner, "설정 초기화", "PC Care 설정을 처음 상태로 되돌리고 다시 시작합니다.\n(백업 파일과 Windows 설정은 그대로, 이전 설정 파일은 보관됩니다)"))
                    H.ResetAll(false);
            }, false, ""),
            Theme.Btn("전부 원래대로 + 초기화", (_, _) =>
            {
                if (DarkDialog.Confirm(Owner, "완전 초기화", "PC Care 가 바꾼 Windows 설정을 모두 원래대로 되돌리고, PC Care 설정도 초기화합니다. 진행할까요?"))
                    H.ResetAll(true);
            }, false, "")));
        var backupRes = Result();
        trouble.Add(Theme.Lbl("설정 보관", Theme.Bold));
        trouble.Add(Theme.Note("설정은 프로그램과 따로 저장되어 업데이트해도 그대로 유지됩니다. 버전이 바뀔 때와 업데이트 직전에 자동으로 백업하고, 설정 파일이 깨지면 최근 백업으로 자동 복구합니다."));
        trouble.Add(Theme.Row(
            Theme.Btn("설정 내보내기", (_, _) =>
            {
                using var sd = new SaveFileDialog { FileName = $"PcCare_설정_{DateTime.Now:yyyyMMdd}.json", Filter = "PC Care 설정|*.json" };
                if (sd.ShowDialog(Owner) != DialogResult.OK) return;
                H.Store.Export(sd.FileName);
                backupRes.Text = "내보냈습니다: " + sd.FileName; Relayout();
            }, false, "\uE898"),
            Theme.Btn("설정 가져오기", (_, _) =>
            {
                using var od = new OpenFileDialog { Filter = "PC Care 설정|*.json", InitialDirectory = SettingsStore.BackupDir };
                if (od.ShowDialog(Owner) != DialogResult.OK) return;
                if (!DarkDialog.Confirm(Owner, "설정 가져오기", "지금 설정을 백업한 뒤 고른 설정으로 바꾸고 다시 시작합니다. 진행할까요?")) return;
                if (H.Store.Import(od.FileName)) H.Restart();
                else { backupRes.Text = "PC Care 설정 파일이 아니거나 깨진 파일입니다."; backupRes.ForeColor = Theme.Bad; Relayout(); }
            }, false, "\uE896"),
            Theme.Btn("지금 설정 백업", (_, _) =>
            {
                var path = H.Store.Snapshot("manual");
                backupRes.Text = path == null ? "백업 실패" : "백업했습니다: " + Path.GetFileName(path); Relayout();
            }, false, "\uE74E"),
            Theme.Btn("설정 백업 폴더", (_, _) => Shell.OpenFolder(SettingsStore.BackupDir), false, "\uE838")));
        trouble.Add(backupRes);
        trouble.Add(Theme.Row(
            Theme.Btn("기록(로그) 폴더", (_, _) => Shell.OpenFolder(AppInfo.LogDir), false, ""),
            Theme.Btn("설정 파일 폴더", (_, _) => Shell.OpenFolder(AppInfo.DataDir), false, "")));
        if (H.SafeMode) trouble.Add(Theme.Lbl("⚠ 지금 안전 모드입니다 (자동 기능·추가 기능 꺼짐). 다시 시작하면 보통 모드로 돌아갑니다.", Theme.Base, Theme.Warn));
        Add(trouble);

        // ---- 버전 ----
        var ver = new Card("버전 정보", null);
        ver.Add(Theme.Lbl($"{AppInfo.Name} {AppInfo.VersionLabel}   ·   {AppInfo.Author}", Theme.Big));
        ver.Add(_version);
        ver.Add(Theme.Row(Theme.Btn("변경 기록 보기", (_, _) =>
        {
            using var d = new DarkDialog("변경 기록", 620);
            var tb = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = AppInfo.Changelog.Replace("\n", "\r\n"),
                BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Height = Theme.S(380), Font = Theme.Base };
            d.Controls[0].Controls.Add(tb);
            d.ShowDialog(Owner);
        }, false, ""), Theme.Btn("이번 업데이트 내용", (_, _) =>
            WhatsNewDialog.Show(H, string.IsNullOrEmpty(St.LastUpdatedFrom) ? null : St.LastUpdatedFrom, Owner), false, "\uE789")));
        var wn = new Toggle("업데이트한 뒤 바뀐 내용 창 보여주기", St.ShowWhatsNew);
        wn.CheckedChanged += (_, _) => { St.ShowWhatsNew = wn.Checked; H.Save(); };
        ver.Add(wn);
        Add(ver);

        // ---- 업데이트 ----
        var up = new Card("업데이트", "새 버전이 나오면 자동으로 받아서, 게임 중이 아니고 다른 작업이 없을 때 설치하고 다시 켜집니다. 설정은 그대로 유지되고 이전 버전은 .bak 으로 남습니다.");
        var feedNow = H.Updater.FeedUrl;
        var key = H.Updater.PublicKey;
        up.Add(Theme.Lbl(string.IsNullOrEmpty(feedNow)
            ? "업데이트 주소가 없습니다. 만든 사람에게 받은 설치 파일(zip)로 설치하면 자동으로 연결됩니다."
            : $"상태: {H.Updater.Status}\n업데이트 받는 곳: {(feedNow.Contains("github.com") ? "GitHub (" + string.Join("/", feedNow.Split('/').Skip(3).Take(2)) + ")" : feedNow)}{(string.IsNullOrEmpty(St.Publisher) ? "" : $" ({St.Publisher})")}\n" +
              $"서명 확인: {(string.IsNullOrEmpty(key) ? "없음 (파일 검사만)" : $"켜짐 · 만든 사람 열쇠 지문 {UpdateSign.Fingerprint(key)}")}", Theme.Small,
            string.IsNullOrEmpty(feedNow) ? Theme.Warn : Theme.Sub));
        var url = Theme.Input(St.UpdateUrl, 420);
        url.Height = Theme.S(28);
        url.PlaceholderText = "update.json 주소 (보통은 비워 두세요. 설치 파일로 설치하면 자동으로 채워짐)";
        url.Leave += (_, _) => { St.UpdateUrl = url.Text.Trim(); H.Save(); };
        up.Add(Theme.Row(Theme.Caption("업데이트 주소", 110), url));
        var autoUp = new Toggle("자동으로 새 버전 확인", St.AutoCheckUpdate);
        // 확인하는 때: 방식 + (주기면) 숫자 + 단위(분·시간)
        var umodes = new[] { ("interval", "PC Care 를 켤 때 + 정한 주기마다"), ("start", "PC Care 를 켤 때만"), ("manual", "직접 '새 버전 확인'을 누를 때만") };
        var umode = Theme.Combo(umodes.Select(m => m.Item2), 250);
        umode.SelectedIndex = Math.Max(0, Array.FindIndex(umodes, m => m.Item1 == St.UpdateCheckMode));
        var uunits = new[] { "분", "시간" };
        var uunit = Theme.Combo(uunits, 70);
        uunit.SelectedIndex = St.UpdateCheckUnit == "분" ? 0 : 1;
        var unum = Theme.Num(1, 999, Math.Max(1, St.UpdateCheckUnit == "분" ? St.UpdateCheckMinutes : St.UpdateCheckMinutes / 60), 70);
        bool uload = true;
        void UpSave()
        {
            if (uload) return;
            St.UpdateCheckMode = umodes[Math.Max(0, umode.SelectedIndex)].Item1;
            St.UpdateCheckUnit = uunits[Math.Max(0, uunit.SelectedIndex)];
            int m = (int)unum.Value * (St.UpdateCheckUnit == "시간" ? 60 : 1);
            if (m < 5) { m = 5; if (St.UpdateCheckUnit == "분") { uload = true; unum.Value = 5; uload = false; } }
            St.UpdateCheckMinutes = Math.Min(m, 7 * 24 * 60);
            unum.Enabled = uunit.Enabled = umode.Enabled = St.AutoCheckUpdate;
            if (St.UpdateCheckMode != "interval") unum.Enabled = uunit.Enabled = false;
            H.Save(); H.Updater.Start();
        }
        umode.SelectedIndexChanged += (_, _) => UpSave(); uunit.SelectedIndexChanged += (_, _) => UpSave(); unum.ValueChanged += (_, _) => UpSave();
        autoUp.CheckedChanged += (_, _) => { St.AutoCheckUpdate = autoUp.Checked; H.Save(); uload = false; UpSave(); };
        unum.Enabled = uunit.Enabled = St.AutoCheckUpdate && St.UpdateCheckMode == "interval"; umode.Enabled = St.AutoCheckUpdate;
        uload = false;
        Help.Attach(umode, "새 버전이 있는지 확인하는 때. 확인은 아주 작은 파일 하나(1KB 남짓)를 읽는 것이라 PC 가 느려지지 않습니다. 게임·작업 중이면 끝난 뒤에.");
        Help.Attach(unum, "주기: 5분 ~ 7일. 단위는 오른쪽에서 분·시간 중에 고릅니다.");
        var autoIn = new Toggle("새 버전이 있으면 묻지 않고 자동 설치 (게임·작업 중엔 미룸)", St.AutoInstallUpdate);
        autoIn.CheckedChanged += (_, _) => { St.AutoInstallUpdate = autoIn.Checked; H.Save(); };
        var cleanOld = new Toggle("업데이트 후 예전 버전 파일(zip·압축 푼 폴더·백업 exe)을 휴지통으로", St.CleanOldVersions);
        cleanOld.CheckedChanged += (_, _) => { St.CleanOldVersions = cleanOld.Checked; H.Save(); };
        Help.Attach(cleanOld, "새 버전이 잘 켜지면 다운로드·바탕화면·업데이트에 쓴 폴더의 PcCare_v1.x.x_전체 zip·폴더를 휴지통으로 보냅니다. 지금 쓰는 프로그램 폴더는 지우지 않습니다.");
        up.Add(autoUp);
        up.Add(Theme.Row(Theme.Caption("확인하는 때", 110), umode, unum, uunit, Theme.Caption("마다", 40)));
        if (H.IsPublisher)
        {
            // 서명 열쇠가 있는 배포용 PC: 올려 둔 새 버전(GitHub upload·폴더)을 확인하는 때도 여기서
            var pmodes = new[] { ("interval", "PC Care 를 켤 때 + 정한 주기마다"), ("start", "PC Care 를 켤 때만"), ("manual", "직접 '지금 확인'을 누를 때만") };
            var pmode = Theme.Combo(pmodes.Select(m => m.Item2), 250);
            pmode.SelectedIndex = Math.Max(0, Array.FindIndex(pmodes, m => m.Item1 == St.PubWatchMode));
            var punit = Theme.Combo(new[] { "분", "시간" }, 70);
            punit.SelectedIndex = St.PubWatchUnit == "분" ? 0 : 1;
            var pnum = Theme.Num(1, 999, Math.Max(1, St.PubWatchUnit == "분" ? St.PubWatchMinutes : St.PubWatchMinutes / 60), 70);
            bool pload = true;
            void PubSave()
            {
                if (pload) return;
                St.PubWatchMode = pmodes[Math.Max(0, pmode.SelectedIndex)].Item1;
                St.PubWatchUnit = punit.SelectedIndex == 0 ? "분" : "시간";
                int m = (int)pnum.Value * (St.PubWatchUnit == "시간" ? 60 : 1);
                if (m < 5) { m = 5; if (St.PubWatchUnit == "분") { pload = true; pnum.Value = 5; pload = false; } }
                St.PubWatchMinutes = Math.Min(m, 7 * 24 * 60);
                pnum.Enabled = punit.Enabled = St.PubWatchMode == "interval";
                H.Save(); H.Publisher.StartWatch();
            }
            pmode.SelectedIndexChanged += (_, _) => PubSave(); punit.SelectedIndexChanged += (_, _) => PubSave(); pnum.ValueChanged += (_, _) => PubSave();
            pnum.Enabled = punit.Enabled = St.PubWatchMode == "interval";
            pload = false;
            Help.Attach(pmode, "이 PC 는 배포용 PC(서명 열쇠 있음)입니다. GitHub 'upload'·배포할 파일 폴더에 올려 둔 새 버전을 확인해서 서명·배포하는 때입니다. (배포 화면에도 같은 설정이 있습니다)");
            up.Add(Theme.Row(Theme.Caption("배포 확인", 110), pmode, pnum, punit, Theme.Caption("마다", 40)));
        }
        up.Add(autoIn); up.Add(cleanOld);
        var upRes = Result();
        var check = Theme.Btn("새 버전 확인", null, true, "\uE895");
        var install = Theme.Btn("지금 업데이트", null, false, "\uE896");
        install.Enabled = H.Updater.Available != null;
        check.Click += (_, _) => Run(check, async () =>
        {
            St.UpdateUrl = url.Text.Trim(); H.Save();
            var r = await H.Updater.CheckAsync(true);
            install.Enabled = H.Updater.Available != null;
            return r;
        }, upRes);
        install.Click += (_, _) =>
        {
            if (!DarkDialog.Confirm(Owner, "업데이트", $"v{H.Updater.Available?.version} 로 업데이트합니다. 프로그램이 잠깐 꺼졌다가 다시 켜집니다. 설정은 그대로입니다.")) return;
            var prog = new Progress<int>(p => upRes.Text = $"내려받는 중... {p}%");
            Run(install, () => H.Updater.DownloadAndInstallAsync(prog), upRes);
        };
        var fromFile = Theme.Btn("파일로 업데이트", (_, _) =>
        {
            using var od = new OpenFileDialog { Filter = "PC Care 실행 파일 또는 받은 zip|*.exe;*.zip", Title = "새 버전 PcCare.exe 또는 받은 zip 선택" };
            if (od.ShowDialog(Owner) != DialogResult.OK) return;
            string v;
            try { v = PublishService.VersionOf(PublishService.ExeFrom(od.FileName)); } catch (Exception ex) { upRes.Text = ex.Message; Relayout(); return; }
            if (DarkDialog.Confirm(Owner, "파일로 업데이트", $"선택한 파일 버전: {v}\n지금 버전: {AppInfo.Version}\n교체할까요? 설정은 그대로입니다."))
            { upRes.Text = H.Updater.InstallFromFile(od.FileName); Relayout(); }
        }, false, "\uE8E5");
        up.Add(Theme.Row(check, install, fromFile));
        up.Add(upRes);
        if (St.LastUpdateCheck != default) up.Add(Theme.Note($"마지막 확인: {St.LastUpdateCheck:yyyy-MM-dd HH:mm}"));
        if (H.IsPublisher) // 배포 받은 PC 에는 안 보임
        {
            var pubBtn = Theme.Btn("배포 (만든 사람용) 열기", (_, _) => H.Navigate("publish"), false, "\uE898");
            pubBtn.Tip = "내가 만든 새 버전을 GitHub 에 올려서 다른 PC 들이 자동 업데이트하게 하는 화면";
            up.Add(Theme.Row(pubBtn));
        }
        Add(up);

        // ---- 설치 / 제거 ----
        var inst = new Card("이 PC 에 설치 · 제거", AppInfo.IsInstalled ? $"설치됨: {AppInfo.InstallDir}" : $"지금 실행 위치: {AppInfo.ExeDir}");
        var instRes = Result();
        if (!AppInfo.IsInstalled && !AppInfo.Portable)
        {
            var ib = Theme.Btn("이 PC 에 설치", null, true, "\uE896");
            ib.Tip = "사용자 폴더에 설치하고 시작 메뉴·바탕화면 바로가기를 만듭니다. 관리자 권한 없이 자동 업데이트됩니다.";
            ib.Click += (_, _) => Run(ib, () => H.Installer.InstallAsync(true), instRes);
            inst.Add(Theme.Row(ib));
        }
        var ub = Theme.Btn("PC 에서 제거", null, false, "\uE74D");
        ub.Tip = "자동 실행과 바로가기를 지우고 설치 폴더를 삭제합니다.";
        ub.Click += (_, _) =>
        {
            if (!DarkDialog.Confirm(Owner, "PC Care 제거", "PC Care 를 이 PC 에서 제거할까요?")) return;
            bool undo = DarkDialog.Confirm(Owner, "Windows 설정", "PC Care 가 바꾼 Windows 설정(광고 끄기 등)도 원래대로 되돌릴까요?", "되돌리기", "그대로 두기");
            bool wipe = DarkDialog.Confirm(Owner, "설정·기록", "PC Care 설정과 기록도 지울까요? (다시 설치할 때 처음부터 시작)", "지우기", "남겨두기");
            Run(ub, () => H.Installer.UninstallAsync(undo, wipe), instRes);
        };
        inst.Add(Theme.Row(ub));
        inst.Add(instRes);
        Add(inst);
    }

    /// <summary>각 모니터에 큰 번호를 2초간 표시</summary>
    public static void IdentifyMonitors()
    {
        var all = Screen.AllScreens;
        for (int i = 0; i < all.Length; i++)
        {
            var s = all[i];
            var f = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, TopMost = true, ShowInTaskbar = false,
                BackColor = Theme.Accent, Size = new Size(Theme.S(220), Theme.S(180)), AutoScaleMode = AutoScaleMode.None
            };
            f.Location = Monitors.Center(s, f.Size);
            var l = new Label { Dock = DockStyle.Fill, Text = (i + 1).ToString(), Font = new Font("Malgun Gothic", 72, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter };
            f.Controls.Add(l);
            var t = new System.Windows.Forms.Timer { Interval = 2200 };
            t.Tick += (_, _) => { t.Dispose(); f.Close(); f.Dispose(); };
            f.Show(); t.Start();
        }
    }

    public override void OnShow()
    {
        _version.Text = $"실행 파일: {AppInfo.ExePath}\n설정 저장: {AppInfo.DataDir}{(AppInfo.Portable ? " (휴대용 모드)" : "")}\n" +
                        $"권한: {(SysInfo.IsAdmin ? "관리자" : "일반 사용자")} · {(H.SafeMode ? "안전 모드" : "보통 모드")}";
        Relayout();
    }
}
