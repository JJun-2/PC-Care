using System.Reflection;

namespace PcCare.Core;

/// <summary>프로그램 이름, 버전, 만든 사람, 저장 위치</summary>
public static class AppInfo
{
    public const string Name = "PC Care";
    public const string Author = "Made By J";
    public const string InternalName = "PcCare";

    public static readonly Version Ver = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
    public static string Version => $"{Ver.Major}.{Ver.Minor}.{Ver.Build}";
    public static string VersionLabel => "v" + Version;

    /// <summary>exe 에 들어 있는 기본 업데이트 주소 (배포 빌드에만 있음)</summary>
    public static string UpdateFeed =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateFeedUrl")?.Value?.Trim() ?? "";

    public static string UpdatePublicKey =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdatePublicKey")?.Value?.Trim() ?? "";

    /// <summary>배포 설정 파일 이름 (설치 파일 zip 안에 exe 와 같이 들어 있음)</summary>
    public const string DistFileName = "pccare-배포설정.json";

    /// <summary>이 PC 에 설치할 위치 (관리자 권한 없이 업데이트 가능한 사용자 폴더)</summary>
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PcCare");
    public static bool IsInstalled => string.Equals(Path.GetFullPath(ExeDir).TrimEnd('\\'), Path.GetFullPath(InstallDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PcCare.exe");
    public static string ExeDir => Path.GetDirectoryName(ExePath) ?? AppContext.BaseDirectory;

    /// <summary>exe 옆에 portable.txt 가 있으면 exe 폴더 안 Data 에 저장 (USB 휴대용)</summary>
    public static bool Portable => File.Exists(Path.Combine(ExeDir, "portable.txt"));

    public static string DataDir
    {
        get
        {
            var dir = Portable
                ? Path.Combine(ExeDir, "Data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), InternalName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string PluginDir
    {
        get
        {
            var dir = Path.Combine(DataDir, "Plugins");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogDir
    {
        get
        {
            var dir = Path.Combine(DataDir, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string Changelog
    {
        get
        {
            try
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CHANGELOG.md");
                if (s == null) return "";
                using var r = new StreamReader(s, Encoding.UTF8);
                return r.ReadToEnd();
            }
            catch { return ""; }
        }
    }

    public static Icon AppIcon
    {
        get
        {
            try
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
                if (s != null) return new Icon(s);
            }
            catch { }
            return SystemIcons.Application;
        }
    }
}
