using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PcCare.Core;

/// <summary>
/// GitHub Releases 업로드 (배포 전용 공개 저장소).
/// 받는 PC 가 읽는 주소: https://github.com/{owner}/{repo}/releases/latest/download/update.json  (늘 같음)
/// 토큰은 그 저장소 하나에 'Contents: 읽기/쓰기' 권한만 있으면 됩니다.
/// </summary>
public sealed class GitHubRelease
{
    public string Owner { get; init; }
    public string Repo { get; init; }
    public string Token { get; init; }

    public string LatestUrl(string asset) => $"https://github.com/{Owner}/{Repo}/releases/latest/download/{asset}";
    public string TagUrl(string tag, string asset) => $"https://github.com/{Owner}/{Repo}/releases/download/{tag}/{asset}";
    public string RepoUrl => $"https://github.com/{Owner}/{Repo}";

    HttpClient Http(TimeSpan? timeout = null)
    {
        var h = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("PcCare-Publisher/" + AppInfo.Version);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        h.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        h.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        return h;
    }

    string Api(string path) => $"https://api.github.com/repos/{Owner}/{Repo}{path}";

    static async Task<JsonElement> Read(HttpResponseMessage r, string what)
    {
        var body = await r.Content.ReadAsStringAsync();
        if (r.IsSuccessStatusCode) return string.IsNullOrWhiteSpace(body) ? default : JsonDocument.Parse(body).RootElement.Clone();
        string msg = "";
        try { msg = JsonDocument.Parse(body).RootElement.GetProperty("message").GetString(); } catch { }
        string hint = (int)r.StatusCode switch
        {
            401 => "토큰이 틀렸거나 만료되었습니다. 새 토큰을 만들어 넣어 주세요.",
            403 => "토큰 권한이 부족합니다. 이 저장소에 'Contents: Read and write' 권한을 주세요.",
            404 => "저장소를 찾을 수 없습니다. 계정 이름·저장소 이름을 확인하고, 토큰이 이 저장소에 접근할 수 있는지 확인하세요.",
            422 when msg.Contains("empty", StringComparison.OrdinalIgnoreCase) || body.Contains("is empty", StringComparison.OrdinalIgnoreCase) => "저장소가 비어 있습니다. 저장소에 README 를 하나 올린 뒤 다시 배포해 주세요.",
            422 when body.Contains("already_exists") => "같은 버전 이름(태그)이 이미 있습니다. 잠시 뒤 다시 배포하면 자동으로 정리합니다.",
            _ => ""
        };
        throw new Exception($"{what} 실패 ({(int)r.StatusCode}) {hint} {msg}".Trim());
    }

    /// <summary>저장소 확인: 있는지, 공개인지, 쓸 수 있는지</summary>
    public async Task<string> CheckRepoAsync()
    {
        using var h = Http();
        using var r = await h.GetAsync(Api(""));
        var j = await Read(r, "저장소 확인");
        bool priv = j.TryGetProperty("private", out var p) && p.GetBoolean();
        bool push = j.TryGetProperty("permissions", out var perm) && perm.TryGetProperty("push", out var pu) && pu.GetBoolean();
        if (priv) return "⚠ 비공개 저장소입니다. 다른 PC 들이 파일을 받을 수 있도록 '공개(Public)' 로 바꿔 주세요. (소스는 올리지 않으니 공개해도 됩니다)";
        if (!push) return "⚠ 이 토큰으로는 저장소에 올릴 수 없습니다. 토큰에 'Contents: Read and write' 권한을 주세요.";
        return $"✔ 연결됨 · {Owner}/{Repo} (공개, 올리기 가능)";
    }

    /// <summary>저장소가 비어 있으면(파일 0개) README 를 만들어 첫 커밋을 만듦. 릴리스는 커밋이 있어야 공개됨</summary>
    public async Task<bool> EnsureNotEmptyAsync()
    {
        using var h = Http();
        using (var r = await h.GetAsync(Api("/commits?per_page=1")))
        {
            if (r.IsSuccessStatusCode) return false;              // 이미 커밋 있음
            if ((int)r.StatusCode != 409) await Read(r, "저장소 확인"); // 409 = 비어 있음
        }
        var readme = "# PC Care 배포 저장소\n\nPC Care (Made By J) 의 설치 파일과 자동 업데이트 파일을 올리는 곳입니다.\n\n" +
                     "- 설치 파일: Releases 의 `PcCare_Setup.zip`\n- 소스 코드는 이 저장소에 없습니다.\n";
        var body = JsonSerializer.Serialize(new { message = "PC Care 배포 저장소 시작", content = Convert.ToBase64String(Encoding.UTF8.GetBytes(readme)) });
        using (var r = await h.PutAsync(Api("/contents/README.md"), new StringContent(body, Encoding.UTF8, "application/json")))
            await Read(r, "README 만들기");
        return true;
    }

    /// <summary>릴리스 하나를 초안으로 만들고 파일들을 올린 뒤 공개(최신으로 지정)</summary>
    public async Task<string> PublishAsync(string tag, string title, string notes, IList<(string name, string path, string type)> assets, IProgress<(string, int)> progress = null)
    {
        await EnsureNotEmptyAsync();
        using var h = Http(TimeSpan.FromMinutes(30));
        // 같은 태그의 이전 릴리스가 있으면 지움 (다시 배포할 때)
        using (var old = await h.GetAsync(Api($"/releases/tags/{tag}")))
        {
            if (old.IsSuccessStatusCode)
            {
                var oj = await Read(old, "이전 릴리스 확인");
                var oldId = oj.GetProperty("id").GetInt64();
                using var del = await h.DeleteAsync(Api($"/releases/{oldId}"));
                using var delTag = await h.DeleteAsync(Api($"/git/refs/tags/{tag}"));
            }
        }
        // 1) 초안 릴리스 (아직 '최신'이 아니라서 다른 PC 는 옛 버전을 계속 봄)
        var create = JsonSerializer.Serialize(new { tag_name = tag, name = title, body = notes ?? "", draft = true, prerelease = false });
        long id; string uploadUrl;
        using (var r = await h.PostAsync(Api("/releases"), new StringContent(create, Encoding.UTF8, "application/json")))
        {
            var j = await Read(r, "릴리스 만들기");
            id = j.GetProperty("id").GetInt64();
            uploadUrl = j.GetProperty("upload_url").GetString()!.Split('{')[0];
        }
        try
        {
            // 2) 파일 올리기 (update.json 은 맨 마지막)
            foreach (var (name, path, type) in assets)
            {
                await using var fs = File.OpenRead(path);
                var content = new ProgressStream(fs, p => progress?.Report((name, p)));
                content.Headers.ContentType = new MediaTypeHeaderValue(type);
                content.Headers.ContentLength = fs.Length;
                using var r = await h.PostAsync($"{uploadUrl}?name={Uri.EscapeDataString(name)}", content);
                await Read(r, name + " 올리기");
            }
            // 3) 공개 + 최신으로 지정 → 이 순간부터 다른 PC 들이 새 버전을 봄
            var patch = JsonSerializer.Serialize(new { draft = false, make_latest = "true" });
            using (var r = await h.SendAsync(new HttpRequestMessage(HttpMethod.Patch, Api($"/releases/{id}")) { Content = new StringContent(patch, Encoding.UTF8, "application/json") }))
                await Read(r, "릴리스 공개");
        }
        catch
        {
            try { using var _ = await h.DeleteAsync(Api($"/releases/{id}")); } catch { }
            throw;
        }
        return $"{RepoUrl}/releases/tag/{tag}";
    }

    /// <summary>
    /// '올리기' 초안: 만든 사람이 GitHub 웹에서 태그 upload(또는 제목이 '올리기'로 시작)인 초안 릴리스에 PC Care zip·exe 를 올려 둔 것.
    /// 초안은 저장소에 쓸 권한이 있는 사람만 만들고 볼 수 있음 → (id, 파일 이름, 내려받기 주소, 크기)
    /// </summary>
    public async Task<List<(long releaseId, string name, string url, long size)>> UploadDraftsAsync()
    {
        using var h = Http();
        using var r = await h.GetAsync(Api("/releases?per_page=30"));
        var j = await Read(r, "올리기 초안 확인");
        var list = new List<(long, string, string, long)>();
        if (j.ValueKind != JsonValueKind.Array) return list;
        foreach (var rel in j.EnumerateArray())
        {
            if (!rel.TryGetProperty("draft", out var d) || !d.GetBoolean()) continue;
            var tag = rel.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var name = rel.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (!tag.Equals("upload", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("올리기") && !name.StartsWith("upload", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var a in rel.GetProperty("assets").EnumerateArray())
            {
                var an = a.GetProperty("name").GetString() ?? "";
                if (!an.StartsWith("PcCare", StringComparison.OrdinalIgnoreCase) || !(an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || an.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) continue;
                list.Add((rel.GetProperty("id").GetInt64(), an, a.GetProperty("url").GetString(), a.GetProperty("size").GetInt64()));
            }
        }
        return list;
    }

    /// <summary>
    /// 'upload' 브랜치에 올려 둔 PC Care zip (저장소에 쓸 권한이 있는 사람만 올림 — Claude 가 만든 사람 대신 올릴 때도 이 방법).
    /// 브랜치가 없으면 빈 목록 → (파일 이름, 크기)
    /// </summary>
    public async Task<List<(string name, long size)>> UploadBranchFilesAsync()
    {
        using var h = Http();
        using var r = await h.GetAsync(Api("/contents?ref=upload"));
        if ((int)r.StatusCode == 404) return new();
        var j = await Read(r, "upload 브랜치 확인");
        var list = new List<(string, long)>();
        if (j.ValueKind != JsonValueKind.Array) return list;
        foreach (var f in j.EnumerateArray())
        {
            var n = f.GetProperty("name").GetString() ?? "";
            if (f.GetProperty("type").GetString() == "file" && n.StartsWith("PcCare", StringComparison.OrdinalIgnoreCase) && (n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                list.Add((n, f.GetProperty("size").GetInt64()));
        }
        return list;
    }

    /// <summary>upload 브랜치의 파일 내려받기 (100MB 까지)</summary>
    public async Task DownloadBranchFileAsync(string name, string path)
    {
        using var h = Http(TimeSpan.FromMinutes(30));
        using var req = new HttpRequestMessage(HttpMethod.Get, Api($"/contents/{Uri.EscapeDataString(name)}?ref=upload"));
        req.Headers.Accept.Clear();
        req.Headers.Accept.ParseAdd("application/vnd.github.raw");
        using var r = await h.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (!r.IsSuccessStatusCode) await Read(r, "upload 브랜치 파일 내려받기");
        await using var o = File.Create(path);
        await r.Content.CopyToAsync(o);
    }

    /// <summary>처리한 upload 브랜치 지우기 (큰 파일이 저장소에 쌓이지 않게)</summary>
    public async Task DeleteUploadBranchAsync()
    {
        using var h = Http();
        using var r = await h.DeleteAsync(Api("/git/refs/heads/upload"));
    }

    /// <summary>릴리스 파일 내려받기 (초안 파일은 토큰으로만 받을 수 있음)</summary>
    public async Task DownloadAssetAsync(string apiUrl, string path)
    {
        using var h = Http(TimeSpan.FromMinutes(30));
        using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        req.Headers.Accept.Clear();
        req.Headers.Accept.ParseAdd("application/octet-stream");
        using var r = await h.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (!r.IsSuccessStatusCode) await Read(r, "올린 파일 내려받기");
        await using var o = File.Create(path);
        await r.Content.CopyToAsync(o);
    }

    public async Task DeleteReleaseAsync(long id)
    {
        using var h = Http();
        using var r = await h.DeleteAsync(Api($"/releases/{id}"));
    }

    sealed class ProgressStream : HttpContent
    {
        readonly Stream _s; readonly Action<int> _p;
        public ProgressStream(Stream s, Action<int> p) { _s = s; _p = p; }
        protected override async Task SerializeToStreamAsync(Stream target, System.Net.TransportContext context)
        {
            var buf = new byte[256 * 1024]; long done = 0; int n, last = -1;
            while ((n = await _s.ReadAsync(buf)) > 0)
            {
                await target.WriteAsync(buf.AsMemory(0, n));
                done += n;
                int pct = (int)(done * 100 / Math.Max(1, _s.Length));
                if (pct != last) { last = pct; _p(pct); }
            }
        }
        protected override bool TryComputeLength(out long length) { length = _s.Length; return true; }
    }
}
