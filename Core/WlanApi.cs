using System.Runtime.InteropServices;
using System.Text;

namespace PcCare.Core;

/// <summary>지금 연결된 와이파이 정보</summary>
public sealed class WifiLink
{
    public Guid InterfaceGuid;
    public string Adapter = "";       // 어댑터 설명 (예: Intel(R) Wi-Fi 6 AX201 160MHz)
    public bool Connected;
    public string Profile = "", Ssid = "", Bssid = "";
    public int Signal;                // 0~100 %
    public int RxMbps, TxMbps;        // 연결 속도 (무선 구간)
    public int PhyType;               // 7=n(Wi-Fi 4), 8=ac(Wi-Fi 5), 10=ax(Wi-Fi 6), 11=be(Wi-Fi 7)
    public int Channel;
    public bool Secured;
    /// <summary>Windows 11 24H2 부터: 위치 권한이 없으면 와이파이 이름·주변 목록을 못 읽음</summary>
    public bool NoPermission;
    public int Auth;                  // DOT11_AUTH_ALGORITHM

    public string Band => WlanApi.BandOf(Channel, FreqKhz);
    public int FreqKhz;
    public string Standard => WlanApi.PhyName(PhyType);
}

/// <summary>주변 와이파이(공유기) 하나</summary>
public sealed class WifiBss
{
    public string Ssid = "", Bssid = "";
    public int Rssi;          // dBm
    public int Quality;       // 0~100
    public int FreqKhz;
    public int PhyType;
    public int Channel => WlanApi.ChannelOf(FreqKhz);
    public string Band => WlanApi.BandOf(Channel, FreqKhz);
}

/// <summary>
/// Windows 무선 API (wlanapi.dll). netsh 출력은 Windows 언어마다 글자가 달라서 직접 읽습니다.
/// 구조체는 오프셋으로 읽음 (WLAN_CONNECTION_ATTRIBUTES, WLAN_BSS_ENTRY 크기 360)
/// </summary>
public static class WlanApi
{
    [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint ver, IntPtr res, out uint negotiated, out IntPtr h);
    [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr h, IntPtr res);
    [DllImport("wlanapi.dll")] static extern uint WlanEnumInterfaces(IntPtr h, IntPtr res, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);
    [DllImport("wlanapi.dll")] static extern uint WlanQueryInterface(IntPtr h, ref Guid g, int opcode, IntPtr res, out int size, out IntPtr data, out int valueType);
    [DllImport("wlanapi.dll")] static extern uint WlanGetNetworkBssList(IntPtr h, ref Guid g, IntPtr ssid, int bssType, [MarshalAs(UnmanagedType.Bool)] bool secOnly, IntPtr res, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern uint WlanScan(IntPtr h, ref Guid g, IntPtr ssid, IntPtr ie, IntPtr res);

    const int OpCurrentConnection = 7, OpChannel = 8;
    const int InterfaceInfoSize = 532, BssEntrySize = 360;

    static T With<T>(Func<IntPtr, T> f, T fallback)
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var h) != 0) return fallback;
            try { return f(h); } finally { WlanCloseHandle(h, IntPtr.Zero); }
        }
        catch (DllNotFoundException) { return fallback; }   // 무선 서비스가 없는 PC (데스크톱 유선 전용 등)
        catch (EntryPointNotFoundException) { return fallback; }
    }

    static List<(Guid g, string desc, int state)> Interfaces(IntPtr h)
    {
        var r = new List<(Guid, string, int)>();
        if (WlanEnumInterfaces(h, IntPtr.Zero, out var list) != 0) return r;
        try
        {
            int n = Marshal.ReadInt32(list, 0);
            for (int i = 0; i < n; i++)
            {
                var p = list + 8 + i * InterfaceInfoSize;
                var g = Marshal.PtrToStructure<Guid>(p);
                var desc = Marshal.PtrToStringUni(p + 16, 256).TrimEnd('\0');
                int state = Marshal.ReadInt32(p + 16 + 512);
                r.Add((g, desc, state));
            }
        }
        finally { WlanFreeMemory(list); }
        return r;
    }

    /// <summary>무선 어댑터가 있는지</summary>
    public static bool HasWifi => With(h => Interfaces(h).Count > 0, false);

    /// <summary>연결된(없으면 첫 번째) 무선 어댑터의 지금 연결 정보. 무선 어댑터가 없으면 null</summary>
    /// <summary>무선 어댑터 하나의 지금 연결 정보</summary>
    static WifiLink ReadOne(IntPtr h, Guid g, string desc, int state)
    {
        var l = new WifiLink { InterfaceGuid = g, Adapter = desc };
        if (state != 1) return l; // wlan_interface_state_connected 아님
        l.Connected = true;
        var err = WlanQueryInterface(h, ref g, OpCurrentConnection, IntPtr.Zero, out _, out var d, out _);
        if (err != 0) { l.NoPermission = err == 5; return l; }
        try
        {
            l.Connected = Marshal.ReadInt32(d, 0) == 1;
            l.Profile = Marshal.PtrToStringUni(d + 8, 256).TrimEnd('\0');
            int a = 520;
            int ssidLen = Math.Clamp(Marshal.ReadInt32(d + a), 0, 32);
            var ssid = new byte[ssidLen];
            Marshal.Copy(d + a + 4, ssid, 0, ssidLen);
            l.Ssid = Encoding.UTF8.GetString(ssid);
            l.Bssid = Mac(d + a + 40);
            l.PhyType = Marshal.ReadInt32(d + a + 48);
            l.Signal = Marshal.ReadInt32(d + a + 56);
            l.RxMbps = Marshal.ReadInt32(d + a + 60) / 1000;
            l.TxMbps = Marshal.ReadInt32(d + a + 64) / 1000;
            l.Secured = Marshal.ReadInt32(d + 588) != 0;
            l.Auth = Marshal.ReadInt32(d + 596);
        }
        finally { WlanFreeMemory(d); }
        if (WlanQueryInterface(h, ref g, OpChannel, IntPtr.Zero, out _, out var c, out _) == 0)
        {
            try { l.Channel = Marshal.ReadInt32(c); } finally { WlanFreeMemory(c); }
        }
        // 주파수는 주변 목록에서 같은 BSSID 로 찾음 (6GHz 와 2.4GHz 채널 번호가 겹치므로)
        if (l.Connected && l.Ssid.Length == 0 && l.Bssid == "00:00:00:00:00:00") l.NoPermission = true;
        var me = Bss(h, g).FirstOrDefault(b => b.Bssid == l.Bssid);
        if (me != null) { l.FreqKhz = me.FreqKhz; if (l.Channel == 0) l.Channel = me.Channel; }
        return l;
    }

    /// <summary>모든 무선 어댑터 (어댑터가 2개 꽂혀 있는 PC 도 있음)</summary>
    public static List<WifiLink> All() => With(h => Interfaces(h).Select(x => ReadOne(h, x.g, x.desc, x.state)).ToList(), new List<WifiLink>());

    /// <summary>
    /// 지금 쓰는 무선 연결: 연결된 어댑터가 여러 개면 Windows 가 인터넷에 실제로 쓰는 것(가장 좋은 경로)을 고름.
    /// 연결된 게 없으면 첫 번째 어댑터, 무선 어댑터가 없으면 null
    /// </summary>
    public static WifiLink Current()
    {
        var all = All();
        if (all.Count == 0) return null;
        var on = all.Where(l => l.Connected).ToList();
        if (on.Count == 0) return all[0];
        if (on.Count == 1) return on[0];
        int best = BestIfIndex();
        return on.FirstOrDefault(l => IfIndexOf(l.InterfaceGuid) == best) ?? on.OrderByDescending(l => l.PhyType).ThenByDescending(l => l.RxMbps).First();
    }

    [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);

    /// <summary>인터넷(8.8.8.8)으로 갈 때 Windows 가 쓰는 어댑터 번호 (경로 메트릭 기준)</summary>
    public static int BestIfIndex()
    {
        try { return GetBestInterface(BitConverter.ToUInt32(new byte[] { 8, 8, 8, 8 }, 0), out var i) == 0 ? (int)i : -1; }
        catch { return -1; }
    }

    /// <summary>어댑터 GUID → IPv4 인터페이스 번호</summary>
    public static int IfIndexOf(Guid g)
    {
        try
        {
            var n = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(x => Guid.TryParse(x.Id, out var id) && id == g);
            return n?.GetIPProperties().GetIPv4Properties()?.Index ?? -1;
        }
        catch { return -1; }
    }

    static string Mac(IntPtr p)
    {
        var b = new byte[6];
        Marshal.Copy(p, b, 0, 6);
        return string.Join(":", b.Select(x => x.ToString("X2")));
    }

    static List<WifiBss> Bss(IntPtr h, Guid g)
    {
        var r = new List<WifiBss>();
        if (WlanGetNetworkBssList(h, ref g, IntPtr.Zero, 3 /*any*/, false, IntPtr.Zero, out var list) != 0) return r;
        try
        {
            int n = Marshal.ReadInt32(list, 4);
            for (int i = 0; i < n; i++)
            {
                var p = list + 8 + i * BssEntrySize;
                int len = Math.Clamp(Marshal.ReadInt32(p), 0, 32);
                var ssid = new byte[len];
                Marshal.Copy(p + 4, ssid, 0, len);
                r.Add(new WifiBss
                {
                    Ssid = Encoding.UTF8.GetString(ssid),
                    Bssid = Mac(p + 40),
                    PhyType = Marshal.ReadInt32(p + 52),
                    Rssi = Marshal.ReadInt32(p + 56),
                    Quality = Marshal.ReadInt32(p + 60),
                    FreqKhz = Marshal.ReadInt32(p + 92),
                });
            }
        }
        finally { WlanFreeMemory(list); }
        return r;
    }

    /// <summary>주변 와이파이 다시 찾기 (몇 초 걸림) → 목록</summary>
    public static async Task<List<WifiBss>> ScanAsync(Guid g)
    {
        With(h => { var gg = g; return WlanScan(h, ref gg, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }, 0u);
        await Task.Delay(4000);
        return With(h => Bss(h, g), new List<WifiBss>());
    }

    public static int ChannelOf(int khz)
    {
        int mhz = khz / 1000;
        if (mhz == 2484) return 14;
        if (mhz >= 2412 && mhz < 2484) return (mhz - 2407) / 5;
        if (mhz >= 5955) return (mhz - 5950) / 5;     // 6GHz
        if (mhz >= 5000) return (mhz - 5000) / 5;
        return 0;
    }

    public static string BandOf(int channel, int khz)
    {
        int mhz = khz / 1000;
        if (mhz >= 5925) return "6GHz";
        if (mhz >= 4900) return "5GHz";
        if (mhz >= 2400) return "2.4GHz";
        if (channel is >= 1 and <= 14) return "2.4GHz";
        if (channel >= 32) return "5GHz";
        return "";
    }

    public static string PhyName(int t) => t switch
    {
        11 => "Wi-Fi 7 (802.11be)",
        10 => "Wi-Fi 6 (802.11ax)",
        8 => "Wi-Fi 5 (802.11ac)",
        7 => "Wi-Fi 4 (802.11n)",
        6 => "802.11g",
        5 => "802.11b",
        4 => "802.11a",
        _ => "알 수 없음"
    };
}
