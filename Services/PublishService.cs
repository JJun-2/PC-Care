using System.IO.Compression;
using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 배포 (만든 사람 PC 에서만 동작) - GitHub 배포 전용 공개 저장소의 Releases 사용.
/// - 새 버전 배포: 서명 → 릴리스(초안) → PcCare.exe·설치 파일·update.json 업로드 → 최신으로 공개
/// - 받는 PC 는 늘 같은 주소(releases/latest/download/update.json)를 확인
/// - 설치 파일: 배포할 때마다 같이 올라가므로 설치 링크 하나가 늘 최신
/// - 자동 배포: 만든 사람 PC 의 PC Care 가 새 버전으로 처음 켜지면 알아서 배포
/// - 사본 폴더: 새 버전이 되면 지정한 폴더(예: D:\PcCare_v1.4.1_전체)의 exe 도 최신으로
/// </summary>
public sealed class PublishService
{
    readonly AppHost H;
    public PublishService(AppHost h) => H = h;

    public const string FeedName = "update.json";
    public const string ExeName = "PcCare.exe";
    public const string InstallerName = "PcCare_Setup.zip";
    public const string InstallerLocalName = "PcCare_설치파일.zip";

    public GitHubRelease Repo() => new()
    {
        Owner = H.S.GhOwner?.Trim(),
        Repo = H.S.GhRepo?.Trim(),
        Token = Secret.Unprotect(H.S.GhTokenProtected)
    };

    public string FeedUrl => Repo().LatestUrl(FeedName);
    public string InstallerUrl => Repo().LatestUrl(InstallerName);

    static readonly System.Text.RegularExpressions.Regex NameRx = new("^[A-Za-z0-9-][A-Za-z0-9._-]{0,99}$");

    bool Basic(out string why)
    {
        var s = H.S;
        if (!NameRx.IsMatch(s.GhOwner ?? "")) { why = "2단계: GitHub 계정 이름을 넣어 주세요."; return false; }
        if (!NameRx.IsMatch(s.GhRepo ?? "")) { why = "2단계: 저장소 이름을 넣어 주세요 (예: PcCare-release)."; return false; }
        if (string.IsNullOrEmpty(Secret.Unprotect(s.GhTokenProtected))) { why = "2단계: GitHub 토큰을 넣어 주세요."; return false; }
        why = null; return true;
    }

    public bool Ready(out string why)
    {
        if (!UpdateSign.HasPrivateKey) { why = "1단계: 서명 열쇠를 먼저 만들어 주세요."; return false; }
        return Basic(out why);
    }

    public static string VersionOf(string exe)
    {
        try { return (FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "").Split('+')[0].Trim(); }
        catch { return ""; }
    }

    /// <summary>받은 zip 을 바로 골라도 되게: zip 이면 안의 PcCare.exe 를 꺼냄</summary>
    public static string ExeFrom(string path)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return path;
        using var z = ZipFile.OpenRead(path);
        var e = z.Entries.Where(x => x.Name.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(x => x.FullName.Count(c => c == '/')).FirstOrDefault()
                ?? throw new Exception("zip 안에 PcCare.exe 가 없습니다.");
        var dir = Path.Combine(Path.GetTempPath(), "pccare_from_zip");
        Directory.CreateDirectory(dir);
        var outp = Path.Combine(dir, ExeName);
        e.ExtractToFile(outp, true);
        return outp;
    }

    static void CopyOver(string src, string dest)
    {
        if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) return;
        using var i = File.OpenRead(src);
        using var o = new FileStream(dest, FileMode.Create, FileAccess.Write);
        i.CopyTo(o);
    }

    static string Json(object o) => JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>연결 확인</summary>
    public async Task<string> ConnectAsync()
    {
        if (!Basic(out var why)) return why;
        return await Repo().CheckRepoAsync();
    }

    /// <summary>설치 파일 zip 만들기 (exe + 배포 설정 + 안내문)</summary>
    string BuildInstaller(string exe)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "pccare_installer");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        File.Copy(exe, Path.Combine(tmp, ExeName));
        DistConfig.Write(tmp, FeedUrl, UpdateSign.PublicKey(), AppInfo.Author, InstallerUrl);
        File.WriteAllText(Path.Combine(tmp, "먼저 읽어주세요.txt"),
            $"PC Care ({AppInfo.Author})\r\n\r\n" +
            "1. 이 압축을 풀고 PcCare.exe 를 실행하세요. (같이 들어 있는 배포설정 파일과 같은 폴더에 있어야 합니다)\r\n" +
            "2. 'Windows의 PC 보호' 창이 뜨면 '추가 정보' → '실행'을 누르세요.\r\n" +
            "3. 처음 실행할 때 '이 PC 에 설치'를 누르면, 새 버전이 나올 때 자동으로 업데이트됩니다.\r\n" +
            "4. 사용법은 프로그램 안에서 F1 을 누르면 나옵니다.\r\n", Encoding.UTF8);
        var outDir = Path.Combine(AppInfo.DataDir, "publish");
        Directory.CreateDirectory(outDir);
        var zip = Path.Combine(outDir, InstallerName);
        if (File.Exists(zip)) File.Delete(zip);
        ZipFile.CreateFromDirectory(tmp, zip, CompressionLevel.Optimal, false, Encoding.UTF8);
        Directory.Delete(tmp, true);
        return zip;
    }

    /// <summary>배포: 서명 → 설치 파일 만들기 → GitHub 릴리스로 올리기</summary>
    public async Task<string> PublishAsync(string src, string notes, IProgress<int> progress = null)
    {
        if (!Ready(out var why)) return why;
        var original = src;
        src = ExeFrom(src);
        if (!File.Exists(src)) return "배포할 exe 파일이 없습니다.";
        var ver = VersionOf(src);
        if (!Version.TryParse(ver, out _)) return "exe 버전을 읽지 못했습니다. PC Care exe 가 맞는지 확인하세요.";
        var gh = Repo();
        var tag = "v" + ver;
        // 바뀐 점을 비워 두면 변경 기록(CHANGELOG)에서 '마지막 배포 다음 ~ 이번 버전' 내용을 자동으로 채움
        if (string.IsNullOrWhiteSpace(notes)) notes = ChangeNotes.ForFile(original, H.S.PubLastVersion, ver);
        var sha = UpdateService.Sha256(src);
        var sig = UpdateSign.Sign(ver, sha);
        var installer = BuildInstaller(src);
        var feed = Path.Combine(Path.GetTempPath(), "pccare_update.json");
        File.WriteAllText(feed, Json(new UpdateInfo
        {
            version = ver, url = gh.TagUrl(tag, ExeName), sha256 = sha, signature = sig,
            notes = notes ?? "", published = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
        }), new UTF8Encoding(false));
        // 큰 파일 두 개 → update.json 순서 (진행률: exe 0~60%, 설치 파일 60~100%)
        var assets = new List<(string, string, string)>
        {
            (ExeName, src, "application/octet-stream"),
            (InstallerName, installer, "application/zip"),
            (FeedName, feed, "application/json")
        };
        var prog = new Progress<(string name, int pct)>(x =>
            progress?.Report(x.name == ExeName ? x.pct * 60 / 100 : x.name == InstallerName ? 60 + x.pct * 39 / 100 : 99));
        var page = await gh.PublishAsync(tag, $"PC Care {tag}", string.IsNullOrWhiteSpace(notes) ? $"PC Care {tag} ({AppInfo.Author})" : ChangeNotes.ForGitHub(notes) + $"\n\n— {AppInfo.Author}", assets, prog);
        try { File.Delete(feed); } catch { }
        var s = H.S;
        s.PubLastVersion = ver;
        s.PubInstallerLink = InstallerUrl;
        s.UpdateUrl = FeedUrl;                    // 만든 사람 PC 도 같은 배포를 따라가게
        s.UpdatePublicKey = UpdateSign.PublicKey();
        H.Save();
        Log.Act($"v{ver} 배포 (GitHub): {page}");
        return $"v{ver} 배포 완료. 설치한 PC 들은 6시간 안에 자동으로 업데이트합니다. 설치 링크도 이 버전으로 바뀌었습니다.";
    }

    /// <summary>설치 파일을 바탕화면에도 저장 (마지막으로 만든 것)</summary>
    public string SaveInstallerToDesktop()
    {
        var zip = Path.Combine(AppInfo.DataDir, "publish", InstallerName);
        if (!File.Exists(zip)) return "아직 배포한 적이 없습니다. 먼저 '배포하기'를 눌러 주세요.";
        var dest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), InstallerLocalName);
        File.Copy(zip, dest, true);
        return "바탕화면에 저장했습니다: " + InstallerLocalName;
    }

    /// <summary>다른 PC 가 보는 것처럼 update.json 확인</summary>
    public async Task<string> CheckAsync()
    {
        if (!Basic(out var why)) return why;
        try
        {
            var info = await UpdateService.FetchInfoAsync(FeedUrl);
            if (info == null) return "update.json 을 읽지 못했습니다.";
            bool sigOk = UpdateSign.HasPrivateKey && UpdateSign.Verify(UpdateSign.PublicKey(), info.version, info.sha256 ?? "", info.signature);
            return $"✔ 다른 PC 가 보는 버전: v{info.version} · 서명 {(sigOk ? "정상" : "맞지 않음 ⚠")} · 배포 {info.published}";
        }
        catch (Exception ex)
        {
            return ex.Message.Contains("404") ? "아직 배포한 적이 없습니다 ('배포하기'를 누르세요)." : "확인 실패: " + ex.Message;
        }
    }

    /// <summary>사본 폴더(예: D:\PcCare_v1.4.1_전체)를 지금 실행 중인 최신 버전으로 맞춤</summary>
    public string Mirror()
    {
        var dir = H.S.PubMirrorFolder?.Trim();
        if (string.IsNullOrEmpty(dir)) return null;
        try
        {
            Directory.CreateDirectory(dir);
            var targets = Directory.EnumerateFiles(dir, ExeName, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
                                   .Where(f => !f.Contains(Path.DirectorySeparatorChar + "소스코드" + Path.DirectorySeparatorChar)).ToList();
            if (targets.Count == 0) targets.Add(Path.Combine(dir, ExeName));
            foreach (var dest in targets)
            {
                if (VersionOf(dest) != AppInfo.Version) CopyOver(AppInfo.ExePath, dest);
                var d = Path.GetDirectoryName(dest)!;
                File.WriteAllText(Path.Combine(d, "CHANGELOG.md"), AppInfo.Changelog, Encoding.UTF8);
                File.WriteAllText(Path.Combine(d, "버전.txt"), $"{AppInfo.Name} {AppInfo.VersionLabel} ({DateTime.Now:yyyy-MM-dd HH:mm} 갱신) - {AppInfo.Author}", Encoding.UTF8);
            }
            Log.Act($"사본 폴더 갱신: {dir} → {AppInfo.VersionLabel}");
            return $"사본 폴더를 {AppInfo.VersionLabel} 로 맞췄습니다: {dir}";
        }
        catch (Exception ex) { Log.Error("사본 폴더", ex); return "사본 폴더 갱신 실패: " + ex.Message; }
    }

    /// <summary>시작할 때 버전이 바뀌었으면: 사본 폴더 갱신 + (만든 사람 PC 면) 자동 배포</summary>
    public void OnVersionChanged(string oldVersion)
    {
        Task.Run(async () =>
        {
            await Task.Delay(15000);
            var m = Mirror();
            if (m != null) H.Notify("사본 폴더", m);
            if (!H.S.AutoPublish || !UpdateSign.HasPrivateKey) return;
            if (!Ready(out var why)) { H.Notify("자동 배포 못 함", $"v{AppInfo.Version} 을(를) 배포하지 못했습니다: {why}", true, "publish"); return; }
            if (Version.TryParse(H.S.PubLastVersion, out var last) && AppInfo.Ver <= last) return;
            using var task = H.BeginTask($"v{AppInfo.Version} 자동 배포");
            string r;
            try { r = await PublishAsync(AppInfo.ExePath, null, new Progress<int>(p => task.Progress = p + "%")); }
            catch (Exception ex) { r = "자동 배포 실패: " + ex.Message; Log.Error("자동 배포", ex); }
            task.Result = r;
            H.Notify("자동 배포", r, !r.Contains("완료"), "publish");
        });
    }

    // ================================================================== 올려 두면 자동 배포

    /// <summary>여기에 넣은 zip·exe 는 묻지 않고 배포 (만든 사람이 일부러 넣는 곳)</summary>
    public static string DropFolder
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PcCare-배포할파일");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }
    static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    System.Threading.Timer _watchTimer;
    readonly List<FileSystemWatcher> _fsw = new();
    int _scanning;
    public string WatchStatus { get; private set; } = "";
    public DateTime WatchLast { get; private set; }

    public bool CanWatch => H.S.PubWatch && UpdateSign.HasPrivateKey && Ready(out _);

    /// <summary>
    /// 만든 사람 PC 에서만: PC Care 를 켜고 1분 뒤 한 번 + 정한 주기마다(기본 6시간, 분·시간 단위로 고름, 켤 때만·직접만도 가능).
    /// '배포할 파일' 폴더에 파일을 넣으면 바로 (Windows 가 알려 줌 — 계속 들여다보지 않아서 부담 없음)
    /// </summary>
    public void StartWatch()
    {
        StopWatch();
        if (!UpdateSign.HasPrivateKey || !H.S.PubWatch) return;
        var mode = H.S.PubWatchMode;
        if (mode != "manual")
            _watchTimer = new System.Threading.Timer(_ => _ = ScanIncomingAsync(false), null, TimeSpan.FromMinutes(1),
                mode == "interval" ? TimeSpan.FromMinutes(Math.Max(5, H.S.PubWatchMinutes)) : Timeout.InfiniteTimeSpan);
        if (mode == "manual") return; // 직접 누를 때만: 폴더 알림도 끔
        foreach (var dir in new[] { DropFolder, H.S.PubWatchDownloads ? Downloads : null })
        {
            if (dir == null || !Directory.Exists(dir)) continue;
            try
            {
                var w = new FileSystemWatcher(dir) { Filter = "PcCare*", NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = true };
                FileSystemEventHandler on = (_, _) => Soon();
                w.Created += on; w.Changed += on; w.Renamed += (_, _) => Soon();
                _fsw.Add(w);
            }
            catch (Exception ex) { Log.Warn("배포 폴더 감시: " + ex.Message); }
        }
    }

    public void StopWatch()
    {
        _watchTimer?.Dispose(); _watchTimer = null;
        foreach (var w in _fsw) w.Dispose();
        _fsw.Clear();
        _soon?.Dispose(); _soon = null;
    }

    System.Threading.Timer _soon;
    void Soon() { _soon?.Dispose(); _soon = new System.Threading.Timer(_ => _ = ScanIncomingAsync(false), null, TimeSpan.FromSeconds(20), Timeout.InfiniteTimeSpan); } // 내려받기가 끝날 때까지 잠깐

    Version Published => Version.TryParse(H.S.PubLastVersion, out var v) && v > AppInfo.Ver ? v : AppInfo.Ver;

    static Version VerOf(string fileName)
    {
        var m = System.Text.RegularExpressions.Regex.Match(fileName, @"v?(\d+\.\d+\.\d+(?:\.\d+)?)");
        return m.Success && Version.TryParse(m.Groups[1].Value, out var v) ? v : null;
    }

    /// <summary>이름에 버전이 없으면 파일 안의 버전 (exe 는 바로, zip 은 안의 exe)</summary>
    static Version FileVer(string f)
    {
        try { if (IsLocked(f)) return null; return Version.TryParse(VersionOf(ExeFrom(f)), out var v) ? v : null; }
        catch { return null; }
    }

    static bool LooksLikePcCare(string exe)
    {
        try { var fi = FileVersionInfo.GetVersionInfo(exe); return (fi.ProductName ?? "").Contains("PC Care") || (fi.OriginalFilename ?? "").StartsWith("PcCare", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    /// <summary>
    /// 새 버전 찾기 → 배포. manual = '지금 확인' 버튼 (게임 중이어도 함). 결과 문장
    /// </summary>
    public async Task<string> ScanIncomingAsync(bool manual)
    {
        if (!CanWatch) return WatchStatus = !UpdateSign.HasPrivateKey ? "서명 열쇠가 있는 PC(만든 사람 PC)에서만 동작합니다." : !H.S.PubWatch ? "꺼져 있습니다." : (Ready(out var why) ? "" : why);
        if (!manual && H.QuietNow) return WatchStatus = "게임·작업 중이라 끝난 뒤에 확인합니다.";
        if (Interlocked.Exchange(ref _scanning, 1) == 1) return "확인 중입니다.";
        try
        {
            WatchLast = DateTime.Now;
            var have = Published;
            // ① GitHub '올리기' 초안 (저장소에 쓸 수 있는 사람만 올림 → 묻지 않고 배포)
            try
            {
                var gh = Repo();
                var drafts = await gh.UploadDraftsAsync();
                var best = drafts.Select(d => (d, v: VerOf(d.name))).OrderByDescending(x => x.v ?? new Version(0, 0)).FirstOrDefault();
                if (best.d.url != null)
                {
                    var tmp = Path.Combine(Path.GetTempPath(), "pccare_upload_" + best.d.name);
                    await gh.DownloadAssetAsync(best.d.url, tmp);
                    var r = await PublishFileAsync(tmp, have, "GitHub 올리기");
                    if (r.ok || r.old) foreach (var id in drafts.Select(x => x.releaseId).Distinct()) await gh.DeleteReleaseAsync(id); // 처리한 초안 정리
                    try { File.Delete(tmp); } catch { }
                    if (r.ok) return WatchStatus = r.msg;
                }
            }
            catch (Exception ex) { Log.Warn("GitHub 올리기 확인: " + ex.Message); WatchStatus = "GitHub 확인 실패: " + ex.Message; }

            // ①-2 GitHub 'upload' 브랜치 (저장소에 쓸 권한이 있는 사람만 → 묻지 않고 배포, 처리하면 브랜치 지움)
            try
            {
                var gh = Repo();
                var files = await gh.UploadBranchFilesAsync();
                var best = files.Select(x => (x, v: VerOf(x.name))).OrderByDescending(x => x.v ?? new Version(0, 0)).FirstOrDefault();
                if (best.x.name != null)
                {
                    var tmp = Path.Combine(Path.GetTempPath(), "pccare_branch_" + best.x.name);
                    await gh.DownloadBranchFileAsync(best.x.name, tmp);
                    var r = await PublishFileAsync(tmp, have, "GitHub upload 브랜치");
                    if (r.ok || r.old) await gh.DeleteUploadBranchAsync();
                    try { File.Delete(tmp); } catch { }
                    if (r.ok) return WatchStatus = r.msg;
                }
            }
            catch (Exception ex) { Log.Warn("upload 브랜치 확인: " + ex.Message); }

            // ② 배포할 파일 폴더 (묻지 않음) ③ 다운로드 폴더 (처음 보는 새 버전이면 물어봄)
            foreach (var (dir, ask) in new[] { (DropFolder, false), (H.S.PubWatchDownloads ? Downloads : null, true) })
            {
                if (dir == null || !Directory.Exists(dir)) continue;
                var files = Directory.GetFiles(dir, "PcCare*").Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    .Select(f => (f, v: VerOf(Path.GetFileName(f)) ?? (ask ? null : FileVer(f)))).Where(x => x.v != null && x.v > have).OrderByDescending(x => x.v).ToList();
                foreach (var (f, v) in files)
                {
                    var key = $"{f}|{File.GetLastWriteTimeUtc(f):o}";
                    if (H.S.PubSeen.Contains(key)) continue;
                    if (IsLocked(f)) { Soon(); continue; } // 아직 내려받는 중
                    if (ask && !await AskAsync(Path.GetFileName(f), v))
                    {
                        H.S.PubSeen.Add(key); if (H.S.PubSeen.Count > 50) H.S.PubSeen.RemoveAt(0); H.Save();
                        continue;
                    }
                    var r = await PublishFileAsync(f, have, ask ? "다운로드 폴더" : "배포할 파일 폴더");
                    H.S.PubSeen.Add(key); if (H.S.PubSeen.Count > 50) H.S.PubSeen.RemoveAt(0); H.Save();
                    if (r.ok)
                    {
                        if (!ask) try { File.Move(f, Path.Combine(DropFolder, "배포함_" + Path.GetFileName(f)), true); } catch { }
                        return WatchStatus = r.msg;
                    }
                }
            }
            return WatchStatus = $"새로 올린 버전 없음 (배포된 최신 v{have}) · {DateTime.Now:HH:mm} 확인";
        }
        finally { Interlocked.Exchange(ref _scanning, 0); }
    }

    static bool IsLocked(string f)
    {
        try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None); return false; } catch { return true; }
    }

    /// <summary>다운로드 폴더에서 찾은 것은 한 번 물어봄 (아무 파일이나 서명해서 퍼뜨리지 않게)</summary>
    Task<bool> AskAsync(string file, Version v)
    {
        var tcs = new TaskCompletionSource<bool>();
        if (H.Ui == null) { tcs.SetResult(false); return tcs.Task; }
        H.Ui.Post(_ =>
        {
            try
            {
                tcs.TrySetResult(UI.DarkDialog.Confirm(null, "새 버전 배포",
                    $"다운로드 폴더에서 PC Care v{v} 를 찾았습니다.\n{file}\n\n서명해서 배포할까요? 배포하면 설치된 모든 PC(이 PC 포함)가 자동으로 업데이트합니다.\n(직접 받은 파일이 아니면 '아니오'를 누르세요)",
                    "배포하기", "아니오"));
            }
            catch { tcs.TrySetResult(false); }
        }, null);
        return tcs.Task;
    }

    /// <summary>파일 하나 확인 → 배포 → 이 PC 도 업데이트 확인</summary>
    async Task<(bool ok, bool old, string msg)> PublishFileAsync(string file, Version have, string from)
    {
        string exe;
        try { exe = ExeFrom(file); } catch (Exception ex) { return (false, false, ex.Message); }
        if (!LooksLikePcCare(exe)) { Log.Warn($"PC Care exe 가 아니라서 배포 안 함: {file}"); return (false, true, "PC Care 파일이 아닙니다"); }
        if (!Version.TryParse(VersionOf(exe), out var v)) return (false, true, "버전을 읽지 못했습니다");
        if (v <= have) return (false, true, $"이미 배포한 버전(v{v})입니다");
        using var task = H.BeginTask($"v{v} 자동 배포 ({from})");
        string r;
        try { r = await PublishAsync(file, null, new Progress<int>(p => task.Progress = p + "%")); }
        catch (Exception ex) { r = "자동 배포 실패: " + ex.Message; Log.Error("자동 배포", ex); }
        task.Result = r;
        bool ok = r.Contains("완료");
        H.Notify(ok ? "새 버전 배포함" : "자동 배포 실패", ok ? $"{from}에서 찾은 v{v} 를 배포했습니다. 설치된 PC 들이 자동으로 업데이트합니다 (이 PC 도 곧)." : r, !ok, "publish");
        if (ok)
        {
            H.S.LastUpdateCheck = default; H.Save();
            _ = Task.Run(async () => { await H.Updater.CheckAsync(false); await H.Updater.AutoCheckAsync(); }); // 이 PC 도 지금 버전에서 바로 새 버전으로 (확인 주기 설정과 상관없이)
        }
        return (ok, false, ok ? $"v{v} 배포 완료 ({from}, {DateTime.Now:M'/'d HH:mm})" : r);
    }
}
