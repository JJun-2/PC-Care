using PcCare.Core;

namespace PcCare.UI.Pages;

/// <summary>사용 패턴: 사용 기록, 스스로 조정한 내역, 제안</summary>
public sealed class InsightsPage : Page
{
    readonly HourChart _chart;
    readonly Label _top = Theme.Lbl("");
    readonly Label _log = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly Stack _suggest = new(false) { BackColor = Theme.Card, Gap = Theme.S(8) };
    readonly Label _result;

    public InsightsPage(AppHost h) : base(h, "사용 패턴 · 스스로 조정",
        "사용 기록을 바탕으로 PC Care 가 알아서 설정을 맞춥니다. 기록은 이 PC 안에만 저장되고 밖으로 보내지 않습니다.")
    {
        var learn = new Card("스스로 조정", "하루에 한 번 기록을 보고 아래 항목을 조정합니다. 잠근 설정, 위젯에서 직접 뺀 버튼, 보호 프로그램은 건드리지 않습니다.");
        Toggle T(string text, bool v, Action<bool> set)
        {
            var t = new Toggle(text, v);
            t.CheckedChanged += (_, _) => { set(t.Checked); H.Save(); };
            learn.Add(t);
            return t;
        }
        T("사용 기록 학습 켜기", St.SmartLearn, v => St.SmartLearn = v);
        T("자주 쓰는 바로 가기를 앞으로 정렬", St.LearnReorderLaunchers, v => St.LearnReorderLaunchers = v);
        T("자주 누르는 버튼을 위젯에 추가", St.LearnPinActions, v => St.LearnPinActions = v);
        T("메모리가 자주 부족한 시간대에 미리 정리", St.LearnPreClean, v => St.LearnPreClean = v);
        T("자주 하는 게임을 게임 목록에 추가", St.LearnGames, v => St.LearnGames = v);
        T("계속 넘기는 알림은 덜 자주", St.LearnNotify, v => St.LearnNotify = v);
        _result = Result();
        var now = Theme.Btn("지금 조정하기", null, true, "");
        now.Click += (_, _) => Run(now, () => Task.Run(() =>
        {
            var c = H.Usage.Learn(manual: true);
            BeginInvoke(new Action(OnShow));
            return c.Count == 0 ? "바꿀 것이 없습니다. 기록이 더 쌓이면 조정합니다." : string.Join("\n", c);
        }), _result);
        var reset = Theme.Btn("사용 기록 지우기", (_, _) =>
        {
            if (DarkDialog.Confirm(Owner, "사용 기록 지우기", "모아둔 사용 기록을 모두 지울까요? (설정은 그대로)")) { H.Usage.Reset(); OnShow(); }
        }, false, "");
        learn.Add(Theme.Row(now, reset));
        learn.Add(_result);
        Add(learn);

        var chart = new Card("시간대별 PC 상태", "막대 = 평균 메모리 사용률, 선 = 평균 CPU, 빨간 점 = 메모리 부족이 잦은 시간");
        _chart = new HourChart(h) { Height = Theme.S(190), BackColor = Theme.Card };
        chart.Add(_chart);
        Add(chart);

        var top = new Card("많이 쓴 것", null);
        top.Add(_top);
        Add(top);

        var sug = new Card("제안", "자동으로 바꾸면 불편할 수 있는 것은 이렇게 물어봅니다.");
        sug.Add(_suggest);
        Add(sug);

        var log = new Card("스스로 조정한 기록", null);
        log.Add(_log);
        Add(log);
    }

    public override void OnShow()
    {
        var d = H.Usage.D;
        var acts = d.Actions.OrderByDescending(x => x.Value).Take(5)
            .Select(x => $"{H.Features.Action(x.Key)?.Title ?? x.Key} {x.Value}회");
        var launches = d.Launches.OrderByDescending(x => x.Value).Take(5)
            .Select(x => $"{St.Launchers.FirstOrDefault(l => l.Id == x.Key)?.Name ?? "(삭제됨)"} {x.Value}회");
        var games = d.GameMinutes.OrderByDescending(x => x.Value).Take(5).Select(x => $"{x.Key} {x.Value / 60:0.#}시간");
        var heavy = d.HeavyProcs.OrderByDescending(x => x.Value).Take(5).Select(x => $"{x.Key} {x.Value}회");
        string L(IEnumerable<string> s) { var a = s.ToList(); return a.Count == 0 ? "아직 없음" : string.Join(", ", a); }
        _top.Text = $"기록 시작: {d.Since:yyyy-MM-dd}\n" +
                    $"• 자주 누른 버튼: {L(acts)}\n• 자주 연 바로 가기: {L(launches)}\n• 게임 시간: {L(games)}\n• 메모리 많이 쓴 프로그램: {L(heavy)}\n" +
                    $"• 미리 정리하는 시각: {(St.PreCleanHours.Count == 0 ? "없음" : string.Join(", ", St.PreCleanHours.Select(x => x + "시")))}" +
                    $"   • 점검 알림 주기: {St.PeriodicCheckHours}시간";
        _log.Text = d.LearnLog.Count == 0 ? "아직 조정한 것이 없습니다" : string.Join("\n", d.LearnLog.Take(20));

        foreach (Control c in _suggest.Controls.Cast<Control>().ToList()) c.Dispose();
        _suggest.Controls.Clear();
        var list = H.Usage.Suggestions();
        if (list.Count == 0) _suggest.Add(Theme.Lbl("지금은 제안할 것이 없습니다", Theme.Small, Theme.Sub));
        foreach (var s in list)
        {
            var sg = s;
            _suggest.Add(Theme.Lbl(s.Title, Theme.Bold));
            _suggest.Add(Theme.Lbl(s.Detail, Theme.Small, Theme.Sub));
            var row = Theme.Row(Theme.Btn(s.ButtonText, (_, _) => { sg.Accept(); Log.Act("제안 수락: " + sg.Title); OnShow(); }, true));
            if (s.Id.StartsWith("close."))
                row.Controls.Add(Theme.Btn("보호", (_, _) => { St.ProtectedProcesses.Add(s.Id[6..]); H.Save(); OnShow(); }));
            _suggest.Add(row);
        }
        _chart.Invalidate();
        Relayout();
    }
}

/// <summary>24시간 막대 그래프</summary>
public sealed class HourChart : Control
{
    readonly AppHost H;
    public HourChart(AppHost h)
    {
        H = h;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        int bottom = Height - Theme.S(20), top = Theme.S(6);
        float slot = Width / 24f;
        var cpuPts = new List<PointF>();
        int maxHigh = Math.Max(1, H.Usage.D.HourMemHigh.Max());
        using var grid = new Pen(Theme.Border);
        foreach (var pct in new[] { 50, 100 })
        {
            float y = bottom - (bottom - top) * pct / 100f;
            g.DrawLine(grid, 0, y, Width, y);
        }
        for (int hr = 0; hr < 24; hr++)
        {
            double mem = H.Usage.AvgMem(hr), cpu = H.Usage.AvgCpu(hr);
            float x = hr * slot;
            float bh = (float)((bottom - top) * mem / 100.0);
            if (bh > 0)
                using (var b = new SolidBrush(Color.FromArgb(150, Theme.Level(mem))))
                    g.FillRectangle(b, x + slot * 0.18f, bottom - bh, slot * 0.64f, bh);
            if (H.Usage.D.HourSamples[hr] > 0) cpuPts.Add(new PointF(x + slot / 2, bottom - (float)((bottom - top) * cpu / 100.0)));
            if (H.Usage.D.HourMemHigh[hr] > 0)
            {
                float r = Theme.S(3) + Theme.S(4) * H.Usage.D.HourMemHigh[hr] / (float)maxHigh;
                using var b = new SolidBrush(Theme.Bad);
                g.FillEllipse(b, x + slot / 2 - r, top, r * 2, r * 2);
            }
            if (hr % 3 == 0)
                TextRenderer.DrawText(g, hr + "시", Theme.Small, new Rectangle((int)x, bottom + Theme.S(2), (int)(slot * 3), Theme.S(18)), Theme.Sub, TextFormatFlags.Left);
        }
        if (cpuPts.Count > 1)
            using (var p = new Pen(Theme.Accent, Theme.S(2))) g.DrawLines(p, cpuPts.ToArray());
        if (H.Usage.D.HourSamples.Sum() == 0)
            TextRenderer.DrawText(g, "기록을 모으는 중입니다 (1분마다 기록)", Theme.Base, ClientRectangle, Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
