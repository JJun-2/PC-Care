using PcCare.Core;

namespace PcCare.UI.Pages;

/// <summary>프로그램 안 사용 설명서 (F1)</summary>
public sealed class ManualPage : Page
{
    readonly TextBox _search;
    readonly Label _count = Theme.Lbl("", Theme.Small, Theme.Sub);
    readonly List<(Help.Section sec, Card card)> _cards = new();
    // 목차에서 고른 항목만 그림으로 보여주는 칸 (설명서를 열 때는 그림을 안 불러와서 바로 뜸)
    readonly Card _view = new();
    readonly Label _vTitle = Theme.Lbl("", Theme.Big, Theme.Text);
    readonly PictureBox _vPic = new() { SizeMode = PictureBoxSizeMode.Zoom, Visible = false, Cursor = Cursors.Hand, BackColor = Theme.Panel };
    readonly Label _vLegend = Theme.Lbl("", Theme.Small, Theme.Text);
    readonly Label _vBody = Theme.Lbl("", Theme.Base, Theme.Text);
    readonly Label _vState = Theme.Lbl("", Theme.Small, Theme.Sub);
    FlatBtn _vGo;
    List<Help.Section> _secs;
    Help.Section _cur;

    public ManualPage(AppHost h) : base(h, "사용 설명서",
        $"{AppInfo.Name} {AppInfo.VersionLabel} 사용 방법입니다. 어느 화면에서든 F1 을 누르면 열립니다. 버튼에 마우스를 올려도 짧은 설명이 뜹니다.")
    {
        var top = new Card();
        _search = Theme.Input("", 360);
        _search.Height = Theme.S(28);
        _search.PlaceholderText = "찾을 말 입력 (예: 백업, 광고, 게임)";
        _search.TextChanged += (_, _) => Filter();
        var copy = Theme.Btn("설명서 복사", (_, _) =>
        {
            try { Clipboard.SetText(Help.ManualText(H.IsPublisher)); _count.Text = "설명서 전체를 복사했습니다."; } catch { _count.Text = "복사하지 못했습니다."; }
            Relayout();
        }, false, "");
        var save = Theme.Btn("설명서 저장", (_, _) =>
        {
            using var sd = new SaveFileDialog { FileName = $"PcCare_사용설명서_{AppInfo.VersionLabel}.txt", Filter = "텍스트 파일|*.txt" };
            if (sd.ShowDialog(Owner) == DialogResult.OK)
            {
                File.WriteAllText(sd.FileName, Help.ManualText(H.IsPublisher), Encoding.UTF8);
                _count.Text = "저장했습니다: " + sd.FileName; Relayout();
            }
        }, false, "");
        var html = Theme.Btn("그림 설명서 만들기", async (_, _) => await MakeHtml(), true, "\uE8A5");
        html.Tip = "이 PC 의 실제 화면을 모두 찍어서, 그림과 번호 설명이 들어간 설명서 파일(HTML)을 만들고 브라우저로 엽니다. 이 파일 하나만 보내면 다른 사람도 볼 수 있습니다.";
        var re = Theme.Btn("그림 새로 찍기", (_, _) => { ManualShots.Clear(); if (_cur != null) ShowSection(_cur); }, false, "\uE72C");
        re.Tip = "테마·글자 크기를 바꿨거나 화면이 바뀌었을 때 그림을 다시 찍습니다.";
        top.Add(Theme.Row(_search, html, re, copy, save));
        var auto = new Toggle("업데이트하면 그림 설명서를 새로 만들기", St.ManualAutoBuild);
        auto.CheckedChanged += (_, _) => { St.ManualAutoBuild = auto.Checked; H.Save(); };
        Help.Attach(auto, $"새 버전으로 업데이트한 뒤 처음 켜질 때 새 화면으로 그림 설명서를 다시 만듭니다. 저장 위치: {ManualShots.ManualFile}");
        var openFile = Theme.Btn("그림 설명서 열기", (_, _) =>
        {
            if (File.Exists(ManualShots.ManualFile)) Shell.Open(ManualShots.ManualFile);
            else { _count.Text = "아직 만든 그림 설명서가 없습니다. '그림 설명서 만들기'를 눌러 주세요."; Relayout(); }
        }, false, "\uE8E5");
        top.Add(Theme.Row(auto, openFile));
        top.Add(Theme.Note("목차에서 항목을 누르면 바로 아래에 그 화면의 그림(이 PC 의 실제 화면)과 설명이 뜹니다. 노란 번호는 그림 아래 설명 번호와 같고, 그림을 누르면 크게 볼 수 있습니다."));
        top.Add(_count);

        // 목차
        top.Add(Theme.Lbl("목차", Theme.Bold));
        var toc = Theme.Row();
        foreach (var s in Help.Manual.Where(x => x.Page != "publish" || H.IsPublisher))
        {
            var sec = s;
            var b = Theme.Btn(s.Title, (_, _) => ShowSection(sec));
            b.Tip = s.Title + " — 그림과 설명 보기";
            b.Font = Theme.Small; b.Height = Theme.S(28);
            b.Margin = new Padding(0, 0, Theme.S(6), Theme.S(6));
            toc.Controls.Add(b);
        }
        top.Add(toc);
        Add(top);

        // 그림으로 보기 칸 (처음엔 숨김)
        _vPic.Click += (_, _) => { if (_cur != null && ManualShots.Get(H, _cur.Page) is Shot sh) { using var v = new ShotViewer(_cur.Title, sh); v.ShowDialog(Owner); } };
        Help.Attach(_vPic, "누르면 크게 봅니다");
        _vLegend.UseMnemonic = false; _vBody.UseMnemonic = false;
        _vGo = Theme.Btn("이 화면 열기", (_, _) => { if (_cur?.Page != null) H.Navigate(_cur.Page); }, false, "\uE8A7");
        _view.Add(Theme.Row(
            Theme.Btn("이전", (_, _) => Step(-1), false, "\uE76B"),
            Theme.Btn("다음", (_, _) => Step(1), false, "\uE76C"),
            _vGo,
            Theme.Btn("그림 닫기", (_, _) => { _view.Visible = false; _vPic.Image = null; _cur = null; Relayout(); }, false, "\uE711")));
        _view.Add(_vTitle);
        _view.Add(_vState);
        _view.Add(_vPic);
        _view.Add(_vLegend);
        _view.Add(_vBody);
        _view.Visible = false;
        Add(_view);
        _secs = Help.Manual.Where(x => x.Page != "publish" || H.IsPublisher).ToList();

        foreach (var s in Help.Manual.Where(x => x.Page != "publish" || H.IsPublisher))
        {
            var sec = s;
            var c = new Card(s.Title, null);
            c.Add(Theme.Lbl(s.Body.Trim()));
            if (s.Page != null && H.Features.Pages.Any(p => p.Id == s.Page))
            {
                var go = Theme.Btn("이 화면 열기", (_, _) => H.Navigate(sec.Page), false, "");
                go.Tip = $"'{H.Features.Pages.First(p => p.Id == sec.Page).Title}' 화면으로 갑니다.";
                c.Add(Theme.Row(go));
            }
            _cards.Add((s, c));
            Add(c);
        }

        var foot = new Card();
        foot.Add(Theme.Lbl($"{AppInfo.Name} {AppInfo.VersionLabel} · {AppInfo.Author}", Theme.Bold));
        foot.Add(Theme.Note("버전마다 바뀐 내용은 설정 > 버전 정보 > 변경 기록 보기에서 볼 수 있습니다."));
        Add(foot);
    }

    /// <summary>목차에서 고른 항목: 그림(저장해 둔 것은 바로, 없으면 이때 한 번 찍음) + 번호 설명 + 본문</summary>
    void ShowSection(Help.Section sec)
    {
        _cur = sec;
        if (_search.Text.Length > 0) { _search.Text = ""; }
        _vTitle.Text = sec.Title;
        _vBody.Text = sec.Body.Trim();
        _vGo.Visible = sec.Page != null && H.Features.Pages.Any(p => p.Id == sec.Page);
        _vPic.Visible = false; _vPic.Image = null; _vLegend.Text = "";
        bool hasPic = sec.Page != null && H.Features.Pages.Any(p => p.Id == sec.Page);
        _vState.Text = !hasPic ? "" : ManualShots.HasCached(H, sec.Page) ? "" : "그림을 찍는 중… (처음 한 번만 걸립니다)";
        _view.Visible = true;
        Relayout();
        ScrollIntoView(_view);
        if (!hasPic) return;
        // 화면에 '찍는 중'이 먼저 보이게 한 뒤 찍음
        BeginInvoke(new Action(() =>
        {
            if (_cur != sec || IsDisposed) return;
            var shot = ManualShots.Get(H, sec.Page);
            if (_cur != sec) return;
            if (shot == null) { _vState.Text = "이 화면은 그림을 찍지 못했습니다. '이 화면 열기'로 직접 보세요."; Relayout(); return; }
            int w = Math.Max(Theme.S(300), _view.ClientSize.Width - _view.Padding.Horizontal);
            _vPic.Image = shot.Image;
            _vPic.Height = Math.Min(Theme.S(560), w * shot.Image.Height / Math.Max(1, shot.Image.Width));
            _vPic.Visible = true;
            _vLegend.Text = string.Join("\n", shot.Legend.Select(l => $"{ManualShots.Circled(l.n)} {l.label} — {l.tip}"));
            _vState.Text = "";
            Relayout();
        }));
    }

    void Step(int dir)
    {
        if (_cur == null || _secs == null) return;
        int i = _secs.IndexOf(_cur) + dir;
        if (i < 0 || i >= _secs.Count) return;
        ShowSection(_secs[i]);
    }

    async Task MakeHtml()
    {
        _count.Text = "그림 설명서를 만드는 중… (화면을 하나씩 찍습니다)"; _count.ForeColor = Theme.Accent; Relayout();
        using var task = H.BeginTask("그림 설명서 만들기");
        try
        {
            var file = await ManualShots.SaveHtmlAsync(H, (p, s) => H.SetProgress(p, "설명서: " + s));
            Shell.Open(file);
            _count.Text = $"만들었습니다: {file}  (브라우저로 열었습니다. 이 파일 하나만 보내면 다른 사람도 볼 수 있습니다)";
            _count.ForeColor = Theme.Good;
            task.Result = "완료";
        }
        catch (Exception ex) { _count.Text = "만들지 못했습니다: " + ex.Message; _count.ForeColor = Theme.Bad; }
        Relayout();
    }

    void Filter()
    {
        var q = _search.Text.Trim();
        int shown = 0;
        foreach (var (sec, card) in _cards)
        {
            bool hit = q.Length == 0 || sec.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || sec.Body.Contains(q, StringComparison.OrdinalIgnoreCase);
            card.Visible = hit;
            if (hit) shown++;
        }
        _count.Text = q.Length == 0 ? "" : shown == 0 ? $"'{q}' 이(가) 들어간 항목이 없습니다." : $"'{q}' 이(가) 들어간 항목 {shown}개";
        Relayout();
    }

    void ScrollTo(Help.Section sec)
    {
        if (_search.Text.Length > 0) _search.Text = "";
        var card = _cards.FirstOrDefault(x => x.sec == sec).card;
        if (card == null) return;
        PerformLayout();
        ScrollIntoView(card);
    }

    public override void OnShow() => _search.Focus();
}
