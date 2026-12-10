using System.Text.Json;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>여러 PC 가 같이 보는 일정 파일 내용</summary>
public sealed class PlanSyncDoc
{
    public int Format { get; set; } = 1;
    public DateTime Updated { get; set; }
    public string Device { get; set; } = "";
    public List<PlanItem> Items { get; set; } = new();
    public List<DDay> DDays { get; set; } = new();
    public Dictionary<string, DateTime> Deleted { get; set; } = new();
}

/// <summary>
/// 여러 PC 일정 맞추기: OneDrive·구글 드라이브·드롭박스·NAS 같은 '공유 폴더'에 일정 파일(PcCare_일정.json)을 두고
/// 각 PC 가 그 파일과 서로 합칩니다. 따로 가입할 서버가 없고, 폴더 동기화는 그 클라우드 프로그램이 해 줌.
/// - 같은 일정을 두 PC 에서 고치면 나중에 고친 쪽이 남음, 지운 일정은 다른 PC 에서도 지워짐
/// - 맞추는 것: 직접 쓴 일정(메모 포함)·디데이. PC 마다 따로: 가져온 다른 달력(구글 등), 메일 설정, 알람 울림 여부
/// - 클라우드가 만든 충돌 사본(PcCare_일정 (1).json, PcCare_일정-PC이름.json 등)도 합친 뒤 지움
/// </summary>
public sealed class PlanSync
{
    readonly AppHost H;
    FileSystemWatcher _watch;
    System.Threading.Timer _timer;
    System.Windows.Forms.Timer _pushSoon;
    bool _busy, _merging;
    public const string FileName = "PcCare_일정.json";
    public event Action Changed;

    public PlanSync(AppHost h) => H = h;

    public bool Enabled => !string.IsNullOrEmpty(H.S.PlanSyncFolder) && Directory.Exists(H.S.PlanSyncFolder);
    string MainFile => Path.Combine(H.S.PlanSyncFolder, FileName);

    /// <summary>흔한 클라우드 폴더 찾기 (고르기 쉽게)</summary>
    public static List<(string name, string path)> SuggestFolders()
    {
        var r = new List<(string, string)>();
        void Try(string name, string p) { if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !r.Any(x => x.Item2.Equals(p, StringComparison.OrdinalIgnoreCase))) r.Add((name, p)); }
        Try("OneDrive", Environment.GetEnvironmentVariable("OneDrive"));
        Try("OneDrive (개인)", Environment.GetEnvironmentVariable("OneDriveConsumer"));
        Try("OneDrive (회사·학교)", Environment.GetEnvironmentVariable("OneDriveCommercial"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Try("드롭박스", Path.Combine(home, "Dropbox"));
        Try("구글 드라이브", Path.Combine(home, "Google Drive"));
        Try("네이버 MYBOX", Path.Combine(home, "MYBOX"));
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady))
        {
            Try("구글 드라이브", Path.Combine(d.RootDirectory.FullName, "내 드라이브"));
            Try("구글 드라이브", Path.Combine(d.RootDirectory.FullName, "My Drive"));
        }
        return r;
    }

    /// <summary>
    /// 폴더 종류: "cloud"(OneDrive 등 클라우드 폴더 안) · "network"(NAS·공유 폴더) · "local"(이 PC 에만 있음 → 다른 PC 와 못 맞춤)
    /// </summary>
    public static (string kind, string label) KindOf(string folder)
    {
        if (string.IsNullOrEmpty(folder)) return ("", "");
        var full = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        foreach (var (name, root) in SuggestFolders())
            if (full.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return ("cloud", name);
        if (full.StartsWith("\\\\")) return ("network", "네트워크 공유 폴더");
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(full)!);
            if (drive.DriveType == DriveType.Network) return ("network", "네트워크 드라이브");
        }
        catch { }
        // 이름에 클라우드 프로그램이 보이면 클라우드로 봄 (설치 위치가 다른 경우)
        if (System.Text.RegularExpressions.Regex.IsMatch(full, @"\\(OneDrive[^\\]*|Dropbox|Google Drive|내 드라이브|My Drive|MYBOX|iCloudDrive|Box)\\", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return ("cloud", "클라우드 폴더");
        return ("local", "이 PC 에만 있는 폴더");
    }

    /// <summary>이 PC 에만 있는 폴더로 정해져 있으면 OneDrive 로 옮김 (옮겼으면 새 폴더)</summary>
    public string FixLocalFolder()
    {
        var f = H.S.PlanSyncFolder;
        if (string.IsNullOrEmpty(f) || KindOf(f).kind != "local") return null;
        var od = SuggestFolders().FirstOrDefault(x => x.name.StartsWith("OneDrive"));
        if (od.path == null) return null;
        var dir = Path.Combine(od.path, "PC Care");
        try
        {
            Directory.CreateDirectory(dir);
            var oldFile = Path.Combine(f, FileName);
            var newFile = Path.Combine(dir, FileName);
            // 새 폴더에 이미 다른 PC 의 파일이 있으면 그대로 두고 합침, 없으면 옮겨 둠
            if (File.Exists(oldFile) && !File.Exists(newFile)) File.Copy(oldFile, newFile);
            H.S.PlanSyncFolder = dir; H.Save();
            Log.Act($"일정 맞추기 폴더를 OneDrive 로 바꿈: {f} → {dir}");
            return dir;
        }
        catch (Exception ex) { Log.Warn("일정 맞추기 폴더 옮기기: " + ex.Message); return null; }
    }

    public void Start()
    {
        Stop();
        var moved = FixLocalFolder();
        if (moved != null) H.Notify("여러 PC 일정 맞추기", $"맞추는 폴더가 이 PC 에만 있는 곳이라 다른 PC 와 맞출 수 없었습니다. OneDrive 로 바꿨습니다:\n{moved}\n다른 PC 에서도 같은 OneDrive 를 고르세요.", false, "planner");
        if (!Enabled) return;
        H.Planner.Changed += OnLocalChanged;
        try
        {
            _watch = new FileSystemWatcher(H.S.PlanSyncFolder, "PcCare_일정*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _watch.Changed += OnRemoteChanged; _watch.Created += OnRemoteChanged; _watch.Renamed += OnRemoteChanged;
        }
        catch (Exception ex) { Log.Warn("일정 맞추기 폴더 감시: " + ex.Message); }
        // 감시를 놓쳐도 2분마다 한 번 맞춤
        _timer = new System.Threading.Timer(_ => H.Ui?.Post(__ => SyncNowSafe(), null), null, TimeSpan.FromSeconds(8), TimeSpan.FromMinutes(2));
    }

    public void Stop()
    {
        H.Planner.Changed -= OnLocalChanged;
        _watch?.Dispose(); _watch = null;
        _timer?.Dispose(); _timer = null;
        _pushSoon?.Stop();
    }

    DateTime _ignoreUntil;
    void OnRemoteChanged(object s, FileSystemEventArgs e)
    {
        if (DateTime.Now < _ignoreUntil) return; // 내가 방금 쓴 것
        H.Ui?.Post(_ => Debounce(1500), null);
    }

    void OnLocalChanged()
    {
        if (_merging || !Enabled) return;
        H.Ui?.Post(_ => Debounce(2500), null); // 고칠 때마다가 아니라 잠깐 모았다가
    }

    void Debounce(int ms)
    {
        _pushSoon ??= new System.Windows.Forms.Timer();
        _pushSoon.Stop();
        _pushSoon.Interval = ms;
        _pushSoon.Tick -= OnPushTick;
        _pushSoon.Tick += OnPushTick;
        _pushSoon.Start();
    }
    void OnPushTick(object s, EventArgs e) { _pushSoon.Stop(); SyncNowSafe(); }

    void SyncNowSafe() { if (H.QuietNow) return; try { SyncNow(); } catch (Exception ex) { Log.Warn("일정 맞추기: " + ex.Message); SetResult("실패: " + ex.Message); } }

    /// <summary>공유 폴더의 일정과 합치고(받기), 합친 결과를 다시 씀(보내기). 결과 문장</summary>
    public string SyncNow()
    {
        if (!Enabled) return SetResult("맞출 폴더가 정해지지 않았거나 없습니다.");
        if (_busy) return "맞추는 중입니다.";
        _busy = true;
        try
        {
            int a = 0, u = 0, r = 0;
            var conflicts = new List<string>();
            foreach (var f in Directory.GetFiles(H.S.PlanSyncFolder, "PcCare_일정*.json"))
            {
                var doc = Read(f);
                if (doc == null) continue;
                _merging = true;
                try { var (aa, uu, rr) = H.Planner.MergeRemote(doc.Items, doc.DDays, doc.Deleted); a += aa; u += uu; r += rr; }
                finally { _merging = false; }
                if (!Path.GetFileName(f).Equals(FileName, StringComparison.OrdinalIgnoreCase)) conflicts.Add(f);
            }
            bool wrote = Write();
            SyncImages();
            foreach (var c in conflicts) { try { File.Delete(c); } catch { } } // 합친 충돌 사본 정리
            H.S.PlanSyncLast = DateTime.Now; H.Save();
            var msg = (a + u + r == 0 ? "다른 PC 와 같습니다" : $"받음: 새 일정 {a}개 · 바뀐 일정 {u}개 · 지운 일정 {r}개") + (wrote ? " · 이 PC 의 변경을 보냄" : "");
            return SetResult(msg);
        }
        finally { _busy = false; }
    }

    string SetResult(string s) { H.S.PlanSyncResult = s; Changed?.Invoke(); return s; }

    /// <summary>메모 그림: 공유 폴더 'PcCare_일정그림' 과 이 PC 사이에 없는 쪽으로 복사 (같은 이름이면 건드리지 않음)</summary>
    void SyncImages()
    {
        try
        {
            var names = H.Planner.Data.Items.SelectMany(i => i.Images ?? new()).Distinct().ToList();
            if (names.Count == 0) return;
            var dir = Path.Combine(H.S.PlanSyncFolder, "PcCare_일정그림");
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(PlannerService.ImageDir);
            foreach (var n in names)
            {
                var local = PlannerService.ImagePath(n);
                var shared = Path.Combine(dir, Path.GetFileName(n));
                try
                {
                    if (File.Exists(local) && !File.Exists(shared)) File.Copy(local, shared);
                    else if (!File.Exists(local) && File.Exists(shared)) File.Copy(shared, local);
                }
                catch (IOException) { } // 클라우드가 쓰는 중이면 다음에
            }
        }
        catch (Exception ex) { Log.Warn("일정 그림 맞추기: " + ex.Message); }
    }

    static PlanSyncDoc Read(string f)
    {
        for (int i = 0; i < 3; i++)
        {
            try
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                return JsonSerializer.Deserialize<PlanSyncDoc>(sr.ReadToEnd());
            }
            catch (IOException) { Thread.Sleep(200); } // 클라우드 프로그램이 쓰는 중
            catch (Exception ex) { Log.Warn($"일정 파일 읽기({Path.GetFileName(f)}): {ex.Message}"); return null; }
        }
        return null;
    }

    /// <summary>비교용: 순서를 맞춘 내용 (지운 기록·일정 순서가 달라도 같은 내용이면 같게)</summary>
    static string Canon(List<PlanItem> items, List<DDay> ddays, Dictionary<string, DateTime> deleted) =>
        JsonSerializer.Serialize(new
        {
            Items = (items ?? new()).OrderBy(i => i.Id).Select(Shareable).ToList(),
            DDays = (ddays ?? new()).OrderBy(d => d.Id).ToList(),
            Deleted = (deleted ?? new()).OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value.ToUniversalTime():o}").ToList()
        });

    /// <summary>공유용 사본: 알람이 울렸는지 같은 PC 마다 다른 값은 빼고</summary>
    static PlanItem Shareable(PlanItem i)
    {
        var c = JsonSerializer.Deserialize<PlanItem>(JsonSerializer.Serialize(i));
        c.Alarmed = false; c.SnoozeUntil = null;
        return c;
    }

    /// <summary>합친 내용을 공유 파일로. 내용이 같으면 쓰지 않음 (클라우드가 괜히 올리지 않게)</summary>
    bool Write()
    {
        var P = H.Planner;
        var doc = new PlanSyncDoc
        {
            Updated = DateTime.UtcNow, Device = Environment.MachineName,
            Items = P.Data.Items.Where(i => i.Source.Length == 0).OrderBy(i => i.Id).Select(Shareable).ToList(),
            DDays = P.Data.DDays.OrderBy(d => d.Id).ToList(),
            Deleted = new Dictionary<string, DateTime>(P.Data.Deleted)
        };
        var old = Read(MainFile);
        if (old != null && Canon(old.Items, old.DDays, old.Deleted) == Canon(doc.Items, doc.DDays, doc.Deleted)) return false; // 같은 내용이면 안 씀
        var json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
        var tmp = MainFile + ".tmp";
        _ignoreUntil = DateTime.Now.AddSeconds(3);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, MainFile, true);
        return true;
    }
}
