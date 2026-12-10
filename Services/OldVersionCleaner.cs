using System.Text.RegularExpressions;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 업데이트 뒤 예전 버전 파일 정리 (휴지통으로 보냄 → 필요하면 되살릴 수 있음).
/// 대상: 업데이트에 쓴 파일이 있던 폴더·다운로드·바탕화면의
///       PcCare_v1.6.1_전체.zip, PcCare_v1.6.1_전체 (압축 푼 폴더) 처럼 지금보다 낮은 버전 이름
///       + 교체 전 백업 PcCare.exe.bak
/// 지금 실행 중인 프로그램이 들어 있는 폴더, 사본 폴더, 설치 폴더는 이름이 예전 버전이어도 건드리지 않음.
/// </summary>
public static class OldVersionCleaner
{
    static readonly Regex NameRx = new(@"^PcCare_v(\d+\.\d+\.\d+)(_[^\\/]*)?(\.zip)?$", RegexOptions.IgnoreCase);

    static bool Inside(string path, string folder) =>
        !string.IsNullOrEmpty(folder) &&
        (path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    public static List<string> Run(AppSettings s)
    {
        var removed = new List<string>();
        var exe = Path.GetFullPath(AppInfo.ExePath);
        var protect = new[] { Path.GetDirectoryName(exe), s.PubMirrorFolder, AppInfo.InstallDir, AppInfo.DataDir }
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.GetFullPath(p).TrimEnd('\\')).ToList();

        var places = new List<string> { s.LastUpdateSourceDir };
        try { places.Add(MoveService.PathOf(MoveService.Known.First(k => k.Id == "downloads"))); } catch { }
        places.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

        foreach (var dir in places.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); } catch { continue; }
            foreach (var e in entries)
            {
                var name = Path.GetFileName(e);
                var m = NameRx.Match(name);
                if (!m.Success || !Version.TryParse(m.Groups[1].Value, out var v) || v >= AppInfo.Ver) continue;
                var full = Path.GetFullPath(e).TrimEnd('\\');
                // 지금 쓰는 프로그램·사본·설치 폴더가 이 안에 있거나, 이 폴더가 그 안에 있으면 건드리지 않음
                if (protect.Any(p => Inside(p, full) || Inside(full, p))) continue;
                if (Native.SendToRecycleBin(full)) { removed.Add(name); Log.Info("예전 버전 정리(휴지통): " + full); }
            }
        }

        // 교체 전 백업 exe
        foreach (var bak in new[] { exe + ".bak" })
        {
            try { if (File.Exists(bak)) { File.Delete(bak); removed.Add(Path.GetFileName(bak)); } } catch { }
        }
        if (removed.Count > 0) Log.Act($"예전 버전 파일 {removed.Count}개 정리 (휴지통)");
        return removed;
    }
}
