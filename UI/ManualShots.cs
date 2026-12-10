using System.Drawing.Imaging;
using PcCare.Core;
using PcCare.UI.Pages;

namespace PcCare.UI;

/// <summary>그림 설명서용 화면 캡처 하나: 그림 + 번호 붙인 버튼 설명</summary>
public sealed class Shot
{
    public Bitmap Image;
    public List<(int n, string label, string tip)> Legend = new();
}

/// <summary>
/// 사용 설명서를 그림으로: 각 화면을 이 PC 에서 실제로 만들어(보이지 않는 창에서) 찍고,
/// 주요 버튼·스위치에 ①②③ 번호를 그려 설명을 붙입니다. 사용자 PC 의 실제 모습(테마·글자 크기 포함) 그대로 나옵니다.
/// </summary>
public static class ManualShots
{
    static readonly Dictionary<string, Shot> Cache = new();
    /// <summary>그림 새로 찍기: 메모리·디스크에 저장해 둔 그림을 모두 지움</summary>
    public static void Clear()
    {
        foreach (var s in Cache.Values) s.Image?.Dispose();
        Cache.Clear();
        try { if (Directory.Exists(DiskRoot)) Directory.Delete(DiskRoot, true); } catch { }
    }

    // ---- 디스크 보관: 버전·테마·강조색·글자 크기가 같으면 다시 찍지 않고 파일에서 바로 불러옴 (설명서가 빨리 열림)
    static string DiskRoot => Path.Combine(AppInfo.DataDir, "manual-shots");
    static string DiskKey(AppHost h) => $"{AppInfo.Version}_{h.S.ThemeMode}_{h.S.AccentColor}_{h.S.FontSize}_{Theme.S(100)}";
    static string DiskPath(AppHost h, string id, string ext) => Path.Combine(DiskRoot, DiskKey(h), id.Replace("@", "_") + ext);

    /// <summary>파일로 저장된 그림이 있는지 (있으면 Get 이 빠름)</summary>
    public static bool HasCached(AppHost h, string id) => id != null && (Cache.ContainsKey(id) || File.Exists(DiskPath(h, id, ".png")));

    static Shot LoadDisk(AppHost h, string id)
    {
        try
        {
            var png = DiskPath(h, id, ".png");
            if (!File.Exists(png)) return null;
            Bitmap bmp;
            using (var fs = File.OpenRead(png)) using (var tmp = new Bitmap(fs)) bmp = new Bitmap(tmp); // 파일 잠금 없이
            var s = new Shot { Image = bmp };
            var txt = DiskPath(h, id, ".txt");
            if (File.Exists(txt))
                foreach (var line in File.ReadAllLines(txt, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p.Length == 3 && int.TryParse(p[0], out var n)) s.Legend.Add((n, p[1], p[2].Replace("\\n", "\n")));
                }
            return s;
        }
        catch { return null; }
    }

    static void SaveDisk(AppHost h, string id, Shot s)
    {
        try
        {
            var dir = Path.Combine(DiskRoot, DiskKey(h));
            Directory.CreateDirectory(dir);
            // 다른 버전·테마로 찍은 예전 그림은 정리
            foreach (var d in Directory.GetDirectories(DiskRoot)) if (!d.EndsWith(DiskKey(h))) { try { Directory.Delete(d, true); } catch { } }
            s.Image.Save(DiskPath(h, id, ".png"), ImageFormat.Png);
            File.WriteAllLines(DiskPath(h, id, ".txt"), s.Legend.Select(l => $"{l.n}\t{l.label.Replace("\t", " ")}\t{l.tip.Replace("\t", " ").Replace("\n", "\\n")}"), Encoding.UTF8);
        }
        catch { }
    }

    /// <summary>화면 하나 찍기 (UI 스레드에서). 실패하면 null</summary>
    public static Shot Get(AppHost h, string pageId)
    {
        if (pageId == null) return null;
        if (Cache.TryGetValue(pageId, out var c)) return c;
        if (!pageId.StartsWith("@") && LoadDisk(h, pageId) is Shot disk) { Cache[pageId] = disk; return disk; }
        Shot s = pageId switch
        {
            "@widget" => Live(WidgetForm.Instance),
            "@calendar" => Live(CalendarWidget.Instance),
            _ => Page(h, pageId)
        };
        if (s != null) { Cache[pageId] = s; if (!pageId.StartsWith("@")) SaveDisk(h, pageId, s); }
        return s;
    }

    static Shot Live(Form f)
    {
        if (f == null || f.IsDisposed || !f.Visible) return null;
        try
        {
            var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            return Annotate(bmp, f, f);
        }
        catch { return null; }
    }

    static Shot Page(AppHost h, string id)
    {
        var feat = h.Features.Pages.FirstOrDefault(p => p.Id == id);
        if (feat == null) return null;
        Form host = null;
        Control page = null;
        try
        {
            int w = Theme.S(1000);
            page = feat.Create();
            host = new HiddenHost
            {
                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000), Size = new Size(w, Theme.S(800)), Opacity = 0, BackColor = Theme.Bg, AutoScaleMode = AutoScaleMode.None
            };
            page.Dock = DockStyle.Fill;
            host.Controls.Add(page);
            host.Show();
            // 스크롤 없이 위에서부터 한 화면 반 정도까지 보이게 키워서 찍음
            int full = page is Stack st ? st.Measure(w) : host.Height;
            host.Height = Math.Clamp(full, Theme.S(500), Theme.S(1250));
            if (page is Stack st2) st2.Relayout();
            page.PerformLayout();
            Application.DoEvents();
            var bmp = new Bitmap(page.Width, page.Height);
            page.DrawToBitmap(bmp, new Rectangle(0, 0, page.Width, page.Height));
            return Annotate(bmp, page, page);
        }
        catch (Exception ex) { Log.Warn($"설명서 캡처 {id}: {ex.Message}"); return null; }
        finally
        {
            try { host?.Close(); host?.Dispose(); } catch { }
            try { if (page != null && !page.IsDisposed) page.Dispose(); } catch { }
        }
    }

    /// <summary>버튼·스위치에 번호 동그라미를 그리고 설명 목록을 만듦 (위→아래, 왼→오른 순서, 최대 10개)</summary>
    static Shot Annotate(Bitmap bmp, Control root, Control origin)
    {
        var found = new List<(Rectangle r, string label, string tip)>();
        void Walk(Control c)
        {
            foreach (Control ch in c.Controls)
            {
                if (!ch.Visible) continue;
                if (ch is FlatBtn or Toggle)
                {
                    var label = (ch.Text ?? "").Trim();
                    var tip = Help.Tip.GetToolTip(ch);
                    if (string.IsNullOrWhiteSpace(tip)) tip = Help.TipFor(label);
                    if (label.Length > 0 && !string.IsNullOrWhiteSpace(tip))
                    {
                        var p = origin.PointToClient(ch.PointToScreen(Point.Empty));
                        var r = new Rectangle(p, ch.Size);
                        if (r.Bottom <= bmp.Height && r.Right <= bmp.Width && r.Y >= 0 && !found.Any(f => f.label == label))
                            found.Add((r, label, tip));
                    }
                }
                Walk(ch);
            }
        }
        Walk(root);
        var pick = found.OrderBy(f => f.r.Y / Theme.S(20)).ThenBy(f => f.r.X).Take(10).ToList();
        var shot = new Shot { Image = bmp };
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(255, 196, 0), Math.Max(2, Theme.S(2)));
        using var fill = new SolidBrush(Color.FromArgb(255, 196, 0));
        using var font = new Font("Malgun Gothic", 10f * Theme.FontScale, FontStyle.Bold);
        int n = 0;
        foreach (var (r, label, tip) in pick)
        {
            n++;
            g.DrawRectangle(pen, Rectangle.Inflate(r, Theme.S(2), Theme.S(2)));
            int d = Theme.S(22);
            var cr = new Rectangle(r.X - d / 2, r.Y - d / 2, d, d);
            if (cr.X < 0) cr.X = 0; if (cr.Y < 0) cr.Y = 0;
            g.FillEllipse(fill, cr);
            TextRenderer.DrawText(g, n.ToString(), font, cr, Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            shot.Legend.Add((n, label, tip));
        }
        return shot;
    }

    public static string Circled(int n) => n is >= 1 and <= 20 ? ((char)('①' + n - 1)).ToString() : $"({n})";

    // ================================================================== 그림 설명서 (HTML)

    /// <summary>모든 항목을 찍어서 HTML 하나로 (그림은 파일 안에 들어 있어 이 파일 하나만 보내면 됨)</summary>
    public static async Task<string> BuildHtmlAsync(AppHost h, Action<int, string> progress)
    {
        var secs = Help.Manual.Where(x => x.Page != "publish" || h.IsPublisher).ToList();
        var sb = new StringBuilder();
        string E(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        sb.Append($$$"""
            <!doctype html><html lang="ko"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{{{E(AppInfo.Name)}}} 사용 설명서 {{{E(AppInfo.VersionLabel)}}}</title>
            <style>
            :root{--bg:#f5f6f8;--card:#fff;--text:#1d2026;--sub:#5d6470;--acc:#2f6fed;--line:#e3e6ea}
            @media (prefers-color-scheme:dark){:root{--bg:#15171b;--card:#1e2127;--text:#e8eaed;--sub:#a4abb6;--acc:#6ea0ff;--line:#2c3038}}
            body{margin:0;background:var(--bg);color:var(--text);font-family:"Malgun Gothic","Apple SD Gothic Neo",sans-serif;line-height:1.65}
            header{padding:28px 20px 8px;max-width:1080px;margin:auto}
            h1{margin:0 0 4px;font-size:26px} .ver{color:var(--sub)}
            nav{max-width:1080px;margin:8px auto 0;padding:0 20px;display:flex;flex-wrap:wrap;gap:6px}
            nav a{font-size:13px;padding:5px 10px;border-radius:14px;background:var(--card);border:1px solid var(--line);color:var(--text);text-decoration:none}
            section{max-width:1080px;margin:18px auto;background:var(--card);border:1px solid var(--line);border-radius:12px;padding:18px 20px}
            h2{margin:0 0 10px;font-size:20px}
            figure{margin:12px 0}
            figure img{width:100%;height:auto;border-radius:8px;border:1px solid var(--line);cursor:zoom-in}
            ol.legend{list-style:none;padding:0;margin:10px 0;display:grid;grid-template-columns:repeat(auto-fill,minmax(300px,1fr));gap:6px 18px}
            ol.legend li{font-size:14px} ol.legend b{color:#d39b00;margin-right:4px}
            pre{white-space:pre-wrap;font-family:inherit;margin:8px 0 0;color:var(--text)}
            footer{max-width:1080px;margin:24px auto 40px;padding:0 20px;color:var(--sub);font-size:13px}
            </style></head><body>
            <header><h1>{{{E(AppInfo.Name)}}} 사용 설명서</h1><div class="ver">{{{E(AppInfo.VersionLabel)}}} · {{{E(AppInfo.Author)}}} · 이 PC 의 실제 화면으로 만든 설명서 ({{{DateTime.Now:yyyy-MM-dd}}})</div></header>
            <nav>
            """);
        for (int i = 0; i < secs.Count; i++) sb.Append($"<a href=\"#s{i}\">{E(secs[i].Title)}</a>");
        sb.Append("</nav>");
        // 바탕화면 위젯·달력이 켜져 있으면 처음에 같이
        var extra = new List<(string title, string key, string text)>
        {
            ("바탕화면 위젯 (지금 모습)", "@widget", "위젯 빈 곳을 오른쪽 클릭하면 구역·버튼·크기·날씨를 바꿀 수 있습니다."),
            ("바탕화면 달력 (지금 모습)", "@calendar", "날짜를 누르면 일정·메모를 적고, 위쪽을 끌어 옮기고 모서리로 크기를 바꿉니다.")
        };
        int k = 0, total = secs.Count + extra.Count;
        foreach (var (title, key, text) in extra)
        {
            progress?.Invoke(k++ * 100 / total, title);
            await Task.Delay(30); // 화면이 멈추지 않게 잠깐씩 쉼
            var s = Get(h, key);
            if (s == null) continue;
            sb.Append($"<section><h2>{E(title)}</h2>{Fig(s)}<pre>{E(text)}</pre></section>");
        }
        for (int i = 0; i < secs.Count; i++)
        {
            var sec = secs[i];
            progress?.Invoke(k++ * 100 / total, sec.Title);
            await Task.Delay(HasCached(h, sec.Page) ? 1 : 60);
            var s = Get(h, sec.Page);
            sb.Append($"<section id=\"s{i}\"><h2>{E(sec.Title)}</h2>");
            if (s != null) sb.Append(Fig(s));
            sb.Append($"<pre>{E(System.Text.RegularExpressions.Regex.Replace(sec.Body.Trim(), @"\n[ \t]+", "\n"))}</pre></section>");
        }
        sb.Append($"<footer>그림의 노란 번호는 아래 설명 번호와 같습니다. 그림을 누르면 크게 볼 수 있습니다. 프로그램 안에서는 어느 화면에서든 F1 을 누르면 설명서가 열립니다.</footer>");
        sb.Append("<script>document.querySelectorAll('figure img').forEach(i=>i.onclick=()=>window.open(i.src));</script></body></html>");
        progress?.Invoke(100, "완료");
        return sb.ToString();

        string Fig(Shot s)
        {
            var b = new StringBuilder("<figure>");
            b.Append($"<img alt=\"화면\" src=\"data:image/jpeg;base64,{Jpeg(s.Image)}\">");
            if (s.Legend.Count > 0)
            {
                b.Append("<ol class=\"legend\">");
                foreach (var (n, label, tip) in s.Legend) b.Append($"<li><b>{Circled(n)}</b><strong>{E(label)}</strong> — {E(tip)}</li>");
                b.Append("</ol>");
            }
            return b.Append("</figure>").ToString();
        }
    }

    public static string ManualDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PC Care 설명서");
    public static string ManualFile => Path.Combine(ManualDir, "PcCare_그림설명서.html");

    /// <summary>그림 설명서를 (다시) 만들어 저장. 예전 버전 이름의 파일은 지움. 저장한 경로를 돌려줌</summary>
    public static async Task<string> SaveHtmlAsync(AppHost h, Action<int, string> progress)
    {
        var html = await BuildHtmlAsync(h, progress); // 버전·테마가 바뀌었으면 새로 찍고, 같으면 저장해 둔 그림을 씀
        Directory.CreateDirectory(ManualDir);
        File.WriteAllText(ManualFile, html, new UTF8Encoding(false));
        foreach (var old in Directory.GetFiles(ManualDir, "PcCare_그림설명서_*.html")) { try { File.Delete(old); } catch { } }
        h.S.ManualBuiltVersion = AppInfo.Version;
        h.Save();
        Log.Act("그림 설명서 만듦: " + ManualFile);
        return ManualFile;
    }

    static string Jpeg(Bitmap b)
    {
        using var ms = new MemoryStream();
        var enc = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
        using var ps = new EncoderParameters(1);
        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
        b.Save(ms, enc, ps);
        return Convert.ToBase64String(ms.ToArray());
    }
}

/// <summary>화면을 찍을 때만 쓰는 보이지 않는 창 (포커스를 빼앗지 않음)</summary>
sealed class HiddenHost : Form
{
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/; return cp; } }
}

/// <summary>그림을 크게 보는 창</summary>
public sealed class ShotViewer : Form
{
    public ShotViewer(string title, Shot s)
    {
        Text = title; Icon = AppInfo.AppIcon; BackColor = Theme.Bg; StartPosition = FormStartPosition.CenterScreen;
        var wa = Screen.PrimaryScreen!.WorkingArea;
        Size = new Size(Math.Min(wa.Width - 80, s.Image.Width + 40), Math.Min(wa.Height - 80, s.Image.Height + 60));
        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg };
        panel.Controls.Add(new PictureBox { Image = s.Image, SizeMode = PictureBoxSizeMode.AutoSize, Location = new Point(10, 10) });
        Controls.Add(panel);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }
}
