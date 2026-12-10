using System.Reflection;
using System.Text.Json;

namespace PcCare.Core;

/// <summary>위젯/트레이/대시보드에서 바로 실행하는 버튼 하나</summary>
public sealed class QuickAction
{
    public string Id { get; init; }
    public string Title { get; init; }
    public string Glyph { get; init; } = "";
    public string Source { get; init; } = "기본";
    /// <summary>마우스를 올리면 뜨는 설명</summary>
    public string Desc { get; init; }
    /// <summary>실행 후 사용자에게 보여줄 결과 문장을 돌려줌</summary>
    public Func<Task<string>> Run { get; init; }
}

/// <summary>왼쪽 메뉴에 들어가는 화면 하나</summary>
public sealed class PageFeature
{
    public string Id { get; init; }
    public string Title { get; init; }
    public string Glyph { get; init; }
    public int Order { get; init; } = 100;
    public string Source { get; init; } = "기본";
    public Func<Control> Create { get; init; }
    /// <summary>묶음 메뉴: 부모 메뉴 id (예: "internet"). 왼쪽 메뉴에서 부모 아래에 들여써서 보임</summary>
    public string Parent { get; init; }
}

/// <summary>
/// 기능 추가용 플러그인 규약.
/// Plugins 폴더에 이 인터페이스를 구현한 DLL 을 넣으면 다음 실행 때 자동으로 메뉴/위젯에 추가됩니다.
/// </summary>
public interface IPcCarePlugin
{
    string Id { get; }
    string Title { get; }
    string Version { get; }
    void Initialize(AppHost host);
    IEnumerable<PageFeature> Pages { get; }
    IEnumerable<QuickAction> Actions { get; }
}

public sealed class PluginInfo
{
    public string Id, Title, Version, File, Kind, Error;
    public bool Enabled;
}

/// <summary>기능 등록소: 기본 기능 + 플러그인 기능을 한곳에서 관리</summary>
public sealed class FeatureRegistry
{
    readonly AppHost _host;
    public List<PageFeature> Pages { get; } = new();

    /// <summary>사용자가 정한 메뉴 순서대로: 위쪽 메뉴(MenuOrder 순서, 나머지는 기본 순서) 뒤에 그 안쪽 메뉴</summary>
    public List<PageFeature> OrderedPages(IList<string> order)
    {
        var top = Pages.Where(p => p.Parent == null).ToList();
        // 정한 순서에 없는 묶음(새로 생긴 묶음)은 그 안 메뉴 중 가장 앞에 있던 자리에
        int Rank(PageFeature p)
        {
            int i = order?.IndexOf(p.Id) ?? -1;
            if (i >= 0) return i;
            var kids = Pages.Where(c => c.Parent == p.Id).Select(c => order?.IndexOf(c.Id) ?? -1).Where(k => k >= 0).ToList();
            return kids.Count > 0 ? kids.Min() : 100000 + p.Order;
        }
        var r = new List<PageFeature>();
        foreach (var t in top.OrderBy(Rank).ThenBy(p => p.Order))
        {
            r.Add(t);
            r.AddRange(Pages.Where(c => c.Parent == t.Id).OrderBy(c => c.Order));
        }
        r.AddRange(Pages.Where(c => c.Parent != null && !top.Any(t => t.Id == c.Parent))); // 부모가 없는 안쪽 메뉴
        return r;
    }
    public Dictionary<string, QuickAction> Actions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<PluginInfo> Plugins { get; } = new();

    public FeatureRegistry(AppHost host) => _host = host;

    public void AddPage(PageFeature p)
    {
        Pages.RemoveAll(x => x.Id == p.Id);
        Pages.Add(p);
        Pages.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    public void AddAction(QuickAction a) => Actions[a.Id] = a;

    public QuickAction Action(string id) => Actions.TryGetValue(id, out var a) ? a : null;

    // ------------------- 플러그인 불러오기 -------------------
    public void LoadPlugins()
    {
        if (_host.SafeMode) return;
        string dir = AppInfo.PluginDir;
        foreach (var file in Directory.GetFiles(dir, "*.json")) LoadScriptPlugin(file);
        foreach (var file in Directory.GetFiles(dir, "*.dll")) LoadDllPlugin(file);
    }

    sealed class ScriptPluginFile
    {
        public string id { get; set; }
        public string name { get; set; }
        public string version { get; set; }
        public List<ScriptAction> actions { get; set; }
    }

    sealed class ScriptAction
    {
        public string id { get; set; }
        public string title { get; set; }
        public string glyph { get; set; }
        public string desc { get; set; }
        public string file { get; set; }
        public string args { get; set; }
        public bool open { get; set; }
        public bool wait { get; set; } = true;
    }

    void LoadScriptPlugin(string file)
    {
        var info = new PluginInfo { File = file, Kind = "JSON" };
        try
        {
            var def = JsonSerializer.Deserialize<ScriptPluginFile>(File.ReadAllText(file, Encoding.UTF8));
            info.Id = def?.id ?? Path.GetFileNameWithoutExtension(file);
            info.Title = def?.name ?? info.Id;
            info.Version = def?.version ?? "-";
            info.Enabled = !_host.S.DisabledPlugins.Contains(info.Id);
            if (info.Enabled && def?.actions != null)
            {
                foreach (var a in def.actions.Where(a => !string.IsNullOrWhiteSpace(a.file)))
                {
                    var act = a;
                    AddAction(new QuickAction
                    {
                        Id = $"plugin.{info.Id}.{act.id ?? act.title}",
                        Title = act.title ?? act.file,
                        Glyph = string.IsNullOrEmpty(act.glyph) ? "" : act.glyph,
                        Source = info.Title,
                        Desc = act.desc ?? $"{info.Title}: {act.file} {act.args}".Trim(),
                        Run = async () =>
                        {
                            var target = Environment.ExpandEnvironmentVariables(act.file);
                            var args = Environment.ExpandEnvironmentVariables(act.args ?? "");
                            if (act.open || !act.wait)
                                return Shell.Open(target, args) ? $"{act.title} 실행함" : $"{act.title} 실행 실패";
                            var output = new StringBuilder();
                            int code = await Shell.Run(target, args, l => output.AppendLine(l));
                            Log.Info($"[플러그인 {info.Id}] {act.title} -> {code}\n{output}");
                            return code == 0 ? $"{act.title} 완료" : $"{act.title} 종료 코드 {code}";
                        }
                    });
                }
            }
        }
        catch (Exception ex) { info.Error = ex.Message; Log.Error("플러그인 " + file, ex); }
        Plugins.Add(info);
    }

    void LoadDllPlugin(string file)
    {
        var info = new PluginInfo { File = file, Kind = "DLL", Id = Path.GetFileNameWithoutExtension(file) };
        info.Title = info.Id;
        info.Enabled = !_host.S.DisabledPlugins.Contains(info.Id);
        if (!info.Enabled) { Plugins.Add(info); return; }
        try
        {
            var asm = Assembly.LoadFrom(file);
            foreach (var t in asm.GetTypes().Where(t => typeof(IPcCarePlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface))
            {
                var plugin = (IPcCarePlugin)Activator.CreateInstance(t);
                plugin.Initialize(_host);
                info.Id = plugin.Id; info.Title = plugin.Title; info.Version = plugin.Version;
                foreach (var p in plugin.Pages ?? Enumerable.Empty<PageFeature>()) AddPage(p);
                foreach (var a in plugin.Actions ?? Enumerable.Empty<QuickAction>()) AddAction(a);
            }
        }
        catch (Exception ex) { info.Error = ex.Message; Log.Error("플러그인 DLL " + file, ex); }
        Plugins.Add(info);
    }

    /// <summary>예시 플러그인 파일 만들기</summary>
    public static string WriteSamplePlugin()
    {
        var path = Path.Combine(AppInfo.PluginDir, "예시-추가기능.json");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, """
            {
              "id": "sample",
              "name": "예시 추가 기능",
              "version": "1.0",
              "actions": [
                { "id": "dns", "title": "DNS 캐시 비우기", "desc": "특정 사이트만 안 열릴 때 누르세요", "file": "ipconfig.exe", "args": "/flushdns" },
                { "id": "calc", "title": "계산기", "file": "calc.exe", "open": true },
                { "id": "devmgr", "title": "장치 관리자", "file": "devmgmt.msc", "open": true }
              ]
            }
            """, Encoding.UTF8);
        }
        return path;
    }
}
