using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

public sealed class WeatherNow
{
    public string Region = "";       // 개포1동
    public string Area = "";         // 서울특별시 강남구
    public double Temp, Feels;
    public double? Min, Max;
    public string Text = "";         // 맑음
    public string Code = "";         // 네이버 날씨 코드
    public double Humid, Wind;
    public double? DiffYesterday;    // 어제보다 +/- 도
    public int? RainProb;            // 오늘 강수확률 (오전/오후 중 큰 값)
    public string Pm10 = "", Pm25 = "";
    public DateTime Fetched;
    public List<(string day, string text, double min, double max, int rain)> Week = new();

    public string Icon => WeatherService.IconOf(Text);
    public string Short => $"{Icon} {Temp:0.#}° {Text}";
}

/// <summary>
/// 네이버 날씨 (weather.naver.com) 에서 현재 날씨를 가져옵니다.
/// - 지역 찾기: 네이버 날씨 지역 검색 (ac.weather.naver.com)
/// - 내 위치: 사용자가 허용한 경우에만 Windows 위치 서비스로 좌표를 얻고,
///   좌표 → 동 이름은 OpenStreetMap 주소 변환을 한 번 쓰고, 그 동 이름으로 네이버 날씨 지역을 찾습니다.
/// 좌표·지역은 이 PC 의 설정에만 저장합니다.
/// </summary>
public sealed class WeatherService
{
    readonly AppHost H;
    System.Threading.Timer _timer;
    public WeatherNow Now { get; private set; }
    public string Status { get; private set; } = "";
    public event Action Changed;

    const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36";

    public WeatherService(AppHost h) { H = h; }

    public string PageUrl => string.IsNullOrEmpty(H.S.WeatherRegionCode)
        ? "https://weather.naver.com/" : "https://weather.naver.com/today/" + H.S.WeatherRegionCode;

    static HttpClient Http()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UA);
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "ko-KR,ko;q=0.9");
        return c;
    }

    /// <summary>켜져 있으면 주기적으로 새로 고침</summary>
    public void Start()
    {
        _timer?.Dispose();
        _timer = null;
        if (!H.S.WeatherEnabled || string.IsNullOrEmpty(H.S.WeatherRegionCode)) { Now = null; Changed?.Invoke(); return; }
        var every = TimeSpan.FromMinutes(Math.Clamp(H.S.WeatherIntervalMin, 10, 180));
        _timer = new System.Threading.Timer(async _ =>
        {
            if (H.QuietNow) return; // 게임·작업 중에는 쉼
            try { await RefreshAsync(); } catch { }
        }, null, TimeSpan.FromSeconds(3), every);
    }

    public void Stop() { _timer?.Dispose(); _timer = null; Now = null; Status = ""; Changed?.Invoke(); }

    public async Task<string> RefreshAsync()
    {
        var code = H.S.WeatherRegionCode;
        if (string.IsNullOrEmpty(code)) return Status = "지역이 정해지지 않았습니다.";
        // 내 위치 모드면 하루에 한 번 정도 위치를 다시 확인 (노트북을 들고 다니는 경우)
        if (H.S.WeatherMode == "gps" && Now != null && DateTime.Now - _lastLocate > TimeSpan.FromHours(6))
        {
            try { await UseMyLocationAsync(quiet: true); code = H.S.WeatherRegionCode; } catch { }
        }
        try
        {
            Now = await FetchAsync(code);
            Status = $"{Now.Fetched:HH:mm} 업데이트 · 네이버 날씨";
            Changed?.Invoke();
            return $"{Now.Region} {Now.Short}";
        }
        catch (Exception ex)
        {
            Status = "날씨를 가져오지 못했습니다: " + ex.Message;
            Log.Warn("날씨: " + ex.Message);
            Changed?.Invoke();
            return Status;
        }
    }

    // ------------------------------------------------------------------ 네이버 날씨 읽기

    public static async Task<WeatherNow> FetchAsync(string code)
    {
        using var c = Http();
        var html = await c.GetStringAsync("https://weather.naver.com/today/" + Uri.EscapeDataString(code));
        var json = ExtractJson(html, "var blockApiResult =") ?? throw new Exception("네이버 날씨 화면 형식이 바뀌었습니다.");
        using var doc = JsonDocument.Parse(json);
        var res = doc.RootElement.GetProperty("results").GetProperty("choiceResult");
        var w = new WeatherNow { Fetched = DateTime.Now };

        if (Block(res, "nowSynthesisFcast") is JsonElement syn)
        {
            if (syn.TryGetProperty("nowFcast", out var n) && n.ValueKind == JsonValueKind.Object)
            {
                w.Region = Str(n, "sareaNm");
                if (string.IsNullOrEmpty(w.Region)) w.Region = Str(n, "mareaNm");
                w.Area = (Str(n, "lareaNm") + " " + Str(n, "mareaNm")).Trim();
                w.Temp = Num(n, "tmpr") ?? 0;
                w.Feels = Num(n, "stmpr") ?? w.Temp;
                w.Text = Str(n, "wetrTxt");
                w.Code = Str(n, "wetrCd");
                w.Humid = Num(n, "humd") ?? 0;
                w.Wind = Num(n, "windSpd") ?? 0;
                w.DiffYesterday = Num(n, "ytmpr");
            }
            if (syn.TryGetProperty("airFcast", out var a) && a.ValueKind == JsonValueKind.Object)
            {
                w.Pm10 = Str(a, "stationPM10Legend1");
                w.Pm25 = Str(a, "stationPM25Legend1");
            }
        }
        else if (Block(res, "talkHeader") is JsonElement th && th.TryGetProperty("nowFcastInfo", out var ni))
        {
            w.Region = Str(ni, "regionName");
            w.Temp = Num(ni, "tmpr") ?? 0; w.Feels = w.Temp;
            w.Text = Str(ni, "wetrTxt"); w.Code = Str(ni, "wetrCd");
            w.Wind = Num(ni, "windSpd") ?? 0;
        }
        else throw new Exception("현재 날씨 정보가 없습니다.");

        if (Block(res, "weeklyFcast") is JsonElement wk && wk.TryGetProperty("domesticWeeklyFcastList", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            var today = DateTime.Now.ToString("yyyyMMdd");
            foreach (var d in list.EnumerateArray())
            {
                var ymd = Str(d, "aplYmd");
                double mn = Num(d, "minTmpr") ?? 0, mx = Num(d, "maxTmpr") ?? 0;
                int rain = (int)Math.Max(Num(d, "amRainProb") ?? 0, Num(d, "pmRainProb") ?? 0);
                var txt = Str(d, "pmWetrTxt");
                if (string.IsNullOrEmpty(txt)) txt = Str(d, "amWetrTxt");
                if (ymd == today) { w.Min = mn; w.Max = mx; w.RainProb = rain; }
                if (string.CompareOrdinal(ymd, today) >= 0 && w.Week.Count < 7) w.Week.Add((Str(d, "dayString"), txt, mn, mx, rain));
            }
        }
        if (string.IsNullOrEmpty(w.Text)) throw new Exception("날씨 정보를 읽지 못했습니다.");
        return w;
    }

    static JsonElement? Block(JsonElement res, string prefix)
    {
        foreach (var p in res.EnumerateObject())
            if (p.Name.StartsWith(prefix + "~~") && p.Value.ValueKind == JsonValueKind.Object) return p.Value;
        return null;
    }

    static string Str(JsonElement e, string k) =>
        e.TryGetProperty(k, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Number => v.GetRawText(), _ => "" } : "";

    static double? Num(JsonElement e, string k)
    {
        if (!e.TryGetProperty(k, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return null;
    }

    /// <summary>html 안 "var x = {...};" 의 JSON 부분만 잘라냄 (문자열 안 괄호는 무시)</summary>
    static string ExtractJson(string html, string marker)
    {
        int i = html.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return null;
        i = html.IndexOf('{', i);
        if (i < 0) return null;
        int depth = 0; bool str = false, esc = false;
        for (int j = i; j < html.Length; j++)
        {
            char ch = html[j];
            if (str)
            {
                if (esc) esc = false;
                else if (ch == '\\') esc = true;
                else if (ch == '"') str = false;
                continue;
            }
            if (ch == '"') str = true;
            else if (ch == '{') depth++;
            else if (ch == '}' && --depth == 0) return html.Substring(i, j - i + 1);
        }
        return null;
    }

    public static string IconOf(string text)
    {
        text ??= "";
        if (text.Contains("눈")) return "❄";
        if (text.Contains("비") || text.Contains("소나기")) return "☂";
        if (text.Contains("뇌우") || text.Contains("천둥")) return "⚡";
        if (text.Contains("안개") || text.Contains("황사") || text.Contains("박무")) return "≋";
        if (text.Contains("흐림")) return "☁";
        if (text.Contains("구름")) return "⛅";
        if (text.Contains("맑음")) return DateTime.Now.Hour is >= 19 or < 6 ? "☾" : "☀";
        return "☁";
    }

    // ------------------------------------------------------------------ 지역 찾기

    /// <summary>네이버 날씨 지역 검색: "강남", "개포1동", "부산 해운대" → (이름, 코드)</summary>
    public static async Task<List<(string name, string code)>> SearchRegionsAsync(string query)
    {
        query = (query ?? "").Trim();
        var r = await SearchOnceAsync(query);
        // "서울", "제주"처럼 짧으면 경기장·골프장만 나오므로 시·군·구를 붙여서 다시 찾음
        if (r.Count == 0 && query.Length > 0 && !query.EndsWith("시") && !query.EndsWith("군") && !query.EndsWith("구"))
            foreach (var suf in new[] { "시", "군", "구" })
            {
                r = await SearchOnceAsync(query + suf);
                if (r.Count > 0) break;
            }
        return r;
    }

    static async Task<List<(string name, string code)>> SearchOnceAsync(string query)
    {
        var r = new List<(string, string)>();
        if (query.Length == 0) return r;
        using var c = Http();
        var url = "https://ac.weather.naver.com/ac?q_enc=utf-8&r_format=json&r_enc=utf-8&r_lt=1&st=1&q=" + Uri.EscapeDataString(query);
        var json = await c.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return r;
        foreach (var group in items.EnumerateArray())
            foreach (var it in group.EnumerateArray())
            {
                // [[ "이름" ], [ "코드" ]]
                if (it.GetArrayLength() < 2) continue;
                var name = it[0][0].GetString() ?? "";
                var code = it[1][0].GetString() ?? "";
                if (code.Length == 0 || !code.All(char.IsDigit)) continue; // 골프장·해수욕장 같은 특수 지점은 뺌
                if (!r.Any(x => x.Item2 == code)) r.Add((name, code));
            }
        return r;
    }

    public void SetRegion(string name, string code, string mode)
    {
        H.S.WeatherRegionName = name;
        H.S.WeatherRegionCode = code;
        H.S.WeatherMode = mode;
        H.S.WeatherEnabled = true;
        H.Save();
        Start();
    }

    // ------------------------------------------------------------------ 내 위치

    DateTime _lastLocate = DateTime.MinValue;

    /// <summary>Windows 위치 서비스로 좌표 얻기. 꺼져 있거나 거부되면 이유를 예외로</summary>
    public static async Task<(double lat, double lon)> LocateAsync()
    {
        const string ps = """
            Add-Type -AssemblyName System.Device
            $w = New-Object System.Device.Location.GeoCoordinateWatcher([System.Device.Location.GeoPositionAccuracy]::High)
            [void]$w.TryStart($false, [TimeSpan]::FromSeconds(10))
            $t = 0
            while (($w.Status -ne 'Ready') -and ($w.Permission -ne 'Denied') -and ($t -lt 150)) { Start-Sleep -Milliseconds 100; $t++ }
            if ($w.Permission -eq 'Denied') { 'DENIED' }
            elseif ($w.Status -eq 'Disabled') { 'DISABLED' }
            else {
              $c = $w.Position.Location
              if ($c.IsUnknown) { 'UNKNOWN' } else { 'POS ' + $c.Latitude.ToString([cultureinfo]::InvariantCulture) + ' ' + $c.Longitude.ToString([cultureinfo]::InvariantCulture) }
            }
            $w.Stop()
            """;
        var o = await Shell.PowerShell(ps, 30000);
        var line = o.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
        if (line.StartsWith("POS "))
        {
            var p = line.Split(' ');
            return (double.Parse(p[1], CultureInfo.InvariantCulture), double.Parse(p[2], CultureInfo.InvariantCulture));
        }
        throw new LocationException(line switch
        {
            "DENIED" => "Windows 설정에서 위치 사용이 막혀 있습니다. (설정 > 개인 정보 > 위치 > '데스크톱 앱에서 위치에 액세스하도록 허용' 켜기)",
            "DISABLED" => "Windows 위치 서비스가 꺼져 있습니다. (설정 > 개인 정보 > 위치 켜기)",
            _ => "위치를 찾지 못했습니다. 와이파이를 켜면 더 잘 찾습니다. 지역을 직접 골라도 됩니다."
        });
    }

    public sealed class LocationException : Exception { public LocationException(string m) : base(m) { } }

    /// <summary>좌표 → 동 이름 → 네이버 날씨 지역. 성공하면 설정에 저장</summary>
    public async Task<string> UseMyLocationAsync(bool quiet = false)
    {
        var (lat, lon) = await LocateAsync();
        _lastLocate = DateTime.Now;
        // 같은 곳이면 다시 찾지 않음 (약 1km)
        if (!string.IsNullOrEmpty(H.S.WeatherRegionCode) && Dist(lat, lon, H.S.WeatherLat, H.S.WeatherLon) < 1.0)
            return H.S.WeatherRegionName;
        var names = await ReverseAsync(lat, lon);
        foreach (var q in names)
        {
            var found = await SearchRegionsAsync(q.query);
            var best = found.FirstOrDefault(f => q.must.All(m => f.name.Contains(m)));
            if (best.code == null) continue;
            H.S.WeatherLat = lat; H.S.WeatherLon = lon;
            SetRegion(best.name, best.code, "gps");
            return best.name;
        }
        throw new Exception("이 위치의 네이버 날씨 지역을 찾지 못했습니다. 지역을 직접 골라 주세요.");
    }

    static double Dist(double a1, double o1, double a2, double o2)
    {
        double R = 6371, dA = (a2 - a1) * Math.PI / 180, dO = (o2 - o1) * Math.PI / 180;
        double x = Math.Sin(dA / 2) * Math.Sin(dA / 2) + Math.Cos(a1 * Math.PI / 180) * Math.Cos(a2 * Math.PI / 180) * Math.Sin(dO / 2) * Math.Sin(dO / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(x), Math.Sqrt(1 - x));
    }

    /// <summary>OpenStreetMap 주소 변환: 좌표 → (검색어, 결과에 꼭 들어갈 말) 후보. 동 → 구·군·시 순서</summary>
    static async Task<List<(string query, string[] must)>> ReverseAsync(double lat, double lon)
    {
        using var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"PcCare/{AppInfo.Version} (Windows desktop weather widget)");
        var url = string.Create(CultureInfo.InvariantCulture,
            $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={lat:0.#####}&lon={lon:0.#####}&zoom=16&addressdetails=1&accept-language=ko");
        var json = await c.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("address", out var a)) throw new Exception("주소를 찾지 못했습니다.");
        string G(params string[] keys) { foreach (var k in keys) { var v = Str(a, k); if (v.Length > 0) return v; } return ""; }
        var dong = G("quarter", "suburb", "neighbourhood", "village", "town");
        var gu = G("borough", "county", "city_district");
        var si = G("city", "province", "state");
        var list = new List<(string, string[])>();
        string[] Must(params string[] xs) => xs.Where(x => x.Length > 0).ToArray();
        if (dong.Length > 0) list.Add((dong, Must(gu.Length > 0 ? gu : si)));
        if (dong.Length > 0) list.Add((dong, Array.Empty<string>()));
        if (gu.Length > 0) list.Add((gu, Must(si)));
        if (si.Length > 0) list.Add((si, Array.Empty<string>()));
        return list;
    }
}
