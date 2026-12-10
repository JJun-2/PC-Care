using System.Text.Json;
using PcCare.Core; using PcCare.Services;
static class T {
  static int fails = 0;
  static void Check(string what, bool ok, string extra = "") { Console.WriteLine($"  {(ok ? "통과" : "실패")}  {what}{(ok || extra == "" ? "" : "  → " + extra)}"); if (!ok) fails++; }

  // 스크린샷과 같은 상태를 파일로 만들어 둠: 후보 41개를 모두 끈 상태(1단계 시험 중), 재시작 전
  static (AppHost h, BootHunt b, List<HuntItem> items) Setup(string dir) {
    Environment.SetEnvironmentVariable("HUNT_DATA", dir); Directory.CreateDirectory(dir); Shell.Calls.Clear(); Shell.FailArgs.Clear();
    var h = new AppHost(); var items = new List<HuntItem>();
    foreach (var n in new[] { "StartApp1", "StartApp2", "StartApp3", "SecTray", "StartApp4" }) {
      items.Add(new HuntItem { Kind = "run", Id = n, Name = n, Location = "사용자 레지스트리", Risk = n == "StartApp4" ? 1 : 2 });
      h.Startup.Entries.Add(new StartupEntry { Name = n, Location = "사용자 레지스트리", Command = "x", Enabled = false }); }
    items.Add(new HuntItem { Kind = "svc", Id = "SecAntiSvc", Name = "보안 서비스 A", Orig = "auto", Protected = true, Risk = 2 });
    items.Add(new HuntItem { Kind = "svc", Id = "SecSvcB", Name = "보안 서비스 B", Orig = "auto", Protected = true, Risk = 2 });
    items.Add(new HuntItem { Kind = "svc", Id = "SampleSvc1", Name = "Sample Service 1", Orig = "delayed-auto", Risk = 1 });
    items.Add(new HuntItem { Kind = "svc", Id = "SampleSvc2", Name = "Sample Service 2", Orig = "auto", Risk = 1 });
    items.Add(new HuntItem { Kind = "task", Id = "\\SampleTask", Name = "SampleTask", Risk = 1 });
    items.Add(new HuntItem { Kind = "pccare", Id = "self", Name = "PC Care 자동 기능", Risk = 1 });
    for (int i = 0; i < 30; i++) items.Add(new HuntItem { Kind = "svc", Id = "svc" + i, Name = "서비스" + i, Orig = "auto", Risk = 0 });
    var st = new HuntState { Active = true, Phase = "clean", All = items, Started = DateTime.Now, TestBoot = null };
    File.WriteAllText(Path.Combine(dir, "boothunt.json"), JsonSerializer.Serialize(st));
    return (h, null, items); }

  static BootHunt Load(AppHost h) => new BootHunt(h);

  static int Main() {
    var root = Path.Combine(Path.GetTempPath(), "hunt-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
    // 이 시험 장치는 실제 BootHunt.cs 를 가져다 씀. 아래 시나리오 A 가 이번 사용자 신고와 똑같은 동작.
    Console.WriteLine("시나리오 A: 1단계(모두 끈 상태)에서 시작 프로그램 3개를 체크하고 '체크한 것 켜기'");
    { var (h, _, items) = Setup(Path.Combine(root, "a")); var b = Load(h);
      Check("시작 상태: 모두 '꺼 둠 (시험)'", items.Where(i => !i.Protected).All(i => b.StatusOf(b.State.All.First(x => BootHunt.Key(x) == BootHunt.Key(i))) == "꺼 둠 (시험)"));
      var keys = new[] { "run:StartApp1", "run:StartApp2", "run:StartApp3" };
      var msg = b.ManualAsync(keys, false).GetAwaiter().GetResult();
      Console.WriteLine("  화면 메시지: " + msg);
      string S(string k) => b.StatusOf(b.State.All.First(x => BootHunt.Key(x) == k));
      Check("StartApp1 → '켜져 있음'", S("run:StartApp1") == "켜져 있음", S("run:StartApp1"));
      Check("StartApp2 → '켜져 있음'", S("run:StartApp2") == "켜져 있음", S("run:StartApp2"));
      Check("StartApp3 → '켜져 있음'", S("run:StartApp3") == "켜져 있음", S("run:StartApp3"));
      Check("체크 안 한 SecTray 는 그대로 꺼 둠", S("run:SecTray") == "꺼 둠 (직접)", S("run:SecTray"));
      Check("체크 안 한 서비스·예약 작업도 꺼 둔 채", S("svc:SampleSvc1") == "꺼 둠 (직접)" && S("task:\\SampleTask") == "꺼 둠 (직접)" && S("pccare:self") == "꺼 둠 (직접)");
      Check("자체 보호 항목은 그대로 표시", S("svc:SecAntiSvc") == "끌 수 없음 (자체 보호)");
      Check("실제로 Windows 시작 프로그램 3개가 켜짐", h.Startup.Entries.Where(e => keys.Select(k => k[4..]).Contains(e.Name)).All(e => e.Enabled));
      Check("체크 안 한 시작 프로그램은 꺼진 채", !h.Startup.Entries.First(e => e.Name == "SecTray").Enabled && !h.Startup.Entries.First(e => e.Name == "StartApp4").Enabled);
      Check("메시지가 '3개를 켰습니다'", msg.Contains("3개를 켰습니다"), msg);
      Check("상태 줄 Summary 가 직접 고른 모드로 바뀜", b.Summary().StartsWith("직접 고른 모드:"), b.Summary());
      Console.WriteLine("  상태 줄: " + b.Summary());
      var b2 = Load(h);   // 프로그램을 껐다 켠 것처럼 파일에서 다시 읽기
      Check("껐다 켜도(파일 저장) 켠 항목은 '켜져 있음' 유지", b2.StatusOf(b2.State.All.First(x => BootHunt.Key(x) == "run:StartApp2")) == "켜져 있음");
      // 이어서: 하나를 다시 끄고, 서비스 하나를 켜 봄
      var m2 = b.ManualAsync(new[] { "run:StartApp2" }, true).GetAwaiter().GetResult();
      Check("'체크한 것 끄기' → StartApp2 '꺼 둠 (직접)'", S("run:StartApp2") == "꺼 둠 (직접)", S("run:StartApp2"));
      var m3 = b.ManualAsync(new[] { "svc:SampleSvc1", "svc:SampleSvc2" }, false).GetAwaiter().GetResult();
      Check("서비스 켜기 → '켜져 있음' + sc config/start 실행", S("svc:SampleSvc1") == "켜져 있음" && Shell.Calls.Any(c => c.Contains("config \"SampleSvc1\" start= delayed-auto")) && Shell.Calls.Any(c => c.Contains("start \"SampleSvc1\"")), string.Join(" | ", Shell.Calls.TakeLast(4)));
      Check("서비스 끄기 → sc stop 도 즉시 실행", b.ManualAsync(new[] { "svc:SampleSvc1" }, true).GetAwaiter().GetResult() != null && Shell.Calls.Any(c => c.Contains("stop \"SampleSvc1\"")));
    }
    Console.WriteLine("시나리오 B: 켜려는 시작 프로그램이 지워진 경우 (실패는 숨기지 않고 알림)");
    { var (h, _, _) = Setup(Path.Combine(root, "b")); h.Startup.Entries.RemoveAll(e => e.Name == "StartApp2"); var b = Load(h);
      var msg = b.ManualAsync(new[] { "run:StartApp2", "run:StartApp1" }, false).GetAwaiter().GetResult(); Console.WriteLine("  화면 메시지: " + msg);
      Check("실패한 StartApp2 는 꺼 둔 채로 두고 이유를 알림", b.StatusOf(b.State.All.First(x => x.Id == "StartApp2")) == "꺼 둠 (직접)" && msg.Contains("켜지 못한 것 1개") && msg.Contains("StartApp2"), msg);
      Check("성공한 StartApp1 는 켜짐", b.StatusOf(b.State.All.First(x => x.Id == "StartApp1")) == "켜져 있음"); }
    Console.WriteLine("시나리오 C: '범인만 꺼 두고 끝내기'를 범인 없이 누름");
    { var (h, _, _) = Setup(Path.Combine(root, "c")); var b = Load(h);
      var msg = b.StopAsync(true).GetAwaiter().GetResult(); Console.WriteLine("  화면 메시지: " + msg);
      Check("아무것도 바꾸지 않고 안내", msg.Contains("아직 범인을 찾지 못했") && b.State.Active && !Shell.Calls.Any(), msg); }
    Console.WriteLine("시나리오 D: 진행 중이 아닐 때 '모두 끄고 직접 켜 보기' → 체크한 것만 켜기 → 모두 켜면 끝");
    { var dir = Path.Combine(root, "d"); Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("HUNT_DATA", dir); Shell.Calls.Clear();
      var h = new AppHost(); foreach (var n in new[] { "AAA", "BBB" }) h.Startup.Entries.Add(new StartupEntry { Name = n, Location = "사용자 레지스트리", Enabled = true });
      var st = new HuntState { All = new() { new HuntItem { Kind = "run", Id = "AAA", Name = "AAA", Location = "사용자 레지스트리" }, new HuntItem { Kind = "run", Id = "BBB", Name = "BBB", Location = "사용자 레지스트리" } } };
      File.WriteAllText(Path.Combine(dir, "boothunt.json"), JsonSerializer.Serialize(st)); var b = Load(h);
      b.ManualAsync(b.State.All.Select(BootHunt.Key), true).GetAwaiter().GetResult();
      Check("모두 끔 → 둘 다 '꺼 둠 (직접)'", b.State.All.All(i => b.StatusOf(i) == "꺼 둠 (직접)") && h.Startup.Entries.All(e => !e.Enabled));
      b.ManualAsync(new[] { "run:AAA" }, false).GetAwaiter().GetResult();
      Check("AAA 만 켬 → AAA '켜져 있음', BBB '꺼 둠'", b.StatusOf(b.State.All[0]) == "켜져 있음" && b.StatusOf(b.State.All[1]) == "꺼 둠 (직접)");
      b.ManualAsync(new[] { "run:BBB" }, false).GetAwaiter().GetResult();
      Check("전부 켜면 범인 찾기가 끝남(진행 중 아님)", !b.State.Active && b.State.All.All(i => b.StatusOf(i) == "켜져 있음")); }
    Console.WriteLine("시나리오 E: 관리자가 아니면 (켜기 거절은 이유를 알림)");
    { var (h, _, _) = Setup(Path.Combine(root, "e")); var b = Load(h); SysInfo.IsAdmin = false;
      var msg = b.ManualAsync(new[] { "run:StartApp2" }, false).GetAwaiter().GetResult(); SysInfo.IsAdmin = true;
      Check("'관리자 권한이 필요합니다' 안내", msg.Contains("관리자 권한")); }
    Console.WriteLine(fails == 0 ? "\n=== 모든 시험 통과 ===" : $"\n=== 실패 {fails}건 ===");
    try { Directory.Delete(root, true); } catch { }
    return fails == 0 ? 0 : 1;
  }
}
