using PcCare.Core;

namespace PcCare.UI;

/// <summary>
/// 위젯·홈에 보여 줄 수 있는 성능 항목. 값이 없는 PC(예: 온도를 알려 주지 않는 그래픽카드, 배터리 없음)는 "없음"으로 보임.
/// 막대 % 는 보기 좋게 맞춘 값 (온도는 100°C 를 가득으로)
/// </summary>
public static class PerfMetrics
{
    public sealed record Metric(string Key, string Name, string Desc, bool NeedsTemp);
    public readonly record struct Reading(double Pct, string Text, bool Ok, bool Warn);

    public static readonly Metric[] All =
    {
        new("cpu", "CPU", "CPU 사용률", false),
        new("mem", "메모리", "메모리 사용률과 쓰는 양", false),
        new("disk", "디스크", "C 드라이브 쓰인 비율과 남은 공간", false),
        new("cputemp", "CPU 온도", "CPU 부근 온도 (Windows 가 메인보드 센서로 알려 주는 값, PC 에 따라 없음)", true),
        new("gputemp", "그래픽 온도", "그래픽카드 온도 (엔비디아·AMD·인텔 — 작업 관리자에 온도가 나오는 그래픽카드)", true),
        new("gpu", "그래픽 사용률", "그래픽카드 사용률과 그래픽 메모리 (모든 그래픽카드)", true),
        new("net", "인터넷", "지금 받는·보내는 속도", false),
        new("battery", "배터리", "노트북 배터리 남은 양과 충전 중인지", false),
        new("uptime", "켜진 시간", "PC 를 켠 뒤 지난 시간 (오래 켜 두었으면 다시 시작 권장)", false),
    };

    /// <summary>처음엔 기본 3개만 보이고 나머지는 '화면 꾸미기'·위젯 오른쪽 클릭에서 켬</summary>
    public static readonly string[] Extra = { "cputemp", "gputemp", "gpu", "net", "battery", "uptime" };

    public static string Speed(double bps) =>
        bps >= 1_000_000 ? $"{bps * 8 / 1_000_000:0.0}Mbps" : bps >= 1000 ? $"{bps * 8 / 1000:0}kbps" : $"{bps * 8:0}bps";

    public static Reading Read(AppHost h, string key)
    {
        var m = h.Monitor; var w = h.Watch;
        switch (key)
        {
            case "cpu": return new(m.Cpu, $"{m.Cpu:0}%", true, m.Cpu >= 90);
            case "mem": return new(m.MemLoad, $"{m.MemLoad}% · {SysInfo.Gb(m.MemTotal - m.MemAvail)}", true, m.MemLoad >= 90);
            case "disk": return new(m.DiskUsedPercent, $"여유 {SysInfo.Gb(m.DiskFree)}", true, m.DiskUsedPercent >= 92);
            case "cputemp":
                if (!h.S.WatchTemp) return new(0, "온도 보기 꺼짐", false, false);
                return w.CpuTemp is int c ? new(c, $"{c}°C", true, c >= h.S.WatchCpuHot) : new(0, w.TempAt == default ? "읽는 중…" : "없음", false, false);
            case "gputemp":
                if (!h.S.WatchTemp) return new(0, "온도 보기 꺼짐", false, false);
                return w.GpuTemp is int g ? new(g, $"{g}°C", true, g >= h.S.WatchGpuHot) : new(0, w.TempAt == default ? "읽는 중…" : "없음", false, false);
            case "gpu":
                if (w.GpuLoad is int l)
                    return new(l, $"{l}%" + (w.GpuMemUsed is int mu && w.GpuMemTotal is int mt && mt > 0 ? $" · {mu / 1024.0:0.0}/{mt / 1024.0:0}GB" : ""), true, l >= 95);
                return new(0, !h.S.WatchTemp ? "온도 보기 꺼짐" : w.TempAt == default ? "읽는 중…" : "없음", false, false);
            case "net":
            {
                m.NetAsked = Environment.TickCount64;
                double tot = m.NetDown + m.NetUp;
                double pct = Math.Min(100, tot * 8 / 1_000_000); // 100Mbps 를 가득으로
                return new(pct, $"↓{Speed(m.NetDown)} ↑{Speed(m.NetUp)}", true, false);
            }
            case "battery":
            {
                var ps = SystemInformation.PowerStatus;
                if (ps.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery) || ps.BatteryLifePercent > 1.0f) return new(0, "배터리 없음", false, false);
                int pct = (int)Math.Round(ps.BatteryLifePercent * 100);
                bool charging = ps.PowerLineStatus == PowerLineStatus.Online;
                var left = !charging && ps.BatteryLifeRemaining > 0 ? $" · {ps.BatteryLifeRemaining / 3600}시간 {ps.BatteryLifeRemaining % 3600 / 60}분" : "";
                return new(pct, $"{pct}%{(charging ? " 충전 중" : left)}", true, !charging && pct <= 15);
            }
            case "uptime":
            {
                var t = TimeSpan.FromMilliseconds(Environment.TickCount64);
                var txt = t.TotalDays >= 1 ? $"{(int)t.TotalDays}일 {t.Hours}시간" : $"{t.Hours}시간 {t.Minutes}분";
                return new(Math.Min(100, t.TotalDays * 100 / 7), txt, true, t.TotalDays >= 7); // 7일 넘게 켜 두면 다시 시작 권장
            }
        }
        return new(0, "-", false, false);
    }

    /// <summary>읽은 값을 막대에 (배터리는 많을수록 초록, 인터넷·켜진 시간은 파랑, 못 읽으면 흐리게)</summary>
    public static void Apply(Meter m, string key, Reading r)
    {
        Color? bar = key switch
        {
            "battery" => r.Warn ? Theme.Bad : r.Pct < 30 ? Theme.Warn : Theme.Good,
            "net" => Theme.Accent,
            "uptime" => r.Warn ? Theme.Warn : Theme.Accent,
            _ => null
        };
        var fore = !r.Ok ? Theme.Sub : r.Warn ? Theme.Bad : Theme.Text;
        bool changed = m.BarColor != bar || m.ForeColor != fore;
        m.BarColor = bar; m.ForeColor = fore;
        if (changed) m.Invalidate();
        m.Set(r.Pct, r.Text);
    }

    public static bool AnyTempShown(AppSettings s) => All.Any(x => x.NeedsTemp && !s.WidgetHiddenMeters.Contains(x.Key));
}
