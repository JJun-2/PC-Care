using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace PcCare.Services;

/// <summary>
/// 엑셀(.xlsx)·워드(.docx) 파일을 직접 만듦 (오피스가 없어도 됨, 추가 라이브러리 없음).
/// 진짜 엑셀 차트(막대·누적 막대·가로 막대·도넛·꺾은선)도 넣음 → 엑셀·워드·한컴오피스·LibreOffice 에서 그래프로 보임
/// </summary>
public static class OfficeFiles
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string X(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) if (ch == '\t' || ch == '\n' || ch == '\r' || ch >= 0x20) sb.Append(ch); // XML 에 못 넣는 제어 문자 빼기
        return SecurityElement.Escape(sb.ToString().Replace("\r\n", "\n").Replace("\r", "\n"));
    }

    static void Put(ZipArchive z, string name, string text)
    {
        var e = z.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(text);
    }

    const string NsC = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    const string NsA = "http://schemas.openxmlformats.org/drawingml/2006/main";
    const string NsR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    const string CtChart = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";

    // ------------------------------------------------------------ 차트

    /// <summary>
    /// 차트 하나. Kind: col(세로 막대) · colStacked(누적 세로 막대) · bar(가로 막대) · doughnut(도넛) · line(꺾은선).
    /// 엑셀에서는 CatRef·ValRefs(시트 범위)를 주면 표와 이어진 '살아 있는' 차트가 됨 (값을 고치면 그래프도 바뀜)
    /// </summary>
    public sealed class Chart
    {
        public string Kind = "col", Title = "";
        public string[] Cats = Array.Empty<string>();
        public List<(string name, double[] vals, string color)> Series = new();
        public string[] PointColors;       // 도넛 조각 색
        public bool Percent;               // 값이 0~1 비율 (축·이름표를 % 로)
        public bool Labels = true;         // 값 이름표
        // 엑셀: 범위 (예: '대시보드'!$N$4:$N$9)
        public string CatRef;
        public string[] ValRefs, NameRefs;
        // 엑셀: 놓을 자리 (0부터, 칸 단위)
        public int C1, R1, C2, R2;
        // 워드: 크기 (cm)
        public double WidthCm = 12, HeightCm = 7;
    }

    static string Fill(string hex) => $"<a:solidFill><a:srgbClr val=\"{hex.TrimStart('#').ToUpperInvariant()}\"/></a:solidFill>";
    static string Num(double v) => v.ToString("R", Inv);

    static string StrCache(string[] s) =>
        $"<c:strCache><c:ptCount val=\"{s.Length}\"/>" + string.Concat(s.Select((v, i) => $"<c:pt idx=\"{i}\"><c:v>{X(v)}</c:v></c:pt>")) + "</c:strCache>";
    static string NumCache(double[] v, string fmt) =>
        $"<c:numCache><c:formatCode>{X(fmt)}</c:formatCode><c:ptCount val=\"{v.Length}\"/>" + string.Concat(v.Select((x, i) => $"<c:pt idx=\"{i}\"><c:v>{Num(x)}</c:v></c:pt>")) + "</c:numCache>";

    static string DLbls(bool val, bool pct, string fmt, string pos = null) =>
        "<c:dLbls>" + (fmt != null ? $"<c:numFmt formatCode=\"{X(fmt)}\" sourceLinked=\"0\"/>" : "") + "<c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>" +
        "<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"800\" b=\"1\"/></a:pPr><a:endParaRPr lang=\"ko-KR\"/></a:p></c:txPr>" +
        (pos != null ? $"<c:dLblPos val=\"{pos}\"/>" : "") +
        $"<c:showLegendKey val=\"0\"/><c:showVal val=\"{(val ? 1 : 0)}\"/><c:showCatName val=\"0\"/><c:showSerName val=\"0\"/><c:showPercent val=\"{(pct ? 1 : 0)}\"/><c:showBubbleSize val=\"0\"/>" +
        (pct ? "<c:showLeaderLines val=\"1\"/>" : "") + "</c:dLbls>";

    public static string ChartXml(Chart ch, bool withRefs)
    {
        string fmt = ch.Percent ? "0%" : "General";
        string Ser(int k)
        {
            var (name, vals, color) = ch.Series[k];
            var tx = withRefs && ch.NameRefs != null && k < ch.NameRefs.Length
                ? $"<c:tx><c:strRef><c:f>{X(ch.NameRefs[k])}</c:f>{StrCache(new[] { name })}</c:strRef></c:tx>"
                : $"<c:tx><c:v>{X(name)}</c:v></c:tx>";
            var cat = withRefs && ch.CatRef != null ? $"<c:cat><c:strRef><c:f>{X(ch.CatRef)}</c:f>{StrCache(ch.Cats)}</c:strRef></c:cat>" : $"<c:cat><c:strLit><c:ptCount val=\"{ch.Cats.Length}\"/>{string.Concat(ch.Cats.Select((v, i) => $"<c:pt idx=\"{i}\"><c:v>{X(v)}</c:v></c:pt>"))}</c:strLit></c:cat>";
            var val = withRefs && ch.ValRefs != null && k < ch.ValRefs.Length ? $"<c:val><c:numRef><c:f>{X(ch.ValRefs[k])}</c:f>{NumCache(vals, fmt)}</c:numRef></c:val>"
                : $"<c:val><c:numLit><c:formatCode>{X(fmt)}</c:formatCode><c:ptCount val=\"{vals.Length}\"/>{string.Concat(vals.Select((x, i) => $"<c:pt idx=\"{i}\"><c:v>{Num(x)}</c:v></c:pt>"))}</c:numLit></c:val>";
            var head = $"<c:ser><c:idx val=\"{k}\"/><c:order val=\"{k}\"/>{tx}";
            switch (ch.Kind)
            {
                case "doughnut":
                    var dpts = string.Concat((ch.PointColors ?? Array.Empty<string>()).Select((c, i) => $"<c:dPt><c:idx val=\"{i}\"/><c:bubble3D val=\"0\"/><c:spPr>{Fill(c)}<a:ln w=\"12700\"><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill></a:ln></c:spPr></c:dPt>"));
                    return head + dpts + (ch.Labels ? DLbls(false, true, null) : "") + cat + val + "</c:ser>";
                case "line":
                    return head + $"<c:spPr><a:ln w=\"28575\" cap=\"rnd\">{Fill(color)}<a:round/></a:ln></c:spPr><c:marker><c:symbol val=\"circle\"/><c:size val=\"6\"/><c:spPr>{Fill(color)}<a:ln><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill></a:ln></c:spPr></c:marker>" +
                           (ch.Labels ? DLbls(true, false, fmt, "b") : "") + cat + val + "<c:smooth val=\"0\"/></c:ser>";
                default:
                    bool stacked = ch.Kind == "colStacked";
                    return head + $"<c:spPr>{Fill(color)}</c:spPr><c:invertIfNegative val=\"0\"/>" + (ch.Labels && !stacked ? DLbls(true, false, fmt, "outEnd") : "") + cat + val + "</c:ser>";
            }
        }
        var series = string.Concat(Enumerable.Range(0, ch.Series.Count).Select(Ser));
        string plot;
        if (ch.Kind == "doughnut")
            plot = $"<c:doughnutChart><c:varyColors val=\"1\"/>{series}<c:firstSliceAng val=\"0\"/><c:holeSize val=\"55\"/></c:doughnutChart>";
        else
        {
            bool horiz = ch.Kind == "bar";
            var grid = "<c:majorGridlines><c:spPr><a:ln w=\"6350\"><a:solidFill><a:srgbClr val=\"E5E7EB\"/></a:solidFill></a:ln></c:spPr></c:majorGridlines>";
            var axLine = "<c:spPr><a:ln w=\"6350\"><a:solidFill><a:srgbClr val=\"BFC4CE\"/></a:solidFill></a:ln></c:spPr>";
            var cat = $"<c:catAx><c:axId val=\"111\"/><c:scaling><c:orientation val=\"{(horiz ? "maxMin" : "minMax")}\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"{(horiz ? "l" : "b")}\"/>" +
                      $"<c:numFmt formatCode=\"General\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/>{axLine}<c:crossAx val=\"222\"/><c:crosses val=\"autoZero\"/><c:auto val=\"1\"/><c:lblAlgn val=\"ctr\"/><c:lblOffset val=\"100\"/><c:noMultiLvlLbl val=\"0\"/></c:catAx>";
            var valAx = $"<c:valAx><c:axId val=\"222\"/><c:scaling><c:orientation val=\"minMax\"/>{(ch.Percent ? "<c:max val=\"1\"/>" : "")}<c:min val=\"0\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"{(horiz ? "b" : "l")}\"/>{grid}" +
                        $"<c:numFmt formatCode=\"{(ch.Percent ? "0%" : "0")}\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/><c:spPr><a:ln><a:noFill/></a:ln></c:spPr><c:crossAx val=\"111\"/><c:crosses val=\"{(horiz ? "max" : "autoZero")}\"/><c:crossBetween val=\"between\"/></c:valAx>";
            if (ch.Kind == "line")
                plot = $"<c:lineChart><c:grouping val=\"standard\"/><c:varyColors val=\"0\"/>{series}<c:marker val=\"1\"/><c:axId val=\"111\"/><c:axId val=\"222\"/></c:lineChart>" + cat + valAx;
            else
            {
                bool stacked = ch.Kind == "colStacked";
                plot = $"<c:barChart><c:barDir val=\"{(horiz ? "bar" : "col")}\"/><c:grouping val=\"{(stacked ? "stacked" : "clustered")}\"/><c:varyColors val=\"0\"/>{series}" +
                       $"<c:gapWidth val=\"{(stacked ? 50 : 70)}\"/>{(stacked ? "<c:overlap val=\"100\"/>" : "")}<c:axId val=\"111\"/><c:axId val=\"222\"/></c:barChart>" + cat + valAx;
            }
        }
        bool legend = ch.Kind == "doughnut" || ch.Series.Count > 1;
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
               $"<c:chartSpace xmlns:c=\"{NsC}\" xmlns:a=\"{NsA}\" xmlns:r=\"{NsR}\"><c:roundedCorners val=\"0\"/><c:chart>" +
               $"<c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"1200\" b=\"1\"/></a:pPr><a:r><a:rPr lang=\"ko-KR\" sz=\"1200\" b=\"1\"><a:solidFill><a:srgbClr val=\"1F2430\"/></a:solidFill></a:rPr><a:t>{X(ch.Title)}</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title>" +
               $"<c:autoTitleDeleted val=\"0\"/><c:plotArea><c:layout/>{plot}<c:spPr><a:noFill/></c:spPr></c:plotArea>" +
               (legend ? "<c:legend><c:legendPos val=\"b\"/><c:overlay val=\"0\"/></c:legend>" : "") +
               "<c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"gap\"/></c:chart>" +
               "<c:spPr><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill><a:ln w=\"9525\"><a:solidFill><a:srgbClr val=\"E5E7EB\"/></a:solidFill></a:ln></c:spPr>" +
               "<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"900\"><a:solidFill><a:srgbClr val=\"4B5563\"/></a:solidFill><a:latin typeface=\"Malgun Gothic\"/><a:ea typeface=\"맑은 고딕\"/></a:defRPr></a:pPr><a:endParaRPr lang=\"ko-KR\"/></a:p></c:txPr></c:chartSpace>";
    }

    // ------------------------------------------------------------ 엑셀

    /// <summary>모양을 정한 칸 (Style: S* 상수)</summary>
    public sealed record Cell(object Value, int Style);
    public const int SNormal = 2, SWrap = 3, SPct = 4, STitle = 5, SBig = 6, SLabel = 7, SHead = 8, SBigPct = 9, SNote = 10, SHeader = 1, SBlank = 0;

    public sealed class Sheet
    {
        public string Name = "Sheet1";
        public List<object[]> Rows = new();   // 첫 줄은 머리줄 (HeaderRow=true 일 때). 값은 string·숫자·Cell. 이름이 "%" 로 끝나는 열의 숫자는 0~1 비율
        public double[] Widths = Array.Empty<double>();
        public bool Wrap;                      // 긴 글 줄바꿈
        public bool HeaderRow = true;          // 첫 줄 머리줄 + 고정 + 거르기
        public bool Grid = true;               // 눈금선 보이기
        public List<Chart> Charts = new();
        public List<string> Merges = new();    // "A1:L1"
        public List<(string sqref, string color)> DataBars = new();       // 막대 (0~1)
        public List<(string sqref, string text, int dxf)> TextColors = new();  // 같은 글이면 색 (dxf 0 초록 · 1 빨강 · 2 파랑)
        public Dictionary<int, double> RowHeights = new();                 // 1부터
    }

    public static string Col(int i) { var s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }

    public static void SaveXlsx(string path, IEnumerable<Sheet> sheetsIn)
    {
        var sheets = sheetsIn.ToList();
        using var fs = new FileStream(path, FileMode.Create);
        using var z = new ZipArchive(fs, ZipArchiveMode.Create);
        int chartNo = 0, drawNo = 0;
        var ct = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        for (int i = 0; i < sheets.Count; i++) ct.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        Put(z, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");

        var wb = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"{NsR}\"><bookViews><workbookView activeTab=\"0\"/></bookViews><sheets>");
        var rels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        var used = new HashSet<string>();
        for (int i = 0; i < sheets.Count; i++)
        {
            // 시트 이름: 31자, []:*?/\ 못 씀, 겹치면 번호
            var nm = new string((sheets[i].Name ?? "").Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
            if (nm.Length == 0) nm = "Sheet" + (i + 1);
            if (nm.Length > 31) nm = nm[..31];
            var baseNm = nm; for (int k = 2; !used.Add(nm); k++) nm = (baseNm.Length > 28 ? baseNm[..28] : baseNm) + " " + k;
            sheets[i].Name = nm;
            wb.Append($"<sheet name=\"{X(nm)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
            rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
        }
        rels.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
        Put(z, "xl/workbook.xml", wb.Append("</sheets></workbook>").ToString());
        Put(z, "xl/_rels/workbook.xml.rels", rels.ToString());
        // 글꼴: 0 보통 · 1 머리줄 · 2 제목 · 3 큰 숫자 · 4 회색 작은 글 · 5 소제목
        // 칸 모양: 0 빈칸 · 1 머리줄 · 2 보통 · 3 줄바꿈 · 4 % · 5 제목 · 6 큰 숫자 · 7 이름표 · 8 소제목 · 9 큰 % · 10 회색 글
        const string B = "borderId=\"1\" applyBorder=\"1\"";
        Put(z, "xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<fonts count=\"6\"><font><sz val=\"10\"/><name val=\"맑은 고딕\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"10\"/><color rgb=\"FF1F2A55\"/><name val=\"맑은 고딕\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"18\"/><color rgb=\"FF1F2A55\"/><name val=\"맑은 고딕\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"22\"/><color rgb=\"FF4C6EF5\"/><name val=\"맑은 고딕\"/><family val=\"2\"/></font>" +
            "<font><sz val=\"9\"/><color rgb=\"FF6B7280\"/><name val=\"맑은 고딕\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"12\"/><color rgb=\"FF4C6EF5\"/><name val=\"맑은 고딕\"/><family val=\"2\"/></font></fonts>" +
            "<fills count=\"4\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDDE4FF\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF6F7FB\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
            "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style=\"thin\"><color rgb=\"FFD0D5E0\"/></left><right style=\"thin\"><color rgb=\"FFD0D5E0\"/></right><top style=\"thin\"><color rgb=\"FFD0D5E0\"/></top><bottom style=\"thin\"><color rgb=\"FFD0D5E0\"/></bottom><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"11\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            $"<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" {B} xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>" +
            $"<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" {B} xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"top\"/></xf>" +
            $"<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" {B} xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
            $"<xf numFmtId=\"9\" fontId=\"0\" fillId=\"0\" {B} xfId=\"0\" applyNumberFormat=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>" +
            $"<xf numFmtId=\"0\" fontId=\"3\" fillId=\"3\" {B} xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" +
            $"<xf numFmtId=\"0\" fontId=\"4\" fillId=\"3\" {B} xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"5\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>" +
            $"<xf numFmtId=\"9\" fontId=\"3\" fillId=\"3\" {B} xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"4\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "<dxfs count=\"3\"><dxf><font><b/><color rgb=\"FF1E7A44\"/></font><fill><patternFill><bgColor rgb=\"FFE3F5EA\"/></patternFill></fill></dxf>" +
            "<dxf><font><b/><color rgb=\"FFB42318\"/></font><fill><patternFill><bgColor rgb=\"FFFDE8E7\"/></patternFill></fill></dxf>" +
            "<dxf><font><color rgb=\"FF3451C9\"/></font><fill><patternFill><bgColor rgb=\"FFEDF2FF\"/></patternFill></fill></dxf></dxfs></styleSheet>");

        for (int i = 0; i < sheets.Count; i++)
        {
            var sh = sheets[i];
            var head = sh.HeaderRow ? sh.Rows.FirstOrDefault() ?? Array.Empty<object>() : Array.Empty<object>();
            int cols = Math.Max(1, sh.Rows.Count == 0 ? 1 : sh.Rows.Max(r => r.Length));
            var sb = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"{NsR}\">");
            bool freeze = sh.HeaderRow && sh.Rows.Count > 1;
            sb.Append($"<sheetViews><sheetView workbookViewId=\"0\"{(sh.Grid ? "" : " showGridLines=\"0\"")}{(i == 0 ? " tabSelected=\"1\"" : "")}" + (freeze ? "><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView>" : "/>") + "</sheetViews>");
            sb.Append("<sheetFormatPr defaultRowHeight=\"16\"/>");
            if (sh.Widths.Length > 0)
            {
                sb.Append("<cols>");
                for (int c = 0; c < sh.Widths.Length; c++) sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{sh.Widths[c].ToString(Inv)}\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            for (int r = 0; r < sh.Rows.Count; r++)
            {
                sb.Append(sh.RowHeights.TryGetValue(r + 1, out var rh) ? $"<row r=\"{r + 1}\" ht=\"{rh.ToString(Inv)}\" customHeight=\"1\">" : $"<row r=\"{r + 1}\">");
                var row = sh.Rows[r];
                for (int c = 0; c < row.Length; c++)
                {
                    var refc = Col(c) + (r + 1);
                    var v = row[c];
                    int? forced = null;
                    if (v is Cell cell) { forced = cell.Style; v = cell.Value; }
                    if (v == null && forced == null) continue;
                    bool isHead = sh.HeaderRow && r == 0;
                    bool pctCol = c < head.Length && head[c] is string hs && hs.EndsWith("%");
                    if (!isHead && v is int or double or long or float)
                    {
                        sb.Append($"<c r=\"{refc}\" s=\"{forced ?? (pctCol ? SPct : SNormal)}\"><v>{Num(Convert.ToDouble(v))}</v></c>");
                    }
                    else if (v == null) sb.Append($"<c r=\"{refc}\" s=\"{forced}\"/>");
                    else
                    {
                        var s = v.ToString() ?? "";
                        int st = forced ?? (isHead ? SHeader : sh.Wrap && (s.Contains('\n') || s.Length > 30) ? SWrap : SNormal);
                        sb.Append($"<c r=\"{refc}\" t=\"inlineStr\" s=\"{st}\"><is><t xml:space=\"preserve\">{X(s)}</t></is></c>");
                    }
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData>");
            if (sh.HeaderRow && sh.Rows.Count > 1) sb.Append($"<autoFilter ref=\"A1:{Col(cols - 1)}{sh.Rows.Count}\"/>");
            if (sh.Merges.Count > 0) sb.Append($"<mergeCells count=\"{sh.Merges.Count}\">" + string.Concat(sh.Merges.Select(m => $"<mergeCell ref=\"{m}\"/>")) + "</mergeCells>");
            int pri = 1;
            foreach (var (sq, text, dxf) in sh.TextColors)
                sb.Append($"<conditionalFormatting sqref=\"{sq}\"><cfRule type=\"cellIs\" dxfId=\"{dxf}\" priority=\"{pri++}\" operator=\"equal\"><formula>\"{X(text)}\"</formula></cfRule></conditionalFormatting>");
            foreach (var (sq, color) in sh.DataBars)
                sb.Append($"<conditionalFormatting sqref=\"{sq}\"><cfRule type=\"dataBar\" priority=\"{pri++}\"><dataBar><cfvo type=\"num\" val=\"0\"/><cfvo type=\"num\" val=\"1\"/><color rgb=\"FF{color.TrimStart('#').ToUpperInvariant()}\"/></dataBar></cfRule></conditionalFormatting>");
            sb.Append("<pageMargins left=\"0.4\" right=\"0.4\" top=\"0.5\" bottom=\"0.5\" header=\"0.3\" footer=\"0.3\"/><pageSetup orientation=\"landscape\" paperSize=\"9\" fitToWidth=\"1\" fitToHeight=\"0\"/>");
            if (sh.Charts.Count > 0)
            {
                drawNo++;
                sb.Append("<drawing r:id=\"rId1\"/>");
                Put(z, $"xl/worksheets/_rels/sheet{i + 1}.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    $"<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing\" Target=\"../drawings/drawing{drawNo}.xml\"/></Relationships>");
                ct.Append($"<Override PartName=\"/xl/drawings/drawing{drawNo}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>");
                var dr = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"{NsA}\">");
                var drels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                for (int k = 0; k < sh.Charts.Count; k++)
                {
                    var ch = sh.Charts[k];
                    chartNo++;
                    Put(z, $"xl/charts/chart{chartNo}.xml", ChartXml(ch, true));
                    ct.Append($"<Override PartName=\"/xl/charts/chart{chartNo}.xml\" ContentType=\"{CtChart}\"/>");
                    drels.Append($"<Relationship Id=\"rId{k + 1}\" Type=\"{RelChart}\" Target=\"../charts/chart{chartNo}.xml\"/>");
                    dr.Append($"<xdr:twoCellAnchor editAs=\"oneCell\"><xdr:from><xdr:col>{ch.C1}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{ch.R1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>" +
                              $"<xdr:to><xdr:col>{ch.C2}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{ch.R2}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>" +
                              $"<xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"{k + 2}\" name=\"{X(ch.Title)}\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>" +
                              "<xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm>" +
                              $"<a:graphic><a:graphicData uri=\"{NsC}\"><c:chart xmlns:c=\"{NsC}\" xmlns:r=\"{NsR}\" r:id=\"rId{k + 1}\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>");
                }
                Put(z, $"xl/drawings/drawing{drawNo}.xml", dr.Append("</xdr:wsDr>").ToString());
                Put(z, $"xl/drawings/_rels/drawing{drawNo}.xml.rels", drels.Append("</Relationships>").ToString());
            }
            Put(z, $"xl/worksheets/sheet{i + 1}.xml", sb.Append("</worksheet>").ToString());
        }
        Put(z, "[Content_Types].xml", ct.Append("</Types>").ToString());
    }

    // ------------------------------------------------------------ 워드

    /// <summary>워드 문서 조각</summary>
    public abstract class Block { }
    public sealed class Para : Block { public string Text = ""; public int Size = 10; public bool Bold; public string Color = "1F2430"; public int SpaceAfter = 4; public bool PageBreakBefore; }
    public sealed class Table : Block { public List<string[]> Rows = new(); public int[] Widths = Array.Empty<int>(); /* 비율 */ public Dictionary<(int r, int c), string> CellFill = new(); }
    /// <summary>숫자 칸 줄 (이름표 · 큰 숫자 · 작은 설명 · 색)</summary>
    public sealed class Kpis : Block { public List<(string label, string value, string sub, string color)> Items = new(); }
    /// <summary>차트 한 줄 (한 개 또는 나란히 두 개)</summary>
    public sealed class Charts : Block { public List<Chart> Items = new(); }

    public static void SaveDocx(string path, IEnumerable<Block> blocks)
    {
        using var fs = new FileStream(path, FileMode.Create);
        using var z = new ZipArchive(fs, ZipArchiveMode.Create);
        Put(z, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");

        const string Fonts = "<w:rFonts w:ascii=\"Malgun Gothic\" w:hAnsi=\"Malgun Gothic\" w:eastAsia=\"맑은 고딕\" w:cs=\"Malgun Gothic\"/>";
        string Run(string text, int size, bool bold, string color)
        {
            var rp = $"<w:rPr>{Fonts}{(bold ? "<w:b/>" : "")}<w:color w:val=\"{color}\"/><w:sz w:val=\"{size * 2}\"/><w:szCs w:val=\"{size * 2}\"/></w:rPr>";
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            return string.Join("", lines.Select((l, k) => $"<w:r>{rp}{(k > 0 ? "<w:br/>" : "")}<w:t xml:space=\"preserve\">{X(l)}</w:t></w:r>"));
        }
        string P(string runs, int after = 0, string jc = null) => $"<w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"{after}\"/>{(jc != null ? $"<w:jc w:val=\"{jc}\"/>" : "")}</w:pPr>{runs}</w:p>";
        string Borders(string color, int sz) => "<w:tblBorders>" + string.Concat(new[] { "top", "left", "bottom", "right", "insideH", "insideV" }.Select(e => $"<w:{e} w:val=\"{(sz == 0 ? "nil" : "single")}\" w:sz=\"{sz}\" w:space=\"0\" w:color=\"{color}\"/>")) + "</w:tblBorders>";

        var body = new StringBuilder();
        var charts = new List<Chart>();
        const int pageW = 16838 - 720 * 2; // A4 가로, 여백 0.5인치
        string ChartRun(Chart ch)
        {
            charts.Add(ch);
            int n = charts.Count;
            long cx = (long)(ch.WidthCm * 360000), cy = (long)(ch.HeightCm * 360000);
            return $"<w:r><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/><wp:docPr id=\"{n}\" name=\"{X(ch.Title)}\"/><wp:cNvGraphicFramePr/>" +
                   $"<a:graphic xmlns:a=\"{NsA}\"><a:graphicData uri=\"{NsC}\"><c:chart xmlns:c=\"{NsC}\" xmlns:r=\"{NsR}\" r:id=\"rIdC{n}\"/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>";
        }
        foreach (var b in blocks)
        {
            switch (b)
            {
                case Para p:
                    body.Append($"<w:p><w:pPr>{(p.PageBreakBefore ? "<w:pageBreakBefore/>" : "")}<w:keepNext/><w:spacing w:before=\"0\" w:after=\"{p.SpaceAfter * 20}\"/></w:pPr>{Run(p.Text, p.Size, p.Bold, p.Color)}</w:p>");
                    break;
                case Kpis k when k.Items.Count > 0:
                {
                    int w = pageW / k.Items.Count;
                    body.Append($"<w:tbl><w:tblPr><w:tblW w:w=\"{pageW}\" w:type=\"dxa\"/><w:tblLayout w:type=\"fixed\"/>{Borders("FFFFFF", 24)}<w:tblCellMar><w:top w:w=\"100\" w:type=\"dxa\"/><w:left w:w=\"120\" w:type=\"dxa\"/><w:bottom w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"120\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid>");
                    foreach (var _ in k.Items) body.Append($"<w:gridCol w:w=\"{w}\"/>");
                    body.Append("</w:tblGrid><w:tr>");
                    foreach (var (label, value, sub, color) in k.Items)
                        body.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{w}\" w:type=\"dxa\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F3F5FB\"/></w:tcPr>" +
                                    P(Run(label, 9, false, "6B7280"), 0, "center") + P(Run(value, 22, true, color.TrimStart('#')), 0, "center") + P(Run(sub, 8, false, "6B7280"), 0, "center") + "</w:tc>");
                    body.Append("</w:tr></w:tbl>" + P("", 160));
                    break;
                }
                case Charts cs when cs.Items.Count > 0:
                {
                    if (cs.Items.Count == 1) { body.Append(P(ChartRun(cs.Items[0]), 160, "center")); break; }
                    int w = pageW / cs.Items.Count;
                    body.Append($"<w:tbl><w:tblPr><w:tblW w:w=\"{pageW}\" w:type=\"dxa\"/><w:tblLayout w:type=\"fixed\"/>{Borders("FFFFFF", 0)}</w:tblPr><w:tblGrid>");
                    foreach (var _ in cs.Items) body.Append($"<w:gridCol w:w=\"{w}\"/>");
                    body.Append("</w:tblGrid><w:tr><w:trPr><w:cantSplit/></w:trPr>");
                    foreach (var ch in cs.Items) body.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{w}\" w:type=\"dxa\"/></w:tcPr>{P(ChartRun(ch), 0, "center")}</w:tc>");
                    body.Append("</w:tr></w:tbl>" + P("", 160));
                    break;
                }
                case Table t when t.Rows.Count > 0:
                {
                    int cols = t.Rows.Max(r => r.Length);
                    var ws = t.Widths.Length == cols ? t.Widths : Enumerable.Repeat(1, cols).ToArray();
                    int sum = ws.Sum();
                    var tw = ws.Select(x => pageW * x / sum).ToArray();
                    body.Append($"<w:tbl><w:tblPr><w:tblW w:w=\"{pageW}\" w:type=\"dxa\"/><w:tblLayout w:type=\"fixed\"/>{Borders("D0D5E0", 4)}" +
                        "<w:tblCellMar><w:top w:w=\"40\" w:type=\"dxa\"/><w:left w:w=\"80\" w:type=\"dxa\"/><w:bottom w:w=\"40\" w:type=\"dxa\"/><w:right w:w=\"80\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid>");
                    foreach (var x in tw) body.Append($"<w:gridCol w:w=\"{x}\"/>");
                    body.Append("</w:tblGrid>");
                    for (int r = 0; r < t.Rows.Count; r++)
                    {
                        bool head = r == 0;
                        body.Append(head ? "<w:tr><w:trPr><w:tblHeader/></w:trPr>" : "<w:tr><w:trPr><w:cantSplit/></w:trPr>");
                        for (int c = 0; c < cols; c++)
                        {
                            var s = c < t.Rows[r].Length ? t.Rows[r][c] : "";
                            var fill = head ? "DDE4FF" : t.CellFill.TryGetValue((r, c), out var f) ? f : r % 2 == 0 ? "FAFBFD" : null;
                            body.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{tw[c]}\" w:type=\"dxa\"/>{(fill != null ? $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{fill}\"/>" : "")}</w:tcPr>" +
                                        P(Run(s, 9, head, head ? "1F2A55" : "1F2430")) + "</w:tc>");
                        }
                        body.Append("</w:tr>");
                    }
                    body.Append("</w:tbl>" + P("", 120));
                    break;
                }
            }
        }
        var ctx = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>");
        var drel = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        for (int k = 0; k < charts.Count; k++)
        {
            Put(z, $"word/charts/chart{k + 1}.xml", ChartXml(charts[k], false));
            ctx.Append($"<Override PartName=\"/word/charts/chart{k + 1}.xml\" ContentType=\"{CtChart}\"/>");
            drel.Append($"<Relationship Id=\"rIdC{k + 1}\" Type=\"{RelChart}\" Target=\"charts/chart{k + 1}.xml\"/>");
        }
        Put(z, "[Content_Types].xml", ctx.Append("</Types>").ToString());
        Put(z, "word/_rels/document.xml.rels", drel.Append("</Relationships>").ToString());
        Put(z, "word/document.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"{NsR}\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\"><w:body>" + body +
            "<w:sectPr><w:pgSz w:w=\"16838\" w:h=\"11906\" w:orient=\"landscape\"/><w:pgMar w:top=\"720\" w:right=\"720\" w:bottom=\"720\" w:left=\"720\" w:header=\"360\" w:footer=\"360\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
    }
}
