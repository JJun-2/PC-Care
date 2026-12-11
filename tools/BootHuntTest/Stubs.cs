// 가짜 Windows 환경: BootHunt.cs 실제 코드를 그대로 붙여서 돌려 보기 위한 최소 대역
namespace System.Windows.Forms { public class Timer : IDisposable { public int Interval; public event EventHandler Tick; public void Start(){} public void Stop(){} public void Dispose(){} } }
namespace PcCare.Core {
  public static class SysInfo { public static bool IsAdmin = true; public static string SystemDrive = "/";
    public static string Gb(double b) => b >= 1099511627776d ? (b / 1099511627776d).ToString("0.0") + " TB" : (b / 1073741824d).ToString("0.0") + " GB";
    public static string Size(double b) => b < 1024 ? $"{b:0} B" : b < 1048576 ? $"{b / 1024:0} KB" : b < 1073741824d ? $"{b / 1048576:0.0} MB" : Gb(b); }
  public static class Native { public static bool SendToRecycleBin(string p) => true; }
  public static class AppInfo { public static string DataDir => Environment.GetEnvironmentVariable("HUNT_DATA"); }
  public static class Log { public static void Act(string s){} public static void Warn(string s){} public static void Error(string s, Exception e = null){} }
  public sealed class AppSettings { public bool AutoStart, AutoStartElevated; }
  public sealed class SyncCtx : System.Threading.SynchronizationContext { public override void Post(System.Threading.SendOrPostCallback d, object st) => d(st); }
  public sealed class AppHost { public System.Threading.SynchronizationContext Ui = new SyncCtx(); public PcCare.Services.AutoLogonService Logon = new(); public AppSettings S = new(); public void Save(){} public PcCare.Services.AutoStartService AutoStart = new(); public PcCare.Services.StartupService Startup = new(); public List<string> Notices = new();
    public void Notify(string t, string m, bool warn = false, string page = null, bool force = false) { Notices.Add(t); } }
}
namespace PcCare.Services {
  public sealed class AutoLogonService { // 진짜 비밀번호 저장소 대신 메모리에만 두는 대역 (파일에 안 남는지 시험용)
    public const string Good = "pw-correct"; public bool Managed, AlreadyOnFlag; public string Secret; public int Count; public double Age; public string Block; public int Clears, Locks;
    public bool AlreadyOn => AlreadyOnFlag; public double AgeHours => Age; public string Blocker() => Block;
    public (bool ok, string msg) Verify(string pw) => pw == Good ? (true, "") : (false, "비밀번호가 맞지 않습니다. 다시 입력해 주세요.");
    public (bool ok, string msg) Enable(string pw, int count) { var v = Verify(pw); if (!v.ok) return v; Managed = true; Secret = pw; Count = count; return (true, ""); }
    public bool Clear() { Clears++; Managed = false; Secret = null; return true; }
    public void LockAfter(int sec) { Locks++; } }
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
    public static string CaptureResult = ""; public static Task<string> Capture(string f, string a, int t = 30000) { Calls.Add(f + " " + a); return Task.FromResult(CaptureResult); }
    public static Task<int> Run(string f, string a, Action<string> o = null, int t = 0) { Calls.Add(f + " " + a); return Task.FromResult(FailArgs.Any(x => a.Contains(x)) ? 1 : 0); }
    public static string PsResult = ""; public static Task<string> PowerShell(string s, int t = 60000, Action<string> o = null) => Task.FromResult(PsResult); }
}
