using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>Windows 설정 점검·정정 + 내 설정 유지(잠금)</summary>
public sealed class TweaksPage : Page
{
    readonly DarkList _list = new(("분류", 70), ("항목", 260), ("상태", 130), ("설명", 400)) { Height = Theme.S(440) };
    readonly Label _result;
    readonly Label _desc = Theme.Lbl("", Theme.Small, Theme.Sub);

    public TweaksPage(AppHost h) : base(h, "설정 점검",
        "성능·게임·광고 관련 Windows 설정을 점검하고 고칩니다. 바꾼 설정은 언제든 원래대로 되돌릴 수 있습니다.")
    {
        Add(AdminHint("게임 우선순위·네트워크 설정"));
        var info = new Card();
        info.Add(Theme.Lbl("🔒 내 설정 유지", Theme.Bold));
        info.Add(Theme.Note("잠근 항목은 원클릭 최적화·자동 관리·사양 맞춤 어디에서도 바꾸지 않습니다.\n" +
                            "PC Care 가 바꾼 설정을 사용자가 직접 다시 바꾸면, 그 항목은 자동으로 잠깁니다 (광고 차단을 '계속 차단'으로 고른 광고 항목은 제외)."));
        Add(info);

        var c = new Card();
        c.Add(_list);
        c.Add(_desc);
        _result = Result();
        _list.SelectedIndexChanged += (_, _) =>
        {
            var t = Selected().FirstOrDefault();
            _desc.Text = t == null ? "" : $"{t.Title}: {t.Desc}" + (t.Admin ? " (관리자 필요)" : "") + (t.NeedsRestart ? " (재시작 후 적용)" : "");
            Relayout();
        };
        var apply = Theme.Btn("선택 적용", null, true, "");
        apply.Click += (_, _) => Run(apply, () => Task.FromResult(Do(t => H.Tweaks.Apply(t, force: true), "적용")), _result);
        var undo = Theme.Btn("원래대로", null, false, "");
        undo.Click += (_, _) => Run(undo, () => Task.FromResult(Do(H.Tweaks.Undo, "되돌림")), _result);
        var lockB = Theme.Btn("잠금 (내 설정 유지)", null, false, "");
        lockB.Click += (_, _) => Run(lockB, () => Task.FromResult(Do(t => { H.Tweaks.Lock(t, true); return true; }, "잠금")), _result);
        var unlock = Theme.Btn("잠금 해제", null, false, "");
        unlock.Click += (_, _) => Run(unlock, () => Task.FromResult(Do(t => { H.Tweaks.Lock(t, false); return true; }, "잠금 해제")), _result);
        c.Add(Theme.Row(apply, undo, lockB, unlock));

        var rec = Theme.Btn("권장 설정 모두 적용", null, false, "");
        rec.Click += (_, _) => Run(rec, () => Task.Run(() => { int n = H.Tweaks.ApplyRecommended(); BeginInvoke(new Action(Load)); return $"{n}개 적용 (잠근 항목 제외)"; }), _result);
        var all = Theme.Btn("PC Care 가 바꾼 것 전부 원래대로", null, false, "");
        all.Click += (_, _) =>
        {
            if (!DarkDialog.Confirm(Owner, "모두 원래대로", "PC Care 가 바꾼 Windows 설정을 모두 바꾸기 전 값으로 되돌릴까요?")) return;
            Run(all, () => Task.Run(() => { int n = H.Tweaks.UndoAll(); BeginInvoke(new Action(Load)); return $"{n}개를 원래대로 되돌렸습니다"; }), _result);
        };
        c.Add(Theme.Row(rec, all));
        c.Add(_result);
        Add(c);
    }

    List<Tweak> Selected() => _list.SelectedItems.Cast<ListViewItem>().Select(i => (Tweak)i.Tag).ToList();

    string Do(Func<Tweak, bool> f, string verb)
    {
        var sel = Selected();
        if (sel.Count == 0) return "항목을 먼저 선택하세요";
        int ok = 0;
        foreach (var t in sel) if (f(t)) ok++;
        H.Save();
        Load();
        var needAdmin = sel.Count(t => t.Admin && !SysInfo.IsAdmin);
        return $"{ok}개 {verb}" + (needAdmin > 0 ? $" · {needAdmin}개는 관리자 권한 필요" : "");
    }

    void Load()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var t in H.Tweaks.All)
        {
            var state = H.Tweaks.State(t);
            bool applied = H.Tweaks.IsApplied(t);
            string text = state switch
            {
                TweakState.Locked => applied ? "🔒 잠금 · 적용됨" : "🔒 잠금 · 내 설정",
                TweakState.Applied => H.S.TweakRecords.ContainsKey(t.Id) ? "✔ 적용됨" : "✔ 이미 좋음",
                _ => t.Recommended ? "권장 · 꺼짐" : "꺼짐 (선택)"
            };
            var it = new ListViewItem(new[] { t.Category, t.Title, text, t.Desc }) { Tag = t, ToolTipText = t.Desc + (t.Admin ? " (관리자 필요)" : "") };
            it.SubItems[2].ForeColor = state == TweakState.Locked ? Theme.Accent : applied ? Theme.Good : t.Recommended ? Theme.Warn : Theme.Sub;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
    }

    public override void OnShow() => Load();
}
