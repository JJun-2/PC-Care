namespace PcCare.Services;

/// <summary>일정·메모를 엑셀(.xlsx)·워드(.docx) 로 내보내는 내용 + 지난 내역(일·월·년) 묶기</summary>
public static class PlanOffice
{
    static readonly string Wd = "일월화수목금토";

    public static string Status(PlanItem i) => i.Done ? "끝냄" : i.Due < DateTime.Now ? "못 끝냄" : "남음";
    static string Repeat(PlanItem i) => i.Repeat switch { "daily" => "매일", "weekly" => "매주", "monthly" => "매달", "yearly" => "매년", "" => "", _ => "반복" };
    static string Alarm(PlanItem i) => !i.Alarm ? "" : i.AlarmBefore == 0 ? "정각" : i.AlarmBefore >= 1440 ? "하루 전" : $"{i.AlarmBefore}분 전";
    static string Checks(PlanItem i) => string.Join("\n", (i.Checks ?? new()).Select(c => (c.Done ? "[v] " : "[ ] ") + c.Text));
    static double Rate(int done, int all) => all == 0 ? 0 : Math.Round((double)done / all, 4);

    /// <summary>기간 한 칸 (지난 내역 화면·요약 시트용)</summary>
    public sealed class Period
    {
        public string Label = "";
        public DateTime Start, End;   // End 는 포함 안 함
        public List<PlanItem> Items = new();
        public int All => Items.Count;
        public int Done => Items.Count(i => i.Done);
        public int Missed => Items.Count(i => !i.Done && i.Due < DateTime.Now);
        public int Open => All - Done - Missed;
        public int RatePct => All == 0 ? 0 : (int)Math.Round(Done * 100.0 / All);
        public string TopKind => Items.Count == 0 ? "" : Items.GroupBy(i => i.Kind).OrderByDescending(g => g.Count()).First().Key;
    }

    /// <summary>지난 내역: unit = "day" | "month" | "year". 오늘까지(오늘 포함), 일정이 있는 기간만, 최근 것부터</summary>
    public static List<Period> History(IEnumerable<PlanItem> items, string unit, bool includeFuture = false)
    {
        var today = DateTime.Today;
        var src = items.Where(i => includeFuture || i.Date.Date <= today);
        DateTime KeyOf(DateTime d) => unit switch { "year" => new DateTime(d.Year, 1, 1), "month" => new DateTime(d.Year, d.Month, 1), _ => d.Date };
        return src.GroupBy(i => KeyOf(i.Date)).OrderByDescending(g => g.Key).Select(g => new Period
        {
            Start = g.Key,
            End = unit switch { "year" => g.Key.AddYears(1), "month" => g.Key.AddMonths(1), _ => g.Key.AddDays(1) },
            Label = unit switch { "year" => $"{g.Key:yyyy}년", "month" => $"{g.Key:yyyy}년 {g.Key.Month}월", _ => $"{g.Key:yyyy-MM-dd} ({Wd[(int)g.Key.DayOfWeek]})" },
            Items = g.OrderBy(i => i.Date).ThenBy(i => i.HasTime ? 0 : 1).ThenBy(i => i.Due).ToList()
        }).ToList();
    }

    public static DateTime Floor(DateTime d, string unit) => unit switch { "year" => new DateTime(d.Year, 1, 1), "month" => new DateTime(d.Year, d.Month, 1), _ => d.Date };
    public static DateTime Next(DateTime d, string unit) => unit switch { "year" => d.AddYears(1), "month" => d.AddMonths(1), _ => d.AddDays(1) };
    public static string LabelOf(DateTime d, string unit) => unit switch { "year" => $"{d:yyyy}년", "month" => $"{d:yyyy}년 {d.Month}월", _ => $"{d:yyyy-MM-dd} ({Wd[(int)d.DayOfWeek]})" };

    /// <summary>from ~ to 사이 모든 기간 (일정이 없는 기간도 빈 칸으로), 오래된 것부터. 너무 많으면 max 개(최근 쪽)</summary>
    public static List<Period> Range(IEnumerable<PlanItem> items, string unit, DateTime from, DateTime to, int max = 400)
    {
        var byKey = items.GroupBy(i => Floor(i.Date, unit)).ToDictionary(g => g.Key, g => g.OrderBy(i => i.Date).ThenBy(i => i.HasTime ? 0 : 1).ThenBy(i => i.Due).ToList());
        var list = new List<Period>();
        for (var k = Floor(from, unit); k <= to; k = Next(k, unit))
            list.Add(new Period { Start = k, End = Next(k, unit), Label = LabelOf(k, unit), Items = byKey.TryGetValue(k, out var l) ? l : new() });
        return list.Count > max ? list.Skip(list.Count - max).ToList() : list;
    }

    // ------------------------------------------------------------ 그래프에 쓸 묶음

    static readonly string[] KindHex = { "638CFF", "FF9F43", "2ECC71", "EB5757", "AB78FF", "FFCD40", "20BFBF", "9696A0" };
    static readonly string[] PrioHex = { "9AA0A6", "4C6EF5", "F08C00", "E5534B" };
    const string GoodHex = "2E9E5B", BadHex = "E5534B", OpenHex = "4C6EF5";
    static string KindColor(string kind)
    {
        int i = PlannerService.CategoryNames.ToList().IndexOf(kind);
        return KindHex[i < 0 ? KindHex.Length - 1 : Math.Min(i, KindHex.Length - 1)];
    }
    static string Slot(PlanItem i) => !i.HasTime ? "하루 종일" : i.Due.Hour < 12 ? "오전" : i.Due.Hour < 18 ? "오후" : "저녁";

    sealed class Dash
    {
        public int All, Done, Missed, Open;
        public double Rate => All == 0 ? 0 : (double)Done / All;
        public List<(string label, int done, int missed, int open)> Months = new();
        public List<(string kind, int all, int done)> Kinds = new();
        public List<(string day, int all, int done)> Weekdays = new();
        public List<(string prio, int all, int done)> Prios = new();
        public List<(string slot, int all, int done)> Slots = new();
        public string Range = "";
    }

    static Dash Build(List<PlanItem> items)
    {
        var now = DateTime.Now;
        var d = new Dash
        {
            All = items.Count, Done = items.Count(i => i.Done), Missed = items.Count(i => !i.Done && i.Due < now),
            Range = items.Count == 0 ? "" : $"{items.Min(i => i.Date):yyyy-MM-dd} ~ {items.Max(i => i.Date):yyyy-MM-dd}"
        };
        d.Open = d.All - d.Done - d.Missed;
        // 월별 (최근 24달)
        d.Months = items.GroupBy(i => new DateTime(i.Date.Year, i.Date.Month, 1)).OrderBy(g => g.Key).TakeLast(24)
            .Select(g => ($"{g.Key:yyyy-MM}", g.Count(i => i.Done), g.Count(i => !i.Done && i.Due < now), g.Count(i => !i.Done && i.Due >= now))).ToList();
        d.Kinds = items.GroupBy(i => i.Kind).OrderByDescending(g => g.Count()).Select(g => (g.Key, g.Count(), g.Count(i => i.Done))).ToList();
        var order = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
        d.Weekdays = order.Select(w => (Wd[(int)w].ToString(), items.Count(i => i.Date.DayOfWeek == w), items.Count(i => i.Date.DayOfWeek == w && i.Done))).ToList();
        d.Prios = Enumerable.Range(0, 4).Reverse().Select(p => (PlannerService.PriorityNames[p], items.Count(i => i.Priority == p), items.Count(i => i.Priority == p && i.Done))).ToList();
        d.Slots = new[] { "오전", "오후", "저녁", "하루 종일" }.Select(sl => (sl, items.Count(i => Slot(i) == sl), items.Count(i => Slot(i) == sl && i.Done))).ToList();
        return d;
    }

    /// <summary>대시보드 차트 6개 (엑셀이면 refs 로 표와 이음)</summary>
    /// <summary>refOf(표 번호, 열, 개수): 열이 음수면 그 열(-col)의 머리줄 이름 칸</summary>
    static List<OfficeFiles.Chart> ChartsOf(Dash d, Func<int, int, int, string> refOf = null)
    {
        string R(int table, int col, int n) => refOf?.Invoke(table, col, n);
        var c = new List<OfficeFiles.Chart>();
        var m = d.Months;
        c.Add(new OfficeFiles.Chart
        {
            Kind = "colStacked", Title = "월별 일정 (끝냄 · 못 끝냄 · 남음)", Cats = m.Select(x => x.label).ToArray(),
            Series = { ("끝냄", m.Select(x => (double)x.done).ToArray(), GoodHex), ("못 끝냄", m.Select(x => (double)x.missed).ToArray(), BadHex), ("남음", m.Select(x => (double)x.open).ToArray(), OpenHex) },
            CatRef = R(0, 0, m.Count), ValRefs = refOf == null ? null : new[] { R(0, 1, m.Count), R(0, 2, m.Count), R(0, 3, m.Count) },
            NameRefs = refOf == null ? null : new[] { R(0, -1, 1), R(0, -2, 1), R(0, -3, 1) }
        });
        var k = d.Kinds;
        c.Add(new OfficeFiles.Chart
        {
            Kind = "doughnut", Title = "분류별 비율", Cats = k.Select(x => x.kind).ToArray(), PointColors = k.Select(x => KindColor(x.kind)).ToArray(),
            Series = { ("일정", k.Select(x => (double)x.all).ToArray(), OpenHex) }, CatRef = R(1, 0, k.Count), ValRefs = refOf == null ? null : new[] { R(1, 1, k.Count) }
        });
        c.Add(new OfficeFiles.Chart
        {
            Kind = "line", Title = "월별 완료율", Percent = true, Cats = m.Select(x => x.label).ToArray(),
            Series = { ("완료율", m.Select(x => { int a = x.done + x.missed + x.open; return a == 0 ? 0 : Math.Round((double)x.done / a, 4); }).ToArray(), GoodHex) },
            CatRef = R(0, 0, m.Count), ValRefs = refOf == null ? null : new[] { R(0, 4, m.Count) }
        });
        var w = d.Weekdays;
        c.Add(new OfficeFiles.Chart
        {
            Kind = "col", Title = "요일별 일정", Cats = w.Select(x => x.day).ToArray(),
            Series = { ("일정", w.Select(x => (double)x.all).ToArray(), OpenHex), ("끝냄", w.Select(x => (double)x.done).ToArray(), GoodHex) },
            CatRef = R(2, 0, w.Count), ValRefs = refOf == null ? null : new[] { R(2, 1, w.Count), R(2, 2, w.Count) }, NameRefs = refOf == null ? null : new[] { R(2, -1, 1), R(2, -2, 1) }
        });
        var p = d.Prios;
        c.Add(new OfficeFiles.Chart
        {
            Kind = "bar", Title = "중요도별 일정", Cats = p.Select(x => x.prio).ToArray(),
            Series = { ("일정", p.Select(x => (double)x.all).ToArray(), "F08C00"), ("끝냄", p.Select(x => (double)x.done).ToArray(), GoodHex) },
            CatRef = R(3, 0, p.Count), ValRefs = refOf == null ? null : new[] { R(3, 1, p.Count), R(3, 2, p.Count) }, NameRefs = refOf == null ? null : new[] { R(3, -1, 1), R(3, -2, 1) }
        });
        var sl = d.Slots;
        c.Add(new OfficeFiles.Chart
        {
            Kind = "col", Title = "시간대별 일정", Cats = sl.Select(x => x.slot).ToArray(),
            Series = { ("일정", sl.Select(x => (double)x.all).ToArray(), "AB78FF"), ("끝냄", sl.Select(x => (double)x.done).ToArray(), GoodHex) },
            CatRef = R(4, 0, sl.Count), ValRefs = refOf == null ? null : new[] { R(4, 1, sl.Count), R(4, 2, sl.Count) }, NameRefs = refOf == null ? null : new[] { R(4, -1, 1), R(4, -2, 1) }
        });
        return c;
    }

    // ------------------------------------------------------------ 엑셀

    public static void SaveXlsx(string path, IEnumerable<PlanItem> itemsIn, IEnumerable<DDay> ddays, PlannerService p, string title = null)
    {
        var items = itemsIn.OrderBy(i => i.Date).ThenBy(i => i.HasTime ? 0 : 1).ThenBy(i => i.Due).ToList();
        var d = Build(items);

        // ① 대시보드 시트: 제목 · 숫자 칸 5개 · 차트 6개 (오른쪽 N열부터 그래프 데이터 표)
        var dash = new OfficeFiles.Sheet { Name = "대시보드", HeaderRow = false, Grid = false };
        var grid = new Dictionary<(int r, int c), object>();
        void Set(int r, int c, object v) => grid[(r, c)] = v;
        Set(0, 0, new OfficeFiles.Cell("PC Care 일정 대시보드" + (string.IsNullOrEmpty(title) ? "" : " — " + title), OfficeFiles.STitle));
        Set(1, 0, new OfficeFiles.Cell($"기간 {(d.Range.Length > 0 ? d.Range : "-")} · 만든 때 {DateTime.Now:yyyy-MM-dd HH:mm} · 오른쪽 '그래프 데이터' 표를 고치면 그래프도 바뀝니다", OfficeFiles.SNote));
        dash.Merges.Add("A1:L1"); dash.Merges.Add("A2:L2");
        dash.RowHeights[1] = 32; dash.RowHeights[5] = 40;
        var kpi = new (string label, object val, string sub, bool pct)[]
        {
            ("전체 일정", d.All, "내보낸 일정", false), ("끝냄", d.Done, "끝낸 일정", false), ("못 끝냄", d.Missed, "날짜가 지났는데 안 끝냄", false),
            ("남음", d.Open, "앞으로 할 일", false), ("완료율", Math.Round(d.Rate, 4), "끝냄 ÷ 전체", true)
        };
        for (int k = 0; k < kpi.Length; k++)
        {
            int c0 = 1 + k * 2; // B·D·F·H·J 열 (두 칸씩 합침)
            Set(3, c0, new OfficeFiles.Cell(kpi[k].label, OfficeFiles.SLabel)); Set(3, c0 + 1, new OfficeFiles.Cell(null, OfficeFiles.SLabel));
            Set(4, c0, new OfficeFiles.Cell(kpi[k].val, kpi[k].pct ? OfficeFiles.SBigPct : OfficeFiles.SBig)); Set(4, c0 + 1, new OfficeFiles.Cell(null, OfficeFiles.SBig));
            Set(5, c0, new OfficeFiles.Cell(kpi[k].sub, OfficeFiles.SLabel)); Set(5, c0 + 1, new OfficeFiles.Cell(null, OfficeFiles.SLabel));
            foreach (var r in new[] { 4, 5, 6 }) dash.Merges.Add($"{OfficeFiles.Col(c0)}{r}:{OfficeFiles.Col(c0 + 1)}{r}");
        }
        // 그래프 데이터 표 (N열 = 13)
        const int DC = 13;
        Set(2, DC, new OfficeFiles.Cell("그래프 데이터", OfficeFiles.SHead));
        int row = 3;
        var tableRows = new int[5];
        void Table(int idx, string[] head, IEnumerable<object[]> rows)
        {
            tableRows[idx] = row;
            for (int c = 0; c < head.Length; c++) Set(row, DC + c, new OfficeFiles.Cell(head[c], OfficeFiles.SHeader));
            row++;
            foreach (var r in rows) { for (int c = 0; c < r.Length; c++) Set(row, DC + c, r[c] is double dv && head[c].EndsWith("%") ? new OfficeFiles.Cell(dv, OfficeFiles.SPct) : r[c]); row++; }
            row++;
        }
        Table(0, new[] { "월", "끝냄", "못 끝냄", "남음", "완료율%" }, d.Months.Select(x => new object[] { x.label, x.done, x.missed, x.open, Rate(x.done, x.done + x.missed + x.open) }));
        Table(1, new[] { "분류", "일정", "끝냄", "완료율%" }, d.Kinds.Select(x => new object[] { x.kind, x.all, x.done, Rate(x.done, x.all) }));
        Table(2, new[] { "요일", "일정", "끝냄", "완료율%" }, d.Weekdays.Select(x => new object[] { x.day, x.all, x.done, Rate(x.done, x.all) }));
        Table(3, new[] { "중요도", "일정", "끝냄", "완료율%" }, d.Prios.Select(x => new object[] { x.prio, x.all, x.done, Rate(x.done, x.all) }));
        Table(4, new[] { "시간대", "일정", "끝냄", "완료율%" }, d.Slots.Select(x => new object[] { x.slot, x.all, x.done, Rate(x.done, x.all) }));
        // 표 위치 → 시트 범위 (tableRows 는 0부터 센 머리줄 행)
        string Ref(int table, int col, int n)
        {
            int tr = tableRows[table];
            if (col < 0) return $"'대시보드'!${OfficeFiles.Col(DC - col)}${tr + 1}";
            var L = OfficeFiles.Col(DC + col);
            return $"'대시보드'!${L}${tr + 2}:${L}${tr + 1 + Math.Max(1, n)}";
        }
        int maxR = grid.Keys.Max(k => k.r), maxC = grid.Keys.Max(k => k.c);
        for (int r = 0; r <= maxR; r++)
        {
            var arr = new object[maxC + 1];
            for (int c = 0; c <= maxC; c++) arr[c] = grid.TryGetValue((r, c), out var v) ? v : null;
            dash.Rows.Add(arr);
        }
        dash.Widths = Enumerable.Repeat(9.5, 12).Append(3).Append(12).Concat(Enumerable.Repeat(9.0, 4)).ToArray();
        if (items.Count > 0)
        {
            var charts = ChartsOf(d, Ref);
            int[][] at = { new[] { 0, 7, 6, 24 }, new[] { 6, 7, 12, 24 }, new[] { 0, 25, 6, 42 }, new[] { 6, 25, 12, 42 }, new[] { 0, 43, 6, 60 }, new[] { 6, 43, 12, 60 } };
            for (int k = 0; k < charts.Count; k++) { charts[k].C1 = at[k][0]; charts[k].R1 = at[k][1]; charts[k].C2 = at[k][2]; charts[k].R2 = at[k][3]; }
            dash.Charts.AddRange(charts);
        }
        int[] counts = { d.Months.Count, d.Kinds.Count, d.Weekdays.Count, d.Prios.Count, d.Slots.Count };
        for (int t = 0; t < 5; t++)
        {
            var L = OfficeFiles.Col(DC + (t == 0 ? 4 : 3)); // 완료율% 열
            dash.DataBars.Add(($"{L}{tableRows[t] + 2}:{L}{tableRows[t] + 1 + Math.Max(1, counts[t])}", "2E9E5B"));
        }

        // ② 일정 표
        var main = new OfficeFiles.Sheet
        {
            Name = "일정", Wrap = true,
            Widths = new double[] { 11, 5, 9, 34, 12, 8, 9, 16, 7, 9, 10, 30, 40, 14 }
        };
        main.Rows.Add(new object[] { "날짜", "요일", "시간", "제목", "분류", "중요도", "상태", "끝낸 때", "반복", "알람", "체크리스트", "체크할 일", "메모", "가져온 곳" });
        foreach (var i in items)
            main.Rows.Add(new object[] { i.Date.ToString("yyyy-MM-dd"), Wd[(int)i.Date.DayOfWeek].ToString(), i.HasTime ? i.Time : "하루 종일", i.Title, i.Kind, i.PriorityName, Status(i),
                i.DoneAt?.ToString("yyyy-MM-dd HH:mm") ?? "", Repeat(i), Alarm(i), i.Checks?.Count > 0 ? $"{i.ChecksDone}/{i.Checks.Count}" : "", Checks(i), i.Note, p?.SourceName(i) ?? "" });
        var stRange = $"G2:G{Math.Max(2, items.Count + 1)}";
        main.TextColors.Add((stRange, "끝냄", 0)); main.TextColors.Add((stRange, "못 끝냄", 1)); main.TextColors.Add((stRange, "남음", 2));

        var months = new OfficeFiles.Sheet { Name = "월별 요약", Widths = new double[] { 12, 8, 8, 9, 8, 14, 14 } };
        months.Rows.Add(new object[] { "월", "일정", "끝냄", "못 끝냄", "남음", "완료율%", "가장 많은 분류" });
        foreach (var m in History(items, "month", true).OrderBy(x => x.Start))
            months.Rows.Add(new object[] { m.Start.ToString("yyyy-MM"), m.All, m.Done, m.Missed, m.Open, Rate(m.Done, m.All), m.TopKind });
        months.DataBars.Add(($"F2:F{Math.Max(2, months.Rows.Count)}", "2E9E5B"));

        var years = new OfficeFiles.Sheet { Name = "년별 요약", Widths = new double[] { 10, 8, 8, 9, 8, 14, 14 } };
        years.Rows.Add(new object[] { "년", "일정", "끝냄", "못 끝냄", "남음", "완료율%", "가장 많은 분류" });
        foreach (var y in History(items, "year", true).OrderBy(x => x.Start))
            years.Rows.Add(new object[] { y.Start.Year.ToString(), y.All, y.Done, y.Missed, y.Open, Rate(y.Done, y.All), y.TopKind });
        years.DataBars.Add(($"F2:F{Math.Max(2, years.Rows.Count)}", "2E9E5B"));

        var kinds = new OfficeFiles.Sheet { Name = "분류별", Widths = new double[] { 14, 8, 8, 9, 14 } };
        kinds.Rows.Add(new object[] { "분류", "일정", "끝냄", "못 끝냄", "완료율%" });
        foreach (var g in items.GroupBy(i => i.Kind).OrderByDescending(g => g.Count()))
            kinds.Rows.Add(new object[] { g.Key, g.Count(), g.Count(i => i.Done), g.Count(i => !i.Done && i.Due < DateTime.Now), Rate(g.Count(i => i.Done), g.Count()) });
        kinds.DataBars.Add(($"E2:E{Math.Max(2, kinds.Rows.Count)}", "2E9E5B"));

        var sheets = new List<OfficeFiles.Sheet> { dash, main, months, years, kinds };
        var dl = (ddays ?? Enumerable.Empty<DDay>()).ToList();
        if (dl.Count > 0)
        {
            var dd = new OfficeFiles.Sheet { Name = "디데이", Widths = new double[] { 24, 12, 12, 10, 8 } };
            dd.Rows.Add(new object[] { "제목", "날짜", "다음 날짜", "표시", "고정" });
            foreach (var x in dl.OrderBy(x => x.Next)) dd.Rows.Add(new object[] { x.Title, x.Date.ToString("yyyy-MM-dd"), x.Next.ToString("yyyy-MM-dd"), x.Badge, x.Pinned ? "예" : "" });
            sheets.Add(dd);
        }
        OfficeFiles.SaveXlsx(path, sheets);
    }

    // ------------------------------------------------------------ 워드

    public static void SaveDocx(string path, IEnumerable<PlanItem> itemsIn, string title)
    {
        var items = itemsIn.OrderBy(i => i.Date).ThenBy(i => i.HasTime ? 0 : 1).ThenBy(i => i.Due).ToList();
        var d = Build(items);
        var b = new List<OfficeFiles.Block>
        {
            new OfficeFiles.Para { Text = "PC Care 일정 대시보드 — " + title, Size = 20, Bold = true, Color = "1F2A55", SpaceAfter = 2 },
            new OfficeFiles.Para { Text = $"만든 때 {DateTime.Now:yyyy-MM-dd HH:mm}" + (d.Range.Length > 0 ? $" · 기간 {d.Range}" : ""), Size = 9, Color = "6B7280", SpaceAfter = 8 },
        };
        if (items.Count == 0) { b.Add(new OfficeFiles.Para { Text = "내보낼 일정이 없습니다.", Size = 11 }); OfficeFiles.SaveDocx(path, b); return; }
        int pct = (int)Math.Round(d.Rate * 100);
        b.Add(new OfficeFiles.Kpis
        {
            Items =
            {
                ("전체 일정", d.All.ToString(), "내보낸 일정", "1F2A55"), ("끝냄", d.Done.ToString(), "끝낸 일정", GoodHex), ("못 끝냄", d.Missed.ToString(), "날짜가 지났는데 안 끝냄", BadHex),
                ("남음", d.Open.ToString(), "앞으로 할 일", OpenHex), ("완료율", pct + "%", "끝냄 ÷ 전체", pct >= 80 ? GoodHex : pct >= 50 ? "F08C00" : BadHex)
            }
        });
        var charts = ChartsOf(d);
        foreach (var c in charts) { c.WidthCm = 12.4; c.HeightCm = 5.6; }
        b.Add(new OfficeFiles.Charts { Items = { charts[0], charts[1] } });
        b.Add(new OfficeFiles.Charts { Items = { charts[2], charts[3] } });
        b.Add(new OfficeFiles.Charts { Items = { charts[4], charts[5] } });

        var months = History(items, "month", true).OrderBy(x => x.Start).ToList();
        b.Add(new OfficeFiles.Para { Text = "월별 요약", Size = 13, Bold = true, Color = "4C6EF5", SpaceAfter = 4, PageBreakBefore = true });
        var mt = new OfficeFiles.Table { Widths = new[] { 3, 2, 2, 2, 2, 5, 4 } };
        mt.Rows.Add(new[] { "월", "일정", "끝냄", "못 끝냄", "남음", "완료율", "가장 많은 분류" });
        foreach (var m in months)
        {
            int bars = (int)Math.Round(m.RatePct / 10.0);
            mt.Rows.Add(new[] { m.Start.ToString("yyyy년 M월"), m.All.ToString(), m.Done.ToString(), m.Missed.ToString(), m.Open.ToString(), $"{new string('■', bars)}{new string('□', 10 - bars)} {m.RatePct}%", m.TopKind });
        }
        b.Add(mt);
        foreach (var m in months)
        {
            b.Add(new OfficeFiles.Para { Text = $"{m.Start:yyyy년 M월} · 일정 {m.All}개 (끝냄 {m.Done} · 못 끝냄 {m.Missed} · 완료율 {m.RatePct}%)", Size = 13, Bold = true, Color = "4C6EF5", SpaceAfter = 4 });
            var t = new OfficeFiles.Table { Widths = new[] { 3, 2, 7, 3, 2, 8 } };
            t.Rows.Add(new[] { "날짜", "시간", "일정", "분류 · 중요도", "상태", "메모 · 체크리스트" });
            foreach (var i in m.Items)
            {
                var extra = string.Join("\n", new[] { i.Note, Checks(i) }.Where(x => !string.IsNullOrWhiteSpace(x)));
                t.Rows.Add(new[] { $"{i.Date:M'/'d}({Wd[(int)i.Date.DayOfWeek]})", i.HasTime ? i.Time : "하루 종일", i.Title + (Repeat(i).Length > 0 ? $" ({Repeat(i)})" : ""),
                                   $"{i.Kind} · {i.PriorityName}", Status(i) + (i.DoneAt is DateTime da ? $"\n{da:M'/'d HH:mm}" : ""), extra });
                var st = Status(i);
                t.CellFill[(t.Rows.Count - 1, 4)] = st == "끝냄" ? "E3F5EA" : st == "못 끝냄" ? "FDE8E7" : "EDF2FF";
            }
            b.Add(t);
        }
        OfficeFiles.SaveDocx(path, b);
    }
}
