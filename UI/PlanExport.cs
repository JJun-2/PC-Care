using System.Drawing.Drawing2D;
using PcCare.Core;
using System.Drawing.Printing;
using PcCare.Services;

namespace PcCare.UI;

/// <summary>일정 내보내기: 한 달 달력 그림(PNG)·인쇄(PDF 는 'Microsoft Print to PDF' 프린터로)·엑셀(CSV)</summary>
public static class PlanExport
{
    static readonly string Wd = "일월화수목금토";

    /// <summary>흰 바탕 한 달 달력 (인쇄·그림용). 날짜 칸마다 일정 (시간·제목, 끝낸 것 ✔)</summary>
    public static void DrawMonth(Graphics g, Rectangle r, DateTime month, PlannerService P)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using var bg = new SolidBrush(Color.White); g.FillRectangle(bg, r);
        float u = r.Width / 1400f; // 크기 기준
        using var fTitle = new Font("맑은 고딕", 26 * u, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fHead = new Font("맑은 고딕", 15 * u, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fDay = new Font("맑은 고딕", 15 * u, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fItem = new Font("맑은 고딕", 12.5f * u, FontStyle.Regular, GraphicsUnit.Pixel);
        using var fSmall = new Font("맑은 고딕", 11 * u, FontStyle.Regular, GraphicsUnit.Pixel);
        var black = Color.FromArgb(30, 30, 30); var gray = Color.FromArgb(140, 140, 140); var red = Color.FromArgb(210, 50, 50); var blue = Color.FromArgb(40, 90, 200);
        int pad = (int)(24 * u);
        TextRenderer.DrawText(g, $"{month:yyyy년 M월}", fTitle, new Point(r.X + pad, r.Y + pad), black, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, $"PC Care 일정 · {DateTime.Now:yyyy-MM-dd HH:mm} 출력", fSmall, new Rectangle(r.X, r.Y + pad, r.Width - pad, (int)(30 * u)), gray, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        int top = r.Y + pad + (int)(48 * u);
        int headH = (int)(28 * u);
        var first = new DateTime(month.Year, month.Month, 1);
        int lead = (int)first.DayOfWeek;
        int days = DateTime.DaysInMonth(month.Year, month.Month);
        int rows = (lead + days + 6) / 7;
        int cw = (r.Width - pad * 2) / 7, ch = (r.Bottom - pad - top - headH) / rows;
        for (int c = 0; c < 7; c++)
            TextRenderer.DrawText(g, Wd[c].ToString(), fHead, new Rectangle(r.X + pad + c * cw, top, cw, headH), c == 0 ? red : c == 6 ? blue : black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        using var line = new Pen(Color.FromArgb(200, 200, 200), Math.Max(1, u));
        int gy = top + headH;
        for (int i = 0; i < rows * 7; i++)
        {
            int day = i - lead + 1;
            var cell = new Rectangle(r.X + pad + (i % 7) * cw, gy + (i / 7) * ch, cw, ch);
            g.DrawRectangle(line, cell);
            if (day < 1 || day > days) continue;
            var d = new DateTime(month.Year, month.Month, day);
            var hol = PlannerService.Holiday(d);
            var dc = i % 7 == 0 || hol != null ? red : i % 7 == 6 ? blue : black;
            if (d == DateTime.Today) using (var tb = new SolidBrush(Color.FromArgb(235, 242, 255))) g.FillRectangle(tb, Rectangle.Inflate(cell, -1, -1));
            TextRenderer.DrawText(g, day.ToString(), fDay, new Point(cell.X + (int)(6 * u), cell.Y + (int)(4 * u)), dc, TextFormatFlags.NoPrefix);
            int y = cell.Y + (int)(26 * u);
            if (hol != null) { TextRenderer.DrawText(g, hol, fSmall, new Rectangle(cell.X + (int)(34 * u), cell.Y + (int)(6 * u), cell.Width - (int)(38 * u), (int)(18 * u)), red, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix); }
            int lh = (int)(18 * u);
            var items = P.On(d);
            int room = Math.Max(0, (cell.Bottom - y - (int)(4 * u)) / lh);
            for (int k = 0; k < items.Count && k < room; k++)
            {
                var it = items[k];
                if (k == room - 1 && items.Count > room) { TextRenderer.DrawText(g, $"… 외 {items.Count - k}개", fSmall, new Point(cell.X + (int)(6 * u), y), gray, TextFormatFlags.NoPrefix); break; }
                using (var kb = new SolidBrush(PlannerDashboard.KindColor(it.Kind))) g.FillRectangle(kb, cell.X + (int)(4 * u), y + (int)(3 * u), Math.Max(2, (int)(3 * u)), lh - (int)(6 * u));
                var txt = (it.Done ? "✔ " : "") + (it.HasTime ? it.Time + " " : "") + it.Title + (it.Checks.Count > 0 ? " " + it.ChecksText : "");
                TextRenderer.DrawText(g, txt, fItem, new Rectangle(cell.X + (int)(10 * u), y, cell.Width - (int)(12 * u), lh), it.Done ? gray : it.Priority >= 3 ? red : black, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += lh;
            }
        }
    }

    public static void SavePng(IWin32Window owner, DateTime month, PlannerService P)
    {
        using var d = new SaveFileDialog { Filter = "PNG 그림|*.png", FileName = $"PC Care 달력 {month:yyyy-MM}.png", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (d.ShowDialog(owner) != DialogResult.OK) return;
        using var bmp = new Bitmap(2800, 1980); // A4 가로 비율
        using (var g = Graphics.FromImage(bmp)) DrawMonth(g, new Rectangle(0, 0, bmp.Width, bmp.Height), month, P);
        bmp.Save(d.FileName, System.Drawing.Imaging.ImageFormat.Png);
        Shell.OpenFolder(Path.GetDirectoryName(d.FileName)!);
    }

    /// <summary>인쇄 (프린터를 'Microsoft Print to PDF' 로 고르면 PDF 파일)</summary>
    public static void Print(IWin32Window owner, DateTime month, PlannerService P)
    {
        using var doc = new PrintDocument { DocumentName = $"PC Care 달력 {month:yyyy-MM}" };
        doc.DefaultPageSettings.Landscape = true;
        doc.PrintPage += (_, e) => { DrawMonth(e.Graphics!, e.MarginBounds, month, P); e.HasMorePages = false; };
        using var pd = new PrintDialog { Document = doc, UseEXDialog = true };
        // PDF 프린터가 있으면 먼저 골라 둠
        foreach (string pr in PrinterSettings.InstalledPrinters)
            if (pr.Contains("PDF", StringComparison.OrdinalIgnoreCase)) { doc.PrinterSettings.PrinterName = pr; break; }
        if (pd.ShowDialog(owner) != DialogResult.OK) return;
        doc.DefaultPageSettings.Landscape = true;
        try { doc.Print(); }
        catch (Exception ex) { DarkDialog.Info(owner, "인쇄", "인쇄하지 못했습니다: " + ex.Message); }
    }

    /// <summary>엑셀에서 바로 열리는 CSV (한글 깨지지 않게 UTF-8 BOM)</summary>
    public static void SaveCsv(IWin32Window owner, IEnumerable<PlanItem> items, string name)
    {
        using var d = new SaveFileDialog { Filter = "CSV (엑셀)|*.csv", FileName = $"PC Care 일정 {name}.csv", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (d.ShowDialog(owner) != DialogResult.OK) return;
        static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"").Replace("\r", "") + "\"";
        var sb = new StringBuilder();
        sb.AppendLine("날짜,요일,시간,제목,분류,중요도,완료,완료한 때,알람,반복,체크리스트,메모");
        foreach (var i in items.OrderBy(i => i.Date).ThenBy(i => i.Due))
        {
            var alarm = !i.Alarm ? "" : i.AlarmBefore == 0 ? "정각" : i.AlarmBefore >= 1440 ? "하루 전" : $"{i.AlarmBefore}분 전";
            var checks = string.Join(" / ", i.Checks.Select(c => (c.Done ? "[v] " : "[ ] ") + c.Text));
            sb.AppendLine(string.Join(",", i.Date.ToString("yyyy-MM-dd"), Wd[(int)i.Date.DayOfWeek].ToString(), i.HasTime ? i.Time : "하루 종일",
                Q(i.Title), Q(i.Kind), i.PriorityName, i.Done ? "완료" : "", i.DoneAt?.ToString("yyyy-MM-dd HH:mm") ?? "", alarm,
                i.Repeat switch { "daily" => "매일", "weekly" => "매주", "monthly" => "매달", _ => "" }, Q(checks), Q(i.Note)));
        }
        File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true));
        Shell.OpenFolder(Path.GetDirectoryName(d.FileName)!);
    }
}

/// <summary>엑셀(.xlsx)·워드(.docx) 내보내기 (파일 고르기 창 포함)</summary>
public static class PlanOfficeExport
{
    static string Pick(IWin32Window owner, string filter, string name)
    {
        using var d = new SaveFileDialog { Filter = filter, FileName = name, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
    }

    public static void Xlsx(IWin32Window owner, IEnumerable<PlanItem> items, PlannerService p, string name, bool withDDays = true)
    {
        var f = Pick(owner, "엑셀 통합 문서|*.xlsx", $"PC Care 일정 {name}.xlsx");
        if (f == null) return;
        try { PlanOffice.SaveXlsx(f, items.ToList(), withDDays ? p.Data.DDays : null, p, name.Replace("_", " ")); Log.Act("일정 엑셀로 내보냄: " + Path.GetFileName(f)); Shell.Open(f); }
        catch (IOException ex) { DarkDialog.Info(owner, "내보내기", "저장하지 못했습니다. 같은 파일이 엑셀에 열려 있으면 닫고 다시 하세요.\n" + ex.Message); }
    }

    public static void Docx(IWin32Window owner, IEnumerable<PlanItem> items, string name)
    {
        var f = Pick(owner, "워드 문서|*.docx", $"PC Care 일정 {name}.docx");
        if (f == null) return;
        try { PlanOffice.SaveDocx(f, items.ToList(), name); Log.Act("일정 워드로 내보냄: " + Path.GetFileName(f)); Shell.Open(f); }
        catch (IOException ex) { DarkDialog.Info(owner, "내보내기", "저장하지 못했습니다. 같은 파일이 워드에 열려 있으면 닫고 다시 하세요.\n" + ex.Message); }
    }

    /// <summary>내보내기 메뉴 (이 달 · 올해 · 전체 × 엑셀 · 워드 · CSV)</summary>
    public static void AddMenu(ToolStripItemCollection items, IWin32Window owner, PlannerService p, DateTime month)
    {
        var sets = new (string name, Func<IEnumerable<PlanItem>> get)[]
        {
            ($"{month:yyyy년 M월}", () => p.Data.Items.Where(i => i.Date.Year == month.Year && i.Date.Month == month.Month)),
            ($"{month:yyyy}년 전체", () => p.Data.Items.Where(i => i.Date.Year == month.Year)),
            ("모든 일정", () => p.Data.Items),
        };
        var x = new ToolStripMenuItem("엑셀(.xlsx)로 내보내기") { ToolTipText = "일정 표 + 월별·년별·분류별 요약 + 디데이 시트. 머리줄 고정·거르기(필터)가 켜진 채로 열립니다." };
        var w = new ToolStripMenuItem("워드(.docx)로 내보내기") { ToolTipText = "월별 요약 표와 달마다 일정 표(시간·분류·상태·메모·체크리스트)가 든 문서. 가로 A4." };
        var c = new ToolStripMenuItem("CSV 로 내보내기 (예전 방식)");
        foreach (var (name, get) in sets)
        {
            var n = name; var g = get;
            var file = n.Replace(" ", "_");
            x.DropDownItems.Add(n, null, (_, _) => Xlsx(owner, g(), p, file));
            w.DropDownItems.Add(n, null, (_, _) => Docx(owner, g(), n));
            c.DropDownItems.Add(n, null, (_, _) => PlanExport.SaveCsv(owner, g(), file));
        }
        items.Add(x); items.Add(w); items.Add(c);
    }
}
