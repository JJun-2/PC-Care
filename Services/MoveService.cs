using PcCare.Core;

namespace PcCare.Services;

public sealed class MovedFolder
{
    public string Name { get; set; }
    public string Source { get; set; }
    public string Target { get; set; }
    /// <summary>known = 개인 폴더(Windows 위치 변경), junction = 연결 유지 이동</summary>
    public string Kind { get; set; }
    public DateTime Date { get; set; }
    public long Bytes { get; set; }
}

public sealed record KnownFolder(string Id, string Name, Guid Guid, string DefaultName);
public sealed record FolderSize(string Path, string Name, long Bytes, bool IsLink);

/// <summary>
/// C 드라이브 공간 확보: 다른 드라이브로 옮기기.
/// 1) 개인 폴더(바탕화면·문서·다운로드·사진·동영상·음악): Windows 공식 위치 변경 → 가장 안전
/// 2) 큰 폴더: 다른 드라이브로 옮기고 원래 자리에 연결(정션)을 남김 → 프로그램은 원래 경로 그대로 사용
/// 실패하면 원래대로 되돌리고, 옮긴 기록은 '되돌리기'로 원위치 가능.
/// </summary>
public sealed class MoveService
{
    readonly AppHost H;
    public MoveService(AppHost h) => H = h;

    public static readonly KnownFolder[] Known =
    {
        new("desktop", "바탕화면", new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), "Desktop"),
        new("documents", "문서", new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), "Documents"),
        new("downloads", "다운로드", new Guid("374DE290-123F-4565-9164-39C4925E467B"), "Downloads"),
        new("pictures", "사진", new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"), "Pictures"),
        new("videos", "동영상", new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), "Videos"),
        new("music", "음악", new Guid("4BD8D571-6D19-48D3-BE97-422220080E43"), "Music"),
    };

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

    [DllImport("shell32.dll")]
    static extern int SHSetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, [MarshalAs(UnmanagedType.LPWStr)] string path);

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    public static string PathOf(KnownFolder k)
    {
        try
        {
            if (SHGetKnownFolderPath(k.Guid, 0, IntPtr.Zero, out var p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
        catch { return null; }
    }

    public static string DefaultPathOf(KnownFolder k) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), k.DefaultName);

    public static bool OnSystemDrive(string path) =>
        !string.IsNullOrEmpty(path) && string.Equals(Path.GetPathRoot(Path.GetFullPath(path)), SysInfo.SystemDrive, StringComparison.OrdinalIgnoreCase);

    /// <summary>옮길 수 있는 다른 드라이브 (고정 디스크, C 제외, 여유 공간 큰 순)</summary>
    public static List<DriveInfo> TargetDrives() =>
        DriveInfo.GetDrives().Where(d =>
        {
            try { return d.IsReady && d.DriveType == DriveType.Fixed && !string.Equals(d.Name, SysInfo.SystemDrive, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }).OrderByDescending(d => d.AvailableFreeSpace).ToList();

    static readonly EnumerationOptions All = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static long SizeOf(string dir, CancellationToken ct = default)
    {
        long n = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", All))
            {
                ct.ThrowIfCancellationRequested();
                try { n += f.Length; } catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return n;
    }

    public static bool IsLink(string dir)
    {
        try { return (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0; } catch { return false; }
    }

    /// <summary>하위 폴더 크기 (큰 순). 오래 걸릴 수 있음</summary>
    public static List<FolderSize> SubfolderSizes(string root, Action<string> progress, CancellationToken ct)
    {
        var list = new List<FolderSize>();
        string[] dirs;
        try { dirs = Directory.GetDirectories(root); } catch { return list; }
        foreach (var d in dirs)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(d);
            bool link = IsLink(d);
            progress?.Invoke($"{name} 크기 계산 중...");
            list.Add(new FolderSize(d, name, link ? 0 : SizeOf(d, ct), link));
        }
        return list.OrderByDescending(x => x.Bytes).ToList();
    }

    // ---------------- 공용: 복사 ----------------
    sealed class CopyResult { public int Files; public long Bytes; public List<string> Failed = new(); }

    static CopyResult CopyTree(string src, string dst, long total, IProgress<(int pct, string msg)> progress, CancellationToken ct)
    {
        var r = new CopyResult();
        Directory.CreateDirectory(dst);
        foreach (var dir in Directory.EnumerateDirectories(src, "*", All))
        {
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(dst, Path.GetRelativePath(src, dir)));
        }
        foreach (var f in new DirectoryInfo(src).EnumerateFiles("*", All))
        {
            ct.ThrowIfCancellationRequested();
            var to = Path.Combine(dst, Path.GetRelativePath(src, f.FullName));
            try
            {
                File.Copy(f.FullName, to, true);
                File.SetAttributes(to, f.Attributes & ~FileAttributes.ReparsePoint);
                r.Files++; r.Bytes += f.Length;
            }
            catch { r.Failed.Add(f.FullName); }
            if (r.Files % 20 == 0) progress?.Report(((int)(r.Bytes * 100 / Math.Max(1, total)), $"{r.Files:N0}개 파일 복사 · {SysInfo.Size(r.Bytes)} / {SysInfo.Size(total)}"));
        }
        return r;
    }

    static void DeleteTree(string dir, List<string> failed)
    {
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", All))
        {
            try { if (f.IsReadOnly) f.IsReadOnly = false; f.Delete(); } catch { failed?.Add(f.FullName); }
        }
        foreach (var d in Directory.EnumerateDirectories(dir, "*", All).OrderByDescending(x => x.Length))
            try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
    }

    // ---------------- 1. 개인 폴더 ----------------
    public async Task<string> MoveKnownAsync(KnownFolder k, string targetRoot, IProgress<(int, string)> progress, CancellationToken ct)
    {
        var cur = PathOf(k);
        if (cur == null || !Directory.Exists(cur)) return $"{k.Name}: 현재 위치를 찾지 못했습니다.";
        if (cur.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
            return $"{k.Name}: OneDrive 가 관리하는 폴더입니다. OneDrive 설정에서 '백업 관리'를 끈 뒤에 옮기세요.";
        if (!OnSystemDrive(cur)) return $"{k.Name}: 이미 C 드라이브가 아닌 곳({cur})에 있습니다.";
        var dst = Path.Combine(targetRoot, k.DefaultName);
        if (OnSystemDrive(dst)) return "옮길 곳이 C 드라이브입니다. 다른 드라이브를 고르세요.";
        return await Task.Run(() =>
        {
            long size = SizeOf(cur, ct);
            var drive = new DriveInfo(Path.GetPathRoot(dst)!);
            if (drive.AvailableFreeSpace < size * 11 / 10 + 200L * 1024 * 1024)
                return $"{k.Name}: {drive.Name} 여유 공간이 부족합니다 (필요 {SysInfo.Size(size)}, 남음 {SysInfo.Gb(drive.AvailableFreeSpace)}).";
            progress?.Report((0, $"{k.Name} 복사 준비..."));
            var r = CopyTree(cur, dst, size, progress, ct);
            // Windows 에 새 위치 알림 (이 순간부터 프로그램들이 새 위치를 씀)
            int hr = SHSetKnownFolderPath(k.Guid, 0, IntPtr.Zero, dst);
            if (hr != 0) return $"{k.Name}: Windows 위치 변경 실패 (코드 {hr:X}). 복사본은 {dst} 에 남아 있고 원래 폴더는 그대로입니다.";
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            // 원래 파일 지우기 (복사 성공한 것만, 사용 중인 파일은 남김)
            var failedDelete = new List<string>();
            if (r.Failed.Count == 0) DeleteTree(cur, failedDelete);
            H.S.MovedFolders.RemoveAll(m => m.Name == k.Name && m.Kind == "known");
            H.S.MovedFolders.Add(new MovedFolder { Name = k.Name, Source = cur, Target = dst, Kind = "known", Date = DateTime.Now, Bytes = r.Bytes });
            H.Save();
            Log.Act($"개인 폴더 옮김: {k.Name} {cur} → {dst} ({SysInfo.Size(r.Bytes)})");
            var msg = $"{k.Name}: {SysInfo.Size(r.Bytes)} 옮김 → {dst}";
            if (r.Failed.Count > 0) msg += $"  ⚠ 복사 못 한 파일 {r.Failed.Count}개가 있어 원래 폴더는 지우지 않았습니다 (사용 중인 파일일 수 있음).";
            else if (failedDelete.Count > 0) msg += $"  (사용 중이라 못 지운 원래 파일 {failedDelete.Count}개는 나중에 지워도 됩니다)";
            return msg;
        }, ct);
    }

    public async Task<string> RestoreKnownAsync(KnownFolder k, IProgress<(int, string)> progress, CancellationToken ct)
    {
        var cur = PathOf(k);
        var def = DefaultPathOf(k);
        if (cur == null) return $"{k.Name}: 현재 위치를 찾지 못했습니다.";
        if (string.Equals(Path.GetFullPath(cur), Path.GetFullPath(def), StringComparison.OrdinalIgnoreCase)) return $"{k.Name}: 이미 원래 위치입니다.";
        return await Task.Run(() =>
        {
            long size = SizeOf(cur, ct);
            var c = new DriveInfo(SysInfo.SystemDrive);
            if (c.AvailableFreeSpace < size + 2L * 1024 * 1024 * 1024)
                return $"{k.Name}: C 드라이브 공간이 부족해서 되돌릴 수 없습니다 (필요 {SysInfo.Size(size)}).";
            var r = CopyTree(cur, def, size, progress, ct);
            int hr = SHSetKnownFolderPath(k.Guid, 0, IntPtr.Zero, def);
            if (hr != 0) return $"{k.Name}: Windows 위치 변경 실패 (코드 {hr:X}).";
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            if (r.Failed.Count == 0) DeleteTree(cur, null);
            H.S.MovedFolders.RemoveAll(m => m.Name == k.Name && m.Kind == "known");
            H.Save();
            Log.Act($"개인 폴더 되돌림: {k.Name} → {def}");
            return $"{k.Name}: 원래 위치({def})로 되돌렸습니다." + (r.Failed.Count > 0 ? $" ⚠ 복사 못 한 파일 {r.Failed.Count}개는 {cur} 에 남아 있습니다." : "");
        }, ct);
    }

    // ---------------- 2. 큰 폴더 (연결 유지) ----------------
    /// <summary>옮기면 안 되는 폴더인지</summary>
    public static string Blocked(string src)
    {
        var full = Path.GetFullPath(src).TrimEnd('\\');
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        var prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
        string[] exact =
        {
            SysInfo.SystemDrive.TrimEnd('\\'),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\'),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\'),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\'),
            Path.GetDirectoryName(prof) ?? "", prof,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).TrimEnd('\\'),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\'),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"),
            Path.Combine(prof, "AppData"),
        };
        if (exact.Any(e => e.Length > 0 && string.Equals(full, e, StringComparison.OrdinalIgnoreCase)))
            return "Windows 가 꼭 필요로 하는 기본 폴더라서 통째로 옮길 수 없습니다. 그 안의 큰 하위 폴더를 고르세요.";
        if (full.StartsWith(win, StringComparison.OrdinalIgnoreCase)) return "Windows 폴더는 옮기면 Windows 가 고장납니다.";
        foreach (var bad in new[] { @"\Microsoft\Windows", @"\Packages", @"\WindowsApps", @"\Microsoft\Edge", "System Volume Information", "$Recycle.Bin", @"\PcCare" })
            if (full.Contains(bad, StringComparison.OrdinalIgnoreCase)) return "Windows·스토어 앱·PC Care 가 쓰는 폴더라 옮기지 않습니다.";
        if (Known.Any(k => string.Equals(PathOf(k)?.TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)))
            return "개인 폴더는 위의 '개인 폴더 옮기기'로 옮겨 주세요 (더 안전합니다).";
        // Microsoft·Windows 이름의 폴더, 공용 구성요소는 다른 프로그램들이 같이 쓰므로 막음
        var segs = full.Split('\\', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();
        string[] sharedNames = { "Common Files", "dotnet", "Internet Explorer", "ModifiableWindowsApps", "Reference Assemblies", "MSBuild", "PackageManagement", "Package Cache", "NVIDIA Corporation", "AMD", "Intel" };
        if (segs.Any(s => s.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Windows", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)))
            return "Microsoft·Windows 구성요소 폴더라 옮기면 Windows 나 다른 프로그램이 고장날 수 있습니다.";
        if (segs.Any(s => sharedNames.Any(n => s.Equals(n, StringComparison.OrdinalIgnoreCase))))
            return "여러 프로그램이 같이 쓰는 공용 폴더(드라이버·구성요소)라 옮기지 않습니다.";
        if (!OnSystemDrive(full)) return "C 드라이브에 있는 폴더가 아닙니다.";
        if (IsLink(full)) return "이미 다른 곳으로 연결된 폴더입니다.";
        return null;
    }

    public async Task<string> MoveWithLinkAsync(string src, string targetRoot, IProgress<(int, string)> progress, CancellationToken ct)
    {
        src = Path.GetFullPath(src).TrimEnd('\\');
        var why = Blocked(src);
        if (why != null) return why;
        var drive = new DriveInfo(Path.GetPathRoot(targetRoot)!);
        if (!string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            return $"{drive.Name} 는 {drive.DriveFormat} 형식이라 연결(정션)을 쓸 수 없습니다. NTFS 드라이브를 고르세요.";
        // C:\Users\me\Games\Foo → D:\C드라이브에서옮김\Users\me\Games\Foo  (어디서 왔는지 알 수 있게)
        var dst = Path.Combine(targetRoot, Path.GetFileName(src));
        if (dst.StartsWith(src + "\\", StringComparison.OrdinalIgnoreCase)) return "옮길 곳이 옮길 폴더 안에 있습니다. 다른 곳을 고르세요.";
        if (Directory.Exists(dst) && Directory.EnumerateFileSystemEntries(dst).Any()) return $"옮길 곳({dst})에 이미 파일이 있습니다. 비우거나 다른 드라이브를 고르세요.";

        return await Task.Run(async () =>
        {
            long size = SizeOf(src, ct);
            if (drive.AvailableFreeSpace < size * 11 / 10 + 200L * 1024 * 1024)
                return $"{drive.Name} 여유 공간이 부족합니다 (필요 {SysInfo.Size(size)}, 남음 {SysInfo.Gb(drive.AvailableFreeSpace)}).";
            // 1) 이름 바꾸기로 '지금 아무도 안 쓰는지' 확인 (같은 드라이브라 즉시 됨)
            var hold = src + ".pccare_moving";
            try { Directory.Move(src, hold); }
            catch { return "이 폴더를 지금 쓰고 있는 프로그램이 있습니다. 관련 프로그램(게임·런처 등)을 모두 끄고 다시 해주세요."; }
            try
            {
                // 2) 복사
                var r = CopyTree(hold, dst, size, progress, ct);
                if (r.Failed.Count > 0) throw new Exception($"복사 못 한 파일 {r.Failed.Count}개 (예: {Path.GetFileName(r.Failed[0])})");
                // 3) 원래 자리에 연결(정션) 만들기
                progress?.Report((99, "연결 만드는 중..."));
                var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in new[] { "/c", "mklink", "/J", src, dst }) psi.ArgumentList.Add(a);
                using (var p = Process.Start(psi)!)
                {
                    await p.WaitForExitAsync(ct);
                    if (p.ExitCode != 0 || !IsLink(src)) throw new Exception("연결(정션)을 만들지 못했습니다: " + (await p.StandardError.ReadToEndAsync()).Trim());
                }
                // 4) 원본 지우기
                try { Directory.Delete(hold, true); } catch { DeleteTree(hold, null); try { Directory.Delete(hold, true); } catch { } }
                H.S.MovedFolders.Add(new MovedFolder { Name = Path.GetFileName(src), Source = src, Target = dst, Kind = "junction", Date = DateTime.Now, Bytes = r.Bytes });
                H.Save();
                Log.Act($"폴더 옮김(연결 유지): {src} → {dst} ({SysInfo.Size(r.Bytes)})");
                return $"{Path.GetFileName(src)}: {SysInfo.Size(r.Bytes)} 를 {dst} 로 옮겼습니다. 원래 경로는 그대로 쓸 수 있습니다.";
            }
            catch (Exception ex)
            {
                // 되돌리기: 연결 지우고, 복사본 지우고, 이름 원래대로
                try { if (IsLink(src)) Directory.Delete(src); } catch { }
                try { if (Directory.Exists(dst)) Directory.Delete(dst, true); } catch { }
                try { if (!Directory.Exists(src)) Directory.Move(hold, src); } catch { }
                Log.Error("폴더 옮기기", ex);
                return ex is OperationCanceledException ? "취소했습니다. 원래대로 되돌렸습니다." : $"옮기지 못해서 원래대로 되돌렸습니다: {ex.Message}";
            }
        }, ct);
    }

    public async Task<string> RestoreLinkAsync(MovedFolder m, IProgress<(int, string)> progress, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            if (!Directory.Exists(m.Target)) return $"옮긴 폴더({m.Target})가 없습니다. 기록만 지웁니다.";
            long size = SizeOf(m.Target, ct);
            var c = new DriveInfo(SysInfo.SystemDrive);
            if (c.AvailableFreeSpace < size + 2L * 1024 * 1024 * 1024)
                return $"C 드라이브 공간이 부족해서 되돌릴 수 없습니다 (필요 {SysInfo.Size(size)}).";
            if (IsLink(m.Source)) Directory.Delete(m.Source); // 연결만 지움 (내용은 그대로)
            var r = CopyTree(m.Target, m.Source, size, progress, ct);
            if (r.Failed.Count > 0) return $"복사 못 한 파일 {r.Failed.Count}개가 있습니다. {m.Target} 은 지우지 않았습니다.";
            try { Directory.Delete(m.Target, true); } catch { }
            H.S.MovedFolders.Remove(m);
            H.Save();
            Log.Act($"폴더 되돌림: {m.Target} → {m.Source}");
            return $"{m.Name}: 원래 위치({m.Source})로 되돌렸습니다.";
        }, ct);
    }

    // ---------------- 3. 그 밖에 ----------------
    /// <summary>옮길 곳 폴더가 쓸 수 있는지 확인. 문제 없으면 null</summary>
    public static string CheckDest(string dest)
    {
        if (string.IsNullOrWhiteSpace(dest)) return "옮길 곳 폴더를 정해 주세요.";
        string full;
        try { full = Path.GetFullPath(dest.Trim().Trim('"')); } catch { return "옮길 곳 경로가 올바르지 않습니다."; }
        if (!Path.IsPathRooted(full) || full.StartsWith(@"\\")) return "옮길 곳은 이 PC 의 드라이브(예: D:\\옮긴폴더)여야 합니다.";
        if (OnSystemDrive(full)) return "옮길 곳이 C 드라이브입니다. D: 같은 다른 드라이브의 폴더를 고르세요.";
        try
        {
            var d = new DriveInfo(Path.GetPathRoot(full)!);
            if (!d.IsReady) return $"{d.Name} 드라이브를 쓸 수 없습니다.";
            if (d.DriveType != DriveType.Fixed) return $"{d.Name} 는 외장·이동식 드라이브입니다. 빼면 파일을 못 쓰므로 PC 안의 드라이브를 고르세요.";
            Directory.CreateDirectory(full);
            var test = Path.Combine(full, ".pccare_write_test");
            File.WriteAllText(test, ""); File.Delete(test);
        }
        catch (Exception ex) { return "그 폴더에 쓸 수 없습니다: " + ex.Message; }
        return null;
    }

    public static long HiberSize()
    {
        try { var f = new FileInfo(Path.Combine(SysInfo.SystemDrive, "hiberfil.sys")); return f.Exists ? f.Length : 0; }
        catch { return 0; }
    }
}
