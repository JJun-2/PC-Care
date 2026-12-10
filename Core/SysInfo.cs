using System.Security.Principal;

namespace PcCare.Core;

public static class SysInfo
{
    static bool? _admin;
    public static bool IsAdmin
    {
        get
        {
            if (_admin == null)
            {
                try { _admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
                catch { _admin = false; }
            }
            return _admin.Value;
        }
    }

    public static (uint load, ulong total, ulong avail) Memory()
    {
        var m = new Native.MEMORYSTATUSEX();
        if (!Native.GlobalMemoryStatusEx(m)) return (0, 0, 0);
        return (m.dwMemoryLoad, m.ullTotalPhys, m.ullAvailPhys);
    }

    public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Native.GetTickCount64());

    public static string SystemDrive => Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";

    public static DriveInfo SysDrive
    {
        get { try { return new DriveInfo(SystemDrive); } catch { return null; } }
    }

    public static string Gb(double bytes) => bytes >= 1024d * 1024 * 1024 * 1024
        ? (bytes / (1024d * 1024 * 1024 * 1024)).ToString("0.0") + " TB"
        : (bytes / (1024d * 1024 * 1024)).ToString("0.0") + " GB";

    public static string Size(double bytes)
    {
        if (bytes < 1024) return $"{bytes:0} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024:0} KB";
        if (bytes < 1024d * 1024 * 1024) return $"{bytes / 1024 / 1024:0.0} MB";
        return Gb(bytes);
    }

    public static string OsName
    {
        get
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                var name = k?.GetValue("ProductName") as string ?? "Windows";
                var build = k?.GetValue("CurrentBuild") as string ?? "";
                if (int.TryParse(build, out var b) && b >= 22000) name = name.Replace("Windows 10", "Windows 11");
                var disp = k?.GetValue("DisplayVersion") as string ?? "";
                return $"{name} {disp} (빌드 {build})".Trim();
            }
            catch { return Environment.OSVersion.ToString(); }
        }
    }

    public static string CpuName
    {
        get
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                return (k?.GetValue("ProcessorNameString") as string ?? "CPU").Trim();
            }
            catch { return "CPU"; }
        }
    }

    public static bool OnBattery
    {
        get { try { return SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline; } catch { return false; } }
    }
}

/// <summary>CPU/메모리/디스크 상태를 가볍게 주기적으로 측정</summary>
public sealed class SysMonitor
{
    long _idle, _kernel, _user;
    public float Cpu { get; private set; }
    public uint MemLoad { get; private set; }
    public ulong MemTotal { get; private set; }
    public ulong MemAvail { get; private set; }
    public double DiskUsedPercent { get; private set; }
    public long DiskFree { get; private set; }
    public long DiskTotal { get; private set; }
    /// <summary>인터넷(모든 네트워크 어댑터) 받는·보내는 속도 (바이트/초)</summary>
    public double NetDown { get; private set; }
    public double NetUp { get; private set; }
    long _rx, _tx; long _netTick;
    /// <summary>인터넷 사용량을 보여 주는 곳이 있을 때만 잼 (어댑터 통계 읽기를 아끼려고)</summary>
    public long NetAsked;
    int _diskCounter;

    public void Sample()
    {
        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long di = idle - _idle, dk = kernel - _kernel, du = user - _user;
            long total = dk + du;
            if (_kernel != 0 && total > 0) Cpu = Math.Clamp((float)(total - di) * 100f / total, 0, 100);
            _idle = idle; _kernel = kernel; _user = user;
        }
        var (load, tot, av) = SysInfo.Memory();
        MemLoad = load; MemTotal = tot; MemAvail = av;

        // 네트워크 사용량: 어댑터 합계의 차이 ÷ 지난 시간 (최근 10초 안에 누가 보고 있을 때만)
        if (Environment.TickCount64 - NetAsked < 10_000) try
        {
            long rx = 0, tx = 0;
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                var st = ni.GetIPStatistics();
                rx += st.BytesReceived; tx += st.BytesSent;
            }
            long now = Environment.TickCount64;
            if (_netTick != 0 && now > _netTick)
            {
                double sec = (now - _netTick) / 1000.0;
                NetDown = Math.Max(0, (rx - _rx) / sec); NetUp = Math.Max(0, (tx - _tx) / sec);
            }
            _rx = rx; _tx = tx; _netTick = now;
        }
        catch { }

        if (_diskCounter++ % 15 == 0)
        {
            try
            {
                var d = SysInfo.SysDrive;
                if (d is { IsReady: true })
                {
                    DiskFree = d.AvailableFreeSpace; DiskTotal = d.TotalSize;
                    DiskUsedPercent = DiskTotal > 0 ? 100.0 * (DiskTotal - DiskFree) / DiskTotal : 0;
                }
            }
            catch { }
        }
    }
}
