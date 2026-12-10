using PcCare.Core;

namespace PcCare.Services;

public sealed class JunkCategory
{
    public string Id, Name, Desc;
    public bool Admin, DefaultOn, Recursive = true, IsRecycleBin;
    public string Pattern = "*";
    public int MinAgeHours;
    public Func<IEnumerable<string>> Dirs = () => Array.Empty<string>();
    public long Size;
    public int Files;
    public bool Selected;
}

public sealed record BigFile(string Path, long Size, DateTime Modified);

/// <summary>용량 관리: 쓸모없는 파일 정리, 큰 파일 찾기</summary>
public sealed class DiskService
{
    readonly AppHost H;
    public List<JunkCategory> Categories { get; }
    public DiskService(AppHost h) { H = h; Categories = Build(); }

    static string L(string p) => Environment.ExpandEnvironmentVariables(p);

    static IEnumerable<string> ChromiumCaches(string userDataDir)
    {
        if (!Directory.Exists(userDataDir)) yield break;
        string[] profiles;
        try { profiles = Directory.GetDirectories(userDataDir); } catch { yield break; }
        foreach (var prof in profiles)
        {
            foreach (var sub in new[] { @"Cache\Cache_Data", "Code Cache", "GPUCache", @"Service Worker\CacheStorage" })
            {
                var d = Path.Combine(prof, sub);
                if (Directory.Exists(d)) yield return d;
            }
        }
        foreach (var sub in new[] { "ShaderCache", "GrShaderCache" })
        {
            var d = Path.Combine(userDataDir, sub);
            if (Directory.Exists(d)) yield return d;
        }
    }

    static List<JunkCategory> Build()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return new List<JunkCategory>
        {
            new() { Id = "usertemp", Name = "사용자 임시 파일", Desc = "프로그램들이 쓰고 남긴 임시 파일 (하루 지난 것만)", DefaultOn = true, MinAgeHours = 24,
                Dirs = () => new[] { Path.GetTempPath() } },
            new() { Id = "wintemp", Name = "Windows 임시 파일", Desc = "Windows 폴더의 임시 파일", Admin = true, DefaultOn = true, MinAgeHours = 24,
                Dirs = () => new[] { Path.Combine(win, "Temp") } },
            new() { Id = "recycle", Name = "휴지통", Desc = "휴지통 비우기", IsRecycleBin = true, DefaultOn = false },
            new() { Id = "browser", Name = "브라우저 캐시", Desc = "크롬·엣지·웨일·파이어폭스 캐시 (로그인·비밀번호는 지우지 않음)", DefaultOn = true,
                Dirs = () => ChromiumCaches(Path.Combine(local, @"Google\Chrome\User Data"))
                    .Concat(ChromiumCaches(Path.Combine(local, @"Microsoft\Edge\User Data")))
                    .Concat(ChromiumCaches(Path.Combine(local, @"Naver\Naver Whale\User Data")))
                    .Concat(ChromiumCaches(Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data")))
                    .Concat(SafeDirs(Path.Combine(local, @"Mozilla\Firefox\Profiles")).Select(p => Path.Combine(p, "cache2")).Where(Directory.Exists)) },
            new() { Id = "thumbs", Name = "썸네일 캐시", Desc = "탐색기 미리보기 그림 캐시 (다시 자동 생성됨)", DefaultOn = false, Recursive = false, Pattern = "thumbcache_*.db",
                Dirs = () => new[] { Path.Combine(local, @"Microsoft\Windows\Explorer") } },
            new() { Id = "crash", Name = "오류 보고서·덤프", Desc = "프로그램이 비정상 종료될 때 남긴 기록", DefaultOn = true,
                Dirs = () => new[] { Path.Combine(local, "CrashDumps"), Path.Combine(local, @"Microsoft\Windows\WER"),
                                     Path.Combine(progData, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(progData, @"Microsoft\Windows\WER\ReportQueue") } },
            new() { Id = "wu", Name = "Windows 업데이트 다운로드", Desc = "설치가 끝난 업데이트 설치 파일", Admin = true, DefaultOn = true, MinAgeHours = 72,
                Dirs = () => new[] { Path.Combine(win, @"SoftwareDistribution\Download") } },
            new() { Id = "delivery", Name = "전송 최적화 캐시", Desc = "다른 PC와 업데이트를 나누려고 보관한 파일", Admin = true, DefaultOn = true,
                Dirs = () => new[] { Path.Combine(win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") } },
            new() { Id = "shader", Name = "그래픽 셰이더 캐시", Desc = "게임 그래픽 캐시. 지우면 첫 실행 때 잠깐 끊길 수 있음", DefaultOn = false,
                Dirs = () => new[] { Path.Combine(local, "D3DSCache"), Path.Combine(local, @"NVIDIA\DXCache"), Path.Combine(local, @"NVIDIA\GLCache"), Path.Combine(local, @"AMD\DxCache") } },
            new() { Id = "logs", Name = "Windows 로그 파일", Desc = "오래된 설치·진단 로그", Admin = true, DefaultOn = false, MinAgeHours = 24 * 7, Pattern = "*.log",
                Dirs = () => new[] { Path.Combine(win, "Logs"), Path.Combine(win, @"Panther") } },
        };
    }

    static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    static EnumerationOptions Opts(bool recursive) => new()
    {
        RecurseSubdirectories = recursive,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
    };

    public bool CanRun(JunkCategory c) => !c.Admin || SysInfo.IsAdmin;

    /// <summary>각 항목 크기 계산</summary>
    public Task ScanAsync(Action<string> progress = null, CancellationToken ct = default) => Task.Run(() =>
    {
        int ci = 0;
        foreach (var c in Categories)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(c.Name + " 확인 중...");
            if (progress != null) H.SetProgress(ci * 100 / Categories.Count, c.Name);
            ci++;
            c.Size = 0; c.Files = 0;
            if (c.IsRecycleBin)
            {
                var info = new Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf<Native.SHQUERYRBINFO>() };
                if (Native.SHQueryRecycleBin(null, ref info) == 0) { c.Size = info.i64Size; c.Files = (int)info.i64NumItems; }
                continue;
            }
            foreach (var d in c.Dirs().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var f in new DirectoryInfo(d).EnumerateFiles(c.Pattern, Opts(c.Recursive)))
                    {
                        if (c.MinAgeHours > 0 && f.LastWriteTime > DateTime.Now.AddHours(-c.MinAgeHours)) continue;
                        c.Size += f.Length; c.Files++;
                    }
                }
                catch { }
            }
        }
    }, ct);

    /// <summary>선택한 항목 정리. 사용 중인 파일은 건너뜀</summary>
    public Task<long> CleanAsync(IEnumerable<JunkCategory> cats, Action<string> progress = null) => Task.Run(() =>
    {
        long freed = 0;
        var list = cats.ToList();
        int ci = 0;
        foreach (var c in list)
        {
            H.SetProgress(ci++ * 100 / Math.Max(1, list.Count), c.Name + " 정리");
            if (!CanRun(c)) { progress?.Invoke($"{c.Name}: 관리자 권한 필요 - 건너뜀"); continue; }
            progress?.Invoke(c.Name + " 정리 중...");
            if (c.IsRecycleBin)
            {
                var info = new Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf<Native.SHQUERYRBINFO>() };
                Native.SHQueryRecycleBin(null, ref info);
                if (Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4) == 0) freed += info.i64Size;
                continue;
            }
            foreach (var d in c.Dirs().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var f in new DirectoryInfo(d).EnumerateFiles(c.Pattern, Opts(c.Recursive)))
                    {
                        try
                        {
                            if (c.MinAgeHours > 0 && f.LastWriteTime > DateTime.Now.AddHours(-c.MinAgeHours)) continue;
                            long len = f.Length;
                            if (f.IsReadOnly) f.IsReadOnly = false;
                            f.Delete();
                            freed += len;
                        }
                        catch { /* 사용 중 */ }
                    }
                    if (c.Recursive) DeleteEmptyDirs(d, true);
                }
                catch { }
            }
            c.Size = 0; c.Files = 0;
        }
        Log.Act($"용량 정리: {SysInfo.Size(freed)} 확보");
        return freed;
    });

    static void DeleteEmptyDirs(string dir, bool isRoot)
    {
        try
        {
            foreach (var sub in Directory.GetDirectories(dir))
            {
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                DeleteEmptyDirs(sub, false);
            }
            if (!isRoot && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch { }
    }

    /// <summary>안전한 기본 항목만 빠르게 정리 (위젯/자동용)</summary>
    public async Task<string> QuickCleanAsync(bool auto = false)
    {
        var cats = Categories.Where(c => c.DefaultOn && CanRun(c) && !c.IsRecycleBin).ToList();
        long freed = await CleanAsync(cats);
        H.S.LastJunkClean = DateTime.Now; H.Save();
        return $"{(auto ? "자동 " : "")}용량 정리 완료: {SysInfo.Size(freed)} 확보";
    }

    /// <summary>큰 파일 찾기</summary>
    public static Task<List<BigFile>> FindLargeFilesAsync(string root, long minBytes, Action<string> progress, CancellationToken ct) => Task.Run(() =>
    {
        var result = new List<BigFile>();
        int n = 0;
        try
        {
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Opts(true)))
            {
                ct.ThrowIfCancellationRequested();
                if (++n % 2000 == 0) progress?.Invoke($"{n:N0}개 파일 확인...");
                try { if (f.Length >= minBytes) result.Add(new BigFile(f.FullName, f.Length, f.LastWriteTime)); } catch { }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn("큰 파일 찾기: " + ex.Message); }
        return result.OrderByDescending(x => x.Size).Take(300).ToList();
    }, ct);
}
