using PcCare.Core;
using System.Drawing.Drawing2D;

namespace PcCare.UI;

/// <summary>색상, 글꼴, 크기 + 공용 컨트롤</summary>
public static class Theme
{
    // 색 (다크/라이트 전환 시 바뀜)
    public static Color Bg, Panel, Card, CardHover, Border, Accent, AccentDark, Text, Sub, Good, Warn, Bad;
    public static Color NavHover, Console, ConsoleText, WarnBg, OnAccent;
    public static bool IsDark { get; private set; } = true;

    /// <summary>강조색 이름 → (다크용, 라이트용)</summary>
    public static readonly (string id, string name, Color dark, Color light)[] Accents =
    {
        ("blue", "파랑", Color.FromArgb(79, 140, 255), Color.FromArgb(37, 99, 220)),
        ("green", "초록", Color.FromArgb(52, 199, 123), Color.FromArgb(22, 140, 80)),
        ("purple", "보라", Color.FromArgb(160, 120, 255), Color.FromArgb(118, 74, 220)),
        ("orange", "주황", Color.FromArgb(255, 150, 70), Color.FromArgb(214, 104, 20)),
        ("pink", "분홍", Color.FromArgb(255, 110, 170), Color.FromArgb(206, 50, 120)),
        ("teal", "청록", Color.FromArgb(40, 200, 210), Color.FromArgb(0, 132, 145)),
    };

    public static float Scale = 1f;
    public static float FontScale = 1f;
    public static int S(int v) => (int)Math.Round(v * Scale);

    const string FontName = "Malgun Gothic";
    public static Font Base, Bold, Small, Title, Big, Huge, Glyph, GlyphBig, Mono;

    static readonly Dictionary<(float, FontStyle), Font> _fontCache = new();
    /// <summary>
    /// 같은 크기·모양 글꼴은 한 번만 만들어 같이 씀 (그릴 때마다 새로 만들면 Windows 그리기 자원이 쌓여 점점 느려짐).
    /// 크기는 글자 크기 설정(FontScale)을 곱하기 전 값.
    /// </summary>
    public static Font F(float pt, FontStyle style = FontStyle.Regular)
    {
        var key = ((float)Math.Round(pt * FontScale, 1), style);
        lock (_fontCache)
        {
            if (!_fontCache.TryGetValue(key, out var f)) _fontCache[key] = f = new Font("Malgun Gothic", key.Item1, style);
            return f;
        }
    }
    /// <summary>이미 있는 글꼴과 같은 크기의 다른 모양 (예: 줄 긋기)</summary>
    public static Font Styled(Font baseFont, FontStyle style) => F(baseFont.SizeInPoints / Math.Max(0.1f, FontScale), style);

    /// <summary>Windows 가 다크 모드인지 (앱 테마 설정)</summary>
    public static bool SystemPrefersDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return true; }
    }

    /// <summary>mode: dark | light | system, accent: Accents id, fontSize: small | normal | large</summary>
    public static void Init(string mode = "dark", string accent = "blue", string fontSize = "normal")
    {
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
        IsDark = mode == "light" ? false : mode == "system" ? SystemPrefersDark() : true;
        var ac = Accents.FirstOrDefault(a => a.id == accent);
        if (ac.id == null) ac = Accents[0];
        if (IsDark)
        {
            Bg = Color.FromArgb(21, 23, 28); Panel = Color.FromArgb(28, 31, 38); Card = Color.FromArgb(36, 40, 49);
            CardHover = Color.FromArgb(46, 51, 62); Border = Color.FromArgb(52, 57, 68);
            Text = Color.FromArgb(232, 234, 237); Sub = Color.FromArgb(154, 160, 170);
            Good = Color.FromArgb(60, 203, 127); Warn = Color.FromArgb(245, 184, 65); Bad = Color.FromArgb(242, 84, 91);
            NavHover = Color.FromArgb(34, 38, 46); Console = Color.FromArgb(14, 15, 18); ConsoleText = Color.FromArgb(200, 230, 200);
            WarnBg = Color.FromArgb(58, 48, 26);
            Accent = ac.dark;
        }
        else
        {
            Bg = Color.FromArgb(238, 241, 246); Panel = Color.FromArgb(250, 251, 253); Card = Color.FromArgb(255, 255, 255);
            CardHover = Color.FromArgb(226, 232, 241); Border = Color.FromArgb(208, 214, 224);
            Text = Color.FromArgb(26, 32, 44); Sub = Color.FromArgb(94, 104, 120);
            Good = Color.FromArgb(24, 150, 84); Warn = Color.FromArgb(180, 116, 10); Bad = Color.FromArgb(210, 56, 64);
            NavHover = Color.FromArgb(232, 237, 245); Console = Color.FromArgb(246, 248, 250); ConsoleText = Color.FromArgb(30, 70, 40);
            WarnBg = Color.FromArgb(255, 243, 214);
            Accent = ac.light;
        }
        AccentDark = ControlPaint.Dark(Accent, 0.15f);
        OnAccent = Color.White;

        FontScale = fontSize switch { "small" => 0.9f, "large" => 1.15f, "xlarge" => 1.3f, _ => 1f };
        float f(float pt) => pt * FontScale;
                Base = new Font(FontName, f(9.5f));
        Bold = new Font(FontName, f(9.5f), FontStyle.Bold);
        Small = new Font(FontName, f(8.5f));
        Title = new Font(FontName, f(14f), FontStyle.Bold);
        Big = new Font(FontName, f(11.5f), FontStyle.Bold);
        Huge = new Font(FontName, f(22f), FontStyle.Bold);
        Glyph = new Font("Segoe MDL2 Assets", f(11f));
        GlyphBig = new Font("Segoe MDL2 Assets", f(16f));
        Mono = new Font("Consolas", f(9.5f));
    }

    /// <summary>창 제목줄도 다크/라이트에 맞춤 (Windows 10 2004+ / 11)</summary>
    public static void ApplyTitleBar(Form f)
    {
        try
        {
            int v = IsDark ? 1 : 0;
            Core.Native.DwmSetWindowAttribute(f.Handle, 20, ref v, sizeof(int));
        }
        catch { }
    }

    public static Color Level(double pct, double warn = 70, double bad = 88) =>
        pct >= bad ? Bad : pct >= warn ? Warn : Good;

    // ---------- 만들기 도우미 ----------
    public static Label Lbl(string text, Font f = null, Color? c = null) => new()
    {
        Text = text, Font = f ?? Base, ForeColor = c ?? Text, BackColor = Color.Transparent, AutoSize = false, UseMnemonic = false
    };

    public static Label Header(string text) => Lbl(text, Big, Text);
    public static Label Note(string text) => Lbl(text, Small, Sub);

    public static FlatBtn Btn(string text, EventHandler click = null, bool primary = false, string glyph = null)
    {
        var b = new FlatBtn(text, glyph, primary);
        if (click != null) b.Click += click;
        return b;
    }

    /// <summary>
    /// 버튼을 정해진 열 수로 꽉 채워 놓는 줄. 폭이 바뀌면(스크롤바가 생겨도) 버튼 폭을 다시 계산해서
    /// 한 줄에 cols 개씩 놓이고 오른쪽에 빈 곳이 남지 않음.
    /// </summary>
    public sealed class ButtonGrid : Panel
    {
        public int Cols = 2, Gap, RowHeight;
        public ButtonGrid(int cols, int rowHeight, int gap) { Cols = Math.Max(1, cols); RowHeight = rowHeight; Gap = gap; BackColor = Color.Transparent; }

        public int HeightFor(int width)
        {
            int n = Controls.Cast<Control>().Count(c => c.Visible);
            int rows = (n + Cols - 1) / Cols;
            return rows == 0 ? 0 : rows * RowHeight + (rows - 1) * Gap;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int w = ClientSize.Width;
            if (w <= 0) return;
            int bw = Math.Max(10, (w - Gap * (Cols - 1)) / Cols);
            int i = 0;
            foreach (Control c in Controls)
            {
                if (!c.Visible) continue;
                int col = i % Cols, row = i / Cols;
                // 마지막 열은 남는 몇 픽셀까지 채움
                int x = col * (bw + Gap);
                int cw = col == Cols - 1 ? w - x : bw;
                var r = new Rectangle(x, row * (RowHeight + Gap), cw, RowHeight);
                if (c.Bounds != r) c.Bounds = r;
                i++;
            }
        }
    }

    public static FlowLayoutPanel Row(params Control[] items)
    {
        var f = new FlowLayoutPanel { BackColor = Color.Transparent, WrapContents = true, AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
        foreach (var c in items) { c.Margin = new Padding(0, 0, S(8), S(8)); f.Controls.Add(c); }
        return f;
    }

    public static ComboBox Combo(IEnumerable<string> items, int width = 160)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Text, Font = Base, Width = S(width) };
        c.Items.AddRange(items.Cast<object>().ToArray());
        return c;
    }

    public static NumericUpDown Num(int min, int max, int value, int width = 80) => new()
    {
        Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Width = S(width), BackColor = Card, ForeColor = Text,
        Font = Base, BorderStyle = BorderStyle.FixedSingle
    };

    public static TextBox Input(string text = "", int width = 300) => new()
    {
        Text = text, Width = S(width), BackColor = Card, ForeColor = Text, BorderStyle = BorderStyle.FixedSingle, Font = Base
    };

    public static Label Caption(string text, int width = 0)
    {
        var l = Lbl(text);
        l.TextAlign = ContentAlignment.MiddleLeft;
        var size = TextRenderer.MeasureText(text, l.Font);
        l.Size = new Size(width > 0 ? S(width) : size.Width + S(4), S(28));
        return l;
    }

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>글자 아이콘 (웹사이트 등 아이콘이 없을 때)</summary>
    public static Bitmap LetterIcon(string name, int size, Color? color = null)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        int h = Math.Abs((name ?? "?").GetHashCode());
        var palette = new[] { Accent, Good, Warn, Color.FromArgb(171, 110, 255), Color.FromArgb(0, 190, 200), Color.FromArgb(255, 120, 80) };
        using var br = new SolidBrush(color ?? palette[h % palette.Length]);
        using (var path = Round(new Rectangle(0, 0, size - 1, size - 1), size / 4)) g.FillPath(br, path);
        var letter = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1).ToUpper();
        using var f = new Font("Malgun Gothic", size * 0.42f, FontStyle.Bold, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, letter, f, new Rectangle(0, 0, size, size), Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return bmp;
    }

    /// <summary>바로가기 항목 아이콘</summary>
    public static Bitmap IconFor(Core.LaunchItem item, int size)
    {
        Bitmap src = null;
        try
        {
            string p = !string.IsNullOrEmpty(item.IconPath) && File.Exists(item.IconPath) ? item.IconPath
                     : item.Kind != "web" && (File.Exists(item.Target) || Directory.Exists(item.Target)) ? item.Target : null;
            if (p != null) src = Core.Native.GetFileIcon(p, true);
        }
        catch { }
        if (src == null) return LetterIcon(item.Name, size, item.Kind == "game" ? Color.FromArgb(171, 110, 255) : null);
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, size, size);
        }
        src.Dispose();
        return bmp;
    }
}

/// <summary>납작한 버튼</summary>
public class FlatBtn : Button
{
    readonly bool _primary;
    public string Glyph { get; set; }
    bool _hover;

    public FlatBtn(string text, string glyph = null, bool primary = false)
    {
        _primary = primary;
        Glyph = glyph;
        Text = text;
        Font = Theme.Base;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        ForeColor = Theme.Text;
        BackColor = primary ? Theme.Accent : Theme.Card;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        var sz = TextRenderer.MeasureText(text, Font);
        Size = new Size(sz.Width + Theme.S(28) + (glyph != null ? Theme.S(22) : 0), Theme.S(34));
        Help.Attach(this, Help.TipFor(text));
    }

    /// <summary>마우스를 올리면 뜨는 설명을 직접 지정</summary>
    public string Tip { set => Help.Attach(this, value); }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        var bg = !Enabled ? Theme.Panel : _primary ? (_hover ? Theme.AccentDark : Theme.Accent) : (_hover ? Theme.CardHover : BackColor);
        using (var b = new SolidBrush(bg))
        using (var path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(6)))
            g.FillPath(b, path);
        var fg = !Enabled ? Theme.Sub : _primary ? Theme.OnAccent : ForeColor;
        if (string.IsNullOrEmpty(Glyph))
        {
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.S(4), 0, Width - Theme.S(8), Height), fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            return;
        }
        int x = Theme.S(14);
        if (!string.IsNullOrEmpty(Glyph))
        {
            TextRenderer.DrawText(g, Glyph, Theme.Glyph, new Rectangle(x - Theme.S(2), 0, Theme.S(22), Height), fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            x += Theme.S(22);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x - Theme.S(10), Height), fg,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>켜기/끄기 스위치</summary>
public class Toggle : CheckBox
{
    public Toggle(string text, bool on)
    {
        Text = text; Checked = on; Font = Theme.Base; ForeColor = Theme.Text; Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        AutoSize = false;
        Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.S(60), Theme.S(28));
        Help.Attach(this, Help.TipFor(text));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        int w = Theme.S(38), h = Theme.S(20), y = (Height - h) / 2;
        var r = new Rectangle(0, y, w, h);
        using (var b = new SolidBrush(Checked ? Theme.Accent : Theme.Border))
        using (var p = Theme.Round(r, h / 2)) g.FillPath(b, p);
        int k = h - Theme.S(6);
        int kx = Checked ? r.Right - k - Theme.S(3) : r.X + Theme.S(3);
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx, y + Theme.S(3), k, k);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(w + Theme.S(10), 0, Width - w - Theme.S(10), Height),
            Enabled ? ForeColor : Theme.Sub, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

/// <summary>가로 막대 (CPU/메모리 등)</summary>
public class Meter : Control
{
    public string Label { get; set; } = "";
    public string ValueText { get; set; } = "";
    public double Percent { get; set; }
    public bool Compact { get; set; }
    /// <summary>막대 색을 직접 (없으면 % 로 초록·주황·빨강)</summary>
    public Color? BarColor { get; set; }

    public Meter()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = Theme.S(44);
        ForeColor = Theme.Text;
    }

    public void Set(double pct, string value)
    {
        if (Math.Abs(Percent - pct) < 0.05 && ValueText == value) return; // 그대로면 다시 그리지 않음
        Percent = pct; ValueText = value; Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        var f = Compact ? Theme.Small : Theme.Base;
        int textH = Height - Theme.S(Compact ? 8 : 12);
        TextRenderer.DrawText(g, Label, f, new Rectangle(0, 0, Width / 2, textH), Theme.Sub, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, ValueText, f, new Rectangle(Width / 3, 0, Width - Width / 3, textH), ForeColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        int bh = Theme.S(Compact ? 5 : 7);
        var bar = new Rectangle(0, Height - bh - 1, Width - 1, bh);
        using (var b = new SolidBrush(Theme.Border)) using (var p = Theme.Round(bar, bh / 2)) g.FillPath(b, p);
        int w = (int)(bar.Width * Math.Clamp(Percent, 0, 100) / 100.0);
        if (w > bh)
        {
            using var b = new SolidBrush(BarColor ?? Theme.Level(Percent));
            using var p = Theme.Round(new Rectangle(bar.X, bar.Y, w, bh), bh / 2);
            g.FillPath(b, p);
        }
    }
}

/// <summary>동그란 게이지</summary>
public class Gauge : Control
{
    public string Label { get; set; } = "";
    public string Sub { get; set; } = "";
    public double Percent { get; set; }

    public Gauge()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = Theme.S(170);
    }

    public void Set(double pct, string sub) { Percent = pct; Sub = sub; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        int size = Math.Min(Width, Height - Theme.S(36)) - Theme.S(16);
        if (size < 20) return;
        var r = new Rectangle((Width - size) / 2, Theme.S(8), size, size);
        int pw = Theme.S(11);
        r.Inflate(-pw / 2, -pw / 2);
        using (var pen = new Pen(Theme.Border, pw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(pen, r, 135, 270);
        float sweep = (float)(270 * Math.Clamp(Percent, 0, 100) / 100.0);
        if (sweep > 1)
            using (var pen = new Pen(Theme.Level(Percent), pw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, r, 135, sweep);
        TextRenderer.DrawText(g, $"{Percent:0}%", Theme.Huge, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        var lr = new Rectangle(0, r.Bottom - Theme.S(4), Width, Theme.S(22));
        TextRenderer.DrawText(g, Label, Theme.Bold, lr, Theme.Text, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, Sub, Theme.Small, new Rectangle(0, lr.Bottom, Width, Theme.S(20)), Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>
/// 세로로 자식들을 쌓는 패널 (가로 폭은 꽉 채움). Label 은 줄바꿈 높이 자동 계산.
/// scroll=true 이면 스크롤을 직접 관리합니다 (Windows 자동 스크롤을 쓰지 않아서 위치가 저절로 움직이지 않음).
/// </summary>
public class Stack : Panel
{
    public int Gap { get; set; } = Theme.S(10);
    bool _inLayout;
    readonly bool _scroll;
    readonly ThinScrollBar _bar;
    /// <summary>스크롤 영역의 내용 판: 스크롤할 때는 이 판 하나만 옮김 (Windows 가 화면을 통째로 밀어서 빠르고 안 깨짐)</summary>
    readonly ScrollHost _inner;
    bool _big; // 내용이 Windows 창 높이 한계(약 32000px)를 넘으면 예전 방식(하나씩 옮기기)
    int _offset, _content;

    sealed class ScrollHost : Panel
    {
        public ScrollHost()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            AutoScroll = false;
        }
        protected override Point ScrollToControl(Control activeControl) => DisplayRectangle.Location;
    }

    /// <summary>자식 목록 (스크롤 영역이면 내용 판의 자식). 자식을 직접 넣고 뺄 때는 이걸 씀</summary>
    public Control.ControlCollection Children => _inner?.Controls ?? Controls;

    /// <summary>지금 스크롤 위치 (위에서 몇 픽셀 내려왔는지)</summary>
    public int ScrollOffset => _offset;
    public bool CanScroll => _scroll && _content > ClientSize.Height;

    public Stack(bool scroll = false)
    {
        // 스크롤바를 가장 먼저 만들어야 함 (아래 속성 설정이 배치 계산을 바로 부르기 때문)
        if (scroll)
        {
            _bar = new ThinScrollBar { Visible = false };
            _bar.Scrolled += v => ScrollTo(v);
        }
        _scroll = scroll;
        SuspendLayout();
        AutoScroll = false;
        Padding = scroll ? new Padding(Theme.S(24), Theme.S(20), Theme.S(24), Theme.S(24)) : Padding.Empty;
        BackColor = Theme.Bg;
        DoubleBuffered = true;
        if (scroll)
        {
            _inner = new ScrollHost { BackColor = BackColor, Location = Point.Empty };
            Controls.Add(_inner);
        }
        if (_bar != null) { Controls.Add(_bar); _bar.BringToFront(); }
        ResumeLayout(false);
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        if (_inner != null) _inner.BackColor = BackColor;
    }

    public T Add<T>(T c) where T : Control { Children.Add(c); _bar?.BringToFront(); return c; }

    static readonly LabelHeights _labelH = new();
    sealed class LabelHeights
    {
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<Label, Box> _t = new();
        sealed class Box { public (string, Font, int) Key; public int H; }
        public bool TryGetValue(Label l, out ((string, Font, int) key, int h) v)
        {
            if (_t.TryGetValue(l, out var b)) { v = (b.Key, b.H); return true; }
            v = default; return false;
        }
        public void AddOrUpdate(Label l, ((string, Font, int) key, int h) v) => _t.AddOrUpdate(l, new Box { Key = v.key, H = v.h });
    }

    IEnumerable<Control> Items => _inner != null ? _inner.Controls.Cast<Control>() : Controls.Cast<Control>().Where(c => c != _bar);

    static int HeightOf(Control c, int w)
    {
        if (!c.Visible) return 0;
        switch (c)
        {
            case Stack s: return s.Measure(w);
            case Theme.ButtonGrid g: return g.HeightFor(w);
            case Label l:
                // 글·글꼴·폭이 같으면 지난번 잰 높이를 그대로 씀 (글이 많은 화면에서 배치가 빨라짐)
                var key = (l.Text ?? "", l.Font, w);
                if (_labelH.TryGetValue(l, out var cached) && cached.key.Equals(key)) return cached.h;
                var sz = TextRenderer.MeasureText(string.IsNullOrEmpty(l.Text) ? " " : l.Text, l.Font, new Size(w, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                int lh = sz.Height + Theme.S(2);
                _labelH.AddOrUpdate(l, (key, lh));
                return lh;
            case FlowLayoutPanel f:
                int bottom = 0;
                int x = 0, rowTop = 0, rowH = 0;
                foreach (Control ch in f.Controls)
                {
                    if (!ch.Visible) continue;
                    int cw = ch.Width + ch.Margin.Horizontal, chh = ch.Height + ch.Margin.Vertical;
                    if (x > 0 && x + cw > w) { rowTop += rowH; x = 0; rowH = 0; }
                    x += cw; rowH = Math.Max(rowH, chh);
                    bottom = rowTop + rowH;
                }
                return bottom;
            default: return c.Height;
        }
    }

    public int Measure(int width)
    {
        int w = width - Padding.Horizontal;
        int y = Padding.Top;
        bool any = false;
        foreach (Control c in Items)
        {
            if (!c.Visible) continue;
            if (any) y += Gap;
            y += HeightOf(c, w);
            any = true;
        }
        return y + Padding.Bottom;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_inLayout) return;
        _inLayout = true;
        try
        {
            int full = ClientSize.Width;
            if (full <= 0) return;
            int barW = _scroll ? Theme.S(10) : 0;
            // 내용 높이를 먼저 재서 스크롤바가 필요한지 결정 (필요하면 그 폭만큼 내용을 좁힘)
            int content = _scroll ? Measure(full - barW) : 0;
            bool needBar = _scroll && content > ClientSize.Height;
            int w = full - Padding.Horizontal - (needBar ? barW : 0);
            if (w <= 0) return;
            if (_scroll)
            {
                _content = content;
                int max = Math.Max(0, content - ClientSize.Height);
                if (_offset > max) _offset = max;   // 내용이 줄었을 때만 당김 (그 밖에는 위치 유지)
                if (_offset < 0) _offset = 0;
                _big = content > 30000;
            }
            // 내용 판을 쓰면 자식은 판 안에서 고정 위치, 판만 위로 옮김
            int y = Padding.Top - (_scroll && _big ? _offset : 0);
            bool any = false;
            if (_inner != null) _inner.SuspendLayout();
            foreach (Control c in Items)
            {
                if (!c.Visible) continue;
                if (any) y += Gap;
                int h = HeightOf(c, w);
                var r = new Rectangle(Padding.Left, y, w, h);
                if (c.Bounds != r) c.Bounds = r;
                y += h;
                any = true;
            }
            if (_inner != null)
            {
                var ib = _big
                    ? new Rectangle(0, 0, full - (needBar ? barW : 0), ClientSize.Height)
                    : new Rectangle(0, -_offset, full - (needBar ? barW : 0), Math.Max(ClientSize.Height, content));
                if (_inner.Bounds != ib) _inner.Bounds = ib;
                _inner.ResumeLayout(false);
            }
            if (_scroll && _bar != null)
            {
                _bar.Visible = needBar;
                _bar.Bounds = new Rectangle(full - barW, 0, barW, ClientSize.Height);
                _bar.Set(_offset, _content, ClientSize.Height);
            }
        }
        finally { _inLayout = false; }
    }

    /// <summary>원하는 위치로 스크롤</summary>
    public void ScrollTo(int y)
    {
        if (!_scroll) return;
        int max = Math.Max(0, _content - ClientSize.Height);
        y = Math.Clamp(y, 0, max);
        if (y == _offset) return;
        _offset = y;
        if (_inner != null && !_big)
        {
            // 판 하나만 옮김: 자식 수백 개를 다시 배치·그리지 않음
            _inner.Top = -_offset;
            _bar?.Set(_offset, _content, ClientSize.Height);
            Update();
            return;
        }
        PerformLayout();
        Invalidate(true);
    }

    public void ScrollBy(int dy) => ScrollTo(_offset + dy);

    /// <summary>자식 컨트롤이 보이도록 스크롤</summary>
    public void ScrollIntoView(Control c)
    {
        if (!_scroll || c == null || c.Parent == null) return;
        if (_inner != null)
        {
            int y = _inner.PointToClient(c.Parent.PointToScreen(c.Location)).Y;
            ScrollTo(y + (_big ? _offset : 0) - Theme.S(10));
            return;
        }
        ScrollTo(c.Top + _offset - Theme.S(10));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_scroll) ScrollBy(-e.Delta / 120 * Theme.S(70));
        else base.OnMouseWheel(e);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); PerformLayout(); }

    /// <summary>자식이 선택될 때 Windows 가 스크롤을 옮기지 않게</summary>
    protected override Point ScrollToControl(Control activeControl) => DisplayRectangle.Location;

    public void Relayout()
    {
        PerformLayout();
        if (Parent is Stack s) s.Relayout();
    }
}

/// <summary>테마에 맞는 얇은 세로 스크롤바</summary>
public sealed class ThinScrollBar : Control
{
    int _value, _total, _view;
    bool _drag, _hover;
    int _dragStartY, _dragStartValue;
    public event Action<int> Scrolled;

    public ThinScrollBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Default;
    }

    public void Set(int value, int total, int view)
    {
        if (_value == value && _total == total && _view == view) return;
        _value = value; _total = total; _view = view;
        Invalidate();
    }

    Rectangle Thumb
    {
        get
        {
            if (_total <= _view || _total <= 0) return Rectangle.Empty;
            int h = Math.Max(Theme.S(30), Height * _view / _total);
            int y = (int)((long)(Height - h) * _value / Math.Max(1, _total - _view));
            return new Rectangle(Theme.S(2), y, Width - Theme.S(4), h);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        var t = Thumb;
        if (t.IsEmpty) return;
        using var b = new SolidBrush(_drag || _hover ? Theme.Sub : Theme.Border);
        using var p = Theme.Round(t, Math.Max(1, t.Width / 2));
        g.FillPath(b, p);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var t = Thumb;
        if (t.Contains(e.Location)) { _drag = true; _dragStartY = e.Y; _dragStartValue = _value; Capture = true; }
        else if (!t.IsEmpty) Scrolled?.Invoke(_value + (e.Y < t.Top ? -_view : _view) * 9 / 10); // 빈 곳 클릭: 한 화면씩
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_drag) return;
        var t = Thumb;
        int range = Math.Max(1, Height - t.Height);
        Scrolled?.Invoke(_dragStartValue + (int)((long)(e.Y - _dragStartY) * (_total - _view) / range));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = false; Capture = false; Invalidate();
    }
}

/// <summary>둥근 테두리가 있는 카드</summary>
public class Card : Stack
{
    public Card() : base(false)
    {
        BackColor = Theme.Card;
        Padding = new Padding(Theme.S(16), Theme.S(14), Theme.S(16), Theme.S(14));
        Gap = Theme.S(8);
    }

    public Card(string title, string note = null) : this()
    {
        if (title != null) Add(Theme.Header(title));
        if (note != null) Add(Theme.Note(note));
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(BackColor);
        using var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(10));
        g.FillPath(b, p);
    }
}

/// <summary>어두운 테마 목록</summary>
public class DarkList : ListView
{
    public DarkList(params (string title, int width)[] cols)
    {
        View = View.Details; FullRowSelect = true; HideSelection = false; GridLines = false;
        BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Base; BorderStyle = BorderStyle.None;
        OwnerDraw = true; DoubleBuffered = true; MultiSelect = true; ShowItemToolTips = true;
        HeaderStyle = ColumnHeaderStyle.Nonclickable;
        foreach (var (t, w) in cols) Columns.Add(t, Theme.S(w));
        _designed = Columns.Cast<ColumnHeader>().Select(c => c.Width).ToArray();
        Height = Theme.S(260);
        // 사용자가 칸 경계를 끌어 너비를 바꾸면 그 칸은 자동 맞춤에서 빼고, SaveKey 가 있으면 기억
        ColumnWidthChanged += (_, e) =>
        {
            if (_fitting || e.ColumnIndex >= Columns.Count - 1) return;
            _userSized.Add(e.ColumnIndex);
            SaveWidths();
        };
        DrawColumnHeader += (_, e) =>
        {
            using var b = new SolidBrush(Theme.Card);
            e.Graphics.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Theme.Bold, Rectangle.Inflate(e.Bounds, -Theme.S(6), 0), Theme.Sub,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
        DrawItem += (_, e) => e.DrawDefault = false;
        DrawSubItem += (_, e) =>
        {
            bool sel = e.Item.Selected;
            using (var b = new SolidBrush(sel ? Theme.AccentDark : (e.ItemIndex % 2 == 0 ? Theme.Panel : Theme.Bg)))
                e.Graphics.FillRectangle(b, e.Bounds);
            var r = Rectangle.Inflate(e.Bounds, -Theme.S(6), 0);
            if (e.ColumnIndex == 0 && SmallImageList != null && e.Item.ImageIndex >= 0 && e.Item.ImageIndex < SmallImageList.Images.Count)
            {
                int s = SmallImageList.ImageSize.Height;
                e.Graphics.DrawImage(SmallImageList.Images[e.Item.ImageIndex], r.X, r.Y + (r.Height - s) / 2, s, s);
                r.X += s + Theme.S(6); r.Width -= s + Theme.S(6);
            }
            if (e.ColumnIndex == 0 && CheckBoxes)
            {
                var cb = new Rectangle(r.X, r.Y + (r.Height - Theme.S(14)) / 2, Theme.S(14), Theme.S(14));
                ControlPaint.DrawCheckBox(e.Graphics, cb, (e.Item.Checked ? ButtonState.Checked : ButtonState.Normal) | ButtonState.Flat);
                r.X += Theme.S(20); r.Width -= Theme.S(20);
            }
            var color = sel ? Theme.OnAccent : e.SubItem.ForeColor == SystemColors.WindowText || e.SubItem.ForeColor.IsEmpty ? Theme.Text : e.SubItem.ForeColor;
            if (!sel && e.ColumnIndex == 0 && e.Item.ForeColor != SystemColors.WindowText && !e.Item.ForeColor.IsEmpty) color = e.Item.ForeColor;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, r, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        if (CheckBoxes) { }
    }

    public void FillLastColumn()
    {
        if (Columns.Count == 0) return;
        int used = 0;
        for (int i = 0; i < Columns.Count - 1; i++) used += Columns[i].Width;
        bool f = _fitting; _fitting = true;
        try { Columns[^1].Width = Math.Max(Theme.S(80), ClientSize.Width - used - 2); }
        finally { _fitting = f; }
    }

    readonly int[] _designed;
    readonly HashSet<int> _userSized = new();
    bool _fitting;
    string _saveKey;

    /// <summary>목록을 다 채우면(EndUpdate) 글자가 잘리지 않게 칸 너비를 자동으로 맞춤 (처음 정한 너비보다 좁히지 않음)</summary>
    public bool AutoFit { get; set; } = true;

    /// <summary>칸 너비를 기억할 이름 (사용자가 끌어서 바꾼 너비를 다음에 열 때도 씀)</summary>
    public string SaveKey
    {
        get => _saveKey;
        set
        {
            _saveKey = value;
            var st = AppHost.Current?.S;
            if (st?.ListWidths == null || value == null || !st.ListWidths.TryGetValue(value, out var ws)) return;
            _fitting = true;
            try { for (int i = 0; i < Math.Min(ws.Length, Columns.Count - 1); i++) if (ws[i] > 0) { Columns[i].Width = ws[i]; _userSized.Add(i); } }
            finally { _fitting = false; }
        }
    }

    void SaveWidths()
    {
        var h = AppHost.Current;
        if (_saveKey == null || h?.S == null) return;
        h.S.ListWidths ??= new();
        h.S.ListWidths[_saveKey] = Enumerable.Range(0, Columns.Count).Select(i => _userSized.Contains(i) ? Columns[i].Width : -1).ToArray();
        h.Save();
    }

    /// <summary>끌어서 바꾼 너비를 잊고 자동 맞춤으로</summary>
    public void ResetWidths()
    {
        _userSized.Clear();
        if (_saveKey != null && AppHost.Current?.S?.ListWidths is { } d && d.Remove(_saveKey)) AppHost.Current.Save();
        _fitting = true;
        try { for (int i = 0; i < Columns.Count && i < _designed.Length; i++) Columns[i].Width = _designed[i]; }
        finally { _fitting = false; }
        FitColumns();
    }

    public new void EndUpdate() { base.EndUpdate(); if (AutoFit) FitColumns(); }

    /// <summary>머리줄·칸 글자 길이를 재서 잘리지 않게 넓힘 (처음 너비 ~ 2.5배, 마지막 칸은 남은 너비)</summary>
    public void FitColumns()
    {
        if (Columns.Count == 0 || IsDisposed) return;
        _fitting = true;
        try
        {
            int pad = Theme.S(16);
            var rows = Items.Cast<ListViewItem>().Take(400).ToList();
            for (int c = 0; c < Columns.Count - 1; c++)
            {
                if (_userSized.Contains(c)) continue;
                int need = TextRenderer.MeasureText(Columns[c].Text, Theme.Bold).Width + pad;
                foreach (var it in rows)
                {
                    if (c >= it.SubItems.Count) continue;
                    var t = it.SubItems[c].Text;
                    if (string.IsNullOrEmpty(t)) continue;
                    int w = TextRenderer.MeasureText(t, Font).Width + pad + (c == 0 && CheckBoxes ? Theme.S(20) : 0) + (c == 0 && SmallImageList != null ? SmallImageList.ImageSize.Width + Theme.S(6) : 0);
                    if (w > need) need = w;
                }
                int min = c < _designed.Length ? _designed[c] : Theme.S(60);
                Columns[c].Width = Math.Clamp(need, min, Math.Max(min, Math.Min((int)(min * 2.5), Theme.S(560))));
            }
        }
        finally { _fitting = false; }
        FillLastColumn();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); FillLastColumn(); }
}

/// <summary>배터리 모양 진행 표시: 진행률만큼 차오르고 가운데 숫자. 진행률을 모르면 빛이 왔다 갔다</summary>
public sealed class BatteryGauge : Control
{
    int _percent = -1;
    bool _done;
    float _phase;
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 60 };

    public BatteryGauge()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _anim.Tick += (_, _) => { _phase = (_phase + 0.035f) % 1.6f; Invalidate(); };
    }

    /// <summary>percent: 0~100, -1 = 알 수 없음. done = 끝남(초록 꽉 참)</summary>
    public void Set(int percent, bool done = false)
    {
        _done = done;
        _percent = done ? 100 : percent;
        _anim.Enabled = Visible && !done && percent < 0;
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _anim.Enabled = Visible && !_done && _percent < 0;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        int nub = Theme.S(4);
        var body = new Rectangle(Theme.S(2), Theme.S(4), Width - nub - Theme.S(5), Height - Theme.S(8));
        if (body.Width < 10 || body.Height < 6) return;
        var fillColor = _done ? Theme.Good : _percent >= 0 ? (_percent >= 100 ? Theme.Good : Theme.Accent) : Theme.Accent;
        // 몸통
        using (var bg = new SolidBrush(Theme.Bg)) using (var p = Theme.Round(body, Theme.S(4))) g.FillPath(bg, p);
        // 채움
        var inner = Rectangle.Inflate(body, -Theme.S(2), -Theme.S(2));
        g.SetClip(inner);
        if (_percent >= 0)
        {
            int w = (int)(inner.Width * _percent / 100.0);
            if (w > 0)
                using (var b = new SolidBrush(fillColor)) using (var p = Theme.Round(new Rectangle(inner.X, inner.Y, w, inner.Height), Theme.S(2))) g.FillPath(b, p);
            // 칸 나눔 (배터리 눈금 5칸)
            using var sep = new Pen(Theme.Bg, Math.Max(1, Theme.S(1)));
            for (int i = 1; i < 5; i++) { int x = inner.X + inner.Width * i / 5; g.DrawLine(sep, x, inner.Y, x, inner.Bottom); }
        }
        else
        {
            // 알 수 없음: 빛 줄기가 왼쪽에서 오른쪽으로
            int sw = inner.Width / 3;
            int x = inner.X + (int)((inner.Width + sw) * (_phase / 1.6f)) - sw;
            using var lb = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(x, inner.Y, Math.Max(2, sw), inner.Height),
                Color.FromArgb(0, fillColor), fillColor, 0f);
            lb.SetBlendTriangularShape(0.5f);
            g.FillRectangle(lb, x, inner.Y, sw, inner.Height);
        }
        g.ResetClip();
        // 테두리 + 꼭지
        using (var pen = new Pen(_done ? Theme.Good : Theme.Sub, Math.Max(1, Theme.S(1)))) using (var p = Theme.Round(body, Theme.S(4))) g.DrawPath(pen, p);
        using (var nb = new SolidBrush(_done ? Theme.Good : Theme.Sub))
            g.FillRectangle(nb, body.Right + Theme.S(1), body.Y + body.Height / 3, nub - Theme.S(1), body.Height / 3);
        // 숫자
        var text = _percent >= 0 ? $"{_percent}%" : "…";
        using var f = new Font("Malgun Gothic", 8.5f * Theme.FontScale, FontStyle.Bold);
        var r = body;
        TextRenderer.DrawText(g, text, f, new Rectangle(r.X + 1, r.Y + 1, r.Width, r.Height), Color.FromArgb(110, 0, 0, 0), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, text, f, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void Dispose(bool disposing) { if (disposing) _anim.Dispose(); base.Dispose(disposing); }
}
