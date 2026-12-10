using System.Diagnostics;
using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI.Pages;

/// <summary>작업 모드: 영상 편집·3D·코딩처럼 CPU·메모리를 많이 쓰는 작업을 할 때 PC 를 그 작업에 맞춤</summary>
public sealed class WorkPage : Page
{
    readonly Label _status = Theme.Lbl("", Theme.Big);
    readonly Label _self = Theme.Lbl("", Theme.Base, Theme.Sub);
    readonly FlatBtn _toggle;
    readonly DarkList _apps = new(("작업 프로그램 (실행되면 작업 모드)", 360)) { Height = Theme.S(200) };
    TimeSpan _selfCpu; DateTime _selfAt;

    public WorkPage(AppHost h) : base(h, "작업 모드",
        "영상 편집·3D·사진·코딩 빌드처럼 CPU·메모리를 많이 쓰는 작업을 할 때: PC Care 는 조용해지고, 지금 쓰는 작업 프로그램에 CPU 를 먼저 줍니다. 작업이 끝나면 모두 원래대로 돌아갑니다. (게임은 '게임 부스트'가 맡습니다)")
    {
        var top = new Card();
        top.Add(_status);
        _toggle = Theme.Btn("지금 켜기", (_, _) => { var r = H.Work.Toggle(); ShowData(); H.Notify("작업 모드", r); }, true, "");
        top.Add(Theme.Row(_toggle));
        top.Add(_self);
        Add(top);

        var opt = new Card("작업 모드일 때", null);
        Toggle T(string text, bool v, Action<bool> set, string tip)
        {
            var t = new Toggle(text, v);
            t.CheckedChanged += (_, _) => { set(t.Checked); H.Save(); ShowData(); };
            Help.Attach(t, tip);
            opt.Add(t);
            return t;
        }
        T("자동으로 켜기 (아래 작업 프로그램이 실행되거나, CPU·메모리가 30초 넘게 85% 이상)", St.WorkAutoDetect, v => St.WorkAutoDetect = v,
            "작업 프로그램이 꺼지고 CPU·메모리가 1분 넘게 내려가면 자동으로 꺼집니다.");
        T("맨 앞에서 쓰는 프로그램 우선순위를 '보통보다 높음'으로", St.WorkBoostForeground, v => St.WorkBoostForeground = v,
            "다른 창으로 바꾸면 그 프로그램으로 옮겨 갑니다. 끝나면 원래대로.");
        T("백그라운드 프로그램(클라우드 동기화·업데이트 등) 우선순위 낮추기", St.WorkLowerBackground, v => St.WorkLowerBackground = v,
            "'게임 부스트' 화면의 '게임 중 우선순위를 낮출 프로그램' 목록을 같이 씁니다.");
        T("전원을 고성능으로 (충전기 연결 중일 때만, 끝나면 원래대로)", St.WorkPowerPlan, v => St.WorkPowerPlan = v,
            "CPU 가 최고 속도를 더 오래 유지합니다. 노트북 배터리로 쓸 때는 바꾸지 않습니다.");
        T("켜지면 알림", St.WorkNotify, v => St.WorkNotify = v, "작업 모드가 자동으로 켜질 때 알려 줍니다.");
        opt.Add(Theme.Note("작업 모드 동안 PC Care 는 효율 모드·낮은 우선순위로 돌고, 정해진 시간 메모리 정리·주간 정리·예약 백업·날씨·동기화·업데이트 확인·디스크 검사를 쉽니다. " +
                           "메모리가 넘칠 때(설정한 % 이상)만, 지금 일하지 않는 프로그램만 가볍게 정리합니다 (작업 중인 프로그램의 메모리는 건드리지 않음)."));
        Add(opt);

        var lc = new Card("작업 프로그램", "여기 있는 프로그램이 실행되면 작업 모드가 켜집니다. 자주 쓰는 프로그램(프리미어·포토샵·블렌더·비주얼 스튜디오 등)이 미리 들어 있습니다.");
        lc.Add(_apps);
        lc.Add(Theme.Row(
            Theme.Btn("exe 선택", (_, _) =>
            {
                using var od = new OpenFileDialog { Filter = "실행 파일|*.exe" };
                if (od.ShowDialog(Owner) == DialogResult.OK) { var n = Path.GetFileNameWithoutExtension(od.FileName); if (!St.WorkApps.Contains(n, StringComparer.OrdinalIgnoreCase)) St.WorkApps.Add(n); H.Save(); Fill(); }
            }, false, ""),
            Theme.Btn("이름으로 추가", (_, _) =>
            {
                var n = DarkDialog.Ask(Owner, "작업 프로그램", "프로그램 이름 (작업 관리자 '세부 정보'의 이름, .exe 없이)");
                if (string.IsNullOrWhiteSpace(n)) return;
                n = Path.GetFileNameWithoutExtension(n.Trim());
                if (!St.WorkApps.Contains(n, StringComparer.OrdinalIgnoreCase)) St.WorkApps.Add(n);
                H.Save(); Fill();
            }, false, ""),
            Theme.Btn("삭제", (_, _) => { foreach (ListViewItem it in _apps.SelectedItems) St.WorkApps.Remove(it.Text); H.Save(); Fill(); }, false, ""),
            Theme.Btn("기본 목록으로", (_, _) => { St.WorkApps = new(WorkModeService.DefaultApps); H.Save(); Fill(); }, false, "")));
        Add(lc);

        H.Work.Changed += OnW;
        Disposed += (_, _) => H.Work.Changed -= OnW;
        Fill(); ShowData();
    }

    void OnW() { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(ShowData)); }
    public override void OnShow() { Fill(); ShowData(); }
    public override void OnTick() => ShowData();

    void Fill()
    {
        _apps.BeginUpdate(); _apps.Items.Clear();
        foreach (var a in St.WorkApps.OrderBy(x => x)) _apps.Items.Add(a);
        _apps.EndUpdate();
    }

    void ShowData()
    {
        var w = H.Work;
        _status.Text = H.Game.Boosted ? "게임 중 (게임 부스트가 맡는 중)" : w.Active ? $"켜짐 — {w.Reason} · {(int)(DateTime.Now - w.Since).TotalMinutes}분째" : St.WorkAutoDetect ? "대기 중 (무거운 작업을 자동으로 알아챔)" : "꺼짐";
        _status.ForeColor = w.Active ? Theme.Good : Theme.Text;
        _toggle.Text = w.Active ? "끄기 (원래대로)" : "지금 켜기"; _toggle.Invalidate();
        // PC Care 자신이 쓰는 양 (안심용)
        try
        {
            using var me = Process.GetCurrentProcess();
            var now = DateTime.Now; var cpu = me.TotalProcessorTime;
            if (_selfAt != default)
            {
                double pct = (cpu - _selfCpu).TotalMilliseconds * 100 / ((now - _selfAt).TotalMilliseconds * Environment.ProcessorCount);
                _self.Text = $"PC Care 자신: CPU {pct:0.0}% · 메모리 {me.WorkingSet64 / 1048576}MB" + (LowImpact.Quiet ? " · 효율 모드" : "") +
                             $"   |   지금 PC: CPU {H.Monitor.Cpu:0}% · 메모리 {H.Monitor.MemLoad}%";
            }
            _selfCpu = cpu; _selfAt = now;
        }
        catch { }
        Relayout();
    }
}
