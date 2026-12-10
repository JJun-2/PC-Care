namespace PcCare.UI;

/// <summary>모니터 선택/배치 도우미</summary>
public static class Monitors
{
    public static string Label(Screen s, int index) =>
        $"모니터 {index + 1}{(s.Primary ? " (주 모니터)" : "")} - {s.Bounds.Width}×{s.Bounds.Height}";

    public static List<(string device, string label)> List()
    {
        var all = Screen.AllScreens;
        var list = new List<(string, string)> { ("", "주 모니터 (자동)") };
        for (int i = 0; i < all.Length; i++) list.Add((all[i].DeviceName, Label(all[i], i)));
        return list;
    }

    /// <summary>저장된 모니터를 찾고, 없으면(뽑힘) 주 모니터</summary>
    public static Screen Find(string device)
    {
        if (!string.IsNullOrEmpty(device))
        {
            var s = Screen.AllScreens.FirstOrDefault(x => x.DeviceName == device);
            if (s != null) return s;
        }
        return Screen.PrimaryScreen ?? Screen.AllScreens[0];
    }

    /// <summary>모니터 안 모서리에 창 배치</summary>
    public static Point Corner(Screen s, Size size, string corner, int margin)
    {
        var wa = s.WorkingArea;
        return corner switch
        {
            "top-left" => new Point(wa.Left + margin, wa.Top + margin),
            "bottom-left" => new Point(wa.Left + margin, wa.Bottom - size.Height - margin),
            "bottom-right" => new Point(wa.Right - size.Width - margin, wa.Bottom - size.Height - margin),
            _ => new Point(wa.Right - size.Width - margin, wa.Top + margin),
        };
    }

    public static Point Center(Screen s, Size size)
    {
        var wa = s.WorkingArea;
        return new Point(wa.Left + Math.Max(0, (wa.Width - size.Width) / 2), wa.Top + Math.Max(0, (wa.Height - size.Height) / 2));
    }

    /// <summary>창이 어느 화면에도 안 보이면 true</summary>
    public static bool OffScreen(Rectangle r) =>
        !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, Math.Max(40, r.Width / 3), 40)));

    /// <summary>창을 화면 안으로 끌어 넣기</summary>
    public static Point Clamp(Rectangle r, Screen s)
    {
        var wa = s.WorkingArea;
        int x = Math.Clamp(r.X, wa.Left, Math.Max(wa.Left, wa.Right - r.Width));
        int y = Math.Clamp(r.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - r.Height));
        return new Point(x, y);
    }
}
