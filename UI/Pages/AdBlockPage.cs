using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>광고 차단</summary>
public sealed class AdBlockPage : Page
{
    readonly DarkList _rules = new(("프로그램", 170), ("창 종류", 170), ("동작", 110), ("숨긴 횟수", 90), ("등록일", 110)) { Height = Theme.S(240) };
    readonly DarkList _win = new(("Windows 광고 항목", 300), ("상태", 120)) { Height = Theme.S(250) };
    readonly Label _result;
    readonly Label _pickRes = Theme.Lbl("", Theme.Base, Theme.Sub);

    public AdBlockPage(AppHost h) : base(h, "광고 차단",
        "Windows 의 추천·광고를 끄고, 다른 프로그램이 띄우는 광고 팝업을 숨깁니다. 처음 보는 광고 창은 한 번만 물어보고, 고른 대로 계속 적용합니다.")
    {
        var choice = new Card("광고 처리 방식", null);
        var rBlock = Radio("계속 차단", St.AdChoice == "block");
        var rAsk = Radio("다음에 다시 묻기", St.AdChoice == "ask");
        var rAllow = Radio("보이게 두기", St.AdChoice == "allow");
        void Changed(object s, EventArgs e)
        {
            if (s is RadioButton r && !r.Checked) return;
            St.AdChoice = rBlock.Checked ? "block" : rAllow.Checked ? "allow" : "ask";
            H.Save();
            if (St.AdChoice == "allow") H.AdGuard.Stop(); else if (St.AdPopupGuard) H.AdGuard.Start();
            if (St.AdChoice == "block") { H.Tweaks.ApplyAds(); LoadWin(); }
            H.RaiseStatus();
        }
        rBlock.CheckedChanged += Changed; rAsk.CheckedChanged += Changed; rAllow.CheckedChanged += Changed;
        var radios = new FlowLayoutPanel { BackColor = Color.Transparent };
        radios.Controls.AddRange(new Control[] { rBlock, rAsk, rAllow });
        foreach (Control r in radios.Controls) r.Margin = new Padding(0, 0, Theme.S(20), 0);
        choice.Add(radios);
        var guard = new Toggle("광고 팝업 창 감시 (처음 보는 광고 창은 계속 숨길지 물어봄)", St.AdPopupGuard);
        guard.CheckedChanged += (_, _) =>
        {
            St.AdPopupGuard = guard.Checked; H.Save();
            if (guard.Checked && St.AdChoice != "allow") H.AdGuard.Start(); else H.AdGuard.Stop();
            H.RaiseStatus();
        };
        choice.Add(guard);
        choice.Add(Theme.Note("단축키 Ctrl + Alt + B : 지금 앞에 떠 있는 광고 창을 바로 등록하고 숨깁니다."));
        Add(choice);

        // 광고 위에서 Ctrl + 오른쪽 클릭
        var pick = new Card("광고 칸 직접 숨기기 (Ctrl + Alt + A → 광고 클릭)",
            "카카오톡 아래 광고처럼 프로그램 창 안에 있는 광고 칸: Ctrl + Alt + A 를 누르고 15초 안에 광고를 클릭 → 숨길 칸 고르기(빨간 테두리) → '계속 숨기기' 또는 '이번만'. 빈자리는 옆 칸을 늘려 메웁니다.");
        var pickOn = new Toggle("Ctrl + Alt + A 로 광고 칸 고르기", St.AdPickOn);
        pickOn.CheckedChanged += (_, _) => { St.AdPickOn = pickOn.Checked; H.Save(); if (pickOn.Checked) H.AdPick.Start(); else H.AdPick.Stop(); };
        Help.Attach(pickOn, "단축키를 누른 뒤 15초 동안만 마우스를 봅니다. 평소에는 마우스를 전혀 보지 않아 게임에 영향이 없습니다.");
        pick.Add(pickOn);
        var always = new Toggle("광고 위에서 Ctrl + 오른쪽 클릭도 늘 받기 (게임에는 좋지 않음)", St.AdPickAlways);
        always.CheckedChanged += (_, _) => { St.AdPickAlways = always.Checked; H.Save(); H.AdPick.Stop(); H.AdPick.Start(); };
        Help.Attach(always, "켜면 PC 의 모든 마우스 움직임이 PC Care 를 거쳐 갑니다 (Ctrl+오른쪽 클릭을 알아채려고). 게임으로 알아챈 동안은 꺼지지만, 게임으로 못 알아채면 마우스 반응이 늦어질 수 있어 기본은 꺼 둡니다.");
        pick.Add(always);
        pick.Add(Theme.Note("유튜브·인터넷 사이트 광고는 브라우저 화면 안에 그려져서 PC Care 가 한 칸만 골라 숨길 수 없습니다. 아래 광고 차단 확장을 깔면 광고에 오른쪽 클릭 → '이 요소 차단(광고 차단)'으로 같은 일을 하고, 유튜브 광고도 막아 줍니다."));
        var ext = new FlowLayoutPanel { AutoSize = true, BackColor = Color.Transparent, MaximumSize = new Size(Theme.S(900), 0) };
        foreach (var (name, url) in AdPickMenu.Extensions)
        {
            var u = url;
            var b = Theme.Btn(name.Split(':')[0], (_, _) => Shell.Open(u), false, "\uE774");
            b.Tip = name;
            b.Margin = new Padding(0, 0, Theme.S(8), Theme.S(6));
            ext.Controls.Add(b);
        }
        pick.Add(ext);
        pick.Add(Theme.Row(
            Theme.Btn("숨긴 칸 모두 다시 보이기", (_, _) => { int n = H.AdPick.RestoreAll(); _pickRes.Text = $"숨긴 칸 {n}개를 다시 보이게 했습니다 (계속 숨김 규칙은 아래 목록에서 지우세요)."; Relayout(); }, false, ""),
            Theme.Btn("규칙 지금 다시 적용", (_, _) => { int n = H.AdPick.ApplyRules(); _pickRes.Text = n > 0 ? $"광고 칸 {n}개를 숨겼습니다." : "지금 숨길 광고 칸이 없습니다 (이미 숨겼거나 그 프로그램이 꺼져 있음)."; Relayout(); }, false, "")));
        pick.Add(_pickRes);
        Add(pick);

        var wc = new Card("Windows 광고·추천", "Windows 업데이트가 다시 켜면 6시간 안에 자동으로 다시 끕니다 ('계속 차단'일 때).");
        wc.Add(_win);
        _result = Result();
        var off = Theme.Btn("모두 끄기", null, true, "");
        off.Click += (_, _) => Run(off, () => Task.Run(() => { int n = H.Tweaks.ApplyAds(); BeginInvoke(new Action(LoadWin)); return $"{n}개 광고 설정을 껐습니다"; }), _result);
        var on = Theme.Btn("원래대로", null, false, "");
        on.Click += (_, _) => Run(on, () => Task.Run(() =>
        {
            int n = H.Tweaks.Ads.Count(t => H.Tweaks.Undo(t));
            H.Save();
            BeginInvoke(new Action(LoadWin));
            return $"{n}개를 원래대로 되돌렸습니다";
        }), _result);
        wc.Add(Theme.Row(off, on));
        wc.Add(_result);
        Add(wc);

        var rc = new Card("광고 팝업 규칙", "'계속 숨김' 규칙에 해당하는 창은 뜨자마자 숨깁니다. '광고 아님'으로 정한 프로그램은 그 프로그램의 어떤 창이 떠도 다시 묻지 않습니다.");
        rc.Add(_rules);
        rc.Add(Theme.Row(
            Theme.Btn("선택 삭제", (_, _) =>
            {
                foreach (ListViewItem it in _rules.SelectedItems) St.AdRules.Remove((AdRule)it.Tag);
                H.Save(); LoadRules();
                H.AdPick.RestoreAll(); H.AdPick.ApplyRules(); // 지운 칸은 다시 보이고, 남은 규칙은 다시 적용
            }, false, ""),
            Theme.Btn("숨김 ↔ 광고 아님 바꾸기", (_, _) =>
            {
                foreach (ListViewItem it in _rules.SelectedItems) { var r = (AdRule)it.Tag; if (r.Action == "hidechild") continue; r.Action = r.Action == "block" ? "allow" : "block"; }
                H.Save(); LoadRules();
            }, false, ""),
            Theme.Btn("새로 고침", (_, _) => LoadRules(), false, "")));
        Add(rc);
    }

    static RadioButton Radio(string text, bool on) => new()
    {
        Text = text, Checked = on, ForeColor = Theme.Text, Font = Theme.Base, AutoSize = true, BackColor = Color.Transparent
    };

    void LoadWin()
    {
        _win.BeginUpdate(); _win.Items.Clear();
        foreach (var t in H.Tweaks.Ads)
        {
            var st = H.Tweaks.State(t);
            var it = new ListViewItem(new[] { t.Title, st == TweakState.Locked ? "🔒 잠금" : st == TweakState.Applied ? "✔ 꺼짐 (차단)" : "켜짐 (광고 보임)" });
            it.SubItems[1].ForeColor = st == TweakState.Applied ? Theme.Good : st == TweakState.Locked ? Theme.Accent : Theme.Warn;
            _win.Items.Add(it);
        }
        _win.EndUpdate();
    }

    void LoadRules()
    {
        _rules.BeginUpdate(); _rules.Items.Clear();
        foreach (var r in St.AdRules)
        {
            var kind = r.Action == "hidechild" ? $"창 안 광고 칸 {r.W}×{r.H}" : string.IsNullOrEmpty(r.WindowClass) ? "(이 프로그램의 모든 창)" : r.WindowClass;
            var act = r.Action switch { "block" => "계속 숨김", "hidechild" => "칸 계속 숨김", _ => "광고 아님" };
            var it = new ListViewItem(new[] { r.Process, kind, act, r.HitCount.ToString(), r.Added.ToString("yyyy-MM-dd") }) { Tag = r };
            it.SubItems[2].ForeColor = r.Action == "allow" ? Theme.Sub : Theme.Good;
            _rules.Items.Add(it);
        }
        _rules.EndUpdate();
    }

    public override void OnShow() { LoadWin(); LoadRules(); }
}
