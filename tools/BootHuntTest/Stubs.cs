// 가짜 Windows 환경: BootHunt.cs 실제 코드를 그대로 붙여서 돌려 보기 위한 최소 대역
namespace System.Windows.Forms { public class Timer : IDisposable { public int Interval; public event EventHandler Tick; public void Start(){} public void Stop(){} public void Dispose(){} } }
namespace PcCare.Core {
  public static class SysInfo { public static bool IsAdmin = true; }
  public static class AppInfo { public static string DataDir => Environment.GetEnvironmentVariable("HUNT_DATA"); }
  public static class Log { public static void Act(string s){} public static void Warn(string s){} public static void Error(string s, Exception e = null){} }
  public sealed class AppSettings { public bool AutoStart, AutoStartElevated; }
  public sealed class AppHost { public AppSettings S = new(); public void Save(){} public PcCare.Services.AutoStartService AutoStart = new(); public PcCare.Services.StartupService Startup = new(); public List<string> Notices = new();
    public void Notify(string t, string m, bool warn = false, string page = null, bool force = false) { Notices.Add(t); } }
}
namespace PcCare.Services {
  public sealed class AutoStartService { public int Enabled; public Task<bool> TaskExistsAsync() => Task.FromResult(Enabled > 0); public Task<string> EnableAsync(bool e) { Enabled++; return Task.FromResult("ok"); } }
  public sealed record ProgInfo(string Role, int Risk, string RiskWhy, string Verdict, string VerdictWhy);
  public static class ProgramKb { public static ProgInfo Of(string n, string c = "", string p = "") => new("", 1, "", "check", ""); }
  public sealed class StartupEntry { public string Name, Command, Location; public bool Enabled, Admin; }
  public sealed class StartupService {
    public List<StartupEntry> Entries = new(); public HashSet<string> FailEnable = new();
    public List<StartupEntry> List() => Entries.ToList();   // 실제 서비스처럼 꺼진 항목도 목록에 나옴
    public bool SetEnabled(StartupEntry e, bool on) { if (on && FailEnable.Contains(e.Name)) return false; e.Enabled = on; return true; } }
  public static class Shell {
    public static List<string> Calls = new(); public static HashSet<string> FailArgs = new();
    public static Task<int> Run(string f, string a, Action<string> o = null, int t = 0) { Calls.Add(f + " " + a); return Task.FromResult(FailArgs.Any(x => a.Contains(x)) ? 1 : 0); }
    public static Task<string> PowerShell(string s, int t = 60000, Action<string> o = null) => Task.FromResult(""); }
}
