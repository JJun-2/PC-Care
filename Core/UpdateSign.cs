using System.Security.Cryptography;

namespace PcCare.Core;

/// <summary>
/// 업데이트 서명 (ECDSA P-256).
/// - 비밀 열쇠: 만든 사람 PC 의 문서 폴더에만 보관. 절대 GitHub·클라우드·인터넷에 올리지 않음.
/// - 확인용 열쇠: 배포 설정에 들어가 받는 PC 들이 가짐.
/// 받는 PC 는 확인용 열쇠로 서명이 맞는 업데이트만 설치합니다.
/// 그래서 GitHub 계정이나 토큰이 털려도 가짜 업데이트는 설치되지 않습니다.
/// </summary>
public static class UpdateSign
{
    public static string KeyDir
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PcCare-배포열쇠");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string PrivateKeyPath => Path.Combine(KeyDir, "비밀열쇠-절대-공유금지.key");
    public static string PublicKeyPath => Path.Combine(KeyDir, "확인용열쇠.pub");
    public static bool HasPrivateKey => File.Exists(PrivateKeyPath);

    /// <summary>새 열쇠 한 쌍 만들기. 이미 있으면 덮어쓰지 않음</summary>
    public static string CreateKeys()
    {
        if (HasPrivateKey) return PublicKey();
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(PrivateKeyPath, Convert.ToBase64String(ec.ExportPkcs8PrivateKey()));
        var pub = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
        File.WriteAllText(PublicKeyPath, pub);
        File.WriteAllText(Path.Combine(KeyDir, "읽어주세요.txt"),
            "이 폴더의 '비밀열쇠' 파일로 PC Care 업데이트에 서명합니다.\r\n" +
            "- 절대 다른 사람에게 주거나 GitHub·클라우드·인터넷에 올리지 마세요.\r\n" +
            "- USB 등에 따로 백업해 두세요. 잃어버리면 이미 배포한 PC 들이 새 업데이트를 받지 못합니다\r\n" +
            "  (그때는 새 설치 파일을 다시 나눠줘야 합니다).\r\n", Encoding.UTF8);
        Log.Act("업데이트 서명 열쇠 만듦");
        return pub;
    }

    public static string PublicKey() => File.Exists(PublicKeyPath) ? File.ReadAllText(PublicKeyPath).Trim() : "";

    static byte[] Message(string version, string sha256) => Encoding.UTF8.GetBytes($"PcCare|{version.Trim()}|{sha256.Trim().ToUpperInvariant()}");

    public static string Sign(string version, string sha256)
    {
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText(PrivateKeyPath).Trim()), out _);
        return Convert.ToBase64String(ec.SignData(Message(version, sha256), HashAlgorithmName.SHA256));
    }

    public static bool Verify(string publicKey, string version, string sha256, string signature)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(signature)) return false;
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey.Trim()), out _);
            return ec.VerifyData(Message(version, sha256), Convert.FromBase64String(signature.Trim()), HashAlgorithmName.SHA256);
        }
        catch { return false; }
    }

    /// <summary>확인용 열쇠를 사람이 비교하기 쉬운 짧은 지문으로</summary>
    public static string Fingerprint(string publicKey)
    {
        if (string.IsNullOrWhiteSpace(publicKey)) return "-";
        try
        {
            var h = SHA256.HashData(Convert.FromBase64String(publicKey.Trim()));
            return string.Join("-", Enumerable.Range(0, 4).Select(i => Convert.ToHexString(h, i * 2, 2)));
        }
        catch { return "?"; }
    }
}

/// <summary>구글 드라이브 공유 링크 → 바로 내려받기 링크</summary>
public static class DriveLink
{
    static readonly System.Text.RegularExpressions.Regex IdRx =
        new(@"(?:/file/d/|[?&]id=|/d/)([A-Za-z0-9_-]{20,})");

    public static string FileId(string link)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        var m = IdRx.Match(link.Trim());
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool IsDrive(string url) => url != null && (url.Contains("drive.google.com") || url.Contains("drive.usercontent.google.com") || url.Contains("docs.google.com"));

    /// <summary>드라이브 링크면 바로 내려받기 주소로 바꿈. 아니면 그대로</summary>
    public static string Direct(string url)
    {
        if (!IsDrive(url)) return url?.Trim();
        var id = FileId(url);
        return id == null ? url.Trim() : $"https://drive.usercontent.google.com/download?id={id}&export=download&confirm=t";
    }
}
