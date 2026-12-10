using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>
/// 배포 (만든 사람용) - GitHub 배포 전용 공개 저장소의 Releases.
/// 1 서명 열쇠 → 2 GitHub 연결 → 3 새 버전 배포 → 4 새 사람에게 줄 설치 링크
/// </summary>
public sealed class PublishPage : Page
{
    readonly Label _keyState = Theme.Lbl("");
    readonly TextBox _owner, _repo, _token, _newExe, _notes, _mirror;
    readonly Label _connRes, _pubRes, _instRes, _newVer = Theme.Lbl("", Theme.Small, Theme.Sub), _urls = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly Label _instLink = Theme.Lbl("", Theme.Base, Theme.Accent);

    public PublishPage(AppHost h) : base(h, "배포 (만든 사람용) · GitHub",
        "새 버전을 GitHub 에 올리면, 설치 파일로 설치한 다른 PC 들이 자동으로 업데이트합니다. 처음 한 번만 1~2단계를 하면, 그다음부터는 새 버전으로 켜기만 해도 자동 배포됩니다.")
    {
        // ---------- 1. 열쇠 ----------
        var c1 = new Card("1. 서명 열쇠", "업데이트에 J님 서명을 붙입니다. 다른 PC 들은 서명이 맞는 업데이트만 설치하므로, GitHub 계정이나 토큰이 새어도 가짜 업데이트는 설치되지 않습니다.");
        c1.Add(_keyState);
        c1.Add(Theme.Row(
            Tip(Theme.Btn("열쇠 만들기", (_, _) => { UpdateSign.CreateKeys(); St.PublisherMode = true; H.Save(); RefreshKey(); }, true, "\uE8D7"), "처음 한 번만 누릅니다. 이미 있으면 새로 만들지 않습니다."),
            Tip(Theme.Btn("열쇠 폴더 열기", (_, _) => Shell.OpenFolder(UpdateSign.KeyDir), false, "\uE838"), "USB 등에 백업해 두세요. 이 폴더는 절대 클라우드에 올리지 마세요.")));
        c1.Add(Theme.Lbl("⚠ '비밀열쇠' 파일은 누구에게도 주지 말고 클라우드에도 올리지 마세요. USB 같은 곳에 따로 백업해 두세요. 잃어버리면 이미 나눠준 PC 들은 새 업데이트를 받지 못합니다.", Theme.Small, Theme.Warn));
        Add(c1);

        // ---------- 2. GitHub 연결 ----------
        var c2 = new Card("2. GitHub 연결 (처음 한 번)", null);
        c2.Add(Theme.Lbl(
            "① GitHub 에서 새 저장소를 만듭니다: 이름 PcCare-release, 공개(Public), 'Add a README file' 켜기.  소스 코드는 올리지 않습니다 (exe·설치 파일만 올라감).\n" +
            "② 토큰을 만듭니다: Fine-grained token → Repository access 'Only select repositories' 에서 그 저장소만 → Permissions 의 Contents 를 'Read and write'.\n" +
            "③ 아래에 계정 이름, 저장소 이름, 토큰을 넣고 '연결 확인'.", Theme.Small, Theme.Sub));
        c2.Add(Theme.Row(
            Tip(Theme.Btn("새 저장소 만들기 열기", (_, _) => Shell.Open("https://github.com/new"), false, "\uE710"), "GitHub 새 저장소 화면을 엽니다. 공개(Public) + README 켜기."),
            Tip(Theme.Btn("토큰 만들기 열기", (_, _) => Shell.Open("https://github.com/settings/personal-access-tokens/new"), false, "\uE8D7"), "Fine-grained 토큰: 그 저장소 하나만, Contents 읽기/쓰기.")));
        _owner = Input(St.GhOwner, 300);
        _owner.PlaceholderText = "GitHub 계정 이름 (github.com/여기)";
        _repo = Input(St.GhRepo, 300);
        _repo.PlaceholderText = "PcCare-release";
        _token = Input("", 420);
        _token.UseSystemPasswordChar = true;
        _token.PlaceholderText = string.IsNullOrEmpty(St.GhTokenProtected) ? "github_pat_... 로 시작하는 토큰" : "저장됨 (바꿀 때만 입력)";
        foreach (var tb in new[] { _owner, _repo, _token }) tb.Leave += (_, _) => SaveFields();
        c2.Add(Theme.Row(Theme.Caption("계정 이름", 110), _owner));
        c2.Add(Theme.Row(Theme.Caption("저장소 이름", 110), _repo));
        c2.Add(Theme.Row(Theme.Caption("토큰", 110), _token));
        _connRes = Result();
        var conn = Tip(Theme.Btn("연결 확인", null, true, "\uE73E"), "토큰으로 저장소에 접속해서 공개 여부와 올리기 권한을 확인합니다.");
        conn.Click += (_, _) => { SaveFields(); Run(conn, H.Publisher.ConnectAsync, _connRes); };
        c2.Add(Theme.Row(conn, Tip(Theme.Btn("저장소 열기", (_, _) => { SaveFields(); Shell.Open(H.Publisher.Repo().RepoUrl); }, false, "\uE774"), "배포 저장소를 웹에서 엽니다.")));
        c2.Add(_connRes);
        c2.Add(Theme.Lbl("🔒 토큰은 이 PC 의 이 Windows 사용자만 풀 수 있게 암호화해서 저장합니다. 그 저장소 하나에만 쓰기 권한이 있는 토큰을 쓰고, GitHub 계정에는 2단계 인증을 켜 두세요.", Theme.Small, Theme.Sub));
        c2.Add(_urls);
        Add(c2);

        // ---------- 3. 배포 ----------
        var c3 = new Card("3. 새 버전 배포", "새 PcCare.exe (또는 받은 zip) 를 고르고 '배포하기'를 누르면 서명 → 설치 파일 만들기 → GitHub 릴리스 올리기를 한 번에 합니다. 주소가 늘 같아서 다른 PC 들이 자동으로 찾아갑니다.");
        _newExe = Input(AppInfo.ExePath, 430);
        _newExe.TextChanged += (_, _) => ShowNewVersion();
        c3.Add(Theme.Row(_newExe, Theme.Btn("exe 고르기", (_, _) =>
        {
            using var od = new OpenFileDialog { Filter = "PC Care 실행 파일 또는 받은 zip|*.exe;*.zip", Title = "배포할 새 PcCare.exe (받은 zip 을 골라도 됨)" };
            if (od.ShowDialog(Owner) == DialogResult.OK) _newExe.Text = od.FileName;
        }, false, "\uE8E5")));
        c3.Add(_newVer);
        _notes = Input("", 520);
        _notes.PlaceholderText = "비워 두면 변경 기록에서 이번에 바뀐 내용을 자동으로 넣습니다";
        var preview = Theme.Btn("자동 내용 보기", (_, _) =>
        {
            string src = _newExe.Text.Trim(), ver;
            try { ver = PublishService.VersionOf(PublishService.ExeFrom(src)); } catch { ver = AppInfo.Version; src = AppInfo.ExePath; }
            var n = ChangeNotes.ForFile(src, St.PubLastVersion, ver);
            DarkDialog.Info(Owner, "배포할 때 자동으로 들어갈 바뀐 점",
                string.IsNullOrWhiteSpace(n) ? "변경 기록(CHANGELOG.md)에 이 버전 내용이 없습니다. '바뀐 점' 칸에 직접 쓰세요." :
                $"마지막 배포(v{(string.IsNullOrEmpty(St.PubLastVersion) ? "없음" : St.PubLastVersion)}) 다음부터 v{ver} 까지:\n\n" + (n.Length > 1500 ? n[..1500] + "\n…" : n));
        }, false, "\uE7B3");
        preview.Tip = "'바뀐 점'을 비워 두면 GitHub 배포 설명과 받는 사람 PC 의 업데이트 알림에 이 내용이 들어갑니다.";
        c3.Add(Theme.Row(Theme.Caption("바뀐 점", 70), _notes, preview));
        _pubRes = Result();
        var pub = Tip(Theme.Btn("배포하기", null, true, "\uE898"), "서명하고 GitHub 에 새 릴리스(PcCare.exe, 설치 파일, update.json)를 올립니다.");
        pub.Click += (_, _) => Run(pub, PublishAsync, _pubRes);
        var check = Tip(Theme.Btn("배포 상태 확인", null, false, "\uE73E"), "다른 PC 가 보는 것처럼 update.json 을 읽어 버전과 서명을 확인합니다.");
        check.Click += (_, _) => Run(check, H.Publisher.CheckAsync, _pubRes);
        c3.Add(Theme.Row(pub, check));
        c3.Add(_pubRes);
        var auto = new Toggle("이 PC 의 PC Care 가 새 버전으로 업데이트되면 자동으로 배포 (버튼 안 눌러도 됨)", St.AutoPublish);
        auto.CheckedChanged += (_, _) => { St.AutoPublish = auto.Checked; H.Save(); };
        Help.Attach(auto, "새 버전으로 바꿔서 한 번 실행하면, 15초 뒤 자동으로 서명·업로드합니다. 다른 PC 들은 6시간 안에 자동 업데이트.");
        c3.Add(auto);
        _mirror = Input(St.PubMirrorFolder, 430);
        _mirror.PlaceholderText = @"예: D:\PcCare_v1.4.1_전체 (새 버전이 되면 이 폴더의 PcCare.exe 를 최신으로)";
        _mirror.Leave += (_, _) => SaveFields();
        var mirRes = Result();
        c3.Add(Theme.Row(Theme.Caption("사본 폴더", 90), _mirror,
            Tip(Theme.Btn("폴더 고르기", (_, _) =>
            {
                using var fd = new FolderBrowserDialog { SelectedPath = _mirror.Text };
                if (fd.ShowDialog(Owner) == DialogResult.OK) { _mirror.Text = fd.SelectedPath; SaveFields(); }
            }, false, "\uE8B7"), "최신 버전을 늘 복사해 둘 폴더를 고릅니다."),
            Tip(Theme.Btn("지금 맞추기", (_, _) => { SaveFields(); mirRes.Text = H.Publisher.Mirror() ?? "사본 폴더를 먼저 골라 주세요."; Relayout(); }, false, "\uE895"), "지금 실행 중인 버전으로 사본 폴더를 바로 맞춥니다.")));
        c3.Add(mirRes);
        Add(c3);

        // ---------- 올려 두면 자동 배포 ----------
        var cw = new Card("올려 두기만 하면 자동 배포 (이 PC 가 켜져 있을 때)",
            "새 버전 파일을 아래 중 한 곳에 올려 두면, 이 PC 의 PC Care 가 정한 때(기본: 켤 때 + 6시간마다 — 분·시간 단위로 바꿀 수 있음, 또는 '지금 확인')에 알아채서 서명하고 배포합니다. 설치된 모든 PC(이 PC 포함)는 지금 버전에서 바로 새 버전으로 자동 업데이트합니다. " +
            "서명 열쇠는 이 PC 에만 있어서, 다른 사람이 저장소나 파일을 올려도 다른 PC 에는 설치되지 않습니다.");
        var watchRes = Result();
        var watch = new Toggle("올려 둔 새 버전을 자동으로 배포", St.PubWatch);
        watch.CheckedChanged += (_, _) => { St.PubWatch = watch.Checked; H.Save(); H.Publisher.StartWatch(); ShowWatch(); };
        var dl = new Toggle("다운로드 폴더도 보기 (찾으면 배포할지 한 번 물어봄)", St.PubWatchDownloads);
        dl.CheckedChanged += (_, _) => { St.PubWatchDownloads = dl.Checked; H.Save(); H.Publisher.StartWatch(); };
        cw.Add(watch);
        // 확인하는 때: 방식 + (주기면) 숫자 + 단위(분·시간)
        var modes = new[] { ("interval", "PC Care 를 켤 때 + 정한 주기마다"), ("start", "PC Care 를 켤 때만"), ("manual", "직접 '지금 확인'을 누를 때만") };
        var mode = Theme.Combo(modes.Select(m => m.Item2), 250);
        mode.SelectedIndex = Math.Max(0, Array.FindIndex(modes, m => m.Item1 == St.PubWatchMode));
        var units = new[] { "분", "시간" };
        var unit = Theme.Combo(units, 70);
        unit.SelectedIndex = St.PubWatchUnit == "분" ? 0 : 1;
        var num = Theme.Num(1, 999, Math.Max(1, St.PubWatchUnit == "분" ? St.PubWatchMinutes : St.PubWatchMinutes / 60), 70);
        bool loading = true;
        void SaveInterval()
        {
            if (loading) return;
            St.PubWatchMode = modes[Math.Max(0, mode.SelectedIndex)].Item1;
            St.PubWatchUnit = units[Math.Max(0, unit.SelectedIndex)];
            int m = (int)num.Value * (St.PubWatchUnit == "시간" ? 60 : 1);
            if (m < 5) { m = 5; if (St.PubWatchUnit == "분") { loading = true; num.Value = 5; loading = false; } } // 너무 잦으면 GitHub 이 막을 수 있어 5분 이상
            St.PubWatchMinutes = Math.Min(m, 7 * 24 * 60);
            num.Enabled = unit.Enabled = St.PubWatchMode == "interval";
            H.Save(); H.Publisher.StartWatch(); ShowWatch();
        }
        mode.SelectedIndexChanged += (_, _) => SaveInterval();
        unit.SelectedIndexChanged += (_, _) => SaveInterval();
        num.ValueChanged += (_, _) => SaveInterval();
        num.Enabled = unit.Enabled = St.PubWatchMode == "interval";
        loading = false;
        Help.Attach(mode, "GitHub 과 폴더를 확인하는 때. 한 번 확인할 때 작은 웹 요청 두 번(1KB 남짓)이라 PC 가 느려지지 않습니다. 새 버전이 있을 때만 내려받고 서명·업로드합니다 (게임·작업 중이면 끝난 뒤). '배포할 파일' 폴더는 넣는 즉시 알아챕니다.");
        Help.Attach(num, "주기: 5분 ~ 7일. 단위는 오른쪽에서 분·시간 중에 고릅니다.");
        cw.Add(Theme.Row(Theme.Caption("확인하는 때", 90), mode, num, unit, Theme.Caption("마다", 40)));
        cw.Add(Theme.Note(
            "① GitHub 에 올리기 (어디서든, 휴대폰으로도): 배포 저장소 > Releases > 'Draft a new release' → 태그에 upload 입력 → 받은 PcCare zip 을 끌어다 놓고 'Save draft' (공개 Publish 말고 초안 저장). 처리하면 초안은 자동으로 지워집니다.\n" +
            "② 이 PC 의 '배포할 파일' 폴더에 zip 을 넣기: 넣는 즉시 묻지 않고 배포합니다.\n" +
            "③ 다운로드 폴더에 받기만 하기: PcCare_v1.2.3 처럼 버전이 든 파일을 찾으면 배포할지 한 번 묻습니다."));
        cw.Add(dl);
        FlatBtn now = null;
        now = Theme.Btn("지금 확인", (_, _) => Run(now, async () => { var r = await H.Publisher.ScanIncomingAsync(true); ShowWatch(); return r; }, watchRes), true, "\uE72C");
        cw.Add(Theme.Row(now,
            Theme.Btn("배포할 파일 폴더 열기", (_, _) => Shell.OpenFolder(PublishService.DropFolder), false, "\uE8B7"),
            Theme.Btn("GitHub 초안 만들기 열기", (_, _) => { var r = H.Publisher.Repo(); if (!string.IsNullOrEmpty(r.Owner)) Shell.Open($"{r.RepoUrl}/releases/new?tag=upload&title=%EC%98%AC%EB%A6%AC%EA%B8%B0"); }, false, "\uE774")));
        cw.Add(watchRes);
        void ShowWatch()
        {
            watchRes.Text = !UpdateSign.HasPrivateKey ? "서명 열쇠가 있는 이 PC(만든 사람 PC)에서만 동작합니다."
                : !St.PubWatch ? "꺼져 있습니다."
                : H.Publisher.WatchStatus.Length > 0 ? H.Publisher.WatchStatus
                : St.PubWatchMode == "interval" ? $"켜져 있습니다. PC Care 를 켤 때와 {(St.PubWatchMinutes % 60 == 0 ? $"{St.PubWatchMinutes / 60}시간" : $"{St.PubWatchMinutes}분")}마다 확인합니다." : St.PubWatchMode == "start" ? "켜져 있습니다. PC Care 를 켤 때 확인합니다." : "'지금 확인'을 누를 때만 확인합니다.";
            Relayout();
        }
        ShowWatch();
        Add(cw);

        // ---------- 4. 설치 링크 ----------
        var c4 = new Card("4. 새 사람에게 줄 설치 링크", "배포할 때마다 설치 파일(exe + 배포 설정)이 같이 올라갑니다. 아래 링크는 늘 최신 설치 파일을 가리키므로 한 번 보내 둔 링크를 계속 쓰면 됩니다.");
        _instRes = Result();
        var copy = Tip(Theme.Btn("링크 복사", (_, _) =>
        {
            SaveFields();
            if (!H.Publisher.Ready(out var why)) { _instRes.Text = why; _instRes.ForeColor = Theme.Warn; Relayout(); return; }
            try { Clipboard.SetText(H.Publisher.InstallerUrl); _instRes.Text = "링크를 복사했습니다. 카톡·메일로 보내면 됩니다."; _instRes.ForeColor = Theme.Good; } catch { }
            Relayout();
        }, true, "\uE8C8"), "설치 파일 내려받기 링크를 복사합니다.");
        var desk = Tip(Theme.Btn("바탕화면에 설치 파일 저장", (_, _) => { _instRes.Text = H.Publisher.SaveInstallerToDesktop(); _instRes.ForeColor = Theme.Good; Relayout(); }, false, "\uE74E"),
            "USB 나 메신저 파일로 직접 줄 때 씁니다.");
        c4.Add(Theme.Row(copy, desk));
        c4.Add(_instLink);
        c4.Add(_instRes);
        c4.Add(Theme.Lbl("받은 사람은 zip 을 풀고 PcCare.exe 를 실행 → '이 PC 에 설치'. 'Windows의 PC 보호' 창이 뜨면 '추가 정보 → 실행'을 누르라고 알려주세요.", Theme.Small, Theme.Sub));
        Add(c4);
    }

    static FlatBtn Tip(FlatBtn b, string t) { b.Tip = t; return b; }

    static TextBox Input(string v, int w)
    {
        var t = Theme.Input(v, w);
        t.Height = Theme.S(28);
        return t;
    }

    void SaveFields()
    {
        St.GhOwner = _owner.Text.Trim();
        St.GhRepo = string.IsNullOrWhiteSpace(_repo.Text) ? "PcCare-release" : _repo.Text.Trim();
        if (_token.Text.Trim().Length > 0)
        {
            St.GhTokenProtected = Secret.Protect(_token.Text.Trim());
            _token.Text = "";
            _token.PlaceholderText = "저장됨 (바꿀 때만 입력)";
        }
        if (_mirror != null) St.PubMirrorFolder = _mirror.Text.Trim();
        H.Save();
        ShowUrls();
    }

    void ShowUrls()
    {
        bool ok = !string.IsNullOrEmpty(St.GhOwner);
        _urls.Text = ok ? $"업데이트 주소(자동): {H.Publisher.FeedUrl}" : "";
        _instLink.Text = ok ? H.Publisher.InstallerUrl : "";
    }

    void RefreshKey()
    {
        if (UpdateSign.HasPrivateKey)
        {
            _keyState.Text = $"✔ 열쇠 있음 · 지문 {UpdateSign.Fingerprint(UpdateSign.PublicKey())}  (다른 PC 의 설정 > 업데이트에도 같은 지문이 보이면 J님 배포를 받는 중입니다)";
            _keyState.ForeColor = Theme.Good;
        }
        else
        {
            _keyState.Text = "아직 열쇠가 없습니다. '열쇠 만들기'를 눌러 주세요.";
            _keyState.ForeColor = Theme.Warn;
        }
        ShowNewVersion();
        ShowUrls();
        Relayout();
    }

    void ShowNewVersion()
    {
        var p = _newExe?.Text.Trim() ?? "";
        if (!File.Exists(p)) { _newVer.Text = "파일이 없습니다."; return; }
        string v;
        try { v = PublishService.VersionOf(p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? PublishService.ExeFrom(p) : p); } catch { v = "?"; }
        _newVer.Text = $"이 파일 버전: v{v}" + (string.IsNullOrEmpty(St.PubLastVersion) ? "" : $"   ·   마지막으로 배포한 버전: v{St.PubLastVersion}");
    }

    async Task<string> PublishAsync()
    {
        SaveFields();
        if (!H.Publisher.Ready(out var why)) return why;
        string src;
        try { src = PublishService.ExeFrom(_newExe.Text.Trim()); } catch (Exception ex) { return ex.Message; }
        var ver = PublishService.VersionOf(src);
        if (Version.TryParse(ver, out var v) && Version.TryParse(St.PubLastVersion, out var last) && v <= last &&
            !DarkDialog.Confirm(Owner, "같거나 낮은 버전", $"v{ver} 은(는) 마지막으로 배포한 v{St.PubLastVersion} 보다 높지 않습니다. 다른 PC 들은 업데이트하지 않습니다. 그래도 올릴까요?"))
            return "취소했습니다.";
        var prog = new Progress<int>(p => { _pubRes.Text = $"올리는 중... {p}%"; _pubRes.ForeColor = Theme.Accent; H.SetProgress(p); });
        var r = await H.Publisher.PublishAsync(src, _notes.Text.Trim(), prog);
        ShowNewVersion();
        return r;
    }

    public override void OnShow() => RefreshKey();
}
