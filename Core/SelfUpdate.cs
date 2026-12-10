namespace PcCare.Core;

/// <summary>
/// 업데이트·제거를 배치(.cmd) 파일 없이 처리.
/// 배치 파일은 한글 경로(예: D:\PcCare_v1.5.2_전체)를 잘못 읽어서 교체가 실패하는 문제가 있었음.
/// 이제 새 exe 가 직접: 옛 프로그램이 꺼지길 기다림 → 자기 자신을 덮어씀 → 다시 실행.
///   PcCare.exe --apply-update "대상 exe 경로" 옛프로그램PID
///   PcCare.exe --cleanup 옛프로그램PID "지울 폴더1" ["지울 폴더2"]
/// </summary>
public static class SelfUpdate
{
    static void Note(string msg)
    {
        try { File.AppendAllText(Path.Combine(AppInfo.LogDir, DateTime.Now.ToString("yyyy-MM-dd") + ".log"), $"{DateTime.Now:HH:mm:ss} [UPDATE] {msg}{Environment.NewLine}", Encoding.UTF8); } catch { }
    }

    static void WaitExit(int pid, int seconds = 40)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (!p.WaitForExit(seconds * 1000)) { Note($"옛 프로그램(PID {pid})이 {seconds}초 안에 안 꺼져서 강제 종료"); try { p.Kill(); p.WaitForExit(5000); } catch { } }
        }
        catch (ArgumentException) { } // 이미 꺼짐
    }

    /// <summary>새 exe(지금 실행 중인 이 파일)를 target 위치에 덮어쓰고 실행</summary>
    public static int Apply(string target, int pid)
    {
        string self = Environment.ProcessPath;
        Note($"업데이트 적용 시작: {self} → {target}");
        WaitExit(pid);
        string bak = target + ".bak";
        Exception last = null;
        for (int i = 0; i < 20; i++)
        {
            try
            {
                if (File.Exists(target)) File.Copy(target, bak, true);
                File.Copy(self, target, true);
                Note("교체 성공");
                Process.Start(new ProcessStartInfo(target, "--updated") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target) });
                return 0;
            }
            catch (Exception ex) { last = ex; Thread.Sleep(500); } // 백신 검사 등으로 잠깐 잠겨 있을 수 있음
        }
        Note("교체 실패: " + last);
        MessageBox.Show($"PC Care 업데이트를 적용하지 못했습니다.\n\n{last?.Message}\n\n대상: {target}\n\n원래 버전으로 다시 켭니다. 계속 안 되면 프로그램을 종료한 뒤 새 PcCare.exe 를 직접 덮어써 주세요.",
            "PC Care 업데이트", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        try { if (File.Exists(target)) Process.Start(new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target) }); } catch { }
        return 1;
    }

    /// <summary>제거: 옛 프로그램이 꺼진 뒤 폴더들 삭제</summary>
    public static int Cleanup(int pid, string[] dirs)
    {
        WaitExit(pid);
        Thread.Sleep(800);
        foreach (var d in dirs)
        {
            for (int i = 0; i < 10; i++)
            {
                try { if (Directory.Exists(d)) Directory.Delete(d, true); break; }
                catch { Thread.Sleep(500); }
            }
        }
        return 0;
    }
}
