using System.Drawing.Drawing2D;
using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI;

/// <summary>한 달 달력. 날짜마다 공휴일·일정(최대 몇 개)·메모 표시. 날짜를 누르면 DayClicked</summary>
public sealed class CalendarView : Control
{
    readonly PlannerService P;
    public DateTime Month { get; private set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime Selected { get; private set; } = DateTime.Today;
    public event Action<DateTime> DayClicked;
    public event Action<DateTime> DayDoubleClicked;
    public bool Compact { get; set; }
    Rectangle _prev, _next, _today;
    int _hover = -1;
    static readonly string[] Wd = { "일", "월", "화", "수", "목", "금", "토" };

    public CalendarView(PlannerService p)
    {
        P = p;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        P.Changed += OnChanged;
    }

    void OnChanged() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Invalidate)); }

    protected override void Dispose(bool disposing) { if (disposing) P.Changed -= OnChanged; base.Dispose(disposing); }

    public void Go(DateTime d)
    {
        Selected = d.Date;
        Month = new DateTime(d.Year, d.Month, 1);
        Invalidate();
    }

    DateTime First => Month.AddDays(-(int)Month.DayOfWeek);
    int HeadH => Theme.S(Compact ? 30 : 36);
    int WdH => Theme.S(22);
    Rectangle Cell(int idx)
    {
        int cw = Width / 7, ch = (Height - HeadH - WdH) / 6;
        return new Rectangle(idx % 7 * cw, HeadH + WdH + idx / 7 * ch, cw, ch);
    }

    int HitIndex(Point p)
    {
        if (p.Y < HeadH + WdH) return -1;
        int cw = Math.Max(1, Width / 7), ch = Math.Max(1, (Height - HeadH - WdH) / 6);
        int c = Math.Min(6, p.X / cw), r = Math.Min(5, (p.Y - HeadH - WdH) / ch);
        return r * 7 + c;
    }

    protected override void OnMouseMove(MouseEventArgs e) { int h = HitIndex(e.Location); if (h != _hover) { _hover = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_prev.Contains(e.Location)) { Month = Month.AddMonths(-1); Invalidate(); return; }
        if (_next.Contains(e.Location)) { Month = Month.AddMonths(1); Invalidate(); return; }
        if (_today.Contains(e.Location)) { Go(DateTime.Today); DayClicked?.Invoke(Selected); return; }
        int i = HitIndex(e.Location);
        if (i < 0) return;
        Selected = First.AddDays(i);
        if (Selected.Month != Month.Month) Month = new DateTime(Selected.Year, Selected.Month, 1);
        Invalidate();
        DayClicked?.Invoke(Selected);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (HitIndex(e.Location) >= 0) DayDoubleClicked?.Invoke(Selected);
    }

    protected override void OnMouseWheel(MouseEventArgs e) { Month = Month.AddMonths(e.Delta > 0 ? -1 : 1); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var bold = Compact ? Theme.Bold : Theme.Big;
        // 머리: ◀ 2026년 11월 ▶   [오늘]
        int bw = Theme.S(28);
        _prev = new Rectangle(0, 0, bw, HeadH);
        TextRenderer.DrawText(g, "", Theme.Glyph, _prev, Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        var title = $"{Month:yyyy년 M월}";
        var ts = TextRenderer.MeasureText(title, bold);
        TextRenderer.DrawText(g, title, bold, new Rectangle(bw, 0, ts.Width + Theme.S(4), HeadH), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        _next = new Rectangle(bw + ts.Width + Theme.S(4), 0, bw, HeadH);
        TextRenderer.DrawText(g, "", Theme.Glyph, _next, Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        var tt = "오늘";
        var tsz = TextRenderer.MeasureText(tt, Theme.Small);
        _today = new Rectangle(Width - tsz.Width - Theme.S(16), (HeadH - Theme.S(22)) / 2, tsz.Width + Theme.S(14), Theme.S(22));
        using (var pth = Theme.Round(_today, Theme.S(6))) using (var b = new SolidBrush(Theme.CardHover)) g.FillPath(b, pth);
        TextRenderer.DrawText(g, tt, Theme.Small, _today, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        int cw = Width / 7;
        for (int c = 0; c < 7; c++)
            TextRenderer.DrawText(g, Wd[c], Theme.Small, new Rectangle(c * cw, HeadH, cw, WdH), c == 0 ? Theme.Bad : c == 6 ? Theme.Accent : Theme.Sub,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        using var grid = new Pen(Theme.Border);
        var small = Theme.Small;
        int lineH = TextRenderer.MeasureText("가", small).Height;
        for (int i = 0; i < 42; i++)
        {
            var d = First.AddDays(i);
            var r = Cell(i);
            bool inMonth = d.Month == Month.Month;
            if (i == _hover) using (var hb = new SolidBrush(Theme.CardHover)) g.FillRectangle(hb, r);
            g.DrawRectangle(grid, r.X, r.Y, r.Width, r.Height);
            if (d == Selected.Date) using (var sp = new Pen(Theme.Accent, Theme.S(2))) g.DrawRectangle(sp, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);

            var hol = PlannerService.Holiday(d);
            var col = !inMonth ? Theme.Border : hol != null || d.DayOfWeek == DayOfWeek.Sunday ? Theme.Bad : d.DayOfWeek == DayOfWeek.Saturday ? Theme.Accent : Theme.Text;
            var num = new Rectangle(r.X + Theme.S(4), r.Y + Theme.S(2), Theme.S(24), lineH + Theme.S(2));
            if (d == DateTime.Today)
            {
                using var tb = new SolidBrush(Theme.Accent);
                g.FillEllipse(tb, num.X - Theme.S(2), num.Y, Theme.S(24), Theme.S(22));
                col = Color.White;
            }
            TextRenderer.DrawText(g, d.Day.ToString(), d == DateTime.Today ? Theme.Bold : small, new Rectangle(num.X - Theme.S(2), num.Y, Theme.S(24), Theme.S(22)), col,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (!inMonth) continue;
            int y = r.Y + Theme.S(4);
            if (hol != null && r.Width > Theme.S(60))
                TextRenderer.DrawText(g, hol, small, new Rectangle(r.X + Theme.S(28), y, r.Width - Theme.S(30), lineH), Theme.Bad, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            if (P.HasNotes(d))
                TextRenderer.DrawText(g, "", Theme.Glyph, new Rectangle(r.Right - Theme.S(18), r.Bottom - Theme.S(18), Theme.S(16), Theme.S(16)), Theme.Sub, TextFormatFlags.HorizontalCenter);
            y = r.Y + Theme.S(26);
            foreach (var dd in P.DDaysOn(d).Take(1))
            {
                if (y + lineH > r.Bottom) break;
                var lbl = dd.Kind == "since" && d.Date != dd.Date.Date ? $"♥ {dd.Title} {(d - dd.Date.Date).Days + 1}일" : dd.Kind == "yearly" ? $"♥ {dd.Title}" : $"◎ {dd.Title}";
                if (dd.Kind == "since" && d.Month == dd.Date.Month && d.Day == dd.Date.Day && d.Year > dd.Date.Year) lbl = $"♥ {dd.Title} {d.Year - dd.Date.Year}주년";
                TextRenderer.DrawText(g, lbl, small, new Rectangle(r.X + Theme.S(4), y, r.Width - Theme.S(8), lineH), PlannerDashboard.DDayColor, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += lineH;
            }
            var items = P.On(d);
            int room = Math.Max(0, (r.Bottom - y - Theme.S(2)) / lineH);
            if (room == 0 || r.Width < Theme.S(56))
            {
                if (items.Count > 0)
                {
                    int left = items.Count(x => !x.Done);
                    using var db = new SolidBrush(left == 0 ? Theme.Good : items.Any(x => !x.Done && x.Priority >= 2) ? Theme.Warn : Theme.Accent);
                    int dot = Theme.S(7);
                    g.FillEllipse(db, r.X + r.Width / 2 - dot / 2, r.Bottom - dot - Theme.S(5), dot, dot);
                    if (items.Count > 1 && r.Width >= Theme.S(40))
                        TextRenderer.DrawText(g, items.Count.ToString(), small, new Rectangle(r.X + r.Width / 2 + Theme.S(4), r.Bottom - lineH - Theme.S(1), Theme.S(20), lineH), Theme.Sub, TextFormatFlags.Left);
                }
                continue;
            }
            int shown = 0;
            foreach (var it in items)
            {
                if (shown >= room - (items.Count > room ? 1 : 0)) break;
                var c = it.Done ? Theme.Sub : it.Priority == 3 ? Theme.Bad : it.Priority == 2 ? Theme.Warn : Theme.Text;
                var txt = (it.Done ? "✓ " : it.Alarm ? "⏰" : "") + (it.Source.Length > 0 ? "↓" : "") + (it.HasTime ? it.Time + " " : "") + it.Title + (it.Checks.Count > 0 ? " " + it.ChecksText : "");
                using (var kb = new SolidBrush(PlannerDashboard.KindColor(it.Kind))) g.FillRectangle(kb, r.X + Theme.S(3), y + Theme.S(3), Theme.S(3), lineH - Theme.S(6));
                TextRenderer.DrawText(g, txt, small, new Rectangle(r.X + Theme.S(8), y, r.Width - Theme.S(10), lineH), c, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += lineH; shown++;
            }
            if (items.Count > shown)
                TextRenderer.DrawText(g, $"+{items.Count - shown}개 더", small, new Rectangle(r.X + Theme.S(4), y, r.Width - Theme.S(8), lineH), Theme.Sub, TextFormatFlags.Left);
        }
    }
}

/// <summary>
/// 달력 왼쪽 대시보드 (도식): 숫자 칸 · 이번 달 완료 도넛 · 앞으로 7일 막대 · 주로 하는 일(분류) 막대 · 조언 · 먼저 할 일
/// </summary>
public sealed class PlannerDashboard : Control
{
    readonly PlannerService P;
    public event Action<PlanItem> ItemClicked;
    public event Action<DateTime> DayClicked;
    /// <summary>대시보드 메뉴에서 설정을 바꿨을 때 (예: '다음' 줄 숨기기)</summary>
    public event Action SettingsChanged;
    readonly List<(Rectangle r, PlanItem i)> _hits = new();
    readonly List<(Rectangle r, DateTime d)> _dayHits = new();
    /// <summary>누르면 일정 목록이 뜨는 곳 (숫자 칸·도넛·분류·중요도·지난 7일)</summary>
    readonly List<(Rectangle r, string title, Func<List<PlanItem>> get)> _lists = new();
    readonly ToolTip _tip = new() { InitialDelay = 300 };
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 30_000 };
    string _tipText = "";
    public bool Compact { get; set; }
    // '다음' 줄과 '지금 맞추기' 버튼
    Rectangle _nextRect, _syncRect, _historyRect;
    PlanItem _nextItem;
    bool _syncing;
    string _syncMsg = "", _syncTip = "";
    DateTime _syncMsgUntil;
    static AppHost Host => AppHost.Current;

    public static readonly Color[] KindColors =
    {
        Color.FromArgb(99, 140, 255), Color.FromArgb(255, 159, 67), Color.FromArgb(46, 204, 113), Color.FromArgb(235, 87, 87),
        Color.FromArgb(171, 120, 255), Color.FromArgb(255, 205, 64), Color.FromArgb(32, 191, 191), Color.FromArgb(150, 150, 160)
    };
    public static readonly Color DDayColor = Color.FromArgb(240, 98, 146);
    public static Color KindColor(string kind)
    {
        int i = PlannerService.CategoryNames.ToList().IndexOf(kind);
        return KindColors[i < 0 ? KindColors.Length - 1 : Math.Min(i, KindColors.Length - 1)];
    }

    public PlannerDashboard(PlannerService p)
    {
        P = p;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        P.Changed += OnChanged;
        _tick.Tick += (_, _) => { if (Visible) Invalidate(); }; // 다음 일정까지 남은 시간 갱신
        _tick.Start();
    }

    void OnChanged() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Invalidate)); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { P.Changed -= OnChanged; _tick.Dispose(); _tip.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = _hits.FirstOrDefault(x => x.r.Contains(e.Location));
        var l = _lists.FirstOrDefault(x => x.r.Contains(e.Location));
        var d = _dayHits.FirstOrDefault(x => x.r.Contains(e.Location));
        bool onNext = _nextRect.Contains(e.Location), onSync = _syncRect.Contains(e.Location), onHist = _historyRect.Contains(e.Location);
        Cursor = h.i != null || l.get != null || d.d != default || onNext || onSync || onHist ? Cursors.Hand : Cursors.Default;
        var tip = onHist ? "누르면 일정 내역 (년별 → 월별 → 일자별로 내려가며 보기)" : onSync ? (_syncTip.Length > 0 && DateTime.Now < _syncMsgUntil ? _syncTip : "다른 PC·달력 서버와 지금 바로 맞춥니다")
                : onNext ? "누르면: 이 일정 열기 · 보여 줄 일정 고르기 · 자동 · 숨기기"
                : h.i != null ? $"'{h.i.Title}' 고치기" : l.get != null ? $"{l.title} — 누르면 목록" : d.d != default ? $"{d.d:M월 d일} 일정 보기" : "";
        if (tip != _tipText) { _tipText = tip; if (tip.Length == 0) _tip.Hide(this); else _tip.Show(tip, this, e.X + Theme.S(14), e.Y + Theme.S(18), 3000); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _tipText = ""; _tip.Hide(this); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (_syncRect.Contains(e.Location)) { RunSync(); return; }
        if (_nextRect.Contains(e.Location)) { ShowNextMenu(new Point(_nextRect.X, _nextRect.Bottom)); return; }
        if (_historyRect.Contains(e.Location)) { ShowHistory(); return; }
        var h = _hits.FirstOrDefault(x => x.r.Contains(e.Location));
        if (h.i != null) { ItemClicked?.Invoke(h.i); return; }
        var l = _lists.FirstOrDefault(x => x.r.Contains(e.Location));
        if (l.get != null) { ShowList(l.title, l.get(), e.Location); return; }
        var d = _dayHits.FirstOrDefault(x => x.r.Contains(e.Location));
        if (d.d != default) DayClicked?.Invoke(d.d);
    }

    /// <summary>지난 내역 창 (일자별·월별·년별). 일정을 두 번 누르면 달력에서 그 일정으로</summary>
    public void ShowHistory()
    {
        _tip.Hide(this); _tipText = "";
        using var d = new PlanHistoryDialog(P);
        d.ShowDialog(FindForm());
        if (d.Picked != null) ItemClicked?.Invoke(d.Picked);
    }

    /// <summary>'다음' 줄 메뉴: 열기 · 자동 · 일정 고르기 · 숨기기</summary>
    void ShowNextMenu(Point at)
    {
        var h = Host; if (h == null) return;
        _tip.Hide(this); _tipText = "";
        var st = h.S;
        var m = new ContextMenuStrip { Font = Theme.Base, ShowItemToolTips = true };
        if (_nextItem != null) { var it = _nextItem; m.Items.Add($"'{it.Title}' 열기".Replace("&", "&&"), null, (_, _) => ItemClicked?.Invoke(it)); m.Items.Add(new ToolStripSeparator()); }
        var pinned = P.Pinned(st.PlanNextPin);
        m.Items.Add(new ToolStripMenuItem("자동: 시간이 정해진 가장 가까운 일정", null, (_, _) => { st.PlanNextPin = ""; h.Save(); Invalidate(); }) { Checked = pinned == null });
        var pick = new ToolStripMenuItem("보여 줄 일정 직접 고르기");
        var list = P.Upcoming();
        if (list.Count == 0) pick.DropDownItems.Add(new ToolStripMenuItem("앞으로 60일 안에 남은 일정이 없습니다") { Enabled = false });
        foreach (var i in list)
        {
            var it = i;
            var text = $"{i.Date:M'/'d}({"일월화수목금토"[(int)i.Date.DayOfWeek]}) {(i.HasTime ? i.Time : "하루 종일")} {i.Title}";
            pick.DropDownItems.Add(new ToolStripMenuItem(text.Replace("&", "&&"), null, (_, _) => { st.PlanNextPin = it.Id; h.Save(); Invalidate(); })
            { Checked = pinned?.Id == it.Id, ToolTipText = "이 일정까지 남은 시간을 보여 줍니다. 끝내거나 지나면 다시 자동으로 돌아갑니다." });
        }
        m.Items.Add(pick);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("이 줄 숨기기", null, (_, _) => { st.PlanNextShow = false; h.Save(); Invalidate(); SettingsChanged?.Invoke(); })
        { ToolTipText = "달력 화면 위쪽 '다음 일정 줄' 스위치로 다시 켤 수 있습니다." });
        m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
        m.Show(this, at);
    }

    /// <summary>폴더·달력 서버 동기화를 지금 바로</summary>
    async void RunSync()
    {
        var h = Host; if (h == null || _syncing) return;
        if (!h.PlanSync.Enabled && !h.CalDav.Enabled)
        {
            SetSyncMsg("맞출 곳 없음", "아직 맞출 곳이 없습니다. 달력 화면의 '다른 PC와 맞추기'(네이버 캘린더 같은 달력 서버나 공유 폴더)를 먼저 정하세요.", true);
            return;
        }
        _syncing = true; _syncMsg = "맞추는 중…"; Invalidate();
        var parts = new List<string>(); bool bad = false;
        try
        {
            if (h.PlanSync.Enabled) { var r = h.PlanSync.SyncNow(); parts.Add("폴더: " + r); bad |= r.StartsWith("실패"); }
            if (h.CalDav.Enabled) { var r = await h.CalDav.SyncAsync(); parts.Add("달력 서버: " + r); bad |= r.Contains("실패") || r.Contains("오류"); }
        }
        catch (Exception ex) { parts.Add("실패: " + ex.Message); bad = true; }
        finally { _syncing = false; }
        if (IsDisposed) return;
        SetSyncMsg(bad ? "⚠ 맞추기 실패" : "✔ 맞춤", string.Join("\n", parts), bad);
    }

    void SetSyncMsg(string shortText, string tip, bool bad)
    {
        _syncMsg = shortText; _syncTip = tip; _syncMsgUntil = DateTime.Now.AddSeconds(bad ? 30 : 8);
        Invalidate();
        if (IsHandleCreated && Visible) { _tipText = tip; _tip.Show(tip, this, _syncRect.Left, _syncRect.Bottom + Theme.S(4), bad ? 8000 : 4000); }
        var t = new System.Windows.Forms.Timer { Interval = (bad ? 30 : 8) * 1000 };
        t.Tick += (_, _) => { t.Dispose(); if (!IsDisposed) Invalidate(); };
        t.Start();
    }

    /// <summary>누른 숫자·그래프에 해당하는 일정 목록. 고르면 그 일정으로 이동</summary>
    void ShowList(string title, List<PlanItem> items, Point at)
    {
        _tip.Hide(this); _tipText = "";
        var m = new ContextMenuStrip { Font = Theme.Base, ShowItemToolTips = true };
        m.Items.Add(new ToolStripMenuItem($"{title} · {items.Count}개") { Enabled = false });
        m.Items.Add(new ToolStripSeparator());
        if (items.Count == 0) m.Items.Add(new ToolStripMenuItem("해당 일정이 없습니다") { Enabled = false });
        const int max = 25;
        var now = DateTime.Now;
        foreach (var i in items.Take(max))
        {
            var it = i;
            var text = $"{(i.Done ? "✔ " : i.Due < now ? "⚠ " : "")}{i.Date:M'/'d}({"일월화수목금토"[(int)i.Date.DayOfWeek]}) {(i.HasTime ? i.Time + " " : "")}{i.Title}";
            var mi = new ToolStripMenuItem(text.Replace("&", "&&"), null, (_, _) => ItemClicked?.Invoke(it))
            {
                ToolTipText = $"{i.Kind} · 중요도 {i.PriorityName}" + (i.Done ? " · 끝냄" : i.Due < now ? " · 밀림" : "") + (i.Note.Length > 0 ? "\n메모: " + (i.Note.Length > 80 ? i.Note[..80] + "…" : i.Note) : ""),
                ForeColor = i.Done ? SystemColors.GrayText : SystemColors.ControlText
            };
            m.Items.Add(mi);
        }
        if (items.Count > max) m.Items.Add(new ToolStripMenuItem($"… 외 {items.Count - max}개 (달력에서 확인)") { Enabled = false });
        m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
        m.Show(this, at);
    }

    static void Txt(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags fl = TextFormatFlags.Left | TextFormatFlags.VerticalCenter) =>
        TextRenderer.DrawText(g, s, f, r, c, fl | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        _hits.Clear(); _dayHits.Clear();
        int pad = Theme.S(12), w = Width - pad * 2, y = Theme.S(8);
        var s = P.Stats();
        var now = DateTime.Now;
        _lists.Clear();
        // 오른쪽 위: 지금 맞추기
        {
            var label = _syncing ? "맞추는 중…" : DateTime.Now < _syncMsgUntil && _syncMsg.Length > 0 ? _syncMsg : "⟳ 지금 맞추기";
            int bw = TextRenderer.MeasureText(label, Theme.Small).Width + Theme.S(16);
            _syncRect = new Rectangle(pad + w - bw, y + Theme.S(2), bw, Theme.S(22));
            using (var p = Theme.Round(_syncRect, Theme.S(6))) using (var pen = new Pen(Color.FromArgb(120, Theme.Accent))) g.DrawPath(pen, p);
            var sc = label.StartsWith("⚠") || label == "맞출 곳 없음" ? Theme.Warn : label.StartsWith("✔") ? Theme.Good : Theme.Accent;
            Txt(g, label, Theme.Small, _syncRect, sc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            Txt(g, $"{now:M월 d일} ({"일월화수목금토"[(int)now.DayOfWeek]})", Theme.Big, new Rectangle(pad, y, w - bw - Theme.S(6), Theme.S(26)), Theme.Text);
        }
        y += Theme.S(30);

        // 다음 일정까지 남은 시간 (고정한 일정이 있으면 그것, 없으면 시간이 정해진 가장 가까운 일정)
        var st = Host?.S;
        _nextRect = Rectangle.Empty; _nextItem = null;
        if (st?.PlanNextShow ?? true)
        {
            var pinned = P.Pinned(st?.PlanNextPin);
            var next = pinned ?? P.NextTimed();
            _nextItem = next;
            var nr = new Rectangle(pad, y, w, Theme.S(22));
            _nextRect = nr;
            using (var p = Theme.Round(nr, Theme.S(6))) using (var b = new SolidBrush(Color.FromArgb(40, Theme.Accent))) g.FillPath(b, p);
            if (next != null)
            {
                var start = PlannerService.StartOf(next);
                var left = start - now;
                string ls = left.TotalMinutes < 1 ? (next.HasTime ? "곧" : "오늘") : left.TotalHours < 1 ? $"{(int)left.TotalMinutes}분 뒤" :
                            left.TotalDays < 1 ? $"{(int)left.TotalHours}시간 {left.Minutes}분 뒤" : $"{(int)left.TotalDays}일 {left.Hours}시간 뒤";
                var dayTxt = next.Date.Date == DateTime.Today ? (next.HasTime ? "" : "오늘 ") : next.Date.Date == DateTime.Today.AddDays(1) ? "내일 " : $"{next.Date:M'/'d} ";
                var col = left.TotalMinutes <= 60 ? Theme.Warn : Theme.Accent;
                var head = pinned != null ? "📌 고정" : "⏱ 다음";
                Txt(g, $"{head}: {dayTxt}{(next.HasTime ? next.Time + " " : "")}{next.Title}", Theme.Small, new Rectangle(nr.X + Theme.S(8), nr.Y, nr.Width - Theme.S(124), nr.Height), Theme.Text);
                Txt(g, ls, Theme.Bold, new Rectangle(nr.Right - Theme.S(116), nr.Y, Theme.S(108), nr.Height), col, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            else Txt(g, "⏱ 시간이 정해진 다음 일정이 없습니다 (누르면 일정 고르기)", Theme.Small, new Rectangle(nr.X + Theme.S(8), nr.Y, nr.Width - Theme.S(16), nr.Height), Theme.Sub);
            y += nr.Height + Theme.S(8);
        }

        // ① 숫자 칸 4개
        var tiles = new[]
        {
            ("오늘 남음", s.todayLeft, s.todayLeft > 0 ? Theme.Accent : Theme.Good),
            ("오늘 완료", s.todayDone, Theme.Good),
            ("밀린 일", s.overdue, s.overdue > 0 ? Theme.Bad : Theme.Sub),
            ("이번 주 남음", s.weekLeft, s.weekLeft > 0 ? Theme.Warn : Theme.Sub)
        };
        int gap = Theme.S(6), tw = (w - gap * 3) / 4, th = Theme.S(Compact ? 50 : 58);
        for (int i = 0; i < 4; i++)
        {
            var r = new Rectangle(pad + i * (tw + gap), y, tw, th);
            using (var p = Theme.Round(r, Theme.S(8))) using (var b = new SolidBrush(Theme.CardHover)) g.FillPath(b, p);
            using (var b = new SolidBrush(tiles[i].Item3)) g.FillRectangle(b, r.X + Theme.S(8), r.Bottom - Theme.S(4), r.Width - Theme.S(16), Theme.S(2));
            Txt(g, tiles[i].Item2.ToString(), Theme.Big, new Rectangle(r.X, r.Y + Theme.S(2), r.Width, r.Height / 2 + Theme.S(4)), tiles[i].Item3, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            Txt(g, tiles[i].Item1, Theme.Small, new Rectangle(r.X, r.Y + r.Height / 2, r.Width, r.Height / 2 - Theme.S(4)), Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            Func<List<PlanItem>> get = i switch { 0 => P.TodayOpen, 1 => P.TodayDone, 2 => P.OverdueList, _ => P.WeekOpen };
            _lists.Add((r, tiles[i].Item1, get));
        }
        y += th + Theme.S(10);

        // 디데이 (보이기로 한 것, 가까운 순)
        var dds = P.PinnedDDays();
        if (dds.Count > 0)
        {
            int cx = pad, rowH = Theme.S(Compact ? 40 : 44);
            int cw = (w - gap * 2) / 3;
            foreach (var d in dds.Take(3))
            {
                var r = new Rectangle(cx, y, cw, rowH);
                using (var p = Theme.Round(r, Theme.S(8))) using (var b = new SolidBrush(Color.FromArgb(55, DDayColor))) g.FillPath(b, p);
                Txt(g, d.Badge, Theme.Bold, new Rectangle(r.X + Theme.S(8), r.Y + Theme.S(2), r.Width - Theme.S(12), r.Height / 2), DDayColor);
                Txt(g, d.Title, Theme.Small, new Rectangle(r.X + Theme.S(8), r.Y + r.Height / 2 - Theme.S(1), r.Width - Theme.S(12), r.Height / 2), Theme.Text);
                _dayHits.Add((r, d.Next));
                cx += cw + gap;
            }
            y += rowH + Theme.S(10);
        }

        // ② 이번 달 도넛 + ③ 앞으로 7일 막대
        int chartH = Theme.S(Compact ? 112 : 128);
        int donut = Math.Min(chartH - Theme.S(20), Theme.S(110));
        var dr = new Rectangle(pad, y + Theme.S(16), donut, donut);
        Txt(g, "이번 달", Theme.Small, new Rectangle(pad, y, donut + Theme.S(20), Theme.S(16)), Theme.Sub);
        int mDone = s.monthDone, mOver = P.Shown.Count(i => !i.Done && i.Due < now && i.Date.Month == now.Month && i.Date.Year == now.Year);
        int mLeft = Math.Max(0, s.monthAll - mDone - mOver);
        DrawDonut(g, dr, new[] { (mDone, Theme.Good), (mOver, Theme.Bad), (mLeft, Theme.Accent) }, s.monthAll == 0 ? "-" : $"{mDone * 100 / Math.Max(1, s.monthAll)}%", "완료");
        _lists.Add((dr, $"{now:M월} 일정 전체", () => P.MonthItems()));
        int lx = dr.Right + Theme.S(10);
        int lgY = dr.Y + Theme.S(8);
        foreach (var (name, cnt, c, key) in new[] { ("완료", mDone, Theme.Good, "done"), ("밀림", mOver, Theme.Bad, "over"), ("남음", mLeft, Theme.Accent, "left") })
        {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, lx, lgY + Theme.S(4), Theme.S(8), Theme.S(8));
            Txt(g, $"{name} {cnt}", Theme.Small, new Rectangle(lx + Theme.S(12), lgY, Theme.S(70), Theme.S(16)), Theme.Text);
            _lists.Add((new Rectangle(lx, lgY - Theme.S(2), Theme.S(76), Theme.S(20)), $"{now:M월} {name}", () => P.MonthItems(key)));
            lgY += Theme.S(22);
        }
        int wx = lx + Theme.S(78), ww = pad + w - wx;
        if (ww > Theme.S(120))
        {
            Txt(g, "앞으로 7일", Theme.Small, new Rectangle(wx, y, ww, Theme.S(16)), Theme.Sub);
            var week = P.Week();
            int maxN = Math.Max(3, week.Max(x => x.left + x.done));
            int barTop = y + Theme.S(20), barBot = y + chartH - Theme.S(18);
            int slot = ww / 7, bw = Math.Max(Theme.S(8), slot - Theme.S(8));
            for (int k = 0; k < 7; k++)
            {
                var (day, left, done, imp) = week[k];
                int bx = wx + k * slot + (slot - bw) / 2;
                int hDone = (barBot - barTop) * done / maxN, hLeft = (barBot - barTop) * left / maxN;
                using (var bg = new SolidBrush(Theme.CardHover)) g.FillRectangle(bg, bx, barTop, bw, barBot - barTop);
                using (var b1 = new SolidBrush(Theme.Good)) g.FillRectangle(b1, bx, barBot - hDone, bw, hDone);
                using (var b2 = new SolidBrush(imp ? Theme.Warn : Theme.Accent)) g.FillRectangle(b2, bx, barBot - hDone - hLeft, bw, hLeft);
                if (left + done > 0) Txt(g, (left + done).ToString(), Theme.Small, new Rectangle(bx - Theme.S(4), barBot - hDone - hLeft - Theme.S(16), bw + Theme.S(8), Theme.S(15)), Theme.Text, TextFormatFlags.HorizontalCenter);
                var dc = k == 0 ? Theme.Accent : day.DayOfWeek == DayOfWeek.Sunday || PlannerService.Holiday(day) != null ? Theme.Bad : day.DayOfWeek == DayOfWeek.Saturday ? Theme.Accent : Theme.Sub;
                var lr = new Rectangle(wx + k * slot, barBot + Theme.S(2), slot, Theme.S(16));
                Txt(g, k == 0 ? "오늘" : "일월화수목금토"[(int)day.DayOfWeek].ToString(), Theme.Small, lr, dc, TextFormatFlags.HorizontalCenter);
                _dayHits.Add((new Rectangle(wx + k * slot, barTop, slot, barBot - barTop + Theme.S(18)), day));
            }
        }
        y += chartH + Theme.S(8);

        // ④ 주로 하는 일 (분류)
        var kinds = P.KindStats();
        if (kinds.Count > 0)
        {
            Txt(g, "주로 하는 일 (지난 30일 ~ 앞으로 60일)", Theme.Bold, new Rectangle(pad, y, w, Theme.S(20)), Theme.Text);
            y += Theme.S(24);
            int total = kinds.Sum(k => k.all);
            // 비율 띠
            int x0 = pad;
            var band = new Rectangle(pad, y, w, Theme.S(10));
            using (var clip = Theme.Round(band, Theme.S(5)))
            {
                g.SetClip(clip);
                foreach (var k in kinds)
                {
                    int kw = (int)Math.Round(w * k.all / (double)total);
                    using var b = new SolidBrush(KindColor(k.kind));
                    g.FillRectangle(b, x0, y, Math.Max(1, kw), band.Height);
                    var kk = k.kind;
                    _lists.Add((new Rectangle(x0, y - Theme.S(3), Math.Max(1, kw), band.Height + Theme.S(6)), $"분류 '{kk}'", () => P.KindItems(kk)));
                    x0 += kw;
                }
                g.ResetClip();
            }
            y += Theme.S(16);
            int maxK = kinds.Max(k => k.all);
            int nameW = Theme.S(78), cntW = Theme.S(70), bar = w - nameW - cntW;
            foreach (var k in kinds.Take(Compact ? 4 : 6))
            {
                var c = KindColor(k.kind);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, pad, y + Theme.S(5), Theme.S(8), Theme.S(8));
                Txt(g, k.kind, Theme.Small, new Rectangle(pad + Theme.S(12), y, nameW - Theme.S(12), Theme.S(18)), Theme.Text);
                var br = new Rectangle(pad + nameW, y + Theme.S(4), bar, Theme.S(10));
                using (var bg = new SolidBrush(Theme.CardHover)) g.FillRectangle(bg, br);
                int fw = Math.Max(Theme.S(3), bar * k.all / maxK);
                using (var b = new SolidBrush(Color.FromArgb(110, c))) g.FillRectangle(b, br.X, br.Y, fw, br.Height);
                if (k.done > 0) using (var b = new SolidBrush(c)) g.FillRectangle(b, br.X, br.Y, Math.Max(1, fw * k.done / k.all), br.Height);
                Txt(g, $"{k.all}개 · {k.all * 100 / total}%", Theme.Small, new Rectangle(br.Right + Theme.S(6), y, cntW, Theme.S(18)), Theme.Sub);
                var kn = k.kind;
                _lists.Add((new Rectangle(pad, y, w, Theme.S(20)), $"분류 '{kn}' (끝낸 것 {k.done}개)", () => P.KindItems(kn)));
                y += Theme.S(20);
            }
            Txt(g, "진한 부분 = 끝낸 것", Theme.Small, new Rectangle(pad, y, w, Theme.S(16)), Theme.Sub);
            y += Theme.S(22);
        }

        // ④-2 중요도별 남은 일 + 지난 7일 끝낸 일 · 연속 달성 (바탕화면 달력은 창이 넉넉할 때만)
        if (!Compact || Height > Theme.S(760))
        {
            int colGap = Theme.S(12), half = (w - colGap) / 2;
            Txt(g, "중요도별 남은 일 (30일)", Theme.Bold, new Rectangle(pad, y, half, Theme.S(20)), Theme.Text);
            var pl = P.PriorityLeft();
            int pmax = Math.Max(1, pl.Max());
            var pcol = new[] { Theme.Sub, Theme.Accent, Theme.Warn, Theme.Bad };
            int py = y + Theme.S(24), pn = Theme.S(36), pc = Theme.S(28), pbar = half - pn - pc;
            for (int pr = 3; pr >= 0; pr--)
            {
                var name = PlannerService.PriorityNames[pr];
                Txt(g, name, Theme.Small, new Rectangle(pad, py, pn, Theme.S(16)), Theme.Text);
                var br = new Rectangle(pad + pn, py + Theme.S(4), pbar, Theme.S(9));
                using (var bg = new SolidBrush(Theme.CardHover)) g.FillRectangle(bg, br);
                if (pl[pr] > 0) using (var b = new SolidBrush(pcol[pr])) g.FillRectangle(b, br.X, br.Y, Math.Max(Theme.S(3), pbar * pl[pr] / pmax), br.Height);
                Txt(g, pl[pr].ToString(), Theme.Small, new Rectangle(br.Right + Theme.S(4), py, pc, Theme.S(16)), pl[pr] > 0 ? pcol[pr] : Theme.Sub);
                int pp = pr;
                _lists.Add((new Rectangle(pad, py, half, Theme.S(18)), $"중요도 {name} · 남은 일", () => P.PriorityItems(pp)));
                py += Theme.S(18);
            }

            int rx = pad + half + colGap;
            var past = P.Past7();
            int streak = P.Streak();
            int pDone = past.Sum(x => x.done), pAll = past.Sum(x => x.all);
            Txt(g, "지난 7일 끝낸 일", Theme.Bold, new Rectangle(rx, y, half, Theme.S(20)), Theme.Text);
            Txt(g, pAll == 0 ? "-" : $"{pDone}/{pAll}", Theme.Small, new Rectangle(rx, y, half, Theme.S(20)), Theme.Sub, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            int bTop = y + Theme.S(24), bBot = y + Theme.S(24 + 50), slot = half / 7, bw = Math.Max(Theme.S(6), slot - Theme.S(8));
            int pm = Math.Max(2, past.Max(x => x.all));
            for (int k = 0; k < 7; k++)
            {
                var (day, all, done) = past[k];
                int bx = rx + k * slot + (slot - bw) / 2;
                using (var bg = new SolidBrush(Theme.CardHover)) g.FillRectangle(bg, bx, bTop, bw, bBot - bTop);
                int ha = (bBot - bTop) * all / pm, hd = (bBot - bTop) * done / pm;
                using (var b0 = new SolidBrush(Color.FromArgb(90, Theme.Bad))) g.FillRectangle(b0, bx, bBot - ha, bw, ha - hd); // 못 끝낸 것
                using (var b1 = new SolidBrush(Theme.Good)) g.FillRectangle(b1, bx, bBot - hd, bw, hd);
                Txt(g, k == 6 ? "오늘" : "일월화수목금토"[(int)day.DayOfWeek].ToString(), Theme.Small, new Rectangle(rx + k * slot, bBot + Theme.S(1), slot, Theme.S(15)), k == 6 ? Theme.Accent : Theme.Sub, TextFormatFlags.HorizontalCenter);
                var dd = day;
                _lists.Add((new Rectangle(rx + k * slot, bTop, slot, bBot - bTop + Theme.S(16)), $"{day:M월 d일} 일정 (끝냄 {done}/{all})", () => P.DayItems(dd)));
            }
            int sy = bBot + Theme.S(18);
            var stTxt = streak > 0 ? $"🔥 {streak}일 연속 다 끝냄" : "다 끝낸 날이 이어지면 여기 표시";
            Txt(g, stTxt, streak > 0 ? Theme.Bold : Theme.Small, new Rectangle(rx, sy, half, Theme.S(18)), streak > 0 ? Theme.Warn : Theme.Sub);
            y = Math.Max(py, sy + Theme.S(18)) + Theme.S(10);
        }

        // ⑤ 조언
        // (누르면 지난 내역: 일자별·월별·년별)
        var adv = P.Advice();
        const string histTxt = "📅 지난 내역 ›";
        int hw = TextRenderer.MeasureText(histTxt, Theme.Small).Width + Theme.S(10);
        var asz = TextRenderer.MeasureText(adv, Theme.Small, new Size(w - Theme.S(16) - hw, 999), TextFormatFlags.WordBreak);
        var ar = new Rectangle(pad, y, w, Math.Max(asz.Height, Theme.S(18)) + Theme.S(12));
        using (var p = Theme.Round(ar, Theme.S(8))) using (var b = new SolidBrush(Theme.CardHover)) g.FillPath(b, p);
        TextRenderer.DrawText(g, adv, Theme.Small, new Rectangle(ar.X + Theme.S(8), ar.Y + Theme.S(6), ar.Width - Theme.S(16) - hw, asz.Height), s.overdue > 0 ? Theme.Warn : Theme.Text, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        Txt(g, histTxt, Theme.Small, new Rectangle(ar.Right - hw - Theme.S(4), ar.Y, hw, ar.Height), Theme.Accent, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        _historyRect = ar;
        y += ar.Height + Theme.S(10);

        // ⑥ 먼저 할 일
        Txt(g, "먼저 할 일 (추천 순서)", Theme.Bold, new Rectangle(pad, y, w, Theme.S(20)), Theme.Text);
        y += Theme.S(24);
        var picks = P.Recommend(10);
        if (picks.Count == 0) Txt(g, "남은 일이 없습니다.", Theme.Small, new Rectangle(pad, y, w, Theme.S(18)), Theme.Sub);
        int n = 0;
        foreach (var pk in picks)
        {
            int lh = Theme.S(38);
            if (y + lh > Height - Theme.S(4)) break;
            n++;
            var col = pk.Group switch { "밀린 일" or "지금 바로" => Theme.Bad, "오늘 안에" => Theme.Warn, "계획 세워 미리" => Theme.Accent, _ => Theme.Sub };
            var r = new Rectangle(pad, y, w, lh - Theme.S(4));
            using (var b = new SolidBrush(col)) g.FillRectangle(b, r.X, r.Y + Theme.S(3), Theme.S(3), r.Height - Theme.S(6));
            var kc = KindColor(pk.Item.Kind);
            var kt = pk.Item.Kind;
            var ksz = TextRenderer.MeasureText(kt, Theme.Small);
            var kr = new Rectangle(r.Right - ksz.Width - Theme.S(10), r.Y + Theme.S(2), ksz.Width + Theme.S(8), Theme.S(16));
            using (var p = Theme.Round(kr, Theme.S(6))) using (var b = new SolidBrush(Color.FromArgb(60, kc))) g.FillPath(b, p);
            Txt(g, kt, Theme.Small, kr, kc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            Txt(g, $"{n}. {pk.Item.Title}" + (pk.Item.Checks.Count > 0 ? $"  {pk.Item.ChecksText}" : ""), Theme.Small, new Rectangle(r.X + Theme.S(8), r.Y, kr.X - r.X - Theme.S(12), r.Height / 2 + Theme.S(2)), Theme.Text);
            Txt(g, $"[{pk.Group}] {pk.Why}", Theme.Small, new Rectangle(r.X + Theme.S(8), r.Y + r.Height / 2, r.Width - Theme.S(8), r.Height / 2), col);
            _hits.Add((r, pk.Item));
            y += lh;
        }
    }

    static void DrawDonut(Graphics g, Rectangle r, (int n, Color c)[] parts, string center, string sub)
    {
        int thick = Math.Max(Theme.S(10), r.Width / 7);
        var ring = Rectangle.Inflate(r, -thick / 2, -thick / 2);
        using (var bg = new Pen(Theme.CardHover, thick)) g.DrawEllipse(bg, ring);
        int total = parts.Sum(p => p.n);
        float start = -90;
        if (total > 0)
            foreach (var (n, c) in parts)
            {
                if (n <= 0) continue;
                float sweep = 360f * n / total;
                using var pen = new Pen(c, thick);
                g.DrawArc(pen, ring, start, Math.Max(1, sweep - (parts.Count(p => p.n > 0) > 1 ? 2 : 0)));
                start += sweep;
            }
        TextRenderer.DrawText(g, center, Theme.Big, new Rectangle(r.X, r.Y + r.Height / 2 - Theme.S(18), r.Width, Theme.S(24)), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(r.X, r.Y + r.Height / 2 + Theme.S(4), r.Width, Theme.S(16)), Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>대시보드(왼쪽, 넓게) + 달력(오른쪽) 한 묶음. 메인 화면과 바탕화면 달력이 같이 씀</summary>
public sealed class PlannerBoard : Panel
{
    public readonly CalendarView Calendar;
    public readonly PlannerDashboard Dash;

    public PlannerBoard(PlannerService p, bool compact)
    {
        BackColor = Theme.Card;
        DoubleBuffered = true;
        Calendar = new CalendarView(p) { Dock = DockStyle.Fill, BackColor = Theme.Card, Compact = compact };
        Dash = new PlannerDashboard(p) { Dock = DockStyle.Left, Width = Theme.S(400), BackColor = Theme.Panel, Compact = compact };
        Controls.Add(Calendar);
        Controls.Add(Dash);
        Height = Theme.S(compact ? 520 : 860);
        Dash.DayClicked += d => Calendar.Go(d);
    }

    /// <summary>대시보드는 폭의 45% 정도 (최소 330, 최대 560), 나머지가 달력</summary>
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int want = Math.Clamp((int)(Width * 0.45), Theme.S(330), Theme.S(560));
        if (Width - want < Theme.S(320)) want = Math.Max(Theme.S(260), Width - Theme.S(320));
        if (Dash.Width != want) Dash.Width = want;
    }
}

/// <summary>하루 편집: 일정 목록(완료 체크·고치기·지우기) + 새 일정 + 그날 메모</summary>
public sealed class DayEditor : Stack
{
    readonly PlannerService P;
    DateTime _day;
    readonly Label _title = Theme.Lbl("", Theme.Big, Theme.Text);
    readonly Stack _items = new(false) { Gap = Theme.S(4) };
    readonly TextBox _new = Theme.Input("", 280);
    readonly ComboBox _time, _prio, _alarm, _repeat, _kind;
    readonly Toggle _mail = new("메일로도", false);
    static readonly (string id, string text)[] AutoModes = { ("", "지나면: 기본 설정"), ("on", "지나면: 자동 완료"), ("off", "지나면: 직접 체크") };
    readonly ComboBox _auto = Theme.Combo(AutoModes.Select(a => a.text), 140);
    readonly TextBox _memo = new()
    {
        Multiline = true, ScrollBars = ScrollBars.Vertical, Height = Theme.S(110), BackColor = Theme.Panel, ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle, Font = Theme.Base, AcceptsReturn = true
    };
    readonly Label _memoState = Theme.Lbl("", Theme.Small, Theme.Sub);
    PlanItem _editing;
    readonly FlatBtn _addBtn;
    System.Windows.Forms.Timer _memoTimer;
    Label _memoHead;
    readonly Label _quick = Theme.Lbl("", Theme.Small, Theme.Accent);
    readonly Stack _checks = new(false) { Gap = Theme.S(2) };
    readonly TextBox _checkNew = Theme.Input("", 260);
    readonly Label _checkHead = Theme.Lbl("체크리스트", Theme.Bold, Theme.Text);
    List<PlanCheck> _pendingChecks = new();
    List<PlanCheck> CurChecks => _editing?.Checks ?? _pendingChecks;
    // 메모 그림 (붙여넣기·파일). 새 일정이면 추가할 때 같이 저장
    List<string> _pendingImages = new();
    List<string> CurImages => _editing != null ? (_editing.Images ??= new()) : _pendingImages;
    readonly FlowLayoutPanel _pics = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = Color.Transparent, MaximumSize = new Size(Theme.S(900), 0) };
    readonly Label _picHead = Theme.Lbl("", Theme.Small, Theme.Sub);

    /// <summary>클립보드(스크린샷·복사한 그림 파일)에서 그림 넣기. 넣었으면 true</summary>
    bool PasteImage()
    {
        try
        {
            var names = new List<string>();
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is Image img)
            {
                using (img)
                {
                    Directory.CreateDirectory(PlannerService.ImageDir);
                    var name = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..8]}.png";
                    img.Save(PlannerService.ImagePath(name), System.Drawing.Imaging.ImageFormat.Png);
                    names.Add(name);
                }
            }
            else if (Clipboard.ContainsFileDropList())
                foreach (var f in Clipboard.GetFileDropList().Cast<string>())
                    try { names.Add(PlannerService.StoreImageFile(f)); } catch { }
            if (names.Count == 0) return false;
            AddImages(names);
            return true;
        }
        catch (Exception ex) { DarkDialog.Info(FindForm(), "그림 넣기", "그림을 넣지 못했습니다: " + ex.Message); return true; }
    }

    void AddImages(IEnumerable<string> names)
    {
        CurImages.AddRange(names);
        if (_editing != null) P.Update(_editing);
        RenderPics();
        _memoState.Text = _editing != null ? $"그림 저장됨 {DateTime.Now:HH:mm:ss}" : "새 일정을 추가하면 그림도 같이 저장됩니다"; _memoState.ForeColor = Theme.Good;
    }

    void PickImageFiles()
    {
        using var od = new OpenFileDialog { Filter = "그림|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp", Multiselect = true, Title = "메모에 넣을 그림" };
        if (od.ShowDialog(FindForm()) != DialogResult.OK) return;
        var names = new List<string>();
        foreach (var f in od.FileNames) try { names.Add(PlannerService.StoreImageFile(f)); } catch (Exception ex) { DarkDialog.Info(FindForm(), "그림 넣기", ex.Message); }
        if (names.Count > 0) AddImages(names);
    }

    /// <summary>메모 그림 작은 그림들 (누르면 크게, 오른쪽 클릭: 복사·빼기)</summary>
    void RenderPics()
    {
        if (IsDisposed) return;
        _pics.SuspendLayout();
        foreach (Control c in _pics.Controls.Cast<Control>().ToList()) { (c as PictureBox)?.Image?.Dispose(); c.Dispose(); }
        _pics.Controls.Clear();
        var list = CurImages;
        _picHead.Text = list.Count == 0 ? "그림: 스크린샷을 찍고 메모 칸에서 Ctrl+V, 또는 '그림 파일 넣기'" : $"그림 {list.Count}장 — 누르면 크게, 오른쪽 클릭으로 복사·빼기";
        foreach (var n in list.ToList())
        {
            var name = n;
            var path = PlannerService.ImagePath(name);
            Control tile;
            if (File.Exists(path))
            {
                Image thumb = null;
                try { using var fs = File.OpenRead(path); using var full = Image.FromStream(fs); thumb = full.GetThumbnailImage(Theme.S(140), Math.Max(1, (int)(Theme.S(140) * (double)full.Height / full.Width)), null, IntPtr.Zero); } catch { }
                var pb = new PictureBox { Image = thumb, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(Theme.S(140), Theme.S(96)), BackColor = Theme.Panel, Cursor = Cursors.Hand, Margin = new Padding(0, 0, Theme.S(8), Theme.S(8)), BorderStyle = BorderStyle.FixedSingle };
                pb.Click += (_, e) => { if (e is MouseEventArgs me && me.Button == MouseButtons.Right) return; Shell.Open(path); };
                tile = pb;
            }
            else tile = new Label { Text = "그림이 이 PC 에 없음\n(공유 폴더로 맞추면 같이 옴)", Size = new Size(Theme.S(140), Theme.S(96)), TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Sub, BackColor = Theme.Panel, Margin = new Padding(0, 0, Theme.S(8), Theme.S(8)), Font = Theme.Small };
            var m = new ContextMenuStrip { Font = Theme.Base };
            m.Items.Add("크게 보기", null, (_, _) => { if (File.Exists(path)) Shell.Open(path); });
            m.Items.Add("복사 (다른 곳에 붙여넣기)", null, (_, _) => { try { using var fs = File.OpenRead(path); using var im = Image.FromStream(fs); Clipboard.SetImage(new Bitmap(im)); } catch { } });
            m.Items.Add("파일 있는 곳 열기", null, (_, _) => Shell.OpenFolder(PlannerService.ImageDir));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("이 그림 빼기", null, (_, _) => { CurImages.Remove(name); if (_editing != null) P.Update(_editing); RenderPics(); });
            tile.ContextMenuStrip = m;
            Help.Attach(tile, "누르면 크게 봅니다. 오른쪽 클릭: 복사·빼기");
            _pics.Controls.Add(tile);
        }
        _pics.ResumeLayout();
        RelayoutUp();
    }

    /// <summary>입력 칸의 전각 글자를 바로 보통 글자로 (커서 자리 유지)</summary>
    static void HalfBox(TextBox tb)
    {
        tb.TextChanged += (_, _) =>
        {
            var h = PlannerService.Half(tb.Text);
            if (h == tb.Text) return;
            int pos = tb.SelectionStart;
            tb.Text = h;
            tb.SelectionStart = Math.Min(pos, h.Length);
        };
    }
    static bool QuickOn => AppHost.Current?.S.PlanQuickParse ?? true;

    /// <summary>한 줄 입력 미리보기 (새 일정을 쓸 때만)</summary>
    void UpdateQuick()
    {
        var t = _new.Text.Trim();
        string text = "";
        if (_editing == null && QuickOn && t.Length > 0)
        {
            var q = PlannerService.Parse(t, _day);
            if (q.Any) text = "한 줄 입력으로 읽음: " + q.Describe() + "  (틀리면 아래 칸에서 고르면 그쪽이 우선)";
        }
        if (_quick.Text == text) return;
        _quick.Text = text; _quick.Visible = text.Length > 0;
        (Parent as Stack)?.Relayout(); Relayout();
    }

    /// <summary>체크리스트 칸 다시 그리기 (고치는 일정 또는 새로 쓸 일정)</summary>
    void RenderChecks()
    {
        if (IsDisposed) return;
        _checks.SuspendLayout();
        foreach (Control c in _checks.Controls.Cast<Control>().ToList()) c.Dispose();
        _checks.Controls.Clear();
        var list = CurChecks;
        _checkHead.Text = list.Count == 0 ? "체크리스트 (준비할 것이 여러 개면 여기에)" : $"체크리스트 {list.Count(c => c.Done)}/{list.Count}" + (_editing == null ? " — 새 일정을 추가하면 같이 저장" : " — 다 체크하면 일정도 완료");
        foreach (var ck in list.ToList())
        {
            var c = ck;
            var t = new Toggle(c.Text, c.Done) { ForeColor = c.Done ? Theme.Sub : Theme.Text };
            t.CheckedChanged += (_, _) => { c.Done = t.Checked; if (_editing != null) P.CheckChanged(_editing); else RenderChecks(); };
            var x = Theme.Btn("빼기", (_, _) => { CurChecks.Remove(c); if (_editing != null) P.Update(_editing); else RenderChecks(); }, false, "\uE711");
            x.Height = Theme.S(24);
            var row = Theme.Row(t, x);
            _checks.Add(row);
        }
        _checks.ResumeLayout();
        Relayout();
    }

    void AddCheck()
    {
        foreach (var line in _checkNew.Text.Split(new[] { '\n', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0))
            CurChecks.Add(new PlanCheck { Text = line });
        _checkNew.Text = "";
        if (_editing != null) P.Update(_editing); else RenderChecks();
        _checkNew.Focus();
    }

    /// <summary>템플릿 메뉴: 넣기 · 지금 목록을 템플릿으로 · 내 템플릿 지우기</summary>
    void TemplateMenu(Control at)
    {
        var s = AppHost.Current?.S;
        var m = new ContextMenuStrip { Font = Theme.Base };
        var all = (s?.PlanTemplates ?? new()).Concat(PlannerService.DefaultTemplates.Where(d => !(s?.PlanTemplates ?? new()).Any(x => x.Name == d.Name))).ToList();
        // 제목과 겹치는 낱말이 있는 템플릿을 위로 (출장 → 출장 준비)
        var title = _new.Text;
        all = all.OrderByDescending(t => t.Name.Split(' ')[0] is var k && title.Contains(k)).ToList();
        foreach (var t in all)
        {
            var tt = t;
            m.Items.Add($"{t.Name}  ({t.Items.Count}개)", null, (_, _) =>
            {
                foreach (var it in tt.Items) if (!CurChecks.Any(c => c.Text == it)) CurChecks.Add(new PlanCheck { Text = it });
                if (_editing != null) P.Update(_editing); else RenderChecks();
            });
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("지금 체크리스트를 내 템플릿으로 저장…", null, (_, _) =>
        {
            if (CurChecks.Count == 0 || s == null) { DarkDialog.Info(FindForm(), "템플릿", "먼저 체크할 일을 넣어 주세요."); return; }
            var name = DarkDialog.Ask(FindForm(), "템플릿 저장", "템플릿 이름 (예: 출장 준비)", _new.Text.Trim());
            if (string.IsNullOrWhiteSpace(name)) return;
            s.PlanTemplates.RemoveAll(x => x.Name == name.Trim());
            s.PlanTemplates.Insert(0, new PlanTemplate { Name = name.Trim(), Items = CurChecks.Select(c => c.Text).ToList() });
            AppHost.Current.Save();
        });
        if (s != null && s.PlanTemplates.Count > 0)
        {
            var del = new ToolStripMenuItem("내 템플릿 지우기");
            foreach (var t in s.PlanTemplates.ToList())
            {
                var tt = t;
                del.DropDownItems.Add(t.Name, null, (_, _) => { s.PlanTemplates.Remove(tt); AppHost.Current.Save(); });
            }
            m.Items.Add(del);
        }
        m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
        m.Show(at, new Point(0, at.Height));
    }

    /// <summary>메모 칸 아래 손잡이: 위아래로 끌어 메모 칸 높이를 바꿈 (높이는 기억)</summary>
    Control MemoGrip()
    {
        var g = new Label { Height = Theme.S(10), Cursor = Cursors.SizeNS, BackColor = Theme.Border, Text = "", AutoSize = false };
        new ToolTip().SetToolTip(g, "위아래로 끌어 메모 칸 크기를 바꿉니다");
        int startY = 0, startH = 0; bool drag = false;
        g.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { drag = true; startY = Cursor.Position.Y; startH = _memo.Height; } };
        g.MouseMove += (_, _) =>
        {
            if (!drag) return;
            _memo.Height = Math.Clamp(startH + Cursor.Position.Y - startY, Theme.S(60), Theme.S(1500));
            RelayoutUp();
        };
        g.MouseUp += (_, _) =>
        {
            if (!drag) return;
            drag = false;
            if (AppHost.Current is AppHost h) { h.S.PlanMemoHeight = (int)Math.Round(_memo.Height / (Theme.S(100) / 100f)); h.Save(); }
            MemoResized?.Invoke();
        };
        return g;
    }

    /// <summary>메모 칸 높이를 손잡이로 바꿨을 때 (창이 맞춰 다시 배치)</summary>
    public event Action MemoResized;
    /// <summary>일정 목록을 다시 그렸을 때</summary>
    public event Action ItemsRendered;

    /// <summary>창 크기에 맞춰 메모 칸을 늘릴 때 (기본 높이 + 남는 공간)</summary>
    public int MemoBaseHeight => Theme.S(Math.Clamp(AppHost.Current?.S.PlanMemoHeight ?? 110, 60, 1500));
    public void SetMemoHeight(int px) { if (_memo.Height != px) { _memo.Height = Math.Max(Theme.S(60), px); } }

    void RelayoutUp()
    {
        Control c = this;
        while (c != null && c is not Pages.Page) c = c.Parent;
        if (c is Stack st) st.Relayout(); else { PerformLayout(); (Parent as Stack)?.Relayout(); }
    }

    /// <summary>쓰던 메모를 고치는 일정에 저장</summary>
    void FlushMemo()
    {
        if (_memoTimer == null) return;
        _memoTimer.Stop();
        if (_editing == null || _loading) return;
        var text = _memo.Text.TrimEnd();
        if (_editing.Note == text) return;
        _editing.Note = text;
        P.Update(_editing);
        _memoState.Text = $"메모 저장됨 {DateTime.Now:HH:mm:ss}"; _memoState.ForeColor = Theme.Good;
    }
    FlatBtn _resetBtn;
    Label _newHead;
    bool _loading;

    public static readonly string[] Times = BuildTimes();
    static string[] BuildTimes()
    {
        var l = new List<string> { "하루 종일" };
        for (int h = 6; h < 24; h++) { l.Add($"{h:00}:00"); l.Add($"{h:00}:30"); }
        for (int h = 0; h < 6; h++) { l.Add($"{h:00}:00"); l.Add($"{h:00}:30"); }
        return l.ToArray();
    }
    static readonly (string text, int min)[] Alarms = { ("알람 없음", -1), ("정각에", 0), ("5분 전", 5), ("10분 전", 10), ("30분 전", 30), ("1시간 전", 60), ("하루 전", 1440) };
    static readonly (string text, string id)[] Repeats = { ("반복 안 함", ""), ("매일", "daily"), ("매주", "weekly"), ("매달", "monthly") };

    public DayEditor(PlannerService p) : base(false)
    {
        P = p;
        BackColor = Theme.Card; Gap = Theme.S(8);
        _time = Theme.Combo(Times, 100); _time.DropDownStyle = ComboBoxStyle.DropDown;
        _prio = Theme.Combo(PlannerService.PriorityNames.Select(x => "중요도 " + x), 110);
        _alarm = Theme.Combo(Alarms.Select(a => a.text), 100);
        _repeat = Theme.Combo(Repeats.Select(r => r.text), 100);
        _kind = Theme.Combo(new[] { "분류: 자동" }.Concat(PlannerService.CategoryNames), 110);
        _new.Height = Theme.S(28);
        _new.PlaceholderText = "할 일·일정 (예: 보고서 제출, 병원 예약)";
        _new.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddOrSave(); } };
        _addBtn = Theme.Btn("추가", (_, _) => AddOrSave(), true, "");
        Add(_title);
        Add(_items);
        _newHead = Theme.Lbl("새 일정", Theme.Bold, Theme.Text);
        _newHead.UseMnemonic = false;
        Add(_newHead);
        Add(Theme.Row(_new, _time, _prio));
        _quick.UseMnemonic = false; _quick.Visible = false;
        Add(_quick);
        _new.TextChanged += (_, _) => UpdateQuick();
        var dday = Theme.Btn("디데이로 등록", (_, _) => AddDDay(), false, "\uE823");
        dday.Tip = "위에 쓴 이름으로 이 날짜를 디데이로 등록합니다 (남은 날을 셈). 기념일·생일은 '일정·메모' 화면의 디데이 칸에서 종류를 고르세요.";
        Help.Attach(_mail, "알람 시간에 일정 내용을 메일로도 보냅니다. 알람 시간을 먼저 고르세요. (메일 설정은 '일정·메모' 화면 아래 '메일 알림')");
        _mail.CheckedChanged += (_, _) => { if (_mail.Checked && _alarm.SelectedIndex == 0) _alarm.SelectedIndex = 3; };
        Help.Attach(_auto, "날짜가 지났을 때 이 일정을 자동으로 완료할지. '기본 설정'은 일정·메모 화면의 '날짜가 지난 일정은 자동으로 완료' 스위치를 따릅니다.");
        // 고치는 일정: 분류·중요도·알람·반복·자동 완료·메일을 고르면 바로 저장 (대시보드·달력에 곧바로 반영)
        void Instant(object _, EventArgs __) { if (_editing != null && IsHandleCreated) BeginInvoke(new Action(AutoSave)); }
        _kind.SelectedIndexChanged += Instant; _prio.SelectedIndexChanged += Instant; _alarm.SelectedIndexChanged += Instant;
        _repeat.SelectedIndexChanged += Instant; _auto.SelectedIndexChanged += Instant; _mail.CheckedChanged += Instant;
        _resetBtn = Theme.Btn("비우기", (_, _) => { Clear(); RenderItems(); _new.Focus(); }, false, "\uE710");
        _resetBtn.Tip = "고치던 일정에서 빠져나와 새 일정을 씁니다";
        Add(Theme.Row(_kind, _alarm, _mail, _repeat, _auto, _addBtn, _resetBtn, dday));
        _memoHead = Theme.Lbl("일정 메모", Theme.Bold, Theme.Text);
        Add(_memoHead);
        _memo.Height = Theme.S(Math.Clamp(AppHost.Current?.S.PlanMemoHeight ?? 110, 60, 1500));
        Add(_memo);
        Add(MemoGrip());
        Add(_memoState);
        // 메모 그림
        var pastePic = Theme.Btn("그림 붙여넣기 (Ctrl+V)", (_, _) => { if (!PasteImage()) DarkDialog.Info(FindForm(), "그림 넣기", "복사한 그림이 없습니다. 스크린샷(Win+Shift+S)을 찍거나 그림을 복사한 뒤 눌러 주세요."); }, false, "\uE77F");
        pastePic.Tip = "스크린샷(Win+Shift+S)이나 복사한 그림·그림 파일을 이 일정 메모에 붙입니다. 메모 칸에서 Ctrl+V 해도 됩니다.";
        var filePic = Theme.Btn("그림 파일 넣기", (_, _) => PickImageFiles(), false, "\uEB9F");
        Add(Theme.Row(pastePic, filePic, _picHead));
        Add(_pics);
        _memo.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.V && (Clipboard.ContainsImage() || Clipboard.ContainsFileDropList()))
            { if (PasteImage()) e.SuppressKeyPress = true; }
        };
        _memo.AllowDrop = true;
        _memo.DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        _memo.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return;
            var names = new List<string>();
            foreach (var f in files) try { names.Add(PlannerService.StoreImageFile(f)); } catch { }
            if (names.Count > 0) AddImages(names);
        };
        HalfBox(_new); HalfBox(_memo); HalfBox(_checkNew);
        // 체크리스트
        Add(_checkHead);
        Add(_checks);
        _checkNew.Height = Theme.S(28);
        _checkNew.PlaceholderText = "체크할 일 (Enter 로 추가, 쉼표로 여러 개)";
        _checkNew.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddCheck(); } };
        FlatBtn tpl = null;
        tpl = Theme.Btn("템플릿", (_, _) => TemplateMenu(tpl), false, "\uE8A5");
        tpl.Tip = "출장 준비·시험 준비 같은 목록을 한 번에 넣거나, 지금 목록을 내 템플릿으로 저장합니다";
        Add(Theme.Row(_checkNew, Theme.Btn("체크 추가", (_, _) => AddCheck(), false, "\uE710"), tpl));
        // 메모는 고치는 일정에 붙음: 쓰는 대로 그 일정에 저장 (일정을 지우면 메모도 같이 지워짐)
        _memoTimer = new System.Windows.Forms.Timer { Interval = 800 };
        _memoTimer.Tick += (_, _) => FlushMemo();
        _memo.TextChanged += (_, _) => { if (_loading) return; _memoState.Text = _editing != null ? "입력 중…" : "새 일정을 추가하면 이 메모가 같이 저장됩니다"; _memoState.ForeColor = Theme.Sub; if (_editing != null) { _memoTimer.Stop(); _memoTimer.Start(); } };
        Disposed += (_, _) => { FlushMemo(); _memoTimer.Dispose(); };
        P.Changed += OnChanged;
        Disposed += (_, _) => P.Changed -= OnChanged;
        Saved += s => { _memoState.Text = "✔ " + s; _memoState.ForeColor = Theme.Good; };
        Clear();
        Show(DateTime.Today);
    }

    void OnChanged() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => { RenderItems(); RenderChecks(); })); }

    public void Show(DateTime d)
    {
        AutoSave();
        FlushMemo();
        _day = d.Date;
        var hol = PlannerService.Holiday(_day);
        _title.Text = $"{_day:yyyy년 M월 d일} ({"일월화수목금토"[(int)_day.DayOfWeek]})" + (hol != null ? $"  · {hol}" : "") + (_day == DateTime.Today ? "  · 오늘" : "");
        _memoState.Text = "";
        Clear();
        // 날짜를 누르면 늘 '새 일정' 칸이 비어 있게 (예전엔 첫 일정을 고치는 상태로 열려서 새로 쓰기 불편했음).
        // 있던 일정은 위 목록에 보이고, 제목이나 '고치기'를 누르면 고침
        RenderItems();
        if (IsHandleCreated && Visible) BeginInvoke(new Action(() => { if (!IsDisposed) _new.Focus(); }));
    }

    public void Edit(PlanItem i) => Edit(i, true);

    public void Edit(PlanItem i, bool focus)
    {
        if (i != _editing) AutoSave(); // 다른 일정으로 넘어가기 전에 고치던 것(분류·시간 등) 저장
        FlushMemo(); // 고치던 일정의 메모부터 저장
        if (i.Date.Date != _day) Show(i.Date);
        _editing = i;
        _new.Text = i.Title;
        _time.Text = i.HasTime ? i.Time : "하루 종일";
        _prio.SelectedIndex = Math.Clamp(i.Priority, 0, 3);
        _alarm.SelectedIndex = i.Alarm ? Math.Max(0, Array.FindIndex(Alarms, a => a.min == i.AlarmBefore)) : 0;
        _repeat.SelectedIndex = Math.Max(0, Array.FindIndex(Repeats, r => r.id == i.Repeat));
        _kind.SelectedIndex = i.Category.Length == 0 ? 0 : Math.Max(0, _kind.Items.IndexOf(i.Category));
        _mail.Checked = i.Mail;
        _auto.SelectedIndex = Math.Max(0, Array.FindIndex(AutoModes, a => a.id == i.AutoMode));
        _addBtn.Text = "저장"; _addBtn.Invalidate();
        _resetBtn.Text = "새 일정 쓰기"; _resetBtn.Invalidate();
        _newHead.Text = $"✎ 일정 고치기: {i.Title}  — 바꾸고 '저장'을 누르세요 (다른 일정은 위에서 제목을 누르면 바뀜)";
        _newHead.ForeColor = Theme.Accent;
        _loading = true; _memo.Text = i.Note; _loading = false;
        if (_memoHead != null) _memoHead.Text = $"일정 메모 — '{i.Title}' 에 붙음 (일정을 지우면 메모도 같이 지워짐)";
        RenderPics();
        _memoState.Text = "";
        if (focus) { _new.Focus(); _new.SelectAll(); }
        _snap = Snapshot();
        RenderItems();
        RenderChecks(); UpdateQuick();
    }

    void Clear()
    {
        AutoSave();
        FlushMemo();
        _editing = null;
        _loading = true; _memo.Text = ""; _loading = false;
        if (_memoHead != null) _memoHead.Text = "새 일정 메모 (일정을 추가하면 같이 저장)";
        _new.Text = ""; _time.SelectedIndex = 0; _prio.SelectedIndex = 1; _alarm.SelectedIndex = 0; _repeat.SelectedIndex = 0; _kind.SelectedIndex = 0;
        _mail.Checked = AppHost.Current?.S.MailDefault == true;
        _auto.SelectedIndex = 0;
        _addBtn.Text = "추가"; _addBtn.Invalidate();
        if (_resetBtn != null) { _resetBtn.Text = "비우기"; _resetBtn.Invalidate(); }
        if (_newHead != null) { _newHead.Text = "새 일정"; _newHead.ForeColor = Theme.Text; }
        _pendingChecks = new();
        _pendingImages = new();
        _snap = Snapshot();
        RenderChecks(); RenderPics(); UpdateQuick();
    }

    string _snap = "";
    /// <summary>아래 칸의 지금 값 (바뀌었는지 비교용)</summary>
    string Snapshot() => string.Join("|", _new.Text.Trim(), _time.Text, _prio.SelectedIndex, _alarm.SelectedIndex, _repeat.SelectedIndex, _kind.SelectedIndex, _mail.Checked, _auto.SelectedIndex);

    /// <summary>저장 안 한 것이 있는지: 고치는 일정의 값을 바꿨거나, 새 일정 이름을 써 둠</summary>
    public bool HasPending => _editing != null ? Snapshot() != _snap : _new.Text.Trim().Length > 0 || _memo.Text.Trim().Length > 0;

    /// <summary>'저장' 버튼: 고치던 일정·새로 쓴 일정·메모를 모두 저장</summary>
    public void Commit()
    {
        FlushMemo();
        if (HasPending) AddOrSave();
    }

    bool _autoSaving;
    /// <summary>고치던 일정의 바뀐 값을 '저장' 안 눌러도 저장 (다른 일정·날짜로 넘어갈 때). 새 일정은 저절로 추가하지 않음</summary>
    void AutoSave()
    {
        if (_autoSaving || _editing == null || Snapshot() == _snap) return;
        if (!P.Data.Items.Contains(_editing)) return; // 이미 지운 일정
        _autoSaving = true;
        try { AddOrSave(false); } finally { _autoSaving = false; }
    }

    void AddOrSave() => AddOrSave(true);

    void AddOrSave(bool stay)
    {
        var title = _new.Text.Trim();
        if (title.Length == 0 && _memo.Text.Trim().Length > 0)
        {
            var line = _memo.Text.Trim().Split('\n')[0].Trim();
            title = line.Length > 30 ? line[..30] + "…" : line; // 메모만 쓰면 첫 줄을 일정 이름으로
        }
        if (title.Length == 0) { _new.Focus(); return; }
        var time = _time.Text.Trim();
        if (time == "하루 종일") time = "";
        else if (TimeSpan.TryParse(time, out var ts)) time = $"{ts.Hours:00}:{ts.Minutes:00}";
        else if (int.TryParse(time, out var hh) && hh is >= 0 and < 24) time = $"{hh:00}:00";
        else { _time.Text = "하루 종일"; time = ""; }
        var al = Alarms[Math.Max(0, _alarm.SelectedIndex)];
        var i = _editing ?? new PlanItem { Date = _day };
        bool wasEditing = _editing != null;
        // 한 줄 입력: 새 일정이면 "내일 3시 치과 30분전 알람" 을 읽어 채움 (아래 칸에서 직접 고른 값이 우선)
        int prio = Math.Max(0, _prio.SelectedIndex);
        if (!wasEditing && QuickOn)
        {
            var q = PlannerService.Parse(title, _day);
            if (q.Any)
            {
                title = q.Title;
                if (q.Date is DateTime qd) i.Date = qd;
                if (q.Time != null && time == "") time = q.Time;
                if (q.AlarmBefore is int qa && al.min < 0) al = (al.text, qa);
                if (q.Priority is int qp && prio == 1) prio = qp;
            }
        }
        bool wasAlarm = i.Alarm; var oldAt = i.AlarmAt; var oldDate = i.Date; // 바꾸기 전 알람 시간
        i.Title = title; i.Time = time; i.Priority = prio;
        if (!wasEditing) { i.Checks = _pendingChecks.ToList(); _pendingChecks = new(); i.Images = _pendingImages.ToList(); _pendingImages = new(); }
        i.Alarm = al.min >= 0; i.AlarmBefore = Math.Max(0, al.min);
        i.Repeat = Repeats[Math.Max(0, _repeat.SelectedIndex)].id;
        i.Category = _kind.SelectedIndex <= 0 ? "" : (string)_kind.SelectedItem;
        i.Mail = _mail.Checked && i.Alarm;
        i.AutoMode = AutoModes[Math.Max(0, _auto.SelectedIndex)].id;
        i.Note = _memo.Text.TrimEnd();
        // 알람: 새로 켰거나 울릴 시간이 바뀐 경우에만 다시 울리게 (이미 울린 알람이 저장할 때마다 또 울리지 않게)
        if (!wasEditing || !wasAlarm || oldAt != i.AlarmAt || oldDate != i.Date) { i.Alarmed = false; i.SnoozeUntil = null; }
        if (i.Alarm && !i.HasTime && al.min < 1440) i.AlarmBefore = 0; // 하루 종일 일정: 그날 아침 9시에
        if (_editing == null) P.Add(i); else P.Update(i);
        if (!stay) { _snap = Snapshot(); _saved?.Invoke($"'{i.Title}' 고친 내용을 저장했습니다"); return; }
        if (wasEditing) Edit(i, false); // 고친 일정에 그대로 머묾
        else { Clear(); RenderItems(); _new.Focus(); }
        _saved?.Invoke(wasEditing ? $"'{i.Title}' 저장했습니다" : i.Date.Date != _day ? $"'{i.Title}' 을(를) {i.Date:M'/'d}({"일월화수목금토"[(int)i.Date.DayOfWeek]})에 추가했습니다" : $"'{i.Title}' 추가했습니다");
    }

    Action<string> _saved;
    /// <summary>저장·추가했을 때 알림 (화면에 잠깐 표시용)</summary>
    public event Action<string> Saved { add => _saved += value; remove => _saved -= value; }

    void AddDDay()
    {
        var title = _new.Text.Trim();
        if (title.Length == 0) { _new.PlaceholderText = "디데이 이름을 먼저 적어 주세요 (예: 기말고사)"; _new.Focus(); return; }
        P.AddDDay(new DDay { Title = title, Date = _day, Kind = _day >= DateTime.Today ? "until" : "since" });
        _new.Text = "";
    }

    void RenderItems()
    {
        if (IsDisposed) return;
        _items.SuspendLayout();
        foreach (Control c in _items.Controls.Cast<Control>().ToList()) c.Dispose();
        _items.Controls.Clear();
        var list = P.AllOn(_day);
        if (list.Count == 0) _items.Add(Theme.Lbl("이날 일정이 없습니다. 아래에서 추가하세요.", Theme.Small, Theme.Sub));
        foreach (var it in list)
        {
            var item = it;
            bool editingThis = _editing == it;
            bool hasNote = it.Note.Trim().Length > 0 || it.Images?.Count > 0;
            // 일정마다 작은 카드: ① 완료 + 제목(크게) + 메모 표시 ② 정보 ③ 메모 미리보기 ④ 버튼
            var card = new Stack(false)
            {
                BackColor = editingThis ? Color.FromArgb(60, Theme.Accent) : Theme.CardHover,
                Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(8)), Gap = Theme.S(4)
            };
            var t = new Toggle(it.Done ? "완료됨" : "완료", it.Done) { ForeColor = it.Done ? Theme.Good : Theme.Sub };
            t.CheckedChanged += (_, _) => P.SetDone(item, t.Checked);
            Help.Attach(t, it.Done ? "끄면 '안 끝냄'으로 되돌립니다" : "켜면 이 일정을 끝낸 것으로 표시합니다");
            var titleFont = Theme.F(12.5f, it.Done ? FontStyle.Bold | FontStyle.Strikeout : FontStyle.Bold);
            var titleLbl = new Label
            {
                Text = (editingThis ? "✎ " : "") + (it.HasTime ? it.Time + "  " : "") + it.Title,
                AutoSize = true, UseMnemonic = false, Cursor = Cursors.Hand, Font = titleFont,
                ForeColor = editingThis ? Theme.Accent : it.Done || !P.Visible(it) ? Theme.Sub : it.Priority == 3 ? Theme.Bad : it.Priority == 2 ? Theme.Warn : Theme.Text
            };
            titleLbl.Click += (_, _) => Edit(item);
            Help.Attach(titleLbl, "누르면 아래 칸에서 이 일정과 메모를 고칩니다 (바꾸고 '저장')");
            var line1 = Theme.Row(t, titleLbl);
            if (hasNote)
            {
                var badge = new Label { Text = (it.Note.Trim().Length > 0 ? "📝 메모" : "") + (it.Images?.Count > 0 ? $"{(it.Note.Trim().Length > 0 ? " · " : "")}🖼 그림 {it.Images.Count}" : ""), AutoSize = true, Font = Theme.Small, ForeColor = Color.White, BackColor = Theme.Accent, Cursor = Cursors.Hand, Padding = new Padding(Theme.S(6), Theme.S(2), Theme.S(6), Theme.S(2)), UseMnemonic = false };
                badge.Click += (_, _) => Edit(item);
                Help.Attach(badge, "이 일정에 메모가 있습니다. 누르면 아래 메모 칸에 보입니다");
                line1.Controls.Add(badge);
            }
            foreach (Control c in line1.Controls) c.Margin = new Padding(0, Theme.S(2), Theme.S(10), 0);
            card.Add(line1);
            var info = Theme.Lbl($"{(it.Source.Length > 0 ? "📅 " + P.SourceName(it) + " · " : "")}{it.Kind} · {it.PriorityName}{(it.Mail ? " · ✉ 메일" : "")}{(it.Alarm ? $" · ⏰ {(it.AlarmBefore == 0 ? "정각" : it.AlarmBefore >= 1440 ? "하루 전" : it.AlarmBefore >= 60 ? $"{it.AlarmBefore / 60}시간 전" : $"{it.AlarmBefore}분 전")}" : "")}{(it.Repeat.Length > 0 ? " · 반복 " + Repeats.First(r => r.id == it.Repeat).text : "")}{(it.Done && it.DoneAt is DateTime da ? $" · {da:M'/'d HH:mm} 완료" : "")}", Theme.Small, Theme.Sub);
            info.UseMnemonic = false;
            bool vis = P.Visible(item);
            if (!vis) info.Text = "(숨김) " + info.Text;
            if (item.AutoDone) info.Text += " · 날짜 지나 자동 완료";
            if (item.AutoMode == "on") info.Text += " · 지나면 자동 완료"; else if (item.AutoMode == "off") info.Text += " · 지나면 직접 체크";
            if (item.Checks.Count > 0) info.Text += " · " + item.ChecksText;
            card.Add(info);
            if (item.Checks.Count > 0)
            {
                // 체크리스트: 여기서 바로 체크 (다 체크하면 일정도 완료)
                var bar = new Panel { Height = Theme.S(5), Width = Theme.S(260), BackColor = Theme.Panel };
                var fill = new Panel { Height = bar.Height, Width = bar.Width * item.ChecksDone / item.Checks.Count, BackColor = item.ChecksDone == item.Checks.Count ? Theme.Good : Theme.Accent, Dock = DockStyle.Left };
                bar.Controls.Add(fill);
                card.Add(bar);
                foreach (var ck in item.Checks.Take(10))
                {
                    var c = ck;
                    var tg = new Toggle(c.Text, c.Done) { ForeColor = c.Done ? Theme.Sub : Theme.Text, Margin = new Padding(Theme.S(16), 0, 0, 0) };
                    tg.CheckedChanged += (_, _) => { c.Done = tg.Checked; P.CheckChanged(item); };
                    card.Add(tg);
                }
                if (item.Checks.Count > 10) card.Add(Theme.Lbl($"   … 외 {item.Checks.Count - 10}개 (고치기에서 보기)", Theme.Small, Theme.Sub));
            }
            if (it.Note.Trim().Length > 0) // 그림만 있으면 메모 미리보기 줄은 없음
            {
                var first = it.Note.Trim().Replace("\r", "").Split('\n');
                var preview = first[0].Length > 70 ? first[0][..70] + "…" : first[0] + (first.Length > 1 ? $"  (외 {first.Length - 1}줄)" : "");
                var pv = Theme.Lbl("📝 " + preview, Theme.Small, Theme.Text);
                pv.UseMnemonic = false; pv.Cursor = Cursors.Hand;
                pv.Click += (_, _) => Edit(item);
                card.Add(pv);
            }
            var edit = Theme.Btn("고치기", (_, _) => Edit(item), false, "\uE70F");
            var del = Theme.Btn("지우기", (_, _) => { if (DarkDialog.Confirm(FindForm(), "일정 지우기", $"'{item.Title}' 을(를) 지울까요?" + (item.Note.Length > 0 ? "\n(이 일정의 메모도 같이 지워집니다)" : ""))) P.Remove(item); }, false, "\uE74D");
            var mailNow = Theme.Btn("메일", async (_, _) =>
            {
                var h = AppHost.Current;
                if (h == null || !h.Mail.Ready) { DarkDialog.Info(FindForm(), "메일 설정 필요", "'일정·메모' 화면 아래 '메일 알림'에서 받는 주소와 보내는 계정을 먼저 넣어 주세요."); return; }
                try { await h.Mail.SendAsync($"[PC Care 일정] {item.Date:M'/'d} {item.Title}", MailService.ItemText(item, P)); DarkDialog.Info(FindForm(), "메일", $"{h.S.MailTo} 로 보냈습니다."); }
                catch (Exception ex) { DarkDialog.Info(FindForm(), "메일 보내기 실패", ex.Message); }
            }, false, "\uE715");
            mailNow.Tip = "이 일정 내용을 지금 메일로 보냅니다";
            var move = Theme.Btn("내일로", (_, _) => { item.Date = item.Date.AddDays(1); item.Alarmed = false; P.Update(item); }, false, "\uE72A");
            var hide = Theme.Btn(item.Hidden ? "보이기" : "숨기기", (_, _) => { item.Hidden = !item.Hidden; P.Update(item); }, false, item.Hidden ? "\uE7B3" : "\uED1A");
            hide.Tip = item.Hidden ? "숨긴 이 일정을 다시 달력·대시보드에 보이게 합니다" : "이 일정만 달력·대시보드에서 숨깁니다 (지우지 않음)";
            if (!vis && !item.Hidden) { hide.Enabled = false; hide.Text = "분류 숨김"; }
            var btns = new List<Control> { edit, move, mailNow };
            if (hasNote)
            {
                var memoDel = Theme.Btn("메모 지우기", (_, _) =>
                {
                    if (!DarkDialog.Confirm(FindForm(), "메모 지우기", $"'{item.Title}' 의 메모를 지울까요? (일정은 그대로)")) return;
                    item.Note = "";
                    if (_editing == item) { _loading = true; _memo.Text = ""; _loading = false; }
                    P.Update(item);
                }, false, "\uE894");
                memoDel.Tip = "이 일정에 붙은 메모만 지웁니다";
                btns.Add(memoDel);
            }
            btns.Add(hide); btns.Add(del);
            foreach (var b in btns) b.Height = Theme.S(28);
            card.Add(Theme.Row(btns.ToArray()));
            _items.Add(card);
        }
        _items.ResumeLayout();
        Control c2 = this;
        while (c2 != null && c2 is not Pages.Page) c2 = c2.Parent;
        if (c2 is Stack st) st.Relayout(); else { _items.PerformLayout(); PerformLayout(); (Parent as Stack)?.Relayout(); }
        ItemsRendered?.Invoke();
    }
}

/// <summary>바탕화면 달력에서 날짜를 누르면 뜨는 창 (크기 조절·최대화, 창을 키우면 메모 칸이 같이 커짐, 내용이 길면 스크롤)</summary>
public sealed class DayDialog : DarkDialog
{
    readonly Stack _scroll;
    readonly DayEditor _ed;
    bool _sizedByUser;

    public DayDialog(PlannerService p, DateTime d, PlanItem edit = null) : base("일정·메모", 760)
    {
        FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = true; MinimizeBox = false;
        MinimumSize = new Size(Theme.S(560), Theme.S(420));
        _ed = new DayEditor(p);
        _ed.Show(d);
        if (edit != null) _ed.Edit(edit);
        // 기본 Body 대신 스크롤되는 영역에 넣음 (일정이 많아도 아래가 잘리지 않게)
        Body.Visible = false;
        _scroll = new Stack(true) { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        _scroll.Padding = new Padding(Theme.S(18), Theme.S(14), Theme.S(18), Theme.S(10));
        _scroll.Add(_ed);
        Controls.Add(_scroll);
        _scroll.BringToFront();
        AddButton("저장", DialogResult.OK, true, _ed.Commit);
        AddButton("닫기", DialogResult.Cancel);
        _ed.ItemsRendered += () => BeginInvokeSafe(FitMemo);
        _ed.MemoResized += () => BeginInvokeSafe(FitMemo);
        Resize += (_, _) => FitMemo();
        ResizeEnd += (_, _) =>
        {
            if (WindowState != FormWindowState.Normal || AppHost.Current is not AppHost h) return;
            float k = Theme.S(100) / 100f;
            h.S.PlanDlgW = (int)(Width / k); h.S.PlanDlgH = (int)(Height / k); h.Save();
            _sizedByUser = true;
        };
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK || !_ed.HasPending) return;
            var r = MessageBox.Show(this, "고치던(또는 새로 쓴) 일정을 저장하지 않았습니다. 저장할까요?", "일정·메모", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Yes) _ed.Commit();
            else if (r == DialogResult.Cancel) e.Cancel = true;
        };
    }

    void BeginInvokeSafe(Action a) { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var wa = Screen.FromControl(this).WorkingArea;
        var s = AppHost.Current?.S;
        float k = Theme.S(100) / 100f;
        if (s != null && s.PlanDlgW > 0 && s.PlanDlgH > 0)
        {
            Size = new Size(Math.Min((int)(s.PlanDlgW * k), wa.Width), Math.Min((int)(s.PlanDlgH * k), wa.Height));
            _sizedByUser = true;
        }
        else
        {
            int h = _scroll.Measure(ClientSize.Width) + Buttons.Height;
            ClientSize = new Size(ClientSize.Width, Math.Min(h, wa.Height - Theme.S(80)));
        }
        Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
        FitMemo();
    }

    /// <summary>창에 남는 세로 공간만큼 메모 칸을 키움 (모자라면 기본 높이까지 줄이고 스크롤)</summary>
    void FitMemo()
    {
        if (_scroll == null || _ed == null || IsDisposed) return;
        int baseH = _ed.MemoBaseHeight;
        _ed.SetMemoHeight(baseH);
        int need = _scroll.Measure(_scroll.ClientSize.Width);
        int free = _scroll.ClientSize.Height - need;
        if ((_sizedByUser || WindowState == FormWindowState.Maximized) && free > 0) _ed.SetMemoHeight(baseH + free);
        _scroll.Relayout();
    }
}

/// <summary>알람 소리: Windows 알람·벨소리(.wav) 중 고르거나 직접 고른 파일, 크기 조절, 창을 닫을 때까지 반복</summary>
public static class AlarmSound
{
    [DllImport("winmm.dll")] static extern int waveOutSetVolume(IntPtr h, uint vol);
    static System.Media.SoundPlayer _player;

    /// <summary>(이름, 파일 경로) — Windows\Media 의 알람·벨소리 + 기본 알림음</summary>
    public static List<(string name, string path)> Choices()
    {
        var r = new List<(string, string)> { ("기본 알림음", "") };
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
            foreach (var f in Directory.GetFiles(dir, "*.wav").OrderBy(f => f))
            {
                var n = Path.GetFileNameWithoutExtension(f);
                var m = System.Text.RegularExpressions.Regex.Match(n, @"^(Alarm|Ring)(\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success) r.Add(((m.Groups[1].Value.Equals("Alarm", StringComparison.OrdinalIgnoreCase) ? "알람 " : "벨소리 ") + int.Parse(m.Groups[2].Value), f));
                else if (n is "Windows Notify Calendar" or "Windows Notify System Generic" or "Windows Notify Email" or "Windows Proximity Notification" or "chimes" or "notify" or "tada" or "Windows Exclamation")
                    r.Add(("Windows " + n.Replace("Windows ", ""), f));
            }
        }
        catch { }
        return r;
    }

    /// <summary>이 프로그램 소리만 크기 조절 (0~100, Windows 전체 볼륨 안에서)</summary>
    public static void SetVolume(int pct)
    {
        try { uint v = (uint)(Math.Clamp(pct, 0, 100) * 0xFFFF / 100); waveOutSetVolume(IntPtr.Zero, v | (v << 16)); } catch { }
    }

    public static void Play(AppSettings s, bool loop)
    {
        Stop();
        SetVolume(s.AlarmVolume);
        var f = s.AlarmSoundFile;
        if (string.IsNullOrEmpty(f) || !File.Exists(f))
        {
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
            return;
        }
        try
        {
            _player = new System.Media.SoundPlayer(f);
            if (loop) _player.PlayLooping(); else _player.Play();
        }
        catch { try { System.Media.SystemSounds.Exclamation.Play(); } catch { } }
    }

    public static void Stop() { try { _player?.Stop(); _player?.Dispose(); } catch { } _player = null; }
}

/// <summary>알람 창 (오른쪽 아래, 맨 위). 같은 일정은 하나만, 최대 4개, 정한 시간이 지나면 저절로 닫힘</summary>
public sealed class AlarmPopup : Form
{
    static readonly List<AlarmPopup> Open = new();
    readonly Stack _st;
    readonly string _id;
    readonly System.Windows.Forms.Timer _auto = new();

    /// <summary>이미 같은 일정 창이 떠 있으면 새로 만들지 않음</summary>
    public static void ShowFor(PlannerService p, PlanItem i, AppSettings s, bool sound)
    {
        Open.RemoveAll(f => f.IsDisposed);
        if (Open.Any(f => f._id == i.Id)) return;
        while (Open.Count >= 4) { var old = Open[0]; Open.RemoveAt(0); old.Close(); }
        new AlarmPopup(p, i, s, sound).Show();
    }

    AlarmPopup(PlannerService p, PlanItem i, AppSettings s, bool sound)
    {
        _id = i.Id;
        FormBorderStyle = FormBorderStyle.None; TopMost = true; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Panel; AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Theme.S(400), Theme.S(200));
        _st = new Stack(false) { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(14)), Gap = Theme.S(8) };

        var head = new Panel { Height = Theme.S(24), BackColor = Theme.Panel };
        var ht = new Label { Text = "⏰ 일정 알림", Font = Theme.Bold, ForeColor = Theme.Accent, AutoSize = true, Location = new Point(0, Theme.S(2)) };
        var x = new Label { Text = "\uE711", Font = Theme.Glyph, ForeColor = Theme.Sub, Size = new Size(Theme.S(24), Theme.S(24)), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Dock = DockStyle.Right };
        x.Click += (_, _) => Close();
        head.Controls.Add(x); head.Controls.Add(ht);
        _st.Add(head);
        var title = Theme.Lbl(i.Title, Theme.Big, Theme.Text); title.UseMnemonic = false;
        _st.Add(title);
        var left = i.Due - DateTime.Now;
        _st.Add(Theme.Lbl($"{i.Date:M월 d일} {(i.HasTime ? i.Time : "하루 종일")}" + (left.TotalMinutes > 1 ? $" · {(left.TotalHours >= 1 ? $"{left.TotalHours:0.#}시간" : $"{(int)left.TotalMinutes}분")} 남음" : left.TotalMinutes < -1 ? " · 시간 지남" : " · 지금") + $" · 중요도 {i.PriorityName}", Theme.Small, Theme.Sub));
        if (i.Note.Length > 0) { var n = Theme.Lbl(i.Note.Length > 200 ? i.Note[..200] + "…" : i.Note, Theme.Small, Theme.Text); n.UseMnemonic = false; _st.Add(n); }
        var done = Theme.Btn("완료", (_, _) => { p.SetDone(i, true); Close(); }, true, "\uE73E");
        var s10 = Theme.Btn("10분 뒤 다시", (_, _) => { p.Snooze(i, 10); Close(); }, false, "\uE916");
        var close = Theme.Btn("닫기", (_, _) => Close(), false, "\uE711");
        _st.Add(Theme.Row(done, s10, close));
        Controls.Add(_st);
        FitAndPlace();
        Open.Add(this);
        FormClosed += (_, _) => { Open.Remove(this); if (Open.Count == 0) AlarmSound.Stop(); _auto.Dispose(); };
        if (sound) AlarmSound.Play(s, s.AlarmLoop);
        if (s.AlarmAutoCloseMin > 0) { _auto.Interval = s.AlarmAutoCloseMin * 60000; _auto.Tick += (_, _) => Close(); _auto.Start(); }
    }

    /// <summary>내용 높이에 맞추고 오른쪽 아래(다른 알람 창 위)에 놓기</summary>
    void FitAndPlace()
    {
        _st.PerformLayout();
        int h = _st.Measure(ClientSize.Width);
        ClientSize = new Size(ClientSize.Width, Math.Max(Theme.S(150), h + Theme.S(4)));
        var wa = Screen.PrimaryScreen!.WorkingArea;
        int y = wa.Bottom - Theme.S(16) - Height;
        foreach (var f in Open.Where(f => !f.IsDisposed && f != this)) y = Math.Min(y, f.Top - Theme.S(8) - Height);
        Location = new Point(wa.Right - Width - Theme.S(16), Math.Max(wa.Top, y));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // 화면에 붙은 뒤 글꼴·크기가 정해지면 한 번 더 맞춤 (버튼이 잘리지 않게)
        int h = _st.Measure(ClientSize.Width);
        if (ClientSize.Height < h) { ClientSize = new Size(ClientSize.Width, h + Theme.S(4)); FitAndPlace(); }
    }

    public static void PlaySound() { try { System.Media.SystemSounds.Exclamation.Play(); } catch { } }

    protected override bool ShowWithoutActivation => true;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(Theme.Accent, Theme.S(2));
        e.Graphics.DrawRectangle(p, 1, 1, Width - 2, Height - 2);
    }
}

/// <summary>바탕화면 달력 위쪽 정보줄: 시간·날짜·요일 · 날씨 · CPU/메모리 · 디데이 (설정으로 켜고 끔)</summary>
public sealed class CalInfoBar : Control
{
    readonly AppHost H;
    readonly Font _timeFont = new("Malgun Gothic", 15f * Theme.FontScale, FontStyle.Bold);
    public CalInfoBar(AppHost h)
    {
        H = h;
        Disposed += (_, _) => _timeFont.Dispose();
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = Theme.S(44);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var s = H.S;
        int x = Theme.S(8), h = Height;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        void Put(string text, Font f, Color c, int gapAfter = 14)
        {
            var sz = TextRenderer.MeasureText(text, f);
            if (x + sz.Width > Width - Theme.S(60)) return;
            TextRenderer.DrawText(g, text, f, new Rectangle(x, 0, sz.Width + 2, h), c, flags);
            x += sz.Width + Theme.S(gapAfter);
        }
        if (!s.CalTopInfo) { Put("일정·메모", Theme.Bold, Theme.Text); return; }
        var now = DateTime.Now;
        Put(Appearance.TimeText(now, s), _timeFont, Theme.Text, 8);
        Put($"{now:M월 d일} ({"일월화수목금토"[(int)now.DayOfWeek]})", Theme.Base, Theme.Sub);
        if (s.CalTopWeather && s.WeatherEnabled && H.Weather.Now is WeatherNow w)
            Put($"{w.Icon} {w.Temp:0.#}° {w.Text} · {w.Region}", Theme.Base, Theme.Text);
        if (s.CalTopSystem)
        {
            var m = H.Monitor;
            foreach (var (name, pct) in new[] { ("CPU", (double)m.Cpu), ("메모리", (double)m.MemLoad) })
            {
                var lab = $"{name} {pct:0}%";
                var sz = TextRenderer.MeasureText(lab, Theme.Small);
                int bw = Theme.S(46);
                if (x + sz.Width + bw + Theme.S(20) > Width - Theme.S(60)) break;
                TextRenderer.DrawText(g, lab, Theme.Small, new Rectangle(x, 0, sz.Width + 2, h), Theme.Sub, flags);
                x += sz.Width + Theme.S(4);
                var br = new Rectangle(x, h / 2 - Theme.S(3), bw, Theme.S(6));
                using (var b = new SolidBrush(Theme.CardHover)) g.FillRectangle(b, br);
                using (var b = new SolidBrush(pct >= 85 ? Theme.Bad : pct >= 65 ? Theme.Warn : Theme.Good)) g.FillRectangle(b, br.X, br.Y, (int)(bw * Math.Clamp(pct, 0, 100) / 100), br.Height);
                x += bw + Theme.S(12);
            }
        }
        if (s.CalTopDDay)
            foreach (var d in H.Planner.PinnedDDays().Take(3))
            {
                var txt = $"{d.Badge} {d.Title}";
                var sz = TextRenderer.MeasureText(txt, Theme.Small);
                if (x + sz.Width + Theme.S(14) > Width - Theme.S(60)) break;
                var r = new Rectangle(x, h / 2 - Theme.S(11), sz.Width + Theme.S(12), Theme.S(22));
                using (var p = Theme.Round(r, Theme.S(10))) using (var b = new SolidBrush(Color.FromArgb(70, PlannerDashboard.DDayColor))) g.FillPath(b, p);
                TextRenderer.DrawText(g, txt, Theme.Small, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += r.Width + Theme.S(6);
            }
    }
}

/// <summary>
/// 바탕화면 달력 (원할 때만). 위쪽 정보줄 + 왼쪽 대시보드 + 오른쪽 달력, 날짜를 누르면 일정·메모 창.
/// 위쪽(정보줄)을 끌어 어디로든 옮김(제목줄만 화면에 남으면 됨), 네 변·네 모서리로 크기 조절, 접기·최대화·잠금 버튼.
/// </summary>
public sealed class CalendarWidget : Form
{
    public static CalendarWidget Instance { get; private set; }
    static AppHost _h;
    readonly AppHost H;
    readonly bool _desktop;
    readonly CalInfoBar _bar;
    readonly PlannerBoard _board;
    readonly Panel _head;
    readonly Label _maxBtn, _minBtn, _lockBtn;
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    bool _applying;
    const int WM_NCHITTEST = 0x84, WM_EXITSIZEMOVE = 0x232, WM_NCLBUTTONDBLCLK = 0xA3;
    const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    public static void Init(AppHost h)
    {
        _h = h;
        Appearance.Changed += () => { if (Instance != null && !Instance.IsDisposed) { Instance.Close(); Instance = null; SetVisible(_h.S.ShowCalendarWidget); } };
        if (h.S.ShowCalendarWidget) SetVisible(true);
    }

    public static void SetVisible(bool on)
    {
        if (_h == null) return;
        if (on)
        {
            if (Instance == null || Instance.IsDisposed) { Instance = new CalendarWidget(_h); Instance.Show(); }
            else Instance.Show();
        }
        else { Instance?.Close(); Instance = null; }
    }

    /// <summary>설정의 크기·위치를 다시 적용 (일정·메모 화면에서 크기를 바꿨을 때)</summary>
    public static void ApplySize() { if (Instance != null && !Instance.IsDisposed) { _h.S.CalMaximized = false; _h.S.CalCollapsed = false; Instance.ApplyState(); } }

    CalendarWidget(AppHost h)
    {
        H = h;
        _desktop = h.S.WidgetMode == "desktop";
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Panel; TopMost = h.S.WidgetMode == "topmost";
        Opacity = Math.Clamp(h.S.WidgetOpacity, 30, 100) / 100.0;
        Padding = new Padding(Theme.S(6), Theme.S(6), Theme.S(6), Theme.S(8)); // 네 변 모두 크기 조절용으로 비워 둠
        MinimumSize = new Size(Theme.S(360), Theme.S(60));
        Text = "PC Care 달력";
        DoubleBuffered = true;

        _head = new Panel { Dock = DockStyle.Top, Height = Theme.S(44), BackColor = Theme.Panel };
        _bar = new CalInfoBar(H) { Dock = DockStyle.Fill, BackColor = Theme.Panel, Cursor = Cursors.SizeAll };
        var tip = new ToolTip();
        Label Glyph(string g, string t, Action a)
        {
            var l = new Label { Text = g, Font = Theme.Glyph, ForeColor = Theme.Sub, Size = new Size(Theme.S(30), Theme.S(30)), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Dock = DockStyle.Right };
            l.Click += (_, _) => a();
            l.MouseEnter += (_, _) => l.ForeColor = Theme.Text;
            l.MouseLeave += (_, _) => l.ForeColor = Theme.Sub;
            tip.SetToolTip(l, t);
            return l;
        }
        // 오른쪽부터: 닫기(숨기기) · 최대화 · 접기 · 잠금 · 설정
        var close = Glyph("\uE711", "바탕화면 달력 숨기기 (일정·메모 화면에서 다시 켬)", () => { H.S.ShowCalendarWidget = false; H.Save(); SetVisible(false); });
        _maxBtn = Glyph("\uE922", "최대화 / 원래 크기 (위쪽 정보줄 더블클릭도 됨)", ToggleMax);
        _minBtn = Glyph("\uE921", "접기 (위쪽 정보줄만 남김) / 펼치기", ToggleCollapse);
        _lockBtn = Glyph("\uE785", "위치·크기 잠금 / 풀기", () => { H.S.CalLocked = !H.S.CalLocked; H.Save(); UpdateButtons(); Invalidate(); });
        var set = Glyph("\uE713", "달력 설정 (크기·위쪽 정보·알람)", () => H.Navigate("planner"));
        foreach (var c in new Control[] { set, _lockBtn, _minBtn, _maxBtn, close }) _head.Controls.Add(c);
        _head.Controls.Add(_bar);
        _bar.BringToFront(); // 채우기(Fill)는 맨 앞이어야 오른쪽 버튼 자리를 남김
        _bar.MouseDown += (_, e) => { if (e.Clicks == 2) ToggleMax(); else DragMove(e); };
        _bar.ContextMenuStrip = Menu();

        _board = new PlannerBoard(H.Planner, true) { Dock = DockStyle.Fill };
        _board.Calendar.DayClicked += d => BeginInvoke(new Action(() => { using var dd = new DayDialog(H.Planner, d); dd.ShowDialog(this); }));
        _board.Dash.ItemClicked += i => BeginInvoke(new Action(() => { using var dd = new DayDialog(H.Planner, i.Date, i); dd.ShowDialog(this); }));
        _board.ContextMenuStrip = _bar.ContextMenuStrip;
        Controls.Add(_board);
        Controls.Add(_head);

        _tick.Tick += (_, _) => { if (!(AppHost.Current?.Game.ShouldPause(this) ?? false)) _bar.Invalidate(); }; // 게임과 같은 모니터면 1초마다 다시 그리지 않음 (다른 모니터는 계속)
        _tick.Start();
        H.Weather.Changed += OnInfo;
        H.Planner.Changed += OnInfo;
        UpdateButtons();
    }

    void OnInfo() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => _bar.Invalidate())); }

    void UpdateButtons()
    {
        _maxBtn.Text = H.S.CalMaximized ? "\uE923" : "\uE922";
        _minBtn.Text = H.S.CalCollapsed ? "\uE70D" : "\uE921";
        _lockBtn.Text = H.S.CalLocked ? "\uE72E" : "\uE785";
        _lockBtn.ForeColor = H.S.CalLocked ? Theme.Accent : Theme.Sub;
        _bar.Cursor = H.S.CalLocked || H.S.CalMaximized ? Cursors.Default : Cursors.SizeAll;
    }

    void ToggleMax() { H.S.CalMaximized = !H.S.CalMaximized; if (H.S.CalMaximized) H.S.CalCollapsed = false; H.Save(); ApplyState(); }
    void ToggleCollapse() { H.S.CalCollapsed = !H.S.CalCollapsed; if (H.S.CalCollapsed) H.S.CalMaximized = false; H.Save(); ApplyState(); }

    /// <summary>저장된 위치·크기 + 최대화/접기 상태를 창에 적용</summary>
    void ApplyState()
    {
        _applying = true;
        try
        {
            var s = H.S;
            float k = Theme.S(100) / 100f;
            var normal = new Rectangle(s.CalendarX, s.CalendarY, (int)(Math.Max(360, s.CalendarW) * k), (int)(Math.Max(240, s.CalendarH) * k));
            if (s.CalendarX == -1)
            {
                var wa0 = Monitors.Find(s.WidgetMonitor).WorkingArea;
                normal.Location = new Point(wa0.X + Theme.S(18), wa0.Y + Theme.S(18));
            }
            _board.Visible = !s.CalCollapsed;
            if (s.CalMaximized)
            {
                Bounds = Screen.FromRectangle(normal).WorkingArea;
            }
            else
            {
                var wa = Screen.FromRectangle(normal).WorkingArea;
                // 화면보다 크면 줄임, 제목줄이 어느 화면에든 보이게만 함 (그 밖은 자유롭게)
                normal.Width = Math.Min(normal.Width, wa.Width);
                normal.Height = Math.Min(normal.Height, wa.Height);
                if (s.CalCollapsed) normal.Height = _head.Height + Padding.Vertical;
                normal.Location = KeepTitleVisible(normal);
                Bounds = normal;
            }
            UpdateButtons();
        }
        finally { _applying = false; }
    }

    /// <summary>위쪽 정보줄이 어느 모니터에든 걸쳐 보이도록만 맞춤 (가장자리 걸치기·다른 모니터 허용)</summary>
    Point KeepTitleVisible(Rectangle r)
    {
        var title = new Rectangle(r.X + Theme.S(60), r.Y, Math.Max(Theme.S(120), r.Width - Theme.S(120)), Theme.S(30));
        if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(title) && Rectangle.Intersect(sc.WorkingArea, title).Height >= Theme.S(20) && Rectangle.Intersect(sc.WorkingArea, title).Width >= Theme.S(80)))
            return r.Location;
        var wa = Screen.FromRectangle(r).WorkingArea;
        return new Point(Math.Clamp(r.X, wa.Left - r.Width + Theme.S(160), wa.Right - Theme.S(160)), Math.Clamp(r.Y, wa.Top, wa.Bottom - Theme.S(40)));
    }

    ContextMenuStrip Menu()
    {
        var m = new ContextMenuStrip();
        var s = H.S;
        ToolStripMenuItem T(string text, Func<bool> get, Action<bool> set)
        {
            var mi = new ToolStripMenuItem(text) { Checked = get(), CheckOnClick = true };
            mi.CheckedChanged += (_, _) => { set(mi.Checked); H.Save(); _bar.Invalidate(); };
            return mi;
        }
        var top = new ToolStripMenuItem("위쪽 정보");
        top.DropDownItems.Add(T("날짜·시간·요일", () => s.CalTopInfo, v => s.CalTopInfo = v));
        top.DropDownItems.Add(T("날씨 (날씨를 켠 경우)", () => s.CalTopWeather, v => s.CalTopWeather = v));
        top.DropDownItems.Add(T("CPU·메모리", () => s.CalTopSystem, v => s.CalTopSystem = v));
        top.DropDownItems.Add(T("디데이", () => s.CalTopDDay, v => s.CalTopDDay = v));
        m.Items.Add(top);
        m.Items.Add(T("알람 화면 팝업", () => s.AlarmPopup, v => s.AlarmPopup = v));
        m.Items.Add(T("알람 소리", () => s.AlarmSound, v => s.AlarmSound = v));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("최대화 / 원래 크기", null, (_, _) => ToggleMax());
        m.Items.Add("접기 / 펼치기", null, (_, _) => ToggleCollapse());
        m.Items.Add("위치·크기 잠금 / 풀기", null, (_, _) => { s.CalLocked = !s.CalLocked; H.Save(); UpdateButtons(); Invalidate(); });
        m.Items.Add("화면에 맞게 크기 조절", null, (_, _) =>
        {
            var wa = Screen.FromControl(this).WorkingArea; float k = Theme.S(100) / 100f;
            s.CalendarW = (int)(wa.Width * 0.6 / k); s.CalendarH = (int)(wa.Height * 0.8 / k); s.CalendarX = wa.X + Theme.S(18); s.CalendarY = wa.Y + Theme.S(18);
            s.CalMaximized = s.CalCollapsed = false; H.Save(); ApplyState();
        });
        m.Items.Add("기본 크기로", null, (_, _) => { s.CalendarW = 1000; s.CalendarH = 640; s.CalMaximized = s.CalCollapsed = false; H.Save(); ApplyState(); });
        m.Items.Add("일정·메모 화면 열기", null, (_, _) => H.Navigate("planner"));
        m.Items.Add("바탕화면 달력 숨기기", null, (_, _) => { s.ShowCalendarWidget = false; H.Save(); SetVisible(false); });
        return m;
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= (int)Native.WS_EX_TOOLWINDOW | 0x02000000; return cp; } }
    protected override bool ShowWithoutActivation => _desktop;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_desktop)
        {
            var progman = Native.FindWindow("Progman", null);
            if (progman != IntPtr.Zero) Native.SetWindowLongPtr(Handle, Native.GWLP_HWNDPARENT, progman);
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ApplyState();
        if (_desktop) Native.SetWindowPos(Handle, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    bool Movable => !H.S.CalLocked && !H.S.CalMaximized;

    void DragMove(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !Movable) return;
        Native.ReleaseCapture();
        Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
    }

    /// <summary>옮기거나 크기를 바꾼 뒤: 보통 상태일 때만 위치·크기 저장 (접힌 상태는 폭·위치만)</summary>
    void SaveState()
    {
        if (_applying || H.S.CalMaximized) return;
        float k = Theme.S(100) / 100f;
        var loc = KeepTitleVisible(Bounds);
        if (loc != Location) Location = loc;
        H.S.CalendarX = Left; H.S.CalendarY = Top;
        H.S.CalendarW = (int)Math.Round(Width / k);
        if (!H.S.CalCollapsed) H.S.CalendarH = (int)Math.Round(Height / k);
        H.Save();
    }

    protected override void WndProc(ref Message m)
    {
        if (_desktop && m.Msg == Native.WM_WINDOWPOSCHANGING)
        {
            var wp = Marshal.PtrToStructure<Native.WINDOWPOS>(m.LParam);
            wp.hwndInsertAfter = Native.HWND_BOTTOM;
            wp.flags &= ~Native.SWP_NOZORDER;
            Marshal.StructureToPtr(wp, m.LParam, false);
        }
        if (m.Msg == WM_NCHITTEST && Movable)
        {
            base.WndProc(ref m);
            var p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            int edge = Theme.S(8), corner = Theme.S(18);
            bool l = p.X < edge, r = p.X >= Width - edge, t = p.Y < edge, b = p.Y >= Height - edge;
            bool nearL = p.X < corner, nearR = p.X >= Width - corner, nearT = p.Y < corner, nearB = p.Y >= Height - corner;
            int ht = 0;
            if (H.S.CalCollapsed) ht = l ? HTLEFT : r ? HTRIGHT : 0; // 접힌 상태에서는 폭만
            else if ((t && nearL) || (l && nearT)) ht = HTTOPLEFT;
            else if ((t && nearR) || (r && nearT)) ht = HTTOPRIGHT;
            else if ((b && nearL) || (l && nearB)) ht = HTBOTTOMLEFT;
            else if ((b && nearR) || (r && nearB)) ht = HTBOTTOMRIGHT;
            else if (t) ht = HTTOP;
            else if (b) ht = HTBOTTOM;
            else if (l) ht = HTLEFT;
            else if (r) ht = HTRIGHT;
            if (ht != 0) m.Result = (IntPtr)ht;
            return;
        }
        if (m.Msg == WM_EXITSIZEMOVE) { base.WndProc(ref m); SaveState(); return; }
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var p = new Pen(Theme.Border);
        g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        if (Movable && !H.S.CalCollapsed)
        {
            // 오른쪽 아래 크기 조절 손잡이
            using var gp = new Pen(Theme.Sub, Math.Max(1, Theme.S(1)));
            for (int i = 1; i <= 3; i++)
            {
                int o = Theme.S(4) * i;
                g.DrawLine(gp, Width - o - Theme.S(2), Height - Theme.S(2), Width - Theme.S(2), Height - o - Theme.S(2));
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            H.Weather.Changed -= OnInfo;
            H.Planner.Changed -= OnInfo;
        }
        base.Dispose(disposing);
    }
}
