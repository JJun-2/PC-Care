using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace PcCare.Core;

/// <summary>
/// CHANGELOG.md 에서 "이전 버전 다음부터 지금 버전까지" 바뀐 내용만 뽑습니다.
/// 업데이트 직후 '새로워진 점' 창, GitHub 배포 설명, update.json 의 알림 글에 자동으로 씁니다.
/// </summary>
public static class ChangeNotes
{
    static readonly Regex Head = new(@"^##\s*v?(\d+\.\d+(?:\.\d+)?)[^\n]*$", RegexOptions.Multiline);

    public static List<(Version ver, string title, string body)> Parse(string md)
    {
        var r = new List<(Version, string, string)>();
        if (string.IsNullOrEmpty(md)) return r;
        md = md.Replace("\r\n", "\n");
        var ms = Head.Matches(md);
        for (int i = 0; i < ms.Count; i++)
        {
            if (!Version.TryParse(ms[i].Groups[1].Value, out var v)) continue;
            int start = ms[i].Index + ms[i].Length;
            int end = i + 1 < ms.Count ? ms[i + 1].Index : md.Length;
            var title = ms[i].Value.TrimStart('#', ' ').Trim();
            r.Add((v, title, md[start..end].Trim('\n', ' ')));
        }
        return r;
    }

    /// <summary>from 보다 높고 to 이하인 버전들 (최신이 위). from 이 비어 있으면 to 한 개만</summary>
    public static string Between(string md, string from, string to, int maxVersions = 12)
    {
        var all = Parse(md);
        Version.TryParse(to, out var vt);
        bool hasFrom = Version.TryParse(from, out var vf);
        var pick = all.Where(x => (vt == null || x.ver <= vt) && (hasFrom ? x.ver > vf : vt != null && x.ver == vt))
                      .OrderByDescending(x => x.ver).Take(maxVersions).ToList();
        if (pick.Count == 0 && vt != null) pick = all.Where(x => x.ver == vt).ToList();
        var sb = new StringBuilder();
        foreach (var p in pick)
        {
            if (sb.Length > 0) sb.Append("\n\n");
            sb.Append(p.title).Append('\n').Append(p.body);
        }
        return sb.ToString().Trim();
    }

    /// <summary>지금 실행 중인 버전 기준: from 다음부터 지금까지</summary>
    public static string Since(string from) => Between(AppInfo.Changelog, from, AppInfo.Version);

    /// <summary>배포할 파일(zip 또는 exe)과 같이 들어 있는 CHANGELOG.md 를 찾아서 씀. 없으면 프로그램 안의 기록</summary>
    public static string ForFile(string src, string from, string to)
    {
        string md = null;
        try
        {
            if (src != null && src.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(src))
            {
                using var z = ZipFile.OpenRead(src);
                var e = z.Entries.Where(x => x.Name.Equals("CHANGELOG.md", StringComparison.OrdinalIgnoreCase))
                                 .OrderBy(x => x.FullName.Count(c => c == '/')).FirstOrDefault();
                if (e != null) { using var s = e.Open(); using var rd = new StreamReader(s, Encoding.UTF8); md = rd.ReadToEnd(); }
            }
            else if (src != null)
            {
                var side = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(src)) ?? "", "CHANGELOG.md");
                if (File.Exists(side)) md = File.ReadAllText(side, Encoding.UTF8);
            }
        }
        catch { }
        Version.TryParse(to, out var tv);
        if (string.IsNullOrEmpty(md) || (tv != null && !Parse(md).Any(x => x.ver == tv)))
            md = AppInfo.Changelog;
        return Between(md, from, to);
    }

    /// <summary>알림용 짧은 요약: 앞 n 줄 (제목 줄 빼고 '-' 항목만)</summary>
    public static string Summary(string notes, int lines = 4)
    {
        if (string.IsNullOrWhiteSpace(notes)) return "";
        var items = notes.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- ")).ToList();
        if (items.Count == 0) return string.Join("\n", notes.Split('\n').Take(lines));
        var s = string.Join("\n", items.Take(lines).Select(l => "• " + l[2..]));
        if (items.Count > lines) s += $"\n… 외 {items.Count - lines}가지";
        return s;
    }

    /// <summary>GitHub 화면에 맞게 (### 제목 + 목록)</summary>
    public static string ForGitHub(string notes) =>
        string.IsNullOrWhiteSpace(notes) ? "" : Regex.Replace(notes.Replace("\r\n", "\n"), @"^(v\d+\.\d+(?:\.\d+)?[^\n]*)$", "### $1", RegexOptions.Multiline);
}
