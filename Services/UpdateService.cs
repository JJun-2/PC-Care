using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>update.json 형식: { "version": "1.1.0", "url": "https://.../PcCare.exe", "sha256": "...", "notes": "바뀐 점" }</summary>
public sealed class UpdateInfo
{
    public string version { get; set; }
    public string url { get; set; }
    public string sha256 { get; set; }
    public string notes { get; set; }
    /// <summary>만든 사람의 비밀 열쇠로 한 서명 (version + sha256)</summary>
    public string signature { get; set; }
    public string published { get; set; }
    public Version Ver => System.Version.TryParse(version, out var v) ? v : new Version(0, 0);
}

/// <summary>
/// 자체 업데이트 (GitHub Releases 등 파일을 바로 주는 주소).
/// 확인용 열쇠가 있으면 서명이 맞는 업데이트만 설치합니다.
/// 1) 업데이트 주소(update.json)를 하루 한 번 확인 → 새 버전이면 알림
/// 2) 내려받아 SHA-256 확인 → 프로그램을 닫고 exe 교체 → 다시 실행 (이전 exe 는 .bak 으로 보관)
/// 3) 주소 없이도 새 PcCare.exe 파일을 골라서 업데이트 가능
/// </summary>
public sealed class UpdateService
{
    readonly AppHost H;
    public UpdateInfo Available { get; private set; }
    public UpdateService(AppHost h) => H = h;

    static string Dir { get { var d = Path.Combine(AppInfo.DataDir, "update"); Directory.CreateDirectory(d); return d; } }

    static HttpClient NewHttp(TimeSpan timeout)
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, UseCookies = true, CookieContainer = new System.Net.CookieContainer() }) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) PcCare-Updater/" + AppInfo.Version);
        return http;
    }

    /// <summary>
    /// 내려받기. 구글 드라이브가 "바이러스 검사를 할 수 없습니다" 확인 화면(HTML)을 주면
    /// 그 화면의 확인 버튼 주소를 찾아서 한 번 더 요청합니다.
    /// </summary>
    static async Task<HttpResponseMessage> GetAsync(HttpClient http, string url)
    {
        url = DriveLink.Direct(url);
        var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        var type = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (!type.Contains("html")) return resp;
        if (!DriveLink.IsDrive(url))
        {
            var host = resp.RequestMessage?.RequestUri?.Host ?? new Uri(url).Host;
            resp.Dispose();
            if (host.Contains("naver"))
                throw new Exception("네이버 MYBOX 공유 링크는 파일 대신 웹 페이지를 보내서 자동 업데이트에 쓸 수 없습니다. 배포 화면에서 GitHub 로 배포해 주세요.");
            if (host.Contains("github"))
                throw new Exception("GitHub 에 아직 배포된 파일이 없거나 저장소가 비공개입니다. 배포 화면에서 '배포하기'를 하고, 저장소를 공개(Public)로 두세요.");
            throw new Exception("이 링크는 파일 대신 웹 페이지를 보냅니다. 파일을 바로 내려받을 수 있는 주소가 필요합니다.");
        }

        var html = await resp.Content.ReadAsStringAsync();
        resp.Dispose();
        var form = System.Text.RegularExpressions.Regex.Match(html, "<form[^>]*id=\"download-form\"[^>]*action=\"([^\"]+)\"");
        if (!form.Success) form = System.Text.RegularExpressions.Regex.Match(html, "action=\"(https://drive\\.usercontent\\.google\\.com/download[^\"]*)\"");
        if (!form.Success)
        {
            if (html.Contains("ServiceLogin") || html.Contains("accounts.google.com"))
                throw new Exception("구글 드라이브 파일이 공유되지 않았습니다. '링크가 있는 모든 사용자'로 공유해 주세요.");
            throw new Exception("구글 드라이브에서 파일을 받지 못했습니다 (다운로드 한도 초과이거나 파일이 지워졌을 수 있음).");
        }
        var q = new List<string>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "<input[^>]*type=\"hidden\"[^>]*name=\"([^\"]+)\"[^>]*value=\"([^\"]*)\""))
            q.Add(Uri.EscapeDataString(m.Groups[1].Value) + "=" + Uri.EscapeDataString(System.Net.WebUtility.HtmlDecode(m.Groups[2].Value)));
        var next = System.Net.WebUtility.HtmlDecode(form.Groups[1].Value) + (q.Count > 0 ? "?" + string.Join("&", q) : "");
        var resp2 = await http.GetAsync(next, HttpCompletionOption.ResponseHeadersRead);
        resp2.EnsureSuccessStatusCode();
        if ((resp2.Content.Headers.ContentType?.MediaType ?? "").Contains("html"))
            throw new Exception("구글 드라이브가 파일 대신 웹 페이지를 보냈습니다. 공유 설정과 링크를 확인하세요.");
        return resp2;
    }

    /// <summary>update.json 읽기 (배포 화면의 '링크 확인'에서도 씀)</summary>
    public static async Task<UpdateInfo> FetchInfoAsync(string feed)
    {
        using var http = NewHttp(TimeSpan.FromSeconds(25));
        using var resp = await GetAsync(http, feed);
        var json = (await resp.Content.ReadAsStringAsync()).Trim().TrimStart('\uFEFF');
        return JsonSerializer.Deserialize<UpdateInfo>(json);
    }

    public async Task<string> CheckAsync(bool manual)
    {
        var url = FeedUrl;
        if (string.IsNullOrEmpty(url)) return "업데이트 주소가 없습니다. 설정에서 넣거나 '파일로 업데이트'를 쓰세요.";
        try
        {
            var info = await FetchInfoAsync(url);
            H.S.LastUpdateCheck = DateTime.Now; H.Save();
            if (info == null || string.IsNullOrEmpty(info.url)) return "업데이트 정보가 올바르지 않습니다";
            if (info.Ver <= AppInfo.Ver) { Available = null; return $"최신 버전입니다 ({AppInfo.VersionLabel})"; }
            if (!manual && info.version == H.S.SkipVersion) return "건너뛰기로 한 버전입니다";
            if (!string.IsNullOrEmpty(PublicKey) && !UpdateSign.Verify(PublicKey, info.version, info.sha256 ?? "", info.signature))
            {
                Available = null;
                Log.Warn($"서명이 맞지 않는 업데이트 정보 무시: v{info.version}");
                return $"v{info.version} 업데이트 정보의 서명이 맞지 않아 설치하지 않습니다. (만든 사람이 올린 것이 아닐 수 있습니다)";
            }
            Available = info;
            return $"새 버전 v{info.version} 이 있습니다" + (string.IsNullOrEmpty(info.notes) ? "" : $"\n{ChangeNotes.Summary(info.notes, 4)}");
        }
        catch (Exception ex)
        {
            Log.Warn("업데이트 확인 실패: " + ex.Message);
            return "업데이트 확인 실패: " + ex.Message;
        }
    }

    /// <summary>하루 한 번 자동 확인</summary>
    /// <summary>실제로 쓰는 업데이트 주소: 사용자가 넣은 주소 → 없으면 exe 에 들어 있는 배포 주소</summary>
    public string FeedUrl => !string.IsNullOrWhiteSpace(H.S.UpdateUrl) ? H.S.UpdateUrl.Trim() : AppInfo.UpdateFeed;

    /// <summary>확인용 열쇠: 배포 설정에서 받은 것 → 없으면 exe 에 들어 있는 것</summary>
    public string PublicKey => !string.IsNullOrWhiteSpace(H.S.UpdatePublicKey) ? H.S.UpdatePublicKey.Trim() : AppInfo.UpdatePublicKey;

    System.Threading.Timer _timer;
    int _busy;
    string _downloaded;

    /// <summary>켤 때(1분 뒤)와 30분마다 깨어나서, 정한 간격(기본 6시간)이 지났으면 확인</summary>
    /// <summary>켜고 1분 뒤 + 주기에 맞춰 깨어남 (주기가 30분보다 짧으면 그 주기로). 받아 둔 업데이트 설치도 이때</summary>
    public void Start()
    {
        _timer?.Dispose();
        int every = H.S.UpdateCheckMode == "interval" ? Math.Clamp(H.S.UpdateCheckMinutes, 5, 30) : 30;
        _timer = new System.Threading.Timer(_ => _ = AutoCheckAsync(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(every));
    }
    bool _checkedThisRun;
    public void Stop() { _timer?.Dispose(); _timer = null; }

    public string Status => string.IsNullOrEmpty(FeedUrl) ? "업데이트 주소 없음"
        : Available != null ? $"새 버전 v{Available.version} {(_downloaded != null ? "설치 대기" : "있음")}"
        : H.S.LastUpdateCheck == default ? "아직 확인 안 함" : $"최신 ({H.S.LastUpdateCheck:MM-dd HH:mm} 확인)";

    public async Task AutoCheckAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (!H.S.AutoCheckUpdate || string.IsNullOrEmpty(FeedUrl)) return;
            if (H.QuietNow) return; // 게임·작업 중에는 확인·내려받기도 쉼 (끝난 뒤 30분 안에)
            // 확인하는 때: 켤 때 한 번 + (주기 방식이면) 정한 분마다 / 켤 때만 / 직접 누를 때만
            bool due = H.S.UpdateCheckMode switch
            {
                "manual" => false,
                "start" => !_checkedThisRun,
                _ => !_checkedThisRun || (DateTime.Now - H.S.LastUpdateCheck).TotalMinutes >= Math.Max(5, H.S.UpdateCheckMinutes)
            };
            if (due) _checkedThisRun = true;
            if (due) await CheckAsync(false);
            if (Available == null) return;

            if (!H.S.AutoInstallUpdate)
            {
                if (due) H.Notify("업데이트", $"새 버전 v{Available.version} 이 있습니다. 눌러서 업데이트하세요.", false, "settings");
                return;
            }
            // 미리 내려받아 두고, 게임 중이거나 다른 작업이 돌 때는 다음 번으로 미룸
            if (_downloaded == null) _downloaded = await DownloadAsync(null);
            if (_downloaded == null) return;
            if (H.Game.Boosted || H.RunningWork.Count > 0 || H.Backup.Running) { Log.Info("업데이트 설치 대기 (게임/작업 중)"); return; }
            H.Notify("자동 업데이트", $"v{AppInfo.Version} → v{Available.version} 로 업데이트합니다. 잠시 후 다시 켜집니다. 설정은 그대로 유지됩니다.", force: true);
            await Task.Delay(5000);
            H.Ui?.Post(_ => InstallFromFile(_downloaded), null);
        }
        catch (Exception ex) { Log.Error("자동 업데이트", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>내려받고 SHA-256 확인. 성공하면 파일 경로, 실패하면 null</summary>
    async Task<string> DownloadAsync(IProgress<int> progress)
    {
        var file = Path.Combine(Dir, $"PcCare_{Available.version}.exe");
        using var task = H.BeginTask($"업데이트 v{Available.version} 내려받기");
        try
        {
            using var http = NewHttp(TimeSpan.FromMinutes(15));
            using var resp = await GetAsync(http, Available.url);
            long total = resp.Content.Headers.ContentLength ?? -1;
            await using (var src = await resp.Content.ReadAsStreamAsync())
            await using (var dst = File.Create(file))
            {
                var buf = new byte[81920]; long done = 0; int n; int last = -1;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0)
                    {
                        int pct = (int)(done * 100 / total);
                        if (pct != last) { last = pct; progress?.Report(pct); task.Progress = pct + "%"; }
                    }
                }
            }
            bool needSha = !string.IsNullOrEmpty(Available.sha256) || !string.IsNullOrEmpty(PublicKey);
            if (needSha && !Sha256(file).Equals((Available.sha256 ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(file);
                task.Result = "파일 검사 실패 (설치 안 함)";
                Log.Warn("업데이트 파일 SHA-256 불일치");
                return null;
            }
            task.Result = "내려받기 완료";
            return file;
        }
        catch (Exception ex) { Log.Error("업데이트 다운로드", ex); task.Result = "실패: " + ex.Message; return null; }
    }

    public async Task<string> DownloadAndInstallAsync(IProgress<int> progress = null)
    {
        if (Available == null) return "설치할 업데이트가 없습니다";
        var f = _downloaded ?? await DownloadAsync(progress);
        if (f == null) return "업데이트를 내려받지 못했습니다. 인터넷 연결을 확인하세요.";
        return InstallFromFile(f);
    }

    public static string Sha256(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    /// <summary>새 exe 로 교체 후 다시 실행. 성공하면 프로그램 종료 요청</summary>
    public string InstallFromFile(string newExe)
    {
        try
        {
            try { var srcDir = Path.GetDirectoryName(Path.GetFullPath(newExe)); if (!srcDir.StartsWith(Path.GetFullPath(AppInfo.DataDir), StringComparison.OrdinalIgnoreCase)) H.S.LastUpdateSourceDir = srcDir; } catch { }
            newExe = PublishService.ExeFrom(newExe);
            var info = FileVersionInfo.GetVersionInfo(newExe);
            if (!string.Equals(info.ProductName, AppInfo.Name, StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileNameWithoutExtension(newExe).StartsWith("PcCare", StringComparison.OrdinalIgnoreCase))
                return "PC Care 실행 파일이 아닌 것 같습니다";
            var verText = PublishService.VersionOf(newExe);
            if (Version.TryParse(verText, out var nv) && nv <= AppInfo.Ver)
                return $"고른 파일은 v{verText} 입니다. 지금 버전(v{AppInfo.Version})보다 높지 않아서 바꾸지 않았습니다.";

            // 업데이트 전에 설정 백업 (새 버전도 같은 설정 폴더를 그대로 씀)
            H.Save();
            H.Store.Snapshot($"before-update-v{AppInfo.Version}");

            // 새 exe 를 영문 경로로 복사해서 그 exe 가 스스로 교체하게 함 (배치 파일 안 씀 → 한글 경로 문제 없음)
            var helper = Path.Combine(Dir, $"PcCare_v{verText}_update.exe");
            if (!string.Equals(Path.GetFullPath(helper), Path.GetFullPath(newExe), StringComparison.OrdinalIgnoreCase))
                File.Copy(newExe, helper, true);
            string cur = AppInfo.ExePath;
            bool needAdmin = !CanWrite(Path.GetDirectoryName(cur));
            var psi = new ProcessStartInfo(helper, $"--apply-update \"{cur}\" {Environment.ProcessId}")
            {
                UseShellExecute = needAdmin, WorkingDirectory = Dir
            };
            if (needAdmin) psi.Verb = "runas";
            Process.Start(psi);
            Log.Act($"업데이트 설치 시작: v{AppInfo.Version} → v{verText} ({cur})");
            H.Ui?.Post(_ => H.Exit(), null);
            return $"v{verText} 로 업데이트합니다. 잠시 후 다시 켜집니다.";
        }
        catch (System.ComponentModel.Win32Exception) { return "관리자 권한을 허용하지 않아 업데이트를 취소했습니다"; }
        catch (Exception ex) { Log.Error("업데이트 설치", ex); return "업데이트 설치 실패: " + ex.Message; }
    }

    static bool CanWrite(string dir)
    {
        try { var t = Path.Combine(dir, ".pccare_write_test"); File.WriteAllText(t, ""); File.Delete(t); return true; }
        catch { return false; }
    }
}
