namespace PcCare.Core;

/// <summary>외부 명령 실행, 파일/웹 열기, 관리자 권한 재실행</summary>
public static class Shell
{
    static Shell()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
    }

    static Encoding Oem
    {
        get { try { return Encoding.GetEncoding((int)Native.GetOEMCP()); } catch { return Encoding.UTF8; } }
    }

    /// <summary>명령을 실행하고 출력 줄을 콜백으로 전달. 종료 코드 반환</summary>
    public static async Task<int> Run(string file, string args, Action<string> output = null,
        CancellationToken ct = default, Encoding enc = null)
    {
        var psi = new ProcessStartInfo(file, args ?? "")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = enc ?? Oem,
            StandardErrorEncoding = enc ?? Oem,
            WorkingDirectory = Environment.SystemDirectory
        };
        try
        {
            using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            void Line(string s)
            {
                if (s == null) return;
                s = s.Replace("\0", "").TrimEnd();
                if (s.Length > 0) output?.Invoke(s);
            }
            p.OutputDataReceived += (_, e) => Line(e.Data);
            p.ErrorDataReceived += (_, e) => Line(e.Data);
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            using (ct.Register(() => { try { p.Kill(true); } catch { } }))
                await p.WaitForExitAsync(CancellationToken.None);
            return p.ExitCode;
        }
        catch (Exception ex)
        {
            output?.Invoke("실행 실패: " + ex.Message);
            return -1;
        }
    }

    /// <summary>명령 출력 전체를 문자열로</summary>
    public static async Task<string> Capture(string file, string args, int timeoutMs = 30000)
    {
        var sb = new StringBuilder();
        using var cts = new CancellationTokenSource(timeoutMs);
        await Run(file, args, l => sb.AppendLine(l), cts.Token);
        return sb.ToString();
    }

    /// <summary>PowerShell 실행 (UTF-8 출력)</summary>
    public static async Task<string> PowerShell(string script, int timeoutMs = 60000, Action<string> output = null)
    {
        var full = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $ProgressPreference='SilentlyContinue'; " + script;
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var sb = new StringBuilder();
        using var cts = new CancellationTokenSource(timeoutMs);
        await Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64,
            l => { sb.AppendLine(l); output?.Invoke(l); }, cts.Token, Encoding.UTF8);
        return sb.ToString().Trim();
    }

    public static bool Open(string target, string args = null, string workDir = null)
    {
        try
        {
            // 관리자로 실행 중이면 웹 주소·설정 화면이 조용히 안 열리는 경우가 있음 → 탐색기를 통해 보통 권한으로 엶
            if (SysInfo.IsAdmin && args == null && System.Text.RegularExpressions.Regex.IsMatch(target, @"^(https?|ms-settings|windowsdefender):", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + target + "\"") { UseShellExecute = false });
                return true;
            }
            var psi = new ProcessStartInfo(target) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(args)) psi.Arguments = args;
            if (!string.IsNullOrWhiteSpace(workDir) && Directory.Exists(workDir)) psi.WorkingDirectory = workDir;
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"열기 실패 {target}: {ex.Message}");
            return false;
        }
    }

    public static void OpenFolder(string path)
    {
        if (File.Exists(path)) Open("explorer.exe", $"/select,\"{path}\"");
        else if (Directory.Exists(path)) Open("explorer.exe", $"\"{path}\"");
    }

    /// <summary>관리자 권한으로 다시 실행. 사용자가 취소하면 false</summary>
    public static bool RelaunchAsAdmin(string extraArgs = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppInfo.ExePath, ("--restart " + extraArgs).Trim())
            {
                UseShellExecute = true,
                Verb = "runas"
            });
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
        catch (Exception ex) { Log.Error("관리자 재실행", ex); return false; }
    }

    public static void RelaunchSelf(string extraArgs = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppInfo.ExePath, ("--restart " + extraArgs).Trim()) { UseShellExecute = false });
        }
        catch (Exception ex) { Log.Error("재시작", ex); }
    }
}
