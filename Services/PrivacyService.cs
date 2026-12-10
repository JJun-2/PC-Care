using Microsoft.Win32;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>브라우저 하나 (크롬 계열 또는 파이어폭스)</summary>
public sealed class BrowserInfo
{
    public string Name = "", Process = "", Root = "";
    public bool Firefox;
    public List<string> Profiles = new();
    public bool Running => System.Diagnostics.Process.GetProcessesByName(Process).Length > 0;
}

/// <summary>
/// 개인정보 정리: 브라우저 방문 기록·쿠키 지우기 (브라우저가 꺼져 있어야 함).
/// Windows 쪽 개인정보 설정(광고 ID·활동 기록·진단 데이터 등)은 '설정 점검'의 '개인정보' 항목으로 들어 있음 (되돌리기 가능)
/// </summary>
public static class PrivacyService
{
    public static List<BrowserInfo> Browsers()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var r = new List<BrowserInfo>();
        void Chromium(string name, string proc, string root)
        {
            if (!Directory.Exists(root)) return;
            var b = new BrowserInfo { Name = name, Process = proc, Root = root };
            foreach (var d in Directory.GetDirectories(root))
            {
                var n = Path.GetFileName(d);
                if ((n == "Default" || n.StartsWith("Profile ")) && (File.Exists(Path.Combine(d, "History")) || Directory.Exists(Path.Combine(d, "Network")))) b.Profiles.Add(d);
            }
            if (b.Profiles.Count > 0) r.Add(b);
        }
        Chromium("크롬", "chrome", Path.Combine(local, @"Google\Chrome\User Data"));
        Chromium("엣지", "msedge", Path.Combine(local, @"Microsoft\Edge\User Data"));
        Chromium("네이버 웨일", "whale", Path.Combine(local, @"Naver\Naver Whale\User Data"));
        var ff = Path.Combine(roaming, @"Mozilla\Firefox\Profiles");
        if (Directory.Exists(ff))
        {
            var b = new BrowserInfo { Name = "파이어폭스", Process = "firefox", Root = ff, Firefox = true };
            b.Profiles.AddRange(Directory.GetDirectories(ff).Where(d => File.Exists(Path.Combine(d, "places.sqlite")) || File.Exists(Path.Combine(d, "cookies.sqlite"))));
            if (b.Profiles.Count > 0) r.Add(b);
        }
        return r;
    }

    /// <summary>
    /// 지우기. history: 방문 기록(파이어폭스는 즐겨찾기와 한 파일이라 방문 기록은 건드리지 않음), cookies: 쿠키 (모든 사이트에서 로그아웃됨)
    /// </summary>
    public static string Clean(BrowserInfo b, bool history, bool cookies)
    {
        if (b.Running) return $"{b.Name} 이(가) 켜져 있어 지우지 못했습니다. 브라우저를 모두 닫고 다시 누르세요.";
        int files = 0; long bytes = 0; var fail = 0;
        void Del(string p)
        {
            if (!File.Exists(p)) return;
            try { bytes += new FileInfo(p).Length; File.Delete(p); files++; } catch { fail++; }
        }
        foreach (var prof in b.Profiles)
        {
            if (b.Firefox)
            {
                if (cookies) { Del(Path.Combine(prof, "cookies.sqlite")); Del(Path.Combine(prof, "cookies.sqlite-wal")); Del(Path.Combine(prof, "cookies.sqlite-shm")); }
                continue;
            }
            if (history)
                foreach (var f in new[] { "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal", "Shortcuts", "Shortcuts-journal" })
                    Del(Path.Combine(prof, f));
            if (cookies)
                foreach (var f in new[] { @"Network\Cookies", @"Network\Cookies-journal", "Cookies", "Cookies-journal" })
                    Del(Path.Combine(prof, f));
        }
        Log.Act($"{b.Name} 정리: 방문 기록 {history} · 쿠키 {cookies} · 파일 {files}개");
        var what = string.Join("·", new[] { history && !b.Firefox ? "방문 기록" : null, cookies ? "쿠키" : null }.Where(x => x != null));
        if (what.Length == 0) return $"{b.Name}: 파이어폭스 방문 기록은 즐겨찾기와 같은 파일이라 지우지 않습니다. 파이어폭스 설정 → 개인 정보에서 지우세요.";
        return $"{b.Name}: {what} 지움 (파일 {files}개, {bytes / 1048576.0:0.0}MB)" + (fail > 0 ? $" · 못 지운 파일 {fail}개" : "");
    }

    /// <summary>브라우저 닫기 (창을 먼저 닫아 보고, 3초 뒤에도 남아 있으면 끝냄)</summary>
    public static async Task CloseAsync(BrowserInfo b)
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(b.Process)) using (p) { try { p.CloseMainWindow(); } catch { } }
        await Task.Delay(3000);
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(b.Process)) using (p) { try { p.Kill(); } catch { } }
        await Task.Delay(800);
    }
}

/// <summary>지운 프로그램이 남긴 것: 폴더 · 고장 난 시작 항목 · 고장 난 예약 작업</summary>
public sealed class Leftover
{
    public string Kind = "";      // folder | run | task
    public string Name = "", Path = "", Detail = "";
    public long Bytes;
    public DateTime Changed;
    public RegistryHive Hive; public string RegKey = "", RegValue = "";
    public string TaskName = "";
}

public static class LeftoverService
{
    // 프로그램 이름과 안 맞아도 지우면 안 되는 폴더 (Windows·드라이버·공용)
    static readonly string[] Safe =
    {
        "microsoft", "windows", "common files", "package cache", "packages", "temp", "tmp", "internet explorer", "windowsapps", "modifiableWindowsApps",
        "nvidia", "intel", "amd", "ati", "realtek", "dell", "hp", "lenovo", "asus", "samsung", "lg", "msi", "gigabyte", "acer", "dolby", "waves", "conexant", "synaptics", "elan",
        "comms", "connecteddevicesplatform", "crashdumps", "d3dscache", "peerdistrepub", "programs", "publishers", "virtualstore", "history", "fontcache", "cef",
        "pccare", "pc care", "ssh", "regid.1991-06.com.microsoft", "uninstall information", "reference assemblies", "msbuild", "dotnet", "nuget", "pip", "npm", "npm-cache",
        "application data", "desktop", "documents", "start menu", "templates", "ssl", "usoshared", "usoprivate", "softwaredistribution", "regid", "oem", "drivers",
        "google", "mozilla", "naver", "kakao", "adobe", "java", "oracle", "apple", "zoom", "unity", "epic games", "steam", "riot games", "blizzard entertainment",
        "packagemanagement", "windowspowershell", "powershell", "ahnlab", "ESTsoft", "inca internet", "nprotect", "wizvera", "raonsecure", "interezen", "iniline", "dreamsecurity", "veraport", "touchen", "ipinside", "anysign"
    };

    static string Norm(string s) => new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>설치된 프로그램 이름·회사 낱말 (3글자 이상)</summary>
    static HashSet<string> Words(IEnumerable<InstalledApp> apps)
    {
        var w = new HashSet<string>();
        foreach (var a in apps)
        {
            foreach (var part in (a.Name + " " + a.Publisher).Split(new[] { ' ', '-', '_', '.', '(', ')', ',' }, StringSplitOptions.RemoveEmptyEntries))
            { var n = Norm(part); if (n.Length >= 3 && !n.All(char.IsDigit)) w.Add(n); }
            var full = Norm(a.Name); if (full.Length >= 3) w.Add(full);
        }
        return w;
    }

    public static async Task<List<Leftover>> ScanAsync(AppsService apps, Action<string> progress)
    {
        progress?.Invoke("설치된 프로그램 목록 읽는 중…");
        var installed = await apps.ScanAsync();
        var words = Words(installed);
        var locs = installed.Select(a => (a.InstallLocation ?? "").Trim().TrimEnd('\\')).Where(l => l.Length > 3).ToList();
        var running = new List<string>();
        foreach (var p in System.Diagnostics.Process.GetProcesses()) using (p) { try { var f = p.MainModule?.FileName; if (f != null) running.Add(f); } catch { } }
        return await Task.Run(() =>
        {
            var r = new List<Leftover>();
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var roots = new[] { pf, pf86, pd, local, Path.Combine(local, "Programs"), roam }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                progress?.Invoke($"폴더 살피는 중: {root}");
                string[] dirs; try { dirs = Directory.GetDirectories(root); } catch { continue; }
                foreach (var d in dirs)
                {
                    var name = Path.GetFileName(d);
                    var n = Norm(name);
                    if (n.Length < 3 || name.StartsWith(".") || name.StartsWith("{")) continue;
                    if (Safe.Any(s => n.StartsWith(Norm(s)))) continue;
                    if (words.Contains(n) || words.Any(w => w.Length >= 4 && (n.Contains(w) || w.Contains(n)))) continue; // 설치된 프로그램 것
                    if (locs.Any(l => l.StartsWith(d, StringComparison.OrdinalIgnoreCase) || d.StartsWith(l, StringComparison.OrdinalIgnoreCase))) continue;
                    if (running.Any(f => f.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase))) continue; // 지금 쓰는 중
                    DateTime changed; try { changed = LatestWrite(d); } catch { continue; }
                    if (changed > DateTime.Now.AddDays(-60)) continue; // 최근에 쓴 폴더는 쓰는 중일 수 있음
                    long size = SizeOf(d, 20000);
                    if (size < 1_000_000) continue;
                    r.Add(new Leftover { Kind = "folder", Name = name, Path = d, Bytes = size, Changed = changed, Detail = root.Equals(roam, StringComparison.OrdinalIgnoreCase) || root.StartsWith(local, StringComparison.OrdinalIgnoreCase) ? "설정·자료 폴더" : "프로그램 폴더" });
                }
            }
            progress?.Invoke("고장 난 시작 항목 찾는 중…");
            foreach (var (hive, key) in new[] { (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run"), (RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run"), (RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run") })
            {
                try
                {
                    using var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using var k = bk.OpenSubKey(key);
                    if (k == null) continue;
                    foreach (var v in k.GetValueNames())
                    {
                        var cmd = k.GetValue(v)?.ToString() ?? "";
                        var exe = ExeOf(cmd);
                        if (exe == null || File.Exists(exe)) continue;
                        r.Add(new Leftover { Kind = "run", Name = v, Path = exe, Detail = (hive == RegistryHive.CurrentUser ? "이 사용자" : "모든 사용자(관리자)") + " · 실행 파일 없음", Hive = hive, RegKey = key, RegValue = v });
                    }
                }
                catch { }
            }
            return r;
        }).ContinueWith(async t =>
        {
            var r = t.Result;
            progress?.Invoke("고장 난 예약 작업 찾는 중…");
            try
            {
                var csv = await Shell.Capture("schtasks.exe", "/query /fo csv /v", 60000);
                foreach (var line in csv.Split('\n').Skip(1))
                {
                    var c = SplitCsv(line);
                    if (c.Count < 9) continue;
                    var task = c[1]; var run = c[8];
                    if (task.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) || !task.StartsWith("\\") || r.Any(x => x.Kind == "task" && x.TaskName == task)) continue;
                    var exe = ExeOf(run);
                    if (exe == null || File.Exists(exe)) continue;
                    r.Add(new Leftover { Kind = "task", Name = task.TrimStart('\\'), TaskName = task, Path = exe, Detail = "예약 작업 · 실행 파일 없음" });
                }
            }
            catch { }
            return r;
        }).Unwrap();
    }

    static DateTime LatestWrite(string dir)
    {
        var t = Directory.GetLastWriteTime(dir);
        int n = 0;
        foreach (var f in Directory.EnumerateFileSystemEntries(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            if (++n > 3000) break;
            try { var w = File.GetLastWriteTime(f); if (w > t) t = w; } catch { }
        }
        return t;
    }

    static long SizeOf(string dir, int maxFiles)
    {
        long s = 0; int n = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (++n > maxFiles) break;
                try { s += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }
        return s;
    }

    /// <summary>명령줄에서 실행 파일 경로 ("C:\a b\x.exe" -arg / C:\x.exe /min / rundll32 은 제외)</summary>
    public static string ExeOf(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables((cmd ?? "").Trim());
        if (cmd.Length == 0) return null;
        string exe;
        if (cmd.StartsWith("\"")) { int e = cmd.IndexOf('"', 1); if (e < 0) return null; exe = cmd[1..e]; }
        else
        {
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            exe = i > 0 ? cmd[..(i + 4)] : cmd.Split(' ')[0];
        }
        var fn = System.IO.Path.GetFileName(exe).ToLowerInvariant();
        if (fn is "rundll32.exe" or "cmd.exe" or "powershell.exe" or "wscript.exe" or "cscript.exe" or "mshta.exe" or "explorer.exe") return null; // 다른 파일을 여는 명령은 판단하지 않음
        if (!System.IO.Path.IsPathRooted(exe)) return null; // PATH 에서 찾는 이름
        return exe;
    }

    static List<string> SplitCsv(string line)
    {
        var r = new List<string>(); var sb = new StringBuilder(); bool q = false;
        foreach (var ch in line.TrimEnd('\r'))
        {
            if (ch == '"') q = !q;
            else if (ch == ',' && !q) { r.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        r.Add(sb.ToString());
        return r;
    }

    /// <summary>지우기: 폴더는 휴지통으로 (되돌릴 수 있게), 시작 항목·예약 작업은 등록만 지움</summary>
    public static async Task<string> RemoveAsync(List<Leftover> items)
    {
        int ok = 0; var fails = new List<string>();
        foreach (var x in items)
        {
            try
            {
                switch (x.Kind)
                {
                    case "folder":
                        await Task.Run(() => Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(x.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin));
                        break;
                    case "run":
                        using (var bk = RegistryKey.OpenBaseKey(x.Hive, RegistryView.Registry64))
                        using (var k = bk.OpenSubKey(x.RegKey, true)) k?.DeleteValue(x.RegValue, false);
                        break;
                    case "task":
                        var code = await Shell.Run("schtasks.exe", $"/delete /tn \"{x.TaskName}\" /f");
                        if (code != 0) throw new Exception("관리자 권한이 필요할 수 있습니다");
                        break;
                }
                ok++;
                Log.Act($"찌꺼기 지움 ({x.Kind}): {x.Name} {x.Path}");
            }
            catch (Exception ex) { fails.Add($"{x.Name}: {(ex is UnauthorizedAccessException ? "관리자 권한이 필요합니다" : ex.Message)}"); }
        }
        return $"{ok}개 지웠습니다 (폴더는 휴지통으로 — 잘못 지웠으면 휴지통에서 되살리세요)" + (fails.Count > 0 ? $"\n⚠ 못 지운 것 {fails.Count}개: " + string.Join(" / ", fails.Take(4)) : "");
    }
}
