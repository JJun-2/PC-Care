using System.Text.RegularExpressions;
using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>일정·메모: 설정 · 대시보드+달력 · 고른 날짜의 일정·메모 · 디데이</summary>
public sealed class PlannerPage : Page
{
    readonly PlannerBoard _board;
    readonly DayEditor _day;
    readonly DarkList _ddList = new(("디데이", 110), ("이름", 200), ("날짜", 110), ("종류", 110), ("자세히", 280), ("보이기", 70)) { Height = Theme.S(190), MultiSelect = false };
    readonly TextBox _ddName = Theme.Input("", 220);
    readonly DateTimePicker _ddDate = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = Theme.S(130) };
    readonly ComboBox _ddKind = Theme.Combo(new[] { "남은 날 (D-)", "지난 날 세기 (D+, 100일·주년)", "매년 (생일·기념일)" }, 230);
    static readonly string[] Kinds = { "until", "since", "yearly" };

    public PlannerPage(AppHost h) : base(h, "일정·메모",
        "날짜를 누르면 그날 일정과 메모를 적을 수 있습니다. 알람·디데이를 쓸 수 있고, 왼쪽 대시보드에서 오늘 남은 일·밀린 일과 먼저 할 일 순서를 추천합니다.")
    {
        // ---- 설정 ----
        var top = new Card();
        var desk = new Toggle("바탕화면에 달력 표시", St.ShowCalendarWidget);
        desk.CheckedChanged += (_, _) => { St.ShowCalendarWidget = desk.Checked; H.Save(); CalendarWidget.SetVisible(desk.Checked); };
        Help.Attach(desk, "바탕화면에 정보줄+대시보드+달력을 띄웁니다. 날짜를 누르면 바로 일정·메모를 적습니다. 위쪽을 끌어 옮기고, 가장자리·오른쪽 아래 모서리로 크기를 바꿉니다.");
        var pop = new Toggle("알람 화면 팝업", St.AlarmPopup);
        pop.CheckedChanged += (_, _) => { St.AlarmPopup = pop.Checked; H.Save(); };
        Help.Attach(pop, "알람 시간에 화면 오른쪽 아래에 창을 띄웁니다 (완료·10분 뒤 다시). 끄면 트레이 알림만 뜹니다.");
        var snd = new Toggle("알람 소리", St.AlarmSound);
        snd.CheckedChanged += (_, _) => { St.AlarmSound = snd.Checked; H.Save(); };
        top.Add(Theme.Row(desk, pop, snd,
            Theme.Btn("오늘로", (_, _) => { _board.Calendar.Go(DateTime.Today); _day.Show(DateTime.Today); }, false, ""),
            Theme.Btn("알람 시험", (_, _) => { var t = new PlanItem { Title = "알람 시험", Date = DateTime.Today, Time = DateTime.Now.ToString("HH:mm") }; if (St.AlarmPopup) AlarmPopup.ShowFor(H.Planner, t, St, St.AlarmSound); else if (St.AlarmSound) AlarmSound.Play(St, false); }, false, "\uE7ED")));
        FlatBtn exp = null;
        exp = Theme.Btn("내보내기·인쇄", (_, _) =>
        {
            var month = _board.Calendar.Month;
            var m = new ContextMenuStrip { Font = Theme.Base, ShowItemToolTips = true };
            m.Items.Add($"{month:yyyy년 M월} 달력 그림(PNG)으로 저장", null, (_, _) => PlanExport.SavePng(Owner, month, H.Planner));
            m.Items.Add($"{month:yyyy년 M월} 달력 인쇄 · PDF 로 저장", null, (_, _) => PlanExport.Print(Owner, month, H.Planner));
            m.Items.Add(new ToolStripSeparator());
            PlanOfficeExport.AddMenu(m.Items, Owner, H.Planner, month);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("지난 내역 보기 (일자별·월별·년별)…", null, (_, _) => _board.Dash.ShowHistory());
            m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
            m.Show(exp, new Point(0, exp.Height));
        }, false, "\uE749");
        exp.Tip = "보고 있는 달의 달력을 그림·PDF 로 저장하거나 인쇄하고, 일정·메모를 엑셀(.xlsx)·워드(.docx)·CSV 로 내보냅니다 (이 달·올해·전체). PDF 는 프린터에서 'Microsoft Print to PDF' 를 고르세요.";
        var quick = new Toggle("한 줄 입력 읽기", St.PlanQuickParse);
        quick.CheckedChanged += (_, _) => { St.PlanQuickParse = quick.Checked; H.Save(); };
        Help.Attach(quick, "새 일정 칸에 '내일 3시 치과 30분전 알람', '다음주 화 출장 중요', '12/5 오후 2시반 회의' 처럼 쓰면 날짜·시간·알람·중요도를 알아서 채웁니다. 시간에 오전/오후가 없으면 1~7시는 오후로 봅니다.");
        var nextShow = new Toggle("다음 일정 줄", St.PlanNextShow);
        nextShow.CheckedChanged += (_, _) => { if (St.PlanNextShow == nextShow.Checked) return; St.PlanNextShow = nextShow.Checked; H.Save(); _board?.Dash.Invalidate(); };
        Help.Attach(nextShow, "대시보드 맨 위 '⏱ 다음' 줄을 보이거나 숨깁니다. 그 줄을 누르면 보여 줄 일정을 직접 고르거나(📌 고정) 자동(시간이 정해진 가장 가까운 일정)으로 둘 수 있습니다.");
        _nextShow = nextShow;
        var syncNow = Theme.Btn("지금 맞추기", async (_, _) =>
        {
            var parts = new List<string>();
            if (H.PlanSync.Enabled) parts.Add("폴더: " + H.PlanSync.SyncNow());
            if (H.CalDav.Enabled) { try { parts.Add("달력 서버: " + await H.CalDav.SyncAsync()); } catch (Exception ex) { parts.Add("달력 서버 실패: " + ex.Message); } }
            H.Notify("일정 맞추기", parts.Count == 0 ? "아직 맞출 곳이 없습니다. 아래 '다른 PC와 맞추기'를 먼저 정하세요." : string.Join("\n", parts));
        }, false, "\uE895");
        syncNow.Tip = "다른 PC·달력 서버(네이버 캘린더 등)와 지금 바로 맞춥니다. 평소에는 몇 분마다 저절로 맞춥니다.";
        FlatBtn trash = null;
        trash = Theme.Btn("지운 일정", (_, _) =>
        {
            var list = H.Planner.TrashList();
            var m = new ContextMenuStrip { Font = Theme.Base, ShowItemToolTips = true };
            m.Items.Add(new ToolStripMenuItem($"최근 30일 지운 일정 · {list.Count}개 (누르면 되살림)") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            if (list.Count == 0) m.Items.Add(new ToolStripMenuItem("지운 일정이 없습니다") { Enabled = false });
            foreach (var t in list.Take(30))
            {
                var tt = t; var i = t.Item;
                var text = $"{i.Date:M'/'d}({"일월화수목금토"[(int)i.Date.DayOfWeek]}) {(i.HasTime ? i.Time + " " : "")}{i.Title}";
                m.Items.Add(new ToolStripMenuItem(text.Replace("&", "&&"), null, (_, _) =>
                {
                    var x = H.Planner.Restore(tt);
                    _board.Calendar.Go(x.Date);
                    H.Notify("일정 되살림", $"'{x.Title}' 을(를) 되살렸습니다. 다음 동기화 때 다른 PC·달력 서버에도 다시 올라갑니다.");
                })
                { ToolTipText = $"{tt.At:M'/'d HH:mm} 에 {(tt.Why == "동기화" ? "다른 PC·달력 서버에서 지워져 따라 지움" : "이 PC 에서 지움")}" });
            }
            if (list.Count > 30) m.Items.Add(new ToolStripMenuItem($"… 외 {list.Count - 30}개") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("잃어버린 일정 찾기 (이전 판·기록에서)…", null, (_, _) => { using var d = new LostPlansDialog(H); d.ShowDialog(Owner); })
            { ToolTipText = "보관함에 없어도, 일정 저장 파일의 이전 판·하루 보관본·공유 폴더·기록 파일에서 지금 달력에 없는 일정을 찾아 되살립니다." });
            if (list.Count > 0)
            {
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("보관함 비우기", null, (_, _) => { if (DarkDialog.Confirm(Owner, "보관함 비우기", "지운 일정 보관함을 비울까요? 비우면 되살릴 수 없습니다.")) H.Planner.EmptyTrash(); });
            }
            m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
            m.Show(trash, new Point(0, trash.Height));
        }, false, "\uE74D");
        trash.Tip = "지운 일정은 30일 동안 보관됩니다. 다른 PC·네이버 캘린더에서 지워져 이 PC 에서도 따라 지워진 일정도 여기서 되살릴 수 있습니다.";
        top.Add(Theme.Row(exp, syncNow, trash, quick, nextShow));

        // 알람 소리: 종류·크기·반복·자동 닫힘
        var sounds = AlarmSound.Choices();
        if (St.AlarmSoundFile.Length > 0 && !sounds.Any(x => x.path == St.AlarmSoundFile)) sounds.Add(("내 파일: " + Path.GetFileName(St.AlarmSoundFile), St.AlarmSoundFile));
        var sCombo = Theme.Combo(sounds.Select(x => x.name), 200);
        sCombo.SelectedIndex = Math.Max(0, sounds.FindIndex(x => x.path == St.AlarmSoundFile));
        sCombo.SelectedIndexChanged += (_, _) => { St.AlarmSoundFile = sounds[Math.Max(0, sCombo.SelectedIndex)].path; H.Save(); AlarmSound.Play(St, false); };
        var vol = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Value = Math.Clamp(St.AlarmVolume, 0, 100), Width = Theme.S(170), Height = Theme.S(30), BackColor = Theme.Card, AutoSize = false };
        var volLbl = Theme.Caption($"{St.AlarmVolume}%", 50);
        vol.ValueChanged += (_, _) => { St.AlarmVolume = vol.Value; volLbl.Text = $"{vol.Value}%"; AlarmSound.SetVolume(vol.Value); };
        vol.MouseUp += (_, _) => { H.Save(); AlarmSound.Play(St, false); };
        var pick = Theme.Btn("파일 고르기", (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = "소리 파일 (*.wav)|*.wav", Title = "알람 소리 (.wav)" };
            if (d.ShowDialog(Owner) != DialogResult.OK) return;
            St.AlarmSoundFile = d.FileName; H.Save();
            sounds.Add(("내 파일: " + Path.GetFileName(d.FileName), d.FileName));
            sCombo.Items.Add(sounds[^1].name); sCombo.SelectedIndex = sCombo.Items.Count - 1;
        }, false, "\uE8E5");
        var play = Theme.Btn("들어보기", (_, _) => AlarmSound.Play(St, false), false, "\uE768");
        var stop = Theme.Btn("멈춤", (_, _) => AlarmSound.Stop(), false, "\uE71A");
        top.Add(Theme.Row(Theme.Caption("알람 소리", 80), sCombo, pick, Theme.Caption("  크기", 40), vol, volLbl, play, stop));
        var loop = new Toggle("알람 창을 닫을 때까지 소리 반복", St.AlarmLoop);
        loop.CheckedChanged += (_, _) => { St.AlarmLoop = loop.Checked; H.Save(); };
        var autos = new[] { (0, "자동으로 안 닫음"), (1, "1분 뒤 닫힘"), (5, "5분 뒤 닫힘"), (10, "10분 뒤 닫힘"), (30, "30분 뒤 닫힘") };
        var autoC = Theme.Combo(autos.Select(a => a.Item2), 140);
        autoC.SelectedIndex = Math.Max(0, Array.FindIndex(autos, a => a.Item1 == St.AlarmAutoCloseMin));
        autoC.SelectedIndexChanged += (_, _) => { St.AlarmAutoCloseMin = autos[Math.Max(0, autoC.SelectedIndex)].Item1; H.Save(); };
        top.Add(Theme.Row(loop, Theme.Caption("  알람 창", 70), autoC));
        Help.Attach(vol, "PC Care 알람 소리만 키우거나 줄입니다 (Windows 전체 소리 크기 안에서). 손을 떼면 들려줍니다.");

        // 바탕화면 달력 위쪽 정보 + 크기
        var info = Theme.Row(Theme.Caption("바탕화면 달력 위쪽", 140));
        foreach (var (text, get, set) in new (string, Func<bool>, Action<bool>)[]
        {
            ("날짜·시간·요일", () => St.CalTopInfo, v => St.CalTopInfo = v),
            ("날씨", () => St.CalTopWeather, v => St.CalTopWeather = v),
            ("CPU·메모리", () => St.CalTopSystem, v => St.CalTopSystem = v),
            ("디데이", () => St.CalTopDDay, v => St.CalTopDDay = v),
        })
        {
            var tg = new Toggle(text, get()) { Margin = new Padding(0, 0, Theme.S(12), Theme.S(2)) };
            tg.CheckedChanged += (_, _) => { set(tg.Checked); H.Save(); CalendarWidget.Instance?.Invalidate(true); };
            info.Controls.Add(tg);
        }
        top.Add(info);

        // 자동 완료 · 분류 보이기/숨기기
        var auto = new Toggle("날짜가 지난 일정은 자동으로 완료", St.PlanAutoDone);
        auto.CheckedChanged += (_, _) => { St.PlanAutoDone = auto.Checked; H.Save(); if (auto.Checked) H.Planner.AutoComplete(); };
        Help.Attach(auto, "어제까지의 안 끝낸 일정을 완료로 바꿔서 '밀린 일'에 쌓이지 않게 합니다. 반복 일정은 다음 날짜가 생깁니다. 끄면 직접 체크할 때까지 '밀린 일'로 남습니다.");
        top.Add(Theme.Row(auto,
            Theme.Btn("모든 일정 자동 완료로", (_, _) =>
            {
                if (!DarkDialog.Confirm(Owner, "일괄 설정", "지금 있는 모든 일정을 '날짜가 지나면 자동 완료'로 바꿀까요? (이미 지난 안 끝낸 일정은 바로 완료됩니다)")) return;
                int n = H.Planner.SetAutoModeAll("on", false); DarkDialog.Info(Owner, "일괄 설정", $"{n}개 일정을 자동 완료로 바꿨습니다.");
            }, false, "\uE73E"),
            Theme.Btn("모든 일정 직접 체크로", (_, _) =>
            {
                if (!DarkDialog.Confirm(Owner, "일괄 설정", "지금 있는 모든 일정을 '날짜가 지나도 직접 체크할 때까지 밀린 일로'로 바꿀까요?")) return;
                int n = H.Planner.SetAutoModeAll("off", false); DarkDialog.Info(Owner, "일괄 설정", $"{n}개 일정을 직접 체크로 바꿨습니다.");
            }, false, "\uE7BA"),
            Theme.Btn("기본 설정 따르기로", (_, _) =>
            {
                int n = H.Planner.SetAutoModeAll("", false); DarkDialog.Info(Owner, "일괄 설정", $"{n}개 일정이 이제 왼쪽 스위치(기본 설정)를 따릅니다.");
            }, false, "\uE72C")));
        var kinds = Theme.Row(Theme.Caption("보일 분류", 80));
        foreach (var k in PlannerService.CategoryNames)
        {
            var kind = k;
            var tg = new Toggle(k, !St.PlanHiddenKinds.Contains(k)) { Margin = new Padding(0, 0, Theme.S(10), Theme.S(2)) };
            tg.CheckedChanged += (_, _) =>
            {
                if (tg.Checked) St.PlanHiddenKinds.Remove(kind); else if (!St.PlanHiddenKinds.Contains(kind)) St.PlanHiddenKinds.Add(kind);
                H.Save(); H.Planner.Save(); // 달력·대시보드·바탕화면 달력 다시 그림
            };
            Help.Attach(tg, $"끄면 '{kind}' 일정을 달력·대시보드·알람에서 숨깁니다 (지우지 않음). 친구 생일처럼 보기 싫은 것을 숨길 때.");
            kinds.Controls.Add(tg);
        }
        top.Add(kinds);
        top.Add(Theme.Note("일정 하나만 숨기려면 아래 하루 편집 칸에서 그 일정의 '숨기기'. 생일은 이름에 '생일'이 들어가면 '생일·기념일'로 자동 분류됩니다."));
        var cw = Theme.Num(480, 3000, St.CalendarW, 80); cw.Increment = 20;
        var chh = Theme.Num(300, 2000, St.CalendarH, 80); chh.Increment = 20;
        cw.ValueChanged += (_, _) => { St.CalendarW = (int)cw.Value; H.Save(); CalendarWidget.ApplySize(); };
        chh.ValueChanged += (_, _) => { St.CalendarH = (int)chh.Value; H.Save(); CalendarWidget.ApplySize(); };
        top.Add(Theme.Row(Theme.Caption("바탕화면 달력 크기", 140), Theme.Caption("폭", 30), cw, Theme.Caption("  높이", 40), chh,
            Theme.Btn("화면에 맞게", (_, _) =>
            {
                var wa = Monitors.Find(St.WidgetMonitor).WorkingArea;
                float k = Theme.S(100) / 100f;
                cw.Value = Math.Clamp((int)(wa.Width * 0.6 / k), 480, 3000);
                chh.Value = Math.Clamp((int)(wa.Height * 0.8 / k), 300, 2000);
            }, false, "")));
        top.Add(Theme.Note("바탕화면 달력은 화면 밖으로 나가지 않게 자동으로 맞춥니다. 가장자리나 오른쪽 아래 모서리를 끌어도 크기가 바뀝니다. 달력 위쪽을 오른쪽 클릭하면 같은 설정이 있습니다."));
        top.Add(Theme.Note("추천 순서: 해야 하는 날짜가 빠른 일부터(밀린 일이 맨 앞), 같은 날이면 중요도 높은 일, 그다음 시간이 이른 일. '출장 준비'처럼 다른 일정의 준비로 보이는 일정은 항상 그 일정 앞에 둡니다. 추천을 누르면 그 일정으로 갑니다."));
        Add(top);

        // ---- 대시보드 + 달력 ----
        _board = new PlannerBoard(H.Planner, false);
        var bc = new Card();
        bc.Padding = new Padding(0);
        bc.Add(_board);
        Add(bc);

        // ---- 고른 날짜 ----
        var dc = new Card();
        _day = new DayEditor(H.Planner);
        dc.Add(_day);
        Add(dc);

        // ---- 디데이 ----
        var dd = new Card("디데이", "시험·여행 같은 날까지 남은 날, 사귄 날·입사일처럼 지난 날(100일·주년 알려줌), 생일·결혼기념일처럼 매년 돌아오는 날을 셉니다. '보이기'를 켠 것은 대시보드와 바탕화면 달력 위쪽에 나옵니다.");
        _ddName.Height = Theme.S(28);
        _ddName.PlaceholderText = "이름 (예: 기말고사, 결혼기념일)";
        _ddKind.SelectedIndex = 0;
        dd.Add(Theme.Row(_ddName, _ddDate, _ddKind, Theme.Btn("디데이 추가", (_, _) => AddDDay(), true, "")));
        dd.Add(_ddList);
        dd.Add(Theme.Row(
            Theme.Btn("보이기/숨기기", (_, _) => { if (Sel() is DDay d) { d.Pinned = !d.Pinned; H.Planner.Save(); } }, false, ""),
            Theme.Btn("달력에서 보기", (_, _) => { if (Sel() is DDay d) { _board.Calendar.Go(d.Next); _day.Show(d.Next); } }, false, ""),
            Theme.Btn("지우기", (_, _) => { if (Sel() is DDay d && DarkDialog.Confirm(Owner, "디데이 지우기", $"'{d.Title}' 을(를) 지울까요?")) H.Planner.RemoveDDay(d); }, false, "")));
        _ddList.DoubleClick += (_, _) => { if (Sel() is DDay d) { _board.Calendar.Go(d.Next); _day.Show(d.Next); } };
        Add(dd);

        // ---- 다른 달력 가져오기 ----
        var ic = new Card("다른 달력에서 가져오기 (구글·아웃룩·애플·네이버)", "다른 달력의 iCal(.ics) 주소를 넣으면 30분마다 일정을 받아와 이 달력에 함께 보여줍니다 (받아오기만 하고, 거기 일정을 바꾸지는 않습니다). 주소는 이 PC 에서만 풀 수 있게 암호화해 저장합니다.");
        _subName.Height = _subUrl.Height = Theme.S(28);
        _subName.PlaceholderText = "이름 (예: 구글 회사)";
        _subUrl.PlaceholderText = "iCal 주소 (https://… 또는 webcal://… .ics)";
        _subAlarm.SelectedIndex = 0;
        ic.Add(Theme.Row(_subName, _subUrl));
        ic.Add(Theme.Row(Theme.Caption("가져온 일정 알람", 120), _subAlarm, Theme.Btn("달력 추가", (_, _) => AddSub(), true, "\uE710")));
        ic.Add(_subList);
        ic.Add(Theme.Row(
            Theme.Btn("지금 받아오기", async (_, _) => { _subRes.Text = "받아오는 중…"; _subRes.ForeColor = Theme.Accent; Relayout(); using var t = H.BeginTask("달력 받아오기"); _subRes.Text = t.Result = await H.CalSync.SyncAllAsync(); _subRes.ForeColor = _subRes.Text.Contains("실패") ? Theme.Warn : Theme.Good; FillSubs(); Relayout(); }, false, "\uE895"),
            Theme.Btn("켜기/끄기", (_, _) => { if (SelSub() is CalSub s) { s.Enabled = !s.Enabled; H.Planner.Save(); } }, false, "\uE7B3"),
            Theme.Btn("지우기", (_, _) => { if (SelSub() is CalSub s && DarkDialog.Confirm(Owner, "달력 지우기", $"'{s.Name}' 달력과 거기서 가져온 일정을 이 PC 에서 지울까요? (원래 달력은 그대로)")) H.CalSync.RemoveSub(s); }, false, "\uE74D"),
            Theme.Btn(".ics 파일 가져오기", (_, _) => ImportFile(), false, "\uE8E5")));
        ic.Add(_subRes);
        ic.Add(Theme.Note("구글 캘린더 주소 얻는 법: 컴퓨터 브라우저에서 calendar.google.com → 오른쪽 위 톱니바퀴 '설정' → 왼쪽 '내 캘린더의 설정'에서 달력 이름 → '캘린더 통합' → 'iCal 형식의 비공개 주소' 복사 → 위 칸에 붙여넣기. (이 주소를 아는 사람은 일정을 볼 수 있으니 다른 사람에게 보내지 마세요)\n" +
            "아웃룩: outlook.com 설정 → 일정 → 공유 일정 → '일정 게시'에서 ICS 링크.  애플(iCloud): 캘린더 공유 → '공개 캘린더' 링크(webcal://).  네이버 등 그 밖의 달력: iCal(.ics) 주소나 내보낸 .ics 파일이면 됩니다.\n" +
            "가져온 일정은 달력에 ↓ 표시가 붙습니다. 완료 체크·분류·알람은 여기서 바꿔도 다음 받아오기 때 그대로 남고, 여기서 지운 일정은 다시 가져오지 않습니다."));
        Add(ic);
        Add(MailCard());
        Add(DavCard());
        Add(SyncCard());

        _board.Calendar.DayClicked += d => _day.Show(d);
        _board.Calendar.DayDoubleClicked += d => { _day.Show(d); ScrollIntoView(dc); };
        _board.Dash.ItemClicked += i => { _board.Calendar.Go(i.Date); _day.Edit(i); ScrollIntoView(dc); };
        _board.Dash.DayClicked += d => _day.Show(d);
        _board.Dash.SettingsChanged += () => { if (_nextShow != null) _nextShow.Checked = St.PlanNextShow; };
        H.Planner.Changed += OnPlan;
        Disposed += (_, _) => H.Planner.Changed -= OnPlan;
        FillDDays();
        FillSubs();
    }

    void OnPlan() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => { FillDDays(); FillSubs(); })); }

    readonly TextBox _subName = Theme.Input("", 180), _subUrl = Theme.Input("", 460);
    readonly ComboBox _subAlarm = Theme.Combo(new[] { "알람 없음", "정각에", "10분 전", "30분 전", "1시간 전" }, 110);
    static readonly int[] SubAlarms = { -1, 0, 10, 30, 60 };
    readonly DarkList _subList = new(("달력", 160), ("주소", 280), ("일정", 70), ("마지막 받아오기", 150), ("결과", 200), ("켜짐", 60)) { Height = Theme.S(130), MultiSelect = false };
    readonly Label _subRes = Theme.Lbl("", Theme.Base, Theme.Sub);

    // ------------------------------------------------------------ 여러 PC 맞추기

    Card SyncCard()
    {
        var c = new Card("여러 PC 일정 맞추기 — 방법 2: 클라우드 폴더", "위 '네이버 캘린더로 맞추기'를 쓰면 이 칸은 꺼 두어도 됩니다. 집·회사 PC 처럼 여러 PC 에서 같은 일정을 쓰려면, 각 PC 에서 같은 클라우드 폴더(OneDrive·구글 드라이브·드롭박스·NAS)를 고르세요. PC 마다 새로 쓰지 않아도 일정·메모·디데이가 자동으로 맞춰집니다.");
        var found = PlanSync.SuggestFolders();
        var combo = Theme.Combo(found.Select(f => $"{f.name}  ({f.path})").DefaultIfEmpty("(찾은 클라우드 폴더 없음 · '폴더 직접 고르기')"), 420);
        combo.SelectedIndex = 0;
        var status = Theme.Lbl("", Theme.Base, Theme.Sub);
        void Show()
        {
            var f = St.PlanSyncFolder;
            status.Text = string.IsNullOrEmpty(f) ? "꺼져 있습니다. 이 PC 의 일정은 이 PC 에만 있습니다."
                : !Directory.Exists(f) ? $"맞추는 폴더를 찾을 수 없습니다: {f}\n(클라우드 프로그램이 꺼져 있거나 폴더가 옮겨졌을 수 있습니다)"
                : PlanSync.KindOf(f).kind == "local"
                    ? $"⚠ 맞추는 폴더가 이 PC 에만 있습니다: {f}\n이대로는 다른 PC 와 맞춰지지 않습니다. 위에서 OneDrive 를 고르고 '이 폴더로 맞추기'를 누르세요."
                    : $"맞추는 폴더 ({PlanSync.KindOf(f).label}): {f}\n마지막으로 맞춤: {(St.PlanSyncLast == default ? "-" : St.PlanSyncLast.ToString("M'/'d HH:mm:ss"))} · {St.PlanSyncResult}\n다른 PC 에서도 같은 계정의 {PlanSync.KindOf(f).label} 를 고르면 됩니다.";
            status.ForeColor = string.IsNullOrEmpty(f) ? Theme.Sub : !Directory.Exists(f) || PlanSync.KindOf(f).kind == "local" ? Theme.Warn : Theme.Good;
            Relayout();
        }
        void Use(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            if (PlanSync.KindOf(root).kind == "local" &&
                !DarkDialog.Confirm(Owner, "다른 PC 와 맞출 수 없는 폴더",
                    $"고른 폴더({root})는 이 PC 안에만 있어서, 다른 PC 에서 같은 이름의 폴더를 골라도 서로 다른 폴더입니다.\n" +
                    "다른 PC 와 맞추려면 OneDrive·구글 드라이브·드롭박스 폴더나 NAS(네트워크) 폴더를 고르세요.\n\n" +
                    "그래도 이 폴더로 할까요? (클라우드 프로그램이 이 폴더를 동기화하도록 직접 설정해 둔 경우만)", "그래도 이 폴더로", "다시 고르기"))
                return;
            var dir = Path.GetFileName(root.TrimEnd('\\')).Equals("PC Care", StringComparison.OrdinalIgnoreCase) ? root : Path.Combine(root, "PC Care");
            try { Directory.CreateDirectory(dir); } catch (Exception ex) { DarkDialog.Info(Owner, "폴더", "폴더를 만들지 못했습니다: " + ex.Message); return; }
            bool exists = File.Exists(Path.Combine(dir, PlanSync.FileName));
            St.PlanSyncFolder = dir; H.Save();
            H.PlanSync.Start();
            var r = H.PlanSync.SyncNow();
            Show();
            DarkDialog.Info(Owner, "여러 PC 일정 맞추기", (exists ? "다른 PC 에서 쓰던 일정을 찾아 합쳤습니다.\n" : "이 PC 의 일정을 공유 폴더에 올렸습니다.\n") +
                $"{r}\n\n다른 PC 에서도 PC Care → 일정·메모 → '여러 PC 일정 맞추기'에서 같은 클라우드 폴더를 고르세요.\n폴더: {dir}");
        }
        c.Add(Theme.Row(combo,
            Theme.Btn("이 폴더로 맞추기", (_, _) => { if (found.Count > 0) Use(found[Math.Max(0, combo.SelectedIndex)].path); else DarkDialog.Info(Owner, "폴더", "찾은 클라우드 폴더가 없습니다. '폴더 직접 고르기'로 고르세요."); }, true, "\uE895"),
            Theme.Btn("폴더 직접 고르기", (_, _) =>
            {
                using var d = new FolderBrowserDialog { Description = "여러 PC 가 같이 보는 폴더 (OneDrive·구글 드라이브·드롭박스·NAS 등)", UseDescriptionForTitle = true };
                if (d.ShowDialog(Owner) == DialogResult.OK) Use(d.SelectedPath);
            }, false, "\uE838")));
        c.Add(Theme.Row(
            Theme.Btn("지금 맞추기", (_, _) => { H.PlanSync.SyncNow(); Show(); }, false, "\uE72C"),
            Theme.Btn("맞추는 폴더 열기", (_, _) => { if (Directory.Exists(St.PlanSyncFolder)) Shell.OpenFolder(St.PlanSyncFolder); }, false, "\uE8B7"),
            Theme.Btn("일정 저장 폴더 열기", (_, _) => Shell.OpenFolder(AppInfo.DataDir), false, "\uE838"),
            Theme.Btn("맞추기 끄기", (_, _) =>
            {
                if (string.IsNullOrEmpty(St.PlanSyncFolder)) return;
                if (!DarkDialog.Confirm(Owner, "맞추기 끄기", "이 PC 는 더 이상 다른 PC 와 일정을 맞추지 않습니다. (지금 있는 일정은 그대로 남고, 공유 폴더의 파일도 지우지 않습니다)")) return;
                H.PlanSync.Stop(); St.PlanSyncFolder = ""; H.Save(); Show();
            }, false, "\uE711")));
        c.Add(status);
        c.Add(Theme.Note("맞추는 것: 직접 쓴 일정(메모 포함)·완료·숨김·디데이. 같은 일정을 두 PC 에서 고치면 나중에 고친 쪽이 남고, 지운 일정은 다른 PC 에서도 지워집니다. PC 마다 따로인 것: 가져온 구글 등 다른 달력(각 PC 에서 주소를 넣으세요), 메일 설정, 알람 울림. 고치면 몇 초 안에, 그 밖에는 2분마다 맞춥니다."));
        H.PlanSync.Changed += OnSync;
        Disposed += (_, _) => H.PlanSync.Changed -= OnSync;
        void OnSync() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Show)); }
        Show();
        return c;
    }

    // ------------------------------------------------------------ 메일 알림

    Card MailCard()
    {
        var c = new Card("메일 알림", "알람이 울릴 때 일정 내용을 내 메일로도 보냅니다. 내 메일 계정으로 나에게 보내는 방식이라 따로 가입할 곳이 없습니다. 비밀번호는 이 PC 에서만 풀 수 있게 암호화해 저장합니다.");
        var to = Theme.Input(St.MailTo, 260); to.Height = Theme.S(28); to.PlaceholderText = "받을 메일 주소 (예: me@naver.com)";
        var presets = MailService.Presets;
        var preset = Theme.Combo(presets.Select(x => x.name), 150);
        var host = Theme.Input(St.MailHost, 190); host.Height = Theme.S(28); host.PlaceholderText = "SMTP 서버";
        var port = Theme.Num(1, 65535, St.MailPort, 80);
        var user = Theme.Input(St.MailUser, 230); user.Height = Theme.S(28); user.PlaceholderText = "보내는 계정 (메일 주소 또는 아이디)";
        var pass = Theme.Input("", 200); pass.Height = Theme.S(28); pass.UseSystemPasswordChar = true;
        pass.PlaceholderText = St.MailPassProtected.Length > 0 ? "(저장됨 · 바꿀 때만 입력)" : "비밀번호 / 앱 비밀번호";
        var help = Theme.Lbl("", Theme.Small, Theme.Sub);
        var res = Theme.Lbl("", Theme.Base, Theme.Sub);
        int pi = Array.FindIndex(presets, x => x.name == St.MailPreset);
        preset.SelectedIndex = pi >= 0 ? pi : 0;
        void ShowHelp() { help.Text = "· " + presets[Math.Max(0, preset.SelectedIndex)].help; Relayout(); }
        preset.SelectedIndexChanged += (_, _) =>
        {
            var x = presets[Math.Max(0, preset.SelectedIndex)];
            if (x.host.Length > 0) { host.Text = x.host; port.Value = x.port; }
            ShowHelp();
        };
        ShowHelp();
        // 받는 주소를 넣으면 같은 회사 메일이면 계정·서버를 짐작해서 채움
        to.Leave += (_, _) =>
        {
            var a = to.Text.Trim().ToLowerInvariant();
            if (user.Text.Trim().Length == 0 && a.Contains('@')) user.Text = a;
            int guess = a.EndsWith("@gmail.com") ? 0 : a.EndsWith("@naver.com") ? 1 : a.EndsWith("@daum.net") || a.EndsWith("@hanmail.net") || a.EndsWith("@kakao.com") ? 2 : a.EndsWith("@outlook.com") || a.EndsWith("@hotmail.com") || a.EndsWith("@live.com") ? 3 : -1;
            if (guess >= 0 && host.Text.Trim().Length == 0) preset.SelectedIndex = guess;
        };
        void Save()
        {
            int fixedPort = MailService.FixPort((int)port.Value);
            if (fixedPort != (int)port.Value)
            {
                res.Text = $"포트 {port.Value} 은(는) 메일을 '받는' 포트라서 보내는 포트 {fixedPort} 로 바꿨습니다."; res.ForeColor = Theme.Warn;
                port.Value = fixedPort;
            }
            St.MailTo = to.Text.Trim(); St.MailHost = host.Text.Trim(); St.MailPort = (int)port.Value; St.MailUser = user.Text.Trim();
            St.MailPreset = presets[Math.Max(0, preset.SelectedIndex)].name;
            if (pass.Text.Length > 0) { St.MailPassProtected = Secret.Protect(pass.Text); pass.Text = ""; pass.PlaceholderText = "(저장됨 · 바꿀 때만 입력)"; }
            H.Save();
        }
        var methods = new[] { ("smtp", "내 메일 계정으로 (네이버·구글·다음 등)"), ("outlook", "PC 의 아웃룩 프로그램으로 (앱 비밀번호 필요 없음)") };
        var method = Theme.Combo(methods.Select(m => m.Item2), 330);
        method.SelectedIndex = St.MailMethod == "outlook" ? 1 : 0;
        var smtpRows = new List<Control>();
        void ApplyMethod()
        {
            bool sm = method.SelectedIndex == 0;
            foreach (var ctl in smtpRows) ctl.Enabled = sm;
            if (!sm) help.Text = MailService.OutlookInstalled
                ? "· 이 PC 의 아웃룩(클래식 Outlook)에 로그인된 계정으로 보냅니다. 아웃룩이 꺼져 있어도 되지만, 처음 한 번은 아웃룩을 켜서 로그인돼 있는지 확인하세요."
                : "· 이 PC 에서 아웃룩(클래식 Outlook) 프로그램을 찾지 못했습니다. 설치돼 있지 않으면 '내 메일 계정으로'를 쓰세요. (Windows 기본 '새 Outlook' 앱은 지원하지 않습니다)";
            else ShowHelp();
            Relayout();
        }
        method.SelectedIndexChanged += (_, _) => { St.MailMethod = methods[Math.Max(0, method.SelectedIndex)].Item1; H.Save(); ApplyMethod(); };
        c.Add(Theme.Row(Theme.Caption("보내는 방식", 90), method));
        c.Add(Theme.Row(Theme.Caption("받는 주소", 90), to));
        var r1 = Theme.Row(Theme.Caption("보내는 메일", 90), preset, host, Theme.Caption(" 포트", 40), port);
        var r2 = Theme.Row(Theme.Caption("계정", 90), user, pass);
        smtpRows.Add(r1); smtpRows.Add(r2);
        c.Add(r1);
        c.Add(r2);
        c.Add(help);
        ApplyMethod();
        c.Add(Theme.Row(Theme.Btn("앱 비밀번호 만들러 가기", (_, _) => Shell.Open(MailService.AppPasswordUrl(host.Text.Trim())), false, "\uE8D7"),
            Theme.Note("2단계 인증을 쓰는 계정은 로그인 비밀번호 대신 '앱 비밀번호(애플리케이션 비밀번호)'를 넣어야 메일을 보낼 수 있습니다.")));
        var def = new Toggle("새 일정에 '메일로도'를 기본으로 켜기", St.MailDefault);
        def.CheckedChanged += (_, _) => { St.MailDefault = def.Checked; H.Save(); };
        var daily = new Toggle("매일 아침 오늘 일정 요약 메일", St.MailDaily);
        daily.CheckedChanged += (_, _) => { St.MailDaily = daily.Checked; H.Save(); };
        var at = Theme.Combo(DayEditor.Times.Skip(1).Take(12), 80); at.DropDownStyle = ComboBoxStyle.DropDown; at.Text = St.MailDailyTime;
        at.TextChanged += (_, _) => { if (TimeSpan.TryParse(at.Text, out var ts)) { St.MailDailyTime = $"{ts.Hours:00}:{ts.Minutes:00}"; H.Save(); } };
        Help.Attach(daily, "정한 시간(PC 가 켜져 있을 때)에 오늘 일정·밀린 일·추천 순서·디데이를 메일로 보냅니다.");
        var skipEmpty = new Toggle("일정이 없는 날은 보내지 않기", St.MailDailySkipEmpty);
        skipEmpty.CheckedChanged += (_, _) => { St.MailDailySkipEmpty = skipEmpty.Checked; H.Save(); };
        Help.Attach(skipEmpty, "그날 달력에 일정이 하나도 없으면 아침 요약 메일을 보내지 않습니다. (숨긴 분류·숨긴 일정만 있는 날도 없는 날로 봄. '오늘 일정 지금 보내기' 버튼은 그대로 보냄)");
        c.Add(Theme.Row(def, daily, at));
        var weekly = new Toggle("일요일 저녁 주간 돌아보기 메일", St.MailWeekly);
        weekly.CheckedChanged += (_, _) => { St.MailWeekly = weekly.Checked; H.Save(); };
        Help.Attach(weekly, "일요일 정한 시간에 지난 7일 끝낸 일·못 끝낸 일·분류별 개수·연속 달성과 다음 7일 일정을 메일로 보냅니다.");
        var wAt = Theme.Combo(DayEditor.Times.Skip(1).Where(x => int.Parse(x[..2]) >= 12), 80); wAt.DropDownStyle = ComboBoxStyle.DropDown; wAt.Text = St.MailWeeklyTime;
        wAt.TextChanged += (_, _) => { if (TimeSpan.TryParse(wAt.Text, out var ts)) { St.MailWeeklyTime = $"{ts.Hours:00}:{ts.Minutes:00}"; H.Save(); } };
        var weekNow = Theme.Btn("주간 돌아보기 지금 보내기", async (_, _) =>
        {
            Save();
            try { await H.Mail.SendWeekAsync(); res.Text = "주간 돌아보기 메일을 보냈습니다."; res.ForeColor = Theme.Good; }
            catch (Exception ex) { res.Text = "보내지 못했습니다: " + ex.Message; res.ForeColor = Theme.Bad; }
            Relayout();
        }, false, "\uE8C3");
        c.Add(Theme.Row(skipEmpty));
        c.Add(Theme.Row(weekly, wAt, weekNow));
        // 여러 PC 가 같은 달력을 맞출 때 메일은 한 대만
        var senders = new[] { ("auto", "자동: 달력을 맞추는 PC 중 켜져 있는 한 대만"), ("this", "이 PC 가 늘 보냄"), ("never", "이 PC 는 보내지 않음") };
        var sender = Theme.Combo(senders.Select(x => x.Item2), 330);
        sender.SelectedIndex = Math.Max(0, Array.FindIndex(senders, x => x.Item1 == St.MailSender));
        var claimLbl = Theme.Note(St.MailClaimNote.Length > 0 ? "최근: " + St.MailClaimNote : "노트북·데스크톱처럼 여러 PC 가 같은 달력을 맞추면, 아침 요약·주간 보고서·알람 메일을 한 대만 보냅니다.");
        sender.SelectedIndexChanged += (_, _) => { St.MailSender = senders[Math.Max(0, sender.SelectedIndex)].Item1; H.Save(); };
        Help.Attach(sender, "자동: 네이버 캘린더(달력 서버)나 공유 폴더로 일정을 맞추는 PC 들끼리 '이 메일은 내가 보냄' 표시를 남겨, 먼저 남긴 한 대만 보냅니다. 켜져 있는 PC 가 한 대뿐이면 그 PC 가 보냅니다. 확인이 안 되면(인터넷 끊김 등) 메일이 빠지지 않게 이 PC 가 보냅니다. '지금 보내기' 버튼은 늘 보냅니다.");
        c.Add(Theme.Row(Theme.Caption("메일 보내는 PC", 110), sender));
        c.Add(claimLbl);
        var htmlT = new Toggle("보고서 형식으로 보내기 (숫자 칸·막대그래프·표)", St.MailHtml);
        htmlT.CheckedChanged += (_, _) => { St.MailHtml = htmlT.Checked; H.Save(); };
        Help.Attach(htmlT, "아침 요약과 주간 돌아보기를 대시보드처럼 정리해서 보냅니다: 완료율·끝낸 일·밀린 일 숫자 칸, 날짜별·분류별·중요도별·시간대별 막대그래프, 끝낸 일·못 끝낸 일·다음 7일 표. 그래프는 그림이 아니라 표로 그려서 네이버·다음·지메일·아웃룩에서 바로 보입니다. 끄면 예전처럼 글자만 보냅니다.");
        void Preview(string name, string html)
        {
            try
            {
                var f = Path.Combine(Path.GetTempPath(), $"PcCare_{name}_미리보기.html");
                File.WriteAllText(f, html, System.Text.Encoding.UTF8);
                Shell.Open(f);
            }
            catch (Exception ex) { res.Text = "미리보기를 열지 못했습니다: " + ex.Message; res.ForeColor = Theme.Bad; Relayout(); }
        }
        c.Add(Theme.Row(htmlT,
            Theme.Btn("오늘 보고서 미리보기", (_, _) => Preview("오늘", MailReport.Daily(H.Planner, DateTime.Today, AppInfo.VersionLabel)), false, "\uE8A1"),
            Theme.Btn("주간 보고서 미리보기", (_, _) => Preview("주간", MailReport.Weekly(H.Planner, AppInfo.VersionLabel)), false, "\uE8A1")));
        c.Add(Theme.Row(
            Theme.Btn("저장", (_, _) => { Save(); res.Text = H.Mail.Ready ? "저장했습니다. '시험 메일 보내기'로 확인해 보세요." : "받는 주소·서버·계정·비밀번호를 모두 넣어 주세요."; res.ForeColor = H.Mail.Ready ? Theme.Good : Theme.Warn; Relayout(); }, true, "\uE74E"),
            Theme.Btn("시험 메일 보내기", async (_, _) =>
            {
                Save();
                res.Text = "보내는 중…"; res.ForeColor = Theme.Accent; Relayout();
                try { await H.Mail.SendAsync("[PC Care] 메일 알림 시험", "이 메일이 보이면 일정 메일 알림이 잘 설정된 것입니다.\n\n— PC Care 일정·메모"); res.Text = $"보냈습니다. {St.MailTo} 받은편지함(또는 스팸함)을 확인하세요."; res.ForeColor = Theme.Good; }
                catch (Exception ex) { res.Text = "보내지 못했습니다: " + ex.Message; res.ForeColor = Theme.Bad; }
                Relayout();
            }, false, "\uE715"),
            Theme.Btn("오늘 일정 지금 보내기", async (_, _) =>
            {
                Save();
                try { await H.Mail.SendDayAsync(DateTime.Today); res.Text = "오늘 일정 요약을 보냈습니다."; res.ForeColor = Theme.Good; }
                catch (Exception ex) { res.Text = "보내지 못했습니다: " + ex.Message; res.ForeColor = Theme.Bad; }
                Relayout();
            }, false, "\uE8C3"),
            Theme.Btn("연결 기록 보기", (_, _) =>
            {
                var log = MailService.LastLog.Count == 0 ? "아직 보낸 기록이 없습니다. '시험 메일 보내기'를 먼저 눌러 주세요." : string.Join("\n", MailService.LastLog);
                using var d = new DarkDialog("메일 연결 기록 (비밀번호는 가려짐)", 680);
                var tb = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = log.Replace("\n", "\r\n"), Height = Theme.S(320), BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = Theme.Mono };
                d.Controls[0].Controls.Add(tb);
                var cp = Theme.Btn("복사", (_, _) => { try { Clipboard.SetText(tb.Text); } catch { } }, false, "\uE8C8");
                d.Controls[0].Controls.Add(Theme.Row(cp));
                d.ShowDialog(Owner);
            }, false, "\uE9D9"),
            Theme.Btn("비밀번호 지우기", (_, _) => { St.MailPassProtected = ""; H.Save(); pass.PlaceholderText = "비밀번호 / 앱 비밀번호"; res.Text = "저장된 비밀번호를 지웠습니다."; res.ForeColor = Theme.Sub; Relayout(); }, false, "\uE74D")));
        c.Add(res);
        c.Add(Theme.Note("일정마다 알람 시간을 고르고 '메일로도'를 켜면 그 시간에 메일이 갑니다 (PC Care 가 켜져 있어야 함). 일정 줄의 '메일' 버튼으로 바로 보낼 수도 있습니다. 구글은 일반 비밀번호로는 안 되고 '앱 비밀번호'가 필요합니다."));
        return c;
    }

    // ------------------------------------------------------------ 네이버 캘린더(CalDAV)로 맞추기

    /// <summary>아이디 가리기 (예: hong1234 → ho****34)</summary>
    static string Mask(string id) => string.IsNullOrEmpty(id) ? "" : id.Length <= 4 ? id[0] + new string('*', id.Length - 1) : id[..2] + new string('*', id.Length - 4) + id[^2..];

    Card DavCard()
    {
        var c = new Card("여러 PC 일정 맞추기 — 방법 1: 네이버 캘린더 (추천)",
            "PC Care 가 네이버 캘린더 서버와 직접 일정을 주고받습니다. OneDrive 같은 폴더 동기화 프로그램이 필요 없고, 어느 PC 든 같은 네이버 아이디로 연결하면 같은 일정이 보입니다. 휴대폰 네이버 캘린더 앱에도 일정이 보이고, 앱에서 고친 것도 PC 로 들어옵니다.");
        var presets = CalDavSync.Presets;
        var preset = Theme.Combo(presets.Select(x => x.name), 150);
        int pi = Array.FindIndex(presets, x => x.name == St.DavPreset);
        preset.SelectedIndex = pi >= 0 ? pi : 0;
        var server = Theme.Input(St.DavServer, 300); server.Height = Theme.S(28); server.PlaceholderText = "CalDAV 서버 주소";
        var user = Theme.Input(St.DavUser, 200); user.Height = Theme.S(28); user.PlaceholderText = "네이버 아이디";
        var pass = Theme.Input("", 200); pass.Height = Theme.S(28); pass.UseSystemPasswordChar = true;
        pass.PlaceholderText = St.DavPassProtected.Length > 0 ? "(저장됨 · 바꿀 때만 입력)" : "앱 비밀번호";
        var help = Theme.Lbl("", Theme.Small, Theme.Sub);
        var cal = Theme.Combo(new[] { St.DavCalName.Length > 0 ? St.DavCalName : "('연결하고 달력 찾기'를 누르세요)" }, 300);
        cal.SelectedIndex = 0;
        var cals = new List<(string name, string url)>();
        if (St.DavCalUrl.Length > 0) cals.Add((St.DavCalName, St.DavCalUrl));
        var status = Theme.Lbl("", Theme.Base, Theme.Sub);
        void ShowHelp() { help.Text = "· " + presets[Math.Max(0, preset.SelectedIndex)].help; Relayout(); }
        preset.SelectedIndexChanged += (_, _) =>
        {
            var x = presets[Math.Max(0, preset.SelectedIndex)];
            if (x.server.Length > 0) server.Text = x.server;
            St.DavPreset = x.name; H.Save();
            ShowHelp();
        };
        void Show()
        {
            status.Text = !St.DavOn ? "꺼져 있습니다."
                : $"맞추는 달력: {St.DavCalName} ({Mask(St.DavUser)})\n마지막으로 맞춤: {(St.DavLast == default ? "-" : St.DavLast.ToString("M'/'d HH:mm:ss"))} · {St.DavResult}";
            status.ForeColor = !St.DavOn ? Theme.Sub : St.DavResult.StartsWith("실패") ? Theme.Bad : St.DavResult.Contains("⚠") ? Theme.Warn : Theme.Good;
            Relayout();
        }
        void Keep()
        {
            St.DavServer = server.Text.Trim(); St.DavUser = user.Text.Trim();
            if (pass.Text.Length > 0) { St.DavPassProtected = Secret.Protect(pass.Text); pass.Text = ""; pass.PlaceholderText = "(저장됨 · 바꿀 때만 입력)"; }
            H.Save();
        }
        async void Find()
        {
            Keep();
            if (St.DavServer.Length == 0 || St.DavUser.Length == 0 || St.DavPassProtected.Length == 0)
            { status.Text = "서버 주소·아이디·앱 비밀번호를 모두 넣어 주세요."; status.ForeColor = Theme.Warn; Relayout(); return; }
            status.Text = "연결하는 중…"; status.ForeColor = Theme.Accent; Relayout();
            try
            {
                var (list, okUser) = await CalDavSync.DiscoverAsync(St.DavServer, St.DavUser, Secret.Unprotect(St.DavPassProtected) ?? "");
                if (okUser != St.DavUser) { St.DavUser = okUser; user.Text = okUser; H.Save(); }
                cals.Clear(); cals.AddRange(list);
                cal.Items.Clear();
                foreach (var x in list) cal.Items.Add(x.name);
                int cur = list.FindIndex(x => x.url == St.DavCalUrl);
                cal.SelectedIndex = cur >= 0 ? cur : 0;
                status.Text = $"연결됐습니다. 달력 {list.Count}개를 찾았습니다. 맞출 달력을 고르고 '이 달력으로 맞추기'를 누르세요."; status.ForeColor = Theme.Good;
            }
            catch (Exception ex) { status.Text = "연결하지 못했습니다: " + ex.Message; status.ForeColor = Theme.Bad; }
            Relayout();
        }
        async void Use()
        {
            Keep();
            if (cals.Count == 0 || cal.SelectedIndex < 0 || cal.SelectedIndex >= cals.Count) { Find(); return; }
            var pick = cals[cal.SelectedIndex];
            if (pick.url != St.DavCalUrl) H.CalDav.ResetState(pick.url);
            St.DavCalUrl = pick.url; St.DavCalName = pick.name; St.DavOn = true; H.Save();
            H.CalDav.Start();
            status.Text = "맞추는 중… (처음에는 일정이 많으면 조금 걸립니다)"; status.ForeColor = Theme.Accent; Relayout();
            var r = await H.CalDav.SyncAsync();
            Show();
            if (!r.StartsWith("실패"))
                DarkDialog.Info(Owner, "네이버 캘린더로 맞추기", $"{r}\n\n다른 PC 에서도 PC Care → 일정·메모 → '방법 1: 네이버 캘린더'에서 같은 아이디로 연결하고 같은 달력('{pick.name}')을 고르세요.\n" +
                    (!string.IsNullOrEmpty(St.PlanSyncFolder) ? "\n지금 '방법 2: 클라우드 폴더'도 켜져 있습니다. 같이 써도 되지만, 하나만 쓰려면 아래에서 '맞추기 끄기'를 누르세요." : ""));
        }
        var useMail = Theme.Btn("메일 알림의 네이버 계정 쓰기", (_, _) =>
        {
            if (St.MailUser.Length == 0 || St.MailPassProtected.Length == 0) { status.Text = "메일 알림 칸에 저장된 계정이 없습니다."; status.ForeColor = Theme.Warn; Relayout(); return; }
            user.Text = St.MailUser.Split('@')[0]; St.DavPassProtected = St.MailPassProtected; pass.Text = ""; pass.PlaceholderText = "(메일 알림의 앱 비밀번호를 씀)";
            preset.SelectedIndex = 0; Keep();
            status.Text = "메일 알림에 저장된 아이디·앱 비밀번호를 넣었습니다. '연결하고 달력 찾기'를 누르세요."; status.ForeColor = Theme.Good; Relayout();
        }, false, "");
        useMail.Tip = "메일 알림에 네이버 아이디와 앱 비밀번호를 이미 넣었으면 그대로 씁니다 (같은 앱 비밀번호로 캘린더도 됩니다)";
        c.Add(Theme.Row(Theme.Caption("서버", 70), preset, server));
        c.Add(Theme.Row(Theme.Caption("계정", 70), user, pass, useMail));
        c.Add(help);
        c.Add(Theme.Row(
            Theme.Btn("앱 비밀번호 만들러 가기", (_, _) => Shell.Open(CalDavSync.AppPasswordUrl(server.Text)), false, ""),
            Theme.Btn("연결하고 달력 찾기", (_, _) => Find(), false, "")));
        c.Add(Theme.Row(Theme.Caption("달력", 70), cal,
            Theme.Btn("이 달력으로 맞추기", (_, _) => Use(), true, "")));
        c.Add(Theme.Row(
            Theme.Btn("지금 맞추기", async (_, _) => { if (!H.CalDav.Enabled) { Use(); return; } status.Text = "맞추는 중…"; Relayout(); await H.CalDav.SyncAsync(); Show(); }, false, ""),
            Theme.Btn("연결 기록 보기", (_, _) =>
            {
                List<string> lines; lock (CalDavSync.LastLog) lines = CalDavSync.LastLog.ToList();
                var log = lines.Count == 0 ? "아직 기록이 없습니다. '연결하고 달력 찾기'를 먼저 눌러 주세요." : string.Join("\n", lines);
                using var d = new DarkDialog("네이버 캘린더 연결 기록 (비밀번호는 기록하지 않음)", 680);
                var tb = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = log.Replace("\n", "\r\n"), Height = Theme.S(320), BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = Theme.Mono };
                d.Controls[0].Controls.Add(tb);
                d.Controls[0].Controls.Add(Theme.Row(Theme.Btn("복사", (_, _) => { try { Clipboard.SetText(tb.Text); } catch { } }, false, "")));
                d.ShowDialog(Owner);
            }, false, ""),
            Theme.Btn("맞추기 끄기", (_, _) =>
            {
                if (!St.DavOn) return;
                if (!DarkDialog.Confirm(Owner, "네이버 캘린더 맞추기 끄기", "이 PC 는 더 이상 네이버 캘린더와 일정을 맞추지 않습니다. 이 PC 의 일정과 네이버 캘린더의 일정은 둘 다 그대로 남습니다.")) return;
                H.CalDav.TurnOff(); Show();
            }, false, "")));
        c.Add(status);
        c.Add(Theme.Note("맞추는 것: 직접 쓴 일정(지난 6개월부터 앞으로 전부)·메모·완료·중요도·분류·알람. 끝낸 일정은 네이버 캘린더에서 제목 앞에 ✔ 가 붙습니다. 네이버 앱에서 만든 반복 일정(매주 회의 등)은 PC Care 에 읽기 전용으로 보입니다. 고치면 몇 초 안에, 그 밖에는 5분마다 맞춥니다.\n" +
            "디데이는 네이버 캘린더에 넣을 칸이 없어 이 방법으로는 맞추지 않습니다 (디데이도 맞추려면 방법 2를 같이 쓰세요). 같은 네이버 캘린더를 '다른 달력 가져오기(iCal)'로도 넣어 두었으면 같은 일정이 두 번 보이니 그쪽은 지우세요."));
        H.CalDav.Changed += OnSync;
        Disposed += (_, _) => H.CalDav.Changed -= OnSync;
        void OnSync() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Show)); }
        ShowHelp();
        Show();
        return c;
    }

    CalSub SelSub() => _subList.SelectedItems.Count > 0 ? _subList.SelectedItems[0].Tag as CalSub : null;

    async void AddSub()
    {
        var url = _subUrl.Text.Trim();
        if (!Regex.IsMatch(url, "^(https?|webcal)://", RegexOptions.IgnoreCase)) { _subRes.Text = "https:// 나 webcal:// 로 시작하는 iCal 주소를 넣어 주세요."; _subRes.ForeColor = Theme.Warn; Relayout(); return; }
        var name = _subName.Text.Trim();
        if (name.Length == 0) name = url.Contains("google.com") ? "구글 캘린더" : url.Contains("outlook") ? "아웃룩" : url.Contains("icloud") ? "애플 캘린더" : url.Contains("naver") ? "네이버 캘린더" : "가져온 달력";
        var s = new CalSub { Name = name, UrlProtected = Secret.Protect(url), AlarmBefore = SubAlarms[Math.Max(0, _subAlarm.SelectedIndex)] };
        H.Planner.Data.Subs.Add(s);
        _subUrl.Text = ""; _subName.Text = "";
        _subRes.Text = "받아오는 중…"; _subRes.ForeColor = Theme.Accent; Relayout();
        var r = await H.CalSync.SyncAsync(s);
        _subRes.Text = $"'{name}' 추가: {r}";
        _subRes.ForeColor = r.StartsWith("실패") ? Theme.Warn : Theme.Good;
        FillSubs(); Relayout();
    }

    void ImportFile()
    {
        using var d = new OpenFileDialog { Filter = "iCal 일정 (*.ics)|*.ics|모든 파일|*.*", Title = "가져올 .ics 파일" };
        if (d.ShowDialog(Owner) != DialogResult.OK) return;
        try { int n = H.CalSync.ImportFile(d.FileName); _subRes.Text = $"{n}개 일정을 가져왔습니다 (내 일정으로 들어감)."; _subRes.ForeColor = Theme.Good; }
        catch (Exception ex) { _subRes.Text = "가져오지 못했습니다: " + ex.Message; _subRes.ForeColor = Theme.Bad; }
        Relayout();
    }

    void FillSubs()
    {
        var keep = SelSub()?.Id;
        _subList.BeginUpdate(); _subList.Items.Clear();
        foreach (var s in H.Planner.Data.Subs)
        {
            var u = CalendarSync.Url(s);
            var shortUrl = u.Length > 45 ? u[..30] + "…" + u[^12..] : u;
            var it = new ListViewItem(new[] { s.Name, shortUrl, s.Count.ToString(), s.LastSync?.ToString("M'/'d HH:mm") ?? "-", s.LastResult, s.Enabled ? "✔" : "" })
            { Tag = s, ForeColor = s.Enabled ? Theme.Text : Theme.Sub };
            if (s.LastResult.StartsWith("실패")) it.SubItems[4].ForeColor = Theme.Warn;
            if (s.Id == keep) it.Selected = true;
            _subList.Items.Add(it);
        }
        _subList.EndUpdate();
    }

    DDay Sel() => _ddList.SelectedItems.Count > 0 ? _ddList.SelectedItems[0].Tag as DDay : null;

    void AddDDay()
    {
        var name = _ddName.Text.Trim();
        if (name.Length == 0) { _ddName.Focus(); return; }
        H.Planner.AddDDay(new DDay { Title = name, Date = _ddDate.Value.Date, Kind = Kinds[Math.Max(0, _ddKind.SelectedIndex)] });
        _ddName.Text = "";
    }

    void FillDDays()
    {
        var keep = Sel()?.Id;
        _ddList.BeginUpdate(); _ddList.Items.Clear();
        foreach (var d in H.Planner.Data.DDays.OrderBy(x => Math.Abs((x.Next - DateTime.Today).Days)))
        {
            var kind = d.Kind switch { "since" => "지난 날 세기", "yearly" => "매년", _ => "남은 날" };
            var it = new ListViewItem(new[] { d.Badge, d.Title, d.Date.ToString("yyyy-MM-dd"), kind, d.Info, d.Pinned ? "✔" : "" })
            { Tag = d, ForeColor = d.Pinned ? Theme.Text : Theme.Sub };
            it.SubItems[0].ForeColor = PlannerDashboard.DDayColor;
            if (d.Id == keep) it.Selected = true;
            _ddList.Items.Add(it);
        }
        _ddList.EndUpdate();
    }

    Toggle _nextShow;
    public override void OnShow() { if (_nextShow != null) _nextShow.Checked = St.PlanNextShow; _board.Calendar.Invalidate(); _board.Dash.Invalidate(); FillDDays(); }
}
