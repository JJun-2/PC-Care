using System.Text;
using System.Text.RegularExpressions;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>용량이 부족한 이유 한 가지 (찾아낸 것)</summary>
public sealed class SpaceFinding
{
    public string Id = "";
    public string Group = "";        // Windows 설정 · 임시·찌꺼기 · 내 파일 · 앱 데이터 · 설치된 앱 · 시스템
    public string Title = "";
    public string Path = "";
    public long Size;
    public string Verdict = "";      // 지워도 됨 · 확인 후 · 설정 바꾸기 · 내 파일 · 건드리지 마세요
    public string Why = "";          // 왜 차지하는지 (쉬운 말)
    public string FixLabel = "";     // 고치기·정리 버튼이 하는 일 (비어 있으면 자동 고치기 없음)
    public string FixWarn = "";      // 고치기 전에 보여 줄 주의
    public bool Checked;             // 처음부터 체크해 둘지 (되돌릴 수 있는 안전한 것만)
    public List<string> Files = new(); // 지울 파일 목록 (다운로드 설치 파일 등)
    public bool CanFix => FixLabel.Length > 0;
}

public sealed class SpaceReport
{
    public DateTime At = DateTime.Now;
    public long Total, Used, Free;
    public long Measured;            // 폴더로 잰 크기 합
    public List<SpaceFinding> Items = new();
    public string Breakdown = "";    // 한눈에 보는 구성

    public string Summary
    {
        get
        {
            var fix = Items.Where(i => i.CanFix && i.Verdict is "지워도 됨" or "설정 바꾸기").OrderByDescending(i => i.Size).Take(3).ToList();
            var safe = Items.Where(i => i.Verdict == "지워도 됨").Sum(i => i.Size);
            var sb = new StringBuilder();
            sb.Append($"{SysInfo.Gb(Used)} 사용 중, 남은 공간 {SysInfo.Gb(Free)}. ");
            sb.Append(safe > 0 ? $"바로 지워도 되는 것만 모아도 약 {SysInfo.Size(safe)}입니다. " : "바로 지워도 되는 것은 많지 않습니다. ");
            if (fix.Count > 0) sb.Append("가장 큰 원인: " + string.Join(" · ", fix.Select(i => $"{i.Title} {SysInfo.Size(i.Size)}")) + ".");
            return sb.ToString();
        }
    }

    /// <summary>복사·저장용 글</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"용량이 부족한 이유 분석 ({At:yyyy-MM-dd HH:mm})");
        sb.AppendLine(Summary);
        if (Breakdown.Length > 0) sb.AppendLine(Breakdown);
        sb.AppendLine();
        foreach (var g in Items.GroupBy(i => i.Group))
        {
            sb.AppendLine($"[{g.Key}]");
            foreach (var i in g.OrderByDescending(x => x.Size))
                sb.AppendLine($"  {SysInfo.Size(i.Size),10}  {i.Verdict}  {i.Title}{(i.Path.Length > 0 ? "  (" + i.Path + ")" : "")}\n              {i.Why}");
        }
        return sb.ToString();
    }
}

/// <summary>분석에 쓰는 경로들 (시험할 때 가짜 폴더로 바꿀 수 있게)</summary>
public sealed class SpaceRoots
{
    public string Drive = "C:\\", Windows = "C:\\Windows", Profile = "", Local = "", Roaming = "", ProgramData = "", ProgramFiles = "", ProgramFilesX86 = "";
    public static SpaceRoots Real() => new()
    {
        Drive = SysInfo.SystemDrive, Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        ProgramFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
    };
}

/// <summary>
/// 용량이 부족한 이유 찾기. 드라이브를 훑어서 무엇이 얼마나 차지하는지 알려 주고,
/// Windows 설정 때문에 생긴 것(절전 파일·복원 지점·이전 Windows 등)은 설정을 바로잡고, 지워도 되는 것만 골라 정리를 제안함.
/// 내 문서·사진·다운로드 같은 '내 파일'은 크기만 알려 주고 자동으로 지우지 않음 (설치 파일만 휴지통으로).
/// </summary>
public sealed class SpaceDoctor
{
    readonly SpaceRoots R;
    public Func<string, bool> Recycle { get; set; }
    public Func<long> RamBytes { get; set; } = () => (long)GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    public SpaceDoctor(SpaceRoots roots = null) { R = roots ?? SpaceRoots.Real(); Recycle = p => Native.SendToRecycleBin(p); }

    const string V_SAFE = "지워도 됨", V_CHECK = "확인 후", V_SET = "설정 바꾸기", V_MINE = "내 파일", V_KEEP = "건드리지 마세요";

    static readonly EnumerationOptions Walk = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static long DirSize(string dir, CancellationToken ct = default)
    {
        long n = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", Walk)) { ct.ThrowIfCancellationRequested(); try { n += f.Length; } catch { } }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return n;
    }

    static long FileSize(string p) { try { var f = new FileInfo(p); return f.Exists ? f.Length : 0; } catch { return 0; } }

    /// <summary>vssadmin list shadowstorage 출력에서 (사용 중, 최대) 바이트. 한국어·영어 Windows 모두: 크기 표기가 나오는 줄을 순서대로 읽음 (사용 → 할당 → 최대)</summary>
    public static (long used, long max) ParseShadow(string text)
    {
        var sizes = new List<long>();
        foreach (Match m in Regex.Matches(text ?? "", @"(\d[\d.,]*)\s*(KB|MB|GB|TB|bytes|바이트)", RegexOptions.IgnoreCase))
        {
            var num = m.Groups[1].Value.Replace(",", "");
            if (!double.TryParse(num, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) continue;
            double mul = m.Groups[2].Value.ToUpperInvariant() switch { "KB" => 1024d, "MB" => 1024d * 1024, "GB" => 1024d * 1024 * 1024, "TB" => 1024d * 1024 * 1024 * 1024, _ => 1 };
            sizes.Add((long)(d * mul));
            if (sizes.Count == 3) break;
        }
        return sizes.Count >= 3 ? (sizes[0], sizes[2]) : sizes.Count >= 1 ? (sizes[0], 0) : (0, 0);
    }

    // 앱 데이터 폴더 중 알려진 것: (폴더 이름에 들어 있는 글자, 설명, 판정, 안전하게 비울 수 있는 하위 경로)
    static readonly (string key, string why, string verdict, string cache)[] KnownApp =
    {
        ("npm-cache", "npm 이 내려받아 둔 꾸러미 보관함. 지워도 필요할 때 다시 받습니다.", V_SAFE, ""),
        ("pip", "파이썬 pip 이 내려받아 둔 꾸러미 보관함. 지워도 다시 받습니다.", V_SAFE, "Cache"),
        ("NuGet", ".NET 꾸러미 보관함. 지워도 다시 받습니다 (개발 PC 에서만 쓰임).", V_CHECK, "v3-cache"),
        ("Docker", "Docker 의 이미지·컨테이너 디스크. 안 쓰면 Docker Desktop 에서 정리하거나 지우세요.", V_CHECK, ""),
        ("Packages", "Microsoft Store 앱들의 데이터 (WSL 리눅스 디스크 포함). 안 쓰는 앱은 설정 > 앱에서 제거하세요.", V_CHECK, ""),
        ("Microsoft", "Windows·Office·OneDrive·Edge 가 쓰는 데이터. 직접 지우지 마세요 (OneDrive 는 '이 PC 에서 공간 확보'로 줄임).", V_KEEP, ""),
        ("Google", "크롬 프로필(북마크·로그인 포함). 캐시는 위 '쓸모없는 파일 정리'가 지웁니다.", V_KEEP, ""),
        ("Steam", "Steam 게임·셰이더 데이터. 안 하는 게임은 Steam 에서 제거하세요.", V_CHECK, ""),
        ("Temp", "임시 파일. '쓸모없는 파일 정리'가 지웁니다.", V_SAFE, ""),
    };

    /// <summary>분석 (몇 분 걸릴 수 있음, 취소 가능). junkBytes = 이미 계산한 '쓸모없는 파일' 합계</summary>
    public Task<SpaceReport> AnalyzeAsync(long junkBytes, Action<string> progress, CancellationToken ct) => Task.Run(() =>
    {
        var rep = new SpaceReport();
        try { var d = new DriveInfo(R.Drive); rep.Total = d.TotalSize; rep.Free = d.AvailableFreeSpace; rep.Used = rep.Total - rep.Free; } catch { }
        void P(string s) => progress?.Invoke(s);
        long Add(SpaceFinding f) { rep.Items.Add(f); return f.Size; }
        string Root(string name) => System.IO.Path.Combine(R.Drive, name);

        // ---- 1) Windows 설정 때문에 생긴 큰 파일
        P("절전 파일·가상 메모리 확인 중…");
        long hiber = FileSize(Root("hiberfil.sys")), page = FileSize(Root("pagefile.sys")), swap = FileSize(Root("swapfile.sys"));
        long ram = 0; try { ram = RamBytes(); } catch { }
        if (hiber > 0)
            Add(new SpaceFinding { Id = "hiber", Group = "Windows 설정", Title = "절전(최대 절전 모드) 파일", Path = Root("hiberfil.sys"), Size = hiber, Verdict = V_SET,
                Why = "PC 를 '최대 절전'으로 재우거나 '빠른 시작'을 쓸 때 메모리 내용을 담아 두는 파일이라 메모리 크기만큼 차지합니다. 최대 절전을 안 쓰면 꺼도 됩니다 (끄면 '빠른 시작'도 같이 꺼져 부팅이 조금 느려질 수 있음).",
                FixLabel = "절전 파일 끄기 (powercfg /h off)", FixWarn = "최대 절전 모드와 '빠른 시작'이 꺼집니다. 나중에 powercfg /h on 으로 다시 켤 수 있습니다." });
        if (page > 0)
        {
            bool huge = ram > 0 && page > ram * 2 && page > 8L * 1024 * 1024 * 1024;
            Add(new SpaceFinding { Id = "pagefile", Group = "Windows 설정", Title = "가상 메모리(페이지 파일)", Path = Root("pagefile.sys"), Size = page, Verdict = huge ? V_SET : V_KEEP,
                Why = huge ? "메모리가 모자랄 때 디스크를 메모리처럼 쓰는 파일인데, 메모리 크기에 비해 너무 크게 고정돼 있습니다. 'Windows 가 알아서 관리'로 바꾸면 필요한 만큼만 잡습니다 (다시 시작 필요)."
                           : "메모리가 모자랄 때 디스크를 메모리처럼 쓰는 파일입니다. Windows 가 필요해서 만든 것이라 그대로 두세요.",
                FixLabel = huge ? "Windows 가 알아서 관리하도록 바꾸기" : "", FixWarn = "다시 시작한 뒤부터 적용됩니다." });
        }
        if (swap > 0)
            Add(new SpaceFinding { Id = "swapfile", Group = "Windows 설정", Title = "앱 전환용 스왑 파일", Path = Root("swapfile.sys"), Size = swap, Verdict = V_KEEP, Why = "Store 앱을 빠르게 넣었다 꺼내려고 Windows 가 쓰는 작은 파일입니다. 그대로 두세요." });

        P("복원 지점(시스템 보호) 사용량 확인 중…");
        if (SysInfo.IsAdmin)
        {
            try
            {
                var (used, max) = ParseShadow(Shell.Capture("vssadmin.exe", "list shadowstorage", 20000).GetAwaiter().GetResult());
                long cap = 10L * 1024 * 1024 * 1024;
                if (used > 0)
                    Add(new SpaceFinding { Id = "shadow", Group = "Windows 설정", Title = "복원 지점·그림자 복사본", Path = "System Volume Information", Size = used,
                        Verdict = used > cap ? V_SET : V_KEEP,
                        Why = "Windows 업데이트나 프로그램 설치 전에 자동으로 만들어 둔 '되돌리기' 자료입니다. 한도가 크게 잡혀 있으면 수십 GB 까지 쌓입니다." + (max > 0 ? $" 지금 최대 {SysInfo.Size(max)}까지 쓸 수 있게 돼 있습니다." : ""),
                        FixLabel = used > cap ? "복원 지점 사용 한도를 10GB 로 줄이기" : "", FixWarn = "오래된 복원 지점부터 지워져 줄어듭니다. 복원 기능 자체는 그대로 켜져 있습니다." });
            }
            catch (Exception ex) { Log.Warn("복원 지점 확인: " + ex.Message); }
        }

        // ---- 2) Windows 가 남긴 찌꺼기
        ct.ThrowIfCancellationRequested();
        P("이전 Windows·업데이트 찌꺼기 확인 중…");
        foreach (var (id, name, title, why) in new[]
        {
            ("winold", "Windows.old", "이전 Windows 설치 (Windows.old)", "Windows 를 크게 업데이트하기 전 버전을 통째로 보관한 폴더입니다. 보통 10일 뒤 저절로 지워지고, 지우면 이전 Windows 로 되돌릴 수 없습니다."),
            ("bt", "$WINDOWS.~BT", "Windows 업그레이드 임시 파일", "Windows 업그레이드 때 쓰고 남은 설치 파일입니다. 업그레이드가 끝났다면 지워도 됩니다."),
            ("ws", "$WINDOWS.~WS", "Windows 설치 미디어 임시 파일", "Windows 설치용으로 내려받아 둔 파일입니다. 설치가 끝났다면 지워도 됩니다.")
        })
        {
            var p = Root(name); long sz = DirSize(p, ct);
            if (sz > 100L * 1024 * 1024)
                Add(new SpaceFinding { Id = id, Group = "임시·찌꺼기", Title = title, Path = p, Size = sz, Verdict = V_CHECK, Why = why, FixLabel = "지우기 (소유권을 가져와 삭제)", FixWarn = id == "winold" ? "지우면 이전 Windows 로 되돌아갈 수 없습니다 (되돌리기는 업데이트 후 10일 안에만 가능)." : "지운 파일은 휴지통으로 가지 않고 바로 삭제됩니다." });
        }
        long dumpSize = FileSize(System.IO.Path.Combine(R.Windows, "MEMORY.DMP")) + DirSize(System.IO.Path.Combine(R.Windows, "Minidump"), ct) + DirSize(System.IO.Path.Combine(R.Windows, "LiveKernelReports"), ct);
        if (dumpSize > 200L * 1024 * 1024)
            Add(new SpaceFinding { Id = "dump", Group = "임시·찌꺼기", Title = "블루스크린·시스템 오류 덤프", Path = System.IO.Path.Combine(R.Windows, "MEMORY.DMP"), Size = dumpSize, Verdict = V_SAFE, Checked = SysInfo.IsAdmin,
                Why = "Windows 가 심하게 멈추거나 파란 화면이 떴을 때 원인 분석용으로 남긴 큰 파일입니다. 원인 분석을 맡길 일이 없으면 지워도 됩니다.", FixLabel = "덤프 파일 지우기" });
        if (junkBytes > 0)
            Add(new SpaceFinding { Id = "junk", Group = "임시·찌꺼기", Title = "임시 파일·캐시·업데이트 다운로드 등", Path = "", Size = junkBytes, Verdict = V_SAFE, Checked = true,
                Why = "프로그램이 쓰고 남긴 임시 파일, 브라우저 캐시, 설치가 끝난 업데이트 파일입니다. 지워도 필요할 때 다시 생깁니다. (아래 '쓸모없는 파일 정리'의 기본 항목과 같습니다)", FixLabel = "안전한 임시 파일 정리" });

        // ---- 3) 내 파일 (크기만 알려 줌, 설치 파일만 휴지통 제안)
        ct.ThrowIfCancellationRequested();
        P("내 폴더 크기 재는 중…");
        foreach (var (name, label) in new[] { ("Downloads", "다운로드"), ("Desktop", "바탕화면"), ("Documents", "문서"), ("Videos", "동영상"), ("Pictures", "사진"), ("Music", "음악") })
        {
            var p = System.IO.Path.Combine(R.Profile, name); long sz = DirSize(p, ct);
            if (sz > 500L * 1024 * 1024)
                Add(new SpaceFinding { Id = "my:" + name, Group = "내 파일", Title = label + " 폴더", Path = p, Size = sz, Verdict = V_MINE, Why = "내가 저장한 파일입니다. PC Care 가 마음대로 지우지 않습니다. '위치 열기'로 열어 필요 없는 것을 직접 지우세요 (아래 '큰 파일 찾기'가 도움이 됩니다)." });
        }
        try
        {
            var dl = System.IO.Path.Combine(R.Profile, "Downloads");
            if (Directory.Exists(dl))
            {
                var inst = new DirectoryInfo(dl).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false })
                    .Where(f => f.Extension.ToLowerInvariant() is ".exe" or ".msi" or ".msix" or ".zip" or ".7z" or ".rar" && f.Length >= 50L * 1024 * 1024 && f.LastWriteTime < DateTime.Now.AddDays(-60))
                    .OrderByDescending(f => f.Length).ToList();
                if (inst.Count > 0)
                    Add(new SpaceFinding { Id = "dl", Group = "내 파일", Title = $"다운로드의 오래된 설치·압축 파일 {inst.Count}개", Path = dl, Size = inst.Sum(f => f.Length), Verdict = V_SAFE, Checked = true,
                        Files = inst.Select(f => f.FullName).ToList(),
                        Why = "50MB 넘고 60일 넘게 손대지 않은 설치 파일·압축 파일입니다. 이미 설치했다면 다시 쓸 일이 거의 없습니다. 지우면 휴지통으로 가서 되살릴 수 있습니다: " + string.Join(", ", inst.Take(4).Select(f => f.Name)) + (inst.Count > 4 ? " …" : ""),
                        FixLabel = "휴지통으로 보내기" });
            }
        }
        catch { }

        // ---- 4) 앱 데이터·설치된 앱
        ct.ThrowIfCancellationRequested();
        P("앱이 쓰는 데이터 크기 재는 중…");
        var appDirs = new List<(string group, string path)>();
        foreach (var root in new[] { R.Local, R.Roaming, R.ProgramData }) appDirs.AddRange(SafeDirs(root).Select(d => ("앱 데이터", d)));
        foreach (var root in new[] { R.ProgramFiles, R.ProgramFilesX86 }) appDirs.AddRange(SafeDirs(root).Select(d => ("설치된 앱", d)));
        var sizes = new System.Collections.Concurrent.ConcurrentDictionary<string, long>();
        int done = 0;
        Parallel.ForEach(appDirs.Select(a => a.path).Distinct(), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, d =>
        {
            sizes[d] = DirSize(d, ct);
            var n = Interlocked.Increment(ref done);
            if (n % 10 == 0) P($"앱 폴더 크기 재는 중… {n}/{appDirs.Count}");
        });
        foreach (var (group, path) in appDirs.OrderByDescending(a => sizes.GetValueOrDefault(a.path)).Take(40))
        {
            long sz = sizes.GetValueOrDefault(path); if (sz < 700L * 1024 * 1024) continue;
            var name = System.IO.Path.GetFileName(path);
            if (group == "설치된 앱")
            {
                Add(new SpaceFinding { Id = "app:" + path, Group = group, Title = name, Path = path, Size = sz, Verdict = V_CHECK,
                    Why = "설치된 프로그램입니다. 안 쓰면 'PC 관리 > 프로그램 관리 > 프로그램 지우기'로 지우세요 (폴더를 직접 지우지 마세요)." });
                continue;
            }
            var known = KnownApp.FirstOrDefault(k => name.Contains(k.key, StringComparison.OrdinalIgnoreCase));
            if (known.key == "Temp") continue; // 위 임시 파일 정리가 맡음
            string cache = known.cache?.Length > 0 ? System.IO.Path.Combine(path, known.cache) : (known.verdict == V_SAFE ? path : "");
            Add(new SpaceFinding { Id = cache.Length > 0 ? "cache:" + cache : "data:" + path, Group = "앱 데이터", Title = name + (path.StartsWith(R.Roaming, StringComparison.OrdinalIgnoreCase) ? " (Roaming)" : path.StartsWith(R.ProgramData, StringComparison.OrdinalIgnoreCase) ? " (ProgramData)" : ""),
                Path = path, Size = sz, Verdict = known.key != null ? known.verdict : V_CHECK,
                Why = known.key != null ? known.why : "프로그램이 쓰는 데이터(캐시·내려받은 자료·대화 기록 등)입니다. 그 프로그램 설정에서 캐시·다운로드를 정리하거나, 안 쓰면 프로그램을 지우세요. 폴더를 직접 지우면 문제가 생길 수 있습니다.",
                FixLabel = cache.Length > 0 && Directory.Exists(cache) ? "캐시 비우기" : "", Checked = known.verdict == V_SAFE && cache.Length > 0 });
        }

        // ---- 5) 구성 한눈에
        P("정리하는 중…");
        long sysFiles = hiber + page + swap + rep.Items.Where(i => i.Id == "shadow").Sum(i => i.Size);
        var top = new List<(string n, long s)>();
        foreach (var d in SafeDirs(R.Drive).Where(d => !System.IO.Path.GetFileName(d).StartsWith("$Recycle", StringComparison.OrdinalIgnoreCase) && !d.EndsWith("System Volume Information", StringComparison.OrdinalIgnoreCase)))
        {
            ct.ThrowIfCancellationRequested();
            var n = System.IO.Path.GetFileName(d);
            P($"{n} 폴더 크기 재는 중…");
            long s = string.Equals(d, R.Windows, StringComparison.OrdinalIgnoreCase) ? DirSize(d, ct) : string.Equals(n, "Users", StringComparison.OrdinalIgnoreCase) ? DirSize(d, ct) : sizes.TryGetValue(d, out var v) ? v : DirSize(d, ct);
            top.Add((n, s));
        }
        rep.Measured = top.Sum(t => t.s) + sysFiles;
        rep.Breakdown = "구성: " + string.Join(" · ", top.OrderByDescending(t => t.s).Take(6).Select(t => $"{t.n} {SysInfo.Size(t.s)}"))
            + (sysFiles > 0 ? $" · 절전·가상메모리·복원지점 {SysInfo.Size(sysFiles)}" : "")
            + (rep.Used > rep.Measured + 2L * 1024 * 1024 * 1024 ? $" · 읽을 수 없는 시스템 영역 약 {SysInfo.Size(rep.Used - rep.Measured)}" : "");
        foreach (var t in top.OrderByDescending(t => t.s).Take(6))
            if (t.s > 2L * 1024 * 1024 * 1024 && !rep.Items.Any(i => string.Equals(i.Path, System.IO.Path.Combine(R.Drive, t.n), StringComparison.OrdinalIgnoreCase)))
                Add(new SpaceFinding { Id = "root:" + t.n, Group = "시스템", Title = $"{R.Drive}{t.n}", Path = System.IO.Path.Combine(R.Drive, t.n), Size = t.s, Verdict = t.n.Equals("Windows", StringComparison.OrdinalIgnoreCase) || t.n.Equals("Program Files", StringComparison.OrdinalIgnoreCase) || t.n.Equals("Program Files (x86)", StringComparison.OrdinalIgnoreCase) || t.n.Equals("ProgramData", StringComparison.OrdinalIgnoreCase) ? V_KEEP : V_CHECK,
                    Why = t.n.Equals("Windows", StringComparison.OrdinalIgnoreCase) ? "Windows 자체입니다 (업데이트 보관 WinSxS 포함). 직접 지우지 말고 '업데이트 찌꺼기 정리' 버튼을 쓰세요." :
                          t.n.Equals("Users", StringComparison.OrdinalIgnoreCase) ? "사용자 폴더 전체 (내 파일·앱 데이터)입니다. 위 '내 파일'·'앱 데이터'를 보세요." :
                          t.n.StartsWith("Program", StringComparison.OrdinalIgnoreCase) ? "설치된 프로그램들입니다. 안 쓰는 프로그램은 '프로그램 지우기'로 지우세요." : "C 드라이브 바로 아래에 있는 폴더입니다. 무엇인지 확인한 뒤 직접 정리하세요." });

        // 정렬: 고칠 수 있는 것·큰 것부터
        rep.Items = rep.Items.OrderBy(i => i.Verdict == V_SAFE ? 0 : i.Verdict == V_SET ? 1 : i.Verdict == V_CHECK ? 2 : i.Verdict == V_MINE ? 3 : 4).ThenByDescending(i => i.Size).ToList();
        return rep;
    }, ct);

    static IEnumerable<string> SafeDirs(string dir)
    {
        try { return string.IsNullOrEmpty(dir) || !Directory.Exists(dir) ? Array.Empty<string>() : Directory.GetDirectories(dir).Where(d => { try { return (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0; } catch { return false; } }).ToArray(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>항목 하나 고치기·정리. 돌려주는 값 = (확보한 바이트, 사람이 읽는 결과)</summary>
    public async Task<(long freed, string msg)> FixAsync(SpaceFinding f)
    {
        if (!f.CanFix) return (0, "자동으로 고칠 수 없는 항목입니다.");
        long Free() { try { return new DriveInfo(R.Drive).AvailableFreeSpace; } catch { return 0; } }
        long before = Free();
        switch (f.Id)
        {
            case "hiber":
            {
                if (!SysInfo.IsAdmin) return (0, "관리자 권한이 필요합니다.");
                int c = await Shell.Run("powercfg.exe", "/h off");
                return c == 0 ? (f.Size, "절전 파일을 껐습니다. 약 " + SysInfo.Size(f.Size) + " 확보 (다시 켜려면 powercfg /h on).") : (0, $"절전 파일을 끄지 못했습니다 (오류 {c}).");
            }
            case "shadow":
            {
                if (!SysInfo.IsAdmin) return (0, "관리자 권한이 필요합니다.");
                var drv = R.Drive.TrimEnd('\\');
                int c = await Shell.Run("vssadmin.exe", $"resize shadowstorage /for={drv} /on={drv} /maxsize=10GB");
                return c == 0 ? (Math.Max(0, f.Size - 10L * 1024 * 1024 * 1024), "복원 지점 사용 한도를 10GB 로 줄였습니다. 오래된 복원 지점이 정리되며 공간이 확보됩니다 (몇 분 걸릴 수 있음).") : (0, $"한도를 바꾸지 못했습니다 (오류 {c}). 시스템 보호가 꺼져 있을 수 있습니다.");
            }
            case "pagefile":
            {
                if (!SysInfo.IsAdmin) return (0, "관리자 권한이 필요합니다.");
                await Shell.PowerShell("Get-CimInstance Win32_ComputerSystem | Set-CimInstance -Property @{AutomaticManagedPagefile=$true}", 60000);
                return (0, "가상 메모리를 'Windows 가 알아서 관리'로 바꿨습니다. 다시 시작하면 크기가 줄어듭니다.");
            }
            case "winold": case "bt": case "ws":
            {
                if (!SysInfo.IsAdmin) return (0, "관리자 권한이 필요합니다.");
                var p = f.Path;
                await Shell.Run("takeown.exe", $"/F \"{p}\" /R /A /D Y");
                await Shell.Run("icacls.exe", $"\"{p}\" /grant Administrators:F /T /C /Q");
                await Shell.Run("cmd.exe", $"/c rd /s /q \"{p}\"");
                long left = Directory.Exists(p) ? DirSize(p) : 0;
                long got = Math.Max(0, f.Size - left);
                return left == 0 ? (got, $"{f.Title} 을(를) 지웠습니다. {SysInfo.Size(got)} 확보.") : (got, $"일부만 지웠습니다 ({SysInfo.Size(got)} 확보). 남은 {SysInfo.Size(left)}는 사용 중이라 못 지웠습니다. 다시 시작한 뒤 다시 해 보세요.");
            }
            case "dump":
            {
                long freed = 0;
                void Del(string p) { try { var fi = new FileInfo(p); if (fi.Exists) { long l = fi.Length; fi.IsReadOnly = false; fi.Delete(); freed += l; } } catch { } }
                Del(System.IO.Path.Combine(R.Windows, "MEMORY.DMP"));
                foreach (var dir in new[] { "Minidump", "LiveKernelReports" })
                {
                    var d = System.IO.Path.Combine(R.Windows, dir);
                    try { if (Directory.Exists(d)) foreach (var x in Directory.EnumerateFiles(d, "*.dmp", SearchOption.AllDirectories)) Del(x); } catch { }
                }
                return (freed, $"덤프 파일을 지웠습니다. {SysInfo.Size(freed)} 확보.");
            }
            case "dl":
            {
                long freed = 0; int n = 0;
                foreach (var p in f.Files) { long l = FileSize(p); if (Recycle(p)) { freed += l; n++; } }
                return (freed, $"설치·압축 파일 {n}개를 휴지통으로 보냈습니다 ({SysInfo.Size(freed)}). 휴지통을 비워야 공간이 실제로 늘어납니다.");
            }
            default:
                if (f.Id.StartsWith("cache:"))
                {
                    var dir = f.Id[6..]; long freed = 0;
                    if (!Directory.Exists(dir)) return (0, "폴더가 이미 없습니다.");
                    foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                        try { long l = file.Length; file.IsReadOnly = false; file.Delete(); freed += l; } catch { /* 사용 중 */ }
                    return (freed, $"{f.Title} 캐시를 비웠습니다. {SysInfo.Size(freed)} 확보.");
                }
                break;
        }
        return (0, "이 항목은 자동으로 고치지 않습니다.");
    }
}
