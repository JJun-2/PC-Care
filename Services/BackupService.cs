using System.IO.Compression;
using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

public sealed class BackupManifest
{
    public DateTime Created { get; set; }
    public string AppVersion { get; set; }
    public string Computer { get; set; }
    public List<BackupRoot> Roots { get; set; } = new();
}

public sealed class BackupRoot
{
    public string Name { get; set; }
    public string Path { get; set; }
}

/// <summary>폴더 압축 백업 / 복원 / 시스템 복원 지점</summary>
public sealed class BackupService
{
    readonly AppHost H;
    public bool Running { get; private set; }
    public BackupService(AppHost h) => H = h;

    const string Prefix = "PcCare_Backup_";
    const string ManifestName = "_PcCare/manifest.json";

    public IEnumerable<FileInfo> History()
    {
        try
        {
            var dir = H.S.Backup.Target;
            if (!Directory.Exists(dir)) return Array.Empty<FileInfo>();
            return new DirectoryInfo(dir).GetFiles(Prefix + "*.zip").OrderByDescending(f => f.CreationTime).ToArray();
        }
        catch { return Array.Empty<FileInfo>(); }
    }

    public Task<string> RunAsync(IProgress<(int pct, string msg)> progress = null, CancellationToken ct = default) => Task.Run(() =>
    {
        if (Running) return "이미 백업 중입니다";
        var cfg = H.S.Backup;
        if (cfg.Sources.Count == 0) return "백업할 폴더가 없습니다";
        if (string.IsNullOrWhiteSpace(cfg.Target)) return "백업 저장 위치를 정해주세요";
        Running = true; H.RaiseStatus();
        string zipPath = null;
        try
        {
            Directory.CreateDirectory(cfg.Target);
            string targetFull = Path.GetFullPath(cfg.Target).TrimEnd('\\') + "\\";
            var exclude = new HashSet<string>(cfg.ExcludeExtensions, StringComparer.OrdinalIgnoreCase);
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

            // 1) 파일 목록
            progress?.Report((0, "파일 목록 만드는 중..."));
            var manifest = new BackupManifest { Created = DateTime.Now, AppVersion = AppInfo.Version, Computer = Environment.MachineName };
            var files = new List<(string full, string entry, long size)>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in cfg.Sources.Where(Directory.Exists))
            {
                var name = new DirectoryInfo(src).Name.Replace(":", "");
                if (string.IsNullOrEmpty(name)) name = "Drive";
                var unique = name; int i = 2;
                while (!usedNames.Add(unique)) unique = $"{name}_{i++}";
                manifest.Roots.Add(new BackupRoot { Name = unique, Path = src });
                foreach (var f in new DirectoryInfo(src).EnumerateFiles("*", opts))
                {
                    ct.ThrowIfCancellationRequested();
                    if (f.FullName.StartsWith(targetFull, StringComparison.OrdinalIgnoreCase)) continue;
                    if (exclude.Contains(f.Extension)) continue;
                    var rel = Path.GetRelativePath(src, f.FullName).Replace('\\', '/');
                    files.Add((f.FullName, unique + "/" + rel, f.Length));
                }
            }
            long total = Math.Max(1, files.Sum(f => f.size));

            // 2) 압축
            zipPath = Path.Combine(cfg.Target, $"{Prefix}{DateTime.Now:yyyyMMdd_HHmmss}.zip");
            long done = 0; int skipped = 0, count = 0;
            using (var fs = new FileStream(zipPath, FileMode.CreateNew))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var (full, entry, size) in files)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        using var input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var e = zip.CreateEntry(entry, CompressionLevel.Fastest);
                        e.LastWriteTime = File.GetLastWriteTime(full);
                        using var output = e.Open();
                        input.CopyTo(output);
                        count++;
                    }
                    catch { skipped++; }
                    done += size;
                    if (count % 25 == 0) { int pc = (int)(done * 100 / total); progress?.Report((pc, $"{count:N0}/{files.Count:N0} 파일 압축 중...")); H.SetProgress(pc, $"{count:N0}/{files.Count:N0} 파일"); }
                }
                if (cfg.IncludeAppSettings && File.Exists(SettingsStore.FilePath))
                    zip.CreateEntryFromFile(SettingsStore.FilePath, "_PcCare/settings.json");
                var me = zip.CreateEntry(ManifestName);
                using (var w = new StreamWriter(me.Open(), Encoding.UTF8))
                    w.Write(JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            }

            // 3) 오래된 백업 정리
            foreach (var old in History().Skip(Math.Max(1, cfg.KeepCount)))
                try { old.Delete(); } catch { }

            cfg.LastBackup = DateTime.Now;
            cfg.LastResult = $"{count:N0}개 파일, {SysInfo.Size(new FileInfo(zipPath).Length)}" + (skipped > 0 ? $" (사용 중이라 건너뛴 파일 {skipped}개)" : "");
            H.Save();
            progress?.Report((100, "백업 완료"));
            Log.Act("백업 완료: " + cfg.LastResult);
            return "백업 완료: " + cfg.LastResult;
        }
        catch (OperationCanceledException)
        {
            try { if (zipPath != null) File.Delete(zipPath); } catch { }
            return "백업을 취소했습니다";
        }
        catch (Exception ex)
        {
            Log.Error("백업", ex);
            try { if (zipPath != null) File.Delete(zipPath); } catch { }
            H.S.Backup.LastResult = "실패: " + ex.Message; H.Save();
            return "백업 실패: " + ex.Message;
        }
        finally { Running = false; H.RaiseStatus(); }
    }, ct);

    public static BackupManifest ReadManifest(string zip)
    {
        try
        {
            using var z = ZipFile.OpenRead(zip);
            var e = z.GetEntry(ManifestName);
            if (e == null) return null;
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            return JsonSerializer.Deserialize<BackupManifest>(r.ReadToEnd());
        }
        catch { return null; }
    }

    /// <summary>복원. destFolder 가 null 이면 원래 위치로</summary>
    public Task<string> RestoreAsync(string zip, string destFolder, bool overwrite, IProgress<(int, string)> progress = null) => Task.Run(() =>
    {
        try
        {
            var manifest = ReadManifest(zip);
            var map = manifest?.Roots.ToDictionary(r => r.Name, r => r.Path, StringComparer.OrdinalIgnoreCase)
                      ?? new Dictionary<string, string>();
            using var z = ZipFile.OpenRead(zip);
            var entries = z.Entries.Where(e => !e.FullName.StartsWith("_PcCare/") && !string.IsNullOrEmpty(e.Name)).ToList();
            int done = 0, written = 0, skipped = 0;
            foreach (var e in entries)
            {
                var parts = e.FullName.Split('/', 2);
                if (parts.Length < 2) continue;
                string baseDir = destFolder != null
                    ? Path.Combine(destFolder, parts[0])
                    : (map.TryGetValue(parts[0], out var orig) ? orig : Path.Combine(H.S.Backup.Target, "복원", parts[0]));
                var dest = Path.GetFullPath(Path.Combine(baseDir, parts[1].Replace('/', '\\')));
                if (!dest.StartsWith(Path.GetFullPath(baseDir), StringComparison.OrdinalIgnoreCase)) continue; // 경로 조작 방지
                if (File.Exists(dest) && !overwrite) { skipped++; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                try { e.ExtractToFile(dest, true); written++; } catch { skipped++; }
                if (++done % 25 == 0) { int pc = done * 100 / Math.Max(1, entries.Count); progress?.Report((pc, $"{done}/{entries.Count} 복원 중...")); H.SetProgress(pc, $"{done}/{entries.Count} 파일"); }
            }
            Log.Act($"복원 완료: {written}개 파일 ({Path.GetFileName(zip)})");
            return $"복원 완료: {written}개 파일" + (skipped > 0 ? $", 이미 있거나 실패해서 건너뛴 파일 {skipped}개" : "");
        }
        catch (Exception ex) { Log.Error("복원", ex); return "복원 실패: " + ex.Message; }
    });

    public static async Task<string> CreateRestorePointAsync()
    {
        if (!SysInfo.IsAdmin) return "시스템 복원 지점은 관리자 권한이 필요합니다";
        var drive = SysInfo.SystemDrive;
        var o = await Shell.PowerShell(
            $"Enable-ComputerRestore -Drive '{drive}' -ErrorAction SilentlyContinue; " +
            "Checkpoint-Computer -Description 'PC Care 복원 지점' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop; 'OK'", 180000);
        Log.Act("시스템 복원 지점: " + (o.Contains("OK") ? "생성" : o));
        if (o.Contains("OK")) return "시스템 복원 지점을 만들었습니다";
        if (o.Contains("1440") || o.Contains("24")) return "Windows는 하루에 한 번만 복원 지점을 만들 수 있습니다 (이미 최근에 만듦)";
        return "복원 지점 만들기 실패: " + o;
    }
}
