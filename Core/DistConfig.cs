using System.Text.Json;

namespace PcCare.Core;

/// <summary>
/// 배포 설정 (pccare-배포설정.json): 업데이트 주소 + 만든 사람의 확인용 열쇠.
/// 설치 파일 zip 에 exe 와 함께 들어 있고, 처음 실행할 때 한 번 읽어서 설정에 저장합니다.
/// 이미 다른 열쇠가 등록된 PC 는 새 파일로 열쇠를 바꾸지 않습니다 (가짜 배포 설정으로 바꿔치기 방지).
/// </summary>
public sealed class DistConfig
{
    public string feed { get; set; }
    public string publicKey { get; set; }
    public string publisher { get; set; }
    public string installer { get; set; }

    public static string Apply(AppSettings s)
    {
        try
        {
            var path = Path.Combine(AppInfo.ExeDir, AppInfo.DistFileName);
            if (!File.Exists(path)) return null;
            var d = JsonSerializer.Deserialize<DistConfig>(File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF'));
            if (d == null || string.IsNullOrWhiteSpace(d.feed)) return null;
            if (!string.IsNullOrEmpty(s.UpdatePublicKey) && !string.IsNullOrEmpty(d.publicKey) && s.UpdatePublicKey != d.publicKey.Trim())
            {
                Log.Warn("다른 확인용 열쇠가 든 배포 설정은 무시함");
                return "다른 사람이 만든 배포 설정이라 적용하지 않았습니다 (이미 등록된 만든 사람과 열쇠가 다름).";
            }
            bool changed = s.UpdateUrl != d.feed.Trim() || s.UpdatePublicKey != (d.publicKey ?? "").Trim();
            s.UpdateUrl = d.feed.Trim();
            if (!string.IsNullOrWhiteSpace(d.publicKey)) s.UpdatePublicKey = d.publicKey.Trim();
            if (!string.IsNullOrWhiteSpace(d.publisher)) s.Publisher = d.publisher.Trim();
            s.AutoCheckUpdate = true;
            if (changed) Log.Act($"배포 설정 적용: {(string.IsNullOrEmpty(s.Publisher) ? "만든 사람" : s.Publisher)}의 업데이트를 자동으로 받습니다");
            return changed ? "자동 업데이트가 연결되었습니다." : null;
        }
        catch (Exception ex) { Log.Error("배포 설정 읽기", ex); return null; }
    }

    public static string Write(string dir, string feed, string publicKey, string publisher, string installer = null)
    {
        var path = Path.Combine(dir, AppInfo.DistFileName);
        File.WriteAllText(path, JsonSerializer.Serialize(new DistConfig { feed = feed, publicKey = publicKey, publisher = publisher, installer = installer },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), Encoding.UTF8);
        return path;
    }
}
