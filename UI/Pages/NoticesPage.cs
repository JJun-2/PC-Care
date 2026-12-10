using PcCare.Core;

namespace PcCare.UI.Pages;

/// <summary>알림 모아보기: 오른쪽 아래에 뜨는 알림을 종류별로 켜고 끄기 + 지난 알림 한곳에서 보기</summary>
public sealed class NoticesPage : Page
{
    readonly DarkList _list = new(("때", 130), ("종류", 130), ("제목", 200), ("내용", 420), ("띄움", 70)) { Height = Theme.S(330), MultiSelect = false };
    readonly Label _detail = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly Label _sum = Theme.Lbl("", Theme.Bold);
    readonly ComboBox _filter;
    readonly Toggle _showOff = new("꺼 둬서 안 띄운 알림도 보기", true);
    readonly Toggle _allOff;
    readonly List<(string id, Toggle t, Label count)> _kinds = new();

    public NoticesPage(AppHost h) : base(h, "알림 모아보기",
        "PC Care 가 화면 오른쪽 아래에 띄우는 알림을 종류별로 켜고 끄고, 지난 알림을 한곳에서 봅니다. 꺼 둔 종류도 여기에는 기록이 남습니다 (최근 60일, 500개).")
    {
        // ① 켜고 끄기
        var onoff = new Card("알림 켜고 끄기", "끄면 그 종류는 오른쪽 아래에 띄우지 않고 아래 '지난 알림'에만 남깁니다.");
        _allOff = new Toggle("모든 알림 끄기 (기록은 계속 남음)", St.NotifyAllOff);
        _allOff.CheckedChanged += (_, _) => { St.NotifyAllOff = _allOff.Checked; H.Save(); ShowKinds(); };
        Help.Attach(_allOff, "켜면 아래 종류 설정과 상관없이 오른쪽 아래 알림을 하나도 띄우지 않습니다. 발표·회의 중에 잠깐 쓰기 좋습니다.");
        onoff.Add(_allOff);
        foreach (var (id, name, desc) in NotifyCenter.Kinds)
        {
            var t = new Toggle(name, !(St.NotifyOff?.Contains(id) ?? false)); // 종류별 설정 (모두 끄기와 따로 기억)
            var kid = id;
            t.CheckedChanged += (_, _) => { H.Notices.SetAllowed(kid, t.Checked); ShowKinds(); };
            Help.Attach(t, desc);
            var cnt = Theme.Caption("", 150);
            onoff.Add(Theme.Row(t, cnt));
            onoff.Add(Theme.Note(desc));
            _kinds.Add((id, t, cnt));
        }
        onoff.Add(Theme.Row(
            Theme.Btn("모두 켜기", (_, _) => { foreach (var k in _kinds) k.t.Checked = true; }, false, ""),
            Theme.Btn("경고만 켜기", (_, _) =>
            {
                // PC 건강 경고·일정 알람·업데이트만 남기고 끄기
                foreach (var k in _kinds) k.t.Checked = k.id is "alarm" or "health" or "update" or "backup";
            }, false, "")));
        Add(onoff);

        // ② 지난 알림
        var hist = new Card("지난 알림", "줄을 두 번 누르면 그 알림과 관련된 화면으로 갑니다.");
        _filter = Theme.Combo(new[] { "모든 종류" }.Concat(NotifyCenter.Kinds.Select(k => k.name)), 200);
        _filter.SelectedIndex = 0;
        _filter.SelectedIndexChanged += (_, _) => Fill();
        _showOff.CheckedChanged += (_, _) => Fill();
        hist.Add(Theme.Row(_filter, _showOff,
            Theme.Btn("새로 고침", (_, _) => Fill(), false, ""),
            Theme.Btn("모두 지우기", (_, _) => { if (DarkDialog.Confirm(Owner, "알림 기록", "지난 알림 기록을 모두 지울까요?")) { H.Notices.Clear(); Fill(); } }, false, "")));
        hist.Add(_sum);
        _list.SaveKey = "notices.list";
        hist.Add(_list);
        hist.Add(_detail);
        hist.Add(Theme.Row(Theme.Btn("칸 너비 원래대로", (_, _) => _list.ResetWidths(), false, "")));
        _list.SelectedIndexChanged += (_, _) =>
        {
            _detail.Text = _list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is NotifyEntry e
                ? $"{e.At:yyyy-MM-dd HH:mm:ss} · {NotifyCenter.NameOf(e.Kind)}{(e.Shown ? "" : " · 띄우지 않음")}\n{e.Title}\n{e.Msg}" : "";
            Relayout();
        };
        _list.DoubleClick += (_, _) =>
        {
            if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is NotifyEntry e && !string.IsNullOrEmpty(e.Page)) H.Navigate(e.Page);
        };
        Add(hist);

        H.Notices.Changed += OnChanged;
        Disposed += (_, _) => H.Notices.Changed -= OnChanged;
        ShowKinds(); Fill();
    }

    void OnChanged() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => { Fill(); ShowKinds(); })); }

    public override void OnShow() { H.Notices.MarkRead(); ShowKinds(); Fill(); }

    void ShowKinds()
    {
        var since = DateTime.Now.AddDays(-30);
        foreach (var (id, t, cnt) in _kinds)
        {
            int n = H.Notices.CountSince(id, since);
            cnt.Text = (St.NotifyAllOff ? "모두 끔 · " : "") + (n > 0 ? $"최근 30일 {n}개" : "최근 30일 없음");
            t.Enabled = !St.NotifyAllOff;
        }
        Relayout();
    }

    void Fill()
    {
        var kind = _filter.SelectedIndex <= 0 ? null : NotifyCenter.Kinds[_filter.SelectedIndex - 1].id;
        var items = H.Notices.Items.Where(e => (kind == null || e.Kind == kind) && (_showOff.Checked || e.Shown)).ToList();
        int off = items.Count(e => !e.Shown);
        _sum.Text = items.Count == 0 ? "알림이 없습니다." : $"알림 {items.Count}개" + (off > 0 ? $" (그중 띄우지 않은 것 {off}개)" : "") + $" · 가장 최근 {items[0].At:M'/'d HH:mm}";
        _list.BeginUpdate(); _list.Items.Clear();
        foreach (var e in items.Take(500))
        {
            var it = new ListViewItem(new[] { e.At.ToString("M'/'d HH:mm"), NotifyCenter.NameOf(e.Kind), e.Title, e.Msg.Replace("\r", "").Replace("\n", " · "), e.Shown ? "띄움" : "안 띄움" })
            { Tag = e, UseItemStyleForSubItems = false };
            foreach (ListViewItem.ListViewSubItem si in it.SubItems) si.ForeColor = e.Shown ? Theme.Text : Theme.Sub;
            if (e.Warn) it.SubItems[2].ForeColor = Theme.Warn;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
        Relayout();
    }
}
