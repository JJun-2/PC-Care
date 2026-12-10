namespace PcCare.UI;

/// <summary>
/// 마우스 휠을 화면 스크롤로 보내기.
/// 목록·버튼·숫자 상자 위에 마우스가 있어도 화면 전체가 내려가게 합니다.
/// (목록이나 결과창이 스스로 더 내려갈 수 있으면 그쪽을 먼저 스크롤)
/// </summary>
public sealed class WheelRouter : IMessageFilter
{
    const int WM_MOUSEWHEEL = 0x020A;

    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);

    public static void Install() => Application.AddMessageFilter(new WheelRouter());

    /// <summary>Ctrl + 휠을 받을 컨트롤 (시계 크기 조절 등). 컨트롤이 사라지면 같이 사라짐</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Action<int>> _ctrlWheel = new();
    public static void OnCtrlWheel(Control c, Action<int> a) { _ctrlWheel.AddOrUpdate(c, a); }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WM_MOUSEWHEEL) return false;
        try
        {
            var target = Control.FromChildHandle(WindowFromPoint(Cursor.Position));
            if (target == null) return false;
            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            if ((Control.ModifierKeys & Keys.Control) != 0)
                for (var c = target; c != null; c = c.Parent)
                    if (_ctrlWheel.TryGetValue(c, out var zoom)) { zoom(delta > 0 ? 1 : -1); return true; }
            for (var c = target; c != null; c = c.Parent)
            {
                if (CanScrollItself(c, delta)) return false;
                if (c is ComboBox cb && cb.DroppedDown) return false;
                if (c is Stack s && s.CanScroll)
                {
                    s.ScrollBy(-delta / 120 * Theme.S(70));
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    static bool CanScrollItself(Control c, int delta)
    {
        switch (c)
        {
            case TextBox tb when tb.Multiline && tb.ScrollBars != ScrollBars.None:
                return tb.GetLineFromCharIndex(tb.TextLength) * tb.Font.Height > tb.ClientSize.Height;
            case ListView lv when lv.Items.Count > 0:
                var first = lv.Items[0].Bounds;
                var last = lv.Items[lv.Items.Count - 1].Bounds;
                bool moreBelow = last.Bottom > lv.ClientSize.Height;
                bool moreAbove = lv.TopItem != null && lv.TopItem.Index > 0;
                return delta < 0 ? moreBelow : moreAbove;
            default:
                return false;
        }
    }
}
