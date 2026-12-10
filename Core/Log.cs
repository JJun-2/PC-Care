namespace PcCare.Core;

/// <summary>로그 파일 + 화면에 보여줄 최근 작업 기록</summary>
public static class Log
{
    static readonly object Gate = new();
    static readonly LinkedList<string> RecentList = new();
    public static event Action<string> Activity;

    static string FilePath => Path.Combine(AppInfo.LogDir, DateTime.Now.ToString("yyyy-MM-dd") + ".log");

    static void Write(string level, string msg)
    {
        try
        {
            lock (Gate) File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss} [{level}] {msg}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { }
    }

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string where, Exception ex) => Write("ERROR", $"{where}: {ex}");

    /// <summary>사용자에게 보이는 "최근 작업"</summary>
    public static void Act(string msg)
    {
        Info(msg);
        var line = $"{DateTime.Now:MM-dd HH:mm}  {msg}";
        lock (Gate)
        {
            RecentList.AddFirst(line);
            while (RecentList.Count > 60) RecentList.RemoveLast();
        }
        try { Activity?.Invoke(line); } catch { }
    }

    public static string[] Recent { get { lock (Gate) return RecentList.ToArray(); } }

    public static void Cleanup(int keepDays = 14)
    {
        try
        {
            foreach (var f in Directory.GetFiles(AppInfo.LogDir, "*.log"))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-keepDays)) File.Delete(f);
        }
        catch { }
    }
}
