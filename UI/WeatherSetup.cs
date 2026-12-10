using PcCare.Core;
using PcCare.Services;

namespace PcCare.UI;

/// <summary>날씨 켜기: 위치 정보 사용을 물어보고(허용 시 내 위치), 아니면 지역을 직접 고르게 함</summary>
public static class WeatherSetup
{
    /// <summary>true = 날씨가 켜짐</summary>
    public static bool Begin(IWin32Window owner, AppHost h, bool change = false)
    {
        if (!change && !string.IsNullOrEmpty(h.S.WeatherRegionCode))
        {
            h.S.WeatherEnabled = true; h.Save(); h.Weather.Start();
            return true;
        }
        using var d = new WeatherSetupDialog(h);
        var ok = d.ShowDialog(owner) == DialogResult.OK;
        if (!ok && !change) { h.S.WeatherEnabled = false; h.Save(); }
        return ok;
    }
}

public sealed class WeatherSetupDialog : DarkDialog
{
    readonly AppHost H;
    readonly TextBox _q;
    readonly ListBox _list;
    readonly Label _status;
    readonly FlatBtn _gps, _settingsBtn;
    List<(string name, string code)> _found = new();

    public WeatherSetupDialog(AppHost h) : base("날씨 표시 - 지역 정하기", 560)
    {
        H = h;
        Body.Add(Theme.Lbl("날씨는 네이버 날씨에서 가져옵니다. 어느 지역 날씨를 보여줄까요?", Theme.Bold));

        Body.Add(Theme.Lbl("① 내 위치 사용", Theme.Bold, Theme.Accent));
        Body.Add(Theme.Note("Windows 위치 서비스로 지금 위치를 확인합니다. 위치 좌표는 동 이름을 찾을 때 OpenStreetMap 주소 변환에 한 번 보내고, 이 PC 설정에만 저장합니다. 노트북을 들고 다니면 6시간마다 다시 확인합니다."));
        _gps = Theme.Btn("내 위치로 정하기", (_, _) => UseGps(), true, "");
        _settingsBtn = Theme.Btn("Windows 위치 설정 열기", (_, _) => Shell.Open("ms-settings:privacy-location"), false, "");
        _settingsBtn.Visible = false;
        Body.Add(Theme.Row(_gps, _settingsBtn));

        Body.Add(Theme.Lbl("② 지역 직접 고르기", Theme.Bold, Theme.Accent));
        _q = Theme.Input(h.S.WeatherMode == "manual" ? h.S.WeatherRegionName.Split(' ').LastOrDefault() ?? "" : "", 300);
        _q.Height = Theme.S(28);
        _q.PlaceholderText = "동·구·시 이름 (예: 역삼동, 해운대구 반송동, 제주시)";
        _q.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); } };
        Body.Add(Theme.Row(_q, Theme.Btn("검색", (_, _) => Search(), false, "")));
        Body.Add(Theme.Note("동 단위로 나옵니다. 구·시 이름만 넣으면 그 안의 동 몇 곳이 나오니, 동 이름까지 넣으면 더 정확합니다."));
        _list = new ListBox
        {
            Height = Theme.S(150), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
            Font = Theme.Base, IntegralHeight = false
        };
        _list.DoubleClick += (_, _) => Pick();
        Body.Add(_list);
        _status = Theme.Lbl(string.IsNullOrEmpty(h.S.WeatherRegionName) ? "" : $"지금 지역: {h.S.WeatherRegionName}", Theme.Small, Theme.Sub);
        Body.Add(_status);

        AddButton("취소", DialogResult.Cancel);
        var use = Theme.Btn("이 지역으로", (_, _) => Pick(), true, "");
        use.Margin = new Padding(Theme.S(8), 0, 0, 0);
        Buttons.Controls.Add(use);
    }

    void Say(string s, Color c) { _status.Text = s; _status.ForeColor = c; FitHeight(); }

    async void UseGps()
    {
        if (!DarkDialog.Confirm(this, "위치 정보 사용",
                "날씨를 보여주려고 이 PC 의 위치 정보를 사용할까요?\n\n" +
                "· Windows 위치 서비스로 현재 위치를 확인합니다.\n" +
                "· 동 이름을 찾으려고 좌표를 OpenStreetMap 에 한 번 보냅니다.\n" +
                "· 날씨는 그 동 이름으로 네이버 날씨에서 가져옵니다.\n" +
                "· 언제든 '지역 직접 고르기'로 바꾸거나 날씨를 끌 수 있습니다.", "허용", "허용 안 함"))
        {
            Say("위치 정보를 쓰지 않습니다. 아래에서 지역을 직접 골라 주세요.", Theme.Sub);
            _q.Focus();
            return;
        }
        _gps.Enabled = false;
        _settingsBtn.Visible = false;
        Say("위치 확인 중… (최대 15초)", Theme.Accent);
        try
        {
            var name = await H.Weather.UseMyLocationAsync();
            Say($"내 위치: {name}", Theme.Good);
            await H.Weather.RefreshAsync();
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (WeatherService.LocationException ex)
        {
            Say(ex.Message, Theme.Warn);
            _settingsBtn.Visible = true;
            FitHeight();
        }
        catch (Exception ex)
        {
            Say("위치로 지역을 찾지 못했습니다: " + ex.Message + "\n아래에서 지역을 직접 골라 주세요.", Theme.Warn);
        }
        finally { if (!IsDisposed) _gps.Enabled = true; }
    }

    async void Search()
    {
        var q = _q.Text.Trim();
        if (q.Length == 0) { Say("지역 이름을 넣어 주세요.", Theme.Warn); return; }
        Say("찾는 중…", Theme.Accent);
        try
        {
            _found = await WeatherService.SearchRegionsAsync(q);
            _list.Items.Clear();
            foreach (var f in _found) _list.Items.Add(f.name);
            if (_found.Count > 0) { _list.SelectedIndex = 0; Say($"{_found.Count}곳 찾음. 고른 뒤 '이 지역으로'를 누르세요 (더블클릭해도 됨).", Theme.Sub); }
            else Say("찾은 지역이 없습니다. 동·구 이름으로 다시 찾아보세요.", Theme.Warn);
        }
        catch (Exception ex) { Say("검색 실패 (인터넷 연결 확인): " + ex.Message, Theme.Bad); }
    }

    async void Pick()
    {
        if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _found.Count)
        {
            if (_list.Items.Count == 0 && _q.Text.Trim().Length > 0) { Search(); return; }
            Say("목록에서 지역을 골라 주세요.", Theme.Warn);
            return;
        }
        var (name, code) = _found[_list.SelectedIndex];
        Say("날씨 확인 중…", Theme.Accent);
        try
        {
            _ = await WeatherService.FetchAsync(code); // 날씨가 실제로 나오는 지역인지 먼저 확인
            H.Weather.SetRegion(name, code, "manual");
            await H.Weather.RefreshAsync();
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) { Say("이 지역 날씨를 가져오지 못했습니다: " + ex.Message, Theme.Bad); }
    }
}
