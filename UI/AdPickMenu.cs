using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI;

/// <summary>고른 칸에 빨간 테두리 (클릭은 통과, 포커스도 안 가져감)</summary>
sealed class HighlightBox : Form
{
    public HighlightBox()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Color.Magenta; TransparencyKey = Color.Magenta;
    }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x20 | 0x80 | 0x08000000; return cp; } // TRANSPARENT | TOOLWINDOW | NOACTIVATE
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        using var pen = new Pen(Color.FromArgb(235, 70, 70), Theme.S(3));
        e.Graphics.DrawRectangle(pen, Theme.S(1), Theme.S(1), Width - Theme.S(3), Height - Theme.S(3));
    }
    public void ShowAt(Rectangle r) { Bounds = Rectangle.Inflate(r, Theme.S(2), Theme.S(2)); if (!Visible) Show(); Invalidate(); }
}

/// <summary>광고 위에서 Ctrl+오른쪽 클릭 했을 때 뜨는 메뉴</summary>
public static class AdPickMenu
{
    static HighlightBox _box;

    // 웹 광고는 브라우저 확장으로 (확장 ID 는 바뀔 수 있어서 공식 안내·검색 페이지로 엶)
    public static readonly (string name, string url)[] Extensions =
    {
        ("크롬·웨일·브레이브: AdGuard 광고 차단 (크롬 웹 스토어 검색)", "https://chromewebstore.google.com/search/AdGuard"),
        ("엣지: AdGuard 광고 차단 (엣지 추가 기능 검색)", "https://microsoftedge.microsoft.com/addons/search/adguard"),
        ("파이어폭스: uBlock Origin", "https://addons.mozilla.org/ko/firefox/addon/ublock-origin/"),
        ("AdGuard 공식 안내 (모든 브라우저)", "https://adguard.com/ko/adguard-browser-extension/overview.html"),
    };

    public static void Show(AppHost h, Point at, IntPtr hwnd, Action<string, string> notify)
    {
        var proc = AdPickService.ProcessOf(hwnd);
        var cls = Native.ClassOf(hwnd);
        var m = new ContextMenuStrip { Font = Theme.Base, ShowItemToolTips = true };
        void Done() { _box?.Hide(); }
        m.Closed += (_, _) => { Done(); m.BeginInvoke(new Action(m.Dispose)); };

        if (AdPickService.IsWebContent(proc, cls))
        {
            m.Items.Add(new ToolStripMenuItem($"웹 화면 안의 광고 ({proc})") { Enabled = false });
            m.Items.Add(new ToolStripMenuItem("유튜브·인터넷 사이트 광고는 브라우저 안에 그려져서 PC Care 가 한 칸만 골라 숨길 수 없습니다.") { Enabled = false });
            m.Items.Add(new ToolStripMenuItem("광고 차단 확장을 깔면 광고에 오른쪽 클릭 → '이 요소 차단'으로 같은 일을 합니다.") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            foreach (var (name, url) in Extensions)
            {
                var u = url;
                m.Items.Add(name + " 열기", null, (_, _) => Shell.Open(u));
            }
        }
        else
        {
            var spots = AdPickService.Candidates(hwnd);
            if (spots.Count == 0)
            {
                m.Items.Add(new ToolStripMenuItem($"{proc}: 숨길 수 있는 광고 칸을 찾지 못했습니다") { Enabled = false });
                m.Items.Add(new ToolStripMenuItem("창 전체가 광고라면 그 창을 앞에 두고 Ctrl+Alt+B") { Enabled = false });
            }
            else
            {
                m.Items.Add(new ToolStripMenuItem($"광고 칸 숨기기 — {proc}  (메뉴에 마우스를 올리면 빨간 테두리)") { Enabled = false });
                m.Items.Add(new ToolStripSeparator());
                int k = 0;
                foreach (var s in spots)
                {
                    var sp = s;
                    var label = (k++ == 0 ? "누른 칸" : $"바깥 칸 {k - 1}") + $"  {s.Bounds.Width}×{s.Bounds.Height}";
                    var it = new ToolStripMenuItem(label) { ToolTipText = $"창 종류: {s.Class}" };
                    it.MouseEnter += (_, _) => { _box ??= new HighlightBox(); _box.ShowAt(sp.Bounds); };
                    it.DropDownOpened += (_, _) => { _box ??= new HighlightBox(); _box.ShowAt(sp.Bounds); };
                    it.DropDownItems.Add("계속 숨기기 (다음에 켜도)", null, (_, _) => notify("광고 칸 숨김", h.AdPick.Hide(sp, true)));
                    it.DropDownItems.Add("이번만 숨기기", null, (_, _) => notify("광고 칸 숨김", h.AdPick.Hide(sp, false)));
                    m.Items.Add(it);
                }
            }
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("숨긴 칸 모두 다시 보이기", null, (_, _) => notify("광고 칸", $"숨긴 칸 {h.AdPick.RestoreAll()}개를 다시 보이게 했습니다. (계속 숨김 규칙은 광고 차단 화면에서 지우세요)"));
        m.Items.Add("광고 차단 화면 열기", null, (_, _) => h.Navigate("ads"));
        m.Items.Add("닫기");
        m.Show(at);
    }
}
