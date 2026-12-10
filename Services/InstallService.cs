using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 이 PC 에 설치 / 제거.
/// 사용자 폴더(%LOCALAPPDATA%\Programs\PcCare)에 설치하므로 관리자 권한 없이 자동 업데이트됩니다.
/// </summary>
public sealed class InstallService
{
    readonly AppHost H;
    public InstallService(AppHost h) => H = h;

    static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "PC Care.lnk");
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PC Care.lnk");

    /// <summary>설치할지 물어볼 상황인지: 설치 위치가 아니고, 휴대용도 아니고, 아직 안 물어봄</summary>
    public bool ShouldOffer => !AppInfo.IsInstalled && !AppInfo.Portable && !H.S.InstallAsked;

    static async Task MakeShortcut(string link, string target)
    {
        string Esc(string s) => s.Replace("'", "''");
        await Shell.PowerShell(
            $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{Esc(link)}'); $s.TargetPath='{Esc(target)}'; " +
            $"$s.WorkingDirectory='{Esc(Path.GetDirectoryName(target))}'; $s.Description='PC Care - Made By J'; $s.Save()", 20000);
    }

    /// <summary>설치하고 설치된 exe 로 다시 시작. 성공하면 true (이 프로그램은 곧 종료)</summary>
    public async Task<string> InstallAsync(bool desktopShortcut)
    {
        try
        {
            Directory.CreateDirectory(AppInfo.InstallDir);
            var dest = Path.Combine(AppInfo.InstallDir, "PcCare.exe");
            File.Copy(AppInfo.ExePath, dest, true);
            var dist = Path.Combine(AppInfo.ExeDir, AppInfo.DistFileName);
            if (File.Exists(dist)) File.Copy(dist, Path.Combine(AppInfo.InstallDir, AppInfo.DistFileName), true);
            await MakeShortcut(StartMenuLink, dest);
            if (desktopShortcut) await MakeShortcut(DesktopLink, dest);
            H.S.InstallAsked = true;
            H.Save();
            Log.Act("이 PC 에 설치: " + dest);
            Process.Start(new ProcessStartInfo(dest, "--restart --installed") { UseShellExecute = false });
            H.Ui?.Post(_ => H.Exit(), null);
            return "설치했습니다. 설치된 PC Care 로 다시 시작합니다.";
        }
        catch (Exception ex) { Log.Error("설치", ex); return "설치 실패: " + ex.Message; }
    }

    /// <summary>제거: 자동 실행·바로가기 삭제, (선택) Windows 설정 원래대로, 설치 폴더 삭제</summary>
    public async Task<string> UninstallAsync(bool undoTweaks, bool removeSettings)
    {
        try
        {
            await H.AutoStart.DisableAsync();
            if (undoTweaks) H.Tweaks.UndoAll();
            foreach (var l in new[] { StartMenuLink, DesktopLink }) try { if (File.Exists(l)) File.Delete(l); } catch { }
            // 이 exe 를 임시 폴더로 복사해서, 그 복사본이 이 프로그램이 꺼진 뒤 폴더를 지움 (배치 파일 안 씀)
            var helper = Path.Combine(Path.GetTempPath(), "PcCare_cleanup.exe");
            File.Copy(AppInfo.ExePath, helper, true);
            var dirs = new List<string>();
            if (AppInfo.IsInstalled) dirs.Add(AppInfo.InstallDir);
            if (removeSettings && !AppInfo.Portable) dirs.Add(AppInfo.DataDir);
            var args = $"--cleanup {Environment.ProcessId} " + string.Join(" ", dirs.Select(d => $"\"{d}\""));
            Process.Start(new ProcessStartInfo(helper, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
            Log.Act("PC Care 제거");
            H.Ui?.Post(_ => H.Exit(), null);
            return "제거합니다. 잠시 후 프로그램이 닫힙니다.";
        }
        catch (Exception ex) { Log.Error("제거", ex); return "제거 실패: " + ex.Message; }
    }
}
