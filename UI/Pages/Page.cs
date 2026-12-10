using PcCare.Core;

namespace PcCare.UI.Pages;

/// <summary>모든 화면의 기본: 스크롤되는 세로 쌓기 + 제목</summary>
public abstract class Page : Stack
{
    protected readonly AppHost H;
    protected AppSettings St => H.S;

    protected Page(AppHost h, string title, string subtitle) : base(true)
    {
        H = h;
        Dock = DockStyle.Fill;
        Gap = Theme.S(14);
        Add(Theme.Lbl(title, Theme.Title));
        if (!string.IsNullOrEmpty(subtitle)) Add(Theme.Note(subtitle));
    }

    /// <summary>화면이 보일 때마다</summary>
    public virtual void OnShow() { }
    public virtual void OnHide() { }
    /// <summary>2초마다 (보이는 동안만)</summary>
    public virtual void OnTick() { }

    /// <summary>버튼 누르면 작업 실행 → 결과 표시. 중복 클릭 방지</summary>
    protected async void Run(FlatBtn b, Func<Task<string>> work, Label result = null, bool popup = false)
    {
        if (!b.Enabled) return;
        string old = b.Text;
        b.Enabled = false; b.Text = old + " ...";
        using var task = H.BeginTask(old);
        try
        {
            var r = await work();
            task.Result = r;
            if (result != null)
            {
                result.Text = r;
                bool bad = r != null && System.Text.RegularExpressions.Regex.IsMatch(r, "실패|못했|못 했|못합|없습니다|부족|⚠|오류|취소|멈췄|막혀|아닌 것|않았|않습니다");
                result.ForeColor = bad ? Theme.Warn : Theme.Good;
                Relayout();
            }
            if (popup && !string.IsNullOrEmpty(r)) DarkDialog.Info(FindForm(), old, r);
        }
        catch (Exception ex)
        {
            Log.Error(old, ex);
            task.Result = "오류: " + ex.Message;
            if (result != null) { result.Text = "오류: " + ex.Message; result.ForeColor = Theme.Bad; Relayout(); }
        }
        finally
        {
            if (!b.IsDisposed) { b.Text = old; b.Enabled = true; }
        }
    }

    protected Label Result()
    {
        var l = Theme.Lbl("", Theme.Base, Theme.Good);
        return l;
    }

    /// <summary>관리자 권한이 필요하다는 안내 + 버튼</summary>
    protected Control AdminHint(string what)
    {
        if (SysInfo.IsAdmin) return new Label { Visible = false };
        var c = new Card();
        c.BackColor = Theme.WarnBg;
        c.Add(Theme.Lbl($"⚠ {what} 일부 기능은 관리자 권한이 필요합니다.", Theme.Base, Theme.Warn));
        c.Add(Theme.Row(Theme.Btn("관리자 모드로 다시 실행", (_, _) => H.RestartAsAdmin(), true, "")));
        return c;
    }

    protected IWin32Window Owner => FindForm();
}
